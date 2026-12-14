package com.terminallink.remote;

import java.text.SimpleDateFormat;
import java.util.*;
import org.json.*;

// Pending labels belong to one tab/thread and are never command authority.
// A bare acknowledgement does not identify the actual setting chosen by Codex.
final class CodexPanel {
 final String id,thread;
 final boolean supported;
 final Map<String,List<String>> models=new LinkedHashMap<>();
 String model="",effort="",request="",command="";
 JSONObject weekly,primary;
 boolean received,verifiedSetting;
 private String pendingModel="",pendingEffort="";
 boolean settingPending(){return !pendingModel.isEmpty()||!pendingEffort.isEmpty();}
 String displayModel(){return pendingModel.isEmpty()?model:pendingModel;}
 String displayEffort(){return settingPending()?(pendingEffort.isEmpty()?"자동":pendingEffort):effort;}
 void cancelCommand(){command="";pendingModel=pendingEffort="";}

 CodexPanel(String id,String thread,boolean supported){this.id=id;this.thread=thread;this.supported=supported;}
 static boolean addressable(JSONObject data){
  return (ConversationStatus.available(data)&&!data.optString("id").isEmpty())||
   (ConversationStatus.starting(data)&&data.optString("readState").equals("empty"));
 }
 JSONObject poll(){
  if(!supported||id.isEmpty()||thread.isEmpty()||settingPending())return null;
  request=UUID.randomUUID().toString();
  return MainActivity.obj("op","codexPanel","request",request,"id",id);
 }
 static boolean validModel(String name){return name.matches("[a-zA-Z0-9][a-zA-Z0-9._-]{0,95}");}
 static boolean validEffort(String level){return level.matches("none|minimal|low|medium|high|xhigh|ultra|max|persistent");}
 void fallback(JSONObject conversation){
  if(received||settingPending()||!addressable(conversation)||!thread.equals(conversation.optString("id")))return;
  String name=conversation.optString("model",""),level=conversation.optString("reasoningEffort","");
  model=validModel(name)?name:"";effort=!model.isEmpty()&&validEffort(level)?level:"";
  weekly=conversation.optJSONObject("weeklyUsage");
 }
 boolean receive(JSONObject response){
  if(!response.optString("type").equals("codexPanel")||!response.optBoolean("ok")||
     !thread.equals(response.optString("thread"))||request.isEmpty()||
     !request.equals(response.optString("request"))||!id.equals(response.optString("id")))return false;
  request="";received=true;
  String name=response.optString("model",""),level=response.optString("effort","");
  model=validModel(name)?name:"";effort=validEffort(level)?level:"";
  weekly=response.optJSONObject("weekly");primary=response.optJSONObject("primary");
  models.clear();
  JSONArray list=response.optJSONArray("models");
  if(list!=null)for(int i=0;i<list.length();i++){
   JSONObject item=list.optJSONObject(i);if(item==null)continue;
   String slug=item.optString("slug","");
   if(!validModel(slug)||models.containsKey(slug))continue;
   List<String> options=new ArrayList<>();
   JSONArray levels=item.optJSONArray("efforts");
   if(levels!=null)for(int j=0;j<levels.length();j++){
    String value=levels.optString(j);
    if(validEffort(value)&&!options.contains(value))options.add(value);
   }
   models.put(slug,options);
  }
  return true;
 }
 List<String> efforts(){return models.getOrDefault(model,Collections.emptyList());}
 boolean allowed(String text,boolean confirmed){
  switch(text){
   case "/model":case "/status":case "/help":case "/diff":case "/resume":return true;
   case "/compact":return confirmed;
  }
  if(text.startsWith("/model --reasoning="))return efforts().contains(text.substring("/model --reasoning=".length()));
  return text.startsWith("/model ")&&models.containsKey(text.substring("/model ".length()));
 }
 JSONObject command(String text,boolean confirmed){
  if(!supported||id.isEmpty()||thread.isEmpty()||!command.isEmpty()||!allowed(text,confirmed))return null;
  // Keep the current level on model changes when both models support it.
  if(text.startsWith("/model ")&&!text.startsWith("/model --")&&
     models.get(text.substring("/model ".length())).contains(effort))text+=" --reasoning="+effort;
  verifiedSetting=false;
  if(text.startsWith("/model ")){
   request=""; // A panel request already in flight predates this choice.
   String[] args=text.substring(7).split(" ");
   pendingModel=args[0].startsWith("--")?"":args[0];
   String last=args[args.length-1];
   pendingEffort=last.startsWith("--reasoning=")?last.substring(12):"";
  }
  command=UUID.randomUUID().toString();
  return MainActivity.obj("op","codexCommand","request",command,"id",id,"thread",thread,"text",text);
 }
 boolean result(JSONObject response){
  if(!response.optString("type").equals("codexCommand")||command.isEmpty()||
    !id.equals(response.optString("id"))||!command.equals(response.optString("request")))return false;
  if(response.has("thread")&&!thread.equals(response.optString("thread")))return false;
  if(settingPending()&&response.optBoolean("ok")&&thread.equals(response.optString("thread"))){
   String name=response.optString("model",""),level=response.optString("effort","");
   if(validModel(name)&&validEffort(level)&&(pendingModel.isEmpty()||pendingModel.equals(name))&&
      (pendingEffort.isEmpty()||pendingEffort.equals(level))){
    model=name;effort=level;received=true;verifiedSetting=true;
   }
  }
  cancelCommand();return true;
 }
 static String percent(JSONObject data,long now){
  if(data==null)return "--%";
  double used=data.optDouble("usedPercent",-1);
  long reset=data.optLong("resetsAt"),observed=data.optLong("observedAt");
  if(!(used>=0&&used<=100)||reset<=now||reset<=observed||reset>253402300799L||observed<=0||observed>now+300)return "--%";
  return Math.round(used)+"%";
 }
 static String usage(String title,JSONObject data,long now){
  String value=percent(data,now);
  if(value.equals("--%"))return title+"  ·  사용량 확인 대기 중";
  SimpleDateFormat local=new SimpleDateFormat("MM월 dd일 HH:mm",Locale.KOREA);
  return title+"  ·  "+value+" 사용\n초기화  "+local.format(new Date(data.optLong("resetsAt")*1000))+
   "\n확인 시각  "+local.format(new Date(data.optLong("observedAt")*1000));
 }
 String status(long now){
  return usage("주간",weekly,now)+"\n\n"+usage("5시간",primary,now)+
   "\n\n모델  "+(displayModel().isEmpty()?"확인 중":displayModel())+"\n추론  "+(displayEffort().isEmpty()?"확인 중":displayEffort())+
   (settingPending()?" · 적용 중":"")+
   "\n\n휴대폰 시간 기준"+(supported?"":" · 자세한 정보를 보려면 PC 연결 프로그램을 업데이트하세요.");
 }
}
