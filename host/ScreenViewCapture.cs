using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace TerminalLink;

internal sealed class ScreenViewCapture:IScreenViewBackend {
 delegate bool WindowCallback(nint window,nint state);
 [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,nint state);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint window,StringBuilder text,int length);
 [DllImport("user32.dll")] static extern nint GetWindow(nint window,uint command);
 [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point point,uint flags);
 [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window,int attribute,out int value,int bytes);
 [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode)] static extern bool WTSQuerySessionInformation(nint server,int session,int info,out nint data,out int length);
 [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint data);

 public bool Available {
  get{
   // An input desktop can still exist in a disconnected Windows session.
   const int currentSession=-1,connectState=8,active=0;
   if(!Native.DesktopAvailable()||!WTSQuerySessionInformation(0,currentSession,connectState,out var data,out int length))return false;
   try{return length==sizeof(int)&&Marshal.ReadInt32(data)==active;}finally{WTSFreeMemory(data);}
  }
 }

 // WGC rejected a form with a hidden owner, and a window touching the
 // monitor by a single pixel produced a black frame. Apply the same check
 // during discovery, before capture and after encoding. Never move the window.
 internal static bool HasArea(Rectangle bounds,Rectangle display){
  var area=Rectangle.Intersect(bounds,display);
  return area.Width>1&&area.Height>1;
 }
 internal static bool Visible(nint window){
  if(!Native.IsWindowVisible(window)||Native.IsIconic(window)||
     DwmGetWindowAttribute(window,14 /* DWMWA_CLOAKED */,out int cloaked,sizeof(int))!=0||cloaked!=0)return false;
  var owner=GetWindow(window,4 /* GW_OWNER */);
  if(owner!=0&&!Native.IsWindowVisible(owner))return false;
  var r=Native.Bounds(window);
  var bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
  return Screen.AllScreens.Any(s=>HasArea(bounds,s.Bounds));
 }

 public List<ScreenSource> Sources(CancellationToken token){
  Reset();
  var sources=new List<ScreenSource>();
  foreach(var screen in Screen.AllScreens.OrderByDescending(s=>s.Primary)){
   token.ThrowIfCancellationRequested();
   var bounds=screen.Bounds;
   var monitor=MonitorFromPoint(bounds.Location,0);
   if(monitor==0)continue;
   string label=$"모니터 {sources.Count+1} · {bounds.Width} × {bounds.Height}"+(screen.Primary?" · 주 화면":"");
   sources.Add(new("monitor",label,monitor,null,screen.DeviceName,bounds));
  }
  EnumWindows((window,_)=>{
   if(token.IsCancellationRequested||sources.Count>=ScreenView.MaxSources)return false;
   if(!Visible(window)||Native.GetWindowThreadProcessId(window,out var pid)==0||pid==Environment.ProcessId)return true;
   try{
    using var process=Process.GetProcessById((int)pid);
    if(!TerminalWindows.SameUser(process))return true;
    var text=new StringBuilder(128);
    if(GetWindowText(window,text,text.Capacity)==0)return true;
    string title=text.ToString().Replace('\r',' ').Replace('\n',' ').Trim();
    if(title.Length==0)return true;
    var owner=new TerminalWindow(window,(int)pid,title,process.ProcessName,process.StartTime.ToUniversalTime().Ticks);
    sources.Add(new("window",title,window,owner));
   }catch(Exception){/* Inaccessible or already gone. */}
   return true;
  },0);
  token.ThrowIfCancellationRequested();
  return sources;
 }

 static bool Current(ScreenSource source){
  if(source.Owner is { } window)return Visible(source.Handle)&&Native.Valid(window);
  return MonitorFromPoint(source.Bounds.Location,0)==source.Handle&&
   Screen.AllScreens.Any(screen=>screen.DeviceName==source.Device&&screen.Bounds==source.Bounds);
 }

 // Retain identity across frames (even if Windows reuses an HWND), never a
 // running capture session. Monitor/window closure invalidates the selection.
 GraphicsCaptureItem? item;
 ScreenSource? selected;
 volatile GraphicsCaptureItem? closed;
 void Closed(GraphicsCaptureItem sender,object args)=>closed=sender;
 void Reset(){
  if(item!=null)item.Closed-=Closed;
  item=null;selected=null;closed=null;
 }
 public void Dispose()=>Reset();

 public async Task<ScreenJpeg?> Capture(ScreenSource source,CancellationToken token){
  token.ThrowIfCancellationRequested();
  if(!Current(source))return null;
  if(!ReferenceEquals(source,selected)){
   Reset();
   item=WindowCapture.CreateItem(source.Handle,source.Owner==null);
   item.Closed+=Closed;
   selected=source;
  }
  var target=item!;
  if(closed==target)return null;
  var size=target.Size;
  if(size.Width<=0||size.Height<=0||(long)size.Width*size.Height>16*1024*1024)throw new IOException("Invalid dimensions");
  using var frame=await ReadOne(target,size,token);
  if(frame==null||target==closed||!Current(source))return null;
  var result=await Encode(frame,token);
  return target==closed||!Current(source)?null:result;
 }

 async Task<SoftwareBitmap?> ReadOne(GraphicsCaptureItem target,Windows.Graphics.SizeInt32 size,CancellationToken token){
  using var device=WindowCapture.CreateDevice();
  using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,size);
  using var session=pool.CreateCaptureSession(target);
  // Leave the Windows capture border enabled. Never focus, restore, or send
  // input to a window, and never replace a failed window with a desktop crop.
  token.ThrowIfCancellationRequested();
  if(!Available||target==closed)return null;
  session.StartCapture();
  while(target!=closed){
   token.ThrowIfCancellationRequested();
   using var frame=pool.TryGetNextFrame();
   if(frame!=null){
    if(frame.ContentSize.Width!=size.Width||frame.ContentSize.Height!=size.Height)throw new IOException("Resized");
    return await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface,BitmapAlphaMode.Ignore).AsTask(token);
   }
   await Task.Delay(16,token);
  }
  return null;
 }

 internal static async Task<ScreenJpeg> Encode(SoftwareBitmap bitmap,CancellationToken token){
  int longest=Math.Max(bitmap.PixelWidth,bitmap.PixelHeight);
  for(int edge=Math.Min(ScreenView.MaxEdge,longest);edge>=1;edge=edge*2/3){
   token.ThrowIfCancellationRequested();
   int width=Math.Max(1,bitmap.PixelWidth*edge/longest),height=Math.Max(1,bitmap.PixelHeight*edge/longest);
   using var stream=new InMemoryRandomAccessStream();
   var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId,stream).AsTask(token);
   encoder.SetSoftwareBitmap(bitmap);
   encoder.BitmapTransform.ScaledWidth=(uint)width;encoder.BitmapTransform.ScaledHeight=(uint)height;
   encoder.BitmapTransform.InterpolationMode=BitmapInterpolationMode.Fant;
   await encoder.FlushAsync().AsTask(token);
   if(stream.Size>ScreenView.MaxJpeg)continue;
   using var input=stream.GetInputStreamAt(0);
   using var reader=new DataReader(input);
   var bytes=new byte[(int)stream.Size];
   if(await reader.LoadAsync((uint)bytes.Length).AsTask(token)!=bytes.Length)throw new IOException("Incomplete image");
   reader.ReadBytes(bytes);
   return new(width,height,bytes);
  }
  throw new IOException("Image too large");
 }
}
