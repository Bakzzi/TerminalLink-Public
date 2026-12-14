using System.Windows;
using System.Windows.Automation;
using Binding=System.Windows.Data.Binding;
using System.Windows.Input;
using System.Windows.Shell;
using Wpf=System.Windows.Controls;
using Media=System.Windows.Media;

namespace TerminalLink;

internal class ThemedWindow : Window {
 internal readonly Wpf.ContentControl Body=new();
 internal readonly Wpf.Button CaptionClose;
 readonly Wpf.Border frame;
 readonly Wpf.Button maximize;
 readonly System.Windows.Shapes.Path maximizeGlyph;
 internal static Media.Brush Brush(string color)=>(Media.Brush)new Media.BrushConverter().ConvertFromString(color)!;
 internal ThemedWindow(){
  Icon=DesktopIcon.Image;
  Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/TerminalLink-Desktop;component/Theme.xaml",UriKind.Relative)});
  Background=Brush("#151719");Foreground=Brush("#E9EAED");FontFamily=new Media.FontFamily("Malgun Gothic, Segoe UI");FontSize=14;
  Width=580;Height=420;MinWidth=400;MinHeight=180;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  UseLayoutRounding=true;SnapsToDevicePixels=true;
  WindowChrome.SetWindowChrome(this,new(){CaptionHeight=38,ResizeBorderThickness=new(6),GlassFrameThickness=new(0),CornerRadius=new(8),UseAeroCaptionButtons=false});
  var grid=new Wpf.Grid();grid.RowDefinitions.Add(new(){Height=new(37)});grid.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
  var caption=new Wpf.DockPanel();var buttons=new Wpf.StackPanel{Orientation=Wpf.Orientation.Horizontal};Wpf.DockPanel.SetDock(buttons,Wpf.Dock.Right);caption.Children.Add(buttons);
  Wpf.Button Caption(string name){var b=new Wpf.Button{Style=(Style)Resources["CaptionButton"],ToolTip=name};AutomationProperties.SetName(b,name);buttons.Children.Add(b);return b;}
  maximize=Caption("최대화");maximizeGlyph=new(){Data=Media.Geometry.Parse("M0,0 L10,0 10,10 0,10 Z"),Width=10,Height=10,Stroke=Brush("#B9C2C9"),StrokeThickness=1};maximize.Content=maximizeGlyph;
  maximize.Click+=(_,_)=>{if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);};
  CaptionClose=Caption("닫기");CaptionClose.Tag="close";CaptionClose.Content=new System.Windows.Shapes.Path{Data=Media.Geometry.Parse("M0,0 L10,10 M10,0 L0,10"),Width=10,Height=10,Stroke=Brush("#B9C2C9"),StrokeThickness=1};CaptionClose.Click+=(_,_)=>Close();
  var label=new Wpf.StackPanel{Orientation=Wpf.Orientation.Horizontal,Margin=new(16,0,8,0),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
  label.Children.Add(new Wpf.TextBlock{Text=">_<",FontFamily=new("Consolas"),FontSize=16,Foreground=Brush("#73D8CE"),Margin=new(0,0,9,0)});
  var title=new Wpf.TextBlock{FontSize=12,Foreground=Brush("#A8B2BC"),VerticalAlignment=VerticalAlignment.Center};title.SetBinding(Wpf.TextBlock.TextProperty,new Binding(nameof(Title)){Source=this});label.Children.Add(title);caption.Children.Add(label);
  grid.Children.Add(new Wpf.Border{Background=Brush("#101214"),BorderBrush=Brush("#252A2E"),BorderThickness=new(0,0,0,1),Child=caption});
  Wpf.Grid.SetRow(Body,1);grid.Children.Add(Body);
  frame=new(){Background=Background,BorderBrush=Brush("#30363C"),BorderThickness=new(1),Child=grid};Content=frame;
  Loaded+=(_,_)=>{maximize.Visibility=ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip?Visibility.Visible:Visibility.Collapsed;UpdateChrome();};
  StateChanged+=(_,_)=>UpdateChrome();SizeChanged+=(_,_)=>UpdateChrome();LocationChanged+=(_,_)=>UpdateChrome();DpiChanged+=(_,_)=>UpdateChrome();
 }
 internal void SetBody(UIElement body)=>Body.Content=body;
 void UpdateChrome(){
  bool max=WindowState==WindowState.Maximized;maximizeGlyph.Data=Media.Geometry.Parse(max?"M2,0 L10,0 10,8 M0,2 L8,2 8,10 0,10 Z":"M0,0 L10,0 10,10 0,10 Z");
  string name=max?"이전 크기로":"최대화";maximize.ToolTip=name;AutomationProperties.SetName(maximize,name);
  if(!max){frame.Margin=new(0);frame.BorderThickness=new(1);return;}
  if(PresentationSource.FromVisual(this)==null||ActualWidth<=0||ActualHeight<=0)return;
  var work=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
  var origin=PointToScreen(new System.Windows.Point(0,0));var dpi=Media.VisualTreeHelper.GetDpi(this);
  frame.Margin=new(Math.Max(0,(work.Left-origin.X)/dpi.DpiScaleX),Math.Max(0,(work.Top-origin.Y)/dpi.DpiScaleY),Math.Max(0,(origin.X+ActualWidth*dpi.DpiScaleX-work.Right)/dpi.DpiScaleX),Math.Max(0,(origin.Y+ActualHeight*dpi.DpiScaleY-work.Bottom)/dpi.DpiScaleY));frame.BorderThickness=new(0);
 }
}

