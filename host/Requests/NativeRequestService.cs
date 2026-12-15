using System.Text.Json;

namespace TerminalLink.Requests;

// One connector-owned coordinator for original-record requests. The native
// adapter retains console/thread checks; clients never inject request keys.
internal sealed class NativeRequestService : IDisposable {
    readonly EventHub hub;
    readonly Func<List<TerminalWindow>> allowed;
    readonly ProtectedRequestJournal journal;
    readonly RequestCoordinator manager;
    readonly RequestIpcServer ipc;
    readonly object sync = new();
    readonly Dictionary<string, string> observations = new();
    readonly Dictionary<string, long> sequences = new();
    readonly Dictionary<string, long> legacyReceiptOffsets = new();
    readonly string epoch = Guid.NewGuid().ToString("N");
    readonly RequestAdmission admission=new();
    bool disposed;
    internal bool Busy=>admission.Busy;
    internal bool PauseForUpdate()=>admission.Pause();
    string storageError="";
    internal NativeRequestService(EventHub hub, Func<List<TerminalWindow>> allowed, string? isolatedRoot = null) {
        this.hub = hub; this.allowed = allowed;
        journal = new(isolatedRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TerminalLink", "requests-v1"));
        manager = new(journal);
        ipc = new(manager, Resolve, isolatedRoot == null ? null : "TerminalLink.Requests.Fixture." + Guid.NewGuid().ToString("N"), native: Handle);
    }
    ConsoleTarget? Target(string id) => ConsoleNative.Targets(allowed()).FirstOrDefault(t => t.Id == id && t.Valid);
    IRequestAdapter? Resolve(string id) => Target(id) is {} target ? new Adapter(hub.Track(target)) : null;
    static RequestDefinition Definition(string instance, string thread, QueuedQuestion q) => new(
        new(instance, thread, q.turn.Length > 0 ? q.turn : "async-call:" + q.id[..q.id.LastIndexOf(':')], q.id),
        "userInput", [new(q.id, q.title, q.options.Select(o => new RequestOption(o, "")).ToArray(), true)]);
    internal void Observe(string instance, Conversation? conversation) {
        try { ObserveCore(instance,conversation); storageError=""; }
        catch(Exception e) when(e is IOException or System.Security.Cryptography.CryptographicException or InvalidOperationException) {
            // Request storage failure must not stop unrelated conversation refreshes.
            storageError="요청 상태 저장소를 읽거나 저장하지 못했습니다. 답변은 보내지 않았습니다.";
        }
    }
    void ObserveCore(string instance, Conversation? conversation) {
        lock (sync) {
            if(disposed)return;
            if (!ConversationReader.IsOriginal(conversation) || conversation!.requests == null) {
                manager.MarkConnection(instance, ConnectionState.Stale, "original-unavailable"); observations.Remove(instance); return;
            }
            var definitions = conversation.requests.Where(q => q.id.Contains(':')).Select(q => Definition(instance, conversation.id, q)).ToArray();
            string signature = JsonSerializer.Serialize(new { conversation.id, definitions });
            if (!observations.TryGetValue(instance, out var previous) || previous != signature) {
                if (definitions.Length > 0 || manager.HasOpenRequests(instance)) {
                    manager.BeginSource(instance, epoch);
                    sequences.TryGetValue(instance, out long sequence);
                    manager.Observe(instance, epoch, sequence, true, definitions,snapshotThread:conversation.id);
                    sequences[instance] = sequence + 1;
                }
                observations[instance] = signature;
            }
            string receiptSource=instance+"\n"+conversation.id;
            legacyReceiptOffsets.TryGetValue(receiptSource,out long after);
            ObserveReceipts(manager,instance,conversation,after);
            legacyReceiptOffsets[receiptSource]=Math.Max(after,conversation.messages.LastOrDefault()?.sequence??0);
        }
    }
    internal static void ObserveReceipts(RequestCoordinator manager,string instance,Conversation conversation,long legacyAfter) {
        foreach(var submission in manager.Pending(instance).Where(s=>s.Key.Thread==conversation.id)){
            string? title=null;
            foreach(var receipt in NativeRequestReceipt.After(conversation,submission.OriginalAfter??legacyAfter)){
                if(receipt.Id!=submission.Key.Item)continue;
                title??=manager.QuestionTitle(submission.Key);
                if(title!=null&&NativeRequestReceipt.SameQuestion(title,receipt.Question)&&
                    manager.ConfirmAnswers(submission.Id,new(){[receipt.Id]=[receipt.Answer]}))break;
            }
        }
    }
    internal Task<JsonElement> Handle(JsonElement message,CancellationToken token)=>Handle(message,token,"desktop");
    internal Task<JsonElement> HandleFromPhone(JsonElement message,CancellationToken token,string fingerprint)=>Handle(message,token,"phone:"+fingerprint);
    async Task<JsonElement> Handle(JsonElement message, CancellationToken token,string receiptOwner) {
        using var lease=admission.Enter();
        if(lease==null)return Reply(message.Str("request"),false,message.Str("op")=="requestStatus"?"Unknown":"Rejected","PC 프로그램 업데이트 중입니다. 잠시 뒤 다시 확인해 주세요.");
        return await HandleCore(message,token,receiptOwner);
    }
    async Task<JsonElement> HandleCore(JsonElement message,CancellationToken token,string receiptOwner) {
        string id = message.Str("id"), nonce = message.Str("request");
        try {
            if (message.Str("op") == "requestStatus") {
                var saved=manager.Status(message.Str("submissionId") is {Length:>0} canonical?canonical:nonce);
                // Stored results contain no question or answer content. The original
                // caller can recover them after the console disappears; older
                // records retain their live target check from before ownership existed.
                if(saved is {} receipt&&receipt.Key.Instance==id&&(receipt.ReceiptOwner==receiptOwner||Target(id)!=null))return Result(receipt,nonce);
                return Reply(nonce,false,"Unknown","전송 기록을 확인하지 못했습니다. 자동으로 다시 보내지 않습니다.");
            }
            var target = Target(id) ?? throw new IOException("해당 터미널이 닫혔거나 공유가 해제되었습니다.");
            var terminal = hub.Track(target);
            var savedSubmission = manager.Status(nonce);
            // A retry queries the durable operation; it never sends Enter again.
            if (savedSubmission != null) return Replay(manager, savedSubmission, message);
            var chat = terminal.Conversation;
            string thread=message.Str("thread"),item=message.Str("requestKey");
            bool desktopLocal=receiptOwner=="desktop"&&Guid.TryParseExact(thread,"D",out _);
            LocalDaemonFeed.DesktopRequest? recovered=null;
            if (!ConversationReader.IsOriginal(chat) || chat!.id != thread) {
                terminal.Retry();
                long until = Environment.TickCount64 + (desktopLocal?12000:5000), nextLookup=0;
                while (Environment.TickCount64 < until) {
                    token.ThrowIfCancellationRequested();
                    chat=terminal.Conversation;
                    if (ConversationReader.IsOriginal(chat)) {
                        if(desktopLocal||chat!.id==thread)break;
                    }else if(desktopLocal&&Environment.TickCount64>=nextLookup){
                        recovered=LocalDaemonFeed.RecoverDesktopRequest(terminal.ObservedFrame,thread,item);
                        if(recovered!=null){chat=recovered.Chat;break;}
                        nextLookup=Environment.TickCount64+750;
                    }
                    await Task.Delay(100,token);
                }
            }
            if(desktopLocal&&ConversationReader.IsOriginal(chat)&&chat!.id!=thread)
                throw new IOException("답변할 대화가 변경되었습니다. 작성한 답변은 유지됩니다.");
            Conversation? lagging=null;
            if(desktopLocal&&recovered==null&&LocalImageTarget.Accepts(chat,thread)&&chat!.readOnly){
                // A ready snapshot may predate the question, or lack its writer link.
                // Replace only the observed snapshot, never a newly closed request.
                var frame=terminal.ObservedFrame;
                if(LocalDaemonFeed.ForRequest(frame,chat,thread,item)==null){
                    recovered=LocalDaemonFeed.RecoverDesktopRequest(frame,thread,item);
                    if(recovered!=null){lagging=chat;chat=recovered.Chat;}
                }
            }
            // A click can race the first refresh after answering a sibling.
            // Wait for the original queue only, never retry a write or switch threads.
            if (ConversationReader.IsOriginal(chat) && chat!.id == thread && !HasItem(chat,item)) {
                terminal.Retry();
                chat = await AwaitItem(() => terminal.Conversation,thread,item,token);
            }
            Observe(id, chat);
            if(storageError.Length>0)throw new IOException(storageError);
            if(!ConversationReader.IsOriginal(chat)||chat!.id!=message.Str("thread"))throw new IOException("요청 원본을 확인하지 못했습니다. 작성한 답변은 유지됩니다.");
            return await AnswerOriginal(manager, id, chat, message, token, receiptOwner,
                (definition,choice) => new Adapter(terminal, definition, choice, chat, recovered?.Start, lagging));
        } catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException) {
            var saved=manager.Status(nonce);
            if(saved!=null && message.Str("op")!="requestStatus")return Replay(manager,saved,message);
            return Reply(nonce, false, "Rejected", e is InvalidOperationException ? "요청 상태를 다시 확인해 주세요. 작성한 답변은 유지됩니다." : e.Message);
        }
    }
    // A conflicting retry can arrive between the first lookup and journal commit.
    // Apply the same payload check on that race as on an ordinary replay.
    internal static JsonElement Replay(RequestCoordinator manager,Submission saved,JsonElement message) {
        string nonce=message.Str("request");
        if (saved.Key.Instance==message.Str("id") && saved.Key.Thread==message.Str("thread") &&
            saved.Key.Item==message.Str("requestKey") && saved.Id==nonce &&
            (message.Str("requestTurn") is not {Length:>0} turn || turn==saved.Key.Turn)) {
            var q=manager.Snapshot(saved.Key.Instance).Requests.SingleOrDefault(r=>r.Definition.Key==saved.Key)?.Definition.Questions.SingleOrDefault();
            int index=message.TryGetProperty("choice",out var choice)?choice.GetInt32():-1;
            if (q!=null && message.Str("question")==q.Title && index>=-1 && index<q.Options.Length) {
                string answer=index<0?message.Str("text").Replace("\r\n","\n").Replace("\r","\n"):q.Options[index].Label;
                if (manager.MatchesAnswers(nonce,new(){[q.Id]=[answer]})) return Result(manager,saved);
            }
        }
        return Reply(nonce,false,"Rejected","같은 전송 번호의 답변 대상이나 내용이 변경되었습니다.");
    }
    static bool HasItem(Conversation chat,string item) => chat.requests?.Any(q=>q.id==item)==true;
    internal static async Task<Conversation?> AwaitItem(Func<Conversation?> read,string thread,string item,CancellationToken token) {
        long until = Environment.TickCount64 + 2000;
        while(true) {
            token.ThrowIfCancellationRequested();
            var current=read();
            if (ConversationReader.IsOriginal(current) && (current!.id!=thread || HasItem(current,item))) return current;
            if (Environment.TickCount64>=until) return current;
            await Task.Delay(75,token);
        }
    }
    internal static async Task<JsonElement> AnswerOriginal(RequestCoordinator manager,string id,Conversation chat,
        JsonElement message,CancellationToken token,string receiptOwner,Func<RequestDefinition,int,IRequestAdapter> writer) {
        string nonce=message.Str("request"), item=message.Str("requestKey");
        if (!ConversationReader.IsOriginal(chat) || chat.id!=message.Str("thread"))
            throw new IOException("요청 원본을 확인하지 못했습니다. 작성한 답변은 유지됩니다.");
        var snapshot=manager.Snapshot(id);
        var view = snapshot.Requests.SingleOrDefault(r => r.Definition.Key.Thread == chat.id && r.Definition.Key.Item == message.Str("requestKey"));
        if (view == null) throw new IOException("이 요청은 종료되었습니다. 작성한 답변은 유지됩니다.");
        var matches=chat.requests?.Where(q=>q.id==item).Take(2).ToArray() ?? [];
        if (matches.Length>1 || matches.Length==1 && message.Str("requestTurn") is {Length:>0} turn && matches[0].turn!=turn)
            throw new IOException("다른 질문으로 바뀌었습니다. 작성한 답변은 유지됩니다.");
        var active=matches.Length==1?Definition(id,chat.id,matches[0]):null;
        var q = view.Definition.Questions.Single();
        if (message.Str("question") != q.Title) throw new IOException("질문이 변경되었습니다. 작성한 답변은 유지됩니다.");
        if(message.TryGetProperty("choices",out var options) && !options.EnumerateArray().Select(o=>o.GetString()??"").SequenceEqual(q.Options.Length==0?Array.Empty<string>():q.Options.Select(o=>o.Label).Append("직접 입력")))throw new IOException("선택지가 변경되었습니다. 작성한 답변은 유지됩니다.");
        int choice = message.TryGetProperty("choice", out var c) ? c.GetInt32() : -1;
        string answer = choice >= 0 && choice < q.Options.Length ? q.Options[choice].Label : choice == -1 ? message.Str("text").Replace("\r\n", "\n").Replace("\r", "\n") : "";
        if (answer.Length == 0 || answer.Length > 4096) throw new IOException("답변을 4096자 이내로 입력하세요.");
        var existing = snapshot.Submissions.LastOrDefault(s => s.Key == view.Definition.Key && s.Delivery != DeliveryState.Rejected);
        if (existing != null) return manager.MatchesAnswers(existing.Id,new(){[q.Id]=[answer]})?Result(manager,existing,nonce):Reply(nonce,false,"Rejected","이 질문의 다른 답변이 이미 전송 중입니다. 먼저 전송 결과를 확인해 주세요.");
        if(active==null || view.Life!=LifeState.Open && !RequestCoordinator.CanRecheck(view,active)) {
            bool ended=manager.Ended(view.Definition.Key,includeAbsence:false);
            return Reply(nonce,false,"Rejected",ended?"이 요청은 종료되었습니다. 작성한 답변은 유지됩니다.":
                "질문을 다시 확인하지 못했습니다. 답변을 보내지 않았고 작성한 내용은 유지됩니다.",ended:ended);
        }
        var command = new AnswerCommand(nonce, view.Definition.Key, view.Revision, new() { [q.Id] = [answer] });
        long originalAfter=chat.messages.LastOrDefault()?.sequence??0;
        return Result(manager, await manager.Submit(command, writer(view.Definition,choice), token, receiptOwner, originalAfter, active));
    }
    JsonElement Result(Submission result,string? nonce=null)=>Result(manager,result,nonce);
    static JsonElement Result(RequestCoordinator manager,Submission result,string? nonce=null) => Reply(nonce ?? result.Id, result.Delivery == DeliveryState.Accepted, result.Delivery.ToString(), result.Delivery switch {
        DeliveryState.Accepted => "답변이 도착한 것을 확인했습니다.",
        DeliveryState.Rejected => RequestFailure.Message(result.Reason),
        _ => "답변 도착 여부를 확인 중입니다. 자동으로 다시 보내지 않습니다."
    }, result.Id,manager.Ended(result.Key,includeAbsence:false));
    static JsonElement Reply(string nonce, bool ok, string delivery, string message, string submissionId = "",bool ended=false) => JsonSerializer.SerializeToElement(new { type = "notificationResult", request = nonce, ok, delivery, message, submissionId, requestEnded=ended });
    sealed class Adapter(EventHub.Terminal terminal, RequestDefinition? definition = null,int? selected = null,Conversation? observed=null,LocalDaemonFeed.RequestStart? recovered=null, Conversation? lagging=null) : IRequestAdapter, IRequestFailureInfo {
        public string RejectionCode { get; private set; }="RejectedBeforeWrite";
        public async Task<DispatchOutcome> Dispatch(AnswerCommand command, CancellationToken cancellation) {
            var q = definition?.Questions.Single();
            if (q == null) return DispatchOutcome.RejectedBeforeWrite;
            string answer = command.Answers[q.Id].Single(); int choice = selected ?? Array.FindIndex(q.Options, o => o.Label == answer);
            var choices = q.Options.Length == 0 ? Array.Empty<string>() : q.Options.Select(o => o.Label).Append("직접 입력").ToArray();
            object? resumeRequest=null;
            JsonElement packet;
            ConsoleBridge writer;
            try{
                var thread=command.Key.Thread;
                var requestTurn=observed?.requests?.FirstOrDefault(x=>x.id==q.Id)?.turn??"";
                long until=Environment.TickCount64+3000;
                while(true){
                    var frame=terminal.ObservedFrame;
                    var chat=terminal.Conversation;
                    if(ConversationReader.IsOriginal(chat)&&!ReferenceEquals(chat,lagging)){
                        if(chat!.id!=thread)throw new IOException("답변할 터미널이 변경되었습니다.");
                        if(!HasItem(chat,q.Id)){
                            if(Environment.TickCount64>=until)throw new IOException("이미 끝난 요청입니다.");
                            await Task.Delay(75,cancellation);
                            continue;
                        }
                        if(chat.requests!.Where(x=>x.id==q.Id).Take(2).ToArray() is not [var current] ||
                           current.turn!=requestTurn || current.title!=q.Title || !current.options.SequenceEqual(q.Options.Select(o=>o.Label)))
                            throw new IOException("다른 질문으로 바뀌었습니다. 새 요청을 확인하세요.");
                    }
                    if(recovered!=null){
                        if(frame==null||LocalDaemonFeed.Identity(frame)!=recovered.Identity||LocalDaemonFeed.ShellActive(frame))
                            throw new IOException("답변할 터미널이 변경되었습니다.");
                        // The worker revalidates the real console, lock, file prefix,
                        // original request, and on-screen options before any input.
                        resumeRequest=recovered;break;
                    }
                    resumeRequest=(object?)LocalDaemonFeed.ForRequest(frame,chat,thread,q.Id)
                        ?? RemoteCodexFeed.ForRequest(frame,chat,thread,q.Id);
                    if(resumeRequest!=null||observed?.LocalCursor==null)break;
                    if(Environment.TickCount64>=until)throw new IOException("이 질문과 터미널의 연결을 확인하지 못했습니다. 답변은 유지됩니다.");
                    await Task.Delay(100,cancellation);
                }
                packet=JsonSerializer.SerializeToElement(new { op = "notificationInput", request = command.SubmissionId, kind = "request", resumeRequest, thread, requestTurn, requestKey = q.Id, question = q.Title, choices, followup = true, questionKind = true, choice, text = choice < 0 ? answer : "", confirmReceipt = true });
                ConsoleBridge.InputLine(packet);
                writer=new ConsoleBridge(terminal.Target,ConsoleCapture.None);
            }catch(Exception ex)when(ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException){
                RejectionCode=RequestFailure.Code(ex.Message);return DispatchOutcome.RejectedBeforeWrite;
            }
            using var worker=writer;
            JsonElement result;
            try{result=await worker.Notification(packet,cancellation,TimeSpan.FromSeconds(50));}
            catch(IOException ex)when(ex is not UnconfirmedConsoleInputException){
                RejectionCode=RequestFailure.Code(ex.Message);return DispatchOutcome.RejectedBeforeWrite;
            }
            if(result.Str("delivery")=="Rejected")RejectionCode=RequestFailure.Code(result.Str("message"));
            return result.Str("delivery") switch { "Accepted" => DispatchOutcome.Accepted, "Rejected" => DispatchOutcome.RejectedBeforeWrite, _ => DispatchOutcome.SentUnconfirmed };
        }
    }
    public void Dispose() { lock(sync)disposed=true;ipc.DisposeAsync().AsTask().GetAwaiter().GetResult();journal.Dispose(); }
}
