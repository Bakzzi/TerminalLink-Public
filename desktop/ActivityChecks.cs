namespace TerminalLink;

internal static class ActivityChecks {
 internal static void Run(Action<bool,string> check){
  const string title="⠦ Example | User";
  ConsoleFrame Frame(string text,int cursor)=>new(title,text,100,30,2,cursor,Array.Empty<int>());
  var completed=Frame("• Finished answer\n\nWorked for 11m 43s · 1:06 PM\n\n› Ask Codex to do anything\n? for shortcuts",4);
  var target=new ConsoleTarget(new(0,0,"fixture","WindowsTerminal"),1,1,title);
  var tab=new DesktopTab(target);int changes=0;
  tab.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(DesktopTab.Name))changes++;};
  tab.ObserveTerminalState(completed);
  check(tab.Name=="Example | User"&&tab.Target.Name==title&&changes==1,"completed Codex screen hides stale title glyph without changing terminal identity");
  var active=Frame("Worked for 11m 43s\n\n› A new question\n\n◦ Working (2s · esc to interrupt)\n\n› Ask Codex to do anything",6);
  tab.ObserveTerminalState(active);
  check(tab.Name==title&&changes==2,"a new active turn restores the live title glyph");
  var newQuestion=Frame("Worked for 11m 43s\n\n› A new question\n\n› Ask Codex to do anything",4);
  check(!DesktopActivity.Completed(newQuestion),"a newer user message is not mistaken for an idle completed turn");
  var compacting=Frame("Worked for 11m 43s\n\n◦ Compacting context (2s · esc to interrupt)\n\n› Ask Codex to do anything",4);
  check(!DesktopActivity.Completed(compacting),"a later background operation is not mistaken for completion");
  check(!DesktopActivity.Completed(completed with{text=completed.text+"\n◦ Working (2s · esc to interrupt)"}),"a live activity after the composer is not hidden");
  check(!DesktopActivity.Completed(completed with{cursorY=1}),"an unavailable or scrolled composer is not treated as completion");
  check(DesktopActivity.DisplayTitle("Ordinary title",true)=="Ordinary title","ordinary terminal names remain unchanged");
  tab.ObserveTerminalState(completed);tab.Rename(target with{Name="⠙ Example | User"});
  check(tab.Name=="Example | User","subsequent native title animation remains hidden after completion");
 }
}
