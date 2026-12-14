using System.Text.RegularExpressions;
namespace TerminalLink;

// Mirror Android's view-only rule. Never change a submitted message or original record.
internal static class ChatCommands {
 static readonly Regex Command=new(@"\A/(?:"+
  "model|presets|daybreak|ide|permissions|approvals|keymap|vim|setup-default-sandbox|experimental|approve|"+
  "memories|skills|import|hooks|review|rename|new|archive|delete|resume|fork|"+
  "worktree|app|init|compact|config|recap|plan|voice|goal|persistent|agents|"+
  "agent|dot|side|btw|copy|export|raw|tui|diff|mention|status|"+
  "daemon|rc|remote|warnings|cd|pwd|cwd|usage|debug-config|title|statusline|"+
  "theme|pets|pet|mcp|apps|plugins|logout|quit|exit|feedback|rollout|"+
  "ps|stop|clean|clear|test-approval|subagents|debug-m-drop|debug-m-update|fast|help|personality"+
  @"|fast[ \t]+(?:on|off|status)|goal[ \t]+(?:pause|resume|clear)"+
  @"|model[ \t]+(?:gpt-|o[0-9]|codex-)[a-zA-Z0-9._-]*(?:[ \t]+(?:--reasoning=)?(?:none|minimal|low|medium|high|xhigh|ultra|max|persistent))?"+
  @"|model[ \t]+--reasoning=(?:none|minimal|low|medium|high|xhigh|ultra|max|persistent)"+
  @"|resume[ \t]+[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})\z",RegexOptions.CultureInvariant);
 internal static bool Standalone(string text){
  var value=text.AsSpan().Trim();
  return !value.IsEmpty&&value[0]=='/'&&Command.IsMatch(value);
 }
}
