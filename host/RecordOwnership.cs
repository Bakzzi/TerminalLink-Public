using System.Runtime.InteropServices;
namespace TerminalLink;

// A per-file query avoids repeated registration and subdivision of large sets
// in Restart Manager. Only other processes are reported for the opened handle.
// Unsupported or incomplete queries go through the existing owner lookup.
internal static class RecordOwnership {
 // Query open file owners on our local record handles. An unsupported file
 // system or a truncated response leaves ownership unknown for the fallback.
 [DllImport("ntdll.dll")]
 static extern int NtQueryInformationFile(Microsoft.Win32.SafeHandles.SafeFileHandle file,out IoStatus status,
  [Out] byte[] buffer,uint length,int informationClass);
 [StructLayout(LayoutKind.Sequential)]struct IoStatus{internal IntPtr status;internal UIntPtr size;}
 internal static int[]? HandleOwners(string path){
  if(!OperatingSystem.IsWindows()||!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\"))return null;
  try{
   using var handle=File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
   byte[] buffer=new byte[IntPtr.Size*257];
   const int FileProcessIdsUsingFileInformation=47;
   if(NtQueryInformationFile(handle,out var result,buffer,(uint)buffer.Length,FileProcessIdsUsingFileInformation)!=0)return null;
   int count=BitConverter.ToInt32(buffer);
   if(count<0||count>256||result.size<(nuint)((count+1)*IntPtr.Size))return null;
   var owners=new int[count];
   for(int i=0;i<count;i++){
    long pid=IntPtr.Size==8?BitConverter.ToInt64(buffer,8*(i+1)):BitConverter.ToUInt32(buffer,4*(i+1));
    if(pid<0||pid>int.MaxValue)return null;
    owners[i]=(int)pid;
   }
   return owners;
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException){return null;}
 }

 internal static (string[] Paths,bool Complete) Owned(IEnumerable<string> paths,int pid,
    Func<string,int[]?>? query=null,Func<string,int[]?>? fallback=null){
  query??=HandleOwners;
  fallback??=CodexFeed.FileOwners;
  var matched=new List<string>();bool complete=true;
  foreach(string path in paths){
   var owners=(pid==Environment.ProcessId?null:query(path))??fallback(path);
   if(owners==null)complete=false;
   else if(owners.Contains(pid))matched.Add(path);
  }
  return (matched.ToArray(),complete);
 }
}
