using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace TerminalLink;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PullRequest(int version,string id,long created,string op,string? file=null,string? name=null,string? sha256=null);
internal sealed record DownloadChannel(string profile,string channel);
internal static partial class Bridge {
 internal const long PullLifetime=600000;
 internal static long Now=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
 static readonly string DownloadSettings=Path.Combine(Root,"downloads.json");
 internal static DownloadChannel? ReadDownloadChannel(string? file=null){
  file??=DownloadSettings;
  if(!File.Exists(file))return null;
  try{
  if(new FileInfo(file).Length>4096)return null;
  var d=JsonSerializer.Deserialize<DownloadChannel>(File.ReadAllBytes(file),Json);
  return d!=null&&Id(d.channel)&&Regex.IsMatch(d.profile??"",@"\A[A-F0-9]{64}\z")?d:null;
  }catch(Exception e)when(e is JsonException or IOException or UnauthorizedAccessException){return null;}
 }
 internal static SshProfile DownloadProfile(){
  var enabled=JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(SettingsFile),Json)?.profiles??[];
  var profiles=Profiles().Where(p=>enabled.Contains(p.Key,StringComparer.Ordinal)).Take(2).ToArray();
  if(profiles.Length!=1)throw new IOException("Choose exactly one registered bridge profile for downloads");
  return profiles[0];
 }
 internal static void SetupDownloads(){
  Directory.CreateDirectory(Root);
  using var guard=File.Open(Path.Combine(Root,"download-setup.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
  var profile=DownloadProfile();
  var current=ReadDownloadChannel();
  if(File.Exists(DownloadSettings)&&current?.profile!=profile.Key)throw new IOException("Existing download registration does not match this profile");
  string setup=DownloadSettings+".pending";
  var pending=File.Exists(setup)?JsonSerializer.Deserialize<DownloadChannel>(File.ReadAllBytes(setup),Json):null;
  var settings=current??pending??new(profile.Key,Guid.NewGuid().ToString("N"));
  if(settings.profile!=profile.Key||!Id(settings.channel))throw new IOException("Mismatched pending registration");
  Atomic(setup,settings);
  using var ssh=ConnectShell(profile);
  var fetch=Resource("fetch.py");var skill=Resource("SKILL.md");
  var body=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new{fetch,skill,settings.channel,helperHash=Hash(System.Text.Encoding.UTF8.GetBytes(Resource("publish.py").Replace("\r\n","\n")))}));
  using var c=ssh.CreateCommand("python3 -c "+Quote(Resource("setup.py"))+" "+Quote(body));
  c.CommandTimeout=TimeSpan.FromSeconds(20);
  var output=c.Execute();
  if(c.ExitStatus!=0)throw new IOException("Remote download setup failed: "+c.Error.Split('\n',StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
  using var doc=JsonDocument.Parse(output);
  var hashes=doc.RootElement.GetProperty("hashes");
  if(doc.RootElement.GetProperty("channel").GetString()!=settings.channel||!doc.RootElement.GetProperty("ok").GetBoolean()||hashes.GetProperty("fetch").GetString()!=Hash(System.Text.Encoding.UTF8.GetBytes(fetch))||
     hashes.GetProperty("skill").GetString()!=Hash(System.Text.Encoding.UTF8.GetBytes(skill)))throw new IOException("Remote download helper verification failed");
  File.Move(setup,DownloadSettings,true);
  Atomic(Path.Combine(Root,"download-setup.json"),new{ok=true,hashes,installed=DateTimeOffset.UtcNow});
 }
 internal static void ValidatePull(PullRequest q,string entry,long now){
  if(!Id(q.id)||q.id!=entry||q.version!=1||q.created<=now-PullLifetime||q.created>now+60000)
   throw new IOException("Invalid or expired request");
  if(q.op=="list"&&q.file==null&&q.sha256==null&&
     (q.name==null||q.name.Length is >0 and <=200&&q.name.IndexOfAny(Path.GetInvalidFileNameChars())<0))return;
  if(q.op=="get"&&q.name==null&&q.file!=null&&Id(q.file)&&
     (q.sha256==null||Regex.IsMatch(q.sha256,@"\A[A-F0-9]{64}\z")))return;
  throw new IOException("Expected a file box ID or list request");
 }
 internal static string CacheName(SharedFile file){
  var ext=Path.GetExtension(file.name);
  return file.expires+"-"+file.id+(Regex.IsMatch(ext,@"\A\.[a-zA-Z0-9]{1,16}\z")?ext.ToLowerInvariant():".bin");
 }
 // Pin the open file and hash it before releasing any byte to the registered peer.
 internal static SharedFile Export(SharedFiles store,PullRequest q,Action<FileStream,SharedFile> send){
  ValidatePull(q,q.id,Now);
  if(q.op!="get")throw new IOException("Missing download target");
  var item=store.Find(q.file!)??throw new IOException("File unavailable");
  if(q.sha256!=null&&q.sha256!=item.sha256)throw new IOException("Selected file changed");
  using var input=new FileStream(store.Data(item.id),FileMode.Open,FileAccess.Read,FileShare.Read,192*1024,FileOptions.SequentialScan);
  if(input.Length!=item.size||Convert.ToHexString(SHA256.HashData(input))!=item.sha256||store.Find(item.id)!=item)
   throw new IOException("Invalid file data");
  input.Position=0;
  send(input,item);
  if(input.Position!=item.size||store.Find(item.id)!=item)throw new IOException("Incomplete or expired file");
  return item;
 }
 internal static PullRequest CheckedRequest(byte[] data,byte[] original,string id,long now){
  if(!data.AsSpan().SequenceEqual(original))throw new IOException("Request changed");
  var q=JsonSerializer.Deserialize<PullRequest>(data,Json)??throw new IOException("Invalid request");
  ValidatePull(q,id,now);
  return q;
 }
 internal static void Remember(string folder,string id,string digest){
  if(!Id(id))throw new IOException("Invalid request");
  var path=Path.Combine(folder,id+".sha256");
  if(File.Exists(path)){
   if(JsonSerializer.Deserialize<string>(File.ReadAllBytes(path))!=digest)throw new IOException("Replayed request changed");
  }else Atomic(path,digest);
 }
 internal static void WriteLive(Stream source,Stream dest,long expires,Func<long> clock){
  byte[] block=new byte[192*1024];int n;
  while(true){
   if(clock()>=expires)throw new IOException("File expired during transfer");
   n=source.Read(block);
   if(n==0)break;
   if(clock()>=expires)throw new IOException("File expired during transfer");
   dest.Write(block,0,n);
  }
 }
 static bool OwnedFile(ISftpFile f,int uid)=>!f.IsSymbolicLink&&f.IsRegularFile&&f.UserId==uid;
 static bool CacheEntry(string name)=>Regex.IsMatch(name,@"\A[0-9]{13}-[a-f0-9]{32}\.[a-z0-9]{1,16}\z");
 static void Sweep(SftpClient c,string root,int uid){
  foreach(var f in c.ListDirectory(root+"/files")){
   if(!OwnedFile(f,uid))continue;
   if((CacheEntry(f.Name)&&long.Parse(f.Name[..13])<=Now)||
      Regex.IsMatch(f.Name,@"\A\.part-[a-f0-9]{32}\z"))
    c.DeleteFile(root+"/files/"+f.Name);
  }
  foreach(var f in c.ListDirectory(root+"/done"))
   if(OwnedFile(f,uid)&&Regex.IsMatch(f.Name,@"\A(?:[a-f0-9]{32}(?:\.request)?|\.tmp-[a-f0-9]{32}|\.pc-[a-f0-9]{32})\z")&&f.LastWriteTimeUtc<DateTime.UtcNow.AddMinutes(-15))
    c.DeleteFile(root+"/done/"+f.Name);
  foreach(var f in c.ListDirectory(root+"/pending"))
   if(OwnedFile(f,uid)&&Regex.IsMatch(f.Name,@"\A\.tmp-[a-f0-9]{32}\z")&&f.LastWriteTimeUtc<DateTime.UtcNow.AddMinutes(-15))
    c.DeleteFile(root+"/pending/"+f.Name);
 }
 static string SendData(SftpClient c,string root,int uid,SharedFiles store,PullRequest q){
  string temp=root+"/files/.part-"+Guid.NewGuid().ToString("N");
  try{
   var item=Export(store,q,(input,file)=>{
    string target=CacheName(file);
    long used=0;int count=0;
    foreach(var entry in c.ListDirectory(root+"/files")){
     if(!OwnedFile(entry,uid)||!CacheEntry(entry.Name)||entry.Name==target)continue;
     used=checked(used+entry.Length);count++;
    }
    if(used+file.size>SharedFiles.MaxTotal||count>=SharedFiles.MaxCount)throw new IOException("Remote cache full");
    ValidatePull(q,q.id,Now);
    using(var output=c.Open(temp,FileMode.CreateNew,FileAccess.Write)){
     c.ChangePermissions(temp,600);
     WriteLive(input,output,file.expires,()=>Now);
    }
    if(Child(c,root+"/files",Path.GetFileName(temp),false,uid).Length!=file.size)throw new IOException("Incomplete transfer");
   });
   if(Now>=item.expires)throw new IOException("Expired before completion");
   var name=CacheName(item);
   c.RenameFile(temp,root+"/files/"+name,true);
   return name;
  }finally{if(c.IsConnected&&c.Exists(temp))c.DeleteFile(temp);}
 }
 static object AnswerPull(SftpClient c,string root,int uid,SharedFiles store,PullRequest q,string digest){
  if(q.op=="list"){
   var files=store.List().Where(x=>q.name==null||x.name==q.name).ToArray();
   return new{ok=true,request=q.id,manifest=digest,op=q.op,files};
  }
  var file=store.Find(q.file!)??throw new IOException("File expired or removed");
  string cache=SendData(c,root,uid,store,q);
  if(store.Find(q.file!)!=file||cache!=CacheName(file))throw new IOException("Selected file changed");
  return new{ok=true,request=q.id,manifest=digest,op=q.op,file,cache};
 }
 internal static int PullPass(SftpClient c,DownloadChannel channelInfo,SharedFiles store,bool sweep){
  var channel=channelInfo.channel;
  if(!Id(channel))throw new IOException("Invalid channel");
  var home=c.WorkingDirectory.TrimEnd('/');
  string parent=home+"/.local/share/terminallink-filebox-v1",root=parent+"/inbox-"+channel;
  int uid=c.GetAttributes(home).UserId;
  Child(c,parent,"inbox-"+channel,true,uid);
  var parts=c.ListDirectory(root).ToArray();
  foreach(var part in new[]{"pending","files","done"})CheckChild(parts.Single(x=>x.Name==part),true,uid);
  var receipts=Path.Combine(Root,"download-requests",channel);
  if(sweep&&Directory.Exists(receipts))
   foreach(var path in Directory.EnumerateFiles(receipts,"*.sha256"))
    if(Id(Path.GetFileNameWithoutExtension(path))&&File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddDays(-1))File.Delete(path);
  if(sweep)Sweep(c,root,uid);
  int count=0;
  foreach(var entry in c.ListDirectory(root+"/pending").Where(f=>Id(f.Name)&&OwnedFile(f,uid)).OrderBy(f=>f.LastWriteTimeUtc).Take(32)){
   var id=entry.Name;string pending=root+"/pending/"+id;
   if(c.Exists(root+"/done/"+id)){c.DeleteFile(pending);continue;}
   if(ReadDownloadChannel()!=channelInfo||DownloadProfile().Key!=channelInfo.profile)throw new IOException("Profile no longer registered");
   Child(c,parent,"channel.json",false,uid);
   using var config=JsonDocument.Parse(Small(c,parent+"/channel.json"));
   if(config.RootElement.GetProperty("channel").GetString()!=channel)throw new IOException("Receiver changed");
   string digest="";
   object response;
   try{
    Child(c,root+"/pending",id,false,uid);
    var data=Small(c,pending);digest=Hash(data);
    Child(c,root+"/done",id+".request",false,uid);
    var q=CheckedRequest(data,Small(c,root+"/done/"+id+".request"),id,Now);
    Remember(receipts,id,digest);
    response=AnswerPull(c,root,uid,store,q,digest);
   }catch(Exception e)when(e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException){
    if(!c.IsConnected)throw;
    response=new{ok=false,request=id,manifest=digest,status="unavailable",message="File expired, unavailable, invalid or transfer not verified. Refresh the file list."};
   }
   RemoteJson(c,root+"/done",id,response);
   c.DeleteFile(pending);count++;
  }
  return count;
 }
}
