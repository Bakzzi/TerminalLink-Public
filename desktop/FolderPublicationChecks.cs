using System.IO.Compression;
using System.Security.Cryptography;

namespace TerminalLink;

internal static class FolderPublicationChecks {
 internal static void Run(Action<bool,string> check){
  string root=Path.Combine(AppContext.BaseDirectory,"folder-publication-fixture-"+Guid.NewGuid().ToString("N"));
  string folder=Path.Combine(root,"한글 폴더"),sub=Path.Combine(folder,"하위","파일"),scratch=Path.Combine(root,"scratch"),boxPath=Path.Combine(root,"box");
  Directory.CreateDirectory(sub);Directory.CreateDirectory(Path.Combine(folder,"빈 폴더"));
  File.WriteAllText(Path.Combine(sub,"내용.txt"),"본문");
  File.WriteAllBytes(Path.Combine(folder,"빈 파일.txt"),[]);
  var box=new SharedFiles(boxPath);
  try{
   var item=DesktopFolderPublication.Publish(box,folder,scratch,[boxPath],CancellationToken.None);
   using(var zip=ZipFile.OpenRead(box.Data(item.id))){
    using var text=new StreamReader(zip.GetEntry("하위/파일/내용.txt")!.Open());
    check(item.name=="한글 폴더.zip"&&text.ReadToEnd()=="본문"&&zip.GetEntry("빈 파일.txt")!.Length==0&&zip.GetEntry("빈 폴더/")!=null,"folder publication keeps Korean names, nested data and empty items");
   }
   using(var stream=File.OpenRead(box.Data(item.id)))check(Convert.ToHexString(SHA256.HashData(stream))==item.sha256&&box.List().Single()==item,"published ZIP uses the existing shared file identity and digest");
   try{DesktopFolderPublication.Publish(box,folder,scratch,[boxPath],new CancellationToken(true));check(false,"cancel must stop publication");}
   catch(OperationCanceledException){check(!Directory.EnumerateFileSystemEntries(scratch).Any()&&box.List().Single()==item,"cancellation keeps published files and leaves no scratch data");}
   try{DesktopFolderPublication.Publish(box,root,scratch,[boxPath],CancellationToken.None);check(false,"overlap must stop publication");}
   catch(IOException){check(box.List().Single()==item,"folder selection excludes the file box and scratch workspace");}
  }finally{Directory.Delete(root,true);}
 }
}
