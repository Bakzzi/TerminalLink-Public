using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;
internal sealed record CodexPanel(string model,string effort,WeeklyUsage? weekly,WeeklyUsage? primary,CodexModel[] models);

// Only the native menu worker produces a receipt, after seeing the active prompt.
// Both processes use the same Windows performance counter for frame ordering.
internal sealed record CodexSetting(string model,string effort,long confirmedAt) {
 internal static CodexSetting? Read(JsonElement response){
  if(!response.Bool("ok")||!response.TryGetProperty("setting",out var item)||item.ValueKind!=JsonValueKind.Object)return null;
  var model=item.Str("model");var effort=item.Str("effort");
  return CodexControls.ValidModel(model)&&CodexControls.ValidEffort(effort)&&
   item.TryGetProperty("confirmedAt",out var at)&&at.TryGetInt64(out long stamp)&&stamp>0?new(model,effort,stamp):null;
 }
}

// Owned by one native tab. Never write a display choice to the original transcript.
internal sealed class ConfirmedModel {
 sealed record Entry(string Thread,string PreviousModel,string PreviousEffort,CodexSetting Choice);
 Entry? entry;
 internal void Confirm(string thread,Conversation? previous,CodexSetting choice){
  lock(this){
   if(entry is {} current&&current.Choice.confirmedAt>choice.confirmedAt)return;
   entry=new(thread,previous?.model??"",previous?.reasoningEffort??"",choice);
  }
 }
 internal CodexPanel Display(string thread,Conversation value,ConsoleFrame? frame,CodexPanel panel,bool live){
  lock(this){
   if(entry is not {} saved||saved.Thread!=thread)return panel;
   var choice=saved.Choice;
   if(frame!=null&&frame.SampledAt>choice.confirmedAt){
    if(live){
     // A later manual change is authoritative too. A partial redraw is not.
     choice=new(panel.model,panel.effort,frame.SampledAt);
     entry=saved with{Choice=choice};
    }else if(value.model.Length!=0&&CodexControls.ValidEffort(value.reasoningEffort)&&
       (value.model!=saved.PreviousModel||value.reasoningEffort!=saved.PreviousEffort)){
     // A later recorded turn can supply a new setting while the footer is hidden.
     entry=null;return panel;
    }
   }
   return panel with{model=choice.model,effort=choice.effort};
  }
 }
}