internal sealed class MessageDialog : ThemedWindow {
 internal readonly Wpf.Button ConfirmButton,CancelButton;
 internal MessageDialog(string title,string message,string confirm="확인",bool cancel=false,bool destructive=false){
  Title=title;Width=480;MinHeight=0;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
  var panel=new Wpf.StackPanel{Margin=new(24)};
  panel.Children.Add(new Wpf.TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,FontSize=15,LineHeight=24,Margin=new(4,2,4,24)});
  var actions=new Wpf.StackPanel{Orientation=Wpf.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
  CancelButton=DesktopWindow.Button("취소");CancelButton.IsDefault=cancel;CancelButton.Visibility=cancel?Visibility.Visible:Visibility.Collapsed;CancelButton.Click+=(_,_)=>DialogResult=false;actions.Children.Add(CancelButton);
  ConfirmButton=DesktopWindow.Button(confirm);ConfirmButton.IsDefault=!cancel;ConfirmButton.Background=Brush(destructive?"#743B3B":"#397B74");ConfirmButton.Click+=(_,_)=>DialogResult=true;actions.Children.Add(ConfirmButton);
  panel.Children.Add(actions);SetBody(panel);Loaded+=(_,_)=>{if(cancel)CancelButton.Focus();else ConfirmButton.Focus();};
  PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;DialogResult=false;}};
 }
 internal static bool Confirm(Window owner,string title,string message,string confirm,bool destructive=false)=>new MessageDialog(title,message,confirm,true,destructive){Owner=owner}.ShowDialog()==true;
 internal static void Notify(Window? owner,string title,string message){var dialog=new MessageDialog(title,DesktopErrorText.Display(message));if(owner?.IsVisible==true)dialog.Owner=owner;else{dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;dialog.ShowInTaskbar=true;}dialog.ShowDialog();}
}

