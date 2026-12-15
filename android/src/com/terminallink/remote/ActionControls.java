package com.terminallink.remote;

import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.widget.*;
import java.util.*;
import org.json.*;

// Each card belongs to one PC, native session, original thread and request definition.
// Keep its actual editor attached across redraws so selection and IME composition survive.
final class ActionControls extends LinearLayout {
 final MainActivity activity;
 final Button open;
 final Map<String,Card> cards=new LinkedHashMap<>();
 String sessionId="",thread="",pc="",openKey="";
 boolean pending,submitting;
 List<RecordRequest> records;
 Card fallback;

 ActionControls(MainActivity a){
  super(a);activity=a;setOrientation(VERTICAL);setTag("action-controls");
  setPadding(a.dp(8),0,a.dp(8),a.dp(14));
  open=a.button("질문 ↓",v->openRequest());open.setTag("action-open");
  open.setTextColor(0xffffd18a);
  setVisibility(GONE);open.setVisibility(GONE);
 }
 boolean current(Card c){
  return c.getParent()==this&&c.session.equals(activity.selectedId)&&c.pc.equals(activity.pin)
   &&c.thread.equals(thread)&&cards.get(c.key)==c;
 }
 void update(String title,String text,JSONObject data){
  if(!pc.equals(activity.pin)||!sessionId.equals(activity.selectedId)){
   clear();sessionId=activity.selectedId;pc=activity.pin;
  }
  if(activity.link!=null)data=activity.link.requestCompletions.filter(sessionId,data);
  boolean verified=ConversationStatus.available(data)&&!data.optString("id").isEmpty();
  if(verified&&!thread.equals(data.optString("id"))){
   detachCards();thread=data.optString("id");
  }
  records=RecordRequest.pending(data);
  boolean missing=records==null;
  Set<String> present=new HashSet<>();
  if(!missing){
   for(RecordRequest r:records){
    String key=key("record",r.key());present.add(key);
    Card card=cards.get(key);
    if(card==null)card=new Card(key,r,r.prompt(-1));
    card.available=true;card.ended=false;card.attach();
   }
  }
  // Missing or malformed records cannot expire drafts, revive controls or authorize input.
  boolean retained=false;
  for(Card card:new ArrayList<>(cards.values())){
   if(!card.sameTarget()||card.record==null||present.contains(card.key))continue;
   if(activity.link!=null&&activity.link.requestCompletions.contains(card.session,card.thread,card.record.id)){
    card.remove();continue;
   }
   card.available=false;
   if(!missing){
    // A changed definition can reuse an item ID. Retire only the old
    // editor in that case, never the replacement with the same ID.
    boolean replaced=false;
    for(RecordRequest r:records)if(r.id.equals(card.record.id)){replaced=true;break;}
    card.superseded|=replaced;card.end(!card.superseded);continue;
   }
   if(!card.ended){retained=true;card.attach();}
  }
  boolean hasRecords=retained||!present.isEmpty();
  RequestPrompt prompt=hasRecords?null:RequestPrompt.parse(text);
  // Never recreate an original follow-up from a stale screen or animated action title.
  if(prompt!=null&&prompt.followup&&data!=null)prompt=null;
  openKey=data==null&&!hasRecords?RequestPrompt.openKey(text):"";
  boolean incomplete=!hasRecords&&prompt==null&&(data==null&&(!openKey.isEmpty()||RequestPrompt.requiresAction(title))
   ||missing&&verified&&data.optJSONArray("requests")!=null);
  String fallbackKey=prompt!=null?key("prompt",prompt.key):incomplete?key("retry",openKey):"";
  if(fallback!=null&&!fallback.key.equals(fallbackKey)){
   if(missing&&fallback.prompt!=null&&!hasRecords&&prompt==null){
    fallback.available=false;refresh();return;
   }
   fallback.available=false;fallback.ended=true;
   if(!fallback.waiting()&&(!fallback.hasDraft()||fallback.delivered))fallback.remove();
   fallback=null;
  }
  if(!fallbackKey.isEmpty()){
   fallback=cards.get(fallbackKey);
   if(fallback==null)fallback=new Card(fallbackKey,null,prompt);
   fallback.available=verified&&prompt!=null;
   fallback.ended=false;
   fallback.attach();
  }
  refresh();
 }
 String key(String kind,String definition){
  return new JSONArray(Arrays.asList(pc,sessionId,thread,kind,definition)).toString();
 }
 void refresh(){
  int active=0;submitting=false;
  for(Card c:cards.values()){
   submitting|=c.waiting()&&!c.ended&&c.deadline!=null;
   if(c.getParent()!=this)continue;
   if(!c.ended&&!c.delivered)active++;
   c.render();
  }
  pending=active>0;
  open.setVisibility(pending?VISIBLE:GONE);
  setText(open,active>1?"요청 "+active:"요청 ↓");
  if(pending)open.setContentDescription("답변할 요청 "+active+"개로 이동");
  setVisibility(getChildCount()==0?GONE:VISIBLE);
 }
 void openRequest(){
  for(Card c:cards.values())if(current(c)&&!c.ended&&!c.delivered){
   activity.terminal.showRequest(c);return;
  }
 }
 boolean hasEditingWork(){
  for(Card c:cards.values()){
   if(c.pc.equals(activity.pin)&&!c.delivered&&(c.hasDraft()||c.waiting()))return true;
  }
  return false;
 }
 boolean busy(){
  if(pending||submitting)return true;
  for(Card c:cards.values())if(c.hasDraft())return true;
  return false;
 }
 void detachCards(){
  for(Card c:new ArrayList<>(cards.values())){
   if(c.getParent()!=this)continue;
   if(!c.hasDraft()&&!c.waiting()&&!c.delivered&&c.selected<0)c.remove();
   else {c.available=false;removeView(c);}
  }
  fallback=null;
 }
 void clear(){
  detachCards();
  if(!pc.equals(activity.pin))for(Card c:new ArrayList<>(cards.values()))c.remove();
  thread="";sessionId="";records=null;openKey="";
  refresh();
 }
 void result(JSONObject result){
  String nonce=result.optString("request");if(nonce.isEmpty())return;
  for(Card c:cards.values()){
   if(!c.pc.equals(activity.pin)||!c.waiting()||!nonce.equals(c.original)&&!nonce.equals(c.nonce))continue;
   boolean ok=result.optBoolean("ok");
   String delivery=result.optString("delivery");
   if(ok){
    c.stop();c.nonce="";
    if(c.record!=null){
     if(!c.superseded&&activity.link!=null&&!activity.link.requestCompletions.contains(c.session,c.thread,c.record.id))
      activity.link.completeRequest(c.session,c.thread,c.record.id);
     if(!c.superseded&&records!=null&&current(c))records.removeIf(r->r.id.equals(c.record.id));
     // DisplayText delivers the exact accepted Q&A in the ordinary transcript.
     // Do not manufacture a second local history row or store answer text.
     c.remove();
    }else{
     c.answer.setText("");c.delivered=true;c.error="";
     if(activity.link!=null&&current(c))activity.link.acknowledgeRequest(c.session);
     if(c.ended)c.remove();
    }
   }else{
    boolean uncertain=delivery.equals("SentUnconfirmed")||delivery.equals("Dispatching")||delivery.equals("Unknown");
    c.error=result.optString("message",uncertain?"":"전송하지 못했습니다. 다시 확인하세요.");
    if(result.optBoolean("requestEnded")&&c.record!=null){
     c.stop();c.nonce="";c.end(!c.superseded);
    }else if(!uncertain){
     c.stop();c.nonce="";
     if(c.ended&&!c.hasDraft())c.remove();
    }
    else{
     String canonical=result.optString("submissionId");
     if(!canonical.isEmpty()&&!canonical.equals(c.original))c.nonce=canonical;
     c.schedule();
    }
   }
   refresh();return;
  }
 }
 static void setText(TextView view,String text){
  if(!view.getText().toString().equals(text))view.setText(text);
 }

