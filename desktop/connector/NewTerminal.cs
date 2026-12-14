using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
namespace TerminalLink;
internal static class NewTerminal {
 static readonly SemaphoreSlim gate=new(1,1);
 internal static async Task<(int pid,long started)?> Create(ConsoleTarget source,Func<List<TerminalWindow>> allowed,CancellationToken cancel){
  await gate.WaitAsync(cancel);Process? helper=null;
  try{
   bool Authorized()=>source.Valid&&allowed().Any(w=>w.Pid==source.Window.Pid&&w.Handle==source.Window.Handle);
   if(!Authorized())throw new IOException("공유 중인 터미널을 먼저 선택하세요.");
   if(!source.Window.Process.Equals("WindowsTerminal",StringComparison.OrdinalIgnoreCase))throw new IOException("새 탭 추가는 Windows Terminal에서 사용할 수 있습니다.");
   var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
   foreach(string arg in new[]{"--new-tab",source.Pid.ToString(),source.Started.ToString(),source.Window.Handle.ToString(),source.Window.Pid.ToString()})start.ArgumentList.Add(arg);
   helper=Process.Start(start)??throw new IOException("탭 추가를 준비하지 못했습니다.");_=helper.StandardError.ReadToEndAsync();
   string? ready=await helper.StandardOutput.ReadLineAsync(cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(10),cancel);
   if(ready!="located")throw new IOException(ready??"탭 추가 대상을 확인하지 못했습니다.");
   if(!Authorized())throw new IOException("선택한 탭의 공유가 해제되었습니다.");
   await helper.StandardInput.WriteLineAsync("confirm");await helper.StandardInput.FlushAsync(cancel);
   string? result=await helper.StandardOutput.ReadLineAsync(cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(10),cancel);
   if(result=="invoked")return null;
   if(result?.Split(':') is ["invoked",var pid,var started]&&int.TryParse(pid,out int p)&&long.TryParse(started,out long s))return (p,s);
   throw new IOException(result??"탭 추가 응답이 없습니다.");
  }catch(TimeoutException){throw new IOException("새 탭 확인이 지연되었습니다. 목록을 확인하세요.");}
  finally{
   if(helper!=null){try{helper.StandardInput.Close();if(!helper.HasExited){await Task.WhenAny(helper.WaitForExitAsync(),Task.Delay(1500));if(!helper.HasExited)helper.Kill();}}catch{}helper.Dispose();}
   gate.Release();
  }
 }
 // Capture the actual window's UIA tab set right at the click. Shell PIDs alone
 // cannot identify a tab when the same Terminal process owns several windows.
 static string[] TabIds(AutomationElement root){
  var tabs=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TabItem));
  return tabs.Cast<AutomationElement>().Select(TabId).ToArray();
 }
 static string TabId(AutomationElement tab)=>string.Join(".",tab.GetRuntimeId());
 internal static bool IsNewTab(string[] before,string[] after,string id)=>
  before.Length>0&&after.Length==before.Length+1&&!before.Contains(id)&&after.Contains(id)&&
  after.Distinct().Count()==after.Length&&before.All(after.Contains);
 static string Receipt(TerminalWindow window,AutomationElement root,string[] before,List<ConsoleTarget> previous){
  var clock=Stopwatch.StartNew();
  while(clock.ElapsedMilliseconds<4500&&Native.Valid(window)){
   Thread.Sleep(150);
   var ids=TabIds(root);
   if(ids.Length<=before.Length)continue;
   var added=ConsoleNative.Targets([window]).Where(t=>!previous.Any(old=>old.Id==t.Id)).ToArray();
   if(added.Length==0)continue;
   if(added.Length!=1||ids.Length!=before.Length+1)return "invoked";
   var candidate=added[0];
   using var verifier=new TerminalTabLocator();
   var actual=verifier.Find(candidate,false);
   if(actual.window.Handle!=window.Handle||!candidate.Valid)return "invoked";
   string tab=TabId(actual.tab);
   if(!IsNewTab(before,TabIds(root),tab)||!actual.tab.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var selected)||
      !((SelectionItemPattern)selected).Current.IsSelected)return "invoked";
   return $"invoked:{candidate.Pid}:{candidate.Started}";
  }
  return "invoked";
 }
 internal static void Agent(int pid,long started,long window,int owner){
  using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
  using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
  try{
   var w=TerminalWindows.Read(true).FirstOrDefault(w=>w.Handle==window&&w.Pid==owner)??throw new IOException("창이 변경되었습니다.");
   var target=new ConsoleTarget(w,pid,started,"");
   using var locator=new TerminalTabLocator();var located=locator.Find(target,false);
   var root=AutomationElement.FromHandle(new IntPtr(located.window.Handle));
   var button=root.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty,"NewTabButton"),new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton))));
   if(button==null||!button.Current.IsEnabled||!button.TryGetCurrentPattern(InvokePattern.Pattern,out var pattern))throw new IOException("이 창의 새 탭 버튼을 확인하지 못했습니다.");
   output.WriteLine("located");if(input.ReadLine()!="confirm"||!target.Valid||!Native.Valid(located.window))return;
   var previous=ConsoleNative.Targets([located.window]);
   if(!previous.Any(t=>t.Pid==pid&&t.Started==started))throw new IOException("선택한 탭이 변경되었습니다.");
   string[] before=TabIds(root);
   ((InvokePattern)pattern).Invoke();
   try{output.WriteLine(Receipt(located.window,root,before,previous));}
   catch{output.WriteLine("invoked");} // Invocation succeeded. Never trigger a second click to obtain a receipt.
  }catch(Exception e){try{output.WriteLine(e is IOException?e.Message:"탭 추가 실패: "+e.Message);}catch{}}
 }
}
