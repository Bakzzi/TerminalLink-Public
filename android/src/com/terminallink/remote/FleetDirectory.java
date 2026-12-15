package com.terminallink.remote;

import java.util.*;
import org.json.*;

// The TLS certificate identifies a PC. Names, addresses, tab IDs and list positions never do.
final class FleetDirectory {
 static final String KEY="trusted-pcs-v1";
 static final class Host {
  final String pin,host,name;
  final int port;
  final boolean supported;
  Host(String pin,String host,int port,String name,boolean supported){
   this.pin=pin;this.host=host;this.port=port;this.name=name;this.supported=supported;
  }
  String label(){return name.isEmpty()?host:name;}
 }
 final LinkedHashMap<String,Host> entries=new LinkedHashMap<>();
 static String clean(String s){
  return s==null?"":s.replaceAll("[\\p{Cntrl}\\p{Cf}\\p{Zl}\\p{Zp}]","").trim();
 }
 static boolean valid(String pin,String host,int port){
  return pin!=null&&pin.matches("[A-F0-9]{64}")&&host!=null&&!host.isEmpty()&&host.length()<=253
    &&host.equals(clean(host))&&!host.matches(".*[\\s/@?#].*")&&port>=1&&port<=65535;
 }
 static boolean validName(String name){return name!=null&&!name.isEmpty()&&name.equals(clean(name))&&name.length()<=32;}
 FleetDirectory(String data){
  try{
   JSONArray array=new JSONArray(data);
   for(int i=0;i<array.length();i++){
    JSONObject x=array.optJSONObject(i);if(x==null)continue;
    String pin=x.optString("pin"),h=x.optString("host"),name=x.optString("name");
    int port=x.optInt("port");
    if(valid(pin,h,port))entries.put(pin,new Host(pin,h,port,validName(name)?name:"",x.optBoolean("fleet")));
   }
  }catch(JSONException ignored){}
 }
 void migrate(String pin,String host,int port){
  if(!entries.containsKey(pin)&&valid(pin,host,port))confirmed(pin,host,port,false);
 }
 void confirmed(String pin,String host,int port,boolean supported){
  if(!valid(pin,host,port))return;
  Host old=entries.get(pin);
  entries.put(pin,new Host(pin,host,port,old==null?"":old.name,supported));
 }
 boolean rename(String pin,String name){
  Host h=entries.get(pin);
  if(h==null||!validName(name))return false;
  for(Host x:entries.values())if(!pin.equals(x.pin)&&x.label().equalsIgnoreCase(name))return false;
  entries.put(pin,new Host(pin,h.host,h.port,name,h.supported));return true;
 }
 String label(String pin){
  Host h=entries.get(pin);if(h==null)return "PC";
  String text=h.label();
  int ordinal=0,count=0;
  for(Host other:entries.values())if(other.label().equalsIgnoreCase(text)){
   count++;if(other==h)ordinal=count;
  }
  return count>1?text+" · "+ordinal:text;
 }
 String save(){
  JSONArray arr=new JSONArray();
  try{for(Host e:entries.values())arr.put(new JSONObject().put("pin",e.pin).put("host",e.host)
    .put("port",e.port).put("name",e.name).put("fleet",e.supported));}
  catch(JSONException e){throw new IllegalStateException(e);}
  return arr.toString();
 }
}
