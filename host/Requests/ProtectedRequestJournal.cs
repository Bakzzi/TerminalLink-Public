using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TerminalLink.Requests;

// A corrupt journal fails visibly. The lifetime lock also excludes rollback executables.
internal sealed class ProtectedRequestJournal : IRequestJournal, IDisposable {
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TerminalLink.RequestJournal.v1");
    const int MaximumFrameBytes = 256 * 1024;
    const int MinimumCompactionBytes = 1024 * 1024;
    sealed record Delta(long Sequence, RequestView[] Changed, RequestKey[] Removed, SourceCursor[] Cursors, string[] RemovedCursors);

    readonly string directory, path;
    readonly FileStream ownership;
    readonly object gate = new();
    RequestDocument? current;
    string? logPath;
    byte[]? logEntropy;
    long checkpointBytes, logBytes, sequence;
    bool loaded, disposed, writeFault;

    internal ProtectedRequestJournal(string directory) {
        this.directory = directory;
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "requests-v1.dpapi");
        ownership = new FileStream(Path.Combine(directory, "owner.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public RequestDocument? Load() {
        lock (gate) {
            EnsureOpen();
            EnsureLoaded();
            return current;
        }
    }

    public void Save(RequestDocument document) {
        lock (gate) {
            EnsureOpen();
            EnsureLoaded();
            // Every dispatch and receipt remains readable by the previous executable.
            // Transport submission state is never represented by a delta alone.
            if (current == null || !current.Submissions.AsSpan().SequenceEqual(document.Submissions)) {
                Checkpoint(document);
                return;
            }

            var previous = current.Requests.ToDictionary(request => request.Definition.Key);
            var keys = document.Requests.Select(request => request.Definition.Key).ToHashSet();
            var removed = previous.Keys.Where(key => !keys.Contains(key)).ToArray();
            var changed = document.Requests.Where(request => !previous.TryGetValue(request.Definition.Key, out var old) || old != request).ToArray();
            // A delta keeps the order of existing requests and appends newly seen keys.
            var deltaOrder = current.Requests.Select(request => request.Definition.Key).Where(keys.Contains)
                .Concat(changed.Select(request => request.Definition.Key).Where(key => !previous.ContainsKey(key)));
            if (!deltaOrder.SequenceEqual(document.Requests.Select(request => request.Definition.Key))) {
                Checkpoint(document);
                return;
            }
            var previousCursors = current.Cursors.ToDictionary(cursor => cursor.Instance, StringComparer.Ordinal);
            var cursorKeys = document.Cursors.Select(cursor => cursor.Instance).ToHashSet(StringComparer.Ordinal);
            var removedCursors = previousCursors.Keys.Where(key => !cursorKeys.Contains(key)).ToArray();
            var changedCursors = document.Cursors.Where(cursor => !previousCursors.TryGetValue(cursor.Instance, out var old) || old != cursor).ToArray();
            if (removed.Length == 0 && changed.Length == 0 && removedCursors.Length == 0 && changedCursors.Length == 0) return;

            var delta = new Delta(sequence + 1, changed, removed, changedCursors, removedCursors);
            byte[] encrypted = Protect(delta, logEntropy!);
            if (encrypted.Length > MaximumFrameBytes || logBytes + sizeof(int) + encrypted.Length >= Math.Max(MinimumCompactionBytes, checkpointBytes)) {
                Checkpoint(document);
                return;
            }
            Append(encrypted);
            current = document;
        }
    }

    void EnsureOpen() {
        if (disposed || writeFault) throw new IOException("request-journal-closed");
    }

    void EnsureLoaded() {
        if (loaded) return;
        byte[] encrypted;
        try { encrypted = File.ReadAllBytes(path); }
        catch (FileNotFoundException) {
            if (Directory.EnumerateFiles(directory, "requests-v2-*.dpapi").Any()) throw new InvalidDataException("request-journal-checkpoint-missing");
            loaded = true;
            return;
        }
        var baseline = Unprotect<RequestDocument>(encrypted, Entropy);
        var generation = Generation(encrypted);
        var restored = Replay(baseline, generation.Path, generation.Entropy);
        current = restored.Document;
        logBytes = restored.Bytes;
        sequence = restored.Sequence;
        checkpointBytes = encrypted.Length;
        logPath = generation.Path;
        logEntropy = generation.Entropy;
        loaded = true;
    }

    (string Path, byte[] Entropy) Generation(byte[] checkpoint) {
        string hash = Convert.ToHexString(SHA256.HashData(checkpoint));
        return (Path.Combine(directory, "requests-v2-" + hash + ".dpapi"), Encoding.UTF8.GetBytes("TerminalLink.RequestJournal.v2:" + hash));
    }

    static (RequestDocument Document, long Bytes, long Sequence) Replay(RequestDocument baseline, string file, byte[] entropy) {
        FileStream stream;
        try { stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.WriteThrough); }
        catch (FileNotFoundException) { return (baseline, 0, 0); }
        using (stream) {
            var values = new Dictionary<RequestKey, RequestView>();
            var order = new LinkedList<RequestKey>();
            var positions = new Dictionary<RequestKey, LinkedListNode<RequestKey>>();
            foreach (var request in baseline.Requests) {
                var key = request.Definition.Key;
                if (!values.TryAdd(key, request)) throw new InvalidDataException("duplicate-request-journal-key");
                positions.Add(key, order.AddLast(key));
            }
            var cursors = baseline.Cursors.ToDictionary(cursor => cursor.Instance, StringComparer.Ordinal);
            Span<byte> header = stackalloc byte[sizeof(int)];
            long end = 0, sequence = 0;
            long length = stream.Length;
            while (length - end >= sizeof(int)) {
                stream.ReadExactly(header);
                int size = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (size <= 0 || size > MaximumFrameBytes) throw new InvalidDataException("request-journal-frame-size");
                if (length - stream.Position < size) break;
                var bytes = new byte[size];
                stream.ReadExactly(bytes);
                var change = Unprotect<Delta>(bytes, entropy);
                if (change.Sequence != sequence + 1 || change.Changed == null || change.Removed == null || change.Cursors == null || change.RemovedCursors == null)
                    throw new InvalidDataException("request-journal-frame-order");
                foreach (var key in change.Removed) {
                    if (!positions.Remove(key, out var node)) throw new InvalidDataException("request-journal-key-missing");
                    order.Remove(node);
                    values.Remove(key);
                }
                foreach (var request in change.Changed) {
                    var key = request.Definition.Key;
                    if (!positions.ContainsKey(key)) positions.Add(key, order.AddLast(key));
                    values[key] = request;
                }
                foreach (string instance in change.RemovedCursors)
                    if (!cursors.Remove(instance)) throw new InvalidDataException("request-journal-cursor-missing");
                foreach (var cursor in change.Cursors) cursors[cursor.Instance] = cursor;
                sequence = change.Sequence;
                end = stream.Position;
            }
            // A process can exit during the final append. Completed DPAPI frames must authenticate.
            // The incomplete tail has no submission state, which lives in the checkpoint.
            if (end != length) { stream.SetLength(end); stream.Flush(true); }
            return (baseline with { Requests = order.Select(key => values[key]).ToArray(), Cursors = cursors.Values.ToArray() }, end, sequence);
        }
    }

