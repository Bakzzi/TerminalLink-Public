using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
namespace TerminalLink;
internal static class RequestChecks {
 internal static void Run(Action<bool,string> check){
  NativeFieldChecks.Run(check);
  const string thread="00000000-0000-4000-8000-000000000123",latestQuestion="A newly submitted distinctive request about the desktop card";
  var q=new QueuedQuestion("fixture-request","Which result did you see?",new[]{"One","Two"});
  var old=new Conversation(thread,new[]{new ConversationMessage("user","","An earlier unrelated distinctive question",1)},false,new[]{q},readOnly:true);
  var fresh=old with{messages=old.messages.Append(new("user","",latestQuestion,2)).ToArray()};
  var catalog=new LocalDaemonFeed.Catalog("fixture-daemon",new[]{new LocalDaemonFeed.Candidate("owned-fixture.jsonl",old)},true);
  int selected=0,keys=0,submits=0;string draft="";
  ConsoleFrame Read(){
   var choices=q.options.Append(draft.Length>0?draft:"Type your answer").Select((text,i)=>(i==selected?"› ":"  ")+(i+1)+". "+text);
   string text="› "+latestQuestion+"\n• I need one detail before continuing.\n\n• Queued follow-up inputs\n\n"+q.title+"\n\n"+string.Join("\n",choices)+"\n\nenter submit   ctrl + ] skip   alt + ↓ main prompt";
   return new("fixture",text,100,25,0,0,Array.Empty<int>());
  }
  var tab=new DesktopTab(new(new(0,0,"fixture","WindowsTerminal"),2,2,"fixture"));
  tab.Accept(Read(),fresh with{requests=new[]{q}});
  check(tab.Request?.id==q.id,"pending original question is available on the selected tab");
  tab.Accept(Read(),fresh with{requests=Array.Empty<QueuedQuestion>()});
  check(tab.Request==null,"answered original question does not return from a stale terminal prompt");
  var other=q with{id="another",title="Another unanswered question"};
  tab.Accept(Read(),fresh with{requests=new[]{other}});
  check(tab.Request?.id==other.id,"another unanswered original question remains available");
  tab.Accept(NativeFieldChecks.Frame(),fresh with{requests=Array.Empty<QueuedQuestion>()});
  check(tab.Request is {id:""} approval&&approval.title.StartsWith("Field "),"an active native approval still appears when there are no queued questions");
  var nativeQuestion=Read() with{text="Question 1/1\nA blocking question?\n\n› 1. Yes\n  2. No\n\nenter to submit answer"};
  check(NotificationInput.Parse(nativeQuestion.text) is {questionKind:true,followup:false},"fixture models a native blocking question");
  tab.Accept(nativeQuestion,fresh with{requests=Array.Empty<QueuedQuestion>()});
  check(tab.Request is {id:"",title:"A blocking question?"},"native blocking question remains available even when async queue is empty");
  bool Matches(LocalDaemonFeed.Catalog c)=>c.candidates.Count(x=>LocalDaemonFeed.Compatible(Read(),x.conversation))==1&&c.candidates.Single(x=>LocalDaemonFeed.Compatible(Read(),x.conversation)).conversation.id==thread;
  check(!Matches(catalog)&&LocalDaemonFeed.Compatible(Read(),fresh),"reproduces first-submit rejection when displayed history is newer than the input catalog");
  int verifications=0;var verified=LocalDaemonFeed.DesktopInputCatalog(catalog,thread,c=>{verifications++;return c with{conversation=fresh};});
  check(verified!=null&&Matches(verified)&&verifications==1&&catalog.candidates[0].conversation==old,"first submit refreshes the owned original before matching without altering discovery snapshot");
  check(LocalDaemonFeed.DesktopInputCatalog(catalog,thread,_=>null)==null&&LocalDaemonFeed.DesktopInputCatalog(catalog,thread,c=>c with{conversation=fresh with{id="wrong-thread"}})==null,"failed ownership or changed thread still rejects request submission");
  var ambiguous=verified! with{candidates=verified!.candidates.Append(new("other.jsonl",fresh with{id="other-thread"})).ToArray()};
  check(!Matches(ambiguous),"freshening one record does not weaken ambiguity rejection");
  JsonElement Command(int choice,string text)=>JsonSerializer.SerializeToElement(new{request="fixture-submit",kind="request",thread,requestKey=q.id,question=q.title,choices=q.options.Append("직접 입력"),followup=true,questionKind=true,choice,text});
  object Execute(int choice,string text)=>NotificationInput.ExecuteCore(Read,()=>fresh,s=>draft=s,(key,alt)=>{keys++;if(key=="DOWN")selected++;else if(key=="UP")selected--;else if(key=="ENTER")submits++;},Command(choice,text));
  var result=JsonSerializer.SerializeToElement(Execute(-1,"A typed answer"));
  check(result.Bool("ok")&&submits==1&&selected==2&&draft=="A typed answer","first free-text submit selects the native input row and sends exactly one Enter");
  selected=0;keys=submits=0;draft="";result=JsonSerializer.SerializeToElement(Execute(1,"ignored draft"));
  check(result.Bool("ok")&&submits==1&&selected==1&&draft.Length==0,"choice reply sends its selected option with no free-text leakage");
  selected=2;keys=submits=0;draft="Existing native draft";result=JsonSerializer.SerializeToElement(Execute(-1,"Replacement"));
  check(!result.Bool("ok")&&keys==0&&draft=="Existing native draft","existing native request draft is protected from overwrite");
 }
}
public partial class DesktopWindow {
 async Task CheckOriginalRequestReceipt(Action<bool,string> check){
  var question=new QueuedQuestion("call-fixture:0","Which result?",["One","Two"]);
  const string thread="original-receipt",answer="Exact reply";
  var tab=new DesktopTab(new(new(0,0,"fixture","WindowsTerminal"),21,1,"fixture"));
  var frame=new ConsoleFrame("fixture","",80,25,0,0,[]);
  var original=new Conversation(thread,[new("user","","Earlier question",10)],false,[question]);
  tab.Accept(frame,original);
  var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int dispatches=0;
  var card=new RequestCard(tab,question,(_,_,_)=>{dispatches++;return completion.Task;});
  try{
   card.Draft.Text=answer;var waiting=card.Submit();
   string Receipt(string id,string text)=>"<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{question=question.title,answer=text,questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async",id,0})}})+"</send_user_message_question_reply>";
   Conversation WithReply(string id,string text,long sequence=11)=>original with{messages=[..original.messages,new("user","",Receipt(id,text),sequence)],requests=[]};
   tab.Accept(frame,WithReply("different",answer));card.Refresh();
   tab.Accept(frame,WithReply("call-fixture","Wrong reply"));card.Refresh();
   tab.Accept(frame,WithReply("call-fixture",answer,10));card.Refresh();
   tab.Accept(frame,WithReply("call-fixture",answer) with{id="other-thread"});card.Refresh();
   check(!card.Complete&&!waiting.IsCompleted&&card.Draft.Text==answer&&dispatches==1,"a different thread, request ID, answer or old sequence cannot close a submitting card");
   var accepted=WithReply("call-fixture",answer);
   card.ObserveReceipt(accepted);
   check(card.Complete&&tab.Original?.id=="other-thread","an inactive tab can confirm a matching receipt without rebinding the displayed conversation");
   tab.Accept(frame,accepted);card.Refresh();
   check(card.Complete&&!waiting.IsCompleted&&tab.RequestDrafts.Count==0,"the exact newly recorded reply closes the card before the worker response");
   completion.SetException(new RequestPendingException("Synthetic late delivery report"));await waiting;
   check(tab.RequestDrafts.Count==0&&dispatches==1,"a late uncertain worker response cannot reopen an already confirmed card or resend");
  }finally{completion.TrySetCanceled();}
 }
 async Task CheckRequestUi(Action<bool,string> check){
  var q=new QueuedQuestion("card-fixture","A request with selectable and free-text answers",new[]{"One","Two"});
  var tab=new DesktopTab(new(new(0,0,"fixture","WindowsTerminal"),3,1,"fixture"));
  var frame=new ConsoleFrame("fixture","",80,25,0,0,Array.Empty<int>());var conversation=new Conversation("card-thread",Array.Empty<ConversationMessage>(),false,new[]{q});tab.Accept(frame,conversation);
  int submits=0,choiceSent=99;bool statusOnly=false;string textSent="";var response=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  Task Answer(int choice,string text,bool lookup){submits++;choiceSent=choice;statusOnly=lookup;textSent=text;return response.Task;}
  RequestCard Open(QueuedQuestion question,bool free=true)=>new(tab,question,Answer,free);
  var card=Open(q);
  check(!tab.HasDraft,"opening a question does not produce an update-blocking draft");
  {
   var local=new DesktopTab(tab.Target);
   var pinned=q with{id="call-local:0",turn="turn-a"};
   var record=conversation with{id=Guid.NewGuid().ToString("D"),requests=[pinned]};
   local.Accept(frame,record);
   int writes=0;var sent=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
   var retained=new RequestCard(local,pinned,(choice,text,status)=>{
    if(!status&&choice==-1&&text=="확인")writes++;return sent.Task;
   });
   retained.Draft.Text="확인";
   local.Accept(frame,null);retained.Refresh();
   check(retained.SendButton.IsEnabled,"a retained local request can start verification while the display read is pending");
   var first=retained.Submit();await retained.Submit();
   check(writes==1&&retained.Sending,"a single local direct answer survives a transient display miss without a second dispatch");
   sent.SetResult();await first;
   check(retained.Complete&&!local.HasDraft,"acceptance closes the retained local editor");
   local.Accept(frame,record with{requests=[pinned with{turn="other"}]});
   check(!local.CanSubmitRequest(record.id,pinned),"a changed turn cannot use an older retained card");
  }
  await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);card.UpdateLayout();
  card.QuestionText.Select(2,7);
  check(card.QuestionText.IsReadOnly&&card.QuestionText.SelectedText==q.title.Substring(2,7),"request question is selectable and cannot be edited");
  var optionText=(System.Windows.Controls.TextBox)card.Choices[1].Content;optionText.SelectAll();
  check(optionText.IsReadOnly&&optionText.SelectedText=="Two","request choices allow selecting their text without editing");
  card.Draft.Text="A pasted or typed answer";
  tab.Accept(frame,conversation with{requests=new[]{q with{id="another",title="A newer question"},q}});card.Refresh();
  check(card.SendButton.IsEnabled&&card.Draft.Text=="A pasted or typed answer","a newer first question cannot replace or invalidate the pinned request");
  tab.Accept(frame,conversation with{requests=new[]{q with{id="another",title="A newer question"}}});card.Refresh();
  check(!card.SendButton.IsEnabled&&card.Draft.Text=="A pasted or typed answer"&&card.Draft.IsReadOnly&&card.Draft.IsEnabled&&!card.Complete,"external completion preserves the old card and draft instead of showing another question");
  tab.Accept(frame,conversation);card.Refresh();
  check(card.Selected==-1,"typing or pasting selects direct input without a separate radio click");
  var pending=card.Submit();await card.Submit();bool responsive=false;
  await Dispatcher.InvokeAsync(()=>responsive=true);
  check(responsive&&submits==1&&choiceSent==-1&&textSent=="A pasted or typed answer"&&card.Sending&&card.Draft.IsReadOnly&&!card.SendButton.IsEnabled&&card.Choices.All(c=>!c.IsEnabled),"request send stays responsive, locks editing and rejects duplicate clicks");
  response.SetException(new IOException("Synthetic first-send failure"));await pending;card.UpdateLayout();
  check(!card.Sending&&!card.Draft.IsReadOnly&&card.SendButton.IsEnabled&&card.Draft.Text==textSent&&card.Selected==-1&&card.Status.Text.Contains("Synthetic"),"failed request unlocks the same selected draft");
  tab.Accept(frame,new("unavailable",Array.Empty<ConversationMessage>(),false,source:"unavailable",readState:"failed"));card.Refresh();
  check(!card.Complete&&!card.SendButton.IsEnabled&&!card.Draft.IsReadOnly&&card.Draft.Text==textSent,"temporary read loss preserves editable request draft and blocks only submission");
  tab.Accept(frame,conversation);card.Refresh();card=Open(q);
  check(card.Draft.Text==textSent&&card.Selected==-1,"recreating a failed request restores its selection and draft");
  check(tab.HasDraft,"detached request card retains its written draft for the automatic update gate");
  tab.Accept(frame,conversation with{requests=Array.Empty<QueuedQuestion>()});
  check(!tab.HasDraft&&tab.RequestDrafts.Count==1,"an authoritative completion releases the update gate while retaining the previous answer in memory");
  tab.Accept(frame,new("other-thread",[],false,[]));
  check(!tab.HasDraft,"a verified completed request does not begin blocking updates after a conversation switch");
  tab.Accept(frame,conversation);card=Open(q);
  response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();response.SetException(new RequestPendingException("전송 결과 확인 중"));await pending;
  check(card.SendButton.IsEnabled&&card.Draft.IsReadOnly&&card.SendButton.Content.ToString()=="전송 결과 확인"&&submits==2,"unknown delivery preserves immutable draft and offers only status lookup");
  response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();response.SetResult();await pending;
  check(card.Complete&&tab.RequestDrafts.Count==0&&submits==3,"successful request closes once and clears only its draft");
  var receiptTab=new DesktopTab(new(new(0,0,"fixture","WindowsTerminal"),4,1,"fixture"));
  receiptTab.Accept(frame,conversation);
  var inflight=new PendingRequest(conversation.id,q,"in-flight",Sending:true);
  receiptTab.RequestSubmissions[(conversation.id,q.id)]=inflight;
  receiptTab.Accept(frame,conversation with{requests=[]});
  receiptTab.Accept(frame,conversation with{requests=null});
  check(!receiptTab.Ended(conversation.id,q)&&receiptTab.RequestSubmissions.Values.Single()==inflight,
   "a lagging poll cannot permanently retire a first click awaiting the connector");
  receiptTab.ForgetSubmission(conversation.id,q);
  receiptTab.Accept(frame,conversation);
  check(receiptTab.MatchesRequest(conversation.id,q),"a pre-write rejection cannot hide a live question after refresh");
  receiptTab.RequestSubmissions[(conversation.id,q.id)]=inflight with{Sending=false};
  receiptTab.Accept(frame,conversation with{requests=null});
  check(!receiptTab.Ended(conversation.id,q)&&!receiptTab.RequestSubmissions.IsEmpty&&receiptTab.Request==null,
   "display-only evidence cannot close a submission or offer a screen fallback");
  receiptTab.ForgetSubmission(conversation.id,q);
  receiptTab.Accept(frame,conversation);
  int sends=0,lookups=0;
  var automatic=new RequestCard(receiptTab,q,(choice,text,lookup)=>{
   if(lookup){lookups++;return Task.CompletedTask;}
   sends++;receiptTab.RequestSubmissions[(conversation.id,q.id)]=new(conversation.id,q,"submission");
   return Task.FromException(new RequestPendingException("receiptTab"));
  });
  await automatic.Pick(1);
  receiptTab.Accept(frame,conversation with{id="other-thread",requests=[]});
  for(int i=0;i<60&&!automatic.Complete;i++)await Task.Delay(50);
  check(automatic.Complete&&sends==1&&lookups==1&&receiptTab.RequestSubmissions.IsEmpty&&!receiptTab.HasDraft,
   "one click reaches a delayed durable receipt across a thread switch without sending the answer again");
  var native=q with{id="",options=new[]{"One","Two","직접 입력"}};tab.Accept(frame,conversation with{requests=new[]{native}});card=Open(native);
  check(card.Choices.Count==2&&card.Draft.Visibility==Visibility.Visible,"native follow-up displays direct input exactly once");
  tab.Accept(frame,conversation);card=Open(q,false);check(card.Draft.Visibility==Visibility.Collapsed&&card.Choices.Count==2,"approval-only requests cannot switch to free-text input");
  tab.Accept(NativeFieldChecks.Frame(),conversation);
  var approval=tab.Request!;
  check(approval.id.Length==0&&approval.title.Contains(NativeFieldChecks.Question)&&approval.options.Length==4,"blocking native approval takes precedence over an older queued question");
  card=Open(approval,false);
  check(!card.Complete&&card.Draft.Visibility==Visibility.Collapsed&&card.Choices.Count==4,"native field permission displays all four choices without a free-text row");
  check(card.Selected==-1&&!card.SendButton.IsEnabled,"permission card requires explicit choice rather than preselecting native Allow");
  int before=submits;await card.Submit();check(submits==before&&card.Status.Text.Contains("선택"),"opening and submitting without a choice never grants permission");
  await card.Pick(1);check(submits==before,"selecting permission scope cannot grant permission without confirmation");
  tab.Accept(NativeFieldChecks.Frame(NativeFieldChecks.Text(1,unanswered:1)),conversation);card.Refresh();
  check(card.SendButton.IsEnabled&&card.Selected==1&&!card.Status.Text.Contains("변경"),"open card keeps its selection and send button when native unanswered counter appears");
  tab.Accept(NativeFieldChecks.Frame(NativeFieldChecks.Text(1,unanswered:1).Replace("example.invalid","changed.invalid")),conversation);card.Refresh();
  check(!card.SendButton.IsEnabled&&card.Selected==1,"changed permission origin disables sending without discarding selected draft");
  tab.Accept(NativeFieldChecks.Frame(NativeFieldChecks.Text(1,unanswered:1)),conversation);card.Refresh();
  response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();response.SetResult();await pending;
  check(submits==before+1&&choiceSent==1&&textSent.Length==0&&card.Complete,"same permission card submits selected scope on the first click after counter update");
  var oldSelected=selected;
  try{
   selected=tab;RenderState();check(RequestButton.Visibility==Visibility.Visible,"main request button appears for native field approval");
   string stale="• Queued follow-up inputs\n\n"+q.title+"\n\n› 1. One\n  2. Two\n  3. Type your answer\n\nenter submit   ctrl + ] skip   alt + ↓ main prompt";
   var oldFrame=frame with{text=stale};tab.Accept(oldFrame,conversation);RenderState();
   check(RequestButton.Visibility==Visibility.Visible,"main request button appears while the original question is pending");
   tab.Accept(oldFrame,conversation with{requests=Array.Empty<QueuedQuestion>()});RenderState();
   check(RequestButton.Visibility==Visibility.Collapsed,"main request button clears immediately after original completion even if the terminal frame is stale");
   var receipt=new PendingRequest(conversation.id,q,"pending-confirmation");
   tab.RequestSubmissions[(receipt.Thread,q.id)]=receipt;
   tab.Accept(frame,new("switched-thread",[],false,[]));RenderState();
   check(RequestButton.Visibility==Visibility.Visible&&Equals(RequestButton.Content,"전송 결과 확인")&&RequestStack.Children.OfType<RequestCard>().Single().Pending,"an unresolved submission is still accessible after its request and conversation disappear");
   DemoAnswer=(_,choice,text,lookup)=>Answer(choice,text,lookup);card=RequestStack.Children.OfType<RequestCard>().Single();
   check(card.Draft.IsReadOnly&&card.SendButton.IsEnabled,"a reopened result does not allow editing a possibly sent answer");
   response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();
   check(submits==before+2&&statusOnly&&choiceSent==-1&&textSent.Length==0,"the reopened result can query without selecting or resending the answer");
   response.SetException(new RequestPendingException("Synthetic connection loss during status check"));await pending;
   check(card.SendButton.IsEnabled&&card.Draft.IsReadOnly&&tab.RequestSubmissions.ContainsKey((receipt.Thread,q.id)),"a failed status lookup preserves the original pending submission");
   tab.Accept(frame,conversation);card.Refresh();
   response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();
   tab.RequestSubmissions.TryRemove((receipt.Thread,q.id),out _);response.SetException(new IOException("Synthetic confirmed rejection"));await pending;
   check(statusOnly&&!card.Draft.IsReadOnly&&card.Choices.All(c=>c.IsEnabled),"an exact rejected submission restores editable input in its original active question");
   card.Draft.Text="Revised answer";response=new(TaskCreationOptions.RunContinuationsAsynchronously);pending=card.Submit();
   check(!statusOnly&&choiceSent==-1&&textSent=="Revised answer","a later explicit reply in the same card no longer uses status only");
   response.SetResult();await pending;
   tab.Accept(oldFrame,conversation with{requests=Array.Empty<QueuedQuestion>()});RenderState();
   check(RequestButton.Visibility==Visibility.Collapsed,"a confirmed closed request clears its retained result action");
   tab.Accept(oldFrame,conversation with{requests=new[]{q with{id="other",title="Another unanswered question"}}});RenderState();
   check(RequestButton.Visibility==Visibility.Visible,"main request button remains for a different unanswered question");
   var delayed=q with{id="retired:0"};
   var remote=conversation with{source="remote",requests=[delayed]};
   tab.Accept(frame,remote);RenderState();
   card=RequestStack.Children.OfType<RequestCard>().Single(x=>x.Question.id==delayed.id);
   card.Draft.Text="답변 초안";response=new(TaskCreationOptions.RunContinuationsAsynchronously);
   pending=card.Submit();
   tab.RequestSubmissions[(remote.id,delayed.id)]=new(remote.id,delayed,"delivery-unknown");
   response.SetException(new RequestPendingException("pending"));await pending;
   tab.Accept(frame,remote with{readState="failed",requests=[]});RenderState();
   check(card.Pending&&card.Draft.Text=="답변 초안","transient SSH read failures preserve uncertain replies");
   tab.Accept(oldFrame,remote with{requests=[]});RenderState();
   check(!card.Complete&&!card.Pending&&card.Draft.Text=="답변 초안"&&card.Draft.IsReadOnly&&
    RequestButton.Visibility==Visibility.Collapsed&&!tab.HasRequest&&!tab.HasDraft,
    "same-thread SSH termination releases status and badge without forging acceptance or losing a draft");
   tab.Accept(frame,remote);RenderState();
   check(!tab.HasRequest&&RequestButton.Visibility==Visibility.Collapsed,"a late SSH queue cannot reopen a retired submission");
   tab.Accept(frame,remote with{requests=[delayed,q with{id="fresh-id"}]});RenderState();
   check(tab.HasRequest&&RequestStack.Children.OfType<RequestCard>().Any(x=>x.Question.id=="fresh-id"&&x.Choices[0].IsEnabled),"fresh question with the same wording remains available");
  }
  finally{DemoAnswer=null;selected=oldSelected;RenderState();}
 }
}
