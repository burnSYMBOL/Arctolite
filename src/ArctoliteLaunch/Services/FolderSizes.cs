using System.Collections.Concurrent;

namespace Arctolite.Services;

/// <summary>
/// Folder sizes for Arctolite Files' list and column views, worked out in the background (two folders at a time, so
/// the disk isn't swamped) and cached. A cached size is trusted while the folder's own "date modified" is unchanged
/// and it's under 30 minutes old: a folder's date only changes when something directly inside it is added, removed or
/// renamed, so the age limit catches changes deeper down. Links (junctions) aren't followed.
/// </summary>
public static class FolderSizes
{
    static readonly ConcurrentDictionary<string, (DateTime mtime, DateTime at, long size)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly SemaphoreSlim Slots = new(2);
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    /// <summary>The cached size if it's still good, else null (doesn't touch the disk).</summary>
    public static long? Peek(string path, DateTime mtime) =>
        Cache.TryGetValue(path, out var c) && c.mtime == mtime && DateTime.UtcNow - c.at < MaxAge ? c.size : null;

    /// <summary>The size of everything inside a folder, or null when cancelled or unreadable.</summary>
    public static async Task<long?> GetAsync(string path, DateTime mtime, CancellationToken ct)
    {
        if (Peek(path, mtime) is { } hit) return hit;
        try { await Slots.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }
        try
        {
            if (Peek(path, mtime) is { } hit2) return hit2;
            var size = await Task.Run(() => Measure(path, ct), ct).ConfigureAwait(false);
            if (size is { } s) Cache[path] = (mtime, DateTime.UtcNow, s);
            return size;
        }
        catch (OperationCanceledException) { return null; }
        finally { Slots.Release(); }
    }

    static long? Measure(string path, CancellationToken ct)
    {
        try
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            long total = 0;
            int n = 0;
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts))
            {
                if ((++n & 255) == 0 && ct.IsCancellationRequested) return null;
                try { total += f.Length; } catch { }
            }
            return total;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info("Folder size: " + ex.Message); return null; }
    }

    /// <summary>Forgets a folder's size (and its parents', which include it) after the app changed what's inside.</summary>
    public static void Forget(string path)
    {
        for (var p = path.TrimEnd('\\'); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p) ?? "")
            Cache.TryRemove(p, out _);
    }
}
