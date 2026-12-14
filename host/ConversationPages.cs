namespace TerminalLink;

// One selection on one authenticated connection. Indexes are only meaningful
// within a revision; any correction invalidates in-flight requests for it.
internal sealed class ConversationPages {
 internal const int Size=40;
 readonly object gate=new();
 Conversation? published;
 string revision="";
 bool available;

 static bool Extends(Conversation before,Conversation after)=>
  before.id==after.id&&before.source==after.source&&before.earlierOmitted==after.earlierOmitted&&
  (ReferenceEquals(before.messages,after.messages)||after.messages.AsSpan().StartsWith(before.messages));

 internal object? Update(Conversation? current,bool refresh,AnswerRead? latest){
  lock(gate){
   if(!ConversationReader.IsOriginal(current)){
    available=false;
    return DisplayText.ForDisplay(current);
   }
   var original=current!;
   bool same=published!=null&&Extends(published,original);
   bool delta=same&&available&&!refresh;
   if(!same)revision=Guid.NewGuid().ToString("N");
   int total=original.messages.Length;
   int from=delta?published!.messages.Length:Math.Max(0,total-Size);
   long baseSequence=delta&&from>0?published!.messages[^1].sequence:0;
   published=original;
   available=true;
   return new{original.id,original.earlierOmitted,original.requests,original.source,original.readOnly,original.readState,original.readError,
    original.weeklyUsage,original.model,original.reasoningEffort,historyRevision=revision,historyStart=from,historyTotal=total,historyLatestAnswer=latest,
    delta,baseSequence,firstSequence=0,messages=original.messages.Skip(from).Select(DisplayText.Message).ToArray()};
  }
 }

 internal object Read(string session,string thread,string requestedRevision,int before,string request,Conversation? current){
  lock(gate){
   var original=published;
   if(!available||original==null||!ConversationReader.IsOriginal(current)||!Extends(original,current!)||
     original.id!=thread||revision!=requestedRevision||before<=0||before>=original.messages.Length)
    return Rejected(session,thread,requestedRevision,request);
   int start=Math.Max(0,before-Size);
   return new{type="historyPage",id=session,thread,historyRevision=revision,request,historyStart=start,
    historyEnd=before,messages=original.messages.AsSpan(start,before-start).ToArray().Select(DisplayText.Message).ToArray()};
  }
 }

 internal static object Rejected(string session,string thread,string revision,string request)=>
  new{type="historyPage",id=session,thread,historyRevision=revision,request,retry=true};
}
