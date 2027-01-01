using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>One note as the list shows it. <paramref name="Folder"/>: below the Notes folder ("Work/Ideas"; "" at the top).</summary>
sealed record NoteInfo(string Path, string Folder, string Title, IReadOnlyList<string> Tags, long Edited, bool Locked)
{
    /// <summary>What it links to: "[[Name" or the address of a file.</summary>
    public IReadOnlyList<string> Links { get; init; } = [];
    public DateTime When => new DateTime(Edited, DateTimeKind.Utc).ToLocalTime();
    public bool Equals(NoteInfo? o) => o is not null && Path == o.Path && Title == o.Title && Edited == o.Edited && Tags.SequenceEqual(o.Tags) && Links.SequenceEqual(o.Links);
    public override int GetHashCode() => HashCode.Combine(Path, Edited);
}
/// <summary>A place where the searched words are: line and column from 1.</summary>
sealed record TextHit(string Path, int Line, int Column, int Length, string Text, int At);

/// <summary>
/// What's in the Notes folder: the notes, their folders (real folders on the disk) and tags (#words in the text). Read in
/// the background; a file is only read again when it changed. The notes themselves stay plain files any app can open.
/// </summary>
static partial class NoteLibrary
{
    public const int Most = 10_000; static readonly string[] Kinds = [".md", ".markdown", ".txt", NotesLock.Extension];
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj", "__pycache__", Attachments };
    /// <summary>The folder beside a note for its pictures and files.</summary>
    public const string Attachments = "Attachments";
    static readonly Dictionary<string, (long Stamp, string Title, IReadOnlyList<string> Tags, IReadOnlyList<string> Links)> Known = new(); static Task? _running; static bool _again;

    public static IReadOnlyList<NoteInfo> Notes { get; private set; } = []; public static IReadOnlyList<string> Folders { get; private set; } = []; public static bool Read { get; private set; }
    /// <summary>Why the folder can't be read. Null: it can.</summary>
    public static string? Trouble { get; private set; }
    public static event Action? Changed;

    public static bool IsNote(string file) => Kinds.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>Looks at the folder again, in the background; asked for several times it still runs once.</summary>
    public static Task Refresh()
    {
        if (_running is { IsCompleted: false } r) { _again = true; return r; }
        async Task Run()
        {
            do
            {
                _again = false; var root = NotesStore.Folder; var (notes, folders, why) = await Task.Run(() => Scan(root)); if (root != NotesStore.Folder) { _again = true; continue; }
                if (Read && why == Trouble && notes.SequenceEqual(Notes) && folders.SequenceEqual(Folders)) continue; Notes = notes; Folders = folders; Trouble = why; Read = true; Changed?.Invoke();
            }
            while (_again);
        }
        return _running = Run();
    }
    internal static void Forget() { Notes = []; Folders = []; Read = false; Trouble = null; Changed = null; _running = null; }

