using System.Text;

namespace Arctolite.Core.Discovery;

/// <summary>One app as the App Library's de-duplication sees it.</summary>
/// <param name="ExePath">The resolved program a shortcut starts (null for Store apps and links).</param>
/// <param name="Arguments">Arguments it's started with (two shortcuts to one exe with different arguments are different apps).</param>
/// <param name="AppUserModelId">The Windows app id (Store apps, and Win32 apps that set one), if known.</param>
/// <param name="Protected">Arctolite's own apps: always kept and never merged by name ("Photos" vs Windows' Photos).</param>
public readonly record struct DedupeItem(string Id, string Name, string? ExePath, string? Arguments, string? AppUserModelId, string Source, bool Protected = false);

/// <summary>
/// The App Library (3.9) lists every app once, though it's found in many places: the Start menu (yours and all
/// users'), the desktop (yours and the public one), taskbar pins, App Paths and Store packages. Two entries are the
/// same app when they share an AppUserModelID, start the same exe with the same arguments, or have the same name
/// (ignoring case, "(x64)", "®", "- Shortcut"…) and nothing says they differ. The best source wins.
/// </summary>
public static class AppDedupe
{
    /// <summary>Which copy is kept: Arctolite's own, then Start menu / Store (the Apps folder), games stores, desktop, taskbar, the rest.</summary>
    public static int Rank(string source, bool isProtected) => isProtected ? 0 : source switch
    {
        "Custom" => 0,
        "Store" => 1,
        "StartMenu" => 2,
        "Steam" or "Epic" => 3,
        "Desktop" => 4,
        "Taskbar" => 5,
        "Portable" => 6,
        "AppPaths" => 7,
        _ => 8,
    };

    /// <summary>The kept entries (in their original order) and, for each dropped one, the entry it duplicates.</summary>
    public static (List<DedupeItem> Kept, Dictionary<string, string> DroppedInto) Merge(IEnumerable<DedupeItem> items)
    {
        var all = items.Select((x, i) => (x, i)).ToList();
        var byAumid = new Dictionary<string, DedupeItem>(StringComparer.OrdinalIgnoreCase);
        var byExe = new Dictionary<string, DedupeItem>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<DedupeItem>>(StringComparer.Ordinal);
        var kept = new List<(DedupeItem Item, int Index)>();
        var dropped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Best source first, so it's the one kept; the result keeps the original order.
        foreach (var (x, i) in all.OrderBy(t => Rank(t.x.Source, t.x.Protected)).ThenBy(t => t.i))
        {
            if (!seenIds.Add(x.Id)) continue;
            var aumid = string.IsNullOrWhiteSpace(x.AppUserModelId) ? null : x.AppUserModelId.Trim();
            var exe = ExeKey(x.ExePath, x.Arguments);
            var name = NormalizeName(x.Name);
            DedupeItem? same = null;
            if (!x.Protected)
            {
                if (aumid is not null && byAumid.TryGetValue(aumid, out var a)) same = a;
                else if (exe is not null && byExe.TryGetValue(exe, out var e)) same = e;
                else if (name.Length > 0 && byName.TryGetValue(name, out var named))
                {
                    // Same name: the same app unless both name different programs (or one is Arctolite's own).
                    var x0 = NormalizePath(x.ExePath);
                    foreach (var n in named)
                    {
                        if (n.Protected) continue;
                        var n0 = NormalizePath(n.ExePath);
                        if (x0 is null || n0 is null || x0 == n0) { same = n; break; }
                    }
                }
            }
            if (same is { } s) { dropped[x.Id] = s.Id; continue; }
            kept.Add((x, i));
            if (aumid is not null) byAumid.TryAdd(aumid, x);
            if (exe is not null && !x.Protected) byExe.TryAdd(exe, x);
            if (name.Length > 0)
            {
                if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<DedupeItem>();
                list.Add(x);
            }
        }
        return (kept.OrderBy(k => k.Index).Select(k => k.Item).ToList(), dropped);
    }

    /// <summary>An exe and its arguments as one key (null without an exe).</summary>
    public static string? ExeKey(string? exePath, string? arguments)
    {
        var p = NormalizePath(exePath);
        if (p is null) return null;
        var args = string.Join(' ', (arguments ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        return args.Length == 0 ? p : p + "|" + args;
    }

    /// <summary>A path compared without case, quotes, forward slashes or doubled separators.</summary>
    public static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim().Trim('"').Trim().Replace('/', '\\');
        while (p.Contains("\\\\", StringComparison.Ordinal) && !p.StartsWith("\\\\", StringComparison.Ordinal)) p = p.Replace("\\\\", "\\");
        return p.Length == 0 ? null : p.TrimEnd('\\').ToLowerInvariant();
    }

    static readonly string[] Noise = { "(x64)", "(x86)", "(64-bit)", "(32-bit)", "(64 bit)", "(32 bit)", "64-bit", "32-bit", "- shortcut", "– shortcut", "shortcut" };

    /// <summary>A name as compared: lower case, no ®/™/©, no "(x64)" or "- Shortcut", accents and punctuation folded, single spaces.</summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var s = name.ToLowerInvariant().Replace("®", "").Replace("™", "").Replace("©", "");
        for (bool again = true; again;)
        {
            again = false;
            foreach (var n in Noise)
                if (s.Length > n.Length && s.EndsWith(n, StringComparison.Ordinal)) { s = s[..^n.Length].TrimEnd(); again = true; }
        }
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) || c == '+' || c == '#' ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
