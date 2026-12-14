package com.terminallink.remote;

import android.app.job.JobScheduler;
import android.content.*;
import org.json.*;
import java.util.*;

final class LinkLifecycleJvm {
 static final String OLD="A".repeat(64), NEW="B".repeat(64);
 static void run(){
  Harness viewport=new Harness();viewport.eventMode=true;viewport.viewer.resumed=true;viewport.viewState();
  check(!viewport.initial.writes.get(0).has("terminal"),"Legacy PC continues to receive the original view state");
  viewport.readyMessage.put("terminalCaptureMode",1);viewport.captureMode(false);viewport.captureMode(false);
  check(viewport.initial.writes.size()==2&&!viewport.initial.writes.get(1).optBoolean("terminal",true),"Conversation mode requests compact evidence once");
  viewport.captureMode(true);
  check(viewport.initial.writes.size()==3&&viewport.initial.writes.get(2).optBoolean("terminal"),"Terminal mode requests the complete frame immediately");
  Harness switches=new Harness();
  switches.send(MainActivity.obj("op","select","id","a"));
  check(!switches.initial.writes.get(0).has("selectionToken"),"A legacy connector receives a plain selection");
  switches.windowsMessage=MainActivity.obj("selectionTokens",true);
  for(String tab:new String[]{"a","a","b","a"})switches.send(MainActivity.obj("op","select","id",tab));
  List<JSONObject> sent=switches.initial.writes;
  check(!sent.get(1).optString("selectionToken").isEmpty()&&sent.get(1).optString("selectionToken").equals(sent.get(2).optString("selectionToken")),"A repeated selection retains the advertised token");
  check(!switches.selection.accepts(sent.get(1))&&switches.selection.accepts(sent.get(4)),"The service sends a new token after switching back to the same tab");
  Harness resumed=new Harness();
  resumed.eventMode=true;resumed.schedulePark();resumed.parkTask.run();
  check(resumed.parking&&!resumed.canSend()&&resumed.initial.writes.get(0).optString("op").equals("park"),"Parking closes admission before new work can enter the socket");
  resumed.viewer.resumed=true;resumed.viewState();
  resumed.send(MainActivity.obj("op","notificationInput","text","Do not put this on the retiring socket"));
  check(resumed.initial.writes.size()==1,"Foreground return issues no write on the retiring socket");
  resumed.inbound(MainActivity.obj("type","parked","ok",true));
  check(resumed.initial.closed&&resumed.client!=resumed.initial&&!resumed.parking&&resumed.parkTimeout==null,"Successful park on foreground return opens a new authenticated connection");

  Harness rejected=new Harness();rejected.eventMode=true;rejected.schedulePark();rejected.parkTask.run();
  rejected.viewer.resumed=true;rejected.inbound(MainActivity.obj("type","parked","ok",false));
  check(rejected.canSend()&&rejected.client==rejected.initial&&rejected.parkTimeout==null,"Rejected park restores the existing connection");
  check(rejected.initial.writes.size()==2&&rejected.initial.writes.get(1).optBoolean("visible"),"Rejected park reapplies current foreground visibility");

  Harness timedOut=new Harness();timedOut.schedulePark();timedOut.parkTask.run();timedOut.parkTimeout.run();
  check(timedOut.client!=timedOut.initial&&!timedOut.parking,"A missing park response triggers one reconnect");

  Harness restored=new Harness();restored.client=null;restored.ready=false;restored.parked=true;
  restored.state.edit().putBoolean("enabled",true).putBoolean("parked",true).putBoolean("push-confirmed",true).putString("pin",OLD).putString("host","old.example").putInt("port",1234).commit();
  restored.disconnect();
  check(!restored.state.getBoolean("enabled",true)&&restored.disableScheduled&&PushRevocations.hasWork(restored,""),"Explicit disconnect after recreation schedules PC push cleanup");
  Harness unpaired=new Harness();unpaired.client=null;unpaired.ready=false;unpaired.disconnect();
  check(!unpaired.disableScheduled,"A connection that never negotiated push creates no push cleanup");
  PushRevocations.Work previous=PushRevocations.claim(restored,"");
  check(previous!=null&&previous.host.equals("old.example")&&previous.port==1234&&previous.pin.equals(OLD),"Push revocation retains the retired PC's exact authenticated endpoint");
  SecureClient newConnection=new SecureClient();restored.client=newConnection;
  restored.state.edit().putBoolean("enabled",true).putString("pin",NEW).putString("host","new.example").commit();
  PushRegistrationJob job=PushRegistrationJob.current=new PushRegistrationJob();job.revocation=previous;
  PushRegistrationJob.connectionStarting(restored,NEW);
  check(!job.finished&&!newConnection.closed&&PushRevocations.contains(restored,previous),"A new pairing preserves an active revocation for a different PC");
  PushRevocations.complete(restored,previous);
  check(restored.state.getString("pin","").equals(NEW)&&restored.state.getBoolean("enabled",false)&&!PushRevocations.hasWork(restored,NEW),"Older cleanup cannot alter the new registration");
  restored.state.edit().putString("pin",OLD).putString("host","old.example").commit();
  PushRevocations.enqueue(restored,restored.state);job.revocation=PushRevocations.claim(restored,"");
  PushRegistrationJob.connectionStarting(restored,OLD);
  check(job.finished&&!PushRevocations.hasWork(restored,""),"Reconnecting the same PC cancels only its older cleanup");
  PushRevocations.enqueue(restored,restored.state);
  int attempts=0;while(PushRevocations.claim(restored,NEW)!=null&&++attempts<10){}
  check(attempts==5&&!PushRevocations.hasWork(restored,NEW),"Push cleanup attempts are bounded");
 }
 static void check(boolean result,String label){NotificationReplyJvm.check(result,label);}

