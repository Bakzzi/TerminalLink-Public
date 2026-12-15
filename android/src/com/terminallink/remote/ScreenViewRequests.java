package com.terminallink.remote;

import java.util.UUID;

// One outstanding request, including JPEG decoding. An old dialog's reply
// cannot continue a new dialog's loop even if both chose the same PC.
final class ScreenViewRequests {
 static final int MAX_EDGE=1600,MAX_BYTES=512*1024,MAX_SOURCES=96;
 private String source="",pending="";
 private boolean closed;
 void select(String id){source=id;pending="";}
 String source(){return source;}
 String begin(){
  if(closed||!pending.isEmpty())return "";
  pending=UUID.randomUUID().toString();
  return pending;
 }
 boolean waiting(String id){return !closed&&!pending.isEmpty()&&pending.equals(id);}
 boolean frame(String id,String target){return waiting(id)&&!source.isEmpty()&&source.equals(target);}
 boolean finish(String id){
  if(!waiting(id))return false;
  pending="";
  return true;
 }
 void close(){closed=true;select("");}
 static boolean bounded(int width,int height,int length){
  return width>0&&width<=MAX_EDGE&&height>0&&height<=MAX_EDGE&&length>0&&length<=MAX_BYTES;
 }
}
