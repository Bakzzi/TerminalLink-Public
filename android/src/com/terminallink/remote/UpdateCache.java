package com.terminallink.remote;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import java.io.File;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Set;
import org.json.JSONObject;

final class UpdateCache {
 private static final String PART="download-[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\\.part";
 private static final String APK="[A-F0-9]{64}\\.apk";

 static void clean(Context context,File directory,long installedVersion,Set<File> activeParts){
  if(Files.isSymbolicLink(directory.toPath()))return;
  File[] files=directory.listFiles();
  if(files==null)return;
  SharedPreferences prefs=context.getSharedPreferences("connection",Context.MODE_PRIVATE);
  Map<File,Long> old=new LinkedHashMap<>();
  long retainedVersion=-1;
  for(File file:files){
   String name=file.getName();
   if(!Files.isRegularFile(file.toPath(),LinkOption.NOFOLLOW_LINKS))continue;
   if(name.matches(PART)&&!activeParts.contains(file)){file.delete();continue;}
   if(!name.matches(APK))continue;
   PackageInfo archive;
   try{archive=context.getPackageManager().getPackageArchiveInfo(file.getAbsolutePath(),0);}
   catch(RuntimeException ignored){continue;}
   if(archive==null||!context.getPackageName().equals(archive.packageName))continue;
   long version=archive.getLongVersionCode();
   if(version<1||version>=installedVersion)continue;
   old.put(file,version);
   retainedVersion=Math.max(retainedVersion,version);
  }
  for(Map.Entry<File,Long> entry:old.entrySet()){
   File file=entry.getKey();
   if(entry.getValue()<retainedVersion&&!referenced(prefs,file.getName().substring(0,64)))file.delete();
  }
 }
 private static boolean referenced(SharedPreferences prefs,String sha){
  if(sha.equals(prefs.getString("update-attempted",""))||sha.equals(prefs.getString("update-notified","")))return true;
  String ready=prefs.getString("update-ready","");
  if(ready.isEmpty())return false;
  try{return sha.equals(new JSONObject(ready).optString("sha256"));}
  catch(Exception ignored){return true;}
 }
}
