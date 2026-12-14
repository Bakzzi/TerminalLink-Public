using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;

// The command payload is a UI intent. Only a bare, recognized slash command
// may reach the composer. The installed CLI treats /model arguments as chat.
internal sealed class CodexCommandInput(Func<ConsoleFrame> read,Action<JsonElement,Action?> send) {
 readonly long deadline=Environment.TickCount64+7200;
 const string Stopped="Codex 선택 화면이 바뀌었습니다. 터미널에서 현재 선택을 확인하세요.";
 internal static string Slug(string value)=>value.Trim().Replace(' ','-').ToLowerInvariant();
 static string[] Tail(ConsoleFrame frame)=>frame.text[Math.Max(0,frame.text.Length-6000)..].TrimEnd().Split('\n');
 static bool Suggestion(ConsoleFrame frame,string token){
  string[] lines=frame.text.Split('\n');
  int y=frame.cursorY;
  if(y<1||y>=lines.Length)return false;
  string line=lines[y].TrimStart();
  if(line.Length<2||line[0] is not ('›' or '»')||line[1..].Trim()!=token)return false;
  for(int i=y-1;i>=Math.Max(0,y-14);i--){
   string above=lines[i].Trim();
   if(above.Length>0&&above[0] is '›' or '»')return above[1..].TrimStart().StartsWith(token+" ",StringComparison.Ordinal);
  }
  return false;
 }
 ConsoleFrame Await(Func<ConsoleFrame,bool> matches,string message){
  long end=Math.Min(deadline,Environment.TickCount64+2200);
  do{
   var frame=read();
   if(matches(frame))return frame;
   Thread.Sleep(40);
  }while(Environment.TickCount64<end);
  throw new IOException(message);
 }
 void Key(string key,Func<ConsoleFrame,bool> allowed){
  send(JsonSerializer.SerializeToElement(new{op="key",key}),()=>{
   if(Environment.TickCount64>=deadline||!allowed(read()))throw new IOException(Stopped);
  });
 }
 enum Page { Models, Efforts, Advanced }
 sealed record Option(int Index,string Name,bool Current,bool Highlight);
 sealed record Menu(Page Page,string Model,Option[] Rows,Option Selected,bool Session){
  internal int Position=>Array.IndexOf(Rows,Selected);
 }
 static readonly Regex Row=new(@"^\s*(?<mark>[›»])?\s*(?<number>\d{1,3})\.\s+(?<name>.+)$",RegexOptions.CultureInvariant);
 static readonly Regex Hint=new(@"^enter (?:select|apply|default)(?:\s*[·•]\s*(?<session>s session))?\s*[·•]\s*esc back$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
 static Menu? Parse(ConsoleFrame frame){
  var lines=Tail(frame);
  var hint=Hint.Match(lines[^1].Trim());
  if(!hint.Success)return null;
  int start=lines.Length-2;
  const string prefix="Select Reasoning Level for ";
  Page page;string model="";
  for(;;start--){
   if(start<0)return null;
   string line=lines[start].Trim();
   if(line=="Select Model and Effort"){page=Page.Models;break;}
   if(line=="Advanced Reasoning"){page=Page.Advanced;break;}
   if(line.StartsWith(prefix,StringComparison.Ordinal)){page=Page.Efforts;model=Slug(line[prefix.Length..]);break;}
  }
  var options=new List<Option>();
  for(int i=start+1;i<lines.Length-1;i++){
   var m=Row.Match(lines[i]);
   if(!m.Success)continue;
   string label=m.Groups["name"].Value.Trim().Split("  ",2,StringSplitOptions.None)[0];
   string name=Slug(label.Split(" (",StringSplitOptions.None)[0]);
   if(page!=Page.Models)name=name switch{
    "extra-high"=>"xhigh","more-reasoning…" or "more-reasoning..."=>"more",_=>name
   };
   options.Add(new(int.Parse(m.Groups["number"].Value),name,label.Contains("(current)",StringComparison.Ordinal),m.Groups["mark"].Success));
  }
  if(options.Count(o=>o.Highlight)!=1||options.DistinctBy(o=>o.Index).Count()!=options.Count)return null;
  return new(page,model,options.ToArray(),options.First(o=>o.Highlight),hint.Groups["session"].Success);
 }
 static bool At(ConsoleFrame frame,Menu expected)=>Parse(frame) is {} actual&&actual.Page==expected.Page&&
  actual.Model==expected.Model&&actual.Selected==expected.Selected&&actual.Session==expected.Session&&actual.Rows.SequenceEqual(expected.Rows);
 Menu Select(Menu menu,Func<Option,bool> match){
  var candidates=menu.Rows.Where(match).ToArray();
  if(candidates.Length!=1)throw new IOException("Codex 선택 목록에서 해당 항목을 찾지 못했습니다. 터미널에서 확인하세요.");
  var target=candidates[0];
  while(menu.Selected.Index!=target.Index){
   int direction=Math.Sign(Array.IndexOf(menu.Rows,target)-menu.Position);
   var next=menu.Rows[menu.Position+direction];
   Key(direction>0?"DOWN":"UP",f=>At(f,menu));
   var frame=Await(f=>Parse(f) is {} moved&&moved.Page==menu.Page&&moved.Model==menu.Model&&
    moved.Selected.Index==next.Index&&moved.Selected.Name==next.Name,Stopped);
   menu=Parse(frame)!;
   var same=menu.Rows.Where(match).ToArray();
   if(same.Length!=1||same[0].Index!=target.Index||same[0].Name!=target.Name)throw new IOException(Stopped);
   target=same[0];
  }
  return menu;
 }
 internal CodexSetting? Run(string command){
  if(command=="/help"){
   send(JsonSerializer.SerializeToElement(new{op="text",text="?",literalNewlines=true}),null);
   Await(f=>f.text.TrimEnd().EndsWith("? / esc close",StringComparison.Ordinal),"도움말이 열렸는지 터미널에서 확인하세요.");
   return null;
  }
  bool direct=command.StartsWith("/model ",StringComparison.Ordinal);
  string token=direct?"/model":command;
  send(JsonSerializer.SerializeToElement(new{op="text",text=token,literalNewlines=true}),null);
  Await(f=>Suggestion(f,token),"Codex 명령 목록을 확인하지 못해 실행하지 않았습니다. 터미널 입력칸을 확인하세요.");
  Key("ENTER",f=>Suggestion(f,token));
  if(token!="/model")return null;
  var models=Parse(Await(f=>Parse(f)?.Page==Page.Models,"모델 선택창을 확인하지 못했습니다. 터미널에서 확인하세요."))!;
  if(!direct)return null;
  string[] args=command[7..].Split(' ');
  string slug=args[0].StartsWith("--",StringComparison.Ordinal)?"":Slug(args[0]);
  string effort=args[^1].StartsWith("--reasoning=",StringComparison.Ordinal)?args[^1][12..]:"";
  models=Select(models,row=>slug.Length>0?row.Name==slug:row.Current);
  slug=models.Selected.Name;
  Key("ENTER",f=>At(f,models));
  var levels=Parse(Await(f=>Parse(f) is {Page:Page.Efforts} menu&&menu.Model==slug,Stopped))!;
  if(effort is "max" or "ultra" or "persistent"&&!levels.Rows.Any(r=>r.Name==effort)){
   levels=Select(levels,r=>r.Name=="more");
   Key("ENTER",f=>At(f,levels));
   levels=Parse(Await(f=>Parse(f)?.Page==Page.Advanced,Stopped))!;
  }
  if(effort.Length>0)levels=Select(levels,r=>r.Name==effort);
  effort=levels.Selected.Name;
  if(!levels.Session||!CodexControls.ValidEffort(effort))throw new IOException("현재 Codex에서 이 탭에만 적용할 수 없습니다. 터미널에서 선택하세요.");
  // 's' applies to this thread only. Enter would change future sessions too.
  Key("S",f=>At(f,levels));
  Await(f=>CodexControls.Applied(f,slug,effort),"설정 변경 결과를 아직 확인하지 못했습니다. 터미널에서 확인하세요.");
  return new(slug,effort,System.Diagnostics.Stopwatch.GetTimestamp());
 }
}