    static (List<NoteInfo>, List<string>, string?) Scan(string root)
    {
        var notes = new List<NoteInfo>(); var folders = new List<string>(); string? why = null; var todo = new Queue<(string Dir, string Rel, int Deep)>(); todo.Enqueue((root, "", 0));
        while (todo.Count > 0 && notes.Count < Most)
        {
            var (dir, rel, deep) = todo.Dequeue();
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    if ((f.Attributes & FileAttributes.Hidden) != 0 || f.Name.StartsWith('.')) continue;
                    if ((f.Attributes & FileAttributes.Directory) != 0) { if (deep < 8 && f.LinkTarget is null && !Skip.Contains(f.Name)) { var r = rel.Length == 0 ? f.Name : rel + "/" + f.Name; folders.Add(r); todo.Enqueue((f.FullName, r, deep + 1)); } continue; }
                    if (IsNote(f.Name) && notes.Count < Most) notes.Add(Look(f, rel));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (deep == 0) why = NoteFiles.Say(e); }
        }
        return (notes, folders, why);
    }
    static NoteInfo Look(FileSystemInfo f, string rel)
    {
        long at = f.LastWriteTimeUtc.Ticks; if (NotesLock.IsLockedFile(f.Name)) return new(f.FullName, rel, "Locked note", [], at, true);
        lock (Known) if (Known.TryGetValue(f.FullName, out var k) && k.Stamp == at) return new(f.FullName, rel, k.Title, k.Tags, at, false) { Links = k.Links };
        var title = NotesStore.NoteTitle(f.FullName); IReadOnlyList<string> tags = [], links = []; try { if (((FileInfo)f).Length < 2_000_000) { var text = File.ReadAllText(f.FullName); tags = Tags(text); links = NoteLinks.Targets(text); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidCastException) { }
        lock (Known) Known[f.FullName] = (at, title, tags, links); return new(f.FullName, rel, title, tags, at, false) { Links = links };
    }

    // ───────── tags ─────────

    [GeneratedRegex(@"(?<![\p{L}\p{N}#&/\[(_])#([\p{L}_][\p{L}\p{N}_/-]*)")] private static partial Regex Tag();
    [GeneratedRegex("^(?=.*[0-9])([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")] private static partial Regex Colour();
    [GeneratedRegex("`[^`]*`")] private static partial Regex Code();
    /// <summary>The #tags of a text, each once: not headings, code, web addresses or colours (#1a2b3c).</summary>
    public static IReadOnlyList<string> Tags(string text)
    {
        if (!text.Contains('#')) return []; var all = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool code = false;
        foreach (var raw in text.Split('\n')) { var l = raw.TrimStart(); if (l.StartsWith("```", StringComparison.Ordinal) || l.StartsWith("~~~", StringComparison.Ordinal)) { code = !code; continue; } if (code || !l.Contains('#')) continue; if (l.Contains('`')) l = Code().Replace(l, " "); foreach (Match m in Tag().Matches(l)) { var t = m.Groups[1].Value.TrimEnd('-', '/'); if (t.Length is > 0 and <= 60 && !Colour().IsMatch(t) && seen.Add(t)) all.Add(t); } }
        return all;
    }

    // ───────── search ─────────

    static readonly CompareInfo Words = CultureInfo.InvariantCulture.CompareInfo; const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    internal static int Find(string text, string word) { int i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); return i >= 0 ? i : text.Length < 200_000 ? Words.IndexOf(text, word, Loose) : -1; }

    /// <summary>Notes that have every word somewhere (or the tag, for #word), the ones with a word in the title first. Unsaved text of open tabs is given in <paramref name="open"/>; locked notes stay out.</summary>
    public static async Task<List<TextHit>> Search(string query, IReadOnlyDictionary<string, string> open, CancellationToken stop)
    {
        var notes = Notes.Where(n => !n.Locked).ToList(); var words = query.Split((char[])[' ', '\t', '\u00A0'], StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return [];
        return await Task.Run(() =>
        {
            var hits = new System.Collections.Concurrent.ConcurrentBag<(TextHit Hit, bool Title, long Edited)>();
            Parallel.ForEach(notes, new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = 4 }, n =>
            {
                if (!open.TryGetValue(n.Path, out var text)) try { if (new FileInfo(n.Path).Length > 20_000_000) return; text = File.ReadAllText(n.Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
                int first = -1, len = 0; foreach (var w in words) { int at; if (w.Length > 1 && w[0] == '#') { if (!Tags(text).Any(t => HasTag(t, w[1..]))) return; at = Find(text, w); } else at = Find(text, w); if (at < 0) { if (Find(System.IO.Path.GetFileNameWithoutExtension(n.Path), w) < 0) return; at = 0; } else if (first < 0) { first = at; len = w.Length; } }
                if (first < 0) first = 0; hits.Add((Hit(n.Path, text, first, len), words.All(w => Find(n.Title, w) >= 0), n.Edited));
            });
            return hits.OrderByDescending(h => h.Title).ThenByDescending(h => h.Edited).Select(h => h.Hit).Take(500).ToList();
        }, stop);
    }
    /// <summary>#work also finds #work/ideas.</summary>
    public static bool HasTag(string tag, string asked) => tag.Equals(asked, StringComparison.OrdinalIgnoreCase) || tag.StartsWith(asked + "/", StringComparison.OrdinalIgnoreCase);

    static TextHit Hit(string path, string text, int at, int len)
    {
        int line = text.AsSpan(0, at).Count('\n') + 1, start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1, end = text.IndexOf('\n', at); if (end < 0) end = text.Length; var (say, from) = Around(text[start..end], at - start); return new(path, line, at - start + 1, len, say, from);
    }
    /// <summary>The part of a line around a match, short enough for the list, and where the match is in it.</summary>
    static (string, int) Around(string line, int at)
    {
        line = line.Replace('\t', ' ').TrimEnd('\r', ' '); int cut = Math.Max(0, at - 24); if (cut > 0) { int s = line.IndexOf(' ', cut); if (s >= 0 && s < at) cut = s + 1; if (char.IsLowSurrogate(line[Math.Min(cut, line.Length - 1)])) cut++; } else while (cut < at && line[cut] == ' ') cut++; var t = line[Math.Min(cut, line.Length)..]; return ((cut > 0 && line[..cut].Trim().Length > 0 ? "…" : "") + NotesStore.Cut(t, 160), at - cut + (cut > 0 && line[..cut].Trim().Length > 0 ? 1 : 0));
    }

    /// <summary>Every line of the folder's text files with the words (or the expression). At most <paramref name="most"/>; the second value says whether there were more.</summary>
    public static async Task<(List<TextHit> Hits, bool More, string? Why)> SearchFiles(IReadOnlyList<string> files, string query, bool exact, bool expression, IReadOnlyDictionary<string, string> open, CancellationToken stop, int most = 2000)
    {
        Regex how; try { how = new Regex(expression ? query : Regex.Escape(query), (exact ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); } catch (ArgumentException) { return ([], false, "That expression isn't complete."); }
        return await Task.Run(() =>
        {
            var all = new System.Collections.Concurrent.ConcurrentDictionary<string, List<TextHit>>(); int n = 0; bool slow = false;
            try
            {
                Parallel.ForEach(files, new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = 4 }, (f, loop) =>
                {
                    if (Volatile.Read(ref n) >= most) { loop.Stop(); return; } if (!open.TryGetValue(f, out var text)) try { if (new FileInfo(f).Length is 0 or > 5_000_000) return; var b = File.ReadAllBytes(f); if (b.AsSpan(0, Math.Min(b.Length, 4000)).Contains((byte)0)) return; text = System.Text.Encoding.UTF8.GetString(b); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
                    var mine = new List<TextHit>(); int line = 0;
                    try { foreach (var raw in text.Split('\n')) { line++; if (raw.Length > 20_000) continue; var m = how.Match(raw); if (!m.Success || m.Length == 0) continue; var (say, from) = Around(raw, m.Index); mine.Add(new(f, line, m.Index + 1, m.Length, say, from)); if (Interlocked.Increment(ref n) >= most) break; } } catch (RegexMatchTimeoutException) { slow = true; }
                    if (mine.Count > 0) all[f] = mine;
                });
            }
            catch (OperationCanceledException) { throw; }
            return (files.Where(all.ContainsKey).SelectMany(f => all[f]).ToList(), n >= most, slow ? "That expression takes too long." : null);
        }, stop);
    }

    // ───────── the notes folder ─────────

    /// <summary>A free path for a file in a folder: nothing is ever written over.</summary>
    public static string Free(string dir, string name)
    {
        var p = System.IO.Path.Combine(dir, name); var stem = System.IO.Path.GetFileNameWithoutExtension(name); var ext = System.IO.Path.GetExtension(name); for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = System.IO.Path.Combine(dir, $"{stem} {i}{ext}"); return p;
    }
    /// <summary>Copies everything from one folder into another (a taken name gets a number), checks every copy, and says which file became which. Nothing is deleted.</summary>
    public static List<(string From, string To)> CopyAll(string from, string to)
    {
        var done = new List<(string, string)>(); void Go(string a, string b, bool attached)
        {
            Directory.CreateDirectory(b); foreach (var f in Directory.GetFiles(a)) { var name = System.IO.Path.GetFileName(f); if (name == ".DS_Store" || !attached && !IsNote(name)) continue; var p = System.IO.Path.Combine(b, name); if (File.Exists(p) && Same(f, p)) { done.Add((f, p)); continue; } p = Free(b, name); File.Copy(f, p); if (!Same(f, p)) throw new IOException($"“{name}” couldn't be copied whole."); File.SetLastWriteTimeUtc(p, File.GetLastWriteTimeUtc(f)); done.Add((f, p)); }
            foreach (var d in Directory.GetDirectories(a)) { var name = System.IO.Path.GetFileName(d); if (!name.StartsWith('.') && !System.IO.Path.GetFullPath(d).Equals(to, StringComparison.Ordinal)) Go(d, System.IO.Path.Combine(b, name), attached || name == Attachments); }
        }
        Go(from, to, false); return done;
    }
    static bool Same(string a, string b) { if (new FileInfo(a).Length != new FileInfo(b).Length) return false; using var x = File.OpenRead(a); using var y = File.OpenRead(b); return System.Security.Cryptography.SHA256.HashData(x).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(y)); }
}
