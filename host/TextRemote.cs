using System.Text.Json;
namespace TerminalLink;
internal static class TextRemote {
 internal static (string text,bool complete) TerminalBody(ConsoleFrame frame,bool full){
  if(full||frame.text.Length<=16000)return(frame.text,frame.complete);
  int start=frame.text.Length-16000;
  if(char.IsLowSurrogate(frame.text[start])&&char.IsHighSurrogate(frame.text[start-1]))start++;
  return(frame.text[start..],false);
 }
#if TESTING
 internal static Func<JsonElement,CancellationToken,Task<JsonElement>>? RequestHandlerFixture;
 internal static Func<JsonElement,CancellationToken,Task>? UpdateDownloadFixture;
#endif

 sealed class ReplyWatch(EventHub.Terminal terminal) {
  internal ConsoleTarget Target=>terminal.Target;
  readonly CodexFeed feed=new();Conversation? previous;string lastText="",lastTitle="";bool first=true;
  internal object? Read(){
   if(terminal.ObservedFrame is not ConsoleFrame frame)return null;
   var conversation=feed.Read(frame.peers);
   string text=frame.text;
   bool mayRequest=frame.title.Contains("Action Required",StringComparison.OrdinalIgnoreCase)||text.Contains("Queued follow-up inputs")||text.Contains("enter to submit ")||text.Contains("Press enter to confirm");
   string requestText=mayRequest?text[Math.Max(0,text.Length-16000)..]:"";
   if(!first&&ReferenceEquals(conversation,previous)&&requestText==lastText&&frame.title==lastTitle)return null;
   first=false;previous=conversation;lastText=requestText;lastTitle=frame.title;
   return new{type="replyState",id=Target.Id,title=frame.title,conversation=DisplayText.ForDisplay(conversation),requestText};
  }
 }

