package com.terminallink.remote;
import org.json.*;import android.app.*;import java.util.*;
public class RecordNotificationJvm {
 static void check(boolean ok,String name){if(!ok)throw new AssertionError(name);System.out.println("PASS "+name);}
 static Notification note(LinkService s,String thread,long n){for(android.service.notification.StatusBarNotification item:s.nm.getActiveNotifications())if(item.getId()==7002&&item.getTag().equals(AnswerReceipts.tag(thread,n)))return item.getNotification();return null;}
 static JSONObject chat(String id,boolean ro,long n){return MainActivity.obj("id",id,"source",ro?"remote":"record","readOnly",ro,"messages",new JSONArray().put(MainActivity.obj("role","assistant","phase","final","text","answer "+n,"sequence",n)));}
 public static void main(String[] args)throws Exception {
  for(boolean readOnly:new boolean[]{false,true}){
   LinkService service=new LinkService();
   service.readyMessage=MainActivity.obj("notificationReply",1);
   String id=readOnly?"remote-tab":"local-tab",thread=id+"-thread";
   service.observe(id,id,chat(thread,readOnly,1));
   check(service.nm.posts==0,"Existing history does not notify "+id);
   service.observe(id,id,chat(thread,readOnly,2));
   Notification answer=note(service,thread,2);
   check(answer!=null&&answer.reply==!readOnly,"Legacy connector notification respects input authority "+id);
   service.observe(id,id,chat(thread,readOnly,2));
   check(service.nm.posts==1,"Repeated snapshot does not notify again "+id);
   service.readAnswers(id,thread,new HashSet<>(Arrays.asList(2L)));
   check(note(service,thread,2)==null,"Reading removes matching notification "+id);
   service.observe(id,id,chat(thread,readOnly,1));
   service.observe(id,id,chat(thread,readOnly,2));
   check(service.nm.posts==1,"Out-of-order history does not revive read notification "+id);
  }
 }
}
