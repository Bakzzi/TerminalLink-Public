package com.terminallink.remote;

import android.view.View;
import java.util.*;
import org.json.*;
import static com.terminallink.remote.MainActivity.obj;

// Historical runner name retained so the existing release command exercises the inline cards.
public class PopupJvm {
 static final String QUEUE="• Queued follow-up inputs\n  ? 2 questions · 3s\n    shift+← to answer";
 static void check(boolean ok,String label){if(!ok)throw new AssertionError(label);System.out.println("PASS "+label);}
 static JSONObject question(String id,String title,String...options){
  return obj("id",id,"title",title,"options",new JSONArray(Arrays.asList(options)));
 }
 static JSONObject chat(String source,JSONObject... questions){
  return obj("id","thread-"+source,"messages",new JSONArray(),"source",source,"readOnly",true,"readState","ready",
    "requests",new JSONArray(Arrays.asList(questions)));
 }
 static void frame(MainActivity a,JSONObject chat,String text){
  JSONObject f=obj("id",a.selectedId,"title","Action Required","text",text);
  if(chat!=null)f.put("conversation",chat);
  a.link.lastFrame=f;a.link.selectedId=a.selectedId;a.updateActions(f);
 }
 static ActionControls.Card card(MainActivity a,int i){return (ActionControls.Card)a.actions.getChildAt(i);}
 static long writes(MainActivity a){return a.sent.stream().filter(j->j.optString("op").equals("notificationInput")).count();}
 static void direct(String source){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject request=question("reply:0","어떤 방법이 좋을까요?","선택 1","선택 2"),q=chat(source,request);
  frame(a,q,"working");
  ActionControls.Card first=card(a,0);
  check(c.pending&&c.getChildCount()==1&&first.question.text.equals(request.optString("title"))&&
   first.choices.getChildCount()==3&&first.confirm.getVisibility()==View.GONE&&a.sent.isEmpty(),
   "Question and choices are inline without preselection, popup or input: "+source);
  check(!c.hasEditingWork()&&c.busy(),"A pending question alone permits PC switching but defers updates");
  c.open.performClick();check(a.terminal.shown==first&&a.sent.isEmpty(),"Jumping to an inline question does not submit it");
  first.choices.getChildAt(0).performClick();
  JSONObject command=a.sent.get(0);
  check(writes(a)==1&&command.optString("id").equals(a.selectedId)&&command.optString("thread").equals("thread-"+source)&&
   command.optString("requestKey").equals("reply:0")&&command.optInt("choice")==0&&command.optString("text").isEmpty(),
   "One tap on the first option sends exactly the guarded request");
  check(c.hasEditingWork(),"An answer awaiting delivery keeps its PC");
  first.choose(1);first.confirm();frame(a,q,"redraw");
  check(writes(a)==1&&a.sent.get(1).optString("op").equals("requestStatus")&&first.waiting()&&c.busy(),
   "Repeated taps can only query delivery of the same operation");
  c.result(obj("request","other","ok",true));
  check(first.waiting(),"Unrelated acknowledgements cannot complete a request");
  String original=first.nonce;
  c.result(obj("request",original,"ok",false,"delivery","SentUnconfirmed","submissionId","canonical"));
  c.result(obj("request",original,"ok",false,"delivery","Unknown"));
  a.ui.advance(1500);JSONObject query=a.sent.get(a.sent.size()-1);
  check(query.optString("op").equals("requestStatus")&&query.optString("request").equals("canonical"),
   "A late uncertain result cannot overwrite the canonical receipt lookup");
  JSONObject accepted=chat(source);
  accepted.getJSONArray("messages").put(obj("role","user","text","질문: 어떤 방법이 좋을까요?\n\n답변: 선택 1"));
  boolean firstReceipt=source.equals("record");
  if(!firstReceipt){
   frame(a,accepted,QUEUE);
   check(first.waiting()&&first.ended&&!first.detail.text.contains("종료된"),"An empty list alone does not establish delivery");
  }
  c.result(obj("request",firstReceipt?"canonical":original,"ok",true,"delivery","Accepted"));
  check(!c.hasEditingWork(),"A confirmed answer permits switching PC");
  check(!c.pending&&!c.submitting&&c.getChildCount()==0&&a.link.acknowledged==1&&!c.busy(),
   "Accepted receipt retires only the matching card and notification without waiting for a final");
  frame(a,accepted,QUEUE);frame(a,q,QUEUE);c.openRequest();
  check(!c.pending&&c.getVisibility()==View.GONE&&accepted.optJSONArray("messages").length()==1&&
    q.optJSONArray("requests").length()==1,"Stale queue cannot resurrect answered cards or mutate original records");
  a.ui.advance(90000);check(writes(a)==1,"Late timers never repeat an accepted answer");
  MainActivity restored=new MainActivity();restored.link.requestCompletions=new RequestCompletions(a.link.requestCompletions.save());
  frame(restored,q,QUEUE);
  check(!restored.actions.pending,"Completion survives recreation and stale snapshots");
  frame(a,chat(source,question("reply:1",request.optString("title"),"선택 1","선택 2")),QUEUE);
  check(c.pending&&card(a,0).record.id.equals("reply:1"),"Identical wording with a new request ID is answerable");
 }
 static void stability(String source){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject one=question("batch:0","First","One","Two"),two=question("batch:1","Second","Three","Four"),both=chat(source,one,two);
  frame(a,both,QUEUE);
  check(c.open.getVisibility()==View.VISIBLE&&c.open.text.equals("요청 2"),"Compact toolbar keeps a visible shortcut and the number of active requests");
  ActionControls.Card first=card(a,0),second=card(a,1);
  check(c.getChildCount()==2&&first.record.id.equals("batch:0")&&second.record.id.equals("batch:1"),
   "Multiple original questions are visible at the same time");
  first.choose(2);String draft="여러 줄 한글 😀\n"+"내용 ".repeat(500);first.answer.setText(draft);
  check(first.typing()&&a.focused==first.answer&&first.confirm.getVisibility()==View.VISIBLE&&a.sent.isEmpty(),
   "Direct input focuses its editor and never auto-submits");
  check(c.hasEditingWork(),"A typed draft keeps its PC");
  second.choose(2);second.answer.setText("other answer");
  int textWrites=first.question.textWrites,answerWrites=first.answer.textWrites;
  frame(a,chat(source,two,one),"working");
  a.updateActions(obj("id",a.selectedId,"text","redraw only"));
  check(card(a,0)==first&&card(a,1)==second&&first.answer.text.equals(draft)&&second.answer.text.equals("other answer")
    &&first.question.textWrites==textWrites&&first.answer.textWrites==answerWrites,
    "Reordering and text-only redraws preserve both original editors and IME text");
  JSONObject missing=chat(source);missing.remove("requests");frame(a,missing,"busy");
  JSONObject failed=obj("id","unavailable","source","unavailable","readState","failed","requests",new JSONArray());
  for(int i=0;i<5;i++){frame(a,failed,"working");a.ui.advance(60000);}
  check(!first.available&&!first.ended&&first.answer.text.equals(draft)&&c.getChildCount()==2&&first.answer.enabled,
    "Long read failures retain the exact question, editable draft and selection");
  first.confirm();check(a.sent.size()==1&&a.sent.get(0).optString("op").equals("conversationRetry"),
    "An unavailable original permits read retry only");
  frame(a,chat(source,one,question("invalid","")),"working");
  check(!first.available&&!second.ended,"Partly malformed snapshots do not expire requests");
  frame(a,both,"working");String tab=a.selectedId;
  a.selectedId="tab-b";frame(a,chat(source,question("batch:0","Different tab")),"working");
  first.choose(1);first.confirm();
  check(c.getChildCount()==1&&card(a,0).answer.text.isEmpty()&&card(a,0).question.text.equals("Different tab")&&writes(a)==0,
   "Detached card clicks cannot leak another tab's draft or send input");
  a.selectedId=tab;frame(a,both,"working");
  check(first.getParent()==c&&first.selected==2&&first.answer.text.equals(draft)&&second.answer.text.equals("other answer"),
   "Returning to the same session restores both inputs independently");
  first.confirm();JSONObject sent=a.sent.get(a.sent.size()-1);
  check(sent.optInt("choice")==-1&&sent.optString("text").equals(draft)&&sent.optString("thread").equals("thread-"+source),
   "Freeform answers preserve multiline Unicode and the original local/SSH identity");
  frame(a,failed,"working");c.result(obj("request",first.nonce,"ok",true));
  check(!first.waiting()&&c.getChildCount()==1&&card(a,0)==second&&second.answer.text.equals("other answer"),
   "A receipt during a read failure does not disturb another question");
  frame(a,both,"working");second.confirm();String sentNonce=second.nonce;
  a.selectedId="tab-b";frame(a,chat(source,question("different","Other question")),"working");
  c.result(obj("request",sentNonce,"ok",false,"delivery","Rejected","message","original unavailable"));
  check(!card(a,0).waiting()&&card(a,0).error.isEmpty(),"An inactive rejection is scoped to its original card");
  a.selectedId=tab;frame(a,both,"working");
  check(!second.waiting()&&second.answer.text.equals("other answer")&&second.error.equals("original unavailable"),
    "Rejected input restores its exact draft and server reason");
  second.confirm();String retry=second.nonce;
  a.selectedId="tab-b";frame(a,null,"working");
  c.result(obj("request",retry,"ok",false,"delivery","SentUnconfirmed","submissionId","canonical"));
  a.selectedId=tab;frame(a,both,"working");second.confirm();
  check(second.waiting()&&a.sent.get(a.sent.size()-1).optString("request").equals("canonical"),
    "An inactive uncertain send keeps its canonical receipt and no retry input");
  c.result(obj("request","canonical","ok",true));check(!c.pending,"Final accepted card vanishes");
 }
 static void expiry(){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject one=question("one","첫 번째"),two=question("two","두 번째","A");
  frame(a,chat("record",one),"working");ActionControls.Card old=card(a,0);
  check(old.typing()&&old.answer.getVisibility()==View.VISIBLE,"Freeform-only question is directly editable");
  old.answer.setText("미전송 초안\n😀");frame(a,chat("record",two),"working");
  check(old.ended&&!old.available&&c.getChildCount()==2&&card(a,1).record.id.equals("two"),
    "An externally ended request keeps its own draft and permits the new question");
  old.confirm();check(a.clipboard.equals(old.answer.text)&&a.sent.isEmpty(),"Copying an expired draft never sends it or changes the composer");
  old.dismiss.performClick();
  check(c.getChildCount()==1&&card(a,0).record.id.equals("two"),"Closing the copied draft preserves active requests");
  JSONObject ordinary=chat("record");ordinary.getJSONArray("messages").put(obj("role","user","text","새 지시"));
  frame(a,ordinary,QUEUE);c.openRequest();
  check(!c.pending&&c.getChildCount()==0&&a.sent.isEmpty(),"Ordinary input retiring a request never reopens the stale prompt");
 }
 static void guards(){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject one=question("one","Question","Yes"),q=chat("record",one);
  frame(a,q,"working");ActionControls.Card first=card(a,0);
  a.link.readyMessage=obj("notificationReply",1);first.choose(0);
  check(a.sent.isEmpty()&&!first.error.isEmpty(),"Old companion lacking native reply capability cannot receive record input");
  a.link.readyMessage=obj("notificationReply",1,"nativeNotificationReply",1);
  a.link.lastFrame.put("conversation",chat("record",question("changed","Question","Yes")));first.choose(0);
  check(a.sent.isEmpty(),"A changed request is rejected even before the redraw reaches the activity");
  a.link.lastFrame.put("conversation",q);a.link.selectedId="wrong-tab";first.choose(0);
  check(a.sent.isEmpty(),"The selected native console must match at send time");
  a.link.selectedId=a.selectedId;first.choose(1);first.answer.setText("  ");first.confirm();
  first.answer.setText("x".repeat(4097));first.confirm();
  check(a.sent.isEmpty(),"Blank and oversize direct input are rejected");
  a.pin="other";first.confirm();a.link.pin=a.pin;frame(a,q,"working");
  check(a.sent.isEmpty()&&card(a,0).answer.text.isEmpty(),"Changed PC cannot inherit or submit drafts");
  check(RecordRequest.first(chat("terminal",one))==null&&RecordRequest.first(chat("record",one).put("readState","failed"))==null,
   "A screen snapshot or failed original never supplies record authority");
  RequestCompletions store=new RequestCompletions("{}");
  store.track(obj("op","notificationInput","kind","request","request","n","id","tab-a","thread","thread-a","requestKey","item"));
  check(store.result(obj("request","unrelated","ok",true))==null&&!store.contains("tab-a","thread-a","item"),"Unrelated receipt has no effect");
  store.result(obj("request","n","ok",true));
  check(store.contains("tab-a","thread-a","item")&&!store.contains("tab-b","thread-a","item")&&!store.contains("tab-a","thread-b","item"),
   "Completion is scoped to exact native tab, thread and request ID");
  check(!store.save().contains("thread-a")&&!store.save().contains("item"),"Persisted marker contains no original content");
  store.retain(Collections.singleton("tab-b"));check(!store.contains("tab-a","thread-a","item"),"Closed tab retires its completion markers");
 }
 static void recovery(String source){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject item=question("target:0","Question","One","Two"),q=chat(source,item);
  frame(a,q,QUEUE);ActionControls.Card first=card(a,0);
  first.choose(0);String nonce=first.nonce;
  c.result(obj("request",nonce,"ok",false,"delivery","Dispatching"));
  c.result(obj("request",nonce,"ok",false,"delivery","Rejected","message","원격 요청 확인 시간이 초과되었습니다."));
  check(!first.waiting()&&!c.submitting&&((android.widget.Button)first.choices.getChildAt(0)).isEnabled()&&first.error.contains("초과"),
   "A confirmed failure immediately unlocks the active options "+source);
  first.choose(1);String retry=first.nonce;
  c.result(obj("request",nonce,"ok",false,"delivery","Unknown"));
  check(writes(a)==2&&retry.equals(first.nonce),"An old status cannot affect the new explicit attempt");
  frame(a,chat(source),QUEUE);
  check(!c.pending&&!c.submitting&&c.getChildCount()==0&&!a.link.requestCompletions.contains(a.selectedId,first.thread,"target:0"),
   "End before result hides a request and never claims acceptance");
  c.result(obj("request",retry,"ok",false,"delivery","Rejected"));
  frame(a,q,QUEUE);
  check(c.cards.isEmpty()&&!c.busy()&&writes(a)==2,"Late rejection and stale snapshot cannot reopen a closed card");
  JSONObject next=question("new:0","Question","One");
  frame(a,chat(source,item,next),QUEUE);
  ActionControls.Card second=card(a,0);second.choose(1);second.answer.setText("복사할 초안");second.confirm();
  c.result(obj("request",second.nonce,"ok",false,"delivery","SentUnconfirmed","requestEnded",true));
  check(second.ended&&!second.waiting()&&!c.pending&&!c.submitting&&second.answer.text.equals("복사할 초안"),"An authoritative end preserves the draft while releasing the request indicator");
  second.confirm();second.dismiss.performClick();frame(a,chat(source,next),QUEUE);
  check(a.clipboard.equals("복사할 초안")&&writes(a)==3&&c.getChildCount()==0,"Expired draft supports copy and dismissal only");
  RequestCompletions stored=new RequestCompletions(a.link.requestCompletions.save());
  check(stored.retired(a.selectedId,first.thread,"target:0")&&!stored.contains(a.selectedId,first.thread,"target:0")&&
   !stored.retired("other",first.thread,"target:0"),"End suppression survives recreation and is scoped separately from accepted receipts");
 }
 static void replacedQuestion(){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  frame(a,chat("remote",question("r:0","Old","Yes")),QUEUE);
  ActionControls.Card first=card(a,0);first.choose(0);String nonce=first.nonce;
  JSONObject replacement=chat("remote",question("r:0","Replacement","Yes"));
  frame(a,replacement,QUEUE);
  JSONObject late=obj("request",nonce,"delivery","Rejected","ok",false,"requestEnded",true);
  a.link.requestCompletions.result(late,Collections.singletonMap(a.selectedId,replacement));c.result(late);
  frame(a,replacement,QUEUE);
  check(c.pending&&c.getChildCount()==1&&card(a,0).record.title.equals("Replacement")&&!card(a,0).waiting(),
   "Late end for an old definition cannot hide its replacement");
 }
 static void deadline(){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  JSONObject q=chat("record",question("late","Question","Go"));
  frame(a,q,"working");ActionControls.Card first=card(a,0);first.choose(0);String original=first.nonce;
  for(int i=0;i<36;i++){a.ui.advance(5000);c.result(obj("request",original,"ok",false,"delivery","SentUnconfirmed"));}
  check(first.waiting()&&first.deadline!=null&&writes(a)==1,"Three minutes of compaction never trigger another answer");
  a.ui.advance(150000);int sent=a.sent.size();a.ui.advance(120000);first.choose(0);
  check(first.waiting()&&!c.submitting&&first.detail.text.contains("전송 결과")&&sent<=61&&a.sent.size()==sent&&writes(a)==1,
    "Polling stops within five minutes without authorizing duplicate input");
  first.confirm();check(a.sent.size()==sent+1&&a.sent.get(sent).optString("op").equals("requestStatus"),"Manual result query is still available");
  c.result(obj("request",original,"ok",true));check(!c.pending&&!c.submitting,"A late accepted receipt retires the card");
 }
 static void nativePrompts(){
  MainActivity a=new MainActivity();ActionControls c=a.actions;
  String prompt="• Queued follow-up inputs\n  1 of 2\n\nFirst pending question\n› 1. One\n  2. Two\n  3. Other\nenter submit  ctrl + ] skip  shift + → main prompt  shift + ← next question";
  check(RequestPrompt.parse(prompt).followup&&RequestPrompt.collapsed(QUEUE),"Current Shift-arrow question footer and collapsed hint are recognized");
  check(RequestPrompt.parse(prompt.replace("shift + →","alt + ↓").replace("shift + ←","alt + ↑"))!=null,"Older Alt-arrow prompt is recognized");
  check(RequestPrompt.parse(prompt.replace("1 of 2","2 of 2").replace("main prompt","prev question").replace("next question","queued messages"))!=null,
   "Second native question footer remains recognized");
  frame(a,null,QUEUE);check(a.sent.isEmpty(),"A collapsed native prompt never receives automatic keys");
  card(a,0).confirm();check(a.sent.size()==1&&a.sent.get(0).optString("key").equals("LEFT")&&a.sent.get(0).optBoolean("shift"),
   "Current native hint can still be explicitly expanded");
  c.clear();a.sent.clear();frame(a,null,"Unknown prompt");card(a,0).confirm();
  check(a.sent.size()==1&&a.sent.get(0).optString("op").equals("conversationRetry"),"Unrecognized prompt can only retry the original reader");
  c.clear();a.sent.clear();
  String approval="Would you like to continue?\n› 1. Yes\n  2. No\nPress enter to confirm";
  frame(a,chat("record"),approval);ActionControls.Card decision=card(a,0);
  decision.confirm();decision.choose(0);
  check(a.sent.isEmpty()&&decision.confirm.enabled&&!decision.prompt.questionKind,
   "Approval requires an explicit choice and a distinct confirmation");
  a.link.lastFrame.put("text",approval.replace("continue","change"));decision.confirm();
  check(a.sent.isEmpty(),"Changed approval text is rejected before submission");
  frame(a,chat("record"),approval);decision.confirm();decision.confirm();
  check(writes(a)==1&&a.sent.size()==1&&a.sent.get(0).optInt("choice")==0&&!a.sent.get(0).optBoolean("questionKind"),
    "Approval submits once through the guarded native route, never raw Enter");
  c.result(obj("request",decision.nonce,"ok",true));frame(a,chat("record"),approval);decision.choose(1);decision.confirm();
  check(writes(a)==1,"Stale approval screen remains locked after delivery");
  String legacy="Question 1/1\nContinue?\n› 1. Yes\n  2. No\nenter to submit answer";
  frame(a,chat("record"),legacy);ActionControls.Card question=card(a,0);question.choose(1);
  frame(a,chat("record"),legacy);question.choose(1);
  check(writes(a)==2&&a.sent.get(1).optInt("choice")==1,"Legacy question selection is immediate and redraw keeps the submit lock");
 }
 static void panel(){
  JSONObject start=obj("id","start:new","source","start","messages",new JSONArray(),"readState","empty","model","gpt-first");
  CodexPanel initial=new CodexPanel("new","start:new",true);initial.fallback(start);
  check(CodexPanel.addressable(start)&&initial.model.equals("gpt-first")&&initial.poll()!=null&&initial.command("/model",false)!=null,
   "The first confirmed empty Codex session supports settings before any user message");
  check(!CodexPanel.addressable(start.put("readState","pending"))&&!CodexPanel.addressable(chat("record").put("readState","failed")),
   "A pending or failed conversation cannot authorize model or command input");
  CodexPanel connecting=new CodexPanel("new","",true);
  check(connecting.command("/model",false)==null&&connecting.poll()==null,"Pending controls cannot send to an unbound thread");
  CodexPanel data=new CodexPanel("tab-a","thread-a",true);
  JSONObject old=chat("record").put("id","thread-a").put("model","gpt-old").put("reasoningEffort","high");
  data.fallback(old);check(data.model.equals("gpt-old")&&data.effort.equals("high"),"Older companion metadata remains visible");
  JSONObject query=data.poll();String id=query.optString("request");
  long now=2000000000;
  JSONObject weekly=obj("usedPercent",12.5,"observedAt",now-10,"resetsAt",now+3600),primary=obj("usedPercent",21.3,"observedAt",now-8,"resetsAt",now+60);
  JSONObject response=obj("type","codexPanel","request",id,"id","tab-a","thread","thread-a","ok",true,
    "model","gpt-current","effort","persistent","weekly",weekly,"primary",primary,
    "models",new JSONArray().put(obj("slug","gpt-current","efforts",new JSONArray(Arrays.asList("high","persistent","oops","high"))))
     .put(obj("slug","gpt-next")).put(obj("slug","invalid\n/compact")));
  for(String field:new String[]{"id","thread","request","ok"}){
   JSONObject bad=new JSONObject(response.toString()).put(field,field.equals("ok")?false:"wrong");
   check(!data.receive(bad)&&data.model.equals("gpt-old"),"Panel rejects a mismatched or failed "+field);
  }
  check(data.receive(response)&&data.efforts().equals(Arrays.asList("high","persistent"))&&data.models.size()==2,
   "Only advertised valid models and reasoning levels are offered");
  data.fallback(old);
  check(data.model.equals("gpt-current")&&data.effort.equals("persistent")&&!data.receive(response),
    "Conversation redraw and replay cannot overwrite selected panel metadata");
  String status=data.status(now);
  check(status.contains("13%")&&status.contains("21%")&&status.contains("주간")&&status.contains("5시간")&&status.contains("초기화")
   &&CodexPanel.percent(primary,now+61).equals("--%"),"Weekly and short-window usage round half up and expire at reset");
  check(!data.allowed("/compact",false)&&data.allowed("/compact",true)&&!data.allowed("/quit",true)
   &&!data.allowed("/model gpt-unknown",true)&&!data.allowed("/model --reasoning=max",true),
   "Compaction requires confirmation and arbitrary commands or settings are rejected");
  String earlier=data.poll().optString("request");
  JSONObject command=data.command("/model --reasoning=high",false);
  check(data.settingPending()&&data.displayEffort().equals("high")&&data.effort.equals("persistent")&&
   data.status(now).contains("적용 중")&&data.poll()==null&&!data.receive(response.put("request",earlier)),
   "The tap updates pending labels immediately and a pre-command poll cannot change them");
  check(command.optString("op").equals("codexCommand")&&command.optString("thread").equals("thread-a")&&data.command("/status",false)==null,
   "A dedicated command binds the original thread and blocks overlapping taps");
  JSONObject result=obj("type","codexCommand","request",command.optString("request"),"id","tab-b","ok",true);
  check(!data.result(result)&&data.result(result.put("id","tab-a"))&&data.effort.equals("persistent"),
    "Only the matching acknowledgement unlocks the command, never implying a settings change");
  check(data.command("/model gpt-next",false).optString("text").equals("/model gpt-next"),
   "Let Codex select a default when the prior level is not supported");
  data.result(result.put("request",data.command));
  data.models.put("gpt-next",Arrays.asList("high","persistent"));
  check(data.command("/model gpt-next",false).optString("text").equals("/model gpt-next --reasoning=persistent"),
   "Keep a supported effort when changing models on Android");
  check(data.displayModel().equals("gpt-next")&&data.displayEffort().equals("persistent")&&data.model.equals("gpt-current"),
   "A model tap previews the new slug and compatible level without changing authority");
  JSONObject verified=obj("type","codexCommand","request",data.command,"id","tab-a","thread","different","ok",true,
   "model","gpt-next","effort","persistent");
  check(!data.result(verified)&&data.settingPending(),"An acknowledgement for a different conversation cannot settle a pending model");
  verified.put("thread","thread-a");
  check(data.result(verified)&&data.verifiedSetting&&!data.settingPending()&&data.model.equals("gpt-next")&&
    !data.receive(response)&&data.status(now).contains("gpt-next"),"The verified model appears on receipt with no poll and ignores old metadata");
  data.command("/model --reasoning=high",false);
  check(data.result(verified.put("request",data.command).put("ok",false))&&data.displayEffort().equals("persistent")&&!data.verifiedSetting,
   "Rejection restores the previous effort");
  data.command("/model --reasoning=high",false);
  verified.put("request",data.command).put("ok",true).put("effort","high");
  data.cancelCommand();
  check(!data.result(verified)&&!data.settingPending()&&data.displayEffort().equals("persistent"),
    "Timeout or disconnect cancels preview and rejects the late receipt");
  data.command("/model --reasoning=high",false);
  check(data.result(verified.put("request",data.command))&&data.verifiedSetting&&data.displayEffort().equals("high"),
   "The confirmed effort updates in the callback without waiting for a periodic poll");
  data.models.put("gpt-default",Arrays.asList("medium"));
  data.command("/model gpt-default",false);
  check(data.displayEffort().equals("자동")&&data.result(verified.put("request",data.command).put("model","gpt-default").put("effort","medium"))&&
   data.verifiedSetting&&data.effort.equals("medium"),"A model-only change displays the actual native default on confirmation");
  check(data.receive(response.put("request",data.poll().optString("request")))&&data.model.equals("gpt-current"),
   "A new live observation can report a subsequent manual change");
  CodexPanel legacy=new CodexPanel("other","thread-a",false);
  check(legacy.poll()==null&&legacy.command("/model",false)==null,"No new protocol traffic to older companions");
 }
 public static void main(String[] args){
  for(String source:new String[]{"record","remote"}){direct(source);stability(source);recovery(source);}
  expiry();guards();replacedQuestion();deadline();nativePrompts();panel();
 }
}
