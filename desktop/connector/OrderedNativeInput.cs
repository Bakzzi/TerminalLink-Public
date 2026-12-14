using System.Text.Json;
namespace TerminalLink;

// One ordered writer for terminal keys and acknowledged conversation messages.
// It never reads screen text, resolves history, clears a draft or retries input.
internal sealed class OrderedNativeInput(Action<JsonElement> write,Func<bool> pending,Action current,Func<long>? clock=null,Action<int>? delay=null) {
 internal sealed class WriterUnavailable():IOException("같은 터미널에 다른 입력을 처리 중입니다. 완료 후 다시 시도해 주세요.");
 // Desktop and the connector use separate workers for reading and delivery.
 // The native console, rather than the worker or connection, owns write order.
 internal static Mutex ConsoleGate(int pid,long started)=>new(false,FormattableString.Invariant($@"Local\TerminalLink.NativeInput.{pid}.{started}"));
 internal static T WhileWriting<T>(Mutex gate,Func<T> operation,int waitMilliseconds=5000){
  try{if(!gate.WaitOne(waitMilliseconds))throw new WriterUnavailable();}
  catch(AbandonedMutexException){gate.ReleaseMutex();throw new WriterUnavailable();}
  try{return operation();}finally{gate.ReleaseMutex();}
 }
 readonly Func<long> now=clock??(()=>Environment.TickCount64);
 readonly Action<int> wait=delay??Thread.Sleep;
 // An unread key is not an acknowledgement. Require quiet after the last
 // observed key, and fail closed on a stalled queue instead of appending Enter.
 internal static void AwaitDrain(Func<bool> pending,Func<long> now,Action<int> wait,int quietMs,int timeoutMs=4000){
  long start=now();
  while(true){
   bool busy=pending();
   if(now()-start>=timeoutMs)throw new IOException("터미널 입력이 지연되고 있습니다. 입력칸을 확인해 주세요.");
   if(!busy){
    if(quietMs==0)return;
    wait(quietMs);
    if(!pending())return;
   }
   wait(10);
  }
 }
 bool afterText;
 internal void Send(JsonElement message)=>Send(message,null);
 internal void Send(JsonElement message,Action? checkReceiver){
  current();
  bool submit=afterText&&message.Str("op")=="key"&&message.Str("key")=="ENTER"&&!message.Bool("ctrl")&&!message.Bool("alt")&&!message.Bool("shift");
  if(submit){
   AwaitDrain(pending,now,wait,350);
   current();
  }
  checkReceiver?.Invoke();
  write(message);
  afterText=message.Str("op")=="text"&&message.Str("text").Length>0;
  // Consumption by Windows does not establish acceptance by the application.
  if(submit)AwaitDrain(pending,now,wait,0,1500);
 }
}
