package com.terminallink.remote;
import android.content.*;
import org.json.*;
import java.util.*;

// Small, device-local final-answer watermarks. No transcript, title or raw identity is saved.
// Receipts are shared with notifications; receipt pruning must not resurrect an old tab dot.
final class UnreadAnswers {
 static SharedPreferences store(Context c){return c.getSharedPreferences("unread-answers",0);}
 static String prefix(String pc){return RequestTracker.digest(pc)+":";}
 static synchronized void observe(Context c,String pc,String session,JSONObject conversation){
  observe(c,pc,session,conversation,null,false);
 }
 static synchronized void observe(Context c,String pc,String session,JSONObject conversation,JSONObject digests,boolean full){
  if(!ConversationStatus.available(conversation))return;
  long latest=0;JSONObject answer=null;JSONArray messages=conversation.optJSONArray("messages");
  for(int i=0;i<messages.length();i++){JSONObject m=messages.optJSONObject(i);
   if(AnswerReadSync.finalAnswer(m)&&m.optLong("sequence")>latest&&!m.optString("text").trim().isEmpty()){answer=m;latest=m.optLong("sequence");}}
  String digest=AnswerReadSync.messageDigest(answer,digests,full);
  JSONObject historyLatest=conversation.optJSONObject("historyLatestAnswer");
  if(full&&historyLatest!=null&&historyLatest.optLong("sequence")>latest){
   latest=historyLatest.optLong("sequence");digest=AnswerReadSync.validateDigest(historyLatest.optString("digest"));
  }
  note(c,pc,session,conversation.optString("id"),latest,digest,full);
 }
 static synchronized void note(Context c,String pc,String session,String thread,long sequence){
  note(c,pc,session,thread,sequence,"",false);
 }
 static synchronized void note(Context c,String pc,String session,String thread,long sequence,String digest,boolean full){
  if(pc.isEmpty()||session.isEmpty()||thread.isEmpty())return;
  SharedPreferences p=store(c);String scope=prefix(pc),key=scope+"session:"+RequestTracker.digest(session),t=RequestTracker.digest(thread);
  SharedPreferences.Editor edit=p.edit();boolean changed=false;
  if(!t.equals(p.getString(key,""))){edit.putString(key,t);changed=true;}
  String latest=scope+"latest:"+t,read=scope+"read:"+t,digestKey=scope+"digest:"+t,fullKey=scope+"full-digest:"+t;
  long previous=p.getLong(latest,0);String priorDigest=p.getString(digestKey,"");
  if(sequence>previous){edit.putLong(latest,sequence).putString(scope+"tag:"+t,AnswerReceipts.tag(thread,sequence));changed=true;}
  if(sequence>previous||sequence==previous&&!digest.isEmpty()&&(full||!p.getBoolean(fullKey,false))){
   if(!priorDigest.equals(digest)||p.getBoolean(fullKey,false)!=full){
    edit.putString(digestKey,digest).putBoolean(fullKey,full);changed=true;
   }
   priorDigest=digest;
  }
  if(sequence>0&&sequence>=previous&&!priorDigest.isEmpty()&&AnswerReceipts.containsExact(c,pc,thread,sequence,priorDigest))
   changed=rememberExact(p,edit,scope,t,sequence,priorDigest)||changed;
  if(sequence>p.getLong(read,0)&&AnswerReceipts.contains(c,pc,thread,sequence)){edit.putLong(read,sequence);changed=true;}
  if(changed)edit.apply();
 }
 static synchronized boolean has(Context c,String pc,String session){
  if(pc.isEmpty()||session.isEmpty())return false;SharedPreferences p=store(c);String scope=prefix(pc),t=p.getString(scope+"session:"+RequestTracker.digest(session),"");
  long latest=p.getLong(scope+"latest:"+t,0);
  String digest=p.getString(scope+"digest:"+t,"");
  boolean readExactly=latest==p.getLong(scope+"exact-sequence:"+t,0)&&digest.equals(p.getString(scope+"exact-digest:"+t,""));
  return !t.isEmpty()&&latest>p.getLong(scope+"read:"+t,0)&&!readExactly;
 }
 static synchronized void exactRead(Context c,String pc,String thread,long sequence,String digest){
  SharedPreferences p=store(c);String scope=prefix(pc),t=RequestTracker.digest(thread);
  if(sequence!=p.getLong(scope+"latest:"+t,0)||!digest.equals(p.getString(scope+"digest:"+t,"")))return;
  SharedPreferences.Editor edit=p.edit();
  if(rememberExact(p,edit,scope,t,sequence,digest))edit.apply();
 }
 private static boolean rememberExact(SharedPreferences p,SharedPreferences.Editor edit,String scope,String t,long sequence,String digest){
  if(sequence==p.getLong(scope+"exact-sequence:"+t,0)&&digest.equals(p.getString(scope+"exact-digest:"+t,"")))return false;
  edit.putLong(scope+"exact-sequence:"+t,sequence).putString(scope+"exact-digest:"+t,digest);return true;
 }
 static synchronized void read(Context c,String pc,Collection<String> tags){
  if(pc.isEmpty()||tags.isEmpty())return;SharedPreferences p=store(c);String scope=prefix(pc),start=scope+"tag:";SharedPreferences.Editor edit=p.edit();boolean changed=false;
  for(Map.Entry<String,?> entry:p.getAll().entrySet())if(entry.getKey().startsWith(start)&&tags.contains(entry.getValue())){
   String t=entry.getKey().substring(start.length());long latest=p.getLong(scope+"latest:"+t,0);
   if(latest>p.getLong(scope+"read:"+t,0)){edit.putLong(scope+"read:"+t,latest);changed=true;}
  }
  if(changed)edit.apply();
 }
 static synchronized void replied(Context c,String pc,String thread,long sequence){
  if(pc.isEmpty()||thread.isEmpty()||sequence<=0)return;SharedPreferences p=store(c);String scope=prefix(pc),t=RequestTracker.digest(thread);
  // User-message sequence is exclusive: a subsequent answer must still become unread.
  long read=sequence-1;if(read>p.getLong(scope+"read:"+t,0))p.edit().putLong(scope+"read:"+t,read).apply();
 }
}
