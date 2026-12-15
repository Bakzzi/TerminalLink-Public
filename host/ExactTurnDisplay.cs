using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;

// A short completed exchange cannot meet the ordinary length thresholds.
// Only a complete indexed turn from the live writer catalog can supply a display
// snapshot here. Never bind a writer, authorize input, or return terminal text.
internal static class ExactTurnDisplay {
 internal static LocalDaemonFeed.Candidate? Find(ConsoleFrame frame,LocalDaemonFeed.Candidate[] candidates,string index,bool catalogComplete=true){
  if(!TryTurn(frame,out string question,out string answer,out string? statusId))return null;
  var matches=candidates.Where(c=>(statusId==null||statusId.Equals(c.conversation.id,StringComparison.OrdinalIgnoreCase))&&
    Matches(c.conversation,question,answer)).Take(2).ToArray();
  if(matches.Length!=1||!LocalDaemonFeed.Compatible(frame,matches[0].conversation))return null;
  try{
   var names=ActiveViewportEvidence.ReadNames(index);
   string? id=ActiveViewportEvidence.UniqueIndexedThread(frame.title,names);
   if(id==null||!id.Equals(matches[0].conversation.id,StringComparison.OrdinalIgnoreCase))return null;
   // When another writer is still being indexed, require independent evidence
   // from the TUI itself, in addition to the title, full turn and live owner.
   if(!catalogComplete&&statusId==null&&!frame.text.Split('\n').Skip(frame.cursorY+1).Any(line=>
      line.TrimStart().StartsWith("GPT-",StringComparison.OrdinalIgnoreCase)&&
      line.Contains(" · "+names[id]+" · ",StringComparison.Ordinal)))return null;
   return matches[0];
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
 }

 static bool Matches(Conversation record,string question,string answer){
  if(!ConversationReader.IsOriginal(record)||record.source!="record"||record.requests?.Length>0||
     record.messages.LastOrDefault() is not {role:"assistant",phase:"final" or "final_answer"} final||
     record.messages.LastOrDefault(m=>m.role=="user") is not {} user)return false;
  return Normal(user.text)==question&&Normal(EvidenceInlineLinks.Render(final.text))==answer;
 }

 static string Normal(string s)=>Regex.Replace(s.Trim(),@"\s+"," ");
 static bool Marker(string s)=>s.StartsWith("› ")||s.StartsWith("• ")||s.StartsWith("◦ ")||s.StartsWith("✦ ")||s.StartsWith("✧ ");
 static bool TryTurn(ConsoleFrame frame,out string question,out string answer,out string? statusId){
  question=answer="";statusId=null;
  if(!ScreenConversation.Recognizes(frame)||LocalDaemonFeed.ShellActive(frame))return false;
  string[] lines=frame.text.Replace("\r","").Split('\n');
  int cursor=frame.cursorY;
  if(cursor<3||cursor>=lines.Length||!(lines[cursor].StartsWith("› ")||lines[cursor].StartsWith("» ")))return false;
  int end=cursor-1;
  while(end>=0&&string.IsNullOrWhiteSpace(lines[end]))end--;
  // The TUI can append /status reports below a completed turn. Their session
  // must agree with the record. Never include a status line in message text.
  int tail=end;
  while(end>=2&&!Regex.IsMatch(lines[end].Trim(),@"^(?:[─━]\s*)?Worked for\s+\d",RegexOptions.IgnoreCase)){
   if(Marker(lines[end])||lines[end].StartsWith("» "))return false;
   end--;
  }
  if(end<2)return false;
  int next=end+1;
  while(next<=tail){
   if(string.IsNullOrWhiteSpace(lines[next])){next++;continue;}
   if(lines[next++].Trim()!="/status")return false;
   while(next<=tail&&string.IsNullOrWhiteSpace(lines[next]))next++;
   if(next>tail||!lines[next++].TrimStart().StartsWith(">_ OpenAI Codex"))return false;
   bool found=false;
   while(next<=tail&&lines[next].Trim()!="/status"){
    string line=lines[next++].Trim();
    if(!line.StartsWith("Session:"))continue;
    if(!Guid.TryParse(line[8..].Trim(),out var id)||statusId!=null&&id.ToString()!=statusId)return false;
    statusId=id.ToString();found=true;
   }
   if(!found)return false;
  }
  int last=end-1;
  while(last>=0&&!Marker(lines[last]))last--;
  if(last<1||!lines[last].StartsWith("• "))return false;
  int first=last-1;
  while(first>=0&&!lines[first].StartsWith("› "))first--;
  if(first<0)return false;
  int limit=first+1;
  while(limit<last&&!Marker(lines[limit]))limit++;
  question=Normal(string.Join("\n",lines,first,limit-first)[2..]);
  answer=Normal(string.Join("\n",lines,last,end-last)[2..]);
  return question.Length>0&&answer.Length>0;
 }
}
