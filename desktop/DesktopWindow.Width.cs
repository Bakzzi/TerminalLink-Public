using System.Windows;

namespace TerminalLink;

public partial class DesktopWindow {
 // One display preference for every tab. Never store it in a conversation or connector profile.
 void InitializeReadingWidth(){
  string? path=demo||liveCheck?null:Path.Combine(DesktopPaths.Root,"reading-width-v1.txt");
  bool full=ReadFullWidth(path);
  (full?FullWidthButton:StandardWidthButton).IsChecked=true;
  ApplyReadingWidth(full);
  StandardWidthButton.Checked+=(_,_)=>Change(false);
  FullWidthButton.Checked+=(_,_)=>Change(true);

  void Change(bool wide){
   SaveVisiblePosition(true);
   var tab=selected;
   if(tab!=null)changingScroll=true;
   ApplyReadingWidth(wide);
   if(tab!=null)RestoreView(tab,terminalView);
   if(!SaveReadingWidth(path,wide))ShowNotice("이번 창에만 적용했습니다. 대화 너비 설정을 저장할 수 없습니다.");
  }
 }

 // Updating the existing template's resources also covers virtualized rows
 // without replacing the message list, request cards or active editors.
 void ApplyReadingWidth(bool wide){
  Resources["MessageLimit"]=wide?double.PositiveInfinity:900d;
  Resources["EditorLimit"]=wide?double.PositiveInfinity:960d;
  Resources["MessageInset"]=wide?new Thickness(8,12,8,16):new Thickness(26,12,26,16);
  Resources["RequestInset"]=new Thickness(wide?8:20,0,wide?8:20,0);
  Resources["EditorInset"]=wide?new Thickness(20,4,20,16):new Thickness(26,4,26,16);
 }

 internal static bool ReadFullWidth(string? path){
  try{return path!=null&&File.Exists(path)&&new FileInfo(path).Length<=16&&File.ReadAllText(path)=="full";}
  catch(IOException){return false;}
  catch(UnauthorizedAccessException){return false;}
 }

 internal static bool SaveReadingWidth(string? path,bool wide){
  if(path==null)return true;
  try{
   Directory.CreateDirectory(Path.GetDirectoryName(path)!);
   string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{File.WriteAllText(temp,wide?"full":"standard");File.Move(temp,path,true);}
   finally{if(File.Exists(temp))File.Delete(temp);}
   return true;
  }catch(IOException){return false;}
  catch(UnauthorizedAccessException){return false;}
 }
}
