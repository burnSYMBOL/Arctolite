using System.Diagnostics;
using System.Text;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>macOS' own index of the files on this Mac, asked for names and tags. Nothing leaves the Mac, nothing is logged.</summary>
public static class Spotlight
{
    /// <summary>For the checks: instead of the index (query, folder → paths).</summary>
    internal static Func<string, string?, List<string>>? StandIn;
    public static string Quote(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("*", "\\*").Replace("?", "\\?");
    public static async Task Ask(string query, string? folder, Action<string> found, CancellationToken stop)
    {
        if (StandIn is not null) { foreach (var p in StandIn(query, folder)) found(p); return; }
        var i = new ProcessStartInfo("/usr/bin/mdfind") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 }; i.ArgumentList.Add("-0"); if (folder is not null) { i.ArgumentList.Add("-onlyin"); i.ArgumentList.Add(folder); } i.ArgumentList.Add(query);
        using var p_ = Process.Start(i); if (p_ is null) return; p_.ErrorDataReceived += (_, _) => { }; p_.BeginErrorReadLine(); using var _ = stop.Register(() => { try { p_.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
        var buf = new char[8192]; var rest = new StringBuilder(); int n; while ((n = await p_.StandardOutput.ReadAsync(buf.AsMemory(), CancellationToken.None)) > 0) for (int k = 0; k < n; k++) if (buf[k] == '\0') { found(rest.ToString()); rest.Clear(); } else rest.Append(buf[k]); await p_.WaitForExitAsync(CancellationToken.None);
    }
}

/// <summary>Finds files by name, by what's in them, by kind, date and size: in a folder and everything in it, or everywhere.</summary>
public static class Finding
{
    public const int Most = 5000;
    /// <summary>Every word of what was typed is in the name, capitals and accents aside.</summary>
    public static bool Fits(string name, string[] words) => words.All(w => System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);
    public static string[] Words(string typed) => typed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    /// <summary>Spotlight's question for words in the names or in the files, and for what the filters ask.</summary>
    static string Query(string[] words, bool text, SmartFolder? sieve)
    {
        var all = new List<string>(); if (words.Length > 0) all.Add(text ? InText(words) : Named(words)); if (sieve is null) return string.Join(" && ", all);
        if (sieve.Kinds.Count > 0) all.Add("(" + string.Join(" || ", sieve.Kinds.SelectMany(StorageScanner.ExtensionsOf).Select(e => $"kMDItemFSName == \"*{e}\"c")) + ")");
        if (sieve.Modified != SmartDate.Any && SmartFolders.Since(sieve.Modified, DateTime.Now, Week) is { } since) all.Add($"kMDItemFSContentChangeDate >= $time.iso({since.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ})"); if (sieve.MinSize > 0) all.Add($"kMDItemFSSize >= {sieve.MinSize}"); if (sieve.MaxSize > 0) all.Add($"kMDItemFSSize <= {sieve.MaxSize}"); return string.Join(" && ", all);
    }
    static DayOfWeek Week => System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
    public static string InText(string[] words) => string.Join(" && ", words.Select(w => $"kMDItemTextContent == \"{Spotlight.Quote(w)}*\"cdw"));
    /// <summary>Something is asked for besides words.</summary>
    public static bool Asks(SmartFolder? f) => f is not null && (f.Kinds.Count > 0 || f.Modified != SmartDate.Any || f.MinSize > 0 || f.MaxSize > 0);
    public static bool Passes(Entry e, SmartFolder? f) => !Asks(f) || SmartFolders.Matches(f!, new(e.Path, e.IsFolder, Math.Max(0, e.Size), e.Modified, 0), DateTime.Now, 0, Week);
    /// <summary>Every word is in this plain text file.</summary>
    static bool Says(string path, Seen s, string[] words) { if (s.Kind != Kind.File || s.InCloud || s.Size is 0 or > 5_000_000 || !Kinds.Text(Path.GetExtension(path))) return false; try { return Fits(File.ReadAllText(path), words); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    static string Named(string[] words) => string.Join(" && ", words.Select(w => $"kMDItemFSName == \"*{Spotlight.Quote(w.Replace('/', ':'))}*\"cd"));

    /// <summary>
    /// Spotlight first (at once), then, for one folder, a look through it for what Spotlight doesn't have. Things inside apps and
    /// other packages, and hidden ones unless they are shown, are left out. Says who answered.
    /// </summary>
    /// <param name="text">The words are looked for in the files, not in their names.</param>
    public static async Task<string> Search(string typed, string? folder, bool hidden, Action<List<Entry>> found, CancellationToken stop, SmartFolder? sieve = null, bool text = false)
    {
        var words = Words(typed); if (words.Length == 0 && !Asks(sieve)) return ""; var seen = new HashSet<string>(StringComparer.Ordinal); var next = new List<Entry>(); long told = 0; int spot = 0;
        bool Take(string p, bool sure = false) { if (seen.Count >= Most || !text && !Fits(Names.Shown(Disk.Name(p)), words)) return false; if (text && !sure && (seen.Contains(p) || !Says(p, Disk.Peek(p), words))) return false; if (Packages.Within(p, folder ?? "/") || !hidden && HiddenPlace(p, folder ?? "/")) return false; if (seen.Contains(p) || Entry.At(p) is not { } e || !hidden && e.Hidden || !Passes(e, sieve) || !seen.Add(p)) return false; lock (next) next.Add(e); Tell(false); return true; }
        void Tell(bool now) { if (!now && Environment.TickCount64 - told < 150) return; told = Environment.TickCount64; List<Entry> l; lock (next) { if (next.Count == 0) return; l = [.. next]; next.Clear(); } found(l); }
        await Task.Run(async () =>
        {
            await Spotlight.Ask(Query(words, text, sieve), folder, p => { if (!stop.IsCancellationRequested && Take(p, true)) spot++; }, stop); Tell(true); if (folder is null) return; int dev = Disk.Peek(folder).Dev; var go = new Queue<string>(); go.Enqueue(folder);
            while (go.Count > 0 && !stop.IsCancellationRequested && seen.Count < Most)
            {
                var d = go.Dequeue(); try { foreach (var p in Disk.In(d)) { if (stop.IsCancellationRequested) return; var n = Disk.Name(p); if (!hidden && n.StartsWith('.')) continue; Take(p); var s = Disk.Peek(p); if (s.Kind == Kind.Folder && s.Dev == dev && !Packages.Is(n) && (hidden || !s.Hidden) && !string.Equals(p, Spots.Of("Library"), StringComparison.OrdinalIgnoreCase)) go.Enqueue(p); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            Tell(true);
        }, CancellationToken.None);
        return folder is null ? "Found with Spotlight" : spot > 0 && spot == seen.Count ? "Found with Spotlight" : spot > 0 ? "Found with Spotlight and by looking through the folder" : "Found by looking through the folder";
    }
    /// <summary>For the checks: instead of asking Spotlight what was opened.</summary>
    internal static Func<List<string>>? RecentStandIn;
    /// <summary>The user's own files opened in the last 30 days, the latest first. macOS notes on each file when that was.</summary>
    public static async Task<List<Entry>> Recent(CancellationToken stop)
    {
        List<string> l = []; if (RecentStandIn is not null) l = RecentStandIn(); else await Spotlight.Ask("kMDItemLastUsedDate >= $time.today(-30) && kMDItemContentTypeTree != \"public.folder\" && kMDItemContentTypeTree != \"com.apple.application\"", Spots.Home, l.Add, stop);
        return await Task.Run(() => l.Where(p => !HiddenPlace(p, "/") && !Packages.Within(p, "/")).Select(p => Entry.At(p) is { IsFolder: false, Hidden: false } e ? new Entry { Path = e.Path, Seen = e.Seen, To = e.To, Tags = e.Tags, Labels = e.Labels, When = Used(p) ?? e.Modified } : null).OfType<Entry>().OrderByDescending(e => e.When).Take(300).ToList(), stop);
    }
    static DateTime? Used(string path) => Disk.Attribute(path, "com.apple.lastuseddate#PS") is { Length: >= 8 } b && BitConverter.ToInt64(b) is > 0 and < 100_000_000_000 and var s ? DateTime.UnixEpoch.AddSeconds(s).ToLocalTime() : null;
    static bool HiddenPlace(string p, string root) { bool mine = p.StartsWith(Spots.Home + "/"); if (!mine && (p.StartsWith("/System/") || p.StartsWith("/Library/") || p.StartsWith("/private/") || p.StartsWith("/usr/"))) return !root.StartsWith(p[..p.IndexOf('/', 1)]); if (p.StartsWith(Spots.Of("Library") + "/") && !p.StartsWith(Spots.Cloud) && !root.StartsWith(Spots.Of("Library"))) return true; return p[(mine ? Spots.Home : root).TrimEnd('/').Length..].Contains("/."); }
}
