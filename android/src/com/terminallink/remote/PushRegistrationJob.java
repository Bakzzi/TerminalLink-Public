package com.terminallink.remote;
import android.app.job.*;
import android.content.*;
import android.os.*;
import android.util.Base64;
import java.util.*;
import org.json.*;

// Runs on token rotation or to finish a disconnect. No periodic job or permanent socket.
public final class PushRegistrationJob extends JobService {
 static final int ID=7011;static PushRegistrationJob current;
 final Handler ui=new Handler(Looper.getMainLooper());SecureClient client;JobParameters job;Runnable timeout;String pin="";
 PushRevocations.Work revocation;
 static SharedPreferences connection(Context c){return c.getSharedPreferences("reply-state",MODE_PRIVATE);}
 static String activePin(SharedPreferences state){return state.getBoolean("enabled",false)?state.getString("pin",""):"";}
 static void schedule(Context c){
  SharedPreferences state=connection(c);PushRevocations.migrate(c,state);
  if(!state.getBoolean("enabled",false)&&!PushRevocations.hasWork(c,""))return;
  JobScheduler scheduler=c.getSystemService(JobScheduler.class);
  if(current==null&&scheduler.getPendingJob(ID)==null)
   scheduler.schedule(new JobInfo.Builder(ID,new ComponentName(c,PushRegistrationJob.class)).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setMinimumLatency(1000).setBackoffCriteria(30000,JobInfo.BACKOFF_POLICY_EXPONENTIAL).build());
 }
 static void connectionStarting(Context c,String pin){
  PushRevocations.cancelFor(c,pin);
  boolean more=PushRevocations.hasWork(c,pin);
  if(current!=null){
   if(current.revocation!=null&&!current.revocation.pin.equals(pin))return;
   current.finish(more);
  }
  if(!more)c.getSystemService(JobScheduler.class).cancel(ID);
  else schedule(c);
 }
 @Override public boolean onStartJob(JobParameters p){
  SharedPreferences state=connection(this);PushRevocations.migrate(this,state);
  PushRevocations.Work target=PushRevocations.claim(this,activePin(state));
  if(target==null){
   if(!state.getBoolean("enabled",false))return false;
   LinkService live=LinkService.current;
   if(live!=null&&live.client!=null){
    if(live.canSend()){live.pushRegistering=false;PushClient.register(live);}
    return false;
   }
  }
  job=p;current=this;revocation=target;pin=target==null?state.getString("pin",""):target.pin;
  String expectedPin=pin;
  String host=target==null?state.getString("host",""):target.host;
  int port=target==null?state.getInt("port",BuildConfig.DEFAULT_PORT):target.port;
  final SecureClient[] expected=new SecureClient[1];
  expected[0]=new SecureClient(host,port,expectedPin,"",new SecureClient.Listener(){
   public void frame(byte[] b){}
   public void ended(String s){ui.post(()->{if(client==expected[0])finish(target==null||PushRevocations.hasWork(PushRegistrationJob.this,activePin(state)));});}
   public void json(JSONObject j){ui.post(()->{
    if(client!=expected[0])return;
    if(target!=null){
     String active=activePin(state);
     if(expectedPin.equals(active)||!PushRevocations.contains(PushRegistrationJob.this,target)){
      finish(PushRevocations.hasWork(PushRegistrationJob.this,active));return;
     }
     if(j.optString("type").equals("ready"))client.send(MainActivity.obj("op","pushDisable"));
     else if(j.optString("type").equals("pushDisabled")){
      PushRevocations.complete(PushRegistrationJob.this,target);
      finish(PushRevocations.hasWork(PushRegistrationJob.this,active));
     }
     return;
    }
    if(!expectedPin.equals(activePin(state))){finish(PushRevocations.hasWork(PushRegistrationJob.this,activePin(state)));return;}
    if(j.optString("type").equals("ready"))try{
     if(j.optInt("push")!=1){finish(false);return;}
     byte[] key=PushCrypto.key(PushRegistrationJob.this,expectedPin,false);
     try{client.send(MainActivity.obj("op","pushRegister","token",getSharedPreferences("push-state",MODE_PRIVATE).getString("token",""),"platform","android","key",Base64.encodeToString(key,Base64.NO_WRAP)));}finally{Arrays.fill(key,(byte)0);}
    }catch(Exception e){finish(false);}
    else if(j.optString("type").equals("pushStatus")&&j.optBoolean("ready"))client.send(MainActivity.obj("op","park","epoch",state.getString("event-epoch",""),"after",state.getLong("event-sequence",0)));
    else if(j.optString("type").equals("parked"))finish(!j.optBoolean("ok"));
   });}
  });
  client=expected[0];timeout=()->{if(client==expected[0])finish(target==null||PushRevocations.hasWork(this,activePin(state)));};ui.postDelayed(timeout,25000);client.start();return true;
 }
 void finish(boolean retry){if(timeout!=null)ui.removeCallbacks(timeout);timeout=null;if(client!=null){client.close();client=null;}revocation=null;if(current==this)current=null;JobParameters p=job;job=null;if(p!=null)jobFinished(p,retry);}
 @Override public boolean onStopJob(JobParameters p){boolean again=revocation==null||PushRevocations.hasWork(this,activePin(connection(this)));job=null;finish(false);return again;}
}
