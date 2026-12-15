using System.Text.Json;
using TerminalLink;
using Windows.Graphics.Imaging;

if(args.SequenceEqual(new[]{"--generated-window"})){
 OwnedWindow.Check();
 return;
}
var display=new Rectangle(-1920,0,1920,1080);
if(ScreenViewCapture.HasArea(new(0,0,400,240),display)||ScreenViewCapture.HasArea(new(-1,0,400,240),display)||
   !ScreenViewCapture.HasArea(new(-300,100,400,240),display))throw new Exception("window and monitor intersection");
Console.WriteLine("PASS off-screen, one-pixel and partially visible window geometry");

static void Check(bool result,string name){if(!result)throw new Exception(name);}
static async Task<JsonElement> Reply(ScreenView view,string op="screenSources",string source=""){
 string requestId=Guid.NewGuid().ToString();
 var request=JsonSerializer.SerializeToElement(new{op,requestId,source});
 var response=JsonSerializer.SerializeToElement(await view.Reply(request,default));
 Check(response.Str("requestId")==requestId,"request correlation");
 return response;
}

var access=new ScreenViewAccess();
var camera=new Fake();
using var viewer=new ScreenView(access,camera);
Check((await Reply(viewer)).Str("code")=="disabled"&&camera.Lists==0&&camera.Reads==0,"default off");
access.Allow();
var catalog=await Reply(viewer);
var list=catalog.GetProperty("sources");
Check(list.GetArrayLength()==2&&list[0].Str("kind")=="monitor"&&list[1].Str("kind")=="window","both sources");
Check(!list[1].TryGetProperty("handle",out _)&&camera.Reads==0&&!access.Viewing,"opaque ids, no prefetch");
string first=list[0].Str("id"),second=list[1].Str("id");
using(var other=new ScreenView(access,new Fake())){
 Check((await Reply(other,"screenFrame",first)).Str("code")=="expired","cross connection");
}
Check((await Reply(viewer,"screenFrame","111")).Str("code")=="expired"&&camera.Reads==0,"raw handle");
var live=await Reply(viewer,"screenFrame",second);
Check(live.Str("type")=="screenFrame"&&live.Str("source")==second&&live.Str("jpeg")=="AQID"&&camera.Selected==222&&access.Viewing,"selected source only");
var permission=viewer.ReplyPermission;
await Reply(viewer,"screenFrame",first);
Check(camera.Selected==111&&camera.Delay>=360,"bounded capture rate");
access.Revoke();
Check(permission.IsCancellationRequested&&!access.Viewing,"revoke invalidates pending sends");
access.Allow();
Check((await Reply(viewer,"screenFrame",first)).Str("code")=="expired","regrant needs list");
string monitor=(await Reply(viewer)).GetProperty("sources")[0].Str("id");
camera.Closed=true;
Check((await Reply(viewer,"screenFrame",monitor)).Str("code")=="closed","closed window");
camera.Closed=false;
Check((await Reply(viewer,"screenFrame",monitor)).Str("code")=="expired","no fallback");
monitor=(await Reply(viewer)).GetProperty("sources")[0].Str("id");
camera.BeforeRead=access.Revoke;
Check((await Reply(viewer,"screenFrame",monitor)).Str("code")=="disabled","revoke in flight");
access.Allow();
monitor=(await Reply(viewer)).GetProperty("sources")[0].Str("id");
camera.BeforeRead=()=>camera.Available=false;
Check((await Reply(viewer,"screenFrame",monitor)).Str("code")=="locked"&&!access.Allowed,"lock in flight");
Console.WriteLine("PASS synthetic permission, lock, source isolation, closure, rate, cancellation");

using var bitmap=new SoftwareBitmap(BitmapPixelFormat.Bgra8,1440,2560,BitmapAlphaMode.Ignore);
var jpeg=await ScreenViewCapture.Encode(bitmap,default);
using var input=new MemoryStream(jpeg.Bytes);
using var decoded=new Bitmap(input);
Check(decoded.Width==900&&decoded.Height==1600&&jpeg.Bytes.Length<=ScreenView.MaxJpeg,"JPEG portrait shape and bound");
using var grain=new SoftwareBitmap(BitmapPixelFormat.Bgra8,1600,1600,BitmapAlphaMode.Ignore);
using var writer=new Windows.Storage.Streams.DataWriter();
var noisy=new byte[1600*1600*4];
new Random(11).NextBytes(noisy);
writer.WriteBytes(noisy);
grain.CopyFromBuffer(writer.DetachBuffer());
var reduced=await ScreenViewCapture.Encode(grain,default);
Check(reduced.Bytes.Length<=ScreenView.MaxJpeg&&reduced.Width<1600&&reduced.Height==reduced.Width,"oversized JPEG downscaled");
Console.WriteLine("PASS synthetic WinRT JPEG encode and decode, no desktop or window access");

sealed class Fake:IScreenViewBackend {
 public bool Available {get;set;}=true;
 public int Lists,Reads;
 public bool Closed;
 public nint Selected;
 public long Delay,last;
 public Action? BeforeRead;
 public List<ScreenSource> Sources(CancellationToken token){
  Lists++;
  return [new("monitor","screen",111),new("window","window",222)];
 }
 public Task<ScreenJpeg?> Capture(ScreenSource source,CancellationToken token){
  Reads++;Selected=source.Handle;
  long now=Environment.TickCount64;Delay=now-last;last=now;
  BeforeRead?.Invoke();
  return Task.FromResult<ScreenJpeg?>(Closed?null:new(100,80,[1,2,3]));
 }
 public void Dispose(){}
}
