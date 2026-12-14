#if TESTING
namespace TerminalLink;

internal static class SharedDeliveryChecks {
 internal static void Run(Action<bool,string> check){
  string folder=Directory.CreateTempSubdirectory("TerminalLinkSharedDelivery-").FullName;
  try{
   string marks=Path.Combine(folder,"reads"),dispatch=Path.Combine(folder,"dispatch");
   var first=new AnswerReadStore(marks);var second=new AnswerReadStore(marks);
   var answer=new ConversationMessage("assistant","final","Answer\n<oai-mem-citation>\ninternal\n</oai-mem-citation>",8);
   var other=answer with{sequence=9,text="Next answer"};
   var transcript=new Conversation("original",[new("user","","Question",7),answer,other],false);
   var receipt=AnswerReadStore.Key(answer);
   check(AnswerReadStore.Match(transcript,"original",8,receipt.digest.ToLowerInvariant())==receipt,"cross-device read matches the full displayed answer and normalizes digest casing");
   check(AnswerReadStore.Match(transcript,"original",7,receipt.digest)==null&&AnswerReadStore.Match(transcript,"different",8,receipt.digest)==null&&
    AnswerReadStore.Match(transcript with{readState="failed"},"original",8,receipt.digest)==null,"a user message, other conversation or unavailable original cannot establish a read receipt");
   check(first.Mark("original",receipt)&&second.Contains("original",receipt)&&second.Mark("original",receipt),"exact shared reads persist across isolated instances and duplicate events");
   check(!second.Contains("original",AnswerReadStore.Key(other))&&!second.Contains("different",receipt)&&
    !second.Contains("original",AnswerReadStore.Key(answer with{text="Changed content"})),"a read receipt never marks a newer answer, another conversation, or changed content as read");
   var send=new DeliveryReservations(dispatch);Guid token=Guid.NewGuid();
   check(send.Reserve("Paired device",token)&&!new DeliveryReservations(dispatch).Reserve("PAIRED DEVICE",token),"a reserved legacy send cannot dispatch twice across process lifetimes or equivalent peer casing");
   check(send.Reserve("Another device",token)&&send.Reserve("Paired device",Guid.NewGuid()),"independent delivery identities can still reserve work");
   int wins=0;Guid retry=Guid.NewGuid();Parallel.For(0,8,_=>{if(send.Reserve("Paired device",retry))Interlocked.Increment(ref wins);});
   check(wins==1,"concurrent replay reserves native dispatch only once");
  }finally{Directory.Delete(folder,true);}
 }
}
#endif
