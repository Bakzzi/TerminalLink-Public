namespace TerminalLink;

// A location hint only. A path on disk cannot establish a Codex writer or a binding.
internal sealed class CodexPathIndex : IDisposable {
 internal sealed record Snapshot(string[] Paths,IReadOnlyDictionary<Guid,string[]> ByThread,bool Complete);
 static readonly Snapshot Empty=new([],new Dictionary<Guid,string[]>(),false);
 const long ReconcileMilliseconds=90000,RetryMilliseconds=3000,ExpediteMilliseconds=15000;
 readonly object gate=new();
 readonly string root,pattern;
 readonly bool recursive,watch;
 readonly Func<long> tick;
 readonly Dictionary<string,DateTime> entries=new(StringComparer.OrdinalIgnoreCase);
 readonly Dictionary<Guid,long> changedThreads=new();
 FileSystemWatcher? watcher;
 Snapshot snapshot=Empty;
 long changeVersion;
 long nextScan,lastScan=-ReconcileMilliseconds;
 bool complete,dirty,disposed;
 internal int Scans {get;private set;}
 internal int ScannedPaths {get;private set;}

 internal CodexPathIndex(string root,string pattern,bool recursive,Func<long>? clock=null,bool watch=true){
  this.root=root;this.pattern=pattern;this.recursive=recursive;this.watch=watch;tick=clock??(()=>Environment.TickCount64);
 }

 internal Snapshot Read(){lock(gate){
  if(disposed)return Empty;
  if(tick()>=nextScan)Reconcile();
  if(dirty){
   string[] paths=entries.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key,StringComparer.OrdinalIgnoreCase).Select(p=>p.Key).ToArray();
   var byThread=paths.Select(p=>(Path:p,Thread:Thread(p))).Where(p=>p.Thread!=null).GroupBy(p=>p.Thread!.Value)
    .ToDictionary(p=>p.Key,p=>p.Select(entry=>entry.Path).ToArray());
   snapshot=new(paths,byThread,complete);dirty=false;
  }
  return snapshot;
 }}

 internal void ReconcileHint(){lock(gate)nextScan=Math.Min(nextScan,lastScan+ExpediteMilliseconds);}

 internal long ChangeVersion {get{lock(gate)return changeVersion;}}
 internal long ChangedSince(Guid thread){lock(gate)return changedThreads.GetValueOrDefault(thread);}
 internal void ContentChanged(string path){lock(gate){
  if(!disposed&&entries.ContainsKey(path))Signal(path);
 }}
 void Signal(string? path=null){
  changeVersion++;
  if(path!=null&&Thread(path) is Guid thread){
   changedThreads[thread]=changeVersion;
   if(changedThreads.Count>512)foreach(var key in changedThreads.OrderBy(p=>p.Value).Take(128).Select(p=>p.Key).ToArray())changedThreads.Remove(key);
  }
 }

 internal static Guid? Thread(string path){
  ReadOnlySpan<char> name=Path.GetFileNameWithoutExtension(path.AsSpan());
  return name.Length>=36&&Guid.TryParseExact(name[^36..],"D",out var id)?id:null;
 }

 void StartWatcher(){
  if(!watch||watcher!=null)return;
  var created=new FileSystemWatcher(root){IncludeSubdirectories=recursive,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|
   (recursive?NotifyFilters.LastWrite:0)};
  created.Created+=(_,e)=>Notice(e.FullPath,null);
  created.Deleted+=(_,e)=>Notice(null,e.FullPath);
  created.Renamed+=(_,e)=>Notice(e.FullPath,e.OldFullPath);
  if(recursive)created.Changed+=(_,e)=>ContentChanged(e.FullPath);
  created.Error+=(_,_)=>Invalidate(created);
  try {created.EnableRaisingEvents=true;watcher=created;}catch{created.Dispose();throw;}
 }

 void Reconcile(){
  long now=tick();lastScan=now;nextScan=now+RetryMilliseconds;Scans++;
  try{
   if(!Directory.Exists(root))throw new DirectoryNotFoundException();
   try{StartWatcher();}catch(Exception e)when(e is IOException or UnauthorizedAccessException or PlatformNotSupportedException){}
   var fresh=new Dictionary<string,DateTime>(StringComparer.OrdinalIgnoreCase);
   // Keep the order of known paths stable across append activity. A legacy
   // lookup may still be working through older batches on this same index.
   foreach(string path in Enumerate(root)){
    ScannedPaths++;fresh[path]=entries.TryGetValue(path,out var stamp)?stamp:File.GetLastWriteTimeUtc(path);
   }
   if(!complete||fresh.Count!=entries.Count||fresh.Keys.Any(path=>!entries.ContainsKey(path))){
    entries.Clear();foreach(var file in fresh)entries.Add(file.Key,file.Value);dirty=true;Signal();
   }
   complete=true;nextScan=now+ReconcileMilliseconds;
  }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
   complete=false;dirty=true;
  }
 }

 IEnumerable<string> Enumerate(string path)=>Directory.EnumerateFiles(path,pattern,new EnumerationOptions{
  RecurseSubdirectories=recursive,IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint
 });

 // Watcher overflow and directory changes invalidate completeness, without treating stale paths as new evidence.
 void Invalidate(FileSystemWatcher failed){
  lock(gate){
   if(disposed||!ReferenceEquals(watcher,failed))return;
   watcher=null;complete=false;dirty=true;nextScan=0;Signal();
  }
  failed.Dispose();
 }

 internal void Notice(string? added,string? removed){lock(gate){
  if(disposed)return;
  try{
   if(removed!=null){
    bool exact=entries.Remove(removed);if(exact){dirty=true;Signal(removed);}
    if(recursive&&!exact){
     string prefix=removed+Path.DirectorySeparatorChar;
     foreach(string path in entries.Keys.Where(p=>p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).ToArray())if(entries.Remove(path)){dirty=true;Signal(path);}
    }
   }
   if(added==null)return;
   if(recursive&&Directory.Exists(added)){
    if((File.GetAttributes(added)&FileAttributes.ReparsePoint)!=0)return;
    foreach(string path in Enumerate(added)){ScannedPaths++;entries[path]=File.GetLastWriteTimeUtc(path);dirty=true;Signal(path);}
   }else if(System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern,Path.GetFileName(added),ignoreCase:true)){
    var attributes=File.GetAttributes(added);
    if((attributes&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0){entries[added]=File.GetLastWriteTimeUtc(added);dirty=true;Signal(added);}
   }
  }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  catch(Exception e) when(e is IOException or UnauthorizedAccessException){complete=false;dirty=true;nextScan=0;}
 }}

 public void Dispose(){
  FileSystemWatcher? previous;
  lock(gate){disposed=true;previous=watcher;watcher=null;}
  previous?.Dispose();
 }
}

