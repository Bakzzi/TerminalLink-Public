using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace TerminalLink;

internal sealed record AnswerRead(long sequence,string digest);

// Same-user state shared by the two Windows products. A mark contains no text,
// session path, certificate, or command data and cannot grant input authority.
internal sealed class AnswerReadStore(string? directory) {
 internal static string SharedDirectory=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TerminalLinkAnswerReads");
 static readonly ConditionalWeakTable<ConversationMessage,AnswerRead> keys=new();
 internal static bool IsAnswer(ConversationMessage message)=>message.role=="assistant"&&message.phase is "final" or "final_answer"&&message.sequence>0;
 internal static AnswerRead Key(ConversationMessage message)=>keys.GetValue(message,m=>new(m.sequence,Hash(DisplayText.Message(m).text)));
 internal static AnswerRead? Latest(Conversation? original)=>ConversationReader.IsOriginal(original)&&original!.messages.LastOrDefault(IsAnswer) is {} m?Key(m):null;
 internal static AnswerRead? Match(Conversation? original,string thread,long sequence,string digest){
  if(!ConversationReader.IsOriginal(original)||original!.id!=thread||sequence<=0||!ValidDigest(digest))return null;
  var message=original.messages.LastOrDefault(m=>m.sequence==sequence&&IsAnswer(m));
  return message!=null&&Key(message).digest.Equals(digest,StringComparison.OrdinalIgnoreCase)?Key(message):null;
 }
 internal bool Contains(string thread,AnswerRead? receipt){
  if(directory==null||receipt==null||thread.Length==0)return false;
  try{
   if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return false;
   return (File.GetAttributes(PathFor(thread,receipt))&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0;
  }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
 }
 internal bool Mark(string thread,AnswerRead receipt){
  if(directory==null||thread.Length==0||receipt.sequence<=0||!ValidDigest(receipt.digest))return false;
  if(Contains(thread,receipt))return true;
  try{
   Directory.CreateDirectory(directory);
   if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return false;
   using var file=new FileStream(PathFor(thread,receipt),FileMode.CreateNew,FileAccess.Write,FileShare.Read);
   file.Flush(true);return true;
  }catch(IOException){return Contains(thread,receipt);}catch(UnauthorizedAccessException){return false;}
 }
 string PathFor(string thread,AnswerRead receipt)=>Path.Combine(directory!,Hash(thread+"\n"+receipt.sequence.ToString(CultureInfo.InvariantCulture)+"\n"+receipt.digest.ToUpperInvariant())+".read");
 static bool ValidDigest(string value)=>value.Length==64&&value.All(Uri.IsHexDigit);
 static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
