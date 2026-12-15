#if TESTING
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace TerminalLink;
internal static class PublicChecks {
 internal static void Run(){
  var lines=new List<string>();void Check(bool ok,string name){if(!ok)throw new Exception(name);lines.Add("PASS "+name);}
  var shortTurn=new ConsoleFrame("Fixture turn | workspace","› 안녕\n\n• 반가워요!\n  Worked for 2s • 8:54 AM\n\n» Ask Codex to do anything\n? for shortcuts",120,7,2,5,[]);
  string turnId=Guid.NewGuid().ToString(),turnIndex=Path.GetTempFileName();
  try{
   File.WriteAllText(turnIndex,JsonSerializer.Serialize(new{id=turnId,thread_name="Fixture turn"})+"\n");
   var originalTurn=new LocalDaemonFeed.Candidate("fixture",new(turnId,[new("user","","안녕",1),new("assistant","final_answer","반가워요!",2)],false));
   Check(ExactTurnDisplay.Find(shortTurn,[originalTurn],turnIndex)==originalTurn,"a short Hangul reply is identified by both sides of an indexed turn");
   Check(ExactTurnDisplay.Find(shortTurn with{text=shortTurn.text.Replace("반가워요!","반가워요")},[originalTurn],turnIndex)==null&&
     ExactTurnDisplay.Find(shortTurn with{title="Other"},[originalTurn],turnIndex)==null,"a partial answer or wrong tab never supplies chat");
  }finally{File.Delete(turnIndex);}
  NativeMessageChecks.Run(Check);
  NativeComposerChecks.Run(Check);
  CodexControlChecks.Run(Check);
  AttachmentTransferChecks.Run(Check);
  var resized=new ConsoleFrame("fixture","latest",83,24,0,0,[]);
  var captured=resized with{peers=[12,34],session="fixture"};
  Check(captured.SameAs(captured with{peers=[12,34]})&&!captured.SameAs(captured with{cursorY=1})&&
   !captured.SameAs(captured with{peers=[12,56]})&&!captured.SameAs(captured with{session="other"}),
   "unchanged frames stay off the pipe while cursor, peer or session changes still publish");
  Check(ConsoleNative.ReadUnlessResized(()=>throw new ConsoleNative.BufferResizedException())==null&&ReferenceEquals(ConsoleNative.ReadUnlessResized(()=>resized),resized),"transient buffer resize allows subsequent terminal frames");
  var compact=ConsoleNative.CaptureRows(8000,7999,40,false);
  Check(compact==(7680,8000)&&ConsoleNative.CaptureRows(8000,7999,40,true)==(0,8000)&&ConsoleNative.CaptureRows(980,9,40,false)==(0,50),
   "evidence uses a bounded window around the cursor while terminal mode keeps every available row");
  var longOutput=resized with{text="😀"+new string('x',15999)};
  var previewBody=TextRemote.TerminalBody(longOutput,false);
  Check(!previewBody.complete&&previewBody.text.Length==15999&&previewBody.text[0]=='x'&&TextRemote.TerminalBody(longOutput,true)==(longOutput.text,true),
   "conversation transport bounds the console preview without splitting Unicode while the terminal view gets the full output");
  var requestSamples=Enumerable.Range(1,16).Select(i=>new ConsoleSampler.Request(Environment.ProcessId,-i,false)).ToArray();
  using(var sampler=new ConsoleSampler()){
   var firstPass=sampler.Read(requestSamples,CancellationToken.None).GetAwaiter().GetResult();int worker=sampler.WorkerPid;
   var secondPass=sampler.Read(requestSamples,CancellationToken.None).GetAwaiter().GetResult();
   Check(worker!=0&&sampler.WorkerPid==worker&&firstPass.Length==16&&firstPass.All(sample=>sample.frame==null)&&secondPass.SequenceEqual(firstPass),
    "sixteen read-only requests share one worker across two batches and stale process identities cannot attach");
   var wrong=new ConsoleSampler.Sample(requestSamples[0].pid,requestSamples[0].started,resized with{session="different"});
   Check(!ConsoleSampler.Belongs(requestSamples[0],wrong),"a read-only reply cannot cross console identities");
   Check(ConsoleSampler.Pack(requestSamples[0],captured,captured) is {unchanged:true,frame:null}&&
    ConsoleSampler.Pack(requestSamples[0],captured with{complete=false},captured) is {unchanged:false,frame:not null},
    "unchanged read-only frames stay off the pipe, and switching capture size still sends new evidence");
  }
  CheckHistoryPages(Check);
  SharedUploadChecks.Run(Check);
  RecoveryChecks.Run(Check);
  NativeRequestChecks.Run(Check);
  RequestShutdownChecks.Run(Check);
  RequestDispatchChecks.Run(Check);
  CodexStartChecks.Run(Check);
  CompletedAnswerChecks.Run(Check);
  ActiveViewportChecks.Run(Check);
  NativeFieldChecks.Run(Check);
  SharedDeliveryChecks.Run(Check);
  string[] archiveFiles=Enumerable.Range(0,40).Select(n=>"rollout-fixture-"+n).ToArray();
  int groupCalls=0;
  int[]? OwnersForFixture(string[] group){groupCalls++;return group.Contains(archiveFiles[29])?[123]:[456];}
  Check(CodexFeed.FindOwned(archiveFiles,[123],OwnersForFixture).SequenceEqual([archiveFiles[29]])&&groupCalls<archiveFiles.Length,
   "grouped owner discovery skips unrelated archives and identifies only the exact file");
  Check(CodexFeed.FindOwned([archiveFiles[0],archiveFiles[29]],[123],group=>group.Length>1?null:OwnersForFixture(group)).SequenceEqual([archiveFiles[29]]),
   "a failed group query is retried by file without fabricating ownership");
  string submitDraft="",pasted="";int enters=0;
  var submitChat=new Conversation("submit-fixture",new[]{new ConversationMessage("assistant","final","Previous",1)},false);
  ConsoleFrame SubmitFrame()=>new("fixture","› "+(submitDraft.Length>0?submitDraft:"Ask Codex to do anything")+"\n? for shortcuts",80,25,submitDraft.Length+2,0,Array.Empty<int>());
  var submit=JsonSerializer.SerializeToElement(new{request="fixture",kind="answer",sequence=1,thread=submitChat.id,text="새 질문"});
  var submitResult=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(SubmitFrame,()=>submitChat,t=>{submitDraft=pasted=t;},(k,a)=>enters++,submit));
  Check(submitResult.Bool("ok")&&pasted=="새 질문"&&enters==1,"Acknowledged notification reply checks its target and submits once");
  submitDraft="Existing submitDraft";pasted="";enters=0;
  submitResult=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(SubmitFrame,()=>submitChat,t=>pasted=t,(k,a)=>enters++,submit));
  Check(!submitResult.Bool("ok")&&pasted==""&&enters==0,"Notification reply preserves existing terminal input");
  submitDraft="";submitResult=JsonSerializer.SerializeToElement(NotificationInput.ExecuteCore(SubmitFrame,()=>submitChat with{id="wrong"},t=>pasted=t,(k,a)=>enters++,submit));
  Check(!submitResult.Bool("ok")&&pasted==""&&enters==0,"Changed conversation rejects notification reply without input");
  var plain="Hello\n\n한국어 👋  ";
  Check(DisplayText.Assistant(plain)==plain,"Plain Unicode and whitespace preserved");
  string tag="<oai-mem-citation>\n<citation_entries>\nexample\n</citation_entries>\n</oai-mem-citation>";
  Check(DisplayText.Assistant(plain+tag)==plain,"Internal citation footer omitted in presentation");
  string code="```xml\n"+tag+"\n```";Check(DisplayText.Assistant(code)==code,"Code examples preserved");
  var original=new ConversationMessage("assistant","final",plain+tag,1);
  Check(DisplayText.Message(original).text==plain&&original.text==plain+tag,"Original record unchanged");
  string key=JsonSerializer.Serialize(new object[]{"request_user_input_async","call_fixture",0});
  string reply="<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{question="Fixture question",answer=plain,questionItemId=key}})+"</send_user_message_question_reply>";
  Check(DisplayText.User(reply)=="질문: Fixture question\n\n답변: "+plain,"Reply envelope is display-only text");
  Check(DisplayText.User("Example "+reply)=="Example "+reply,"Quoted envelope retained");
  Check(DisplayText.User("<send_user_message_question_reply>{}</send_user_message_question_reply>").Contains("<send_"),"Malformed envelope not silently changed");
  var first=new Conversation("fixture",new[]{original},false);
  var second=first with{messages=new[]{original,new ConversationMessage("user","",plain,2)}};
  Check(EventHub.ReplySequence(first)==0&&EventHub.ReplySequence(second)==2,"Only a recorded user reply advances answer acknowledgement");
  var nextAnswer=second with{messages=second.messages.Append(original with{sequence=3}).ToArray()};
  Check(EventHub.ReplySequence(nextAnswer)==2,"New assistant answer stays beyond the reply acknowledgement boundary");
  Check(EventHub.ReplySequence(second with{source="terminal"})==0&&EventHub.ReplySequence(second with{readState="unavailable"})==0,"Unverified or unavailable history never clears answer notifications");
  Check(EventHub.ReplySequence(second with{source="remote"})==2,"Remote and local original records share the same acknowledgement rule");
  var receipt=new EventHub.Notice("replyEvent","fixture-tab","Fixture",nextAnswer,1,null,false,"",123,EventHub.ReplySequence(nextAnswer));
  using(var wire=JsonDocument.Parse(JsonSerializer.Serialize(receipt)))Check(wire.RootElement.GetProperty("repliedThrough").GetInt64()==2&&wire.RootElement.GetProperty("conversation").GetProperty("messages")[2].GetProperty("sequence").GetInt64()==3,"Event receipt and newer answer retain separate sequence boundaries on the wire");
  using(var delta=JsonDocument.Parse(JsonSerializer.Serialize(ConversationWire.Delta(first,second)))){
   Check(delta.RootElement.GetProperty("messages").GetArrayLength()==1&&delta.RootElement.GetProperty("baseSequence").GetInt64()==1,"Append-only delta has correct base sequence");
  }
  var rebuilt=second with{messages=new[]{original with{text="Corrected original answer"},second.messages[1]}};
  using(var refresh=JsonDocument.Parse(JsonSerializer.Serialize(ConversationWire.Delta(second,rebuilt)))){
   var snapshot=refresh.RootElement;
   Check(!snapshot.TryGetProperty("delta",out _)&&snapshot.GetProperty("messages")[0].Str("text")=="Corrected original answer","Same-sequence corrections replace stale retained messages");
  }
  var sliced=nextAnswer with{messages=nextAnswer.messages[1..]};
  using(var refresh=JsonDocument.Parse(JsonSerializer.Serialize(ConversationWire.Delta(second,sliced)))){
   var delta=refresh.RootElement;
   Check(delta.Bool("delta")&&delta.Num("firstSequence")==2&&delta.GetProperty("messages")[0].Num("sequence")==3,"A verified overlapping suffix remains incrementally deliverable");
  }
  var shortened=second with{messages=new[]{second.messages[0]}};
  Check(ConversationWire.Delta(second,shortened) is Conversation,"A shorter corrected history drops stale trailing messages");
  var payload=Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(plain,10000)));using var joined=new MemoryStream();int ix=0;
  var remoteFrame=new ConsoleFrame("fixture","• The monitoring report preserves the original conversation while independently validating each response and every durable reconnect.\n  A second distinct line verifies the selected record and the active remote terminal identity.\n\n› Ask Codex to do anything\n? for shortcuts",180,6,2,4,Array.Empty<int>(),"fixture");
  Check(RemoteCodexFeed.Anchors(remoteFrame).Length==0&&RemoteCodexFeed.AnswerAnchors(remoteFrame).Single().Length==2,"Answer-only remote viewport supplies prose evidence without inventing a user question");
  var remoteTools=remoteFrame with{text="› Restart this\n    + 139 lines (^t to expand)\n\n• Ran a diagnostic\n  └ "+new string('x',200)+"\n\n› Ask Codex to do anything\n? for shortcuts",cursorY=6};
  Check(RemoteCodexFeed.Anchors(remoteTools).Length==0&&RemoteCodexFeed.AnswerAnchors(remoteTools).Length==0,"Folded question controls and long tool output never become remote identity evidence");
  Check(RemoteCodexFeed.Anchors(remoteTools with{text=remoteTools.text.Replace("^t","ctrl+t")}).Length==0,"Both remote expansion-hint spellings are excluded from exact question matching");
  foreach(var chunk in ConversationWire.Fragments(payload)){
   using var doc=JsonDocument.Parse(JsonSerializer.Serialize(chunk));var c=doc.RootElement;
   Check(c.GetProperty("index").GetInt32()==ix++,"Chunk ordering");joined.Write(Convert.FromBase64String(c.GetProperty("data").GetString()!));
   if(c.GetProperty("last").GetBoolean())Check(c.GetProperty("sha256").GetString()==Convert.ToHexString(SHA256.HashData(payload)),"Payload digest");
  }
  Check(joined.ToArray().SequenceEqual(payload),"Large UTF-8 payload round-trip");
  var feed=new CodexFeed();
  void Add(object item){feed.AddRecord(JsonSerializer.SerializeToUtf8Bytes(item));feed.Publish();}
  Add(new{type="session_meta",payload=new{id="11111111-2222-4333-8444-555555555555",source="cli"}});
  for(int i=0;i<80;i++)Add(new{type="response_item",payload=new{type="message",role=i%2==0?"user":"assistant",phase="final",content=new[]{new{type="output_text",text="Synthetic message "+i}}}});
  Check(feed.Snapshot?.messages.Length==80,"History is not capped at a recent 30 messages");
  Check(feed.Snapshot!.messages[^1].text=="Synthetic message 79","Latest complete message preserved");
  string question="Please arrange the card as follows:\nDisplay name: L level\nHP: [bar]\n    current / maximum\n\nKeep this layout in both views.";
  string answer="Both card views use the same requested layout and keep the full name and current values visible.";
  var multiline=new Conversation("multiline-fixture",new[]{new ConversationMessage("user","",question,1),new ConversationMessage("assistant","commentary",answer,2)},false);
  string screen="› "+question.Replace("\n","\n  ")+"\n\n• "+answer+"\n\n› Ask Codex to do anything\n? for shortcuts";
  var multilineFrame=new ConsoleFrame("fixture",screen,100,20,2,screen.Split('\n').Length-2,Array.Empty<int>(),"fixture");
  var multilineCandidate=new LocalDaemonFeed.Candidate("fixture",multiline);
  Check(LocalDaemonFeed.Compatible(multilineFrame,multiline),"Paragraph breaks in a submitted question do not invalidate an existing binding");
  Check(LocalDaemonFeed.Match(multilineFrame,new[]{multilineCandidate})?.id==multiline.id,"New tab uniquely binds the entire multiline question");
  Check(LocalDaemonFeed.Match(multilineFrame,new[]{multilineCandidate,multilineCandidate with{conversation=multiline with{id="duplicate"}}})==null,"Multiline question never bypasses duplicate-record rejection");
  var conflict=multiline with{messages=new[]{multiline.messages[0] with{text=question.Replace("both views","another conversation")},multiline.messages[1]}};
  Check(!LocalDaemonFeed.Compatible(multilineFrame,conflict),"Conflicting text after a paragraph break is not silently ignored");
  var earlyOnly=multiline with{messages=new[]{multiline.messages[0] with{text=question.Split("\n\n")[0]},multiline.messages[1]}};
  Check(LocalDaemonFeed.Match(multilineFrame,new[]{multilineCandidate,new LocalDaemonFeed.Candidate("partial",earlyOnly)})==null,"Ambiguous complete-question forms cannot select an original record");
  var pinnedAnswer=multilineFrame with{text="› "+question.Split('\n')[0]+"\n\n  The middle of an older answer without a speaker marker.\n\n  Worked for 1m 14s\n\n› "+question+"\n• "+answer+"\n› Ask Codex to do anything\n? for shortcuts"};
  var pinnedHistory=multiline with{messages=new[]{multiline.messages[0] with{text=question.Split('\n')[0],sequence=0},multiline.messages[0],multiline.messages[1]}};
  Check(LocalDaemonFeed.Compatible(pinnedAnswer,pinnedHistory)&&LocalDaemonFeed.Match(pinnedAnswer,new[]{new LocalDaemonFeed.Candidate("pinned-history",pinnedHistory)})?.id==multiline.id,"Pinned question above a markerless older answer retains its complete original match");
  var wideAnswer=new Conversation("wide-fixture",new[]{new ConversationMessage("user","","Check this again",1),new ConversationMessage("assistant","commentary",answer,2)},false);
  var wideFrame=multilineFrame with{text="› Check this again\n    unrelated tool output\n    + 4 lines (ctrl+t to expand)\n• "+answer+"\n› Ask Codex to do anything\n? for shortcuts"};
  Check(LocalDaemonFeed.Match(wideFrame,new[]{new LocalDaemonFeed.Candidate("wide",wideAnswer)})?.id==wideAnswer.id,"A wide terminal keeps long exact answer evidence on one visual line");
  Check(LocalDaemonFeed.Match(wideFrame,new[]{new LocalDaemonFeed.Candidate("wide",wideAnswer with{messages=wideAnswer.messages.Take(1).ToArray()})})==null,"Pinned short question without original answer evidence remains rejected");
  var draft=multilineFrame with{text=screen.Replace("Ask Codex to do anything","Unsent different question")};
  Check(LocalDaemonFeed.Compatible(draft,multiline)&&LocalDaemonFeed.Match(draft,new[]{multilineCandidate})?.id==multiline.id,"Unsent composer does not replace multiline identity evidence");
  foreach(string status in new[]{"◦ Working (9s · esc to interrupt)","Worked for 9s"}){
   var busy=multilineFrame with{text=screen.Replace("• "+answer,status)};
   Check(LocalDaemonFeed.Compatible(busy,multiline)&&LocalDaemonFeed.Match(busy,new[]{multilineCandidate})?.id==multiline.id,"Progress or completion status is not appended to a submitted question");
  }
  string answerLines="The original answer contains a distinctive first sentence for identification.\nA second sentence confirms that the visible answer belongs to the same original question.";
  var pinned=new Conversation("pinned-fixture",new[]{new ConversationMessage("user","","Check",1),new ConversationMessage("assistant","final",answerLines,2)},false);
  var pinnedCandidate=new LocalDaemonFeed.Candidate("pinned",pinned);
  var pinnedFrame=multilineFrame with{text="› Check\n    function Example() { unrelated tool text }\n    + 70 lines (ctrl+t to expand)\n\n• "+answerLines+"\n\n› Ask Codex to do anything\n? for shortcuts",cursorY=7};
  Check(LocalDaemonFeed.Compatible(pinnedFrame,pinned)&&LocalDaemonFeed.Match(pinnedFrame,new[]{pinnedCandidate})?.id==pinned.id,"Pinned question above folded tool details still uses ordered answer evidence");
  Check(LocalDaemonFeed.Match(pinnedFrame,new[]{pinnedCandidate with{conversation=pinned with{messages=pinned.messages.Take(1).ToArray()}}})==null,"Short pinned question and tool details alone cannot bind");
  var clipped=multilineFrame with{text="› "+question[..45]+"…\n• "+answerLines+"\n\n› Ask Codex to do anything\n? for shortcuts"};
  var clippedCandidate=multilineCandidate with{conversation=multiline with{messages=new[]{multiline.messages[0],multiline.messages[1] with{text=answerLines,phase="final"}}}};
  Check(LocalDaemonFeed.Match(clipped,new[]{clippedCandidate})?.id==multiline.id,"Clipped distinctive prompt still matches with answer evidence");
  Check(LocalDaemonFeed.Match(clipped,new[]{multilineCandidate})==null,"Clipped prompt without matching answer remains rejected");
  var replyChat=new Conversation("reply-fixture",new[]{new ConversationMessage("user","",reply,1)},false);
  var replyFrame=multilineFrame with{text="› > Fixture question\n\n  "+plain+"\n• Received\n› Ask Codex to do anything\n? for shortcuts"};
  Check(LocalDaemonFeed.Compatible(replyFrame,replyChat),"Request question and answer across paragraphs remain one identity anchor");
  Check(!LocalDaemonFeed.Compatible(replyFrame with{text=replyFrame.text.Replace(plain,"Different answer")},replyChat),"Different request answer cannot match the same question");
  string foldedQuestion="A distinctive synthetic follow-up question about the report format and verification requirements";
  string foldedPrefix="> "+foldedQuestion+" Portable…";
  string foldedHeading="› "+foldedPrefix;
  var foldedReplyFrame=multilineFrame with{columns=ScreenConversation.Cells(foldedHeading),text=foldedHeading+"\n    + 24 lines (^t to expand)\n\n• "+answerLines+"\n\n› Ask Codex to do anything\n? for shortcuts"};
  Check(RemoteCodexFeed.Anchors(foldedReplyFrame).SequenceEqual(new[]{foldedPrefix}),"Remote clipped request reply excludes a reflowed expansion hint and retains its ellipsis");
  Check(RemoteCodexFeed.Anchors(foldedReplyFrame with{columns=500}).SequenceEqual(new[]{foldedPrefix}),"Remote clipped request reply works when the expansion hint remains on a separate line");
  Check(RemoteCodexFeed.Anchors(foldedReplyFrame with{text=foldedReplyFrame.text.Replace("Portable…","Portable")}).Length==0,"A folded prompt without an explicit ellipsis is not promoted to complete question evidence");
  File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"public-checks.txt"),lines);
 }
 static void CheckHistoryPages(Action<bool,string> check){
  static JsonElement Json(object? value)=>JsonSerializer.SerializeToElement(value);
  var history=new Conversation("fixture-thread",Enumerable.Range(1,6000).Select(i=>new ConversationMessage("assistant","final","row "+i,i)).ToArray(),false);
  var view=new ConversationPages();
  var first=Json(view.Update(history,true,AnswerReadStore.Latest(history)));
  string epoch=first.Str("historyRevision");
  check(first.Num("historyStart")==5960&&first.Num("historyTotal")==6000&&first.GetProperty("messages").GetArrayLength()==40,
   "A new phone receives forty recent records and a cursor for all six thousand");
  var older=Json(view.Read("fixture-tab",history.id,epoch,5960,"request",history));
  check(older.Num("historyStart")==5920&&older.Num("historyEnd")==5960&&older.GetProperty("messages").GetArrayLength()==40&&
   older.GetProperty("messages")[0].Num("sequence")==5921,"Earlier pages meet the current boundary without gaps or duplicates");
  var oldest=Json(view.Read("fixture-tab",history.id,epoch,14,"request",history));
  check(oldest.Num("historyStart")==0&&oldest.GetProperty("messages").GetArrayLength()==14,"Older history is accessible all the way to the first record");
  var newer=history with{messages=[..history.messages,new("user","","next",6001)]};
  var delta=Json(view.Update(newer,false,AnswerReadStore.Latest(newer)));
  check(delta.Bool("delta")&&delta.Str("historyRevision")==epoch&&delta.Num("historyStart")==6000&&delta.GetProperty("messages").GetArrayLength()==1,
   "A verified append keeps the page revision and transmits only its new message");
  var corrected=newer with{messages=[newer.messages[0] with{text="corrected"},..newer.messages.Skip(1)]};
  check(Json(view.Read("fixture-tab",history.id,epoch,5920,"request",corrected)).Bool("retry")&&
   Json(view.Update(corrected,false,null)).Str("historyRevision")!=epoch,"A corrected earlier line invalidates in-flight history pages");
  var revised=Json(view.Update(corrected,true,null));
  view.Update(null,false,null);
  check(Json(view.Read("fixture-tab",history.id,revised.Str("historyRevision"),5920,"request",corrected)).Bool("retry")&&
   Json(view.Update(corrected,false,null)).Str("historyRevision")==revised.Str("historyRevision"),"Temporary read loss pauses old page reads and recovery keeps the verified revision");
  check(Json(ConversationWire.ForClient(null,history,true,true)).GetProperty("messages").GetArrayLength()==6000,
   "Clients without paging retain the full legacy conversation contract");
 }
}
#endif
