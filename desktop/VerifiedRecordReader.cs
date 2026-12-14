using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace TerminalLink;

// The parser already buffers an incomplete UTF-8/JSONL row. This reader
// verifies the captured byte range even when the writer has appended after it.
internal sealed class VerifiedRecordReader {
 readonly record struct Stamp(ulong Volume,ulong File,long Length,DateTime Written,string Head,string Tail);
 CodexFeed? parser;
 Stamp? last;
 string? source;
 internal Conversation? Snapshot {get;private set;}
 internal bool Changed(string path){
  using var input=Open(path);
  return !string.Equals(source,path,StringComparison.OrdinalIgnoreCase)||ReadStamp(input)!=last;
 }
 internal Conversation? Read(string path,Action? atCapturedBoundary=null){
  using var input=Open(path);
  var before=ReadStamp(input);
  if(!string.Equals(source,path,StringComparison.OrdinalIgnoreCase)){last=null;parser=null;}
  if(last==before)return Snapshot;
  bool append=last is {} prior&&before.Length>prior.Length&&Covers(input,prior,before);
  var staged=append&&parser!=null?parser:new CodexFeed();
  try{
   atCapturedBoundary?.Invoke();
   staged.ReadAdded(input,before.Length);
   if(!Covers(input,before,ReadStamp(input)))throw new IOException("대화 기록을 읽는 동안 파일이 바뀌었습니다.");
   using(var current=Open(path))if(!Covers(current,before,ReadStamp(current)))throw new IOException("대화 원본 파일이 바뀌었습니다.");
   parser=staged;last=before;source=path;
   return Snapshot=staged.Snapshot;
  }catch{
   // An incremental parser can have accepted a prefix of an inconsistent
   // read. Its old, immutable snapshot remains visible to the caller.
   if(ReferenceEquals(staged,parser)){parser=null;last=null;}
   throw;
  }
 }
 static bool Covers(FileStream input,Stamp captured,Stamp actual){
  if(actual.Volume!=captured.Volume||actual.File!=captured.File||actual.Length<captured.Length)return false;
  if(actual.Length==captured.Length)return actual==captured;
  long sample=Math.Min(captured.Length,256);
  return Boundary(input,0,sample)==captured.Head&&Boundary(input,captured.Length-sample,sample)==captured.Tail;
 }
 static FileStream Open(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan);
 static Stamp ReadStamp(FileStream input){
  if(!GetFileInformationByHandle(input.SafeFileHandle,out var info))
   throw new IOException("대화 파일의 신원을 확인하지 못했습니다.",Marshal.GetLastWin32Error());
  long length=((long)info.SizeHigh<<32)|info.SizeLow;
  var written=DateTime.FromFileTimeUtc(((long)info.WriteHigh<<32)|info.WriteLow);
  return new(info.Volume,((ulong)info.FileHigh<<32)|info.FileLow,length,written,
   Boundary(input,0,Math.Min(length,256)),Boundary(input,Math.Max(0,length-256),Math.Min(length,256)));
 }
 static string Boundary(FileStream input,long offset,long count){
  Span<byte> buffer=stackalloc byte[(int)count];
  input.Position=offset;input.ReadExactly(buffer);
  return Convert.ToHexString(SHA256.HashData(buffer));
 }
 [StructLayout(LayoutKind.Sequential)]
 struct FileInfo {
  public uint Attributes,CreationLow,CreationHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,Volume,SizeHigh,SizeLow,Links,FileHigh,FileLow;
 }
 [DllImport("kernel32.dll",SetLastError=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfo info);
}
