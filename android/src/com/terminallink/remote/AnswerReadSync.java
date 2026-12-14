package com.terminallink.remote;

import org.json.*;
import java.util.*;

/** Durable outbound receipts for one paired PC. A view or TLS reconnect does not own them. */
final class AnswerReadSync {
 static final int BATCH=32, OUTBOX_LIMIT=1024;
 static final long RETRY_MS=5000;
 static final class Mark {
  final long sequence;
  final String digest;
  private Mark(long sequence,String digest){this.sequence=sequence;this.digest=digest;}
  static Mark read(JSONObject value){return value==null?null:of(value.optLong("sequence"),value.optString("digest"));}
  static Mark of(long sequence,String digest){
   String exact=validateDigest(digest);
   return sequence>0&&!exact.isEmpty()?new Mark(sequence,exact):null;
  }
  JSONObject json(){return MainActivity.obj("sequence",sequence,"digest",digest);}
  String key(String thread){return thread+":"+sequence+":"+digest;}
 }
 static String validateDigest(String digest){
  if(digest==null||digest.length()!=64)return "";
  for(int i=0;i<digest.length();i++){
   char c=digest.charAt(i);
   if(!((c>='0'&&c<='9')||(c>='a'&&c<='f')||(c>='A'&&c<='F')))return "";
  }
  return digest.toLowerCase(Locale.ROOT);
 }
 static boolean finalAnswer(JSONObject value){
  if(value==null||!value.optString("role").equals("assistant")||value.optLong("sequence")<=0)return false;
  String phase=value.optString("phase");
  return phase.equals("final")||phase.equals("final_answer");
 }
 static String messageDigest(JSONObject answer,JSONObject digests,boolean full){
  if(!finalAnswer(answer))return "";
  if(full){String text=answer.optString("text");return text.isEmpty()?"":RequestTracker.digest(text).toLowerCase(Locale.ROOT);}
  return digests==null?"":validateDigest(digests.optString(Long.toString(answer.optLong("sequence"))));
 }