 // Only transport, timers, and Android OS surfaces are replaced.
 static final class Harness extends Context {
  static final int CONNECTION_ID=7001, STOP_FOREGROUND_REMOVE=1;
  final Handler ui=new Handler();
  final android.app.job.JobScheduler scheduler=new android.app.job.JobScheduler();
  final SharedPreferences state=getSharedPreferences("reply-state",0);
  final MainActivityView viewer=new MainActivityView();
  boolean terminalCapture=true;
  final Updates updates=new Updates();
  final Work messageSend=new Work();
  final SentEchoes sentMessages=new SentEchoes();
  final RequestCompletions requestCompletions=new RequestCompletions("{}");
  final Events events=new Events();
  final Map<String,JSONObject> conversations=new HashMap<>();
  final Set<String> watched=new HashSet<>();
  final SecureClient initial=new SecureClient();
  SecureClient client=initial;
  SecureClient.Listener observer;
  Runnable retry,parkTask,parkTimeout,replyConnectTimeout;
  Object pendingReply;
  boolean enabled=true,ready=true,pushReady=true,eventMode,parking,parked,disableScheduled;
  String host="",pin="",token="",selectedId="",pendingCreate="",pendingClose="";
  int port;
  JSONObject readyMessage=MainActivity.obj("type","ready"), windowsMessage,lastFrame;
  SharedPreferences push(){return getSharedPreferences("push-state",0);}
  @Override public <T>T getSystemService(Class<T> type){return type==android.app.job.JobScheduler.class?type.cast(scheduler):super.getSystemService(type);}
  void inbound(JSONObject j){String type=j.optString("type");/* PARK_REPLY */}
  void connect(){if(client!=null)client.close();client=new SecureClient();ready=false;parking=false;cancelParkTimeout();}
  boolean transferring(){return false;}
  void save(){}
  void stopSelf(){}
  void stopForeground(int flags){}
  void startForeground(int id,int notification,int type){}
  int connectionNotification(){return 0;}
  void cancelRequestTimers(){}
  void resumePendingReply(){pendingReply=null;}
  /* PRODUCTION_LIFECYCLE */
 }
 static final class MainActivityView {boolean resumed;}
 static final class Updates {boolean installing;void tick(){}void disconnected(){}}
 static final class Work {void fail(String reason){}void disconnected(){}}
 static final class Events {String epoch="fixture";long sequence=3;}
 static final class Handler {void removeCallbacks(Runnable r){}void postDelayed(Runnable r,long delay){}}
 static final class ConnectionTile {static void refresh(){}}
 static final class ServiceInfo {static final int FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE=1;}
 static final class PushRegistrationJob {
  static final int ID=7011;
  static PushRegistrationJob current;
  PushRevocations.Work revocation;
  boolean finished;
  void finish(boolean more){finished=true;current=null;}
  static void schedule(Context context){
   Harness service=(Harness)context;
   String active=service.state.getBoolean("enabled",false)?service.state.getString("pin",""):"";
   service.disableScheduled=PushRevocations.hasWork(context,active);
  }
  /* CONNECTION_STARTING */
 }
 static final class SecureClient {
  final List<JSONObject> writes=new ArrayList<>();
  boolean closed;
  void send(JSONObject packet){writes.add(packet);}
  void sendAndClose(JSONObject packet){send(packet);close();}
  void close(){closed=true;}
  interface Listener{void ended(String reason);void json(JSONObject packet);}
 }
}
