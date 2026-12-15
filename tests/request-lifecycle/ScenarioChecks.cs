using TerminalLink.Requests;

static class ScenarioChecks {
 internal static async Task Run(Action<bool,string> check) {
  await MissingSibling(check);
  for(int seed=0;seed<32;seed++) {
   var journal=new MemoryJournal();var manager=new RequestCoordinator(journal);
   RequestDefinition Make(string instance,string item)=>new(new(instance,"thread","turn",item),"userInput",[new("q","Identical question",[new("Yes","")],true)]);
   var first=Make("a","one");var second=Make("a","two");var other=Make("b","one");
   manager.BeginSource("a","epoch");manager.BeginSource("b","epoch");
   manager.Observe("a","epoch",0,true,[first,second]);manager.Observe("b","epoch",0,true,[other]);
   long sequence=0;var random=new Random(seed);
   for(int n=0;n<12;n++) {
    manager.MarkConnection("a",ConnectionState.Stale,"simulated-network-change");
    check(manager.Snapshot("a").Requests.Count(r=>r.Life==LifeState.Open)==2,"network-loss-keeps-both-questions");
    if(random.Next(2)==0)manager.Observe("a","epoch",sequence+2,false,[]);
    manager.Observe("a","epoch",++sequence,true,[first,second]);
    check(manager.Snapshot("b").Requests.Single().Connection==ConnectionState.Fresh,"another-tab-stays-fresh");
   }
   var view=manager.Snapshot("a").Requests.First();var command=new AnswerCommand(Guid.NewGuid().ToString("D"),view.Definition.Key,view.Revision,new(){["q"]=["Yes"]});
   var adapter=new Adapter();var task=manager.Submit(command,adapter,default);await adapter.Started.Task;
   manager.ConfirmAnswers(command.SubmissionId,command.Answers);
   adapter.Finish.SetResult(seed%2==0?DispatchOutcome.RejectedBeforeWrite:DispatchOutcome.SentUnconfirmed);await task;
   check(manager.Status(command.SubmissionId)!.Delivery==DeliveryState.Accepted,"provider-receipt-wins-late-transport-result");
   manager.Observe("a","epoch",++sequence,false,[first]);
   check(manager.Snapshot("a").Requests.Single(r=>r.Definition.Key==first.Key).Life==LifeState.Resolved,"replayed-open-cannot-reignite-answered-request");
   check(manager.Snapshot("a").Requests.Single(r=>r.Definition.Key==second.Key).Life==LifeState.Open&&manager.Snapshot("b").Requests.Single().Life==LifeState.Open,"answer-leaves-sibling-and-other-tab-open");
   var restored=new RequestCoordinator(journal);await restored.Submit(command,adapter,default);
   check(adapter.Writes==1,"restart-status-recovery-does-not-repeat-input");
  }
 }
 static async Task MissingSibling(Action<bool,string> check) {
  RequestDefinition Question(int i)=>new(new("tab","thread","turn","batch:"+i),"userInput",
   [new("batch:"+i,"Question "+i,[new("One",""),new("Two","")],true)]);
  var first=Question(0);var second=Question(1);var third=Question(2);
  foreach(var gap in new[]{"empty","old","partial","other","normal","restart","in-flight"}) {
   var journal=new MemoryJournal();var manager=new RequestCoordinator(journal);
   long sequence=0;
   void Poll(RequestDefinition[] list,bool full=true,string thread="thread")=>
    check(manager.Observe("tab","epoch",sequence++,full,list,snapshotThread:thread),"observe-"+gap);
   manager.BeginSource("tab","epoch");Poll([first,second,third]);
   AnswerCommand Click(RequestDefinition q,string answer)=>new(Guid.NewGuid().ToString(),q.Key,
    manager.Snapshot("tab").Requests.Single(r=>r.Definition.Key==q.Key).Revision,new(){[q.Key.Item]=[answer]});
   var initial=new Adapter();initial.Finish.SetResult(DispatchOutcome.Accepted);
   await manager.Submit(Click(first,"One"),initial,default);
   if(gap=="old")Poll([first]);
   if(gap=="empty"||gap=="restart")Poll([]);
   if(gap=="partial")Poll([],false);
   if(gap=="other")Poll([],true,"unrelated");
   if(gap=="restart")manager=new(journal);
   Poll([second,third]);
   var answer=Click(second,"직접 입력");
   if(gap=="in-flight")Poll([]);
   var sink=new Adapter();sink.Finish.SetResult(DispatchOutcome.SentUnconfirmed);
   async Task Block(AnswerCommand command,RequestDefinition? proof) {
    bool blocked=false;
    try{await manager.Submit(command,sink,default,nativePending:proof);}catch(InvalidOperationException){blocked=true;}
    check(blocked&&sink.Writes==0,"no unverified dispatch-"+gap);
   }
   if(gap is "empty" or "old" or "restart" or "in-flight") {
    await Block(answer,null);
    await Block(answer,second with{Key=second.Key with{Turn="another"}});
    await Block(answer,second with{Key=second.Key with{Thread="another"}});
    await Block(answer,second with{Key=second.Key with{Instance="other"}});
    await Block(answer,third);
    await Block(answer,second with{Questions=[second.Questions[0] with{Options=[new("Changed","")]}]});
    manager.MarkConnection("tab",ConnectionState.Stale,"lost");
    await Block(answer,second);
    Poll([second,third]);
   }
   var pending=await manager.Submit(answer,sink,default,"desktop",42,second);
   check(pending.Delivery==DeliveryState.SentUnconfirmed&&sink.Writes==1,"single click reaches sibling-"+gap);
   manager=new(journal);Poll([first,second,third]);
   await manager.Submit(answer,sink,default,"desktop",42,second);
   bool duplicate=false;
   try{await manager.Submit(Click(second,"One"),sink,default,"phone",42,second);}catch(InvalidOperationException){duplicate=true;}
   check(duplicate&&sink.Writes==1&&manager.ConfirmAnswers(answer.SubmissionId,answer.Answers),"uncertain delivery never resends-"+gap);
   check(manager.Observe("tab","epoch",sequence++,true,[],resolved:[second.Key],withdrawn:[third.Key]),"definitive close");
   Poll([first,second,third]);sink=new Adapter();sink.Finish.SetResult(DispatchOutcome.Accepted);
   foreach(var q in new[]{first,second,third})await Block(Click(q,"One"),q);
  }
 }
}
