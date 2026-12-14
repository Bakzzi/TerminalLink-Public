using System.IO.Compression;

namespace TerminalLink;

internal static class DesktopFolderPublication {
 internal static SharedFile Publish(SharedFiles store,string folder,string scratchRoot,string[] protectedRoots,CancellationToken cancel){
  folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
  if(!Path.IsPathFullyQualified(folder)||folder.StartsWith(@"\\",StringComparison.Ordinal)||!Directory.Exists(folder))
   throw new IOException("PC의 로컬 폴더를 선택해 주세요.");
  foreach(string root in protectedRoots.Append(scratchRoot)){
   string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
   if(Within(folder,full)||Within(full,folder))throw new IOException("앱 데이터나 임시 저장 위치와 겹치는 폴더는 게시할 수 없습니다.");
  }
  for(var dir=new DirectoryInfo(folder);dir!=null;dir=dir.Parent)Plain(dir.FullName);
  string name=Path.GetFileName(folder)+".zip";
  if(name==".zip"||name.Length>200)throw new IOException("폴더 이름을 확인해 주세요.");
  Directory.CreateDirectory(scratchRoot);
  for(var dir=new DirectoryInfo(scratchRoot);dir!=null;dir=dir.Parent)Plain(dir.FullName);
  string working=Path.Combine(scratchRoot,Guid.NewGuid().ToString("N")),zip=Path.Combine(working,name);
  cancel.ThrowIfCancellationRequested();
  Directory.CreateDirectory(working);
  try{
   using(var output=new BoundedZipStream(zip,cancel))
   using(var archive=new ZipArchive(output,ZipArchiveMode.Create)){
    var pending=new Stack<string>();pending.Push(folder);
    byte[] buffer=new byte[128*1024];
    while(pending.TryPop(out var dir)){
     cancel.ThrowIfCancellationRequested();
     Plain(dir);
     foreach(var item in Directory.EnumerateFileSystemEntries(dir)){
      cancel.ThrowIfCancellationRequested();
      var attrs=Plain(item);
      string relative=Path.GetRelativePath(folder,item).Replace('\\','/');
      if(Path.IsPathRooted(relative)||relative is "." or ".."||relative.StartsWith("../",StringComparison.Ordinal))throw new IOException("선택한 폴더 밖의 파일을 포함할 수 없습니다.");
      if((attrs&FileAttributes.Directory)!=0){archive.CreateEntry(relative+"/");pending.Push(item);continue;}
      using var input=new FileStream(item,FileMode.Open,FileAccess.Read,FileShare.Read);
      using var entry=archive.CreateEntry(relative,CompressionLevel.Fastest).Open();
      for(int n;(n=input.Read(buffer))>0;){cancel.ThrowIfCancellationRequested();entry.Write(buffer,0,n);}
     }
    }
   }
   cancel.ThrowIfCancellationRequested();
   // The existing publisher owns the atomic commit. Returning its result
   // also reports a publication that completed just as cancellation arrived.
   return store.Publish(zip);
  }finally{
   try{File.Delete(zip);Directory.Delete(working,false);}
   catch(IOException error){System.Diagnostics.Trace.TraceWarning("Folder ZIP cleanup failed: {0}",error.Message);}
   catch(UnauthorizedAccessException error){System.Diagnostics.Trace.TraceWarning("Folder ZIP cleanup failed: {0}",error.Message);}
  }
 }
 static bool Within(string item,string directory)=>string.Equals(item,directory,StringComparison.OrdinalIgnoreCase)||
  item.StartsWith(Path.EndsInDirectorySeparator(directory)?directory:directory+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
 static FileAttributes Plain(string path){
  var attrs=File.GetAttributes(path);
  if((attrs&FileAttributes.ReparsePoint)!=0)throw new IOException("연결된 폴더나 파일은 게시할 수 없습니다.");
  return attrs;
 }
 sealed class BoundedZipStream(string path,CancellationToken cancel) : Stream {
  readonly Stream file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
  long written;
  public override bool CanRead=>false;
  public override bool CanSeek=>false;
  public override bool CanWrite=>true;
  public override long Length=>written;
  public override long Position {get=>written;set=>throw new NotSupportedException();}
  public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));
  public override void Write(ReadOnlySpan<byte> buffer){
   cancel.ThrowIfCancellationRequested();
   if(buffer.Length>SharedFiles.MaxFile-written)throw new IOException("압축한 파일이 파일함의 512MB 한도를 넘었습니다.");
   file.Write(buffer);written+=buffer.Length;
  }
  public override void Flush()=>file.Flush();
  public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
  public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
  public override void SetLength(long value)=>throw new NotSupportedException();
  protected override void Dispose(bool disposing){if(disposing)file.Dispose();base.Dispose(disposing);}
 }
}
