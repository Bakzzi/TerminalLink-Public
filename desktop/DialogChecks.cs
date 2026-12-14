using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf=System.Windows.Controls;
using Media=System.Windows.Media;

namespace TerminalLink;
public partial class DesktopWindow {
 static void DialogSnapshot(Window window,string name){
  window.UpdateLayout();var visual=(FrameworkElement)window.Content;
  var bitmap=new Media.Imaging.RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,96,96,Media.PixelFormats.Pbgra32);bitmap.Render(visual);
  var encoder=new Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(Media.Imaging.BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(AppContext.BaseDirectory,name));encoder.Save(output);
 }
 async Task CheckDialogUi(Action<bool,string> check){
  if(!demo)throw new InvalidOperationException("Synthetic dialog check only");
  MessageDialog Message()=>new("새 탭","선택한 Windows Terminal 창에 새 탭을 추가할까요?","새 탭 만들기",true){Owner=this,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=-4000};
  bool? Run(Action<MessageDialog> action){
   var dialog=Message();Exception? failure=null;
   dialog.Loaded+=(_,_)=>dialog.Dispatcher.BeginInvoke(()=>{try{action(dialog);}catch(Exception e){failure=e;dialog.Close();}},DispatcherPriority.ApplicationIdle);
   var result=dialog.ShowDialog();if(failure!=null)throw failure;return result;
  }
  check(Run(d=>{check(d.CancelButton.IsDefault&&!d.ConfirmButton.IsDefault,"themed confirmation keeps cancel as the default action");DialogSnapshot(d,"desktop-dialog-confirm.png");d.CancelButton.RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent));})!=true,"cancel cannot approve a terminal operation");
  check(Run(d=>d.CaptionClose.RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent)))!=true,"themed title-bar close cannot approve a terminal operation");
  check(Run(d=>d.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(d)!,0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent}))!=true,"Escape cannot approve a terminal operation");
  check(Run(d=>d.ConfirmButton.RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent)))==true,"explicit confirm still approves exactly once");
  long created=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
  var file=new SharedFile("fixture","검토 자료.zip",2361000,"",created,created+86400000);
  var notes=new SharedFile("fixture-notes","화면 변경 요약.pdf",620000,"",created-1000,created+86399000);
  int saved=0,cleared=0,published=0;
  var box=new FileBoxWindow([file,notes],(_,selectedFile,progress)=>{check(selectedFile==file,"file box keeps the selected file identity");saved++;return Task.FromResult<string?>(null);},_=>cleared++,(_,_)=>{
   published++;return Task.FromResult<SharedFile?>(notes with{id="fixture-new",name="업로드된 폴더.zip"});
  }){Owner=this,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=-4000};
  try{box.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);DialogSnapshot(box,"desktop-dialog-files.png");
   var row=(Wpf.DockPanel)((Wpf.Border)box.Rows.Children[0]).Child;var button=(Wpf.Button)row.Children[0];
   var details=(Wpf.StackPanel)row.Children[1];
   check(Equals(button.Tag,file)&&((Wpf.TextBlock)details.Children[1]).Text.Contains("만료"),"file box shows metadata and a separate save control on each row");
   button.RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent));check(saved==1,"themed file box invokes its save action once without reading private files");
   box.PublishButton.RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent));check(published==1&&box.Rows.Children.Count==3,"folder upload appears as its own action and adds a new file row");
   check(box.MoreButton.ContextMenu.Items.Contains(box.ClearItem)&&cleared==0,"the file box keeps destructive clear inside its menu");
   box.ClearItem.RaiseEvent(new RoutedEventArgs(Wpf.MenuItem.ClickEvent));check(cleared==1,"the file box clear menu forwards to its confirmation action");
  }finally{box.Close();}
  var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"TerminalLink-receipt-"+Guid.NewGuid().ToString("N"))).FullName;
  string destination=Path.Combine(folder,"한글 (1).txt");
  var copy=new SharedFile(new string('a',32),"한글.txt",3,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("abc"u8)),created,created+86400000);
  int saves=0;var opened=new List<string>();
  FileBoxWindow Files()=>new FileBoxWindow([copy,copy with{id=new string('b',32)}],(_,item,progress)=>{
   saves++;
   using var source=new MemoryStream("abc"u8.ToArray());
   FileBoxDownload.SaveVerified(source,item,destination,progress:progress);
   return Task.FromResult<string?>(destination);
  },received:new ReceivedFiles(folder),open:opened.Add){Owner=this,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=-4000};
  static Wpf.Button ActionFor(FileBoxWindow w,int i=0)=>(Wpf.Button)((Wpf.DockPanel)((Wpf.Border)w.Rows.Children[i]).Child).Children[0];
  static Task Tap(FileBoxWindow w){
   ActionFor(w).RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent));return w.PendingAction;
  }
  try{
   box=Files();
   try{
    box.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await box.RefreshCopies;
    check(Equals(ActionFor(box).Content,"다운로드"),"new receipt row starts with download");
    await Tap(box);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    check(saves==1&&opened.Count==0&&Equals(ActionFor(box).Content,"열기")&&Equals(ActionFor(box,1).Content,"다운로드"),"verified save changes only the selected row to open without launching it");
    DialogSnapshot(box,"desktop-received.png");
   }finally{box.Close();}
   box=Files();
   try{
    box.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await box.RefreshCopies;
    await Tap(box);
    check(saves==1&&opened.SequenceEqual(new[]{destination}),"reopened file box opens the saved copy once without downloading");
    File.Delete(destination);await Tap(box);
    check(saves==1&&opened.Count==1&&Equals(ActionFor(box).Content,"다운로드"),"deleted copy resets the button without a surprise download or open");
    await Tap(box);
    ActionFor(box,1).RaiseEvent(new RoutedEventArgs(Wpf.Button.ClickEvent));await box.PendingAction;
    check(saves==3&&Equals(ActionFor(box).Content,"다운로드")&&Equals(ActionFor(box,1).Content,"열기"),"saving over the same path clears the previous row immediately");
   }finally{box.Close();}
  }finally{Directory.Delete(folder,true);}
 }
}
