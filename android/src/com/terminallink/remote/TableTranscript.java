package com.terminallink.remote;
import android.graphics.Typeface;
import android.graphics.Rect;
import android.graphics.drawable.GradientDrawable;
import android.text.*;
import android.view.*;
import android.widget.*;
import java.util.*;
import org.json.JSONArray;
import org.json.JSONObject;

// Native text and cells only: no WebView, HTML loading, scripts, or network resources.
final class TableTranscript {
 final ReadingView owner;final MainActivity activity;final LinearLayout root;
 final ArrayList<TextView> texts=new ArrayList<>();
 final ArrayList<Grid> grids=new ArrayList<>();
 final TextView measureCell,notice;
 final Button earlier;
 final TranscriptWindow<Row> window;
 final ViewTreeObserver.OnPreDrawListener viewport=()->!refreshViewport();
 static final int CONTENT_START=2;

 TableTranscript(ReadingView view){
  owner=view;activity=view.activity;
  measureCell=new TextView(activity);measureCell.setLayoutParams(new ViewGroup.LayoutParams(-2,-2));measureCell.setBreakStrategy(Layout.BREAK_STRATEGY_HIGH_QUALITY);
  root=new LinearLayout(activity){
   @Override protected void onAttachedToWindow(){super.onAttachedToWindow();getViewTreeObserver().addOnPreDrawListener(viewport);}
   @Override protected void onDetachedFromWindow(){if(getViewTreeObserver().isAlive())getViewTreeObserver().removeOnPreDrawListener(viewport);super.onDetachedFromWindow();}
  };root.setOrientation(LinearLayout.VERTICAL);
  root.setPadding(activity.dp(12),activity.dp(12),activity.dp(12),activity.dp(20));root.setVisibility(View.GONE);
  earlier=activity.button("이전 대화 더 보기",v->owner.expandEarlier());
  earlier.setTag("conversation-earlier");earlier.setVisibility(View.GONE);
  root.addView(earlier,new LinearLayout.LayoutParams(-1,activity.dp(44)));
  notice=activity.label("",14,activity.MUTED);notice.setVisibility(View.GONE);
  root.addView(notice,new LinearLayout.LayoutParams(-1,-2));
  window=new TranscriptWindow<>(new TranscriptWindow.Rows<Row>(){
   public Row create(JSONObject message){return new Row(message);}
   public void bind(Row row,JSONObject message){row.bind(message);}
   public void insert(int index,Row row){root.addView(row.view,index+CONTENT_START);}
   public void remove(int index,Row row){root.removeViewAt(index+CONTENT_START);row.drop();}
   public void move(int from,int to,Row row){root.removeViewAt(from+CONTENT_START);root.addView(row.view,to+CONTENT_START);}
  });
 }
 boolean active(){return root.getVisibility()==View.VISIBLE;}
 boolean selected(){if(!active())return false;for(TextView text:texts)if(text.hasSelection())return true;return false;}
 void clearSelection(){for(TextView text:texts)if(text.getText() instanceof Spannable)Selection.removeSelection((Spannable)text.getText());}
 void clear(){window.clear();earlier.setVisibility(View.GONE);notice.setVisibility(View.GONE);root.setVisibility(View.GONE);}
 boolean update(JSONArray messages,boolean followTail,String hint){
  boolean changed=window.update(messages,followTail);
  return controls(hint)||changed;
 }
 boolean loadEarlier(JSONArray messages){boolean changed=window.earlier(messages);return controls(notice.getText().toString())||changed;}
 boolean prepend(JSONArray messages,String hint){boolean changed=window.prepend(messages);return controls(hint)||changed;}
 boolean latest(JSONArray messages,String hint){boolean changed=window.latest(messages);return controls(hint)||changed;}
 boolean controls(String hint){
  if(hint.isEmpty()&&window.size()==0)hint="아직 표시할 대화가 없습니다.";
  int before=window.hasEarlier()||owner.hasRemoteHistory()?View.VISIBLE:View.GONE,info=hint.isEmpty()?View.GONE:View.VISIBLE;
  String earlierLabel=owner.historyLoading?"이전 대화 불러오는 중…":owner.historyRetry?"이전 대화 다시 시도":"이전 대화 더 보기";
  if(!TextUtils.equals(earlier.getText(),earlierLabel))earlier.setText(earlierLabel);
  earlier.setEnabled(!owner.historyLoading);
  boolean changed=earlier.getVisibility()!=before||notice.getVisibility()!=info||!TextUtils.equals(notice.getText(),hint);
  if(changed){earlier.setVisibility(before);notice.setVisibility(info);notice.setText(hint);}
  return changed;
 }
 int firstRow(int y){
  int lo=0,hi=window.size();
  while(lo<hi){int mid=(lo+hi)/2;if(window.row(mid).view.getBottom()<=y)lo=mid+1;else hi=mid;}
  return lo;
 }
 View anchorAt(int y){
  int first=firstRow(y-root.getTop());
  return first<window.size()?window.row(first).view:null;
 }
 View answerRow(long sequence){
  if(sequence<=0)return null;
  for(int i=0;i<window.size();i++){
   Row row=window.row(i);
   if(TranscriptWindow.finalSequence(row.message)==sequence)return row.view;
  }
  return null;
 }
 Map<Long,String> visibleAnswers(){
  Map<Long,String> answers=new LinkedHashMap<>();
  Rect visible=new Rect();if(!active()||!root.getLocalVisibleRect(visible))return answers;
  for(int i=firstRow(visible.top);i<window.size();i++){
   Row row=window.row(i);if(row.view.getTop()>=visible.bottom)break;
   long sequence=TranscriptWindow.finalSequence(row.message);
   if(sequence>0&&row.visible()){
    if(row.digest==null)row.digest=RequestTracker.digest(row.message.optString("text"));
    answers.put(sequence,row.digest);
   }
  }
  return answers;
 }
 TextView text(CharSequence value){
  TextView t=new TextView(activity);t.setTextColor(activity.FG);t.setTextSize(owner.fontSp);
  t.setText(value);t.setLineSpacing(activity.dp(5),1f);t.setTextIsSelectable(true);t.setRevealOnFocusHint(false);
  t.setBreakStrategy(Layout.BREAK_STRATEGY_HIGH_QUALITY);
  t.setOnKeyListener((v,k,e)->selected()?false:activity.hardware(k,e));texts.add(t);return t;
 }
 void font(){
  for(TextView t:texts)t.setTextSize(owner.fontSp);
  for(Grid g:grids){g.lastWidth=-1;g.requestLayout();}
 }
 final class Row {
  final LinearLayout view=new LinearLayout(activity);
  final TextView header=text("");
  final ArrayList<TextView> prose=new ArrayList<>();
  final ArrayList<Grid> tables=new ArrayList<>();
  JSONObject message;String digest;
  Row(JSONObject message){
   view.setLayoutParams(new LinearLayout.LayoutParams(-1,-2));view.setOrientation(LinearLayout.VERTICAL);view.setPadding(0,0,0,activity.dp(14));
   view.setTag("conversation-message");
   view.addView(header,new LinearLayout.LayoutParams(-1,-2));
   header.setTypeface(Typeface.DEFAULT,Typeface.BOLD);bind(message);
  }
  void bind(JSONObject next){
   String value=next.optString("text"),role=next.optString("role"),phase=next.optString("phase");
   JSONObject old=message;message=next;digest=null;
   boolean user=role.equals("user");
   String heading=user?(phase.equals("sent")?"나 · 접수 확인 중":phase.equals("unconfirmed")?"나 · 접수 미확인 · 터미널 입력칸을 확인해 주세요":"나"):phase.equals("partial")?"대화 일부":phase.equals("commentary")?"Codex · 진행":"Codex";
   if(!TextUtils.equals(header.getText(),heading)){
    header.setText(heading);header.setTextColor(user?0xff73d8ce:0xff8fa3ba);
   }
   if(old!=null&&old.optString("role").equals(role)&&old.optString("text").equals(value))return;
   ArrayList<Grid> previous=new ArrayList<>(tables);
   tables.clear();texts.removeAll(prose);prose.clear();
   int children=view.getChildCount()-1;if(children>0)view.removeViews(1,children);
   int pos=0;
   List<MarkdownTables.Block> blocks=user?Collections.emptyList():MarkdownTables.parse(value);
   for(MarkdownTables.Block block:blocks){
    if(pos<block.start)addText(value.substring(pos,block.start));
    Grid grid=null;
    for(Iterator<Grid> it=previous.iterator();it.hasNext();){
     Grid candidate=it.next();
     if(candidate.block.rows.equals(block.rows)&&Arrays.equals(candidate.block.align,block.align)){
      grid=candidate;it.remove();break;
     }
    }
    if(grid==null){grid=new Grid(block);grids.add(grid);}
    tables.add(grid);view.addView(grid,new LinearLayout.LayoutParams(-1,-2));pos=block.end;
   }
   if(pos<value.length())addText(value.substring(pos));
   for(Grid stale:previous){stale.activate(false);grids.remove(stale);}
  }
  void addText(String value){TextView t=text(value);prose.add(t);view.addView(t,new LinearLayout.LayoutParams(-1,-2));}
  boolean visible(){
   Rect bounds=new Rect();
   for(TextView t:prose)if(t.getLayout()!=null&&t.getLocalVisibleRect(bounds))return true;
   for(Grid g:tables)if(!g.rows.isEmpty()&&g.scroll.getLocalVisibleRect(bounds))return true;
   return false;
  }
  void drop(){
   texts.remove(header);texts.removeAll(prose);
   for(Grid grid:tables){grid.activate(false);grids.remove(grid);}
  }
 }
 // Only nearby tables allocate native cells. The transcript range itself is
 // independent of the table prefetch budget.
 boolean refreshViewport(){
  if(!active()||root.getWidth()==0)return false;
  Rect visible=new Rect();if(!root.getLocalVisibleRect(visible))return false;
  int margin=Math.max(activity.dp(200),visible.height()),used=0;
  HashSet<Grid> wanted=new HashSet<>();ArrayList<Grid> nearby=new ArrayList<>();Rect bounds=new Rect();
  for(Grid grid:grids){
   if(grid.lastWidth<1)continue;
   bounds.set(0,0,grid.getWidth(),grid.getHeight());root.offsetDescendantRectToMyCoords(grid,bounds);
   if(grid.selected()||bounds.bottom>visible.top&&bounds.top<visible.bottom){wanted.add(grid);used+=grid.cellCount();}
   else if(bounds.bottom>visible.top-margin&&bounds.top<visible.bottom+margin){
    grid.distance=Math.max(0,Math.max(visible.top-bounds.bottom,bounds.top-visible.bottom));nearby.add(grid);
   }
  }
  nearby.sort(Comparator.comparingInt(grid->grid.distance));
  for(Grid grid:nearby)if(wanted.size()<24&&used+grid.cellCount()<=1024){wanted.add(grid);used+=grid.cellCount();}
  boolean changed=false;
  for(Grid grid:grids)if(!wanted.contains(grid))changed|=grid.activate(false);
  for(Grid grid:grids)if(wanted.contains(grid))changed|=grid.activate(true);
  return changed;
 }
 int activeCells(){int count=0;for(Grid grid:grids)for(TextView[] row:grid.rows)count+=row.length;return count;}
 void styleCell(TextView cell,int r,int c,MarkdownTables.Block data){
  cell.setTextSize(owner.fontSp);cell.setTypeface(Typeface.DEFAULT,r==0?Typeface.BOLD:Typeface.NORMAL);
  cell.setTextDirection(View.TEXT_DIRECTION_FIRST_STRONG);cell.setGravity(Gravity.CENTER_VERTICAL|(data.align[c]==1?Gravity.CENTER_HORIZONTAL:data.align[c]==2?Gravity.RIGHT:Gravity.LEFT));
  cell.setLineSpacing(activity.dp(2),1f);cell.setPadding(activity.dp(10),activity.dp(10),activity.dp(10),activity.dp(10));cell.setMinHeight(activity.dp(44));
 }
 final class Grid extends LinearLayout {
  final MarkdownTables.Block block;final HorizontalScrollView scroll;final TableLayout table;final TextView hint;
  final ArrayList<TextView[]> rows=new ArrayList<>();int lastWidth=-1,distance,tableWidth,tableHeight;int[] widths,rowHeights;
  Grid(MarkdownTables.Block data){
   super(activity);block=data;setOrientation(VERTICAL);setPadding(0,activity.dp(4),0,activity.dp(12));setTag("conversation-table");
   hint=new TextView(activity);hint.setText("표를 좌우로 밀어 보세요 ↔");hint.setTextSize(12);hint.setTextColor(activity.MUTED);hint.setPadding(0,0,0,activity.dp(5));hint.setVisibility(GONE);
   addView(hint,new LinearLayout.LayoutParams(-1,-2));
   scroll=new HorizontalScrollView(activity);scroll.setHorizontalScrollBarEnabled(true);scroll.setFillViewport(false);scroll.setTag("table-scroll");
   table=new TableLayout(activity){@Override protected void onMeasure(int ws,int hs){if(rows.isEmpty())setMeasuredDimension(tableWidth,tableHeight);else super.onMeasure(ws,hs);}};table.setTag("table-grid");
   scroll.addView(table,new HorizontalScrollView.LayoutParams(-2,-2));addView(scroll,new LinearLayout.LayoutParams(-1,-2));
  }
  int cellCount(){return block.rows.size()*block.align.length;}
  boolean selected(){for(TextView[] row:rows)for(TextView cell:row)if(cell.hasSelection())return true;return false;}
  boolean activate(boolean enabled){
   if(enabled==!rows.isEmpty()||enabled&&widths==null)return false;
   if(!enabled){for(TextView[] row:rows)texts.removeAll(Arrays.asList(row));rows.clear();table.removeAllViews();return true;}
   for(int r=0;r<block.rows.size();r++){
    TableRow row=new TableRow(activity);TextView[] cells=new TextView[block.align.length];
    for(int c=0;c<cells.length;c++){
     TextView cell=text(block.rows.get(r).get(c));cells[c]=cell;styleCell(cell,r,c,block);
     GradientDrawable bg=new GradientDrawable();bg.setColor(r==0?0xff26394d:r%2==0?0xff172536:0xff111e2d);bg.setStroke(activity.dp(1),0xff415268);cell.setBackground(bg);
     cell.setContentDescription((r==0?"열 제목: ":block.rows.get(0).get(c)+": ")+block.rows.get(r).get(c));
     row.addView(cell,new TableRow.LayoutParams(widths[c],-1));
    }
    rows.add(cells);table.addView(row,new TableLayout.LayoutParams(-2,rowHeights[r]));
   }
   return true;
  }
  void sizeCells(int available){
   widths=new int[block.align.length];rowHeights=new int[block.rows.size()];tableWidth=0;tableHeight=0;
   for(int c=0;c<widths.length;c++){
    int desired=activity.dp(68);
    for(int r=0;r<block.rows.size();r++){
     styleCell(measureCell,r,c,block);
     for(String line:block.rows.get(r).get(c).split("\n",-1))desired=Math.max(desired,(int)Math.ceil(measureCell.getPaint().measureText(line))+activity.dp(22));
    }
    widths[c]=Math.min(activity.dp(224),desired);tableWidth+=widths[c];
   }
   boolean wide=tableWidth>available;
   if(!wide){int extra=available-tableWidth;for(int c=0;c<widths.length;c++)widths[c]+=extra/widths.length+(c<extra%widths.length?1:0);tableWidth=available;}
   for(int r=0;r<block.rows.size();r++){
    for(int c=0;c<widths.length;c++){
     styleCell(measureCell,r,c,block);measureCell.setText(block.rows.get(r).get(c));
     measureCell.measure(View.MeasureSpec.makeMeasureSpec(widths[c],View.MeasureSpec.EXACTLY),View.MeasureSpec.makeMeasureSpec(0,View.MeasureSpec.UNSPECIFIED));
     rowHeights[r]=Math.max(rowHeights[r],measureCell.getMeasuredHeight());
    }
    tableHeight+=rowHeights[r];
   }
   measureCell.setText("");
   for(int r=0;r<rows.size();r++){
    for(int c=0;c<widths.length;c++){TableRow.LayoutParams p=(TableRow.LayoutParams)rows.get(r)[c].getLayoutParams();p.width=widths[c];rows.get(r)[c].setLayoutParams(p);}
    View row=table.getChildAt(r);TableLayout.LayoutParams p=(TableLayout.LayoutParams)row.getLayoutParams();p.height=rowHeights[r];row.setLayoutParams(p);
   }
   table.setLayoutParams(new HorizontalScrollView.LayoutParams(tableWidth,tableHeight));hint.setVisibility(wide?VISIBLE:GONE);
  }
  @Override protected void onMeasure(int ws,int hs){
   int available=View.MeasureSpec.getSize(ws)-getPaddingLeft()-getPaddingRight();
   if(available>0&&available!=lastWidth){lastWidth=available;sizeCells(available);}
   super.onMeasure(ws,hs);
  }
 }
}