internal static class CodexPaths {
 internal static readonly string Home=
#if TESTING
  Environment.GetEnvironmentVariable("TERMINALLINK_TEST_REQUEST_HOME")??
#endif
  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
 internal static readonly CodexPathIndex Rollouts=new(Path.Combine(Home,"sessions"),"rollout-*.jsonl",true);
 internal static readonly CodexPathIndex Locks=new(Path.Combine(Home,"thread-writer-locks"),"*.lock",false);
}

// Bounded batches over one in-memory index. Unknown ownership and unreadable
// contenders prevent a new binding even when another candidate already passed.
internal sealed class DirectDiscovery {
 const int BatchSize=160;
 CodexPathIndex.Snapshot? source;
 Guid? hint;
 int offset;
 bool unresolved;
 readonly List<(string Path,string Thread)> found=new();
 internal bool Complete {get;private set;}
 internal void Reset(){source=null;found.Clear();offset=0;unresolved=false;Complete=false;}
 internal (string Path,string Thread)? Find(CodexPathIndex.Snapshot snapshot,Guid? expected,HashSet<int> peers,
  Func<string,string?> metadata,Func<string[],int[]?> query){
  if(!snapshot.Complete){Reset();return null;}
  if(!ReferenceEquals(source,snapshot)||hint!=expected||Complete){Reset();source=snapshot;hint=expected;}
  string[] paths=expected is {} thread&&snapshot.ByThread.TryGetValue(thread,out var exact)?exact:snapshot.Paths;
  var batch=paths.AsSpan(offset,Math.Min(BatchSize,paths.Length-offset)).ToArray();
  var owned=CodexFeed.ProbeOwners(batch,peers,query);
  unresolved|=!owned.Complete;
  foreach(string path in owned.Paths)try{
   if(metadata(path) is {} id&&(expected==null||Guid.TryParse(id,out var parsed)&&parsed==expected))found.Add((path,id));
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){unresolved=true;}
  offset+=batch.Length;
  if(offset<paths.Length)return null;
  Complete=true;
  if(unresolved||found.Count==0)return null;
  var current=CodexFeed.ProbeOwners(found.Select(item=>item.Path).ToArray(),peers,query);
  return current.Complete&&current.Paths.Length==1?found.Single(item=>item.Path==current.Paths[0]):null;
 }
}
