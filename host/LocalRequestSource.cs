using System.Text.RegularExpressions;
namespace TerminalLink;

// Same private connector -> worker channel as the SSH request cursor.
// A cursor saves parsing work. It is not permission to write to a terminal.
internal static partial class LocalDaemonFeed {
 internal sealed record RequestStart(VerifiedRecordReader.RequestCursor Cursor,string Identity,string Daemon);
 internal static RequestStart? ForRequest(ConsoleFrame? frame,Conversation? chat,string thread,string item){
  if(frame==null||!LocalImageTarget.Accepts(chat,thread)||chat!.LocalCursor is not {} cursor||
     cursor.Thread!=thread||chat.requests?.Any(q=>q.id==item)!=true||ShellActive(frame))return null;
  var identity=Identity(frame);
  if(identity.Length==0)return null;
  if(!chat.readOnly)return new(cursor,identity,"");
  lock(gate){
   return BoundRequest(frame,chat,item,identity,catalog,bindings.GetValueOrDefault(identity),Saved);
  }
 }
 internal static RequestStart? BoundRequest(ConsoleFrame frame,Conversation chat,string item,string identity,
     Catalog snapshot,string? linked,LocalBindingStore saved){
  if(identity.Length==0||snapshot.daemon.Length==0||chat.LocalCursor is not {} cursor||
     cursor.Thread!=chat.id||chat.requests?.FirstOrDefault(q=>q.id==item) is not {} question||
     snapshot.candidates.Count(c=>c.conversation.id==chat.id)!=1||
     !snapshot.candidates.Any(c=>c.conversation.id==chat.id&&c.path==cursor.Path)||
     !Compatible(frame,chat))return null;
  // Read can restore a verified chat without populating bindings when the
  // catalog is partial or the selected device supplied only a compact frame.
  // Check the same protected link against this exact record, never another
  // thread, and never override a conflicting live binding.
  if((linked??saved.Restore(identity,snapshot.daemon,[chat])?.id)!=chat.id)return null;
  // The TUI shows words, not IDs. Refuse identical questions on a different live thread.
  string title=Normal(question.title);
  if(snapshot.candidates.Any(c=>c.conversation.id!=chat.id&&c.conversation.requests?.Any(q=>Normal(q.title)==title)==true))
   throw new IOException("같은 질문이 여러 개입니다. 터미널에서 선택하세요.");
  return new(cursor,identity,snapshot.daemon);
 }
 internal sealed class RequestSource(RequestStart start,string thread){
  readonly VerifiedRecordReader reader=new(start.Cursor);
  void RequireFrame(ConsoleFrame frame){
   if(start.Identity.Length==0||Identity(frame)!=start.Identity||ShellActive(frame)||
      Regex.IsMatch(frame.text,@"(?im)^\s*Side from main thread\b"))
    throw new IOException("Codex 터미널이 변경되었습니다.");
  }
  internal Conversation Current(Func<ConsoleFrame> read){
   var frame=read();RequireFrame(frame);
   string path=start.Cursor.Path;
   if(!Guid.TryParseExact(thread,"D",out var id)||start.Cursor.Thread!=thread||CodexPathIndex.Thread(path)!=id||
      !Path.GetFullPath(path).StartsWith(Path.Combine(home,"sessions")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
    throw new IOException("요청의 대화 원본 파일이 바뀌었습니다.");
   int owner;
   if(start.Daemon.Length>0){
    var daemon=Daemon();
    if(daemon==null||daemon.Value.key!=start.Daemon)throw new IOException("Codex 터미널이 변경되었습니다.");
    owner=daemon.Value.pid;
   }else if(NotificationInput.CodexPeers(frame) is [var cli])owner=cli;
   else throw new IOException("Codex 터미널이 변경되었습니다.");
   // A transient ownership query can fail while the writer is appending.
   // Retry only reads, never a keystroke. Check the writer lock as well as the rollout.
   for(int attempt=0;;attempt++){
    if(CodexFeed.Owners(path).Contains(owner)&&(start.Daemon.Length==0||
       CodexFeed.Owners(Path.Combine(home,"thread-writer-locks",thread+".lock")).Contains(owner)))break;
    if(attempt>=4)throw new IOException("이 대화의 기록을 작성 중인 Codex를 확인하지 못했습니다. 답변은 유지됩니다.");
    Thread.Sleep(100);RequireFrame(read());
   }
   var chat=reader.Read(path);
   RequireFrame(read());
   if(chat?.id!=thread||start.Daemon.Length>0&&Daemon()?.key!=start.Daemon)throw new IOException("알림의 대화가 변경되었습니다.");
   return chat;
  }
 }
}
