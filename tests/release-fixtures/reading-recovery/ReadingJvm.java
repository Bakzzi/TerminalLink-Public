package com.terminallink.remote;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.*;
import org.json.*;

// Run the production reconciliation, row/table binding, read grace, and scroll
// decisions. Only Android widgets, drawing, and transport are stand-ins.
class ReadingView extends View {
 final MainActivity activity=new MainActivity();
 final TextView retryButton=new TextView(),body=new TextView(),readNoticeText=new TextView(),readNotice=new TextView(),conversationButton=new TextView(),terminalButton=new TextView(),latestButton=new TextView();
 final Widget scroll=new Widget(),content=new Widget(),requests=new Widget();
 final TableTranscript tables=new TableTranscript(this);
 int sourceColumns,sourceRows;
 ViewTreeObserver.OnPreDrawListener pendingRestore;
 boolean restoreBottom;
 int restoreY;
 Anchor restoreAnchor;
 /* READING_FIELDS */
 /* READING_METHODS */
 long clock,noticeAt;
 Runnable notice;
 boolean postDelayed(Runnable callback,long delayMs){notice=callback;noticeAt=clock+delayMs;return true;}
 boolean removeCallbacks(Runnable callback){if(notice!=callback)return false;notice=null;return true;}
 void advance(long ms){clock+=ms;if(notice!=null&&noticeAt<=clock){Runnable callback=notice;notice=null;callback.run();}}
 void draw(){if(pendingRestore!=null)pendingRestore.onPreDraw();}
 boolean isShown(){return true;}
 void scheduleRead(){}
}

class MainActivity {
 LinearLayout actions=new LinearLayout(this);
 String selectedId="tab-a",draft="keep my draft";
 boolean resumed=true,windowFocus=true,ready=true;
 int retries;String composer="";
 static JSONObject obj(Object... fields){return new JSONObject();}
 void setComposerStatus(String status){composer=status;}
 void send(JSONObject message){retries++;}
 void connect(){}
 Link link=new Link();
 void updateInputTools(boolean conversation){}
 void updateWeekly(JSONObject conversation){}
 boolean hasWindowFocus(){return windowFocus;}
 int dp(int value){return value;}
}
class Link {
 SentMessages sentMessages=new SentMessages();
 Map<Long,String> acknowledged=new HashMap<>();
 String readSession="",readThread="";
 long unread;
 boolean historyRequested;
 boolean requestHistory(String id){historyRequested=true;return true;}
 long firstUnreadInWindow(String id,String thread,JSONArray rows){return unread;}
 void readVisibleAnswers(String session,String thread,Map<Long,String> answers){
  readSession=session;readThread=thread;acknowledged.putAll(answers);
 }
}
class SentMessages {
 int projections;
 long nextNotice(String session,String thread){return 0;}
 JSONArray project(String session,String thread,JSONArray messages){projections++;return messages;}
}
class EventStream {
 /* EVENT_MERGE */
}
class SecureClient {
 static String hex(byte[] bytes){return HexFormat.of().withUpperCase().formatHex(bytes);}
}

