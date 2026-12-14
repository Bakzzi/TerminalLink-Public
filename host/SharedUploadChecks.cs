#if TESTING
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace TerminalLink;
internal static class SharedUploadChecks {
 internal static int Probe(string root,string upload,string file){
  var store=new SharedFiles(root);
  string actual=store.FindUpload("fixture-device",upload)?.id??"missing";
  return actual==file&&store.FindUpload("different-device",upload)==null&&store.List().Length==6?0:1;
 }
 internal static void Run(Action<bool,string> check){
  string root=Path.Combine(Path.GetTempPath(),"TerminalLink-upload-fixture-"+Guid.NewGuid().ToString("N"));
  var store=new SharedFiles(root);
  JsonElement Send(SharedUpload upload,object command)=>JsonSerializer.SerializeToElement(upload.Process(JsonSerializer.SerializeToElement(command)));
  string Req()=>Guid.NewGuid().ToString("D");
  try{
   string completedUpload="",completedFile="";
   using(var upload=new SharedUpload(store,"fixture-device")){
    for(int i=0;i<4;i++){
     byte[] bytes=Encoding.UTF8.GetBytes("fixture photo "+i+" 한글");string sha=Convert.ToHexString(SHA256.HashData(bytes)),id=Req();
     var begin=Send(upload,new{op="sharedUploadBegin",request=Req(),upload=id,name="photo"+i+".png",size=bytes.Length,sha256=sha});
     var chunk=Send(upload,new{op="sharedUploadChunk",request=Req(),upload=id,offset=0,data=Convert.ToBase64String(bytes)});
     var done=Send(upload,new{op="sharedUploadEnd",request=Req(),upload=id});
     string saved=done.GetProperty("file").Str("id");var file=store.Find(saved);
     completedUpload=id;completedFile=saved;
     check(begin.Bool("ok")&&chunk.Bool("ok")&&done.Bool("ok")&&file!=null&&file.sha256==sha&&file.expires-file.created==86400000&&File.ReadAllBytes(store.Data(saved)).SequenceEqual(bytes),"Phone file "+(i+1)+" publishes exact bytes and expires after 24 hours");
    }
    check(store.List().Length==4,"Four uploaded files are independently listed for PC and mobile");
    string manifest=Path.Combine(root,completedFile,"metadata.json");
    using(var locked=new FileStream(manifest,FileMode.Open,FileAccess.Read,FileShare.None)){
     store.Cleanup();
     check(File.Exists(store.Data(completedFile)),"Cleanup preserves unexpired bytes when the manifest is temporarily locked");
    }
    check(store.Find(completedFile)!=null,"The same file relists when the manifest is available");
    string id2=Req(),sha2=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ok")));
    check(Send(upload,new{op="sharedUploadBegin",request=Req(),upload=id2,name="fixture.txt",size=2,sha256=sha2}).Bool("ok"),"Start pending upload");
    check(!Send(upload,new{op="sharedUploadChunk",request=Req(),upload=Req(),offset=0,data="b2s="}).Bool("ok"),"Other upload token cannot modify current transfer");
    check(Send(upload,new{op="sharedUploadChunk",request=Req(),upload=id2,offset=0,data="b2s="}).Bool("ok")&&Send(upload,new{op="sharedUploadEnd",request=Req(),upload=id2}).Bool("ok"),"Rejected token preserves original transfer");
    string bad=Req();Send(upload,new{op="sharedUploadBegin",request=Req(),upload=bad,name="bad.bin",size=2,sha256=sha2});
    check(!Send(upload,new{op="sharedUploadChunk",request=Req(),upload=bad,offset=1,data="b2s="}).Bool("ok")&&store.List().Length==5,"Wrong offset cancels staged data without publishing");
    string corrupt=Req();Send(upload,new{op="sharedUploadBegin",request=Req(),upload=corrupt,name="bad.bin",size=2,sha256=sha2});Send(upload,new{op="sharedUploadChunk",request=Req(),upload=corrupt,offset=0,data="bm8="});
    check(!Send(upload,new{op="sharedUploadEnd",request=Req(),upload=corrupt}).Bool("ok")&&store.List().Length==5,"Hash mismatch never publishes a damaged file");
    string cancelled=Req();Send(upload,new{op="sharedUploadBegin",request=Req(),upload=cancelled,name="cancel.bin",size=2,sha256=sha2});
    check(Send(upload,new{op="sharedUploadCancel",request=Req(),upload=cancelled}).Bool("ok")&&store.List().Length==5,"Cancel does not publish partial data");
    check(!Send(upload,new{op="sharedUploadBegin",request=Req(),upload=Req(),name="oversize.bin",size=SharedFiles.MaxFile+1,sha256=sha2}).Bool("ok")&&!Directory.EnumerateDirectories(root,".incoming-*").Any(),"Oversized file is rejected before staging");
    string empty=Req(),emptyHash=Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()));
    check(Send(upload,new{op="sharedUploadBegin",request=Req(),upload=empty,name="empty.txt",size=0,sha256=emptyHash}).Bool("ok")&&Send(upload,new{op="sharedUploadEnd",request=Req(),upload=empty}).Bool("ok"),"Empty files can be uploaded");
    string incomplete=Req();Send(upload,new{op="sharedUploadBegin",request=Req(),upload=incomplete,name="fixture.txt",size=2,sha256=sha2});
    Send(upload,new{op="sharedUploadChunk",request=Req(),upload=incomplete,offset=0,data="b2s="});
    check(RecoveryChecks.RunProbe("--upload-receipt-fixture",root,incomplete,"missing"),"a fresh process never treats staged bytes or an identical existing file as a published upload");
    store.CleanupIncoming(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+2*86400000L);
    check(Directory.EnumerateDirectories(root,".incoming-*").Count()==1,"Active upload is never removed by stale cleanup");
   }
   using(var recovered=new SharedUpload(new SharedFiles(root),"fixture-device"))
   using(var other=new SharedUpload(new SharedFiles(root),"different-device")){
    var command=new{op="sharedUploadStatus",request=Req(),upload=completedUpload};
    var found=Send(recovered,command);
    check(found.Str("state")=="published"&&found.GetProperty("file").Str("id")==completedFile&&store.List().Length==6,
     "lost final upload response is recoverable by the original ID after reopening the store");
    check(Send(other,command).Str("state")=="missing","another device cannot query the original upload");
    check(!found.GetProperty("file").TryGetProperty("device",out _),"file metadata does not leak the registered device");
   }
   check(!Directory.EnumerateDirectories(root,".incoming-*").Any()&&store.List().Length==6,"Connection disposal removes only its incomplete staging file");
   check(RecoveryChecks.RunProbe("--upload-receipt-fixture",root,completedUpload,completedFile),"a fresh process finds the original publication without adding or dropping files");
   string stale=Guid.NewGuid().ToString("N"),staleDir=store.Incoming(stale);Directory.CreateDirectory(staleDir);
   File.WriteAllText(Path.Combine(staleDir,"owner.json"),JsonSerializer.Serialize(new IncomingMarker("TerminalLinkFileBoxUpload",stale,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-2*86400000L)));
   File.WriteAllText(Path.Combine(staleDir,"lease.lock"),"");File.WriteAllText(Path.Combine(staleDir,"content.bin"),"fixture");File.SetLastWriteTimeUtc(Path.Combine(staleDir,"content.bin"),DateTime.UtcNow.AddDays(-2));
   store.CleanupIncoming(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());check(!Directory.Exists(staleDir),"Abandoned verified upload staging expires without touching shared files");
   string uncertain=Guid.NewGuid().ToString("N"),uncertainDir=store.Incoming(uncertain);Directory.CreateDirectory(uncertainDir);
   File.WriteAllText(Path.Combine(uncertainDir,"owner.json"),JsonSerializer.Serialize(new IncomingMarker("TerminalLinkFileBoxUpload",uncertain,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-2*86400000L)));
   File.WriteAllText(Path.Combine(uncertainDir,"lease.lock"),"");File.WriteAllText(Path.Combine(uncertainDir,"content.bin"),"fixture");File.WriteAllText(Path.Combine(uncertainDir,"unknown.txt"),"preserve");File.SetLastWriteTimeUtc(Path.Combine(uncertainDir,"content.bin"),DateTime.UtcNow.AddDays(-2));
   store.CleanupIncoming(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());check(File.Exists(Path.Combine(uncertainDir,"unknown.txt"))&&File.Exists(Path.Combine(uncertainDir,"content.bin")),"Unknown staged content is never deleted by automatic cleanup");
   File.Delete(Path.Combine(uncertainDir,"unknown.txt"));store.DiscardIncoming(uncertain);
   store.Delete(completedFile);
   check(store.FindUpload("fixture-device",completedUpload)==null&&store.List().Length==5,"deleting a publication also removes its recovery receipt");
   string local=Path.Combine(root,"local-fixture.bin");
   File.WriteAllText(local,"source stays on PC");
   try{
    Task<SharedFile> publication;
    bool stagedWhileLocked;
    using(var gate=new FileStream(Path.Combine(root,"publish.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
     publication=Task.Run(()=>store.Publish(local));
     stagedWhileLocked=SpinWait.SpinUntil(()=>Directory.EnumerateFiles(root,"content.bin",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true}).Any(p=>Path.GetFileName(Path.GetDirectoryName(p))!.StartsWith(".incoming-",StringComparison.Ordinal)),TimeSpan.FromSeconds(1));
    }
    var published=publication.GetAwaiter().GetResult();
    check(stagedWhileLocked&&store.Find(published.id)!=null&&File.ReadAllText(local)=="source stays on PC","PC publication stages before taking the commit lock and preserves its source");
   }finally{File.Delete(local);}
   var expired=store.List()[0];
   using(var held=new FileStream(store.Data(expired.id),FileMode.Open,FileAccess.Read,FileShare.Read)){
    store.Cleanup(expired.expires);
    string live=Path.Combine(root,expired.id);
    check(!Directory.Exists(live)||File.Exists(store.Data(expired.id))&&File.Exists(Path.Combine(live,"metadata.json")),
      "Expiry with an active download cannot leave a partially removed visible publication");
   }
   store.Cleanup(expired.expires);
   check(!File.Exists(store.Data(expired.id))&&!Directory.EnumerateDirectories(root,".deleted-*").Any(),"Expiry removes the copy once the download closes");

   string deferred=Req(),deferredHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ok")));
   using(var upload=new SharedUpload(store,"fixture-device")){
    check(Send(upload,new{op="sharedUploadBegin",request=Req(),upload=deferred,name="deferred.txt",size=2,sha256=deferredHash}).Bool("ok")&&
      Send(upload,new{op="sharedUploadChunk",request=Req(),upload=deferred,offset=0,data="b2s="}).Bool("ok"),"Start a verified upload before publication contention");
    using var held=new FileStream(Path.Combine(root,"publish.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
    var result=Send(upload,new{op="sharedUploadEnd",request=Req(),upload=deferred});
    var stage=Directory.GetDirectories(root,".incoming-*").SingleOrDefault();
    check(!result.Bool("ok")&&stage!=null&&File.ReadAllText(Path.Combine(stage,"content.bin"))=="ok"&&store.FindUpload("fixture-device",deferred)==null,
      "A publication lock timeout preserves verified, still unpublished bytes");
   }
   using(var other=new SharedUpload(new SharedFiles(root),"different-device"))
    check(Send(other,new{op="sharedUploadStatus",request=Req(),upload=deferred}).Str("state")=="missing","Another device cannot publish or view pending bytes");
   string recoveredFile;
   int beforeRecovery=store.List().Length;
   using(var recovered=new SharedUpload(new SharedFiles(root),"fixture-device")){
    using var parallel=new SharedUpload(new SharedFiles(root),"fixture-device");
    var result=Task.WhenAll(Task.Run(()=>Send(recovered,new{op="sharedUploadStatus",request=Req(),upload=deferred})),
      Task.Run(()=>Send(parallel,new{op="sharedUploadStatus",request=Req(),upload=deferred}))).GetAwaiter().GetResult();
    var status=result[0];
    check(status.Str("state")=="published","The original upload status publishes verified bytes after reconnecting");
    recoveredFile=status.GetProperty("file").Str("id");
    check(result[1].GetProperty("file").Str("id")==recoveredFile&&File.ReadAllText(store.Data(recoveredFile))=="ok"&&store.List().Length==beforeRecovery+1&&
      !Directory.EnumerateDirectories(root,".incoming-*").Any(),"Concurrent status recovery publishes once without repeating upload chunks");
   }
   string recoveredManifest=Path.Combine(root,recoveredFile,"metadata.json");
   using(var held=new FileStream(recoveredManifest,FileMode.Open,FileAccess.Read,FileShare.None)){
    bool deleted=true;try{store.Delete(recoveredFile);}catch(IOException){deleted=false;}
    check(deleted?!Directory.Exists(Path.Combine(root,recoveredFile)):File.Exists(store.Data(recoveredFile))&&File.Exists(recoveredManifest),
      "Deleting with a locked manifest either keeps the entire publication or removes it from the list atomically");
   }
   store.Delete(recoveredFile);store.Cleanup();
   check(store.Find(recoveredFile)==null&&!Directory.EnumerateDirectories(root,".deleted-*").Any(),"Cleanup reclaims a deletion after the reader leaves");
  }finally{
   foreach(var f in store.List())store.Delete(f.id);
   string gate=Path.Combine(root,"publish.lock");if(File.Exists(gate))File.Delete(gate);if(Directory.Exists(root))Directory.Delete(root,false);
  }
 }
}
#endif
