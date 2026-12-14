using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TerminalLink;

internal sealed class MessageReceipts(string directory) {
 internal sealed record Receipt(string Target,string PayloadHash,string State,string Message);
 static readonly object gate=new();
 static readonly byte[] entropy=Encoding.UTF8.GetBytes("TerminalLink.MessageReceipts.v1");
 internal const string Unknown="전송 결과를 확인하지 못했습니다. 터미널을 확인해 주세요.";
 static string Digest(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
 string ReceiptPath(string fingerprint,string request){
  if(!Guid.TryParseExact(request,"D",out var id))throw new IOException("전송 요청 ID를 확인해 주세요.");
  return Path.Combine(directory,Digest(fingerprint+":"+id.ToString("D"))+".dpapi");
 }
 static Receipt? Read(string path){
  if(!File.Exists(path))return null;
  byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(path),entropy,DataProtectionScope.CurrentUser);
  try{return JsonSerializer.Deserialize<Receipt>(raw)??throw new IOException("전송 기록을 읽을 수 없습니다.");}
  finally{CryptographicOperations.ZeroMemory(raw);}
 }
 static void Save(string path,Receipt item,bool replace){
  byte[] raw=JsonSerializer.SerializeToUtf8Bytes(item);
  string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   var encrypted=ProtectedData.Protect(raw,entropy,DataProtectionScope.CurrentUser);
   using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(encrypted);file.Flush(true);}
   File.Move(temporary,path,replace);
  }finally{CryptographicOperations.ZeroMemory(raw);File.Delete(temporary);}
 }
 internal Receipt? Status(string fingerprint,string request){lock(gate)return Read(ReceiptPath(fingerprint,request));}
 internal async Task<Receipt> Submit(string fingerprint,string request,string target,string text,Func<string?> reject,Func<Task<bool>> write){
  string path=ReceiptPath(fingerprint,request),digest=Digest(text);
  Receipt before;
  lock(gate){
   var existing=Read(path);
   if(existing!=null)return existing.Target==target&&existing.PayloadHash==digest?existing:
    new(target,digest,"conflict","같은 요청 ID에 다른 입력 내용 또는 터미널이 지정됐습니다.");
   string? reason=reject();
   before=reason==null?new(target,digest,"unknown",Unknown):new(target,digest,"rejectedBeforeWrite",reason);
   Directory.CreateDirectory(directory);
   Save(path,before,false);
   if(reason!=null)return before;
  }
  try{
   if(!await write())return before;
   var delivered=before with{State="delivered",Message="터미널에 입력했습니다. 대화 접수 여부는 별도로 확인합니다."};
   lock(gate)Save(path,delivered,true);
   return delivered;
  }catch(Exception e)when(e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or CryptographicException){return before;}
 }
}
