namespace Arctolite.Core.Apps.Center;

/// <summary>Core Audio's session states (AudioSessionState).</summary>
public enum AudioSessionStateKind { Inactive = 0, Active = 1, Expired = 2 }

/// <summary>One Core Audio session as read from Windows (plain data, no COM).</summary>
/// <param name="Id">The session instance identifier (unique per session).</param>
/// <param name="ProcessId">0 for the system sounds session.</param>
public sealed record AudioSessionInfo(string Id, int ProcessId, string? ExePath, string? DisplayName, string? ProcessName,
    bool IsSystemSounds, float Volume, bool Muted, AudioSessionStateKind State);

/// <summary>One row in the volume mixer: an app (all its sessions together) or the system sounds.</summary>
public sealed record MixerApp(string Key, string Name, string? ExePath, IReadOnlyList<string> SessionIds, float Volume, bool Muted, bool Active, bool IsSystemSounds);

/// <summary>Grouping and naming the mixer's rows (pure).</summary>
public static class MixerLogic
{
    public const string SystemKey = "system";

    /// <summary>
    /// One row per app (sessions grouped by exe path, else by process id), expired sessions left out. Volume is the
    /// loudest session's, muted only when every session is. Playing apps first, then by name; system sounds last.
    /// </summary>
    public static List<MixerApp> Group(IEnumerable<AudioSessionInfo> sessions, Func<string?, string?>? friendlyName = null)
    {
        var groups = sessions.Where(s => s.State != AudioSessionStateKind.Expired)
            .GroupBy(s => s.IsSystemSounds ? SystemKey : !string.IsNullOrWhiteSpace(s.ExePath) ? "exe:" + s.ExePath!.ToLowerInvariant() : "pid:" + s.ProcessId);
        var list = new List<MixerApp>();
        foreach (var g in groups)
        {
            var items = g.ToList();
            bool system = g.Key == SystemKey;
            var first = items[0];
            string name = system ? "System sounds" : Name(items, friendlyName);
            list.Add(new MixerApp(g.Key, name, system ? null : first.ExePath, items.Select(s => s.Id).ToList(),
                items.Max(s => s.Volume), items.All(s => s.Muted), items.Any(s => s.State == AudioSessionStateKind.Active), system));
        }
        return list.OrderBy(a => a.IsSystemSounds).ThenByDescending(a => a.Active).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static string Name(List<AudioSessionInfo> items, Func<string?, string?>? friendlyName)
    {
        // A display name the app set itself wins ("@%SystemRoot%\…,-202" resource strings aren't readable here).
        var dn = items.Select(s => s.DisplayName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith('@'));
        if (dn is not null) return dn.Trim();
        var exe = items[0].ExePath;
        if (friendlyName?.Invoke(exe) is { Length: > 0 } f) return f;
        var pn = items.Select(s => s.ProcessName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        if (pn is not null) return Pretty(pn);
        if (!string.IsNullOrWhiteSpace(exe)) return Pretty(Path.GetFileNameWithoutExtension(exe));
        return items[0].ProcessId > 0 ? "App " + items[0].ProcessId : "App";
    }

    /// <summary>"msedge" → "Msedge", "spotify" → "Spotify" (a last resort when the exe has no description).</summary>
    public static string Pretty(string name)
    {
        name = name.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length == 0 ? "App" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>0..1 → "73 %"-style whole percent.</summary>
    public static int Percent(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 100);

    /// <summary>A mixer row's key changes only with what it shows: the list is rebuilt only when this changes.</summary>
    public static string Signature(IEnumerable<MixerApp> apps) => string.Join("|", apps.Select(a => a.Key + ":" + a.SessionIds.Count));
}
