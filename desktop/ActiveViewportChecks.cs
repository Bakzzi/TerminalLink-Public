using System.Text;
using System.Text.Json;

namespace TerminalLink;

internal static class ActiveViewportChecks {
 internal static void Run(Action<bool,string> check){
  string[] commands={
   "Get-Content -LiteralPath fixture/source/terminal/command-evidence/initial-import-report.json",
   "dotnet build fixture/source/components/connection-tests/BoundToolCandidateRestore.csproj",
   "Select-String -Path fixture/output/desktop-samples/ordered-candidate-evidence.log -Pattern Complete"
  };
  string title="⠇ Verifiable workspace | User";
  string output=string.Join('\n',commands.Select(c=>"• Ran "+c)) + "\n• Working (15s · esc to interrupt)\n\n› Ask Codex to do anything";
  var frame=new ConsoleFrame(title,output,130,6,2,5,Array.Empty<int>());
  var visible=ActiveViewportEvidence.VisibleCommands(frame);
  static string Event(string content,string type="custom_tool_call")=>JsonSerializer.Serialize(new{type="response_item",payload=new{type,name="exec",input=content}})+"\n";
  static byte[] Bytes(IEnumerable<string> lines)=>Encoding.UTF8.GetBytes(string.Concat(lines));
  var tail=Bytes(commands.Select(command=>Event("await tools.exec_command({ cmd: "+JsonSerializer.Serialize(command)+" })")));
  check(visible.Length==3&&ActiveViewportEvidence.MatchingCommands(visible,tail,false),"a tool-only viewport has ordered record evidence when the submitted question has scrolled away");
  check(!ActiveViewportEvidence.MatchingCommands(visible,Bytes(commands.Reverse().Select(command=>Event(command))),false),"tool events in a different order cannot bind the conversation");
  check(!ActiveViewportEvidence.MatchingCommands(visible,Bytes(new[]{Event(string.Join('\n',commands))}),false),"a single event cannot stand in for three independent native tool calls");
  check(!ActiveViewportEvidence.MatchingCommands(visible,Bytes(commands.Select(command=>Event(command,"custom_tool_call_output"))),false),"tool output text cannot supply command ownership evidence");
  check(!ActiveViewportEvidence.MatchingCommands(visible,tail.AsMemory(0,tail.Length-1),false),"an unfinished JSONL row cannot complete active evidence");
  var candidate=new LocalDaemonFeed.Candidate("fixture-a",new("thread-a",Array.Empty<ConversationMessage>(),false));
  var duplicate=new LocalDaemonFeed.Candidate("fixture-b",candidate.conversation with{id="thread-b"});
  var titles=new Dictionary<string,string>{{"thread-a","Verifiable workspace"},{"thread-b","Different workspace"}};
  check(ActiveViewportEvidence.TitleMatch(title,new[]{candidate,duplicate},titles)==candidate,"an active terminal title corroborates the exact indexed thread");
  check(ActiveViewportEvidence.UniqueIndexedThread(title,titles)=="thread-a","a unique index title can prioritize one record before its neighbors are parsed");
  titles["thread-b"]="Verifiable workspace";
  check(ActiveViewportEvidence.TitleMatch(title,new[]{candidate,duplicate},titles)==null,"two live records with the same title remain ambiguous");
  check(ActiveViewportEvidence.UniqueIndexedThread(title,titles)==null,"the targeted reader declines duplicate titles even if only one record has been parsed");
 }
}
