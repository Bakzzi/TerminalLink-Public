using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text.Json;

namespace TerminalLink;

internal sealed class ChatRow : INotifyPropertyChanged {
 internal ConversationMessage Source{get;}
 readonly string speaker;
 readonly long writtenAt;
 internal bool Delayed=>delayed;
 internal bool Recoverable{get;init;}
 public bool ShowRestore=>Recoverable&&Delayed&&PendingReceipt;
 bool delayed;
 internal bool PendingReceipt=>Source.role=="user"&&Source.phase=="sent";
 public string Speaker=>PendingReceipt?(delayed?"나 · 접수 미확인":"나 · 접수 확인 중"):speaker;
 public string? DeliveryHint=>PendingReceipt?"터미널에는 전달했지만 Codex 접수는 아직 확인되지 않았습니다. 입력칸에 남아 있는지 터미널에서 확인하세요. 자동 재전송하지 않습니다.":null;
 public event PropertyChangedEventHandler? PropertyChanged;
 internal void RefreshDelivery(long now){if(PendingReceipt&&!delayed&&now-writtenAt>=8000){delayed=true;PropertyChanged?.Invoke(this,new(nameof(Speaker)));PropertyChanged?.Invoke(this,new(nameof(ShowRestore)));}}
 public string Text{get;}
 public bool Mine{get;}
 public long Sequence{get;}
 internal ChatRow(ConversationMessage m,long? written=null){writtenAt=written??Environment.TickCount64;Source=m;var clean=DisplayText.Message(m);speaker=m.role=="user"?"나":m.phase=="commentary"?"Codex · 진행중":"Codex";Text=m.role=="user"&&m.phase is not ("sent" or "attachment-display")&&ReferenceEquals(clean,m)?AttachmentMessage.Read(clean.text).Display:clean.text;Mine=m.role=="user";Sequence=m.sequence;}
 internal static bool IsInjectedContext(ConversationMessage message){
  if(message.role!="user"||message.phase.Length!=0)return false;
  var value=message.text.AsSpan().Trim();
  if(!value.StartsWith("<codex_internal_context ",StringComparison.Ordinal))return false;
  const string close="\n</codex_internal_context>";
  int openingEnd=value.IndexOf('\n');
  if(openingEnd<0||!value.EndsWith(close,StringComparison.Ordinal)||openingEnd>=value.Length-close.Length)return false;
  var opening=value[..openingEnd].TrimEnd('\r');
  if(!opening.SequenceEqual("<codex_internal_context source=\"goal\">")&&
   !opening.SequenceEqual("<codex_internal_context source=\"user_goal\">")&&
   !opening.SequenceEqual("<codex_internal_context source=\"daemon_recovery\">"))return false;
  return value[(openingEnd+1)..^close.Length].IndexOf("</codex_internal_context>",StringComparison.Ordinal)<0;
 }
}

internal sealed class DesktopViewState {
 string draft="";
 internal long DraftVersion {get;private set;}
 internal SentEchoes.Receipt? Restored;
 internal string Draft {
  get=>draft;
  set{if(draft==value)return;draft=value;Restored=null;DraftVersion++;}
 }
 internal string SendError="",CommandStatus="";
 internal long CommandUntil;
 internal readonly List<string> Attachments=new();
 internal double Offset,AnchorOffset;
 internal long? Anchor;
 internal int TerminalLine=-1;
 internal string TerminalLineText="";
 internal bool FollowLatest=true;
}

internal sealed record PendingRequest(string Thread,QueuedQuestion Question,string SubmissionId,bool Sending=false);
internal sealed record RequestDraft(string Thread,QueuedQuestion Question,int Choice,string Text,bool Resolved=false,DesktopRequestReceipt? Receipt=null);

