using System.ComponentModel;
using System.Diagnostics;
namespace TerminalLink;

// Both the desktop and the phone connector can create tabs in the same Windows session.
internal static class TerminalCreation {
 internal static bool IsTerminal(TerminalWindow w)=>w.Process.Equals("WindowsTerminal",StringComparison.OrdinalIgnoreCase);
 internal static bool CanStart(bool automatic,IEnumerable<TerminalWindow> windows)=>automatic&&!windows.Any(IsTerminal);
 internal static ProcessStartInfo FirstCommand(){
  // Do not resolve wt via the current working directory or accept a shell/command from the phone.
  var alias=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WindowsApps","wt.exe");
  return new(alias){UseShellExecute=false,WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),ArgumentList={"-w","new","new-tab"}};
 }
 static void StartFirst(){
  try{using var launcher=Process.Start(FirstCommand())??throw new IOException("Windows Terminal을 실행하지 못했습니다.");}
  catch(Win32Exception e){throw new IOException("Windows Terminal 설치와 Windows의 wt.exe 실행 별칭을 확인하세요.",e);}
 }
 internal static Task<string?> Open(ConsoleTarget? source,Func<List<TerminalWindow>> allowed,Func<bool> canStart,CancellationToken cancel)=>
  Run(source,()=>TerminalWindows.Read(true),allowed,canStart,ConsoleNative.Targets,t=>t.Valid,StartFirst,
   t=>NewTerminal.Create(t,allowed,cancel),cancel);
 internal static async Task<string?> Run(ConsoleTarget? source,Func<List<TerminalWindow>> windows,Func<List<TerminalWindow>> allowed,
  Func<bool> canStart,Func<List<TerminalWindow>,List<ConsoleTarget>> discovery,Func<ConsoleTarget,bool> valid,Action first,
  Func<ConsoleTarget,Task<(int pid,long started)?>> add,CancellationToken cancel,
  int attempts=40,string gateName=@"Local\TerminalLink.NewTab.v1"){
  using var gate=new Semaphore(1,1,gateName);
  if(!gate.WaitOne(0))throw new IOException("다른 기기에서 터미널을 열고 있습니다. 잠시 후 목록을 확인하세요.");
  EventWaitHandle? pending=null;bool launched=false;
  try{
   cancel.ThrowIfCancellationRequested();
   var hosts=windows().Where(IsTerminal).ToList();
   if(source==null){
    if(!CanStart(canStart(),hosts)||allowed().Count!=0)throw new IOException("터미널 목록이나 자동 공유 설정이 바뀌었습니다. 목록을 다시 확인하세요.");
   }else{
    hosts.RemoveAll(w=>!SameHost(w,source.OriginalWindow));
    if(hosts.Count==0||!valid(source))throw new IOException("선택한 Windows Terminal 탭을 다시 확인하세요.");
   }
   long since=DateTime.UtcNow.AddSeconds(-1).Ticks;
   (int pid,long started)? receipt=null;
   if(source==null){
    // Hold the first-launch lease across disconnects and late app activation.
    pending=new(false,EventResetMode.ManualReset,gateName+".Opening",out bool acquired);
    if(!acquired)throw new IOException("Windows Terminal 시작을 기다리고 있습니다. 목록이 자동으로 갱신됩니다.");
    first();launched=true;
   }
   else{
    receipt=await add(source);
    if(receipt==null)return null;
   }
   string? previous=null;
   // Do not retry an invocation. A newly started shell may precede the next sharing refresh.
   for(int i=0;i<attempts;i++){
    cancel.ThrowIfCancellationRequested();
    if(i!=0)await Task.Delay(200,cancel);
    var current=windows().Where(w=>IsTerminal(w)&&(source==null||SameHost(w,source.OriginalWindow))).ToList();
    if(current.Count>0){pending?.Dispose();pending=null;}
    if(source==null&&(current.Count>1||!canStart()))return null;
    var shared=allowed();
    var visible=current.Where(w=>shared.Any(s=>s.Handle==w.Handle&&SameHost(s,w))).ToList();
    if(visible.Count==0)continue;
    var added=discovery(visible).Where(t=>receipt is {} proof
     ?t.Pid==proof.pid&&t.Started==proof.started:t.Started>=since).Where(valid).Take(2).ToList();
    if(added.Count>1)return null;
    if(added.Count==0){previous=null;continue;}
    string id=added[0].Id;
    if(receipt!=null||id==previous)return id;
    previous=id;
   }
   return null;
  }finally{
   if(pending!=null){if(launched)_=ReleaseLater(pending);else pending.Dispose();}
   gate.Release();
  }
 }
 static async Task ReleaseLater(EventWaitHandle pending){
  using(pending)await Task.Delay(TimeSpan.FromSeconds(20));
 }
 static bool SameHost(TerminalWindow a,TerminalWindow b)=>a.Pid==b.Pid&&a.Started==b.Started;
}
