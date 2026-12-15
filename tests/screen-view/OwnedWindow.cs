using System.Diagnostics;
using TerminalLink;

sealed class OwnedWindow : Form {
 protected override bool ShowWithoutActivation=>true;
 protected override CreateParams CreateParams {
  get {var cfg=base.CreateParams;cfg.ExStyle|=0x8000000;return cfg;}
 }
 Color left=Color.FromArgb(20,200,130),right=Color.FromArgb(200,60,30);
 protected override void OnPaint(PaintEventArgs e){
  using var b1=new SolidBrush(left);using var b2=new SolidBrush(right);
  e.Graphics.FillRectangle(b1,0,0,200,240);
  e.Graphics.FillRectangle(b2,200,0,200,240);
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
 // Only an explicit local run may allocate this two-color test window.
 // Never enumerate, activate or capture any existing window or monitor.
 internal static void Check(){
  Thread thread=new(Run);
  thread.SetApartmentState(ApartmentState.STA);
  thread.Start();
  thread.Join();
 }
 static void Run(){
  Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
  using var w=new OwnedWindow {FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
   Location=new Point(SystemInformation.VirtualScreen.Left-399,SystemInformation.VirtualScreen.Top-239),ClientSize=new Size(400,240),ShowInTaskbar=false,Text="synthetic"};
  w.Shown+=async (_,_)=>{
   try{
    var area=Screen.PrimaryScreen!.WorkingArea;
    // HWND_BOTTOM and SWP_NOACTIVATE keep the user's window in front.
    async Task MoveTo(int x,int y){
     if(!SetWindowPos(w.Handle,1,x,y,400,240,0x0010))throw new Exception("test window placement");
     w.Invalidate();w.Update();await Task.Delay(180);w.Refresh();
    }
    await MoveTo(area.Left+area.Width/2,area.Top+area.Height/2);
    if(ScreenViewCapture.Visible(w.Handle))throw new Exception("hidden owner was listed");
    w.ShowInTaskbar=true;
    await MoveTo(SystemInformation.VirtualScreen.Left-399,SystemInformation.VirtualScreen.Top-239);
    if(ScreenViewCapture.Visible(w.Handle))throw new Exception("one pixel was listed");
    await MoveTo(area.Left+area.Width/2,area.Top+area.Height/2);
    Console.WriteLine("PASS hidden owner and edge-only test windows excluded");
    using var self=Process.GetCurrentProcess();nint handle=w.Handle;
    if(Native.GetWindowThreadProcessId(handle,out uint ownerId)==0||ownerId!=self.Id)throw new Exception("own test window required");
    var target=new TerminalWindow(handle,self.Id,w.Text,self.ProcessName,self.StartTime.ToUniversalTime().Ticks);
    var source=new ScreenSource("window","generated sample",handle,target);
    using var camera=new ScreenViewCapture();
    if(!camera.Available)throw new Exception("No active desktop");
    for(int trial=0;trial<2;++trial){
     if(trial==1){(w.left,w.right)=(w.right,w.left);w.Refresh();await Task.Delay(200);}
     using var cts=new CancellationTokenSource(3500);
     var jpg=await Task.Run(()=>camera.Capture(source,cts.Token));
     if(jpg==null)throw new Exception("empty");
     using var s=new MemoryStream(jpg.Bytes);using var img=new Bitmap(s);
     if(img.Size!=w.ClientSize||img.Width!=jpg.Width||img.Height!=jpg.Height)throw new Exception("size mismatch "+img.Size);
     void AssertColor(int x,Color expected){
      var pixel=img.GetPixel(x,120);
      if(Math.Abs(pixel.R-expected.R)+Math.Abs(pixel.G-expected.G)+Math.Abs(pixel.B-expected.B)>24)
       throw new Exception("frame color mismatch "+pixel);
     }
     AssertColor(100,w.left);AssertColor(300,w.right);
     Console.WriteLine($"PASS owned HWND frame {trial+1}: {jpg.Width}x{jpg.Height} {jpg.Bytes.Length} bytes, colors match");
    }
    await MoveTo(SystemInformation.VirtualScreen.Left-800,SystemInformation.VirtualScreen.Top-500);
    if(await Task.Run(()=>camera.Capture(source,default))!=null)throw new Exception("off-screen window returned pixels");
    Console.WriteLine("PASS no image after generated window moved outside all monitors");
    w.Hide();
    if(await Task.Run(()=>camera.Capture(source,default))!=null)throw new Exception("hidden window returned pixels");
    Console.WriteLine("PASS no image after generated window hidden");
   }catch(Exception e){Console.WriteLine(e.ToString());Environment.ExitCode=1;}
   finally{w.Close();}
  };
  Application.Run(w);
 }
}
