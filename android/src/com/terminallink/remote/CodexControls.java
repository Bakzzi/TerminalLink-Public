package com.terminallink.remote;

import android.app.AlertDialog;
import android.text.TextUtils;
import android.view.*;
import android.widget.*;
import java.util.*;
import org.json.*;

// This channel never reads, clears or flushes the ordinary composer or its attachments.
final class CodexControls {
 final MainActivity a;
 final HorizontalScrollView bar;
 final Button model,effort,weekly,menu;
 final Runnable tick=this::poll;
 CodexPanel panel=new CodexPanel("","",false);
 PopupMenu popup;
 AlertDialog usage,confirm;
 boolean supported,compact;
 String commandText="";

 CodexControls(MainActivity activity){
  a=activity;
  bar=new HorizontalScrollView(a);bar.setHorizontalScrollBarEnabled(false);bar.setFillViewport(true);
  bar.setTag("codex-panel");bar.setVisibility(View.GONE);
  LinearLayout row=a.row();
  model=chip("모델","codex-model",v->settings(v,false));
  effort=chip("추론","codex-reasoning",v->settings(v,true));
  weekly=chip("주간 --%","codex-usage",v->usage());weekly.setTextColor(0xff8de2d7);
  menu=chip("⋯","codex-commands",this::commands);menu.setTextSize(21);TransferViews.describe(menu,"Codex 명령");
  // Explicit base widths keep every chip measurable inside a narrow horizontal viewport.
  row.addView(model,new LinearLayout.LayoutParams(a.dp(104),a.dp(48),1.45f));
  row.addView(effort,new LinearLayout.LayoutParams(a.dp(76),a.dp(48),1));
  row.addView(weekly,new LinearLayout.LayoutParams(a.dp(76),a.dp(48),1));
  row.addView(menu,new LinearLayout.LayoutParams(a.dp(48),a.dp(48)));
  bar.addView(row,new HorizontalScrollView.LayoutParams(-1,-2));
 }
 Button chip(String text,String tag,View.OnClickListener click){
  Button b=a.button(text,click);b.setTag(tag);b.setSingleLine(true);b.setEllipsize(TextUtils.TruncateAt.END);
  TransferViews.toolbar(b,0xff152233);b.setPadding(a.dp(5),0,a.dp(5),0);return b;
 }
 void disconnected(){
  if(!panel.settingPending())return;
  panel.cancelCommand();render();
  a.setComposerStatus("연결이 끊겨 설정 변경 결과를 확인하지 못했습니다.");
 }
 void reset(){
  pause();panel=new CodexPanel("","",false);commandText="";render();
 }
 void catalog(boolean capability){
  if(supported!=capability){supported=capability;reset();}
  selected();
  if(a.link!=null&&a.link.lastFrame!=null&&a.selectedId.equals(a.link.lastFrame.optString("id")))
   conversation(a.link.lastFrame.optJSONObject("conversation"));
 }
 void selected(){
  if(panel.id.equals(a.selectedId))return;
  pause();panel=new CodexPanel(a.selectedId,"",supported);commandText="";render();
 }
 void conversation(JSONObject data){
  if(data==null){reset();return;}
  if(!CodexPanel.addressable(data)){
   if(ConversationStatus.starting(data)){reset();selected();}
   return;
  }
  String thread=data.optString("id");
  boolean changed=!panel.id.equals(a.selectedId)||!panel.thread.equals(thread)||panel.supported!=supported;
  if(changed){pause();panel=new CodexPanel(a.selectedId,thread,supported);commandText="";}
  panel.fallback(data);render();
  if(changed)poll();
 }
 void render(){
  boolean visible=!panel.id.isEmpty()&&!compact;
  bar.setVisibility(visible?View.VISIBLE:View.GONE);
  String name=panel.displayModel().isEmpty()?"모델":panel.displayModel(),level=panel.displayEffort().isEmpty()?"추론":panel.displayEffort();
  boolean pending=panel.settingPending();
  model.setEnabled(!pending);effort.setEnabled(!pending);menu.setEnabled(!pending);
  String value=CodexPanel.percent(panel.weekly,System.currentTimeMillis()/1000);
  ActionControls.setText(model,name+(pending?" …":" ▾"));TransferViews.describe(model,"모델 선택 · "+name);
  ActionControls.setText(effort,level+(pending?" …":" ▾"));TransferViews.describe(effort,"추론 수준 선택 · "+level);
  ActionControls.setText(weekly,"주간 "+value);TransferViews.describe(weekly,"주간 사용률 "+value+" · 5시간 사용량 및 초기화 시각");
  if(usage!=null)usage.setMessage(panel.status(System.currentTimeMillis()/1000));
 }
 boolean current(CodexPanel target){
  return a.resumed&&target==panel&&a.ready&&a.link!=null&&a.link.canSend()&&a.client==a.link.client&&
   !target.id.isEmpty()&&target.id.equals(a.selectedId)&&target.id.equals(a.link.selectedId)&&a.pin.equals(a.link.pin);
 }
 void poll(){
  a.ui.removeCallbacks(tick);
  if(!panel.supported||!current(panel))return;
  JSONObject request=panel.poll();if(request!=null)a.send(request);
  a.ui.postDelayed(tick,8000);
 }
 void pause(){
  a.ui.removeCallbacks(tick);
  if(popup!=null)popup.dismiss();
  if(usage!=null)usage.dismiss();
  if(confirm!=null)confirm.dismiss();
 }
 PopupMenu menu(View anchor){
  if(popup!=null)popup.dismiss();
  PopupMenu created=TransferViews.toolbarMenu(a,anchor,Gravity.END);
  created.setOnDismissListener(v->{if(popup==created)popup=null;});popup=created;return created;
 }
 void option(PopupMenu menu,CodexPanel target,String label,String text){
  menu.getMenu().add(label).setOnMenuItemClickListener(item->{run(target,text,false);return true;});
 }
 void settings(View anchor,boolean reasoning){
  CodexPanel target=panel;
  if(!target.supported){a.setComposerStatus("모델과 추론 수준을 바꾸려면 PC 연결 프로그램을 업데이트하세요.");return;}
  PopupMenu options=menu(anchor);
  Collection<String> values=reasoning?target.efforts():target.models.keySet();
  String now=reasoning?target.effort:target.model;
  for(String value:values){
   String command=reasoning?"/model --reasoning="+value:"/model "+value;
   option(options,target,(now.equals(value)?"✓  ":"")+value,command);
  }
  option(options,target,"터미널에서 선택   /model","/model");
  options.show();poll();
 }
 void commands(View anchor){
  CodexPanel target=panel;
  if(!target.supported){a.setComposerStatus("명령 메뉴를 사용하려면 PC 연결 프로그램을 업데이트하세요.");return;}
  PopupMenu options=menu(anchor);
  option(options,target,"상태 확인   /status","/status");
  option(options,target,"모델 선택   /model","/model");
  option(options,target,"변경 내용   /diff","/diff");
  option(options,target,"단축키 도움말   ?","/help");
  option(options,target,"대화 이어가기   /resume","/resume");
  option(options,target,"대화 압축…   /compact","/compact");
  options.getMenu().add("마지막 답변을 다른 탭으로…").setOnMenuItemClickListener(item->{a.fleet.handoff();return true;});
  options.getMenu().add("사용량 새로고침").setOnMenuItemClickListener(item->{poll();return true;});
  options.show();
 }
 void usage(){
  if(usage!=null)return;
  CodexPanel target=panel;poll();
  AlertDialog.Builder builder=new AlertDialog.Builder(a).setTitle("Codex 사용량")
   .setMessage(panel.status(System.currentTimeMillis()/1000)).setNegativeButton("닫기",null);
  if(target.supported)builder.setPositiveButton("상세 상태",(d,w)->run(target,"/status",false)).setNeutralButton("새로고침",null);
  usage=TransferViews.show(a,builder,false);
  usage.setOnDismissListener(d->usage=null);
  if(target.supported)usage.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener(v->poll());
 }
 void run(CodexPanel target,String text,boolean confirmed){
  if(target.thread.isEmpty()){a.setComposerStatus("선택한 탭의 대화 연결을 확인하고 있습니다.");return;}
  if(!current(target)||!target.thread.equals(a.terminal.thread)){a.setComposerStatus("선택한 탭이나 대화가 변경되었습니다.");return;}
  if(!a.inputReady())return;
  if(!target.command.isEmpty()){a.setComposerStatus("이전 명령의 전달 결과를 기다리고 있습니다.");return;}
  JSONObject latest=a.link.lastFrame==null?null:a.link.lastFrame.optJSONObject("conversation");
  if(!CodexPanel.addressable(latest)||!target.thread.equals(latest.optString("id"))||
     !target.id.equals(a.link.lastFrame.optString("id"))||!a.terminal.readError.isEmpty()){
   a.setComposerStatus("대화 원본을 확인한 뒤 명령을 실행하세요.");return;
  }
  if(text.equals("/compact")&&!confirmed){
   confirm=TransferViews.show(a,new AlertDialog.Builder(a).setTitle("대화를 압축할까요?")
    .setMessage("현재 Codex 대화에서 이전 내용을 요약해 작업 맥락을 줄입니다.")
    .setNegativeButton("취소",null).setPositiveButton("압축",(d,w)->run(target,text,true)),false);
   confirm.setOnDismissListener(d->confirm=null);return;
  }
  JSONObject command=target.command(text,confirmed);
  if(command==null){a.setComposerStatus("사용 가능한 모델과 추론 수준을 다시 확인하세요.");poll();return;}
  commandText=text;String nonce=target.command;
  if(target.settingPending())render();
  a.setComposerStatus(target.settingPending()?"설정 적용 중…":"명령을 전달하고 있습니다.");
  a.send(command);
  a.ui.postDelayed(()->{
   if(target!=panel||!nonce.equals(target.command))return;
   target.cancelCommand();render();a.setComposerStatus("명령 전달 결과를 확인하지 못했습니다. 터미널을 확인하세요.");poll();
  },30000);
 }
 void message(JSONObject data){
  if(panel.receive(data)){render();return;}
  if(!panel.result(data))return;
  render();
  if(!data.optBoolean("ok")){a.setComposerStatus(data.optString("message","명령을 전달할 수 없습니다."));return;}
  if(commandText.startsWith("/model ")){
   // Show the native receipt now. Older PCs still need a fresh observation.
   a.setComposerStatus(panel.verifiedSetting?"이 대화에 설정을 적용했습니다.":"명령을 전달했습니다. 다음 조회에서 설정을 확인합니다.");
   if(!panel.verifiedSetting)poll();
  }else{
   a.terminal.showTerminal();
   a.setComposerStatus(data.optString("message","터미널에 명령을 전달했습니다."));
  }
 }
}
