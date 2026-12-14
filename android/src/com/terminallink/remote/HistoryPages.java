package com.terminallink.remote;

import java.util.Iterator;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

final class HistoryPages {
 static final int SIZE=40;

 static final class Selection {
  private String id="";
  String token="";
  void reset(){id="";token="";}
  boolean choose(String next,boolean supported){
   boolean tagged=supported&&!next.isEmpty();
   if(id.equals(next)&&tagged==!token.isEmpty())return false;
   id=next;token=tagged?java.util.UUID.randomUUID().toString():"";
   return true;
  }
  boolean accepts(JSONObject frame){
   return !id.isEmpty()&&id.equals(frame.optString("id"))&&token.equals(frame.optString("selectionToken"));
  }
 }

 static JSONObject copy(JSONObject source)throws JSONException{
  JSONObject result=new JSONObject();
  for(Iterator<String> keys=source.keys();keys.hasNext();){
   String key=keys.next();result.put(key,source.get(key));
  }
  return result;
 }

 static JSONObject merge(JSONObject previous,JSONObject next)throws JSONException{
  if(next==null||next.optString("historyRevision").isEmpty())return EventStream.merge(previous,next);
  int start=next.optInt("historyStart",-1),total=next.optInt("historyTotal",-1);
  JSONArray rows=next.getJSONArray("messages");
  if(start<0||start>total||rows.length()!=total-start)throw new JSONException("Invalid history window");
  boolean same=sameRevision(previous,next.optString("id"),next.optString("historyRevision"));
  if(next.optBoolean("delta")){
   if(!same||previous.optInt("historyTotal",-1)!=start)throw new JSONException("Missing history revision");
   return EventStream.merge(previous,next).put("historyStart",previous.getInt("historyStart"));
  }
  if(!same)return next;
  int oldStart=previous.getInt("historyStart"),oldTotal=previous.getInt("historyTotal");
  if(oldStart>=start||oldTotal<start||oldTotal>total)return next;
  JSONArray combined=new JSONArray(),old=previous.getJSONArray("messages");
  for(int i=0;i<start-oldStart;i++)combined.put(old.getJSONObject(i));
  for(int i=0;i<rows.length();i++)combined.put(rows.getJSONObject(i));
  return copy(next).put("historyStart",oldStart).put("messages",combined);
 }

 static JSONObject prepend(JSONObject current,JSONObject page)throws JSONException{
  if(!sameRevision(current,page.optString("thread"),page.optString("historyRevision")))return null;
  int start=page.optInt("historyStart",-1),end=page.optInt("historyEnd",-1);
  JSONArray rows=page.getJSONArray("messages");
  if(end!=current.optInt("historyStart",-1)||start<0||end<=start||end-start>SIZE||rows.length()!=end-start)return null;
  JSONArray combined=new JSONArray(),tail=current.getJSONArray("messages");
  for(int i=0;i<rows.length();i++)combined.put(rows.getJSONObject(i));
  for(int i=0;i<tail.length();i++)combined.put(tail.getJSONObject(i));
  return copy(current).put("historyStart",start).put("messages",combined);
 }

 static boolean sameRevision(JSONObject value,String thread,String revision){
  return value!=null&&!revision.isEmpty()&&thread.equals(value.optString("id"))&&revision.equals(value.optString("historyRevision"));
 }
}
