using System.Text.Json;
namespace TerminalLink;

internal static partial class LocalDaemonFeed {
 static bool FullFrame(ConsoleFrame frame){
#if DESKTOP
  // Desktop has no compact wire projection.
  return true;
#else
  return frame.complete;
#endif
 }
 // Foreground reads must not wait for every other open multi-GB transcript.
 // The title locates a candidate. Require the native footer, original question,
 // live process and both owned files before using it.
 internal static bool FocusEvidence(ConsoleFrame frame,Conversation original,string name){
  if(!FullFrame(frame)||!ConversationReader.IsOriginal(original)||original.source!="record"||
     System.Text.RegularExpressions.Regex.IsMatch(frame.text,@"(?im)^\s*Side from main thread\b")||
     name.Length==0||frame.cursorY<1||!ScreenConversation.Recognizes(frame)||ShellActive(frame)||
     !frame.text.Split('\n').Skip(frame.cursorY+1).Any(line=>
      line.TrimStart().StartsWith("GPT-",StringComparison.OrdinalIgnoreCase)&&
      line.Contains(" · "+name+" · ",StringComparison.Ordinal)))return false;
  var last=original.messages.LastOrDefault(m=>m.role=="user");
  return last!=null&&Anchors(frame).LastOrDefault() is {} anchor&&
    UserForms(last.text).Any(anchor.exact.Contains)&&Compatible(frame,original);
 }
 // A pinned question may be adjacent to folded tool output from the middle
 // of the turn. A recap after the completion line is UI, not another answer.
 static string Prose(string text)=>new(EvidenceInlineLinks.Render(text).Where(char.IsLetterOrDigit).ToArray());
 internal static string? FinalProof(ConsoleFrame frame){
  var rows=frame.text.Replace("\r","").Split('\n');int cursor=frame.cursorY;
  if(cursor<2||cursor>=rows.Length||!(rows[cursor].StartsWith("› ")||rows[cursor].StartsWith("» ")))return null;
  int end=Array.FindLastIndex(rows,cursor-1,cursor,line=>System.Text.RegularExpressions.Regex.IsMatch(line.Trim(),@"^(?:[─━]\s*)?Worked for\s+\d"));
  if(end<=0)return null;
  bool recap=false;
  for(int i=end+1;i<cursor;i++){
   if(string.IsNullOrWhiteSpace(rows[i]))continue;
   if(!recap&&rows[i].TrimStart().StartsWith("↳ Recap:",StringComparison.Ordinal)){recap=true;continue;}
   if(!recap||!rows[i].StartsWith("        ",StringComparison.Ordinal))return null;
  }
  int start=end-1;
  while(start>=0&&(rows[start].Length==0||char.IsWhiteSpace(rows[start][0])))start--;
  if(start<0||!rows[start].StartsWith("• ",StringComparison.Ordinal))return null;
  string proof=Prose(string.Join('\n',rows[start..end]));
  return proof.Length>=96?proof[..96]:null;
 }
 internal static Conversation? IndexedTurn(ConsoleFrame frame,Candidate[] candidates,IReadOnlyDictionary<string,string>? index=null){
  if(!FullFrame(frame)||frame.cursorY<1||candidates.Length==0||Anchors(frame).Length==0)return null;
  try{
   index??=ActiveViewportEvidence.ReadNames(AttachmentIndex);
   string? id=ActiveViewportEvidence.UniqueIndexedThread(frame.title,index);
   if(id==null||candidates.Where(c=>c.conversation.id==id).Take(2).ToArray() is not [var one]||
      !FocusEvidence(frame,one.conversation,index[id])||one.conversation.requests?.Length>0)return null;
   var latest=one.conversation.messages.Last(m=>m.role=="user");
   if(FinalProof(frame) is {} proof){
    bool SameFinal(Conversation c)=>c.messages.LastOrDefault() is {role:"assistant",phase:"final" or "final_answer"} final&&
     Prose(final.text).StartsWith(proof,StringComparison.Ordinal);
    return SameFinal(one.conversation)&&candidates.Count(c=>SameFinal(c.conversation))==1?one.conversation:null;
   }
   // While work is running, a fully visible distinctive question at the
   // very top may have a "+ N lines" marker from a previous tool underneath.
   string question=Normal(latest.text);
   if(question.Length<16||!frame.text.StartsWith("› ",StringComparison.Ordinal)||
     Normal(frame.text.Split('\n')[0][2..])!=question||
     !frame.text.Contains("esc to interrupt",StringComparison.OrdinalIgnoreCase))return null;
   return candidates.Count(c=>Compatible(frame,c.conversation))==1?one.conversation:null;
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
 }
 internal sealed record Focused(Candidate Original,string Owner,string Identity);
 internal static Focused? Focus(ConsoleFrame frame,string? expected=null){
  if(!FullFrame(frame)||ShellActive(frame)||!ScreenConversation.Recognizes(frame)||Daemon() is not {} daemon)return null;
  string identity=Identity(frame);if(identity.Length==0)return null;
  try{
   var names=ActiveViewportEvidence.ReadNames(AttachmentIndex);
   string? id=ActiveViewportEvidence.UniqueIndexedThread(frame.title,names);
   if(id==null||expected!=null&&id!=expected||!Guid.TryParseExact(id,"D",out var key))return null;
   lock(gate){
    if(catalog.daemon==daemon.key&&(catalog.available||expected!=null||catalog.candidates.Any(c=>c.conversation.id==id)))return null;
    if(expected!=null&&bindings.TryGetValue(identity,out var linked)&&linked!=id)return null;
   }
#if DESKTOP
   var paths=Directory.EnumerateFiles(Path.Combine(home,"sessions"),"rollout-*-"+id+".jsonl",SearchOption.AllDirectories).Take(2).ToArray();
#else
   var snapshot=CodexPaths.Rollouts.Read();
   if(!snapshot.Complete||!snapshot.ByThread.TryGetValue(key,out var paths))return null;
#endif
   if(paths.Length!=1)return null;
   var path=paths[0];string writer=Path.Combine(home,"thread-writer-locks",id+".lock");
   bool Owns()=>CodexFeed.Owners(writer).Contains(daemon.pid)&&CodexFeed.Owners(path).Contains(daemon.pid);
   if(!Owns())return null;
#if DESKTOP
   var original=ReadDesktopRecord(path,thread=>thread==id);
#else
   var owned=ReadOwnedRecords(paths,new(StringComparer.OrdinalIgnoreCase){id},p=>records.GetOrAdd(p,_=>new()).Read(p),out _);
   var original=owned.SingleOrDefault()?.conversation;
#endif
   if(original==null||!FocusEvidence(frame,original,names[id]))return null;
   var candidate=new Candidate(path,original);
   if((Match(frame,[candidate])??IndexedTurn(frame,[candidate],names))?.id!=id||!Owns()||Identity(frame)!=identity||Daemon()?.key!=daemon.key)return null;
   if(expected!=null){
    if(original.requests?.Length>0||Normal(original.messages.Last(m=>m.role=="user").text).Length<16)return null;
    // A cold input helper additionally needs continuity with a previous
    // complete discovery. The display path never creates that link.
    lock(gate)if(Saved.Restore(identity,daemon.key,[original])?.id!=id)return null;
   }
   return new(candidate,daemon.key,identity);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
 }
 internal static bool StillFocused(Focused selected,ConsoleFrame frame){
  var id=selected.Original.conversation.id;
  if(ShellActive(frame)||System.Text.RegularExpressions.Regex.IsMatch(frame.text,@"(?im)^\s*Side from main thread\b")||
   Daemon() is not {} daemon||daemon.key!=selected.Owner||Identity(frame)!=selected.Identity||
   !CodexFeed.Owners(Path.Combine(home,"thread-writer-locks",id+".lock")).Contains(daemon.pid))return false;
  var latest=ReloadVerified(selected.Original,selected.Owner);
  return latest!=null&&latest.conversation.requests?.Length is not >0&&
   Compatible(frame,latest.conversation)&&selected.Original.conversation.messages.LastOrDefault(m=>m.role=="user")==latest.conversation.messages.LastOrDefault(m=>m.role=="user");
 }
}
