package com.terminallink.remote;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import org.json.JSONArray;
import org.json.JSONObject;

// The window holds references into the received transcript. It never alters or
// truncates the original used for requests, sends, or exact read receipts.
final class TranscriptWindow<V> {
 static final int PAGE=40;
 interface Rows<V> {
  V create(JSONObject message);
  void bind(V row,JSONObject message);
  void insert(int index,V row);
  void remove(int index,V row);
  void move(int from,int to,V row);
 }
 private static final class Entry<V> {
  final V row;
  JSONObject message;
  Entry(V row,JSONObject message){this.row=row;this.message=message;}
 }
 private final Rows<V> renderer;
 private final ArrayList<Entry<V>> visible=new ArrayList<>();
 private JSONArray previous;
 private boolean shown;
 private int start,requested=PAGE;

 TranscriptWindow(Rows<V> renderer){this.renderer=renderer;}
 int size(){return visible.size();}
 V row(int index){return visible.get(index).row;}
 boolean hasEarlier(){return start>0;}
 void clear(){
  for(int i=visible.size()-1;i>=0;i--)renderer.remove(i,visible.get(i).row);
  visible.clear();previous=null;shown=false;start=0;requested=PAGE;
 }
 boolean earlier(JSONArray messages){
  if(messages==null||!hasEarlier())return false;
  requested=Math.max(requested,visible.size())+Math.min(PAGE,start);
  return update(messages,false,true);
 }
 boolean latest(JSONArray messages){
  if(requested==PAGE&&start==tailStart(messages,PAGE))return update(messages,true,false);
  requested=PAGE;
  return update(messages,true,true);
 }
 boolean prepend(JSONArray messages){
  requested=messages.length();
  return update(messages,false,true);
 }
 boolean update(JSONArray messages,boolean followTail){return update(messages,followTail,false);}
 private static boolean hidden(JSONObject row){
  return row!=null&&row.optString("role").equals("user")&&ChatCommands.standalone(row.optString("text"));
 }
 // Raw offsets belong to the wire protocol. Count visible rows only when selecting the tail.
 private static int tailStart(JSONArray messages,int count){
  int index=messages==null?0:messages.length();
  while(index>0&&count>0)if(!hidden(messages.optJSONObject(--index)))count--;
  while(index>0&&hidden(messages.optJSONObject(index-1)))index--;
  return index;
 }
 private boolean update(JSONArray messages,boolean followTail,boolean force){
  if(shown&&messages==previous&&!force)return false;
  shown=true;previous=messages;
  int length=messages==null?0:messages.length(),first=tailStart(messages,requested);
  if(!followTail&&!visible.isEmpty()&&messages!=null){
   int retained=locate(messages,visible.get(0).message,start);
   if(retained>=0)first=Math.min(first,retained);
  }
  boolean changed=(start==0)!=(first==0);
  start=first;
  Map<Long,List<Entry<V>>> reusable=new HashMap<>();
  for(Entry<V> entry:visible)reusable.computeIfAbsent(entry.message.optLong("sequence"),key->new ArrayList<>()).add(entry);
  ArrayList<Entry<V>> next=new ArrayList<>();
  for(int i=first;i<length;i++){
   JSONObject item=messages.optJSONObject(i);if(item==null||hidden(item))continue;
   List<Entry<V>> sameSequence=reusable.get(item.optLong("sequence"));
   Entry<V> entry=take(sameSequence,item);
   if(entry==null){entry=new Entry<>(renderer.create(item),item);changed=true;}
   else if(entry.message!=item){
    if(!same(entry.message,item)){renderer.bind(entry.row,item);changed=true;}
    entry.message=item;
   }
   next.add(entry);
  }
  Set<Entry<V>> keep=new HashSet<>(next);
  for(int i=visible.size()-1;i>=0;i--)if(!keep.contains(visible.get(i))){
   renderer.remove(i,visible.remove(i).row);changed=true;
  }
  for(int i=0;i<next.size();i++){
   Entry<V> entry=next.get(i);
   if(i<visible.size()&&visible.get(i)==entry)continue;
   int from=visible.indexOf(entry);
   if(from>=0){visible.remove(from);renderer.move(from,i,entry.row);}
   else renderer.insert(i,entry.row);
   visible.add(i,entry);changed=true;
  }
  return changed;
 }
 private Entry<V> take(List<Entry<V>> candidates,JSONObject message){
  if(candidates==null||candidates.isEmpty())return null;
  for(int i=0;i<candidates.size();i++)if(same(candidates.get(i).message,message))return candidates.remove(i);
  return candidates.remove(0);
 }
 private static int locate(JSONArray items,JSONObject anchor,int oldIndex){
  if(oldIndex<items.length()&&same(anchor,items.optJSONObject(oldIndex)))return oldIndex;
  for(int i=items.length()-1;i>=0;i--)if(same(anchor,items.optJSONObject(i)))return i;
  return -1;
 }
 static boolean same(JSONObject a,JSONObject b){
  return a==b||b!=null&&a.optLong("sequence")==b.optLong("sequence")
   &&a.optString("role").equals(b.optString("role"))&&a.optString("phase").equals(b.optString("phase"))
   &&a.optString("text").equals(b.optString("text"));
 }
 static long finalSequence(JSONObject row){
  String phase=row.optString("phase");
  long sequence=row.optLong("sequence");
  return sequence>0&&row.optString("role").equals("assistant")&&(phase.equals("final")||phase.equals("final_answer"))
   &&!row.optString("text").isEmpty()?sequence:0;
 }
}
