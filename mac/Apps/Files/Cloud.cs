using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>
/// Files kept in iCloud (or another cloud macOS looks after): fetched now, or taken off this Mac while they stay in the
/// cloud. macOS does both, and refuses to take off what isn't in the cloud yet. Only when somebody clicks.
/// </summary>
public static class Cloud
{
    internal static Func<string, bool>? KeptStandIn; internal static Func<string, bool, string?>? StandIn;
    static nint Manager => Mac.Send(Mac.C("NSFileManager"), Mac.S("defaultManager"));
    static nint Url(string p) => Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(p));
    /// <summary>It's in a folder that macOS keeps in a cloud. (Asked only for places where that can be.)</summary>
    public static bool Kept(string path)
    {
        if (KeptStandIn is { } s) return s(path); if (MacApp.Headless || !new[] { "Library/Mobile Documents", "Library/CloudStorage", "Desktop", "Documents" }.Any(d => path.StartsWith(Spots.Of(d) + "/", StringComparison.OrdinalIgnoreCase))) return false;
        return Mac.Pool(() => (byte)Mac.Send(Manager, Mac.S("isUbiquitousItemAtURL:"), Url(path)) != 0);
    }
    /// <summary>Starts fetching it; what went wrong, or null.</summary>
    public static string? Fetch(string path) => Do(path, true);
    /// <summary>Takes it off this Mac; it stays in the cloud.</summary>
    public static string? Free(string path) => Do(path, false);
    static unsafe string? Do(string path, bool fetch)
    {
        if (StandIn is { } s) return s(path, fetch); if (MacApp.Headless) return "Not in a check.";
        return Mac.Pool(() => { nint err = 0; if ((byte)Mac.Send(Manager, Mac.S(fetch ? "startDownloadingUbiquitousItemAtURL:error:" : "evictUbiquitousItemAtURL:error:"), Url(path), (nint)(&err)) != 0) return null; var why = err == 0 ? "" : Mac.Text(Mac.Send(err, Mac.S("localizedDescription"))); return $"“{Names.Shown(Disk.Name(path))}”: " + (why.Length > 0 ? why : fetch ? "macOS couldn't download it." : "macOS keeps it on this Mac. It may not be in the cloud completely yet."); });
    }
}
