#if TESTING
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TerminalLink;

internal static class RecoveryChecks {
 internal static int Probe(string root,string request,string state){
  var receipts=new MessageReceipts(Path.Combine(root,"receipts"));
  if(receipts.Status("device-a",request)?.State!=state||receipts.Status("device-b",request)!=null)return 1;
  var repeated=receipts.Submit("device-a",request,"tab","body",()=>null,()=>throw new InvalidOperationException("duplicate native write")).GetAwaiter().GetResult();
  return repeated.State==state?0:1;
 }
 internal static bool RunProbe(params string[] args){
  var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
  foreach(string arg in args)start.ArgumentList.Add(arg);
  using var process=Process.Start(start)!;
  return process.WaitForExit(5000)&&process.ExitCode==0;
 }
 internal static void Run(Action<bool,string> check){
  BackgroundPolling(check);
  string root=Path.Combine(AppContext.BaseDirectory,"recovery-fixture-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  try{
   string path=Path.Combine(root,"record.jsonl");
   string Line(string value)=>JsonSerializer.Serialize(new{type="response_item",payload=new{type="message",role="user",content=new[]{new{type="input_text",text=value}}}},new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";
   const string header="{\"type\":\"session_meta\",\"payload\":{\"id\":\"fixture\"}}\n";
   File.WriteAllText(path,header+Line("한글 첫째"));
   var reader=new VerifiedRecordReader();var original=reader.Read(path)!;
   check(ReferenceEquals(original,reader.Read(path)),"unchanged rollout reuses its verified snapshot");
   long bytes=new FileInfo(path).Length;var write=File.GetLastWriteTimeUtc(path);
   File.WriteAllText(path,header+Line("한글 둘째"));File.SetLastWriteTimeUtc(path,write.AddSeconds(1));
   var updated=reader.Read(path)!;
   check(new FileInfo(path).Length==bytes&&updated.messages.Single().text=="한글 둘째","same-length Korean replacement invalidates the existing rollout cursor");
   byte[] partial=Encoding.UTF8.GetBytes(Line("새 문장"));int split=Array.FindIndex(partial,b=>b>127)+1;
   using(var append=new FileStream(path,FileMode.Append))append.Write(partial,0,split);
   check(ReferenceEquals(updated,reader.Read(path)),"a split UTF-8 JSONL row is not visible before its newline");
   using(var append=new FileStream(path,FileMode.Append))append.Write(partial,split,partial.Length-split);
   var complete=reader.Read(path)!;
   check(complete.messages.Length==2&&complete.messages[0].sequence==updated.messages[0].sequence&&complete.messages[1].text=="새 문장","resumed incremental read keeps prior rows and adds the completed row once");
   File.WriteAllText(path,header+Line("new"));
   check(reader.Read(path)!.messages.Single().text=="new","truncation starts a fresh parser");
   string newFile=Path.Combine(root,"replace.jsonl");File.WriteAllText(newFile,header+Line("two"));File.SetLastWriteTimeUtc(newFile,File.GetLastWriteTimeUtc(path));File.Move(newFile,path,true);
   check(reader.Read(path)!.messages.Single().text=="two","a replacement at the same name, length and mtime is detected");
   var concurrent=new VerifiedRecordReader();
   concurrent.AfterSample=()=>{using var writer=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete);writer.Write(Encoding.UTF8.GetBytes(Line("appended during scan")));};
   var prefix=concurrent.Read(path)!;
   check(prefix.messages.Select(m=>m.text).SequenceEqual(new[]{"two"}),"live append cannot invalidate or overrun the sampled original prefix");
   concurrent.AfterSample=null;
   check(concurrent.Read(path)!.messages.Select(m=>m.text).SequenceEqual(new[]{"two","appended during scan"}),"next poll reads the concurrent append exactly once");
   File.AppendAllText(path,Line("unpublished"));
   concurrent.AfterSample=()=>{
    using var writer=new FileStream(path,FileMode.Truncate,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete);
    writer.Write(Encoding.UTF8.GetBytes(header+Line("different record")));
   };
   bool changedDuringRead=false;
   try{concurrent.Read(path);}catch(IOException){changedDuringRead=true;}
   check(changedDuringRead&&concurrent.Snapshot!.messages.Length==2,"truncation during a scan never publishes the partial original");
   var noisy=new VerifiedRecordReader();
   string toolHeader="{\"type\":\"response_item\",\"payload\":{\"type\":\"function_call_output\",\"output\":\"";
   File.WriteAllText(path,header+Line("앞 질문")+toolHeader+new string('x',1024*1024));
   var beforeToolTail=noisy.Read(path)!;
   File.AppendAllText(path,new string('x',2*1024*1024)+"\"}}\n"+Line("뒤 질문"));
   var afterToolTail=noisy.Read(path)!;
   check(beforeToolTail.messages.Single().text=="앞 질문"&&afterToolTail.messages.Select(m=>m.text).SequenceEqual(["앞 질문","뒤 질문"]),"an oversized ignored tool line can cross buffers and polls without dropping surrounding messages");
   string alternate=JsonSerializer.Serialize(new{payload=new{role="user",content=new[]{new{type="input_text",text="legacy layout"}},type="message"},type="response_item"});
   File.AppendAllText(path,"{\"type\":\"response_item\",\"payload\":null}\n"+alternate+"\n");
   check(noisy.Read(path)!.messages.Last().text=="legacy layout","irrelevant payloads and older property ordering do not stop following original records");
   string Context(string model,string? effort=null)=>JsonSerializer.Serialize(new{type="turn_context",payload=new{model,effort}})+"\n";
   var modelReader=new VerifiedRecordReader();
   File.WriteAllText(path,header+Context("gpt-fixture","xhigh")+Line("model fixture message"));
   var firstModel=modelReader.Read(path)!;
   check(firstModel.model=="gpt-fixture"&&firstModel.messages.Length==1,"The verified reader retains the recorded model without adding a chat row");
   File.AppendAllText(path,Context("gpt-next","medium"));
   var nextModel=modelReader.Read(path)!;
   var pages=new ConversationPages();
   var initialWire=JsonSerializer.SerializeToElement(pages.Update(firstModel,true,null));
   var pagedDelta=JsonSerializer.SerializeToElement(pages.Update(nextModel,false,null));
   var legacyDelta=JsonSerializer.SerializeToElement(ConversationWire.Delta(firstModel,nextModel));
   check(ReferenceEquals(firstModel.messages,nextModel.messages)&&initialWire.Str("model")=="gpt-fixture"&&
    pagedDelta.Bool("delta")&&pagedDelta.Str("model")=="gpt-next"&&pagedDelta.GetProperty("messages").GetArrayLength()==0&&
    legacyDelta.Str("model")=="gpt-next","A model change updates the paged and legacy transcript metadata without copying the message array");
   check(initialWire.Str("reasoningEffort")=="xhigh"&&pagedDelta.Str("reasoningEffort")=="medium"&&legacyDelta.Str("reasoningEffort")=="medium",
    "Model and reasoning effort travel together on the initial page and both delta paths");
   File.AppendAllText(path,Context("gpt-next","ultra"));
   var changedEffort=modelReader.Read(path)!;
   var effortDelta=JsonSerializer.SerializeToElement(pages.Update(changedEffort,false,null));
   check(ReferenceEquals(nextModel.messages,changedEffort.messages)&&effortDelta.Str("reasoningEffort")=="ultra"&&
    effortDelta.Str("historyRevision")==pagedDelta.Str("historyRevision")&&effortDelta.GetProperty("messages").GetArrayLength()==0,
    "Effort alone updates the label without reloading history");
   File.AppendAllText(path,Context("gpt-next"));
   check(modelReader.Read(path)! is {model:"gpt-next",reasoningEffort:""},"A turn without effort clears only the previous level");
   File.AppendAllText(path,Context("gpt-next","high\nunrelated"));
   check(modelReader.Read(path)!.reasoningEffort=="","Unrecognized effort is not forwarded");
   File.AppendAllText(path,Context("not a model","high"));
   check(modelReader.Read(path)! is {model:"",reasoningEffort:""},"Unrecognized model metadata clears the whole label");
   File.WriteAllText(path,header+Line("new record without a model"));
   check(modelReader.Read(path)!.model.Length==0,"A fresh record cannot inherit another model");
   string openedId=Guid.NewGuid().ToString("D"),healthyId=Guid.NewGuid().ToString("D"),brokenId=Guid.NewGuid().ToString("D");
   string Rollout(string id)=>Path.Combine(root,"rollout-fixture-"+id+".jsonl");
   string Metadata(string id)=>JsonSerializer.Serialize(new{type="session_meta",payload=new{id,source="cli"}})+"\n";
   File.WriteAllText(Rollout(openedId),Metadata(openedId));
   File.WriteAllText(Rollout(brokenId),"{\"type\":\"session_meta\",\"payload\":null}\n");
   const string later="The following original message still belongs to the correctly selected terminal.";
   const string malformed="<send_user_message_question_reply>[null]</send_user_message_question_reply>";
   string healthy=Rollout(healthyId);File.WriteAllText(healthy,Metadata(healthyId)+Line(malformed)+Line(later));
   var owned=LocalDaemonFeed.ReadOwnedRecords([Rollout(openedId),Rollout(brokenId),healthy],[openedId,brokenId,healthyId],
     p=>p==Rollout(openedId)?throw new IOException("synthetic file rotation between metadata and record read"):new VerifiedRecordReader().Read(p),out int unavailable);
    check(owned.Length==1&&unavailable==2&&owned[0].path==healthy&&owned[0].conversation.messages.Length==2,"Rotating and malformed rollouts keep verified originals but make the catalog incomplete");
   var focused=new ConsoleFrame("fixture | shell","› "+later+"\n• Confirmed.\n› Ask Codex to do anything\n  GPT-test high · ~ · fixture · 100K window",120,4,2,2,[]);
   var chat=owned[0].conversation;
   check(!LocalDaemonFeed.FocusEvidence(focused with{text=focused.text+"\n  Side from main thread"},chat,"fixture"),
    "A side thread cannot display the parent's focused original even with its footer and last question");
   check(LocalDaemonFeed.FocusEvidence(focused,chat,"fixture")&&
    !LocalDaemonFeed.FocusEvidence(focused with{complete=false},chat,"fixture")&&
    !LocalDaemonFeed.FocusEvidence(focused with{text=focused.text.Replace(later,"Unrelated question")},chat,"fixture")&&
    !LocalDaemonFeed.FocusEvidence(focused,chat,"other")&&
    !LocalDaemonFeed.FocusEvidence(focused with{cursorY=0},chat,"fixture"),
    "Focused display requires complete native footer and exact submitted last question, never a draft or conflicting original");
   var shortUser=new ConversationMessage("user","","ㅇㅇ",1);
   string conclusion=string.Concat(Enumerable.Repeat("한글 본문과 숫자 941을 포함하는 긴 최종 답변입니다. ",8));
   var finished=chat with{messages=[shortUser,new("assistant","final",conclusion,2)]};
   var same=new LocalDaemonFeed.Candidate("first",finished);
   var collision=new LocalDaemonFeed.Candidate("other",finished with{id=openedId});
   var titles=new Dictionary<string,string>{{healthyId,"fixture"},{openedId,"other"}};
   foreach(string suffix in new[]{"","  ↳ Recap: a status summary\n          across multiple rows\n"}){
    string top="› ㅇㅇ\n    + 61 lines (ctrl+t to expand)\n• Ran fixture\n  └ output\n• "+conclusion+"\n  Worked for 21s\n"+suffix;
    var pinned=focused with{text=top+"› Ask Codex to do anything\n  GPT-test high · ~ · fixture · 100K window",cursorY=top.Count(c=>c=='\n')};
    check(LocalDaemonFeed.IndexedTurn(pinned,[same],titles)==finished&&
     LocalDaemonFeed.IndexedTurn(pinned,[same,collision],titles)==null&&
     LocalDaemonFeed.IndexedTurn(pinned,[same],new Dictionary<string,string>{{healthyId,"fixture"},{openedId,"fixture"}})==null&&
     LocalDaemonFeed.IndexedTurn(pinned with{text=pinned.text.Replace("Worked for 21s","Working")},[same],titles)==null&&
     LocalDaemonFeed.IndexedTurn(pinned with{text=pinned.text.Replace("941","944")},[same],titles)==null&&
     LocalDaemonFeed.IndexedTurn(pinned with{text=pinned.text.Replace("ㅇㅇ","아님")},[same],titles)==null&&
     LocalDaemonFeed.IndexedTurn(pinned with{text=pinned.text.Replace("Worked for 21s","Worked for 21s\n› Other"),cursorY=pinned.cursorY+1},[same],titles)==null,
     "Folded tool output after a short pinned user turn requires unique title, exact user and completed answer. Recap="+(suffix.Length>0));
   }
   var working=focused with{text="› "+later+"\n    + 3 lines (ctrl+t to expand)\n◦ Working (4s • esc to interrupt)\n› Ask Codex to do anything\n  GPT-test high · ~ · fixture · 100K window",cursorY=3};
   check(LocalDaemonFeed.IndexedTurn(working,owned,titles)==chat&&
    LocalDaemonFeed.IndexedTurn(working,[owned[0],new("duplicate",chat with{id=openedId})],titles)==null,
    "Busy pinned questions must be distinctive, complete and unambiguous");
   var controls=new HashSet<string>(StringComparer.OrdinalIgnoreCase){healthyId};
   var grouped=new Dictionary<Guid,string[]>{{Guid.Parse(healthyId),[healthy]}};
   for(int i=0;i<45;i++){
    var paths=LocalDaemonFeed.PublishedPaths(new([healthy],grouped,true),controls,out var waiting);
    check(paths.SequenceEqual([healthy])&&waiting.Count==i,"Cold discovery keeps one published thread with "+i+" unrelated unused writer locks");
    controls.Add(Guid.NewGuid().ToString("D"));
   }
   grouped[Guid.Parse(openedId)]=[Rollout(openedId)];
   controls.Add(openedId);
   check(LocalDaemonFeed.PublishedPaths(new([healthy,Rollout(openedId)],grouped,true),controls,out var remaining).Length==2&&remaining.Count==45,
    "First turn on a previously blank console joins the next catalog");
   var owners=RecordOwnership.Owned(["known","fallback","closed","failed"],-7,
    p=>p=="known"?[-7]:p=="closed"?[]:null,p=>p=="fallback"?[-7]:null);
   check(!owners.Complete&&owners.Paths.SequenceEqual(["known","fallback"]),"Uncertain file ownership stays incomplete and never grants a match");
   foreach(int scenario in new[]{0,1,2}){
    string store=Path.Combine(root,"uploads"+scenario);
    using var images=new ImageUploads(store);using var files=new FileUploads(store);
    string image=Guid.NewGuid().ToString("D"),file=Guid.NewGuid().ToString("D"),sha256=new('0',64);
    images.Process(JsonSerializer.SerializeToElement(new{op="imageBegin",image,size=8,sha256}));
    files.Process(JsonSerializer.SerializeToElement(new{op="fileBegin",file,name="test.txt",size=8,sha256}));
    var batchUpload=JsonSerializer.SerializeToElement(new{images=new[]{image},files=new[]{file}});
    images.Retain(batchUpload);files.Retain(batchUpload);
    if(scenario==2){images.Retain(batchUpload);files.Retain(batchUpload);}
    images.Complete(batchUpload,scenario!=1);files.Complete(batchUpload,scenario!=1);
    check(Directory.GetFiles(store,"*",SearchOption.AllDirectories).Length==(scenario==0?0:2),
     "Discard only provably unused local staging copies, preserve accepted or uncertain writes "+scenario);
   }
   string screen="› "+later+"\n• Confirmed.\n› Ask Codex to do anything\n? for shortcuts";
   var frame=new ConsoleFrame("fixture",screen,100,4,2,2,[]);
   check(LocalDaemonFeed.Match(frame,owned)?.id==healthyId&&LocalDaemonFeed.UserForms(malformed).SequenceEqual([LocalDaemonFeed.Normal(malformed)]),
    "Malformed answer wrappers stay plain and cannot interrupt subsequent original matching");
   var clipped=frame with{complete=false};
   check(LocalDaemonFeed.Match(clipped,owned)==null&&LocalDaemonFeed.Compatible(clipped,owned[0].conversation),
    "A partial viewport can corroborate a known original but cannot create a new binding");
   string req=Guid.NewGuid().ToString("D");var receipts=new MessageReceipts(Path.Combine(root,"receipts"));int writes=0;
   var wait=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   var send=receipts.Submit("device-a",req,"tab","body",()=>null,()=>{writes++;return wait.Task;});
   var restarted=new MessageReceipts(Path.Combine(root,"receipts"));
   check(RunProbe("--message-receipt-fixture",root,req,"unknown"),"a fresh process reads the in-flight receipt only for the originating device and does not write again");
   var duplicate=restarted.Submit("device-a",req,"tab","body",()=>null,()=>{writes++;return Task.FromResult(true);}).GetAwaiter().GetResult();
   check(duplicate.State=="unknown"&&writes==1,"retry with the same request cannot start a second native write");
   wait.SetResult(true);check(send.GetAwaiter().GetResult().State=="delivered"&&restarted.Status("device-a",req)?.State=="delivered"&&writes==1,"a lost acknowledgement is recovered from the durable completed receipt");
   check(RunProbe("--message-receipt-fixture",root,req,"delivered"),"a fresh process recovers completed delivery without a second write");
   var conflict=restarted.Submit("device-a",req,"tab","changed",()=>null,()=>{writes++;return Task.FromResult(true);}).GetAwaiter().GetResult();
   check(conflict.State=="conflict"&&writes==1,"reusing an ID for changed text is rejected");
   var intentional=restarted.Submit("device-a",Guid.NewGuid().ToString("D"),"tab","body",()=>null,()=>{writes++;return Task.FromResult(true);}).GetAwaiter().GetResult();
   check(intentional.State=="delivered"&&writes==2,"a new ID can deliberately submit identical text");
   string failed=Guid.NewGuid().ToString("D");
   var uncertain=restarted.Submit("device-a",failed,"tab","body",()=>null,()=>throw new IOException("fixture after paste")).GetAwaiter().GetResult();
   check(uncertain.State=="unknown"&&receipts.Status("device-a",failed)?.State=="unknown","failure between native text and Enter stays unknown");
  }finally{Directory.Delete(root,true);}
 }
 static void BackgroundPolling(Action<bool,string> check){
  check(CodexFeed.CanSkipPrefix("""{"timestamp":"t","ordinal":132,"type":"response_item","payload":{"type":"function_call_output","output":"partial"""u8)
   &&!CodexFeed.CanSkipPrefix("""{"timestamp":"t","ordinal":133,"type":"response_item","payload":{"type":"message","role":"assistant"}}"""u8)
   &&!CodexFeed.CanSkipPrefix("""{"ordinal":"unknown","type":"response_item","payload":{"type":"function_call_output"}}"""u8),
   "numbered tool output can be skipped while chat and unknown layouts keep the normal parser");
  var pulse=new SelectionPulse();
  pulse.Wake();pulse.Wake();
  check(pulse.Wait(0,CancellationToken.None).GetAwaiter().GetResult()&&!pulse.Wait(0,CancellationToken.None).GetAwaiter().GetResult(),
   "ready signals coalesce and an early signal survives until the next poll");
  var selectedView=new EventHub.Terminal(new(new(0,0,"demo","WindowsTerminal"),1,1,"demo"));
  int notifications=0;selectedView.ViewChanged+=()=>notifications++;
  selectedView.PublishView(-1,null);
  check(notifications==0&&selectedView.CurrentView==null,"an expired selection cannot publish a late result");
  var original=new Conversation("fixture",[],false);
  selectedView.PublishView(0,original);selectedView.PublishView(0,original);
  check(notifications==1&&ReferenceEquals(selectedView.CurrentView?.Original,original),"the first verified view wakes the sender once even on repeated polls");
  var compact=new ConsoleFrame("fixture","previous live frame",80,25,2,2,[],complete:false);
  var latest=compact with{text="newer selected frame"};
  var full=compact with{text="captured previous full frame",complete=true};
  check(ReferenceEquals(EventHub.PreferSample(latest,compact,full,true),latest),
   "a full background result cannot replace a selected frame that changed after its request");
  check(ReferenceEquals(EventHub.PreferSample(compact,compact,full,true),full)&&ReferenceEquals(EventHub.PreferSample(latest,latest,null,true),latest),
   "full background evidence expands an unchanged live frame and leaves it intact when sampling fails");
  var cadence=new EventHub.PollCadence();int samples=0,reads=0;
  for(long now=0;now<30000;now+=500){
   if(!cadence.NativeDue(now,0,false))continue;
   cadence.Sampled(now,false,true);samples++;
   if(cadence.EvidenceDue(now,0,false,false)){cadence.Observed(now,0,false,false);reads++;}
  }
  check(samples==8&&reads==4,"30 seconds of unchanged idle work uses 8 native samples and 4 evidence passes rather than 30 of each");
  check(cadence.NativeDue(30500,1,false)&&cadence.EvidenceDue(30500,1,false,false),
   "a changed original has priority before the next idle sample or evidence deadline");
 }
}
#endif
