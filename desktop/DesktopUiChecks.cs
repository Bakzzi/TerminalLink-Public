using System.Windows;
using System.Windows.Threading;
using Media=System.Windows.Media;

namespace TerminalLink;
public partial class DesktopWindow {
 internal async Task CheckSending(){
  var passed=new List<string>();void Check(bool ok,string name){if(!ok)throw new Exception(name);passed.Add("PASS "+name);}
  try{
   if(!demo)throw new InvalidOperationException("Synthetic UI only");
   var first=selected!;Composer.Text="First pending message";
   var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);DemoSend=()=>completion.Task;
   var pending=Send();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   Check(!pending.IsCompleted&&Tabs.IsEnabled&&!Composer.IsEnabled&&!AttachButton.IsEnabled&&!AttachmentChips.IsEnabled&&!SendButton.IsEnabled&&(string)SendButton.Content=="전송 중…","pending send locks its composer and attachment add/remove while sidebar stays enabled");
   var second=new DesktopTab(new(new(0,0,"demo-two","WindowsTerminal"),2,2,"Second synthetic tab"));
   second.Accept(new("demo-two","",80,25,0,0,Array.Empty<int>()),new("demo-two",new[]{new ConversationMessage("user","","Second tab",1)},false));tabs.Add(second);Tabs.SelectedItem=second;
   Composer.Text="Untouched second draft";await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();second.Accept(second.Frame!,second.Original! with{source="remote",RemoteCatalog=new("",[]),weeklyUsage=new(42,now+3600,now)});RenderState();
   Check(WeeklyUsage.Text=="42%","selected tab displays its own weekly used percentage");
   second.Accept(second.Frame!,second.Original! with{weeklyUsage=new(42,now-1,now-3600)});RenderState();
   Check(WeeklyUsage.Text=="--%","expired quota is not displayed as current");
   Check(selected==second&&Messages.ItemsSource==second.Messages&&!pending.IsCompleted,"tab changes complete before the first send acknowledgement");
   Check(Composer.IsEnabled,"another tab draft remains editable during the first tab send");
   second.Accept(second.Frame!,second.Original! with{messages=second.Original!.messages.Append(new("assistant","commentary","Progress before final reply",2)).ToArray()});RenderState();UpdateLayout();
   Check(Messages.Items.Count==2&&((ChatRow)Messages.Items[1]).Speaker=="Codex · 진행중","progress is visible while sending, before any final reply arrives");
   var progressRow=Messages.Items[1];second.Accept(second.Frame!,second.Original! with{messages=second.Original!.messages.Append(new("assistant","final","Fresh reply",3)).ToArray()});RenderState();UpdateLayout();
   Check(Messages.Items.Count==3&&ReferenceEquals(progressRow,Messages.Items[1])&&((ChatRow)Messages.Items[2]).Speaker=="Codex","final reply follows the existing progress row without rebuilding it");
   second.ScrollOffset=88;second.FollowBottom=false;var rows=second.Messages.ToArray();
   MoveTab(first,tabs.Count);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   Check(tabs[1]==first&&Tabs.SelectedItem==second&&selected==second&&Composer.Text=="Untouched second draft"&&second.ScrollOffset==88&&!second.FollowBottom&&second.Messages.SequenceEqual(rows)&&!pending.IsCompleted,"drag reorder during send preserves selection, draft, scroll and message objects");
   MoveTab(first,0);ApplyTabOrder();UpdateLayout();
   var firstRow=(System.Windows.Controls.ListBoxItem)Tabs.ItemContainerGenerator.ContainerFromItem(first);
   var rowTop=firstRow.TranslatePoint(new System.Windows.Point(20,0),Tabs);
   Check(TabDropAt(new(rowTop.X,rowTop.Y+2)).index==0&&TabDropAt(new(rowTop.X,rowTop.Y+firstRow.ActualHeight-2)).index==1,"drop position distinguishes insertion above and below a tab");
   var bitmap=new Media.Imaging.RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,Media.PixelFormats.Pbgra32);bitmap.Render(this);
   var point=Tabs.TransformToAncestor(this).Transform(new System.Windows.Point(8,Math.Max(1,Tabs.ActualHeight-12)));byte[] pixel=new byte[4];bitmap.CopyPixels(new Int32Rect((int)point.X,(int)point.Y,1,1),pixel,4,0);
   Check(pixel[0]<70&&pixel[1]<70&&pixel[2]<70,"sidebar stays dark during a delayed send");
   completion.SetResult();await pending;
   Check(selected==second&&Composer.Text=="Untouched second draft"&&second.Draft==Composer.Text&&first.Draft=="","successful old send preserves selected tab and its draft");
   Check(first.Messages.Any(m=>m.Text=="First pending message"),"successful send is visible before the next original record refresh");
   var written=first.Messages.Single(m=>m.Text=="First pending message");
   Check(written.PendingReceipt&&written.Speaker=="나 · 접수 확인 중","transport completion shows a pending receipt rather than a false completed message");
   var card=new MessageCard{Message=written};var header=(System.Windows.Controls.TextBlock)((System.Windows.Controls.StackPanel)card.Child).Children[0];
   written.RefreshDelivery(Environment.TickCount64+8001);await Dispatcher.Yield(DispatcherPriority.DataBind);
   Check(header.Text=="나 · 접수 미확인"&&written.Text=="First pending message","rendered header changes on missing receipt without rebuilding or erasing message text");
   Tabs.SelectedItem=first;
   RenderState();Check(ActivityText.Text.StartsWith("접수 미확인"),"An earlier answer cannot show completion while the latest message is still unconfirmed");
   first.ConfirmSent(first.Original!.id,first.Original.messages[^1].sequence,"복구할 글",[]);
   var missingRow=first.Messages[^1];
   var recoveryCard=new MessageCard{Message=missingRow};
   var recoveryButton=(System.Windows.Controls.Button)((System.Windows.Controls.StackPanel)recoveryCard.Child).Children[^1];
   await Dispatcher.Yield(DispatcherPriority.DataBind);
   Check(recoveryButton.Visibility==Visibility.Collapsed,"do not offer recovery during normal delivery");
   missingRow.RefreshDelivery(Environment.TickCount64+8100);await Dispatcher.Yield(DispatcherPriority.DataBind);
   Check(recoveryButton.Visibility==Visibility.Visible,"a delayed plain message offers explicit composer recovery");
   RestoreText(missingRow);
   Check(Composer.Text=="복구할 글"&&first.Draft==Composer.Text&&!first.Messages.Contains(missingRow)&&second.Draft=="Untouched second draft","recovery moves only one pending message to its empty original composer without sending");
   Composer.Text="";
   var beforeCommand=first.Messages.ToArray();int commandSends=0;
   DemoSend=()=>{commandSends++;return Task.CompletedTask;};
   Composer.Text="/model";await Send();
   Check(commandSends==1&&Composer.Text==""&&first.Messages.SequenceEqual(beforeCommand),
    "A slash command reaches the desktop send path once and leaves no pending chat bubble");
   Composer.Text="Retry this message";
   completion=new(TaskCreationOptions.RunContinuationsAsynchronously);DemoSend=()=>completion.Task;pending=Send();Tabs.SelectedItem=second;
   completion.SetException(new IOException("Synthetic send failure"));await pending;
   Check(first.Draft=="Retry this message"&&first.SendError=="Synthetic send failure"&&second.SendError==""&&Composer.Text=="Untouched second draft","failed send stays with its original tab and preserves both drafts");
   Tabs.SelectedItem=first;Check(Composer.IsEnabled&&Composer.Text=="Retry this message","failure unlocks the retained draft for editing");completion=new(TaskCreationOptions.RunContinuationsAsynchronously);DemoSend=()=>completion.Task;pending=Send();Check(!Composer.IsEnabled,"retry locks editing again");completion.SetResult();await pending;
   Check(Composer.IsEnabled&&Composer.Text==""&&first.Messages.Any(m=>m.Text=="Retry this message"),"success immediately displays the message and enables a fresh draft");
   first.Ready=false;first.Error="Synthetic original history unavailable";RenderState();
   Check(SendButton.IsEnabled&&Composer.IsEnabled,"history read failure leaves the selected native terminal composer usable");
   var held=first.Messages.ToArray();Composer.Text="Send while history is unavailable";DemoSend=()=>Task.CompletedTask;await Send();
   Check(first.Messages.SequenceEqual(held)&&Composer.Text==""&&first.Error.Length>0,"unbound terminal submission completes without changing the last verified conversation");
   first.Ready=true;first.Error="";Composer.Text="Next draft while sending";
   int opened=0;DemoConfirmAdd=_=>false;DemoOpenTab=_=>{opened++;return Task.FromResult(first.Target);};
   AddTabButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
   Check(opened==0&&tabs.Count==2&&AddTabButton.IsEnabled,"new tab button requires confirmation and cancellation creates nothing");
   var creation=new TaskCompletionSource<ConsoleTarget>(TaskCreationOptions.RunContinuationsAsynchronously);ConsoleTarget? captured=null;
   DemoConfirmAdd=_=>true;DemoOpenTab=t=>{captured=t;opened++;return creation.Task;};var addTask=AddTab();Tabs.SelectedItem=second;await AddTab();
   Check(opened==1&&!AddTabButton.IsEnabled&&captured==first.Target,"new tab fixes the target before awaiting and rejects duplicate creation");
   var newTarget=new ConsoleTarget(first.Target.OriginalWindow,3,3,"Third synthetic tab");creation.SetResult(newTarget);await addTask;
   Check(tabs.Count==3&&tabs.Any(t=>t.Target==newTarget)&&selected==second&&AddTabButton.IsEnabled&&first.Draft=="Next draft while sending"&&second.Draft=="Untouched second draft","new tab discovery preserves the tab selected while creation was in progress");
   Tabs.SelectedItem=first;
   // Exercise the caption commands on this synthetic window only. Keep it invisible
   // while maximizing so validation does not cover the user's working screen.
   Opacity=0;ShowInTaskbar=false;
   async Task ClickCaption(System.Windows.Controls.Button button){button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Task.Delay(120);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();}
   await ClickCaption(MaximizeButton);
   Check(WindowState==WindowState.Maximized,"caption maximize command changes the window state");
   var work=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
   var topLeft=WindowFrame.PointToScreen(new System.Windows.Point(0,0));var bottomRight=WindowFrame.PointToScreen(new System.Windows.Point(WindowFrame.ActualWidth,WindowFrame.ActualHeight));
   Check(topLeft.X>=work.Left-1&&topLeft.Y>=work.Top-1&&bottomRight.X<=work.Right+1&&bottomRight.Y<=work.Bottom+1,$"maximized content and caption stay inside the monitor work area: {topLeft} to {bottomRight}; {work}");
   await ClickCaption(MaximizeButton);await ClickCaption(MinimizeButton);
   Check(WindowState==WindowState.Minimized,"caption minimize command changes the window state");
   RestoreFromTray();await Task.Delay(120);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   for(int i=0;i<20&&WindowState==WindowState.Minimized;i++)await Task.Delay(50);
   Check(WindowState!=WindowState.Minimized&&selected==first&&Composer.Text=="Next draft while sending",$"caption restore preserves the selected conversation and draft ({WindowState})");
   WindowState=WindowState.Normal;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   await CheckUnreadUi(first,second,Check);
   await CheckRequestUi(Check);
   await CheckOriginalRequestReceipt(Check);
   await CheckRequestNavigation(Check);
   await CheckCodexUi(Check);
   await CheckDialogUi(Check);
   await CheckPhoneLink(Check);
   CheckRecordReadiness(Check);
   await CheckTerminalScrolling(Check);
   await CheckTerminalFonts(Check);
   await CheckAttachmentScope(Check);
   CheckReadRefresh(Check);
   CheckCatalogMiss(Check);
   await CheckTabClosing(first,second,Check);
   // WPF activation depends on the active desktop. Provide both activation
   // states to the production gate while leaving the other UI state real.
   bool Idle()=>UpdateIdle(false);
   Check(!Idle(),"automatic update preserves drafts on every tab");
   foreach(var t in tabs)t.Draft="";Composer.Clear();
   Check(Idle(),$"inactive idle desktop can update (busy={busy}, phone={phoneAttaching||phoneClosing}, dialogs={OwnedWindows.Count}, drafts={tabs.Count(t=>t.HasDraft)}, attachments={tabs.Count(t=>t.HasAttachments)})");
   Check(!UpdateIdle(true),"automatic update always waits while the desktop is active");
   first.Sending=true;Check(!Idle(),"automatic update waits for message send");first.Sending=false;
   first.Attachments.Add("synthetic.png");Check(!Idle(),"automatic update waits for attachment");first.Attachments.Clear();
   first.SetClosing(true);Check(!Idle(),"automatic update waits for tab close");first.SetClosing(false);
   var popup=new Window{Owner=this,ShowActivated=false,ShowInTaskbar=false,Left=-4000,Top=-4000};popup.Show();Check(!Idle(),"automatic update waits for request or file dialog");popup.Close();
   var saved=System.Text.Json.JsonSerializer.Deserialize<UpdateView>(SaveUpdateView());Check(saved?.selected==selected?.Id,"automatic update restores selected native tab identity");
  }catch(Exception e){passed.Add("FAIL "+e);Environment.ExitCode=1;}
  finally{File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"desktop-ui-checks.txt"),passed);CloseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));}
 }
 void CheckReadRefresh(Action<bool,string> check){
  var tab=selected!;var original=tab.Original!;
  var frame=tab.Frame! with{title=tab.Target.Name};
  ApplyRead(tab,(frame,original,null));
  long previous=viewRevision;var list=Messages.ItemsSource;
  check(!ApplyRead(tab,(frame,original,null))&&viewRevision==previous&&ReferenceEquals(Messages.ItemsSource,list),
   "unchanged selected-tab polling does not rewrite its UI or scroll restoration");
  var busyFrame=frame with{text="› Ask Codex to do anything\nWorking (1s • esc to interrupt)"};
  check(ApplyRead(tab,(busyFrame,original,null))&&ActivityText.Text=="작업 중…","changing activity still updates a selected tab");
  var spinner=busyFrame with{text=busyFrame.text.Replace("1s","2s")};
  check(!ApplyRead(tab,(spinner,original,null))&&ActivityText.Text=="작업 중…","a changing native working timer does not redraw identical conversation controls");
  ApplyRead(tab,(frame,original,null));
 }
 async Task CheckAttachmentScope(Action<bool,string> check){
  var previous=selected!;
  var tab=new DesktopTab(new(new(0,0,"attachment-scope","WindowsTerminal"),9902,1,"Attachment scope fixture"));
  var frame=new ConsoleFrame("attachment-scope","",80,25,0,0,[]);
  var first=new Conversation("attachment-thread-a",[new("user","","First record",1)],false,[]);
  var second=first with{id="attachment-thread-b"};
  tab.Accept(frame,first);tabs.Add(tab);Tabs.SelectedItem=tab;
  var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  int sends=0;DemoSend=()=>{sends++;return completion.Task;};
  try{
   tab.Attachments.Add("first.png");AttachmentLabel();SetView(true);
   await Send();
   check(sends==0&&tab.Attachments.SequenceEqual(["first.png"])&&AttachmentChips.Visibility==Visibility.Collapsed,"terminal mode does not send or show a pending conversation attachment");
   Composer.Text="ordinary terminal input";completion.SetResult();await Send();
   check(sends==1&&tab.Attachments.SequenceEqual(["first.png"]),"terminal input cannot consume the conversation attachment");
   SetView(false);completion=new(TaskCreationOptions.RunContinuationsAsynchronously);Composer.Text="First attached message";
   var pending=Send();
   tab.Accept(frame,second);LoadComposer();AttachmentLabel();
   check(tab.Attachments.Count==0&&AttachmentChips.Visibility==Visibility.Collapsed&&tab.HasAttachments,"a new original keeps the earlier attachment in its own conversation");
   tab.Attachments.Add("second.png");AttachmentLabel();
   completion.SetResult();await pending;
   check(sends==2&&tab.Attachments.SequenceEqual(["second.png"])&&AttachmentChips.Children.Count==1&&((System.Windows.Controls.Border)AttachmentChips.Children[0]).ToolTip.Equals("second.png"),"late acknowledgement cannot remove an attachment of a different original");
   tab.Attachments.Add("keep.pdf");AttachmentLabel();
   var chip=(System.Windows.Controls.Border)AttachmentChips.Children[0];
   var remove=(System.Windows.Controls.Button)((System.Windows.Controls.StackPanel)chip.Child).Children[1];
   remove.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
   check(tab.Attachments.SequenceEqual(["keep.pdf"])&&AttachmentChips.Children.Count==1,"removing one attachment chip preserves the other file");
   tab.Accept(frame,first);LoadComposer();AttachmentLabel();
   check(tab.Attachments.Count==0&&tab.Messages.Any(row=>row.Text.Contains("first.png")),"late acknowledgement resolves the captured attachment and message in its original conversation");
  }finally{completion.TrySetResult();DemoSend=null;Tabs.SelectedItem=previous;tabs.Remove(tab);}
 }
 async Task CheckRequestNavigation(Action<bool,string> check){
  var prior=selected!;
  var tab=new DesktopTab(prior.Target with{Pid=9906,Started=1,Name="요청 확인"});
  var frame=new ConsoleFrame(tab.Name,"",80,25,0,0,[]);
  var one=new QueuedQuestion("review:0","어느 범위부터 검토할까요?",["현재 변경 사항","전체 화면"]);
  var two=new QueuedQuestion("review:1","파일은 어떤 형식으로 저장할까요?",["PDF","원본 유지"]);
  var original=new Conversation("request-navigation",[new("assistant","final","두 가지를 확인해 주세요.",1)],false,[one,two]);
  tab.Accept(frame,original);tab.FollowBottom=false;tabs.Add(tab);Tabs.SelectedItem=tab;
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
  FrameworkElement? Find(DependencyObject node,string name){
   if(node is FrameworkElement e&&e.Name==name)return e;
   for(int i=0;i<Media.VisualTreeHelper.GetChildrenCount(node);i++){
    if(Find(Media.VisualTreeHelper.GetChild(node,i),name) is {} found)return found;
   }
   return null;
  }
  try{
   var row=(FrameworkElement)Tabs.ItemContainerGenerator.ContainerFromItem(tab);
   check(Find(row,"SelectionMark")?.Visibility==Visibility.Visible&&Find(row,"UnreadDot")?.Visibility==Visibility.Visible&&
    Find(row,"RequestMark")?.Visibility==Visibility.Visible&&Find(row,"DragHandle")?.Visibility==Visibility.Visible,
    "selection, unread and request markers remain independent of the drag handle");
   SetPhoneView(true);UpdateLayout();
   check(Find(row,"SelectionMark")?.Visibility==Visibility.Collapsed&&Find(row,"RequestMark")?.Visibility==Visibility.Visible,
    "phone-link hides the selected-tab marker and preserves request status");
   SetPhoneView(false);
   check(ReferenceEquals(RequestButton.Parent,UsageButton.Parent)&&Equals(RequestButton.Content,"요청 2개"),"one request entry in the tab header shows the number of requests");
   var restoreWidth=Width;var restoreTitle=TabTitle.Text;var restoreNative=NativeButton.Content;
   try{
    Width=MinWidth;TabTitle.Text=new string('한',90);NativeButton.Content="Windows Terminal 숨기기";
    UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
    check(ConversationHeader.ActualHeight is >0 and <=49&&TabTools.ActualHeight==30,
     "Narrow Desktop uses one compact toolbar per column");
    var buttons=new[]{UsageButton,RequestButton,ConversationButton,TerminalButton,NativeButton};
    double end=TabTitle.TranslatePoint(new System.Windows.Point(TabTitle.ActualWidth,0),ConversationHeader).X;
    check(TabTitle.ActualWidth>=80&&buttons.All(b=>b.IsVisible&&b.ActualHeight>=28&&b.ActualWidth>=b.DesiredSize.Width-b.Margin.Left-b.Margin.Right-1),
     "Long tab title leaves room for every action and multiple questions");
    foreach(var button in buttons){
     double left=button.TranslatePoint(new System.Windows.Point(),ConversationHeader).X;
     check(left>=end-1&&left+button.ActualWidth<=ConversationHeader.ActualWidth,"Header actions never overlap or run off screen");
     end=left+button.ActualWidth;
    }
    var bg=ConversationButton.Template.FindName("bg",ConversationButton) as System.Windows.Controls.Border;
    check(StandardWidthButton.IsVisible&&FullWidthButton.IsVisible&&
     FullWidthButton.TranslatePoint(new System.Windows.Point(FullWidthButton.ActualWidth,0),MinimizeButton).X<0&&
     System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(FullWidthButton),
     "Both width choices fit beside the caption buttons at minimum width");
    check(bg?.CornerRadius.TopLeft==6,"Header uses a soft rectangle instead of a capsule");
   }finally{Width=restoreWidth;TabTitle.Text=restoreTitle;NativeButton.Content=restoreNative;UpdateLayout();}
   bool hidesCompleted=ActivityText.Text.Length==0;
   tab.Accept(frame with{text="Working (1s • esc to interrupt)"},original);RenderState();
   check(hidesCompleted&&ActivityText.Text=="작업 중…","pending requests suppress the completed caption and preserve active work status");
   tab.Accept(frame,original);RenderState();
   await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   var cards=RequestStack.Children.OfType<RequestCard>().ToArray();
   check(InlineRequests.IsVisible&&cards.Length==2&&OwnedWindows.Count==0&&cards[0].QuestionText.Text==one.title&&cards[1].QuestionText.Text==two.title,
    "the conversation displays independent questions without opening a separate window");
   Composer.Text="채팅 초안";tab.Attachments.Add("example.png");AttachmentLabel();
   cards[0].Draft.Text="먼저 변경 사항을 검토해 주세요.";
   cards[1].Draft.Text="PDF로 저장해 주세요.";
   cards[1].Draft.Select(0,3);
   try{
    Width=1680;
    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
    var message=Find(Messages,"MessageBody")??throw new Exception("missing visible message");
    check(StandardWidthButton.IsChecked==true&&Math.Abs(message.ActualWidth-900)<2&&
     Math.Abs(InlineRequests.ActualWidth-960)<2&&Math.Abs(EditorArea.ActualWidth-960)<2,
     $"Default view retains original line and editor limits ({message.ActualWidth}, {InlineRequests.ActualWidth}, {EditorArea.ActualWidth})");
    DialogSnapshot(this,"desktop-standard-width.png");
    FullWidthButton.IsChecked=true;
    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
    double available=ConversationPane.ActualWidth-40;
    check(StandardWidthButton.IsChecked==false&&Math.Abs(message.ActualWidth-available)<4&&
     Math.Abs(InlineRequests.ActualWidth-available)<2&&Math.Abs(EditorArea.ActualWidth-available)<2,
     $"Full width aligns messages, questions and composer ({message.ActualWidth}, {InlineRequests.ActualWidth}, {EditorArea.ActualWidth}, target {available})");
    check(Composer.Text=="채팅 초안"&&tab.Attachments.Count==1&&RequestStack.Children[1]==cards[1]&&cards[1].Draft.SelectedText=="PDF",
     "Changing width preserves the selected text, drafts, attachment and request editors");
    DialogSnapshot(this,"desktop-full-width.png");
    Tabs.SelectedItem=prior;Tabs.SelectedItem=tab;
    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
    check(FullWidthButton.IsChecked==true&&Math.Abs(EditorArea.ActualWidth-available)<2&&Find(Messages,"MessageBody")?.ActualWidth>1200,
     "Full width also applies after switching tabs");
    StandardWidthButton.IsChecked=true;
    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
    check(Math.Abs(EditorArea.ActualWidth-960)<2&&Find(Messages,"MessageBody")?.ActualWidth<=901,"Returning to default width restores the original limits");
   }finally{StandardWidthButton.IsChecked=true;Width=restoreWidth;UpdateLayout();}
   DialogSnapshot(this,"desktop-inline-requests.png");
   Tabs.SelectedItem=prior;Tabs.SelectedItem=tab;
   await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   check(RequestStack.Children[1]==cards[1]&&cards[1].Draft.SelectedText=="PDF"&&cards[0].Draft.Text=="먼저 변경 사항을 검토해 주세요.",
    "switching tabs restores each independent question editor, text and selection");
   tab.ReadFailed("Synthetic read interruption");RenderState();
   check(!cards[1].Draft.IsReadOnly&&!cards[1].SendButton.IsEnabled&&cards[1].Draft.Text=="PDF로 저장해 주세요.",
    "transient failures preserve the editable inline draft and disable submission");
   tab.Accept(frame,original with{requests=[two,one]});RenderState();
   check(RequestStack.Children[0]==cards[1]&&cards[1].SendButton.IsEnabled,"a reordered queue preserves the question identity and direct input");
   var delivery=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
   var sent=new List<(string id,int choice,string text)>();
   DemoAnswer=(q,index,text,lookup)=>{sent.Add((q.id,index,text));return q.id==two.id?delivery.Task:Task.CompletedTask;};
   cards[1].Choices[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
   await cards[1].Pick(0);
   check(sent.SequenceEqual([(two.id,0,"")])&&cards[1].Sending&&!cards[0].Draft.IsReadOnly,"one click sends only its question and ignores a repeated click while pending");
   await cards[0].Submit();
   check(sent.Count==2&&sent[1]==(one.id,-1,"먼저 변경 사항을 검토해 주세요.")&&cards[0].Complete&&cards[1].Sending,
    "direct input answers the other question independently while the first acknowledgement is outstanding");
   delivery.SetResult();await cards[1].ChoiceDispatch.WaitAsync(TimeSpan.FromSeconds(3));
   check(cards[1].Complete&&RequestStack.Children.Count==0,$"accepted answers cannot reopen from the previous snapshot, complete={cards[1].Complete}, remaining={RequestStack.Children.Count}");
   check(Composer.Text=="채팅 초안"&&tab.Attachments.SequenceEqual(["example.png"]),"accepted answers preserve the chat composer and attachments");
   tab.Accept(frame,original with{requests=[]});RenderState();
   check(!tab.HasRequest&&RequestButton.Visibility==Visibility.Collapsed,"a verified empty queue clears the request indicator");
   tab.Accept(frame,original);RenderState();
   var expired=(RequestCard)RequestStack.Children[0];expired.Draft.Text="만료된 답변 복사";
   tab.Accept(frame,original with{requests=[two]});RenderState();
   expired.Draft.SelectAll();await expired.Submit();
   check(expired.Draft.SelectedText=="만료된 답변 복사"&&expired.Draft.IsReadOnly&&!expired.SendButton.IsEnabled&&RequestStack.Children.Contains(expired)&&sent.Count==2,
    "expired drafts can be copied but never sent to the remaining question");
  }finally{DemoAnswer=null;Tabs.SelectedItem=prior;tabs.Remove(tab);}
 }
 async Task CheckCodexUi(Action<bool,string> check){
  var prior=selected!;
  var tab=new DesktopTab(prior.Target with{Pid=9916,Started=1,Name="설정 확인"});
  var frame=new ConsoleFrame(tab.Name,"",80,25,0,0,[]);
  long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  var original=new Conversation("controls",[new("user","","사용량과 추론 수준을 확인하고 싶어.",1),new("assistant","final","오른쪽 위의 주간 사용률을 누르면 초기화 시각을 볼 수 있어요. 입력창 아래에서 모델과 추론 수준을 선택할 수 있습니다.",2)],false,[],source:"remote",weeklyUsage:new(45,now+5000,now),model:"gpt-one",reasoningEffort:"medium"){
   RemoteCatalog=new("",[new("gpt-one",["low","medium"]),new("gpt-two",["medium","high"])]),PrimaryUsage=new(23,now+2700,now)
  };
  tab.Accept(frame,original);tab.Draft="요청과 독립된 채팅 초안";tab.Attachments.Add("draft.png");tab.View(true).Draft="터미널 초안";
  tabs.Add(tab);Tabs.SelectedItem=tab;
  var commands=new List<string>();
  var completion=new TaskCompletionSource<CodexSetting?>(TaskCreationOptions.RunContinuationsAsynchronously);
  DemoCommand=text=>{commands.Add(text);return completion.Task;};
  System.Windows.Controls.MenuItem[] Options(System.Windows.Controls.Button b)=>BuildCodexMenu(b,tab,codexPanel).Items.OfType<System.Windows.Controls.MenuItem>().ToArray();
  try{
   check(ModelText.Text=="gpt-one"&&EffortText.Text=="중간"&&WeeklyUsage.Text=="45%","controls display the selected conversation's observed values");
   await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
   foreach(var button in new[]{ModelButton,EffortButton,UsageButton,CommandButton})MenuSnapshot(button,BuildCodexMenu(button,tab,codexPanel));
   var usage=Options(UsageButton);var label=((System.Windows.Controls.TextBlock)usage[0].Header).Text;
   check(label.Contains("초기화")&&label.Contains("55%")&&label.Contains(DateTimeOffset.FromUnixTimeSeconds(now+5000).ToLocalTime().ToString("MM월 dd일 HH:mm"))&&
    ((System.Windows.Controls.TextBlock)usage[1].Header).Text.Contains("23%"),"weekly detail includes local reset time, remaining usage and the short window");
   var picker=codexMenu=BuildCodexMenu(ModelButton,tab,codexPanel);
   tab.Accept(frame,original with{weeklyUsage=new(48,now+5000,now),RemoteCatalog=new("",[new("gpt-one",["low","medium"]),new("gpt-two",["medium","high"])])});RenderState();
   check(WeeklyUsage.Text=="48%"&&codexMenu==picker,"quota updates and equivalent catalog snapshots preserve the open model picker");
   var details=codexMenu=BuildCodexMenu(UsageButton,tab,codexPanel);
   tab.Accept(frame,original);RenderState();
   check(codexMenu==details&&((System.Windows.Controls.TextBlock)((System.Windows.Controls.MenuItem)details.Items[0]).Header).Text.Contains("45%"),
    "an open usage menu displays new measurements without dismissing");
   var stale=codexMenu=BuildCodexMenu(CommandButton,tab,codexPanel);
   tab.Accept(frame,original with{id="changed-controls"});RenderState();
   stale.Items.OfType<System.Windows.Controls.MenuItem>().Single(item=>Equals(item.Tag,"/resume")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
   check(codexMenu==null&&commands.Count==0&&!terminalView,"a changed conversation closes the old menu and rejects a delayed click");
   tab.Accept(frame,original);RenderState();
   var staleTab=BuildCodexMenu(CommandButton,tab,codexPanel);
   Tabs.SelectedItem=prior;Tabs.SelectedItem=tab;
   staleTab.Items.OfType<System.Windows.Controls.MenuItem>().Single(item=>Equals(item.Tag,"/resume")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
   check(commands.Count==0&&!terminalView,"switching away and back cannot reuse an old tab command");
   var pick=(string)Options(ModelButton).Single(item=>Equals(item.Tag,"/model gpt-two --reasoning=medium")).Tag;
   var clock=System.Diagnostics.Stopwatch.StartNew();
   var change=RunCommand(tab,original.id,pick);
   check(!change.IsCompleted&&commands.Count==1&&ModelText.Text=="gpt-two"&&ActivityText.Text.Contains("적용 중")&&
    codexPanel.model=="gpt-one"&&!ModelButton.IsEnabled&&tab.Messages.Count==2&&Composer.Text==tab.Draft&&tab.HasAttachments,
    $"model shows pending in the click handler without changing the original ({clock.Elapsed.TotalMilliseconds:F2} ms)");
   RenderState();
   await RunCommand(tab,original.id,"/model --reasoning=low");
   check(commands.Count==1&&ModelText.Text=="gpt-two","a redraw cannot revert the pending selection and a second tap sends nothing");
   clock.Restart();completion.SetResult(new("gpt-two","medium",100));await change;
   check(ModelText.Text=="gpt-two"&&codexPanel.model=="gpt-two"&&ActivityText.Text.Contains("적용했습니다")&&
    Options(EffortButton).Any(item=>Equals(item.Tag,"/model --reasoning=high")),
    $"a verified receipt updates the model and the next effort menu without a poll ({clock.Elapsed.TotalMilliseconds:F2} ms)");
   tab.Accept(frame with{SampledAt=99},original);RenderState();
   check(ModelText.Text=="gpt-two"&&tab.Original?.model=="gpt-one","late pre-command snapshots keep the verified model visible without mutating history");
   completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
   var level=RunCommand(tab,original.id,"/model --reasoning=high");
   check(commands.Count==2&&EffortText.Text=="높음"&&codexPanel.effort=="medium","reasoning shows pending while retaining the last confirmed value");
   completion.SetResult(new("gpt-two","high",102));await level;
   check(EffortText.Text=="높음"&&codexPanel.effort=="high","the verified effort appears immediately on completion");
   DemoCommand=_=>Task.FromException<CodexSetting?>(new IOException("설정 실패"));
   await RunCommand(tab,original.id,"/model --reasoning=medium");
   check(EffortText.Text=="높음"&&ModelButton.IsEnabled&&actionError.Contains("설정 실패")&&!ActivityText.Text.Contains("적용 중"),"failure restores the last confirmed value and reports the reason");
   completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
   var delayed=RunCommand(tab,original.id,"/model --reasoning=medium");
   Tabs.SelectedItem=prior;Tabs.SelectedItem=tab;completion.SetResult(new("gpt-two","medium",103));await delayed;
   check(codexPanel.effort=="high"&&EffortText.Text=="높음"&&!ActivityText.Text.Contains("적용했습니다"),"returning to a tab ignores a stale command completion");
   DemoCommand=text=>{commands.Add(text);return Task.FromResult<CodexSetting?>(null);};
   DemoConfirmCompact=()=>false;await RunCommand(tab,original.id,"/compact");
   check(commands.Count==2&&!terminalView,"cancelled compression never writes input");
   await RunCommand(tab,"stale-thread","/resume");await RunCommand(tab,original.id,"/status");
   check(commands.SequenceEqual(["/model gpt-two --reasoning=medium","/model --reasoning=high","/status"])&&terminalView&&Composer.Text=="터미널 초안",
    "only current-thread commands open the existing terminal view and preserve its draft");
   SetView(false);tab.Accept(frame,original with{RemoteCatalog=new("",[])});RenderState();
   check(Options(ModelButton).Single(i=>i.IsEnabled).Tag as string=="/model"&&tab.Draft=="요청과 독립된 채팅 초안"&&tab.Attachments.Count==1,
    "missing catalogs offer the native picker without disturbing the original composer");
   await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  }finally{DemoCommand=null;DemoConfirmCompact=null;SetView(false);Tabs.SelectedItem=prior;tabs.Remove(tab);}
 }
 void MenuSnapshot(System.Windows.Controls.Button button,System.Windows.Controls.ContextMenu menu){
  // A WPF ContextMenu normally has a separate native window. Lay out the same
  // template offscreen and capture both visuals without showing a menu over the user's work.
  UpdateLayout();var root=(FrameworkElement)Content;
  menu.ApplyTemplate();menu.Measure(new System.Windows.Size(menu.MaxWidth,menu.MaxHeight));
  menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
  if(menu.ActualHeight<=20||menu.ActualWidth<=20)throw new InvalidOperationException("Empty menu layout for "+button.Name);
  var point=button.TranslatePoint(new System.Windows.Point(),root);
  double x=Math.Clamp(point.X,0,Math.Max(0,root.ActualWidth-menu.ActualWidth-10));
  double y=point.Y+menu.VerticalOffset+(button==UsageButton?button.ActualHeight:-menu.ActualHeight);
  var overlay=new Media.DrawingVisual();
  using(var drawing=overlay.RenderOpen())drawing.DrawRectangle(new Media.VisualBrush(menu),null,new Rect(x,y,menu.ActualWidth,menu.ActualHeight));
  var bitmap=new Media.Imaging.RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,Media.PixelFormats.Pbgra32);
  bitmap.Render(root);bitmap.Render(overlay);
  var encoder=new Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(Media.Imaging.BitmapFrame.Create(bitmap));
  using var output=File.Create(Path.Combine(AppContext.BaseDirectory,"desktop-menu-"+button.Name+".png"));encoder.Save(output);
 }
 void CheckCatalogMiss(Action<bool,string> check){
  var existing=tabs.Select(t=>t.Target).ToArray();
  var target=new ConsoleTarget(new(0,0,"catalog-fixture","WindowsTerminal"),9901,1,"Temporarily missing tab");
  var tab=new DesktopTab(target);
  var question=new QueuedQuestion("catalog-request","Question",["Continue"]);
  var thread=new Conversation("catalog-thread",[new("user","","Already saved",1)],false,[question]);
  tab.Accept(new("catalog-fixture","",80,25,0,0,[]),thread);
  tab.Draft="Retained draft";tab.Attachments.Add("sample.png");
  tab.RequestSubmissions[(thread.id,question.id)]=new(thread.id,question,"pending-delivery");tabs.Add(tab);
  ApplyTabCatalog(existing,_=>true);
  check(tabs.Contains(tab)&&tab.Draft=="Retained draft"&&tab.Attachments.SequenceEqual(["sample.png"])&&
   tab.RequestSubmissions.ContainsKey((thread.id,question.id)),"incomplete tab discovery cannot discard drafts, attachments or pending requests from a living console");
  ApplyTabCatalog([..existing,target with{Name="Rediscovered tab"}],_=>false);
  check(tabs.Single(t=>t.Id==target.Id)==tab&&tab.Name=="Rediscovered tab","rediscovery reuses the same tab state");
  var ordered=tabs.ToArray();var selection=selected;
  ApplyTabCatalog([..existing,target with{Name="Stale native discovery title"}],_=>false,new HashSet<string>{target.Id});
  check(tabs.SequenceEqual(ordered)&&selected==selection&&tab.Name=="Rediscovered tab",
   "an unchanged periodic catalog retains tab order, selection and its more recent observed title");
  var replacement=target with{Started=2};
  ApplyTabCatalog([..existing,replacement],_=>false);
  check(!tabs.Contains(tab)&&tabs.Single(t=>t.Id==replacement.Id) is {HasDraft:false} newTab&&newTab.Attachments.Count==0,
   "a reused process ID with a new start time never inherits the closed tab's state");
  ApplyTabCatalog(existing,_=>false);
 }
 void CheckRecordReadiness(Action<bool,string> check){
  var previous=selected!;
  var tab=new DesktopTab(previous.Target with{Pid=3,Started=3,Name="Record readiness fixture"});
  var frame=new ConsoleFrame("record fixture","fixture",80,25,0,0,[]);
  tab.Accept(frame,DesktopRecordLookup.Waiting(frame));tabs.Add(tab);Tabs.SelectedItem=tab;
  check(tab.ReadingRecord&&EmptyText.Text=="대화 원본을 읽고 있어요."&&NoticeBar.Visibility==Visibility.Collapsed,
   "initial original record verification displays loading without a failure banner");
  tab.Accept(frame,new Conversation("missing",[],false,source:"unavailable",readOnly:true,readState:"failed",readError:"이 탭의 대화 원본을 확인하지 못했습니다."));RenderState();
  check(!tab.ReadingRecord&&EmptyText.Text.StartsWith("대화 기록을 확인하지 못했습니다.")&&NoticeBar.Visibility==Visibility.Visible,
   "a completed original lookup failure displays its retry message");
  tab.Accept(frame,new Conversation("ready",[new("user","","A verified question",1)],false));RenderState();
  tab.Accept(frame,DesktopRecordLookup.Waiting(frame));RenderState();
  check(tab.Messages.Count==1&&tab.Messages[0].Text=="A verified question"&&Notice.Text=="대화 원본을 다시 확인하고 있어요.",
   "checking the original again keeps already confirmed chat visible");
  Tabs.SelectedItem=previous;tabs.Remove(tab);
 }
 async Task CheckTerminalFonts(Action<bool,string> check){
  string sample=string.Join('\n',Enumerable.Range(1,3200).Select(i=>$"{i} │ 가나다라마바사 · 터미널 ╭─╯ › 입력 ⠿"));
  var previous=selected!;
  var blank=new DesktopTab(new(new(0,0,"blank-original","WindowsTerminal"),3,3,"Blank conversation fixture"));
  blank.Accept(new("blank-original",sample,188,3200,0,3199,Array.Empty<int>()),null);
  tabs.Add(blank);Tabs.SelectedItem=blank;
  check(blank.Messages.Count==0&&EmptyText.IsVisible,"the test tab has a terminal frame but no verified conversation");
  TerminalButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  check(TerminalText.Text==sample&&TerminalText.ExtentHeight>TerminalText.ViewportHeight&&TerminalText.IsVisible,"the terminal button opens long Unicode output on a tab with no conversation");
  check(TerminalText.RecoverFont(),"terminal font access failure schedules a retry");
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  check(TerminalText.Text==sample&&TerminalText.FontFamily.Source=="Malgun Gothic, Segoe UI"&&TerminalText.IsVisible,"alternate system font retains all terminal text");
  check(TerminalText.RecoverFont(),"a second font access failure schedules safe degradation");
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  check(!TerminalText.IsVisible&&TerminalDisplayError.IsVisible&&IsVisible,"persistent font failure shows an explanation and keeps Desktop open");
  SetView(false);
  check(!TerminalDisplayError.IsVisible&&Messages.IsVisible,"the conversation view still works after a terminal rendering failure");
  Tabs.SelectedItem=previous;tabs.Remove(blank);
 }
 async Task CheckTerminalScrolling(Action<bool,string> check){
  string lines=string.Join("\n",Enumerable.Range(1,200).Select(i=>"Terminal fixture line "+i));
  SetView(true);SetTerminalText(lines,true);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
  check(TerminalText.ExtentHeight>TerminalText.ViewportHeight&&TerminalText.ExtentHeight-TerminalText.ViewportHeight-TerminalText.VerticalOffset<1,"terminal opens at the latest line");
  SetTerminalText(lines+"\nnew output");SetTerminalText(lines+"\nnew output\nmore output");
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
  check(TerminalText.ExtentHeight-TerminalText.ViewportHeight-TerminalText.VerticalOffset<1,"consecutive terminal refreshes retain the bottom after layout");
  TerminalText.ScrollToVerticalOffset(150);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);double offset=TerminalText.VerticalOffset;
  check(offset>1&&TerminalText.ExtentHeight-TerminalText.ViewportHeight-offset>40,"terminal history can be scrolled manually");
  SetTerminalText(lines+"\nnext update");SetTerminalText(lines+"\nnext update\nlatest update");
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
  check(Math.Abs(TerminalText.VerticalOffset-offset)<1,"refreshes preserve an explicitly selected history position");
  var current=selected!;
  current.Frame=current.Frame! with{text=lines};
  Composer.Text="separate terminal draft";
  SetView(false);Composer.Text="separate conversation draft";SetView(true);
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  check(Composer.Text=="separate terminal draft"&&Math.Abs(TerminalText.VerticalOffset-offset)<1,"switching views restores the terminal draft and reading position");
  SetView(false);check(Composer.Text=="separate conversation draft","conversation and terminal drafts remain separate");
  Composer.Text="Next draft while sending";
  SetView(true);Composer.Clear();
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  TerminalText.ScrollToEnd();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
  SetTerminalText(lines+"\nlast");await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);UpdateLayout();
  check(TerminalText.ExtentHeight-TerminalText.ViewportHeight-TerminalText.VerticalOffset<1,"returning to the bottom follows later terminal updates");
  SetView(false);
 }
 async Task CheckTabClosing(DesktopTab first,DesktopTab second,Action<bool,string> check){
  UpdateLayout();
  System.Windows.Controls.Button? CloseButtonIn(DependencyObject node){
   if(node is System.Windows.Controls.Button b&&b.Name=="TabCloseButton")return b;
   for(int i=0;i<Media.VisualTreeHelper.GetChildrenCount(node);i++){var result=CloseButtonIn(Media.VisualTreeHelper.GetChild(node,i));if(result!=null)return result;}return null;
  }
  var row=(System.Windows.Controls.ListBoxItem)Tabs.ItemContainerGenerator.ContainerFromItem(second);
  var button=CloseButtonIn(row)??throw new Exception("Tab close button was not rendered");
  int confirmations=0,closes=0;ConsoleTarget? target=null;
  DemoConfirmClose=t=>{target=t;confirmations++;return false;};DemoCloseTab=_=>{closes++;return Task.CompletedTask;};
  button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
  check(confirmations==1&&target==second.Target&&closes==0&&tabs.Contains(second)&&second.CanClose&&selected==first&&Composer.Text=="Next draft while sending","row close button confirms its own tab; cancel preserves selection and draft");
  check(IsTabButton(button.Content as DependencyObject)&&!IsTabButton(row),"close icon hit testing is excluded from tab drag and selection");
  DemoConfirmClose=_=>true;DemoCloseTab=_=>throw new IOException("Synthetic close failure");
  bool failed=false;try{await CloseTab(second);}catch(IOException){failed=true;}
  check(failed&&tabs.Contains(second)&&second.CanClose&&selected==first,"failed close keeps the tab and enables retry");
  var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  DemoCloseTab=t=>{target=t;closes++;return closed.Task;};var pending=CloseTab(second);await CloseTab(second);
  check(closes==1&&target==second.Target&&!second.CanClose&&selected==first,"pending close fixes its target and ignores duplicate clicks");
  MoveTab(second,0);closed.SetResult();await pending;
  check(!tabs.Contains(second)&&tabs.Contains(first)&&selected==first&&Composer.Text=="Next draft while sending","closing an unselected reordered tab preserves the active conversation");
  DemoCloseTab=_=>Task.CompletedTask;await CloseTab(first);
  check(tabs.Count==1&&selected==tabs[0]&&Messages.ItemsSource==selected.Messages,"closing the active tab selects a surviving tab");
  await CloseTab(tabs[0]);
  check(tabs.Count==0&&selected==null&&Messages.ItemsSource==null&&Composer.Text==""&&!Composer.IsEnabled&&!SendButton.IsEnabled&&RequestButton.Visibility==Visibility.Collapsed,"closing the last tab clears the conversation and disables stale input");
  int launches=0;
  var opening=new TaskCompletionSource<ConsoleTarget>(TaskCreationOptions.RunContinuationsAsynchronously);
  DemoConfirmAdd=_=>false;DemoOpenTab=t=>{check(t==null,"first window request has no stale source");launches++;return opening.Task;};
  await AddTab();
  check(AddTabButton.IsEnabled&&launches==0&&tabs.Count==0,"empty catalog offers first window and allows cancelling");
  DemoConfirmAdd=_=>true;
  var firstOpen=AddTab();await AddTab();
  check(!AddTabButton.IsEnabled&&launches==1&&!Composer.IsEnabled,"double click while launching the first window opens it once");
  var initial=new ConsoleTarget(first.Target.OriginalWindow,21,21,"First shell");
  opening.SetResult(initial);await firstOpen;
  check(tabs.Count==1&&selected?.Target==initial&&terminalView&&Composer.IsEnabled&&NativeButton.IsEnabled&&AddTabButton.IsEnabled,"first shell selected with usable terminal controls");
  var another=initial with{Pid=22,Started=22};
  DemoOpenTab=t=>{check(t==initial,"subsequent creation uses the first shell window");return Task.FromResult(another);};
  Composer.Text="보존할 초안";await AddTab();
  check(tabs.Count==2&&selected?.Target==another&&tabs[0].View(true).Draft=="보존할 초안"&&Composer.Text=="","a second tab is selected without taking the original draft");
  var again=new TaskCompletionSource<ConsoleTarget>(TaskCreationOptions.RunContinuationsAsynchronously);
  DemoOpenTab=_=>again.Task;var inFlight=AddTab();
  Tabs.SelectedItem=tabs[0];Tabs.SelectedItem=tabs[1];
  again.SetResult(initial with{Pid=23,Started=23});await inFlight;
  check(tabs.Count==3&&selected?.Target==another,"switching away and back while adding keeps the explicit selection");
  tabs.Clear();EnsureTabSelection();SetView(false);
  tabs.Add(first);EnsureTabSelection();
  check(selected==first&&Composer.IsEnabled&&SendButton.IsEnabled,"newly discovered tabs are usable after the list was empty");
 }
}
