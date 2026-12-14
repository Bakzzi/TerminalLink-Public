package com.terminallink.remote;
import android.app.*;
import android.content.*;
import org.json.*;
import java.io.*;
import java.util.UUID;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

// One downloader belongs to the connection, not to a recreated Activity. It uses
// the existing authenticated socket and never wakes a parked phone to poll.
final class AutoUpdates {
 final LinkService service;
 final ExecutorService disk=Executors.newSingleThreadExecutor();
 // Reserve before enqueuing on the socket reader. A slow disk cannot build up a
 // queue of APK chunks on Android's main thread or on the disk executor.
 final Semaphore diskSlots=new Semaphore(8);
 volatile Transfer transfer;
 UpdateApk.Offer offer,stagedOffer;File stagedFile;
 String status="";boolean supported,checking,closed,manualInstall,installing;
 final Runnable timeout=()->tick();

 static final class Transfer {
  final SecureClient source;
  final String request=UUID.randomUUID().toString();
  final UpdateApk.Offer offer;
  final AtomicBoolean invalid=new AtomicBoolean();
  volatile long lastChunkNanos=System.nanoTime(),received;
  volatile boolean endQueued;
  boolean done;
  UpdateApk.Download download;
  Transfer(SecureClient source,UpdateApk.Offer offer){this.source=source;this.offer=offer;}
  void closeDownload(){if(download!=null){download.close();download=null;}}
 }
 interface DiskOperation {void run()throws Exception;}
 AutoUpdates(LinkService s){service=s;disk.execute(()->{
  UpdateApk.Offer saved=null;File file=null;
  try{String value=s.prefs.getString("update-ready","");if(!value.isEmpty()){saved=new UpdateApk.Offer(new JSONObject(value));file=new File(UpdateApk.folder(s),saved.sha256+".apk");UpdateApk.verify(s,file,saved);}}catch(Exception e){s.prefs.edit().remove("update-ready").apply();saved=null;file=null;}
  try{UpdateApk.cleanCache(s);}catch(Exception ignored){}
  final UpdateApk.Offer valid=saved;final File apk=file;s.ui.post(()->{if(closed)return;if(valid!=null&&stagedOffer==null){stagedOffer=valid;stagedFile=apk;}changed();tick();});
 });}
 void connected(boolean enabled){resetTransfer();offer=null;supported=enabled;status="";changed();if(enabled&&service.canSend())service.send(MainActivity.obj("op","updateCheck"));}
 void check(){if(closed||!service.canSend())return;checking=true;service.send(MainActivity.obj("op","updateCheck"));}
 void changed(){if(service.viewer!=null&&service.viewer.updates!=null)service.viewer.updates.render();}
 boolean busy(){return transfer!=null;}
 boolean readyToInstall(){return !closed&&service.canSend()&&supported&&stagedFile!=null&&sameRelease(stagedOffer,offer);}
 static boolean sameRelease(UpdateApk.Offer a,UpdateApk.Offer b){
  return a!=null&&b!=null&&a.versionCode==b.versionCode&&a.size==b.size&&a.packageName.equals(b.packageName)&&a.versionName.equals(b.versionName)&&a.sha256.equals(b.sha256);
 }
 boolean idleToInstall(UpdateApk.Offer candidate){
  return readyToInstall()&&sameRelease(candidate,offer)&&!manualInstall&&!MainActivity.updateForeground&&!service.transferring()&&safeToReplace(service.viewer);
 }
 void get(boolean manual){
  if(busy()||offer==null||!service.canSend()||!supported||closed||readyToInstall())return;
  if(!manual&&(MainActivity.updateForeground||service.transferring())){schedule();return;}
  if(!manual&&service.prefs.getString("update-failed","").equals(offer.sha256)&&System.currentTimeMillis()-service.prefs.getLong("update-failed-at",0)<3600000)return;
  Transfer next=new Transfer(service.client,offer);
  transfer=next;status="업데이트를 받고 있습니다…";changed();
  service.send(MainActivity.obj("op","updateGet","request",next.request,"sha256",next.offer.sha256));schedule();
 }
 void message(JSONObject j){
  if(!j.optString("type").equals("updateInfo")||!supported||!service.ready)return;
  try{
   JSONObject value=j.optJSONObject("release");UpdateApk.Offer latest=value==null?null:new UpdateApk.Offer(value);
   UpdateApk.Offer next=latest!=null&&latest.versionCode>UpdateApk.installedVersion(service)?latest:null;
   if(!sameRelease(offer,next)){resetTransfer();status="";}
   offer=next;
   if(checking){checking=false;android.widget.Toast.makeText(service,offer==null?"현재 최신 버전입니다.":"새 버전 "+offer.versionName+"을 받습니다.",android.widget.Toast.LENGTH_SHORT).show();}
   changed();tick();
  }catch(Exception e){checking=false;fail(e.getMessage());}
 }

