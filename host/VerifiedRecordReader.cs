using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace TerminalLink;

// The parser already buffers an incomplete UTF-8/JSONL row. This reader
// decides when that parser's cursor can be reused and publishes only a stable read.
internal sealed class VerifiedRecordReader {
 internal readonly record struct Stamp(ulong Volume,ulong File,long Length,DateTime Written,string Head,string Tail);
 // Only passed from the connector to its private console worker, never in client JSON.
 internal sealed record RequestCursor(string Path,string Thread,long Position,string Turn,Stamp Prefix);
 readonly RequestCursor? resume;
 internal VerifiedRecordReader(RequestCursor? resume=null){this.resume=resume;}
 CodexFeed? parser;
 Stamp? last;
 string? source;
#if TESTING
 internal Action? AfterSample;
#endif
 internal Conversation? Snapshot {get;private set;}
 internal bool Changed(string path){
  using var input=Open(path);
  return !string.Equals(source,path,StringComparison.OrdinalIgnoreCase)||ReadStamp(input)!=last;
 }
 internal Conversation? Read(string path){
  using var input=Open(path);
  var before=ReadStamp(input);
  if(resume!=null){
   if(path!=resume.Path||resume.Position<=0||resume.Position>=resume.Prefix.Length||
      !SamePrefix(input,last??resume.Prefix))
    throw new IOException("요청의 대화 원본 파일이 바뀌었습니다.");
  }
  if(!string.Equals(source,path,StringComparison.OrdinalIgnoreCase)){last=null;parser=null;}
  if(last==before)return Snapshot;
  bool append=last is {} prior&&before.Volume==prior.Volume&&before.File==prior.File&&before.Length>prior.Length&&
   Boundary(input,0,Math.Min(prior.Length,256))==prior.Head&&
   Boundary(input,Math.Max(0,prior.Length-256),Math.Min(prior.Length,256))==prior.Tail;
  var staged=append&&parser!=null?parser:new CodexFeed();
  var previous=staged.Snapshot;
  if(resume!=null&&!ReferenceEquals(staged,parser))staged.ResumeLocalRequest(resume.Thread,resume.Position,resume.Turn);
  try{
#if TESTING
   AfterSample?.Invoke();
#endif
   staged.ReadAdded(input,before.Length);
   if(!SamePrefix(input,before))throw new IOException("대화 기록을 읽는 동안 파일이 바뀌었습니다.");
   using(var current=Open(path))if(!SamePrefix(current,before))throw new IOException("대화 원본 파일이 바뀌었습니다.");
   parser=staged;last=before;source=path;
   var chat=staged.Snapshot;
   if(previous!=null&&ReferenceEquals(previous,chat))return Snapshot;
   if(resume==null&&chat?.requests is [{LocalStart:>0} first,..])
    chat=chat with{LocalCursor=new(path,chat.id,first.LocalStart,first.RemoteTurn,before)};
   return Snapshot=chat;
  }catch{
   // An incremental parser can have accepted a prefix of an inconsistent
   // read. Its old, immutable snapshot remains visible to the caller.
   if(ReferenceEquals(staged,parser)){parser=null;last=null;}
   throw;
  }
 }
 // An active Codex writer can append after the sampled boundary. Verify the
 // same file and prefix, and leave the appended bytes for the next read.
 static bool SamePrefix(FileStream input,Stamp before){
  long currentLength=input.Length;
  if(currentLength<before.Length)return false;
  var prefix=ReadStamp(input,before.Length);
  return prefix.Volume==before.Volume&&prefix.File==before.File&&prefix.Head==before.Head&&prefix.Tail==before.Tail&&
   (currentLength>before.Length||prefix.Written==before.Written);
 }
 static FileStream Open(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
 static Stamp ReadStamp(FileStream input,long? through=null){
  long length=through??input.Length;
  DateTime written=File.GetLastWriteTimeUtc(input.SafeFileHandle);
  if(!GetFileInformationByHandle(input.SafeFileHandle,out var info))
   throw new IOException("대화 파일의 신원을 확인하지 못했습니다.",Marshal.GetLastWin32Error());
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
