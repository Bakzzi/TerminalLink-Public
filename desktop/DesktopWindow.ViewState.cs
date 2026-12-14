using System.Windows;
using System.Windows.Threading;
using Wpf=System.Windows.Controls;
using Media=System.Windows.Media;

namespace TerminalLink;

public partial class DesktopWindow {
 bool loadingComposer;
 long viewRevision;

 void LoadComposer(){
  loadingComposer=true;
  try{Composer.Text=selected?.View(terminalView).Draft??"";}
  finally{loadingComposer=false;}
 }

 void SetView(bool terminal){
  SaveVisiblePosition(true);
  changingScroll=true;
  terminalView=terminal;
  LoadComposer();
  ConversationButton.Background=ThemedWindow.Brush(terminal?"#282C30":"#34514F");
  TerminalButton.Background=ThemedWindow.Brush(terminal?"#34514F":"#282C30");
  Messages.Visibility=terminal?Visibility.Collapsed:Visibility.Visible;
  TerminalText.SetShown(terminal);Keys.Visibility=terminal?Visibility.Visible:Visibility.Collapsed;
  UpdateTerminalDisplay();
  AttachButton.Visibility=terminal?Visibility.Collapsed:Visibility.Visible;
  ComposerHint.Text=terminal?"터미널에 입력할 내용을 입력하세요":"메시지를 입력하세요";
  ShowSelectedView();
  AttachmentLabel();
 }

 void ShowSelectedView(){
  if(terminalView)TerminalText.Text=selected?.Frame?.text??"터미널 내용을 기다리고 있습니다.";
  RenderState();
  if(selected is {} tab)RestoreView(tab,terminalView);
  else{viewRevision++;changingScroll=false;}
 }

 void SetTerminalText(string text,bool bottom=false){
  if(selected is not {} tab||!terminalView)return;
  SaveVisiblePosition(true);
  changingScroll=true;
  if(bottom)tab.View(true).FollowLatest=true;
  TerminalText.Text=text;
  RestoreView(tab,true);
 }

 internal bool RecoverTerminalLayout(Exception error)=>terminalView&&TerminalOutput.FontAccessError(error)&&
  error.StackTrace?.Contains("MS.Internal.Text.TextInterface",StringComparison.Ordinal)==true&&TerminalText.RecoverFont();

 void UpdateTerminalDisplay()=>TerminalDisplayError.Visibility=terminalView&&TerminalText.Unavailable?Visibility.Visible:Visibility.Collapsed;

 void SaveVisiblePosition(bool anchor=false){
  if(changingScroll||selected is not {} tab||phoneView||inTray||!IsVisible)return;
  var view=tab.View(terminalView);
  if(terminalView){
   if(!TerminalText.IsVisible||TerminalText.ViewportHeight<=0)return;
   view.Offset=TerminalText.VerticalOffset;
   view.FollowLatest=TerminalText.ExtentHeight-TerminalText.ViewportHeight-view.Offset<4;
   if(anchor&&!view.FollowLatest){
    view.TerminalLine=TerminalText.GetFirstVisibleLineIndex();
    view.TerminalLineText=view.TerminalLine>=0?TerminalText.GetLineText(view.TerminalLine).TrimEnd('\r','\n'):"";
   }
   return;
  }
  scroll??=FindScroll(Messages);
  if(scroll==null||!Messages.IsVisible||scroll.ViewportHeight<=0)return;
  view.Offset=scroll.VerticalOffset;
  view.FollowLatest=scroll.ScrollableHeight-view.Offset<4;
  if(!anchor)return;
  view.Anchor=null;
  if(view.FollowLatest)return;
  foreach(var item in RealizedRows(Messages)){
   double top=item.TranslatePoint(new System.Windows.Point(),scroll).Y;
   if(item.DataContext is not ChatRow row||row.Sequence<=0||top+item.ActualHeight<=0||top>=scroll.ViewportHeight)continue;
   view.Anchor=row.Sequence;view.AnchorOffset=top;break;
  }
 }

 static IEnumerable<Wpf.ListBoxItem> RealizedRows(DependencyObject visual){
  for(int index=0;index<Media.VisualTreeHelper.GetChildrenCount(visual);index++){
   var child=Media.VisualTreeHelper.GetChild(visual,index);
   if(child is Wpf.ListBoxItem row){yield return row;continue;}
   foreach(var realized in RealizedRows(child))yield return realized;
  }
 }

 void RestoreView(DesktopTab tab,bool terminal){
  var view=tab.View(terminal);
  long revision=++viewRevision;
  changingScroll=true;
  Dispatcher.BeginInvoke(()=>{
   if(revision!=viewRevision)return;
   try{
    if(closing||selected!=tab||terminalView!=terminal||!ReferenceEquals(tab.View(terminal),view)||phoneView||inTray||!IsVisible)return;
    if(terminal)RestoreTerminalPosition(view);
    else RestoreConversationPosition(tab,view);
   }finally{changingScroll=false;UpdateLatestButton();AcknowledgeVisibleReply();}
  },DispatcherPriority.Loaded);
 }

 void RestoreTerminalPosition(DesktopViewState view){
  if(!TerminalText.IsVisible)return;
  try{
   if(view.FollowLatest){TerminalText.ScrollToEnd();return;}
   double offset=view.Offset;
   if(view.TerminalLine>=0&&view.TerminalLineText.Length>0){
    int found=UniqueTerminalLine(TerminalText.Text,view.TerminalLineText);
    if(found>=0&&found!=view.TerminalLine){
     int index=TerminalText.GetCharacterIndexFromLineIndex(found);
     if(index>=0){var rect=TerminalText.GetRectFromCharacterIndex(index);if(!rect.IsEmpty&&rect.Height>0)offset+=(found-view.TerminalLine)*rect.Height;}
    }
   }
   TerminalText.ScrollToVerticalOffset(Math.Max(0,offset));
  }catch(Exception error)when(TerminalOutput.FontAccessError(error)&&TerminalText.RecoverFont()){}
 }

 static int UniqueTerminalLine(string text,string expected){
  int found=-1,line=0,start=0;
  while(start<text.Length){
   int end=text.IndexOf('\n',start);if(end<0)end=text.Length;
   if(text.AsSpan(start,end-start).TrimEnd('\r').SequenceEqual(expected)){
    if(found>=0)return -1;
    found=line;
   }
   start=end+1;line++;
  }
  return found;
 }

 void RestoreConversationPosition(DesktopTab tab,DesktopViewState view){
  Messages.UpdateLayout();
  scroll??=FindScroll(Messages);
  if(scroll==null)return;
  if(view.FollowLatest){
   if(Messages.Items.Count>0)Messages.ScrollIntoView(Messages.Items[^1]);
   scroll.ScrollToEnd();Messages.UpdateLayout();return;
  }
  if(view.Anchor is long sequence&&tab.Messages.FirstOrDefault(row=>row.Sequence==sequence) is {} match){
   Messages.ScrollIntoView(match);Messages.UpdateLayout();
   if(Messages.ItemContainerGenerator.ContainerFromItem(match) is Wpf.ListBoxItem container){
    double y=container.TranslatePoint(new System.Windows.Point(),scroll).Y;
    scroll.ScrollToVerticalOffset(scroll.VerticalOffset+y-view.AnchorOffset);
    Messages.UpdateLayout();return;
   }
  }
  scroll.ScrollToVerticalOffset(view.Offset);
  Messages.UpdateLayout();
 }
}