 // Called by SecureClient's reader. Only catalog updates use the UI queue.
 boolean receiveDownload(SecureClient source,JSONObject j){
  String type=j.optString("type");
  if(!type.equals("updateStart")&&!type.equals("updateChunk")&&!type.equals("updateEnd")&&!type.equals("updateError"))return false;
  Transfer next=transfer;
  if(next==null||next.source!=source||next.invalid.get()||!next.request.equals(j.optString("request")))return true;
  next.lastChunkNanos=System.nanoTime();
  try{
   switch(type){
    case "updateStart":
     UpdateApk.Offer incoming=new UpdateApk.Offer(j.getJSONObject("release"));
     enqueue(next,()->{
      if(next.download!=null||!sameRelease(incoming,next.offer))throw new IOException("업데이트 정보가 변경되었습니다.");
      next.download=new UpdateApk.Download(service,incoming);
     });
     break;
    case "updateChunk":
     long offset=j.getLong("offset");String data=j.getString("data");
     if(data.length()>65536)throw new IOException("업데이트 데이터 크기가 올바르지 않습니다.");
     enqueue(next,()->{
      if(next.download==null)throw new IOException("잘못된 업데이트 순서입니다.");
      next.download.append(offset,data);
      next.received=next.download.received;
     });
     break;
    case "updateEnd":
     next.endQueued=true;
     enqueue(next,()->{
      if(next.download==null)throw new IOException("업데이트가 완성되지 않았습니다.");
      File file=next.download.finish();
      next.done=true;next.closeDownload();
      service.ui.post(()->downloadReady(next,file));
     });
     break;
    default:
     throw new IOException(j.optString("message","업데이트를 받을 수 없습니다."));
   }
  }catch(InterruptedException e){
   Thread.currentThread().interrupt();
   reject(next,"다운로드가 중단됐습니다.");
  }catch(Exception e){
   reject(next,e.getMessage());
  }
  return true;
 }

 void enqueue(Transfer next,DiskOperation operation)throws InterruptedException{
  while(transfer==next&&!next.invalid.get()){
   if(!diskSlots.tryAcquire(100,TimeUnit.MILLISECONDS))continue;
   if(transfer!=next){diskSlots.release();return;}
   try{
    disk.execute(()->{
     try{if(transfer==next&&!next.done&&!next.invalid.get())operation.run();}
     catch(Exception e){next.done=true;next.closeDownload();reject(next,e.getMessage());}
     finally{diskSlots.release();}
    });
   }catch(RejectedExecutionException e){diskSlots.release();if(transfer==next)throw e;}
   return;
  }
 }

 boolean isCurrent(Transfer next){return !closed&&transfer==next&&service.client==next.source&&service.canSend();}
 void downloadReady(Transfer next,File file){
  if(!isCurrent(next)||next.invalid.get()||!sameRelease(next.offer,offer))return;
  stagedOffer=next.offer;stagedFile=file;transfer=null;status="";
  service.prefs.edit().putString("update-ready",stagedOffer.json().toString()).remove("update-failed").apply();
  changed();tick();service.schedulePark();
 }
 void reject(Transfer next,String why){
  if(next.invalid.compareAndSet(false,true))service.ui.post(()->{if(isCurrent(next))fail(why);});
 }
 void schedule(){service.ui.removeCallbacks(timeout);if(!closed)service.ui.postDelayed(timeout,1000);}
 void tick(){
  if(closed)return;
  Transfer active=transfer;
  if(active!=null){
   if(!active.endQueued&&System.nanoTime()-active.lastChunkNanos>TimeUnit.SECONDS.toNanos(20)){fail("다운로드가 중단됐습니다. 연결 후 다시 시도합니다.");return;}
   if(active.received>0){String next="업데이트 받는 중 "+(active.received*100/active.offer.size)+"%";if(!next.equals(status)){status=next;changed();}}
  }
  if(!readyToInstall()&&!busy()&&offer!=null)get(false);
  if(!installing&&idleToInstall(offer)){
   UpdateApk.Offer candidate=offer;
   installing=MobileUpdateInstaller.start(service,candidate,stagedFile,()->idleToInstall(candidate),()->{installing=false;if(!closed)service.schedulePark();});return;
  }
  if(busy()||readyToInstall())schedule();
 }
 static boolean safeToReplace(MainActivity a){return a==null||!a.resumed&&!a.awaitingActivityResult&&a.compose.getText().length()==0&&(a.attachments==null||!a.attachments.hasPhotos()&&!a.attachments.loading&&!a.attachments.busy)&&(a.actions==null||!a.actions.busy())&&a.creatingRequest.isEmpty()&&a.closingRequest.isEmpty();}
 void resetTransfer(){Transfer old=transfer;transfer=null;if(old!=null)disk.execute(old::closeDownload);}
 void fail(String why){resetTransfer();status=why==null?"업데이트를 받지 못했습니다.":why;if(offer!=null)service.prefs.edit().putString("update-failed",offer.sha256).putLong("update-failed-at",System.currentTimeMillis()).apply();changed();service.schedulePark();}
 void disconnected(){supported=false;offer=null;checking=false;resetTransfer();status="";changed();}
 void close(){closed=true;service.ui.removeCallbacks(timeout);resetTransfer();disk.shutdown();}
}
