using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace TerminalLink;
internal record ConversationMessage(string role,string phase,string text,long sequence=0);
internal record QueuedQuestion(string id,string title,string[] options,string turn="");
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
}
internal sealed class CodexFeed {
 string? path;long nextFind;Conversation? latest;
 VerifiedRecordReader? verified;
 readonly Dictionary<string,DateTime> inspected=new(StringComparer.OrdinalIgnoreCase);
 string discoveryPeers="";
 readonly List<QueuedQuestion> questions=new();
 readonly Dictionary<string,string> questionTurns=new(StringComparer.Ordinal);string activeTurn="";
 long offset,sequence;readonly MemoryStream partial=new();readonly List<ConversationMessage> history=new();string threadId="";
#if DESKTOP
 // Wrapper snapshots keep the array. A parser reset creates a new generation,
 // so only snapshots of an unchanged prefix qualify as incremental display.
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConversationMessage[],object> messageGenerations=new();
 object messageGeneration=new();
 internal static bool ExtendsMessages(ConversationMessage[] before,ConversationMessage[] after)=>
  ReferenceEquals(before,after)||before.Length<=after.Length&&before.Length>0&&
  messageGenerations.TryGetValue(before,out var old)&&messageGenerations.TryGetValue(after,out var current)&&ReferenceEquals(old,current);
#endif
 bool skippingLine;
 WeeklyUsage? weeklyUsage,primaryUsage;
 string model="",reasoningEffort="";
 static readonly string root=Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex","sessions"));
 internal Conversation? Read(int[] peers,string expectedThread=""){
  // Console agents also attach to this console and read rollout files. Only the
  // actual Codex process may establish ownership of a conversation.
  peers=peers.Where(p=>{try{using var process=Process.GetProcessById(p);return process.ProcessName.Equals("codex",StringComparison.OrdinalIgnoreCase);}catch{return false;}}).ToArray();

  string peerKey=string.Join(",",peers.Order());
  if(peerKey!=discoveryPeers){discoveryPeers=peerKey;inspected.Clear();nextFind=0;}
  if(Environment.TickCount64>=nextFind){
   nextFind=Environment.TickCount64+(path==null?1000:15000);
   if(path!=null&&!Owners(path).Any(peers.Contains)){path=null;verified=null;inspected.Clear();}
   if(path==null&&peers.Length>0&&Directory.Exists(root)){
    // Bound work per poll, not the age/rank of a discoverable conversation.
    // Revisit changed files and discover new files first; continue through older
    // unchanged records on later polls instead of restarting at the newest 40.
    bool hint=Guid.TryParse(expectedThread,out _);
    var files=Directory.EnumerateFiles(root,"rollout-*.jsonl",SearchOption.AllDirectories)
     .Select(p=>new FileInfo(p)).OrderByDescending(f=>hint&&f.Name.EndsWith("-"+expectedThread+".jsonl",StringComparison.OrdinalIgnoreCase))
     .ThenByDescending(f=>f.LastWriteTimeUtc).ToArray();
    // A temporary ownership miss must not blacklist the explicitly requested chat
    // for the entire retry window merely because its content has not changed.
    var pending=files.Where(f=>hint&&f.Name.EndsWith("-"+expectedThread+".jsonl",StringComparison.OrdinalIgnoreCase)||!inspected.TryGetValue(f.FullName,out var stamp)||stamp!=f.LastWriteTimeUtc).ToArray();
    if(pending.Length==0){inspected.Clear();pending=files;}
    var batch=pending.Take(40).ToArray();
    foreach(var file in batch)inspected[file.FullName]=file.LastWriteTimeUtc;
    foreach(string candidate in FindOwned(batch.Select(f=>f.FullName).ToArray(),peers.ToHashSet())){
     try{
      using var reader=Open(candidate);using var first=JsonDocument.Parse(reader.ReadLine()??"{}");var meta=first.RootElement;
      if(meta.Str("type")!="session_meta"||!meta.TryGetProperty("payload",out var payload)||!InteractiveOrigin(payload))continue;
      path=candidate;verified=null;inspected.Clear();break;
     }catch{}
    }
   }
  }
  if(path==null)return null;
  verified??=new();
  try{return verified.Read(path);}
  catch(IOException){return null;}
  catch(UnauthorizedAccessException){return null;}
 }
 // Direct TUI ownership can move on /resume before the next discovery poll.
 internal bool OwnsAttachment(int pid,string thread){
  if(path==null||verified==null||!Owners(path).Contains(pid))return false;
  try{return verified.Read(path)?.id==thread;}
  catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
 }
 // Origin labels describe record creation, not its current terminal owner. A
 // resumed/current codex-tui record may retain the vscode label. Callers still
 // require the live CLI/daemon writer and unique console evidence before use.
 internal static bool InteractiveOrigin(JsonElement payload)=>payload.Str("source")=="cli"||payload.Str("source")=="vscode"&&payload.Str("originator")=="codex-tui";
 static StreamReader Open(string file)=>new(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete),Encoding.UTF8);
 void Reset(){
  offset=0;sequence=0;partial.SetLength(0);skippingLine=false;history.Clear();questions.Clear();questionTurns.Clear();activeTurn="";threadId="";latest=null;weeklyUsage=primaryUsage=null;model=reasoningEffort="";
#if DESKTOP
  messageGeneration=new();
#endif
 }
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
     if(end<0||partial.Length!=0)partial.Write(segment.Span);
     if(end>=0)changed|=AddRecord(partial.Length==0?segment:partial.GetBuffer().AsMemory(0,checked((int)partial.Length)));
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
  const string start="<send_user_message_question_reply>",end="</send_user_message_question_reply>";
  string normalized=text.Replace("\r\n","\n"),trimmed=normalized.Trim();
  if(trimmed.StartsWith(start,StringComparison.Ordinal)&&trimmed.EndsWith(end,StringComparison.Ordinal)){
   try{
    using var doc=JsonDocument.Parse(trimmed[start.Length..^end.Length]);
    if(doc.RootElement.ValueKind!=JsonValueKind.Array)return;
    foreach(var reply in doc.RootElement.EnumerateArray()){
     if(reply.ValueKind!=JsonValueKind.Object||!reply.TryGetProperty("answer",out var answer)||answer.ValueKind!=JsonValueKind.String)continue;
     using var key=JsonDocument.Parse(reply.Str("questionItemId"));var id=key.RootElement;
     if(id.ValueKind!=JsonValueKind.Array||id.GetArrayLength()!=3||id[0].ValueKind!=JsonValueKind.String||id[0].GetString()!="request_user_input_async"||id[1].ValueKind!=JsonValueKind.String||id[2].ValueKind!=JsonValueKind.Number||!id[2].TryGetInt32(out int index)||index<0)continue;
     string requestId=id[1].GetString()+":"+index,title=Regex.Replace(reply.Str("question"),@"\s+"," ").Trim();
     // Some Codex reply surfaces flatten paragraph breaks into spaces. The
     // original call ID and question index must still match exactly.
     RemoveQuestions(q=>q.id==requestId&&Regex.Replace(q.title,@"\s+"," ").Trim()==title);
    }
   }catch(JsonException){}
   return;
  }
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
#if DESKTOP
  var messages=latest?.messages.Length==history.Count?latest.messages:history.ToArray();
  if(messages.Length>0)messageGenerations.TryAdd(messages,messageGeneration);
