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
  var box=new FileBoxWindow([file,notes],(_,selectedFile)=>{check(selectedFile==file,"file box keeps the selected file identity");saved++;return Task.CompletedTask;},_=>cleared++,(_,_)=>{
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
 }
}
