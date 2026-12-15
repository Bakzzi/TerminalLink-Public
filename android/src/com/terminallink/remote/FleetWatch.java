package com.terminallink.remote;

import org.json.*;

// UI-thread state machine. Only one outstanding summary request per connected PC.
final class FleetWatch {
 static final long PERIOD=5000, DEADLINE=12000;
 enum Step { NONE, CONNECT, QUERY, TIMEOUT }
 private enum State { OFF, CONNECTING, READY, REQUESTED, LEGACY, CLOSED }
 private State state=State.OFF;
 private long due;
 private int failures;
 private boolean screen;
 String info="연결 중";
 JSONObject snapshot;
 FleetWatch(boolean supported){
  if(!supported){state=State.LEGACY;info="PC 연결 후 업데이트 확인";}
 }
 static boolean query(String op){return "fleet".equals(op)||"screenSources".equals(op)||"screenFrame".equals(op);}
 boolean waiting(){return state==State.REQUESTED;}
 boolean online(){return (state==State.READY||state==State.REQUESTED)&&snapshot!=null;}
 boolean canView(){return online()&&screen;}
 Step tick(long now){
  if(now<due)return Step.NONE;
  switch(state){
   case OFF:state=State.CONNECTING;due=now+DEADLINE;info="연결 중";return Step.CONNECT;
   case READY:state=State.REQUESTED;due=now+DEADLINE;return Step.QUERY;
   case CONNECTING:case REQUESTED:return Step.TIMEOUT;
   default:return Step.NONE;
  }
 }
 void retry(){if(state==State.READY||state==State.OFF)due=0;}
 boolean receive(JSONObject msg,long now){
  String type=msg.optString("type");
  if(state==State.CONNECTING&&"ready".equals(type)&&msg.optInt("fleet")==1){
   screen=msg.optInt("screen")==1;state=State.READY;due=0;info="작업 확인 중";return true;
  }
  if(state==State.REQUESTED&&"fleet".equals(type)&&msg.optJSONArray("windows")!=null){
   snapshot=msg;failures=0;state=State.READY;due=now+PERIOD;info="";return true;
  }
  return false;
 }
 boolean contains(String id){
  return online()&&!resolve(snapshot.optJSONArray("windows"),id).isEmpty();
 }
 static String resolve(JSONArray rows,String id){
  if(rows==null||id==null||id.isEmpty())return "";
  int matches=0;
  for(int i=0;i<rows.length();i++){
   JSONObject row=rows.optJSONObject(i);if(row!=null&&id.equals(row.optString("id")))matches++;
  }
  return matches==1?id:"";
 }
 void lost(long now){
  if(state==State.CLOSED||state==State.LEGACY)return;
  state=State.OFF;screen=false;snapshot=null;info="연결 안 됨";
  due=now+Math.min(30000L,2500L<<Math.min(failures++,4));
 }
 void close(){state=State.CLOSED;snapshot=null;screen=false;}
}
