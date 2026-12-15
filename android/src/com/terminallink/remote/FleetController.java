package com.terminallink.remote;

import android.app.AlertDialog;
import android.content.SharedPreferences;
import android.os.SystemClock;
import android.text.InputFilter;
import android.text.TextUtils;
import android.widget.*;
import java.util.*;
import org.json.*;

// Owns only foreground read-only connections. Only LinkService can become the input route.
final class FleetController implements FleetBoard.Actions {
 final MainActivity a;
 final Button selector;
 final LinkedHashMap<String,Peer> peers=new LinkedHashMap<>();
 final Runnable pulse=this::poll;
 FleetBoard board;
 ScreenViewer screen;
 Peer viewing;
 AlertDialog editor;
 String target="";
 boolean paused,dirty;
 FleetHandoff picking;
 FleetHandoff.Destination delivery;
 final Runnable deliveryTimeout=()->{if(delivery!=null){delivery=null;toast("대상 대화를 확인하지 못했어요. 전송하지 않았습니다.");}};
 FleetController(MainActivity a){
  this.a=a;
  selector=a.button("PC ▾",v->show());selector.setTag("fleet");
  TransferViews.toolbar(selector,0xff183635);selector.setTextColor(0xff97e8de);
  selector.setPadding(a.dp(4),0,a.dp(4),0);selector.setSingleLine(true);selector.setEllipsize(TextUtils.TruncateAt.END);
  selector.setTextSize(12);
  FleetDirectory d=directory(a.prefs);save(a.prefs,d);updateLabel();
 }
 static FleetDirectory directory(SharedPreferences p){
  FleetDirectory d=new FleetDirectory(p.getString(FleetDirectory.KEY,"[]"));
  d.migrate(p.getString("pin",""),p.getString("host",""),p.getInt("port",BuildConfig.DEFAULT_PORT));return d;
 }
 static void save(SharedPreferences p,FleetDirectory d){p.edit().putString(FleetDirectory.KEY,d.save()).apply();}
 static void verified(SharedPreferences p,String pin,String host,int port,boolean supported){
  FleetDirectory d=directory(p);d.confirmed(pin,host,port,supported);
  p.edit().putString("host",host).putInt("port",port).putString("pin",pin)
   .putString(FleetDirectory.KEY,d.save()).apply();
 }
 void updateLabel(){
  FleetDirectory d=directory(a.prefs);String label=d.label(a.pin);
  FleetDirectory.Host host=d.entries.get(a.pin);
  selector.setText((host==null||host.name.isEmpty()?"PC":label)+" ▾");
  selector.setTooltipText(label+" · 전체 작업");selector.setContentDescription(label+" · 전체 PC 및 작업 보기");
 }
 void connected(){
  updateLabel();
  if(board!=null&&screen==null)start();
 }
 void show(){
  if(board!=null||!a.resumed)return;
  a.connectionSettings.close();
  board=new FleetBoard(a,this,picking!=null);board.show();start();
 }
 void start(){
  stop();
  if(board==null||!a.resumed)return;
  FleetDirectory d=directory(a.prefs);
  for(FleetDirectory.Host h:d.entries.values())peers.put(h.pin,new Peer(h,d.label(h.pin)));
  dirty=true;poll();
 }
 void stop(){
  a.ui.removeCallbacks(pulse);closeScreen();
  for(Peer p:peers.values())p.close();peers.clear();
 }
 void pause(){paused=true;stop();cancelDelivery();}
 void resume(){if(paused&&board!=null)start();paused=false;}
 void closeScreen(){
  ScreenViewer old=screen;screen=null;viewing=null;
  if(old!=null)old.dismiss();
 }
 void dismiss(){
  if(editor!=null)editor.dismiss();
  if(board!=null)board.dismiss();
  closed();
 }
 public void closed(){picking=null;board=null;stop();}
 void poll(){
  a.ui.removeCallbacks(pulse);
  if(board==null||!a.resumed)return;
  long now=SystemClock.elapsedRealtime();
  for(Peer p:peers.values())p.advance(now);
  if(dirty){
   dirty=false;ArrayList<FleetBoard.Pc> rows=new ArrayList<>();
   for(Peer p:peers.values())rows.add(new FleetBoard.Pc(p.host.pin,p.label,p.host.pin.equals(a.pin),
      p.watch.online(),p.watch.info,p.watch.snapshot));
   board.render(rows);
  }
  a.ui.postDelayed(pulse,500);
 }
 public void refresh(){for(Peer p:peers.values())p.watch.retry();poll();}
 void handoff(){
  if(!canLeave())return;
  if(!connected(a.pin,a.selectedId)){toast("대화 연결을 먼저 확인하세요.");return;}
  picking=FleetHandoff.from(a.pin,a.selectedId,a.link.lastFrame);
  if(picking==null){toast("현재 대화에서 확인된 최종 답변이 없어요.");return;}
  show();
 }
 boolean connected(String pc,String id){
  return a.resumed&&a.ready&&a.link!=null&&a.client==a.link.client&&a.link.canSend()&&pc.equals(a.pin)
    &&pc.equals(a.link.pin)&&id.equals(a.selectedId)&&id.equals(a.link.selectedId);
 }
 void cancelDelivery(){delivery=null;a.ui.removeCallbacks(deliveryTimeout);}
 void arrived(JSONObject frame){
  FleetHandoff.Destination d=delivery;
  if(d==null||!connected(d.pc,d.tab))return;
  String thread=d.thread(a.pin,a.selectedId,frame);
  if(thread.isEmpty())return;
  cancelDelivery();
  if(!canLeave())return;
  String recipient=directory(a.prefs).label(a.pin)+" · "+frame.optString("title","선택한 대화");
  EditText input=a.input("전달할 내용","다른 작업의 결과를 검토해 줘. 아래는 참고 자료야.\n\n"+d.result.text);
  input.setSingleLine(false);input.setMaxLines(8);input.setGravity(android.view.Gravity.TOP);
  input.setSelection(0);
  LinearLayout box=new LinearLayout(a);box.setPadding(a.dp(16),0,a.dp(16),0);box.addView(input,new LinearLayout.LayoutParams(-1,-2));
  AlertDialog review=TransferViews.show(a,new AlertDialog.Builder(a).setTitle("답변 전달")
   .setMessage(recipient+"\n이 대화에 보낼 내용을 확인하세요.").setView(box)
   .setNegativeButton("취소",null).setPositiveButton("이 탭에 보내기",null),false);
  editor=review;
  review.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
   if(!connected(d.pc,d.tab)||!thread.equals(a.terminal.thread)||!thread.equals(d.thread(a.pin,a.selectedId,a.link.lastFrame))){
    input.setError("대상이 바뀌었거나 연결이 끊겼어요. 보내지 않았습니다.");return;
   }
   String value=input.getText().toString();
   if(value.trim().isEmpty()||value.length()>4096){input.setError("전송할 내용을 1~4096자로 편집하세요.");return;}
   if(!canLeave()||!a.inputReady())return;
   review.dismiss();a.compose.setText(value);a.submitDraft();
  });
 }
 public void add(){dismiss();a.connectionSettings.showPage("register");}
 void toast(String text){Toast.makeText(a,text,Toast.LENGTH_SHORT).show();}
 public void screen(String pin){
  Peer peer=peers.get(pin);
  if(peer==null||!peer.watch.canView()){toast("화면을 보려면 PC 연결 상태와 버전을 확인하세요.");return;}
  if(screen!=null)return;
  viewing=peer;
  screen=new ScreenViewer(a,peer.label,msg->{
   if(viewing==peer&&peer.watch.canView()&&peer.socket!=null)peer.socket.send(msg);
  },()->{if(viewing==peer){screen=null;viewing=null;peer.watch.retry();}});
  screen.show();
 }
 public void edit(String pin){
  FleetDirectory d=directory(a.prefs);FleetDirectory.Host h=d.entries.get(pin);
  if(h==null)return;
  EditText input=a.input("예: 집 PC",h.name);input.setSingleLine(true);
  input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(32)});
  LinearLayout box=new LinearLayout(a);box.setPadding(a.dp(20),0,a.dp(20),0);box.addView(input,new LinearLayout.LayoutParams(-1,-2));
  AlertDialog edit=TransferViews.show(a,new AlertDialog.Builder(a).setTitle("PC 이름").setMessage(h.host+" · "+h.port)
   .setView(box).setNegativeButton("취소",null).setNeutralButton("등록 삭제",(x,i)->remove(pin))
   .setPositiveButton("저장",null),false);
  editor=edit;
  edit.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
   FleetDirectory current=directory(a.prefs);
   if(!current.rename(pin,input.getText().toString().trim())){input.setError("다른 PC와 구분되는 이름을 입력하세요.");return;}
   save(a.prefs,current);edit.dismiss();updateLabel();
   for(Peer p:peers.values())p.label=current.label(p.host.pin);dirty=true;poll();
  });
 }
 void remove(String pin){
  if(a.pin.equals(pin)){dismiss();a.forgetRegistration();return;}
  editor=TransferViews.show(a,new AlertDialog.Builder(a).setTitle("PC 등록 삭제")
   .setMessage(directory(a.prefs).label(pin)+" 등록을 이 휴대폰에서 지울까요? 다른 PC는 유지됩니다.")
   .setNegativeButton("취소",null).setPositiveButton("삭제",(x,i)->{
     if(a.pin.equals(pin))return;
     forget(pin);updateLabel();start();
   }),true);
 }
 void forget(String pin){
  FleetDirectory d=directory(a.prefs);d.entries.remove(pin);
  SharedPreferences.Editor change=a.prefs.edit().putString(FleetDirectory.KEY,d.save());
  if(pin.equals(a.prefs.getString("pin","")))change.remove("pin").remove("port").remove("host");
  change.apply();
  if(a.link!=null)a.link.forgetPc(pin);
 }
 boolean canLeave(){
  if(a.composerBusy()||a.remoteFiles.busy()||a.attachments.loading||a.actions.hasEditingWork()
     ||!a.creatingRequest.isEmpty()||!a.closingRequest.isEmpty()||a.codex.panel.settingPending()
     ||a.link!=null&&(a.link.messageSend.awaiting()||a.link.updates.busy())){
   toast("처리 중인 작업이나 요청 답변을 마친 뒤 PC를 바꿔 주세요.");return false;
  }
  if(!a.pin.isEmpty()&&(a.compose.length()>0||a.attachments.hasPhotos())){
   toast("작성 중인 글과 첨부는 현재 탭에 있어요. 전송하거나 지운 뒤 이동하세요.");return false;
  }
  return true;
 }
 public void open(String pin,String id){
  Peer p=peers.get(pin);if(p==null||!a.resumed)return;
  if(!id.isEmpty()&&!p.watch.contains(id)){toast("목록이 바뀌었어요. 작업을 다시 확인하세요.");refresh();return;}
  if(picking!=null){
   if(!picking.canTarget(pin,id)){toast("답변을 보낼 다른 작업을 선택하세요.");return;}
   if(!connected(picking.sourcePc,picking.sourceTab)||!picking.matchesSource(a.pin,a.selectedId,a.link.lastFrame)){
    toast("원래 대화가 바뀌었어요. 마지막 답변을 다시 확인하세요.");dismiss();return;
   }
  }
  boolean same=pin.equals(a.pin)&&a.link!=null&&pin.equals(a.link.pin)&&a.link.canSend()&&a.ready;
  if(same&&(id.isEmpty()||id.equals(a.selectedId))){dismiss();return;}
  if(!canLeave())return;
  cancelDelivery();
  if(picking!=null){delivery=new FleetHandoff.Destination(picking,pin,id);a.ui.postDelayed(deliveryTimeout,30000);}
  if(same){
   if(!a.catalogReady||!Arrays.asList(a.windowIds).contains(id)){
    dismiss();a.link.fleetTarget=id;a.send(MainActivity.obj("op","list"));return;
   }
   dismiss();a.selectTab(id);a.windowList.setSelection(Arrays.asList(a.windowIds).indexOf(id));
   a.send(MainActivity.obj("op","select","id",id));return;
  }
  FleetDirectory.Host h=p.host;
  dismiss();changePc(pin);target=id;
  a.pairToken="";a.address.setText(h.host);a.port.setText(String.valueOf(h.port));
  a.deviceLabel.setText("등록된 PC · 자동 인증");a.wantConnected=true;a.connect();
 }
 void changePc(String pin){
  target="";a.disconnect();a.pin=pin;a.client=null;
  a.replySession=a.replyKey=a.replyPin=a.openRequestSession=a.replyTarget="";
  a.showReply=false;a.requestIntent=false;a.refreshOnResume=false;
  a.selectedId="";a.catalogReady=false;a.canOpenFirst=false;
  a.windowIds=a.windowLabels=new String[0];a.windowList.setAdapter(a.unreadTabs.adapter(a.windowLabels));
  a.remoteFiles.close();a.remoteFiles=new RemoteFiles(a);a.terminal.clear("PC를 선택하면 대화를 불러옵니다.");
  a.codex.catalog(false);a.setComposerStatus("");a.updateHeader();a.updateCreateButton();updateLabel();
 }
 final class Peer {
  final FleetDirectory.Host host;
  String label;
  final FleetWatch watch;
  SecureClient socket;
  Peer(FleetDirectory.Host h,String label){host=h;this.label=label;watch=new FleetWatch(h.supported);}
  long keepAlive;
  void advance(long now){
   if(viewing==this&&watch.online()&&!watch.waiting()){
    if(now>=keepAlive){socket.send(MainActivity.obj("op","ping"));keepAlive=now+30000;}
    return;
   }
   switch(watch.tick(now)){
    case CONNECT:connect();dirty=true;break;
    case QUERY:socket.send(MainActivity.obj("op","fleet"));break;
    case TIMEOUT:lost();break;
    default:break;
   }
  }
  void connect(){
   final SecureClient.Listener listener=new SecureClient.Listener(){
    public void json(JSONObject value){a.ui.post(()->{if(socket!=null&&socket.listener==this)accept(value);});}
    public void frame(byte[] data){}
    public void ended(String reason){a.ui.post(()->{if(socket!=null&&socket.listener==this)lost();});}
   };
   socket=new SecureClient(host.host,host.port,host.pin,"",listener,true);socket.start();
  }
  void accept(JSONObject msg){
   if(msg.optString("type").startsWith("screen")){
    if(viewing==this&&screen!=null)screen.receive(msg);return;
   }
   long now=SystemClock.elapsedRealtime();
   if(!watch.receive(msg,now)){lost();return;}
   dirty=true;advance(now);
  }
  void lost(){
   if(viewing==this){closeScreen();toast("PC 연결이 끊겨 화면 보기를 종료했어요.");}
   release();watch.lost(SystemClock.elapsedRealtime());dirty=true;
  }
  void release(){SecureClient old=socket;socket=null;if(old!=null)old.close();}
  void close(){watch.close();release();}
 }
}
