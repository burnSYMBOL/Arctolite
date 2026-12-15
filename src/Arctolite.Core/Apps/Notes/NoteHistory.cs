using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Core.Apps.Notes;

/// <summary>One saved version of a note.</summary>
public sealed record NoteSnapshot(DateTime When, string File, long Bytes);

/// <summary>
/// Arctolite Notes' version history: a copy of a note's text is kept when it's saved, at most every so often (a quick
/// note saves itself a second after you stop typing, so every save would be far too many). Each note has a folder
/// (named from its path) of UTF-8 snapshots named by time. Locked notes are never kept here (they'd be plain text).
/// </summary>
public sealed class NoteHistory
{
    /// <summary>Saves you make yourself (Ctrl+S) keep a version at most this often…</summary>
    public static readonly TimeSpan ManualGap = TimeSpan.FromSeconds(30);
    /// <summary>…and automatic saves at most this often.</summary>
    public static readonly TimeSpan AutoGap = TimeSpan.FromMinutes(5);
    /// <summary>Versions kept per note (the oldest go first).</summary>
    public const int MaxVersions = 100;
    /// <summary>Bigger files aren't versioned (logs, data dumps).</summary>
    public const long MaxBytes = 2 * 1024 * 1024;
    const string Stamp = "yyyyMMdd'T'HHmmssfff";

    public string Root { get; }
    public NoteHistory(string root) { Root = root; }

    public static string KeyFor(string path)
    {
        var full = path;
        try { full = Path.GetFullPath(path); } catch { }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..20].ToLowerInvariant();
    }

    public string FolderFor(string path) => Path.Combine(Root, KeyFor(path));

    /// <summary>The note's versions, newest first.</summary>
    public IReadOnlyList<NoteSnapshot> List(string path)
    {
        var dir = FolderFor(path);
        var list = new List<NoteSnapshot>();
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "*.txt"))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var when))
                    list.Add(new NoteSnapshot(when, f, new FileInfo(f).Length));
        }
        catch { }
        list.Sort((a, b) => b.When.CompareTo(a.When));
        return list;
    }

    public static string Read(NoteSnapshot s)
    {
        try { return File.ReadAllText(s.File, Encoding.UTF8); } catch { return ""; }
    }

    /// <summary>Whether a save should keep a version: always the first time; after that only when the text changed and enough time has passed.</summary>
    public static bool ShouldRecord(DateTime? lastWhen, string? lastText, string text, bool manual, DateTime now)
    {
        if (lastWhen is null || lastText is null) return true;
        if (string.Equals(lastText, text, StringComparison.Ordinal)) return false;
        return now - lastWhen.Value >= (manual ? ManualGap : AutoGap);
    }

    /// <summary>
    /// Before a file is first overwritten, its text as it was is kept (so the very first save can be undone). Does
    /// nothing once the note has any history.
    /// </summary>
    public void Seed(string path)
    {
        try
        {
            if (Directory.Exists(FolderFor(path)) || !File.Exists(path)) return;
            var info = new FileInfo(path);
            if (info.Length == 0 || info.Length > MaxBytes) return;
            Write(path, File.ReadAllText(path), info.LastWriteTime);
        }
        catch { }
    }

    /// <summary>Keeps a version of the text just saved (if <see cref="ShouldRecord"/> says so). Returns true when it did.</summary>
    public bool Record(string path, string text, bool manual, DateTime now, bool force = false)
    {
        try
        {
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes) return false;
            var last = List(path).FirstOrDefault();
            if (!force && !ShouldRecord(last?.When, last is null ? null : Read(last), text, manual, now)) return false;
            if (force && last is not null && Read(last) == text) return false;
            Write(path, text, now);
            Prune(path);
            return true;
        }
        catch { return false; }
    }

    void Write(string path, string text, DateTime when)
    {
        var dir = FolderFor(path);
        Directory.CreateDirectory(dir);
        try { File.WriteAllText(Path.Combine(dir, "source.txt"), path); } catch { }
        var file = Path.Combine(dir, when.ToString(Stamp, CultureInfo.InvariantCulture) + ".txt");
        for (int i = 1; File.Exists(file); i++) file = Path.Combine(dir, when.AddMilliseconds(i).ToString(Stamp, CultureInfo.InvariantCulture) + ".txt");
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    void Prune(string path)
    {
        var list = List(path);
        foreach (var s in list.Skip(MaxVersions)) { try { File.Delete(s.File); } catch { } }
    }

    /// <summary>Forgets every version of a note (deleted, or locked — its old versions would be readable).</summary>
    public void Delete(string path)
    {
        try { var d = FolderFor(path); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
    }

    /// <summary>The history follows a renamed or moved file.</summary>
    public void Move(string from, string to)
    {
        try
        {
            var a = FolderFor(from); var b = FolderFor(to);
            if (!Directory.Exists(a) || Directory.Exists(b)) return;
            Directory.Move(a, b);
            try { File.WriteAllText(Path.Combine(b, "source.txt"), to); } catch { }
        }
        catch { }
    }
}

/// <summary>A line-by-line difference between two texts (for the history preview).</summary>
public static class LineDiff
{
    public enum Kind { Same, Added, Removed }
    public readonly record struct Line(Kind Kind, string Text);

    /// <summary>
    /// The lines of <paramref name="before"/> and <paramref name="after"/> as unchanged, removed and added (a longest
    /// common subsequence on the part that differs; a very large middle is shown as all removed then all added).
    /// </summary>
    public static IReadOnlyList<Line> Compute(string before, string after, int maxCells = 4_000_000)
    {
        var a = Split(before); var b = Split(after);
        int pre = 0;
        while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
        int suf = 0;
        while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;
        var result = new List<Line>();
        for (int i = 0; i < pre; i++) result.Add(new Line(Kind.Same, a[i]));
        int n = a.Length - pre - suf, m = b.Length - pre - suf;
        if ((long)n * m > maxCells)
        {
            for (int i = 0; i < n; i++) result.Add(new Line(Kind.Removed, a[pre + i]));
            for (int j = 0; j < m; j++) result.Add(new Line(Kind.Added, b[pre + j]));
        }
        else
        {
            // lcs[i, j]: the longest common run of a[i..] and b[j..] (within the middle).
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = a[pre + i] == b[pre + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (a[pre + x] == b[pre + y]) { result.Add(new Line(Kind.Same, a[pre + x])); x++; y++; }
                else if (lcs[x + 1, y] >= lcs[x, y + 1]) { result.Add(new Line(Kind.Removed, a[pre + x])); x++; }
                else { result.Add(new Line(Kind.Added, b[pre + y])); y++; }
            }
            for (; x < n; x++) result.Add(new Line(Kind.Removed, a[pre + x]));
            for (; y < m; y++) result.Add(new Line(Kind.Added, b[pre + y]));
        }
        for (int i = a.Length - suf; i < a.Length; i++) result.Add(new Line(Kind.Same, a[i]));
        return result;
    }

    /// <summary>"+3 −1" for a list of differences.</summary>
    public static (int added, int removed) Count(IReadOnlyList<Line> diff) => (diff.Count(l => l.Kind == Kind.Added), diff.Count(l => l.Kind == Kind.Removed));

    static string[] Split(string s) => s.Length == 0 ? Array.Empty<string>() : s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
