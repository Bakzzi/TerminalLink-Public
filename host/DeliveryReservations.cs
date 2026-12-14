using System.Security.Cryptography;
using System.Text;

namespace TerminalLink;

// A reservation is flushed before native dispatch. A process crash after a
// reservation leaves an uncertain result, never permission to dispatch twice.
internal sealed class DeliveryReservations(string directory) {
 const int KeySize=32;
 readonly object sync=new();

 internal bool Reserve(string peer,Guid request){
  byte[] key=SHA256.HashData(Encoding.UTF8.GetBytes(peer.ToUpperInvariant()+":"+request.ToString("D")));
  string shard=Path.Combine(directory,Convert.ToHexString(key.AsSpan(0,2))[..3]+".bin");
  lock(sync){
   Directory.CreateDirectory(directory);
   if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0||
    File.Exists(shard)&&(File.GetAttributes(shard)&FileAttributes.ReparsePoint)!=0)throw new IOException("전송 기록 경로를 확인할 수 없습니다.");
   using var file=new FileStream(shard,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read);
   long complete=file.Length-file.Length%KeySize;
   Span<byte> value=stackalloc byte[KeySize];
   while(file.Position<complete){file.ReadExactly(value);if(value.SequenceEqual(key))return false;}
   if(file.Length!=complete)file.SetLength(complete);
   file.Write(key);file.Flush(true);
   return true;
  }
 }
}
