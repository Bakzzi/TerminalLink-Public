using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;

// Display binding only. A busy viewport can contain only tool calls and the empty
// composer. Commands corroborate the existing record; they never become messages.
internal static class ActiveViewportEvidence {
 const int KeyLength=64, Required=3, TailBytes=4*1024*1024;
 static readonly Regex Executed=new(@"^• (?:Ran |Failed \(exit \d+\) )",RegexOptions.Compiled|RegexOptions.CultureInvariant);
 static readonly System.Collections.Concurrent.ConcurrentDictionary<string,long> nextCheck=new();

 internal static LocalDaemonFeed.Candidate? Find(ConsoleFrame frame,string identity,LocalDaemonFeed.Candidate[] candidates,string index,bool useIndependentQuestions=false){
  if(!ScreenConversation.Recognizes(frame)||frame.cursorY<=0)return null;
  string[] visible=VisibleCommands(frame);
  if(visible.Length<(useIndependentQuestions?2:Required))return null;
  long now=Environment.TickCount64;
  if(nextCheck.TryGetValue(identity,out long next)&&now<next)return null;
  nextCheck[identity]=now+3000;
  if(nextCheck.Count>128)foreach(var pair in nextCheck)if(pair.Value<now)nextCheck.TryRemove(pair.Key,out _);
  try{
   var candidate=TitleMatch(frame.title,candidates,ReadNames(index));
   if(candidate==null)return null;
   int required=visible.Length>=Required?Required:2;
   if(required==2&&LocalDaemonFeed.UniqueExactQuestions(frame,candidates)!=candidate)return null;
   return ContainsCommands(candidate.path,visible,required)?candidate:null;
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
 }

 internal static bool ContainsCommands(string path,string[] visible,int required=Required){
  if(visible.Length<required)return false;
  using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  long end=input.Length;int length=(int)Math.Min(end,TailBytes);
  input.Position=end-length;byte[] tail=new byte[length];input.ReadExactly(tail);
  return MatchingCommands(visible,tail,end>length,required);
 }

 internal static Dictionary<string,string> ReadNames(string index){
  using var stream=new FileStream(index,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  if(stream.Length>16*1024*1024)return new(StringComparer.OrdinalIgnoreCase);
  using var input=new StreamReader(stream,Encoding.UTF8);
  var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  while(input.ReadLine() is string line){
   try{
    using var doc=JsonDocument.Parse(line);var row=doc.RootElement;
    if(row.ValueKind==JsonValueKind.Object&&Guid.TryParse(row.Str("id"),out _)&&row.Str("thread_name") is {Length:>0} name)names[row.Str("id")]=name;
   }catch(JsonException){/* An incomplete index append is revisited next time. */}
  }
  return names;
 }

 internal static LocalDaemonFeed.Candidate? TitleMatch(string title,LocalDaemonFeed.Candidate[] candidates,IReadOnlyDictionary<string,string> names){
  var matches=candidates.Where(c=>names.TryGetValue(c.conversation.id,out var name)&&SameTitle(title,name)).Take(2).ToArray();
  return matches.Length==1?matches[0]:null;
 }

 internal static string? UniqueIndexedThread(string title,IReadOnlyDictionary<string,string> names){
  var ids=names.Where(kv=>SameTitle(title,kv.Value)).Take(2).Select(kv=>kv.Key).ToArray();
  return ids.Length==1?ids[0]:null;
 }

 static bool SameTitle(string title,string name){
  title=DesktopActivity.DisplayTitle(title.Trim(),true);
  int suffix=title.LastIndexOf(" | ",StringComparison.Ordinal);
  return title.Equals(name,StringComparison.OrdinalIgnoreCase)||suffix>0&&title.AsSpan(0,suffix).Equals(name,StringComparison.OrdinalIgnoreCase);
 }

 internal static string[] VisibleCommands(ConsoleFrame frame)=>frame.text.Split('\n').Take(frame.cursorY)
  .Where(line=>Executed.IsMatch(line)).Select(line=>LettersAndDigits(Executed.Replace(line,"")))
  .Where(command=>command.Length>=KeyLength).Select(command=>command[..KeyLength]).Distinct(StringComparer.Ordinal).TakeLast(12).ToArray();

 internal static bool MatchingCommands(string[] visible,ReadOnlyMemory<byte> data,bool clipped,int required=Required){
  if(visible.Length<required)return false;
  var matches=new int[visible.Length];int best=0,start=0;
  while(start<data.Length){
   int size=data.Span[start..].IndexOf((byte)'\n');if(size<0)break;
   bool skip=clipped&&start==0;var line=data.Slice(start,size);start+=size+1;
   if(skip||size>1024*1024||!line.Span.Contains((byte)'{')||
    line.Span.IndexOf("\"type\":\"custom_tool_call\""u8)<0&&line.Span.IndexOf("\"type\":\"function_call\""u8)<0)continue;
   try{
    using var doc=JsonDocument.Parse(line);var row=doc.RootElement;
    if(row.ValueKind!=JsonValueKind.Object||row.Str("type")!="response_item"||!row.TryGetProperty("payload",out var item)||item.ValueKind!=JsonValueKind.Object)continue;
    string command=item.Str("type") switch{
     "custom_tool_call" when item.Str("name")=="exec"=>item.Str("input"),
     "function_call" when item.Str("name")=="exec_command"=>item.Str("arguments"),
     _=>""
    };
    if(command.Length<KeyLength)continue;
    string evidence=LettersAndDigits(command);
    // Walk backward so one recorded tool call cannot satisfy several screen lines.
    for(int i=visible.Length-1;i>=0;i--){
     if(!evidence.Contains(visible[i],StringComparison.Ordinal))continue;
     int earlier=0;for(int j=0;j<i;j++)earlier=Math.Max(earlier,matches[j]);
     matches[i]=Math.Max(matches[i],earlier+1);best=Math.Max(best,matches[i]);
    }
    if(best>=required)return true;
   }catch(JsonException){/* Incomplete or unrelated records never supply evidence. */}
  }
  return false;
 }

 static string LettersAndDigits(string text){
  var value=new StringBuilder(text.Length);
  foreach(char ch in text)if(char.IsLetterOrDigit(ch))value.Append(char.ToLowerInvariant(ch));
  return value.ToString();
 }
}
