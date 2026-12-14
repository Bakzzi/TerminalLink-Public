using System.Runtime.CompilerServices;
using System.Windows;
namespace TerminalLink;

public partial class DesktopWindow {
 // Retain the actual editors while switching tabs, including selection and in-flight receipts.
 readonly ConditionalWeakTable<DesktopTab,List<RequestCard>> requestCards=new();
 internal Func<QueuedQuestion,int,string,bool,Task>? DemoAnswer;
 void InitializeRequests(){
  ChatViewport.SizeChanged+=(_,e)=>{
   double available=e.NewSize.Height;
   InlineRequests.MaxHeight=Math.Max(44,Math.Min(available*.60,available-90));
  };
  RequestButton.Click+=(_,_)=>{
   if(terminalView)SetView(false);
   InlineRequests.ScrollToTop();
   if(RequestStack.Children.Count>0&&RequestStack.Children[0] is RequestCard card)card.QuestionText.Focus();
  };
 }
 RequestCard CreateRequest(DesktopTab tab,string thread,QueuedQuestion question,bool free){
  return new(tab,question,async(choice,text,statusOnly)=>{
   if(closing)throw new RequestPendingException("앱 종료 중입니다.");
   if(!statusOnly&&(selected!=tab||phoneView||terminalView))throw new IOException("답변할 대화 탭을 다시 확인해 주세요.");
   if(demo){if(DemoAnswer!=null)await DemoAnswer(question,choice,text,statusOnly);return;}
   WakeRead();
   await Task.Run(()=>session.Answer(tab,thread,question,choice,text,life.Token,statusOnly));
  },free,thread,()=>{
   if(!closing&&selected==tab){RenderState();WakeRead();}
  },life.Token);
 }
 bool RenderRequests(DesktopTab tab){
  var cards=requestCards.GetOrCreateValue(tab);
  // A missing read cannot retire a question. A verified replacement must never reuse
  // a different title, set of options, permission kind, or conversation.
  foreach(var card in cards)card.Refresh();
  var desired=new List<RequestCard>();
  string thread=tab.Original?.id??"";
  void Include(string origin,QueuedQuestion q,bool free){
   var card=cards.FirstOrDefault(c=>c.Thread==origin&&DesktopTab.SameRequest(c.Question,q)&&c.AllowFree==free);
   if(card==null){card=CreateRequest(tab,origin,q,free);cards.Add(card);}
   if(!card.Complete&&!desired.Contains(card))desired.Add(card);
  }
  if(tab.Ready&&tab.Request is {} current){
   if(current.id.Length==0)Include(thread,current,tab.NativeFree);
   else foreach(var q in tab.Original!.requests??[current]){
    if(tab.Ended(thread,q))continue;
    if(tab.RequestSubmissions.TryGetValue((thread,q.id),out var pending))Include(thread,pending.Question,true);
    else Include(thread,q,true);
   }
  }
  foreach(var receipt in tab.RequestSubmissions.Values)Include(receipt.Thread,receipt.Question,true);
  foreach(var card in cards.ToArray()){
   if(desired.Contains(card))continue;
   bool missing=!tab.Ready||card.Question.id.Length>0&&tab.Original?.requests==null;
   bool retain=!card.Complete&&(card.Sending||card.Pending||card.HasDraft||missing);
   if(retain&&(card.Thread==thread||card.Pending||card.Sending))desired.Add(card);
   else if(!retain&&!(card.Complete&&card.Matches()))cards.Remove(card);
  }
  for(int i=RequestStack.Children.Count-1;i>=0;i--){
   if(!desired.Contains((RequestCard)RequestStack.Children[i]))RequestStack.Children.RemoveAt(i);
  }
  for(int i=0;i<desired.Count;i++){
   var card=desired[i];
   if(i<RequestStack.Children.Count&&ReferenceEquals(RequestStack.Children[i],card))continue;
   if(RequestStack.Children.Contains(card))RequestStack.Children.Remove(card);
   RequestStack.Children.Insert(i,card);
  }
  InlineRequests.Visibility=!terminalView&&desired.Count>0?Visibility.Visible:Visibility.Collapsed;
  int count=desired.Count(c=>c.Matches()||c.Sending||c.Pending);
  RequestButton.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
  RequestButton.Content=count>1?$"요청 {count}개":desired.Any(c=>c.Pending)?"전송 결과 확인":"요청 보기";
  if(tab.Ready)tab.UpdateSelectedRequestMarker();else tab.RefreshRequestMarker();
  return count>0;
 }
}
