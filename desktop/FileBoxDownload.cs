using System.Security.Cryptography;

namespace TerminalLink;

internal static class FileBoxDownload {
 internal static void Save(SharedFiles store,SharedFile file,string destination){
  if(store.Find(file.id)!=file)throw new IOException("파일이 만료됐거나 바뀌었습니다. 파일함을 다시 확인해 주세요.");
  using var input=new FileStream(store.Data(file.id),FileMode.Open,FileAccess.Read,FileShare.Read,192*1024,FileOptions.SequentialScan);
  SaveVerified(input,file,destination);
 }

 internal static void SaveVerified(Stream input,SharedFile file,string destination,Action<Stream,ReadOnlyMemory<byte>>? writeChunk=null){
  destination=Path.GetFullPath(destination);
  string staging=Path.Combine(Path.GetDirectoryName(destination)!,".terminallink-"+Guid.NewGuid().ToString("N")+".part");
  bool created=false;
  var write=writeChunk??((output,chunk)=>output.Write(chunk.Span));
  try{
   using(var output=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None,192*1024,FileOptions.SequentialScan)){
    created=true;
    using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    byte[] buffer=new byte[192*1024];long size=0;
    for(int count;(count=input.Read(buffer))>0;){
     if(count>file.size-size)throw new IOException("파일 크기가 바뀌었습니다. 기존 파일은 유지됩니다.");
     write(output,buffer.AsMemory(0,count));hash.AppendData(buffer,0,count);size+=count;
    }
    if(size!=file.size||output.Length!=file.size||Convert.ToHexString(hash.GetHashAndReset())!=file.sha256)throw new IOException("파일 내용 검증에 실패했습니다. 기존 파일은 유지됩니다.");
    output.Flush(true);
   }
   File.Move(staging,destination,true);
   created=false;
  }finally{
   if(created)try{File.Delete(staging);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }
}
