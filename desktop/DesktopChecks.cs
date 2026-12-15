using System.Diagnostics;
using System.Text.Json;
namespace TerminalLink;
internal static class DesktopChecks {
 sealed class FixtureWindow : System.Windows.Forms.Form {protected override bool ShowWithoutActivation=>true;}
 sealed class FakeConnection : IDisposable {internal int Disposals;public void Dispose()=>Disposals++;}
 static void CheckMessageSuffix(ConsoleTarget target,ConsoleFrame frame,Action<bool,string> check){
  const int count=6000;
  var feed=new CodexFeed();
  void Add(string text)=>feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{
   type="response_item",payload=new{type="message",role="assistant",phase="final",content=new[]{new{type="output_text",text}}}}));
  for(int i=0;i<count;i++)Add("Synthetic reply "+i);
  feed.Publish();
  var original=feed.Snapshot! with{id="suffix"};
  var tab=new DesktopTab(target);tab.Accept(frame,original);
  var first=tab.Messages[0];var last=tab.Messages[^1];
  Add("Appended after a long history");feed.Publish();
  var extended=feed.Snapshot! with{id=original.id};
  tab.Accept(frame,extended);
  check(tab.Messages.Count==count+1&&tab.LastMessageWork==(1,0,1)&&ReferenceEquals(first,tab.Messages[0])&&ReferenceEquals(last,tab.Messages[count-1]),
   "6000 existing records: one appended record projects and creates one row with zero old-row comparisons");
  feed.Publish();tab.Accept(frame,feed.Snapshot! with{id=original.id});
  check(ReferenceEquals(feed.Snapshot!.messages,extended.messages)&&tab.LastMessageWork==(0,0,0),"request or quota snapshots with unchanged messages do not reproject history");
  var corrected=extended.messages.ToArray();int middle=count/2;
  corrected[middle]=corrected[middle] with{text="Corrected in the middle"};
  tab.Accept(frame,extended with{messages=corrected});
  check(tab.Messages.Count==count+1&&tab.Messages[middle].Text=="Corrected in the middle"&&tab.Messages[^1].Text=="Appended after a long history"&&
   tab.LastMessageWork.projected==count+1&&ReferenceEquals(first,tab.Messages[0]),"a middle correction falls back to complete reconciliation without hiding later records");
  tab.Accept(frame,extended with{messages=extended.messages[..^3]});
  check(tab.Messages.Count==count-2&&tab.Messages[^1].Sequence==count-2,"an untrusted smaller snapshot removes stale rows");
 }
 static void CheckContextDisplay(ConsoleTarget target,ConsoleFrame frame,Action<bool,string> check){
  const string goal="<codex_internal_context source=\"goal\">\nInternal fixture\n</codex_internal_context>";
  string quoted="이 내용을 확인해 줘.\n\n"+goal;
  string fenced="```xml\n"+goal+"\n```";
  string incomplete=goal[..goal.LastIndexOf('\n')];
  string unknown=goal.Replace("source=\"goal\"","source=\"example\"");
  ConversationMessage[] messages=[new("user","","실제 질문",1),new("user","",goal,2),
   new("user","",goal.Replace("source=\"goal\"","source=\"user_goal\"").Replace("\n","\r\n"),3),
   new("user","",goal.Replace("source=\"goal\"","source=\"daemon_recovery\""),4),
   new("user","",quoted,5),new("user","",fenced,6),new("user","",incomplete,7),new("user","",unknown,8),
   new("assistant","final",goal,9)];
  var original=new Conversation("context-display",messages,false,new[]{new QueuedQuestion("pending","Question",["Continue"])});
  var tab=new DesktopTab(target);tab.Accept(frame,original);
  check(tab.Messages.Select(row=>row.Sequence).SequenceEqual(new long[]{1,5,6,7,8,9}),
   "only complete injected context messages are omitted from Desktop chat");
  check(tab.Messages.Select(row=>row.Text).SequenceEqual(new[]{"실제 질문",quoted,fenced,incomplete,unknown,goal}),
   "ordinary messages, quoted examples, malformed tags and assistant text remain intact");
  check(ReferenceEquals(tab.Original,original)&&original.messages.Length==9&&tab.Request?.id=="pending",
   "the display filter preserves original records and pending request state");
  tab.ConfirmSent(original.id,9,goal,Array.Empty<string>());
  check(tab.Messages[^1].PendingReceipt&&tab.Messages[^1].Text==goal,"a literal envelope explicitly sent by the user appears immediately");
  tab.Accept(frame,original with{messages=messages.Append(new("user","",goal,10)).ToArray()});
  check(tab.Messages[^1].Sequence==10&&!tab.Messages[^1].PendingReceipt&&tab.Messages[^1].Text==goal,
   "an explicitly submitted literal envelope remains visible after the original confirms it");
 }
 static void CheckCommandDisplay(ConsoleTarget target,ConsoleFrame frame,Action<bool,string> check){
  var tab=new DesktopTab(target);
  var original=new Conversation("commands",[new("user",""," /model ",1),new("assistant","final","/model",2),
   new("user","","/model 어떻게 써?",3),new("user","","/tmp/config",4),new("user","","/model gpt-fixture xhigh",5),
   new("user","","model",6),new("user","","/model\nexample",7),new("user","","/status",8)],false,
   [new("active","Question",["Continue"])],source:"remote");
  tab.Accept(frame,original);
  check(tab.Messages.Select(m=>m.Sequence).SequenceEqual(new long[]{2,3,4,6,7})&&tab.Messages[0].Text=="/model"&&
    ReferenceEquals(tab.Original,original)&&tab.Original.messages.Length==8&&tab.Request?.id=="active",
    "Standalone commands hide only in chat, preserving paths, command examples, replies, record identity and requests");
  var rows=tab.Messages.ToArray();
  tab.ConfirmSent(original.id,8,"/model",[]);
  tab.Accept(frame,original with{messages=[..original.messages,new("user","","/fast on",9)]});
  check(tab.Messages.SequenceEqual(rows),"Neither a command receipt nor an appended command replaces existing chat rows");
  tab.ConfirmSent(original.id,9,"/model",["example.png"]);
  check(tab.Messages[^1].Text.Contains("example.png"),"A file caption that resembles a command remains visible");
  var fresh=new DesktopTab(target){NewIdentity="fixture"};fresh.ConfirmStart("/resume");
  check(fresh.Messages.Count==0&&!fresh.AwaitingFirstRecord,"A first command is not a pending first chat message");
 }
 internal static void Run(){
  File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"desktop-checks.txt"),"RUNNING");
  var passed=new List<string>();
  void Pump(Task task){long until=Environment.TickCount64+10000;while(!task.IsCompleted&&Environment.TickCount64<until){System.Windows.Forms.Application.DoEvents();Thread.Sleep(10);}task.WaitAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();}
  void Check(bool ok,string name){if(!ok)throw new Exception(name);passed.Add(name);}
  try{
   string fixtureRoot=Path.Combine(Path.GetTempPath(),"TerminalLink-clear-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixtureRoot);
   try{
    string originalFile=Path.Combine(fixtureRoot,"original.txt");File.WriteAllText(originalFile,"fixture");var box=new SharedFiles(Path.Combine(fixtureRoot,"box"));
    var firstFile=box.Publish(originalFile);var laterFile=box.Publish(originalFile);
    using(var locked=new FileStream(Path.Combine(fixtureRoot,"box",laterFile.id,"metadata.json"),FileMode.Open,FileAccess.Read,FileShare.None)){
     box.Cleanup();
     Check(File.Exists(box.Data(laterFile.id)),"Desktop file box preserves data when its manifest cannot be read");
    }
    Check(box.Find(laterFile.id)==laterFile,"Desktop relists the original publication after unlocking the manifest");
    string download=Path.Combine(fixtureRoot,"saved.txt");File.WriteAllText(download,"keep this existing file");
    bool rejected=false;
    try{using var input=new MemoryStream("altered"u8.ToArray());FileBoxDownload.SaveVerified(input,firstFile,download);}
    catch(IOException){rejected=true;}
    bool NoDownloadStaging()=>!Directory.EnumerateFiles(fixtureRoot,".terminallink-*.part").Any();
    Check(rejected&&File.ReadAllText(download)=="keep this existing file"&&NoDownloadStaging(),"wrong download digest preserves the selected file and removes staging");
    rejected=false;
    try{
     using var input=new MemoryStream("fixture"u8.ToArray());
     FileBoxDownload.SaveVerified(input,firstFile,download,(output,chunk)=>{output.Write(chunk.Span[..1]);throw new IOException("fixture disk write failure");});
    }catch(IOException){rejected=true;}
    Check(rejected&&File.ReadAllText(download)=="keep this existing file"&&NoDownloadStaging(),"partial staging write failure preserves the selected file and removes staging");
    FileBoxDownload.Save(box,firstFile,download);
    Check(File.ReadAllText(download)=="fixture"&&NoDownloadStaging(),"complete verified download atomically replaces the selected file without leaving staging");
    var receipts=new ReceivedFiles(fixtureRoot);
    Check(receipts.Remember(firstFile,download)&&new ReceivedFiles(fixtureRoot).Find(firstFile)==download&&receipts.Find(laterFile)==null,"received copy persists by publication identity, never by name or content alone");
    Check(receipts.Find(firstFile with{expires=0})==null&&receipts.Find(firstFile with{size=0})==null,"expired or changed file metadata cannot open a stale copy");
    Check(FileBoxDownload.DirectOpen("test.PDF")&&!FileBoxDownload.DirectOpen("test.pdf.exe")&&!FileBoxDownload.DirectOpen("file.lnk"),"shared programs and shortcuts are revealed instead of launched");
    Check(receipts.Remember(laterFile,download)&&receipts.Find(firstFile)==null&&receipts.Find(laterFile)==download,"reusing the same destination transfers ownership of the row even when bytes and timestamps match");
    File.AppendAllText(download," changed");
    Check(receipts.Find(laterFile)==null,"replaced local content is no longer offered as an original download");
    var clearResult=FileBoxClear.Remove(box,new[]{firstFile});
    Check(clearResult.removed==1&&clearResult.failed==0&&box.Find(firstFile.id)==null&&box.Find(laterFile.id)!=null&&File.ReadAllText(originalFile)=="fixture","file box clear removes the selected copy and preserves later uploads and originals");
    var missing=FileBoxClear.Remove(box,new[]{firstFile});Check(missing.failed==1&&box.Find(laterFile.id)!=null,"file box clear reports changed entries without deleting others");
   }finally{Directory.Delete(fixtureRoot,true);}
   SentEchoChecks.Run(Check);
   StateScenarioChecks.Run(Check);
   ActivityChecks.Run(Check);
   AttachmentChecks.Run(Check);
   CodexControlChecks.Run(Check);
   AttachmentTransferChecks.Run(Check);
   ReplyLatencyChecks.Run(Check);
   DesktopRecordLookupChecks.Run(Check);
   ActiveViewportChecks.Run(Check);
   FolderPublicationChecks.Run(Check);
   RequestChecks.Run(Check);
   InputEvidenceChecks.Run(Check);
   NativeMessageChecks.Run(Check);
   Check(DesktopPollCadence.Next(250,250,2000,false)==500&&DesktopPollCadence.Next(2000,250,2000,false)==2000&&
    DesktopPollCadence.Next(2000,250,2000,true)==250,"idle native capture backs off to a bounded interval and active changes reset its cadence");
   Check(DesktopPollCadence.Selected(TimeSpan.FromSeconds(3),true,false).TotalMilliseconds==500&&
    DesktopPollCadence.Selected(TimeSpan.FromSeconds(2),false,false).TotalMilliseconds==3000&&
    DesktopPollCadence.Selected(TimeSpan.FromSeconds(3),false,true).TotalMilliseconds==2000,
    "selected original activity wakes immediately while idle foreground and background polls are bounded");
   Check(DesktopPollCadence.Background(TimeSpan.FromSeconds(1),false).TotalMilliseconds==2000&&
    DesktopPollCadence.Background(TimeSpan.FromSeconds(2),true).TotalMilliseconds==1000,
    "background unread work keeps one-second active checks and at most two seconds between idle checks");
   NativeComposerChecks.Run(Check);
   StartInputChecks.Run(Check);
   var target=new ConsoleTarget(new(0,0,"fixture","WindowsTerminal"),1,1,"fixture");var tab=new DesktopTab(target);
   var frame=new ConsoleFrame("fixture","",80,25,0,0,Array.Empty<int>());
   CheckMessageSuffix(target,frame,Check);
   var messages=Enumerable.Range(1,2100).Select(i=>new ConversationMessage(i%2==1?"user":"assistant",i%2==1?"":"final","Message "+i,i)).ToArray();
   var first=new Conversation("fixture",messages,false,new[]{new QueuedQuestion("q1","Question",new[]{"One","Two"})});tab.Accept(frame,first);
   Check(tab.Messages.Count==2100,"all original messages retained without a history cap");var original=tab.Messages[0];var tail=tab.Messages[^1];
   tab.Accept(frame,first with{messages=messages.Append(new("assistant","commentary","progress",2101)).ToArray()});
   Check(tab.Messages.Count==2101&&tab.Messages[^1].Speaker=="Codex · 진행중"&&ReferenceEquals(original,tab.Messages[0])&&ReferenceEquals(tail,tab.Messages[2099]),"progress is appended immediately without rebuilding completed rows");
   tab.Accept(frame,new("unavailable",Array.Empty<ConversationMessage>(),false,source:"unavailable",readState:"failed"));
   Check(!tab.Ready&&tab.Messages.Count==2101&&tab.Original?.requests?.Length==1,"temporary read failure keeps content and request but blocks sending");
   tab.Accept(frame,new("different",new[]{new ConversationMessage("user","","New thread",1)},false));
   Check(tab.Messages.Count==1&&tab.Messages[0].Text=="New thread","confirmed thread switch separates history");
   var cleaned=new ChatRow(new("assistant","final","Done<oai-mem-citation><citation_entries>fixture</citation_entries></oai-mem-citation>",1));
   Check(cleaned.Text=="Done","display strips internal citation metadata");
   CheckContextDisplay(target,frame,Check);
   CheckCommandDisplay(target,frame,Check);
   // Local records and SSH records share this parser. Publish each arrival before
   // any final reply exists, rather than feeding a pre-completed conversation.
   foreach(string source in new[]{"record","remote"}){
    var feed=new CodexFeed();var streamed=new DesktopTab(target);
    void Arrive(string role,string phase,string text){
     feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(new{type="response_item",payload=new{type="message",role,phase,content=new[]{new{type="output_text",text}}}}));feed.Publish();
     streamed.Accept(frame,feed.Snapshot! with{id="stream-fixture",source=source});
    }
    Arrive("user","","Question");Arrive("assistant","commentary","First progress");var progress=streamed.Messages.LastOrDefault();
    Check(streamed.Messages.Count==2&&progress?.Text=="First progress"&&progress.Speaker=="Codex · 진행중",source+" progress visible before a final reply exists");
    Arrive("assistant","analysis","Private reasoning");Arrive("tool","","Tool output");Arrive("assistant","commentary","Second progress");
    Check(streamed.Messages.Count==3&&streamed.Messages[^1].Text=="Second progress"&&ReferenceEquals(progress,streamed.Messages[1]),source+" later progress appends in order without exposing analysis or tools");
    Arrive("assistant","final_answer","Finished");
    Check(streamed.Messages.Count==4&&streamed.Messages[^1].Speaker=="Codex"&&ReferenceEquals(progress,streamed.Messages[1]),source+" final reply appends separately without relabeling progress");
   }
   string draft="",sent="";int enter=0;
   var snapshot=new Conversation("input-fixture",new[]{new ConversationMessage("user","","Working question",1)},false);
   ConsoleFrame Read()=>new("fixture","› "+(draft.Length>0?draft:"Ask Codex to do anything")+"\n? for shortcuts",80,25,draft.Length+2,0,Array.Empty<int>());
   var cmd=JsonSerializer.SerializeToElement(new{request="fixture",kind="message",thread=snapshot.id,text="다음 질문"});
   var result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Read,()=>snapshot,s=>{draft=s;sent=s;},(key,alt)=>{if(key=="ENTER")enter++;},cmd));
   Check(result.Bool("ok")&&sent=="다음 질문"&&enter==1,"normal message sends while prior turn is working, with one Enter");
   draft="existing draft";enter=0;sent="";
   result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Read,()=>snapshot,s=>sent=s,(key,alt)=>enter++,cmd));
   Check(!result.Bool("ok")&&sent==""&&enter==0,"existing terminal draft is never overwritten");
   draft="";result=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(Read,()=>snapshot with{id="wrong"},s=>sent=s,(key,alt)=>enter++,cmd));
   Check(!result.Bool("ok")&&sent==""&&enter==0,"wrong conversation rejects input");
   using var form=new FixtureWindow{Text="TerminalLink isolated visibility fixture",ShowInTaskbar=false,StartPosition=System.Windows.Forms.FormStartPosition.Manual,Location=new System.Drawing.Point(-2500,-2500),Size=new System.Drawing.Size(200,100)};
   form.Show();using var self=Process.GetCurrentProcess();var window=new TerminalWindow(form.Handle.ToInt64(),self.Id,form.Text,self.ProcessName,self.StartTime.ToUniversalTime().Ticks);
   var bounds=form.Bounds;
   using(var lease=new VisibilityLease(true)){
    Pump(lease.Set(window,true));Check(WindowVisibility.Hidden(window)==1&&Native.IsWindowVisible(form.Handle)&&!Native.IsIconic(form.Handle),"separate guardian hides pixels without hiding or minimizing native window");
    Pump(lease.Set(window,false));Check(WindowVisibility.Hidden(window)==0&&form.Bounds==bounds&&Native.IsWindow(form.Handle),"restoring preserves exact handle and bounds");
    Pump(lease.Set(window,true));lease.DisconnectForCheck();Check(WindowVisibility.Hidden(window)==0&&form.Bounds==bounds,"guardian restores on lost parent pipe, including parent crash");
   }
   using(var delayed=new VisibilityLease(true,delayForCheck:true)){
    bool timedOut=false;try{Pump(delayed.Set(window,true));}catch(TimeoutException){timedOut=true;}
    Check(timedOut&&!delayed.HasGuardForCheck&&WindowVisibility.Hidden(window)==0&&Native.IsWindow(form.Handle)&&form.Bounds==bounds,
     "delayed visibility command stops the owning worker before restore so the same window cannot become hidden later");
   }
   var finishClose=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);int cancellations=0;
   var checkClose=AutomaticUpdates.ConfirmClose(()=>finishClose.Task,()=>cancellations++);
   Check(!checkClose.IsCompleted&&cancellations==0,"update waits for asynchronous Desktop close before committing its ticket");
   finishClose.SetResult(false);Pump(checkClose);
   Check(cancellations==1,"a refused Desktop close cancels only the current updater ticket");
   Pump(AutomaticUpdates.ConfirmClose(()=>Task.FromResult(true),()=>cancellations++));
   Check(cancellations==1,"a later successful Desktop close leaves its own updater ticket active");
   bool closeFailed=false;
   try{Pump(AutomaticUpdates.ConfirmClose(()=>Task.FromException<bool>(new IOException("fixture close failed")),()=>cancellations++));}
   catch(IOException error){closeFailed=error.Message=="fixture close failed";}
   Check(closeFailed&&cancellations==2,"a failed Desktop close cancels its ticket and retains the original error");
   Check(!WindowVisibility.Same(window with{Started=window.Started+1}),"reused process identity is rejected");
   var binding=new RemoteCodexFeed.Binding(new(123,456,"192.0.2.1",20000,"192.0.2.2",22),"/tmp/fixture.jsonl","123:456","inode-fixture","remote:fixture");
   var wrapped=JsonSerializer.SerializeToElement(new[]{new{value=binding,Count=1}});
   Check(DesktopPaths.BindingRecords(wrapped).Single()==binding,"legacy cache wrappers preserve identity metadata only");
   Check(DesktopPaths.BindingRecords(JsonSerializer.SerializeToElement(new[]{binding,binding})).Length==0,"ambiguous cached endpoints are rejected");
   var a=new FakeConnection();var b=new FakeConnection();
   using(var connections=new RetainedConnections<FakeConnection>()){
    connections.Select("a",1,()=>a);using(var pending=connections.Acquire("a",()=>throw new Exception("duplicate connection"))){
     connections.Select("b",2,()=>b);using var read=connections.ReadSelected("b");
     Check(a.Disposals==0&&read?.Value==b&&pending.Value==a,"switching tabs retains the exact pending send connection and reads the new tab");
     connections.Select("a",1,()=>throw new Exception("stale selection"));using var stillB=connections.ReadSelected("b");
     Check(stillB?.Value==b,"late selection cannot replace a newer selected tab");
    }
    Check(a.Disposals==1&&b.Disposals==0,"old connection is released once only after send completion");
   }
   Check(b.Disposals==1,"selected connection is released when desktop session ends");
   var failedWorker=new FakeConnection();var replacement=new FakeConnection();
   using(var connections=new RetainedConnections<FakeConnection>()){
    connections.Select("same",1,()=>failedWorker);
    using(connections.Acquire("same",()=>throw new Exception())){
     Check(!connections.RestoreSelected("same",_=>true,()=>throw new Exception()),"a dead reader cannot replace the connection of a pending send");
    }
    Check(!connections.RestoreSelected("other",_=>true,()=>throw new Exception())&&connections.RestoreSelected("same",_=>true,()=>replacement),"reader restart applies to the same selected tab only");
    using var nextRead=connections.ReadSelected("same");
    Check(nextRead?.Value==replacement&&failedWorker.Disposals==1,"a read worker exit is recovered without removing the selected terminal");
   }
   string widthFile=Path.Combine(AppContext.BaseDirectory,"width-check-"+Guid.NewGuid().ToString("N")+".txt");
   try{
    Check(!DesktopWindow.ReadFullWidth(widthFile),"default reading width on first start");
    Check(DesktopWindow.SaveReadingWidth(widthFile,true)&&DesktopWindow.ReadFullWidth(widthFile),"full width survives a fresh read");
    Check(DesktopWindow.SaveReadingWidth(widthFile,false)&&!DesktopWindow.ReadFullWidth(widthFile),"switching back persists standard width");
    File.WriteAllText(widthFile,"truncated");
    Check(!DesktopWindow.ReadFullWidth(widthFile)&&!DesktopWindow.ReadFullWidth(null),"damaged and preview settings keep standard width");
   }finally{if(File.Exists(widthFile))File.Delete(widthFile);}
   string orderFile=Path.Combine(AppContext.BaseDirectory,"tab-order-check-"+Guid.NewGuid().ToString("N")+".json");
   try{
    var orderA=new DesktopTab(target);var orderB=new DesktopTab(target with{Pid=2,Started=2});var newcomer=new DesktopTab(target with{Pid=3,Started=3});
    new TabOrderStore(orderFile).Save(new[]{orderB,orderA});
    var reopened=new TabOrderStore(orderFile);orderB.Rename(orderB.Target with{Name="Renamed tab"});
    Check(reopened.Arrange(new[]{orderA,orderB,newcomer}).SequenceEqual(new[]{orderB,orderA,newcomer}),"saved order survives a new reader and title changes; new tabs append");
    var reusedPid=new DesktopTab(orderB.Target with{Started=999});
    Check(reopened.Arrange(new[]{reusedPid,orderA}).SequenceEqual(new[]{orderA,reusedPid}),"closed tab identities cannot apply their saved position to a reused PID");
    File.WriteAllText(orderFile,"invalid interrupted file");
    Check(new TabOrderStore(orderFile).Arrange(new[]{orderA,newcomer}).SequenceEqual(new[]{orderA,newcomer}),"unreadable order settings keep all live tabs in discovery order");
   }finally{if(File.Exists(orderFile))File.Delete(orderFile);}
   form.Close();
   UnreadChecks.Run(Check);
   File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"desktop-checks.txt"),passed.Select(p=>"PASS "+p));
  }catch(Exception e){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"desktop-checks.txt"),string.Join("\n",passed)+"\nFAIL "+e);Environment.ExitCode=1;}
 }
}