class View {
 boolean focus;boolean hasFocus(){return focus;}
 static final int VISIBLE=0,GONE=8;
 LinearLayout parent;
 int visibility=VISIBLE,top,bottom,visibleTop,visibleBottom=1000000;
 boolean actuallyVisible=true;
 void setVisibility(int value){visibility=value;}
 int getVisibility(){return visibility;}
 int getTop(){return top;}
 int getBottom(){return bottom;}
 Object getParent(){return parent;}
 boolean getLocalVisibleRect(Rect bounds){
  if(!actuallyVisible||visibility==GONE)return false;
  bounds.top=visibleTop;bounds.bottom=visibleBottom;return bounds.bottom>bounds.top;
 }
}
class ViewTreeObserver {
 interface OnPreDrawListener {boolean onPreDraw();}
 boolean isAlive(){return true;}
 void addOnPreDrawListener(OnPreDrawListener callback){}
 void removeOnPreDrawListener(OnPreDrawListener callback){}
}
class Widget extends View {
 final ViewTreeObserver observer=new ViewTreeObserver();
 int y,height=500,scrolls;
 int getScrollY(){return y;}
 int getHeight(){return height;}
 void scrollTo(int x,int y){this.y=y;scrolls++;}
 void invalidate(){}
 ViewTreeObserver getViewTreeObserver(){return observer;}
}
class Rect {int top,bottom;}
class TextView extends Widget {
 String text="";
 boolean selected;
 void setEnabled(boolean value){}
 void setText(CharSequence value){text=value.toString();}
 CharSequence getText(){return text;}
 void setAlpha(float value){}
 void setSelected(boolean value){}
 void setTextColor(int value){}
 void setTypeface(Typeface face,int style){}
 Object getLayout(){return this;}
 boolean hasSelection(){return selected;}
}
class LinearLayout extends Widget {
 static final int VERTICAL=1;
 static class LayoutParams {LayoutParams(int width,int height){}}
 final List<View> children=new ArrayList<>();
 LinearLayout(MainActivity activity){}
 void setLayoutParams(LayoutParams params){}
 void setOrientation(int orientation){}
 void setPadding(int a,int b,int c,int d){}
 void setTag(String tag){}
 int getChildCount(){return children.size();}
 View getChildAt(int index){return children.get(index);}
 void addView(View view,LayoutParams params){insert(children.size(),view);}
 void insert(int index,View view){children.add(index,view);view.parent=this;relayout();}
 void removeViewAt(int index){children.remove(index).parent=null;relayout();}
 void removeViews(int start,int count){for(int i=0;i<count;i++)removeViewAt(start);}
 void relayout(){for(int i=0;i<children.size();i++){View child=children.get(i);child.top=i*30;child.bottom=child.top+30;}}
}
class TextUtils {static boolean equals(CharSequence a,CharSequence b){return Objects.equals(a,b);}}
class Typeface {static final Typeface DEFAULT=new Typeface();static final int BOLD=1;}
interface Spannable extends CharSequence {}
class Selection {static void removeSelection(Spannable value){}}
class RequestTracker {
 static String digest(String text){
  try {
   return HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(text.getBytes(StandardCharsets.UTF_8)));
  }catch(Exception ex){throw new AssertionError(ex);}
 }
}

class TableTranscript {
 final ReadingView owner;
 final MainActivity activity;
 final LinearLayout root;
 final TextView earlier=new TextView(),notice=new TextView();
 final ArrayList<TextView> texts=new ArrayList<>();
 final ArrayList<Grid> grids=new ArrayList<>();
 final TranscriptWindow<Row> window;
 int created,bound,moved;
 TableTranscript(ReadingView reading){
  owner=reading;activity=reading.activity;root=new LinearLayout(activity);root.setVisibility(View.GONE);
  root.insert(0,earlier);root.insert(1,notice);
  window=new TranscriptWindow<>(new TranscriptWindow.Rows<Row>(){
   public Row create(JSONObject message){created++;return new Row(message);}
   public void bind(Row row,JSONObject message){bound++;row.bind(message);}
   public void insert(int index,Row row){root.insert(index+2,row.view);}
   public void remove(int index,Row row){root.removeViewAt(index+2);row.drop();}
   public void move(int from,int to,Row row){moved++;root.removeViewAt(from+2);root.insert(to+2,row.view);}
  });
 }
 TextView text(CharSequence value){TextView view=new TextView();view.setText(value);texts.add(view);return view;}
 final class Grid extends LinearLayout {
  final MarkdownTables.Block block;
  final Widget scroll=new Widget();
  final List<TextView[]> rows=new ArrayList<>();
  Grid(MarkdownTables.Block block){super(activity);this.block=block;rows.add(new TextView[block.align.length]);}
  void activate(boolean enabled){if(!enabled)rows.clear();}
 }
 String summary(){
  StringBuilder text=new StringBuilder();
  for(int i=0;i<window.size();i++)text.append(window.row(i).message.optString("text")).append('\n');
  return text.toString();
 }
 /* TABLE_METHODS */
}

