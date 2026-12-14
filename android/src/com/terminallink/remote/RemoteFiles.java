package com.terminallink.remote;
import android.app.*;
import android.content.*;
import android.net.Uri;
import android.os.*;
import android.provider.MediaStore;
import android.view.*;
import android.webkit.MimeTypeMap;
import android.widget.*;
import org.json.*;
import java.io.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;

// Shared files use the existing authenticated connection, independently of conversations.
final class RemoteFiles {
 static final long MAX=512L*1024*1024;
 static final int CHUNK=192*1024;
 final MainActivity a;final FileBoxUpload upload;
 final ExecutorService disk=Executors.newSingleThreadExecutor();
 AlertDialog dialog;LinearLayout rows;TextView status;Button uploadAction,cancelAction;
 JSONArray items=new JSONArray();String listRequest="",info="";
 private static final class Delete {
  final SecureClient source;final String file,request=UUID.randomUUID().toString();
  Delete(SecureClient source,String file){this.source=source;this.file=file;}
 }
 private Delete deleting;
 private Runnable deleteDeadline;
 final FileBoxClear clear=new FileBoxClear();
 boolean supported,uploadSupported,closed,preserveListInfo,listed;Transfer transfer;Uri completed;String completedName="",completedMime="";
 long lastResponse;
 final Map<String,Button> fileActions=new HashMap<>();
 final Set<String> receivedIds=new HashSet<>(),checkedIds=new HashSet<>();
 volatile int rowVersion;
 boolean opening;
 final Runnable deadline=new Runnable(){public void run(){if(transfer==null)return;if(SystemClock.elapsedRealtime()-lastResponse>35000){cancel("다운로드가 중단됐습니다. 다시 받기를 눌러주세요.");return;}a.ui.postDelayed(this,1000);}};
 final Runnable clearDeadline=()->finishClear("파일함 비우기 응답을 확인하지 못했습니다. 남은 파일을 확인해 주세요.",true);
 RemoteFiles(MainActivity activity){a=activity;upload=new FileBoxUpload(this);disk.execute(()->{PendingDownloads.clean(a);ReceivedFiles.prune(a);});}
 boolean busy(){return transfer!=null||upload.busy()||clear.active()||deleting!=null;}
 void connected(boolean value){supported=value;if(value)upload.recover();if(dialog!=null)refresh();}
 void show(){
  if(dialog!=null){dialog.show();return;}
  LinearLayout body=new LinearLayout(a);body.setOrientation(LinearLayout.VERTICAL);body.setPadding(a.dp(18),a.dp(6),a.dp(18),a.dp(8));
  LinearLayout controls=a.row();
  uploadAction=a.button("파일 올리기",v->upload.pick());
  TransferViews.primary(uploadAction);controls.addView(uploadAction,new LinearLayout.LayoutParams(0,-2,1));
  Button options=a.button("⋮",this::showOptions);TransferViews.describe(options,"파일함 옵션");addMenuButton(controls,options);
  body.addView(controls,new LinearLayout.LayoutParams(-1,-2));
  body.addView(a.label("파일함의 임시 복사본은 24시간 후 삭제됩니다.",12,a.MUTED));
  status=a.label(info,13,a.FG);body.addView(status,new LinearLayout.LayoutParams(-1,-2));
  cancelAction=a.button("",v->{if(upload.uploading)upload.cancel();else if(transfer!=null)cancel("다운로드를 취소했습니다.");});
  body.addView(cancelAction,new LinearLayout.LayoutParams(-1,-2));
  rows=new LinearLayout(a);rows.setOrientation(LinearLayout.VERTICAL);body.addView(rows,new LinearLayout.LayoutParams(-1,-2));
  ScrollView scroll=new ScrollView(a);scroll.addView(body,new ScrollView.LayoutParams(-1,-2));
  dialog=new AlertDialog.Builder(a).setTitle("임시 파일함").setView(scroll).setNegativeButton("닫기",null).setNeutralButton("받은 파일",null).create();
  dialog.setOnDismissListener(d->{rowVersion++;fileActions.clear();dialog=null;rows=null;status=null;uploadAction=null;cancelAction=null;});
  dialog.show();TransferViews.style(a,dialog,false);
  dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener(v->showReceived());
  render();refresh();
 }
 void showOptions(View anchor){
  PopupMenu menu=new PopupMenu(a,anchor,Gravity.END);
  boolean connected=canSend()&&supported;
  menu.getMenu().add("새로고침").setEnabled(connected).setOnMenuItemClickListener(item->{refresh();return true;});
  menu.getMenu().add("파일함 비우기").setEnabled(connected&&!busy()&&items.length()>0).setOnMenuItemClickListener(item->{confirmClear();return true;});
  menu.show();
 }
 void addMenuButton(LinearLayout row,Button button){
  button.setTextSize(20);button.setPadding(0,0,0,0);button.setMinHeight(a.dp(48));
  LinearLayout.LayoutParams size=new LinearLayout.LayoutParams(a.dp(48),-2);size.setMarginStart(a.dp(6));row.addView(button,size);
 }
 void showReceived(){
  try{a.startActivity(new Intent(DownloadManager.ACTION_VIEW_DOWNLOADS));}catch(Exception e){toast("내 파일 → 다운로드 → TerminalLink에서 확인하세요.");}
 }
 void setInfo(String text){
  info=text;
  if(status!=null){
   if(!android.text.TextUtils.equals(status.getText(),text))status.setText(text);
   status.setVisibility(text.isEmpty()?View.GONE:View.VISIBLE);
  }
  updateActions();
 }
 void updateActions(){
  if(uploadAction!=null)uploadAction.setEnabled(canSend()&&supported&&uploadSupported&&!busy());
  if(cancelAction!=null){
   boolean uploading=upload.uploading,downloading=transfer!=null;
   String text=cancelText(uploading,downloading);
   cancelAction.setVisibility(text.isEmpty()?View.GONE:View.VISIBLE);
   if(!android.text.TextUtils.equals(cancelAction.getText(),text))cancelAction.setText(text);
   cancelAction.setEnabled(!uploading||!upload.cancelled);
  }
 }
 static String cancelText(boolean uploading,boolean downloading){
  return uploading?"올리기 취소":downloading?"받기 취소":"";
 }
 void refresh(){refresh(false);}
 void refresh(boolean preserve){
  if(!canSend()){setInfo("PC에 연결한 뒤 파일함을 열어주세요.");return;}
  if(!supported){setInfo("파일함을 사용하려면 PC 프로그램을 업데이트하세요.");return;}
  upload.recover();
  listRequest=UUID.randomUUID().toString();preserveListInfo=preserve;if(!preserve&&!busy())setInfo("파일 목록을 확인하고 있습니다…");
  send(MainActivity.obj("op","sharedList","request",listRequest));
 }
 boolean canSend(){return a.ready&&a.link!=null&&a.link.canSend();}
 void send(JSONObject j){if(canSend())a.link.send(j);}
 String bytes(long n){return android.text.format.Formatter.formatShortFileSize(a,n);}
 // Only update an existing button. Rebuilding the list per chunk loses the scroll position.
 static String progress(long received,long length){
  return length==0||received>=length?"저장 중…":(received*100/length)+"%";
 }
 void actionLabel(Button button,JSONObject item,boolean local){
  String id=item.optString("id");
  boolean saving=transfer!=null&&id.equals(transfer.id);
  String label=saving?progress(transfer.received,transfer.length):local?"열기":"다운로드";
  button.setText(label);button.setContentDescription(item.optString("name")+" "+label);
  button.setEnabled(!busy()&&(local||canSend()&&supported));
 }
 void refreshCopies(){
  if(rows==null||closed)return;
  final int version=++rowVersion;
  ArrayList<JSONObject> snapshot=new ArrayList<>();
  for(int i=0;i<items.length();i++){
   JSONObject item=items.optJSONObject(i);
   if(item!=null)snapshot.add(item);
  }
  disk.execute(()->{
   Set<String> found=new HashSet<>();
   for(JSONObject item:snapshot){
    if(version!=rowVersion)return;
    if(ReceivedFiles.find(a,item)!=null)found.add(item.optString("id"));
   }
   a.ui.post(()->{
    if(closed||rows==null||version!=rowVersion)return;
    receivedIds.clear();receivedIds.addAll(found);checkedIds.clear();
    for(JSONObject item:snapshot){
     String id=item.optString("id");checkedIds.add(id);Button button=fileActions.get(id);
     if(button!=null)actionLabel(button,item,found.contains(id));
    }
   });
  });
 }
 void fileAction(JSONObject item){
  if(closed||busy()||opening||dialog==null)return;
  String id=item.optString("id");
  boolean expected=receivedIds.contains(id);
  AlertDialog owner=dialog;
  opening=true;
  disk.execute(()->{
   Uri local=ReceivedFiles.find(a,item);
   a.ui.post(()->{
    opening=false;
    if(closed||dialog!=owner||busy())return;
    Button button=fileActions.get(id);
    if(button==null)return;
    if(local!=null){
     receivedIds.add(id);actionLabel(button,item,true);
     open(local,Transfer.mimeFor(item.optString("name")),false);
    }else{
     receivedIds.remove(id);actionLabel(button,item,false);
     if(expected)setInfo("저장된 파일을 찾을 수 없습니다. 다시 다운로드할 수 있습니다.");
     else confirmDownload(item);
    }
   });
  });
 }
 void render(){
  setInfo(info);
  if(rows==null)return;rowVersion++;fileActions.clear();rows.removeAllViews();
  if(items.length()==0){if(listed)rows.addView(a.label("올려둔 파일이 없습니다.",14,a.MUTED));return;}
  boolean available=canSend()&&supported&&!busy();
  for(int i=0;i<items.length();i++){
   JSONObject item=items.optJSONObject(i);if(item==null)continue;
   LinearLayout card=new LinearLayout(a);card.setOrientation(LinearLayout.VERTICAL);card.setPadding(a.dp(12),a.dp(8),a.dp(12),a.dp(8));card.setBackground(TransferViews.surface(a,12));
   String filename=item.optString("name");
   TextView name=a.label(filename,15,a.FG);name.setMaxLines(2);name.setEllipsize(android.text.TextUtils.TruncateAt.END);name.setTooltipText(filename);card.addView(name);
   String until=new java.text.SimpleDateFormat("MM-dd HH:mm",Locale.getDefault()).format(new Date(item.optLong("expires")));
   card.addView(a.label(bytes(item.optLong("size"))+" · "+until+"까지",12,a.MUTED));
   LinearLayout actions=a.row();
   String id=item.optString("id");
   Button get=a.button("다운로드",v->fileAction(item));TransferViews.primary(get);
   get.setTag("shared-get-"+id);fileActions.put(id,get);
   if(!checkedIds.contains(id)&&!receivedIds.contains(id)&&transfer==null){
    get.setText("확인 중…");get.setEnabled(false);
   }else actionLabel(get,item,receivedIds.contains(id));
   actions.addView(get,new LinearLayout.LayoutParams(0,-2,1));
   Button more=a.button("⋮",v->showFileOptions(v,item));more.setEnabled(available);TransferViews.describe(more,filename+" 옵션");addMenuButton(actions,more);
   card.addView(actions,new LinearLayout.LayoutParams(-1,-2));
   LinearLayout.LayoutParams itemSize=new LinearLayout.LayoutParams(-1,-2);itemSize.topMargin=a.dp(6);rows.addView(card,itemSize);
  }
  refreshCopies();
 }
 void confirmDownload(JSONObject item){
  if(!canSend()||!supported||busy())return;
  TransferViews.show(a,new AlertDialog.Builder(a).setTitle("파일 받기")
   .setMessage(item.optString("name")+"\n"+bytes(item.optLong("size"))+"\n\n다운로드/TerminalLink에 저장합니다.")
   .setNegativeButton("취소",null).setPositiveButton("다운로드",(d,w)->start(item)),false);
 }
 void showFileOptions(View anchor,JSONObject item){
  PopupMenu menu=new PopupMenu(a,anchor,Gravity.END);
  if(receivedIds.contains(item.optString("id")))menu.getMenu().add("다시 다운로드")
   .setEnabled(canSend()&&supported&&!busy()).setOnMenuItemClickListener(action->{confirmDownload(item);return true;});
  menu.getMenu().add("파일함에서 삭제").setEnabled(canSend()&&supported&&!busy()).setOnMenuItemClickListener(action->{confirmDelete(item);return true;});
  menu.show();
 }
 void confirmDelete(JSONObject item){
  if(!canSend()||!supported||busy())return;
  SecureClient source=a.link.client;
  TransferViews.show(a,new AlertDialog.Builder(a).setTitle("파일함에서 삭제").setMessage(item.optString("name")+"\n\nPC 원본과 휴대폰에 받은 파일은 유지됩니다.")
   .setNegativeButton("취소",null).setPositiveButton("삭제",(d,w)->startDelete(source,item.optString("id"))),true);
 }
 void startDelete(SecureClient source,String file){
  ArrayList<String> ids=currentIds();
  if(closed||!canSend()||!supported||busy()||source!=a.link.client||ids==null||!ids.contains(file)){
   setInfo("연결 또는 파일 목록이 바뀌었습니다. 목록을 확인한 뒤 다시 선택해 주세요.");return;
  }
  Delete operation=new Delete(source,file);deleting=operation;
  deleteDeadline=()->{if(deleting==operation)finishDelete("삭제 결과를 확인하지 못했습니다. 남은 파일을 확인해 주세요.",true);};
  a.ui.postDelayed(deleteDeadline,35000);
  send(MainActivity.obj("op","sharedDelete","request",operation.request,"file",operation.file,"confirmed",true));
  render();
 }
 boolean deleteResult(JSONObject reply){
  Delete operation=deleting;
  if(operation==null||!operation.request.equals(reply.optString("request")))return false;
  String type=reply.optString("type");
  if(!type.equals("sharedDeleted")&&!type.equals("sharedError"))return false;
  if(!canSend()||a.link.client!=operation.source){finishDelete("연결이 바뀌었습니다. 남은 파일을 확인해 주세요.",false);return true;}
  String message=type.equals("sharedError")?reply.optString("message","파일을 삭제하지 못했습니다.")
   :operation.file.equals(reply.optString("id"))?"파일함에서 삭제했습니다.":"삭제 결과를 확인하지 못했습니다. 남은 파일을 확인해 주세요.";
  finishDelete(message,true);return true;
 }
 void finishDelete(String message,boolean update){
  if(deleting==null)return;
  deleting=null;
  if(deleteDeadline!=null)a.ui.removeCallbacks(deleteDeadline);
  deleteDeadline=null;
  setInfo(message);render();
  if(update&&canSend()&&supported)refresh(true);
  if(a.link!=null)a.link.schedulePark();
 }
 void confirmClear(){
  if(busy()||!canSend()||!supported||items.length()==0)return;
  ArrayList<String> selected=currentIds();if(selected==null){setInfo("파일 목록을 확인하지 못했습니다. 다시 시도해 주세요.");return;}
  TransferViews.show(a,new AlertDialog.Builder(a).setTitle("파일함 비우기").setMessage("현재 표시된 파일 "+selected.size()+"개를 파일함에서 삭제합니다.\n\nPC 원본과 휴대폰에 받은 파일은 유지됩니다.")
   .setNegativeButton("취소",null).setPositiveButton("비우기",(d,w)->startClear(selected)),true);
 }
 ArrayList<String> currentIds(){
  ArrayList<String> ids=new ArrayList<>();HashSet<String> unique=new HashSet<>();
  for(int i=0;i<items.length();i++){JSONObject item=items.optJSONObject(i);String id=item==null?"":item.optString("id");if(!id.matches("[a-f0-9]{32}")||!unique.add(id))return null;ids.add(id);}return ids;
 }
 void startClear(ArrayList<String> selected){
  if(busy()||!canSend()||!supported||!clear.start(selected,currentIds())){setInfo("파일 목록이 바뀌었거나 연결되지 않았습니다. 다시 확인해 주세요.");refresh(true);return;}
  render();sendNextClear();
 }
 void sendNextClear(){
  if(!clear.active()){finishClear("파일함을 비웠습니다.",true);return;}
  if(!canSend()||!supported){finishClear("연결이 끊겼습니다. 남은 파일을 확인해 주세요.",false);return;}
  clear.requested(UUID.randomUUID().toString());setInfo("파일함 비우는 중 · "+clear.done+" / "+clear.total);
  a.ui.removeCallbacks(clearDeadline);a.ui.postDelayed(clearDeadline,35000);
  send(MainActivity.obj("op","sharedDelete","request",clear.request(),"file",clear.id(),"confirmed",true));
 }
 void finishClear(String message,boolean update){
  clear.stop();a.ui.removeCallbacks(clearDeadline);setInfo(message);render();
  if(update&&canSend()&&supported)refresh(true);if(a.link!=null)a.link.schedulePark();
 }
 void start(JSONObject item){
  if(busy()){toast("진행 중인 파일 전송을 마친 뒤 다시 눌러주세요.");return;}
  if(!canSend()||!supported){toast("PC 연결을 확인해 주세요.");return;}
  try {
   transfer=new Transfer(a,UUID.randomUUID().toString(),item);lastResponse=SystemClock.elapsedRealtime();
   setInfo(item.getString("name")+" · 받기 준비 중");render();a.ui.removeCallbacks(deadline);a.ui.postDelayed(deadline,1000);
   send(MainActivity.obj("op","sharedOpen","request",transfer.request,"file",item.getString("id")));
  }catch(Exception e){transfer=null;setInfo("파일 정보를 확인할 수 없습니다.");render();}
 }
 void message(JSONObject j){
  String type=j.optString("type"),request=j.optString("request");
  if((type.equals("sharedList")||type.equals("sharedError"))&&upload.verifyList(j))return;
  if(type.equals("sharedUploadResult")){upload.message(j);return;}
  if(type.equals("sharedDeleted")&&!clear.request().isEmpty()&&request.equals(clear.request())){
   if(!clear.accept(request,j.optString("id"))){finishClear("삭제 결과를 확인하지 못했습니다. 남은 파일을 확인해 주세요.",true);return;}
   a.ui.removeCallbacks(clearDeadline);sendNextClear();return;
  }
  if(type.equals("sharedError")&&!clear.request().isEmpty()&&request.equals(clear.request())){finishClear(j.optString("message","파일함을 비우지 못했습니다. 남은 파일을 확인해 주세요."),true);return;}
  if(type.equals("sharedList")&&request.equals(listRequest)){listRequest="";JSONArray files=j.optJSONArray("files");items=files==null?new JSONArray():files;listed=true;if(!busy()&&!preserveListInfo)setInfo("");preserveListInfo=false;render();return;}
  if(deleteResult(j))return;
  if(type.equals("sharedError")&&request.equals(listRequest)){listRequest="";setInfo(j.optString("message","파일함을 확인할 수 없습니다."));return;}
  final Transfer current=transfer;if(current==null||!request.equals(current.request))return;
  lastResponse=SystemClock.elapsedRealtime();
  if(type.equals("sharedError")){cancel(j.optString("message","파일을 받을 수 없습니다."));return;}
  if(!type.equals("sharedStart")&&!type.equals("sharedChunk")&&!type.equals("sharedEnd"))return;
  disk.execute(()->{
   try{
    Uri done=null;
    if(type.equals("sharedStart"))current.begin(j.getJSONObject("file"));
    else if(type.equals("sharedChunk"))current.append(j.getLong("offset"),j.getString("data"));
    else done=current.finish(j.getString("sha256"));
    final Uri received=done;
    a.ui.post(()->{
     if(closed||transfer!=current)return;
     lastResponse=SystemClock.elapsedRealtime();
     if(received==null){Button button=fileActions.get(current.id);
      if(button!=null)actionLabel(button,current.item,false);
      setInfo(current.name+" · "+bytes(current.received)+" / "+bytes(current.length));send(MainActivity.obj("op","sharedRead","request",current.request,"offset",current.received));}
     else {transfer=null;receivedIds.add(current.id);a.ui.removeCallbacks(deadline);completed=received;completedName=current.name;completedMime=current.mime;setInfo(current.name+" · 저장 완료");render();if(a.link!=null)a.link.schedulePark();if(a.resumed)showCompleted();else toast(current.name+" 저장 완료");}
    });
   }catch(Exception e){current.abort();a.ui.post(()->{if(transfer==current)cancel(e.getMessage()==null?"파일 저장에 실패했습니다.":e.getMessage());});}
  });
 }
 void showCompleted(){
  if(completed==null)return;final Uri uri=completed;final String name=completedName,mime=completedMime;completed=null;
  TransferViews.show(a,new AlertDialog.Builder(a).setTitle("다운로드 완료").setMessage(name+"\n다운로드/TerminalLink에 저장했습니다.").setNegativeButton("닫기",null).setPositiveButton("열기",(d,w)->open(uri,mime,false)).setNeutralButton("공유",(d,w)->open(uri,mime,true)),false);
 }
 void open(Uri uri,String mime,boolean share){
  Intent intent=share?new Intent(Intent.ACTION_SEND).setType(mime).putExtra(Intent.EXTRA_STREAM,uri):new Intent(Intent.ACTION_VIEW).setDataAndType(uri,mime);
  intent.setClipData(ClipData.newRawUri("파일",uri));intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
  try{a.startActivity(share?Intent.createChooser(intent,"파일 공유"):intent);}catch(ActivityNotFoundException e){toast("파일은 저장됐습니다. 이 형식을 열 수 있는 앱이 필요합니다.");}
  catch(RuntimeException e){toast("파일을 열 수 없습니다. 받은 파일을 확인하세요.");refreshCopies();}
 }
 void cancel(String reason){
  Transfer current=transfer;transfer=null;a.ui.removeCallbacks(deadline);
  if(current!=null){current.cancelled=true;send(MainActivity.obj("op","sharedCancel","request",current.request));disk.execute(current::abort);}
  setInfo(reason);render();if(a.link!=null)a.link.schedulePark();
 }
 void disconnected(){
  boolean interrupted=busy();
  supported=false;uploadSupported=false;upload.disconnected();listRequest="";
  finishDelete("연결이 끊겼습니다. 남은 파일을 확인해 주세요.",false);
  if(clear.active())finishClear("연결이 끊겼습니다. 남은 파일을 확인해 주세요.",false);
  if(transfer!=null)cancel("연결이 끊겨 다운로드를 취소했습니다. 다시 연결한 뒤 받아주세요.");
  if(dialog!=null){if(!interrupted)setInfo("PC에 연결한 뒤 파일함을 사용해 주세요.");render();}
 }
 void resume(){refreshCopies();if(completed!=null)showCompleted();}
 void close(){if(closed)return;finishDelete("삭제 결과를 확인하지 못했습니다. 남은 파일을 확인해 주세요.",false);if(clear.active())finishClear("파일함 비우기가 중단됐습니다. 남은 파일을 확인해 주세요.",false);upload.close();cancel("");closed=true;if(dialog!=null)dialog.dismiss();disk.shutdown();}
 void toast(String text){Toast.makeText(a,text,Toast.LENGTH_LONG).show();}

