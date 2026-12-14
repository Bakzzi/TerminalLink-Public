using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using Wpf=System.Windows.Controls;
using Media=System.Windows.Media;
namespace TerminalLink;

// The editor stays attached to its original question, independent of the chat composer.
internal sealed class RequestCard : Wpf.Border {
 static Media.Brush Brush(string value)=>ThemedWindow.Brush(value);
 readonly DesktopTab tab;
 internal readonly QueuedQuestion Question;
 internal readonly string Thread;
 internal readonly bool AllowFree;
 readonly string draftKey;
 readonly Func<int,string,bool,Task> answer;
 readonly Action changed;
 readonly Wpf.TextBlock heading=new(){FontSize=12,FontWeight=FontWeights.SemiBold,Foreground=Brush("#89D9CD"),Margin=new(0,1,12,0)};
 internal readonly Wpf.TextBlock Status=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brush("#D9C7A3"),FontSize=13,Margin=new(1,6,0,0)};
 internal readonly Wpf.TextBox Draft=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Background=Media.Brushes.Transparent,Padding=new(10,7,10,7),MaxHeight=98,VerticalScrollBarVisibility=Wpf.ScrollBarVisibility.Auto};
 internal readonly Wpf.TextBox QuestionText;
 internal readonly Wpf.Button SendButton=DesktopWindow.Button("답변 ↑");
 internal readonly List<Wpf.Button> Choices=new();
 readonly Wpf.Button copy=DesktopWindow.Button("초안 복사"),dismiss=DesktopWindow.Button("닫기");
 readonly Wpf.Border editor=new(){CornerRadius=new(15),BorderThickness=new(1),BorderBrush=Brush("#405250"),Background=Brush("#171D1F"),Margin=new(0,0,6,0)};
 readonly Wpf.TextBlock hint=new(){Text="직접 입력",Foreground=Brush("#AABAB9"),Margin=new(11,0,0,0),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
 internal bool Sending,Complete,Pending;
 internal Task ChoiceDispatch{get;private set;}=Task.CompletedTask;
 bool composing,expired;
 internal int Selected=-1;
 string error="";
 DesktopRequestReceipt? receipt;
 Conversation? inspected;
 internal bool HasDraft=>tab.RequestDrafts.ContainsKey(draftKey);
 readonly CancellationToken life;
 bool checking;
 long checkUntil;
 internal RequestCard(DesktopTab tab,QueuedQuestion question,Func<int,string,bool,Task> answer,bool allowFree=true,string? originalThread=null,Action? changed=null,CancellationToken life=default){
  this.life=life;
  this.tab=tab;Question=question;this.answer=answer;AllowFree=allowFree;Thread=originalThread??tab.Original?.id??"";this.changed=changed??(()=>{});
  draftKey=System.Text.Json.JsonSerializer.Serialize(new{Thread,question,allowFree});
  CornerRadius=new(17);Margin=new(0,4,4,3);Padding=new(15,11,15,11);
  BorderBrush=Brush(allowFree?"#34504C":"#6C593A");BorderThickness=new(1);Background=Brush(allowFree?"#1C2627":"#292720");
  var panel=new Wpf.StackPanel();Child=panel;
  var title=new Wpf.DockPanel();
  heading.Text=allowFree?"질문":"권한 확인";if(!allowFree)heading.Foreground=Brush("#F0C582");
  title.Children.Add(heading);
  QuestionText=Selectable(question.title);QuestionText.FontWeight=FontWeights.SemiBold;QuestionText.FontSize=15;
  title.Children.Add(QuestionText);panel.Children.Add(title);
  var options=new Wpf.WrapPanel{Margin=new(-2,4,0,0)};panel.Children.Add(options);
  int count=question.options.Length;
  if(allowFree&&question.id.Length==0&&question.options.LastOrDefault()=="직접 입력")count--;
  for(int i=0;i<count;i++){
   int index=i;var label=Selectable(question.options[i]);label.Cursor=System.Windows.Input.Cursors.Hand;
   var button=new Wpf.Button{Content=label,Padding=new(13,6,13,6),Margin=new(2,3,4,1),ToolTip=allowFree?"선택하면 바로 답변합니다.":"범위를 선택하고 ‘선택 확인’을 눌러 주세요."};
   AutomationProperties.SetName(button,question.options[i]);
   button.Click+=async(_,_)=>await (ChoiceDispatch=Pick(index));
   // A normal click chooses the answer. Dragging across the text only selects it for copying.
   System.Windows.Point? start=null;
   label.PreviewMouseLeftButtonDown+=(_,e)=>start=e.ClickCount==1?e.GetPosition(label):null;
   label.PreviewMouseLeftButtonUp+=async(_,e)=>{
    var down=start;start=null;
    if(down!=null&&button.IsEnabled&&label.SelectionLength==0&&(e.GetPosition(label)-down.Value).Length<SystemParameters.MinimumHorizontalDragDistance){
     e.Handled=true;label.ReleaseMouseCapture();await (ChoiceDispatch=Pick(index));
    }
   };
   Choices.Add(button);options.Children.Add(button);
  }
  options.SizeChanged+=(_,_)=>{foreach(var choice in Choices)choice.MaxWidth=Math.Max(1,options.ActualWidth-8);};
  var actions=new Wpf.DockPanel{Margin=new(0,8,0,0)};
  foreach(var b in new[]{SendButton,dismiss,copy}){
   b.Padding=new(12,6,12,6);b.Margin=new(4,0,0,0);b.VerticalAlignment=VerticalAlignment.Center;Wpf.DockPanel.SetDock(b,Wpf.Dock.Right);actions.Children.Add(b);
  }
  SendButton.SetResourceReference(StyleProperty,"PrimaryAction");
  SendButton.Click+=async(_,_)=>await Submit();
  copy.Click+=(_,_)=>{
   try{System.Windows.Clipboard.SetText(Draft.Text);Status.Text="초안을 복사했습니다.";}
   catch(System.Runtime.InteropServices.ExternalException){Status.Text="클립보드를 사용할 수 없습니다. 초안을 선택해 직접 복사하세요.";}
  };
  dismiss.Click+=(_,_)=>{if(expired&&!Pending&&!Sending){tab.RequestDrafts.Remove(draftKey);Complete=true;this.changed();}};
  var field=new Wpf.Grid();field.Children.Add(Draft);field.Children.Add(hint);editor.Child=field;
  actions.Children.Add(editor);panel.Children.Add(actions);panel.Children.Add(Status);
  editor.Visibility=Draft.Visibility=allowFree?Visibility.Visible:Visibility.Collapsed;
  AutomationProperties.SetName(Draft,"직접 입력 답변");
  if(tab.RequestDrafts.TryGetValue(draftKey,out var saved)){
   Draft.Text=saved.Text;receipt=saved.Receipt;Pending=receipt!=null;Selected=saved.Choice;
  }
  hint.Visibility=Draft.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
  Draft.TextChanged+=(_,_)=>{hint.Visibility=Draft.Text.Length==0?Visibility.Visible:Visibility.Collapsed;if(!Draft.IsReadOnly){Selected=-1;Save();Refresh();}};
  Draft.GotKeyboardFocus+=(_,_)=>{editor.BorderBrush=Brush("#73D8CE");if(!Draft.IsReadOnly&&Selected!=-1){Selected=-1;Save();Refresh();}};
  Draft.LostKeyboardFocus+=(_,_)=>{editor.BorderBrush=Brush("#405250");composing=false;};
  TextCompositionManager.AddPreviewTextInputStartHandler(Draft,(_,_)=>composing=true);
  TextCompositionManager.AddPreviewTextInputHandler(Draft,(_,_)=>composing=false);
  Draft.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&!composing&&!Draft.IsReadOnly){e.Handled=true;await Submit();}};
  Refresh();
 }
 static Wpf.TextBox Selectable(string text)=>new(){Text=text,IsReadOnly=true,IsReadOnlyCaretVisible=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new(0),Padding=new(0),Background=Media.Brushes.Transparent,Foreground=Brush("#E6EFED"),VerticalContentAlignment=VerticalAlignment.Center};
 void Save(){
  if(Complete||Sending||Pending||expired)return;
  if(Draft.Text.Length>0||Selected>=0)tab.RequestDrafts[draftKey]=new(Thread,Question,Selected,Draft.Text);
  else tab.RequestDrafts.Remove(draftKey);
 }
 internal async Task Pick(int index){
  if(Complete||Sending||Pending||expired||index<0||index>=Choices.Count||!Choices[index].IsEnabled)return;
  Selected=index;error="";Save();Refresh();
  if(AllowFree)await Submit(index);
 }
 internal async Task Submit(int directChoice=-1,bool statusOnly=false){
  if(Sending||Complete)return;
  Refresh();
  if(statusOnly&&!Pending)return;
  if(Complete||!Pending&&(!tab.Ready||!tab.CanClose||!Matches()))return;
  int choice=-1;string text="";
  if(!Pending){
   choice=AllowFree?directChoice:Selected;
   if(choice>=Choices.Count||choice<0&&!AllowFree){error="확인할 항목을 선택하세요.";Refresh();return;}
   if(choice<0){
    if(string.IsNullOrWhiteSpace(Draft.Text)){error="답변을 입력하세요.";Refresh();return;}
    text=Draft.Text;
   }
   receipt=new(tab.Original!.messages.LastOrDefault()?.sequence??0,choice<0?text:Question.options[choice]);
   inspected=null;
   tab.RequestDrafts[draftKey]=new(Thread,Question,choice,Draft.Text,Receipt:receipt);
  }
  Sending=true;error="";Refresh();
  try{await answer(choice,text,Pending);Finish();}
  catch(Exception e){
   if(Complete)return;
   Pending=e is RequestPendingException;
   if(!Pending){
    receipt=null;
    if(tab.RequestDrafts.TryGetValue(draftKey,out var draft))tab.RequestDrafts[draftKey]=draft with{Receipt=null};
   }
   error=DesktopErrorText.Display(e.Message);
  }finally{Sending=false;Refresh();changed();}
 }
 // Follow the durable submission, even while a different tab is selected.
 // Status checks must never turn into another answer if the receipt goes away.
 async Task FollowReceipt(){
  checking=true;
  if(checkUntil==0)checkUntil=Environment.TickCount64+300000;
  try{
   for(int pass=0;Environment.TickCount64<checkUntil;pass++){
    await Task.Delay(pass==0?1500:5000,life);
    if(life.IsCancellationRequested||Complete||!Pending||!tab.RequestSubmissions.TryGetValue((Thread,Question.id),out var pending)||
       !DesktopTab.SameRequest(Question,pending.Question))return;
    await Submit(statusOnly:true);
   }
  }catch(OperationCanceledException)when(life.IsCancellationRequested){}
  finally{checking=false;}
 }
 internal bool Matches()=>tab.MatchesRequest(Thread,Question)&&(Question.id.Length>0||AllowFree==tab.NativeFree);
 void Finish(){
  if(Complete)return;
  Complete=true;Pending=false;tab.RequestDrafts.Remove(draftKey);
  if(Question.id.Length>0)tab.RequestSubmissions.TryRemove((Thread,Question.id),out _);
 }
 internal void ObserveReceipt(Conversation? original){
  if(Complete||receipt==null||ReferenceEquals(inspected,original)||original?.id!=Thread)return;
  inspected=original;
  if(receipt.Matches(original,Thread,Question))Finish();
 }
 internal void Refresh(){
  if(tab.Ready)ObserveReceipt(tab.Original);
  if(Complete)return;
  if(!Sending&&tab.RequestSubmissions.TryGetValue((Thread,Question.id),out var pending)&&DesktopTab.SameRequest(pending.Question,Question))Pending=true;
  bool ended=tab.Ended(Thread,Question);
  if(ended&&!Sending){
   Pending=false;
   if(Draft.Text.Length==0)tab.RequestDrafts.Remove(draftKey);
   else if(tab.RequestDrafts.TryGetValue(draftKey,out var saved))tab.RequestDrafts[draftKey]=saved with{Resolved=true,Receipt=null};
  }
  if(!checking&&!Sending&&Pending&&!life.IsCancellationRequested&&(checkUntil==0||Environment.TickCount64<checkUntil)&&Question.id.Length>0&&
     tab.RequestSubmissions.ContainsKey((Thread,Question.id)))_=FollowReceipt();
  bool same=Matches(),ready=tab.Ready&&same&&tab.CanClose;
  expired=!Pending&&!Sending&&(ended||tab.Ready&&tab.Original?.id==Thread&&!same&&(Question.id.Length==0||tab.Original.requests!=null));
  Draft.IsReadOnly=Sending||Pending||expired;
  bool previous=tab.Original?.id!=Thread;
  editor.Visibility=AllowFree&&!previous?Visibility.Visible:Visibility.Collapsed;
  QuestionText.Visibility=previous?Visibility.Collapsed:Visibility.Visible;
  heading.Text=previous?"이전 대화의 전송 결과":AllowFree?"질문":"권한 확인";
  for(int i=0;i<Choices.Count;i++){
   var button=Choices[i];
   button.Visibility=previous?Visibility.Collapsed:Visibility.Visible;
   button.IsEnabled=!Sending&&!Pending&&ready;
   button.Background=Brush(i==Selected?"#305852":"#293538");button.BorderBrush=Brush(i==Selected?"#73D8CE":"#3D5052");
  }
  copy.Visibility=expired&&Draft.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
  dismiss.Visibility=expired?Visibility.Visible:Visibility.Collapsed;
  SendButton.Visibility=expired||Pending&&Question.id.Length==0?Visibility.Collapsed:Visibility.Visible;
  SendButton.Content=Sending?Pending?"확인 중…":"전송 중…":Pending?"전송 결과 확인":AllowFree?"답변 ↑":"선택 확인";
  SendButton.IsEnabled=!Sending&&(Pending||ready&&(AllowFree?!string.IsNullOrWhiteSpace(Draft.Text):Selected>=0));
  Status.Text=Sending?Pending?"전송 결과를 확인하고 있습니다.":"답변을 보내고 있습니다.":
   Pending?checking||Question.id.Length==0?"답변 도착 여부를 확인하고 있습니다.":error.Length>0?error:"전송 결과를 확인하세요.":
   expired?"종료되거나 변경된 요청입니다. 남은 초안은 복사할 수 있습니다.":
   !ready?"원본 확인 중입니다. 작성한 답변은 유지됩니다.":error;
  Status.Visibility=Status.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
 }
}