 internal static async Task Run(Stream stream,SemaphoreSlim gate,Identity identity,string fingerprint,Func<List<TerminalWindow>> allowed,CancellationTokenSource life,bool updatesEnabled=false,EventHub? hub=null,bool eventMode=false,PushDelivery? push=null,SharedFiles? sharedFiles=null,bool chunks=false,Requests.NativeRequestService? requests=null,DeliveryReservations? reservations=null,bool pages=false){
  CodexControls.Warm();
  var filebox=sharedFiles??new SharedFiles();using var shared=new SharedDownload(filebox);using var sharedUpload=new SharedUpload(filebox,fingerprint);
  var deliveries=reservations??new(Path.Combine(identity.DirectoryPath,"delivery-reservations-v1"));
  var messageReceipts=new MessageReceipts(Path.Combine(identity.DirectoryPath,"message-receipts-v1"));
  using var images=new ImageUploads();using var files=new FileUploads();
  var updates=new AppUpdates();var sync=new object();ConsoleBridge? bridge=null;List<ConsoleTarget> targets=new();
  var servedReads=new Dictionary<string,Conversation>(StringComparer.Ordinal);
  using var transcriptWire=new SemaphoreSlim(1,1);
  async Task SendTranscript(object value){
   await transcriptWire.WaitAsync(life.Token);
   try{await ConversationWire.Send(stream,gate,value,chunks,life.Token);}
   finally{transcriptWire.Release();}
  }
  var requestLane=new RequestDispatchLane();
  Task? updateDownload=null;
  bool Downloading()=>updateDownload is {IsCompleted:false};
  async Task DownloadUpdate(JsonElement command){
   try{
#if TESTING
    if(UpdateDownloadFixture is {} fixture){await fixture(command,life.Token);return;}
#endif
    await updates.Download(stream,gate,command,()=>identity.IsTrusted(fingerprint),life.Token);
   }catch(OperationCanceledException)when(life.IsCancellationRequested){}catch{life.Cancel();}
  }
  Task<JsonElement> HandleRequest(JsonElement command){
#if TESTING
   if(RequestHandlerFixture is {} fixture)return fixture(command,life.Token);
#endif
   return requests!.HandleFromPhone(command,life.Token,fingerprint);
  }
  using var catalogGate=new SemaphoreSlim(1,1);string catalogKey="";long catalogTime=0;
  int opening=0;
  async Task<string?> List(string? selectId=null,bool onlyChanged=false,bool openingFirst=false){
   await catalogGate.WaitAsync(life.Token);
   try{
    var sharedWindows=allowed();
    bool FirstAvailable()=>identity.Config.AutoShareTerminals&&TerminalCreation.CanStart(true,TerminalWindows.Read());
    bool firstWindow=sharedWindows.Count==0&&FirstAvailable();
    var fresh=sharedWindows.Count==0?new List<ConsoleTarget>():ConsoleNative.Targets(sharedWindows);
    string Key()=>(firstWindow?"first:":"tabs:")+string.Join(";",fresh.Select(t=>t.Id).OrderBy(x=>x));
    catalogTime=Environment.TickCount64;
    if(onlyChanged&&Key()==catalogKey)return null;
    fresh=await ConsoleTitles.Read(fresh,life.Token);
    if(!identity.IsTrusted(fingerprint))throw new IOException("접속 권한이 해제되었습니다.");
    if(onlyChanged&&Volatile.Read(ref opening)!=0)return null;
    var permitted=allowed();
    fresh.RemoveAll(t=>!permitted.Any(w=>w.Pid==t.OriginalWindow.Pid&&w.Started==t.OriginalWindow.Started&&w.Handle==t.OriginalWindow.Handle));
    firstWindow=firstWindow&&permitted.Count==0&&FirstAvailable();
    lock(sync){targets=fresh;foreach(string id in servedReads.Keys.Where(id=>!fresh.Any(t=>t.Id==id)).ToArray())servedReads.Remove(id);}
    catalogKey=Key();
    if(selectId!=null&&!fresh.Any(t=>t.Id==selectId&&t.Valid))selectId=null;
    bool chooseTab=openingFirst&&selectId==null&&fresh.Count>0;
    await Protocol.Json(stream,gate,new{type="windows",codexControls=true,selectionTokens=true,selectId,firstWindow,chooseTab,windows=fresh.Select(t=>new{id=t.Id,title=t.Name})},life.Token);
    return selectId;
   }finally{catalogGate.Release();}
  }
  var watches=new Dictionary<string,ReplyWatch>();
  bool visible=!eventMode,fullCapture=true;long viewGeneration=0,eventCursor=0,retryGeneration=0;long lastRetry=-2000,nextReaderAttempt=0;bool eventSubscribed=false;
  EventHub.Terminal? selectedTerminal=null;
  ConversationPages? selectedPages=null;
  string selectionToken="";
  var senderReady=new SelectionPulse();
  async Task AwaitFrame(ConsoleBridge reader){
   await reader.FirstFrame.ConfigureAwait(false);
   if(reader.Closed||life.IsCancellationRequested)return;
   hub?.WakeSelected();senderReady.Wake();
  }
  void Release(){
   if(selectedTerminal!=null)selectedTerminal.ViewChanged-=senderReady.Wake;
   if(bridge is {} reader){selectedTerminal?.Unfollow(reader);bridge=null;reader.Dispose();}
   selectedTerminal=null;selectedPages=null;
  }
  ConsoleBridge Open(ConsoleTarget target)=>new(target,fullCapture?ConsoleCapture.Full:ConsoleCapture.Evidence);
  var created=new HashSet<string>(StringComparer.Ordinal);var closed=new Dictionary<string,string>();string closingId="";long lastCreate=-10000;
  await List();
  var sender=Task.Run(async()=>{
   ConsoleBridge? previous=null;ConsoleFrame? lastFrame=null;Conversation? lastConversation=null;ConversationReader feed=new();long heartbeat=0,lastFeed=0,lastWatch=0,lastUpdateCheck=-10000;string? lastError=null,lastRelease="initial";long lastView=-1,lastRetryGeneration=0;bool lastMode=true;
   AnswerRead? lastRead=null,lastAnswer=null;string lastReadThread="";
   EventHub.Terminal.SelectedView? lastViewRecord=null;
   try{while(!life.IsCancellationRequested){
    if(!identity.IsTrusted(fingerprint))throw new IOException("접속 권한이 해제되었습니다.");
    shared.ExpireIdle();
    if(Volatile.Read(ref visible)&&Volatile.Read(ref opening)==0&&Environment.TickCount64-Volatile.Read(ref catalogTime)>=2000)await List(onlyChanged:true);
    if(updatesEnabled&&Environment.TickCount64-lastUpdateCheck>=5000){
     lastUpdateCheck=Environment.TickCount64;string? release=updates.Current()?.sha256;
     if(release!=lastRelease){lastRelease=release;await updates.Info(stream,gate,life.Token);}
    }
    ConsoleBridge? selected;EventHub.Terminal? currentTerminal;ConversationPages? currentPages;bool showTerminal;string token;long generation;
    lock(sync){
     currentTerminal=selectedTerminal;
     currentPages=selectedPages;token=selectionToken;generation=Volatile.Read(ref viewGeneration);
     if(eventMode&&currentTerminal!=null&&bridge is {Closed:true} failed&&failed.Target.Id!=closingId&&failed.Target.Valid&&Environment.TickCount64>=nextReaderAttempt){
      nextReaderAttempt=Environment.TickCount64+2000;
      try{bridge=Open(failed.Target);currentTerminal.Follow(bridge);_=AwaitFrame(bridge);failed.Dispose();}
      catch(Exception e)when(e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException){}
     }
     selected=bridge?.Target.Id==closingId?null:bridge;
     showTerminal=fullCapture;
    }
    if(lastView!=generation){lastView=generation;lastViewRecord=null;lastFrame=null;lastConversation=null;lastRead=null;lastReadThread="";lastFeed=0;}
     if(!ReferenceEquals(selected,previous)){previous=selected;lastViewRecord=null;lastFrame=null;lastConversation=null;lastRead=null;lastReadThread="";feed=new();lastFeed=0;lastError=null;}
    if(lastRetryGeneration!=Volatile.Read(ref retryGeneration)){lastRetryGeneration=Volatile.Read(ref retryGeneration);feed.Retry();lastFeed=0;}
    if(selected!=null){
     if((selected.Closed&&!eventMode)||!selected.Target.Valid||!allowed().Any(w=>w.Handle==selected.Target.Window.Handle&&w.Pid==selected.Target.Window.Pid)){
      await Protocol.Json(stream,gate,new{type="closed",id=selected.Target.Id,message=selected.Error??"터미널이 닫혔거나 공유가 해제되었습니다."},life.Token);
      lock(sync){if(ReferenceEquals(bridge,selected))Release();}
     }else if(!selected.Closed&&Volatile.Read(ref visible)&&selected.Latest is ConsoleFrame frame){
      Conversation? conversation=lastConversation;
      var ready=eventMode?currentTerminal?.CurrentView:null;
      bool arrived=ready!=null&&!ReferenceEquals(ready,lastViewRecord);
      if(arrived||Environment.TickCount64-lastFeed>=1000){
       lastFeed=Environment.TickCount64;
       conversation=eventMode?ready?.Original:feed.ForDisplay(frame,feed.Read(frame));
       if(eventMode&&ConversationReader.IsOriginal(conversation)){
        string id=selected.Target.Id;string thread=conversation!.id;
        if(!ReferenceEquals(conversation,lastConversation))lock(sync)servedReads[id]=conversation;
        if(!ReferenceEquals(conversation,lastConversation))lastAnswer=AnswerReadStore.Latest(conversation);
        var mark=lastAnswer;
        var read=hub!.Reads.Contains(thread,mark)?mark:null;
        if(read!=null&&(lastRead!=read||lastReadThread!=thread))await Protocol.Json(stream,gate,new EventHub.ReadEvent(id,thread,read),life.Token);
        lastRead=read;lastReadThread=thread;
       }
      }
      if(ready!=null)lastViewRecord=ready;
      if(arrived||lastFrame==null||lastMode!=showTerminal||lastFrame.text!=frame.text||lastFrame.title!=frame.title||lastFrame.columns!=frame.columns||lastFrame.rows!=frame.rows||lastFrame.complete!=frame.complete||!ReferenceEquals(conversation,lastConversation)){
       // JSON only: Android lays out the body using its own width and font size.
       var body=TerminalBody(frame,showTerminal);
       var update=new Dictionary<string,object?>{{"type","terminalText"},{"id",selected.Target.Id},{"title",frame.title},{"text",body.text},{"columns",frame.columns},{"rows",frame.rows},{"complete",body.complete}};
       if(token.Length>0)update["selectionToken"]=token;
       if((!eventMode||ready!=null)&&(arrived||lastFrame==null||!ReferenceEquals(conversation,lastConversation))){
        var display=CodexControls.ForDisplay(conversation);
        update["conversation"]=currentPages!=null?currentPages.Update(display,lastFrame==null,lastAnswer):ConversationWire.ForClient(lastConversation,display,eventMode,chunks);
       }
       lock(sync)if(!ReferenceEquals(selected,bridge)||token!=selectionToken||generation!=viewGeneration)continue;
       await SendTranscript(update);
       lastFrame=frame;lastConversation=conversation;lastMode=showTerminal;
      }
     }
     if(selected.Error is string error&&error!=lastError){lastError=error;await Protocol.Json(stream,gate,new{type="status",message=error},life.Token);}
    }
    if(!eventMode&&Environment.TickCount64-lastWatch>=1000){
     lastWatch=Environment.TickCount64;var notifications=new List<object>();
     lock(sync)foreach(var pair in watches.ToArray()){
      var watch=pair.Value;var target=watch.Target;
      if(!target.Valid||!allowed().Any(w=>w.Handle==target.Window.Handle&&w.Pid==target.Window.Pid)){
       watches.Remove(pair.Key);notifications.Add(new{type="replyWatchClosed",id=pair.Key});
      }else if(watch.Read() is object value)notifications.Add(value);
     }
     foreach(var value in notifications)await Protocol.Json(stream,gate,value,life.Token);
    }
    if(eventMode&&eventSubscribed){object? batch;lock(sync)batch=hub!.Since(ref eventCursor);if(batch!=null)await Protocol.Json(stream,gate,batch,life.Token);}
    if(!eventMode&&Environment.TickCount64-heartbeat>4000){heartbeat=Environment.TickCount64;await Protocol.Json(stream,gate,new{type="ping"},life.Token);}
    await senderReady.Wait(250,life.Token);
   }}catch(OperationCanceledException){}catch{life.Cancel();}
  },life.Token);
  try{while(!life.IsCancellationRequested){
   using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token);timeout.CancelAfter(TimeSpan.FromSeconds(eventMode?150:30));var message=await Protocol.ReadJson(stream,timeout.Token);
   if(!identity.IsTrusted(fingerprint))throw new IOException("접속 권한이 해제되었습니다.");
   // This metadata is reserved for connector-to-worker IPC, never a client hint.
   if(message.TryGetProperty("resumeRequest",out _))throw new IOException("Reserved request metadata");
   string op=message.Str("op");if(op=="ping"){if(eventMode)await Protocol.Json(stream,gate,new{type="ping"},life.Token);continue;}
   if(op is "codexPanel" or "codexCommand"){
    string id=message.Str("id"),request=message.Str("request");
    ConsoleBridge? current;Conversation? record;EventHub.Terminal? terminal;
    lock(sync){
     current=bridge?.Target.Id==id&&id!=closingId?bridge:null;
     terminal=selectedTerminal;
     record=terminal?.DisplayConversation??terminal?.Conversation;
    }
    try{
     if(!Guid.TryParseExact(request,"D",out var guid)||current==null||!current.Target.Valid||
        !allowed().Any(w=>w.Handle==current.Target.Window.Handle&&w.Pid==current.Target.Window.Pid&&w.Started==current.Target.Window.Started))
      throw new IOException("선택한 터미널을 다시 확인하세요.");
     var panel=CodexControls.For(record,current.Latest,terminal?.Settings);
     if(op=="codexPanel"){
      await Protocol.Json(stream,gate,new{type=op,id,request,ok=true,thread=record?.id??"",panel.model,panel.effort,panel.weekly,panel.primary,panel.models},life.Token);
     }else{
      string text=message.Str("text"),thread=message.Str("thread");
      if(record==null||record.id!=thread||thread.Length==0||record.source is not ("record" or "start" or "remote"))
       throw new IOException("대화가 바뀌었어요. 탭을 다시 확인하세요.");
      string first=record.source=="start"&&thread.StartsWith("start:",StringComparison.Ordinal)?thread[6..]:"";
      if(record.source=="start"?(first.Length==0||record.readState!="empty"):record.readState!="ready")
       throw new IOException("Codex가 대화를 여는 중입니다. 잠시 후 다시 선택하세요.");
      CodexControls.CheckPanel(panel,text);
      if(!deliveries.Reserve(fingerprint,guid))throw new IOException("이미 처리한 명령입니다. 터미널에서 확인하세요.");
      var input=JsonSerializer.SerializeToElement(new{op="notificationInput",kind="codexCommand",request,text,thread,identity=first});
      var result=await current.Notification(input,life.Token,TimeSpan.FromSeconds(10));
      var setting=CodexSetting.Read(result);
      if(setting!=null)terminal?.Settings.Confirm(thread,record,setting);
      await Protocol.Json(stream,gate,new{type=op,id,thread,request,ok=result.Bool("ok"),model=setting?.model,effort=setting?.effort,message=result.Str("message")},life.Token);
     }
    }catch(Exception e)when(e is IOException or TimeoutException or ObjectDisposedException){
     await Protocol.Json(stream,gate,new{type=op,id,request,ok=false,message=e is TimeoutException?"전송 결과를 터미널에서 확인하세요.":e.Message},life.Token);
    }
    continue;
   }
   if(eventMode&&op=="viewState"){
    lock(sync){
     bool nextVisible=message.Bool("visible");
     if(visible!=nextVisible)Interlocked.Increment(ref viewGeneration);
     visible=nextVisible;
     if(nextVisible)senderReady.Wake();
     if(message.TryGetProperty("terminal",out var terminalMode)&&terminalMode.ValueKind is JsonValueKind.True or JsonValueKind.False&&terminalMode.GetBoolean()!=fullCapture){
      fullCapture=terminalMode.GetBoolean();
      if(bridge is {Closed:false} reader)try{reader.SetCapture(fullCapture);}catch(IOException){}
     }
    }
    continue;
   }
   if(eventMode&&op=="answerRead"){
    string id=message.Str("id"),thread=message.Str("thread");
    Conversation? original;ConsoleTarget? target;
    lock(sync){servedReads.TryGetValue(id,out original);target=targets.FirstOrDefault(t=>t.Id==id);}
    List<AnswerRead> accepted=new();
    if(target!=null&&target.Valid&&allowed().Any(w=>w.Handle==target.Window.Handle&&w.Pid==target.Window.Pid)&&message.TryGetProperty("answers",out var batch)&&batch.ValueKind==JsonValueKind.Array&&batch.GetArrayLength()<=32){
     foreach(var candidate in batch.EnumerateArray()){
      if(candidate.ValueKind!=JsonValueKind.Object||!candidate.TryGetProperty("sequence",out var number)||number.ValueKind!=JsonValueKind.Number||!number.TryGetInt64(out long sequence))continue;
      if(AnswerReadStore.Match(original,thread,sequence,candidate.Str("digest")) is {} proof&&hub!.Reads.Mark(thread,proof))accepted.Add(proof);
     }
    }
    await Protocol.Json(stream,gate,new{type="answerReadAck",id,thread,answers=accepted},life.Token);continue;
   }
   if(pages&&op=="historyBefore"){
    string id=message.Str("id"),thread=message.Str("thread"),revision=message.Str("historyRevision"),request=message.Str("request");
    if(!Guid.TryParseExact(request,"D",out _)||revision.Length>32||id.Length>256||thread.Length>256)continue;
    EventHub.Terminal? current;ConversationPages? history;
    lock(sync){current=selectedTerminal;history=selectedPages;}
    object response=ConversationPages.Rejected(id,thread,revision,request);
    if(current!=null&&current.Target.Id==id&&current.Target.Valid&&allowed().Any(w=>w.Handle==current.Target.Window.Handle&&w.Pid==current.Target.Window.Pid)&&
      message.TryGetProperty("before",out var boundary)&&boundary.ValueKind==JsonValueKind.Number&&boundary.TryGetInt32(out int before)&&history!=null)
     response=history.Read(id,thread,revision,before,request,current.DisplayConversation??current.Conversation);
    await SendTranscript(response);continue;
   }
   if(eventMode&&op=="eventSync"){bool reset=message.Str("epoch")!=hub!.Epoch;lock(sync){eventCursor=reset?hub!.Head:(long)message.Num("after");eventSubscribed=true;}if(reset)await Protocol.Json(stream,gate,hub!.Snapshot(),life.Token);continue;}
   if(eventMode&&op=="pushRegister"){await Protocol.Json(stream,gate,push!.Register(fingerprint,message),life.Token);continue;}
   if(eventMode&&op=="pushConfirm"){await Protocol.Json(stream,gate,push!.Confirm(fingerprint,message.Str("challenge")),life.Token);continue;}
   if(eventMode&&op=="pushDisable"){push!.Disable(fingerprint);await Protocol.Json(stream,gate,new{type="pushDisabled"},life.Token);continue;}
   if(eventMode&&op=="park"){bool ok=!Downloading()&&push!.Ready(fingerprint);if(ok)push!.Park(fingerprint,(long)message.Num("after"),message.Str("epoch"));await Protocol.Json(stream,gate,new{type="parked",ok},life.Token);if(ok)return;continue;}if(op=="list"){await List();continue;}
   if(updatesEnabled&&op=="updateCheck"){await updates.Info(stream,gate,life.Token);continue;}
   if(updatesEnabled&&op=="updateGet"){
    if(Downloading())await Protocol.Json(stream,gate,new{type="updateError",request=message.Str("request"),message="기존 업데이트를 받고 있습니다. 잠시 후 다시 시도하세요."},life.Token);
    else updateDownload=Task.Run(()=>DownloadUpdate(message));
    continue;
   }
   if(op is "sharedList" or "sharedOpen" or "sharedRead" or "sharedCancel" or "sharedDelete"){await Protocol.Json(stream,gate,shared.Process(message),life.Token);continue;}
   if(op is "sharedUploadBegin" or "sharedUploadChunk" or "sharedUploadEnd" or "sharedUploadCancel" or "sharedUploadStatus"){await Protocol.Json(stream,gate,sharedUpload.Process(message),life.Token);continue;}
   if(op is "imageBegin" or "imageChunk" or "imageEnd" or "imageCancel" or "imageSend" or "fileBegin" or "fileChunk" or "fileEnd" or "fileCancel" or "attachmentSend"){
    string request=message.Str("request");
    try{
     if(!Guid.TryParseExact(request,"D",out var deliveryId))throw new IOException("잘못된 사진 요청입니다.");
     object? data=null;string resultMessage="";
     if(op is "imageSend" or "attachmentSend"){
      ConsoleBridge selected;
      lock(sync)selected=bridge??throw new IOException("터미널을 먼저 선택하세요.");
      if(selected.Target.Id!=message.Str("id")||!selected.Target.Valid||!allowed().Any(w=>w.Handle==selected.Target.Window.Handle&&w.Pid==selected.Target.Window.Pid))throw new IOException("선택한 터미널이 바뀌었습니다.");
      string[] paths=op=="imageSend"||message.TryGetProperty("images",out var imageIds)&&imageIds.GetArrayLength()>0?images.Paths(message):Array.Empty<string>();
      var documents=op=="attachmentSend"&&message.TryGetProperty("files",out var fileIds)&&fileIds.GetArrayLength()>0?files.Paths(message):Array.Empty<FileUploads.Attachment>();
      if(paths.Length+documents.Length is <1 or >4)throw new IOException("사진과 파일은 합쳐서 4개까지 보낼 수 있습니다.");
      if(!deliveries.Reserve(fingerprint,deliveryId))throw new IOException("이미 처리한 전송입니다. 대화에서 확인하세요.");
      // Retain before injection: on an uncertain acknowledgement, the composer may still own these files.
      if(paths.Length>0)images.Retain(message);if(documents.Length>0)files.Retain(message);
      bool remote=message.Str("thread").StartsWith("remote:",StringComparison.Ordinal);
      JsonElement input;
      if(remote){
       var upload=await Task.Run(()=>RemoteImages.Transfer(selected,message.Str("thread"),paths,message.Str("text"),life.Token,documents),life.Token);
       life.Token.ThrowIfCancellationRequested();
       lock(sync)if(bridge!=selected)throw new IOException("선택한 터미널이 바뀌었습니다.");
       if(!identity.IsTrusted(fingerprint)||!selected.Target.Valid||!allowed().Any(w=>w.Handle==selected.Target.Window.Handle&&w.Pid==selected.Target.Window.Pid))throw new IOException("첨부 전송 권한 또는 터미널이 바뀌었습니다.");
       input=JsonSerializer.SerializeToElement(new{op="remoteImageInput",request,upload,text=message.Str("text"),thread=message.Str("thread")});
      }else input=JsonSerializer.SerializeToElement(new{op="imageInput",request,paths,files=documents,text=message.Str("text"),thread=message.Str("thread")});
      var result=await selected.Notification(input,life.Token,TimeSpan.FromSeconds(remote?45:LocalImageTarget.DeliverySeconds));
      // Release only this attempt's staged copies on an explicit pre-input rejection.
      // Missing replies, partial writes and remote transfers remain protected.
      bool unused=!remote&&!result.Bool("ok")&&result.Bool("neverWritten");
      if(paths.Length>0)images.Complete(message,unused);if(documents.Length>0)files.Complete(message,unused);
      if(!result.Bool("ok"))throw new IOException(result.Str("message"));
      resultMessage=result.Str("message");
     }else data=op.StartsWith("file",StringComparison.Ordinal)?files.Process(message):images.Process(message);
     await Protocol.Json(stream,gate,new{type="imageResult",request,ok=true,data,message=resultMessage},life.Token);
    }catch(Exception e)when(e is IOException or TimeoutException or JsonException or InvalidOperationException or OverflowException or UnauthorizedAccessException){
     await Protocol.Json(stream,gate,new{type="imageResult",request,ok=false,message=e is TimeoutException?"전송 결과를 확인하지 못했습니다. 대화와 터미널 입력칸을 확인하세요.":e.Message},life.Token);
    }
    continue;
   }
   if(op=="watchReplies"||op=="unwatchReplies"){
    string id=message.Str("id");
    if(eventMode){if(op=="watchReplies"){var target=targets.FirstOrDefault(t=>t.Id==id&&t.Valid&&allowed().Any(w=>w.Handle==t.Window.Handle&&w.Pid==t.Window.Pid));if(target!=null)hub!.Track(target);}continue;}
    lock(sync){
     if(op=="unwatchReplies")watches.Remove(id);
     else if(!watches.ContainsKey(id)&&watches.Count<32){
      var target=targets.FirstOrDefault(t=>t.Id==id&&t.Valid&&allowed().Any(w=>w.Handle==t.Window.Handle&&w.Pid==t.Window.Pid));
      if(target!=null)watches[id]=new ReplyWatch(hub!.Track(target));
     }
    }
    continue;
   }
   if(requests!=null&&op=="requestStatus"){
    await Protocol.Json(stream,gate,await HandleRequest(message),life.Token);continue;
   }
   if(op=="messageStatus"||op=="notificationInput"&&NativeMessageInput.Handles(message.Str("kind"))){
    string request=message.Str("request"),id=message.Str("id");
    bool statusOnly=op=="messageStatus";string type=statusOnly?"messageStatusResult":"notificationResult";
    MessageReceipts.Receipt? receipt=null;
    string delivery=statusOnly?"missing":"rejectedBeforeWrite",detail=statusOnly?"이 요청의 전송 기록을 찾지 못했습니다.":"전송할 입력을 확인해 주세요.";
    try{
     if(statusOnly)receipt=messageReceipts.Status(fingerprint,request);
     else{
      var text=NativeMessageInput.Normalize(message.Str("text"));
      var target=targets.FirstOrDefault(t=>t.Id==id);
      bool Allowed()=>target!=null&&identity.IsTrusted(fingerprint)&&target.Valid&&
       allowed().Any(w=>w.Handle==target.Window.Handle&&w.Pid==target.Window.Pid);
      receipt=await messageReceipts.Submit(fingerprint,request,id,text,
       ()=>Allowed()?null:"해당 터미널이 닫혔거나 공유가 해제되었습니다.",async()=>{
        if(!Allowed())return false;
        using var input=new ConsoleBridge(target!,ConsoleCapture.None);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        return (await input.Notification(message,deadline.Token,TimeSpan.FromSeconds(50))).Bool("ok");
       });
     }
    }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or System.Security.Cryptography.CryptographicException){
     detail=statusOnly?MessageReceipts.Unknown:e is IOException?e.Message:"전송 기록을 저장하지 못했습니다.";
     if(statusOnly)delivery="unknown";
    }
    if(receipt!=null){delivery=receipt.State;detail=receipt.Message;}
    if(identity.IsTrusted(fingerprint))await Protocol.Json(stream,gate,new{type,request,ok=delivery=="delivered",delivery,message=detail},life.Token);
    continue;
   }
   if(requests!=null&&op=="notificationInput"&&message.Str("kind")=="request"&&message.Str("requestKey").Length>0){
    var command=message.Clone();
    if(!requestLane.TryStart(async()=>{
     try{
      if(!identity.IsTrusted(fingerprint))throw new IOException("접속 권한이 해제되었습니다.");
      var result=await HandleRequest(command);
      await Protocol.Json(stream,gate,result,life.Token);
     }catch(OperationCanceledException)when(life.IsCancellationRequested){}catch{life.Cancel();}
    }))await Protocol.Json(stream,gate,new{type="notificationResult",request=command.Str("request"),ok=false,delivery="Rejected",message="다른 요청 답변을 처리하고 있습니다. 처리가 끝난 뒤 다시 보내주세요."},life.Token);
    continue;
   }
   if(op=="notificationInput"&&message.Str("kind")=="codexCommand")continue;
   if(op=="notificationInput"){
    string request=message.Str("request"),id=message.Str("id");
    try{
     if(!Guid.TryParseExact(request,"D",out var deliveryId))throw new IOException("알림을 다시 열어 주세요.");
     var target=targets.FirstOrDefault(t=>t.Id==id&&t.Valid&&allowed().Any(w=>w.Handle==t.Window.Handle&&w.Pid==t.Window.Pid))??throw new IOException("해당 터미널이 닫혔거나 공유가 해제되었습니다.");
     if(!deliveries.Reserve(fingerprint,deliveryId))throw new IOException("이미 처리한 답장입니다. 앱에서 결과를 확인하세요.");
     using var input=new ConsoleBridge(target,ConsoleCapture.None);
     var result=await input.Notification(message,life.Token,TimeSpan.FromSeconds(50));
     await Protocol.Json(stream,gate,new{type="notificationResult",request,ok=result.Bool("ok"),thread=result.Str("thread"),message=result.Str("message")},life.Token);
    }catch(Exception e)when(e is IOException or TimeoutException){await Protocol.Json(stream,gate,new{type="notificationResult",request,ok=false,message=e is TimeoutException?"전송 결과를 확인하지 못했습니다. 앱에서 확인하세요.":e.Message},life.Token);}
    continue;
   }
   if(op=="createTerminal"){
    string request=message.Str("request");
    try{
     if(!Guid.TryParseExact(request,"D",out _))throw new IOException("잘못된 추가 요청입니다.");
     if(created.Contains(request)){
      await List();await Protocol.Json(stream,gate,new{type="terminalCreated",request},life.Token);continue;
     }
     if(Environment.TickCount64-lastCreate<2000)throw new IOException("터미널 추가가 끝난 뒤 다시 눌러주세요.");
     bool first=message.Bool("firstWindow");
     string sourceId=message.Str("source");
     ConsoleTarget? source;
     lock(sync){
      source=targets.FirstOrDefault(t=>t.Id==sourceId&&t.Valid);
      if(first?(sourceId.Length!=0||targets.Count!=0):source==null)throw new IOException("터미널 목록이 변경되었습니다. 다시 선택하세요.");
     }
     lastCreate=Environment.TickCount64;
     Volatile.Write(ref opening,1);
     bool Trusted()=>identity.IsTrusted(fingerprint);
     var opened=await TerminalCreation.Open(source,()=>Trusted()?allowed():new(),()=>Trusted()&&identity.Config.AutoShareTerminals,life.Token);
     if(created.Count>=64)created.Clear();created.Add(request);
     string? selected=await List(opened,openingFirst:first);
     await Protocol.Json(stream,gate,new{type="terminalCreated",request,selected},life.Token);
    }catch(IOException e){await Protocol.Json(stream,gate,new{type="terminalCreateError",request,message=e.Message},life.Token);}
    finally{Volatile.Write(ref opening,0);}
    continue;
   }
   if(op=="closeTerminal"){
    string request=message.Str("request"),id=message.Str("id");
    try{
     if(!Guid.TryParseExact(request,"D",out _)||!message.Bool("confirmed"))throw new IOException("탭 닫기 확인이 필요합니다.");
     if(closed.TryGetValue(request,out var done)){
      if(done!=id)throw new IOException("닫기 요청의 대상이 변경되었습니다.");
      await List();await Protocol.Json(stream,gate,new{type="terminalClosed",request,id},life.Token);continue;
     }
     ConsoleTarget target;
     lock(sync){
      target=targets.FirstOrDefault(t=>t.Id==id&&t.Valid)??throw new IOException("닫을 탭이 이미 닫혔거나 변경되었습니다.");
      if(bridge?.Target.Id!=id)throw new IOException("선택한 탭만 닫을 수 있습니다.");
      closingId=id;
     }
     bool Authorized()=>identity.IsTrusted(fingerprint)&&allowed().Any(w=>w.Handle==target.Window.Handle&&w.Pid==target.Window.Pid);
     await CloseTerminal.Close(target,Authorized,life.Token);
     if(closed.Count>=64)closed.Clear();closed[request]=id;
     lock(sync){if(bridge?.Target.Id==id)Release();}
     await List();
     await Protocol.Json(stream,gate,new{type="terminalClosed",request,id},life.Token);
    }catch(IOException e){
     await Protocol.Json(stream,gate,new{type="terminalCloseError",request,id,message=e.Message},life.Token);
    }finally{lock(sync)closingId="";}
    continue;
   }
   if(op=="conversationRetry"){
    string result;
    lock(sync){
     if(bridge==null||bridge.Target.Id!=message.Str("id")||!bridge.Target.Valid||!allowed().Any(w=>w.Handle==bridge.Target.Window.Handle&&w.Pid==bridge.Target.Window.Pid))result="선택한 터미널을 확인한 뒤 다시 시도하세요.";
     else if(Environment.TickCount64-lastRetry<2000)result="대화 기록을 확인하고 있습니다.";
     else{lastRetry=Environment.TickCount64;if(eventMode){selectedTerminal?.Retry();hub?.WakeSelected();}else Interlocked.Increment(ref retryGeneration);Interlocked.Increment(ref viewGeneration);result="대화 기록을 다시 확인합니다. 읽기 상태는 대화 화면에 표시됩니다.";}
    }
    await Protocol.Json(stream,gate,new{type="status",message=result},life.Token);continue;
   }
   if(op=="select"){
    var target=targets.FirstOrDefault(t=>t.Id==message.Str("id")&&t.Valid&&allowed().Any(w=>w.Handle==t.Window.Handle&&w.Pid==t.Window.Pid));
    if(target==null){
     lock(sync)Release();
     await Protocol.Json(stream,gate,new{type="status",message="터미널이 닫혔거나 공유가 해제되어 목록을 갱신합니다."},life.Token);
     await List();continue;
    }
    lock(sync){
     if(bridge?.Target.Id!=target.Id){
      Release();selectedTerminal=hub!.Track(target);bridge=Open(target);
      if(eventMode)selectedTerminal.ViewChanged+=senderReady.Wake;
      selectedTerminal.Follow(bridge);_=AwaitFrame(bridge);
      selectedPages=pages?new():null;nextReaderAttempt=0;
     }
     string supplied=message.Str("selectionToken");
     string next=Guid.TryParseExact(supplied,"D",out _)?supplied:"";
     if(selectionToken!=next){selectionToken=next;Interlocked.Increment(ref viewGeneration);}
     senderReady.Wake();
    }
    await Protocol.Json(stream,gate,new{type="selected",title=target.Name,view="text"},life.Token);continue;
   }
   try{
    lock(sync){if(bridge==null||!bridge.Target.Valid||!allowed().Any(w=>w.Handle==bridge.Target.Window.Handle&&w.Pid==bridge.Target.Window.Pid))throw new IOException("터미널을 먼저 선택하세요.");if(op is not ("text" or "key"))throw new IOException("텍스트 모드에서 지원하지 않는 요청입니다.");bridge.Send(message);}
   }catch(IOException e){await Protocol.Json(stream,gate,new{type="status",message=e.Message},life.Token);}
  }}finally{life.Cancel();try{await requestLane.Finish();}catch{}if(updateDownload!=null)await updateDownload;lock(sync){Release();watches.Clear();}try{await sender;}catch{}}
 }
}