public class ReadingJvm {
 static void check(boolean valid,String message){if(!valid)throw new AssertionError(message);System.out.println("PASS "+message);}
 static JSONObject obj(Object... pairs){
  JSONObject json=new JSONObject();for(int i=0;i<pairs.length;i+=2)json.put((String)pairs[i],pairs[i+1]);return json;
 }
 static JSONObject question(long sequence){return obj("role","user","text","Question "+sequence,"sequence",sequence);}
 static JSONObject answer(long sequence,String phase,String text){return obj("role","assistant","phase",phase,"text",text,"sequence",sequence);}
 static JSONObject chat(String thread,JSONArray rows){return obj("id",thread,"source","record","readState","ready","messages",rows);}
 static JSONObject chat(String thread,String answer){return chat(thread,new JSONArray().put(question(1)).put(answer(2,"final",answer)));}
 static JSONObject frame(String tab,Object chat){return obj("id",tab,"text","terminal progress","conversation",chat);}
 static JSONArray copy(JSONArray rows){
  JSONArray copy=new JSONArray();for(int i=0;i<rows.length();i++)copy.put(rows.get(i));return copy;
 }

 static void readRecovery(){
  ReadingView cold=new ReadingView();
  JSONObject miss=obj("source","unavailable","readState","failed","readError","lookup failed");
  cold.update(frame("tab-a",miss));cold.retryConversation();cold.retryConversation();
  check(cold.activity.retries==1&&cold.activity.composer.isEmpty()&&cold.retryButton.visibility==View.GONE&&!cold.readNoticeText.text.contains("lookup failed"),
   "One refresh replaces the old error and never leaves a retry message in the composer");
  cold.update(frame("tab-a",miss));cold.advance(20000);
  check(cold.retryButton.visibility==View.VISIBLE&&cold.readNoticeText.text.contains("lookup failed"),"An unanswered retry restores an actionable notice");
  cold.retryConversation();cold.update(frame("tab-a",chat("thread-a","Recovered")));cold.advance(20000);
  check(cold.readNotice.visibility==View.GONE&&cold.activity.composer.isEmpty(),"Recovery retires the retry notice and timeout");
  cold.update(frame("tab-a",miss));cold.advance(20000);cold.retryConversation();cold.update(frame("tab-b",miss));
  check(cold.retryButton.visibility==View.VISIBLE,"A retry cannot suppress another tab's controls");
  for(String answer:new String[]{"Original answer","| column | value |\n| --- | --- |\n| x | y |"}){
   ReadingView v=new ReadingView();JSONObject ready=chat("thread-a",answer);v.update(frame("tab-a",ready));v.draw();
   String original=v.tables.summary();int created=v.tables.created,bound=v.tables.bound,scrolls=v.scroll.scrolls;JSONArray rows=v.messages;
   for(Object failure:new Object[]{obj("id","unavailable:session-a","source","unavailable","readState","failed","readError","Temporary read failure"),JSONObject.NULL}){
    v.update(frame("tab-a",failure));
    check(v.messages==rows&&v.tables.summary().equals(original)&&v.tables.created==created&&v.tables.bound==bound&&v.scroll.scrolls==scrolls,
      "Read loss retains the rendered rows and scroll position without rebuilding");
    check(!v.readError.isEmpty()&&v.readOnly&&v.readNotice.visibility==View.GONE&&v.activity.draft.equals("keep my draft"),
      "A brief read miss blocks record authority while leaving the draft and banner intact");
    v.acknowledgeVisible();check(v.activity.link.acknowledged.isEmpty(),"A retained transcript does not grant visible receipt authority");
   }
   v.advance(2500);v.update(frame("tab-a",ready));v.advance(1500);
   check(v.readError.isEmpty()&&v.tables.created==created&&v.readNotice.visibility==View.GONE,"Recovery within the grace period cancels the notice without rebind");
   v.update(frame("tab-a",JSONObject.NULL));v.advance(2000);v.update(frame("tab-a",JSONObject.NULL));v.advance(999);
   check(v.readNotice.visibility==View.GONE,"Repeated misses do not extend or shorten the current grace period");
   v.advance(1);check(v.readNotice.visibility==View.VISIBLE&&v.readNoticeText.text.startsWith("최신 대화 기록")&&v.tables.summary().equals(original),
      "An ongoing read miss shows a separate warning and keeps the transcript");
   v.update(frame("tab-a",ready));check(v.readNotice.visibility==View.GONE&&v.tables.bound==bound,"Recovery removes a visible warning without rebind");
   v.update(frame("tab-a",JSONObject.NULL));v.failed("연결이 끊겼습니다.");v.advance(3000);
   check(v.readNotice.visibility==View.VISIBLE&&v.readNoticeText.text.equals("연결이 끊겼습니다."),"A real disconnect is immediate and cancels the delayed warning");
   v.update(frame("tab-a",chat("thread-a","New final answer")));check(v.tables.summary().contains("New final answer")&&v.tables.bound==bound+1,"A changed final is rebound on recovery");
   v.update(frame("tab-a",JSONObject.NULL));v.update(frame("tab-b",JSONObject.NULL));v.advance(3000);
   check(v.tables.window.size()==0&&v.thread.isEmpty()&&v.readNoticeText.text.startsWith("대화를 읽지 못했습니다"),
      "Another native tab inherits neither retained history nor the delayed warning");
   v.update(frame("tab-b",chat("thread-b","Other thread")));v.update(frame("tab-b",obj("id","start:new","source","start","readState","empty","messages",new JSONArray())));
   check(v.tables.window.size()==0&&v.newConversation,"A confirmed new thread clears the prior transcript");
  }
  ReadingView v=new ReadingView();v.selectMode(true);v.update(frame("tab-a",JSONObject.NULL));
  check(v.tables.window.size()==0&&v.readNotice.visibility==View.VISIBLE,"Initial failure appears in the notice outside the transcript");
 }

