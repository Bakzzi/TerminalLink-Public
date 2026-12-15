using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf=System.Windows.Controls;
using Media=System.Windows.Media;

namespace TerminalLink;

public partial class DesktopWindow : Window {
 readonly bool demo;
 readonly DesktopSession session=new();
 readonly CancellationTokenSource life=new();
 readonly SemaphoreSlim tabDiscovery=new(1,1);
 readonly ObservableCollection<DesktopTab> tabs=new();
 readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
 readonly DispatcherTimer catalogTimer=new(){Interval=TimeSpan.FromSeconds(4)};
 readonly VisibilityLease? visibility;
 DesktopTab? selected;
 bool pollAgain,busy,closing,terminalView,changingScroll,windowInitialized;
 readonly SelectionReadSchedule reads=new();
 bool ticking=>reads.Active(selectionVersion);
 long catalogTime;
 Task catalogWork=Task.CompletedTask;
 long selectionVersion;
 Wpf.ScrollViewer? scroll;
 readonly HashSet<long> shown=new();
 readonly bool renderPreview;
 readonly bool liveCheck;
 string actionError="";
 internal Func<Task>? DemoSend;
 public DesktopWindow(bool demo,bool renderPreview=false,bool liveCheck=false,bool showPhoneLink=false){
  this.renderPreview=renderPreview;
  this.liveCheck=liveCheck;
  this.demo=demo;InitializeComponent();InitializeReadingWidth();InitializeChrome();InitializePhoneLink();ShowActivated=!liveCheck&&!renderPreview;Title=demo?"TerminalLink Desktop · 미리보기":"TerminalLink Desktop";
  tabOrder=new(demo?null:Path.Combine(DesktopPaths.Root,"tab-order-v1.json"));
  receipts=new(demo?null:Path.Combine(DesktopPaths.Root,"read-receipts-v1.json"),demo?null:new(AnswerReadStore.SharedDirectory));InitializeUnread();
  Tabs.ItemsSource=tabs;Tabs.SelectionChanged+=async(_,_)=>{if(!reorderingTabs&&Tabs.SelectedItem is DesktopTab t&&t!=selected)await Select(t);};InitializeTabs();
  if(!demo)visibility=new VisibilityLease();
  RefreshButton.Click+=async(_,_)=>await Refresh();RetryButton.Click+=async(_,_)=>{actionError="";if(selected!=null){selected.SendError="";selected.Reader.Retry();selected.RecordLookup.Reset();}await Tick();};
  SendButton.Click+=async(_,_)=>await Send();
  Composer.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&!ImeComposing){e.Handled=true;await Send();}};
  TextCompositionManager.AddPreviewTextInputStartHandler(Composer,(_,_)=>ImeComposing=true);
  TextCompositionManager.AddPreviewTextInputHandler(Composer,(_,_)=>ImeComposing=false);
  Composer.TextChanged+=(_,_)=>{if(!loadingComposer&&selected!=null)selected.View(terminalView).Draft=Composer.Text;};
  ConversationButton.Click+=(_,_)=>SetView(false);TerminalButton.Click+=(_,_)=>SetView(true);
  LatestButton.Click+=(_,_)=>{if(selected is {} tab){tab.View(terminalView).FollowLatest=true;RestoreView(tab,terminalView);}};AttachButton.Click+=(_,_)=>Attach();
  TerminalText.DisplayChanged+=()=>{UpdateTerminalDisplay();if(terminalView&&selected is {} tab)RestoreView(tab,true);};
  TerminalText.AddHandler(Wpf.ScrollViewer.ScrollChangedEvent,new Wpf.ScrollChangedEventHandler((_,_)=>{if(terminalView)SaveVisiblePosition();UpdateLatestButton();}));
  if(!demo)CodexControls.Warm();
  InitializeRequests();InitializeCodexControls();FileBoxButton.Click+=async(_,_)=>await Action(()=>{FileBox();return Task.CompletedTask;});
  NativeButton.Click+=async(_,_)=>await NativeToggle();
  foreach(var key in new[]{"ENTER","ESC","TAB","UP","DOWN","LEFT","RIGHT","CTRL+C"}){
   var button=Button(key);button.Margin=new(2);button.Padding=new(9,6,9,6);button.Click+=async(_,_)=>{var tab=selected;if(tab==null||busy)return;await Action(async()=>{if(!demo)await Task.Run(()=>session.Key(tab,key=="CTRL+C"?"C":key,key=="CTRL+C"));});};Keys.Children.Add(button);
  }
  Loaded+=async(_,_)=>{
   if(windowInitialized)return;windowInitialized=true;
   scroll=FindScroll(Messages);if(scroll!=null)scroll.ScrollChanged+=(_,_)=>{if(!terminalView){SaveVisiblePosition();AcknowledgeVisibleReply();}UpdateLatestButton();};
   if(demo){LoadDemo();if(renderPreview)ExportPreview();return;}
   await EnsurePhoneLink(showPhoneLink,showPhoneLink);if(PhoneShuttingDown)return;phoneHealth.Start();
   await Refresh();
   timer.Tick+=async(_,_)=>{if(!ticking)await Tick();};
   catalogTimer.Tick+=(_,_)=>{if(catalogWork.IsCompleted)catalogWork=Refresh(true);};
   Activated+=(_,_)=>WakeRead();
   timer.Start();catalogTimer.Start();UpdateUnreadTimer();if(liveCheck)_=VerifyLive();
  };
  Closing+=async(_,e)=>{
   if(PhoneNeedsClose){e.Cancel=true;if(await PreparePhoneClose())Close();return;}
   closing=true;timer.Stop();catalogTimer.Stop();unreadTimer.Stop();phoneHealth.Stop();life.Cancel();DismissCodexMenu();visibility?.Dispose();
  };
  Closed+=(_,_)=>{_=Task.Run(async()=>{await backgroundWork;session.Dispose();});};
  SetView(false);SetIcon();InitializeTray();InitializeUpdates();
 }
 bool ImeComposing;
 void SetIcon()=>Icon=DesktopIcon.Image;
 internal static Wpf.Button Button(string text)=>new(){Content=text,Padding=new(12,8,12,8),Margin=new(4)};
 internal static Wpf.ScrollViewer? FindScroll(DependencyObject root){if(root is Wpf.ScrollViewer s)return s;for(int i=0;i<Media.VisualTreeHelper.GetChildrenCount(root);i++){var found=FindScroll(Media.VisualTreeHelper.GetChild(root,i));if(found!=null)return found;}return null;}
 async Task Action(Func<Task> action){try{await action();}catch(OperationCanceledException){}catch(Exception e){Error(e is TimeoutException?"처리 결과를 확인하지 못했습니다. 자동으로 재전송하지 않았습니다.":e.Message);}}
 void Error(string message){actionError=DesktopErrorText.Display(message);ShowNotice(actionError);}
 void ShowNotice(string message){
  var visibility=message.Length>0?Visibility.Visible:Visibility.Collapsed;
  if(Notice.Text==message&&NoticeBar.Visibility==visibility)return;
  var tab=selected;bool follow=tab?.FollowBottom==true,wasChanging=changingScroll;
  double offset=scroll?.VerticalOffset??0;
  if(terminalView)SaveVisiblePosition();
  changingScroll=true;
  try{
   Notice.Text=message;NoticeBar.Visibility=visibility;
   if(tab==null||phoneView)return;
   if(terminalView)return;
   // A banner changes the viewport, not the user's scroll intent. Complete
   // that layout while ScrollChanged is suppressed, then restore the position.
   UpdateLayout();
   if(scroll!=null){if(follow){if(Messages.Items.Count>0)Messages.ScrollIntoView(Messages.Items[^1]);scroll.ScrollToEnd();}else scroll.ScrollToVerticalOffset(offset);}
   UpdateLayout();
  }finally{changingScroll=wasChanging;if(terminalView&&tab!=null&&!phoneView)RestoreView(tab,true);}
 }
 void ExportPreview(){
  var delayed=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(600)};
  delayed.Tick+=(_,_)=>{delayed.Stop();UpdateLayout();var visual=(FrameworkElement)Content;var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,96,96,Media.PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"desktop-preview.png")))encoder.Save(output);Close();};delayed.Start();
 }
 async Task Refresh(bool periodic=false){if(demo)return;await Action(async()=>{
  if(periodic){if(!await tabDiscovery.WaitAsync(0,life.Token))return;}
  else await tabDiscovery.WaitAsync(life.Token);
  try{
   var known=periodic?tabs.Select(tab=>tab.Id).ToHashSet():new HashSet<string>();
   var fresh=await Task.Run(()=>session.Discover(known,life.Token));if(closing)return;
   bool waiting=fresh.Count==0&&DesktopSession.Windows().Count>0;
   if(waiting!=waitingForShell){waitingForShell=waiting;catalogTime=0;}
   ApplyTabCatalog(fresh,t=>t.ProcessAlive()!=false,known);
  }finally{tabDiscovery.Release();}
 });}
 void ApplyTabCatalog(IReadOnlyList<ConsoleTarget> fresh,Func<ConsoleTarget,bool> processAlive,IReadOnlySet<string>? preserveNames=null){
  bool changed=false;
  var existing=tabs.ToDictionary(tab=>tab.Id);
  var ids=fresh.Select(t=>t.Id).ToHashSet();
  foreach(var target in fresh){
   if(existing.TryGetValue(target.Id,out var prior)){prior.Rename(preserveNames?.Contains(target.Id)==true?target with{Name=prior.Target.Name}:target);continue;}
   var added=new DesktopTab(target,receipts);existing.Add(target.Id,added);tabs.Add(added);changed=true;
  }
  // A partial catalog can miss a still-running console. Keep its per-tab state until its exact process has exited.
  foreach(var old in tabs.Where(t=>!ids.Contains(t.Id)&&!processAlive(t.Target)).ToArray()){old.RecordLookup.Reset();tabs.Remove(old);changed=true;}
  if(changed)ApplyTabOrder();
  if(changed||catalogTime==0){EnsureTabSelection();if(selected!=null)UpdateFooter();UpdateUnreadTimer();}
  catalogTime=Environment.TickCount64;
 }
 async Task Select(DesktopTab tab){
  if(closing)return;
  // Background rediscovery must not dismiss the phone page; explicit tab clicks do.
  SaveVisiblePosition(true);changingScroll=true;
  DismissCodexMenu();actionError="";selected=tab;UpdateTabControls();LoadComposer();Messages.ItemsSource=tab.Messages;TabTitle.Text=tab.Name;
  ShowSelectedView();AttachmentLabel();
  long version=++selectionVersion;if(demo)return;
  try{
   await Task.Run(()=>session.Select(tab,version));
   if(selected==tab&&selectionVersion==version&&!closing)WakeRead();
  }catch(Exception e){if(!closing&&selected==tab&&selectionVersion==version)Error(e.Message);}
 }
 void WakeRead(){
  if(closing||demo)return;
  timer.Interval=DesktopPollCadence.Selected(timer.Interval,true,IsActive);
  _=Tick();
 }
 async Task Tick(){
  if(closing||demo)return;
  if(ticking){pollAgain=true;return;}
  var tab=selected;if(tab==null)return;long version=selectionVersion;
  reads.Begin(version);pollAgain=false;bool changed=false;
  try{
   visibility?.CheckHealth();
   Task? ready=null;
   var result=await Task.Run(()=>session.Read(tab,t=>ready=t));
   if(closing||selected!=tab||selectionVersion!=version)return;
   if(ready!=null)reads.Watch(version,ready,()=>!closing&&selected==tab&&selectionVersion==version,WakeRead);
   changed=ApplyRead(tab,result);
   if(result.frame!=null&&!shown.Contains(tab.Target.Window.Handle)){
    await visibility!.Set(tab.Target.Window,true);shown.Add(tab.Target.Window.Handle);NativeButton.Content="Windows Terminal 열기";
   }
  }catch(OperationCanceledException){}catch(Exception e){if(!closing&&selected==tab&&selectionVersion==version)Error(e.Message);}
  finally{
   if(reads.End(version)&&!closing&&selectionVersion==version){
    bool hot=changed||busy||selected is {HasRequest:true}||selected is {Working:true}||selected is {ReadingRecord:true}||IsActive&&terminalView;
    var interval=DesktopPollCadence.Selected(timer.Interval,hot,IsActive);
    if(timer.Interval!=interval)timer.Interval=interval;
    if(pollAgain){pollAgain=false;_=Dispatcher.BeginInvoke(()=>{if(version==selectionVersion)WakeRead();},DispatcherPriority.Background);}
   }
  }
 }
 static (string name,bool ready,bool reading,bool first,bool working,string error) ReadView(DesktopTab tab)=>
  (tab.Name,tab.Ready,tab.ReadingRecord,tab.NewIdentity.Length>0,tab.Working,tab.Error);
 bool ApplyRead(DesktopTab tab,(ConsoleFrame? frame,Conversation? conversation,string? error) result){
  var before=tab.View(false);long previousDraft=before.DraftVersion;var original=tab.Original;var oldView=ReadView(tab);var request=tab.Request;
  bool verified=ConversationReader.IsOriginal(result.conversation);
  bool changedChat=!terminalView&&result.frame!=null&&(verified
   ?original?.id!=result.conversation!.id||!ReferenceEquals(original?.messages,result.conversation.messages)
   :tab.Ready);
  if(changedChat){SaveVisiblePosition(true);changingScroll=true;}
  if(result.frame!=null){
   tab.Accept(result.frame,result.conversation);
   if(tab.Target.Name!=result.frame.title&&result.frame.title.Length>0)tab.Rename(tab.Target with{Name=result.frame.title});
   if(terminalView&&TerminalText.Text!=result.frame.text)SetTerminalText(result.frame.text);
  }
  if(result.error!=null){if(result.frame==null)tab.ReadFailed(result.error);else{tab.Error=result.error;tab.ReadingRecord=false;}}
  bool switched=!ReferenceEquals(before,tab.View(false));
  if(switched){if(!terminalView)LoadComposer();AttachmentLabel();}
  else if(!terminalView&&before.DraftVersion!=previousDraft)LoadComposer();
  bool deliveryChanged=tab.RefreshDelivery(Environment.TickCount64);
  var currentRequest=tab.Request;
  bool requestChanged=!ReferenceEquals(request,currentRequest)&&(request==null||currentRequest==null||!DesktopTab.SameRequest(request,currentRequest));
  var panel=PanelFor(tab);
  bool refresh=deliveryChanged||switched||!ReferenceEquals(original,tab.Original)||oldView!=ReadView(tab)||requestChanged||
   CodexChanged(panel)||before.CommandUntil>0&&Environment.TickCount64>=before.CommandUntil;
  if(refresh)RenderState();
  if(changedChat||!terminalView&&switched)RestoreView(tab,false);
  return refresh;
 }
 async Task VerifyLive(){
  var results=new List<object>();var windows=tabs.Select(t=>t.Target.Window).DistinctBy(w=>w.Handle).ToArray();
  try{
   foreach(var tab in tabs.ToArray()){
    if(closing)break;Tabs.SelectedItem=tab;
    long until=Environment.TickCount64+18000;
    while(!closing&&(!tab.Ready||!shown.Contains(tab.Target.Window.Handle))&&Environment.TickCount64<until)await Task.Delay(300);
    results.Add(new{tab=tab.Name,tab.Ready,messages=tab.Messages.Count,source=tab.Original?.source,valid=tab.Target.Valid,hidden=WindowVisibility.Hidden(tab.Target.Window),error=tab.Error,actionError,remoteDiagnostic=RemoteCodexFeed.Diagnostic,answerAnchors=tab.Frame==null?0:RemoteCodexFeed.AnswerAnchors(tab.Frame).Length});
   }
   UpdateLayout();var visual=(FrameworkElement)Content;var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)visual.ActualWidth,(int)visual.ActualHeight,96,96,Media.PixelFormats.Pbgra32);bmp.Render(visual);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"desktop-live.png")))encoder.Save(output);
  }catch(Exception e){results.Add(new{error=e.Message});}
  finally{
   visibility?.Dispose();
   var restored=windows.Select(w=>new{sameWindow=WindowVisibility.Same(w),hidden=WindowVisibility.Same(w)?WindowVisibility.Hidden(w):-1}).ToArray();
   File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"desktop-live-check.json"),JsonSerializer.Serialize(new{results,restored,inputsSent=0,memoryMB=Process.GetCurrentProcess().WorkingSet64/1024/1024},new JsonSerializerOptions{WriteIndented=true}));Close();
  }
 }
 void UpdateFooter()=>Footer.Text=demo?"미리보기 · 실제 터미널에 입력하지 않음":$"{tabs.Count}개의 터미널 · 로컬 연결";
 void RenderState(){
  UpdateLatestButton();
  UpdateCodexControls();
  if(selected==null)return;var tab=selected;
  tab.RefreshDelivery(Environment.TickCount64);
  Composer.IsEnabled=!tab.Sending;AttachButton.IsEnabled=CanAttach(tab);AttachmentChips.IsEnabled=!tab.Sending;NativeButton.IsEnabled=true;
  TabTitle.Text=tab.Name;EmptyText.Visibility=!terminalView&&tab.Messages.Count==0?Visibility.Visible:Visibility.Collapsed;
  EmptyText.Text=tab.NewIdentity.Length>0?"새 Codex 대화입니다.\n아래에서 첫 메시지를 보내세요. 첨부는 대화가 시작된 뒤 사용할 수 있어요.":!tab.ReadingRecord&&tab.Error.Length>0?"대화 기록을 확인하지 못했습니다.\n일반 메시지는 아래 입력창에서 선택한 터미널로 보낼 수 있습니다.":tab.Ready?"아직 표시할 대화가 없습니다.":"대화 원본을 읽고 있어요.";
  var sendError=tab.View(terminalView).SendError;
  ShowNotice(DesktopErrorText.Display(actionError.Length>0?actionError:sendError.Length>0?sendError:tab.Error.Length>0?(tab.Messages.Count>0?"연결 확인 중입니다. 마지막으로 확인한 대화를 유지합니다. "+DesktopErrorText.Display(tab.Error):tab.Error):tab.ReadingRecord&&tab.Messages.Count>0?"대화 원본을 다시 확인하고 있어요.":""));
  SendButton.IsEnabled=!busy&&tab.CanClose;SendButton.Content=tab.Sending?"전송 중…":"전송 ↑";
  bool hasPendingRequest=RenderRequests(tab);
  var last=tab.Original?.messages.LastOrDefault();
  var state=tab.View(false);
  if(Environment.TickCount64>=state.CommandUntil)state.CommandUntil=0;
  ActivityText.Text=PendingSetting()!=null?"설정 적용 중…":state.CommandUntil>0?state.CommandStatus:tab.Sending?"입력 중…":state.Restored!=null&&!terminalView?"복원됨 · 다시 보내기 전에 터미널에 남은 글이 있는지 확인하세요.":tab.Working?"작업 중…":tab.DeliveryStatus.Length>0?tab.DeliveryStatus:!hasPendingRequest&&last?.role=="assistant"&&last.phase is "final" or "final_answer"?"답변 완료":"";
  UpdateFooter();
 }
 void UpdateLatestButton(){
  if(selected==null||!terminalView&&selected.Messages.Count==0){LatestButton.Visibility=Visibility.Hidden;return;}
  if(changingScroll)return;
  bool older=terminalView?TerminalText.ExtentHeight-TerminalText.ViewportHeight-TerminalText.VerticalOffset>1:scroll!=null&&scroll.ScrollableHeight-scroll.VerticalOffset>1;
  // Reserve the row's size so hiding the button cannot shift the scroll viewport.
  LatestButton.Visibility=older?Visibility.Visible:Visibility.Hidden;
 }
 void Bottom(){if(selected is {} tab){tab.View(false).FollowLatest=true;if(!terminalView)RestoreView(tab,false);}}
 internal void RestoreText(ChatRow row){
  if(terminalView||busy||selected is not {} tab||!row.ShowRestore)return;
  if(Composer.Text.Length>0||tab.Attachments.Count>0){
   Error("입력창에 작성 중인 내용이 있습니다. 먼저 비운 뒤 복원해 주세요.");return;
  }
  if(!tab.RestoreText(row))return;
  actionError="";LoadComposer();RenderState();Composer.CaretIndex=Composer.Text.Length;Composer.Focus();
 }
 async Task Send(){
  var tab=selected;if(tab==null||busy||!tab.CanClose)return;
  string text=Composer.Text;bool terminal=terminalView;var view=tab.View(terminal);
  string[] attachments=terminal?[]:view.Attachments.ToArray();
  if(string.IsNullOrWhiteSpace(text)&&attachments.Length==0)return;
  bool start=!demo&&!terminal&&tab.NewIdentity.Length>0;
  bool echo=tab.CanEcho(terminal);
  if(start&&attachments.Length>0){Error("첫 메시지를 보낸 뒤 첨부할 수 있습니다. 선택한 첨부는 유지됩니다.");return;}
  if(!demo&&attachments.Length>0&&(!tab.Ready||tab.Original==null)){Error("첨부할 대화 원본을 확인하지 못했습니다. 선택한 첨부는 유지됩니다.");return;}
  long draftVersion=view.DraftVersion;
  var target=tab.Target;string thread=tab.Original?.id??"";long after=tab.Original?.messages.LastOrDefault()?.sequence??0;
  view.SendError="";actionError="";tab.Starting=start;busy=tab.Sending=true;RenderState();WakeRead();
  try{
   string[] deliveredImages=Array.Empty<string>();
   if(demo){if(DemoSend!=null)await DemoSend();}
   else deliveredImages=await Task.Run(()=>session.Send(target,thread,attachments,text,terminal,life.Token));
   if(closing)return;
   bool sameView=selected==tab&&terminalView==terminal&&ReferenceEquals(tab.View(terminal),view);
   bool followSend=sameView&&!terminal&&(attachments.Length>0||!ChatCommands.Standalone(text));
   if(followSend){SaveVisiblePosition(true);changingScroll=true;}
   // Plain Enter and raw shell input have no conversation receipt.
   if(echo&&thread.Length>0)
    tab.ConfirmSent(thread,after,text,attachments,deliveredImages);
   else if(start&&ReferenceEquals(tab.View(false),view))tab.ConfirmStart(text);
   if(view.DraftVersion==draftVersion){view.Draft="";if(sameView)LoadComposer();}
   foreach(string attachment in attachments)view.Attachments.Remove(attachment);
   if(selected==tab)AttachmentLabel();
   if(followSend)RestoreView(tab,false);
  }catch(Exception e){
   if(!closing)view.SendError=e is TimeoutException?"전송 결과를 확인하지 못했습니다. 입력 내용은 유지했습니다. 터미널을 확인해 주세요.":
    e is UnconfirmedConsoleInputException?DesktopErrorText.Display(e.Message)+" 작성한 내용은 유지했습니다.":DesktopErrorText.Display(e.Message);
  }
  finally{busy=tab.Sending=false;tab.Starting=false;if(!closing){RenderState();if(selected==tab){Composer.Focus();WakeRead();}}}
 }
 bool CanAttach(DesktopTab tab)=>!terminalView&&!tab.Sending&&tab.Ready&&tab.Original!=null&&tab.NewIdentity.Length==0;
 void Attach(){
  var tab=selected;if(tab==null||!CanAttach(tab))return;var view=tab.View(false);
  var picker=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Title="사진 또는 파일 첨부",Filter="모든 파일|*.*"};
  if(picker.ShowDialog(this)!=true)return;
  if(selected!=tab||!ReferenceEquals(view,tab.View(false))||!CanAttach(tab)){Error("대화가 바뀌었거나 아직 확인되지 않았습니다. 표시된 대화에서 다시 첨부해 주세요.");return;}
  if(view.Attachments.Count+picker.FileNames.Length>4){Error("사진과 파일은 합쳐서 4개까지 첨부할 수 있습니다.");return;}
  view.Attachments.AddRange(picker.FileNames);AttachmentLabel();
 }
 void AttachmentLabel(){
  AttachmentChips.Children.Clear();
  var tab=selected;
  bool visible=!terminalView&&tab!=null&&tab.Attachments.Count>0;
  AttachmentChips.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
  AttachmentChips.IsEnabled=tab is {Sending:false};
  if(!visible||tab==null)return;
  var view=tab.View(false);
  for(int i=0;i<view.Attachments.Count;i++){
   int index=i;string path=view.Attachments[i],name=Path.GetFileName(path);
   var label=new Wpf.TextBlock{Text=name,MaxWidth=178,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,
    Margin=new(8,0,2,0),Foreground=ThemedWindow.Brush("#D4E7E4")};
   var remove=new Wpf.Button{Content="×",Width=24,Height=25,Padding=new(0),Margin=new(2,0,2,0),Background=Media.Brushes.Transparent,ToolTip=name+" 첨부 제거"};
   System.Windows.Automation.AutomationProperties.SetName(remove,name+" 첨부 제거");
   remove.Click+=(_,_)=>{
    if(selected!=tab||terminalView||tab.Sending||!ReferenceEquals(view,tab.View(false))||index>=view.Attachments.Count||view.Attachments[index]!=path)return;
    view.Attachments.RemoveAt(index);AttachmentLabel();
   };
   var chip=new Wpf.StackPanel{Orientation=Wpf.Orientation.Horizontal};chip.Children.Add(label);chip.Children.Add(remove);
   AttachmentChips.Children.Add(new Wpf.Border{Child=chip,Background=ThemedWindow.Brush("#293735"),BorderBrush=ThemedWindow.Brush("#405954"),BorderThickness=new(1),
    CornerRadius=new(6),Margin=new(0,2,6,2),ToolTip=name});
  }
 }
 async Task NativeToggle(){if(selected==null||demo)return;await Action(async()=>{
  var target=selected.Target;bool visible=WindowVisibility.Hidden(target.Window)==0;
  if(visible){await visibility!.Set(target.Window,true);shown.Add(target.Window.Handle);NativeButton.Content="Windows Terminal 열기";return;}
  await visibility!.Set(target.Window,false);NativeButton.Content="Windows Terminal 숨기기";
  using var worker=Process.Start(DesktopProgram.Worker("--open-native",target))??throw new IOException("기존 탭을 선택하지 못했습니다.");_=worker.StandardError.ReadToEndAsync();
  try{string? outcome=await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(6));if(outcome!="ok"){WindowVisibility.ShowForeground(target.Window);throw new IOException(outcome??"창은 표시했지만 탭 선택을 확인하지 못했습니다.");}}
  finally{try{if(!worker.HasExited)worker.Kill();}catch{}}
 });}
 void FileBox(){
  if(demo){Error("미리보기에서는 개인 파일함을 열지 않습니다.");return;}
  var directory=Path.Combine(DesktopPaths.Existing,"shared-files");var store=new SharedFiles(directory);
  // Find is read-only; List also cleans old files, so do not call it from this client.
  var items=Directory.Exists(directory)?Directory.EnumerateDirectories(directory).Select(Path.GetFileName).Where(n=>Regex.IsMatch(n??"","^[a-f0-9]{32}$")).Select(n=>store.Find(n!)).OfType<SharedFile>().ToArray():Array.Empty<SharedFile>();
  var received=new ReceivedFiles(DesktopPaths.Root);
  var win=new FileBoxWindow(items,async(owner,file,progress)=>{
   var save=new Microsoft.Win32.SaveFileDialog{FileName=file.name};
   if(save.ShowDialog(owner)!=true)return null;
   string path=save.FileName;
   await Task.Run(()=>FileBoxDownload.Save(store,file,path,progress));
   return path;
  },owner=>{
   items=((FileBoxWindow)owner).Items;
   if(!MessageDialog.Confirm(owner,"파일함 비우기",$"현재 표시된 파일 {items.Length}개를 파일함에서 삭제합니다.\n\nPC 원본과 휴대폰에 받은 파일은 유지됩니다.","비우기",true))return;
   var result=FileBoxClear.Remove(store,items);string message=result.failed==0?$"파일 {result.removed}개를 파일함에서 삭제했습니다.":$"{result.removed}개를 삭제했습니다. {result.failed}개는 삭제하지 못했거나 변경됐습니다. 파일함을 다시 확인해 주세요.";
   MessageDialog.Notify(owner,"파일함 비우기",message);owner.Close();
  },async(owner,cancel)=>{
   var picker=new Microsoft.Win32.OpenFolderDialog{Title="파일함에 올릴 폴더 선택"};
   if(picker.ShowDialog(owner)!=true)return null;
   string scratch=Path.Combine(DesktopPaths.Root,"folder-publication");
   string[] restricted=[DesktopPaths.Existing,DesktopPaths.Root,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex")];
   return await Task.Run(()=>DesktopFolderPublication.Publish(store,picker.FolderName,scratch,restricted,cancel),cancel);
  },received,FileBoxDownload.Open){Owner=this};win.ShowDialog();
 }
 void LoadDemo(){
  if(renderPreview){LoadUxPreview();return;}
  var t=new DesktopTab(new(new(0,0,"미리보기","WindowsTerminal"),1,1,"TerminalLink · 미리보기"));tabs.Add(t);var conversation=new Conversation("demo",new[]{new ConversationMessage("user","","모바일에서 하던 대화를 PC에서도 이어서 할 수 있어?",1),new ConversationMessage("assistant","final","네. 같은 터미널의 질문과 답변을 PC 화면에서 확인하고 바로 입력할 수 있어요.\n\n**기존 작업은 그대로 유지돼요.**\n\n| 기능 | 동작 |\n| --- | --- |\n| 대화 | 질문과 답변 읽기 |\n| 요청 | 대화에서 선택 또는 직접 답변 |\n| Windows Terminal | 같은 창을 숨기거나 다시 표시 |\n\n창 오른쪽 위의 **닫기**를 누르면 숨긴 Windows Terminal이 다시 나타납니다.",2)},false,new[]{new QueuedQuestion("demo-q","PC 화면에서 요청도 바로 답할 수 있는지 확인해 볼까요?",new[]{"확인했어요","다시 볼게요"})});t.Accept(new("미리보기","PS> 기존 Windows Terminal의 텍스트가 표시됩니다.",80,25,0,0,Array.Empty<int>()),conversation);Tabs.SelectedItem=t;Bottom();
 }
 void LoadUxPreview(){
  DesktopTab Add(int number,string title,Conversation original){
   var tab=new DesktopTab(new(new(0,0,title,"WindowsTerminal"),number,number,title),receipts);
   tab.Accept(new(title,"",80,25,0,0,[]),original);tabs.Add(tab);return tab;
  }
  var questions=new[]{
   new QueuedQuestion("review:0","어느 범위부터 검토할까요?",["현재 변경 사항","전체 화면"]),
   new QueuedQuestion("review:1","파일은 어떤 형식으로 저장할까요?",["PDF","원본 유지"])
  };
  var main=Add(1,"화면 검토",new("preview-review",[
   new("user","","작업 화면을 검토하고, 공유할 파일도 정리해 줘.",1),
   new("assistant","final","검토할 화면과 공유할 파일을 정리했어요.\n\n| 항목 | 상태 |\n| --- | --- |\n| 화면 시안 | 검토 준비 완료 |\n| 변경 요약 | 공유 파일함에 보관 |\n\n검토 범위와 저장 형식을 정해 주면 다음 작업을 이어갈게요.",2)
  ],false,questions,source:"remote",weeklyUsage:new(42,DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600,DateTimeOffset.UtcNow.ToUnixTimeSeconds()),model:"gpt-5",reasoningEffort:"high"){RemoteCatalog=new("",[new("gpt-5",["medium","high"])])});
  Add(2,"자료 정리",new("preview-notes",[new("assistant","final","업로드한 자료를 확인했어요.",1)],false,[]));
  Add(3,"기록 확인",new("preview-history",[new("user","","지난 작업을 이어서 확인해 줘.",1)],false,[]));
  main.Attachments.AddRange(["화면 시안.png","변경 요약.pdf"]);main.Draft="우선 변경된 화면부터 확인해 줘.";
  Tabs.SelectedItem=main;Bottom();
 }
}
