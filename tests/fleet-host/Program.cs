using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace TerminalLink;

internal static class Program {
 internal static void Check(bool ok,string name){
  if(!ok)throw new InvalidOperationException("FAIL "+name);
  Console.WriteLine("PASS "+name);
 }
 static void Projection(){
  var host=new TerminalWindow(41,42,"Fixture","WindowsTerminal",43);
  var target=new ConsoleTarget(host,44,45,"Shell");
  Check(FleetDashboard.Shared(target,[host])&&!FleetDashboard.Shared(target,[])&&
    !FleetDashboard.Shared(target,[host with{Started=46}])&&!FleetDashboard.Shared(target,[host with{Handle=48}]),
    "removed, recycled and replaced windows are rejected");
  var terminal=new EventHub.Terminal(target);
  var frame=new ConsoleFrame("Synthetic","SECRET terminal",80,20,0,0,[]);
  ConversationMessage final=new("assistant","final_answer","SECRET final",2);
  Conversation original=new("SECRET thread",[new("user","","SECRET prompt",1),final],false);
  FleetWindow Observe(Conversation? conversation,long now,bool working=false,bool read=false){
   terminal.Conversation=conversation;
   terminal.Activity.Observe(frame,conversation,working,now);
   terminal.LatestAnswer=AnswerReadStore.Latest(conversation);
   terminal.ReadThread=conversation?.id??"";
   terminal.PublishedRead=read?terminal.LatestAnswer:null;
   terminal.RepliedThrough=EventHub.ReplySequence(conversation);
   return terminal.Activity.Row(target,terminal,now);
  }
  var initial=Observe(original,100);
  Check(initial is {status:"unread",ageSec:-1,agent:"Codex",title:"Synthetic"}&&initial.id==target.Id,
   "original final shown unread without inventing an activity timestamp");
  Check(!JsonSerializer.Serialize(initial).Contains("SECRET"),"dashboard omits record, messages and terminal text");
  Check(Observe(original,200,read:true).status=="idle","exact read receipt clears unread");
  Check(Observe(original with{messages=[final,new("user","","replied",3)]},300).status=="idle",
   "a later reply supersedes an older answer");
  Check(Observe(original with{messages=[new("assistant","commentary","progress",4)]},400).status=="idle",
   "commentary is not a final answer");
  Check(Observe(original with{messages=[final with{text=" "} ]},450).status=="idle","blank finals are not unread");
  Check(Observe(original,500,true).status=="working"&&Observe(original,4600,true).ageSec==4,
   "working state and age are stable across unchanged polls");
  var questions=original with{requests=[new("1","SECRET A",[]),new("2","SECRET B",[])]};
  Check(Observe(questions,4700,true) is {status:"request",requests:2},"pending questions take priority over work");
  terminal.Active=true;
  Check(Observe(original,4800) is {status:"request",requests:1},"native approval counts once");
  Check(Observe(original with{source="terminal"},4900).status=="unknown"&&Observe(null,5000).status=="unknown"&&
    Observe(original with{readState="failed"},5100).status=="error","missing originals cannot reuse prior evidence");
  terminal.Active=false;
  Check(Observe(original with{id="other",source="remote"},5200).ageSec==-1&&
    terminal.Activity.Row(target,terminal,26000).status=="unknown","thread switch resets time and old samples expire");
  var metrics=new FleetMetrics();
  Check(metrics.Cpu(10,20,20,0)==-1&&metrics.Cpu(20,40,40,5000)==75&&metrics.Cpu(30,50,60,50000)==-1&&
    FleetMetrics.Used(100,30)==70&&FleetMetrics.Used(100,110)==-1&&FleetMetrics.Used(0,0)==-1,
    "CPU deltas, idle gaps and unavailable resource readings");
  var cadence=new EventHub.PollCadence();
  cadence.Sampled(5000,busy:true,obtained:true,fleetOnly:true);
  Check(!cadence.NativeDue(7000,0,false)&&cadence.NativeDue(9000,0,false),"viewer-only sampling stays at the low idle cadence");
  using var hub=new EventHub(()=>[]);
  hub.FleetFixture(target,original);
 }

