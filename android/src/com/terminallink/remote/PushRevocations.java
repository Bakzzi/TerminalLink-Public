package com.terminallink.remote;

import android.content.Context;
import android.content.SharedPreferences;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

// Keep a previous pairing's authenticated push cleanup independent of the current pairing.
final class PushRevocations {
 private static final String KEY="push-revocations-v1";
 private static final int MAX_PCS=4, MAX_ATTEMPTS=5;
 private static final long LIFETIME_MS=7L*24*60*60*1000;

 static final class Work {
  final String id,host,pin;
  final int port;
  final long expires;
  int attempts;
  Work(String id,String host,int port,String pin,long expires,int attempts){
   this.id=id;this.host=host;this.port=port;this.pin=pin;this.expires=expires;this.attempts=attempts;
  }
  boolean valid(){
   return id.matches("[a-f0-9-]{36}")&&!host.isEmpty()&&host.length()<=253&&port>=1&&port<=65535&&pin.matches("[A-F0-9]{64}")&&attempts>=0&&attempts<=MAX_ATTEMPTS;
  }
  JSONObject json(){return MainActivity.obj("id",id,"host",host,"port",port,"pin",pin,"expires",expires,"attempts",attempts);}
 }
 static SharedPreferences prefs(Context c){return c.getSharedPreferences("push-state",Context.MODE_PRIVATE);}

 static boolean enqueue(Context c,SharedPreferences state){
  Work next=new Work(UUID.randomUUID().toString(),state.getString("host",""),state.getInt("port",BuildConfig.DEFAULT_PORT),state.getString("pin",""),
   System.currentTimeMillis()+LIFETIME_MS,0);
  if(!next.valid())return false;
  List<Work> all=load(c);all.removeIf(w->w.pin.equals(next.pin));all.add(next);
  while(all.size()>MAX_PCS)all.remove(0);
  return save(c,all);
 }
 static void migrate(Context c,SharedPreferences state){
  if(!state.getBoolean("enabled",false)&&prefs(c).getBoolean("disablePending",false)&&enqueue(c,state))
   prefs(c).edit().remove("disablePending").apply();
 }
 static boolean hasWork(Context c,String currentPin){
  for(Work work:load(c))if(work.attempts<MAX_ATTEMPTS&&!work.pin.equals(currentPin))return true;
  return false;
 }
 static Work claim(Context c,String currentPin){
  List<Work> all=load(c);
  for(Work work:all)if(work.attempts<MAX_ATTEMPTS&&!work.pin.equals(currentPin)){
   work.attempts++;
   return save(c,all)?work:null;
  }
  return null;
 }
 static boolean contains(Context c,Work target){
  for(Work work:load(c))if(work.id.equals(target.id))return true;
  return false;
 }
 static void complete(Context c,Work target){
  List<Work> all=load(c);if(all.removeIf(w->w.id.equals(target.id)))save(c,all);
 }
 static void cancelFor(Context c,String pin){
  List<Work> all=load(c);if(all.removeIf(w->w.pin.equals(pin)))save(c,all);
 }
 private static List<Work> load(Context c){
  List<Work> jobs=new ArrayList<>();long now=System.currentTimeMillis();
  try{
   JSONArray saved=new JSONArray(prefs(c).getString(KEY,"[]"));
   for(int i=0;i<saved.length()&&jobs.size()<MAX_PCS;i++){
    JSONObject value=saved.optJSONObject(i);if(value==null)continue;
    Work work=new Work(value.optString("id"),value.optString("host"),value.optInt("port"),value.optString("pin"),value.optLong("expires"),value.optInt("attempts",-1));
    if(work.valid()&&work.expires>now&&work.expires<=now+LIFETIME_MS)jobs.add(work);
   }
  }catch(JSONException ignored){}
  return jobs;
 }
 private static boolean save(Context c,List<Work> work){
  JSONArray value=new JSONArray();for(Work item:work)value.put(item.json());
  return prefs(c).edit().putString(KEY,value.toString()).commit();
 }
}
