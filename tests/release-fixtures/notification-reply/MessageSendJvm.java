package com.terminallink.remote;
import org.json.*;
public class MessageSendJvm {
 static void check(boolean b,String s){NotificationReplyJvm.check(b,s);}
 static JSONObject user(String text,long seq){return MainActivity.obj("role","user","text",text,"sequence",seq);}
 static void commandReceipts()throws Exception{
  LinkService s=new LinkService();MainActivity a=s.viewer=new MainActivity();
  a.selectedId="tab";a.terminal.thread="thread";
  s.readyMessage.put("messageSubmit",1).put("nativeMessageSubmit",1).put("messageDeliveryStatus",1);
  MessageSend send=s.messageSend;
  a.compose.setText("/model");
  check(send.start("tab","thread","/model",1)&&s.sent.size()==1&&s.sent.get(0).optString("text").equals("/model"),
    "A slash command reaches the normal writer unchanged, exactly once");
  send.result(MainActivity.obj("request",send.request,"ok",true));
  check(a.compose.getText().isEmpty()&&a.terminal.latestCalls==0&&s.sentMessages.pending.isEmpty(),
    "Successful command clears its draft without scrolling or leaving a phantom chat row");
  JSONObject slash=MainActivity.obj("op","text","text","/");
  send.noteInput("tab","thread",slash);
  send.start("tab","thread","model",1);String saved=send.request;
  send.fail("Disconnected");MessageSend restored=new MessageSend(s);restored.forPc(s.pin);
  restored.result(MainActivity.obj("request",saved,"ok",true));
  check(s.sentMessages.pending.isEmpty()&&a.terminal.latestCalls==0&&s.sent.size()==2,
    "A terminal shortcut suffix cannot become chat on reconnect and receipt recovery");
  restored.start("tab","thread","model",1);
  restored.result(MainActivity.obj("request",restored.request,"ok",true));
  check(s.sentMessages.pending.size()==1&&a.terminal.latestCalls==1,
    "The ordinary word model still appears immediately when typed in conversation mode");
  restored.noteInput("tab","thread",slash);
  restored.noteInput("tab","thread",MainActivity.obj("op","key","key","ESC"));
  restored.start("tab","thread","status",1);
  restored.result(MainActivity.obj("request",restored.request,"ok",true));
  restored.noteInput("other","thread",slash);
  restored.start("tab","thread","help",1);
  restored.result(MainActivity.obj("request",restored.request,"ok",true));
  check(s.sentMessages.pending.size()==3,"A cancelled slash or one on another tab cannot suppress ordinary words");
  a.terminal.conversationMode=false;
  restored.start("tab","thread","from the shell",1);String rawId=restored.request;
  restored.fail("Disconnected");a.terminal.conversationMode=true;
  restored=new MessageSend(s);restored.forPc(s.pin);restored.result(MainActivity.obj("request",rawId,"ok",true));
  check(s.sentMessages.pending.size()==3,"A recovered raw terminal acknowledgement cannot leak into a bound chat");
  a.terminal.readError="missing";
  restored.start("tab","thread","stale thread",1);a.terminal.readError="";
  restored.result(MainActivity.obj("request",restored.request,"ok",true));
  restored.start("tab","thread","old thread",1);a.terminal.thread="new";
  restored.result(MainActivity.obj("request",restored.request,"ok",true));a.terminal.thread="thread";
  check(s.sentMessages.pending.size()==3,"Both send time and acknowledgement must refer to the same readable record");
  a.compose.setText("/status");restored.start("tab","thread","/status",1);
  restored.result(MainActivity.obj("request",restored.request,"ok",false,"delivery","rejectedBeforeWrite","message","fixture failure"));
  check(a.compose.getText().equals("/status")&&restored.error.equals("fixture failure"),"A failed command preserves the draft and error");
 }
 static void run()throws Exception{
  commandReceipts();
  composeOwnershipAcrossTabs();
  SentEchoes echoes=new SentEchoes();JSONArray original=new JSONArray().put(user("Previous",1));
  echoes.add("tab","thread",1,"Repeated",new String[0]);echoes.add("tab","thread",1,"Repeated",new String[0]);
  check(echoes.project("tab","thread",original).length()==3&&original.length()==1,"Confirmed sends display immediately without mutating original records");
  original.put(user("Repeated",2));check(echoes.project("tab","thread",original).length()==3,"One record consumes only one identical send");
  check(echoes.project("tab","thread",original).length()==3,"Replayed frame cannot consume a second identical send");
  original.put(user("Repeated",3));check(echoes.project("tab","thread",original)==original,"Arriving originals remove echoes with no duplicate messages");
  echoes.add("tab","thread",1,"Repeated",new String[0]);check(echoes.project("tab","thread",original).length()==4,"Already matched originals cannot eat a later send");
  check(echoes.project("other","thread",original)==original,"Switching tabs does not show another tab's send");
  check(echoes.project("tab","new-thread",new JSONArray()).length()==0,"Changing conversation clears only the old conversation echo");
  SentEchoes batch=new SentEchoes();
  batch.add("s","t",5,"한글\n두 줄",new String[]{"one.jpg","two.png","three.heic","four.png"},4);
  long at=batch.pending.get(0).writtenAt;
  JSONArray log=new JSONArray().put(user("한글\n두 줄",6));
  check(batch.project("s","t",log,at).getJSONObject(0).optString("phase").equals("sent"),"Plain caption cannot confirm four images");
  check(batch.project("s","t",log,at+8000).getJSONObject(0).optString("phase").equals("unconfirmed"),"Write without Codex receipt ages into a visible recoverable message");
  String full="[Image #1] [Image #2] [Image #3] [Image #4] 한글\r\n두 줄";
  log.put(user(full,5)).put(user(full,-8)).put(MainActivity.obj("role","assistant","sequence",7,"text",full));
  check(batch.project("s","t",log).length()==5,"Old user, synthetic and assistant entries are not acknowledgements");
  log.put(user(full,8));check(batch.project("s","t",log)==log&&batch.pending.isEmpty(),"Late original confirms the input without resending");
  SentEchoes early=new SentEchoes();early.add("tab","thread",1,"Repeated",new String[0]);check(early.project("tab","thread",original)==original,"Original arriving before acknowledgement does not duplicate");
  LinkService s=new LinkService();s.viewer=new MainActivity();s.viewer.selectedId="tab";s.viewer.terminal.thread="thread";s.readyMessage.put("messageSubmit",1);MessageSend send=s.messageSend;
  check(send.start("tab","thread","Question",1)&&send.busy&&s.sent.size()==1,"Send enters pending state and uses acknowledged message protocol");
  check(!send.start("tab","thread","Duplicate",1)&&s.sent.size()==1,"Pending submit cannot send twice");
  String request=send.request;check(!send.result(MainActivity.obj("request","wrong","ok",true))&&send.busy,"Other request acknowledgements cannot unlock input");
  send.result(MainActivity.obj("request",request,"ok",false,"message","Synthetic failure"));check(!send.busy&&send.text.equals("Question")&&!send.error.isEmpty()&&s.sentMessages.project("tab","thread",new JSONArray()).length()==0,"Failure unlocks with draft retained and no false message");
  send.start("tab","thread","Edited question",1);request=send.request;send.result(MainActivity.obj("request",request,"ok",true));
  check(!send.busy&&s.viewer.confirmed==1&&s.sentMessages.project("tab","thread",new JSONArray()).length()==1,"Success unlocks and projects the confirmed message immediately");
  send.start("tab","thread","Unknown result",1);send.timeout.run();check(!send.busy&&send.text.equals("Unknown result")&&s.sent.size()==3,"Timeout unlocks the retained text without automatic resend");
  send.start("tab","thread","Disconnect",1);send.fail("Disconnected");check(!send.busy&&send.text.equals("Disconnect"),"Disconnect releases pending editor state without losing its text");
  JSONObject start=MainActivity.obj("id","start:console/native","source","start","readState","empty","messages",new JSONArray());
  check(ConversationStatus.starting(start)&&!ConversationStatus.available(start),"Fresh Codex is displayable but is never an original conversation");
  check(ConversationStatus.starting(new JSONObject(start.toString()).put("readState","pending")),"Waiting for the first original has a distinct state");
  check(!ConversationStatus.starting(new JSONObject(start.toString()).put("source","unavailable"))&&!ConversationStatus.starting(new JSONObject(start.toString()).put("messages",new JSONArray().put(user("old",1)))),"An unreadable or existing conversation cannot impersonate a fresh start");
  check(!send.startNew("fresh","start:console/native","First")&&!send.busy,"Older connectors cannot receive an unsupported first-message command");
  s.readyMessage.put("startMessage",1);int before=s.sent.size();
  check(send.startNew("fresh","start:console/native","First")&&send.busy&&s.sent.size()==before+1,"First message enters the same input-lock lifecycle");
  JSONObject command=s.sent.get(s.sent.size()-1);
  check(command.optString("kind").equals("startMessage")&&command.optString("identity").equals("console/native")&&command.optString("id").equals("fresh"),"First message carries the selected native identity, not a fabricated original thread");
  check(!send.startNew("fresh","start:console/native","Duplicate")&&s.sent.size()==before+1,"Pending first message cannot submit twice");
  send.result(MainActivity.obj("request",send.request,"ok",true));
  check(!send.busy&&s.sentMessages.project("fresh","start:console/native",new JSONArray()).length()==0,"A first terminal write cannot invent a conversation");
  JSONArray arrived=new JSONArray().put(user("First",1));
  check(s.sentMessages.project("fresh","actual-original",arrived)==arrived,"Only the real first message appears on arrival");
  s.readyMessage.put("nativeMessageSubmit",1);
  check(send.nativeSubmit(),"Connector advertises selected-console ordinary sends independently of history");
  check(send.start("selected-tab","","No readable original",0),"An empty original identity does not block an ordinary native send");
  command=s.sent.get(s.sent.size()-1);
  check(command.optString("kind").equals("message")&&command.optString("id").equals("selected-tab")&&command.optString("thread").isEmpty(),"Unreadable history still sends to the explicit selected tab, without inventing a thread");
  send.result(MainActivity.obj("request",send.request,"ok",false,"message","native write failed"));
  check(!send.busy&&send.text.equals("No readable original"),"Native write failure retains the draft and releases input");
  check(send.startNew("selected-tab","start:console/native","First with native submit"),"New native composer uses the same send path");
  command=s.sent.get(s.sent.size()-1);
  check(command.optString("kind").equals("message")&&command.optString("identity").isEmpty(),"New native send has no original record or welcome-screen gate");
  send.result(MainActivity.obj("request",send.request,"ok",true));
  s.readyMessage.put("messageDeliveryStatus",1);
  check(send.start("selected-tab","thread","Recover this delivery",1),"capable PC starts an ordinary send with a saved ID");
  String savedId=send.request;
  send.fail("link lost");
  MessageSend reloaded=new MessageSend(s);reloaded.forPc(s.pin);
  int sends=s.sent.size();reloaded.check();
  JSONObject lookup=s.sent.get(s.sent.size()-1);
  check(s.sent.size()==sends+1&&lookup.optString("op").equals("messageStatus")&&lookup.optString("request").equals(savedId)&&!lookup.has("text"),
   "reconnected Android queries the saved ID without resubmitting the message");
  reloaded.result(MainActivity.obj("request",savedId,"ok",true,"delivery","delivered"));
  check(!reloaded.awaiting()&&s.pendingMessage(s.pin)==null,"confirmed recovered receipt clears only the pending operation");
  send=reloaded;
  s.viewer.selectedId="selected-tab";s.viewer.compose.setText("Original draft");
  check(send.start("selected-tab","thread","Original draft",2),"an unchanged draft can start a new delivery after recovery");savedId=send.request;
  send.fail("link lost");send.check();send.result(MainActivity.obj("request",savedId,"ok",true,"delivery","delivered"));
  check(s.viewer.compose.getText().isEmpty(),"confirmed recovery clears the unchanged draft for the originating tab");
  s.viewer.compose.setText("Edited draft");send.start("selected-tab","thread","Edited draft",3);savedId=send.request;
  send.fail("link lost");s.viewer.composeRevision++;send.check();send.result(MainActivity.obj("request",savedId,"ok",true,"delivery","delivered"));
  check(s.viewer.compose.getText().equals("Edited draft"),"confirmed recovery does not clear a revised draft with identical text");
  s.viewer.compose.setText("Same words in two windows");
  send.start("selected-tab","thread","Same words in two windows",4);savedId=send.request;
  Object oldOwner=s.viewer.composeOwner;
  var recreated=new MainActivity();recreated.selectedId="selected-tab";
  recreated.compose.setText("Same words in two windows");
  recreated.composeRevision=s.viewer.composeRevision;s.viewer=recreated;
  check(send.composerOwner==oldOwner&&send.composerOwner!=recreated.composeOwner,"the delivery only retains the old composer token");
  send.result(MainActivity.obj("request",savedId,"ok",true,"delivery","delivered"));
  check(recreated.compose.getText().equals("Same words in two windows"),"a receipt does not clear an independently recreated draft with the same revision");
 }
 static void composeOwnershipAcrossTabs(){
  LinkService service=new LinkService();MainActivity activity=service.viewer=new MainActivity();
  service.readyMessage.put("messageSubmit",1).put("nativeMessageSubmit",1);
  activity.selectedId="tab-a";activity.compose.setText("Draft for A");
  MessageSend send=service.messageSend;
  service.parking=true;
  check(!send.start("tab-a","thread-a",activity.compose.getText(),0)&&service.sent.isEmpty()&&activity.compose.getText().equals("Draft for A"),"Composer stays intact and no nonce is created while the socket is parking");
  service.parking=false;
  check(send.start("tab-a","thread-a",activity.compose.getText(),0),"Draft is submitted on a writable connection");
  activity.selectedId="tab-b";
  send.result(MainActivity.obj("request",send.request,"ok",true));
  check(activity.compose.getText().isEmpty()&&activity.status.isEmpty()&&activity.terminal.latestCalls==0&&service.sent.size()==1,"The accepted draft clears after tab switch without posting success or changing history in the selected tab");

  activity.selectedId="tab-a";activity.compose.setText("Old draft");
  send.start("tab-a","thread-a",activity.compose.getText(),0);
  send.fail("Waiting for confirmation");
  activity.selectedId="tab-b";activity.compose.setText("New text for B");activity.composeRevision++;
  send.result(MainActivity.obj("request",send.request,"ok",true));
  check(activity.compose.getText().equals("New text for B"),"Delayed acceptance keeps a newer composer revision");
 }
}