 sealed class Peer:IDisposable {
  readonly TcpClient tcp=new();
  readonly SemaphoreSlim gate=new(1,1);
  readonly CancellationTokenSource deadline=new(TimeSpan.FromSeconds(15));
  SslStream stream=null!;
  internal async Task Start(int port,Identity id,X509Certificate2 cert,string op="fleetHello",string view="fleet",string token=""){
   await tcp.ConnectAsync(IPAddress.Loopback,port,deadline.Token);
   stream=new(tcp.GetStream(),false,(_,remote,_,_)=>remote!=null&&Identity.Hash(remote)==id.Fingerprint);
   await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
    TargetHost="TerminalLink",EnabledSslProtocols=SslProtocols.Tls12,
    ClientCertificates=new X509CertificateCollection{cert},CertificateRevocationCheckMode=X509RevocationMode.NoCheck
   },deadline.Token);
   await Send(new{op,view,token,events=1});
  }
  internal Task Send(object item)=>Protocol.Json(stream,gate,item,deadline.Token);
  internal Task<JsonElement> Read()=>Protocol.ReadJson(stream,deadline.Token);
  internal async Task<bool> Closed(){
   try{await Read();return false;}catch(IOException){return true;}
  }
  public void Dispose(){stream?.Dispose();tcp.Dispose();gate.Dispose();deadline.Dispose();}
 }

 static string PairToken(Identity id,int port){
  string encoded=id.OpenPairing("127.0.0.1",port);
  Check(encoded.StartsWith(ConnectorBuild.Production?"tr1:":"tb1:",StringComparison.Ordinal),"QR channel identifies the correct application");
  string code=encoded[4..].Replace('-','+').Replace('_','/');
  using var document=JsonDocument.Parse(Convert.FromBase64String(code.PadRight((code.Length+3)/4*4,'=')));
  return document.RootElement.Str("token");
 }

 static async Task Loopback(string directory){
  using var id=new Identity(directory);
  using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
  var req=new CertificateRequest("CN=Fleet Test",key,HashAlgorithmName.SHA256);
  req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
  using var ephemeral=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1),DateTimeOffset.UtcNow.AddDays(1));
  using var cert=X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx),null,X509KeyStorageFlags.UserKeySet);
  int approved=0;
  using var server=new RemoteServer(id,()=>[],(_,_)=>{Interlocked.Increment(ref approved);return Task.FromResult(true);},
   _=>{},new SharedFiles(Path.Combine(directory,"shared")),Path.Combine(directory,"requests"));
  server.Start(0,IPAddress.Loopback);
  string token=PairToken(id,server.Port);
  foreach(var (op,view) in new[]{("fleetHello","fleet"),("hello","fleet"),("fleetHello","text")}){
   using var untrusted=new Peer();
   await untrusted.Start(server.Port,id,cert,op,view,token);
   Check(await untrusted.Closed()&&approved==0&&id.PairingOpen,"cannot enroll via "+op+"/"+view+" even with a valid token");
  }
  Check(id.Register(Identity.Hash(cert),"Synthetic",token),"isolated peer registered");
  using var normal=new Peer();
  await normal.Start(server.Port,id,cert,"hello","text");
  var ready=await normal.Read();
  Check(ready.Str("type")=="ready"&&ready.Num("fleet")==1&&(await normal.Read()).Str("type")=="windows",
   "regular session advertises dashboard support");
  using var observer=new Peer();
  await observer.Start(server.Port,id,cert);
  ready=await observer.Read();
  Check(ready.Str("type")=="ready"&&ready.Num("fleet")==1&&ready.Num("screen")==1&&ready.Num("events")==1&&
    ready.EnumerateObject().Count()==4,"viewer advertises read-only capabilities");
  foreach(string op in new[]{"list","watchReplies","select","key","answerRead","sharedFiles","hello","ping"})
   await observer.Send(new{op});
  Check((await observer.Read()).Str("type")=="ping","unknown and normal-session operations cannot dispatch");
  await observer.Send(new{op="screenSources",requestId=Guid.NewGuid().ToString()});
  var denied=await observer.Read();
  Check(denied.Str("type")=="screenError"&&denied.Str("code")=="disabled","disabled screens do not enumerate the desktop");
  await observer.Send(new{op="fleet"});
  var summary=await observer.Read();
  Check(summary.Str("type")=="fleet"&&summary.GetProperty("windows").GetArrayLength()==0&&
    summary.EnumerateObject().Count()==5&&new[]{"cpu","ram","disk"}.All(k=>summary.GetProperty(k).GetInt32() is >=-1 and <=100),
    "empty shared catalog stays empty with bounded resource data");
  using(var second=new Peer()){
   await second.Start(server.Port,id,cert);
   Check((await second.Read()).Str("type")=="ready","second viewer allowed");
   using var third=new Peer();
   await third.Start(server.Port,id,cert);
   Check(await third.Closed(),"viewer capacity reserves room for normal session reconnect");
  }
  await normal.Send(new{op="ping"});
  Check((await normal.Read()).Str("type")=="ping","opening and closing a viewer preserves the active text session");

  string otherRoot=Path.Combine(directory,"other-pc");
  using(var otherId=new Identity(otherRoot))
  using(var otherServer=new RemoteServer(otherId,()=>[],(_,_)=>Task.FromResult(false),_=>{},
   new SharedFiles(Path.Combine(otherRoot,"shared")),Path.Combine(otherRoot,"requests")))
  using(var other=new Peer()){
   otherServer.Start(0,IPAddress.Loopback);
   Check(otherId.Fingerprint!=id.Fingerprint&&otherId.Register(Identity.Hash(cert),"Synthetic",PairToken(otherId,otherServer.Port)),
    "two PC identities independently trust the same synthetic phone certificate");
   await other.Start(otherServer.Port,otherId,cert);
   var otherReady=await other.Read();
   Check(otherReady.Str("type")=="ready"&&otherReady.Num("fleet")==1,"second PC accepts a simultaneous observer");
   await Task.WhenAll(observer.Send(new{op="fleet"}),other.Send(new{op="fleet"}),normal.Send(new{op="ping"}));
   var replies=await Task.WhenAll(observer.Read(),other.Read(),normal.Read());
   Check(replies[0].Str("type")=="fleet"&&replies[1].Str("type")=="fleet"&&replies[2].Str("type")=="ping",
    "both dashboards and the original text session remain active together");
   otherId.Revoke();
   await other.Send(new{op="fleet"});
   Check(await other.Closed(),"second PC rejects additional reads after revocation");
  }
  await Task.WhenAll(observer.Send(new{op="fleet"}),normal.Send(new{op="ping"}));
  Check((await observer.Read()).Str("type")=="fleet"&&(await normal.Read()).Str("type")=="ping"&&id.IsTrusted(Identity.Hash(cert)),
   "revoking and closing one PC preserves the other PC's trust, dashboard and active socket");

  id.Revoke();
  await observer.Send(new{op="fleet"});
  Check(await observer.Closed(),"revocation closes existing viewer before another snapshot");
 }

