package com.terminallink.remote;
import java.util.*;
import org.json.*;
import static com.terminallink.remote.FleetWatch.Step.*;

public final class MultiPcJvm {
 static int checks;
 static void test(boolean value,String reason){if(!value)throw new AssertionError(reason);checks++;}
 static final String a=String.join("",Collections.nCopies(64,"A")),b=a.replace('A','B');
 static JSONObject snapshot(String id){
  return new JSONObject().put("type","fleet").put("windows",new JSONArray().put(new JSONObject().put("id",id)));
 }
 static JSONObject row(String role,String phase,String text){
  return new JSONObject().put("role",role).put("text",text).put("phase",phase);
 }
 static JSONObject frame(String id,String thread){
  return new JSONObject().put("id",id).put("conversation",new JSONObject().put("source","record").put("id",thread)
   .put("messages",new JSONArray().put(row("user","","input")).put(row("assistant","final_answer","완료한 답변"))
    .put(row("assistant","commentary","진행 내용")).put(row("user","","다음 질문"))));
 }
 static FleetWatch active(){
  FleetWatch w=new FleetWatch(true);
  test(w.tick(0)==CONNECT&&w.tick(1)==NONE,"single connection attempt");
  test(!w.receive(snapshot("same"),2),"no summary before trusted ready");
  test(w.receive(new JSONObject().put("type","ready").put("fleet",1).put("screen",1),3),"ready");
  test(w.tick(3)==QUERY&&!w.online()&&w.tick(4)==NONE,"only one outstanding poll");
  test(w.receive(snapshot("same"),5)&&w.contains("same")&&w.canView(),"summary");
  return w;
 }
 public static void main(String[] args){
  FleetDirectory d=new FleetDirectory("[]");
  d.migrate(a,"one.example",49443);d.migrate(a,"other.example",123);
  test(d.entries.size()==1&&"one.example".equals(d.label(a))&&!d.entries.get(a).supported,"legacy import once");
  d.confirmed(a,"one.example",49443,true);d.confirmed(b,"one.example",49500,true);
  test(d.entries.size()==2&&!d.label(a).equals(d.label(b)),"same address, distinct certificates");
  test(d.rename(a,"회사")&&d.rename(b,"집")&&!d.rename(b,"회사"),"rename does not modify another PC");
  d.confirmed(a,"changed.example",3333,true);
  d=new FleetDirectory(d.save());
  test(d.entries.get(a).port==3333&&d.entries.get(b).port==49500&&d.label(a).equals("회사")&&d.label(b).equals("집"),"rename and endpoint survive restart");
  test(!d.save().contains("token")&&!d.save().contains("conversation"),"no registration secrets or transcript stored");
  test(!d.rename(a,"bad\nname")&&!d.rename(b,"  ")&&!d.rename(b,"bad\u202ename"),"invalid names");
  test(!FleetDirectory.valid(a,"example@host",1)&&!FleetDirectory.valid("bad","ok",2)&&!FleetDirectory.valid(a,"ok",65536),"invalid endpoints");
  test(new FleetDirectory("[null,{},1]").entries.isEmpty(),"invalid legacy entries");
  d.entries.remove(a);test(new FleetDirectory(d.save()).entries.containsKey(b),"forget only one");
  FleetWatch first=active(),second=active();
  test(first.tick(5004)==NONE&&first.tick(5005)==QUERY&&first.tick(5006)==NONE,"no eager repeated sampling");
  first.retry();test(first.tick(5007)==NONE,"manual refresh coalesces");
  test(first.tick(17005)==TIMEOUT,"response timeout");
  first.lost(17006);
  test(!first.contains("same")&&!first.canView()&&second.contains("same"),"isolate same terminal IDs on disconnect");
  test(!first.receive(snapshot("same"),17008)&&first.tick(17009)==NONE,"late answer cannot revive old identity");
  first.retry();test(first.tick(17010)==CONNECT,"manual reconnect after timeout");
  first.close();test(first.tick(100000)==NONE&&!first.receive(snapshot("same"),100001),"closed cannot reconnect");
  test(new FleetWatch(false).tick(0)==NONE,"legacy host must not be displaced");
  for(String op:new String[]{"text","key","hello","requestSubmit","select","createTerminal","sharedUpload","closeTerminal","pushRegister"})
   test(!FleetWatch.query(op),"observer cannot write "+op);
  test(FleetWatch.query("screenFrame")&&FleetWatch.query("screenSources")&&FleetWatch.query("fleet"),"read-only verbs");
  JSONArray items=snapshot("a").getJSONArray("windows");
  test(FleetWatch.resolve(items,"b").isEmpty(),"missing target never selects first");
  items.put(new JSONObject().put("id","b"));
  test(FleetWatch.resolve(items,"b").equals("b"),"reordered list");
  items.put(new JSONObject().put("id","b"));
  test(FleetWatch.resolve(items,"b").isEmpty(),"ambiguous target");
  JSONObject source=frame("same","thread");
  FleetHandoff result=FleetHandoff.from(a,"same",source);
  test(result!=null&&result.text.equals("완료한 답변"),"only verified assistant final");
  test(!result.canTarget(a,"same")&&result.canTarget(b,"same"),"route by PC and tab");
  FleetHandoff.Destination dest=new FleetHandoff.Destination(result,b,"same");
  test(dest.thread(b,"same",source).equals("thread"),"same tab and conversation IDs on another PC");
  test(dest.thread(a,"same",source).isEmpty()&&dest.thread(b,"missing",source).isEmpty(),"changed recipient");
  test(!result.matchesSource(a,"same",frame("same","other")),"replaced source");
  source.getJSONObject("conversation").put("source","screen");
  test(FleetHandoff.from(a,"same",source)==null&&dest.thread(b,"same",source).isEmpty(),"no screen text forwarding");
  source.getJSONObject("conversation").put("source","remote").put("readOnly",true);
  test(FleetHandoff.from(a,"same",source)!=null&&dest.thread(b,"same",source).isEmpty(),"read-only original cannot be destination");
  System.out.println("PASS "+checks+" multi-PC registry, transport state, same IDs, handoff and isolation checks");
 }
}
