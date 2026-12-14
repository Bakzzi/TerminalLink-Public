using System.Security.Cryptography;
using System.Text.Json;

namespace TerminalLink;

internal sealed class ReceivedFiles
{
    private const int MaxEntries = 256;
    private const int MaxIndexBytes = 2 * 1024 * 1024;
    private const long Lifetime = 86_400_000;
    private static readonly object Gate = new();
    private readonly string index;

    private sealed record Entry(string Id, string Digest, string Path, long Size,
        long Written, long Created, long Expires);

    internal ReceivedFiles(string directory)
    {
        try
        {
            index = Path.Combine(Path.GetFullPath(directory), "received-files.dat");
        }
        catch { index = string.Empty; }
    }

    internal bool Remember(SharedFile file, string destination)
    {
        lock (Gate)
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (!Valid(file, now)) return false;
                var info = Inspect(destination);
                if (info is null || info.Length != file.size) return false;

                var entries = Load();
                entries.RemoveAll(e => e.Expires <= now || Matches(e, file) ||
                    string.Equals(e.Path, info.FullName, StringComparison.OrdinalIgnoreCase));
                entries.Add(new(file.id, file.sha256, info.FullName, info.Length,
                    info.LastWriteTimeUtc.Ticks, info.CreationTimeUtc.Ticks,
                    Math.Min(file.expires, now + Lifetime)));
                if (entries.Count > MaxEntries)
                    entries.RemoveRange(0, entries.Count - MaxEntries);
                Save(entries);
                return true;
            }
            catch { return false; }
        }
    }

    internal string? Find(SharedFile file)
    {
        lock (Gate)
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (!Valid(file, now)) return null;
                var entries = Load();
                var entry = entries.FindLast(e => Matches(e, file));
                if (entry is null) return null;
                if (entry.Expires > now && entry.Size == file.size && Unchanged(entry))
                    return entry.Path;
                // An ejected drive or a temporary sharing error can recover on activation.
            }
            catch { }
            return null;
        }
    }

    // One read/decrypt per list, even when all 32 slots are occupied.
    internal Dictionary<SharedFile,string> FindAll(SharedFile[] items)
    {
        var paths = new Dictionary<SharedFile,string>();
        lock (Gate)
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var entries = Load();
                bool prune = entries.RemoveAll(e => e.Expires <= now) > 0;
                foreach (var file in items)
                {
                    var entry = entries.FindLast(e => Matches(e, file));
                    if (entry != null && Valid(file, now) && entry.Size == file.size && Unchanged(entry))
                        paths[file] = entry.Path;
                }
                if (prune) Save(entries);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { }
        }
        return paths;
    }

    private static bool Valid(SharedFile file, long now) =>
        file.expires > now && file.size >= 0 &&
        file.id is { Length: 32 } && file.id.All(char.IsAsciiHexDigitLower) &&
        file.sha256 is { Length: 64 } && file.sha256.All(char.IsAsciiHexDigitUpper);

    private static bool Matches(Entry entry, SharedFile file) =>
        entry.Id == file.id && entry.Digest == file.sha256;

    private static bool Unchanged(Entry entry)
    {
        try
        {
            var info = Inspect(entry.Path);
            return info is not null && info.Length == entry.Size &&
                info.LastWriteTimeUtc.Ticks == entry.Written &&
                info.CreationTimeUtc.Ticks == entry.Created;
        }
        catch { return false; }
    }

    private static FileInfo? Inspect(string path)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path[2] != '\\' || path.AsSpan(2).Contains(':') || path.Contains('/') ||
            !string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            return null;

        var drive = new DriveInfo(path[..3]);
        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            return null;

        string current = path[..3];
        foreach (string part in path[3..].Split('\\'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            string stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3])))
                return null;
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return null;
        }

        var info = new FileInfo(path);
        info.Refresh();
        return info.Exists && (info.Attributes & (FileAttributes.Directory |
            FileAttributes.ReparsePoint | FileAttributes.Device)) == 0 ? info : null;
    }

    private List<Entry> Load()
    {
        try
        {
            using var stream = new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxIndexBytes) return [];
            byte[] encrypted = new byte[(int)stream.Length];
            stream.ReadExactly(encrypted);
            byte[] data = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            var entries = JsonSerializer.Deserialize<List<Entry>>(data);
            if (entries is null || entries.Count > MaxEntries || entries.Any(e => e is null))
                return [];
            return entries;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (CryptographicException) { return []; }
        catch (JsonException) { return []; }
    }

    private void Save(List<Entry> entries)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(entries);
        byte[] encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        if (encrypted.Length > MaxIndexBytes) throw new IOException();
        string directory = Path.GetDirectoryName(index)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(encrypted);
                stream.Flush(true);
            }
            File.Move(temp, index, true);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temp); }
                catch { }
            }
        }
    }
}
