using System.Text.Json;
namespace TerminalLink;
internal static class Program {
 static readonly List<string> records=new();
 static CodexFeed feed=new();
 static void Record(object record){string line=JsonSerializer.Serialize(record);records.Add(line);feed.AddRecord(System.Text.Encoding.UTF8.GetBytes(line));feed.Publish();}
 static void User(string text)=>Record(new{type="response_item",payload=new{type="message",role="user",content=new[]{new{type="input_text",text}}}});
 static void Question(string call)=>Record(new{type="event_msg",payload=new{type="item_completed",turn_id="turn",item=new{id=call,delivery="async",questions=new[]{new{title="Question "+call,options=new[]{"One","Two"}}}}}});
 static void Reset(){records.Clear();feed=new();Record(new{type="session_meta",payload=new{id="fixture"}});Record(new{type="event_msg",payload=new{type="task_started",turn_id="turn"}});}
 static void Check(bool yes,string name){if(!yes)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static int Count=>feed.Snapshot!.requests!.Length;
 static void Main(string[] args){
  if(args is ["--fixture-cursor",var file]){
   var snapshot=new VerifiedRecordReader().Read(Path.GetFullPath(file));
   Console.WriteLine(JsonSerializer.Serialize(snapshot?.LocalCursor));return;
  }
  Reset();Record(new{type="event_msg",timestamp="2026-10-28T08:51:40Z",payload=new{type="token_count",rate_limits=new{limit_id="codex",primary=new{used_percent=12.0,window_minutes=300,resets_at=1793774145L},secondary=new{used_percent=42.0,window_minutes=10080,resets_at=1793774145L}}}});
  Check(feed.Snapshot!.weeklyUsage?.usedPercent==42,"weekly window is selected by duration, not primary position");
  Record(new{type="event_msg",timestamp="2026-10-28T08:52:40Z",payload=new{type="token_count",rate_limits=new{limit_id="codex",primary=new{used_percent=999.0,window_minutes=10080,resets_at=1793774145L},secondary=(object?)null}}});
  Check(feed.Snapshot!.weeklyUsage?.usedPercent==42,"invalid usage cannot overwrite the last verified snapshot");
  Record(new{type="event_msg",timestamp="2026-10-28T08:53:40Z",payload=new{type="token_count",rate_limits=new{limit_id="other",primary=new{used_percent=15.0,window_minutes=10080,resets_at=1793774145L}}}});
  Check(feed.Snapshot!.weeklyUsage?.usedPercent==42,"other quota buckets are not displayed as Codex weekly usage");
  Reset();Question("one");Question("two");User("Continue with my new instruction instead");
  Check(Count==0,"ordinary accepted user input retires pending questions during the same active turn, before any final answer");
  Check(feed.Snapshot!.messages.Single().text=="Continue with my new instruction instead","retirement preserves the exact original user message");
  Question("three");Check(Count==1&&feed.Snapshot!.requests![0].id=="three:0","a new request after the user input remains pending");
  var replay=new CodexFeed();foreach(string line in records)replay.AddRecord(System.Text.Encoding.UTF8.GetBytes(line));replay.Publish();
  Check(replay.Snapshot!.requests!.Select(q=>q.id).SequenceEqual(new[]{"three:0"}),"reconnect/full replay cannot resurrect the superseded requests");
  Reset();Question("one");Question("two");
  string reply="<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{question="Question one",answer="One",questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async","one",0})}})+"</send_user_message_question_reply>";
  User(reply);Check(Count==1&&feed.Snapshot!.requests![0].id=="two:0","a structured answer retires only its exact question and preserves the other pending question");
  User("<send_user_message_question_reply>broken</send_user_message_question_reply>");Check(Count==1,"malformed answer envelopes cannot retire another question");
  User("> Question two\n\nTwo");Check(Count==0,"legacy quoted question replies still retire their matching request");
  Reset();Question("one");Question("two");
  User(reply.Replace("[{","[{\"answer\":\"malformed sibling\",\"questionItemId\":\"broken\"},{",StringComparison.Ordinal));
  Check(Count==1&&feed.Snapshot!.requests![0].id=="two:0","a malformed sibling cannot keep a valid answered request in the original pending list");
  Reset();Record(new{type="event_msg",payload=new{type="item_completed",turn_id="turn",item=new{id="format",delivery="async",questions=new[]{new{title="Question with\n\ntwo paragraphs",options=new[]{"One"}}}}}});Question("other");
  string formatted="<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{question="Question with  two paragraphs",answer="One",questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async","format",0})}})+"</send_user_message_question_reply>";
  User(formatted);Check(Count==1&&feed.Snapshot!.requests![0].id=="other:0","a reply with flattened paragraph whitespace retires only its exact question");
  var formattedReplay=new CodexFeed();foreach(string line in records)formattedReplay.AddRecord(System.Text.Encoding.UTF8.GetBytes(line));formattedReplay.Publish();
  Check(formattedReplay.Snapshot!.requests!.Select(q=>q.id).SequenceEqual(new[]{"other:0"}),"full replay removes the already answered formatted question");
  Reset();Question("one");User("<send_user_message_question_reply>"+JsonSerializer.Serialize(new[]{new{question="Different question",answer="One",questionItemId=JsonSerializer.Serialize(new object[]{"request_user_input_async","one",0})}})+"</send_user_message_question_reply>");
  Check(Count==1,"same ID with genuinely different question text cannot resolve a request");
  Reset();Question("one");
  User("# AGENTS.md instructions for fixture");Check(Count==1,"injected environment instructions do not cancel a request");
  feed.AddRecord(System.Text.Encoding.UTF8.GetBytes("{unfinished"));feed.Publish();Check(Count==1,"partial or unreadable records preserve the pending request");
  Record(new{type="response_item",payload=new{type="message",role="assistant",phase="commentary",content=new[]{new{type="output_text",text="I am still working"}}}});Check(Count==1,"assistant progress does not cancel the question");
  Record(new{type="response_item",payload=new{type="message",role="user",content=new[]{new{type="input_image",image_url="fixture"}}}});
  Check(Count==0,"accepted image-only user input also supersedes outstanding questions");
  if(OperatingSystem.IsWindows())Cursor();
  Discovery();
 }
 static void Cursor(){
  string file=Path.GetTempFileName();
  try{
   Reset();Question("one");Question("two");
   string header=string.Join("\n",records.Take(2))+"\n";
   // The first question straddles a buffer boundary and a second file append.
   string first=header+new string(' ',65526-header.Length)+"\n";
   File.WriteAllText(file,first+records[2][..23]);
   var origin=new VerifiedRecordReader();
   Check(origin.Read(file)!.LocalCursor==null,"incomplete async row cannot mint an input cursor");
   File.AppendAllText(file,records[2][23..]+"\n"+records[3]+"\n");
   var chat=origin.Read(file)!;
   var cursor=chat.LocalCursor!;
   Check(cursor.Position==first.Length&&!JsonSerializer.Serialize(chat).Contains("LocalCursor"),
    "private queue cursor is byte-accurate and absent from desktop and phone history");
   var worker=new VerifiedRecordReader(cursor);
   Check(worker.Read(file)!.requests!.Select(q=>q.id).SequenceEqual(["one:0","two:0"]),"local request worker replays the entire pending queue");
   User("> Question one\n\nOne");
   File.AppendAllText(file,records[^1]+"\n");
   Check(worker.Read(file)!.requests is [{id:"two:0"}]&&new VerifiedRecordReader(origin.Read(file)!.LocalCursor).Read(file)!.requests is [{id:"two:0"}],
    "incremental and cold cursor reads agree when the first sibling is answered");
   File.AppendAllText(file,"{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"turn_id\":\"turn\"}}\n");
   Check(worker.Read(file)!.requests!.Length==0,"turn completion retires a queued request before input");
   File.WriteAllText(file,header);
   bool blocked=false;
   try{worker.Read(file);}catch(IOException){blocked=true;}
   Check(blocked,"a truncated original cannot reuse a previous queue cursor");
  }finally{File.Delete(file);}
 }
 static void Discovery(){
  var scope=Directory.CreateTempSubdirectory("TerminalLinkRecordIndex-");
  try{
   string sessions=Path.Combine(scope.FullName,"sessions"),locks=Path.Combine(scope.FullName,"locks");
   string date=Path.Combine(sessions,"2026","12","14");Directory.CreateDirectory(date);Directory.CreateDirectory(locks);
   const int archive=256,lockCount=32,ticks=30,tabs=8;
   for(int i=0;i<archive;i++)File.WriteAllText(Path.Combine(date,$"rollout-fixture-{Guid.NewGuid():D}.jsonl"),"");
   for(int i=0;i<lockCount;i++)File.WriteAllText(Path.Combine(locks,$"{Guid.NewGuid():D}.lock"),"");
   long clock=0;
   using var index=new CodexPathIndex(sessions,"rollout-*.jsonl",true,()=>clock,watch:false);
   using var lockIndex=new CodexPathIndex(locks,"*.lock",false,()=>clock,watch:false);
   var initial=index.Read();var initialLocks=lockIndex.Read();
   for(int poll=0;poll<ticks;poll++){
    clock=poll*2000;
    for(int tab=0;tab<tabs+1;tab++)if(!ReferenceEquals(initial,index.Read()))throw new Exception("unchanged rollout index rebuilt");
    if(!ReferenceEquals(initialLocks,lockIndex.Read()))throw new Exception("unchanged writer lock index rebuilt");
   }
   Check(initial.Complete&&initialLocks.Complete&&index.Scans==1&&lockIndex.Scans==1&&index.ScannedPaths==archive&&lockIndex.ScannedPaths==lockCount,
    "eight tabs and daemon reuse one traversal of each unchanged index over thirty polls");
   Console.WriteLine($"METRIC rollout scans {ticks*(tabs+1)} -> {index.Scans}, visited paths {ticks*(tabs+1)*archive} -> {index.ScannedPaths}; lock scans {ticks} -> {lockIndex.Scans}, visited paths {ticks*lockCount} -> {lockIndex.ScannedPaths}");

   var createdId=Guid.NewGuid();string created=Path.Combine(date,$"rollout-new-{createdId:D}.jsonl");File.WriteAllText(created,"");
   index.Notice(created,null);
   Check(index.Read().ByThread[createdId].SequenceEqual([created])&&index.Scans==1,"new record appears from watcher event without a full scan");
   string moved=Path.Combine(date,$"rollout-moved-{createdId:D}.jsonl");File.Move(created,moved);index.Notice(moved,created);
   Check(index.Read().ByThread[createdId].SequenceEqual([moved])&&index.Scans==1,"rename and replacement paths do not leave old candidates");
   File.Delete(moved);index.Notice(null,moved);
   Check(!index.Read().ByThread.ContainsKey(createdId),"deleted record leaves the index");

   var missedId=Guid.NewGuid();string missed=Path.Combine(date,$"rollout-missed-{missedId:D}.jsonl");File.WriteAllText(missed,"");
   Check(!index.Read().ByThread.ContainsKey(missedId),"missed watcher signal does not report a nonexistent observation");
   clock=90000;
   Check(index.Read().ByThread[missedId].Single()==missed&&index.Scans==2,"low frequency reconciliation recovers a missed watcher signal");
   var reconciled=index.Read();File.AppendAllText(initial.Paths[0],"synthetic append\n");clock=180000;
   Check(ReferenceEquals(reconciled,index.Read())&&index.Scans==3,"an append does not restart direct candidate batches when reconciliation sees the same paths");
   using var liveWatcher=new CodexPathIndex(sessions,"rollout-*.jsonl",true);
   _=liveWatcher.Read();var liveId=Guid.NewGuid();string live=Path.Combine(date,$"rollout-live-{liveId:D}.jsonl");File.WriteAllText(live,"");
   Check(SpinWait.SpinUntil(()=>liveWatcher.Read().ByThread.ContainsKey(liveId),TimeSpan.FromSeconds(3))&&liveWatcher.Scans==1,
    "filesystem watcher discovers a real new file without recursive reconciliation");
   string lateRoot=Path.Combine(scope.FullName,"late-root");
   using var startup=new CodexPathIndex(lateRoot,"rollout-*.jsonl",true,()=>clock,watch:false);
   Check(!startup.Read().Complete,"a session folder absent at startup never claims complete discovery");
   Directory.CreateDirectory(lateRoot);File.WriteAllText(Path.Combine(lateRoot,$"rollout-start-{liveId:D}.jsonl"),"");
   clock+=3000;
   Check(startup.Read().Complete&&startup.Read().ByThread.ContainsKey(liveId),"discovery recovers when a new Codex session folder appears after startup");

   var old=initial.Paths[0];var newer=initial.Paths[^1];var active=old;
   const int samePid=511;var incomplete=initial.Paths[200];
   string? Metadata(string p)=>CodexPathIndex.Thread(p)?.ToString();
   int[]? Ownership(string[] p)=>p.Contains(active)?[samePid]:[];
   var search=new DirectDiscovery();
   Check(search.Find(initial,null,[samePid],Metadata,Ownership)==null,"a candidate in a partial first batch cannot establish a new binding");
   Check(search.Find(initial,null,[samePid],Metadata,Ownership)?.Path==old,"full direct owner scan selects its unique verified rollout");
   active=newer;
   Check(search.Find(initial,null,[samePid],Metadata,Ownership)==null&&search.Find(initial,null,[samePid],Metadata,Ownership)?.Path==newer,
    "the same Codex process can resume a different original without starting over in the filesystem");
   int[]? Partial(string[] p)=>p.Contains(incomplete)?null:Ownership(p);
   Check(search.Find(initial,null,[samePid],Metadata,Partial)==null&&search.Find(initial,null,[samePid],Metadata,Partial)==null&&search.Complete,
    "unreadable ownership of a competing file never binds from a partial result");
   int[]? Duplicate(string[] p)=>p.Contains(old)||p.Contains(newer)?[samePid]:[];
   Check(search.Find(initial,null,[samePid],Metadata,Duplicate)==null&&search.Find(initial,null,[samePid],Metadata,Duplicate)==null,
    "two owned direct records remain ambiguous");
   string? Denied(string p)=>p==old?throw new UnauthorizedAccessException():Metadata(p);
   Check(search.Find(initial,null,[samePid],Denied,Duplicate)==null&&search.Find(initial,null,[samePid],Denied,Duplicate)==null,
    "an owned record whose header is inaccessible blocks a competing new binding");
   var exact=CodexPathIndex.Thread(newer);
   Check(search.Find(initial,exact,[samePid],Metadata,Ownership)?.Path==newer,
    "an explicit thread checks only its indexed path and authenticates actual ownership");
   Check(search.Find(initial with{Complete=false},exact,[samePid],Metadata,Ownership)==null,"an incomplete directory index cannot grant input or new binding authority");
  }finally{scope.Delete(true);}
 }
}
internal static class JsonStrings {
 internal static string Str(this JsonElement value,string name)=>value.TryGetProperty(name,out var part)&&part.ValueKind==JsonValueKind.String?part.GetString()??"":"";
}
