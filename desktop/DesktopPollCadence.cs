namespace TerminalLink;

internal static class DesktopPollCadence {
 internal static int Next(int current,int active,int idleMaximum,bool hot)=>
  hot?active:Math.Min(idleMaximum,Math.Max(current,active)*2);
 internal static TimeSpan Selected(TimeSpan current,bool hot,bool foreground)=>
  TimeSpan.FromMilliseconds(Next((int)current.TotalMilliseconds,500,foreground?2000:3000,hot));
 internal static TimeSpan Background(TimeSpan current,bool hot)=>
  TimeSpan.FromMilliseconds(Next((int)current.TotalMilliseconds,1000,2000,hot));
}

// Dispatcher-owned. An earlier selection may finish after a newer selection.
// A completion only asks the current tab to read again, never publishes data.
internal sealed class SelectionReadSchedule {
 long active=-1,watched=-1;
 Task? pending;
 internal bool Active(long version)=>active==version;
 internal void Begin(long version){
  active=version;
  if(watched!=version){watched=version;pending=null;}
 }
 internal bool End(long version){
  if(active!=version)return false;
  active=-1;return true;
 }
 internal void Watch(long version,Task ready,Func<bool> current,Action refresh){
  if(version!=watched||ReferenceEquals(pending,ready))return;
  pending=ready;_=Observe();
  async Task Observe(){
   try{await ready;}catch(Exception){/* The regular reader handles a failed lookup. */}
   if(watched!=version||!ReferenceEquals(pending,ready))return;
   pending=null;
   if(current())refresh();
  }
 }
}
