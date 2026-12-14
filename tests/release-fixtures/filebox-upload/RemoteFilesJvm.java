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

 static final class Harness {
  final Viewer a=new Viewer();final List<JSONObject> sent=new ArrayList<>();
  JSONArray items=new JSONArray().put(MainActivity.obj("id",FILE));
  boolean closed,supported=true;int refreshes;
  /* DELETE_FIELDS */
  boolean canSend(){return a.link.writable;}
  boolean busy(){return deleting!=null;}
  void setInfo(String text){}
  void refresh(boolean preserve){refreshes++;}
  void render(){}
  void send(JSONObject packet){sent.add(packet);}
  /* DELETE_METHODS */
 }
 static final class Viewer {final Link link=new Link();final Ui ui=new Ui();}
 static final class Link {boolean writable=true;SecureClient client=new SecureClient();void schedulePark(){}}
 static final class Ui {Runnable posted;void postDelayed(Runnable r,int delay){posted=r;}void removeCallbacks(Runnable r){if(posted==r)posted=null;}}
}
