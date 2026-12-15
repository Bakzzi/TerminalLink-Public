package com.terminallink.remote;

import com.terminallink.remote.FleetBoard.Pc;
import com.terminallink.remote.FleetBoardModel.Group;
import com.terminallink.remote.FleetBoardModel.Task;
import java.util.*;
import org.json.JSONArray;
import org.json.JSONObject;

// Type-check the Android view against the real SDK. Do not start an Activity,
// simulate a live pairing, bind a socket or call an Android stub on the JVM.
final class MainActivity extends android.app.Activity {
 int dp(int size){throw new AssertionError("JVM check must not run Android UI");}
}

public final class FleetBoardJvm {
 static void check(boolean value,String reason){
  if(!value)throw new AssertionError(reason);
 }
 static JSONObject tab(String id,String state,int requests,int age){
  return new JSONObject().put("id",id).put("title","작업 "+id).put("status",state)
    .put("ageSec",age).put("requests",requests).put("agent","Codex");
 }
 static JSONObject fleet(JSONObject... tabs){
  JSONArray list=new JSONArray();for(JSONObject tab:tabs)list.put(tab);
  return new JSONObject().put("type","fleet").put("windows",list)
    .put("cpu",0).put("ram",100).put("disk",-1);
 }
 static Pc online(String pin,JSONObject data){
  return new Pc(pin,"작업실",pin.equals("a"),true,"",data);
 }
 public static void main(String[] args){
  Pc a=online("a",fleet(tab("same","idle",0,-1),tab("w","working",0,600),
    tab("u","unread",0,180),tab("unknown","future",0,-1),tab("r","request",2,900)));
  Pc b=online("b",fleet(tab("same","request",1,12),tab("e","error",0,-1),
    tab("urgent","working",3,800),tab("w","working",0,599)));
  Pc lost=new Pc("c","집",false,false,"연결 안 됨",fleet(tab("x","request",1,12)));
  FleetBoardModel all=new FleetBoardModel(Arrays.asList(a,b,lost));
  check(all.total==9&&all.online==2,"count live tasks only");
  check(!all.names.get("a").equals(all.names.get("b")),"disambiguate duplicate labels");
  Map<Group,List<Task>> groups=all.groups("");
  check(new ArrayList<>(groups.keySet()).equals(Arrays.asList(Group.REQUEST,Group.ERROR,
    Group.UNREAD,Group.WORKING,Group.IDLE,Group.UNKNOWN)),"priority ordered on all PCs");
  List<Task> requests=groups.get(Group.REQUEST);
  check(requests.size()==3&&requests.get(0).pc==a&&requests.get(0).requests==2
    &&requests.get(1).pc==b&&requests.get(2).id.equals("urgent"),"multiple requests, PC and native order");
  check(all.groups("a").get(Group.IDLE).get(0).id.equals("same")
    &&all.groups("b").get(Group.REQUEST).get(0).id.equals("same"),"same window ID different PCs");
  check(all.canOpen("a","same")&&!all.canOpen("a","e")&&all.canOpen("b","e"),"exact task selection");
  check(all.canOpen("c","")&&!all.canOpen("c","x")&&!all.canScreen("c")
    &&all.groups("c").isEmpty()&&lost.percent("cpu")==-1,"offline switch only, never use stale data");
  check(all.canScreen("b")&&a.percent("cpu")==0&&a.percent("ram")==100&&a.percent("disk")==-1,"health bounds");
  check(groups.get(Group.WORKING).get(0).quiet()&&!groups.get(Group.WORKING).get(1).quiet()
    &&!requests.get(0).quiet(),"quiet indicator only for aged working rows");
  check(groups.get(Group.WORKING).get(0).lastActivity().equals("10분 전")
    &&groups.get(Group.IDLE).get(0).lastActivity().isEmpty(),"unknown age remains unknown");
  JSONObject malformed=fleet(tab("dup","idle",0,0),tab("dup","request",1,0),tab("dup","error",0,0),
    tab("","request",1,0),tab(" spaces ","working",0,0),new JSONObject(),
    tab("noTitle","working",0,-1).put("title",JSONObject.NULL)).put("cpu",101);
  Pc changed=online("a",malformed);
  FleetBoardModel update=new FleetBoardModel(Collections.singletonList(changed));
  check(update.total==1&&!update.canOpen("a","dup")&&!update.canOpen("a","same")
    &&!update.canOpen("b","")&&!update.canScreen("b"),"ambiguous, removed and stale rows");
  check(update.filter("b").isEmpty()&&update.filter("a").equals("a"),"filter deletion fallback");
  Task noTitle=update.groups("").get(Group.WORKING).get(0);
  check(noTitle.title.equals("제목 없는 터미널")&&!noTitle.quiet()&&changed.percent("cpu")==-1,
    "malformed telemetry never becomes a claim");
  Pc waiting=new Pc("c","집",false,false,"작업 확인 중",null);
  FleetBoardModel loading=new FleetBoardModel(Collections.singletonList(waiting));
  check(loading.empty("").contains("확인하고")&&!loading.canScreen("c")
    &&!loading.empty("").equals(all.empty("c")),"distinguish connecting from failed");
  check(new FleetBoardModel(Collections.emptyList()).empty("").contains("추가"),"no saved PC");
  check(new FleetBoardModel(Collections.singletonList(online("a",fleet()))).empty("").contains("공유된"),
    "empty live catalogue");
  FleetBoardModel ambiguous=new FleetBoardModel(Collections.singletonList(
    online("b",fleet(tab("same","request",1,1),tab("same","idle",0,1)))));
  check(ambiguous.total==0&&ambiguous.empty("").contains("식별"),"bad IDs do not imply an empty PC");
  Pc missing=new Pc("private","private",false,false,"",null);
  check(!missing.label.contains("private")&&missing.state().equals("오프라인"),"no pin as a display name");
  System.out.println("PASS FleetBoard SDK compile and JVM priority, PC identity, offline, age, filters and telemetry checks");
 }
}
