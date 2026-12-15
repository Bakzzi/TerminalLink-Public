#if TESTING || DESKTOP
using System.Text.Json;
namespace TerminalLink;
internal static class NativeMessageChecks {
 internal static void Run(Action<bool,string> check){
  static JsonElement J(object value)=>JsonSerializer.SerializeToElement(value);
  var command=J(new{kind="message",request="fixture",text="한글 message\r\nSecond line 👋"});
  const string menu="Update Model Permissions\n  1. Ask for approval\n› 4. Read Only\n\n  enter select · esc back";
  foreach(string selection in new[]{menu,menu.Replace("Update Model Permissions","Select Model and Effort").Replace("›","»"),"Select Reasoning Level for Model\n› 1. High\nenter apply · s session · esc back","Allow full access?\n› 1. Yes\n2. No\nPress enter to confirm or esc to cancel"}){
   check(ConsoleNative.ActiveSelection(selection),"live native selection owns Enter");
  }
  foreach(string normal in new[]{"",menu+"\n› partial draft",menu+"\n› Ask Codex to do anything\nGPT","Permission selection requested: Read Only\n› Ask Codex to do anything","› 1. text\nenter select · esc back","Update Model Permissions\n› /permissions\nenter select · esc back"}){
   check(!ConsoleNative.ActiveSelection(normal),"no text veto for normal input, stale choices or incomplete screen");
  }
  foreach(string marker in new[]{"› 1. Yes, continue anyway\n  2. Cancel","  1. Yes, continue anyway\n› 2. Cancel"}){
   string overlay="   Enable full access?\n› Ask Codex to do anything    When Codex runs with full access\n"+marker+"\n    enter select · esc back";
   check(ConsoleNative.ActiveSelection(overlay)&&!ConsoleNative.ActiveSelection(overlay+"\n› current draft"),"centered permission confirmation owns Enter even over a visible prompt");
  }
  foreach(int opens in new[]{0,1}){
   var menuWrites=new List<JsonElement>();long tick=0;string reason="";
   var guarded=new OrderedNativeInput(m=>menuWrites.Add(m),()=>false,()=>{},()=>tick,ms=>tick+=ms);
   try{NativeMessageInput.Execute(m=>guarded.Send(m,()=>ConsoleNative.CheckDestination(menuWrites.Count==opens,m.Str("op")=="key")),command);}
   catch(ConsoleNative.SelectionActive){reason="before";}
   catch(NativeMessageInput.DeliveryUnconfirmed error){reason=error.Stage;}
   check(reason==(opens==0?"before":"SubmitUnconfirmed")&&menuWrites.Count==opens&&menuWrites.All(m=>m.Str("op")=="text"),"never approve or select via implicit Enter even if a menu opens during input");
  }
  var events=new List<JsonElement>();long now=0;bool live=true;int checks=0;
  void Current(){checks++;if(!live)throw new IOException("selected console closed");}
  var writer=new OrderedNativeInput(m=>events.Add(m.Clone()),()=>false,Current,()=>now,ms=>now+=ms);
  var result=J(NativeMessageInput.Execute(writer.Send,command));
  check(result.Bool("ok")&&result.Str("delivery")=="InputWritten"&&events.Count==2&&events[0].Str("text")=="한글 message\nSecond line 👋"&&events[0].Bool("literalNewlines")&&!events[0].Bool("bracketedPaste")&&events[1].Str("key")=="ENTER","local dispatch writes exact Unicode/multiline text then one Enter; ack means input written only");
  check(now==350&&checks==3,"acknowledged send uses terminal queue settlement and target lifetime checks");
  var expected=events.Select(e=>e.GetRawText()).ToArray();events.Clear();now=0;
  writer=new(m=>events.Add(m.Clone()),()=>false,Current,()=>now,ms=>now+=ms);
  writer.Send(J(new{op="text",text="한글 message\nSecond line 👋",literalNewlines=true,bracketedPaste=false}));writer.Send(J(new{op="key",key="ENTER"}));
  check(events.Select(e=>e.GetRawText()).SequenceEqual(expected),"terminal and conversation share the identical ordered native command sequence");
  // The API intentionally has no frame/history input: U+00BB, old U+203A,
  // missing cursor, repaint, clipped history and absent records cannot veto it.
  events.Clear();now=0;live=false;string stage="";
  try{NativeMessageInput.Execute(writer.Send,command);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
  check(stage=="PasteUnconfirmed"&&events.Count==0,"closed selected native target receives no input");
  live=true;events.Clear();writer=new(m=>{events.Add(m);live=false;},()=>false,Current,()=>now,ms=>now+=ms);stage="";
  try{NativeMessageInput.Execute(writer.Send,command);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
  check(stage=="SubmitUnconfirmed"&&events.Count==1&&events[0].Str("op")=="text","target closure after text reports submit uncertainty with no Enter or second send");
  live=true;int attempts=0;writer=new(_=>{attempts++;throw new IOException("OS write failed");},()=>false,Current,()=>now,ms=>now+=ms);stage="";
  try{NativeMessageInput.Execute(writer.Send,command);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
  check(stage=="PasteUnconfirmed"&&attempts==1,"a paste write failure may have written partially and never attempts Enter");
  events.Clear();writer=new(m=>{events.Add(m);if(m.Str("op")=="key")throw new IOException("partial Enter write");},()=>false,Current,()=>now,ms=>now+=ms);stage="";
  try{NativeMessageInput.Execute(writer.Send,command);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
  check(stage=="SubmitUnconfirmed"&&events.Count==2&&events[1].Str("key")=="ENTER","an uncertain native Enter is attempted only once");
  string draft="existing native draft: ";int enters=0;
  writer=new(m=>{if(m.Str("op")=="text")draft+=m.Str("text");else enters++;},()=>false,Current,()=>now,ms=>now+=ms);
  NativeMessageInput.Execute(writer.Send,J(new{request="fixture",text="appended"}));
  check(draft=="existing native draft: appended"&&enters==1,"ordinary input appends like terminal view and never clears the user's draft");
  now=0;events.Clear();int polls=0;
  writer=new(m=>events.Add(m),()=>++polls<4,Current,()=>now,ms=>now+=ms);
  NativeMessageInput.Execute(writer.Send,command);
  check(events.Count==2&&polls==6&&now==380,"busy native queue drains before a single Enter without retrying text");
  check(!NativeMessageInput.Handles("answer")&&!NativeMessageInput.Handles("request"),"notification replies and request decisions retain their separate original-target route");
  check(ConsoleNative.UsePaste(true,false,0)&&ConsoleNative.UsePaste(false,true,0x200)&&
   !ConsoleNative.UsePaste(false,true,0)&&!ConsoleNative.UsePaste(false,false,0x200),"SSH and VT Codex use paste framing; classic consoles and ordinary local shells do not");
  var parts=ConsoleNative.KeyEvents(events[0]);var enter=ConsoleNative.KeyEvents(events[1]);
  check(parts.Single(e=>e.Key==13&&e.Down==1).Flags==16&&enter.Length==2&&enter[0].Key==13&&enter[0].Down==1&&enter[0].Flags==0&&enter[0].Unicode=='\r'&&enter[1].Down==0,
   "Only embedded line breaks use Shift. Exactly one plain Enter follows the message");
  check(!ConsoleNative.HasKeyDown([new(){Type=2,Down=1},new(){Type=4,Down=1},enter[1]])&&ConsoleNative.HasKeyDown(enter),"Mouse, resize and key-up events are not outstanding input");
  events.Clear();now=0;
  writer=new(m=>events.Add(m),()=>now<2600,Current,()=>now,ms=>now+=ms);
  NativeMessageInput.Execute(writer.Send,command);
  check(events.Count==2&&now==2950,"A queue held over the old two-second deadline still drains before Enter");
  foreach(int stall in new[]{1,2}){
   events.Clear();now=0;stage="";
   writer=new(m=>events.Add(m),()=>events.Count==stall,Current,()=>now,ms=>now+=ms);
   try{NativeMessageInput.Execute(writer.Send,command);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
   check(stage=="SubmitUnconfirmed"&&events.Count==stall&&now<=4350,"Stalled text or Enter produces uncertainty without repeating input");
  }
  events.Clear();now=0;stage="";
  writer=new(m=>events.Add(m),()=>false,Current,()=>now,ms=>now+=ms);
  try{NativeMessageInput.Execute(m=>writer.Send(m,()=>{if(now>0)throw new IOException("SSH exited");}),command,true);}catch(NativeMessageInput.DeliveryUnconfirmed error){stage=error.Stage;}
  check(events.Count==1&&stage=="SubmitUnconfirmed","If the receiver exits during settlement Enter never reaches its parent shell");
  var stamp=DateTime.UtcNow.Ticks;
  using var first=OrderedNativeInput.ConsoleGate(Environment.ProcessId,stamp);
  using var same=OrderedNativeInput.ConsoleGate(Environment.ProcessId,stamp);
  using var different=OrderedNativeInput.ConsoleGate(Environment.ProcessId,stamp+1);
  using var pasted=new ManualResetEventSlim();using var proceed=new ManualResetEventSlim();
  var writes=new List<string>();
  var pending=Task.Run(()=>OrderedNativeInput.WhileWriting(first,()=>{
   writes.Add("text");pasted.Set();
   if(!proceed.Wait(TimeSpan.FromSeconds(5)))throw new TimeoutException();
   writes.Add("Enter");return true;
  }));
  try{
   if(!pasted.Wait(TimeSpan.FromSeconds(5)))throw new TimeoutException();
   bool busy=false;
   try{OrderedNativeInput.WhileWriting(same,()=>{writes.Add("wrong");return true;},0);}catch(OrderedNativeInput.WriterUnavailable){busy=true;}
   check(busy&&OrderedNativeInput.WhileWriting(different,()=>true,0),"Another worker cannot write the same terminal between text and Enter while other terminals remain usable");
  }finally{proceed.Set();pending.GetAwaiter().GetResult();}
  OrderedNativeInput.WhileWriting(same,()=>{writes.Add("next");return true;},0);
  check(writes.SequenceEqual(new[]{"text","Enter","next"}),"The next explicit write starts after the previous submission completes");
  // The remote reader can process text + Enter together despite the local gap.
  // Exercise actual native paste records and the receiver's burst/paste boundary.
  foreach(string text in new[]{"한글 message", "  first\nsecond 🐱\n", new string('a',4096)}){
   events.Clear();now=0;writer=new(m=>events.Add(m),()=>false,Current,()=>now,ms=>now+=ms);
   NativeMessageInput.Execute(writer.Send,J(new{request="remote-fixture",text}),remote:true);
   check(events.Count==2&&events[0].Bool("bracketedPaste")&&events[1].Str("key")=="ENTER","SSH uses explicit paste and exactly one submit for "+text.Length+" characters");
   var records=ConsoleNative.KeyEvents(events[0]);
   string wire=new(records.Select(r=>r.Unicode).ToArray());
   check(records.All(r=>r.Type==1&&r.Down==1&&r.Repeat==1)&&wire=="\x1b[200~"+text+"\x1b[201~","native SSH records preserve Unicode/whitespace/newlines inside paste boundaries");
   var delayed=new DelayedPasteReceiver();delayed.Receive(text+"\r");
   check(delayed.Submitted==null&&delayed.Draft==text+"\n","coalesced unframed input reproduces text stranded in the remote draft");
   string packet=wire+new string(ConsoleNative.KeyEvents(events[1]).Where(e=>e.Down==1).Select(e=>e.Unicode).ToArray());
   foreach(int width in new[]{1,5,32,packet.Length}){
    delayed=new();
    for(int i=0;i<packet.Length;i+=width)delayed.Receive(packet.Substring(i,Math.Min(width,packet.Length-i)));
    check(delayed.Submitted==text&&delayed.Draft==""&&delayed.Submits==1,"coalesced and fragmented input submits exactly once");
   }
  }
  bool rejected=false;try{ConsoleNative.RemotePasteEvents("escape\x1b[201~");}catch(IOException){rejected=true;}
  check(rejected,"user text cannot inject a paste terminator or another control sequence");
 }
 // Synthetic VT receiver. All chunks arrive within one burst, including the
 // final Enter. Explicit paste clears the burst even for split delimiters.
 sealed class DelayedPasteReceiver {
  internal string Draft="";internal string? Submitted;internal int Submits;
  bool pasted,burst;string escape="";
  internal void Receive(string chunk){
   foreach(char c in chunk){
    if(escape.Length!=0||c=='\x1b'){
     escape+=c;
     if(escape=="\x1b[200~"){pasted=true;escape="";}
     else if(escape=="\x1b[201~"){pasted=burst=false;escape="";}
    }else if(c=='\r'&&!pasted){
     if(burst)Draft+="\n";else{Submitted=Draft;Submits++;Draft="";}
    }else{Draft+=c;burst=!pasted;}
   }
  }
 }
}
#endif
