package com.terminallink.remote;

import android.app.Dialog;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Insets;
import android.os.Handler;
import android.os.Looper;
import android.text.TextUtils;
import android.util.Base64;
import android.view.*;
import android.widget.*;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;
import org.json.JSONArray;
import org.json.JSONObject;

final class ScreenViewer {
 private final MainActivity a;
 private final String pcLabel;
 private final Consumer<JSONObject> send;
 private final Runnable closed;
 private final ScreenViewRequests requests=new ScreenViewRequests();
 private final Handler ui=new Handler(Looper.getMainLooper());
 private final ExecutorService decoder=Executors.newSingleThreadExecutor();
 private final Runnable next=this::request;
 private final Runnable timeout=()->error("PC 응답이 늦어 화면 보기를 멈췄습니다. 목록을 새로고침하세요.");
 private Dialog dialog;
 private LinearLayout sources;
 private ScrollView scroll;
 private ScreenViewImage image;
 private TextView status,caption;
 private Button choose;
 private boolean done;
 private boolean streaming;
 private String decoding="";

 ScreenViewer(MainActivity a,String pcLabel,Consumer<JSONObject> send,Runnable closed){
  this.a=a;this.pcLabel=pcLabel;this.send=send;this.closed=closed;
 }
 void show(){
  if(done||dialog!=null)return;
  dialog=new Dialog(a,android.R.style.Theme_Material_NoActionBar);
  Window window=dialog.getWindow();
  window.addFlags(WindowManager.LayoutParams.FLAG_SECURE);
  window.setDecorFitsSystemWindows(false);
  LinearLayout root=new LinearLayout(a);
  root.setOrientation(LinearLayout.VERTICAL);
  root.setBackgroundColor(a.BG);
  root.setOnApplyWindowInsetsListener((view,insets)->{
   Insets b=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
   int gap=a.dp(10);
   view.setPadding(b.left+gap,b.top+a.dp(4),b.right+gap,b.bottom+a.dp(6));
   return insets;
  });
  LinearLayout header=a.row();
  TextView title=a.label(pcLabel,16,a.FG);
  title.setSingleLine(true);title.setEllipsize(TextUtils.TruncateAt.END);
  header.addView(title,new LinearLayout.LayoutParams(0,-2,1));
  choose=a.button("새로고침",v->catalog());
  Button close=a.button("닫기",v->dismiss());
  TransferViews.toolbar(choose,0xff24514e);TransferViews.toolbar(close,0xff203047);
  header.addView(choose);header.addView(close);root.addView(header);
  caption=a.label("",14,0xff8bdad3);
  caption.setSingleLine(true);caption.setEllipsize(TextUtils.TruncateAt.END);
  root.addView(caption);
  scroll=new ScrollView(a);
  sources=new LinearLayout(a);sources.setOrientation(LinearLayout.VERTICAL);
  scroll.addView(sources);
  root.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
  image=new ScreenViewImage(a);
  root.addView(image,new LinearLayout.LayoutParams(-1,0,1));
  status=a.label("",12,a.MUTED);root.addView(status);
  dialog.setContentView(root);
  dialog.setOnDismissListener(d->finish());
  dialog.show();
  catalog();
 }

