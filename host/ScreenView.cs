using System.Text.Json;

namespace TerminalLink;

// Each explicit PC opt-in has its own lifetime. Unchecking and immediately
// rechecking must not resurrect a previous list or a pending frame.
internal sealed class ScreenViewAccess {
 readonly object gate=new();
 CancellationTokenSource? grant;
 long lastFrame;
 internal bool Allowed {get{lock(gate)return grant!=null;}}
 internal bool Viewing {get{lock(gate)return grant!=null&&lastFrame!=0&&Environment.TickCount64-lastFrame<4000;}}
 internal void Allow(){lock(gate)grant??=new();}
 internal void Revoke(){
  CancellationTokenSource? prior;
  lock(gate){prior=grant;grant=null;lastFrame=0;}
  prior?.Cancel();
  prior?.Dispose();
 }
 internal CancellationToken Permission(){lock(gate)return grant?.Token??new CancellationToken(true);}
 internal void Viewed(CancellationToken permission){
  lock(gate)if(grant?.Token==permission)lastFrame=Environment.TickCount64;
 }
}

internal sealed record ScreenSource(string Kind,string Label,nint Handle,TerminalWindow? Owner=null,string? Device=null,Rectangle Bounds=default);
internal sealed record ScreenJpeg(int Width,int Height,byte[] Bytes);
internal interface IScreenViewBackend:IDisposable {
 bool Available {get;}
 List<ScreenSource> Sources(CancellationToken token);
 Task<ScreenJpeg?> Capture(ScreenSource source,CancellationToken token);
}

// Owned by one authenticated, sequential fleet reader. Never accepts an HWND,
// monitor index, crop rectangle or other desktop coordinates from the wire.
internal sealed class ScreenView:IDisposable {
 internal static readonly ScreenViewAccess Access=new();
 internal const int MaxJpeg=512*1024,MaxEdge=1600,MaxSources=96;
 readonly IScreenViewBackend backend;
 readonly ScreenViewAccess access;
 readonly Dictionary<string,ScreenSource> sources=new();
 CancellationToken listPermission;
 long nextRequest;
 internal CancellationToken ReplyPermission {get;private set;}
 internal ScreenView():this(Access,new ScreenViewCapture()){}
 internal ScreenView(ScreenViewAccess access,IScreenViewBackend backend){this.access=access;this.backend=backend;}

 internal async Task<object> Reply(JsonElement msg,CancellationToken token){
  ReplyPermission=default;
  token.ThrowIfCancellationRequested();
  string op=msg.Str("op"),requestId=msg.Str("requestId");
  object Error(string code,string message)=>new{type="screenError",requestId,code,message};
  object Denied(){
   sources.Clear();
   return Error("disabled","PC 연결 프로그램에서 ‘화면 보기 허용’을 켠 뒤 목록을 새로고침하세요.");
  }
  object Locked(){
   access.Revoke();sources.Clear();
   return Error("locked","PC 화면에 접근할 수 없습니다. 잠금을 해제하고 PC에서 다시 허용하세요.");
  }
  if(requestId.Length>64)requestId="";
  if(op is not ("screenSources" or "screenFrame")||requestId.Length==0)
   return Error("invalid","화면 보기 요청이 올바르지 않습니다.");
  var permission=access.Permission();
  if(permission.IsCancellationRequested)return Denied();
  using var pending=CancellationTokenSource.CreateLinkedTokenSource(permission,token);
  var ct=pending.Token;
  try{
   // No timer produces frames. Throttle even when a peer submits requests in a burst.
   long delay=nextRequest-Environment.TickCount64;
   if(delay>0)await Task.Delay((int)delay,ct);
   nextRequest=Environment.TickCount64+400;
   ct.ThrowIfCancellationRequested();
   if(!backend.Available)return Locked();
   if(op=="screenSources"){
    sources.Clear();
    foreach(var entry in backend.Sources(ct).Take(MaxSources))
     sources.Add(Guid.NewGuid().ToString("N"),entry);
    var items=sources.Select(pair=>new{id=pair.Key,kind=pair.Value.Kind,label=pair.Value.Label}).ToArray();
    ct.ThrowIfCancellationRequested();
    if(!backend.Available)return Locked();
    listPermission=ReplyPermission=permission;
    return new{type="screenSources",requestId,sources=items};
   }
   string source=msg.Str("source");
   if(listPermission!=permission||!sources.TryGetValue(source,out var target))
    return Error("expired","화면 목록이 만료되었습니다. 목록을 다시 열어 선택하세요.");
   pending.CancelAfter(3500);
   var frame=await backend.Capture(target,ct);
   ct.ThrowIfCancellationRequested();
   if(!backend.Available)return Locked();
   if(frame==null){
    sources.Remove(source);
    return Error("closed","창을 볼 수 없거나 모니터가 변경됐어요. 창을 화면 안에 표시하고 목록을 다시 확인하세요.");
   }
   if(frame.Width is <1 or >MaxEdge||frame.Height is <1 or >MaxEdge||frame.Bytes.Length is <1 or >MaxJpeg)
    return Error("size","화면 크기를 줄인 뒤 다시 시도하세요.");
   access.Viewed(permission);
   ReplyPermission=permission;
   return new{type="screenFrame",requestId,source,width=frame.Width,height=frame.Height,jpeg=frame.Bytes};
  }catch(Exception) when(permission.IsCancellationRequested){return Denied();}
  catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
  catch(Exception){
   return Error("capture","화면을 가져오지 못했습니다. PC에서 창 상태와 화면 캡처 권한을 확인하세요.");
  }
 }
 public void Dispose(){sources.Clear();backend.Dispose();}
}
