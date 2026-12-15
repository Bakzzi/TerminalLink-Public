using System.Security.Authentication;

namespace TerminalLink;

// A viewer has no selection, event cursor, push registration, or command path.
// The dashboard and the PC-opted-in screen reader share only the authenticated socket.
internal sealed class FleetDashboard(EventHub events,Func<List<TerminalWindow>> allowed) {
 readonly FleetMetrics metrics=new();
 readonly SemaphoreSlim sampling=new(1,1);
 long nextSample;

 internal async Task Run(Stream stream,SemaphoreSlim gate,Func<bool> trusted,CancellationToken shutdown){
  void Authorize(){if(!trusted())throw new AuthenticationException("접속 권한이 해제되었습니다.");}
  Authorize();
  await Protocol.Json(stream,gate,new{type="ready",fleet=1,screen=1,events=1},shutdown);
  using var screen=new ScreenView();
  while(!shutdown.IsCancellationRequested){
   using var deadline=CancellationTokenSource.CreateLinkedTokenSource(shutdown);
   deadline.CancelAfter(TimeSpan.FromSeconds(75));
   var token=deadline.Token;
   var msg=await Protocol.ReadJson(stream,token);
   deadline.CancelAfter(TimeSpan.FromSeconds(30));
   Authorize();
   switch(msg.Str("op")){
    case "ping":
     await Protocol.Json(stream,gate,new{type="ping"},token);
     break;
    case "fleet":
     var snapshot=await Snapshot(Authorize,token);
     Authorize();
     await Protocol.Json(stream,gate,snapshot,token);
     break;
    case "screenSources":
    case "screenFrame":
     var response=await screen.Reply(msg,token);
     Authorize();
     using(var send=CancellationTokenSource.CreateLinkedTokenSource(token,screen.ReplyPermission))
      await Protocol.Json(stream,gate,response,send.Token);
     break;
   }
   // Bound malformed or repeated traffic as well as successful requests.
   await Task.Delay(25,token);
  }
 }

 async Task<object> Snapshot(Action authorize,CancellationToken token){
  // One on-demand discovery per second across viewer sockets. Never cache
  // permission decisions, console rows or a response for the next viewer.
  await sampling.WaitAsync(token);
  try{
   var delay=nextSample-Environment.TickCount64;
   if(delay>0)await Task.Delay((int)delay,token);
   authorize();
   nextSample=Environment.TickCount64+1000;
   var (cpu,ram,disk)=metrics.Sample();
   var shared=allowed();
   var targets=shared.Count==0?[]:ConsoleNative.Targets(shared);
   targets.RemoveAll(t=>!t.Valid);
   var permitted=allowed();
   authorize();
   var current=targets.Where(t=>Shared(t,permitted)).ToArray();
   var windows=events.FleetRows(current);
   return new{type="fleet",windows,cpu,ram,disk};
  }finally{sampling.Release();}
 }
 internal static bool Shared(ConsoleTarget target,List<TerminalWindow> permitted)=>
  permitted.Any(w=>w.Pid==target.OriginalWindow.Pid&&w.Started==target.OriginalWindow.Started&&w.Handle==target.OriginalWindow.Handle);
}

internal sealed record FleetWindow(string id,string title,string status,int requests,int ageSec,string agent);

// Only a new message, changed request or change of working state counts as
// activity. The first observation is a baseline with no known start time.
internal sealed class FleetActivity {
 string thread="",title="";
 long sampled=-1,changed=-1,sequence;
 bool working;
 internal void Observe(ConsoleFrame? frame,Conversation? current,bool busy,long now){
  sampled=frame==null?-1:now;
  title=frame?.title??"";
  if(!ConversationReader.IsOriginal(current))return;
  var latest=current!.messages.LastOrDefault()?.sequence??0;
  if(thread!=current.id){changed=-1;thread=current.id;}
  else if(sequence!=latest||working!=busy)changed=now;
  sequence=latest;working=busy;
 }
 internal void RequestChanged(long now)=>changed=now;

 internal FleetWindow Row(ConsoleTarget target,EventHub.Terminal? terminal,long now){
  bool fresh=sampled>=0&&now-sampled<=20000;
  string label=fresh&&!string.IsNullOrWhiteSpace(title)?title:target.Name;
  // Bound the JSON even if every code unit requires a Unicode escape.
  if(label.Length>96)label=label[..(char.IsHighSurrogate(label[95])?95:96)];
  FleetWindow Window(string status,int count=0,string agent="",int age=-1)=>new(target.Id,label,status,count,age,agent);
  var current=terminal?.Conversation;
  if(!fresh||terminal==null||current==null)return Window("unknown");
  if(current.readState=="failed")return Window("error",agent:"Codex");
  if(current is {source:"start",readState:"empty"})return Window("idle",agent:"Codex");
  if(!ConversationReader.IsOriginal(current)||current.id.Length==0||current.id!=thread)return Window("unknown");
  int requests=Math.Max(current.requests?.Length??0,terminal.Active&&terminal.MissingSince==0?1:0);
  var latest=terminal.LatestAnswer;
  bool unread=current.messages.Length>0&&latest!=null&&latest.sequence>terminal.RepliedThrough&&latest.sequence==sequence&&
    terminal.ReadThread==thread&&terminal.PublishedRead!=latest&&!string.IsNullOrWhiteSpace(current.messages[^1].text);
  string status=requests>0?"request":working?"working":unread?"unread":"idle";
  int age=changed<0?-1:(int)Math.Clamp((now-changed)/1000,0,int.MaxValue);
  return Window(status,requests,"Codex",age);
 }
}

internal sealed partial class EventHub {
 int viewers;
 long fleetUntil;
 internal void OpenFleet(){lock(sync)viewers++;}
 internal void CloseFleet(){lock(sync)if(--viewers==0)ExpireFleet(long.MaxValue);}
 void ExpireFleet(long now){
  if(fleetUntil==0||fleetUntil>now)return;
  foreach(var pair in terminals.Where(p=>p.Value.FleetOnly).ToArray())terminals.Remove(pair.Key);
  fleetUntil=0;
 }
 bool LiveFleet(Terminal t){
  lock(sync)return fleetUntil>Environment.TickCount64&&ReferenceEquals(terminals.GetValueOrDefault(t.Target.Id),t);
 }

 // The ordinary watch path still owns all events and delivery. Temporary
 // samples expire after two missed 5s polls, even on a parked socket.
 internal FleetWindow[] FleetRows(ConsoleTarget[] targets){
  lock(sync){
   long now=Environment.TickCount64;
   ExpireFleet(now);
   fleetUntil=now+12000;
   var rows=new List<FleetWindow>(targets.Length);
   foreach(var target in targets){
    if(!terminals.TryGetValue(target.Id,out var t)&&terminals.Count<32){
     t=new Terminal(target,fleetOnly:true);
     terminals.Add(target.Id,t);
    }
    rows.Add((t?.Activity??new FleetActivity()).Row(target,t,now));
   }
   return rows.ToArray();
  }
 }
}
