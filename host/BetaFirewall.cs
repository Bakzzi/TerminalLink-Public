#if TERMINALLINK_BETA
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;

namespace TerminalLink;

// A grant is only valid for one listening process and the local IPv4 network it selected.
internal sealed record LanScope(string Address, int Port, string Network, int Prefix, string Mask, string Adapter, string NicName="", string Fingerprint="") {
 internal static LanScope? From(IPAddress ip,int port,int prefix,string adapter) {
  if(ip.AddressFamily!=AddressFamily.InterNetwork||port is <1024 or >65535||prefix is <1 or >31)return null;
  var bytes=ip.GetAddressBytes();
  int minimum=bytes[0]==10?8:bytes[0]==172&&bytes[1] is >=16 and <=31?12:bytes[0]==192&&bytes[1]==168?16:32;
  if(prefix<minimum)return null;
  var mask=new byte[4];
  for(int i=0;i<4;i++){
   mask[i]=(byte)(255<<(8-Math.Clamp(prefix-8*i,0,8)));
   bytes[i]&=mask[i];
  }
  return new(ip.ToString(),port,new IPAddress(bytes).ToString(),prefix,new IPAddress(mask).ToString(),adapter);
 }
 internal static LanScope? Find(string host,int port) {
  if(!IPAddress.TryParse(host,out var ip)||ip.AddressFamily!=AddressFamily.InterNetwork||ip.ToString()!=host)return null;
  var matches=new List<LanScope>();
  foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
   if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)continue;
   foreach(var addr in nic.GetIPProperties().UnicastAddresses)
    if(addr.Address.Equals(ip)&&addr.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred&&
       From(ip,port,addr.PrefixLength,nic.Id) is {} scope){
     var profiles=Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles()
       .Where(p=>p.NetworkAdapter?.NetworkAdapterId.ToString("B").Equals(nic.Id,StringComparison.OrdinalIgnoreCase)==true
                 ||p.NetworkAdapter?.NetworkAdapterId.ToString("D").Equals(nic.Id,StringComparison.OrdinalIgnoreCase)==true)
       .Select(p=>p.ProfileName).Distinct().ToArray();
     if(profiles.Length==1)matches.Add(scope with{NicName=nic.Name,Fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profiles[0])))});
    }
  }
  return matches.Count==1?matches[0]:null;
 }
}

internal static class BetaFirewall {
 internal const string Command="--beta-lan-grant",RevokeCommand="--beta-lan-revoke";
 const string Marker="TerminalLink Beta · 같은 네트워크의 휴대폰 연결 대기 중에만 사용";
 internal const int Removed=0,Invalid=2,Denied=3,Changed=4,RemoveFailed=5;
 internal static string EventName(Guid id,string purpose)=>@"Local\TerminalLink.Beta.LAN."+id.ToString("N")+"."+purpose;
 // A stable per-executable name lets the next run detect an interrupted cleanup.
 internal static string RuleName=>"TerminalLink Beta LAN "+Convert.ToHexString(SHA256.HashData(
  Encoding.UTF8.GetBytes(Environment.ProcessPath!.ToUpperInvariant())))[..20];
 internal static string Message(int code)=>code switch {
  Removed=>"임시 방화벽 허용을 해제했습니다.",
  Invalid=>"연결 주소나 포트가 바뀌었습니다. 연결 대기를 다시 시작하세요.",
  Changed=>"네트워크가 바뀌어 임시 방화벽 허용을 해제했습니다.",
  RemoveFailed=>"규칙 삭제를 확인하지 못했습니다. ‘방화벽 해제’를 눌러 다시 확인하세요.",
  _=>"임시 방화벽 규칙을 확인하지 못했습니다. Windows 관리자 권한과 네트워크 정책을 확인하세요."
 };