#if TERMINALLINK_BETA
 static void CheckBetaFirewall(){
  const int port=49444;
  var scope=LanScope.From(IPAddress.Parse("10.0.0.7"),port,24,"example")! with{NicName="Example LAN"};
  Check(scope.Network=="10.0.0.0"&&scope.Mask=="255.255.255.0","only the chosen IPv4 subnet");
  Check(LanScope.From(IPAddress.Parse("10.0.0.45"),port,27,"demo")?.Network=="10.0.0.32","non-octet subnet boundary");
  Check(LanScope.From(IPAddress.Parse("10.0.0.45"),port,22,"demo")?.Network=="10.0.0.0","larger local network");
  Check(new[]{"127.0.0.1","0.0.0.0","::1","192.0.2.8","172.32.1.1","169.254.2.3"}.All(ip=>LanScope.From(IPAddress.Parse(ip),port,24,"demo")==null),
   "no wildcard, public, loopback or link-local grants");
  Check(LanScope.From(IPAddress.Parse(scope.Address),port,7,"demo")==null&&LanScope.From(IPAddress.Parse(scope.Address),80,24,"demo")==null,
   "overbroad prefix and reserved port rejected");
  // Construct an unattached Windows COM object. Tests never add a real rule or request elevation.
  var adapter=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
    .First(n=>n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up&&n.NetworkInterfaceType!=System.Net.NetworkInformation.NetworkInterfaceType.Loopback);
  // Windows validates the interface name even for an unattached rule.
  scope=scope with{NicName=adapter.Name};
  Check(!BetaFirewall.Present(),"fixture program has no inbound grant");
  object rule=BetaFirewall.Draft(scope,4);
  Check(BetaFirewall.Matches(rule,scope,4),"exact local address, adapter, program, inbound TCP, local subnet and profile");
  Check(!BetaFirewall.Matches(rule,scope with{Port=49443},4)&&!BetaFirewall.Matches(rule,scope with{NicName="Other adapter"},4)
    &&!BetaFirewall.Matches(rule,scope,2),"other port, adapter or network profile rejected");
  Check(BetaFirewall.Serve([BetaFirewall.Command])==BetaFirewall.Invalid,"invalid helper arguments cannot request a grant");
  int calls=0;
  bool Clear(){calls++;return true;}
  int Wait(){calls+=10;return BetaFirewall.Removed;}
  int Run(Action start,Func<bool> verify,Func<bool> cleanup)=>BetaFirewall.WithRule(start,verify,Wait,cleanup);
  Check(Run(()=>{},()=>true,Clear)==BetaFirewall.Removed&&calls==11,"acknowledged PC grant removed after stop");
  calls=0;
  Check(Run(()=>{},()=>false,Clear)==BetaFirewall.Denied&&calls==1,"failed readback revokes without entering active state");
  calls=0;
  Check(Run(()=>throw new OperationCanceledException(),()=>true,Clear)==BetaFirewall.Denied&&calls==1,"interrupted setup is cleaned up");
  calls=0;
  Check(Run(()=>{},()=>true,()=>++calls>=12)==BetaFirewall.Removed&&calls==12,"transient removal failure is retried");
  Check(Run(()=>{},()=>true,()=>false)==BetaFirewall.RemoveFailed,"removal failure cannot be shown as a successful release");
 }
