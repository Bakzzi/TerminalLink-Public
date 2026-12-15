using System.Text.Json;
namespace TerminalLink;

// The authenticated caller selects a native console by PID/start time. Ordinary
// text is the same ordered text + Enter operation as the terminal view. Screen
// parsing is not delivery authority. Requests/attachments retain their own route.
internal static class NativeMessageInput {
 internal sealed class DeliveryUnconfirmed(string stage,string message,Exception cause):IOException(message,cause){
  internal string Stage=>stage;
 }
 internal static bool Handles(string kind)=>kind=="nativeMessage";
 internal static string ValidateText(string text){
  text=text.Replace("\r\n","\n").Replace('\r','\n');
  if(string.IsNullOrWhiteSpace(text)||text.Length>4096||text.Any(c=>char.IsControl(c)&&c!='\n'))throw new IOException("보낼 글을 확인하세요. 한 번에 4096자까지 입력할 수 있습니다.");
  return text;
 }
 internal static object Execute(Action<JsonElement> send,JsonElement command,bool remote=false){
  string text=ValidateText(command.Str("text"));
  // Explicit paste separates text from Enter even if a VT reader or SSH
  // processes both writes together. Classic Windows consoles use key events.
  try{send(JsonSerializer.SerializeToElement(new{op="text",text,literalNewlines=true,bracketedPaste=remote}));}
  catch(ConsoleNative.SelectionActive){throw;}
  catch(Exception error)when(error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){
   throw new DeliveryUnconfirmed("PasteUnconfirmed","터미널에 글이 일부 들어갔을 수 있습니다. Enter는 보내지 않았습니다. 터미널에서 입력 내용을 확인해 주세요.",error);
  }
  try{send(JsonSerializer.SerializeToElement(new{op="key",key="ENTER"}));}
  catch(DeliveryUnconfirmed){throw;}
  catch(Exception error)when(error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){
   throw new DeliveryUnconfirmed("SubmitUnconfirmed","터미널에는 글을 전달했지만 Enter 처리를 확인하지 못했습니다. 터미널 입력칸과 대화를 확인해 주세요.",error);
  }
  return new{notificationResult=command.Str("request"),ok=true,delivery="InputWritten",message="터미널에 입력을 전달했습니다. Codex 접수는 아직 확인되지 않았습니다."};
 }
}