 [DllImport("iphlpapi.dll")]
 static extern uint GetExtendedTcpTable(IntPtr table,ref int length,bool sorted,int family,int kind,int reserved);
 // TCP_TABLE_OWNER_PID_LISTENER, IPv4 MIB_TCPROW_OWNER_PID.
 internal static bool Listening(int pid,int port) {
  int length=0;
  GetExtendedTcpTable(IntPtr.Zero,ref length,false,2,3,0);
  if(length<4)return false;
  var ptr=Marshal.AllocHGlobal(length);
  try{
   if(GetExtendedTcpTable(ptr,ref length,false,2,3,0)!=0)return false;
   int count=Marshal.ReadInt32(ptr);
   if(count>(length-4)/24)return false;
   for(int i=0;i<count;i++){
    int p=4+24*i;
    if(Marshal.ReadInt32(ptr,p+20)==pid&&Marshal.ReadInt32(ptr,p+4)==0&&
       ((Marshal.ReadByte(ptr,p+8)<<8)|Marshal.ReadByte(ptr,p+9))==port)return true;
   }
   return false;
  }finally{Marshal.FreeHGlobal(ptr);}
 }

 internal static dynamic Draft(LanScope scope,int profiles) {
  if(profiles is <1 or >7)throw new InvalidOperationException();
  dynamic rule=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule",true)!)!;
  rule.Name=RuleName;
  rule.Description=Marker;
  rule.Interfaces=new object[]{scope.NicName};
  rule.ApplicationName=Environment.ProcessPath!;
  rule.Protocol=6;
  rule.Direction=1;
  rule.LocalAddresses=scope.Address;
  rule.LocalPorts=scope.Port.ToString();
  rule.RemoteAddresses=scope.Network+"/"+scope.Mask;
  rule.Profiles=profiles;
  rule.EdgeTraversal=false;
  rule.Action=1;
  rule.Enabled=true;
  return rule;
 }
 internal static bool Matches(object candidate,LanScope scope,int profiles) {
  dynamic r=candidate;
  return Owned(candidate)&&r.Interfaces is Array nics&&nics.Length==1&&string.Equals((string)nics.GetValue(0)!,scope.NicName,StringComparison.OrdinalIgnoreCase)
   &&r.Enabled&&r.Direction==1&&r.Action==1&&r.Protocol==6&&!r.EdgeTraversal&&r.Profiles==profiles
   &&r.LocalPorts==scope.Port.ToString()&&(r.LocalAddresses==scope.Address||r.LocalAddresses==scope.Address+"/255.255.255.255")
   &&r.RemoteAddresses==scope.Network+"/"+scope.Mask;
 }

 // Keep cleanup in the same elevated process that added the rule. A failed readback or
 // a closed connector after UAC must take the same cleanup path as a normal stop.
 internal static int WithRule(Action add,Func<bool> verified,Func<int> watch,Func<bool> remove) {
  int result=Denied;
  try{
   add();
   if(verified())result=watch();
  }catch{result=Denied;}
  finally{
   bool cleared=false;
   for(int i=0;i<3&&!cleared;i++){
    if(i!=0)Thread.Sleep(150);
    try{cleared=remove();}catch{}
   }
   if(!cleared)result=RemoveFailed;
  }
  return result;
 }
 static object? Lookup(dynamic rules,string name) {
  try{return rules.Item(name);}
  catch(Exception ex)when(ex.HResult==unchecked((int)0x80070002)){return null;}
 }

