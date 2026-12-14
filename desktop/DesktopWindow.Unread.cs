using System.Windows;
using System.Windows.Threading;

namespace TerminalLink;
public partial class DesktopWindow {
 readonly ReadReceipts receipts;
 bool backgroundTicking;
 readonly DispatcherTimer unreadTimer=new(){Interval=TimeSpan.FromSeconds(1)};
 Task backgroundWork=Task.CompletedTask;
 internal Func<DesktopTab[],Action<BackgroundObservation>,CancellationToken,Task>? DemoBackgroundRead;
 void UpdateUnreadTimer(){
  if(demo||closing)return;
  if(tabs.Count<2){unreadTimer.Stop();return;}
  if(!unreadTimer.IsEnabled){unreadTimer.Interval=DesktopPollCadence.Background(unreadTimer.Interval,true);unreadTimer.Start();}
 }
 void InitializeUnread(){
  Activated+=(_,_)=>Dispatcher.BeginInvoke(AcknowledgeVisibleReply,DispatcherPriority.ContextIdle);
  unreadTimer.Tick+=(_,_)=>{if(!backgroundTicking&&!closing)backgroundWork=CheckBackground();};
 }
 void PublishBackground(BackgroundObservation result){
  void Apply(){
   if(closing||result.Tab==selected||!tabs.Contains(result.Tab))return;
   if(result.Frame is {} frame){
    if(frame.title.Length>0&&result.Tab.Target.Name!=frame.title)result.Tab.Rename(result.Tab.Target with{Name=frame.title});
    result.Tab.ObserveTerminalState(frame);
   }
   CodexControls.Observe(result.Conversation);
   result.Tab.ObserveReplies(result.Conversation);
   if(requestCards.TryGetValue(result.Tab,out var cards)){
    foreach(var card in cards)card.ObserveReceipt(result.Conversation);
   }
   result.Tab.ObserveRequests(result.Conversation,result.Frame);
  }
  if(Dispatcher.CheckAccess())Apply();else Dispatcher.BeginInvoke(Apply,DispatcherPriority.Normal);
 }
 async Task CheckBackground(){
  if(backgroundTicking||closing)return;backgroundTicking=true;bool hot=false;
  try{
   var other=tabs.Where(t=>t!=selected&&t.CanClose).ToArray();if(other.Length==0)return;
   if(demo){if(DemoBackgroundRead!=null)await DemoBackgroundRead(other,PublishBackground,life.Token);}
   else await session.ReadBackground(other,result=>{
    if(!hot&&result.Frame is {} frame)hot=DesktopActivity.Working(frame);
    PublishBackground(result);
   },life.Token);
  }catch(OperationCanceledException){}catch(Exception){/* A transient miss must not clear an unread answer. */}
  finally{
   backgroundTicking=false;
   if(!demo&&!closing&&unreadTimer.IsEnabled){
    var interval=DesktopPollCadence.Background(unreadTimer.Interval,hot);
    if(unreadTimer.Interval!=interval)unreadTimer.Interval=interval;
   }
  }
 }
 void AcknowledgeVisibleReply(){
  var tab=selected;if(tab==null||closing||phoneView||changingScroll||!tab.View(false).FollowLatest)return;scroll??=FindScroll(Messages);
  bool bottom=scroll!=null&&scroll.ScrollableHeight-scroll.VerticalOffset<4;
  if(!UnreadReplies.Visible(IsActive,WindowState==WindowState.Minimized,terminalView,OwnedWindows.Count>0,tab.Ready,bottom&&Messages.ActualHeight>0))return;
  try{tab.MarkReplyRead();foreach(var other in tabs)other.RefreshUnread();}catch(Exception e)when(e is IOException or UnauthorizedAccessException){Error("읽음 상태를 저장하지 못했습니다. 앱을 다시 열면 파란 점이 다시 표시될 수 있어요.");}
 }
}
