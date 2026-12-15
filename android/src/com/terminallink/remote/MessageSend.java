package com.terminallink.remote;
import org.json.*;import java.util.UUID;

final class MessageSend {
 final LinkService service;boolean busy;String request="",session="",thread="",text="",error="",ownerPin="",lastAccepted="";
 long after,draftVersion;Runnable timeout;boolean durable,checked,hideEcho,echoEligible;Object composerOwner;
 private String slashTab,slashThread;
 void noteInput(String tab,String thread,JSONObject action){
  boolean slash=action.optString("op").equals("text")&&action.optString("text").equals("/");
  slashTab=slash?tab:null;slashThread=slash?thread:null;
 }
 MessageSend(LinkService s){service=s;}
 boolean nativeSubmit(){return service.readyMessage!=null&&service.readyMessage.optInt("nativeMessageSubmit")==1;}
 boolean canCheck(){return service.readyMessage!=null&&service.readyMessage.optInt("messageDeliveryStatus")==1;}
 boolean awaiting(){return durable&&!request.isEmpty()&&ownerPin.equals(service.pin);}
 void forPc(String pc){
  slashTab=slashThread=null;
  cancel();busy=durable=checked=hideEcho=echoEligible=false;request=session=thread=text=error=lastAccepted="";composerOwner=null;ownerPin=pc;
  JSONObject saved=service.pendingMessage(pc);
  if(saved!=null){
   request=saved.optString("request");session=saved.optString("session");thread=saved.optString("thread");text=saved.optString("text");after=saved.optLong("after");
   echoEligible=saved.optBoolean("echoEligible");
   hideEcho=saved.optBoolean("hideEcho")||ChatCommands.standalone(text);
   durable=!request.isEmpty();if(durable)error="이전 메시지의 전송 결과를 확인해 주세요.";
  }
 }
 boolean startNew(String session,String identity,String text){return begin(session,identity,text,0,true);}
 boolean start(String session,String thread,String text,long after){return begin(session,thread,text,after,false);}
 boolean begin(String session,String thread,String text,long after,boolean first){
  if(busy||!service.canSend())return false;
  if(awaiting()){check();return false;}
  if(service.readyMessage==null||service.readyMessage.optInt("messageSubmit")!=1){error="PC 연결 프로그램을 0.9.39 이상으로 업데이트하세요.";changed();return false;}
  boolean legacyFirst=first&&!nativeSubmit();
  if(legacyFirst&&(service.readyMessage.optInt("startMessage")!=1||!thread.startsWith("start:")||thread.length()<=6)){error="새 대화를 시작하려면 PC 연결 프로그램을 0.9.42 이상으로 업데이트하세요.";changed();return false;}
  this.session=session;this.thread=thread;this.text=text;this.after=after;request=UUID.randomUUID().toString();ownerPin=service.pin;
  durable=!legacyFirst&&canCheck();checked=false;
  MainActivity viewer=service.viewer;
  // Keep the origin through reconnection. A raw write can finish after chat has opened.
  echoEligible=!first&&viewer!=null&&viewer.canEchoMessage(session,thread);
  // The terminal shortcut can send "/" separately. Its remaining input ("model")
  // isn't a chat receipt. A later real user message still comes from the record.
  hideEcho=ChatCommands.standalone(text)||session.equals(slashTab)&&thread.equals(slashThread)&&ChatCommands.standalone("/"+text);
  if(durable&&!service.savePendingMessage(ownerPin,MainActivity.obj("request",request,"session",session,"thread",thread,"text",text,"after",after,"hideEcho",hideEcho,"echoEligible",echoEligible))){
   request="";durable=false;error="전송 확인 정보를 저장하지 못했습니다.";changed();return false;
  }
  slashTab=slashThread=null;
  composerOwner=viewer==null?null:viewer.composeOwner;draftVersion=viewer==null?-1:viewer.composeRevision;
  startWaiting(60000);service.send(MainActivity.obj("op","notificationInput","kind",legacyFirst?"startMessage":"message",
   "identity",legacyFirst?thread.substring(6):"","request",request,"id",session,"thread",thread,"text",text));return true;
 }
 void startWaiting(long ms){
  cancel();error="";busy=true;String nonce=request;
  timeout=()->{if(request.equals(nonce)&&busy)fail("전송 결과를 확인하지 못했습니다. 터미널을 확인해 주세요.");};
  service.ui.postDelayed(timeout,ms);changed();
 }
 void check(){
  if(!awaiting()||busy||!service.canSend())return;
  if(!canCheck()){error="이 PC 연결 프로그램은 전송 결과 조회를 지원하지 않습니다.";checked=true;changed();return;}
  startWaiting(12000);service.send(MainActivity.obj("op","messageStatus","request",request));
 }
 void dismissResult(){
  if(!awaiting()||busy)return;
  if(!service.savePendingMessage(ownerPin,null)){error="전송 확인 정보를 갱신하지 못했습니다.";changed();return;}
  request="";durable=checked=false;composerOwner=null;error="작성한 글을 확인한 뒤 새로 보낼 수 있습니다.";changed();
 }
 boolean result(JSONObject result){
  if(request.isEmpty()||!request.equals(result.optString("request"))||!ownerPin.equals(service.pin))return false;
  MainActivity viewer=service.viewer;
  boolean pending=viewer!=null&&viewer.composeOwner==composerOwner&&viewer.composeRevision==draftVersion;
  cancel();busy=false;
  String delivery=result.optString("delivery");
  if(durable&&!result.optBoolean("ok")&&!delivery.equals("rejectedBeforeWrite")&&!delivery.equals("conflict")){
   checked=true;error=result.optString("message","전송 결과를 확인하지 못했습니다.");changed();return true;
  }
  if(durable)service.savePendingMessage(ownerPin,null);
  if(result.optBoolean("ok"))lastAccepted=request;
  request="";durable=checked=false;composerOwner=null;
  if(result.optBoolean("ok")){
   error="";
   if(echoEligible&&!hideEcho&&viewer!=null&&viewer.canEchoMessage(session,thread))service.sentMessages.add(session,thread,after,text,new String[0]);
   if(viewer!=null)viewer.sentMessage(session,thread,text,pending,hideEcho);
  }
  else error=result.optString("message","전송하지 못했습니다. 내용을 수정한 뒤 다시 보내세요.");
  changed();return true;
 }
 void fail(String why){slashTab=slashThread=null;if(!busy)return;cancel();busy=false;if(durable)checked=true;error=why;changed();}
 void cancel(){if(timeout!=null)service.ui.removeCallbacks(timeout);timeout=null;}
 void changed(){if(service.viewer!=null)service.viewer.refreshSendState();}
}
