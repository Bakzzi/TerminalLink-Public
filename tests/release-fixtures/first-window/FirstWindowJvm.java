package com.terminallink.remote;
import java.util.*;
import java.util.function.*;
import org.json.*;

final class FirstWindowJvm {
 static int checks;
 static class View {static final int GONE=8,VISIBLE=0;int visibility;void setVisibility(int v){visibility=v;}}
 final View header=new View();boolean fullscreen,compact;
 static void check(boolean ok,String reason){if(!ok)throw new AssertionError(reason);checks++;}
 static JSONObject obj(Object... fields){JSONObject o=new JSONObject();for(int i=0;i<fields.length;i+=2)o.put((String)fields[i],fields[i+1]);return o;}
 static class SecureClient {}
 static class TransferViews {static void style(FirstWindowJvm activity,AlertDialog dialog,boolean destructive){}}
 static class CodexControls {boolean enabled;void catalog(boolean supported){enabled=supported;}}
 CodexControls codex=new CodexControls();
 static class Control {
  boolean enabled,busy;
  void setEnabled(boolean v){enabled=v;}void setText(String s){}void setTooltipText(String s){}
  void setAdapter(Object o){} void setSelection(int i){}void clear(String s){}
  ArrayAdapter<String> adapter(String[] a){return new ArrayAdapter<>();}
 }
 static class ArrayAdapter<T> {}
 static class AlertDialog {
  boolean shown;Consumer<AlertDialog> dismiss;BiConsumer<AlertDialog,Integer> confirm;
  void setOnDismissListener(Consumer<AlertDialog> f){dismiss=f;}
  void show(){shown=true;}boolean isShowing(){return shown;}
  void dismiss(){shown=false;dismiss.accept(this);}
  void accept(){confirm.accept(this,0);dismiss();}
  static class Builder{
   AlertDialog d=new AlertDialog();
   Builder(Object owner){}Builder setTitle(String text){return this;}Builder setMessage(String text){return this;}
   Builder setNegativeButton(String text,Object o){return this;}
   Builder setPositiveButton(String text,BiConsumer<AlertDialog,Integer> f){d.confirm=f;return this;}
   AlertDialog create(){return d;}
  }
 }
 String pin="A";
 static class Fleet {boolean canceled;void cancelDelivery(){canceled=true;}}
 Fleet fleet=new Fleet();
 static class Link {
  String pin="A",fleetTarget="";
  boolean parking,connected=true;
  String pendingCreate="",pendingClose="",selectedId="";
  JSONObject windowsMessage,lastFrame;
  /* VIEW */
  Control messageSend=new Control();
  boolean canSend(){return connected;}
  void send(JSONObject j){/* START */}
  void handle(JSONObject j){
   String type=j.optString("type");
   /* PENDING */
   if(type.equals("windows")){
    /* SELECTION */
   }
  }
 }
 String[] windowIds={},windowLabels={};
 String selectedId="",creatingRequest="",closingRequest="",closingId="",status="",notice="";
 boolean canOpenFirst,catalogReady,ready=true,canCreateTerminal=true,canCloseTerminal=true,resumed=true,settingSpinner;
 Control newTerminal=new Control(),closeTerminal=new Control(),attachments=new Control(),terminal=new Control(),windowList=new Control(),unreadTabs=new Control();
 SecureClient client=new SecureClient();
 AlertDialog terminalDialog;Link link=new Link();
 List<JSONObject> sent=new ArrayList<>();
 void send(JSONObject j){sent.add(j);link.send(j);}
 void selectTab(String id){selectedId=id;}
 void setStatus(String s){status=s;}void setComposerStatus(String s){notice=s;}void openReply(){}
 /* CONTROLS */
 void receive(JSONObject j){
  String type=j.optString("type");
  link.handle(j);
  /* RESET */
  if(type.equals("ready")){ready=true;updateCreateButton();}
  /* CATALOG */
  }
 }
 void list(boolean first,String id,String... ids){
  var list=new JSONArray();for(String tab:ids)list.put(obj("id",tab,"title",tab));
  receive(obj("type","windows","firstWindow",first,"windows",list,"selectId",id));
 }
 static class MainActivity {
  final float density;boolean compact=true;
  MainActivity(float density){this.density=density;}
  int dp(int value){return (int)(value*density+.5f);}
 }
 static boolean compactMenu(MainActivity activity){return activity.compact;}
 /* HEIGHT */
 public static void main(String[] args){
  for(float density:new float[]{1f,1.5f,2.625f,2.75f,3f,3.5f}){
   MainActivity screen=new MainActivity(density);
   check(tabRowHeight(screen)==screen.dp(48)-2*screen.dp(6),"tab menu matches the visible selector at fractional density");
   screen.compact=false;
   check(tabRowHeight(screen)==screen.dp(48),"large labels keep full height");
  }
  check(useCompactRows(1f,false)&&useCompactRows(1.3f,false)&&!useCompactRows(1.5f,false)&&!useCompactRows(1f,true),"header compact sizing respects font and accessibility settings");
  var a=new FirstWindowJvm();a.updateCreateButton();
  check(!a.newTerminal.enabled,"no creation before catalog");
  a.receive(obj("type","windows","windows",new JSONArray()));
  check(!a.newTerminal.enabled,"older server does not enable first launch");
  a.list(true,"");
  check(a.header.visibility==View.VISIBLE,"Brand remains accessible when no tab is selected");
  check(a.newTerminal.enabled&&!a.closeTerminal.enabled&&!a.inputReady(),"plus only in empty state");
  a.createTerminal();a.terminalDialog.dismiss();check(a.sent.isEmpty()&&a.newTerminal.enabled,"cancel first launch");
  a.createTerminal();a.client=new SecureClient();a.terminalDialog.accept();check(a.sent.isEmpty(),"stale connection");
  a.createTerminal();a.list(false,"");a.terminalDialog.accept();check(a.sent.isEmpty(),"permission revoked");
  a.list(true,"");a.createTerminal();a.terminalDialog.accept();a.createTerminal();
  check(a.sent.size()==1&&!a.newTerminal.enabled&&!a.windowList.enabled,"only one pending request");
  check(a.sent.get(0).getBoolean("firstWindow")&&a.sent.get(0).getString("source").isEmpty(),"explicit first mode");
  a.receive(obj("type","terminalCreated","request","stale"));
  check(!a.newTerminal.enabled,"wrong receipt cannot unlock operation");
  a.list(false,"first","first");
  a.receive(obj("type","terminalCreated","request",a.creatingRequest,"selected","first"));
  check(a.header.visibility==View.GONE,"Selected tab replaces the title row");
  check(a.selectedId.equals("first")&&a.closeTerminal.enabled&&a.newTerminal.enabled&&a.inputReady(),"first shell selected and ready");
  a.link.lastFrame=new JSONObject();a.link.historyBase=new JSONObject();a.link.historySession="first";a.link.pendingHistory=new Object();
  a.link.chooseView("first",false);
  check(a.link.lastFrame!=null&&a.link.pendingHistory!=null,"same selection keeps the current page and in-flight request");
  a.createTerminal();a.terminalDialog.accept();
  check(!a.sent.get(1).getBoolean("firstWindow")&&a.sent.get(1).getString("source").equals("first"),"second launch targets existing window");
  a.list(false,"new","first","different","new");
  a.receive(obj("type","terminalCreated","request",a.creatingRequest,"selected","new"));
  check(a.selectedId.equals("new")&&a.link.selectedId.equals("new"),"verified selection wins over unrelated tab");
  check(a.link.lastFrame==null&&a.link.pendingHistory==null&&a.link.historyBase==null&&a.link.historySession.isEmpty(),"automatic tab switch discards previous history and in-flight request");
  a.createTerminal();a.terminalDialog.accept();
  a.receive(obj("type","terminalCreateError","request",a.creatingRequest,"message","failed"));
  a.setStatus("updated model");check(a.notice.equals("failed")&&a.newTerminal.enabled,"error survives model refresh");
  a.createTerminal();a.terminalDialog.accept();a.link.pendingCreate="";
  a.receive(obj("type","connecting"));a.receive(obj("type","ready"));a.list(true,"");
  check(a.creatingRequest.isEmpty()&&a.newTerminal.enabled&&a.sent.size()==4,"reconnect unlocks without replay");
  a.receive(obj("type","windows","chooseTab",true,"windows",new JSONArray().put(obj("id","x")).put(obj("id","y"))));
  check(a.selectedId.isEmpty()&&!a.newTerminal.enabled&&!a.closeTerminal.enabled&&!a.inputReady(),"ambiguous first window requires explicit selection");
  var view=new FirstWindowJvm();
  view.link.fleetTarget="wanted";
  view.list(false,"other","other","wanted");
  check(view.selectedId.equals("wanted")&&view.link.selectedId.equals("wanted")&&view.inputReady(),"open the exact tab irrespective of server default");
  view.link.pin="B";
  check(!view.inputReady(),"a stale phone view cannot write to another PC with the same tab ID");
  view.link.pin="A";view.link.fleetTarget="closed";
  view.list(false,"other","other","wanted");
  check(view.fleet.canceled&&view.selectedId.isEmpty()&&view.link.selectedId.isEmpty()&&!view.inputReady(),"closed tab must not fall back to a previously selected tab");
  view.list(false,"","wanted","other");
  check(!view.inputReady(),"refresh after disappearance still requires explicit selection");
  view.link.fleetTarget="two";
  view.list(false,"","one","two","two");
  check(!view.inputReady(),"two identical session IDs cannot be opened automatically");
  System.out.println("PASS "+checks+" mobile first-window and existing-tab control checks");
 }
}
