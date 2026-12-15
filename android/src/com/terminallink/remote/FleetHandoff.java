package com.terminallink.remote;

import org.json.*;

// A local, temporary copy for review, never a background work queue or a terminal command.
final class FleetHandoff {
 final String sourcePc,sourceTab,sourceThread,text;
 private FleetHandoff(String pc,String tab,String thread,String text){
  sourcePc=pc;sourceTab=tab;sourceThread=thread;this.text=text;
 }
 static FleetHandoff from(String pc,String tab,JSONObject frame){
  if(pc.isEmpty()||tab.isEmpty()||frame==null||!tab.equals(frame.optString("id")))return null;
  JSONObject c=frame.optJSONObject("conversation");
  if(!ConversationStatus.available(c)||c.optString("id").isEmpty())return null;
  JSONArray rows=c.optJSONArray("messages");
  for(int i=rows.length()-1;i>=0;i--){
   JSONObject m=rows.optJSONObject(i);if(m==null)continue;
   String phase=m.optString("phase");
   if(!"assistant".equals(m.optString("role"))||!("final_answer".equals(phase)||"final".equals(phase)))continue;
   String s=m.optString("text").trim();if(!s.isEmpty())return new FleetHandoff(pc,tab,c.optString("id"),s);
  }
  return null;
 }
 boolean matchesSource(String pc,String tab,JSONObject frame){
  FleetHandoff active=from(pc,tab,frame);
  return active!=null&&sourcePc.equals(pc)&&sourceTab.equals(tab)&&sourceThread.equals(active.sourceThread)&&text.equals(active.text);
 }
 boolean canTarget(String pc,String id){
  return !pc.isEmpty()&&!id.isEmpty()&&!(pc.equals(sourcePc)&&id.equals(sourceTab));
 }
 static final class Destination {
  final FleetHandoff result;
  final String pc,tab;
  Destination(FleetHandoff result,String pc,String tab){this.result=result;this.pc=pc;this.tab=tab;}
  String thread(String activePc,String activeId,JSONObject frame){
   if(!result.canTarget(pc,tab)||!pc.equals(activePc)||!tab.equals(activeId)||frame==null||!tab.equals(frame.optString("id")))return "";
   JSONObject c=frame.optJSONObject("conversation");
   if(!ConversationStatus.available(c)||c.optBoolean("readOnly"))return "";
   String thread=c.optString("id");
   return thread.equals(result.sourceThread)&&pc.equals(result.sourcePc)?"":thread;
  }
 }
}