 static void transcriptPaging() throws JSONException {
  String table="| column | value |\n| --- | --- |\n| x | y |\n";
  JSONArray history=new JSONArray();
  for(int seq=1;seq<=6000;seq++)history.put(seq==5980?answer(seq,"final",table):question(seq));
  JSONObject initial=chat("thread-a",history);
  ReadingView v=new ReadingView();v.update(frame("tab-a",initial));v.draw();
  TableTranscript ui=v.tables;
  check(v.originalMessages==history&&history.length()==6000&&ui.window.size()==40&&ui.created==40&&ui.window.hasEarlier(),
    "The first display binds 40 rows from 6,000 received messages with the full record intact");
  TableTranscript.Row tableRow=ui.window.row(19);
  TableTranscript.Grid grid=tableRow.tables.get(0);
  int scrolls=v.scroll.scrolls;
  v.update(frame("tab-a",initial));v.selectMode(true);v.draw();
  check(ui.created==40&&ui.bound==0&&v.scroll.scrolls==scrolls&&v.activity.link.sentMessages.projections==1,
    "Identical source and same-mode reselect do not project, bind, or scroll again");
  JSONObject metadata=EventStream.merge(initial,obj("id","thread-a","source","record","readState","ready","delta",true,"baseSequence",6000,"firstSequence",1,"working",true,"messages",new JSONArray()));
  v.update(frame("tab-a",metadata));v.draw();
  check(metadata.getJSONArray("messages")==history&&v.activity.link.sentMessages.projections==1&&ui.created==40,
    "Metadata-only deltas retain the array reference through the viewport");
  JSONObject appended=EventStream.merge(metadata,obj("id","thread-a","source","record","readState","ready","delta",true,"baseSequence",6000,"firstSequence",1,
    "messages",new JSONArray().put(answer(6001,"final","Newest result"))));
  v.update(frame("tab-a",appended));v.draw();
  check(appended.getJSONArray("messages").get(5979)==history.get(5979)&&ui.created==41&&ui.bound==0&&ui.window.size()==40&&ui.window.row(18)==tableRow
    &&tableRow.tables.get(0)==grid,"A new final binds one view and reuses the unchanged table");
  JSONArray amended=copy(appended.getJSONArray("messages")).put(5979,answer(5980,"final","Amended prose:\n\n"+table));
  v.update(frame("tab-a",chat("thread-a",amended)));v.draw();
  check(ui.created==41&&ui.bound==1&&tableRow.tables.get(0)==grid,"New prose rebinds one row and reuses its existing equal table");
  v.update(frame("tab-a",chat("thread-a",new JSONArray(amended.toString()))));v.draw();
  check(ui.created==41&&ui.bound==1&&tableRow.tables.get(0)==grid,"An equivalent full record performs no repeated row or table binding");
  View oldTop=ui.window.row(1).view;
  v.scroll.y=oldTop.getTop()+7;v.expandEarlier();v.draw();
  check(ui.window.size()==80&&ui.created==81&&ui.bound==1&&ui.moved==0&&oldTop==ui.window.row(41).view&&v.scroll.y==oldTop.getTop()+7,
    "Loading 40 older rows keeps the old first visible row and its exact pixel offset");
  v.content.height=ui.window.row(ui.window.size()-1).view.getBottom();
  v.selectMode(false);v.draw();v.selectMode(true);v.draw();
  check(ui.window.size()==80&&v.scroll.y==oldTop.getTop()+7&&v.activity.draft.equals("keep my draft"),
    "Switching to terminal and back preserves the loaded history, conversation scroll, and draft");
  v.latest();v.draw();
  check(ui.window.size()==40&&ui.window.row(39).message.optLong("sequence")==6001&&v.originalMessages.length()==6001,
    "Latest restores the 40-row tail without discarding any received history");
 }

