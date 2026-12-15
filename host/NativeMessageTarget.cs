using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;

// Both Windows writers use the same native target and the same selection policy.
// Explicit terminal keys and the dedicated command, approval and reply handlers
// do not use Submit. Enter on a selection is an action, not a text submission.
internal static partial class ConsoleNative {
 internal static bool UsePaste(bool ssh,bool codex,uint mode)=>ssh||(codex&&(mode&0x0200)!=0);
 static readonly Regex SelectedRow=new(@"^[›»]\s*\d{1,3}\.\s+\S",RegexOptions.CultureInvariant);
 static readonly Regex SelectionHint=new(@"^(?:enter (?:select|apply|default|confirm)(?:\s*[·•]\s*s session)?\s*[·•]\s*esc (?:back|cancel)|press enter to confirm or esc to cancel)\.?$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
 internal static bool ActiveSelection(string tail){
  var rows=tail.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
  if(rows.Length<3||!SelectionHint.IsMatch(rows[^1]))return false;
  // A centered access confirmation overlays the previous input prompt.
  // Its background can still contain a second › at the left edge.
  if(rows[^1].Equals("enter select · esc back",StringComparison.OrdinalIgnoreCase)&&
     rows.TakeLast(20).Any(line=>line.Contains("Enable full access?",StringComparison.OrdinalIgnoreCase))&&
     rows.TakeLast(6).Any(line=>line.Contains("1. Yes, continue anyway",StringComparison.Ordinal))&&
     rows.TakeLast(6).Any(line=>line.Contains("2. Cancel",StringComparison.Ordinal))&&
     rows.TakeLast(6).Any(line=>line.Contains("› 1. Yes, continue anyway",StringComparison.Ordinal)||line.Contains("› 2. Cancel",StringComparison.Ordinal)))return true;
  // Require a live option AND the matching action footer, not a quoted header,
  // a slash completion, a permission-change notice or a previous menu.
  bool selected=false;
  for(int i=rows.Length-2;i>=0;i--){
   var line=rows[i];
   if(line[0] is '›' or '»'){
    if(!SelectedRow.IsMatch(line)||selected)return false;
    selected=true;
   }
   if(line is "Update Model Permissions" or "Select Model and Effort" or "Advanced Reasoning" or "Select Approval Mode"||
      line.StartsWith("Select Reasoning Level for ",StringComparison.Ordinal)||
      line.StartsWith("Allow full access",StringComparison.OrdinalIgnoreCase)||
      line.StartsWith("Enable full access",StringComparison.OrdinalIgnoreCase))return selected;
  }
  return false;
 }

 static bool Selecting(IntPtr output){
  // Check only the active controls. Empty space below a short session
  // must not crop the menu. Never read scrollback, compare a draft, or
  // require a particular cursor, input prompt or successful screen read.
  if(!GetConsoleScreenBufferInfo(output,out var info))return false;
  int width=Math.Min(384,(int)info.Size.X),bottom=Math.Min(info.Size.Y-1,(int)info.Window.B);
  int top=Math.Max((int)info.Window.T,bottom-255);
  if(width<=0||top<0)return false;
  string suffix="";
  while(bottom>=top){
   int height=Math.Min(15360/width,bottom-top+1);
   var region=new Rect{L=0,T=(short)(bottom-height+1),R=(short)(width-1),B=(short)bottom};
   var cells=new Cell[width*height];
   if(!ReadConsoleOutputW(output,cells,new Coord((short)width,(short)height),new Coord(0,0),ref region)||
      region.B!=bottom||region.T!=bottom-height+1||region.R!=width-1||region.L!=0)return false;
   bottom-=height;
   string block=Decode(cells,width,height).TrimEnd();
   if(suffix.Length!=0)return ActiveSelection(block+"\n"+suffix);
   if(block.Length==0)continue;
   if(!SelectionHint.IsMatch(block[(block.LastIndexOf('\n')+1)..].Trim()))return false;
   if(ActiveSelection(block))return true;
   suffix=block;
  }
  return false;
 }

 internal sealed class SelectionActive():IOException("Codex 선택 메뉴가 열려 있어 메시지를 보내지 않았습니다. 터미널에서 선택을 마치거나 Esc로 닫아 주세요. 작성한 글은 그대로 있습니다.");
 internal static void CheckDestination(bool selecting,bool beforeEnter){
  if(!selecting)return;
  if(beforeEnter)throw new NativeMessageInput.DeliveryUnconfirmed("SubmitUnconfirmed",
   "입력 중 Codex 선택 메뉴가 열려 Enter를 보내지 않았습니다. 터미널에서 메뉴와 입력 내용을 확인해 주세요.",new IOException("Selection opened"));
  throw new SelectionActive();
 }

 static object Submit(IntPtr output,IntPtr handle,OrderedNativeInput ordered,JsonElement message){
  var peers=new uint[256];uint count=GetConsoleProcessList(peers,(uint)peers.Length);
  uint mode=GetConsoleMode(handle,out var flags)?flags:0;
  Process? receiver=null;bool paste=false;
  try{
   foreach(uint pid in peers.Take((int)Math.Min(count,(uint)peers.Length))){
    Process? process=null;
    try{
     process=Process.GetProcessById((int)pid);
     string name=process.ProcessName;
     bool ssh=name.Equals("ssh",StringComparison.OrdinalIgnoreCase);
     bool codex=name.Equals("codex",StringComparison.OrdinalIgnoreCase);
     if((ssh||codex)&&!process.HasExited){
      paste=UsePaste(ssh,codex,mode);
      receiver?.Dispose();receiver=process;process=null;
      if(ssh)break;
     }
    }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
    finally{process?.Dispose();}
   }
   void Check(bool beforeEnter){
    if(receiver==null)return;
    // A non-VT local CLI still owns its input. Never submit to its parent
    // if this receiver goes away during the text/Enter gap.
    bool selecting=Selecting(output);
    uint n=GetConsoleProcessList(peers,(uint)peers.Length);
    if(receiver.HasExited||n>0&&n<=peers.Length&&!peers.AsSpan(0,(int)n).Contains((uint)receiver.Id))
     throw new IOException("입력 대상이 종료되거나 터미널에서 분리됐습니다.");
    CheckDestination(selecting,beforeEnter);
   }
   return NativeMessageInput.Execute(m=>ordered.Send(m,()=>Check(m.Str("op")=="key")),message,paste);
  }finally{receiver?.Dispose();}
 }
}
