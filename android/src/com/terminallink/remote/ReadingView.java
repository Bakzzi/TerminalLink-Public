package com.terminallink.remote;
import android.graphics.Typeface;
import android.text.*;
import android.view.*;
import android.widget.*;
import org.json.*;

// Device-local typography. No PC pixel dimensions or terminal columns affect layout.
final class ReadingView extends LinearLayout {
 final MainActivity activity;final ScrollView scroll;final LinearLayout content,readNotice;final FrameLayout requests;final TextView body,readNoticeText;final TableTranscript tables;final Button conversationButton,terminalButton,retryButton,latestButton;
 String terminalText="";JSONArray messages=null,originalMessages=null;boolean conversationMode=false,modeChosen=false,earlierOmitted=false,newConversation=false,startPending=false;
 static final long READ_NOTICE_GRACE_MS=3000;
 boolean retainedReadMiss,showReadError,retryingRead;
 final Runnable retryExpired=()->{retryingRead=false;renderReadNotice();};
 final Runnable showDelayedReadNotice=()->{if(retainedReadMiss){showReadError=true;renderReadNotice();}};
 String thread="",session="",renderedThread="",renderedSession="",renderedSource="",source="record";
 String renderedTerminal="",renderedTerminalSession="";
 boolean readOnly;String readError=ConversationStatus.error(null);
 String historyRevision="";
 String model="";
 int historyStart;
 boolean historyLoading,historyRetry,historyExpanded;
 boolean hasRendered,renderedConversation,restoringScroll;
 int conversationY;boolean conversationAtBottom=true;
 Anchor conversationAnchor;
 static final class Anchor {
  final View row;final int offset;
  Anchor(View row,int offset){this.row=row;this.offset=offset;}
 }
 boolean readScheduled;final Runnable readVisible=()->{readScheduled=false;acknowledgeVisible();};
 void pauseReading(){removeCallbacks(readVisible);readScheduled=false;}
 void scheduleRead(){if(readScheduled)return;readScheduled=true;postDelayed(readVisible,450);}
 void acknowledgeVisible(){
  if(!readError.isEmpty()||!activity.resumed||activity.link==null||!conversationMode||!isShown()||!activity.hasWindowFocus()||pendingRestore!=null)return;
  if(!session.equals(renderedSession)||!thread.equals(renderedThread)||!source.equals(renderedSource))return;
  java.util.Map<Long,String> visibleAnswers=tables.visibleAnswers();
  if(!visibleAnswers.isEmpty())activity.link.readVisibleAnswers(renderedSession,renderedThread,visibleAnswers);
 }
 int fontSp;int sourceColumns,sourceRows;
 ViewTreeObserver.OnPreDrawListener pendingRestore;boolean restoreBottom;int restoreY;Anchor restoreAnchor;
 private static void action(LinearLayout row,Button button,int color){
  TransferViews.toolbar(button,color);
  int side=Math.round(4*button.getResources().getDisplayMetrics().density);
  button.setPadding(side,0,side,0);
  row.addView(button,new LayoutParams(-2,Math.round(48*button.getResources().getDisplayMetrics().density)));
 }
 ReadingView(MainActivity a){
  super(a);activity=a;setOrientation(VERTICAL);
  android.graphics.drawable.GradientDrawable background=TransferViews.surface(a,9);
  background.setColor(0xff101925);setBackground(background);setClipToOutline(true);
  LinearLayout controls=a.row();
  conversationButton=a.button("대화",v->selectMode(true));
  terminalButton=a.button("터미널",v->selectMode(false));
  conversationButton.setTag("mode-conversation");terminalButton.setTag("mode-terminal");
  action(controls,conversationButton,0xff182637);
  action(controls,terminalButton,0xff182637);
  action(controls,a.actions.open,0xff372e24);
  controls.addView(new Space(a),new LayoutParams(0,1,1));
  Button fontButton=a.button("Aa",v->{
   PopupMenu menu=TransferViews.toolbarMenu(a,v,Gravity.NO_GRAVITY);
   menu.getMenu().add(0,1,0,"글자 작게");menu.getMenu().add(0,2,1,"글자 크게");
   menu.setOnMenuItemClickListener(item->{font(item.getItemId()==1?-1:1);return true;});menu.show();
  });
  TransferViews.describe(fontButton,"글자 크기");fontButton.setTag("reading-font");
  action(controls,fontButton,0xff101925);fontButton.setTextSize(14);
  Button files=a.button("파일함",v->a.remoteFiles.show());files.setTag("header-files");
  action(controls,files,0xff101925);
  Button settings=a.button("설정",v->a.connectionSettings.show());settings.setTag("header-settings");
  TransferViews.describe(settings,"연결 설정");action(controls,settings,0xff101925);
  HorizontalScrollView toolbar=new HorizontalScrollView(a);
  toolbar.setTag("reading-toolbar");toolbar.setFillViewport(true);toolbar.setHorizontalScrollBarEnabled(false);
  toolbar.addView(controls,new HorizontalScrollView.LayoutParams(-1,-2));addView(toolbar,new LayoutParams(-1,a.dp(48)));
  scroll=new ScrollView(a){
   @Override protected void onSizeChanged(int w,int h,int oldw,int oldh){
    // Capture the previous viewport BEFORE IME/rotation changes its height.
    // Content may not update at all while the keyboard is being opened.
    boolean preserve=body!=null&&oldh>0;
    boolean editing=preserve&&a.actions.hasFocus();
    boolean bottom=preserve&&!editing&&!hasSelection()&&(pendingRestore!=null?restoreBottom:getScrollY()+oldh>=content.getHeight()-activity.dp(72));
    int y=pendingRestore!=null?restoreY:getScrollY();
    Anchor anchor=pendingRestore!=null?restoreAnchor:anchorAt(y);
    super.onSizeChanged(w,h,oldw,oldh);
    if(editing){cancelRestore();revealEditor(a.actions.findFocus());}
    else if(preserve)restoreAfterLayout(bottom,y,anchor);
   }
   @Override public boolean requestChildRectangleOnScreen(View child,android.graphics.Rect rectangle,boolean immediate){
    // TextView resets its collapsed caret during setText. It must not scroll the viewer.
    // Keep Android's normal auto-scroll for an actual text selection/selection handle.
    return body!=null&&(hasSelection()||a.actions.hasFocus())&&super.requestChildRectangleOnScreen(child,rectangle,immediate);
   }
  };scroll.setFillViewport(false);scroll.setClipToPadding(false);scroll.setSmoothScrollingEnabled(false);
  scroll.setOnScrollChangeListener((View.OnScrollChangeListener)(v,x,y,oldX,oldY)->{
   scheduleRead();
   updateLatestButton();
   if(!restoringScroll&&y<oldY&&y<=a.dp(128))expandEarlier();
  });
  scroll.setOnTouchListener((v,event)->{if(event.getActionMasked()==MotionEvent.ACTION_DOWN)cancelRestore();return false;});
  body=new TextView(a);body.setTextColor(a.FG);fontSp=a.prefs.getInt("reading-font",16);body.setTextSize(fontSp);body.setTypeface(Typeface.MONOSPACE);body.setPadding(a.dp(12),a.dp(12),a.dp(12),a.dp(20));body.setLineSpacing(a.dp(5),1f);body.setTextIsSelectable(true);body.setRevealOnFocusHint(false);body.setHorizontallyScrolling(false);body.setBreakStrategy(android.text.Layout.BREAK_STRATEGY_HIGH_QUALITY);body.setTag("reading-body");
  content=new LinearLayout(a);content.setOrientation(VERTICAL);content.addView(body,new LayoutParams(-1,-2));tables=new TableTranscript(this);content.addView(tables.root,new LayoutParams(-1,-2));scroll.addView(content,new ScrollView.LayoutParams(-1,-2));
  requests=new FrameLayout(a);requests.addView(a.actions,new FrameLayout.LayoutParams(-1,-2));content.addView(requests,new LayoutParams(-1,-2));
  FrameLayout timeline=new FrameLayout(a);
  timeline.addView(scroll,new FrameLayout.LayoutParams(-1,-1));
  latestButton=a.button("최신 ↓",v->latest());latestButton.setTag("conversation-latest");
  latestButton.setContentDescription("최신 내용으로 이동");latestButton.setVisibility(GONE);
  TransferViews.round(latestButton,0xff2d514f,22);
  FrameLayout.LayoutParams latestPosition=new FrameLayout.LayoutParams(-2,a.dp(48),Gravity.END|Gravity.BOTTOM);
  latestPosition.setMarginEnd(a.dp(8));latestPosition.bottomMargin=a.dp(8);
  timeline.addView(latestButton,latestPosition);addView(timeline,new LayoutParams(-1,0,1));
  readNotice=a.row();readNotice.setTag("conversation-read-notice");readNoticeText=a.label("",12,0xffffd18a);readNoticeText.setMaxLines(3);readNoticeText.setEllipsize(TextUtils.TruncateAt.END);readNotice.addView(readNoticeText,new LayoutParams(0,-2,1));retryButton=a.button("다시 시도",v->retryConversation());retryButton.setTag("conversation-retry");readNotice.addView(retryButton,new LayoutParams(-2,-2));addView(readNotice,new LayoutParams(-1,-2));clear("PC에 연결하면 터미널 내용이 표시됩니다.");
 }
 void preserveLayout(){
  if(content==null||pendingRestore!=null)return;
  int y=scroll.getScrollY();restoreAfterLayout(!activity.actions.hasFocus()&&nearBottom(),y,anchorAt(y));
 }
 void revealEditor(View editor){
  if(editor==null)return;
  editor.post(()->{
   if(!editor.isShown()||!editor.hasFocus())return;
   android.graphics.Rect rect=new android.graphics.Rect();
   editor.getDrawingRect(rect);rect.bottom+=activity.dp(54);
   editor.requestRectangleOnScreen(rect,true);
  });
 }
 void showRequest(View card){
  selectMode(true);cancelRestore();
  scroll.post(()->{
   if(!card.isShown())return;
   android.graphics.Rect rect=new android.graphics.Rect();card.getDrawingRect(rect);
   content.offsetDescendantRectToMyCoords(card,rect);scroll.scrollTo(0,Math.max(0,rect.top-activity.dp(8)));
  });
 }
 void selectMode(boolean conversation){
  modeChosen=true;
  if(conversationMode==conversation)return;
  conversationMode=conversation;render(false);
 }
 void showTerminal(){selectMode(false);}
 boolean hasSelection(){return conversationMode?tables!=null&&tables.selected():body.hasSelection();}
 void latest(){historyLoading=false;tables.clearSelection();if(body.getText() instanceof Spannable)Selection.removeSelection((Spannable)body.getText());render(true);}
 void font(int delta){fontSp=Math.max(12,Math.min(28,fontSp+delta));preserveLayout();body.setTextSize(fontSp);tables.font();activity.prefs.edit().putInt("reading-font",fontSp).apply();}
 void clear(String message){clear(message,false);}
 void clear(String message,boolean loadingChat){
  model="";
  activity.updateWeekly(null);tables.clear();body.setVisibility(VISIBLE);
  hasRendered=false;renderedTerminal=renderedTerminalSession="";renderedThread=renderedSession=renderedSource="";
  conversationAtBottom=true;conversationY=0;conversationAnchor=null;cancelRestore();
  finishReadRetry();
  if(activity.actions!=null)activity.actions.clear();
  thread="";session="";source="record";newConversation=false;startPending=false;readOnly=false;terminalText="";
  originalMessages=null;messages=null;modeChosen=false;conversationMode=loadingChat;
  resetHistory();
  latestButton.setVisibility(GONE);conversationButton.setSelected(loadingChat);terminalButton.setSelected(!loadingChat);
  activity.updateInputTools(loadingChat);conversationButton.setEnabled(true);
  setReadError(ConversationStatus.error(null),false);showReadError=false;renderReadNotice();body.setText(message);
 }
 void retryConversation(){
  if(retryingRead||!session.equals(activity.selectedId))return;
  if(!activity.ready||activity.link==null){activity.connect();return;}
  retryingRead=true;
  removeCallbacks(showDelayedReadNotice);
  renderReadNotice();
  postDelayed(retryExpired,10000);
  activity.send(MainActivity.obj("op","conversationRetry","id",session));
 }
 void finishReadRetry(){retryingRead=false;removeCallbacks(retryExpired);}
 void failed(String reason){finishReadRetry();model="";historyLoading=false;setReadError(reason,false);readOnly=true;render(false);}
 void resetHistory(){historyRevision="";historyStart=0;historyLoading=false;historyRetry=false;historyExpanded=false;}
 boolean hasRemoteHistory(){return !historyRevision.isEmpty()&&historyStart>0;}
 void historyUnavailable(){
  if(!historyLoading)return;
  historyLoading=false;historyRetry=true;
  tables.controls(conversationHint());
 }
 void setReadError(String error,boolean retainsHistory){
  readError=error;
  if(!retainsHistory||!retainedReadMiss){
   removeCallbacks(showDelayedReadNotice);
   showReadError=!retainsHistory&&!error.isEmpty();
   if(retainsHistory)postDelayed(showDelayedReadNotice,READ_NOTICE_GRACE_MS);
  }
  retainedReadMiss=retainsHistory;
 }
 void renderReadNotice(){
  boolean show=conversationMode&&(retryingRead||showReadError);
  retryButton.setVisibility(retryingRead?GONE:VISIBLE);
  if(show){
   String notice=retryingRead?"대화 기록을 다시 확인하고 있습니다…":retainedReadMiss?"최신 대화 기록을 갱신하지 못했습니다. 마지막으로 읽은 대화를 표시합니다.":readError;
   if(!TextUtils.equals(readNoticeText.getText(),notice))readNoticeText.setText(notice);
  }
  readNotice.setVisibility(show?VISIBLE:GONE);
 }
 void update(JSONObject frame){
  String nextSession=frame.optString("id",activity.selectedId);boolean sameSession=session.equals(nextSession);session=nextSession;
  if(!sameSession){finishReadRetry();terminalText="";model="";}
  if(frame.optBoolean("complete",true))terminalText=frame.optString("text");
  sourceColumns=frame.optInt("columns");sourceRows=frame.optInt("rows");
  if(!sameSession){thread="";source="unavailable";originalMessages=null;messages=null;newConversation=false;startPending=false;earlierOmitted=false;resetHistory();setReadError(ConversationStatus.error(null),false);}
  if(frame.has("conversation")){
   JSONObject conversation=frame.optJSONObject("conversation");model=ConversationStatus.model(conversation);
   boolean original=ConversationStatus.available(conversation);newConversation=ConversationStatus.starting(conversation);startPending=newConversation&&conversation.optString("readState").equals("pending");boolean available=original||newConversation;
   readOnly=!available||conversation.optBoolean("readOnly");
   if(available){
    finishReadRetry();
    activity.updateWeekly(conversation);source=startPending?"starting":conversation.optString("source","record");
    String nextThread=conversation.optString("id");JSONArray received=conversation.optJSONArray("messages");
    String nextRevision=conversation.optString("historyRevision");
    if(!thread.equals(nextThread)||!historyRevision.equals(nextRevision))resetHistory();
    historyRevision=nextRevision;historyStart=conversation.optInt("historyStart");
    if(frame.optInt("historyPrepended")>0){historyExpanded=historyLoading;historyLoading=false;historyRetry=false;}
    if(received!=originalMessages||!thread.equals(nextThread)){
     thread=nextThread;originalMessages=received;
     projectMessages();
    }
    earlierOmitted=conversation.optBoolean("earlierOmitted");
   }
   else if(!sameSession||messages==null){source="unavailable";thread="";originalMessages=new JSONArray();messages=originalMessages;earlierOmitted=false;}
   // A short read miss does not interrupt an existing transcript. The read state
   // still takes effect immediately for acknowledgement and record-dependent actions.
   boolean retainsHistory=!available&&sameSession&&!thread.isEmpty()&&originalMessages!=null&&originalMessages.length()>0;
   setReadError(available?"":ConversationStatus.error(conversation),retainsHistory);
   if(!modeChosen&&(conversation!=null||!hasRendered))conversationMode=conversation!=null;
  }else if(!hasRendered&&conversationMode&&!modeChosen){
   // The compact terminal frame can beat the verified conversation by one packet.
   return;
  }
  conversationButton.setEnabled(true);
  render(false);
 }
 void render(boolean jump){
  activity.updateInputTools(conversationMode);
  renderReadNotice();
  boolean sameThread=session.equals(renderedSession)&&thread.equals(renderedThread)&&source.equals(renderedSource);
  boolean modeChanged=!hasRendered||conversationMode!=renderedConversation;
  boolean sameDisplay=conversationMode?sameThread:session.equals(renderedTerminalSession);
  if(!jump&&!modeChanged&&sameDisplay&&hasSelection())return;
  boolean bottom=pendingRestore!=null?restoreBottom:!activity.actions.hasFocus()&&nearBottom();
  int y=pendingRestore!=null?restoreY:scroll.getScrollY();
  Anchor anchor=pendingRestore!=null?restoreAnchor:anchorAt(y);
  if(modeChanged&&renderedConversation&&sameThread){
   conversationAtBottom=bottom;conversationY=y;conversationAnchor=anchor;
  }
  boolean changed=modeChanged;
  if(conversationMode){
   if(!sameThread){
    tables.clear();conversationAtBottom=true;conversationY=0;conversationAnchor=null;
    renderedSession=session;renderedThread=thread;renderedSource=source;
   }
   if(modeChanged){
    bottom=conversationAtBottom;y=conversationY;anchor=conversationAnchor;
   }
   if(!sameThread){bottom=true;anchor=null;}
   String hint=conversationHint();
   if(jump)historyExpanded=false;
   if(historyExpanded&&messages!=null){
    changed=tables.prepend(messages,hint)||changed;
    if(anchor!=null)bottom=false;
    historyExpanded=false;
   }else changed=(jump?tables.latest(messages,hint):tables.update(messages,bottom,hint))||changed||!sameThread;
   if(!jump&&!sameThread&&!historyRevision.isEmpty()&&activity.link!=null){
    View unread=tables.answerRow(activity.link.firstUnreadInWindow(session,thread,originalMessages));
    if(unread!=null){bottom=false;anchor=new Anchor(unread,0);}
   }
   if(!tables.active())tables.root.setVisibility(VISIBLE);
   if(body.getVisibility()!=GONE)body.setVisibility(GONE);
  }else{
   String value=terminalText.isEmpty()?"터미널 출력을 기다리고 있습니다.":terminalText;
   if(!value.equals(renderedTerminal)||modeChanged){
    body.setText(value);renderedTerminal=value;changed=true;
   }
   renderedTerminalSession=session;
   if(tables.active())tables.root.setVisibility(GONE);
   if(body.getVisibility()!=VISIBLE)body.setVisibility(VISIBLE);
   if(modeChanged){bottom=true;anchor=null;}
  }
  if(modeChanged){
   conversationButton.setSelected(conversationMode);terminalButton.setSelected(!conversationMode);
  }
  hasRendered=true;renderedConversation=conversationMode;
  updateLatestButton();
  if(changed||jump)restoreAfterLayout(jump||bottom,y,anchor);
  else scheduleRead();
 }
 String conversationHint(){
  if(messages==null||messages.length()==0)
   return !readError.isEmpty()?"아직 불러온 대화가 없습니다.":newConversation
    ?(startPending?"새 대화의 원본 연결을 확인하고 있습니다.":"새 Codex 대화입니다. 아래에 첫 메시지를 입력해 주세요.")
    :"아직 기록된 대화가 없습니다.";
  return earlierOmitted?"최근 대화가 표시됩니다. 이전 기록은 PC에 보관되어 있습니다.":"";
 }
 void expandEarlier(){
  if(!conversationMode||pendingRestore!=null||messages==null||hasSelection()||historyLoading)return;
  if(!tables.window.hasEarlier()){
   if(hasRemoteHistory()&&activity.link!=null&&activity.link.requestHistory(session)){
    historyLoading=true;historyRetry=false;tables.controls(conversationHint());
   }
   return;
  }
  int y=scroll.getScrollY();
  Anchor anchor=anchorAt(y);
  if(tables.loadEarlier(messages))restoreAfterLayout(false,y,anchor);
 }
 boolean nearBottom(){return scroll.getScrollY()+scroll.getHeight()>=content.getHeight()-activity.dp(72);}
 void updateLatestButton(){
  boolean readable=hasRendered&&(conversationMode?messages!=null&&messages.length()>0:!terminalText.isEmpty());
  boolean hiddenBelow=content.getHeight()-scroll.getHeight()-scroll.getScrollY()>activity.dp(4);
  latestButton.setVisibility(readable&&hiddenBelow?VISIBLE:GONE);
 }
 Anchor anchorAt(int y){
  if(tables==null||!tables.active())return null;
  // A new transcript row or completion of another question can move the
  // editor. Preserve the same visible card, including an unfinished IME edit.
  int base=requests.getTop()+activity.actions.getTop();Anchor visibleCard=null;
  for(int i=0;i<activity.actions.getChildCount();i++){
   View card=activity.actions.getChildAt(i);
   int top=base+card.getTop();
   if(base+card.getBottom()<=y||top>=y+scroll.getHeight())continue;
   if(card.hasFocus())return new Anchor(card,y-top);
   if(top<=y)visibleCard=new Anchor(card,y-top);
  }
  if(visibleCard!=null)return visibleCard;
  View row=tables.anchorAt(y);
  return row==null?null:new Anchor(row,y-tables.root.getTop()-row.getTop());
 }
 final Runnable deliveryNotice=this::updateDeliveryNotice;
 void updateDeliveryNotice(){
  if(activity.link!=null&&originalMessages!=null&&!thread.isEmpty()){projectMessages();render(false);}
 }
 void scheduleNotice(){
  removeCallbacks(deliveryNotice);
  if(activity.link==null)return;
  long delay=activity.link.sentMessages.nextNotice(session,thread);
  if(delay>0)postDelayed(deliveryNotice,delay);
 }
 void projectMessages(){
  messages=activity.link!=null?activity.link.sentMessages.project(session,thread,originalMessages):originalMessages;
  scheduleNotice();
 }
 void refreshSent(){if(activity.link!=null&&!thread.isEmpty()&&originalMessages!=null){projectMessages();render(true);}}
 void cancelRestore(){
  if(pendingRestore!=null){if(scroll.getViewTreeObserver().isAlive())scroll.getViewTreeObserver().removeOnPreDrawListener(pendingRestore);pendingRestore=null;}
  restoreAnchor=null;
 }
 void restoreAfterLayout(boolean bottom,int y,Anchor anchor){
  cancelRestore();restoreBottom=bottom;restoreY=y;restoreAnchor=anchor;
  pendingRestore=()->{
   boolean toBottom=restoreBottom;int position=restoreY;Anchor saved=restoreAnchor;cancelRestore();
   if(!toBottom&&saved!=null&&saved.row.getParent()==tables.root)
    position=tables.root.getTop()+saved.row.getTop()+saved.offset;
   if(!toBottom&&saved!=null&&saved.row.getParent()==activity.actions)
    position=requests.getTop()+activity.actions.getTop()+saved.row.getTop()+saved.offset;
   // scrollTo preserves focus and the user's text selection.
   restoringScroll=true;
   try{scroll.scrollTo(0,toBottom?Math.max(0,content.getHeight()-scroll.getHeight()):position);}
   finally{restoringScroll=false;}
   updateLatestButton();scheduleRead();return true;
  };
  scroll.getViewTreeObserver().addOnPreDrawListener(pendingRestore);scroll.invalidate();
 }
 @Override protected void onAttachedToWindow(){
  super.onAttachedToWindow();scheduleNotice();
  if(retainedReadMiss&&!showReadError){removeCallbacks(showDelayedReadNotice);postDelayed(showDelayedReadNotice,READ_NOTICE_GRACE_MS);}
 }
 @Override protected void onDetachedFromWindow(){pauseReading();cancelRestore();removeCallbacks(showDelayedReadNotice);removeCallbacks(deliveryNotice);super.onDetachedFromWindow();}}
