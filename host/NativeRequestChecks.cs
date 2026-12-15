using System.Text.Json;
namespace TerminalLink;
internal static class NativeRequestChecks {
 internal static void Run(Action<bool,string> check){
  var e=new RemoteCodexFeed.Endpoint(42,123,"192.0.2.1",3000,"192.0.2.2",22);
  var good=new RemoteCodexFeed.Binding(e,"original","tui","stamp","remote:fixture");
  var cached=RemoteCodexFeed.ValidBindings(JsonSerializer.SerializeToUtf8Bytes(new object[]{new{value=new[]{good}},new{endpoint=(string?)null},good}));
  check(cached.Length==1&&cached[0]==good&&RemoteCodexFeed.ValidBindings(JsonSerializer.SerializeToUtf8Bytes(new[]{good,good})).Length==0,"wrapped stale SSH entries cannot poison a verified binding or disambiguate duplicates");
  var narrow=new CodexFeed();
  narrow.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="session_meta",payload=new{id="fixture"}}));
  narrow.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="event_msg",remoteStart=433461569L,payload=new{type="item_completed",turn_id="t",item=new{id="queue",delivery="async",questions=new[]{new{title="First"},new{title="Second"}}}}}));
  narrow.Publish();
  check(narrow.Snapshot!.requests is [{RemoteStart:433461569L},{RemoteStart:433461569L}]&&!JsonSerializer.Serialize(narrow.Snapshot).Contains("RemoteStart"),"SSH replay offset is shared by siblings and never exposed in conversation JSON");
  narrow.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="response_item",payload=new{type="message",role="user",content=new[]{new{type="input_text",text="Ordinary reply"}}}}));narrow.Publish();
  check(narrow.Snapshot!.requests!.Length==0,"an ordinary user message retires remote follow-ups without fabricating receipts");
  var overlap=new CodexFeed();overlap.RestoreRequestTurn("T");
  foreach(string name in new[]{"a","b"})overlap.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="event_msg",remoteStart=name=="a"?34:175,payload=new{type="item_completed",item=new{id=name,delivery="async",questions=new[]{new{title=name}}}}}));
  overlap.RetireQuestionsForUserMessage("> a\nYes");overlap.Publish();
  check(overlap.Snapshot!.requests is [{title:"b",RemoteStart:34,RemoteTurn:"T"}],"legacy reply cannot orphan a later SSH sibling in the same queue");
  overlap.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="event_msg",payload=new{type="task_complete",turn_id="T"}}));overlap.Publish();
  check(overlap.Snapshot!.requests!.Length==0,"remote request replay inherits the active turn even when the question omits its turn ID");
  var feed=new CodexFeed();
  feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="session_meta",payload=new{id="fixture-many"}}));
  feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="event_msg",payload=new{type="item_completed",turn_id="fixture-turn",item=new{id="fixture-many",delivery="async",questions=Enumerable.Range(0,70).Select(i=>new{title="Question "+i,options=new[]{"Yes","No"}})}}}));feed.Publish();
  check(feed.Snapshot?.requests?.Length==70&&feed.Snapshot.requests.All(q=>q.turn=="fixture-turn"),"original reader preserves all 70 pending questions and their source turn");
  var q=new QueuedQuestion("fixture-call:0","Choose one",["One","Two"],"turn");
  var chat=new Conversation("fixture-thread",[new("user","","previous",1)],false,[q]);
  string Receipt(string item,string answer)=>"<send_user_message_question_reply>\n"+JsonSerializer.Serialize(new[]{new{answer,question=q.title,questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async",item,0})}})+"\n</send_user_message_question_reply>";
  var record=chat with{messages=[..chat.messages,new("user","",Receipt("fixture-call","One"),2)]};
  check(NativeRequestReceipt.Accepted(record,chat.id,q.id,q.title,"One",1),"native exact original reply proves receipt");
  check(!NativeRequestReceipt.Accepted(record,chat.id,q.id,q.title,"Two",1)&&!NativeRequestReceipt.Accepted(record,chat.id,"other:0",q.title,"One",1)&&
   !NativeRequestReceipt.Accepted(record,chat.id,q.id,"Different question","One",1)&&!NativeRequestReceipt.Accepted(record,chat.id,q.id,q.title,"One",2),
   "native receipt rejects wrong answer, request, question and old sequence");
  check(NativeRequestReceipt.Read(Receipt("fixture-call","한글\n😀  공백"))[0].Answer=="한글\n😀  공백","receipt preserves Unicode and whitespace");
  string batch=Receipt("fixture-call","One").Replace("[{","[null,{\"answer\":\"ignored\",\"questionItemId\":\"invalid\"},{",StringComparison.Ordinal);
  check(NativeRequestReceipt.Read(batch) is [{Id:"fixture-call:0",Answer:"One"}],"malformed siblings do not discard a valid original receipt in the same batch");
  int entered=0;bool broken=false;
  ConsoleFrame Frame()=>new("fixture","• Queued follow-up inputs\n\nChoose one\n\n› 1. One\n  2. Two\n  3. Other\n\nenter submit ctrl + ] skip alt + ↓ main prompt",80,25,0,0,[]);
  Conversation Current(){if(broken&&entered>0)throw new IOException("synthetic read loss after Enter");return entered==0?chat:record;}
  var command=JsonSerializer.SerializeToElement(new{request=Guid.NewGuid().ToString(),kind="request",thread=chat.id,requestKey=q.id,question=q.title,choices=new[]{"One","Two","직접 입력"},choice=0,text="",confirmReceipt=true});
  var result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,Current,_=>{},(key,alt)=>{if(key=="ENTER")entered++;},command));
  check(result.Str("delivery")=="Accepted"&&entered==1,"native adapter accepts only original receipt and sends Enter once");
  entered=0;broken=true;result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,Current,_=>{},(key,alt)=>{if(key=="ENTER")entered++;},command));
  check(result.Str("delivery")=="SentUnconfirmed"&&entered==1,"read loss after Enter remains unknown, never rejected or repeated");
  entered=0;
  var closed=chat with{requests=[]};
  result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,()=>closed,_=>{},(_,_)=>entered++,command));
  check(result.Str("delivery")=="Rejected"&&entered==0,"expired original question never gets a key even when its old terminal prompt is visible");
  result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,()=>throw new IOException("원격 요청 확인 시간이 초과되었습니다."),_=>{},(_,_)=>entered++,command));
  check(result.Str("delivery")=="Rejected"&&Requests.RequestFailure.Code(result.Str("message"))=="remote-timeout"&&entered==0,"timeout before dispatch is a precise retryable rejection, never a sent result");
  string scope=Path.Combine(Path.GetTempPath(),"TerminalLink-request-status-"+Guid.NewGuid().ToString("N"));
  try{
   RestoredLink(scope,check);
   string nonce=Guid.NewGuid().ToString("D"),legacy=Guid.NewGuid().ToString("D");
   var key=new Requests.RequestKey("closed-fixture","fixture-thread","fixture-turn","fixture-call:0");
   using(var j=new Requests.ProtectedRequestJournal(scope)){
    var owner=new Requests.RequestCoordinator(j);
    owner.BeginSource(key.Instance,"epoch");
    owner.Observe(key.Instance,"epoch",0,true,[new(key,"userInput",[new(q.id,q.title,[],true)])],snapshotThread:key.Thread);
    owner.Observe(key.Instance,"epoch",1,true,[],snapshotThread:"other");
    check(!owner.Ended(key)&&owner.HasOpenRequests(key.Instance),"an unrelated SSH conversation cannot issue an end receipt");
    owner.Observe(key.Instance,"epoch",2,true,[],snapshotThread:key.Thread);
    check(owner.Ended(key),"an authoritative empty snapshot retires only its own question");
   }
   using(var journal=new Requests.ProtectedRequestJournal(scope))journal.Save(new([],[
    new(nonce,key,"fixture-hash",Requests.DeliveryState.Accepted,"","phone:original-device"),
    new(legacy,key,"fixture-hash",Requests.DeliveryState.Accepted,"")],[]));
   using var hub=new EventHub(()=>[]);
   using var service=new Requests.NativeRequestService(hub,()=>[],scope);
   var status=JsonSerializer.SerializeToElement(new{op="requestStatus",id="closed-fixture",request=Guid.NewGuid().ToString()});
   var reply=service.Handle(status,CancellationToken.None).GetAwaiter().GetResult();
   check(reply.Str("delivery")=="Unknown"&&reply.Str("request")==status.Str("request"),"closed tab does not falsely reject a sent request");
   var recovered=JsonSerializer.SerializeToElement(new{op="requestStatus",id="closed-fixture",request=nonce});
   reply=service.HandleFromPhone(recovered,CancellationToken.None,"original-device").GetAwaiter().GetResult();
   check(reply.Bool("ok")&&reply.Str("delivery")=="Accepted","the original device recovers a persisted accepted result after the tab closes");
   reply=service.HandleFromPhone(recovered,CancellationToken.None,"different-device").GetAwaiter().GetResult();
   check(reply.Str("delivery")=="Unknown","a different device cannot recover a closed tab's receipt");
   var old=JsonSerializer.SerializeToElement(new{op="requestStatus",id="closed-fixture",request=legacy});
   reply=service.HandleFromPhone(old,CancellationToken.None,"original-device").GetAwaiter().GetResult();
   check(reply.Str("delivery")=="Unknown","older unbound receipts still require a live shared tab");
   check(service.PauseForUpdate(),"idle fixture pauses request admission for an update");
   reply=service.Handle(status,CancellationToken.None).GetAwaiter().GetResult();
   check(reply.Str("delivery")=="Unknown"&&reply.Str("request")==status.Str("request"),"update pause preserves client recovery of a queued request result");
   reply=service.Handle(command,CancellationToken.None).GetAwaiter().GetResult();
   check(reply.Str("delivery")=="Rejected","update pause still rejects a new request write before dispatch");
  }finally{if(Directory.Exists(scope))Directory.Delete(scope,true);}
  SiblingAnswer(check);
  LateOriginal(record,chat,q,check);
  Redraw(check);
 }
 static void RestoredLink(string scope,Action<bool,string> check){
  var identity="console:1/cli:2";
  const string daemon="writer:3";
  string thread=Guid.NewGuid().ToString("D");
  var question=new QueuedQuestion("call:0","직접 답변을 입력하세요.",["예","아니오"],"turn");
  var cursor=new VerifiedRecordReader.RequestCursor("fixture",thread,100,"turn",default);
  var chat=new Conversation(thread,[new("user","","시작",1)],false,[question],readOnly:true){LocalCursor=cursor};
  var partial=new LocalDaemonFeed.Catalog(daemon,[new(cursor.Path,chat)],false);
  var frame=new ConsoleFrame("fixture","› Ask Codex to do anything\n? for shortcuts",80,25,2,0,[],complete:false);
  var directory=Path.Combine(scope,"links");
  new LocalBindingStore(directory).Remember(identity,daemon,chat);
  // New instance, no process cache. Only a protected, exact prior link can restore the request.
  var restored=new LocalBindingStore(directory);
  LocalDaemonFeed.RequestStart? Start(ConsoleFrame f,Conversation c,LocalDaemonFeed.Catalog snapshot,string? linked=null)=>
   LocalDaemonFeed.BoundRequest(f,c,question.id,identity,snapshot,linked,restored);
  foreach(bool available in new[]{false,true})foreach(bool complete in new[]{false,true}){
   var start=Start(frame with{complete=complete},chat,partial with{available=available});
   check(start==new LocalDaemonFeed.RequestStart(cursor,identity,daemon),
    $"restart restores original request with catalog complete={available} and console complete={complete}");
  }
  check(Start(frame,chat,partial,"another")==null&&Start(frame,chat,partial with{daemon="new"})==null&&
   Start(frame,chat with{messages=[new("user","","changed",1)]},partial)==null&&
   Start(frame,chat with{requests=[]},partial)==null&&Start(frame,chat,partial with{candidates=[]})==null&&
   Start(frame,chat,partial with{candidates=[..partial.candidates,..partial.candidates]})==null&&
   Start(frame,chat with{LocalCursor=cursor with{Path="different"}},partial)==null&&
   Start(frame with{text="› Another chat with a different question\n• Its final answer"},chat,partial)==null,
   "restored request rejects conflicting live identity, changed daemon, history, item, ownership, path and incompatible screen");
  var other=new LocalDaemonFeed.Candidate("other",chat with{id="other"});
  bool rejected=false;
  try{Start(frame,chat,partial with{candidates=[..partial.candidates,other]});}
  catch(IOException ex){rejected=Requests.RequestFailure.Code(ex.Message)=="ambiguous-request";}
  check(rejected,"restoring a cold request does not waive duplicate question protection");
  var desktopDir=Path.Combine(scope,"desktop-only");
  var desktop=new LocalBindingStore(desktopDir);
  var empty=new LocalDaemonFeed.Catalog("",[],false);
  LocalDaemonFeed.RequestStart? Recover(LocalDaemonFeed.Catalog snapshot,Conversation c,string? bound=null)=>
   LocalDaemonFeed.CheckDesktopLink(frame,new(cursor.Path,c),question.id,identity,daemon,snapshot,bound,desktopDir);
  check(Recover(empty,chat)==null,"a local client request cannot invent an editor binding");
  desktop.Remember(identity,daemon,chat);
  foreach(var state in new[]{empty,partial,partial with{available=true}}){
   check(Recover(state,chat)==new LocalDaemonFeed.RequestStart(cursor,identity,daemon),"a verified Desktop-only question survives missing connector discovery");
   check(Recover(state,chat,"another")==null&&Recover(state,chat with{requests=[]})==null&&
    Recover(state,chat with{requests=[question,question]})==null&&Recover(state,chat with{messages=[new("user","","other",1)]})==null,
    "live conflicts, closed or ambiguous requests and changed prefixes fail closed");
  }
  check(Recover(partial with{daemon="other"},chat)==null&&Recover(partial with{candidates=[new("wrong",chat)]},chat)==null,
   "another daemon or conflicting catalog path cannot direct a desktop answer");
  desktop.Forget(identity);
  check(Recover(partial,chat)==null,"an expired Desktop link is not reused from an earlier read");
  restored.Forget(identity);
  check(Start(frame,chat,partial)==null,"loss of a protected link never creates a new request binding from a partial catalog");
 }
 static void Redraw(Action<bool,string> check){
  var q=new QueuedQuestion("second:0","두 번째 질문",["하나","둘"],"turn");
  var chat=new Conversation("fixture",[],false,[new("first:0","다른 질문",["First"]),q]);
  const string text="직접 답변";
  string value="<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{answer=text,question=q.title,
   questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async","second",0})}})+"</send_user_message_question_reply>";
  var record=chat with{messages=[new("user","",value,1)],requests=[chat.requests![0]]};
  var command=JsonSerializer.SerializeToElement(new{request="synthetic",kind="request",thread=chat.id,requestKey=q.id,question=q.title,choices=q.options.Append("직접 입력"),text,choice=-1,confirmReceipt=true});
  int phase=0,stale=0,keys=0,pastes=0,enter=0;
  ConsoleFrame Frame(){
   int page=stale-->0?phase-1:phase;
   string body=page switch{
    0=>"• Queued follow-up inputs\n ? 2 questions\n shift+← to answer",
    1=>"• Queued follow-up inputs\n\n1 of 2\n다른 질문\n\n› 1. First\n2. Other\nenter submit ctrl+] skip shift+→ main prompt shift+← next question",
    _=>"• Queued follow-up inputs\n\n2 of 2\n두 번째 질문\n\n"+(page==2?"› ":"")+"1. 하나\n"+
      (page==3?"› ":"")+"2. 둘\n"+(page>=4?"› ":"")+"3. "+(page==5?text:"Other")+"\nenter submit ctrl+] skip shift+→ prev question"
   };
   return new("fixture",body,86,28,0,0,[]);
  }
  void Key(string key,bool alt){
   if(key=="ENTER"){enter++;return;}
   if(key!=(phase<2?"SHIFT_LEFT":"DOWN")||alt)throw new IOException("unexpected key");
   keys++;phase++;stale=phase==2?5:2;
  }
  var result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,()=>enter==0?chat:record,
   answer=>{if(answer!=text)throw new IOException("unexpected answer");phase++;pastes++;stale=4;},Key,command));
  check(result.Str("delivery")=="Accepted"&&keys==4&&pastes==1&&enter==1,
   "delayed editor, previous question, selection and paste settle without a duplicate input");
  int reads=0;phase=4;stale=0;enter=pastes=0;
  result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,()=>{if(++reads==2)phase=5;return chat;},_=>pastes++,Key,command));
  check(result.Str("delivery")=="Rejected"&&pastes==0&&enter==0,"a PC draft appearing during validation is never overwritten or submitted");
 }
 // Exercise the connector decision and the real native input code with a synthetic
 // console. A missing poll must not swallow the first click on the remaining item.
 static void SiblingAnswer(Action<bool,string> check){
  const string instance="synthetic-tab",thread="synthetic-thread",turn="synthetic-turn";
  var feed=new CodexFeed();
  void Add(object entry){feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(entry));feed.Publish();}
  Add(new{type="session_meta",payload=new{id=thread}});
  Add(new{type="event_msg",payload=new{type="item_completed",turn_id=turn,item=new{id="batch",delivery="async",
   questions=new[]{"First","Second"}.Select(title=>new{title,options=new[]{"One","Two"}})}}});
  var both=feed.Snapshot!;
  var definitions=both.requests!.Select(q=>new Requests.RequestDefinition(new(instance,thread,turn,q.id),
   "userInput",[new(q.id,q.title,[new("One",""),new("Two","")],true)])).ToArray();
  void Accept(int index){
   string value="<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{answer="One",
    question=both.requests![index].title,questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async","batch",index})}})+"</send_user_message_question_reply>";
   Add(new{type="response_item",payload=new{type="message",role="user",content=new[]{new{type="input_text",text=value}}}});
  }
  Accept(0);var remaining=feed.Snapshot!;
  check(remaining.requests is [{id:"batch:1"}],"original receipt retires only the first question in one call");
  Accept(1);var finished=feed.Snapshot!;
  int reads=0;
  var refreshed=Requests.NativeRequestService.AwaitItem(()=>++reads==1?null:remaining,thread,"batch:1",default).GetAwaiter().GetResult();
  check(refreshed==remaining&&reads==2,"one click can span an unavailable poll and a fresh pending question");
  check(Requests.NativeRequestService.AwaitItem(()=>remaining with{id="other"},thread,"batch:1",default).GetAwaiter().GetResult()?.id=="other",
   "do not wait across a thread switch");
  foreach(bool stale in new[]{false,true}){
   var journal=new MemoryJournal();
   var manager=new Requests.RequestCoordinator(journal);
   manager.BeginSource(instance,"before");
   manager.Observe(instance,"before",0,true,definitions,snapshotThread:thread);
   manager.Observe(instance,"before",1,true,stale?[definitions[0]]:[],snapshotThread:thread);
   if(stale)manager=new(journal);
   manager.BeginSource(instance,"after");
   manager.Observe(instance,"after",0,true,[definitions[1]],snapshotThread:thread);
   int enters=0;
   var nonce=Guid.NewGuid().ToString();
   var packet=JsonSerializer.SerializeToElement(new{id=instance,request=nonce,kind="request",thread,requestTurn=turn,
    requestKey="batch:1",question="Second",choices=new[]{"One","Two","직접 입력"},choice=0,text="",confirmReceipt=true});
   ConsoleFrame Frame()=>new("fixture","• Queued follow-up inputs\n\nSecond\n\n› 1. One\n  2. Two\n  3. Other\n\nenter submit ctrl + ] skip alt + ↓ main prompt",80,25,0,0,[]);
   bool ended=false;
   var adapter=new SyntheticWriter(()=>JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,
    ()=>ended||enters!=0?finished:remaining,_=>throw new IOException("unexpected paste"),
    (key,alt)=>{if(key!="ENTER"||alt)throw new IOException("unexpected key");enters++;},packet)));
   JsonElement Send(Conversation original)=>Requests.NativeRequestService.AnswerOriginal(manager,instance,original,packet,default,
    stale?"desktop":"phone:fixture",(_,_)=>adapter).GetAwaiter().GetResult();
   var missing=Send(remaining with{requests=[]});
   check(!missing.Bool("ok")&&!missing.Bool("requestEnded")&&enters==0,"a prolonged gap does not retire the editor");
   check(Send(remaining).Bool("ok")&&enters==1,"an inferred absence still permits one verified Enter for a live sibling");
   var saved=manager.Status(nonce)!;
   var conflict=JsonSerializer.SerializeToElement(new{id=instance,request=nonce,thread,requestKey="batch:1",question="Second",choice=1});
   check(Requests.NativeRequestService.Replay(manager,saved,packet).Bool("ok")&&
    !Requests.NativeRequestService.Replay(manager,saved,conflict).Bool("ok"),"a conflicting replay cannot claim another choice was accepted");
   check(Send(remaining).Bool("ok")&&enters==1,"a stale duplicate click only returns the saved receipt");
   manager=new(new MemoryJournal());manager.BeginSource(instance,"closed");
   manager.Observe(instance,"closed",0,true,definitions);
   manager.Observe(instance,"closed",1,true,[]);
   ended=true;enters=0;
   int polls=0;
   var changed=remaining with{requests=[remaining.requests![0] with{options=["Two","One"]}]};
   var conflictResult=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Frame,()=>++polls==1?remaining:changed,_=>{},(_,_)=>enters++,packet));
   check(polls>=2&&!conflictResult.Bool("ok")&&enters==0,"an option reorder in the original stops Enter even before the screen changes");
   check(!Send(remaining).Bool("ok")&&enters==0,"cached pending item cannot send to a closed original even with the old prompt on screen");
  }
 }
 sealed class SyntheticWriter(Func<JsonElement> execute):Requests.IRequestAdapter {
  public Task<Requests.DispatchOutcome> Dispatch(Requests.AnswerCommand command,CancellationToken token)=>
   Task.FromResult(execute().Bool("ok")?Requests.DispatchOutcome.Accepted:Requests.DispatchOutcome.RejectedBeforeWrite);
 }
 static void LateOriginal(Conversation record,Conversation chat,QueuedQuestion question,Action<bool,string> check){
  var journal=new MemoryJournal();
  var manager=new Requests.RequestCoordinator(journal);
  var key=new Requests.RequestKey("fixture",chat.id,question.turn,question.id);
  manager.BeginSource(key.Instance,"fixture-epoch");
  var definition=new Requests.RequestDefinition(key,"userInput",[new(question.id,question.title,[new("One","")],true)]);
  manager.Observe(key.Instance,"fixture-epoch",0,true,[definition]);
  var view=manager.Snapshot(key.Instance).Requests.Single();
  var first=new Requests.AnswerCommand(Guid.NewGuid().ToString("D"),key,view.Revision,new(){[question.id]=["One"]});
  var adapter=new PendingAdapter();
  var dispatch=manager.Submit(first,adapter,CancellationToken.None,"fixture-owner",originalAfter:1);
  manager.Observe(key.Instance,"fixture-epoch",1,true,[]);
  check(manager.Status(first.SubmissionId)?.OriginalAfter==1&&manager.Status(first.SubmissionId)?.Delivery==Requests.DeliveryState.Dispatching,
    "request-list refresh can finish while the durable submission still awaits its exact receipt");
  Requests.NativeRequestService.ObserveReceipts(manager,key.Instance,record with{id="wrong-thread"},legacyAfter:3);
  Requests.NativeRequestService.ObserveReceipts(manager,key.Instance,record with{messages=[..chat.messages,new("user","","ordinary message",2)]},legacyAfter:3);
  check(manager.Status(first.SubmissionId)?.Delivery==Requests.DeliveryState.Dispatching,"other threads and ordinary messages cannot prove acceptance");
  Requests.NativeRequestService.ObserveReceipts(manager,key.Instance,record,legacyAfter:3);
  adapter.Done.SetResult(Requests.DispatchOutcome.SentUnconfirmed);
  check(dispatch.GetAwaiter().GetResult().Delivery==Requests.DeliveryState.Accepted&&adapter.Writes==1,
    "exact original acceptance outruns a delayed unconfirmed result even beyond a stale shared cursor");
  var restored=new Requests.RequestCoordinator(journal);
  check(restored.Status(first.SubmissionId)?.Delivery==Requests.DeliveryState.Accepted&&restored.Status(first.SubmissionId)?.OriginalAfter==1,
    "the accepted request and its lower sequence bound remain intact after journal reload");
 }
 sealed class MemoryJournal:Requests.IRequestJournal {
  Requests.RequestDocument? stored;
  public Requests.RequestDocument? Load()=>stored;
  public void Save(Requests.RequestDocument document)=>stored=document;
 }
 sealed class PendingAdapter:Requests.IRequestAdapter {
  internal readonly TaskCompletionSource<Requests.DispatchOutcome> Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
  internal int Writes;
  public Task<Requests.DispatchOutcome> Dispatch(Requests.AnswerCommand _,CancellationToken token){Writes++;return Done.Task;}
 }
}