// Conversation snapshots stay immutable. Only quota samples, never the tab model,
// messages or command targets, are shared by the two Windows processes.
internal static class CodexControls {
 static readonly CodexCatalog Empty=new("",[]);
 static readonly object gate=new();
 static readonly Dictionary<string,Quota> quotas=new();
 static CodexCatalog local=Empty;
 static long nextCheck;
 static DateTime stamp;
 static int loading;
 internal static bool ValidModel(string name)=>Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,95}\z",RegexOptions.CultureInvariant);
 internal static bool ValidEffort(string s)=>s is "none" or "minimal" or "low" or "medium" or "high" or "xhigh" or "max" or "ultra" or "persistent";
 static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
 internal static CodexCatalog Catalog(JsonElement data,bool projected=false){
  if(data.ValueKind!=JsonValueKind.Object||!data.TryGetProperty("models",out var items)||items.ValueKind!=JsonValueKind.Array)return Empty;
  string key=data.Str("identity");
  // Only the fingerprint of the cache identity is used. No auth/token files.
  key=projected?(Regex.IsMatch(key,@"\A[0-9A-F]{64}\z")?key:""):key.Length is >0 and <=512?Hash(key):"";
  var list=new List<CodexModel>();
  foreach(var item in items.EnumerateArray()){
   if(item.ValueKind!=JsonValueKind.Object||(!projected&&item.Str("visibility")!="list"))continue;
   string slug=item.Str("slug");
   if(!ValidModel(slug)||list.Any(m=>m.slug==slug))continue;
   var efforts=new List<string>();
   if(item.TryGetProperty(projected?"efforts":"supported_reasoning_levels",out var levels)&&levels.ValueKind==JsonValueKind.Array)
    foreach(var level in levels.EnumerateArray()){
     string effort=projected&&level.ValueKind==JsonValueKind.String?level.GetString()??"":!projected&&level.ValueKind==JsonValueKind.Object?level.Str("effort"):"";
     if(ValidEffort(effort)&&!efforts.Contains(effort))efforts.Add(effort);
    }
   list.Add(new(slug,efforts.ToArray()));
   if(list.Count>=128)break;
  }
  return new(key,list.ToArray());
 }
 // A cache can briefly be empty during an account change. Do not seed
 // the new account with samples that predate the change.
 internal static CodexCatalog Transition(CodexCatalog? previous,CodexCatalog next){
  if(previous==null||previous.lastKnown.Length==0)return next;
  if(next.key.Length==0)return next with{lastKnown=previous.lastKnown,since=previous.since};
  return next with{since=next.key==previous.lastKnown?previous.since:DateTimeOffset.UtcNow.ToUnixTimeSeconds()};
 }
 static void SetLocal(CodexCatalog next)=>Volatile.Write(ref local,Transition(Volatile.Read(ref local),next));
 static void RefreshLocal(){
  try{
   string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex","models_cache.json");
   var info=new FileInfo(file);
   if(!info.Exists||info.Length is <=0 or >16777216||(info.Attributes&FileAttributes.ReparsePoint)!=0){stamp=default;SetLocal(Empty);return;}
   if(stamp==info.LastWriteTimeUtc)return;
   using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
   using var doc=JsonDocument.Parse(input);
   var catalog=Catalog(doc.RootElement);
   SetLocal(catalog);
   stamp=info.LastWriteTimeUtc;
  }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){
   stamp=default;SetLocal(Empty);
  }finally{Volatile.Write(ref loading,0);}
 }
 static readonly bool isolated=Environment.GetCommandLineArgs().Skip(1).Any(s=>s.StartsWith("--demo",StringComparison.Ordinal)||s.EndsWith("-check",StringComparison.Ordinal)||s is "--self-test" or "--public-checks");
 static CodexCatalog Profile(Conversation value){
  if(value.source=="remote"||value.id.StartsWith("remote:",StringComparison.Ordinal))return value.RemoteCatalog??Empty;
  if(isolated||value.source is not ("record" or "start"))return Empty;
  Warm();
  return Volatile.Read(ref local);
 }
 internal static void Warm(){
  if(isolated)return;
  long now=Environment.TickCount64;
  if(now>=Volatile.Read(ref nextCheck)&&Interlocked.Exchange(ref loading,1)==0){
   Volatile.Write(ref nextCheck,now+3000);
   _=Task.Run(RefreshLocal);
  }
 }
 internal static bool Valid(WeeklyUsage? u,long now)=>u is {usedPercent:>=0 and <=100,observedAt:>0,resetsAt:<=253402300799L}&&
  u.observedAt<=now+300&&u.resetsAt>now&&u.resetsAt>u.observedAt;
 internal static WeeklyUsage? Newer(WeeklyUsage? a,WeeklyUsage? b,long now){
  if(!Valid(a,now))return Valid(b,now)?b:null;
  if(!Valid(b,now))return a;
  if(a!.observedAt!=b!.observedAt)return a.observedAt>b.observedAt?a:b;
  return a.usedPercent>=b.usedPercent?a:b;
 }

 // Live, session-local, nonpersistent channel. Stores only the two validated
 // percentages and their timestamps. Quota data never authorizes terminal input.
 sealed class Quota:IDisposable {
  MemoryMappedFile? mapping;MemoryMappedViewAccessor? view;Mutex? mutex;
  internal WeeklyUsage? weekly,primary;
  internal long touched,nextRead;
  internal Quota(string key){
   try{
    string name=@"Local\TerminalLink.Quota.v1."+key;
    mutex=new(false,name+".mutex");
    mapping=MemoryMappedFile.CreateOrOpen(name,48);
    view=mapping.CreateViewAccessor(0,48);
   }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException or ArgumentException){Dispose();}
  }
  public void Dispose(){view?.Dispose();view=null;mapping?.Dispose();mutex?.Dispose();mutex=null;}
  void Merge(int offset,ref WeeklyUsage? value,long now){
   var shared=new WeeklyUsage(view!.ReadDouble(offset),view.ReadInt64(offset+8),view.ReadInt64(offset+16));
   value=Newer(value,shared,now);
   if(value==null||value==shared)return;
   view.Write(offset+16,0L);view.Write(offset,value.usedPercent);view.Write(offset+8,value.resetsAt);view.Write(offset+16,value.observedAt);
  }
  internal void Update(WeeklyUsage? week,WeeklyUsage? shortWindow,long now){
   touched=Environment.TickCount64;
   var w=Newer(weekly,week,now);var p=Newer(primary,shortWindow,now);
   bool changed=w!=weekly||p!=primary;
   weekly=w;primary=p;
   if(view==null||mutex==null||!changed&&touched<nextRead)return;
   bool held=false;
   try{
    try{held=mutex.WaitOne(0);}catch(AbandonedMutexException){held=true;}
    if(!held)return;
    Merge(0,ref weekly,now);Merge(24,ref primary,now);nextRead=touched+400;
   }catch(IOException){}finally{if(held)mutex.ReleaseMutex();}
  }
 }
 static (WeeklyUsage? week,WeeklyUsage? primary) Usage(Conversation value,CodexCatalog profile){
  long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  var week=Newer(null,value.weeklyUsage,now);
  var primary=Newer(null,value.PrimaryUsage,now);
  if(profile.key.Length==0||value.source is not ("record" or "remote" or "start"))return (week,primary);
  if(week?.observedAt<profile.since)week=null;
  if(primary?.observedAt<profile.since)primary=null;
  lock(gate){
   if(!quotas.TryGetValue(profile.key,out var quota)){
    if(quotas.Count>=32){var oldest=quotas.MinBy(p=>p.Value.touched);quotas.Remove(oldest.Key);oldest.Value.Dispose();}
    quotas.Add(profile.key,quota=new(profile.key));
   }
   quota.Update(week,primary,now);
   return (quota.weekly,quota.primary);
  }
 }
 internal static void Observe(Conversation? value){
  if(value is {readState:"ready",source:"record" or "remote"})Usage(value,Profile(value));
 }
 static readonly Regex Footer=new(@"(?i)^\s*(?<model>(?:gpt-|codex-|o[0-9])[a-z0-9._-]+(?: [a-z0-9._-]+)?)\s+(?<effort>none|minimal|low|medium|high|xhigh|ultra|max|persistent)\s*[·•]",RegexOptions.Compiled|RegexOptions.CultureInvariant);
 static readonly Regex SessionSetting=new(@"^• Model changed to (?<model>[a-z0-9._-]+) (?<effort>[a-z]+) for this session only$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
 static (string model,string effort)? RecentSetting(string[] lines,int y){
  if(y<=0||y>=lines.Length||lines[y].TrimStart() is not ['›' or '»',..])return null;
  while(y>0&&string.IsNullOrWhiteSpace(lines[y-1]))y--;
  if(y==0)return null;
  var match=SessionSetting.Match(lines[y-1].Trim());
  return match.Success?(match.Groups["model"].Value.ToLowerInvariant(),match.Groups["effort"].Value.ToLowerInvariant()):null;
 }
 internal static CodexPanel For(Conversation? value,ConsoleFrame? frame,ConfirmedModel? confirmed=null,string? thread=null){
  if(value==null||value.source is not ("record" or "remote" or "start"))return new("","",null,null,[]);
  var profile=Profile(value);
  var (week,primary)=Usage(value,profile);
  string model=value.model,effort=value.reasoningEffort;bool live=false;
  // The CLI footer can confirm a switch before the next recorded turn.
  // Never scan scrollback for an arbitrary model name, or use this for ownership.
  if(frame!=null){
   var tail=frame.text.AsSpan(Math.Max(0,frame.text.Length-2400));
   int prompt=tail.LastIndexOfAny('›','»');
   // The footer can lag the native confirmation during a redraw. Only
   // accept an exact notice immediately above the live prompt.
   if(tail.Contains("for this session only",StringComparison.Ordinal)&&
      RecentSetting(frame.text.Split('\n'),frame.cursorY) is {} recent&&
      profile.models.Any(m=>m.slug==recent.model&&m.efforts.Contains(recent.effort))){
    model=recent.model;effort=recent.effort;live=true;
   }else if(prompt>=0){
    foreach(var line in tail[prompt..].EnumerateLines()){
     var match=Footer.Match(line.ToString());
     if(!match.Success)continue;
     var hit=profile.models.FirstOrDefault(m=>m.slug.Equals(CodexCommandInput.Slug(match.Groups["model"].Value),StringComparison.OrdinalIgnoreCase));
     if(hit!=null){live=true;model=hit.slug;effort=match.Groups["effort"].Value.ToLowerInvariant();}
     break;
    }
   }
  }
  var panel=new CodexPanel(model,effort,week,primary,profile.models);
  return confirmed?.Display(thread??value.id,value,frame,panel,live)??panel;
 }
 // The first transcript must already carry the shared value. Otherwise
 // switching tabs briefly flashes the original turn's old percentage.
 internal static Conversation? ForDisplay(Conversation? original){
  if(original==null||original.source is not ("record" or "remote" or "start"))return original;
  var current=Usage(original,Profile(original));
  return original.weeklyUsage==current.week?original:original with{weeklyUsage=current.week};
 }
 internal static bool Allowed(string text){
  if(text is "/status" or "/model" or "/diff" or "/help" or "/resume" or "/compact")return true;
  if(!text.StartsWith("/model ",StringComparison.Ordinal)||text.Length>132)return false;
  var args=text[7..].Split(' ');
  bool Effort(string value)=>value.StartsWith("--reasoning=",StringComparison.Ordinal)&&ValidEffort(value[12..]);
  return args.Length==1&&(ValidModel(args[0])||Effort(args[0]))||args.Length==2&&ValidModel(args[0])&&Effort(args[1]);
 }
 internal static void CheckPanel(CodexPanel panel,string text){
  if(!Allowed(text))throw new IOException("지원하지 않는 명령입니다.");
  if(!text.StartsWith("/model ",StringComparison.Ordinal))return;
  var args=text[7..].Split(' ');
  string slug=args[0].StartsWith("--",StringComparison.Ordinal)?panel.model:args[0];
  var selected=panel.models.FirstOrDefault(m=>m.slug==slug);
  if(selected==null||args[^1].StartsWith("--",StringComparison.Ordinal)&&!selected.efforts.Contains(args[^1][12..]))
   throw new IOException("모델 목록이 바뀌었어요. 모델을 다시 선택하세요.");
 }
 internal static bool Applied(ConsoleFrame frame,string slug,string effort){
  string[] lines=frame.text.Split('\n');
  if(frame.cursorY<0||frame.cursorY>=lines.Length||lines[frame.cursorY].TrimStart() is not ['›' or '»',..])return false;
  if(RecentSetting(lines,frame.cursorY) is {} recent)return recent==(slug,effort);
  foreach(string line in lines.Skip(frame.cursorY+1)){
   var match=Footer.Match(line);
   if(match.Success&&CodexCommandInput.Slug(match.Groups["model"].Value)==slug&&match.Groups["effort"].Value.Equals(effort,StringComparison.OrdinalIgnoreCase))return true;
  }
  return false;
 }
 // Commands must start in the main prompt. Never append a command to a native
 // draft, answer an approval, or submit a command into PowerShell by accident.
 internal static object Execute(Func<ConsoleFrame> read,Action<JsonElement,Action?> send,JsonElement command,Func<ConsoleFrame,bool>? fixture=null){
  string request=command.Str("request"),text=command.Str("text");
  bool written=false;
  try{
   if(!Allowed(text))throw new IOException("지원하지 않는 명령입니다.");
   bool remote=command.Str("thread").StartsWith("remote:",StringComparison.Ordinal);
   string first=command.Str("identity");
   int[] receivers=[];
   void Receiver(ConsoleFrame f,bool capture){
    if(fixture!=null){
     if(!fixture(f))throw new IOException("Codex가 종료되었습니다.");
     return;
    }
    var peers=remote?RemoteCodexFeed.Endpoints(f.peers).Select(e=>e.pid).ToArray():NotificationInput.CodexPeers(f);
    if(peers.Length==0||!capture&&!receivers.Any(peers.Contains))throw new IOException("Codex 연결이 변경되었습니다.");
    if(capture)receivers=peers;
   }
   NativeComposer.WaitEmpty(read,f=>{
    if(first.Length>0){
#if DESKTOP
     string current=DesktopStartInput.Identity(f);
#else
     string current=CodexStartInput.Identity(f);
#endif
     if(current!=first)throw new IOException("새 Codex 세션이 바뀌었습니다. 탭을 다시 확인하세요.");
    }
    Receiver(f,true);
    if(LocalDaemonFeed.ShellActive(f)||!ScreenConversation.Recognizes(NativeComposer.Normalize(f))||
       Regex.IsMatch(f.text,@"(?im)^\s*Side from main thread\b"))
     throw new IOException("현재 탭에서 Codex 입력창을 확인할 수 없어요.");
   });
   var input=new CodexCommandInput(read,(item,guard)=>send(item,()=>{
    var live=read();
    Receiver(live,false);
    if(!written)NotificationInput.EmptyMain(live);
    guard?.Invoke();
    written=true;
   }));
   var setting=input.Run(text);
   return new{notificationResult=request,ok=true,setting,message=setting!=null?"이 대화에 설정을 적용했습니다.":"터미널에서 명령을 실행했습니다."};
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception){
   return new{notificationResult=request,ok=false,message=written&&e is not IOException?"명령이 일부 전달됐을 수 있어요. 터미널에서 확인하세요.":e.Message};
  }
 }
}