#else
  var messages=history.ToArray();
#endif
  latest=new(threadId,messages,false,questions.ToArray(),weeklyUsage:weeklyUsage,model:model,reasoningEffort:reasoningEffort){PrimaryUsage=primaryUsage};
 }
 internal bool AddRecord(ReadOnlyMemory<byte> data){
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
    int i=0;foreach(var q in pending.EnumerateArray()){string id=completed.Str("id")+":"+(i++);if(q.ValueKind!=JsonValueKind.Object||questions.Any(x=>x.id==id))continue;var options=q.TryGetProperty("options",out var opts)&&opts.ValueKind==JsonValueKind.Array?opts.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??"").ToArray():Array.Empty<string>();string requestTurn=payload.Str("turn_id") is {Length:>0} turn?turn:activeTurn;questions.Add(new(id,q.Str("title"),options,requestTurn));questionTurns[id]=requestTurn;}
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
  query??=QueryOwners;
  foreach(var group in paths.Chunk(40))
   foreach(var path in Check(group))yield return path;
  IEnumerable<string> Check(string[] group){
   if(group.Length==0)yield break;
   var found=query(group);
   if(found!=null&&!found.Any(expected.Contains))yield break;
   if(group.Length==1){if(found!=null)yield return group[0];yield break;}
   int middle=group.Length/2;
   foreach(var path in Check(group[..middle]))yield return path;
   foreach(var path in Check(group[middle..]))yield return path;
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