 void dismiss(){
  if(done)return;
  if(dialog!=null)dialog.dismiss();
  finish();
 }
 private void finish(){
  if(done)return;
  done=true;requests.close();
  cancel();
  decoder.shutdownNow();
  dialog=null;
  closed.run();
 }
 private void cancel(){
  ui.removeCallbacks(next);ui.removeCallbacks(timeout);decoding="";streaming=false;
  if(image!=null)image.clear();
  if(sources!=null)sources.removeAllViews();
 }
 private void catalog(){
  if(done)return;
  cancel();
  requests.select("");
  image.setVisibility(View.GONE);scroll.setVisibility(View.VISIBLE);scroll.scrollTo(0,0);
  caption.setText("화면 보기  ·  보기 전용");
  choose.setText("새로고침");choose.setEnabled(false);
  status.setText("모니터와 창 목록을 가져오는 중…");
  request();
 }
 private void error(String reason){
  if(done)return;
  cancel();
  requests.select("");
  image.setVisibility(View.GONE);scroll.setVisibility(View.VISIBLE);
  caption.setText("화면 보기  ·  보기 전용");
  choose.setText("새로고침");choose.setEnabled(true);
  TextView problem=a.label(reason,14,0xffffb6a9);
  problem.setPadding(a.dp(4),a.dp(20),a.dp(4),a.dp(8));
  sources.addView(problem);scroll.scrollTo(0,0);
  status.setText("화면 보기가 중지되었습니다.");
 }
 private void select(String id,String label){
  if(done)return;
  cancel();
  requests.select(id);
  scroll.setVisibility(View.GONE);image.setVisibility(View.VISIBLE);
  image.setContentDescription(label+" · 보기 전용");
  caption.setText(label);choose.setText("화면 목록");
  status.setText("연결 중  ·  보기 전용");
  request();
 }
 private void request(){
  if(done||dialog==null||!dialog.isShowing())return;
  String id=requests.begin();
  if(id.isEmpty())return;
  String source=requests.source();
  ui.postDelayed(timeout,10000);
  send.accept(source.isEmpty()?MainActivity.obj("op","screenSources","requestId",id)
   :MainActivity.obj("op","screenFrame","requestId",id,"source",source));
 }
 void receive(JSONObject msg){
  String id=msg.optString("requestId");
  if(done||!requests.waiting(id)||id.equals(decoding))return;
  String type=msg.optString("type");
  if(type.equals("screenError")){
   error(msg.optString("message","PC에서 화면을 가져오지 못했습니다."));
  }else if(type.equals("screenSources")&&requests.source().isEmpty()){
   requests.finish(id);
   ui.removeCallbacks(timeout);
   list(msg.optJSONArray("sources"));
  }else if(type.equals("screenFrame")&&requests.frame(id,msg.optString("source"))){
   decoding=id;
   String jpeg=msg.optString("jpeg");
   int width=msg.optInt("width"),height=msg.optInt("height");
   decoder.execute(()->{
    Bitmap bitmap=decode(jpeg,width,height);
    ui.post(()->present(id,bitmap));
   });
  }else error("선택한 화면과 응답이 일치하지 않습니다.");
 }

 private void list(JSONArray rows){
  choose.setEnabled(true);
  if(rows==null||rows.length()==0){error("표시할 화면이 없습니다. PC에서 창을 연 뒤 다시 시도하세요.");return;}
  int count=0;
  for(String kind:new String[]{"monitor","window"}){
   boolean heading=false;
   for(int n=0;n<Math.min(rows.length(),ScreenViewRequests.MAX_SOURCES);n++){
    JSONObject item=rows.optJSONObject(n);
    if(item==null||!kind.equals(item.optString("kind")))continue;
    String id=item.optString("id"),label=item.optString("label");
    if(id.isEmpty()||id.length()>64||label.isEmpty()||label.length()>256)continue;
    if(!heading){
     TextView section=a.label(kind.equals("monitor")?"모니터":"열린 창",13,a.MUTED);
     section.setPadding(a.dp(4),a.dp(12),a.dp(4),a.dp(4));
     sources.addView(section);
     heading=true;
    }
    Button pick=a.button(label,v->select(id,label));
    pick.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
    pick.setMaxLines(2);pick.setEllipsize(TextUtils.TruncateAt.END);
    TransferViews.round(pick,0xff19283a,10);
    sources.addView(pick,new LinearLayout.LayoutParams(-1,-2));
    count++;
   }
  }
  if(count==0){error("사용할 수 있는 모니터나 창이 없습니다.");return;}
  status.setText("보고 싶은 모니터나 창을 선택하세요.");
 }

 private static Bitmap decode(String jpeg,int width,int height){
  if(jpeg.length()>((ScreenViewRequests.MAX_BYTES+2)/3)*4)return null;
  try{
   byte[] data=Base64.decode(jpeg,Base64.NO_WRAP);
   if(!ScreenViewRequests.bounded(width,height,data.length))return null;
   BitmapFactory.Options bounds=new BitmapFactory.Options();
   bounds.inJustDecodeBounds=true;
   BitmapFactory.decodeByteArray(data,0,data.length,bounds);
   if(bounds.outWidth!=width||bounds.outHeight!=height||!"image/jpeg".equals(bounds.outMimeType))return null;
   return BitmapFactory.decodeByteArray(data,0,data.length);
  }catch(IllegalArgumentException invalid){return null;}
 }
 private void present(String id,Bitmap frame){
  if(!requests.finish(id)){
   if(frame!=null)frame.recycle();
   return;
  }
  decoding="";ui.removeCallbacks(timeout);
  if(frame==null){error("화면 이미지를 읽을 수 없습니다.");return;}
  image.display(frame);
  if(!streaming){
   status.setText("보기 전용 · 두 손가락으로 확대하고 두 번 눌러 원래 크기로 돌아갑니다.");
   streaming=true;
  }
  ui.postDelayed(next,450);
 }
}
