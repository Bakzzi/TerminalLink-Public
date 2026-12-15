using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
namespace TerminalLink;
internal static class SelfTest {
 static async Task CheckCreation(Action<bool,string> check){
  var command=TerminalCreation.FirstCommand();
  check(Path.IsPathFullyQualified(command.FileName)&&command.FileName.EndsWith(@"\Microsoft\WindowsApps\wt.exe",StringComparison.OrdinalIgnoreCase)&&
   !command.UseShellExecute&&command.ArgumentList.SequenceEqual(["-w","new","new-tab"]),"first window uses Windows Terminal default profile with no caller commands");
  var host=new TerminalWindow(51,52,"Fixture","WindowsTerminal",53);
  var shell=new ConsoleTarget(host,61,DateTime.UtcNow.Ticks,"Shell");
  var other=shell with{Pid=62};var added=shell with{Pid=63};
  var windows=new List<TerminalWindow>();var allowed=new List<TerminalWindow>();
  int starts=0,adds=0,samples=0;
  string gate=@"Local\TerminalLink.Test."+Guid.NewGuid().ToString("N");
  bool automatic=true,confirm=true,delay=false;
  List<ConsoleTarget> Discover(List<TerminalWindow> hosts){
   samples++;
   if(adds==0)return [shell];
   return samples==1?[shell,other]:[shell,other,added];
  }
  Task<string?> Create(ConsoleTarget? source,int attempts=5)=>TerminalCreation.Run(source,()=>windows,()=>allowed,()=>automatic,Discover,
   _=>true,()=>{starts++;if(!delay)windows.Add(host);},t=>{
    adds++;return Task.FromResult<(int,long)?>(confirm?(added.Pid,added.Started):null);
   },CancellationToken.None,attempts,gate);
  async Task<bool> Rejected(){try{await Create(null,1);return false;}catch(IOException){return true;}}
  automatic=false;check(await Rejected()&&starts==0,"manual sharing never allows a remote first window");
  automatic=true;windows.Add(host);
  check(await Rejected()&&starts==0,"an unshared existing Windows Terminal never becomes a first launch");
  windows.Clear();
  var initial=Create(null);
  check(await Rejected()&&starts==1,"simultaneous first-window requests launch once");
  allowed.Add(host);
  check(await initial==shell.Id&&starts==1&&adds==0,"first window waits for the authorized catalog and returns its shell");
  samples=0;
  check(await Create(shell)==added.Id&&samples==2&&starts==1&&adds==1,"existing window uses the verified receipt even if an unrelated shell appears first");
  confirm=false;
  check(await Create(shell)==null&&adds==2,"an ambiguous tab is never selected or reinvoked");
  check(NewTerminal.IsNewTab(["a","b"],["a","c","b"],"c")&&!NewTerminal.IsNewTab(["a"],["a","b","c"],"b")&&
   !NewTerminal.IsNewTab(["a"],["a","b"],"a")&&!NewTerminal.IsNewTab(["a"],["b","c"],"b"),"a single new UIA tab must preserve all existing identities");
  windows.Clear();allowed.Clear();delay=true;
  check(await Create(null,1)==null&&await Rejected()&&starts==2,"late first activation cannot launch a duplicate on the next press");
 }
 internal static async Task Run(){
  var lines=new List<string>();int failures=0;
  void Check(bool value,string name){lines.Add((value?"PASS ":"FAIL ")+name);if(!value)failures++;}
  string directory=Path.Combine(AppContext.BaseDirectory,"test-identity-"+Guid.NewGuid().ToString("N"));
  try{
   await CheckCreation(Check);
   var sharedWindow=new TerminalWindow(1,11,"Shared","WindowsTerminal",101);
   var blockedWindow=new TerminalWindow(2,22,"Excluded","WindowsTerminal",102);
   var newWindow=new TerminalWindow(3,33,"New","WindowsTerminal",103);
   var originalSelection=new WindowShareSelection{Automatic=true};
   originalSelection.Check(sharedWindow,true);originalSelection.Check(blockedWindow,false);
   var saved=JsonSerializer.Deserialize<WindowShareSelection.UpdateWindow[]>(JsonSerializer.Serialize(originalSelection.Save([sharedWindow,blockedWindow])))!;
   var restoredSelection=new WindowShareSelection{Automatic=true};
   restoredSelection.Update([sharedWindow,blockedWindow,newWindow]);
   restoredSelection.Restore([sharedWindow,blockedWindow,newWindow],saved);
   Check(restoredSelection.Update([sharedWindow,blockedWindow,newWindow]).SequenceEqual([sharedWindow,newWindow]),"Update keeps explicit sharing exclusions while automatically sharing new windows");
   var recycled=blockedWindow with{Started=104};
   restoredSelection.Restore([recycled],saved);
   Check(restoredSelection.Update([recycled]).SequenceEqual([recycled]),"Saved exclusion cannot attach to a recycled terminal process");
   var legacy=JsonSerializer.Deserialize<WindowShareSelection.UpdateWindow[]>("[{\"handle\":1,\"pid\":11,\"started\":101}]")!;
   var manual=new WindowShareSelection();manual.Restore([sharedWindow,blockedWindow],legacy);
   Check(manual.Update([sharedWindow,blockedWindow]).SequenceEqual([sharedWindow]),"Legacy update state retains manually shared terminals");
   DateTime pairingClock=DateTime.UtcNow;
   using var id=new Identity(directory,()=>pairingClock);
   using var clientKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
   var req=new CertificateRequest("CN=Test Android",clientKey,HashAlgorithmName.SHA256);
   req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
   using var ephemeral=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1),DateTimeOffset.UtcNow.AddDays(1)); using var cert=X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx),null,X509KeyStorageFlags.UserKeySet);
   var shared=new SharedFiles(Path.Combine(directory,"shared"));
   using var server=new RemoteServer(id,()=>new(),(_,_)=>Task.FromResult(true),m=>lines.Add("SERVER "+m),sharedFiles:shared,isolatedRequests:Path.Combine(directory,"requests"));
   server.Start(0,IPAddress.Loopback);
   Check(server.UpdateIdle,"Update is idle before any mobile connection");bool guarded=false;
   async Task<bool> Connect(X509Certificate2? certificate,string? token=null,bool wrongPin=false,Func<SslStream,SemaphoreSlim,CancellationToken,Task>? afterReady=null,RemoteServer? target=null,bool eventMode=false){
    try{
     using var tcp=new TcpClient();await tcp.ConnectAsync(IPAddress.Loopback,(target??server).Port);
     using var ssl=new SslStream(tcp.GetStream(),false,(_,remote,_,_)=>!wrongPin&&remote!=null&&Identity.Hash(remote)==id.Fingerprint);
     using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
     await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="TerminalLink",EnabledSslProtocols=SslProtocols.Tls12,ClientCertificates=certificate==null?new():new X509CertificateCollection{certificate},CertificateRevocationCheckMode=X509RevocationMode.NoCheck},deadline.Token);
     using var gate=new SemaphoreSlim(1);
     await Protocol.Json(ssl,gate,new{op="hello",token=token??"",view="text",events=eventMode?1:0,name="SelfTest"},deadline.Token);
     for(int i=0;i<3;i++){var msg=await Protocol.ReadJson(ssl,deadline.Token);if(msg.Str("type")=="ready"){if(!guarded){guarded=true;Check(!server.UpdateIdle,"Active authenticated mobile connection defers replacement");bool refused=false;try{server.PauseForUpdate();}catch(IOException){refused=true;}Check(refused,"Update cannot stop a connected phone");}if(afterReady!=null)await afterReady(ssl,gate,deadline.Token);return true;}}
    }catch(Exception e){lines.Add("CLIENT "+e.Message);}
    return false;
   }
   Check(!MainForm.StartIfRegistered(id.Config,()=>throw new InvalidOperationException("Unpaired login attempted to listen")),
    "Login startup does not open an unpaired connector");
   Check(!await Connect(cert),"Unknown certificate rejected with pairing closed");
   Check(!await Connect(null),"Missing client certificate rejected");
   string code=id.OpenPairing("127.0.0.1",server.Port);
   Check(code.StartsWith(ConnectorBuild.Production?"tr1:":"tb1:",StringComparison.Ordinal),"Pairing export matches the current channel");
   static string PairToken(string code){
    string encoded=code[4..].Replace('-','+').Replace('_','/');
    using var document=JsonDocument.Parse(Convert.FromBase64String(encoded.PadRight((encoded.Length+3)/4*4,'=')));
    return document.RootElement.Str("token");
   }
   Check(!await Connect(cert,new string('0',64)),"Incorrect enrollment token rejected");
   string token=PairToken(code);pairingClock=pairingClock.AddMinutes(6);Check(!await Connect(cert,token),"Expired enrollment rejected");
   token=PairToken(id.OpenPairing("127.0.0.1",server.Port));
   bool denied=true;
   for(int i=0;i<5;i++)denied&=!await Connect(cert,new string('0',64));
   Check(denied&&!id.PairingOpen&&!await Connect(cert,token),"Five failed connections exhaust only the current pairing code");
   token=PairToken(id.OpenPairing("127.0.0.1",server.Port));
   Check(!await Connect(cert,new string('0',64))&&id.PairingOpen,"A new pairing code has its own failure budget");
   string settingsPath=Path.Combine(directory,"settings.json");
   string prior=File.ReadAllText(settingsPath);
   using(var locked=new FileStream(settingsPath,FileMode.Open,FileAccess.Read,FileShare.Read)){
    bool failed=false;try{id.SaveConnection("change.fixture.invalid",50000);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){failed=true;}
    Check(failed&&id.Config.Endpoint=="127.0.0.1"&&File.ReadAllText(settingsPath)==prior,"Failed atomic settings save leaves the published address and bytes unchanged");
    Check(!await Connect(cert,token)&&id.PairingOpen&&!id.IsTrusted(Identity.Hash(cert))&&File.ReadAllText(settingsPath)==prior,
     "Registration storage failure preserves pairing and cannot grant access");
   }
   Check(await Connect(cert,token),"First pairing: mTLS + token + PC approval");
   Check(id.IsTrusted(Identity.Hash(cert))&&!id.PairingOpen,"Only approved certificate saved and enrollment closed");
   Check(await Connect(cert),"Known certificate reconnects without token or password");
   Check(await Connect(cert,afterReady:async(ssl,gate,cancellation)=>{
    await Protocol.Json(ssl,gate,new{op="answerRead",id="not-shared",thread="fixture",answers=new[]{new{sequence=8,digest=new string('a',64)}}},cancellation);
    while(true){var reply=await Protocol.ReadJson(ssl,cancellation);if(reply.Str("type")=="answerReadAck"){Check(reply.GetProperty("answers").GetArrayLength()==0,"authenticated phone cannot record a read on an unshared conversation");break;}}
   },eventMode:true),"read acknowledgement remains responsive on the authenticated event stream");
   using(var restartedIdentity=new Identity(directory))
   using(var startup=new RemoteServer(restartedIdentity,()=>[],(_,_)=>Task.FromResult(false),_=>{},
      new SharedFiles(Path.Combine(directory,"startup-shared")),Path.Combine(directory,"startup-requests"))){
    Check(MainForm.StartIfRegistered(restartedIdentity.Config,()=>startup.Start(0,IPAddress.Loopback)),
     "Login startup opens the listener even with zero shared terminals");
    Check(await Connect(cert,target:startup),"The previously registered phone reconnects to logon startup without re-pairing");
    Check(!restartedIdentity.Config.AutoShareTerminals&&!restartedIdentity.PairingOpen,
     "Login startup does not enable automatic terminal sharing or enrollment");
    Check(await Connect(cert,target:startup,afterReady:async(ssl,gate,cancel)=>{
     async Task<JsonElement> ReadPacket(string kind){
      while(true){var packet=await Protocol.ReadJson(ssl,cancel);if(packet.Str("type")==kind)return packet;}
     }
     var list=await ReadPacket("windows");
     Check(list.GetProperty("windows").GetArrayLength()==0&&!list.Bool("firstWindow"),"no remote first-window capability without automatic sharing");
     foreach(var item in new[]{(first:false,id:""),(first:true,id:"stale"),(first:true,id:"")}){
      string request=Guid.NewGuid().ToString("D");
      await Protocol.Json(ssl,gate,new{op="createTerminal",request,firstWindow=item.first,source=item.id},cancel);
      Check((await ReadPacket("terminalCreateError")).Str("request")==request,"malformed or unauthorized creation rejected without running a shell");
     }
     await Protocol.Json(ssl,gate,new{op="select",id="gone"},cancel);
     Check((await ReadPacket("windows")).GetProperty("windows").GetArrayLength()==0,"stale selection refreshes the catalog instead of dropping the phone");
    }),"empty mobile catalog remains usable after rejected tab actions");
   }
   // The file box uses an isolated identity and loopback server, never the user's files or terminal.
   string upload=Guid.NewGuid().ToString("D"),uploadedId="";
   using(var tcp=new TcpClient()){
    await tcp.ConnectAsync(IPAddress.Loopback,server.Port);
    using var ssl=new SslStream(tcp.GetStream(),false,(_,remote,_,_)=>remote!=null&&Identity.Hash(remote)==id.Fingerprint);
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));using var gate=new SemaphoreSlim(1);
    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="TerminalLink",EnabledSslProtocols=SslProtocols.Tls12,ClientCertificates=new X509CertificateCollection{cert},CertificateRevocationCheckMode=X509RevocationMode.NoCheck},timeout.Token);
    await Protocol.Json(ssl,gate,new{op="hello",view="text",name="FileBoxFixture",updates=1},timeout.Token);
    async Task<JsonElement> Read(string kind,string? request=null){while(true){var x=await Protocol.ReadJson(ssl,timeout.Token);if(x.Str("type")==kind&&(request==null||x.Str("request")==request))return x;}}
    var ready=await Read("ready");Check(ready.Num("sharedUpload")==1&&ready.Num("sharedUploadStatus")==1&&ready.Num("messageDeliveryStatus")==1,"File upload and both recovery capabilities are advertised after authenticated handshake");
    var requestEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var requestRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int writes=0;
    TextRemote.RequestHandlerFixture=async (message,cancellation)=>{
     if(message.Str("op")=="notificationInput"){Interlocked.Increment(ref writes);requestEntered.TrySetResult();await requestRelease.Task.WaitAsync(cancellation);}
     return JsonSerializer.SerializeToElement(new{type="notificationResult",request=message.Str("request"),ok=false,delivery="Dispatching"});
    };
    try{
     string sendId=Guid.NewGuid().ToString("D"),statusId=Guid.NewGuid().ToString("D");
     await Protocol.Json(ssl,gate,new{op="notificationInput",kind="request",requestKey="fixture:0",request=sendId},timeout.Token);
     await requestEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
     await Protocol.Json(ssl,gate,new{op="requestStatus",request=statusId},timeout.Token);
     var status=await Read("notificationResult",statusId).WaitAsync(TimeSpan.FromSeconds(3));
     Check(status.Str("delivery")=="Dispatching"&&writes==1,"Authenticated status responds while request delivery is pending without a second write");
     requestRelease.TrySetResult();await Read("notificationResult",sendId).WaitAsync(TimeSpan.FromSeconds(3));
    }finally{requestRelease.TrySetResult();TextRemote.RequestHandlerFixture=null;}
    var updateEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var updateRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var updateFinished=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    TextRemote.UpdateDownloadFixture=async (_,cancellation)=>{
     updateEntered.TrySetResult();
     try{await updateRelease.Task.WaitAsync(cancellation);}finally{updateFinished.TrySetResult();}
    };
    try{
     string transfer=Guid.NewGuid().ToString("D"),duplicate=Guid.NewGuid().ToString("D"),catalog=Guid.NewGuid().ToString("D");
     await Protocol.Json(ssl,gate,new{op="updateGet",request=transfer},timeout.Token);
#if TERMINALLINK_BETA
     // This client negotiates updates, but the isolated beta never serves production APKs.
     Check(ready.GetProperty("updates").GetInt32()==0,"Beta never advertises the production update service");
     await Protocol.Json(ssl,gate,new{op="sharedList",request=catalog},timeout.Token);
     var available=await Read("sharedList",catalog).WaitAsync(TimeSpan.FromSeconds(3));
     Check(available.Str("request")==catalog&&!updateEntered.Task.IsCompleted,"Beta rejects production downloads and continues servicing the file box");
#else
     await updateEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
     await Protocol.Json(ssl,gate,new{op="updateGet",request=duplicate},timeout.Token);
     var busy=await Read("updateError",duplicate).WaitAsync(TimeSpan.FromSeconds(3));
     Check(busy.Str("request")==duplicate,"A second update cannot interrupt the active download");
     await Protocol.Json(ssl,gate,new{op="sharedList",request=catalog},timeout.Token);
     var available=await Read("sharedList",catalog).WaitAsync(TimeSpan.FromSeconds(3));
     Check(available.Str("request")==catalog&&!updateFinished.Task.IsCompleted,"File box and input protocol can receive commands during a paused APK download");
#endif
    }finally{updateRelease.TrySetResult();TextRemote.UpdateDownloadFixture=null;}
    byte[] body=System.Text.Encoding.UTF8.GetBytes("Synthetic phone file\n한글 😀");string digest=Convert.ToHexString(SHA256.HashData(body));
    async Task<JsonElement> Upload(string op,string request,object value){await Protocol.Json(ssl,gate,value,timeout.Token);return await Read("sharedUploadResult",request);}
    string r=Guid.NewGuid().ToString("D");var begin=await Upload("sharedUploadBegin",r,new{op="sharedUploadBegin",request=r,upload,name="phone.png",size=body.Length,sha256=digest});
    r=Guid.NewGuid().ToString("D");var chunk=await Upload("sharedUploadChunk",r,new{op="sharedUploadChunk",request=r,upload,offset=0,data=Convert.ToBase64String(body)});
    r=Guid.NewGuid().ToString("D");var end=await Upload("sharedUploadEnd",r,new{op="sharedUploadEnd",request=r,upload});string file=end.GetProperty("file").Str("id");uploadedId=file;
    Check(begin.Bool("ok")&&chunk.Bool("ok")&&end.Bool("ok")&&shared.Find(file)?.sha256==digest,"Authenticated mobile upload stores verified bytes without terminal input");
    r=Guid.NewGuid().ToString("D");await Protocol.Json(ssl,gate,new{op="sharedList",request=r},timeout.Token);var list=await Read("sharedList",r);
    Check(list.GetProperty("files").EnumerateArray().Any(x=>x.Str("id")==file),"Uploaded file appears in existing file box list");
    string dl=Guid.NewGuid().ToString("D");await Protocol.Json(ssl,gate,new{op="sharedOpen",request=dl,file},timeout.Token);await Read("sharedStart",dl);
    await Protocol.Json(ssl,gate,new{op="sharedRead",request=dl,offset=0},timeout.Token);var received=await Read("sharedChunk",dl);
    await Protocol.Json(ssl,gate,new{op="sharedRead",request=dl,offset=body.Length},timeout.Token);var final=await Read("sharedEnd",dl);
    Check(Convert.FromBase64String(received.Str("data")).SequenceEqual(body)&&final.Str("sha256")==digest,"Existing authenticated download returns the exact uploaded bytes");
   }
   Check(await Connect(cert,afterReady:async (stream,gate,token)=>{
    string request=Guid.NewGuid().ToString("D");
    await Protocol.Json(stream,gate,new{op="sharedUploadStatus",request,upload},token);
    while(true){var result=await Protocol.ReadJson(stream,token);if(result.Str("request")!=request)continue;
     Check(result.Str("type")=="sharedUploadResult"&&result.Str("state")=="published"&&result.GetProperty("file").Str("id")==uploadedId,"An authenticated reconnect recovers the exact published file with a status-only request");break;
    }
   }),"Upload receipt is accessible after a new authenticated connection");
   Check(!await Connect(cert,wrongPin:true),"Incorrect server certificate pin rejected");
   prior=File.ReadAllText(settingsPath);
   using(var locked=new FileStream(settingsPath,FileMode.Open,FileAccess.Read,FileShare.Read)){
    bool failed=false;try{id.Revoke();}catch(Exception e)when(e is IOException or UnauthorizedAccessException){failed=true;}
    Check(failed&&id.IsTrusted(Identity.Hash(cert))&&File.ReadAllText(settingsPath)==prior,"Failed revocation preserves the same active and persisted peer");
   }
   Check(!Directory.EnumerateFiles(directory,"settings.json.*.tmp").Any(),"Atomic settings cleanup removes abandoned temporary files after a normal write failure");
   id.Revoke();server.Disconnect();
   Check(!await Connect(cert),"Revoked certificate rejected");
   using var bytes=new MemoryStream(new byte[]{0x7f,0xff,0xff,0xff,1});
   bool rejected=false;try{await Protocol.ReadJson(bytes,CancellationToken.None);}catch(IOException){rejected=true;}
   Check(rejected,"Oversized protocol message rejected before allocation");
   Check(File.ReadAllBytes(Path.Combine(directory,"identity.dpapi"))[0]!=0x30,"Stored PC private key protected by DPAPI");
   for(int n=0;n<40&&!server.UpdateIdle;n++)await Task.Delay(50);Check(server.UpdateIdle,"Closed mobile connections release update gate");server.PauseForUpdate();Check(server.UpdateIdle,"Idle update stops accepting without terminal input");
  }catch(Exception e){lines.Add("FAIL "+e);failures++;}
  File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"self-test.txt"),lines);
  Environment.ExitCode=failures==0?0:1;
 }

}