internal sealed class DesktopTab : INotifyPropertyChanged {
 internal ConsoleTarget Target;
 internal readonly ConversationReader Reader=new();
 internal readonly DesktopRecordLookup RecordLookup=new();
 internal readonly ConfirmedModel Settings=new();
 internal Conversation? Original;
 internal ConsoleFrame? Frame;
 internal bool Ready;
 internal bool ReadingRecord;
 internal string NewIdentity="";
 bool firstSubmitted;
 internal bool AwaitingFirstRecord=>firstSubmitted&&Original==null;
 internal bool Starting;
 internal string WelcomeReadIdentity="";
 internal string Error="";
 readonly Dictionary<string,DesktopViewState> conversationViews=new(StringComparer.Ordinal);
 DesktopViewState conversationView=new();
 readonly DesktopViewState terminalView=new();
 string viewOrigin="";
 internal DesktopViewState View(bool terminal)=>terminal?terminalView:conversationView;
 internal string Draft {get=>conversationView.Draft;set=>conversationView.Draft=value;}
 internal string SendError {get=>conversationView.SendError;set=>conversationView.SendError=value;}
 internal bool HasDraft=>terminalView.Draft.Length>0||conversationView.Draft.Length>0||conversationViews.Values.Any(x=>x.Draft.Length>0)||!RequestSubmissions.IsEmpty||RequestDrafts.Values.Any(NeedsRequestDraft);

