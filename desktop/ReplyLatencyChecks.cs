using System.Text.Json;
namespace TerminalLink;
internal static class ReplyLatencyChecks {
 internal static void Run(Action<bool,string> check){
  string path=Path.Combine(AppContext.BaseDirectory,"reply-latency-"+Guid.NewGuid().ToString("N")+".jsonl");
  try{
   string Message(string role,string phase,string text)=>JsonSerializer.Serialize(new{type="response_item",payload=new{type="message",role,phase,content=new[]{new{type="output_text",text}}}})+"\n";
   File.WriteAllText(path,JsonSerializer.Serialize(new{type="session_meta",payload=new{id="latency-fixture"}})+"\n"+Message("user","","A distinctive unchanged question"));
   var record=new LocalDaemonFeed.Record();var before=record.ReadDesktop(path)!;var linked=new LocalDaemonFeed.Candidate(path,before);int ownerChecks=0;
   LocalDaemonFeed.Candidate? Reload(LocalDaemonFeed.Candidate candidate){ownerChecks++;return candidate with{conversation=record.ReadDesktop(candidate.path)!};}
   var idle=LocalDaemonFeed.DesktopRefresh(linked,c=>record.Changed(c.path,c.conversation),Reload);
   check(ReferenceEquals(idle,linked)&&ownerChecks==0,"unchanged bound record does not reread history or recheck file ownership");
   File.AppendAllText(path,Message("assistant","final","Completed answer"));
   var watch=System.Diagnostics.Stopwatch.StartNew();var latest=LocalDaemonFeed.DesktopRefresh(linked,c=>record.Changed(c.path,c.conversation),Reload);
   check(ownerChecks==1&&latest?.conversation.messages.LastOrDefault()?.text=="Completed answer"&&before.messages.Length==1,$"changed bound record bypasses catalog wait and preserves original snapshot ({watch.ElapsedMilliseconds} ms)");
   check(LocalDaemonFeed.DesktopRefresh(linked,_=>true,_=>null)==null,"failed owner recheck cannot publish an unverified reply");
   check(LocalDaemonFeed.DesktopRefresh(linked,_=>true,c=>c with{conversation=before with{id="different-thread"}})==null,"changed conversation identity cannot update the old tab badge");
   check(ReferenceEquals(LocalDaemonFeed.DesktopRefresh(latest!,c=>record.Changed(c.path,c.conversation),Reload),latest)&&ownerChecks==1,"unchanged final reply does not repeat parsing or ownership work");
   long length=new FileInfo(path).Length;var write=File.GetLastWriteTimeUtc(path);
   File.WriteAllText(path,File.ReadAllText(path).Replace("Completed answer","Corrected answer"));File.SetLastWriteTimeUtc(path,write.AddSeconds(1));
   var corrected=LocalDaemonFeed.DesktopRefresh(latest!,c=>record.Changed(c.path,c.conversation),Reload);
   check(new FileInfo(path).Length==length&&corrected?.conversation.messages[^1].text=="Corrected answer"&&ownerChecks==2,"same-size record edit reaches the existing desktop refresh");

   var growing=new VerifiedRecordReader();
   var first=growing.Read(path,()=>File.AppendAllText(path,Message("user","","Added during verification")))!;
   check(first.messages.Length==2&&first.messages[^1].text=="Corrected answer","a concurrent append can publish the stable captured prefix instead of discarding the whole initial read");
   var second=growing.Read(path)!;
   check(second.messages.Length==3&&second.messages[^1].text=="Added during verification"&&second.messages[0].sequence==first.messages[0].sequence,
    "the next read adds the concurrent output exactly once");
   File.AppendAllText(path,Message("assistant","final","A reply"));
   bool changedDuringRead=false;
   try{growing.Read(path,()=>File.WriteAllText(path,File.ReadAllText(path).Replace("A reply","B reply")));}
   catch(IOException){changedDuringRead=true;}
   check(changedDuringRead&&ReferenceEquals(growing.Snapshot,second)&&growing.Read(path)?.messages[^1].text=="B reply","a same-size rewrite during reading keeps the verified snapshot, then refreshes from the rewritten original");

   check(!LocalDaemonFeed.TryDesktopCatalogRecord(()=>throw new IOException("record failure"),out var failed)&&failed==null,
    "an unreadable record is isolated from other Desktop records");
   check(LocalDaemonFeed.TryDesktopCatalogRecord(()=>growing.Snapshot,out var healthy)&&healthy!=null,"the next record remains available after a candidate read failure");
   var partial=new LocalDaemonFeed.Catalog("daemon-fixture",new[]{new LocalDaemonFeed.Candidate(path,healthy!)},false);
   check(LocalDaemonFeed.IncompleteCatalogMatch(partial,healthy!.id,null,_=>true)==healthy&&
    LocalDaemonFeed.IncompleteCatalogMatch(partial,null,null,_=>true)==null&&
    LocalDaemonFeed.IncompleteCatalogMatch(partial,healthy.id,null,_=>false)==null,
    "a partial catalog retains verified links without claiming unbound or contradictory conversations");
  }finally{if(File.Exists(path))File.Delete(path);}
 }
}
