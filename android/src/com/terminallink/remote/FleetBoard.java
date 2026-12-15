package com.terminallink.remote;

import android.app.Dialog;
import android.content.res.ColorStateList;
import android.graphics.Insets;
import android.graphics.Typeface;
import android.graphics.drawable.*;
import android.text.TextUtils;
import android.view.*;
import android.widget.*;
import com.terminallink.remote.FleetBoardModel.Group;
import com.terminallink.remote.FleetBoardModel.Task;
import java.util.*;
import org.json.JSONArray;
import org.json.JSONObject;

final class FleetBoard {
 interface Actions {
  void add();
  void edit(String pin);
  void screen(String pin);
  void open(String pin,String sessionId);
  void refresh();
  void closed();
 }
 static final class Pc {
  final String pin,label,info;
  final boolean selected,online;
  final JSONObject snapshot;
  Pc(String pin,String label,boolean selected,boolean online,String info,JSONObject snapshot){
   this.pin=pin==null?"":pin;
   this.label=label==null||label.trim().isEmpty()||label.trim().equals(pin)?"이름 없는 PC":label.trim();
   this.selected=selected;this.online=online;
   this.info=info==null?"":info.trim();
   this.snapshot=snapshot;
  }
  JSONArray windows(){
   return online&&snapshot!=null&&"fleet".equals(snapshot.optString("type"))?snapshot.optJSONArray("windows"):null;
  }
  String state(){return !info.isEmpty()?info:online?"온라인":"오프라인";}
  boolean waiting(){return !online&&("연결 중".equals(info)||"작업 확인 중".equals(info));}
  int percent(String key){
   if(windows()==null)return -1;
   int value=snapshot.optInt(key,-1);
   return value>=0&&value<=100?value:-1;
  }
 }

 private static final int BG=0xff0c121d,CARD=0xff182537,SURFACE=0xff22344b,
  FG=0xffdfe9f5,MUTED=0xffa1b5cb,MINT=0xff8bdad3,AMBER=0xffffd18a,
  RED=0xffffaaa4,BLUE=0xff8bbfff;
 private final MainActivity a;
 private final Actions actions;
 private final Dialog dialog;
 private final TextView summary;
 private final HorizontalScrollView strip;
 private final LinearLayout filters;
 private final Map<String,Button> chips=new LinkedHashMap<>();
 private final ListView list;
 private final Rows rows=new Rows();
 private FleetBoardModel latest=new FleetBoardModel(Collections.emptyList());
 private String filter="";
 private boolean expanded,touching,scrolling,pending;

 FleetBoard(MainActivity a,Actions actions){this(a,actions,false);}
 FleetBoard(MainActivity a,Actions actions,boolean picking){
  this.a=a;this.actions=actions;
  // A poll may arrive between DOWN and UP or during a fling. Hold layout
  // changes until idle, but always authorize a click against the latest data.
  dialog=new Dialog(a,android.R.style.Theme_Material_NoActionBar){
   @Override public boolean dispatchTouchEvent(MotionEvent event){
    int type=event.getActionMasked();
    if(type==MotionEvent.ACTION_DOWN)touching=true;
    boolean handled=super.dispatchTouchEvent(event);
    if(type==MotionEvent.ACTION_UP||type==MotionEvent.ACTION_CANCEL){
     touching=false;
     getWindow().getDecorView().post(FleetBoard.this::applyPending);
    }
    return handled;
   }
  };
  Window window=dialog.getWindow();
  window.addFlags(WindowManager.LayoutParams.FLAG_SECURE);
  window.setDecorFitsSystemWindows(false);
  window.setBackgroundDrawable(new ColorDrawable(BG));
  FrameLayout frame=new FrameLayout(a);
  frame.setOnApplyWindowInsetsListener((v,insets)->{
   Insets safe=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
   v.setPadding(safe.left,safe.top,safe.right,safe.bottom);
   return insets;
  });
  LinearLayout body=new LinearLayout(a){
   @Override protected void onMeasure(int width,int height){
    int w=Math.min(a.dp(680),MeasureSpec.getSize(width));
    super.onMeasure(MeasureSpec.makeMeasureSpec(w,MeasureSpec.EXACTLY),height);
   }
  };
  body.setOrientation(LinearLayout.VERTICAL);
  body.setPadding(a.dp(10),a.dp(4),a.dp(10),a.dp(4));
  frame.addView(body,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER_HORIZONTAL));