 bool NeedsRequestDraft(RequestDraft draft){
  // A verified empty or changed queue retires an old draft for update gating, while
  // a read miss or another conversation cannot establish that the request is gone.
  if(Ended(draft.Thread,draft.Question))return false;
  if(draft.Receipt!=null)return true;
  if(draft.Resolved)return false;
  if(!Ready||Original is not {} original||original.id!=draft.Thread)return true;
  if(draft.Question.id.Length>0&&original.requests is {} pending)return pending.Any(q=>SameRequest(q,draft.Question));
  return draft.Question.id.Length>0||Request is {} current&&SameRequest(current,draft.Question);
 }
 internal static bool SameRequest(QueuedQuestion left,QueuedQuestion right)=>left.id==right.id&&left.turn==right.turn&&left.title==right.title&&left.options.SequenceEqual(right.options);
 // The reader can be between frames when a retained question is clicked.
 // Only a pinned local request may ask the connector to revalidate it.
 internal bool CanSubmitRequest(string thread,QueuedQuestion question)=>CanClose&&MatchesRequest(thread,question)&&
  (Ready||question.id.Length>0&&question.turn.Length>0&&Guid.TryParseExact(thread,"D",out _)&&
   Original?.source=="record"&&Frame is {} f&&!LocalDaemonFeed.ShellActive(f)&&NewIdentity.Length==0);
 internal bool MatchesRequest(string thread,QueuedQuestion question){
  if(Original?.id!=thread||Ended(thread,question))return false;
  if(question.id.Length==0)return Request is {} current&&SameRequest(current,question);
  var matches=Original.requests?.Where(q=>q.id==question.id).Take(2).ToArray();
  return matches is [var only]&&SameRequest(only,question);
 }
 void SetViewOrigin(string origin){
  if(viewOrigin==origin)return;
  if(viewOrigin.Length>0)conversationViews[viewOrigin]=conversationView;
  if(conversationViews.Remove(origin,out var saved))conversationView=saved;
  else if(viewOrigin.Length>0)conversationView=new();
  viewOrigin=origin;
 }
 internal bool Sending;
 readonly SentEchoes sent=new();
 ConversationMessage[]? projectedMessages;
 readonly List<ChatRow> pendingRows=new();
 internal (int projected,int compared,int created) LastMessageWork{get;private set;}
 internal string DeliveryStatus=>pendingRows.Count==0?"":pendingRows[^1].Delayed?"접수 미확인 · 터미널 입력칸을 확인해 주세요.":"Codex 접수 확인 중…";
 internal bool RefreshDelivery(long now){
  bool changed=false;
  foreach(var row in pendingRows){bool before=row.Delayed;row.RefreshDelivery(now);changed|=before!=row.Delayed;}
  return changed;
 }
 ChatRow CreateRow(ConversationMessage message){
  var receipt=message.phase=="sent"?sent.Pending(message.sequence):null;
  var row=new ChatRow(message,receipt?.WrittenAt){Recoverable=receipt?.Files.Length==0};
  if(row.PendingReceipt)pendingRows.Add(row);
  return row;
 }
 void AddRow(ConversationMessage message)=>Messages.Add(CreateRow(message));
 void ClearMessages(){projectedMessages=null;pendingRows.Clear();Messages.Clear();}
 internal bool CanEcho(bool terminal)=>!terminal&&Ready&&ConversationReader.IsOriginal(Original)&&
  Frame is {} frame&&!LocalDaemonFeed.ShellActive(frame);
 internal void ConfirmSent(string thread,long after,string text,string[] files,string[]? imagePaths=null){
  if(thread.Length==0||files.Length==0&&(!CanEcho(false)||Original?.id!=thread||ChatCommands.Standalone(text)))return;
  sent.Add(thread,after,text,files,imagePaths);
  if(Original?.id==thread)RefreshMessages();
 }
 // Move one unconfirmed echo back into its own empty composer. Never submit
 // from recovery. A later original is still displayed as an ordinary message.
 internal bool RestoreText(ChatRow row){
  if(Sending||Original==null||!row.ShowRestore||!pendingRows.Contains(row)||
     Draft.Length!=0||Attachments.Count!=0)return false;
  var receipt=sent.TakeText(Original.id,row.Sequence);
  if(receipt==null)return false;
  Draft=receipt.Text;
  conversationView.Restored=receipt with{After=Math.Max(receipt.After,Original.messages.LastOrDefault()?.sequence??0)};
  projectedMessages=null;
  RefreshMessages();
  return true;
 }
 internal void ConfirmStart(string text){
  // A terminal write is not a user message. Only the original can establish the first turn.
  if(NewIdentity.Length==0||Original!=null||ChatCommands.Standalone(text))return;
  firstSubmitted=true;NewIdentity="";
 }
 internal double ScrollOffset {get=>conversationView.Offset;set=>conversationView.Offset=value;}
 internal bool FollowBottom {get=>conversationView.FollowLatest;set=>conversationView.FollowLatest=value;}
 readonly UnreadReplies unread;
 bool hasUnread;
 public bool HasUnread=>hasUnread;
 // A closed original request and an accepted submission are separate facts.
 // Preserve a typed draft for copying without treating it as a live action.
 readonly ConcurrentDictionary<(string Thread,string Item),QueuedQuestion> retired=new();
 internal bool Ended(string thread,QueuedQuestion q)=>q.id.Length>0&&retired.TryGetValue((thread,q.id),out var previous)&&SameRequest(previous,q);
 internal void EndRequest(string thread,QueuedQuestion q){
  if(q.id.Length==0)return;
  retired[(thread,q.id)]=q;
  ForgetSubmission(thread,q);
 }
 internal void ForgetSubmission(string thread,QueuedQuestion q){
  if(RequestSubmissions.TryGetValue((thread,q.id),out var current)&&SameRequest(current.Question,q))
   RequestSubmissions.TryRemove(new KeyValuePair<(string,string),PendingRequest>((thread,q.id),current));
 }
 void CloseEndedSubmissions(Conversation? chat){
  if(!ConversationReader.IsOriginal(chat)||chat!.requests==null||RequestSubmissions.IsEmpty)return;
  foreach(var pending in RequestSubmissions.Values)
   // A poll can lag the connector while the first click is still in flight.
   // Only the matching result can finish or reject that write.
   if(!pending.Sending&&pending.Thread==chat.id&&!chat.requests.Any(q=>q.id==pending.Question.id))
    EndRequest(chat.id,pending.Question);
 }
 bool hasRequest,originalHasRequest;
 public bool HasRequest=>hasRequest;
 internal void RefreshRequestMarker()=>SetRequestMarker(originalHasRequest||!RequestSubmissions.IsEmpty);
 internal void UpdateSelectedRequestMarker(){originalHasRequest=Request!=null;RefreshRequestMarker();}
 internal void ObserveRequests(Conversation? original,ConsoleFrame? frame){
  if(!ConversationReader.IsOriginal(original))return;
  // An existing queue is enough for the sidebar marker. Inspect the frame for
  // blocking native questions only when the verified queue is empty.
  CloseEndedSubmissions(original);
  bool queued=original!.requests?.Any(q=>!Ended(original.id,q))==true;
  originalHasRequest=queued||
   frame!=null&&frame.text.AsSpan(Math.Max(0,frame.text.Length-8192)).Contains("enter",StringComparison.OrdinalIgnoreCase)&&
   RequestFor(original,NotificationInput.Parse(frame.text))!=null;
  RefreshRequestMarker();
 }
 void SetRequestMarker(bool value){if(hasRequest==value)return;hasRequest=value;PropertyChanged?.Invoke(this,new(nameof(HasRequest)));}
 internal void RefreshUnread(){bool value=unread.HasUnread;if(hasUnread==value)return;hasUnread=value;PropertyChanged?.Invoke(this,new(nameof(HasUnread)));}
 internal void ObserveReplies(Conversation? chat){unread.Observe(chat);RefreshUnread();}
 internal void MarkReplyRead(){try{unread.MarkDisplayed(Original);}finally{RefreshUnread();}}
 internal List<string> Attachments=>conversationView.Attachments;
 internal bool HasAttachments=>conversationView.Attachments.Count>0||conversationViews.Values.Any(view=>view.Attachments.Count>0);
 internal readonly Dictionary<string,RequestDraft> RequestDrafts=new();
 internal readonly ConcurrentDictionary<(string Thread,string Question),PendingRequest> RequestSubmissions=new();
 bool finishedOnScreen;
 public string Name=>DesktopActivity.DisplayTitle(Target.Name,finishedOnScreen);
 public string Id=>Target.Id;
 bool closing;
 public bool CanClose=>!closing;
 internal void SetClosing(bool value){closing=value;PropertyChanged?.Invoke(this,new(nameof(CanClose)));}
 sealed class ChatRows:ObservableCollection<ChatRow> {
  internal void Load(IEnumerable<ChatRow> rows){
   CheckReentrancy();
   foreach(var row in rows)Items.Add(row);
   OnPropertyChanged(new(nameof(Count)));
   OnPropertyChanged(new("Item[]"));
   OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
  }
 }
 readonly ChatRows rows=new();
 public ObservableCollection<ChatRow> Messages=>rows;
 public event PropertyChangedEventHandler? PropertyChanged;
 internal DesktopTab(ConsoleTarget target,ReadReceipts? receipts=null){Target=target;unread=new(receipts??new(null));}
 ConsoleFrame? promptFrame,workingFrame,observedFrame;
 NotificationInput.Prompt? terminalPrompt;
 internal bool NativeFree {get{_=Request;return terminalPrompt?.questionKind==true;}}
 bool working;
 internal bool Working{
  get{
   if(!ReferenceEquals(workingFrame,Frame)){workingFrame=Frame;working=Frame!=null&&DesktopActivity.Working(Frame);}
   return working;
  }
 }
 internal QueuedQuestion? Request{
  get{
   if(!ReferenceEquals(promptFrame,Frame)){promptFrame=Frame;terminalPrompt=Frame==null?null:NotificationInput.Parse(Frame.text);}
   return RequestFor(Original,terminalPrompt);
  }
 }
 QueuedQuestion? RequestFor(Conversation? original,NotificationInput.Prompt? prompt){
   // A blocking native approval takes precedence over an older queued question.
   if(prompt is {questionKind:false})return new("",prompt.question,prompt.choices);
   // An authoritative empty request list means the question was resolved.
   // A stale terminal frame must not resurrect it after the original record advances.
   if(original?.requests is {} pending){
    if(pending.FirstOrDefault(q=>!Ended(original.id,q)) is {} next)return next;
    // Native blocking questions do not necessarily appear in the async queue.
    if(prompt is {questionKind:true,followup:false})return new("",prompt.question,prompt.choices);
    return null;
   }
   // A display-only record must not turn a follow-up into an unbound screen action.
   if(original!=null&&prompt?.followup==true)return null;
   return prompt==null?null:new QueuedQuestion("",prompt.question,prompt.choices);
 }
 internal void Rename(ConsoleTarget target){bool changed=Target.Name!=target.Name;Target=target;if(changed)PropertyChanged?.Invoke(this,new(nameof(Name)));}
 internal void ObserveTerminalState(ConsoleFrame frame){
  if(ReferenceEquals(observedFrame,frame))return;
  observedFrame=ReferenceEquals(Frame,frame)?frame:null;
  bool value=DesktopActivity.Completed(frame);
  if(finishedOnScreen==value)return;
  string oldName=Name;finishedOnScreen=value;
  if(Name!=oldName)PropertyChanged?.Invoke(this,new(nameof(Name)));
 }
 ConsoleFrame? welcomeFrame;
 bool welcome;
 internal void ReadFailed(string reason){
  Error=reason;ReadingRecord=false;Ready=false;NewIdentity="";
 }
 internal void Accept(ConsoleFrame frame,Conversation? conversation){
  Frame=frame;
  ObserveTerminalState(frame);Ready=ConversationReader.IsOriginal(conversation);
  ReadingRecord=conversation?.readState=="loading";
  if(!Ready&&!firstSubmitted&&!ReferenceEquals(welcomeFrame,frame)){welcomeFrame=frame;welcome=DesktopStartInput.Welcome(frame);}
  NewIdentity=!Ready&&!firstSubmitted&&welcome?LocalDaemonFeed.Identity(frame):"";
  if(NewIdentity.Length>0&&Original!=null){Original=null;ClearMessages();SetViewOrigin("");UpdateSelectedRequestMarker();}
  if(!Ready){Error=NewIdentity.Length>0||Starting||ReadingRecord?"":AwaitingFirstRecord?"입력을 터미널에 전달했습니다. Codex 접수와 대화 원본 연결을 확인 중입니다.":conversation?.readError??"대화 기록을 확인할 수 없습니다. 터미널 보기에서 확인할 수 있습니다.";return;}
  firstSubmitted=false;
  Error="";
  CodexControls.Observe(conversation);
  ObserveReplies(conversation);
  if(Original?.id!=conversation!.id){ClearMessages();SetViewOrigin(conversation.id);}
  CloseEndedSubmissions(conversation);
  if(ReferenceEquals(Original,conversation)){UpdateSelectedRequestMarker();return;}
  Original=conversation;
  UpdateSelectedRequestMarker();
  if(RequestDrafts.Count>0&&conversation.requests is {} pending){
   foreach(var entry in RequestDrafts.Where(d=>d.Value.Thread==conversation.id&&d.Value.Question.id.Length>0).ToArray()){
    bool resolved=Ended(conversation.id,entry.Value.Question)||!pending.Any(q=>SameRequest(q,entry.Value.Question));
    if(entry.Value.Resolved!=resolved)RequestDrafts[entry.Key]=entry.Value with{Resolved=resolved};
   }
  }
  RefreshMessages();
 }
 bool Visible(ConversationMessage message)=>
  message.role=="user"&&!ChatCommands.Standalone(message.text)&&(!ChatRow.IsInjectedContext(message)||sent.WasSubmitted(message))||
  message.role=="assistant"&&message.phase is "commentary" or "final" or "final_answer" or "";
 void RefreshMessages(){
  if(Original==null)return;
  var messages=Original.messages;
  if(projectedMessages is {} before&&CodexFeed.ExtendsMessages(before,messages)&&sent.CanProjectSuffix(Original.id)){
   int created=0;
   foreach(var original in messages.AsSpan(before.Length)){
    var display=sent.Display(original);
    if(Visible(display)){AddRow(display);created++;}
   }
   LastMessageWork=(messages.Length-before.Length,0,created);
  }else{
   var projected=sent.Project(Original);
   var visible=projected.Where(Visible).ToArray();
   int i=0,compared=0;
   while(i<Messages.Count&&i<visible.Length){compared++;if(Messages[i].Source!=visible[i])break;i++;}
   while(Messages.Count>i){
    var row=Messages[^1];
    if(row.PendingReceipt)pendingRows.Remove(row);
    Messages.RemoveAt(Messages.Count-1);
   }
   LastMessageWork=(projected.Length,compared,visible.Length-i);
   if(Messages.Count==0&&visible.Length>1){
    // One initial WPF change, then preserve the existing row objects on append.
    rows.Load(visible.Select(m=>CreateRow(m)));
   }else for(;i<visible.Length;i++)AddRow(visible[i]);
  }
  var view=conversationView;
  if(!Sending&&view.Restored is {} restored&&sent.Arrived(Original,restored)){
   if(view.Attachments.Count==0)view.Draft="";
   view.Restored=null;
  }
  projectedMessages=messages;
 }
}

