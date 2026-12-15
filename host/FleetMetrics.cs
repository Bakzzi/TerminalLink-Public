using System.Runtime.InteropServices;

namespace TerminalLink;

// System counters only. No process list, volume name, user name or path is sent.
internal sealed class FleetMetrics {
 [StructLayout(LayoutKind.Sequential)]
 struct MemoryStatus {
  internal uint length,load;
  internal ulong physical,availablePhysical,pageFile,availablePageFile,virtualBytes,availableVirtual,extended;
 }
 [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
 [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
 ulong lastIdle,lastTotal;
 long lastSample=-1;

 internal static int Used(ulong total,ulong free)=>total==0||free>total?-1:(int)Math.Round(100.0*(total-free)/total);
 internal int Cpu(ulong idle,ulong kernel,ulong user,long now){
  // Windows kernel time includes idle. Avoid averaging over parked connections.
  ulong total=kernel+user;
  int value=lastSample>=0&&now-lastSample<=30000&&total>lastTotal&&idle>=lastIdle?
   Used(total-lastTotal,idle-lastIdle):-1;
  lastIdle=idle;lastTotal=total;lastSample=now;
  return value;
 }
 internal (int cpu,int ram,int disk) Sample(){
  int cpu=GetSystemTimes(out var idle,out var kernel,out var user)?Cpu(idle,kernel,user,Environment.TickCount64):-1;
  var memory=new MemoryStatus{length=(uint)Marshal.SizeOf<MemoryStatus>()};
  int ram=GlobalMemoryStatusEx(ref memory)&&memory.load<=100?(int)memory.load:-1;
  int disk=-1;
  try{
   var system=new DriveInfo(Environment.SystemDirectory);
   disk=Used((ulong)system.TotalSize,(ulong)system.TotalFreeSpace);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){}
  return(cpu,ram,disk);
 }
}
