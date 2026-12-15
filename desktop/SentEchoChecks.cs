namespace TerminalLink;
internal static class SentEchoChecks {
 internal static void Run(Action<bool,string> check){
  var target=new ConsoleTarget(new(0,0,"fixture","WindowsTerminal"),1,1,"fixture");var tab=new DesktopTab(target);var frame=new ConsoleFrame("fixture","",80,25,0,0,Array.Empty<int>());
  var original=new Conversation("echo",new[]{new ConversationMessage("assistant","final","Previous",1)},false);tab.Accept(frame,original);
  tab.ConfirmSent("echo",1,"Same text",Array.Empty<string>());check(tab.Messages.Count==2&&original.messages.Length==1,"confirmed echo appears without changing original history");
  var unconfirmed=tab.Messages[^1];
  check(unconfirmed.PendingReceipt&&unconfirmed.Speaker=="나 · 접수 확인 중","native write acknowledgement is visible but not presented as Codex acceptance");
  check(tab.DeliveryStatus=="Codex 접수 확인 중…"&&tab.RefreshDelivery(Environment.TickCount64+8001)&&tab.DeliveryStatus.StartsWith("접수 미확인"),"Previous final answer is not the status for a new input and a timeout refreshes the footer");
  check(unconfirmed.Speaker=="나 · 접수 미확인"&&unconfirmed.Text=="Same text","missing acceptance becomes explicit and preserves the full recoverable text");
  tab.Accept(frame,new("unavailable",[],false,source:"unavailable",readState:"failed"));
  check(ReferenceEquals(tab.Messages[^1],unconfirmed)&&tab.Messages[^1].PendingReceipt,"temporary read failure cannot clear the pending message or promote it to accepted");
  tab.Accept(frame,original);
  tab.ConfirmSent("echo",1,"Same text",Array.Empty<string>());
  var first=original with{messages=original.messages.Append(new("user","","Same text",2)).ToArray()};tab.Accept(frame,first);
  check(tab.Messages.Count(m=>m.Text=="Same text")==2,"one original user message consumes only one identical confirmed send");
  tab.Accept(frame,first with{});check(tab.Messages.Count(m=>m.Text=="Same text")==2,"repeated snapshots cannot consume the second identical send");
  var second=first with{messages=first.messages.Append(new("user","","Same text",3)).ToArray()};tab.Accept(frame,second);
  check(tab.Messages.Count(m=>m.Text=="Same text")==2&&tab.Messages.All(m=>m.Sequence>0),"original records replace both echoes without duplicates");
  check(tab.DeliveryStatus.Length==0,"Confirmed user records release the pending footer");
  check(tab.Messages.All(m=>!m.PendingReceipt)&&tab.Messages[^1].Speaker=="나","only matching original messages remove the unconfirmed submission status");
  tab.ConfirmSent("echo",1,"Same text",Array.Empty<string>());check(tab.Messages.Count==4,"later identical send cannot match an already consumed record");
  tab.Accept(frame,new("other",Array.Empty<ConversationMessage>(),false));check(tab.Messages.Count==0,"confirmed identity change cannot display an old conversation echo");
  tab.ConfirmSent("echo",3,"Late attachment",["report.txt"]);
  check(tab.Messages.Count==0,"an acknowledgement arriving after a thread switch stays off the other thread");
  tab.Accept(frame,second);
  check(tab.Messages.Count==5&&tab.Messages.Count(m=>m.PendingReceipt)==2&&tab.Messages[^1].Text.Contains("report.txt"),"returning to the conversation restores pending receipts and attachment names");
  var recover=new DesktopTab(target);recover.Accept(frame,original);
  ChatRow Missed(){
   recover.ConfirmSent("echo",1,"Same text",[]);
   var row=recover.Messages[^1];
   check(!row.ShowRestore&&!recover.RestoreText(row),"no recovery action during normal acknowledgement");
   recover.RefreshDelivery(Environment.TickCount64+8100);
   return row;
  }
  var missing=Missed();
  recover.Draft="Writing";check(!recover.RestoreText(missing)&&recover.Draft=="Writing","new draft stays untouched");
  recover.Draft="";recover.Attachments.Add("draft.txt");
  check(!recover.RestoreText(missing),"recovery cannot mix into an attachment draft");recover.Attachments.Clear();
  recover.Accept(frame,new("other",[],false));check(!recover.RestoreText(missing),"no recovery across tabs or changed thread");
  recover.Accept(frame,original);recover.RefreshDelivery(Environment.TickCount64+8100);
  check(!recover.RestoreText(missing)&&recover.RestoreText(recover.Messages[^1])&&recover.Draft=="Same text"&&recover.Messages.Count==1,"only current pending row moves into the original composer");
  recover.Accept(frame,first);
  check(recover.Draft==""&&recover.Messages.Count==2&&!recover.Messages[^1].PendingReceipt,"late confirmation clears only untouched restoration and displays one original");
  recover.Accept(frame,original);missing=Missed();
  check(recover.RestoreText(missing),"missing message restores once");recover.Draft+=" edited";recover.Accept(frame,first);
  check(recover.Draft=="Same text edited","late confirmation never clears subsequent edits");
  var beforeAck=new DesktopTab(target);beforeAck.Accept(frame,first);beforeAck.ConfirmSent("echo",1,"Same text",Array.Empty<string>());check(beforeAck.Messages.Count==2,"record arriving before send acknowledgement is not duplicated");
  check(SentEchoes.Matches("[Image #1] Caption",new("t",1,"Caption",new[]{"photo.png"},-1)),"image caption can reconcile its confirmed echo");
 }
}
