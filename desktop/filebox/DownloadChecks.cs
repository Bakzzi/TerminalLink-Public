using System.Text.Json;
namespace TerminalLink;

internal static class DownloadChecks {
 internal static void Local(string root,Action<bool,string> check,Action<Action,string> reject){
  var store=new SharedFiles(Path.Combine(root,"downloads"));
  var mobileId=Guid.NewGuid().ToString("N");
  var upload=Guid.NewGuid().ToString("D");
  string incoming=store.Incoming(mobileId);
  Directory.CreateDirectory(incoming);
  var phoneBytes=System.Text.Encoding.UTF8.GetBytes("휴대폰 파일함 업로드 검사");
  File.WriteAllBytes(Path.Combine(incoming,"content.bin"),phoneBytes);
  var draft=store.RecordIncoming(mobileId,"한글 문서.txt",phoneBytes.Length,Bridge.Hash(phoneBytes),"test-device",upload);
  var posted=store.CommitIncoming(draft,"test-device",upload);
  var request=new PullRequest(1,Guid.NewGuid().ToString("N"),Bridge.Now,"get",posted.id,null,posted.sha256);
  using var copy=new MemoryStream();
  var sent=Bridge.Export(store,request,(input,file)=>Bridge.WriteLive(input,copy,file.expires,()=>Bridge.Now));
  check(sent==posted&&posted==store.RecoverUpload("test-device",upload)&&copy.ToArray().SequenceEqual(phoneBytes),
    "phone upload commit transfers exact bytes with device and upload fields kept private");
  check(Bridge.CacheName(sent with{name="사진.PNG"}).EndsWith(".png"),"preserve image format");
  string sample=Path.Combine(root,"한글 파일.MP4");
  byte[] bytes=new byte[512*1024+19];new Random(8).NextBytes(bytes);File.WriteAllBytes(sample,bytes);
  var file=store.Publish(sample);
  File.WriteAllBytes(sample,[7,8,9]);var second=store.Publish(sample);
  var q=new PullRequest(1,Guid.NewGuid().ToString("N"),Bridge.Now,"get",file.id,null,file.sha256);
  var json=JsonSerializer.SerializeToUtf8Bytes(q);
  check(Bridge.CheckedRequest(json,json,q.id,Bridge.Now)==q,"original request bytes verified");
  reject(()=>Bridge.CheckedRequest(json,JsonSerializer.SerializeToUtf8Bytes(q with{file=second.id}),q.id,Bridge.Now),"modified pending request blocked before transfer");
  var history=Path.Combine(root,"seen");
  Bridge.Remember(history,q.id,Bridge.Hash(json));Bridge.Remember(history,q.id,Bridge.Hash(json));
  reject(()=>Bridge.Remember(history,q.id,Bridge.Hash(bytes)),"changed replay refused");
  var config=Path.Combine(root,"downloads.json");
  foreach(string content in new[]{"{","null","{}",new string(' ',4097)}){
   File.WriteAllText(config,content);
   check(Bridge.ReadDownloadChannel(config)==null,"invalid download settings do not stop uploads");
  }
  var channel=new DownloadChannel(Bridge.Hash(bytes),q.id);
  Bridge.Atomic(config,channel);
  check(Bridge.ReadDownloadChannel(config)==channel,"valid channel registration recovered");
  using var target=new MemoryStream();
  int ticks=0;
  reject(()=>Bridge.WriteLive(new MemoryStream(bytes),target,3,()=>++ticks),"expiry aborts transfer between blocks");
  check(target.Length==192*1024,"no bytes written after expiry");
  int calls=0;
  void Deliver(FileStream stream,SharedFile item){
   calls++;using var data=new MemoryStream();stream.CopyTo(data);
   check(item==file&&data.ToArray().SequenceEqual(bytes),"selected ID survives duplicate Unicode names and preserves exact bytes");
  }
  check(Bridge.Export(store,q,Deliver)==file&&calls==1,"download from selected record only");
  check(Bridge.CacheName(file)==file.expires+"-"+file.id+".mp4","fixed expiry and ID with safe extension");
  foreach(string invalid in new[]{"../secret","",file.id+"\n","D:\\private",Guid.NewGuid().ToString("N")})
   reject(()=>Bridge.Export(store,q with{file=invalid},Deliver),"reject malformed or absent target");
  reject(()=>Bridge.Export(store,q with{file=second.id},Deliver),"different ID cannot match earlier digest");
  reject(()=>Bridge.Export(store,q with{op="list"},Deliver),"list cannot export bytes");
  reject(()=>Bridge.Export(store,q with{created=Bridge.Now-Bridge.PullLifetime},Deliver),"expired queue cannot initiate transfer");
  reject(()=>Bridge.ValidatePull(q,second.id,Bridge.Now),"mismatched request identity");
  reject(()=>Bridge.Export(store,q,(_,_)=>{}),"incomplete write has no receipt");
  reject(()=>Bridge.Export(store,q,(_,_)=>throw new IOException("interrupted")),"disconnect leaves source untouched");
  check(Bridge.Export(store,q,Deliver)==file&&calls==2,"retry with same ID after interruption");
  var path=store.Data(file.id);
  bytes[2]^=42;File.WriteAllBytes(path,bytes);
  reject(()=>Bridge.Export(store,q,Deliver),"same-length corruption rejected before transfer");
  bytes[2]^=42;File.WriteAllBytes(path,bytes);
  var old=file with{created=file.created-86400001,expires=file.expires-86400001};
  Bridge.Atomic(Path.Combine(Path.GetDirectoryName(path)!,"metadata.json"),old);
  reject(()=>Bridge.Export(store,q,Deliver),"expired shared item is unavailable");
  check(calls==2&&store.Find(second.id)==second&&File.Exists(sample),"failed transfers never send data or alter unrelated files");
  check(Bridge.Resource("fetch.py").Contains("verify_file")&&Bridge.Resource("SKILL.md").Contains("--get"),"remote reader and skill bundled");
 }
 internal static void VerifyRemote(Func<string,int,string> run,SharedFile file){
  using var result=JsonDocument.Parse(run("fixture="+Bridge.Quote(JsonSerializer.Serialize(file))+"\n"+Bridge.Resource("download_check.py"),100));
  if(!result.RootElement.GetProperty("ok").GetBoolean()||result.RootElement.GetProperty("verified").GetString()!=file.sha256)
   throw new IOException("Published file did not return through the installed download worker");
 }
}
