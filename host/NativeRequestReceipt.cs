using System.Text.Json;
using System.Text.RegularExpressions;
namespace TerminalLink;

// Exact original-record receipts, never screen disappearance or an Enter ACK.
internal static class NativeRequestReceipt {
    internal sealed record Receipt(string Id, string Answer, string Question);
    internal static Receipt[] Read(string text)=>ReadEnvelope(text)??[];
    internal static Receipt[]? ReadEnvelope(string text) {
        const string start = "<send_user_message_question_reply>", end = "</send_user_message_question_reply>";
        text = text.Trim();
        if (!text.StartsWith(start, StringComparison.Ordinal) || !text.EndsWith(end, StringComparison.Ordinal)) return null;
        try {
            using var doc = JsonDocument.Parse(text[start.Length..^end.Length]);
            var result = new List<Receipt>();
            if(doc.RootElement.ValueKind!=JsonValueKind.Array)return [];
            foreach (var reply in doc.RootElement.EnumerateArray())
                if(Parse(reply) is {} item)result.Add(item);
            return result.ToArray();
        } catch (JsonException) { return []; }
    }
    static Receipt? Parse(JsonElement reply) {
        if(reply.ValueKind!=JsonValueKind.Object||!reply.TryGetProperty("answer",out var answer)||answer.ValueKind!=JsonValueKind.String)return null;
        try{
            using var key=JsonDocument.Parse(reply.Str("questionItemId"));var id=key.RootElement;
            if(id.ValueKind!=JsonValueKind.Array||id.GetArrayLength()!=3||id[0].ValueKind!=JsonValueKind.String||id[0].GetString()!="request_user_input_async"||
                id[1].ValueKind!=JsonValueKind.String||id[1].GetString() is not {Length:>0} call||id[2].ValueKind!=JsonValueKind.Number||!id[2].TryGetInt32(out int index)||index<0)return null;
            return new(call+":"+index,answer.GetString()!,reply.Str("question"));
        }catch(JsonException){return null;}
    }
    internal static bool SameQuestion(string expected,string observed)=>Regex.Replace(expected,@"\s+"," ").Trim()==Regex.Replace(observed,@"\s+"," ").Trim();
    internal static IEnumerable<Receipt> After(Conversation chat,long after){
        int first=0,end=chat.messages.Length;
        while(first<end){
            int middle=first+(end-first)/2;
            if(chat.messages[middle].sequence<=after)first=middle+1;else end=middle;
        }
        for(int i=first;i<chat.messages.Length;i++){
            var message=chat.messages[i];
            if(message.role=="user")foreach(var receipt in Read(message.text))yield return receipt;
        }
    }
    internal static bool Accepted(Conversation chat, string thread, string item, string question,string answer, long after) => chat.id == thread &&
        After(chat,after).Any(r=>r.Id==item&&r.Answer==answer&&SameQuestion(question,r.Question));
}
