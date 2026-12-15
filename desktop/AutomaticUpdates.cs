using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace TerminalLink;

// Local publication only. No network URL, shell command or destination is accepted
// from the manifest. The directory inherits the current user's LocalAppData ACL.
internal static class AutomaticUpdates {
#if AUTOUPDATE_TEST
 internal const string Product="fixture",Exe="Fixture.exe",DirectoryName="TerminalLinkUpdateFixture";
#elif DESKTOP
 internal const string Product="desktop",Exe="TerminalLink-Desktop.exe",DirectoryName="TerminalLinkDesktopPreview";
#else
 internal const string Product="connector",Exe="TerminalLink-PC.exe",DirectoryName="TerminalLink";
#endif
 internal sealed record Release(string product,string version,string sha256,long size,string commit);
 internal sealed record Plan(Release release,int pid,long started,string previousHash,string[] args,string ticket);
 sealed class NotNewException:IOException{}
 sealed class InvalidReleaseException(string detail):IOException(detail){}
#if AUTOUPDATE_TEST
 internal static string Install=>Environment.GetEnvironmentVariable("TERMINALLINK_UPDATE_FIXTURE")??throw new IOException("Missing isolated fixture directory");
#else
 internal static string Install=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",DirectoryName);
#endif
 internal static string Root=>Path.Combine(Install,"automatic-updates");
 static string Catalog=>Path.Combine(Root,"release.json");
 static long checkedAt;static bool checking;static Process? updateWorker;static string rejected="";
 internal static bool Installed=>string.Equals(Path.GetFullPath(Environment.ProcessPath!),Path.Combine(Install,Exe),StringComparison.OrdinalIgnoreCase);
 internal static string Hash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input));}
 internal static void NoLinks(string path){for(var p=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!);p!=null;p=p.Parent)if(p.Exists&&(p.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked update directory rejected");if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked update file rejected");}
 internal static Release Read(string catalog,string product,Version installed){
  NoLinks(catalog);if(new FileInfo(catalog).Length>8192)throw new InvalidReleaseException("업데이트 정보가 너무 큽니다.");
  var r=JsonSerializer.Deserialize<Release>(File.ReadAllText(catalog))??throw new InvalidReleaseException("업데이트 정보가 비어 있습니다.");
  if(r.product!=product||!Version.TryParse(r.version,out var v)||!System.Text.RegularExpressions.Regex.IsMatch(r.sha256??"","^[A-F0-9]{64}$")||r.size<1||r.size>512L*1024*1024||!System.Text.RegularExpressions.Regex.IsMatch(r.commit??"","^[a-f0-9]{40}$"))throw new InvalidReleaseException("업데이트 정보 형식이 올바르지 않습니다.");if(v<=installed)throw new NotNewException();return r;
 }
 internal static void VerifyBundle(string path,Release r){NoLinks(path);if(new FileInfo(path).Length!=r.size||Hash(path)!=r.sha256)throw new InvalidReleaseException("업데이트 파일 검증에 실패했습니다.");}
 internal static void CheckSpace(string bundle,long installedBytes,long available){
  using var zip=ZipFile.OpenRead(bundle);
  // The worker and the rollback copy can both require an additional installed EXE.
  long required=checked(zip.Entries.Sum(e=>e.Length)+installedBytes*2);
  if(available<required)throw new IOException("업데이트에 필요한 디스크 공간을 확보할 때까지 기다립니다.");
 }
 internal static void Extract(string bundle,string target,string exe){
  NoLinks(Path.Combine(target,"placeholder"));Directory.CreateDirectory(target);
  using var zip=ZipFile.OpenRead(bundle);long total=0;var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var e in zip.Entries){
   string n=e.FullName.Replace('\\','/');if(n.EndsWith('/'))continue;
   bool allowed=n==exe||n=="LICENSE"||n=="THIRD_PARTY_NOTICES.md"||System.Text.RegularExpressions.Regex.IsMatch(n,"^licenses/[A-Za-z0-9_.-]+$");
   if(!allowed||!names.Add(n)||e.Length<0||(total+=e.Length)>700L*1024*1024)throw new IOException("Unexpected update entry");
   string dest=Path.Combine(target,n.Replace('/',Path.DirectorySeparatorChar));NoLinks(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);e.ExtractToFile(dest,true);
  }
  if(!names.Contains(exe)||!names.Contains("LICENSE")||!names.Contains("THIRD_PARTY_NOTICES.md"))throw new IOException("Incomplete update bundle");
 }
 internal static async Task ConfirmClose(Func<Task<bool>> close,Action cancel){
  bool closing=false;
  try{closing=await close();}
  finally{if(!closing)cancel();}
 }
 internal static async Task Check(Func<bool> idle,Func<string> save,Func<Task<bool>> close,Action<string> notice){
  if(!Installed||checking||Environment.TickCount64-checkedAt<15000||!File.Exists(Catalog)||File.Exists(Path.Combine(Root,"disabled")))return;
  if(updateWorker is {} running){
   if(!running.HasExited)return;
   running.Dispose();updateWorker=null;
  }
  checkedAt=Environment.TickCount64;if(!idle())return;checking=true;
  try{
   string stamp=File.GetLastWriteTimeUtc(Catalog).Ticks.ToString();if(stamp==rejected)return;
   Release r;
   try{r=await Task.Run(()=>{var release=Read(Catalog,Product,Version.Parse(FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion!));VerifyBundle(Path.Combine(Root,release.sha256+".zip"),release);return release;});}
   catch(Exception e)when(e is InvalidReleaseException or JsonException or NotNewException){rejected=stamp;throw;}
   await Task.Run(()=>CheckSpace(Path.Combine(Root,r.sha256+".zip"),new FileInfo(Environment.ProcessPath!).Length,new DriveInfo(Path.GetPathRoot(Install)!).AvailableFreeSpace));
   if(File.Exists(Path.Combine(Root,r.sha256+".attempted"))||!idle())return;
   string ticket=Guid.NewGuid().ToString("N"),worker=Path.Combine(Root,"worker.exe");NoLinks(worker);
   File.Copy(Environment.ProcessPath!,worker,true);
   using var me=Process.GetCurrentProcess();
   var plan=new Plan(r,me.Id,me.StartTime.ToUniversalTime().Ticks,Hash(Environment.ProcessPath!),Environment.GetCommandLineArgs().Skip(1).ToArray(),ticket);
   File.WriteAllText(Path.Combine(Root,"resume-pending.json"),save());
   File.WriteAllText(Path.Combine(Root,"plan.json"),JsonSerializer.Serialize(plan));
   var start=new ProcessStartInfo(worker){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};start.ArgumentList.Add("--apply-local-update");start.ArgumentList.Add(ticket);
   updateWorker=Process.Start(start)??throw new IOException("Could not start updater");
   await ConfirmClose(close,()=>File.WriteAllText(Path.Combine(Root,ticket+".cancelled"),"cancelled"));
  }catch(NotNewException){}catch(Exception e){notice("자동 업데이트 대기: "+e.Message);}finally{checking=false;}
 }
 internal static string? Resume(){if(!Installed)return null;string path=Path.Combine(Root,"resume.json");try{NoLinks(path);if(!File.Exists(path)||new FileInfo(path).Length>65536)return null;var s=File.ReadAllText(path);File.Delete(path);return s;}catch{return null;}}
 internal static void Healthy(){
  if(!Installed)return;try{string file=Path.Combine(Root,"health-request.json");if(!File.Exists(file))return;NoLinks(file);var p=JsonSerializer.Deserialize<Plan>(File.ReadAllText(file));if(p!=null&&Version.Parse(p.release.version)==Version.Parse(FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion!))File.WriteAllText(Path.Combine(Root,p.ticket+".healthy"),"ok");}catch{}
 }
 internal static bool Handle(string[] args){
  if(args.Length!=2||args[0]!="--apply-local-update")return false;
  try{Apply(args[1]);}catch(Exception e){
   try{File.WriteAllText(Path.Combine(Root,"last-result.json"),JsonSerializer.Serialize(new{ok=false,error=e.Message}));}catch{}
   try{Recover(args[1]);}catch{}
   Environment.ExitCode=1;
  }return true;
 }
 static void Apply(string ticket){
  if(!System.Text.RegularExpressions.Regex.IsMatch(ticket,"^[a-f0-9]{32}$")||!string.Equals(Environment.ProcessPath,Path.Combine(Root,"worker.exe"),StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid updater invocation");
  NoLinks(Path.Combine(Root,"plan.json"));var p=JsonSerializer.Deserialize<Plan>(File.ReadAllText(Path.Combine(Root,"plan.json")))??throw new IOException("Missing plan");if(p.ticket!=ticket||p.release.product!=Product)throw new IOException("Invalid update plan");
  string target=Path.Combine(Install,Exe),bundle=Path.Combine(Root,p.release.sha256+".zip"),prepared=Path.Combine(Root,"prepared-"+ticket),backup=Path.Combine(Root,"previous.exe");
  NoLinks(target);NoLinks(backup);if(Hash(Environment.ProcessPath!)!=p.previousHash||Hash(target)!=p.previousHash)throw new IOException("Installed version changed");
  VerifyBundle(bundle,p.release);
  try{ApplyPrepared(p,target,prepared,backup,bundle);}finally{RemovePrepared(prepared);}
 }
 // A reader can reopen the executable between an exclusive probe and the
 // rename. Retry the actual operation only for transient Windows file locks.
 static void WhileLocked(Action attempt){
  var timer=Stopwatch.StartNew();
  while(true){
   try{attempt();return;}
   catch(IOException e)when((e.HResult&0xffff) is 32 or 33 or 1224 && timer.ElapsedMilliseconds<5000){Thread.Sleep(100);}
  }
 }
#if AUTOUPDATE_TEST
 internal static Action? BeforeRename;
#endif
 internal static void Swap(string incoming,string target,string expected,string replacement,string? cancelled){
  WhileLocked(()=>{
   NoLinks(incoming);NoLinks(target);
   // Recheck both sides on every attempt. Never replace a different install
   // or a source that changed while we waited.
   using(var current=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
    if(Convert.ToHexString(SHA256.HashData(current))!=expected)throw new IOException("Installed executable changed");
   }
   if(Hash(incoming)!=replacement)throw new IOException("Prepared executable changed");
   if(cancelled!=null&&File.Exists(cancelled))throw new IOException("Update cancelled while application was busy");
#if AUTOUPDATE_TEST
   BeforeRename?.Invoke();
#endif
   try{File.Move(incoming,target,true);}
   catch(UnauthorizedAccessException){
    // Windows can report access denied for a rename while another handle
    // denies deletion. Only retry if an exclusive open confirms a lock.
    using var probe=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
    throw;
   }
  });
 }
 static void ApplyPrepared(Plan p,string target,string prepared,string backup,string bundle){
  string ticket=p.ticket;
  Extract(bundle,prepared,Exe);
  string incoming=Path.Combine(prepared,Exe);if(Version.Parse(FileVersionInfo.GetVersionInfo(incoming).FileVersion!)!=Version.Parse(p.release.version)||Version.Parse(p.release.version)<=Version.Parse(FileVersionInfo.GetVersionInfo(target).FileVersion!))throw new IOException("Executable version mismatch");
  string cancelled=Path.Combine(Root,ticket+".cancelled");
  try{
   using var parent=Process.GetProcessById(p.pid);
   if(parent.StartTime.ToUniversalTime().Ticks!=p.started||!string.Equals(parent.MainModule?.FileName,target,StringComparison.OrdinalIgnoreCase))throw new IOException("Parent identity changed");
   long until=Environment.TickCount64+60000;
   while(!parent.WaitForExit(250)){
    if(File.Exists(cancelled))throw new IOException("Update cancelled while application was busy");
    if(Environment.TickCount64>=until)throw new IOException("Application is busy; update deferred");
   }
  }catch(ArgumentException){}
  // Native console workers can finish shortly after their UI exits. Never kill them.
  var deadline=DateTime.UtcNow.AddSeconds(45);while(true)try{using var exclusive=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None);break;}catch(IOException)when(DateTime.UtcNow<deadline){Thread.Sleep(250);}
  if(File.Exists(cancelled))throw new IOException("Update cancelled while application was busy");
  string incomingHash=Hash(incoming);bool replaced=false;
  string pending=Path.Combine(Root,"resume-pending.json"),resume=Path.Combine(Root,"resume.json");
  NoLinks(pending);NoLinks(resume);
  Process? next=null;
  try{
  File.WriteAllText(Path.Combine(Root,p.release.sha256+".attempted"),ticket);
  WhileLocked(()=>{
   NoLinks(target);NoLinks(backup);
   if(Hash(target)!=p.previousHash)throw new IOException("Installed executable changed before replacement");
   File.Copy(target,backup,true);
   if(Hash(backup)!=p.previousHash)throw new IOException("Backup verification failed");
  });
  Swap(incoming,target,p.previousHash,incomingHash,Path.Combine(Root,ticket+".cancelled"));
  replaced=true;
  foreach(var f in Directory.EnumerateFiles(prepared,"*",SearchOption.AllDirectories)){string relative=Path.GetRelativePath(prepared,f);if(relative==Exe)continue;string dest=Path.Combine(Install,relative);NoLinks(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Copy(f,dest,true);}
  // The replacement consumes resume.json before confirming health. Keep its
  // original launch state available for the predecessor until then.
  File.Copy(pending,resume,true);
  File.WriteAllText(Path.Combine(Root,"health-request.json"),JsonSerializer.Serialize(p));
   next=Start(target,p.args);bool healthy=false;var until=DateTime.UtcNow.AddSeconds(60);
   while(DateTime.UtcNow<until){if(next.HasExited)break;if(File.Exists(Path.Combine(Root,ticket+".healthy"))){Thread.Sleep(1000);healthy=!next.HasExited;break;}Thread.Sleep(250);}
   if(!healthy){if(!next.HasExited)throw new IOException("New process is running but health check is pending; previous version retained");throw new IOException("New version exited before health confirmation");}
   File.WriteAllText(Path.Combine(Root,"last-result.json"),JsonSerializer.Serialize(new{ok=true,version=p.release.version,sha256=p.release.sha256,commit=p.release.commit}));
   try{File.Delete(pending);}catch(IOException){}catch(UnauthorizedAccessException){}
  }catch{
   if(replaced&&(next==null||next.HasExited)){
    // Restore by verified rename, not by truncating the installed file.
    NoLinks(incoming);NoLinks(backup);
    WhileLocked(()=>File.Copy(backup,incoming,true));
    Swap(incoming,target,incomingHash,p.previousHash,null);
   }
   // Handle calls Recover after recording failure. Recover restores the saved
   // state before it launches the predecessor, once.
   throw;
  }finally{next?.Dispose();}
 }
 static void RemovePrepared(string prepared){
  try{
   NoLinks(Path.Combine(prepared,"placeholder"));
   if(!Directory.Exists(prepared))return;
   foreach(string name in new[]{Exe,"LICENSE","THIRD_PARTY_NOTICES.md"}){
    string path=Path.Combine(prepared,name);NoLinks(path);File.Delete(path);
   }
   string licenses=Path.Combine(prepared,"licenses");NoLinks(Path.Combine(licenses,"placeholder"));
   if(Directory.Exists(licenses)){
    foreach(string path in Directory.EnumerateFiles(licenses)){
     if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),"^[A-Za-z0-9_.-]+$"))continue;
     NoLinks(path);File.Delete(path);
    }
    Directory.Delete(licenses);
   }
   Directory.Delete(prepared);
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 static void Recover(string ticket){
  if(!string.Equals(Environment.ProcessPath,Path.Combine(Root,"worker.exe"),StringComparison.OrdinalIgnoreCase))return;
  var p=JsonSerializer.Deserialize<Plan>(File.ReadAllText(Path.Combine(Root,"plan.json")));if(p==null||p.ticket!=ticket||p.release.product!=Product)return;
  if(File.Exists(Path.Combine(Root,ticket+".cancelled")))return;
  try{using var parent=Process.GetProcessById(p.pid);if(!parent.HasExited&&parent.StartTime.ToUniversalTime().Ticks==p.started&&!parent.WaitForExit(60000))return;}catch(ArgumentException){}
  string target=Path.Combine(Install,Exe);NoLinks(target);if(Hash(target)!=p.previousHash)return;
  foreach(var candidate in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))using(candidate){try{if(!candidate.HasExited&&string.Equals(candidate.MainModule?.FileName,target,StringComparison.OrdinalIgnoreCase))return;}catch{}}
  if(File.Exists(Path.Combine(Root,"resume-pending.json")))File.Move(Path.Combine(Root,"resume-pending.json"),Path.Combine(Root,"resume.json"),true);
  using var restored=Start(target,p.args);
 }
 static Process Start(string target,string[] args){var start=new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Install,WindowStyle=ProcessWindowStyle.Hidden};foreach(var arg in args)start.ArgumentList.Add(arg);return Process.Start(start)??throw new IOException("Could not restart application");}
}