 static void exactVisibleRead(){
  JSONObject finalAnswer=answer(2,"final","Exactly this content");
  JSONArray rows=new JSONArray().put(question(1)).put(finalAnswer).put(answer(3,"commentary","Still working"))
    .put(answer(-4,"final","Local only")).put(answer(5,"final_answer","Outside the viewport"));
  ReadingView v=new ReadingView();v.update(frame("tab-a",chat("thread-a",rows)));
  v.acknowledgeVisible();check(v.activity.link.acknowledged.isEmpty(),"An uncommitted layout cannot acknowledge receipts");
  v.draw();
  v.tables.root.visibleTop=90;v.tables.root.visibleBottom=180;
  v.activity.windowFocus=false;v.acknowledgeVisible();
  check(v.activity.link.acknowledged.isEmpty(),"An unfocused viewport cannot acknowledge receipts");
  v.activity.windowFocus=true;v.acknowledgeVisible();
  check(v.activity.link.acknowledged.equals(Map.of(2L,RequestTracker.digest(finalAnswer.getString("text"))))
    &&v.activity.link.readSession.equals("tab-a")&&v.activity.link.readThread.equals("thread-a"),
    "Only the visible verified final carries an ACK with the exact source digest and identity");
 }

 static JSONArray range(int first,int last){
  JSONArray rows=new JSONArray();
  for(int i=first;i<=last;i++)rows.put(i==5998?answer(i,"final","Unread"):question(i));
  return rows;
 }
 static JSONObject slice(String epoch,int first,int last,JSONArray rows){
  return chat("thread-a",rows).put("historyRevision",epoch).put("historyStart",first).put("historyTotal",last);
 }
 static void wirePaging()throws JSONException{
  JSONObject newest=HistoryPages.merge(null,slice("first",5960,6000,range(5961,6000)));
  check(newest.getJSONArray("messages").length()==40,"Initial wire history contains 40 messages");
  ReadingView v=new ReadingView();v.activity.link.unread=5998;v.update(frame("tab-a",newest));
  check(v.restoreAnchor.row==v.tables.window.row(37).view&&!v.restoreBottom,"New history opens at a known unread answer in the initial page");
  v.draw();v.scroll.y=90;
  TableTranscript.Row anchor=v.tables.window.row(1);
  v.expandEarlier();
  check(v.activity.link.historyRequested&&v.historyLoading,"Going above the received window asks PC for one earlier page");
  JSONObject page=obj("thread","thread-a","historyRevision","first","historyStart",5920,"historyEnd",5960,"messages",range(5921,5960));
  check(HistoryPages.prepend(newest,HistoryPages.copy(page).put("historyRevision","stale"))==null,"A late page for another revision never enters the displayed history");
  JSONObject expanded=HistoryPages.prepend(newest,page);
  try{
   JSONObject packet=HistoryPages.copy(page).put("type","historyPage");
   byte[] body=packet.toString().getBytes(StandardCharsets.UTF_8);
   String digest=SecureClient.hex(MessageDigest.getInstance("SHA-256").digest(body));
   ConversationChunks receiver=new ConversationChunks();
   JSONObject complete=receiver.accept(obj("type","conversationChunk","transfer","a".repeat(32),
    "index",0,"data",Base64.getEncoder().encodeToString(body),"last",true,"sha256",digest));
   check(complete!=null&&complete.optString("type").equals("historyPage"),"Verified chunked older history reaches the page handler");
  }catch(Exception e){throw new AssertionError(e);}
  v.update(frame("tab-a",expanded).put("historyPrepended",40));v.draw();
  check(!v.historyLoading&&v.tables.window.size()==80&&v.tables.window.row(41)==anchor&&v.scroll.y==1290,
    "Receiving an earlier page adds 40 rows above the same pixel anchor");
  JSONObject delta=slice("first",6000,6001,range(6001,6001)).put("delta",true).put("baseSequence",6000);
  JSONObject merged=HistoryPages.merge(expanded,delta);
  check(merged.getInt("historyStart")==5920&&merged.getJSONArray("messages").length()==81,
    "Live answer updates preserve the older rows already fetched");
  JSONObject resnapshot=HistoryPages.merge(merged,slice("first",5961,6001,range(5962,6001)));
  check(resnapshot.getInt("historyStart")==5920&&resnapshot.getJSONArray("messages").length()==81,
    "A verified refresh of the same revision preserves earlier pages");
  check(HistoryPages.merge(merged,slice("corrected",5960,6000,range(5961,6000))).getInt("historyStart")==5960,
    "A corrected original replaces the earlier revision without preserving its rows");
 }
 public static void main(String[] args)throws JSONException{
  selectionOrder();readRecovery();transcriptPaging();exactVisibleRead();wirePaging();selectedModel();latestAction();commandDisplay();inlineAnchor();
 }
 static void selectionOrder()throws JSONException{
  HistoryPages.Selection s=new HistoryPages.Selection();
  s.choose("A",true);
  JSONObject late=frame("A",chat("old","Previous answer")).put("selectionToken",s.token);
  check(!s.choose("A",true)&&s.accepts(late),"Tab list refresh preserves the active selection and history");
  s.choose("B",true);
  check(!s.accepts(late),"A late first frame cannot replace a different tab");
  s.choose("A",true);
  JSONObject current=frame("A",chat("current","New answer")).put("selectionToken",s.token);
  check(!s.accepts(late)&&s.accepts(current)&&!s.accepts(obj("id","A")),"Returning to A rejects old and untagged responses");
  s.reset();s.choose("A",true);
  check(!s.accepts(current),"A new connection never reuses the previous selection");
  s.choose("A",false);
  check(s.accepts(obj("id","A"))&&!s.accepts(current)&&!s.accepts(obj("id","B")),"Older connectors retain native tab selection");
  ReadingView v=new ReadingView();v.conversationMode=true;
  v.update(obj("id","A","text","partial","complete",false));
  check(!v.hasRendered&&v.messages==null,"An early compact frame does not flash a missing conversation");
  v.update(current);
  check(v.hasRendered&&v.thread.equals("current")&&v.messages.length()==2,"The first verified message page renders without another poll");
  v.update(frame("A",JSONObject.NULL));
  check(v.conversationMode&&v.messages.length()==2,"An unavailable refresh does not flip a visible chat into terminal mode");
  ReadingView shell=new ReadingView();shell.conversationMode=true;
  shell.update(frame("B",JSONObject.NULL));
  check(!shell.conversationMode,"A newly selected plain shell still opens as a terminal");
 }
 static void inlineAnchor()throws JSONException{
  ReadingView v=new ReadingView();v.update(frame("tab",chat("thread","First response")));v.draw();
  View first=new View(),editing=new View();LinearLayout cards=v.activity.actions;
  cards.insert(0,first);cards.insert(1,editing);
  v.requests.top=200;v.scroll.y=223;v.content.height=730;
  ReadingView.Anchor old=v.anchorAt(223);
  check(old.row==first,"An existing inline question anchors the top of the viewport");
  cards.focus=editing.focus=true;
  check(v.anchorAt(223).row==editing,"A focused inline editor takes precedence over another question");
  v.scroll.y=241;old=v.anchorAt(241);
  check(old.row==editing,"The active card is a scroll anchor independent of history rows");
  v.restoreAfterLayout(false,241,old);cards.removeViewAt(0);v.requests.top=270;v.draw();
  check(v.scroll.y==281,"Transcript growth and another card retiring preserve the active editor offset");
 }
 static void commandDisplay()throws JSONException{
  check(ChatCommands.standalone("/model --reasoning=high")&&ChatCommands.standalone("/model gpt-fixture --reasoning=xhigh")
   &&!ChatCommands.standalone("/model --reasoning=high 설명")&&!ChatCommands.standalone("/model --reasoning=unknown"),
   "Only complete model/effort commands are hidden");
  ReadingView v=new ReadingView();
  JSONArray raw=new JSONArray();
  String[] texts={" /model ","/status","/model gpt-fixture xhigh","/goal pause","/fast on","model",
    "/model 어떻게 써?","/model\nexample","/tmp/config","/unknown","/model\n📎 file.png"};
  for(int i=0;i<texts.length;i++)raw.put(question(i+1).put("text",texts[i]));
  raw.put(answer(12,"final","/model"));
  JSONObject original=chat("thread-a",raw).put("source","remote");
  v.update(frame("tab",original).put("text","› /model"));v.draw();
  check(v.tables.window.size()==7&&v.tables.window.row(0).message==raw.getJSONObject(5)&&
    v.tables.window.row(6).message==raw.getJSONObject(11)&&v.originalMessages==raw&&raw.length()==12,
    "Only standalone user commands are hidden. Ordinary words, examples, paths, attachments and assistant replies remain");
  v.selectMode(false);v.draw();
  check(v.body.getText().toString().equals("› /model"),"The raw terminal still shows slash commands");
  v.selectMode(true);v.draw();
  JSONArray history=range(1,41);
  for(int i=42;i<=86;i++)history.put(question(i).put("text","/model"));
  v.update(frame("tab",chat("thread-b",history)));v.draw();
  check(v.tables.window.size()==40&&v.tables.window.row(0).message.optLong("sequence")==2,
    "Command rows never displace the last 40 loaded conversations");
  v.expandEarlier();v.draw();
  check(v.tables.window.size()==41&&v.tables.window.row(0).message.optLong("sequence")==1,"Earlier messages remain reachable around filtered commands");
  JSONObject page=slice("commands",40,41,new JSONArray().put(question(41).put("text","/model")));
  v.update(frame("tab",page));v.draw();
  check(v.tables.window.size()==0&&v.tables.earlier.visibility==View.VISIBLE&&v.tables.notice.visibility==View.VISIBLE,
    "A page of only commands still offers earlier history without empty chat bubbles");
  JSONObject patch=slice("commands",41,42,new JSONArray().put(answer(42,"final","Following answer"))).put("delta",true).put("baseSequence",41);
  v.update(frame("tab",HistoryPages.merge(page,patch)));v.draw();
  check(v.tables.window.size()==1&&v.tables.window.row(0).message.optLong("sequence")==42&&v.originalMessages.length()==2,
    "A delta after a hidden command keeps original sequence offsets and renders the next answer");
 }
 static void latestAction(){
  ReadingView v=new ReadingView();
  v.content.height=1000;
  v.update(frame("tab-a",chat("thread-a","Most recent answer")));v.draw();
  check(v.scroll.y==500&&v.latestButton.visibility==View.GONE,"Latest is hidden when the final reply is already in view");
  v.scroll.y=320;v.updateLatestButton();
  check(v.latestButton.visibility==View.VISIBLE,"Scrolling above the end reveals Latest without consuming conversation height");
  v.latest();v.draw();
  check(v.scroll.y==500&&v.latestButton.visibility==View.GONE,"Latest returns to the bottom and removes its button");
 }
 static void selectedModel()throws JSONException{
  ReadingView v=new ReadingView();
  JSONObject local=chat("local-thread","Local answer").put("model","gpt-local-fixture").put("reasoningEffort","xhigh");
  v.update(frame("local-window",local));
  v.update(obj("id","local-window","text","Unchanged console output","title","Local title"));
  check(v.model.equals("gpt-local-fixture · xhigh"),"A console update keeps the verified model and reasoning effort together");
  JSONObject change=chat("local-thread",new JSONArray()).put("model","gpt-local-fixture").put("reasoningEffort","medium").put("delta",true).put("baseSequence",2);
  v.update(frame("local-window",HistoryPages.merge(local,change)));
  check(v.model.equals("gpt-local-fixture · medium")&&v.originalMessages==local.getJSONArray("messages"),"Changing only effort preserves the loaded messages");
  v.update(obj("id","remote-window","title","Remote title"));
  check(v.model.isEmpty(),"A different native tab clears the earlier model before its record arrives");
  JSONObject remote=chat("remote-thread","Remote answer").put("model","gpt-remote-fixture").put("source","remote").put("reasoningEffort","ultra");
  v.update(frame("remote-window",remote));
  check(v.model.equals("gpt-remote-fixture · ultra"),"A verified SSH record shows its own model and reasoning effort");
  for(Object invalid:new Object[]{null,JSONObject.NULL,"","high\nunrelated",42}){
   v.update(frame("remote-window",HistoryPages.copy(remote).put("reasoningEffort",invalid)));
   check(v.model.equals("gpt-remote-fixture"),"Old or invalid effort metadata leaves the model alone");
  }
  v.update(frame("remote-window",HistoryPages.copy(remote).put("model","")));
  check(v.model.isEmpty(),"A level cannot appear without a verified model");
  v.update(frame("remote-window",chat("new-thread","Older data").put("source","remote")));
  check(v.model.isEmpty(),"A verified record without model metadata leaves the label blank");
  v.update(frame("remote-window",remote));
  v.update(frame("remote-window",JSONObject.NULL));
  check(v.model.isEmpty()&&v.messages.length()==2,"Temporary read loss hides the model while keeping the transcript");
 }
}
