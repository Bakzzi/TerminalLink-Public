from pathlib import Path
import shutil
import sys

root, out = map(Path, sys.argv[1:])
out.mkdir(parents=True, exist_ok=True)
shutil.copyfile(root / 'android/src/com/terminallink/remote/FileBoxUpload.java', out / 'FileBoxUpload.java')
shutil.copyfile(root / 'android/src/com/terminallink/remote/FileBoxClear.java', out / 'FileBoxClear.java')
shutil.copyfile(root / 'android/src/com/terminallink/remote/PendingDownloads.java', out / 'PendingDownloads.java')
shutil.copyfile(root / 'tests/release-fixtures/filebox-upload/UploadJvm.java', out / 'UploadJvm.java')
remote = (root / 'android/src/com/terminallink/remote/RemoteFiles.java').read_text(encoding='utf8')
support = (root / 'tests/release-fixtures/filebox-upload/RemoteFilesJvm.java').read_text(encoding='utf8')
delete_fields = remote[remote.index(' private static final class Delete'):remote.index(' final FileBoxClear clear')]
delete_methods = remote[remote.index(' void startDelete('):remote.index(' void confirmClear(')]
delete_ids = remote[remote.index(' ArrayList<String> currentIds('):remote.index(' void startClear(')]
cancel_text = remote[remote.index(' static String cancelText('):remote.index(' void refresh()')]
(out / 'RemoteFilesJvm.java').write_text(support.replace('/* DELETE_FIELDS */',delete_fields).replace('/* DELETE_METHODS */',delete_methods+delete_ids+cancel_text),encoding='utf8')
toolbar = remote[remote.index(' void show()'):remote.index(' void showOptions(')]
options = remote[remote.index(' void showOptions('):remote.index(' void addMenuButton(')]
confirmation = remote[remote.index(' void confirmClear('):remote.index(' ArrayList<String> currentIds(')]
assert '"파일 올리기"' in toolbar and 'setNeutralButton("받은 파일"' in toolbar and '"파일함 비우기"' not in toolbar, 'Upload and received files are reachable, with clear out of the main toolbar'
assert '"파일함 비우기"' in options and 'confirmClear()' in options and 'setPositiveButton("비우기"' in confirmation, 'Clear must be reached through overflow and require confirmation'
assert 'uploadAction.setEnabled(canSend()&&supported&&uploadSupported&&!busy())' in remote, 'The upload action requires capability while allowing older filebox servers to list and download'
print('PASS Filebox primary toolbar keeps upload and received files available, and clear requires overflow plus confirmation')
stubs = {
 'android/app/Activity.java': 'package android.app;public class Activity{public static final int RESULT_OK=-1;}',
 'android/app/AlertDialog.java': 'package android.app;public class AlertDialog{public static class Builder{public Builder(Object a){}public Builder setTitle(String s){return this;}public Builder setMessage(String s){return this;}public Builder setPositiveButton(String s,java.util.function.BiConsumer<Object,Integer> f){return this;}public Builder setNegativeButton(String s,Object f){return this;}public void show(){}}}',
 'android/content/Context.java': 'package android.content;public class Context{public static final int MODE_PRIVATE=0;public final ContentResolver resolver=new ContentResolver();public final SharedPreferences prefs=new SharedPreferences();public SharedPreferences getSharedPreferences(String k,int mode){return prefs;}public ContentResolver getContentResolver(){return resolver;}public String getPackageName(){return "fixture";}}',
 'android/content/SharedPreferences.java': 'package android.content;public class SharedPreferences{private final java.util.Map<String,String> m=new java.util.HashMap<>(); public synchronized String getString(String k,String d){return m.getOrDefault(k,d);}public java.util.Map<String,?> getAll(){return new java.util.HashMap<>(m);}public Editor edit(){return new Editor();}public class Editor{String key,value;public Editor putString(String k,String v){key=k;value=v;return this;}public Editor remove(String k){key=k;return this;}public void apply(){commit();}public boolean commit(){synchronized(SharedPreferences.this){if(value==null)m.remove(key);else m.put(key,value);}return true;}}}',
 'android/content/ContentValues.java':'package android.content;public class ContentValues extends java.util.HashMap<String,Object>{}',
 'android/content/ContentResolver.java': '''package android.content;
 import android.net.Uri;import android.os.Bundle;import java.util.*;
 public class ContentResolver {
  public static final String QUERY_ARG_SQL_SELECTION="selection", QUERY_ARG_SQL_SELECTION_ARGS="args";
  public final Map<String,ContentValues> rows=new HashMap<>();
  public boolean fail;public Runnable beforeDelete;int index=100;
  public Uri insert(Uri collection,ContentValues values){Uri uri=Uri.parse(collection+"/"+(++index));values.put("owner_package_name","fixture");rows.put(uri.toString(),values);return uri;}
  public int delete(Uri uri,Bundle args){
   if(fail)throw new IllegalStateException("temporarily unavailable");
   if(beforeDelete!=null)beforeDelete.run();
   ContentValues row=rows.get(uri.toString());String[] values=(String[])args.get(QUERY_ARG_SQL_SELECTION_ARGS);
   if(!Integer.valueOf(1).equals(args.get("match_pending"))||!"is_pending = ? AND owner_package_name = ? AND relative_path = ?".equals(args.get(QUERY_ARG_SQL_SELECTION)))throw new AssertionError("Missing atomic provider conditions");
   if(row!=null&&values[0].equals(String.valueOf(row.get("is_pending")))&&values[1].equals(row.get("owner_package_name"))&&values[2].equals(row.get("relative_path"))){rows.remove(uri.toString());return 1;}
   return 0;
  }
 }''',
 'android/content/ActivityNotFoundException.java': 'package android.content;public class ActivityNotFoundException extends RuntimeException{}',
 'android/content/ClipData.java': 'package android.content;import android.net.Uri;public class ClipData{public final Uri[] uris;public ClipData(Uri...u){uris=u;}public int getItemCount(){return uris.length;}public Item getItemAt(int i){return new Item(uris[i]);}public static class Item{final Uri uri;Item(Uri u){uri=u;}public Uri getUri(){return uri;}}}',
 'android/content/Intent.java': 'package android.content;import android.net.Uri;public class Intent{public static final String ACTION_OPEN_DOCUMENT="open",CATEGORY_OPENABLE="openable",EXTRA_ALLOW_MULTIPLE="multiple";public ClipData clips;public Uri uri;public Intent(String s){}public Intent setType(String s){return this;}public Intent addCategory(String s){return this;}public Intent putExtra(String k,boolean v){return this;}public ClipData getClipData(){return clips;}public Uri getData(){return uri;}}',
 'android/database/Cursor.java': 'package android.database;public interface Cursor extends AutoCloseable{boolean moveToFirst();String getString(int i);void close();}',
 'android/net/Uri.java': 'package android.net;public class Uri{public final String value;public Uri(String v){value=v;}public static Uri parse(String v){return new Uri(v);}public String getScheme(){String s=java.net.URI.create(value).getScheme();return s==null?"content":s;}public String getAuthority(){return java.net.URI.create(value).getAuthority();}public String getPath(){return java.net.URI.create(value).getPath();}public String toString(){return value;}public boolean equals(Object x){return x instanceof Uri&&value.equals(((Uri)x).value);}public int hashCode(){return value.hashCode();}}',
 'android/os/Bundle.java':'package android.os;public class Bundle extends java.util.HashMap<String,Object>{public void putInt(String k,int v){put(k,v);}public void putString(String k,String v){put(k,v);}public void putStringArray(String k,String[] v){put(k,v);}}',
 'android/os/Environment.java':'package android.os;public class Environment{public static final String DIRECTORY_DOWNLOADS="Download";}',
 'android/provider/MediaStore.java':'package android.provider;import android.net.Uri;public class MediaStore{public static final String AUTHORITY="media",QUERY_ARG_MATCH_PENDING="match_pending";public static final int MATCH_ONLY=1;public static class Downloads{public static final String RELATIVE_PATH="relative_path",IS_PENDING="is_pending",OWNER_PACKAGE_NAME="owner_package_name";public static final Uri EXTERNAL_CONTENT_URI=Uri.parse("content://media/external/downloads");}}',
 'android/os/SystemClock.java': 'package android.os;public class SystemClock{public static long elapsedRealtime(){return System.nanoTime()/1000000;}}',
 'android/provider/OpenableColumns.java': 'package android.provider;public class OpenableColumns{public static final String DISPLAY_NAME="name";}',
 'android/util/Base64.java': 'package android.util;public class Base64{public static final int NO_WRAP=2;public static String encodeToString(byte[] b,int o,int n,int f){return java.util.Base64.getEncoder().encodeToString(java.util.Arrays.copyOfRange(b,o,o+n));}}',
}
for name, body in stubs.items():
 p=out/name
 p.parent.mkdir(parents=True, exist_ok=True)
 p.write_text(body, encoding='utf8')
