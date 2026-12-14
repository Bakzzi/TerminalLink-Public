package com.terminallink.remote;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.SharedPreferences;
import android.net.Uri;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import java.io.IOException;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;

final class PendingDownloads {
 static final String DIRECTORY=Environment.DIRECTORY_DOWNLOADS+"/TerminalLink/";
 private static final String LEGACY="pending", PREFIX="pending:";
 private static final Set<String> active=new HashSet<>();

 static synchronized Uri create(Context context,ContentValues values)throws IOException{
  values.put(MediaStore.Downloads.RELATIVE_PATH,DIRECTORY);
  values.put(MediaStore.Downloads.IS_PENDING,1);
  Uri uri=context.getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI,values);
  if(uri==null)throw new IOException("다운로드 파일을 만들 수 없습니다.");
  String value=uri.toString();
  if(!prefs(context).edit().putString(PREFIX+value,value).commit()){
   discard(context,uri);
   throw new IOException("임시 다운로드 정보를 저장할 수 없습니다.");
  }
  active.add(value);
  return uri;
 }
 static synchronized void published(Context context,Uri uri){
  String value=uri.toString();
  active.remove(value);
  prefs(context).edit().remove(PREFIX+value).apply();
 }
 static synchronized void discard(Context context,Uri uri){
  String value=uri.toString();
  active.remove(value);
  removePending(context,PREFIX+value,value);
 }
 static synchronized void clean(Context context){
  for(Map.Entry<String,?> entry:prefs(context).getAll().entrySet()){
   String key=entry.getKey();
   if((key.equals(LEGACY)||key.startsWith(PREFIX))&&entry.getValue() instanceof String){
    String value=(String)entry.getValue();
    if(!active.contains(value))removePending(context,key,value);
   }
  }
 }
 private static SharedPreferences prefs(Context context){return context.getSharedPreferences("shared-files",Context.MODE_PRIVATE);}
 private static void removePending(Context context,String key,String value){
  try{
   Uri uri=Uri.parse(value);
   String path=uri.getPath();
   if("content".equals(uri.getScheme())&&MediaStore.AUTHORITY.equals(uri.getAuthority())&&path!=null&&path.matches("/[^/]+/downloads/[0-9]+")){
    Bundle args=new Bundle();
    args.putInt(MediaStore.QUERY_ARG_MATCH_PENDING,MediaStore.MATCH_ONLY);
    args.putString(ContentResolver.QUERY_ARG_SQL_SELECTION,MediaStore.Downloads.IS_PENDING+" = ? AND "+
     MediaStore.Downloads.OWNER_PACKAGE_NAME+" = ? AND "+MediaStore.Downloads.RELATIVE_PATH+" = ?");
    args.putStringArray(ContentResolver.QUERY_ARG_SQL_SELECTION_ARGS,new String[]{"1",context.getPackageName(),DIRECTORY});
    // The provider must test the pending state in the same operation as deletion.
    context.getContentResolver().delete(uri,args);
   }
   prefs(context).edit().remove(key).apply();
  }catch(RuntimeException ignored){
   // Retain the marker so a temporary provider failure can recover later.
  }
 }
}
