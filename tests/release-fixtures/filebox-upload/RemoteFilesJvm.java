package com.terminallink.remote;

import android.content.ContentValues;
import android.content.Context;
import android.net.Uri;
import java.util.*;
import org.json.*;

final class RemoteFilesJvm {
 static final String FILE="1".repeat(32), URI="content://media/external/downloads/7";
 static void run()throws Exception{
  check(Harness.cancelText(false,false).isEmpty()&&Harness.cancelText(true,false).equals("올리기 취소")&&
   Harness.cancelText(false,true).equals("받기 취소"),"Only an active upload or download exposes the matching cancel action");
  received();
  Context context=new Context();
  ContentValues row=new ContentValues();row.put("owner_package_name",context.getPackageName());row.put("relative_path",PendingDownloads.DIRECTORY);
  row.put("is_pending",0);context.resolver.rows.put(URI,row);marker(context);
  PendingDownloads.clean(context);
  check(context.resolver.rows.containsKey(URI)&&context.prefs.getString("pending","").isEmpty(),"Committed download with a stale marker stays in MediaStore");

  row.put("is_pending",1);marker(context);
  context.resolver.beforeDelete=()->row.put("is_pending",0);PendingDownloads.clean(context);context.resolver.beforeDelete=null;
  check(context.resolver.rows.containsKey(URI),"Publishing during cleanup wins over the stale pending marker");
  row.put("is_pending",1);row.put("owner_package_name","unrelated");marker(context);PendingDownloads.clean(context);
  check(context.resolver.rows.containsKey(URI),"Orphan cleanup cannot delete another app's file");
  row.put("owner_package_name",context.getPackageName());row.put("relative_path","Download/Other/");marker(context);PendingDownloads.clean(context);
  check(context.resolver.rows.containsKey(URI),"Orphan cleanup cannot delete outside TerminalLink's downloads");
  row.put("relative_path",PendingDownloads.DIRECTORY);context.resolver.fail=true;marker(context);PendingDownloads.clean(context);
  check(context.prefs.getString("pending","").equals(URI),"A provider error retains the marker for recovery");
  context.resolver.fail=false;PendingDownloads.clean(context);
  check(!context.resolver.rows.containsKey(URI),"A stale unpublished TerminalLink row can be removed");

  Uri active=PendingDownloads.create(context,new ContentValues());PendingDownloads.clean(context);
  check(context.resolver.rows.containsKey(active.toString()),"A new activity cannot remove a still-active process download");
  PendingDownloads.discard(context,active);
  check(!context.resolver.rows.containsKey(active.toString()),"Cancel discards the exact unpublished own download");

  Harness demo=new Harness();
  SecureClient former=demo.a.link.client;demo.a.link.client=new SecureClient();
  demo.startDelete(former,FILE);
  check(!demo.busy()&&demo.sent.isEmpty(),"Stale delete confirmation does not send to a replacement socket");
  demo.a.link.writable=false;demo.startDelete(demo.a.link.client,FILE);
  check(!demo.busy()&&demo.sent.isEmpty(),"Unavailable socket cannot allocate a delete nonce");
  demo.a.link.writable=true;demo.startDelete(demo.a.link.client,FILE);
  JSONObject first=demo.sent.get(0);Runnable timeout=demo.a.ui.posted;timeout.run();
  check(!demo.busy()&&demo.sent.size()==1&&demo.refreshes==1,"A missing delete receipt unlocks controls and only refreshes the list");
  demo.startDelete(demo.a.link.client,FILE);
  JSONObject second=demo.sent.get(1);
  timeout.run();
  check(!demo.deleteResult(reply(first,"sharedDeleted"))&&demo.busy(),"Late prior acknowledgement and timeout preserve the next delete");
  check(demo.deleteResult(reply(second,"sharedDeleted"))&&!demo.busy()&&demo.sent.size()==2,"Current delete receipt unlocks controls without replay");
 }
 static JSONObject reply(JSONObject request,String type){return MainActivity.obj("type",type,"request",request.optString("request"),"id",FILE);}
 static void marker(Context c){c.prefs.edit().putString("pending",URI).commit();}
 static void check(boolean ok,String label){UploadJvm.check(ok,label);}