internal sealed class DesktopSession : IDisposable {
 readonly SemaphoreSlim gate=new(1,1);
 readonly RetainedConnections<ConsoleBridge> connections=new();
 readonly DesktopBackgroundReader background=new();
 internal static List<TerminalWindow> Windows()=>TerminalWindows.Read().Where(w=>w.Process.Equals("WindowsTerminal",StringComparison.OrdinalIgnoreCase)).ToList();
 internal async Task<List<ConsoleTarget>> Discover(IReadOnlySet<string> known,CancellationToken ct){
  var live=ConsoleNative.Targets(Windows());
  var unknown=live.Where(target=>!known.Contains(target.Id)).ToList();
  if(unknown.Count==0)return live;
  var titled=(await ConsoleTitles.Read(unknown,ct)).ToDictionary(target=>target.Id);
  return live.Select(target=>titled.GetValueOrDefault(target.Id,target)).ToList();
 }
 internal void Select(DesktopTab tab,long version)=>connections.Select(tab.Id,version,()=>new(tab.Target));
 internal (ConsoleFrame? frame,Conversation? conversation,string? error) Read(DesktopTab tab,Action<Task>? waitFor=null){
   if(!tab.Target.Valid)return(null,null,"기존 터미널이 종료되었거나 연결이 바뀌었습니다.");
   bool recovered;
   try{recovered=connections.RestoreSelected(tab.Id,b=>b.Closed,()=>new(tab.Target));}
   catch(Exception e)when(e is IOException or Win32Exception){return(null,null,"터미널 연결을 다시 열지 못했습니다. 잠시 후 다시 시도합니다.");}
   using var lease=connections.ReadSelected(tab.Id);if(lease==null)return(null,null,null);var bridge=lease.Value;
   if(bridge.Closed||!bridge.Target.Valid)return(null,null,bridge.Error??"터미널이 종료되었거나 연결이 바뀌었습니다.");
   var frame=bridge.Latest;
   if(frame==null){
    if(!bridge.Closed)waitFor?.Invoke(bridge.FirstFrame);
    return(null,null,bridge.Error??(recovered?"터미널에 다시 연결하고 있습니다.":null));
   }
   lock(tab.Reader){
    var record=ReadOriginal(tab,frame);
    if(record?.readState=="loading"&&tab.RecordLookup.Pending is {} pending)waitFor?.Invoke(pending);
    return(frame,record,bridge.Error);
   }
 }
 static Conversation? ReadOriginal(DesktopTab tab,ConsoleFrame frame){
  // A verified fresh welcome screen is not the old chat's temporary redraw.
  // Release only its display binding; never touch a terminal or original file.
  if(DesktopStartInput.Identity(frame) is {Length:>0} identity){
   if(tab.WelcomeReadIdentity!=identity&&!tab.Sending&&!tab.AwaitingFirstRecord){LocalDaemonFeed.Forget(identity);tab.Reader.Retry();tab.RecordLookup.Reset();}
   tab.WelcomeReadIdentity=identity;return null;
  }
  tab.WelcomeReadIdentity="";
  var ordinary=tab.Reader.Read(frame);
  ordinary=tab.RecordLookup.ForDisplay(frame,ordinary);
  if(ConversationReader.IsOriginal(ordinary)||!LocalDaemonFeed.CanReadDesktopTab(frame))return ordinary;
  string current=LocalDaemonFeed.Identity(frame);
  if(current.Length==0)return ordinary;
  var catalog=LocalDaemonFeed.DesktopCatalogStatus();
  if(catalog.Owner.Length==0)return ordinary;
  string key=catalog.Owner+"\n"+current+"\n"+DesktopActivity.DisplayTitle(frame.title.Trim(),true);
  var check=tab.RecordLookup.Observe(key,ct=>DesktopRecordLookup.Start(frame,current,ct),candidate=>candidate.Matches(frame));
  if(check.Record!=null)return check.Record;
  return check.Loading||catalog.Loading?DesktopRecordLookup.Waiting(frame):ordinary;
 }
 internal Task ReadBackground(DesktopTab[] tabs,Action<BackgroundObservation> publish,CancellationToken ct)=>Task.Run(async()=>{
  int i=0;
  await foreach(var f in background.Stream(tabs.Select(t=>t.Target).ToArray(),ct)){
   var tab=tabs[i++];Conversation? chat=null;
   try{if(f.Frame!=null&&tab.Target.Valid)lock(tab.Reader)chat=ReadOriginal(tab,f.Frame);}catch(IOException){}catch(UnauthorizedAccessException){}
   publish(new(tab,chat,f.Frame));
  }
 },ct);
 internal async Task<string[]> Send(ConsoleTarget target,string thread,string[] attachments,string text,bool terminal,CancellationToken ct){
  if(attachments.Length==0&&!(terminal&&text.Length==0))text=NativeMessageInput.ValidateText(text);
  using var lease=connections.Acquire(target.Id,()=>new(target));
  await gate.WaitAsync(ct);try{
   var b=Require(lease.Value);
   if(attachments.Length>0){if(thread.Length==0)throw new IOException("첨부할 대화 원본을 확인하지 못했습니다. 선택한 첨부는 유지됩니다.");return await Attach(b,thread,attachments,text,ct);}
   if(terminal&&text.Length==0){b.Send(JsonSerializer.SerializeToElement(new{op="key",key="ENTER"}));return Array.Empty<string>();}
   var result=await b.Notification(JsonSerializer.SerializeToElement(new{op="notificationInput",request=Guid.NewGuid().ToString(),kind="nativeMessage",text}),ct);
   if(!result.Bool("ok")){
    if(result.Str("delivery") is "PasteUnconfirmed" or "SubmitUnconfirmed")throw new UnconfirmedConsoleInputException(message:result.Str("message"));
    throw new IOException(result.Str("message"));
   }
   return Array.Empty<string>();
  }finally{gate.Release();}
 }
 internal async Task<CodexSetting?> Command(ConsoleTarget target,string thread,string identity,string text,CancellationToken ct,Func<Task> verify){
  using var lease=connections.Acquire(target.Id,()=>new(target));
  await gate.WaitAsync(ct);try{
   await verify();
   var bridge=Require(lease.Value);
   var result=await bridge.Notification(JsonSerializer.SerializeToElement(new{op="notificationInput",kind="codexCommand",request=Guid.NewGuid().ToString(),thread,identity,text}),ct);
   if(!result.Bool("ok"))throw new IOException(result.Str("message"));
   return CodexSetting.Read(result);
  }finally{gate.Release();}
 }
 internal async Task<string> Start(ConsoleTarget target,string identity,string text,CancellationToken ct){
  using var lease=connections.Acquire(target.Id,()=>new(target));
  await gate.WaitAsync(ct);try{
   var b=Require(lease.Value);
   var result=await b.Notification(JsonSerializer.SerializeToElement(new{op="notificationInput",request=Guid.NewGuid().ToString(),kind="startMessage",identity,text}),ct,TimeSpan.FromSeconds(20));
   if(!result.Bool("ok"))throw new IOException(result.Str("message"));
   return result.Str("thread");
  }finally{gate.Release();}
 }
 internal async Task Answer(DesktopTab tab,string thread,QueuedQuestion question,int choice,string text,CancellationToken ct,bool statusOnly=false){
  if(!statusOnly&&!tab.CanSubmitRequest(thread,question))throw new IOException("요청 원본을 다시 확인해 주세요. 작성한 답변은 유지됩니다.");
  if(question.id.Length>0){
   var identity=(thread,question.id);
   bool pending=tab.RequestSubmissions.TryGetValue(identity,out var receipt);
   if(statusOnly&&!pending)throw new IOException("조회할 전송이 없습니다.");
   if(!pending){
    var next=new PendingRequest(thread,question,Guid.NewGuid().ToString(),Sending:true);
    receipt=tab.RequestSubmissions.GetOrAdd(identity,next);
    pending=!ReferenceEquals(next,receipt);
   }
   try{
    string nonce=receipt!.SubmissionId;
    void ForgetReceipt()=>tab.RequestSubmissions.TryRemove(new KeyValuePair<(string,string),PendingRequest>(identity,receipt));
    var command=pending?JsonSerializer.SerializeToElement(new{op="requestStatus",request=nonce,id=tab.Id}):JsonSerializer.SerializeToElement(new{op="notificationInput",request=nonce,id=tab.Id,kind="request",thread,requestKey=question.id,requestTurn=question.turn,question=question.title,choices=question.options.Length>0?question.options.Append("직접 입력").ToArray():question.options,choice,text});
    JsonElement result;
    try{result=await RequestClient.Send(command,ct);}catch(RequestNotSentException)when(!pending){ForgetReceipt();throw;}catch(Exception e)when(e is IOException or TimeoutException or OperationCanceledException){throw new RequestPendingException("전송 결과를 확인하고 있습니다. "+e.Message);}
    if(result.Bool("ok")&&result.Str("delivery")=="Accepted"){ForgetReceipt();return;}
    if(result.Bool("requestEnded")){
     tab.EndRequest(thread,question);
     throw new IOException("원본에서 종료된 요청입니다. 답변 접수는 확인되지 않았습니다.");
    }
    if(result.Str("delivery")=="Rejected"){ForgetReceipt();throw new IOException(result.Str("message"));}
    if(result.Str("submissionId") is {Length:>0} canonical)tab.RequestSubmissions.TryUpdate(identity,new(thread,question,canonical),receipt!);
    throw new RequestPendingException(result.Str("message"));
   }finally{
    // Do not change a newer click or a receipt already replaced by its canonical ID.
    if(!pending)tab.RequestSubmissions.TryUpdate(identity,receipt! with{Sending=false},receipt!);
   }
  }
  if(statusOnly)throw new RequestPendingException("대화 원본에서 요청 답변의 도착을 확인하고 있습니다.");
  using var lease=connections.Acquire(tab.Id,()=>new(tab.Target));
  await gate.WaitAsync(ct);try{
   var b=Require(lease.Value);
   if(!tab.Ready||tab.Original==null||tab.Original.id!=thread)throw new IOException("연결 또는 대화가 바뀌었습니다. 작성한 답변은 유지됩니다.");
   var current=b.Latest==null?null:NotificationInput.Parse(b.Latest.text);
   if(current==null||current.question!=question.title||!current.choices.SequenceEqual(question.options))throw new IOException("요청이 완료되거나 바뀌었습니다.");
   var choices=current.choices;bool followup=current.followup,questionKind=current.questionKind;
   try{await Result(b,JsonSerializer.SerializeToElement(new{op="notificationInput",request=Guid.NewGuid().ToString(),kind="request",thread,requestKey=question.id,question=question.title,choices,followup,questionKind,choice,text}),ct);}
   catch(Exception e)when(e is UnconfirmedConsoleInputException or TimeoutException or OperationCanceledException){throw new RequestPendingException("요청 답변의 도착을 확인하지 못했습니다. 작성한 답변은 유지했습니다.");}
   throw new RequestPendingException("터미널에 답변을 전달했습니다. 대화 원본에서 도착을 확인하고 있습니다.");
  }finally{gate.Release();}
 }
 internal async Task Key(DesktopTab tab,string key,bool ctrl=false){using var lease=connections.Acquire(tab.Id,()=>new(tab.Target));await gate.WaitAsync();try{Require(lease.Value).Send(JsonSerializer.SerializeToElement(new{op="key",key,ctrl}));}finally{gate.Release();}}
 static ConsoleBridge Require(ConsoleBridge bridge)=>bridge.Target.Valid&&!bridge.Closed?bridge:throw new IOException("선택한 터미널의 연결이 바뀌었습니다.");
 static async Task Result(ConsoleBridge b,JsonElement cmd,CancellationToken ct){var result=await b.Notification(cmd,ct,TimeSpan.FromSeconds(LocalImageTarget.DeliverySeconds));if(!result.Bool("ok"))throw new IOException(result.Str("message"));}
 static async Task<string[]> Attach(ConsoleBridge b,string thread,string[] attachments,string text,CancellationToken ct){
  if(attachments.Length>4)throw new IOException("사진과 파일은 합쳐서 4개까지 첨부하세요.");
  Directory.CreateDirectory(DesktopPaths.AttachmentDirectory);
  var images=new List<string>();var files=new List<FileUploads.Attachment>();
  var staged=new List<string>();
  try{
   foreach(var source in attachments){
    ct.ThrowIfCancellationRequested();var info=new FileInfo(source);if(!info.Exists||info.Length>32*1024*1024)throw new IOException("첨부 파일을 확인하세요. 파일당 최대 32MB입니다.");
    bool image=new[]{".png",".jpg",".jpeg",".webp",".bmp",".gif"}.Contains(info.Extension.ToLowerInvariant());
    string dest=Path.Combine(DesktopPaths.AttachmentDirectory,Guid.NewGuid().ToString("N")+(image?".png":info.Extension));
    using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    staged.Add(dest);
    if(image){if(info.Length>8*1024*1024)throw new IOException("사진은 8MB 이하로 첨부하세요.");using var bitmap=System.Drawing.Image.FromFile(source);if((long)bitmap.Width*bitmap.Height>40000000)throw new IOException("사진의 해상도가 너무 큽니다.");bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);images.Add(dest);}
    else{using var input=File.OpenRead(source);input.CopyTo(output);files.Add(new(dest,FileUploads.SafeName(info.Name)));}
   }
  }catch{
   foreach(string path in staged)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
   throw;
  }
  string request=Guid.NewGuid().ToString();
  if(thread.StartsWith("remote:",StringComparison.Ordinal)){
   var upload=await Task.Run(()=>RemoteImages.Transfer(b,thread,images.ToArray(),text,ct,files.ToArray()),ct);
   await Result(b,JsonSerializer.SerializeToElement(new{op="remoteImageInput",request,upload,text,thread}),ct);
   return upload.ImagePaths;
  }else await Result(b,JsonSerializer.SerializeToElement(new{op="imageInput",request,paths=images,files,text,thread}),ct);
  return images.ToArray();
 }
 public void Dispose(){connections.Dispose();background.Dispose();RemoteCodexFeed.Stop();}
}
