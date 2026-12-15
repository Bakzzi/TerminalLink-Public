using System.Text.Json;
using System.Text.RegularExpressions;
namespace TerminalLink;
// A separate, per-send native-TUI guard. Display readOnly never becomes generic write authority.
internal sealed class LocalImageTarget {
 internal const int PreparationMilliseconds=30000,MatchMilliseconds=7000,DeliverySeconds=60;
 readonly Func<ConsoleFrame,bool,bool> current;
 LocalImageTarget(Func<ConsoleFrame,bool,bool> current){this.current=current;}
 internal static bool Accepts(Conversation? value,string thread)=>Guid.TryParse(thread,out _)&&value is {source:"record",readState:"ready"}&&value.id==thread;
 // Notification replies retain their own original-record and transcript checks.
 internal static LocalImageTarget Connect(Func<ConsoleFrame> read,string thread)=>Connect(read,thread,f=>LocalDaemonFeed.Identity(f),
  LocalDaemonFeed.ShellActive,LocalDaemonFeed.Read,LocalDaemonFeed.CorroboratesPhoto,()=>LocalDaemonFeed.CatalogReady,
  ()=>Environment.TickCount64,()=>Thread.Sleep(100));
 internal static LocalImageTarget Connect(Func<ConsoleFrame> read,string thread,Func<ConsoleFrame,string> identify,
  Func<ConsoleFrame,bool> shell,Func<ConsoleFrame,Conversation?> lookup,Func<ConsoleFrame,string,bool> corroborate,
  Func<bool> ready,Func<long> now,Action wait,Func<ConsoleFrame,bool,bool>? validate=null){
  if(!Guid.TryParseExact(thread,"D",out _))throw new IOException("첨부를 보낼 대화를 확인할 수 없습니다.");
  var first=read();string identity=identify(first);
  if(identity.Length==0||shell(first))throw new IOException("첨부를 보낼 Codex 터미널을 확인할 수 없습니다.");
  bool Same(ConsoleFrame frame)=>identify(frame)==identity&&!shell(frame);
  long started=now(),readyAt=-1;
  do{
   var frame=read();
   if(!Same(frame))throw new IOException("Codex 터미널이 바뀌었습니다.");
   var value=lookup(frame);
   if(value is {readState:"ready"}&&!Accepts(value,thread))throw new IOException("첨부를 보낼 대화가 바뀌었습니다.");
   // The record and evidence can arrive on different polls. Retry observations
   // on the same click, never any paste or Enter, even after a partial write.
   if(Accepts(value,thread)&&corroborate(frame,thread)&&now()-started<PreparationMilliseconds)
    return new((f,writing)=>Same(f)&&(validate?.Invoke(f,writing)??Accepts(lookup(f),thread)));
   if(ready()){
    if(readyAt<0)readyAt=now();
    if(now()-readyAt>=MatchMilliseconds)throw new IOException("첨부를 보낼 대화를 확인하지 못했습니다. 첨부와 작성한 내용은 유지됩니다.");
   }
   wait();
  }while(now()-started<PreparationMilliseconds);
  throw new IOException("대화 준비가 지연되어 첨부 전송을 시작하지 못했습니다. 첨부와 작성한 내용은 유지됩니다.");
 }
 internal void Check(ConsoleFrame frame,bool writing=false){
  if(!current(frame,writing))throw new IOException("대화 또는 Codex 터미널이 바뀌어 첨부 전송을 중단했습니다.");
 }