  LinearLayout heading=column(),commands=row();
  TextView title=text(19,FG,true);title.setText(picking?"받을 탭 선택":"PC 현황");title.setAccessibilityHeading(true);
  summary=text(12,MUTED,false);
  heading.setGravity(Gravity.CENTER_VERTICAL);
  heading.addView(title,-2,-2);heading.addView(summary,-2,-2);
  commands.addView(button("새로고침",CARD,actions::refresh));
  Button add=button("+ PC",0xff1c4144,actions::add);
  add.setTextColor(MINT);add.setContentDescription("PC 추가");if(!picking)commands.addView(add);
  commands.addView(button("닫기",CARD,dialog::dismiss));
  LinearLayout header=new LinearLayout(a){
   @Override protected void onMeasure(int width,int height){
    // Measure the actual font, including Android's nonlinear scaling.
    commands.measure(0,0);
    float label=Math.max(title.getPaint().measureText(title.getText().toString()),
      summary.getPaint().measureText(summary.getText().toString()));
    boolean split=label+commands.getMeasuredWidth()+a.dp(8)>MeasureSpec.getSize(width);
    if(split!=(getOrientation()==VERTICAL)){
     setOrientation(split?VERTICAL:HORIZONTAL);
     heading.setOrientation(split?HORIZONTAL:VERTICAL);
     heading.setLayoutParams(split?new LayoutParams(-1,-2):weight());
     summary.setPadding(split?a.dp(12):0,0,0,0);
    }
    super.onMeasure(width,height);
   }
  };
  header.setGravity(Gravity.CENTER_VERTICAL);
  header.addView(heading,weight());header.addView(commands,-2,-2);
  body.addView(header);
  strip=new HorizontalScrollView(a);strip.setHorizontalScrollBarEnabled(false);
  filters=row();strip.addView(filters);
  body.addView(strip,new LinearLayout.LayoutParams(-1,-2));
  list=new ListView(a);list.setDivider(null);list.setDividerHeight(0);
  list.setSelector(new ColorDrawable(0));list.setItemsCanFocus(true);list.setAdapter(rows);
  list.setOnScrollListener(new AbsListView.OnScrollListener(){
   public void onScroll(AbsListView v,int first,int visible,int count){}
   public void onScrollStateChanged(AbsListView v,int state){
    scrolling=state!=SCROLL_STATE_IDLE;
    if(!scrolling)v.post(FleetBoard.this::applyPending);
   }
  });
  body.addView(list,new LinearLayout.LayoutParams(-1,0,1));
  dialog.setContentView(frame);
 }

 void show(){
  if(dialog.isShowing())return;
  dialog.setOnDismissListener(d->actions.closed());
  dialog.show();
  dialog.getWindow().setLayout(-1,-1);
  bind(true);
 }
 // The controller already tears down its peers on programmatic closure.
 void dismiss(){touching=scrolling=false;dialog.setOnDismissListener(null);dialog.dismiss();}
 void render(List<Pc> pcs){
  latest=new FleetBoardModel(pcs);
  pending=true;
  applyPending();
 }
 private void applyPending(){
  if(pending&&!touching&&!scrolling&&dialog.isShowing())bind(false);
 }
 private void choose(String pin){
  filter=latest.filter(pin);
  list.smoothScrollBy(0,0);
  bind(true);
 }
 private void updateChips(FleetBoardModel model){
  strip.setVisibility(model.pcs.size()>1?View.VISIBLE:View.GONE);
  List<String> keys=new ArrayList<>();
  keys.add("");keys.addAll(model.pcs.keySet());
  if(!keys.equals(new ArrayList<>(chips.keySet()))){
   chips.clear();filters.removeAllViews();
   for(String key:keys){
    Button chip=button("",CARD,()->choose(key));
    chip.setMaxWidth(a.dp(162));chip.setEllipsize(TextUtils.TruncateAt.MIDDLE);
    filters.addView(chip);chips.put(key,chip);
   }
  }
  for(String key:keys){
   Pc pc=model.pcs.get(key);
   String label=pc==null?"전체 작업 "+model.total:model.names.get(key);
   Button chip=chips.get(key);
   chip.setSelected(key.equals(filter));
   chip.setTextColor(chip.isSelected()?MINT:FG);
   if(!TextUtils.equals(chip.getText(),label))chip.setText(label);
   chip.setContentDescription(pc==null?"전체 작업 "+model.total+"개":label+", "+pc.state()+", 작업 필터");
   if(pc!=null){
    Drawable existing=chip.getCompoundDrawablesRelative()[0];
    GradientDrawable dot=existing instanceof GradientDrawable?(GradientDrawable)existing:null;
    if(dot==null){
     dot=new GradientDrawable();dot.setShape(GradientDrawable.OVAL);
     dot.setSize(a.dp(7),a.dp(7));
     chip.setCompoundDrawablesRelativeWithIntrinsicBounds(dot,null,null,null);
     chip.setCompoundDrawablePadding(a.dp(6));
    }
    dot.setColor(stateColor(pc));
   }
  }
 }

 private void bind(boolean reset){
  pending=false;
  FleetBoardModel model=latest;
  filter=model.filter(filter);
  summary.setText(model.pcs.isEmpty()?"등록된 PC 없음":"온라인 "+model.online+" / "+model.pcs.size());
  updateChips(model);
  List<Row> next=new ArrayList<>();
  boolean many=filter.isEmpty()&&model.pcs.size()>2;
  if(many){
   String label="PC 상태 및 관리   "+(expanded?"접기  ▴":"펼치기  ▾");
   next.add(new Row(TOGGLE,"toggle",old->{
    Button toggle=old==null?button("",CARD,()->{expanded=!expanded;bind(true);}):(Button)old;
    toggle.setText(label);return toggle;
   }));
  }
  if(!many||expanded)for(Pc pc:model.pcs.values()){
   if(!filter.isEmpty()&&!filter.equals(pc.pin))continue;
   next.add(new Row(MACHINE,"pc:"+pc.pin,old->{
    MachineView card=old==null?new MachineView():(MachineView)old;
    card.bind(pc,model.names.get(pc.pin));return card;
   }));
  }
  Map<Group,List<Task>> groups=model.groups(filter);
  for(Map.Entry<Group,List<Task>> entry:groups.entrySet()){
   Group group=entry.getKey();
   String label=group.label+"  "+entry.getValue().size()+"개";
   next.add(new Row(HEADING,group.name(),old->{
    TextView heading=old==null?text(14,FG,true):(TextView)old;
    heading.setAccessibilityHeading(true);heading.setTextColor(accent(group));
    heading.setPadding(a.dp(5),a.dp(13),0,a.dp(5));heading.setText(label);
    return heading;
   }));
   for(Task task:entry.getValue()){
    next.add(new Row(JOB,"job:"+task.pc.pin+":"+task.id,old->{
     TaskView card=old==null?new TaskView():(TaskView)old;
     card.bind(task,model.names.get(task.pc.pin));return card;
    }));
   }
  }
  if(groups.isEmpty()){
   String hint=model.empty(filter);
   next.add(new Row(EMPTY,"empty",old->{
    TextView empty=old==null?text(14,MUTED,false):(TextView)old;
    empty.setGravity(Gravity.CENTER);empty.setPadding(a.dp(12),a.dp(38),a.dp(12),a.dp(24));
    empty.setLineSpacing(a.dp(4),1);empty.setText(hint);return empty;
   }));
  }
  rows.replace(next,reset);
 }
 private void open(String pin,String id){
  if(latest.canOpen(pin,id))actions.open(pin,id);
 }
 private static int stateColor(Pc pc){
  if(pc.online)return MINT;
  return pc.waiting()?AMBER:RED;
 }
 private static int accent(Group group){
  switch(group){
   case REQUEST:return AMBER;
   case ERROR:return RED;
   case UNREAD:return BLUE;
   case WORKING:return MINT;
   default:return MUTED;
  }
 }

 private final class MachineView extends LinearLayout {
  final LinearLayout target=row(),metrics=row();
  final TextView name=text(15,FG,true),status=text(12,MUTED,false);
  final Button screen=button("화면",SURFACE,null),edit=button("관리",SURFACE,null);
  final String[] fields={"cpu","ram","disk"},labels={"CPU","RAM","디스크"};
  final TextView[] usage=new TextView[3];
  final ProgressBar[] bars=new ProgressBar[3];
  MachineView(){
   super(a);setOrientation(VERTICAL);
   setBackground(surface(0xff192a3d,3));
   setPadding(a.dp(7),a.dp(7),a.dp(7),a.dp(9));
   LinearLayout top=row(),detail=column();
   name.setSingleLine(true);name.setEllipsize(TextUtils.TruncateAt.MIDDLE);
   detail.addView(name);detail.addView(status);
   makeTarget(target,0xff192a3d);
   target.setPadding(a.dp(5),a.dp(3),a.dp(5),a.dp(3));
   target.addView(detail,weight());target.addView(arrow());
   top.addView(target,weight());top.addView(screen);top.addView(edit);addView(top);
   for(int i=0;i<fields.length;i++){
    LinearLayout gauge=column();
    gauge.setPadding(a.dp(5),a.dp(2),a.dp(5),a.dp(3));
    usage[i]=text(12,MUTED,false);
    bars[i]=new ProgressBar(a,null,android.R.attr.progressBarStyleHorizontal);
    bars[i].setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
    bars[i].setProgressBackgroundTintList(ColorStateList.valueOf(0xff334760));
    bars[i].setProgressTintList(ColorStateList.valueOf(MINT));
    gauge.addView(usage[i]);
    gauge.addView(bars[i],new LinearLayout.LayoutParams(-1,a.dp(6)));
    metrics.addView(gauge,weight());
   }
   addView(metrics);
  }
  void bind(Pc pc,String label){
   name.setText(label);
   String state=(pc.selected?"현재 PC · ":"")+pc.state();
   status.setText(state);status.setTextColor(stateColor(pc));
   target.setContentDescription(label+", "+state+", PC 열기");
   target.setOnClickListener(v->open(pc.pin,""));
   screen.setEnabled(pc.online);
   screen.setContentDescription(label+" 화면 보기");
   screen.setOnClickListener(v->{if(latest.canScreen(pc.pin))actions.screen(pc.pin);});
   edit.setOnClickListener(v->{if(latest.pcs.containsKey(pc.pin))actions.edit(pc.pin);});
   edit.setContentDescription(label+" 이름 변경 또는 등록 삭제");
   edit.setTooltipText("이름 변경 · 등록 삭제");
   metrics.setVisibility(pc.windows()==null?GONE:VISIBLE);
   for(int i=0;i<fields.length;i++){
    int value=pc.percent(fields[i]);
    usage[i].setText(labels[i]+(value<0?"  —":"  "+value+"%"));
    usage[i].setContentDescription(labels[i]+(value<0?" 사용률 확인 불가":" 사용률 "+value+"%"));
    bars[i].setVisibility(value<0?INVISIBLE:VISIBLE);
    bars[i].setProgress(Math.max(0,value));
   }
  }
 }
 private final class TaskView extends LinearLayout {
  final TextView title=text(15,FG,true),detail=text(12,MUTED,false),badge=text(12,MUTED,true);
  TaskView(){
   super(a);setGravity(Gravity.CENTER_VERTICAL);
   makeTarget(this,CARD);
   setPadding(a.dp(13),a.dp(11),a.dp(11),a.dp(11));
   LinearLayout content=column();
   title.setMaxLines(2);title.setEllipsize(TextUtils.TruncateAt.END);
   detail.setMaxLines(2);detail.setEllipsize(TextUtils.TruncateAt.END);
   content.addView(title);content.addView(detail);
   badge.setGravity(Gravity.END);badge.setPadding(a.dp(6),0,a.dp(8),0);
   badge.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
   addView(content,weight());addView(badge);addView(arrow());
  }
  void bind(Task task,String name){
   String meta=name+(task.agent.isEmpty()?"":" · "+task.agent);
   String age=task.lastActivity();
   String count=task.requests>0?"요청 "+task.requests+"건":"";
   String highlight=task.quiet()?"최근 활동\n"+age:count;
   title.setText(task.title);
   detail.setText(meta+(task.quiet()||age.isEmpty()?"":" · "+age));
   badge.setVisibility(highlight.isEmpty()?GONE:VISIBLE);badge.setTextColor(AMBER);badge.setText(highlight);
   setContentDescription(task.title+", "+meta+", "+task.group.label+
     (count.isEmpty()?"":", "+count)+(age.isEmpty()?"":", 최근 활동 "+age)+", 터미널 열기");
   setOnClickListener(v->open(task.pc.pin,task.id));
  }
 }

 private static final int TOGGLE=0,MACHINE=1,HEADING=2,JOB=3,EMPTY=4;
 private interface Binder {View bind(View old);}
 private static final class Row {
  final int type;
  final String key;
  final Binder binder;
  long id;
  Row(int type,String key,Binder binder){this.type=type;this.key=key;this.binder=binder;}
 }
 private final class Rows extends BaseAdapter {
  private long nextId;
  private List<Row> data=Collections.emptyList();
  @Override public int getCount(){return data.size();}
  @Override public Row getItem(int index){return data.get(index);}
  @Override public int getViewTypeCount(){return 5;}
  @Override public int getItemViewType(int index){return data.get(index).type;}
  @Override public boolean hasStableIds(){return true;}
  @Override public long getItemId(int index){return data.get(index).id;}
  @Override public boolean areAllItemsEnabled(){return false;}
  @Override public boolean isEnabled(int i){return data.get(i).type!=HEADING&&data.get(i).type!=EMPTY;}
  @Override public View getView(int i,View old,ViewGroup parent){return data.get(i).binder.bind(old);}

  void replace(List<Row> next,boolean reset){
   int first=list.getFirstVisiblePosition();
   View top=list.getChildAt(0);
   int y=top==null?0:top.getTop();
   // Keep a previously visible row at the same offset when groups change.
   // At the very top, show newly arrived requests immediately.
   boolean anchor=!reset&&top!=null&&first>=0&&first<data.size()&&(first>0||y<0);
   Map<String,Long> prior=new HashMap<>();
   for(Row row:data)prior.put(row.key,row.id);
   int position=anchor?Math.min(first,next.size()-1):0;
   for(int i=0;i<next.size();i++){
    Row row=next.get(i);
    Long old=prior.get(row.key);row.id=old==null?++nextId:old;
    if(anchor&&row.id==data.get(first).id)position=i;
   }
   data=next;notifyDataSetChanged();
   if(reset||position!=first)list.setSelectionFromTop(position,anchor?y:0);
  }
 }

 private LinearLayout row(){
  LinearLayout view=new LinearLayout(a);view.setGravity(Gravity.CENTER_VERTICAL);return view;
 }
 private LinearLayout column(){
  LinearLayout view=new LinearLayout(a);view.setOrientation(LinearLayout.VERTICAL);return view;
 }
 private static LinearLayout.LayoutParams weight(){return new LinearLayout.LayoutParams(0,-2,1);}
 private TextView text(int size,int color,boolean bold){
  TextView view=new TextView(a);view.setTextSize(size);view.setTextColor(color);
  if(bold)view.setTypeface(null,Typeface.BOLD);
  return view;
 }
 private TextView arrow(){
  TextView view=text(20,MUTED,false);view.setText("›");
  view.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
  return view;
 }
 private Drawable surface(int color,int inset){
  GradientDrawable shape=new GradientDrawable();shape.setCornerRadius(a.dp(11));
  shape.setColor(new ColorStateList(new int[][]{{android.R.attr.state_selected},{}},
    new int[]{0xff26564f,color}));
  RippleDrawable ripple=new RippleDrawable(ColorStateList.valueOf(0x40d4fff9),shape,null);
  return new InsetDrawable(ripple,a.dp(2),a.dp(inset),a.dp(2),a.dp(inset));
 }
 private void makeTarget(View view,int color){
  view.setFocusable(true);view.setMinimumHeight(a.dp(48));view.setBackground(surface(color,2));
 }
 private Button button(String label,int color,Runnable click){
  Button button=new Button(a);
  button.setAllCaps(false);button.setSingleLine(true);button.setTextSize(13);button.setText(label);
  button.setTextColor(new ColorStateList(new int[][]{{-android.R.attr.state_enabled},{}},
    new int[]{0xff859ab2,FG}));
  button.setMinHeight(a.dp(48));button.setMinimumHeight(a.dp(48));
  button.setMinWidth(a.dp(48));button.setMinimumWidth(a.dp(48));
  button.setStateListAnimator(null);button.setElevation(0);button.setBackgroundTintList(null);
  button.setBackground(surface(color,5));button.setPadding(a.dp(11),a.dp(6),a.dp(11),a.dp(6));
  if(click!=null)button.setOnClickListener(v->click.run());
  return button;
 }
}
