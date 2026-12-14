using System.Text.Json;
using System.Text.RegularExpressions;

namespace TerminalLink;

internal sealed record DesktopRequestReceipt(long After,string Answer) {
 static string Lines(string text)=>text.Replace("\r\n","\n").Replace('\r','\n');
 static string Title(string text)=>Regex.Replace(text,@"\s+"," ").Trim();
 internal bool Matches(Conversation? original,string thread,QueuedQuestion question){
  if(!ConversationReader.IsOriginal(original)||original!.id!=thread)return false;
  for(int i=original.messages.Length-1;i>=0;i--){
   var message=original.messages[i];
   if(message.sequence<=After)break;
   if(message.role!="user")continue;
   if(question.id.Length==0){
    if(Lines(message.text).Trim()==("> "+Lines(question.title)+"\n\n"+Lines(Answer)).Trim())return true;
   }else if(MatchesStructured(message.text,question))return true;
  }
  return false;
 }
 bool MatchesStructured(string text,QueuedQuestion question){
  const string start="<send_user_message_question_reply>",end="</send_user_message_question_reply>";
  text=text.Trim();
  if(!text.StartsWith(start,StringComparison.Ordinal)||!text.EndsWith(end,StringComparison.Ordinal))return false;
  try{
   using var document=JsonDocument.Parse(text[start.Length..^end.Length]);
   if(document.RootElement.ValueKind!=JsonValueKind.Array)return false;
   foreach(var item in document.RootElement.EnumerateArray()){
    if(item.ValueKind!=JsonValueKind.Object||Title(item.Str("question"))!=Title(question.title)||Lines(item.Str("answer"))!=Lines(Answer))continue;
    try{
     using var key=JsonDocument.Parse(item.Str("questionItemId"));var id=key.RootElement;
     if(id.ValueKind==JsonValueKind.Array&&id.GetArrayLength()==3&&id[0].ValueKind==JsonValueKind.String&&id[0].GetString()=="request_user_input_async"&&
      id[1].ValueKind==JsonValueKind.String&&id[2].ValueKind==JsonValueKind.Number&&id[2].TryGetInt32(out int index)&&index>=0&&
      id[1].GetString()+":"+index==question.id)return true;
    }catch(JsonException){}
   }
  }catch(JsonException){}
  return false;
 }
}
