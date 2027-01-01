using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// 1.2.2: songs that are in a cloud (iCloud Drive and the like) and not on this Mac. Whoever reads one waits until macOS has
/// fetched it all, minutes perhaps, so only the song that's wanted is read, and never where something else waits for it.
/// </summary>
static partial class Away
{
    /// <summary>For the checks: which songs are in a cloud, and how one is fetched.</summary>
    internal static Func<string, bool>? StandIn; internal static Func<string, bool>? FetchStandIn;
    static readonly ConcurrentDictionary<string, Task<bool>> Coming = new(StringComparer.Ordinal);

    /// <summary>It's only in the cloud. Looks at what the disk says about the file, which fetches nothing.</summary>
    public static unsafe bool Is(string path)
    {
        if (StandIn is { } s) return s(path); byte* b = stackalloc byte[256]; return LStat(path, b) == 0 && (*(uint*)(b + 116) & 0x40000000) != 0; // st_flags: SF_DATALESS
    }
    /// <summary>Waits, on a thread of its own, until it's here. False: macOS couldn't fetch it (offline, say). Asked twice, it's fetched once.</summary>
    public static Task<bool> Fetch(string path) => Coming.GetOrAdd(path, p =>
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            bool ok = false; try { if (FetchStandIn is { } f) ok = f(p); else { using var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); ok = s.ReadByte() >= 0; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Warn("Fetching a song: " + e.Message); }
            Coming.TryRemove(p, out _); done.SetResult(ok);
        }) { IsBackground = true, Name = "Cloud" }.Start(); return done.Task;
    });
    [LibraryImport("libSystem.dylib", EntryPoint = "lstat", StringMarshalling = StringMarshalling.Utf8)] private static unsafe partial int LStat(string path, byte* into);
}
