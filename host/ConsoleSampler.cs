using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TerminalLink;

// One read-only worker attaches to each requested console in order. It owns no
// input handle and is independent of every terminal's input process.
internal sealed class ConsoleSampler : IDisposable {
 internal sealed record Request(int pid,long started,bool full);
 internal sealed record Sample(int pid,long started,ConsoleFrame? frame,bool unchanged=false);
 // Adaptive batches omit terminals that are not due. Retain their IPC
 // baselines in both processes, with fixed space even when tabs come and go.
 internal sealed class Baselines {
  readonly Dictionary<(int pid,long started),(ConsoleFrame Frame,long Stamp)> frames=new();
  long stamp;
  internal ConsoleFrame? Get(Request request)=>frames.GetValueOrDefault((request.pid,request.started)).Frame;
  internal void Remember(Request request,ConsoleFrame? frame){
   var key=(request.pid,request.started);
   if(frame==null){frames.Remove(key);return;}
   frames[key]=(frame,++stamp);
   if(frames.Count>32)frames.Remove(frames.MinBy(item=>item.Value.Stamp).Key);
  }
  internal void Clear(){frames.Clear();stamp=0;}
 }
 Process? worker;
 readonly Baselines previous=new();
#if TESTING
 internal int WorkerPid=>worker?.Id??0;
#endif

 internal async Task<Sample[]> Read(Request[] requests,CancellationToken cancel){
  if(requests.Length==0)return [];
  var results=new List<Sample>(requests.Length);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
  deadline.CancelAfter(TimeSpan.FromSeconds(4));
  try{
   if(worker==null||worker.HasExited){Dispose();worker=Start();}
   await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(requests).AsMemory(),deadline.Token);
   await worker.StandardInput.FlushAsync(deadline.Token);
   foreach(var request in requests){
    string? line=await worker.StandardOutput.ReadLineAsync(deadline.Token);
    var sample=line==null?null:JsonSerializer.Deserialize<Sample>(line);
    if(!Belongs(request,sample))throw new IOException("터미널 읽기 대상이 변경되었습니다.");
    if(sample!.unchanged){
     if(previous.Get(request) is not {} known)throw new IOException("터미널 읽기 기준을 확인할 수 없습니다.");
     sample=sample with{frame=known};
    }
    previous.Remember(request,sample.frame);
    results.Add(sample!);
   }
  }catch(OperationCanceledException)when(!cancel.IsCancellationRequested){Dispose();}
  catch(Exception e)when(e is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception){Dispose();}
  return results.ToArray();
 }
 internal static bool Belongs(Request request,Sample? sample)=>sample!=null&&sample.pid==request.pid&&sample.started==request.started&&
  (sample.frame==null||!sample.unchanged&&sample.frame.session==Session(request));
 internal static Sample Pack(Request request,ConsoleFrame? frame,ConsoleFrame? prior)=>frame!=null&&prior!=null&&frame.SameAs(prior)
  ?new(request.pid,request.started,null,true):new(request.pid,request.started,frame);
 static string Session(Request request)=>FormattableString.Invariant($"{request.pid}:{request.started}");
 static Process Start(){
  var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
   RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
  start.ArgumentList.Add("--console-sampler");
  var process=Process.Start(start)??throw new IOException("백그라운드 터미널 읽기를 시작할 수 없습니다.");
  _=process.StandardError.ReadToEndAsync();return process;
 }
 public void Dispose(){
  previous.Clear();
  var process=worker;worker=null;if(process==null)return;
  try{process.StandardInput.Close();if(!process.WaitForExit(250))process.Kill();}catch{}
  process.Dispose();
 }
 internal static void Agent(){
  using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
  using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
  var previous=new Baselines();
  string? line;
  while((line=input.ReadLine())!=null){
   if(line.Length>ConsoleNative.InputLineLimit)return;
   var requests=JsonSerializer.Deserialize<Request[]>(line);
   if(requests==null||requests.Length>32)return;
   foreach(var request in requests){
    var frame=Capture(request);
    output.WriteLine(JsonSerializer.Serialize(Pack(request,frame,previous.Get(request))));
    previous.Remember(request,frame);
   }
  }
 }
 static ConsoleFrame? Capture(Request request){
  bool attached=false;var handle=new IntPtr(-1);
  try{
   using var process=Process.GetProcessById(request.pid);
   bool Current()=>!process.HasExited&&process.StartTime.ToUniversalTime().Ticks==request.started;
   if(!Current()||!TerminalWindows.SameUser(process)||!ConsoleNative.AttachConsole((uint)request.pid))return null;
   attached=true;ConsoleNative.IgnoreConsoleInterrupts();
   handle=ConsoleNative.CreateFile("CONOUT$",0x80000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
   if(handle==new IntPtr(-1)||!Current())return null;
   var frame=ConsoleNative.Read(handle,request.full);
   return Current()?frame with{session=Session(request)}:null;
  }catch(Exception e)when(e is IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception){return null;}
  finally{if(handle!=new IntPtr(-1))ConsoleNative.CloseHandle(handle);if(attached)ConsoleNative.FreeConsole();}
 }
}