 final class Card extends LinearLayout {
  final String key,pc=ActionControls.this.pc,session=sessionId,thread=ActionControls.this.thread;
  final RecordRequest record;
  final RequestPrompt prompt;
  final TextView question,detail;
  final LinearLayout choices;
  final Button confirm,dismiss;
  final EditText answer;
  boolean available,ended,delivered,superseded;
  int selected=-1,queries;
  String nonce="",original="",error="",rendered="";
  Runnable deadline,lookup;

  Card(String id,RecordRequest r,RequestPrompt p){
   super(activity);key=id;record=r;prompt=p;
   cards.put(key,this);
   setOrientation(VERTICAL);setTag("request-card");
   int pad=activity.dp(12);setPadding(pad,pad,pad,pad);
   setBackground(TransferViews.surface(activity,20));
   TextView heading=activity.label(p==null?"응답 요청":p.heading,13,0xffffd18a);
   addView(heading);
   question=activity.label(p==null?"요청 내용을 확인할 수 없습니다.":p.question,16,activity.FG);
   question.setTag("request-question");question.setTextIsSelectable(true);
   question.setPadding(0,activity.dp(4),0,activity.dp(10));addView(question);
   choices=new LinearLayout(activity);choices.setOrientation(VERTICAL);addView(choices,new LayoutParams(-1,-2));
   if(p!=null){
    int count=p.choices.size();
    if(p.questionKind&&!p.followup&&count>0)count++;
    for(int i=0;i<count;i++){
     final int index=i;
     String option=i==p.choices.size()?"직접 입력":p.choices.get(i);
     boolean direct=p.questionKind&&i==count-1;
     Button b=activity.button(direct?"✎  "+option:(i+1)+".   "+option,v->choose(index));
     b.setTag("request-option-"+i);b.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);b.setTextSize(15);
     b.setSingleLine(false);b.setPadding(pad,activity.dp(10),pad,activity.dp(10));
     b.setMinimumHeight(activity.dp(50));TransferViews.round(b,direct?0xff203d46:0xff273b52,14);
     if(direct)b.setTextColor(0xff8bdad3);
     choices.addView(b,new LayoutParams(-1,-2));
    }
   }
   answer=activity.input("답변을 입력하세요","");
   answer.setTag("request-answer");answer.setSingleLine(false);answer.setMinLines(1);answer.setMaxLines(5);
   answer.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_MULTI_LINE|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
   addView(answer,new LayoutParams(-1,-2));
   detail=activity.label("",12,activity.MUTED);detail.setTag("request-status");addView(detail);
   confirm=activity.button("",v->confirm());confirm.setTag("request-confirm");confirm.setTextSize(14);
   TransferViews.primary(confirm);addView(confirm,new LayoutParams(-1,-2));
   dismiss=activity.button("초안 닫기",v->{if(current(this)&&ended){remove();refresh();}});
   addView(dismiss,new LayoutParams(-1,-2));
  }
  boolean sameTarget(){return pc.equals(activity.pin)&&session.equals(activity.selectedId)&&thread.equals(ActionControls.this.thread);}
  boolean waiting(){return !nonce.isEmpty();}
  boolean hasDraft(){return !answer.getText().toString().isEmpty();}
  boolean typing(){return prompt!=null&&prompt.questionKind&&(choices.getChildCount()==0||selected==choices.getChildCount()-1);}
  void attach(){
   if(getParent()==null){
    activity.terminal.preserveLayout();
    LinearLayout.LayoutParams size=new LinearLayout.LayoutParams(-1,-2);size.topMargin=activity.dp(8);
    ActionControls.this.addView(this,size);
   }
  }
  void end(boolean retire){
   available=false;ended=true;
   if(retire&&record!=null&&activity.link!=null)activity.link.retireRequest(session,thread,record.id);
   if(hasDraft()){if(sameTarget())attach();return;}
   // A late receipt can still settle this nonce. Do not display or count
   // the closed question while that read-only lookup is in flight.
   if(!waiting()||deadline==null){remove();return;}
   if(getParent()==ActionControls.this){activity.terminal.preserveLayout();ActionControls.this.removeView(this);}
  }
  void remove(){
   stop();cards.remove(key);
   if(getParent()!=null){activity.terminal.preserveLayout();ActionControls.this.removeView(this);}
   if(fallback==this)fallback=null;
  }
  void render(){
   String state=available+"|"+ended+"|"+delivered+"|"+selected+"|"+nonce+"|"+error;
   if(rendered.equals(state))return;
   rendered=state;
   boolean enabled=available&&!waiting()&&!ended&&!delivered;
   for(int i=0;i<choices.getChildCount();i++){
    Button b=(Button)choices.getChildAt(i);b.setEnabled(enabled);b.setSelected(selected==i);
   }
   boolean expired=ended;
   boolean showInput=typing()||ended&&hasDraft();
   answer.setVisibility(showInput&&!delivered?VISIBLE:GONE);
   answer.setEnabled(!ended&&!waiting());
   dismiss.setVisibility(expired&&hasDraft()?VISIBLE:GONE);
   boolean approval=prompt!=null&&!prompt.questionKind;
   String hint="",action="";
   if(delivered)hint="PC에 전달했습니다. 다음 화면을 기다리고 있습니다.";
   else if(expired){
    hint="종료된 요청입니다. 작성한 내용을 복사할 수 있습니다.";
    if(hasDraft())action="초안 복사";
   }else if(waiting()){
    hint=error.isEmpty()?"PC에서 답변을 확인하고 있습니다.":error;
    if(record!=null)action="전송 결과 확인";
   }else if(!available){
    hint=prompt==null?"터미널의 요청을 다시 확인해 주세요.":"원본을 확인하고 있습니다. 작성한 답변은 유지됩니다.";
    action=prompt==null&&!openKey.isEmpty()?"질문 불러오기":"다시 확인";
   }else if(approval){hint="승인 내용을 확인하고 선택한 뒤 제출하세요.";action="선택 확인";}
   else if(typing())action="답변 보내기";
   else hint="선택지를 누르면 바로 전송됩니다.";
   if(!error.isEmpty()&&!expired&&!delivered)hint=error;
   if(prompt!=null&&!prompt.details.isEmpty())hint=prompt.details+"\n"+hint;
   setText(detail,hint);detail.setVisibility(hint.isEmpty()?GONE:VISIBLE);
   confirm.setVisibility(action.isEmpty()?GONE:VISIBLE);setText(confirm,action);
   confirm.setEnabled(!enabled||!approval||selected>=0);
  }
  void choose(int index){
   if(!current(this)||waiting()||!available||ended||delivered||index<0||index>=choices.getChildCount())return;
   selected=index;error="";render();
   if(typing()){activity.editAnswer(answer);return;}
   if(prompt.questionKind)submit();
  }
  void confirm(){
   if(!current(this)||delivered)return;
   if(ended){
    if(hasDraft())activity.copyRequestDraft(answer.getText().toString());return;
   }
   if(!activity.inputReady())return;
   if(waiting()){query();return;}
   if(!available){
    if(prompt==null&&!openKey.isEmpty()){
     boolean shift=openKey.equals("SHIFT_LEFT");openKey="";
     activity.send(MainActivity.obj("op","key","key",shift?"LEFT":"UP","shift",shift,"alt",!shift));
    }else activity.send(MainActivity.obj("op","conversationRetry","id",session));
    return;
   }
   if(typing()||!prompt.questionKind&&selected>=0)submit();
  }
  void submit(){
   if(!current(this)||waiting()||ended||!available||!activity.inputReady())return;
   try{
    LinkService link=activity.link;
    JSONObject frame=link.lastFrame;
    if(frame==null||!session.equals(link.selectedId)||!session.equals(frame.optString("id"))||!pc.equals(link.pin))
     throw new IllegalStateException("연결 또는 탭이 변경되었습니다. 요청을 다시 확인하세요.");
    JSONObject latest=link.requestCompletions.filter(session,frame.optJSONObject("conversation"));
    JSONObject command;
    String text=typing()?answer.getText().toString():"";
    if(record!=null){
     if(RecordRequest.pending(latest)==null)throw new IllegalStateException("원본 요청을 다시 확인하세요.");
     command=record.command(session,selected,text,latest,link.readyMessage);
    }else{
     // Terminal approval has no original request ID. Use the guarded native
     // prompt route so the host verifies thread, question and choice before Enter.
     RequestPrompt visible=RequestPrompt.parse(frame.optString("text"));
     if(!ConversationStatus.available(latest)||!thread.equals(latest.optString("id"))||
        !NotificationReplyAccess.allowed(latest,link.readyMessage)||visible==null||!prompt.key.equals(visible.key))
      throw new IllegalStateException("현재 요청과 대화 원본을 다시 확인하세요.");
     if(typing()&&(text.trim().isEmpty()||text.length()>4096||text.matches("(?s).*[\\p{Cntrl}&&[^\\n]].*")))
      throw new IllegalStateException("답변을 4096자 이내로 입력하세요.");
     command=MainActivity.obj("op","notificationInput","request",UUID.randomUUID().toString(),"id",session,
      "thread",thread,"kind","request","requestKey","","question",prompt.question,"choices",new JSONArray(prompt.choices),
      "followup",prompt.followup,"questionKind",prompt.questionKind,"choice",typing()?-1:selected,"text",text);
    }
    nonce=original=command.optString("request");error="";queries=0;
    deadline=()->{
     stop();error="전송 결과를 확인하지 못했습니다. 자동으로 다시 보내지 않습니다.";
     if(ended&&!hasDraft())remove();
     refresh();
    };
    activity.ui.postDelayed(deadline,300000);
    activity.send(command);schedule();
   }catch(Exception e){
    error=e.getMessage()==null?"전송할 수 없습니다. 연결을 확인하세요.":e.getMessage();
   }
   refresh();
  }
  void query(){
   if(record!=null&&waiting()&&pc.equals(activity.pin)&&activity.ready&&activity.link!=null&&activity.link.canSend())
    activity.send(MainActivity.obj("op","requestStatus","request",nonce,"id",session));
  }
  void schedule(){
   if(record==null||deadline==null||lookup!=null||!waiting())return;
   lookup=()->{lookup=null;query();schedule();};
   activity.ui.postDelayed(lookup,queries++==0?1500:5000);
  }
  void stop(){
   if(deadline!=null)activity.ui.removeCallbacks(deadline);
   if(lookup!=null)activity.ui.removeCallbacks(lookup);
   deadline=lookup=null;
  }
 }
}
