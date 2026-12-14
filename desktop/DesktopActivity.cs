using System.Text.RegularExpressions;

namespace TerminalLink;

// Codex can leave its animated glyph in the native console title after it has
// finished. This evidence is used only for presentation, never for input.
internal static class DesktopActivity {
 internal static bool Working(ConsoleFrame frame){
  // Only the last status lines can carry an active working indicator.
  int start=frame.text.Length;
  for(int line=0;line<12&&start>=0;line++)start=start==0?-1:frame.text.LastIndexOf('\n',start-1);
  return Regex.IsMatch(frame.text[(start+1)..],@"(?im)(esc to interrupt|Working\s*\()")&&!Completed(frame);
 }
 internal static bool Completed(ConsoleFrame frame){
  var lines=frame.text.Replace("\r","").Split('\n');int cursor=frame.cursorY;
  if(cursor<=0||cursor>=lines.Length||!Regex.IsMatch(lines[cursor],@"^[›»](?:\s|$)"))return false;
  int finished=Array.FindLastIndex(lines,cursor-1,cursor,line=>Regex.IsMatch(line.Trim(),@"^(?:[─━]\s*)?Worked for\s+\d",RegexOptions.IgnoreCase));
  if(finished<0)return false;
  if(lines.Skip(finished+1).Any(line=>Regex.IsMatch(line,@"(?i)(esc to interrupt|\bWorking\s*\()")))return false;
  return lines.Skip(finished+1).Take(cursor-finished-1).All(string.IsNullOrWhiteSpace);
 }
 internal static string DisplayTitle(string title,bool completed){
  if(completed&&title.Length>2&&title[0]>='\u2800'&&title[0]<='\u28ff'&&char.IsWhiteSpace(title[1]))return title[2..].TrimStart();
  return title;
 }
}
