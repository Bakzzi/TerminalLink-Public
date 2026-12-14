"""Compile the actual Android update coordinator against small deterministic stubs."""
from pathlib import Path
import shutil, subprocess, sys
root = Path(__file__).resolve().parents[2]
out = root / 'build/auto-update/android'
out.mkdir(parents=True, exist_ok=True)
def write(name, text):
    p = out / name
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(text, encoding='utf-8')
shutil.copyfile(root / 'android/src/com/terminallink/remote/AutoUpdates.java', out / 'AutoUpdates.java')
shutil.copyfile(root / 'android/src/com/terminallink/remote/UpdateCache.java', out / 'UpdateCache.java')
write('android/app/Placeholder.java', 'package android.app; public class Placeholder {}')
write('android/content/Context.java', 'package android.content;import android.content.pm.PackageManager;public class Context{public static final int MODE_PRIVATE=0;public final SharedPreferences prefs=new SharedPreferences();public final PackageManager pm=new PackageManager();public SharedPreferences getSharedPreferences(String key,int mode){return prefs;}public PackageManager getPackageManager(){return pm;}public String getPackageName(){return "com.terminallink.remote";}}')
write('android/content/SharedPreferences.java','package android.content;public class SharedPreferences extends java.util.HashMap<String,String>{public String getString(String k,String d){return getOrDefault(k,d);}}')
write('android/content/pm/PackageInfo.java','package android.content.pm;public class PackageInfo{public final String packageName;final long version;public PackageInfo(String p,long v){packageName=p;version=v;}public long getLongVersionCode(){return version;}}')
write('android/content/pm/PackageManager.java','package android.content.pm;public class PackageManager extends java.util.HashMap<String,PackageInfo>{public PackageInfo getPackageArchiveInfo(String path,int flags){return get(path);}}')
write('android/widget/Toast.java', 'package android.widget; public class Toast {public static final int LENGTH_SHORT=0; public static Toast makeText(Object c,String s,int l){return new Toast();}public void show(){}}')
write('CoordinatorCheck.java', r'''
package com.terminallink.remote;
import java.util.*;import java.util.concurrent.*;import java.io.*;import org.json.*;
class Ui {ConcurrentLinkedQueue<Runnable> tasks=new ConcurrentLinkedQueue<>();void post(Runnable r){tasks.add(r);}void postDelayed(Runnable r,long n){}void removeCallbacks(Runnable r){}void drain(){Runnable r;while((r=tasks.poll())!=null)r.run();}}
class Prefs {Map<String,Object> data=new HashMap<>();String getString(String k,String d){return (String)data.getOrDefault(k,d);}long getLong(String k,long d){return ((Number)data.getOrDefault(k,d)).longValue();}Prefs edit(){return this;}Prefs putString(String k,String v){data.put(k,v);return this;}Prefs putLong(String k,long v){data.put(k,v);return this;}Prefs remove(String k){data.remove(k);return this;}void apply(){}}
class Edit {String text="";String getText(){return text;}}
class Attachments {boolean loading,busy,photos;boolean hasPhotos(){return photos;}}
class Actions {boolean pending,submitting;Edit answer=new Edit();boolean busy(){return pending||submitting||answer.getText().length()>0;}}
class AppUpdates {void render(){}}
class MainActivity {static boolean updateForeground;boolean resumed,awaitingActivityResult;Edit compose=new Edit();Attachments attachments=new Attachments();Actions actions=new Actions();String creatingRequest="",closingRequest="";AppUpdates updates=new AppUpdates();static JSONObject obj(Object... pairs){JSONObject j=new JSONObject();for(int n=0;n<pairs.length;n+=2)j.put((String)pairs[n],pairs[n+1]);return j;}}
class SecureClient {}
class LinkService {Prefs prefs=new Prefs();Ui ui=new Ui();boolean ready=true,busy,parking;MainActivity viewer;AutoUpdates updates;SecureClient client=new SecureClient();List<JSONObject> sent=new ArrayList<>();boolean canSend(){return ready&&client!=null&&!parking;}void send(JSONObject j){if(canSend())sent.add(j);}boolean transferring(){return busy||updates!=null&&updates.busy();}void schedulePark(){}}
class MobileUpdateInstaller {static Set<String> attempts=new HashSet<>();static java.util.function.BooleanSupplier eligible;static Runnable finished;static boolean start(Object c,UpdateApk.Offer o,File f,java.util.function.BooleanSupplier e,Runnable done){attempts.add(o.sha256);eligible=e;finished=done;return true;}}
class UpdateApk {
 static void cleanCache(Object c){}
 static long installedVersion(Object c){return 1;}static File folder(Object c){return new File(".");}static void verify(Object c,File f,Offer o){}
 static class Offer {long versionCode,size;String sha256,versionName,packageName="com.terminallink.remote";JSONObject value;Offer(JSONObject j){value=j;versionCode=j.getLong("versionCode");size=j.getLong("size");sha256=j.getString("sha256");versionName=j.getString("versionName");}JSONObject json(){return value;}}
 static class Download {
  static Thread uiThread;
  static CountDownLatch writing,allowWrite;
  static final Queue<String> finished=new ConcurrentLinkedQueue<>(),closed=new ConcurrentLinkedQueue<>();
  final Offer offer;long received;
  Download(Object c,Offer o){offUi();offer=o;}
  static void offUi(){if(Thread.currentThread()==uiThread)throw new AssertionError("update file operation on the UI thread");}
  void append(long offset,String data)throws Exception{
   offUi();if(offset!=received)throw new IOException("offset");
   if(offset==0&&offer.sha256.equals("SLOW")){writing.countDown();if(!allowWrite.await(5,TimeUnit.SECONDS))throw new IOException("write fixture timed out");}
   received+=Base64.getDecoder().decode(data).length;
  }
  File finish()throws IOException{offUi();if(received!=offer.size)throw new IOException("incomplete");finished.add(offer.sha256);return new File("verified.apk");}
  void close(){offUi();closed.add(offer.sha256);}
 }
}
public class CoordinatorCheck {
 static int checks;static void check(boolean ok,String why){if(!ok)throw new AssertionError(why);checks++;}
 static JSONObject offer(String hash){return offer(hash,3);}
 static JSONObject offer(String hash,int size){return MainActivity.obj("versionCode",2,"versionName","0.0.2","size",size,"sha256",hash);}
 static JSONObject msg(String type,String key){return MainActivity.obj("type",type,"request",key);}
 static String key(AutoUpdates u){return u.transfer==null?null:u.transfer.request;}
 static void feed(LinkService s,JSONObject j){if(!s.updates.receiveDownload(s.client,j))s.updates.message(j);}
 static void drain(LinkService s)throws Exception{for(int n=0;n<50;n++){s.ui.drain();Thread.sleep(5);}}
 public static void main(String[] args)throws Exception{
  cacheCheck();
  UpdateApk.Download.uiThread=Thread.currentThread();
  MainActivity a=new MainActivity();a.resumed=true;check(!AutoUpdates.safeToReplace(a),"foreground must defer");a.resumed=false;a.awaitingActivityResult=true;check(!AutoUpdates.safeToReplace(a),"file picker must defer");a.awaitingActivityResult=false;
  a.compose.text="draft";check(!AutoUpdates.safeToReplace(a),"draft must defer");a.compose.text="";
  a.attachments.photos=true;check(!AutoUpdates.safeToReplace(a),"attachment must defer");a.attachments.photos=false;
  a.actions.pending=true;check(!AutoUpdates.safeToReplace(a),"request must defer");a.actions.pending=false;
  a.actions.answer.text="answer draft";check(!AutoUpdates.safeToReplace(a),"request draft must defer");a.actions.answer.text="";
  a.creatingRequest="creating";check(!AutoUpdates.safeToReplace(a),"tab operation must defer");a.creatingRequest="";check(AutoUpdates.safeToReplace(a),"idle is safe");
  LinkService s=new LinkService();s.viewer=a;s.updates=new AutoUpdates(s);AutoUpdates u=s.updates;drain(s);u.connected(true);check(s.sent.get(0).optString("op").equals("updateCheck"),"connection checks release");
  s.parking=true;u.check();u.message(MainActivity.obj("type","updateInfo","release",offer("A")));u.get(true);
  check(!u.checking&&key(u)==null&&s.sent.size()==1,"Parked transport cannot start update checks or either download path");
  s.parking=false;
  MainActivity.updateForeground=true;u.message(MainActivity.obj("type","updateInfo","release",offer("A")));check(key(u)==null,"foreground download deferred");
  MainActivity.updateForeground=false;s.busy=true;u.tick();check(key(u)==null,"sending download deferred");s.busy=false;u.tick();String key=key(u);check(key!=null,"background starts once");int sent=s.sent.size();u.get(false);check(s.sent.size()==sent,"duplicate download blocked");
  feed(s,msg("updateError","wrong"));check(key.equals(key(u)),"foreign reply ignored");
  feed(s,msg("updateStart",key).put("release",offer("A")));feed(s,msg("updateChunk",key).put("offset",0).put("data","YWJj"));
  s.viewer=null;check(u.busy(),"activity detach keeps download");s.busy=true;feed(s,msg("updateEnd",key));drain(s);check(u.readyToInstall()&&!u.busy(),"complete download persisted");check(MobileUpdateInstaller.attempts.isEmpty(),"notification send prevents install");
  u.disconnected();u.connected(true);check(!u.readyToInstall(),"reconnect requires a confirmed catalog before reusing a staged APK");
  u.message(MainActivity.obj("type","updateInfo","release",offer("A")));check(u.readyToInstall(),"same release reuses verified APK");
  s.parking=true;s.busy=false;u.tick();check(!u.readyToInstall()&&MobileUpdateInstaller.attempts.isEmpty(),"A staged APK cannot begin installing while the socket is parking");
  s.parking=false;
  s.busy=false;u.tick();check(MobileUpdateInstaller.attempts.contains("A")&&MobileUpdateInstaller.eligible.getAsBoolean(),"idle background installs");
  MainActivity.updateForeground=true;check(!MobileUpdateInstaller.eligible.getAsBoolean(),"foreground resumed while copying blocks commit");
  MainActivity.updateForeground=false;
  u.message(MainActivity.obj("type","updateInfo","release",offer("B")));check(!u.readyToInstall()&&!MobileUpdateInstaller.eligible.getAsBoolean(),"replacement release invalidates staged APK and pending commit");
  key=key(u);check(key!=null,"replacement release begins a fresh transfer");
  u.message(MainActivity.obj("type","updateInfo"));feed(s,msg("updateStart",key).put("release",offer("B")));check(!u.readyToInstall()&&!u.busy(),"withdrawn release ignores outstanding transfer replies");
  MobileUpdateInstaller.finished.run();u.close();
  LinkService f=new LinkService();f.updates=new AutoUpdates(f);AutoUpdates bad=f.updates;drain(f);bad.connected(true);bad.message(MainActivity.obj("type","updateInfo","release",offer("B")));String k=key(bad);feed(f,msg("updateStart",k).put("release",offer("B")));feed(f,msg("updateEnd",k));drain(f);check(!bad.readyToInstall()&&!bad.busy(),"partial download cannot install");bad.get(false);check(key(bad)==null,"automatic failure backoff");bad.get(true);k=key(bad);check(k!=null,"manual retry permitted");
  feed(f,msg("updateStart",k).put("release",offer("B")));
  feed(f,msg("updateChunk",k).put("offset",1).put("data","YQ=="));
  feed(f,msg("updateChunk",k).put("offset",0).put("data","YWJj"));
  feed(f,msg("updateEnd",k));drain(f);
  check(!bad.readyToInstall()&&!bad.busy()&&!UpdateApk.Download.finished.contains("B"),"an out-of-order chunk cannot be rescued by later bytes from the same request");
  bad.get(true);bad.disconnected();check(!bad.busy(),"disconnect clears transfer");bad.close();

  LinkService slow=new LinkService();slow.updates=new AutoUpdates(slow);AutoUpdates worker=slow.updates;drain(slow);worker.connected(true);
  JSONObject oldOffer=offer("SLOW",12);
  worker.message(MainActivity.obj("type","updateInfo","release",oldOffer));String oldKey=key(worker);SecureClient oldSource=slow.client;
  UpdateApk.Download.writing=new CountDownLatch(1);UpdateApk.Download.allowWrite=new CountDownLatch(1);
  CountDownLatch enteringFullWindow=new CountDownLatch(1),writerFinished=new CountDownLatch(1);
  Thread sender=new Thread(()->{
   worker.receiveDownload(oldSource,msg("updateStart",oldKey).put("release",oldOffer));
   for(int offset=0;offset<12;offset++){
    if(offset==8)enteringFullWindow.countDown();
    worker.receiveDownload(oldSource,msg("updateChunk",oldKey).put("offset",offset).put("data","YQ=="));
   }
   worker.receiveDownload(oldSource,msg("updateEnd",oldKey));writerFinished.countDown();
  });sender.start();
  try{
   check(UpdateApk.Download.writing.await(2,TimeUnit.SECONDS)&&enteringFullWindow.await(2,TimeUnit.SECONDS),"fixture reaches a stalled writer and a full transfer window");
   check(worker.diskSlots.availablePermits()==0&&!writerFinished.await(150,TimeUnit.MILLISECONDS),"slow writes apply bounded backpressure to the network reader");
   boolean[] mainPulse={false};slow.ui.post(()->mainPulse[0]=true);slow.ui.drain();
   check(mainPulse[0]&&worker.busy(),"main-thread callbacks run while disk writes and the reader are blocked");
   worker.disconnected();
   check(writerFinished.await(2,TimeUnit.SECONDS)&&!worker.busy(),"transfer cancellation releases the blocked reader before the disk recovers");
   slow.client=new SecureClient();worker.connected(true);worker.message(MainActivity.obj("type","updateInfo","release",offer("NEXT")));
   String nextKey=key(worker);check(nextKey!=null&&!nextKey.equals(oldKey),"reconnect uses a fresh request");
   int queued=worker.diskSlots.availablePermits();
   worker.receiveDownload(oldSource,msg("updateEnd",nextKey));
   check(worker.diskSlots.availablePermits()==queued,"old socket cannot enqueue transfer frames even with the new request ID");
   check(!UpdateApk.Download.finished.contains("SLOW"),"cancelled download cannot become an install candidate");
  }finally{UpdateApk.Download.allowWrite.countDown();sender.join(2000);}
  String nextKey=key(worker);slow.busy=true;
  feed(slow,msg("updateStart",nextKey).put("release",offer("NEXT")));
  for(int offset=0;offset<3;offset++)feed(slow,msg("updateChunk",nextKey).put("offset",offset).put("data","YQ=="));
  feed(slow,msg("updateEnd",nextKey));drain(slow);
  check(worker.readyToInstall()&&worker.stagedOffer.sha256.equals("NEXT"),"finish waits for every accepted chunk in order after reconnect");
  check(!UpdateApk.Download.finished.contains("SLOW")&&UpdateApk.Download.closed.contains("SLOW"),"cancelled partial download is disposed on the disk thread");
  check(worker.diskSlots.availablePermits()==8,"all disk slots are returned after cancel and finish");worker.close();
  System.out.println("PASS "+checks+" actual Android coordinator checks");
 }
 static void cacheCheck()throws Exception{
  android.content.Context owner=new android.content.Context();
  java.nio.file.Path base=java.nio.file.Files.createTempDirectory("terminallink-cache-fixture-");
  File dir=base.toFile();
  try{
   File expired=archive(owner,dir,"A",1),held=archive(owner,dir,"B",2),previous=archive(owner,dir,"C",3),installed=archive(owner,dir,"D",4),next=archive(owner,dir,"E",5);
   owner.prefs.put("update-ready",MainActivity.obj("sha256","B".repeat(64)).toString());
   File stray=new File(dir,"other.apk");stray.createNewFile();
   File orphan=new File(dir,"download-00000000-0000-0000-0000-000000000000.part");orphan.createNewFile();
   File active=new File(dir,"download-00000000-0000-0000-0000-000000000001.part");active.createNewFile();
   UpdateCache.clean(owner,dir,4,Collections.singleton(active));
   check(!expired.exists()&&!orphan.exists(),"Unused older Android APK and orphan part are cleaned");
   check(held.exists()&&previous.exists()&&installed.exists()&&next.exists()&&active.exists()&&stray.exists(),"Cache cleanup keeps references, retained versions, active part and unrecognized files");
  }finally{
   for(File f:Objects.requireNonNull(dir.listFiles()))java.nio.file.Files.deleteIfExists(f.toPath());
   java.nio.file.Files.deleteIfExists(base);
  }
 }
 static File archive(android.content.Context owner,File dir,String hex,long version)throws Exception{
  File file=new File(dir,hex.repeat(64)+".apk");file.createNewFile();
  owner.pm.put(file.getAbsolutePath(),new android.content.pm.PackageInfo(owner.getPackageName(),version));return file;
 }
}
''')
java = Path(r'C:/Program Files/Android/Android Studio/jbr/bin')
jar = root / 'build/tests/json-20250517.jar'
assert jar.is_file(), 'Use the existing verified JSON-java fixture dependency'
import hashlib
assert hashlib.sha256(jar.read_bytes()).hexdigest() == '3ea61b2a06e31edf1c91134fe9106b0ebb16628be169f3db75bc7a2b06b45796'
classes=out/'classes';classes.mkdir(exist_ok=True)
sources=sorted(out.rglob('*.java'))
args=out/'sources.txt';args.write_text('\n'.join('"'+str(p).replace('\\','/')+'"' for p in sources),encoding='utf-8')
subprocess.run([str(java/'javac.exe'),'-J-Xmx128m','-encoding','UTF-8','-cp',str(jar),'-d',str(classes),'@'+str(args)],check=True)
subprocess.run([str(java/'java.exe'),'-Xmx128m','-cp',str(classes)+';'+str(jar),'com.terminallink.remote.CoordinatorCheck'],check=True,cwd=out)
