using System.Text.Json;
using System.Text.RegularExpressions;
namespace TerminalLink;

// The selected terminal supplies its live frame. One read-only worker samples
// the remaining consoles and checks extra evidence when a compact frame misses.
// At most one extra pass is queued. A wake before WaitAsync is retained.
internal sealed class SelectionPulse {
 readonly SemaphoreSlim pulse=new(0,1);
 internal void Wake(){try{pulse.Release();}catch(SemaphoreFullException){}}
 internal Task<bool> Wait(int timeout,CancellationToken token)=>pulse.WaitAsync(timeout,token);
}

internal sealed partial class EventHub : IDisposable {
 internal sealed class Terminal {
  internal readonly ConsoleTarget Target;
  internal readonly ConfirmedModel Settings=new();
  ConsoleBridge? selected;
  internal ConsoleFrame? SelectedFrame=>Volatile.Read(ref selected) is {Closed:false} reader?reader.Latest:null;
  internal ConsoleFrame? SeenSelected;
  internal volatile ConsoleFrame? ObservedFrame;
  internal volatile Conversation? DisplayConversation;
  internal sealed record SelectedView(int Generation,Conversation? Original);
  volatile SelectedView? view;
  internal SelectedView? CurrentView=>view is {} v&&v.Generation==Selection?v:null;
  internal event Action? ViewChanged;
  internal bool HasViewListener=>ViewChanged!=null;
  internal void PublishView(int generation,Conversation? original){
   if(generation!=Selection)return;
   var prior=view;
   if(prior!=null&&prior.Generation==generation&&ReferenceEquals(prior.Original,original))return;
   view=new(generation,original);ViewChanged?.Invoke();
  }
  bool needFullSample;
  long expandedAt=-5000;
  readonly ConversationReader feed=new();int retry,selection;
  internal readonly PollCadence Poll=new();
  internal int ObservedSelection;
  internal int Selection=>Volatile.Read(ref selection);
  internal bool Retrying=>Volatile.Read(ref retry)!=0;
  internal bool Working;
  internal readonly bool FleetOnly;
  internal readonly FleetActivity Activity=new();
  internal void Retry()=>Interlocked.Exchange(ref retry,1);
  internal volatile Conversation? Conversation;internal Conversation? LastOriginal;
  internal AnswerRead? LatestAnswer,PublishedRead;
  internal string ReadThread="";
  internal string Thread="",RequestKey="",StateKey="";
  internal string ObservedText="",ObservedTitle="";
  internal long Sequence,MissingSince,Stamp,RepliedThrough;
  internal NotificationInput.Prompt? Prompt;
  internal bool Active;
  internal bool Selected=>Volatile.Read(ref selected)!=null;
  internal Terminal(ConsoleTarget target,bool fleetOnly=false){Target=target;FleetOnly=fleetOnly;}
  internal void Follow(ConsoleBridge reader){Volatile.Write(ref selected,reader);Interlocked.Increment(ref selection);}
  internal void Unfollow(ConsoleBridge reader){if(ReferenceEquals(Interlocked.CompareExchange(ref selected,null,reader),reader))Interlocked.Increment(ref selection);}
  internal long OriginalChange()=>!FleetOnly&&Guid.TryParse(Thread,out var id)?CodexPaths.Rollouts.ChangedSince(id):0;
  internal bool Busy=>Selected||Active||Working||MissingSince!=0;
  internal bool AskForFullEvidence(ConsoleFrame frame,long now){
   if(frame.complete||now-expandedAt<5000||FleetOnly&&expandedAt>=0)return false;
   needFullSample=true;return true;
  }
  internal bool NeedsFullSample(long now)=>needFullSample||Volatile.Read(ref retry)!=0||
   ObservedFrame is {complete:false}&&now-expandedAt>=20000+(Target.Pid%11)*1000;
  internal void FullSampleTaken(long now){needFullSample=false;expandedAt=now;}
  internal Conversation? Read(ConsoleFrame frame){
   if(Interlocked.Exchange(ref retry,0)!=0)feed.Retry();
   return feed.Read(frame);
  }
  internal Conversation? ForDisplay(ConsoleFrame frame,Conversation? ordinary)=>feed.ForDisplay(frame,ordinary);
 }
 internal sealed class PollCadence {
  internal long NextNative {get;private set;}
  long nextEvidence,retryNative,sourceChange;
  internal bool Changed(long originalChange)=>sourceChange!=originalChange;
  internal bool NativeDue(long now,long originalChange,bool expedited)=>now>=retryNative&&
   (now>=NextNative||Changed(originalChange)||expedited);
  internal bool EvidenceDue(long now,long originalChange,bool newFrame,bool expedited)=>
   now>=nextEvidence||Changed(originalChange)||newFrame||expedited;
  internal void Sampled(long now,bool busy,bool obtained,bool fleetOnly=false){
   NextNative=now+(fleetOnly||obtained&&!busy?4000:1000);
   retryNative=obtained?0:now+1000;
  }
  internal void Observed(long now,long originalChange,bool busy,bool remote,bool fleetOnly=false){
   sourceChange=originalChange;nextEvidence=now+(fleetOnly?4000:busy?2000:remote?4000:8000);
  }
 }
 sealed record Watch(string Id,Terminal Terminal,bool Full,int Priority,ConsoleFrame? SelectedAtStart);
 internal sealed record Notice(string type,string id,string title,Conversation conversation,long baselineSequence,NotificationInput.Prompt? prompt,bool active,string requestKey,long stamp,long repliedThrough=0,AnswerRead? readAnswer=null,IReadOnlyDictionary<long,string>? answerDigests=null);
 internal sealed record ReadEvent(string id,string thread,AnswerRead readAnswer){public string type=>"answerRead";}
 internal sealed record Entry(long sequence,object value);
 readonly object sync=new();
 readonly Dictionary<string,Terminal> terminals=new();
 readonly List<Entry> journal=new();
 readonly Func<List<TerminalWindow>> allowed;
 internal readonly AnswerReadStore Reads;
 readonly CancellationTokenSource life=new();
 readonly ConsoleSampler sampler=new();
 Task<ConsoleSampler.Sample[]>? inFlight;
 Watch[] pendingBatch=[];
 readonly Task worker;
 readonly SelectionPulse selectedReady=new();
 internal void WakeSelected()=>selectedReady.Wake();
 long sequence,stamp;int journalBytes;long lastDiscovery;
 internal Func<bool>? Monitor;
 internal readonly string Epoch=Guid.NewGuid().ToString("N");
 internal Action<Notice>? Notification;
 internal Action<ReadEvent>? ReadNotification;
 internal Action<string,Conversation?>? RequestObservation;
 internal EventHub(Func<List<TerminalWindow>> allowed,AnswerReadStore? reads=null){this.allowed=allowed;Reads=reads??new(null);worker=Task.Run(Loop);}
 internal Terminal Track(ConsoleTarget target){
  lock(sync){
   if(terminals.TryGetValue(target.Id,out var old)&&!old.FleetOnly)return old;
   // An observer never consumes a real watch slot or sets its event baseline.
   if(old==null&&terminals.Count>=32){
    var temporary=terminals.Values.FirstOrDefault(t=>t.FleetOnly);
    if(temporary==null)throw new IOException("공유 탭은 최대 32개입니다.");
    terminals.Remove(temporary.Target.Id);
   }
   return terminals[target.Id]=new Terminal(target);
  }
 }
 internal Notice[] Pending(string epoch,long after){lock(sync)return epoch==Epoch?journal.Where(x=>x.sequence>after).Select(x=>x.value).OfType<Notice>().ToArray():Array.Empty<Notice>();}
 internal long Head{get{lock(sync)return sequence;}}
 internal long Stamp(string id){lock(sync)return terminals.TryGetValue(id,out var t)?t.Stamp:0;}
 internal object Snapshot(){lock(sync)return new{type="eventSnapshot",epoch=Epoch,sequence,states=terminals.Values.Where(t=>!t.FleetOnly&&t.LastOriginal!=null).Select(t=>State(t,t.LastOriginal!.messages.Where(m=>m.role=="assistant"&&(m.phase=="final"||m.phase=="final_answer")).TakeLast(1).ToArray(),t.Sequence)).ToArray()};}
 internal object? Since(ref long after){lock(sync){if(after>sequence||journal.Count>0&&after<journal[0].sequence-1){after=sequence;return Snapshot();}long cursor=after;var items=journal.Where(x=>x.sequence>cursor).Take(32).ToArray();if(items.Length==0)return null;after=items[^1].sequence;return new{type="eventBatch",epoch=Epoch,sequence=after,events=items};}}
 internal static long ReplySequence(Conversation? conversation)=>ConversationReader.IsOriginal(conversation)?conversation!.messages.Where(m=>m.role=="user").Select(m=>m.sequence).DefaultIfEmpty().Max():0;
 static Notice State(Terminal t,ConversationMessage[] answers,long baseline)=>new("replyEvent",t.Target.Id,t.ObservedFrame?.title??t.Target.Name,new(t.Thread,answers.Select(DisplayText.Preview).ToArray(),false,t.LastOriginal?.requests??Array.Empty<QueuedQuestion>(),t.LastOriginal?.source??"record",t.LastOriginal?.readOnly??false),baseline,t.Prompt,t.Active,t.RequestKey,t.Stamp,t.RepliedThrough,t.PublishedRead,answers.GroupBy(a=>a.sequence).ToDictionary(g=>g.Key,g=>AnswerReadStore.Key(g.First()).digest));
 void Add(object item){journal.Add(new(++sequence,item));journalBytes+=JsonSerializer.SerializeToUtf8Bytes(item).Length;while(journal.Count>1&&(journal.Count>256||journalBytes>2*1024*1024)){journalBytes-=JsonSerializer.SerializeToUtf8Bytes(journal[0].value).Length;journal.RemoveAt(0);}}
 async Task Loop(){try{while(!life.IsCancellationRequested){
  var alerts=new List<Notice>();var reads=new List<ReadEvent>();
  await PollTerminals(alerts,reads);
  foreach(var update in reads)try{ReadNotification?.Invoke(update);}catch{}
  foreach(var alert in alerts)try{Notification?.Invoke(alert);}catch{}
  await selectedReady.Wait(500,life.Token);
 }}catch(OperationCanceledException){} }
 async Task PollTerminals(List<Notice> alerts,List<ReadEvent> reads){
  var permitted=allowed();
  if(Monitor?.Invoke()==true&&Environment.TickCount64-lastDiscovery>5000){lastDiscovery=Environment.TickCount64;foreach(var target in ConsoleNative.Targets(permitted).Take(32))try{Track(target);}catch(Exception)when(!life.IsCancellationRequested){}}
  KeyValuePair<string,Terminal>[] tracked;
  lock(sync){
   ExpireFleet(Environment.TickCount64);
   tracked=terminals.ToArray();
  }
  bool Permitted(Terminal t)=>t.FleetOnly
   ?LiveFleet(t)&&FleetDashboard.Shared(t.Target,permitted)&&t.Target.Valid
   :t.Target.Valid&&permitted.Any(w=>w.Handle==t.Target.Window.Handle&&w.Pid==t.Target.Window.Pid);
  var queue=new List<Watch>();long now=Environment.TickCount64;
  // A slow background discovery must not be ahead of the selected tab.
  foreach(var pair in tracked.OrderByDescending(p=>p.Value.Selected)){
   var t=pair.Value;
   try{
    if(!permitted.Any(w=>w.Pid==t.Target.OriginalWindow.Pid)){Forget(pair.Key,t);continue;}
    int selection=t.Selection;var selected=t.SelectedFrame;long change=t.OriginalChange();
    bool expedited=t.Retrying||selection!=t.ObservedSelection||!t.FleetOnly&&t.MissingSince!=0;
    bool full=t.NeedsFullSample(now)&&selected is not {complete:true};
    if(selected!=null){
     // The compact live reader keeps its frame when the full sampler produces
     // stronger evidence. Do not toggle between those two views every tick.
     bool newer=!ReferenceEquals(t.SeenSelected,selected);
     if(t.Poll.EvidenceDue(now,change,newer,expedited)){
      if(!Permitted(t)){Forget(pair.Key,t);continue;}
      var frame=newer?selected:t.ObservedFrame??selected;
      t.SeenSelected=selected;
      Observe(pair.Key,t,frame,change,selection,alerts,reads);
      full|=t.NeedsFullSample(now)&&selected is not {complete:true};
     }
     if(!full)continue;
    }else t.SeenSelected=null;
    if(inFlight!=null||!t.Poll.NativeDue(now,change,full||expedited))continue;
    // An overdue safety pass cannot starve behind newly changed busy tabs.
    int priority=t.Selected?0:t.FleetOnly?4:t.Poll.Changed(change)||now-t.Poll.NextNative>=4000?1:t.Busy||full?2:3;
    queue.Add(new(pair.Key,t,full,priority,selected));
   }catch(Exception)when(!life.IsCancellationRequested){}
  }
  if(inFlight==null){
   pendingBatch=queue.OrderBy(w=>w.Priority).ThenBy(w=>w.Terminal.Poll.NextNative).Where(w=>{
    if(Permitted(w.Terminal))return true;
    Forget(w.Id,w.Terminal);return false;
   }).Take(8).ToArray();
   if(pendingBatch.Length>0){
    var requests=pendingBatch.Select(w=>new ConsoleSampler.Request(w.Terminal.Target.Pid,w.Terminal.Target.Started,w.Full)).ToArray();
    inFlight=sampler.Read(requests,life.Token);
   }
   return;
  }
  if(!inFlight.IsCompleted)return;
  var batch=pendingBatch;
  var samples=(await inFlight).ToDictionary(s=>(s.pid,s.started));
  inFlight=null;pendingBatch=[];
  permitted=allowed();now=Environment.TickCount64;
  foreach(var watch in batch){
   var t=watch.Terminal;
   try{
    if(!Permitted(t)){Forget(watch.Id,t);continue;}
    bool obtained=samples.TryGetValue((t.Target.Pid,t.Target.Started),out var sample);
    int selection=t.Selection;var selected=t.SelectedFrame;
    var frame=PreferSample(selected,watch.SelectedAtStart,sample?.frame,watch.Full);
    bool changed=!ReferenceEquals(t.ObservedFrame,frame);
    if(watch.Full&&frame!=null&&frame.complete)t.FullSampleTaken(now);
    if(!obtained&&selected==null){t.Poll.Sampled(now,t.Busy,false,t.FleetOnly);continue;}
    if(selected!=null)t.SeenSelected=selected;
    long change=t.OriginalChange();
    if(t.Poll.EvidenceDue(now,change,changed,t.Retrying||selection!=t.ObservedSelection||t.MissingSince!=0))
     Observe(watch.Id,t,frame,change,selection,alerts,reads);
    t.Poll.Sampled(now,t.Busy,obtained&&frame!=null,t.FleetOnly);
   }catch(Exception)when(!life.IsCancellationRequested){}
  }
 }
 internal static ConsoleFrame? PreferSample(ConsoleFrame? selected,ConsoleFrame? selectedAtStart,ConsoleFrame? captured,bool full)=>
  selected!=null&&(captured==null||!full||!ReferenceEquals(selected,selectedAtStart))?selected:captured;
 static bool Working(ConsoleFrame frame)=>frame.text.AsSpan(Math.Max(0,frame.text.Length-2048)).Contains("esc to interrupt",StringComparison.OrdinalIgnoreCase);
 void Forget(string id,Terminal terminal){
  if(!terminal.FleetOnly)try{RequestObservation?.Invoke(id,null);}catch(Exception)when(!life.IsCancellationRequested){}
  lock(sync){
   if(life.IsCancellationRequested||!terminals.TryGetValue(id,out var tracked)||!ReferenceEquals(tracked,terminal))return;
   terminals.Remove(id);if(!terminal.FleetOnly)Add(new{type="replyWatchClosed",id});
  }
 }
 void Observe(string id,Terminal t,ConsoleFrame? frame,long change,int selection,List<Notice> alerts,List<ReadEvent> reads){
   if(t.Selection!=selection)return;
   if(!ReferenceEquals(t.ObservedFrame,frame))t.Working=frame!=null&&Working(frame);
   t.ObservedFrame=frame;
   // Disk/owner discovery can be slow. Never hold the connection's event-state
   // lock while reading an original record; publish the result atomically below.
   var conversation=frame!=null?t.Read(frame):null;
   if(!t.FleetOnly)CodexControls.Observe(conversation);
   if(frame!=null&&!ConversationReader.IsOriginal(conversation))t.AskForFullEvidence(frame,Environment.TickCount64);
   var display=t.Selected&&frame!=null?t.ForDisplay(frame,conversation):null;
   if(t.Selection!=selection)return;
   t.ObservedSelection=selection;
   t.DisplayConversation=display;
   if(frame!=null&&(t.SeenSelected!=null||!t.Selected&&t.HasViewListener))
    t.PublishView(selection,display??conversation);
   var latest=ReferenceEquals(t.LastOriginal,conversation)?t.LatestAnswer:AnswerReadStore.Latest(conversation);
   bool read=conversation!=null&&Reads.Contains(conversation.id,latest);
   if(!t.FleetOnly)RequestObservation?.Invoke(id,conversation);
   lock(sync){
   if(life.IsCancellationRequested||!terminals.TryGetValue(id,out var current)||!ReferenceEquals(t,current))return;
   t.Poll.Observed(Environment.TickCount64,change,t.Busy||!ConversationReader.IsOriginal(conversation),
    t.LastOriginal?.source=="remote"||conversation?.source=="remote",t.FleetOnly);
   t.Activity.Observe(frame,conversation,t.Working,Environment.TickCount64);
   if(frame==null){t.Conversation=null;return;}
   // Only verified original records may drive conversation notifications.
   // A temporary read miss is not a provider completion. Retain request and
   // notification identity until an authoritative record or closed console arrives.
   if(conversation==null||!ConversationReader.IsOriginal(conversation)){
    t.Conversation=conversation;
    return;
   }
   t.LatestAnswer=latest;
   var confirmedRead=read?latest:null;
   if(t.PublishedRead!=confirmedRead||t.ReadThread!=conversation.id){
    t.ReadThread=conversation.id;t.PublishedRead=confirmedRead;
    if(!t.FleetOnly&&confirmedRead!=null){var update=new ReadEvent(id,conversation.id,confirmedRead);Add(update);reads.Add(update);}
   }
   bool sameHistory=ReferenceEquals(t.LastOriginal?.messages,conversation.messages);
   if(ReferenceEquals(t.LastOriginal,conversation)&&frame.text==t.ObservedText&&frame.title==t.ObservedTitle&&t.MissingSince==0){
    t.Conversation=conversation;return;
   }
   bool sameThread=t.Thread==conversation.id;
   long lastSequence=sameHistory?t.Sequence:conversation.messages.Select(m=>m.sequence).DefaultIfEmpty().Max();
   long baseline=sameThread?t.Sequence:lastSequence;
   var answers=sameThread&&lastSequence>baseline?conversation.messages.Where(m=>m.sequence>baseline&&m.role=="assistant"&&(m.phase=="final"||m.phase=="final_answer")).ToArray():Array.Empty<ConversationMessage>();
   var prompt=NotificationInput.Parse(frame.text);
   var pending=conversation.requests??Array.Empty<QueuedQuestion>();
   if(prompt?.followup==true){var q=pending.FirstOrDefault(q=>NotificationInput.Compact(q.title)==NotificationInput.Compact(prompt.question));if(q==null)prompt=null;else if(prompt.choices.Length==0)prompt=NotificationInput.Parse(frame.text,q.title)??prompt;}
   if(prompt==null&&pending.Length>0){var q=pending[0];var choices=q.options.Length>0?q.options.Concat(new[]{"직접 입력"}).ToArray():Array.Empty<string>();prompt=new(q.title,choices,choices.Length>0?0:-1,true,true,choices.Length==0,"");}
   string requestKey=prompt?.followup==true?pending.FirstOrDefault(q=>NotificationInput.Compact(q.title)==NotificationInput.Compact(prompt.question))?.id??"":"";
   bool active=prompt!=null||Regex.IsMatch(frame.title,@"(?i)^\s*(?:\[[^\]]{1,12}\]\s*)?Action Required");
   if(!active&&t.Active){if(t.MissingSince==0)t.MissingSince=Environment.TickCount64;if(Environment.TickCount64-t.MissingSince<1800){active=true;prompt=t.Prompt;requestKey=t.RequestKey;}}else t.MissingSince=0;
   // A recorded user reply changes notification state even before the next answer exists.
   // Original sequences preserve the boundary when replies and answers arrive in one batch.
   long repliedThrough=sameHistory?t.RepliedThrough:ReplySequence(conversation);
   string stateKey=JsonSerializer.Serialize(new{conversation.id,repliedThrough,active,requestKey,question=prompt?.question,choices=prompt?.choices,followup=prompt?.followup,questionKind=prompt?.questionKind,pending});
   bool changed=stateKey!=t.StateKey;
   if(sameThread&&changed&&(active||t.Active))t.Activity.RequestChanged(Environment.TickCount64);
   t.Thread=conversation.id;t.Sequence=lastSequence;t.Conversation=conversation;t.LastOriginal=conversation;t.Prompt=prompt;t.Active=active;t.RequestKey=requestKey;t.RepliedThrough=repliedThrough;t.ObservedText=frame.text;t.ObservedTitle=frame.title;
   if(changed||answers.Length>0){
    t.StateKey=stateKey;
    if(!t.FleetOnly){t.Stamp=stamp=Math.Max(stamp+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());var notice=State(t,answers,baseline);Add(notice);alerts.Add(notice);}
   }
   }
 }
 public void Dispose(){life.Cancel();try{worker.Wait(5000);}catch{}try{inFlight?.Wait(1000);}catch{}sampler.Dispose();lock(sync){terminals.Clear();journal.Clear();}life.Dispose();}
}
