using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
namespace TerminalLink;
class Fixture {
 static async Task Main(string[] args){
  if(AutomaticUpdates.Handle(args))return;
  if(args.Contains("--unit")){Unit();return;}
  string root=AutomaticUpdates.Install;Directory.CreateDirectory(root);
  string version=FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion!;
  File.AppendAllText(Path.Combine(root,"started.txt"),version+Environment.NewLine);
  string? resume=AutomaticUpdates.Resume();
  if(resume!=null)File.AppendAllText(Path.Combine(root,"resumed.txt"),version+" "+resume+Environment.NewLine);
  if(version.StartsWith("0.0.2")){
   if(File.Exists(Path.Combine(root,"fail-start")))return;
   AutomaticUpdates.Healthy();await Task.Delay(3000);return;
  }
  if(File.Exists(Path.Combine(root,"automatic-updates","last-result.json")))return;
  for(int n=0;n<25;n++){await AutomaticUpdates.Check(()=>!File.Exists(Path.Combine(root,"busy")),()=>"{\"fixture\":true}",()=>Environment.Exit(0),s=>File.AppendAllText(Path.Combine(root,"notice.txt"),s+Environment.NewLine));await Task.Delay(1000);}
 }
 static void Unit(){
  string root=AutomaticUpdates.Install;Directory.CreateDirectory(root);string manifest=Path.Combine(root,"unit.json");int count=0;
  void Check(bool value){if(!value)throw new Exception("Update check failed "+count);count++;}
  void Reject(Action action){try{action();}catch(IOException){count++;return;}throw new Exception("Unsafe update accepted");}
  var release=new AutomaticUpdates.Release("fixture","0.0.2.0",new string('A',64),10,new string('b',40));
  File.WriteAllText(manifest,JsonSerializer.Serialize(release));Check(AutomaticUpdates.Read(manifest,"fixture",new Version(0,0,1,0))==release);
  Reject(()=>AutomaticUpdates.Read(manifest,"desktop",new Version(0,0,1,0)));Reject(()=>AutomaticUpdates.Read(manifest,"fixture",new Version(0,0,2,0)));
  File.WriteAllText(manifest,JsonSerializer.Serialize(release with{sha256="../bad"}));Reject(()=>AutomaticUpdates.Read(manifest,"fixture",new Version(0,0,1,0)));
  string zip=Path.Combine(root,"bad.zip");using(var z=ZipFile.Open(zip,ZipArchiveMode.Create)){using var w=new StreamWriter(z.CreateEntry("../escaped.txt").Open());w.Write("bad");}
  Reject(()=>AutomaticUpdates.Extract(zip,Path.Combine(root,"extracted"),"Fixture.exe"));Check(!File.Exists(Path.Combine(root,"escaped.txt")));
  Reject(()=>AutomaticUpdates.VerifyBundle(zip,release));
  Reject(()=>AutomaticUpdates.CheckSpace(zip,1,0));
  AutomaticUpdates.CheckSpace(zip,1,long.MaxValue);Check(true);
  string target=Path.Combine(root,"installed.tmp"),incoming=Path.Combine(root,"prepared.tmp"),cancelled=Path.Combine(root,"cancelled");
  File.WriteAllText(target,"prior");File.WriteAllText(incoming,"next");
  string oldHash=AutomaticUpdates.Hash(target),newHash=AutomaticUpdates.Hash(incoming);
  void Swap()=>AutomaticUpdates.Swap(incoming,target,oldHash,newHash,cancelled);
  File.WriteAllText(cancelled,"stop");Reject(Swap);File.Delete(cancelled);
  File.WriteAllText(incoming,"other");Reject(Swap);File.WriteAllText(incoming,"next");
  File.WriteAllText(target,"other");Reject(Swap);Check(File.ReadAllText(target)=="other");File.WriteAllText(target,"prior");
  using(var held=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
   var releaseLock=Task.Run(async()=>{await Task.Delay(620);held.Dispose();});
   Swap();releaseLock.GetAwaiter().GetResult();
  }
  Check(AutomaticUpdates.Hash(target)==newHash&&!File.Exists(incoming));
  File.WriteAllText(incoming,"prior");
  using(var held=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
   var changed=Task.Run(async()=>{await Task.Delay(250);File.WriteAllText(cancelled,"stop");held.Dispose();});
   Reject(()=>AutomaticUpdates.Swap(incoming,target,newHash,oldHash,cancelled));
   changed.GetAwaiter().GetResult();
  }
  Check(AutomaticUpdates.Hash(target)==newHash&&AutomaticUpdates.Hash(incoming)==oldHash);
  AutomaticUpdates.Swap(incoming,target,newHash,oldHash,null);
  Check(AutomaticUpdates.Hash(target)==oldHash);
  File.WriteAllText(incoming,"next");File.Delete(cancelled);
  Task? releaseRename=null;
  AutomaticUpdates.BeforeRename=()=>{
   AutomaticUpdates.BeforeRename=null;
   var reader=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);
   releaseRename=Task.Run(async()=>{await Task.Delay(620);reader.Dispose();});
  };
  Swap();releaseRename!.GetAwaiter().GetResult();
  Check(AutomaticUpdates.Hash(target)==newHash&&!File.Exists(incoming));
  File.WriteAllText(Path.Combine(root,"unit-result.txt"),"PASS "+count+" update policy checks");
 }
}
