package com.terminallink.remote;
import org.json.*;import java.util.*;
// Display-only terminal writes. Only a subsequent original can replace the pending row.
final class SentEchoes {
 static final long NOTICE_MS=8000;
 static long now(){return System.nanoTime()/1000000L;}
 static final class Receipt {
  final long writtenAt=now();final int images;
  final String session,thread,text;final long after,id;final String[] files;
  Receipt(String s,String t,long a,String text,String[] f,int images,long id){this.images=images;session=s;thread=t;after=a;this.text=text;files=f;this.id=id;}
  JSONObject message(long time){String shown=text;for(String file:files)shown+="\n📎 "+file;return MainActivity.obj("role","user","phase",time-writtenAt>=NOTICE_MS?"unconfirmed":"sent","text",shown,"sequence",id);}
 }
 final ArrayList<Receipt> pending=new ArrayList<>();final HashMap<String,Long> matched=new HashMap<>();long serial;
 void clear(){pending.clear();matched.clear();}
 static long last(JSONArray messages){long seq=0;if(messages!=null)for(int i=0;i<messages.length();i++){JSONObject m=messages.optJSONObject(i);if(m!=null)seq=Math.max(seq,m.optLong("sequence"));}return seq;}
 void add(String session,String thread,long after,String text,String[] files){add(session,thread,after,text,files,0);}
 void add(String session,String thread,long after,String text,String[] files,int images){
  if(!thread.isEmpty()&&!thread.startsWith("start:"))pending.add(new Receipt(session,thread,after,text,files,images,--serial));
 }
 long nextNotice(String session,String thread){
  long time=now(),delay=Long.MAX_VALUE;
  for(Receipt r:pending)if(r.session.equals(session)&&r.thread.equals(thread)){
   long left=NOTICE_MS-(time-r.writtenAt);if(left>0)delay=Math.min(left,delay);
  }
  return delay==Long.MAX_VALUE?0:delay;
 }
 static String normalize(String text){return text.replace("\r\n","\n").replace('\r','\n').trim();}
 static boolean matches(String original,Receipt r){
  String body=normalize(original),text=normalize(r.text);if(r.files.length==0)return body.equals(text);
  // Images are listed first. A caption on its own is not evidence of an upload.
  for(int i=1;i<=r.images;i++){
   String marker="[Image #"+i+"]";if(!body.startsWith(marker))return false;
   body=body.substring(marker.length()).trim();
  }
  if(r.images==r.files.length)return body.equals(text);
  if(!body.startsWith((text.isEmpty()?"첨부한 파일을 확인해 줘.":text)+"\n\n첨부 파일 (PC 저장 경로):\n")&&!body.startsWith((text.isEmpty()?"첨부한 파일을 확인해 줘.":text)+"\n\n첨부 파일 (원격 저장 경로):\n"))return false;
  for(int i=r.images;i<r.files.length;i++)if(!body.contains("\n- "+r.files[i]+": \""))return false;
  return true;
 }
 JSONArray project(String session,String thread,JSONArray originals){return project(session,thread,originals,now());}
 JSONArray project(String session,String thread,JSONArray originals,long time){
  if(originals==null)return null;String key=session+"\n"+thread;long consumed=matched.containsKey(key)?matched.get(key):0;
  for(Iterator<Receipt> it=pending.iterator();it.hasNext();){Receipt r=it.next();if(!r.session.equals(session))continue;if(!r.thread.equals(thread)){it.remove();continue;}
   for(int i=0;i<originals.length();i++){JSONObject m=originals.optJSONObject(i);if(m!=null&&m.optString("role").equals("user")&&m.optLong("sequence")>Math.max(r.after,consumed)&&matches(m.optString("text"),r)){consumed=m.optLong("sequence");it.remove();break;}}
  }
  matched.put(key,consumed);ArrayList<Receipt> remaining=new ArrayList<>();for(Receipt r:pending)if(r.session.equals(session)&&r.thread.equals(thread))remaining.add(r);
  if(remaining.isEmpty())return originals;JSONArray result=new JSONArray();
  for(int i=0;i<originals.length();i++){JSONObject m=originals.optJSONObject(i);if(m==null)continue;for(Iterator<Receipt> it=remaining.iterator();it.hasNext();){Receipt r=it.next();if(r.after<m.optLong("sequence")){result.put(r.message(time));it.remove();}}result.put(m);}
  for(Receipt r:remaining)result.put(r.message(time));return result;
 }
}
