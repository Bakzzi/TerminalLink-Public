namespace TerminalLink;

internal static class DesktopRecordLookupChecks {
 internal static void Run(Action<bool,string> check){
  check(CodexFeed.CanSkipPrefix("""{"timestamp":"t","ordinal":132,"type":"response_item","payload":{"type":"function_call_output","output":"partial"""u8)
   &&!CodexFeed.CanSkipPrefix("""{"timestamp":"t","ordinal":133,"type":"response_item","payload":{"type":"message","role":"assistant"}}"""u8)
   &&!CodexFeed.CanSkipPrefix("""{"ordinal":"unknown","type":"response_item","payload":{"type":"function_call_output"}}"""u8),
   "numbered tool output can be skipped while chat and unknown layouts keep the normal parser");
  var schedule=new SelectionReadSchedule();
  int signals=0;
  schedule.Begin(1);schedule.Begin(2);
  schedule.Watch(1,Task.CompletedTask,()=>true,()=>signals++);
  check(!schedule.End(1)&&schedule.Active(2)&&signals==0,"a late completion cannot unblock or overwrite another selected tab");
  schedule.Watch(2,Task.CompletedTask,()=>true,()=>signals++);
  check(signals==1&&schedule.End(2)&&!schedule.Active(2),"a frame already available at subscription immediately queues the current read");
  var first=new DesktopRecordLookup();var second=new DesktopRecordLookup();
  var slow=new TaskCompletionSource<DesktopRecordLookup.Result?>();var fast=new TaskCompletionSource<DesktopRecordLookup.Result?>();
  var other=new Conversation("other",[new("user","","Second tab question",1)],false);
  var waiting=first.Observe("owner/tab-a",_=>slow.Task,_=>true);
  second.Observe("owner/tab-b",_=>fast.Task,_=>true);
  fast.SetResult(new(other,false));
  var ready=second.Observe("owner/tab-b",_=>throw new InvalidOperationException("duplicate lookup"),_=>true);
  check(waiting.Loading&&ready.Record==other&&!ready.Loading&&!slow.Task.IsCompleted,"one tab can show its verified record while another lookup is still running");
  slow.SetResult(null);
  var failed=first.Observe("owner/tab-a",_=>throw new InvalidOperationException("duplicate lookup"),_=>true);
  check(failed.Record==null&&!failed.Loading,"an unsuccessful completed lookup is distinct from an in-flight lookup");
  var moved=second.Observe("new-owner/tab-b",_=>Task.FromResult<DesktopRecordLookup.Result?>(null),_=>true);
  check(moved.Record==null&&moved.Loading,"switching the verified owner immediately drops the old lookup result");
  first.Reset();
  var retried=first.Observe("owner/tab-a",_=>Task.FromResult<DesktopRecordLookup.Result?>(new(other,false)),_=>false);
  var rejected=first.Observe("owner/tab-a",_=>Task.FromResult<DesktopRecordLookup.Result?>(null),_=>false);
  check(retried.Loading&&rejected.Record==null&&rejected.Loading,"changed frame starts fresh evidence lookup without waiting through a stale negative result");
  CancellationToken obsolete=default;
  var pending=new TaskCompletionSource<DesktopRecordLookup.Result?>(TaskCreationOptions.RunContinuationsAsynchronously);
  first.Observe("owner/old",token=>{obsolete=token;return pending.Task;},_=>true);
  first.Observe("owner/new",_=>Task.FromResult<DesktopRecordLookup.Result?>(null),_=>true);
  check(obsolete.IsCancellationRequested,"superseded lookup cancels its wait before opening records");
  pending.SetCanceled();
  CheckRepeatedShortQuestion(check);
 }

 static void CheckRepeatedShortQuestion(Action<bool,string> check){
  const string question="네네";
  const string answer="자료에 표시된 모든 계산을 다시 확인했고 수정된 도면을 기준으로 치수와 간격을 처음부터 다시 맞춰서 결과를 저장했어.";
  const string collapsed="Additional material retained in the collapsed block.";
  var chat=new Conversation("current",[
   new("user","",question,1),new("assistant","final","이전 작업을 마쳤어.",2),
   new("user","",question,3),new("assistant","final",answer+"\n\n검토 문서도 함께 저장했어.",4)
  ],false);
  string[] lines=["› "+question,"• Ran synthetic preview","• "+answer,"","Worked for 1m","",
   "› Ask Codex to do anything","? for shortcuts"];
  var frame=new ConsoleFrame("fixture",string.Join("\n",lines),180,lines.Length,2,6,[]);
  var result=new DesktopRecordLookup.Result(chat,true);
  var candidates=new[]{new LocalDaemonFeed.Candidate("fixture",chat)};
  check(LocalDaemonFeed.Match(frame,candidates)==null&&result.Matches(frame),
   "a repeated two-character question and exact completed Korean answer identify the latest turn for display");
  string[] foldedLines=[lines[0],"  "+collapsed,"  + 2 lines (ctrl+t to expand)",..lines[1..]];
  var folded=frame with{text=string.Join("\n",foldedLines),rows=foldedLines.Length,cursorY=frame.cursorY+foldedLines.Length-lines.Length};
  check(result.Matches(folded),
   "a fold after an exact latest question cannot hide its verified completed conversation");
  var prefixOnly=chat with{messages=[chat.messages[^2] with{text=question+" "+collapsed+" More text."},chat.messages[^1]]};
  check(LocalDaemonFeed.Compatible(folded,prefixOnly)&&!LocalDaemonFeed.DesktopMatchesLatestTurn(folded,prefixOnly),
   "a folded question prefix cannot substitute for the exact latest question");
  var different=frame with{text=frame.text.Replace(answer,"다른 세션의 답변입니다.")};
  check(!result.Matches(different),"a completed answer from a different session cannot reuse cached display evidence");
  var newQuestion=chat with{messages=chat.messages.Append(new("user","","New question",5)).ToArray()};
  var lookup=new DesktopRecordLookup();
  lookup.Observe("owner/tab",_=>Task.FromResult<DesktopRecordLookup.Result?>(result),r=>r.Matches(frame));
  var changedWhileReading=lookup.Observe("owner/tab",_=>Task.FromResult<DesktopRecordLookup.Result?>(null),r=>r.Matches(different));
  check(changedWhileReading.Record==null,"completion evidence is rechecked when the viewport changes during the read");
  check(!LocalDaemonFeed.DesktopMatchesLatestTurn(frame,newQuestion),
   "an older answer cannot display a record with a newer pending turn");
  check(!LocalDaemonFeed.DesktopMatchesLatestTurn(frame with{text=frame.text.Replace("Worked for 1m","Working (1m • esc to interrupt)")},chat),
   "an unfinished turn cannot use completed display evidence");
  var competing=candidates[0] with{conversation=chat with{id="competing",messages=chat.messages[..^1]}};
  check(LocalDaemonFeed.DesktopInputEvidence(new("owner",[candidates[0],competing],true),frame,chat.id)==null,
   "short-question display evidence leaves ambiguous input rejected");
 }
}