 static bool Owned(object candidate) {
  dynamic r=candidate;
  return r.Name==RuleName&&r.Description==Marker&&string.Equals((string)r.ApplicationName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase);
 }
 static dynamic Policy()=>Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
 internal static bool Present() => Lookup(Policy().Rules,RuleName)!=null;
 static bool RemoveOwned(dynamic rules) {
  object? rule=Lookup(rules,RuleName);
  if(rule==null)return true;
  if(!Owned(rule))return false;
  try{((dynamic)rule).Enabled=false;}catch{/* Removal below is authoritative. */}
  rules.Remove(RuleName);
  return Lookup(rules,RuleName)==null;
 }
 internal static int Serve(string[] args) {
  try{
   if(args.Length==1&&args[0]==RevokeCommand)return RemoveOwned(Policy().Rules)?Removed:RemoveFailed;
   if(args.Length!=9||args[0]!=Command||!int.TryParse(args[1],out int pid)||!long.TryParse(args[2],out long ticks)||
      !int.TryParse(args[4],out int port)||!int.TryParse(args[5],out int prefix)||
      !Guid.TryParseExact(args[7],"N",out var id))return Invalid;
   using var user=WindowsIdentity.GetCurrent();
   if(!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))return Denied;
   using var owner=Process.GetProcessById(pid);
   using var self=Process.GetCurrentProcess();
   if(owner.SessionId!=self.SessionId||owner.StartTime.ToUniversalTime().Ticks!=ticks||
      !string.Equals(owner.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return Invalid;
   using var stop=EventWaitHandle.OpenExisting(EventName(id,"stop"));
   using var ready=EventWaitHandle.OpenExisting(EventName(id,"ready"));
   if(stop.WaitOne(0)||owner.HasExited)return Removed;
   var scope=LanScope.Find(args[3],port);
   if(scope==null||scope.Prefix!=prefix||scope.Adapter!=args[6]||scope.Fingerprint!=args[8]||stop.WaitOne(0)||owner.HasExited||!Listening(pid,port))return Invalid;
   dynamic policy=Policy();
   int profiles=policy.CurrentProfileTypes;
   if((int)policy.LocalPolicyModifyState!=0)return Denied;
   dynamic rules=policy.Rules;
   string name=RuleName;
   if(Lookup(rules,name)!=null)return Denied;
   object rule=Draft(scope,profiles);
   bool Live()=>!stop.WaitOne(0)&&!owner.HasExited&&Listening(pid,port)
                &&LanScope.Find(scope.Address,port)==scope&&(int)policy.CurrentProfileTypes==profiles;
   int result=WithRule(
    ()=>{if(!Live())throw new OperationCanceledException();rules.Add((dynamic)rule);},
    ()=>Matches((object)rules.Item(name),scope,profiles),
    ()=>{
     if(!Live())return stop.WaitOne(0)||owner.HasExited?Removed:Changed;
     ready.Set();
     while(!stop.WaitOne(1000)&&!owner.HasExited){
      if(!Live())return stop.WaitOne(0)||owner.HasExited?Removed:Changed;
      if(!Matches((object)rules.Item(name),scope,profiles))return Denied;
     }
     return Removed;
    },
    ()=>RemoveOwned(rules));
   return result==Denied&&stop.WaitOne(0)?Removed:result;
  }catch{return Denied;}
 }
}

// The connector stays unelevated. Only the rule owner requests elevation.
internal sealed class LanControl {
 internal readonly Button Button=ConnectorTheme.Button("방화벽 설정");
 readonly MainForm form;
 readonly Action<string> log;
 readonly Func<LanScope?> target;
 EventWaitHandle? current;
 bool residual,closing;
 internal bool Busy=>current!=null;
 internal LanControl(MainForm form,Action<string> log,Func<LanScope?> target){
  this.form=form;this.log=log;this.target=target;
  Button.Name="betaFirewall";
  Button.Click+=(_,_)=>Toggle();
 }
 internal static ConnectorDialog Confirmation(LanScope scope)=>new("방화벽 설정",
  $"같은 네트워크에서 휴대폰 연결을 허용할까요?\n\n허용 범위  {scope.Network}/{scope.Prefix}\n이 PC  {scope.Address} · TCP {scope.Port}\n\nTerminalLink Beta에만 적용합니다. 연결 대기를 중지하거나 앱을 닫으면 허용이 해제됩니다. 신뢰하는 네트워크에서만 허용하세요.\n\nWindows 관리자 확인 창이 열립니다.",
  true,"임시 허용");
 internal bool EnsureClear(){
  if(Busy){log("이전 방화벽 설정을 정리하고 있습니다. 잠시 기다려 주세요.");return false;}
  try{residual=BetaFirewall.Present();}
  catch{log("Windows 방화벽 상태를 확인할 수 없습니다.");return false;}
  Button.Text=residual?"방화벽 해제":"방화벽 설정";
  if(residual)log("이전 임시 규칙이 남아 있습니다. ‘방화벽 해제’를 누른 후 연결 대기를 시작하세요.");
  return !residual;
 }
 internal void Stop(){
  if(current==null)return;
  Button.Enabled=false;
  Button.Text="해제 중…";
  current.Set();
 }
 internal bool DeferClose(CloseReason reason){
  if(!Busy)return false;
  if(closing&&reason==CloseReason.UserClosing)return true;
  closing=true;Stop();
  return reason==CloseReason.UserClosing;
 }
 async void Toggle(){
  if(Busy){Stop();return;}
  LanScope? scope=null;
  if(!residual){
   try{scope=target();}catch(Exception){/* report an unusable local adapter below */}
   if(scope==null){
    ConnectorDialog.Notice(form,"연결 대기 중이면 먼저 중지하세요. 이 PC의 로컬 IPv4 주소를 입력하고 연결 대기를 시작하세요.\n외부 주소와 도메인에는 임시 규칙을 만들지 않습니다.","방화벽 설정");
    return;
   }
   using var dialog=Confirmation(scope);
   if(dialog.ShowDialog(form)!=DialogResult.Yes)return;
  }
  var id=Guid.NewGuid();
  string message="";
  Button.Enabled=false;
  Button.Text=residual?"해제 중…":"설정 중…";
  try {
   using var stop=new EventWaitHandle(false,EventResetMode.ManualReset,BetaFirewall.EventName(id,"stop"),out bool first);
   using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,BetaFirewall.EventName(id,"ready"),out bool second);
   if(!first||!second||scope!=null&&scope!=target())throw new InvalidOperationException();
   current=stop;
   using var parent=Process.GetCurrentProcess();
   var info=new ProcessStartInfo(Environment.ProcessPath!){
    UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden,
    WorkingDirectory=AppContext.BaseDirectory,ErrorDialog=false
   };
   if(scope==null)info.ArgumentList.Add(BetaFirewall.RevokeCommand);
   else foreach(var argument in new[]{BetaFirewall.Command,parent.Id.ToString(),parent.StartTime.ToUniversalTime().Ticks.ToString(),
     scope.Address,scope.Port.ToString(),scope.Prefix.ToString(),scope.Adapter,id.ToString("N"),scope.Fingerprint})info.ArgumentList.Add(argument);
   using var helper=await Task.Run(()=>Process.Start(info)??throw new InvalidOperationException());
   try{
    var exit=Task.Run(()=>{helper.WaitForExit();return helper.ExitCode;});
    var startup=Stopwatch.StartNew();
    while(!exit.IsCompleted&&!stop.WaitOne(0)&&!ready.WaitOne(0)){
     if(startup.Elapsed>TimeSpan.FromSeconds(15)){Stop();log("Windows의 응답이 늦어 임시 허용을 취소하고 있습니다.");break;}
     await Task.WhenAny(exit,Task.Delay(150));
    }
    if(scope!=null&&!closing&&!exit.IsCompleted&&!stop.WaitOne(0)){
     Button.Enabled=true;Button.Text="방화벽 해제";Button.BackColor=ConnectorTheme.Primary;
     log($"같은 네트워크 임시 허용 · {scope.Network}/{scope.Prefix} · TCP {scope.Port} · 휴대폰에서 연결하거나 QR로 등록하세요.");
    }
    message=BetaFirewall.Message(await exit);
   }finally{stop.Set();}
  }catch(Win32Exception e)when(e.NativeErrorCode==1223){message="관리자 승인을 취소했습니다. 방화벽 설정은 바뀌지 않았습니다.";}
  catch{message="방화벽 설정을 완료하지 못했습니다. 연결 대기 상태와 Windows 권한을 확인하세요.";}
  finally{
   current=null;
   if(!form.IsDisposed){
    try{residual=BetaFirewall.Present();}catch{residual=true;}
    if(residual)message=BetaFirewall.Message(BetaFirewall.RemoveFailed);
    Button.Enabled=true;Button.Text=residual?"방화벽 해제":"방화벽 설정";Button.BackColor=ConnectorTheme.ButtonColor;
    log(message);
    if(residual)ConnectorDialog.Notice(form,message,"방화벽 설정 확인");
    if(closing){
     closing=false;
     if(!residual)form.BeginInvoke((Action)form.Close);
    }
   }
  }
 }
}
#endif
