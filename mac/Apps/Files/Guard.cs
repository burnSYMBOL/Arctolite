using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>What Files shows but never changes: macOS' own folders, the home folder's fixed folders, drives themselves.</summary>
public static class Guard
{
    static readonly string[] System_ = ["/System", "/bin", "/sbin", "/usr", "/Library", "/dev", "/cores", "/etc", "/private/etc", "/private/var"];
    static readonly string[] Themselves = ["/", "/Applications", "/Applications/Utilities", "/Users", "/Users/Shared", "/Volumes", "/private", "/private/tmp", "/tmp", "/var", "/opt", "/home", "/net"];
    static readonly string[] AtHome = ["", "Desktop", "Documents", "Downloads", "Library", "Movies", "Music", "Pictures", "Public", "Applications", ".Trash", "Library/Mobile Documents", "Library/Mobile Documents/com~apple~CloudDocs", "Library/CloudStorage"];
    static readonly string[] Open = ["/usr/local", "/private/var/folders"];
    static string Home => Spots.Home;

    static bool Under(string p, string folder) => p.Length > folder.Length && p[folder.Length] == '/' && p.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The path with the links in the folders above it followed, and in one spelling.</summary>
    static string Plain(string path, bool whole)
    {
        path = path.Length > 1 ? path.TrimEnd('/') : path; string p;
        if (whole || path == "/") p = Disk.Real(path) ?? path; else { var up = Disk.Real(Disk.Parent(path)) ?? Disk.Parent(path); p = up == "/" ? "/" + Disk.Name(path) : up + "/" + Disk.Name(path); }
        const string data = "/System/Volumes/Data"; if (Under(p, data)) p = p[data.Length..]; else if (Same(p, data)) p = "/"; return p.Normalize();
    }
    static bool Os(string p) => (System_.Any(s => Same(p, s) || Under(p, s)) && !Open.Any(o => Under(p, o))) || Library(p);
    /// <summary>The top levels of the user's own Library belong to macOS and the apps; deeper down is the user's business.</summary>
    static bool Library(string p) { var l = Real(Home) + "/Library"; return Under(p, l) && Same(Disk.Parent(p), l) || Under(p, Real(Home) + "/.Trash"); }
    static string? _home, _real; static string Real(string h) { if (_home == h) return _real!; _real = (Disk.Real(h) ?? h).Normalize(); _home = h; return _real; }

    /// <summary>Why this can't be moved, renamed or put in the Trash; null when it can.</summary>
    public static string? WhyFixed(string path)
    {
        var p = Plain(path, false); var n = Disk.Name(path);
        if (Os(p)) return $"“{n}” belongs to macOS, so Files leaves it alone.";
        if (Themselves.Any(t => Same(p, t)) || AtHome.Any(h => Same(p, h == "" ? Real(Home) : Real(Home) + "/" + h))) return $"“{n}” is one of the Mac's own folders, so it stays where it is.";
        if (Same(Disk.Parent(p), "/Users")) return $"“{n}” is somebody's home folder, so it stays where it is.";
        var s = Disk.Peek(path); if (s.Kind == Kind.Folder && Disk.Peek(Disk.Parent(path)) is { Exists: true } up && up.Dev != s.Dev) return $"“{n}” is a drive. Eject it instead.";
        if (s.Locked) return $"“{n}” is locked. Unlock it in Get Info first.";
        return null;
    }
    /// <summary>Why nothing can be put into this folder; null when it can.</summary>
    public static string? WhyClosed(string folder)
    {
        var p = Plain(folder, true); var n = Disk.Name(folder);
        if (p == "/" || Os(p) || Same(p, "/Volumes") || Same(p, "/Users") || Same(p, "/private")) return $"“{n}” belongs to macOS, so Files doesn't put anything there.";
        if (Same(p, Real(Home) + "/Library")) return "The Library folder belongs to macOS and your apps, so Files doesn't put anything there.";
        if (Same(p, Real(Home) + "/.Trash")) return "To throw something away, use Move to Trash.";
        if (Disk.DriveOf(folder) is { ReadOnly: true }) return "That drive can only be read, not changed.";
        return null;
    }
}
