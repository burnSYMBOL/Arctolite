namespace Arctolite.Core.Apps.Notes;

/// <summary>
/// Notes' autosave rules (3.13): notes save themselves — a moment after you stop typing, when you switch tabs or apps,
/// when you close Notes and when Windows signs out. Untitled notes get a file in the Notes folder named after their
/// first line, so closing never asks "Save changes?".
/// </summary>
public static class NoteAutoSave
{
    /// <summary>The longest file name made from a first line (without the extension).</summary>
    public const int MaxNameLength = 48;

    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    static readonly char[] Invalid = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };

    /// <summary>
    /// A file name (no extension) for an untitled note: its first non-empty line (of the first 20), without Markdown
    /// heading/list marks and characters Windows doesn't allow, at most <see cref="MaxNameLength"/> characters, cut at a
    /// word. With no usable line: "Note 2026-12-07 15.30.12".
    /// </summary>
    public static string BaseName(string? text, DateTime now)
    {
        string fallback = "Note " + now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(text)) return fallback;
        int lines = 0;
        foreach (var raw in text.Split('\n'))
        {
            if (++lines > 20) break;
            var clean = Clean(raw);
            if (clean.Length > 0) return clean;
        }
        return fallback;
    }

    static string Clean(string line)
    {
        var sb = new System.Text.StringBuilder(line.Length);
        foreach (var c in line)
        {
            if (char.IsControl(c) || Array.IndexOf(Invalid, c) >= 0) sb.Append(' ');
            else sb.Append(c);
        }
        var t = sb.ToString().Trim().TrimStart('#', '-', '*', '>', '+', ' ', '[', ']').Trim();
        // Collapse runs of spaces.
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        if (t.Length > MaxNameLength)
        {
            int cut = t.LastIndexOf(' ', MaxNameLength);
            t = (cut >= MaxNameLength / 2 ? t[..cut] : t[..MaxNameLength]).Trim();
        }
        // Windows drops trailing dots and spaces; device names can't be file names.
        t = t.TrimEnd('.', ' ');
        if (t.Length == 0 || Reserved.Contains(t)) return "";
        return t;
    }

    /// <summary>"name.md" in <paramref name="dir"/>, or "name (2).md", "name (3).md"… when it's taken.</summary>
    public static string UniquePath(string dir, string baseName, string extension, Func<string, bool> exists)
    {
        var path = Path.Combine(dir, baseName + extension);
        for (int i = 2; exists(path) && i < 10000; i++) path = Path.Combine(dir, $"{baseName} ({i}){extension}");
        return path;
    }

    /// <summary>An untitled tab is given a file once it has something in it (not just spaces); locked notes always have one.</summary>
    public static bool ShouldAutoName(bool hasPath, bool isLocked, string? text) =>
        !hasPath && !isLocked && !string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// Closing a tab asks "Save changes?" only when autosave couldn't save it: autosave is switched off, or saving
    /// failed. An empty untitled tab just closes.
    /// </summary>
    public static bool AskOnClose(bool dirty, bool emptyUntitled, bool autoSaved) => dirty && !emptyUntitled && !autoSaved;
}

/// <summary>
/// The typing debounce: due <see cref="Delay"/> after the last change, or at the latest <see cref="MaxWait"/> after
/// the first unsaved change (so a long stretch of typing is still saved now and then).
/// </summary>
public sealed class AutoSaveDebounce
{
    public TimeSpan Delay { get; }
    public TimeSpan MaxWait { get; }
    DateTime? _first, _last;

    public AutoSaveDebounce(TimeSpan? delay = null, TimeSpan? maxWait = null)
    {
        Delay = delay ?? TimeSpan.FromSeconds(1);
        MaxWait = maxWait ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>Something was typed.</summary>
    public void Changed(DateTime now)
    {
        _first ??= now;
        _last = now;
    }

    /// <summary>There are changes waiting to be saved.</summary>
    public bool Pending => _last is not null;

    /// <summary>Time to save now.</summary>
    public bool IsDue(DateTime now) => _last is { } last && _first is { } first && (now - last >= Delay || now - first >= MaxWait);

    /// <summary>Saved (by the debounce or any other trigger): nothing pending.</summary>
    public void Saved() => _first = _last = null;
}
