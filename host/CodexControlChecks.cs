using System.Text.Json;
namespace TerminalLink;
internal static class CodexControlChecks {
 internal static void Run(Action<bool,string> check){
  long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  string account=Guid.NewGuid().ToString("N");
  var catalog=CodexControls.Catalog(JsonSerializer.SerializeToElement(new{identity=account,models=new object[]{
   new{slug="gpt-first",visibility="list",supported_reasoning_levels=new[]{new{effort="low"},new{effort="xhigh"},new{effort="bad input"}}},
   new{slug="gpt-hidden",visibility="hide",supported_reasoning_levels=Array.Empty<object>()},
   new{slug="gpt-foo\nexit",visibility="list",supported_reasoning_levels=Array.Empty<object>()}}}));
  check(catalog.key.Length==64&&catalog.models.Length==1&&catalog.models[0].efforts.SequenceEqual(["low","xhigh"]),"only safe visible models and supported levels cross the control boundary");
  Conversation Tab(string id,int percent,long time)=>new(id,[],false,source:"remote",weeklyUsage:new(percent,now+1000,time),model:"gpt-first",reasoningEffort:"low"){
   RemoteCatalog=catalog,PrimaryUsage=new(percent+1,now+500,time)
  };
  var older=Tab("remote:a",43,now-150);
  var latest=Tab("remote:b",56,now-5) with{model="gpt-second"};
  CodexControls.Observe(latest);
  CodexControls.Observe(older);
  var panel=CodexControls.For(older,null);
  check(panel.weekly?.usedPercent==56&&panel.primary?.usedPercent==57&&panel.model=="gpt-first","out of order updates share the latest quota only, not the model");
  var firstPage=JsonSerializer.SerializeToElement(new ConversationPages().Update(CodexControls.ForDisplay(older),true,null));
  check(firstPage.GetProperty("weeklyUsage").GetProperty("usedPercent").GetInt32()==56&&older.weeklyUsage?.usedPercent==43,
   "first page carries shared quota without modifying the original or waiting for mobile polling");
  using(var otherProcess=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(@"Local\TerminalLink.Quota.v1."+catalog.key))
  using(var shared=otherProcess.CreateViewAccessor(0,48)){
   check(shared.ReadDouble(0)==56&&shared.ReadDouble(24)==57,"both windows are visible outside the in-process cache");
   shared.Write(0,63d);shared.Write(16,now-1);
   var recent=Tab("remote:c",57,now-2);
   check(CodexControls.For(recent,null).weekly?.usedPercent==63,"a newer sample from another Windows reader wins over local observations");
  }
  var other=older with{RemoteCatalog=new(Guid.NewGuid().ToString("N"),[])};
  check(CodexControls.For(other,null).weekly?.usedPercent==43,"independent account quota is not overwritten");
  var switched=CodexControls.Transition(CodexControls.Transition(catalog,new("",[])),new(Guid.NewGuid().ToString("N"),[]));
  check(CodexControls.For(older with{RemoteCatalog=switched},null).weekly==null,"an account change through a partial cache cannot republish old account samples");
  check(CodexControls.For(older with{RemoteCatalog=null},null).weekly?.usedPercent==43,"unknown account never imports a local quota for SSH");
  check(CodexControls.For(older with{RemoteCatalog=null,weeklyUsage=new(44,now-1,now-50)},null).weekly==null,"expired windows disappear");
  check(CodexControls.Newer(panel.weekly,new(67,now+200,now+900),now)==panel.weekly,"future observations cannot poison quota updates");
  check(!JsonSerializer.Serialize(older).Contains(catalog.key),"profile fingerprint never enters conversation JSON");
  var frame=new ConsoleFrame("fixture","» Ask Codex to do anything\n GPT-first xhigh · work\n ? for shortcuts",80,3,2,0,[]);
  check(CodexControls.For(older,frame).effort=="xhigh","footer confirms a new setting before the next turn");
  check(CodexControls.For(older,frame with{text="GPT-first xhigh · example\n› Ask Codex to do anything"}).effort=="low","transcript text cannot override the model");
  var changed=frame with{text="• Model changed to gpt-first xhigh for this session only\n\n› Ask Codex to do anything\n GPT-first low · work",cursorY=2};
  check(CodexControls.For(older,changed).effort=="xhigh"&&CodexControls.Applied(changed,"gpt-first","xhigh"),"the live session notice survives a delayed footer");
  check(!CodexControls.Applied(changed,"gpt-first","low"),"the stale footer cannot also confirm the opposite of a live session notice");
  var confirmed=new ConfirmedModel();
  confirmed.Confirm(older.id,older,new("gpt-first","xhigh",100));
  var lowFrame=frame with{text=frame.text.Replace("xhigh","low"),SampledAt=99};
  check(CodexControls.For(older,lowFrame,confirmed).effort=="xhigh"&&CodexControls.For(older,null,confirmed).effort=="xhigh",
   "a pre-command capture and an unchanged old turn cannot undo the native receipt");
  check(CodexControls.For(older with{id="other"},lowFrame,confirmed).effort=="low","a different original does not inherit a model override");
  check(CodexControls.For(older,changed with{SampledAt=101},confirmed).effort=="xhigh"&&
   CodexControls.For(older,lowFrame with{SampledAt=102},confirmed).effort=="low"&&
   CodexControls.For(older,changed with{SampledAt=101},confirmed).effort=="low",
   "a later manual selection can return to the original level without a late frame reverting it");
  var past=changed with{text=changed.text.Replace("\n\n","\n• later answer\n")};
  check(CodexControls.For(older,past).effort=="low"&&!CodexControls.Applied(past,"gpt-first","xhigh"),"old session notice cannot override later activity");
  var script=JsonSerializer.SerializeToElement(new{request="fixture",text="/model gpt-first --reasoning=xhigh"});
  CodexControls.CheckPanel(panel,script.Str("text"));
  bool rejected=false;try{CodexControls.CheckPanel(panel,"/model gpt-hidden");}catch(IOException){rejected=true;}
  check(rejected&&CodexControls.Allowed("/model --reasoning=low")&&!CodexControls.Allowed("/model gpt-first\n/exit")&&!CodexControls.Allowed("/exit"),"restrict CLI controls to current models and single allowlisted commands");
  var writes=new List<JsonElement>();
  void Write(JsonElement msg,Action? guard){guard?.Invoke();writes.Add(msg);}
  JsonElement Run(ConsoleFrame f,bool present=true)=>JsonSerializer.SerializeToElement(CodexControls.Execute(()=>f,Write,script,_=>present));
  check(!Run(frame with{text="» 초안\n GPT-first xhigh · work\n ? for shortcuts"}).Bool("ok")&&!Run(frame,false).Bool("ok")&&writes.Count==0,"command never consumes a native draft or writes to an exited session");
  var stale=JsonSerializer.SerializeToElement(new{request="fixture",text="/status",identity="old:session"});
  check(!JsonSerializer.SerializeToElement(CodexControls.Execute(()=>frame,Write,stale,_=>true)).Bool("ok")&&writes.Count==0,"first command never follows a changed welcome session");
  JsonElement Exercise(string text,params string[] screens){
   writes.Clear();
   ConsoleFrame Read(){
    string current=writes.Count==0?frame.text:screens[Math.Min(screens.Length,writes.Count)-1];
    return frame with{text=current,cursorY=Math.Max(0,Array.FindLastIndex(current.Split('\n'),s=>s.StartsWith('›')||s.StartsWith('»')))};
   }
   return JsonSerializer.SerializeToElement(CodexControls.Execute(Read,Write,JsonSerializer.SerializeToElement(new{request="fixture",text}),_=>true));
  }
  const string suggested="› /model  choose model\n\n» /model\n GPT-first low · work";
  const string choices="Select Model and Effort\n› 1. GPT-first-mini   small\n  2. GPT-first (current)   test\n enter select · esc back";
  string highlight=choices.Replace("› 1.","  1.").Replace("  2.","› 2.");
  const string levels="Select Reasoning Level for GPT-first\n› 1. Low (current)  short\n  2. Extra high  long\n enter default · s session · esc back";
  string high=levels.Replace("› 1.","  1.").Replace("  2.","› 2.");
  foreach(string intent in new[]{"/model gpt-first --reasoning=xhigh","/model --reasoning=xhigh"}){
   var result=Exercise(intent,suggested,choices,highlight,levels,high,frame.text);
   check(CodexSetting.Read(result) is {model:"gpt-first",effort:"xhigh",confirmedAt:>0},"the native receipt identifies the verified session setting");
   check(result.Bool("ok")&&writes.Select(x=>x.Str("op")=="text"?x.Str("text"):x.Str("key")).SequenceEqual(["/model","ENTER","DOWN","ENTER","DOWN","S"]),
    "only the exact highlighted item can apply with session scope, no model arguments enter chat");
  }
  var defaults=Exercise("/model gpt-first",suggested,choices,highlight,levels,lowFrame.text);
  check(CodexSetting.Read(defaults) is {model:"gpt-first",effort:"low"},"a model-only selection returns the actual native default");
  check(!Exercise("/model gpt-other",suggested,choices).Bool("ok")&&writes.Count==2,"missing model never selects an unrelated default");
  check(Exercise("/help","› Ask Codex to do anything\n? / esc close").Bool("ok")&&writes.Count==1&&writes[0].Str("text")=="?","shortcuts use the help key without Enter");
  check(Exercise("/status","› /status   show status\n\n› /status").Bool("ok")&&writes.Count==2&&writes[1].Str("key")=="ENTER","recognized plain command executes once");
  check(!CodexControls.Applied(frame with{text="GPT-first xhigh · old\n› Ask Codex to do anything",cursorY=1},"gpt-first","xhigh"),"old footer text cannot acknowledge a model change");
  var parser=new CodexFeed();
  void Add(object entry)=>parser.AddRecord(JsonSerializer.SerializeToUtf8Bytes(entry));
  Add(new{type="turn_context",payload=new{model="gpt-first",effort="persistent"}});
  Add(new{type="event_msg",timestamp=DateTimeOffset.FromUnixTimeSeconds(now),payload=new{type="token_count",rate_limits=new{limit_id="codex",primary=new{used_percent=21,window_minutes=300,resets_at=now+1000},secondary=new{used_percent=51,window_minutes=10080,resets_at=now+9000}}}});
  parser.Publish();
  check(parser.Snapshot is {weeklyUsage.usedPercent:51, PrimaryUsage.usedPercent:21,model:"gpt-first",reasoningEffort:"persistent"},"one JSONL sample records both usage windows plus independent model settings");
 }
}
