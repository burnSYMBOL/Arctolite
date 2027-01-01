using System.Runtime.InteropServices;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>
/// Servers as drives (SMB, AFP, NFS, WebDAV, FTP): macOS connects, asks for the name and password in its own window and keeps
/// them in the Keychain if the person wants that. Files never sees a password.
/// </summary>
public static unsafe partial class Servers
{
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [LibraryImport("/System/Library/Frameworks/NetFS.framework/NetFS")] private static partial int NetFSMountURLSync(nint url, nint at, nint user, nint password, nint open, nint mount, nint* points);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);

    /// <summary>For the checks: instead of connecting (the address → where the drive is, or why not).</summary>
    internal static Func<string, (string? Path, string? Problem)>? StandIn;

    /// <summary>Connects; gives the drive's folder, or why it didn't work (both null: the person cancelled). Takes its time: never on the UI thread.</summary>
    public static (string? Path, string? Problem) Connect(string url)
    {
        if (StandIn is not null) return StandIn(url); if (Mac.Quiet) return (null, "Not in a check.");
        return Mac.Pool(() =>
        {
            var u = Mac.Send(Mac.C("NSURL"), Mac.S("URLWithString:"), Mac.Str(url)); if (u == 0) return ((string?)null, (string?)"That doesn't look like an address."); nint points = 0; int e = NetFSMountURLSync(u, 0, 0, 0, 0, 0, &points); string? at = null;
            if (points != 0) { at = Mac.Each(points).Select(Mac.Text).FirstOrDefault(p => p.Length > 0); CFRelease(points); } if (at is not null && e is 0 or 17) return (at, null); return e is 0 or 17 ? (null, "It's connected, but macOS didn't say where. Look under Drives.") : e is -128 or 89 or -6004 ? (null, null) : (null, Why(e, ServerAddress.Title(url)));
        });
    }
    /// <summary>macOS has what is needed.</summary>
    internal static bool Works => NativeLibrary.TryLoad("/System/Library/Frameworks/NetFS.framework/NetFS", out var h) && NativeLibrary.TryGetExport(h, "NetFSMountURLSync", out _);
    static string Why(int e, string name) => e switch
    {
        2 => $"“{name}” has no folder of that name.", 13 or 1 or 80 or -5023 or -5000 => $"“{name}” didn't accept the name or password.", 60 or 51 or 64 or 65 or -5019 => $"“{name}” doesn't answer. Is it on, and on the same network?",
        61 => $"“{name}” is there, but doesn't offer this kind of connection.", 68 or -1003 or -6003 => $"There's no server called “{name}”.", -6602 or -5042 => $"“{name}” has nothing to share.", -6600 => $"“{name}” speaks a version macOS doesn't.", _ => $"“{name}” can't be reached (macOS says {e})."
    };
}

/// <summary>A server somebody connected to before.</summary>
public sealed class SavedServer { public string Url { get; set; } = ""; public string Name { get; set; } = ""; }
