package com.terminallink.remote;

import android.app.Activity;
import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.os.SystemClock;
import android.provider.OpenableColumns;
import org.json.*;
import java.io.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;

// One user-initiated upload at a time; never writes to a terminal or conversation.
final class FileBoxUpload {
 static final int PICK=16,CHUNK=12288;
 final RemoteFiles box;final MainActivity a;
 final ExecutorService worker=Executors.newSingleThreadExecutor();
 final ConcurrentHashMap<String,CompletableFuture<JSONObject>> pending=new ConcurrentHashMap<>();
 volatile boolean uploading,cancelled,closed;boolean picking;volatile String uploadId="";volatile SecureClient active;
 volatile boolean endSent;
 String statusRequest="",verifyRequest="",recoveryPin="";
 JSONObject recovery,reported;
 boolean checked;
 final Runnable recoveryDeadline=()->finishRecovery("게시 결과를 확인하지 못했습니다. 새로고침으로 다시 확인해 주세요.",false);
 long progressAt;
 FileBoxUpload(RemoteFiles box){this.box=box;a=box.a;}
 boolean busy(){return picking||uploading||!statusRequest.isEmpty()||!verifyRequest.isEmpty();}
 String registeredPc(){return a.link==null?"":a.link.pin;}
 boolean supportsReceipts(){return a.link!=null&&a.link.readyMessage!=null&&a.link.readyMessage.optInt("sharedUploadStatus")==1;}
 SharedPreferences receipts(){return a.getSharedPreferences("filebox-upload-v1",Context.MODE_PRIVATE);}
 JSONObject saved(String pc){try{return new JSONObject(receipts().getString(pc,""));}catch(JSONException e){return null;}}
 boolean save(String pc,JSONObject value){SharedPreferences.Editor edit=receipts().edit();return (value==null?edit.remove(pc):edit.putString(pc,value.toString())).commit();}
 void pick(){
  if(box.transfer!=null||busy()){box.toast("진행 중인 파일 전송을 마친 뒤 다시 눌러주세요.");return;}
  if(!a.ready||!box.uploadSupported){box.toast("PC 연결 프로그램을 업데이트한 뒤 파일을 올려주세요.");return;}
  if(saved(registeredPc())!=null){
   if(supportsReceipts()&&!checked)recover();
   else TransferViews.show(a,new android.app.AlertDialog.Builder(a).setTitle("이전 업로드 확인")
    .setMessage("이전 업로드의 게시 여부가 확인되지 않았습니다. 파일함을 확인한 뒤 확인을 종료할 수 있습니다.")
    .setPositiveButton("확인 종료",(d,w)->{if(save(registeredPc(),null))checked=false;}).setNegativeButton("취소",null),false);
   return;
  }
  picking=true;
  try{a.startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("*/*").addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true),PICK);}
  catch(RuntimeException e){picking=false;box.toast("파일 선택 화면을 열지 못했습니다.");}
 }
 void selected(int result,Intent data){
  picking=false;if(result!=Activity.RESULT_OK||data==null){park();return;}
  if(closed||uploading||box.transfer!=null||!a.ready||!box.uploadSupported){box.setInfo("PC 연결을 확인한 뒤 파일을 다시 선택해 주세요.");park();return;}
  ArrayList<Uri> uris=new ArrayList<>();ClipData clips=data.getClipData();
  if(clips!=null){for(int i=0;i<clips.getItemCount();i++){Uri u=clips.getItemAt(i).getUri();if(u!=null&&!uris.contains(u))uris.add(u);}}
  else if(data.getData()!=null)uris.add(data.getData());
  if(uris.isEmpty()){park();return;}
  if(uris.size()>32){box.setInfo("한 번에 최대 32개까지 선택할 수 있습니다.");park();return;}
  SecureClient client=a.client;if(client==null||!client.running){box.setInfo("PC 연결을 확인한 뒤 다시 선택해 주세요.");park();return;}
  uploading=true;cancelled=false;active=client;box.setInfo("파일을 준비하고 있습니다…");box.render();
  String pc=registeredPc();boolean recoverable=supportsReceipts();
  worker.execute(()->run(client,uris,pc,recoverable));
 }
 void run(SecureClient client,ArrayList<Uri> uris,String pc,boolean recoverable){
  int completed=0;String error="";
  try{for(Uri uri:uris){one(client,uri,completed+1,uris.size(),pc,recoverable);completed++;}}
  catch(TimeoutException e){error="전송 결과를 확인하지 못했습니다. 다시 올리기 전에 파일함을 확인해 주세요.";}
  catch(Exception e){error=e.getMessage()==null?"파일을 올리지 못했습니다.":e.getMessage();}
  finally{
   String id=uploadId;if(!endSent&&!id.isEmpty()&&client.running)client.send(MainActivity.obj("op","sharedUploadCancel","upload",id,"request",UUID.randomUUID().toString()));
   uploadId="";endSent=false;active=null;for(CompletableFuture<JSONObject> f:pending.values())f.completeExceptionally(new IOException("업로드가 끝났습니다."));pending.clear();
  }
  final int done=completed;final String why=error;
  a.ui.post(()->{uploading=false;if(closed)return;box.setInfo(why.isEmpty()?done+"개 파일을 올렸습니다.":done+"개 완료 · "+why);box.render();if(a.ready&&box.supported)box.refresh(true);park();});
 }
 String name(Uri uri){
  try(Cursor c=a.getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){
   if(c!=null&&c.moveToFirst()){String value=c.getString(0);if(value!=null&&!value.trim().isEmpty())return value.length()>200?value.substring(0,200):value;}
  }catch(Exception ignored){}return "attachment.bin";
 }
 void check(SecureClient client)throws IOException{
  if(closed||cancelled||!client.running||client!=a.client)throw new IOException("업로드가 중단됐습니다. 파일함을 확인한 뒤 다시 올려주세요.");
 }
 static final class Exchange {final String id=UUID.randomUUID().toString();final CompletableFuture<JSONObject> future=new CompletableFuture<>();long offset;}
 Exchange begin(SecureClient client,JSONObject data)throws Exception{
  check(client);Exchange x=new Exchange();data.put("request",x.id);pending.put(x.id,x.future);
  if(!client.running){pending.remove(x.id);throw new IOException("PC 연결이 끊겼습니다.");}client.send(data);return x;
 }
 JSONObject finish(Exchange x)throws Exception{
  try{JSONObject reply=x.future.get(30,TimeUnit.SECONDS);if(!reply.optBoolean("ok"))throw new IOException(reply.optString("message","파일을 올리지 못했습니다."));return reply;}
  catch(ExecutionException e){Throwable cause=e.getCause();throw new IOException(cause==null?"업로드가 중단됐습니다.":cause.getMessage(),cause);}
  finally{pending.remove(x.id);}
 }
 void progress(int index,int count,long offset,long total,String stage){
  long now=SystemClock.elapsedRealtime();if(now-progressAt<250)return;progressAt=now;
  String text=index+"/"+count+" · "+stage+" "+box.bytes(offset)+(total>=0?" / "+box.bytes(total):"");
  a.ui.post(()->{if(!closed&&uploading)box.setInfo(text);});
 }
 void one(SecureClient client,Uri uri,int index,int count,String pc,boolean recoverable)throws Exception{
  if(!"content".equals(uri.getScheme()))throw new IOException("선택한 파일을 읽을 수 없습니다.");
  String name=name(uri);MessageDigest digest=MessageDigest.getInstance("SHA-256");byte[] buffer=new byte[CHUNK];long length=0;
  try(InputStream in=a.getContentResolver().openInputStream(uri)){
   if(in==null)throw new IOException("선택한 파일을 읽을 수 없습니다.");int n;
   while((n=in.read(buffer))!=-1){check(client);if(n==0)continue;length+=n;if(length>RemoteFiles.MAX)throw new IOException("파일 하나는 최대 512MB까지 올릴 수 있습니다.");digest.update(buffer,0,n);progress(index,count,length,-1,"준비 중");}
  }
  final long size=length;String sha=SecureClient.hex(digest.digest());uploadId=UUID.randomUUID().toString();
  finish(begin(client,MainActivity.obj("op","sharedUploadBegin","upload",uploadId,"name",name,"size",size,"sha256",sha)));
  try(InputStream in=a.getContentResolver().openInputStream(uri)){
   if(in==null)throw new IOException("선택한 파일을 다시 읽을 수 없습니다.");long offset=0;boolean eof=false;ArrayDeque<Exchange> window=new ArrayDeque<>();
   while(!eof||!window.isEmpty()){
    while(!eof&&window.size()<8){check(client);int n=in.read(buffer);if(n<0){eof=true;break;}if(n==0)continue;
     Exchange x=begin(client,MainActivity.obj("op","sharedUploadChunk","upload",uploadId,"offset",offset,"data",android.util.Base64.encodeToString(buffer,0,n,android.util.Base64.NO_WRAP)));offset+=n;x.offset=offset;window.add(x);}
    if(window.isEmpty())break;Exchange x=window.remove();if(finish(x).optLong("offset",-1)!=x.offset)throw new IOException("파일 전송 순서가 맞지 않습니다.");progress(index,count,x.offset,size,"올리는 중");
   }
  }
  check(client);
  if(recoverable&&!save(pc,MainActivity.obj("upload",uploadId,"size",size,"sha256",sha)))throw new IOException("업로드 확인 정보를 저장하지 못했습니다.");
  endSent=recoverable;
  JSONObject result=finish(begin(client,MainActivity.obj("op","sharedUploadEnd","upload",uploadId)));
  JSONObject file=result.optJSONObject("file");
  if(!sameFile(file,size,sha))throw new IOException("파일함 등록 결과를 확인하지 못했습니다. 목록을 확인해 주세요.");
  if(recoverable&&!save(pc,null))throw new IOException("게시를 확인했지만 확인 기록을 정리하지 못했습니다.");
  uploadId="";endSent=false;
 }
 static boolean sameFile(JSONObject file,long size,String sha){return file!=null&&file.optString("id").matches("[a-f0-9]{32}")&&file.optLong("size",-1)==size&&sha.equals(file.optString("sha256"));}
 void recover(){
  if(closed||busy()||!a.ready||!supportsReceipts())return;
  recoveryPin=registeredPc();recovery=saved(recoveryPin);if(recovery==null)return;
  statusRequest=UUID.randomUUID().toString();box.setInfo("이전 업로드의 게시 결과를 확인하고 있습니다…");
  a.ui.postDelayed(recoveryDeadline,12000);
  box.send(MainActivity.obj("op","sharedUploadStatus","request",statusRequest,"upload",recovery.optString("upload")));
 }
 void message(JSONObject reply){
  String request=reply.optString("request");
  if(!statusRequest.isEmpty()&&statusRequest.equals(request)){
   statusRequest="";
   if(!registeredPc().equals(recoveryPin)){finishRecovery("등록된 PC가 바뀌었습니다.",false);return;}
   if(!reply.optBoolean("ok")||!recovery.optString("upload").equals(reply.optString("upload"))){finishRecovery("업로드 결과를 확인하지 못했습니다.",false);return;}
   if(reply.optString("state").equals("missing")){finishRecovery("이 업로드의 게시 파일을 찾을 수 없습니다. 파일함을 확인해 주세요.",false);return;}
   reported=reply.optJSONObject("file");
   if(!reply.optString("state").equals("published")||!sameFile(reported,recovery.optLong("size"),recovery.optString("sha256"))){finishRecovery("게시된 파일의 정보를 확인하지 못했습니다.",false);return;}
   verifyRequest=UUID.randomUUID().toString();box.send(MainActivity.obj("op","sharedList","request",verifyRequest));return;
  }
  CompletableFuture<JSONObject> f=pending.remove(request);if(f!=null)f.complete(reply);
 }
 boolean verifyList(JSONObject reply){
  if(verifyRequest.isEmpty()||!verifyRequest.equals(reply.optString("request")))return false;
  JSONArray list=reply.optJSONArray("files");
  if(!registeredPc().equals(recoveryPin)||list==null){finishRecovery("파일함 목록을 확인하지 못했습니다.",false);return true;}
  for(int i=0;i<list.length();i++){
   JSONObject file=list.optJSONObject(i);
   if(sameFile(file,recovery.optLong("size"),recovery.optString("sha256"))&&reported.optString("id").equals(file.optString("id"))){
    box.items=list;finishRecovery(file.optString("name")+" · 게시 완료",true);return true;
   }
  }
  box.items=list;finishRecovery("이 업로드의 파일을 현재 파일함에서 찾을 수 없습니다.",false);return true;
 }
 void finishRecovery(String text,boolean clearSaved){
  a.ui.removeCallbacks(recoveryDeadline);
  if(clearSaved&&recovery!=null&&!save(recoveryPin,null))text+=" · 확인 기록을 정리하지 못했습니다.";
  checked=!clearSaved;
  statusRequest=verifyRequest=recoveryPin="";recovery=reported=null;box.setInfo(text);box.render();park();
 }
 void cancel(){
  if(!uploading)return;cancelled=true;for(CompletableFuture<JSONObject> f:pending.values())f.completeExceptionally(new IOException("업로드 취소를 요청했습니다. 파일함을 확인해 주세요."));box.setInfo("업로드를 취소하고 있습니다…");
 }
 void disconnected(){cancelled=true;for(CompletableFuture<JSONObject> f:pending.values())f.completeExceptionally(new IOException("연결이 끊겼습니다. 파일함을 확인해 주세요."));if(!statusRequest.isEmpty()||!verifyRequest.isEmpty())finishRecovery("연결이 끊겼습니다. 재연결 후 게시 결과를 확인합니다.",false);}
 void close(){closed=true;cancel();a.ui.removeCallbacks(recoveryDeadline);worker.shutdown();}
 void park(){if(a.link!=null)a.link.schedulePark();}
}
