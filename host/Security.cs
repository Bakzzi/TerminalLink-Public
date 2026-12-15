using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
namespace TerminalLink;
internal sealed class Identity : IDisposable {
 internal sealed record Settings { public bool AutoShareTerminals{get;set;}  public string? PeerFingerprint{get;set;} public string? PeerName{get;set;} public int Port{get;set;}=ConnectorBuild.DefaultPort; public string Endpoint{get;set;}=""; }
 readonly string directory;
 internal string DirectoryPath=>directory;
 volatile Settings config;
 internal Settings Config=>config;
 internal X509Certificate2 Certificate;
 internal string Fingerprint=>Hash(Certificate);
 string? pairToken;
 DateTime pairUntil;
 int pairFailures;
 readonly Func<DateTime> now;
 readonly object sync=new();
 internal Identity(string? folder=null,Func<DateTime>? clock=null) {
  now=clock??(()=>DateTime.UtcNow);
  directory=folder??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),ConnectorBuild.DataFolder);
  Directory.CreateDirectory(directory);
  var path=Path.Combine(directory,"settings.json");
  config=File.Exists(path)?JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))??new():new();
  string certPath=Path.Combine(directory,"identity.dpapi");
  if(File.Exists(certPath)){
   byte[] pfx=ProtectedData.Unprotect(File.ReadAllBytes(certPath),null,DataProtectionScope.CurrentUser);
   try{Certificate=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}finally{CryptographicOperations.ZeroMemory(pfx);}
  }else{
   using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
   var req=new CertificateRequest("CN=TerminalLink PC",key,HashAlgorithmName.SHA256);
   req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
   req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new("1.3.6.1.5.5.7.3.1")},false));
   using var cert=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddYears(10));
   byte[] pfx=cert.Export(X509ContentType.Pfx);
   try {WriteAtomically(certPath,ProtectedData.Protect(pfx,null,DataProtectionScope.CurrentUser),replace:false);Certificate=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}
   finally{CryptographicOperations.ZeroMemory(pfx);}
  }
 }
 internal static string Hash(X509Certificate cert)=>Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
 static void WriteAtomically(string path,byte[] data,bool replace=true){
  string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(data);stream.Flush(true);}
   File.Move(temporary,path,replace);
  }finally{try{File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
 }
 void Commit(Settings next){
  WriteAtomically(Path.Combine(directory,"settings.json"),JsonSerializer.SerializeToUtf8Bytes(next,new JsonSerializerOptions{WriteIndented=true}));
  config=next;
 }
 internal void SaveConnection(string endpoint,int port){lock(sync)Commit(config with{Endpoint=endpoint,Port=port});}
 internal void SaveAutoShare(bool automatic){lock(sync){if(config.AutoShareTerminals!=automatic)Commit(config with{AutoShareTerminals=automatic});}}
 bool PairingActive()=>config.PeerFingerprint==null&&pairToken!=null&&now()<pairUntil;
 internal bool PairingOpen {get{lock(sync)return PairingActive();}}
 internal string OpenPairing(string endpoint,int port) {
  lock(sync){
   if(config.PeerFingerprint!=null)throw new InvalidOperationException("등록된 휴대폰을 먼저 해제하세요.");
   string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
   var json=JsonSerializer.SerializeToUtf8Bytes(new{v=1,host=endpoint,port,pin=Fingerprint,token});
   Commit(config with{Endpoint=endpoint,Port=port});
   pairToken=token;pairUntil=now().AddMinutes(5);pairFailures=0;
   return (ConnectorBuild.Production?"tr1:":"tb1:")+Convert.ToBase64String(json).TrimEnd('=').Replace('+','-').Replace('/','_');
  }
 }
 internal bool AcceptsCertificate(X509Certificate? cert) {
  if(cert==null)return false;
  return Hash(cert)==Config.PeerFingerprint||PairingOpen;
 }
 internal bool IsTrusted(string fingerprint)=>Config.PeerFingerprint==fingerprint;
 bool MatchesPairToken(string token)=>token.Length==64&&CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(token),System.Text.Encoding.ASCII.GetBytes(pairToken!));
 internal bool TryPairAttempt(string token) {
  lock(sync){
   if(!PairingActive())return false;
   if(MatchesPairToken(token))return true;
   if(++pairFailures>=5)pairToken=null;
   return false;
  }
 }
 internal bool Register(string fingerprint,string name,string token) {
  lock(sync){if(!PairingActive()||!MatchesPairToken(token))return false;Commit(config with{PeerFingerprint=fingerprint,PeerName=name});pairToken=null;return true;}
 }
 internal void ClosePairing(){lock(sync)pairToken=null;}
 internal void Revoke(){lock(sync){Commit(config with{PeerFingerprint=null,PeerName=null});pairToken=null;}}
 public void Dispose()=>Certificate.Dispose();
}