 static void received()throws Exception{
  Harness h=new Harness();
  JSONObject item=h.items.getJSONObject(0).put("sha256","A".repeat(64)).put("size",3)
    .put("name","한글.txt").put("expires",System.currentTimeMillis()+86400000L);
  Uri local=Uri.parse("content://media/external_primary/downloads/7");
  ContentValues row=new ContentValues();
  row.put("_id",7);row.put("owner_package_name",h.a.getPackageName());row.put("volume_name","external_primary");
  row.put("is_pending",0);row.put("is_trashed",0);row.put("_size",3);row.put("actual_size",3);row.put("generation_added",5);
  h.a.resolver.rows.put(local.toString(),row);
  Button button=new Button();h.fileActions.put(FILE,button);
  h.refreshCopies();h.fileAction(item);
  check(button.label.equals("다운로드")&&h.confirms==1&&h.opens.isEmpty(),"untracked same-name file is never opened");
  h.transfer=new Transfer();h.actionLabel(button,item,false);
  check(button.label.equals("50%")&&!button.enabled&&Harness.progress(0,0).equals("저장 중…")&&Harness.progress(3,3).equals("저장 중…"),"download progress waits for verified publication before open");
  h.transfer=null;
  ReceivedFiles.remember(h.a,item,local);
  h.receivedIds.clear();h.refreshCopies();
  check(button.label.equals("열기")&&button.enabled&&h.opens.isEmpty(),"published receipt restores Open on a fresh list without launching");
  h.fileAction(item);
  check(h.opens.equals(List.of(local))&&h.confirms==1,"Open targets the exact saved URI once without a new download");
  check(ReceivedFiles.find(h.a,new JSONObject(item.toString()).put("id","2".repeat(32)))==null&&
        ReceivedFiles.find(h.a,new JSONObject(item.toString()).put("sha256","B".repeat(64)))==null&&
        ReceivedFiles.find(h.a,new JSONObject(item.toString()).put("expires",0))==null,"different publication, digest or expired item cannot reuse a receipt");
  for(String key:List.of("owner_package_name","is_pending","is_trashed","_size","actual_size","generation_added")){
   Object previous=row.put(key,key.equals("owner_package_name")?"other":1);
   check(ReceivedFiles.find(h.a,item)==null,"reject stale download with changed "+key);
   row.put(key,previous);
  }
  h.a.resolver.fail=true;h.refreshCopies();h.a.resolver.fail=false;h.refreshCopies();
  check(button.label.equals("열기"),"a temporary provider error does not erase the receipt");
  h.a.resolver.rows.clear();h.fileAction(item);
  check(button.label.equals("다운로드")&&h.confirms==1&&h.opens.size()==1,"deletion resets Open without launching or downloading automatically");
  h.fileAction(item);check(h.confirms==2,"download is available again after deletion");
 }
 static final class Button {
  String label;boolean enabled;
  void setText(String s){label=s;}void setContentDescription(String s){}void setEnabled(boolean b){enabled=b;}
 }
 static final class AlertDialog {}
 static final class Transfer {
  String id=FILE;long received=1,length=2;
  static String mimeFor(String name){return "text/plain";}
 }
 static final class Harness {
  int confirms,rowVersion;boolean opening;
  AlertDialog dialog=new AlertDialog();Object rows=new Object();Transfer transfer;
  final java.util.concurrent.Executor disk=Runnable::run;
  final Map<String,Button> fileActions=new HashMap<>();
  final Set<String> receivedIds=new HashSet<>(),checkedIds=new HashSet<>();
  final List<Uri> opens=new ArrayList<>();
  void open(Uri uri,String type,boolean share){opens.add(uri);}
  void confirmDownload(JSONObject item){confirms++;}
  final Viewer a=new Viewer();final List<JSONObject> sent=new ArrayList<>();
  JSONArray items=new JSONArray().put(MainActivity.obj("id",FILE));
  boolean closed,supported=true;int refreshes;
  /* DELETE_FIELDS */
  boolean canSend(){return a.link.writable;}
  boolean busy(){return deleting!=null||transfer!=null;}
  void setInfo(String text){}
  void refresh(boolean preserve){refreshes++;}
  void render(){}
  void send(JSONObject packet){sent.add(packet);}
  /* DELETE_METHODS */
 }
 static final class Viewer extends Context {final Link link=new Link();final Ui ui=new Ui();}
 static final class Link {boolean writable=true;SecureClient client=new SecureClient();void schedulePark(){}}
 static final class Ui {void post(Runnable r){r.run();}Runnable posted;void postDelayed(Runnable r,int delay){posted=r;}void removeCallbacks(Runnable r){if(posted==r)posted=null;}}
}
