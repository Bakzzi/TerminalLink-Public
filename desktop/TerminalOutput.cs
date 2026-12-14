using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Size=System.Windows.Size;
using TextBox=System.Windows.Controls.TextBox;
using FontFamily=System.Windows.Media.FontFamily;

namespace TerminalLink;

public sealed class TerminalOutput : TextBox {
 bool shown,recovering,triedFallback;
 internal bool Unavailable {get;private set;}
 internal event Action? DisplayChanged;

 internal void SetShown(bool value){shown=value;ApplyVisibility();}
 void ApplyVisibility()=>Visibility=shown&&!recovering&&!Unavailable?Visibility.Visible:Visibility.Collapsed;

 internal static bool FontAccessError(Exception error)=>error is UnauthorizedAccessException||error is COMException {HResult:unchecked((int)0x80070005)};

 internal bool RecoverFont(){
  if(Unavailable)return false;
  if(recovering)return true;
  recovering=true;
  Dispatcher.BeginInvoke(()=>{
   if(triedFallback)Unavailable=true;
   else{triedFallback=true;FontFamily=new FontFamily("Malgun Gothic, Segoe UI");}
   recovering=false;
   ApplyVisibility();
   InvalidateMeasure();
   DisplayChanged?.Invoke();
  },DispatcherPriority.Normal);
  return true;
 }

 protected override Size MeasureOverride(Size constraint){
  if(recovering||Unavailable)return default;
  try{return base.MeasureOverride(constraint);}
  catch(Exception error)when(FontAccessError(error)&&RecoverFont()){return default;}
 }

 protected override Size ArrangeOverride(Size size){
  if(recovering||Unavailable)return size;
  try{return base.ArrangeOverride(size);}
  catch(Exception error)when(FontAccessError(error)&&RecoverFont()){return size;}
 }
}