internal sealed class FileBoxWindow : ThemedWindow {
 internal SharedFile[] Items {get;private set;}
 internal readonly Wpf.Button PublishButton=DesktopWindow.Button("폴더 올리기"),MoreButton=DesktopWindow.Button("⋯");
 internal readonly Wpf.MenuItem ClearItem=new(){Header="파일함 비우기"};
 internal readonly Wpf.StackPanel Rows=new();
 readonly Wpf.TextBlock status=new(){Margin=new(0,10,0,10),TextWrapping=TextWrapping.Wrap,Foreground=Brush("#CBD8DD"),MinHeight=20};
 internal Task PendingAction {get;private set;}=Task.CompletedTask;
 internal Task RefreshCopies {get;private set;}=Task.CompletedTask;
 internal FileBoxWindow(SharedFile[] items,Func<Window,SharedFile,IProgress<int>,Task<string?>> save,Action<Window>? clear=null,
   Func<Window,CancellationToken,Task<SharedFile?>>? publish=null,ReceivedFiles? received=null,Action<string>? open=null){
  Items=items.OrderByDescending(file=>file.created).ToArray();
  Title="파일함";Width=660;Height=455;
  var content=new Wpf.DockPanel{Margin=new(24)};
  var header=new Wpf.StackPanel();Wpf.DockPanel.SetDock(header,Wpf.Dock.Top);content.Children.Add(header);
  var heading=new Wpf.DockPanel();
  var actions=new Wpf.StackPanel{Orientation=Wpf.Orientation.Horizontal};Wpf.DockPanel.SetDock(actions,Wpf.Dock.Right);heading.Children.Add(actions);
  PublishButton.Background=Brush("#397B74");PublishButton.Visibility=publish==null?Visibility.Collapsed:Visibility.Visible;
  PublishButton.ToolTip="선택한 폴더를 ZIP으로 묶어 파일함에 올립니다.";actions.Children.Add(PublishButton);
  MoreButton.Visibility=clear==null?Visibility.Collapsed:Visibility.Visible;MoreButton.Padding=new(13,8,13,8);MoreButton.ToolTip="파일함 메뉴";
  AutomationProperties.SetName(MoreButton,"파일함 메뉴");actions.Children.Add(MoreButton);
  var titles=new Wpf.StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,12,0)};
  titles.Children.Add(new Wpf.TextBlock{Text="공유 파일함",FontSize=23,FontWeight=FontWeights.SemiBold});
  titles.Children.Add(new Wpf.TextBlock{Text="파일은 24시간 보관됩니다.",Foreground=Brush("#A8B2BC"),TextWrapping=TextWrapping.Wrap,Margin=new(0,4,0,0)});
  heading.Children.Add(titles);header.Children.Add(heading);header.Children.Add(status);
  var menu=new Wpf.ContextMenu{PlacementTarget=MoreButton,Placement=Wpf.Primitives.PlacementMode.Bottom,Background=Brush("#252A2E"),Foreground=Brush("#E9EAED")};
  ClearItem.Foreground=Brush("#F2B4B4");menu.Items.Add(ClearItem);MoreButton.ContextMenu=menu;
  MoreButton.Click+=(_,_)=>menu.IsOpen=true;
  bool saving=false;CancellationTokenSource? ongoing=null;
  Closing+=(_,e)=>{if(saving)e.Cancel=true;if(ongoing!=null){e.Cancel=true;ongoing.Cancel();}};
  ClearItem.Click+=(_,_)=>{if(!saving&&ongoing==null&&Items.Length>0)clear?.Invoke(this);};
  void UpdateActions(){
   bool busy=saving||ongoing!=null;
   ClearItem.IsEnabled=Items.Length>0&&clear!=null&&!busy;
   MoreButton.IsEnabled=ClearItem.IsEnabled;
   Rows.IsEnabled=!busy;
   PublishButton.IsEnabled=publish!=null&&!saving;
  }
  var buttons=new Dictionary<SharedFile,Wpf.Button>();
  var copies=new Dictionary<SharedFile,string>();
  int revision=0;
  void Label(Wpf.Button button,SharedFile file,string text){
   button.Content=text;AutomationProperties.SetName(button,file.name+" "+text);
  }
  void ShowAction(Wpf.Button button,SharedFile file){
   bool local=copies.TryGetValue(file,out var path);
   Label(button,file,local?"열기":"다운로드");
   button.ToolTip=local?(FileBoxDownload.DirectOpen(path!)?path:"파일 탐색기에서 위치 열기"):null;
   button.IsEnabled=true;
  }
  async Task Refresh(){
   if(received==null||saving||ongoing!=null)return;
   int ticket=++revision;
   var snapshot=Items;
   var paths=await Task.Run(()=>received.FindAll(snapshot));
   if(ticket!=revision)return;
   copies=paths;
   foreach(var (file,button) in buttons)ShowAction(button,file);
  }
  Activated+=(_,_)=>RefreshCopies=Refresh();
  Closed+=(_,_)=>revision++;
  async Task Act(Wpf.Button button,SharedFile file,bool saveAs){
   if(saving||ongoing!=null||!button.IsEnabled)return;
   int ticket=++revision;
   saving=true;status.Text="";UpdateActions();
   try{
    if(!saveAs&&copies.ContainsKey(file)&&received!=null&&open!=null){
     var path=await Task.Run(()=>received.Find(file));
     if(path==null){
      copies.Remove(file);
      status.Text="저장된 파일을 찾을 수 없습니다. 다시 다운로드할 수 있습니다.";
     }else open(path);
     return;
    }
    var progress=new Progress<int>(value=>{
     if(saving&&revision==ticket)Label(button,file,value+"%");
    });
    string? saved=await save(this,file,progress);
    if(saved==null)return;
    foreach(var previous in copies.Where(pair=>string.Equals(pair.Value,saved,StringComparison.OrdinalIgnoreCase)).Select(pair=>pair.Key).ToArray()){
     copies.Remove(previous);
     if(buttons.TryGetValue(previous,out var oldButton))ShowAction(oldButton,previous);
    }
    if(received!=null&&await Task.Run(()=>received.Remember(file,saved))){
     copies[file]=saved;status.Text=file.name+" 저장 완료";
    }else status.Text="파일을 저장했습니다. 저장 위치를 기억할 수 없습니다.";
   }catch(Exception e){status.Text=DesktopErrorText.Display(e.Message);}
   finally{revision++;saving=false;ShowAction(button,file);UpdateActions();}
  }
  void Redraw(){
   revision++;buttons.Clear();Rows.Children.Clear();
   foreach(var file in Items){
    var row=new Wpf.DockPanel{LastChildFill=true};
    var button=DesktopWindow.Button("다운로드");button.Tag=file;button.MinWidth=90;button.VerticalAlignment=VerticalAlignment.Center;
    buttons.Add(file,button);ShowAction(button,file);
    if(received!=null&&!copies.ContainsKey(file)){Label(button,file,"확인 중…");button.IsEnabled=false;}
    Wpf.DockPanel.SetDock(button,Wpf.Dock.Right);row.Children.Add(button);
    var details=new Wpf.StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,12,0)};
    details.Children.Add(new Wpf.TextBlock{Text=file.name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=file.name});
    details.Children.Add(new Wpf.TextBlock{Text=FileMetadata(file),Foreground=Brush("#A8B2BC"),FontSize=12,Margin=new(0,5,0,0)});
    row.Children.Add(details);
    Rows.Children.Add(new Wpf.Border{Child=row,Background=Brush("#23282B"),BorderBrush=Brush("#353B40"),BorderThickness=new(1),
     CornerRadius=new(8),Padding=new(13,10,9,10),Margin=new(0,0,0,7)});
    button.Click+=(_,_)=>PendingAction=Act(button,file,false);
    var saveAs=new Wpf.MenuItem{Header="다른 이름으로 저장"};
    saveAs.Click+=(_,_)=>PendingAction=Act(button,file,true);
    button.ContextMenu=new Wpf.ContextMenu();button.ContextMenu.Items.Add(saveAs);
   }
   if(Items.Length==0)Rows.Children.Add(new Wpf.TextBlock{Text="보관 중인 파일이 없습니다.",Foreground=Brush("#A8B2BC"),Margin=new(4,20,4,4)});
   UpdateActions();
   if(IsLoaded)RefreshCopies=Refresh();
  }
  Loaded+=(_,_)=>RefreshCopies=Refresh();
  Redraw();
  if(publish!=null){
   PublishButton.Click+=async(_,_)=>{
    if(ongoing!=null){ongoing.Cancel();return;}
    if(saving)return;
    using var cancel=new CancellationTokenSource();ongoing=cancel;
    PublishButton.Content="올리기 취소";status.Text="폴더를 준비하고 있습니다.";UpdateActions();
    try{
     SharedFile? added=await publish(this,cancel.Token);
     if(added!=null){Items=[added,..Items];status.Text=added.name+" 업로드 완료";}
     else status.Text="";
    }catch(OperationCanceledException){status.Text="폴더 올리기를 취소했습니다.";}
    catch(Exception e){status.Text=DesktopErrorText.Display(e.Message);}
    finally{ongoing=null;PublishButton.Content="폴더 올리기";Redraw();}
   };
  }
  content.Children.Add(new Wpf.ScrollViewer{Content=Rows,VerticalScrollBarVisibility=Wpf.ScrollBarVisibility.Auto});
  SetBody(content);
 }
 static string FileMetadata(SharedFile file){
  string size=file.size switch{
   >=1073741824=>$"{file.size/1073741824.0:0.#} GB",
   >=1048576=>$"{file.size/1048576.0:0.#} MB",
   >=1024=>$"{file.size/1024.0:0.#} KB",
   _=>$"{file.size} B"
  };
  try{return size+"  ·  "+DateTimeOffset.FromUnixTimeMilliseconds(file.expires).ToLocalTime().ToString("MM.dd HH:mm")+" 만료";}
  catch(ArgumentOutOfRangeException){return size;}
 }
}