 static final class Transfer {
  final Context context;final JSONObject item;final String request,id,name,digest,mime;final long length;volatile boolean cancelled;
  long received;Uri uri;OutputStream out;MessageDigest hash;boolean finished;
  Transfer(Context context,String request,JSONObject item)throws Exception{
   this.context=context.getApplicationContext();this.item=item;this.request=request;id=item.getString("id");name=item.getString("name");length=item.getLong("size");digest=item.getString("sha256");
   if(!id.matches("[a-f0-9]{32}")||name.isEmpty()||name.length()>200||name.equals(".")||name.equals("..")||name.matches(".*[\\\\/\\p{Cntrl}].*")||length<0||length>MAX||!digest.matches("[A-F0-9]{64}"))throw new IOException("잘못된 파일 정보입니다.");
   for(int i=0;i<name.length();i++)if(Character.isISOControl(name.charAt(i)))throw new IOException("잘못된 파일 이름입니다.");
   mime=mimeFor(name);
  }
  static String mimeFor(String name){
   int dot=name.lastIndexOf('.');String type=dot<0?null:MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substring(dot+1).toLowerCase(Locale.ROOT));return type==null?"application/octet-stream":type;
  }
  void check()throws IOException{if(cancelled)throw new IOException("다운로드가 취소되었습니다.");}
  synchronized void begin(JSONObject incoming)throws Exception{
   check();if(out!=null||uri!=null||!id.equals(incoming.getString("id"))||!name.equals(incoming.getString("name"))||length!=incoming.getLong("size")||!digest.equals(incoming.getString("sha256")))throw new IOException("파일 정보가 변경되었습니다. 다시 확인하세요.");
   if(new StatFs(Environment.getExternalStorageDirectory().getPath()).getAvailableBytes()<length+16*1024*1024)throw new IOException("휴대폰 저장 공간이 부족합니다.");
   ContentValues values=new ContentValues();values.put(MediaStore.Downloads.DISPLAY_NAME,name);values.put(MediaStore.Downloads.MIME_TYPE,mime);
   uri=PendingDownloads.create(context,values);
   out=context.getContentResolver().openOutputStream(uri,"w");if(out==null)throw new IOException("파일을 저장할 수 없습니다.");hash=MessageDigest.getInstance("SHA-256");
  }
  synchronized void append(long offset,String data)throws Exception{
   check();if(out==null||offset!=received||data.length()>4*((CHUNK+2)/3))throw new IOException("파일 전송 순서가 맞지 않습니다.");
   byte[] bytes=java.util.Base64.getDecoder().decode(data);
   if(bytes.length==0||bytes.length>CHUNK||bytes.length>length-received)throw new IOException("파일 조각의 크기가 맞지 않습니다.");
   out.write(bytes);hash.update(bytes);received+=bytes.length;
  }
  synchronized Uri finish(String serverHash)throws Exception{
   check();if(out==null||received!=length||!digest.equals(serverHash)||!digest.equals(SecureClient.hex(hash.digest())))throw new IOException("다운로드 파일 검증에 실패했습니다. 다시 받아주세요.");
   out.flush();out.close();out=null;ContentValues values=new ContentValues();values.put(MediaStore.Downloads.IS_PENDING,0);
   if(context.getContentResolver().update(uri,values,null,null)!=1)throw new IOException("파일 저장을 완료하지 못했습니다.");
   finished=true;PendingDownloads.published(context,uri);ReceivedFiles.remember(context,item,uri);return uri;
  }
  synchronized void abort(){try{if(out!=null)out.close();}catch(Exception ignored){}out=null;if(uri!=null&&!finished)PendingDownloads.discard(context,uri);}
 }
}