#endif
 static async Task Main(string[] args){
  if(!args.SequenceEqual(["--fleet-check"]))throw new InvalidOperationException("Use --fleet-check for isolated execution");
#if TERMINALLINK_BETA
  CheckBetaFirewall();
#endif
  Projection();
  string directory=Path.Combine(AppContext.BaseDirectory,"fleet-"+Guid.NewGuid().ToString("N"));
  try{await Loopback(directory);}
  finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
 }
}

// No native target exists. Hold the poll lock around synthetic rows so the
// background sampler cannot ever see or attach to these fixture PIDs.
internal sealed partial class EventHub {
 internal void FleetFixture(ConsoleTarget target,Conversation original){
  lock(sync){
   var ids=Enumerable.Range(1,34).Select(n=>target with{Pid=target.Pid+n,Name=string.Concat(Enumerable.Repeat("🍎",200))}).ToArray();
   OpenFleet();OpenFleet();
   var rows=FleetRows(ids);
   Program.Check(rows.Length==34&&rows[33].status=="unknown"&&terminals.Count==32&&
    rows.Select(row=>row.id).SequenceEqual(ids.Select(t=>t.Id))&&JsonSerializer.SerializeToUtf8Bytes(rows).Length<Protocol.MaxJson,
    "preserve 34 console IDs and bounded Unicode titles while limiting background work to 32");
   var temporary=terminals[rows[0].id];
   temporary.LastOriginal=original;
   Program.Check(JsonSerializer.SerializeToElement(Snapshot()).GetProperty("states").GetArrayLength()==0,"no watcher data enters normal snapshot");
   int observed=0;RequestObservation=(_,_)=>observed++;
   var normal=Track(ids[33]);
   Program.Check(!normal.FleetOnly&&terminals.Count==32&&!LiveFleet(temporary),"normal watch preempts pending temporary sample");
   var pending=terminals[rows[1].id];
   Forget(rows[1].id,pending);
   Program.Check(observed==0&&Head==0,"temporary watch removal cannot issue request or event notifications");
   var fresh=Track(ids[2]);
   Program.Check(!fresh.FleetOnly&&fresh.LastOriginal==null,"ordinary subscription receives an independent baseline");
   CloseFleet();
   Program.Check(terminals.Values.Any(t=>t.FleetOnly),"a second observer retains its own access");
   ExpireFleet(fleetUntil);
   Program.Check(terminals.Count==2&&Track(ids[33])==normal&&Track(ids[2])==fresh,"idle viewer expiry preserves normal watches");
   FleetRows(ids);CloseFleet();
   Program.Check(terminals.Count==2&&fleetUntil==0,"last observer disconnect promptly releases all temporary watches");
   terminals.Clear();
  }
 }
}
