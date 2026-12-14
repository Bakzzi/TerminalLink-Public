using System.Security.Cryptography;

namespace TerminalLink;

internal static class FileBoxDownload {
 // For executables, shortcuts and unrecognized file types, show the saved copy
 // in Explorer. Opening a shared file must never silently launch a program.
 internal static bool DirectOpen(string path)=>Path.GetExtension(path).ToLowerInvariant() is
  ".pdf" or ".txt" or ".md" or ".csv" or ".json" or ".log" or ".docx" or ".xlsx" or ".pptx" or
  ".jpg" or ".jpeg" or ".webp" or ".png" or ".gif" or ".bmp" or ".heic" or ".avif" or ".zip" or
  ".mp3" or ".m4a" or ".wav" or ".ogg" or ".flac" or ".mp4" or ".mov" or ".webm" or ".mkv";
 internal static void Open(string path){
  if(DirectOpen(path)){
   try{
    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true,Verb="open"})?.Dispose();
    return;
   }catch(System.ComponentModel.Win32Exception e)when(e.NativeErrorCode is 1155 or 31){}
  }
  string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
  System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(explorer,"/select,\""+path+"\""){UseShellExecute=false})?.Dispose();
 }

 internal static void Save(SharedFiles store,SharedFile file,string destination,IProgress<int>? progress=null){
  if(store.Find(file.id)!=file)throw new IOException("파일이 만료됐거나 바뀌었습니다. 파일함을 다시 확인해 주세요.");
  using var input=new FileStream(store.Data(file.id),FileMode.Open,FileAccess.Read,FileShare.Read,192*1024,FileOptions.SequentialScan);
  SaveVerified(input,file,destination,progress:progress);
 }

 internal static void SaveVerified(Stream input,SharedFile file,string destination,Action<Stream,ReadOnlyMemory<byte>>? writeChunk=null,IProgress<int>? progress=null){
  destination=Path.GetFullPath(destination);
  string staging=Path.Combine(Path.GetDirectoryName(destination)!,".terminallink-"+Guid.NewGuid().ToString("N")+".part");
  bool created=false;
  var write=writeChunk??((output,chunk)=>output.Write(chunk.Span));
  try{
   using(var output=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None,192*1024,FileOptions.SequentialScan)){
    created=true;
    using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    byte[] buffer=new byte[192*1024];long size=0;int last=-1;
    for(int count;(count=input.Read(buffer))>0;){
     if(count>file.size-size)throw new IOException("파일 크기가 바뀌었습니다. 기존 파일은 유지됩니다.");
     write(output,buffer.AsMemory(0,count));hash.AppendData(buffer,0,count);size+=count;
     int percent=(int)Math.Min(99,size*100/file.size);
     if(percent!=last){last=percent;progress?.Report(percent);}
    }
    if(size!=file.size||output.Length!=file.size||Convert.ToHexString(hash.GetHashAndReset())!=file.sha256)throw new IOException("파일 내용 검증에 실패했습니다. 기존 파일은 유지됩니다.");
    output.Flush(true);
   }
   File.Move(staging,destination,true);
   created=false;
   progress?.Report(100);
  }finally{
   if(created)try{File.Delete(staging);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }
}
