package com.terminallink.remote;

import android.app.Notification;
import java.util.*;
import org.json.*;

final class AnswerReadSyncJvm {
 static void check(boolean condition,String label){if(!condition)throw new AssertionError(label);}
 static final String THREAD="verified-thread";
 static String digest(String text){return RequestTracker.digest(text).toLowerCase(Locale.ROOT);}
 static JSONObject answer(long sequence,String text){
  return MainActivity.obj("role","assistant","phase","final","sequence",sequence,"text",text);
 }
 static JSONObject chat(String thread,JSONObject... answers){
  return MainActivity.obj("id",thread,"source","record","messages",new JSONArray(Arrays.asList(answers)));
 }
 static JSONObject push(LinkService service,long sequence,String digest){
  return NotificationReplyJvm.push(service,"tab",THREAD,(int)sequence).put("digest",digest);
 }
 static JSONObject receipt(LinkService service,long sequence,String digest){
  return MainActivity.obj("kind","answerRead","pc",service.pin,"id","tab","thread",THREAD,"sequence",sequence,"digest",digest);
 }
 static Notification notice(LinkService service,long sequence){
  return NotificationReplyJvm.find(service,LinkService.ANSWER_ID,AnswerReceipts.tag(THREAD,sequence));
 }
 static LinkService service(){
  LinkService result=new LinkService();result.state.edit().putString("pin",result.pin).putBoolean("enabled",true).commit();
  return result;
 }
 static void run()throws Exception{
  LinkService.current=null;
  LinkService service=service();
  String first=digest("Complete answer 1"),second=digest("Complete answer 2");
  PushNotifications.show(service,push(service,1,first));
  PushNotifications.show(service,push(service,2,second));
  check(notice(service,1)!=null&&notice(service,2)!=null&&UnreadAnswers.has(service,service.pin,"tab"),"Push delivers two unread answers");
  PushNotifications.show(service,receipt(service,2,first));
  PushNotifications.show(service,receipt(service,2,second).put("pc","other-pc"));
  check(notice(service,2)!=null&&UnreadAnswers.has(service,service.pin,"tab"),"Unmatched body and another PC cannot read the answer");
  PushNotifications.show(service,receipt(service,2,second.toUpperCase(Locale.ROOT)));
  check(notice(service,1)!=null&&notice(service,2)==null&&!UnreadAnswers.has(service,service.pin,"tab"),"Exact receipt removes only its answer and latest dot");
  service.observe("tab","Tab",chat(THREAD,answer(2,"Corrected complete answer")));
  check(UnreadAnswers.has(service,service.pin,"tab"),"A corrected answer at the same sequence has its own identity");
  notice(service,1).extras.putString("tl-state","sending");
  PushNotifications.show(service,receipt(service,1,first));
  check(notice(service,1)!=null,"A pending notification reply keeps its acknowledgement surface");

  LinkService snapshot=service();String canonical="긴 답변"+"x".repeat(5000);
  String full=digest(canonical),preview="Displayed preview…";
  new EventStream(snapshot).apply(MainActivity.obj("type","replyEvent","id","tab","title","Tab","baselineSequence",0,
   "conversation",chat(THREAD,answer(3,preview)),"answerDigests",MainActivity.obj("3",full),
   "readAnswer",MainActivity.obj("sequence",3,"digest",full)));
  check(!UnreadAnswers.has(snapshot,snapshot.pin,"tab")&&notice(snapshot,3)==null,"Snapshot receipt applies before a truncated answer arrives");
  check(AnswerReadSync.messageDigest(answer(3,preview),null,false).isEmpty(),"Preview digest never derives from truncated display text");

  LinkService outbound=service();
  outbound.readVisibleAnswers("tab",THREAD,Collections.singletonMap(9L,first));
  check(outbound.sent.isEmpty(),"Old PC keeps local reads without a new wire operation");
  outbound.answerReads.ready(true);
  LinkedHashMap<Long,String> batch=new LinkedHashMap<>();
  for(long n=1;n<=35;n++)batch.put(n,first);
  outbound.answerReads.viewed("tab",THREAD,batch);
  check(outbound.sent.size()==2&&outbound.sent.get(0).getJSONArray("answers").length()==32&&outbound.sent.get(1).getJSONArray("answers").length()==3,"A verified view respects the wire batch limit");
  outbound.answerReads.viewed("tab",THREAD,batch);
  check(outbound.sent.size()==2,"Repeated visibility during the same connection is throttled");
  outbound.answerReads.acknowledged(MainActivity.obj("id","wrong-tab","thread",THREAD,"answers",new JSONArray().put(MainActivity.obj("sequence",1,"digest",first))));
  check(!AnswerReceipts.containsShared(outbound,outbound.pin,THREAD,1,first),"A different tab cannot acknowledge the in-flight receipt");
  outbound.answerReads.acknowledged(MainActivity.obj("id","tab","thread",THREAD,"answers",new JSONArray().put(MainActivity.obj("sequence",1,"digest",first))));
  check(AnswerReceipts.containsShared(outbound,outbound.pin,THREAD,1,first),"Only the accepted exact receipt is marked shared");
  outbound.sent.clear();
  AnswerReadSync resumed=new AnswerReadSync(outbound);resumed.connectionChanged();resumed.ready(true);
  check(outbound.sent.isEmpty(),"TLS ready alone never replays an unverified destination");
  resumed.observed("renamed-tab",chat("other-thread",answer(2,"Complete answer 1")));
  resumed.observed("renamed-tab",chat(THREAD,answer(2,"Different text")));
  check(outbound.sent.isEmpty(),"Reconnection cannot replay against another conversation or body");
  resumed.observed("renamed-tab",chat(THREAD,answer(1,"Complete answer 1"),answer(2,"Complete answer 1")));
  check(outbound.sent.size()==1&&outbound.sent.get(0).getString("id").equals("renamed-tab")&&outbound.sent.get(0).getJSONArray("answers").length()==1&&outbound.sent.get(0).getJSONArray("answers").getJSONObject(0).getLong("sequence")==2,"Stored receipt retries only on the verified matching record after reconnect");
 }
}