    void Append(byte[] encrypted) {
        var frame = new byte[sizeof(int) + encrypted.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, encrypted.Length);
        encrypted.CopyTo(frame.AsSpan(sizeof(int)));
        using (var stream = new FileStream(logPath!, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough)) {
            if (stream.Length != logBytes) throw new IOException("request-journal-changed");
            stream.Position = logBytes;
            try { stream.Write(frame); stream.Flush(true); }
            catch {
                try { stream.SetLength(logBytes); stream.Flush(true); }
                catch (IOException) { writeFault = true; }
                catch (UnauthorizedAccessException) { writeFault = true; }
                throw;
            }
        }
        logBytes += frame.Length;
        sequence++;
    }

    void Checkpoint(RequestDocument document) {
        byte[] encrypted = Protect(document, Entropy);
        var generation = Generation(encrypted);
        string temporary = path + ".tmp";
        try {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) {
                stream.Write(encrypted);
                stream.Flush(true);
            }
            File.Move(temporary, path, true);
        } finally { DeleteBestEffort(temporary); }
        string? previousLog = logPath;
        current = document;
        checkpointBytes = encrypted.Length;
        logPath = generation.Path;
        logEntropy = generation.Entropy;
        logBytes = sequence = 0;
        if (previousLog != null && previousLog != logPath) DeleteBestEffort(previousLog);
    }

    static byte[] Protect<T>(T value, byte[] entropy) {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(value);
        try { return ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static T Unprotect<T>(byte[] encrypted, byte[] entropy) {
        byte[] plain = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<T>(plain) ?? throw new InvalidDataException("request-journal-empty"); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    static void DeleteBestEffort(string file) {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose() { lock (gate) { disposed = true; ownership.Dispose(); } }
}
