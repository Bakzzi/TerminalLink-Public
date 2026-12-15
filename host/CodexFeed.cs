using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace TerminalLink;
internal record ConversationMessage(string role,string phase,string text,long sequence=0);
internal record QueuedQuestion(string id,string title,string[] options,string turn=""){
 internal long LocalStart {get;init;}
 internal long RemoteStart {get;init;}
 internal string RemoteTurn {get;init;}="";
}
internal record WeeklyUsage(double usedPercent,long resetsAt,long observedAt);
internal record CodexModel(string slug,string[] efforts);
internal record CodexCatalog(string key,CodexModel[] models){
 internal long since {get;init;}
 internal string lastKnown {get;init;}=key;
}
internal record Conversation(string id,ConversationMessage[] messages,bool earlierOmitted,QueuedQuestion[]? requests=null,string source="record",bool readOnly=false,string readState="ready",string readError="",WeeklyUsage? weeklyUsage=null,string model="",string reasoningEffort=""){
 // Never serialize the private grouping key or the model catalog with chat history.
 internal WeeklyUsage? PrimaryUsage {get;init;}
 internal CodexCatalog? RemoteCatalog {get;init;}
 internal VerifiedRecordReader.RequestCursor? LocalCursor {get;init;}
}
internal sealed class CodexFeed {
 string? path,boundThread;long nextFind;Conversation? latest;
 VerifiedRecordReader? verified;
 readonly DirectDiscovery discovery=new();
 string discoveryPeers="";
 Guid? discoveryHint;
 readonly List<QueuedQuestion> questions=new();
 readonly Dictionary<string,string> questionTurns=new(StringComparer.Ordinal);string activeTurn="";
 long offset,sequence;readonly MemoryStream partial=new();readonly List<ConversationMessage> history=new();string threadId="";
 bool skippingLine;
 WeeklyUsage? weeklyUsage,primaryUsage;
 string model="",reasoningEffort="";
 internal Conversation? Read(int[] peers,string expectedThread=""){
  // Console agents also attach to this console and read rollout files. Only the
  // actual Codex process may establish ownership of a conversation.
  var processes=new Dictionary<int,long>();
  foreach(int pid in peers)try{
   using var process=Process.GetProcessById(pid);
   if(!process.HasExited&&process.ProcessName.Equals("codex",StringComparison.OrdinalIgnoreCase))processes[pid]=process.StartTime.ToUniversalTime().Ticks;
  }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
  string peerKey=string.Join(",",processes.OrderBy(p=>p.Key).Select(p=>p.Key+":"+p.Value));
  Guid? hint=Guid.TryParse(expectedThread,out var id)?id:null;
  if(peerKey!=discoveryPeers||hint!=discoveryHint){discoveryPeers=peerKey;discoveryHint=hint;ClearBinding();}
  if(processes.Count==0)return null;
  long now=Environment.TickCount64;
  if(now>=nextFind){
   var owners=processes.Keys.ToHashSet();
   // /resume can move the live rollout while the PID and its start time stay the same.
   if(path!=null&&!Owners(path).Any(owners.Contains))ClearBinding();
   if(path==null){
    var snapshot=CodexPaths.Rollouts.Read();
    var found=discovery.Find(snapshot,hint,owners,InteractiveThread,QueryOwners);
    if(found is {} binding){path=binding.Path;boundThread=binding.Thread;}
    else if(hint is {} requested&&!snapshot.ByThread.ContainsKey(requested))CodexPaths.Rollouts.ReconcileHint();
   }
   nextFind=now+(path!=null?2000:discovery.Complete&&hint==null?5000:1000);
  }
  if(path==null)return null;
  verified??=new();
  try{
   var value=verified.Read(path);
   if(value?.id!=boundThread){ClearBinding();return null;}
   return value;
  }
  catch(IOException){return null;}
  catch(UnauthorizedAccessException){return null;}
 }
 // Direct TUI ownership can move on /resume before the next discovery poll.
 internal bool OwnsAttachment(int pid,string thread){
  if(path==null||verified==null||!Owners(path).Contains(pid))return false;
  try{return verified.Read(path)?.id==thread;}
  catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
 }
 void ClearBinding(){path=boundThread=null;verified=null;discovery.Reset();nextFind=0;}
 static string? InteractiveThread(string path){
  using var input=Open(path);using var document=JsonDocument.Parse(input.ReadLine()??"{}");var meta=document.RootElement;
  if(meta.ValueKind!=JsonValueKind.Object||meta.Str("type")!="session_meta"||!meta.TryGetProperty("payload",out var payload)||payload.ValueKind!=JsonValueKind.Object)
   throw new IOException("대화 원본의 헤더를 읽지 못했습니다.");
  if(!InteractiveOrigin(payload))return null;
  string id=payload.Str("id");
  if(id.Length==0||CodexPathIndex.Thread(path) is Guid fileId&&(!Guid.TryParse(id,out var parsed)||parsed!=fileId))
   throw new IOException("대화 원본의 신원을 확인하지 못했습니다.");
  return id;
 }
 // Origin labels describe record creation, not its current terminal owner. A
 // resumed/current codex-tui record may retain the vscode label. Callers still
 // require the live CLI/daemon writer and unique console evidence before use.
 internal static bool InteractiveOrigin(JsonElement payload)=>payload.Str("source")=="cli"||payload.Str("source")=="vscode"&&payload.Str("originator")=="codex-tui";
 static StreamReader Open(string file)=>new(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete),Encoding.UTF8);
 void Reset(){offset=0;sequence=0;partial.SetLength(0);skippingLine=false;history.Clear();questions.Clear();questionTurns.Clear();activeTurn="";threadId="";latest=null;weeklyUsage=primaryUsage=null;model=reasoningEffort="";}
 internal Conversation? Snapshot=>latest;
 internal void ReadAdded(string file){
  using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  ReadAdded(input);
 }
 internal void ReadAdded(FileStream input,long? through=null){
  long limit=through??input.Length;
  if(limit<offset)Reset();
  if(offset==limit&&latest!=null)return;
  input.Position=offset;var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(65536);bool changed=false;
  try{
  while(offset<limit){
   int length=input.Read(buffer,0,(int)Math.Min(buffer.Length,limit-offset));
   if(length==0)throw new EndOfStreamException("대화 기록을 읽는 동안 파일이 줄었습니다.");
   offset+=length;int start=0;
   while(start<length){
    int end=buffer.AsSpan(start,length-start).IndexOf((byte)'\n');
    var segment=buffer.AsMemory(start,end<0?length-start:end);
    if(!skippingLine&&partial.Length==0)skippingLine=CanSkipPrefix(segment.Span);
    else if(!skippingLine&&partial.Length<256&&segment.Length>0)
     skippingLine=SkipJoinedPrefix(partial.GetBuffer().AsSpan(0,(int)partial.Length),segment.Span);
    if(!skippingLine){
     long lineStart=offset-length+start-partial.Length;
     if(end<0||partial.Length!=0)partial.Write(segment.Span);
     if(end>=0)changed|=AddRecord(partial.Length==0?segment:partial.GetBuffer().AsMemory(0,checked((int)partial.Length)),lineStart);
    }
    if(end<0)break;
    skippingLine=false;
    partial.SetLength(0);start+=end+1;
   }
  }
  }finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer,clearArray:true);}
  if(changed||latest==null)Publish();
 }
 // Codex writes the outer discriminator before payload, and puts the payload
 // discriminator first for these events. Older layouts use the normal parser.
 // Recognized tool records can be many megabytes and never provide chat content.
 static bool SkipJoinedPrefix(ReadOnlySpan<byte> previous,ReadOnlySpan<byte> segment){
  // A discriminator split across two reads must not retain a multi-MB tool row.
  Span<byte> prefix=stackalloc byte[256];
  previous.CopyTo(prefix);
  int take=Math.Min(segment.Length,prefix.Length-previous.Length);
  segment[..take].CopyTo(prefix[previous.Length..]);
  return CanSkipPrefix(prefix[..(previous.Length+take)]);
 }
 internal static bool CanSkipPrefix(ReadOnlySpan<byte> data){
  try{
   var json=new Utf8JsonReader(data,isFinalBlock:false,state:default);
   if(!json.Read()||json.TokenType!=JsonTokenType.StartObject||!json.Read()||json.TokenType!=JsonTokenType.PropertyName)return false;
   if(json.ValueTextEquals("timestamp"u8)){
    if(!json.Read()||json.TokenType!=JsonTokenType.String||!json.Read()||json.TokenType!=JsonTokenType.PropertyName)return false;
   }
   // New CLI rollouts insert an ordinal before the outer discriminator.
   // Unrecognized layouts always fall back to the full record parser.
   if(json.ValueTextEquals("ordinal"u8)){
    if(!json.Read()||json.TokenType!=JsonTokenType.Number||!json.TryGetUInt64(out _)||
       !json.Read()||json.TokenType!=JsonTokenType.PropertyName)return false;
   }
   if(!json.ValueTextEquals("type"u8)||!json.Read()||json.TokenType!=JsonTokenType.String)return false;
   bool item=json.ValueTextEquals("response_item"u8),evt=json.ValueTextEquals("event_msg"u8);
    if(!item&&!evt)return json.ValueTextEquals("compacted"u8);
   if(!json.Read()||json.TokenType!=JsonTokenType.PropertyName||!json.ValueTextEquals("payload"u8)||
    !json.Read()||json.TokenType!=JsonTokenType.StartObject||!json.Read()||json.TokenType!=JsonTokenType.PropertyName||
    !json.ValueTextEquals("type"u8)||!json.Read()||json.TokenType!=JsonTokenType.String)return false;
   if(item)return json.ValueTextEquals("function_call"u8)||json.ValueTextEquals("function_call_output"u8)||
    json.ValueTextEquals("custom_tool_call"u8)||json.ValueTextEquals("custom_tool_call_output"u8)||json.ValueTextEquals("reasoning"u8);
   return json.ValueTextEquals("exec_command_end"u8)||json.ValueTextEquals("agent_reasoning"u8)||json.ValueTextEquals("mcp_tool_call_end"u8);
  }catch(JsonException){return false;}
 }
 void RemoveQuestions(Func<QueuedQuestion,bool> remove){
  foreach(var q in questions.Where(remove).ToArray()){questions.Remove(q);questionTurns.Remove(q.id);}
 }
 internal void RetireQuestionsForUserMessage(string text){
  if(NativeRequestReceipt.ReadEnvelope(text) is {} receipts){
   foreach(var receipt in receipts)RemoveQuestions(q=>q.id==receipt.Id&&NativeRequestReceipt.SameQuestion(q.title,receipt.Question));
   return;
  }
  string normalized=text.Replace("\r\n","\n");
  int before=questions.Count;
  RemoveQuestions(q=>normalized.StartsWith("> "+q.title.Replace("\r\n","\n")+"\n",StringComparison.Ordinal));
  if(questions.Count!=before)return; // A legacy answer resolves only its question.
  // Ordinary accepted input replaces the queued follow-ups, including a steer
  // inside the SAME active turn. Waiting for task_complete leaves stale request
  // banners until the eventual final answer. This is original-record evidence,
  // never a send attempt, empty terminal frame, title animation or read failure.
  RemoveQuestions(_=>true);
 }
 internal void Publish(){
  var messages=latest?.messages.Length==history.Count?latest.messages:history.ToArray();
  latest=new(threadId,messages,false,questions.ToArray(),weeklyUsage:weeklyUsage,model:model,reasoningEffort:reasoningEffort){PrimaryUsage=primaryUsage};
 }
 internal void RestoreRequestTurn(string turn){
  if(latest!=null||history.Count!=0||questions.Count!=0)throw new InvalidOperationException();
  activeTurn=turn;
 }
 internal void ResumeLocalRequest(string thread,long position,string turn){
  RestoreRequestTurn(turn);threadId=thread;offset=position;
 }
 internal bool AddRecord(ReadOnlyMemory<byte> data,long localStart=0){
  try{using var doc=JsonDocument.Parse(data);var item=doc.RootElement;
   if(item.ValueKind!=JsonValueKind.Object||!item.TryGetProperty("payload",out var payload)||payload.ValueKind!=JsonValueKind.Object)return false;
   if(item.Str("type")=="session_meta"){threadId=payload.Str("id");return true;}
    if(item.Str("type")=="turn_context"){
     string next=payload.Str("model");
     if(next.Length is <1 or >96||!char.IsAsciiLetterOrDigit(next[0])||
        !next.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or ':' or '/' or '-'))next="";
     // Both values describe one recorded turn. Never reuse effort from a previous turn.
     string effort=payload.Str("effort");
     if(next.Length==0||effort is not ("none" or "minimal" or "low" or "medium" or "high" or "xhigh" or "ultra" or "max" or "persistent"))effort="";
     if(next==model&&effort==reasoningEffort)return false;
     model=next;reasoningEffort=effort;return true;
    }
   if(item.Str("type")=="event_msg"&&payload.Str("type")=="token_count"&&
      payload.TryGetProperty("rate_limits",out var limits)&&limits.ValueKind==JsonValueKind.Object&&
      limits.Str("limit_id")=="codex"&&DateTimeOffset.TryParse(item.Str("timestamp"),out var observed)){
    long time=observed.ToUnixTimeSeconds();
    if(time<=0||time>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300)return false;
    bool changed=false;
    foreach(string field in new[]{"primary","secondary"}){
     if(!limits.TryGetProperty(field,out var w)||w.ValueKind!=JsonValueKind.Object||
        !w.TryGetProperty("window_minutes",out var minutes)||minutes.ValueKind!=JsonValueKind.Number||
        !minutes.TryGetInt32(out int n)||n is not (300 or 10080)||
        !w.TryGetProperty("used_percent",out var percent)||percent.ValueKind!=JsonValueKind.Number||
        !percent.TryGetDouble(out double used)||!(used>=0&&used<=100)||
        !w.TryGetProperty("resets_at",out var resets)||resets.ValueKind!=JsonValueKind.Number||
        !resets.TryGetInt64(out long reset)||reset<=time||reset>253402300799L)continue;
     ref var slot=ref (n==10080?ref weeklyUsage:ref primaryUsage);
     if(slot!=null&&(time<slot.observedAt||time==slot.observedAt&&reset==slot.resetsAt&&used<=slot.usedPercent))continue;
     slot=new(used,reset,time);
     changed=true;
    }
    return changed;
   }
   // Async questions belong to a turn. Plain user replies and skipped questions
   // may never produce a quoted response message, so also retire them at boundaries.
   if(item.Str("type")=="event_msg"&&payload.Str("type")=="task_started"){
    activeTurn=payload.Str("turn_id");
    if(activeTurn.Length==0)return false;
    int before=questions.Count;RemoveQuestions(q=>!questionTurns.TryGetValue(q.id,out var turn)||turn!=activeTurn);return before!=questions.Count;
   }
   if(item.Str("type")=="event_msg"&&payload.Str("type")=="task_complete"){
    string ended=payload.Str("turn_id");int before=questions.Count;
    RemoveQuestions(q=>ended.Length==0||!questionTurns.TryGetValue(q.id,out var turn)||turn==ended);
    if(ended==activeTurn)activeTurn="";return before!=questions.Count;
   }
   if(item.Str("type")=="event_msg"&&payload.Str("type")=="item_completed"&&payload.TryGetProperty("item",out var completed)&&completed.ValueKind==JsonValueKind.Object&&completed.Str("delivery")=="async"&&completed.TryGetProperty("questions",out var pending)&&pending.ValueKind==JsonValueKind.Array){
    long start=item.TryGetProperty("remoteStart",out var position)&&position.ValueKind==JsonValueKind.Number&&position.TryGetInt64(out var at)&&at>0?at:0;
    // Replay a whole overlapping queue, including earlier siblings already
    // answered in legacy quoted form, and restore the inherited turn ID.
    string priorTurn=activeTurn;
    if((start>0||localStart>0)&&questions.Count>0){start=questions[0].RemoteStart;localStart=questions[0].LocalStart;priorTurn=questions[0].RemoteTurn;}
    int i=0;foreach(var q in pending.EnumerateArray()){string id=completed.Str("id")+":"+(i++);if(q.ValueKind!=JsonValueKind.Object||questions.Any(x=>x.id==id))continue;var options=q.TryGetProperty("options",out var opts)&&opts.ValueKind==JsonValueKind.Array?opts.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??"").ToArray():Array.Empty<string>();string requestTurn=payload.Str("turn_id") is {Length:>0} turn?turn:activeTurn;questions.Add(new(id,q.Str("title"),options,requestTurn){LocalStart=localStart,RemoteStart=start,RemoteTurn=priorTurn});questionTurns[id]=requestTurn;}
    return true;
   }
   if(item.Str("type")!="response_item"||payload.Str("type")!="message")return false;
   string role=payload.Str("role"),phase=payload.Str("phase");
   if(role!="user"&&(role!="assistant"||phase is not ("commentary" or "final_answer" or "final")))return false;
   if(!payload.TryGetProperty("content",out var content)||content.ValueKind!=JsonValueKind.Array)return false;
   var parts=content.EnumerateArray().Where(c=>c.ValueKind==JsonValueKind.Object).ToArray();
   if(role=="user")parts=parts.Where((c,i)=>!(c.Str("type")=="input_text"&&((i+1<parts.Length&&parts[i+1].Str("type")=="input_image"&&c.Str("text").StartsWith("<image name=[Image #",StringComparison.Ordinal))||(i>0&&parts[i-1].Str("type")=="input_image"&&c.Str("text")=="</image>")))).ToArray();
   string text=string.Join("\n",parts.Where(c=>c.Str("type") is "input_text" or "output_text" or "text").Select(c=>c.Str("text")));
   if(string.IsNullOrWhiteSpace(text)){
    if(role=="user"&&parts.Any(p=>p.Str("type")=="input_image")){int before=questions.Count;RemoveQuestions(_=>true);return questions.Count!=before;}
    return false;
   }
   if(role=="user"&&(text.StartsWith("<environment_context>")||text.StartsWith("# AGENTS.md instructions")||text.StartsWith("<permissions instructions>")))return false;
   if(role=="user")RetireQuestionsForUserMessage(text);
   history.Add(new(role,phase,text,++sequence));return true;
  }catch(JsonException){return false;}
 }
 internal static Conversation Parse(string file){var feed=new CodexFeed();feed.ReadAdded(file);return feed.latest!;}
 [StructLayout(LayoutKind.Sequential)]struct UniqueProcess {internal uint Pid;internal System.Runtime.InteropServices.ComTypes.FILETIME Start;}
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct ProcessInfo {internal UniqueProcess Process;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]internal string Name;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]internal string Service;internal uint Type,Status,Session;[MarshalAs(UnmanagedType.Bool)]internal bool Restartable;}
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmStartSession(out uint handle,int flags,StringBuilder key);
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmRegisterResources(uint handle,uint fileCount,string[] files,uint appCount,UniqueProcess[]? apps,uint serviceCount,string[]? services);
 [DllImport("rstrtmgr.dll")]static extern int RmGetList(uint handle,out uint needed,ref uint count,[In,Out] ProcessInfo[]? info,out uint reasons);
 [DllImport("rstrtmgr.dll")]static extern int RmEndSession(uint handle);
 internal static int[]? FileOwners(string file)=>QueryOwners([file]);
 internal static int[] Owners(string file)=>FileOwners(file)??Array.Empty<int>();
 // A group can prove an owner is absent. A positive match must still come
 // from a single file, because the grouped result is the union of owners.
 internal static IEnumerable<string> FindOwned(string[] paths,HashSet<int> expected,Func<string[],int[]?>? query=null){
  return ProbeOwners(paths,expected,query).Paths;
 }
 internal static (string[] Paths,bool Complete) ProbeOwners(string[] paths,HashSet<int> expected,Func<string[],int[]?>? query=null){
  query??=QueryOwners;
  var matches=new List<string>();bool complete=true;
  foreach(var group in paths.Chunk(40))
   Check(group);
  return (matches.ToArray(),complete);
  void Check(string[] group){
   var found=query(group);
   if(found!=null&&!found.Any(expected.Contains))return;
   if(group.Length==1){if(found!=null)matches.Add(group[0]);else complete=false;return;}
   int middle=group.Length/2;
   Check(group[..middle]);
   Check(group[middle..]);
  }
 }
 static int[]? QueryOwners(string[] files){
  if(RmStartSession(out uint handle,0,new StringBuilder(33))!=0)return null;
  try{
   if(RmRegisterResources(handle,(uint)files.Length,files,0,null,0,null)!=0)return null;
   uint count=0;int error=RmGetList(handle,out uint needed,ref count,null,out _);
   if(error==0&&needed==0)return Array.Empty<int>();
   for(int attempt=0;attempt<4;attempt++){
    if(error!=234&&error!=0||needed>256)return null;
    var info=new ProcessInfo[needed];count=needed;
    error=RmGetList(handle,out needed,ref count,info,out _);
    if(error==0)return info.Take((int)count).Select(p=>(int)p.Process.Pid).ToArray();
    // Console readers can open/close the same file between the size and data calls.
    if(error!=234)return null;
   }
   return null;
  }finally{RmEndSession(handle);}
 }
}
