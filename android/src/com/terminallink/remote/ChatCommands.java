package com.terminallink.remote;
import java.util.regex.Pattern;

// Display only. Never use this to edit the terminal input or the original transcript.
final class ChatCommands {
 private static final Pattern COMMAND=Pattern.compile("/(?:"+
  "model|presets|daybreak|ide|permissions|approvals|keymap|vim|setup-default-sandbox|experimental|approve|"+
  "memories|skills|import|hooks|review|rename|new|archive|delete|resume|fork|"+
  "worktree|app|init|compact|config|recap|plan|voice|goal|persistent|agents|"+
  "agent|dot|side|btw|copy|export|raw|tui|diff|mention|status|"+
  "daemon|rc|remote|warnings|cd|pwd|cwd|usage|debug-config|title|statusline|"+
  "theme|pets|pet|mcp|apps|plugins|logout|quit|exit|feedback|rollout|"+
  "ps|stop|clean|clear|test-approval|subagents|debug-m-drop|debug-m-update|fast|help|personality"+
  "|fast[ \\t]+(?:on|off|status)|goal[ \\t]+(?:pause|resume|clear)"+
  "|model[ \\t]+(?:gpt-|o[0-9]|codex-)[a-zA-Z0-9._-]*(?:[ \\t]+(?:--reasoning=)?(?:none|minimal|low|medium|high|xhigh|ultra|max|persistent))?"+
  "|model[ \\t]+--reasoning=(?:none|minimal|low|medium|high|xhigh|ultra|max|persistent)"+
  "|resume[ \\t]+[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})");
 static boolean standalone(String text){
  String value=text.trim();
  return value.startsWith("/")&&COMMAND.matcher(value).matches();
 }
 private ChatCommands(){}
}