 internal static LocalImageTarget Attachment(Func<ConsoleFrame> read,string thread){
  var direct=new CodexFeed();bool cli=false,indexed=false,tried=false;
  LocalDaemonFeed.Focused? focused=null;
  string daemon="",path="";
  string Identity(ConsoleFrame frame){
   var parts=frame.session.Split(':');
   if(parts.Length!=2||!int.TryParse(parts[0],out int pid)||!long.TryParse(parts[1],out long started)||!frame.peers.Contains(pid))return "";
   try{
    using var console=System.Diagnostics.Process.GetProcessById(pid);
    if(console.HasExited||console.StartTime.ToUniversalTime().Ticks!=started||NotificationInput.CodexPeers(frame).Length!=1)return "";
    return LocalDaemonFeed.Identity(frame);
   }catch(Exception e)when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return "";}
  }
  Conversation? Lookup(ConsoleFrame frame){
   var value=direct.Read(frame.peers,thread);
   cli=value!=null;
   if(value!=null)return value;
   if(!tried){
    tried=true;
    if(IndexedThread(frame.title)==thread)focused=LocalDaemonFeed.Focus(frame,thread);
   }
   return focused?.Original.conversation??LocalDaemonFeed.Read(frame);
  }
  bool OwnsDirect(ConsoleFrame frame)=>NotificationInput.CodexPeers(frame) is [var pid]&&direct.OwnsAttachment(pid,thread);
  bool Prove(ConsoleFrame frame,string id){
   if(cli)return OwnsDirect(frame);
   if(focused!=null)return IndexedThread(frame.title)==thread&&LocalDaemonFeed.StillFocused(focused,frame);
   if(!LocalDaemonFeed.CatalogReady||LocalDaemonFeed.AttachmentCatalog(id) is not {} catalog)return false;
   var target=catalog.candidates.Single(c=>c.conversation.id==id);
   if(!Evidence(frame,catalog,id,()=>LocalDaemonFeed.AttachmentLink(Identity(frame),catalog.daemon,target.conversation),
    ()=>IndexedThread(frame.title),out indexed))return false;
   daemon=catalog.daemon;path=target.path;return true;
  }
  bool Validate(ConsoleFrame frame,bool writing){
   if(cli)return !writing||OwnsDirect(frame);
   if(focused!=null)return !writing||IndexedThread(frame.title)==thread&&LocalDaemonFeed.StillFocused(focused,frame);
   if(!Accepts(LocalDaemonFeed.Read(frame),thread))return false;
   if(!writing)return true;
   var catalog=LocalDaemonFeed.AttachmentCatalog(thread);
   if(catalog?.daemon!=daemon||catalog.candidates.Single(c=>c.conversation.id==thread).path!=path)return false;
   return !indexed||IndexedThread(frame.title)==thread;
  }
  return Connect(()=>EvidenceFrame(read()),thread,Identity,Blocked,Lookup,Prove,()=>LocalDaemonFeed.CatalogReady,
   ()=>Environment.TickCount64,()=>Thread.Sleep(100),Validate);
 }
 internal static bool Blocked(ConsoleFrame frame)=>LocalDaemonFeed.ShellActive(frame)||
  Regex.IsMatch(frame.text,@"(?im)^\s*Side from main thread\b")||NotificationInput.Parse(frame.text)!=null||NotificationInput.Collapsed(frame.text)||
#if DESKTOP
  DesktopStartInput.Welcome(frame);
#else
  CodexStartInput.Welcome(frame);
#endif
 // Only normalize the active prompt for the legacy record matcher. A transcript
 // line, example or quoted » in the body is never promoted to a submitted question.
 internal static ConsoleFrame EvidenceFrame(ConsoleFrame frame){
  if(!frame.text.Contains('»'))return frame;
  var lines=frame.text.Split('\n');int y=frame.cursorY;
  if(y<0||y>=lines.Length||!lines[y].StartsWith("» ",StringComparison.Ordinal))return frame;
  lines[y]="›"+lines[y][1..];return frame with{text=string.Join("\n",lines)};
 }
 internal static bool Evidence(ConsoleFrame frame,LocalDaemonFeed.Catalog catalog,string thread,
  Func<bool> linked,Func<string?> indexedThread,out bool indexed){
  indexed=false;
  if(!catalog.available||Blocked(frame))return false;
  var targets=catalog.candidates.Where(c=>c.conversation.id==thread).Take(2).ToArray();
  if(targets.Length!=1||!Accepts(targets[0].conversation,thread)||!LocalDaemonFeed.Compatible(frame,targets[0].conversation))return false;
  if(LocalDaemonFeed.Match(frame,catalog.candidates) is {} match)return match.id==thread;
  if(linked()&&indexedThread()==thread&&LocalDaemonFeed.IndexedTurn(frame,catalog.candidates)?.id==thread){
   indexed=true;return true;
  }
  var questions=LocalDaemonFeed.AttachmentQuestions(frame);
  if(questions.any)return questions.exact&&catalog.candidates.Count(c=>LocalDaemonFeed.Compatible(frame,c.conversation))==1;
  // No transcript anchor: require a verified link for this exact console and
  // daemon, plus the native title uniquely identifying this thread across the
  // entire session index. Do not resolve a duplicate completed answer by title.
  if(targets[0].conversation.requests?.Length>0||!linked()||indexedThread()!=thread||
   catalog.candidates.Any(c=>CompletedAnswerEvidence.Match(frame,[c.conversation])!=null))return false;
  try{NotificationInput.EmptyMain(frame);}catch(IOException){return false;}
  indexed=true;return true;
 }
 static string? IndexedThread(string title){
  try{
   using var file=new FileStream(LocalDaemonFeed.AttachmentIndex,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
   if(file.Length>16*1024*1024)return null;
   using var reader=new StreamReader(file);
   return IndexedThread(title,reader);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
 }
 internal static string? IndexedThread(string title,TextReader reader){
  var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  while(reader.ReadLine() is string line){
   using var doc=JsonDocument.Parse(line);var row=doc.RootElement;
   if(row.ValueKind!=JsonValueKind.Object||!Guid.TryParseExact(row.Str("id"),"D",out _)||row.Str("thread_name") is not {Length:>0} name)return null;
   names[row.Str("id")]=name;
  }
  title=Regex.Replace(title.Trim(),@"^[\u2800-\u28ff]\s+","");
  int suffix=title.LastIndexOf(" | ",StringComparison.Ordinal);
  var ids=names.Where(pair=>title.Equals(pair.Value,StringComparison.OrdinalIgnoreCase)||
   suffix>0&&title[..suffix].Equals(pair.Value,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
  return ids.Length==1?ids[0].Key:null;
 }
}
