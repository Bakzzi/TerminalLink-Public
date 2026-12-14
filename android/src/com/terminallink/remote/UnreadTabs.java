package com.terminallink.remote;
import android.content.SharedPreferences;
import android.graphics.Typeface;
import android.text.TextUtils;
import android.view.*;
import android.widget.*;
import java.util.Arrays;
import java.util.regex.Pattern;
import org.json.JSONArray;
import org.json.JSONObject;

// Update only the selector, never the selected session, input draft or transcript.
final class UnreadTabs {
 static final int BLUE=0xff5ca8ff;
 static final int AMBER=0xffffd18a;
 static final Pattern ACTION_TITLE=Pattern.compile("^\\s*(?:\\[[^\\]]{1,12}\\]\\s*)?Action Required\\s*[|·:]\\s*(?=\\S)",Pattern.CASE_INSENSITIVE);
 final MainActivity activity;final SharedPreferences state;final TextView badge;
 final SharedPreferences.OnSharedPreferenceChangeListener listener=(p,key)->schedule();
 final Runnable update=()->{scheduled=false;refresh();};boolean scheduled,closed;boolean[] unread=new boolean[0];
 int[] requests=new int[0];
 String selected="";
 ArrayAdapter<String> adapter;
 UnreadTabs(MainActivity a,LinearLayout row){
  activity=a;state=UnreadAnswers.store(a);state.registerOnSharedPreferenceChangeListener(listener);
  badge=a.label("",12,BLUE);badge.setGravity(Gravity.CENTER);badge.setPadding(a.dp(4),0,a.dp(4),0);badge.setMinWidth(a.dp(36));badge.setTag("unread-tabs");badge.setVisibility(View.GONE);
  badge.setOnClickListener(v->a.windowList.performClick());row.addView(badge,new LinearLayout.LayoutParams(-2,a.dp(48)));
 }
 ArrayAdapter<String> adapter(String[] labels){
  adapter=new ArrayAdapter<String>(activity,android.R.layout.simple_spinner_dropdown_item,labels){
   @Override public boolean areAllItemsEnabled(){return false;}
   @Override public boolean isEnabled(int position){return position<activity.windowIds.length&&!activity.windowIds[position].isEmpty();}
   @Override public View getView(int position,View convert,ViewGroup parent){return decorate(convert,position,false);}
   @Override public View getDropDownView(int position,View convert,ViewGroup parent){return decorate(convert,position,true);}
   View decorate(View existing,int position,boolean dropdown){
    TabRow view=existing instanceof TabRow?(TabRow)existing:new TabRow();
    boolean pending=position<unread.length&&unread[position];
    int count=position<requests.length?requests[position]:0;
    boolean current=dropdown&&position<activity.windowIds.length&&selected.equals(activity.windowIds[position]);
    String name=getItem(position);if(name==null)name="";
    view.bind(ACTION_TITLE.matcher(name).replaceFirst(""),pending,count,current,dropdown);
    return view;
   }
  };refresh();return adapter;
 }
 final class TabRow extends LinearLayout {
  final TextView dot,name,request,arrow;
  TabRow(){
   super(activity);setGravity(Gravity.CENTER_VERTICAL);setMinimumHeight(TransferViews.tabRowHeight(activity));
   dot=activity.label("●",11,BLUE);dot.setGravity(Gravity.CENTER);
   name=activity.label("",14,activity.FG);name.setPadding(0,0,0,0);name.setSingleLine(true);name.setEllipsize(TextUtils.TruncateAt.END);
   request=activity.label("",11,AMBER);request.setSingleLine(true);request.setPadding(activity.dp(6),0,0,0);
   dot.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
   name.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
   request.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
   addView(dot,new LinearLayout.LayoutParams(activity.dp(16),-2));
   addView(name,new LinearLayout.LayoutParams(0,-2,1));
   addView(request,new LinearLayout.LayoutParams(-2,-2));
   arrow=activity.label("▾",15,activity.MUTED);arrow.setGravity(Gravity.CENTER);
   arrow.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
   addView(arrow,new LinearLayout.LayoutParams(activity.dp(20),-2));
  }
  void bind(String title,boolean pending,int count,boolean current,boolean dropdown){
   setPadding(activity.dp(10),0,activity.dp(dropdown?10:4),0);
   arrow.setVisibility(dropdown?View.GONE:View.VISIBLE);
   setBackgroundColor(current?0xff243c43:0x00000000);
   name.setText(title);name.setTypeface(null,pending||current?Typeface.BOLD:Typeface.NORMAL);
   dot.setVisibility(pending?View.VISIBLE:View.GONE);
   String requestLabel=count>0?"요청 "+count+"개":count<0?"요청":"";
   request.setText(requestLabel);request.setVisibility(dropdown&&count!=0?View.VISIBLE:View.GONE);
   setContentDescription(title+(current?", 선택됨":"")+(pending?", 읽지 않은 답변":"")+(count!=0?", "+requestLabel:""));
  }
 }
 void schedule(){if(closed||scheduled)return;scheduled=true;activity.ui.post(update);}
 void refresh(){
  if(closed)return;
  String pc=activity.pin;boolean[] next=new boolean[activity.windowIds.length];int[] nextRequests=new int[next.length];
  int count=0,requestTabs=0;
  for(int i=0;i<next.length;i++){
   String id=activity.windowIds[i];
   next[i]=UnreadAnswers.has(activity,pc,id);if(next[i])count++;
   nextRequests[i]=requestCount(pc,id);if(nextRequests[i]!=0)requestTabs++;
  }
  if(!Arrays.equals(unread,next)||!Arrays.equals(requests,nextRequests)||!selected.equals(activity.selectedId)){
   unread=next;requests=nextRequests;selected=activity.selectedId;
   if(adapter!=null)adapter.notifyDataSetChanged();
  }
  badge.setVisibility(count==0&&requestTabs==0?View.GONE:View.VISIBLE);
  badge.setText(requestTabs>0?"요청 "+requestTabs:"● "+count);badge.setTextColor(requestTabs>0?AMBER:BLUE);
  String description=(requestTabs>0?"요청이 있는 탭 "+requestTabs+"개":"")+(requestTabs>0&&count>0?", ":"")+(count>0?"안 읽은 답변이 있는 탭 "+count+"개":"");
  badge.setContentDescription(description);badge.setTooltipText(description);
 }
 int requestCount(String pc,String id){
  LinkService link=activity.link;
  if(link==null||!link.ready||!pc.equals(link.pin))return 0;
  JSONObject metadata=link.conversations.get(id);
  JSONArray list=metadata==null?null:metadata.optJSONArray("requests");
  if(list!=null&&list.length()>0)return list.length();
  return link.requests.contains(id)?-1:0;
 }
 void close(){closed=true;state.unregisterOnSharedPreferenceChangeListener(listener);activity.ui.removeCallbacks(update);}
}
