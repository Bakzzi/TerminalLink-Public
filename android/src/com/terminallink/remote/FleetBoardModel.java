package com.terminallink.remote;

import com.terminallink.remote.FleetBoard.Pc;
import java.util.*;
import org.json.JSONArray;
import org.json.JSONObject;

// A board refresh is read-only. Keep the PC with every window, even in the
// combined list. A session ID is only meaningful on its originating PC.
final class FleetBoardModel {
 enum Group {
  REQUEST("응답 필요"), ERROR("오류"), UNREAD("읽지 않은 답변"),
  WORKING("작업 중"), IDLE("대기 중"), UNKNOWN("상태 미확인");
  final String label;
  Group(String label){this.label=label;}
  static Group from(String status,int requests){
   if(requests>0)return REQUEST;
   switch(status){
    case "request":return REQUEST;
    case "error":return ERROR;
    case "unread":return UNREAD;
    case "working":return WORKING;
    case "idle":return IDLE;
    default:return UNKNOWN;
   }
  }
 }
 static final class Task {
  final Pc pc;
  final String id,title,agent;
  final Group group;
  final int requests,age;
  Task(Pc pc,String id,JSONObject window){
   this.pc=pc;this.id=id;
   String text=field(window,"title");
   title=text.isEmpty()?"제목 없는 터미널":text;
   agent=field(window,"agent");
   requests=Math.max(0,window.optInt("requests",0));
   group=Group.from(field(window,"status"),requests);
   age=window.optInt("ageSec",-1);
  }
  // Time without an observed update is not evidence that the agent stopped.
  boolean quiet(){return group==Group.WORKING&&age>=600;}
  String lastActivity(){
   if(age<0)return "";
   if(age<60)return "방금";
   if(age<3600)return age/60+"분 전";
   if(age<86400)return age/3600+"시간 전";
   return age/86400+"일 전";
  }
 }
 static String field(JSONObject json,String key){
  Object value=json.opt(key);
  return value instanceof String?((String)value).trim():"";
 }
 final Map<String,Pc> pcs=new LinkedHashMap<>();
 final Map<String,Map<String,Task>> windows=new HashMap<>();
 final Map<String,String> names=new HashMap<>();
 int online,total;

 FleetBoardModel(List<Pc> supplied){
  Map<String,Integer> counts=new HashMap<>(),numbers=new HashMap<>();
  for(Pc pc:supplied)if(!pc.pin.isEmpty())pcs.put(pc.pin,pc);
  for(Pc pc:pcs.values())counts.put(pc.label,counts.getOrDefault(pc.label,0)+1);
  for(Pc pc:pcs.values()){
   int number=numbers.getOrDefault(pc.label,0)+1;
   numbers.put(pc.label,number);
   names.put(pc.pin,pc.label+(counts.get(pc.label)>1?" ("+number+")":""));
   if(pc.online)online++;
   Map<String,Task> tasks=new LinkedHashMap<>();
   windows.put(pc.pin,tasks);
   JSONArray list=pc.windows();
   if(list==null)continue;
   Set<String> seen=new HashSet<>();
   for(int i=0;i<list.length();i++){
    JSONObject item=list.optJSONObject(i);
    if(item==null)continue;
    String id=field(item,"id");
    if(id.isEmpty()||!id.equals(item.opt("id")))continue;
    if(!seen.add(id)){tasks.remove(id);continue;}
    tasks.put(id,new Task(pc,id,item));
   }
   total+=tasks.size();
  }
 }

 boolean canOpen(String pin,String id){
  return pcs.containsKey(pin)&&(id.isEmpty()||windows.get(pin).containsKey(id));
 }
 boolean canScreen(String pin){
  Pc pc=pcs.get(pin);
  return pc!=null&&pc.online;
 }
 String filter(String pin){return pcs.containsKey(pin)?pin:"";}
 // Iteration order is the priority. Inside a section keep the saved PC order
 // and native tab order stable as new ages and resource readings arrive.
 Map<Group,List<Task>> groups(String filter){
  Map<Group,List<Task>> result=new EnumMap<>(Group.class);
  for(Pc pc:pcs.values()){
   if(!filter.isEmpty()&&!filter.equals(pc.pin))continue;
   for(Task task:windows.get(pc.pin).values()){
    result.computeIfAbsent(task.group,k->new ArrayList<>()).add(task);
   }
  }
  return result;
 }
 String empty(String filter){
  if(pcs.isEmpty())return "등록된 PC가 없습니다.\n‘+ PC’를 눌러 PC를 추가하세요.";
  int visible=0,received=0;
  boolean waiting=false;
  for(Pc pc:pcs.values()){
   if(!filter.isEmpty()&&!filter.equals(pc.pin))continue;
   visible++;
   JSONArray snapshot=pc.windows();
   if(snapshot!=null){
    if(snapshot.length()>0&&windows.get(pc.pin).isEmpty())
     return "작업 목록에서 탭을 식별할 수 없습니다.\n새로고침을 눌러 다시 확인하세요.";
    received++;
   }
   if(pc.waiting())waiting=true;
  }
  if(waiting)return "PC에서 작업 목록을 확인하고 있습니다.";
  if(received==0)return "작업 목록을 불러오지 못했습니다.\nPC 연결 상태를 확인하세요.";
  return received==visible?"공유된 터미널이 없습니다.":"연결된 PC에 공유된 터미널이 없습니다.";
 }
}
