namespace TerminalLink;

internal static class StartInputChecks {
 internal static ConsoleFrame Welcome()=>new("fixture","  >_ OpenAI Codex (v0.162.1)\n     ~\\fresh-workspace\n\n  To get started, describe a task or try one of these commands:\n\n  /init - create an AGENTS.md file with instructions for Codex\n  /review - review any changes and find issues\n\n› Ask Codex to do anything\n\n  GPT-6.1-Sol xhigh · ~\\fresh-workspace\n  ← for agents · ? for shortcuts",100,12,2,8,Array.Empty<int>(),"fixture-console");
 internal static void Run(Action<bool,string> check){
  var initial=Welcome();
  check(DesktopStartInput.Welcome(initial with{text=initial.text.Replace("› ","» ")}),"current startup composer is recognized with U+00BB");
  check(DesktopStartInput.Welcome(initial)&&DesktopStartInput.Welcome(initial with{text=initial.text.Replace("fresh-workspace","another-project")}),"fresh Codex startup is recognized independently of folder or tab name");
  foreach(var invalid in new[]{initial with{text=initial.text.Replace("Ask Codex to do anything","Existing draft"),cursorX=16},initial with{text=initial.text.Replace("/review - review any changes and find issues","• Existing answer")},initial with{text=initial.text.Replace("/review - review any changes and find issues","› Older question")},initial with{text="› Ask Codex to do anything\n? for shortcuts",cursorY=0},initial with{text=initial.text.Replace("› Ask Codex to do anything","PS C:\\workspace> ")}})
   check(!DesktopStartInput.Welcome(invalid),"drafts, existing conversations, clipped viewports and shells cannot use the fresh-start path");
  string identity="native-fixture",draft="",sent="";int pasted=0,entered=0;
  ConsoleFrame Read()=>draft.Length==0?initial:initial with{text=initial.text.Replace("Ask Codex to do anything",draft),cursorX=draft.Length+2};
  void Paste(string value){pasted++;sent=draft=value;}
  DesktopStartInput.Submit(Read,_=>identity,"native-fixture","First task",()=>{},Paste,()=>entered++);
  check(sent=="First task"&&pasted==1&&entered==1,"first message verifies the same native TUI and pasted draft before exactly one Enter");
  void Reject(Action action,string name){bool rejected=false;try{action();}catch(IOException){rejected=true;}check(rejected&&entered==0,name);}
  draft="";pasted=entered=0;
  Reject(()=>DesktopStartInput.Submit(Read,_=>identity,"native-fixture","First task",()=>identity="replaced",Paste,()=>entered++),"a replaced TUI during ownership discovery cannot receive the first message");
  check(pasted==0,"identity change before pasting writes nothing");
  identity="native-fixture";draft="";pasted=entered=0;
  Reject(()=>DesktopStartInput.Submit(Read,_=>identity,"native-fixture","First task",()=>{},s=>{Paste(s);identity="replaced";},()=>entered++),"a TUI change after pasting never receives Enter");
  identity="native-fixture";draft="PC draft";pasted=entered=0;
  Reject(()=>DesktopStartInput.Submit(Read,_=>identity,"native-fixture","First task",()=>{},Paste,()=>entered++),"an existing terminal draft is preserved without input");
  check(pasted==0&&draft=="PC draft","refused startup preserves the user's existing draft");
  identity="native-fixture";draft="";pasted=entered=0;
  Reject(()=>DesktopStartInput.Submit(Read,_=>identity,"native-fixture","First task",()=>throw new IOException("catalog unavailable"),Paste,()=>entered++),"unverified original-record ownership blocks startup before input");
  check(pasted==0,"failed owner discovery sends no text");
  Reject(()=>DesktopStartInput.Submit(Read,_=>identity,"native-fixture","/status",()=>{},Paste,()=>entered++),"a startup slash command cannot masquerade as a submitted chat message");
  check(pasted==0,"startup command guidance leaves the native terminal untouched");
  const string thread="00000000-0000-4000-8000-000000000123",other="00000000-0000-4000-8000-000000000456";
  Conversation Chat(string id,string text)=>new(id,new[]{new ConversationMessage("user","",text,1)},false,readOnly:true);
  var old=new LocalDaemonFeed.Candidate("old.jsonl",Chat(other,"Hi"));
  var before=new LocalDaemonFeed.Catalog("owned-daemon",new[]{old},true);
  var fresh=new LocalDaemonFeed.Candidate("new.jsonl",Chat(thread,"Hi"));
  var after=before with{candidates=new[]{old,fresh}};
  var transcript=initial with{text="› Hi\n\n› Ask Codex to do anything\n? for shortcuts",cursorY=2};
  check(LocalDaemonFeed.DesktopMatchStart(before,after,transcript,"Hi")==fresh,"first-message binding excludes old conversations even when their text is identical");
  check(LocalDaemonFeed.DesktopMatchStart(before,after with{daemon="changed"},transcript,"Hi")==null,"daemon replacement cannot authorize the new original record");
  check(LocalDaemonFeed.DesktopMatchStart(before,after,transcript,"Different task")==null,"new records must contain exactly the submitted first message");
  check(LocalDaemonFeed.DesktopMatchStart(before,after,initial,"Hi")==null,"the welcome screen alone cannot identify a conversation record");
  var empty=before with{candidates=new[]{fresh with{conversation=fresh.conversation with{messages=Array.Empty<ConversationMessage>()}}}};
  check(LocalDaemonFeed.DesktopMatchStart(empty,empty with{candidates=new[]{fresh}},transcript,"Hi")==fresh,"a verified empty record can acquire its first submitted message");
  var duplicate=fresh with{path="duplicate.jsonl",conversation=fresh.conversation with{id=other}};
  var none=before with{candidates=Array.Empty<LocalDaemonFeed.Candidate>()};
  check(LocalDaemonFeed.DesktopMatchStart(none,none with{candidates=new[]{fresh,duplicate}},transcript,"Hi")==null,"simultaneous identical first messages remain ambiguous");
  var one=none with{candidates=new[]{fresh}};
  check(LocalDaemonFeed.DesktopInputEvidence(one,transcript,thread)?.candidates[0]==fresh,"a short complete unique question remains sendable after its original is bound");
  check(LocalDaemonFeed.DesktopInputEvidence(after,transcript,thread)==null,"a short question shared with another original still cannot authorize input");
  var complete=transcript with{title="Short exchange | fixture",
   text="› Hi\n\n• Hook failed\n  └ hook exited with code 1\n\n• Hello!\n  Worked for 2s • 8:54 AM\n\n› Ask Codex to do anything\n? for shortcuts",cursorY=8};
  var finished=fresh with{conversation=fresh.conversation with{messages=[new("user","","Hi",1),new("assistant","final_answer","Hello!",2)]}};
  var index=Path.GetTempFileName();
  try{
   string Row(string id)=>System.Text.Json.JsonSerializer.Serialize(new{id,thread_name="Short exchange"})+"\n";
   File.WriteAllText(index,Row(thread));
   check(ExactTurnDisplay.Find(complete,[finished],index)==finished,"a complete short indexed question and answer survive intervening tool noise");
   check(ExactTurnDisplay.Find(complete,[fresh],index)==null&&ExactTurnDisplay.Find(complete,[finished,finished],index)==null,"unanswered or ambiguous records cannot supply a short turn");
   foreach(var altered in new[]{complete with{title="Another conversation"},complete with{text=complete.text.Replace("Hello!","Hello")},
      complete with{text=complete.text.Replace("› Hi","› Hey")},complete with{text=complete.text.Replace("› Ask Codex to do anything","PS C:\\> ")}})
    check(ExactTurnDisplay.Find(altered,[finished],index)==null,"another title, partial turn or active shell cannot recover an unrelated original");
   check(ExactTurnDisplay.Find(complete,[finished with{conversation=finished.conversation with{requests=[new("q","Choose",["yes","no"])]}}],index)==null,"an unresolved question is not a completed short exchange");
   string report="/status\n\n  >_ OpenAI Codex (fixture)\n  Session:  "+thread+"\n\n";
   var status=complete with{text=complete.text.Replace("› Ask",report+"› Ask"),cursorY=complete.cursorY+report.Count(c=>c=='\n')};
   check(ExactTurnDisplay.Find(status,[finished],index)==finished,"a trailing status panel preserves the short exchange without becoming chat");
   check(ExactTurnDisplay.Find(status with{text=status.text.Replace(thread,other)},[finished],index)==null,"a conflicting session in a trailing status panel invalidates the exchange");
   check(ExactTurnDisplay.Find(complete,[finished],index,false)==null&&ExactTurnDisplay.Find(status,[finished],index,false)==finished,
    "an incomplete catalog requires independent evidence from the active TUI");
   var footer=complete with{text=complete.text+"\n  GPT-fixture · ~ · Short exchange · 100K window"};
   check(ExactTurnDisplay.Find(footer,[finished],index,false)==finished&&ExactTurnDisplay.Find(footer with{text=footer.text.Replace("Short exchange","Other")},[finished],index,false)==null,
    "the TUI footer must independently identify the indexed title when other writers are missing");
   File.AppendAllText(index,Row(other));
   check(ExactTurnDisplay.Find(complete,[finished],index)==null,"another indexed conversation with the same title prevents a short match");
  }finally{File.Delete(index);}
  var target=new ConsoleTarget(new(0,0,"fixture","WindowsTerminal"),1,1,"fixture");var tab=new DesktopTab(target);
  tab.Starting=true;tab.Accept(initial,null);check(tab.Error==""&&!tab.Ready,"first-message initialization does not flash a history-read failure");tab.Starting=false;
  tab.ConfirmStart("codex");tab.ConfirmStart("Hi");
  check(!tab.CanEcho(false)&&!tab.AwaitingFirstRecord&&tab.Messages.Count==0,"unbound shell writes cannot create chat rows or claim a first turn");
  tab.NewIdentity=identity;tab.ConfirmStart("Hi");
  check(tab.Messages.Count==0&&tab.AwaitingFirstRecord,"a first native write waits for its actual user record");
  tab.Accept(transcript,fresh.conversation);check(tab.Ready&&tab.Messages.Count==1&&tab.Messages[0].Source.phase!="sent","the verified first message appears once from its record");
  check(!tab.CanEcho(true)&&tab.CanEcho(false),"only a bound conversation view can show a temporary receipt");
  tab.Accept(transcript,null);tab.ConfirmSent(thread,1,"Shell input",[]);
  check(tab.Messages.Count==1,"temporary loss of the original retains history without echoing terminal input");
  tab.Accept(transcript,fresh.conversation with{messages=[new("user","","Hi",1),new("assistant","final_answer","Hello",2),new("user","","Hi",3)]});
  tab.ConfirmStart("Hi");
  check(tab.Messages.Count==3&&tab.Messages[1].Text=="Hello"&&tab.Messages[2].Text=="Hi"&&!tab.AwaitingFirstRecord,"identical real inputs stay separate in original order even with a late startup receipt");
 }
}