 private static final class Pending {
  final String threadKey;
  final Mark mark;
  String sentTo="";
  long sentAt;
  Pending(String threadKey,Mark mark){this.threadKey=threadKey;this.mark=mark;}
 }
 private final LinkService service;
 private final Map<String,Pending> outbox=new LinkedHashMap<>();
 private String pc="";
 private boolean negotiated;
 AnswerReadSync(LinkService service){this.service=service;}
 private static boolean validId(String id){return id!=null&&!id.isEmpty()&&id.length()<=256;}
 private String key(){return "outbox:"+RequestTracker.digest(pc);}
 void connectionChanged(){
  load();
  for(Pending pending:outbox.values()){pending.sentTo="";pending.sentAt=0;}
 }
 void ready(boolean supported){load();negotiated=supported;}
 boolean enabled(){return negotiated&&pc.equals(service.pin);}
 private void load(){
  if(pc.equals(service.pin))return;
  pc=service.pin;outbox.clear();negotiated=false;
  if(pc.isEmpty())return;
  String saved=service.getSharedPreferences("shared-answer-outbox",0).getString(key(),"[]");
  try{
   JSONArray items=new JSONArray(saved);
   for(int i=0;i<items.length()&&outbox.size()<OUTBOX_LIMIT;i++){
    JSONObject item=items.optJSONObject(i);Mark mark=Mark.read(item);
    String threadKey=item==null?"":validateDigest(item.optString("threadKey"));
    if(mark!=null&&!threadKey.isEmpty())outbox.put(mark.key(threadKey),new Pending(threadKey,mark));
   }
  }catch(JSONException ignored){}
 }
 private void save(){
  JSONArray items=new JSONArray();
  for(Pending pending:outbox.values())items.put(MainActivity.obj("threadKey",pending.threadKey,"sequence",pending.mark.sequence,"digest",pending.mark.digest));
  service.getSharedPreferences("shared-answer-outbox",0).edit().putString(key(),items.toString()).apply();
 }
 void viewed(String id,String thread,Map<Long,String> answers){
  if(!enabled()||!validId(id)||!validId(thread)||answers.isEmpty())return;
  String threadKey=threadKey(thread);
  boolean changed=false;
  Set<String> verified=new HashSet<>();
  for(Map.Entry<Long,String> answer:answers.entrySet()){
   Mark mark=Mark.of(answer.getKey(),answer.getValue());
   if(mark==null||AnswerReceipts.containsShared(service,pc,thread,mark.sequence,mark.digest))continue;
   String key=mark.key(threadKey);
   verified.add(key);
   if(!outbox.containsKey(key)){outbox.put(key,new Pending(threadKey,mark));changed=true;}
  }
  while(outbox.size()>OUTBOX_LIMIT)outbox.remove(outbox.keySet().iterator().next());
  if(changed)save();
  send(id,thread,verified);
 }
 void observed(String id,JSONObject conversation){
  if(!enabled()||outbox.isEmpty()||!validId(id)||!ConversationStatus.available(conversation))return;
  String thread=conversation.optString("id"),threadKey=threadKey(thread);
  Set<Long> sequences=new HashSet<>();
  for(Pending pending:outbox.values())if(pending.threadKey.equals(threadKey))sequences.add(pending.mark.sequence);
  if(sequences.isEmpty())return;
  Set<String> verified=new HashSet<>();
  JSONArray messages=conversation.optJSONArray("messages");
  for(int i=0;i<messages.length();i++){
   JSONObject message=messages.optJSONObject(i);
   if(!finalAnswer(message)||!sequences.contains(message.optLong("sequence")))continue;
   Mark mark=Mark.of(message.optLong("sequence"),messageDigest(message,null,true));
   if(mark!=null)verified.add(mark.key(threadKey));
  }
  send(id,thread,verified);
 }
 private static String threadKey(String thread){return RequestTracker.digest(thread).toLowerCase(Locale.ROOT);}
 private void send(String id,String thread,Set<String> verified){
  if(!service.canSend()||verified.isEmpty())return;
  long now=System.currentTimeMillis();
  JSONArray batch=new JSONArray();boolean confirmed=false;
  for(String key:verified){
   Pending pending=outbox.get(key);
   if(pending==null)continue;
   if(AnswerReceipts.containsShared(service,pc,thread,pending.mark.sequence,pending.mark.digest)){outbox.remove(key);confirmed=true;continue;}
   if(id.equals(pending.sentTo)&&now>=pending.sentAt&&now-pending.sentAt<RETRY_MS)continue;
   pending.sentTo=id;pending.sentAt=now;batch.put(pending.mark.json());
   if(batch.length()==BATCH){submit(id,thread,batch);batch=new JSONArray();}
  }
  if(confirmed)save();
  if(batch.length()>0)submit(id,thread,batch);
 }
 private void submit(String id,String thread,JSONArray answers){service.send(MainActivity.obj("op","answerRead","id",id,"thread",thread,"answers",answers));}
 void acknowledged(JSONObject packet){
  if(!enabled())return;
  String id=packet.optString("id"),thread=packet.optString("thread");JSONArray answers=packet.optJSONArray("answers");
  if(!validId(id)||!validId(thread)||answers==null||answers.length()>BATCH)return;
  String threadKey=threadKey(thread);
  List<Mark> matched=new ArrayList<>();
  for(int i=0;i<answers.length();i++){
   Mark mark=Mark.read(answers.optJSONObject(i));if(mark==null)continue;
   String key=mark.key(threadKey);Pending pending=outbox.get(key);
   if(pending!=null&&id.equals(pending.sentTo))matched.add(mark);
  }
  AnswerReceipts.share(service,pc,thread,matched);
  boolean changed=false;
  for(Mark mark:matched)if(AnswerReceipts.containsShared(service,pc,thread,mark.sequence,mark.digest)&&outbox.remove(mark.key(threadKey))!=null)changed=true;
  if(changed)save();
 }
 void received(String thread,JSONObject receipt){
  if(!validId(thread))return;
  Mark mark=Mark.read(receipt);if(mark==null)return;
  load();AnswerReceipts.share(service,pc,thread,mark);
  if(AnswerReceipts.containsShared(service,pc,thread,mark.sequence,mark.digest)&&outbox.remove(mark.key(threadKey(thread)))!=null)save();
 }
}
