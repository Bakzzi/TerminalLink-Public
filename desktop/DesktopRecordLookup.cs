namespace TerminalLink;

internal sealed class DesktopRecordLookup {
 internal sealed record Result(Conversation Record,bool VerifiedByLatestTurn){
  internal bool Matches(ConsoleFrame frame)=>LocalDaemonFeed.Compatible(frame,Record)&&
   (!VerifiedByLatestTurn||LocalDaemonFeed.DesktopMatchesLatestTurn(frame,Record));
 }
 static readonly SemaphoreSlim readers=new(2,2);
 readonly object sync=new();
 string key="";
 Task<Result?>? pending;
 internal Task? Pending {get{lock(sync)return pending;}}
 CancellationTokenSource? search;
 Result? verified;
 bool completed;
 long nextAttempt;
 ConsoleFrame? displayFrame;
 Conversation? displayOriginal,displayRecord;
 long displayChecked=-3000;

 internal void Reset(){lock(sync){CancelPending();key="";verified=null;completed=false;nextAttempt=0;displayFrame=null;displayOriginal=displayRecord=null;displayChecked=-3000;}}
 internal void CancelPending(){lock(sync){
  if(search is {} old&&pending is {} discarded){
   old.Cancel();
   _=discarded.ContinueWith(task=>{_=task.Exception;old.Dispose();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
   search=null;
  }
  pending=null;
 }}

 internal Conversation? ForDisplay(ConsoleFrame frame,Conversation? ordinary){
  if(ordinary?.source!="unavailable")return ordinary;
  long now=Environment.TickCount64;
  lock(sync){
   if(now-displayChecked<3000&&displayFrame?.title==frame.title)
    return displayRecord!=null&&(ReferenceEquals(displayFrame,frame)||displayFrame.SameAs(frame))?displayRecord:ordinary;
   displayChecked=now;
  }
  var original=LocalDaemonFeed.ReadViewportDisplay(frame);
  lock(sync){
   if(displayChecked!=now)return ordinary;
   displayFrame=frame;
   if(!ReferenceEquals(original,displayOriginal)){
    // Display-only evidence cannot confirm an empty request queue.
    displayOriginal=original;displayRecord=original==null?null:original with{requests=null};
   }
   return displayRecord??ordinary;
  }
 }

 internal (Conversation? Record,bool Loading) Observe(string current,Func<CancellationToken,Task<Result?>> start,Func<Result,bool> matches){
  lock(sync){
   if(key!=current){Reset();key=current;}
   if(pending is {IsCompleted:true}){
    verified=null;
    bool superseded=false;
    if(pending.IsCompletedSuccessfully){if(pending.Result is {} result){if(matches(result))verified=result;else superseded=true;}}
    else _=pending.Exception;
    pending=null;search?.Dispose();search=null;completed=!superseded;nextAttempt=Environment.TickCount64+(superseded?0:3000);
   }
   if(verified!=null&&!matches(verified)){verified=null;nextAttempt=0;completed=false;}
   if(pending==null&&Environment.TickCount64>=nextAttempt){
    search=new();
    try{pending=start(search.Token);}catch{search.Dispose();search=null;throw;}
   }
   return(verified?.Record,verified==null&&!completed);
  }
 }

 internal static Task<Result?> Start(ConsoleFrame frame,string identity,CancellationToken ct)=>Task.Run(async()=>{
  // The regular catalog remains independent. Bound the extra work when the user switches tabs quickly.
  await readers.WaitAsync(ct);
  try{ct.ThrowIfCancellationRequested();return LocalDaemonFeed.ReadDesktopTab(frame,identity);}
  finally{readers.Release();}
 },ct);

 internal static Conversation Waiting(ConsoleFrame frame)=>new("loading:"+frame.session,[],false,[],"unavailable",true,"loading");
}
