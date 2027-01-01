using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>A link or picture in a note's text: where it stands, its words and where it goes.</summary>
sealed record NoteLink(int Start, int Length, bool Picture, string Name, string Target);

/// <summary>
/// Pictures and files in notes: copied into "Attachments" beside the note and linked the usual Markdown way
/// (![name](Attachments/name.png)), so other apps show them too.
/// </summary>
static partial class NotePictures
{
    [GeneratedRegex(@"(?<p>!?)\[(?<n>[^\]\n]*)\]\((?:<(?<t>[^>\n]+)>|(?<t>[^)\s]+))(?:\s+""[^""\n]*"")?\)")] private static partial Regex Link();
    static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic", ".heif", ".tif", ".tiff", ".avif", ".ico" };
    static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".markdown", ".mdown", ".mkd", ".log", ".json", ".xml", ".yml", ".yaml", ".ini", ".cfg", ".conf", ".toml", ".srt", "" };
    public static bool IsPicture(string path) => Kinds.Contains(Path.GetExtension(path));
    /// <summary>Files that go into a note when dropped on it; text and code open in a tab instead.</summary>
    public static bool Attaches(string path) => IsPicture(path) || !Directory.Exists(path) && !Texts.Contains(Path.GetExtension(path)) && NotesSyntax.Detect(path).Name == NotesSyntax.PlainText;

    public static IEnumerable<NoteLink> Links(string text) => text.Contains("](") ? Link().Matches(text).Select(m => new NoteLink(m.Index, m.Length, m.Groups["p"].Length > 0, m.Groups["n"].Value, m.Groups["t"].Value)) : [];
    public static NoteLink? At(string line, int column) => Links(line).FirstOrDefault(l => column >= l.Start && column <= l.Start + l.Length);

    /// <summary>The file a link goes to; null for web addresses and files that aren't there. A note that moved without its pictures still finds them in the Notes folder.</summary>
    public static string? Resolve(string? dir, string target)
    {
        if (dir is null || target.Contains("://") || target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || target.StartsWith('#') || target.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null; string t; try { t = Uri.UnescapeDataString(target.Split('#')[0]); } catch (UriFormatException) { t = target; } if (t.Length == 0 || t.Contains('\0')) return null;
        try { var p = Path.GetFullPath(Path.Combine(dir, t)); if (File.Exists(p)) return p; if (t.StartsWith(NoteLibrary.Attachments + "/", StringComparison.Ordinal) && dir.StartsWith(NotesStore.Folder, StringComparison.Ordinal)) foreach (var d in NoteLibrary.Folders.Prepend("")) { var q = Path.Combine(NotesStore.Folder, d, t); if (File.Exists(q)) return q; } } catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { } return null;
    }
    static string Escape(string rel) => string.Join('/', rel.Split('/').Select(p => Uri.EscapeDataString(p)));
    static string Words(string name) => name.Replace('[', '(').Replace(']', ')').Replace('\n', ' ');

    /// <summary>Copies a file beside the note and gives the text that shows it.</summary>
    public static string Attach(string dir, string file)
    {
        var to = Path.Combine(dir, NoteLibrary.Attachments); Directory.CreateDirectory(to); var name = Path.GetFileName(file); var p = Path.GetDirectoryName(file) == to ? file : Path.Combine(to, name); if (p != file && !(File.Exists(p) && Equal(file, p))) { p = NoteLibrary.Free(to, name); File.Copy(file, p); File.SetAttributes(p, File.GetAttributes(p) & ~FileAttributes.ReadOnly); }
        return Mark(p, name);
    }
    /// <summary>A pasted picture becomes a file with the time in its name.</summary>
    public static string Attach(string dir, byte[] png) { var to = Path.Combine(dir, NoteLibrary.Attachments); Directory.CreateDirectory(to); var p = NoteLibrary.Free(to, "Picture " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".png"); File.WriteAllBytes(p, png); return Mark(p, "Picture"); }
    static string Mark(string path, string name) => (IsPicture(path) ? "!" : "") + $"[{Words(IsPicture(path) ? Path.GetFileNameWithoutExtension(name) : name)}]({NoteLibrary.Attachments}/{Escape(Path.GetFileName(path))})";
    /// <summary>The text that links to a file where it is, seen from a folder.</summary>
    public static string LinkTo(string dir, string file, string name) => (IsPicture(file) ? "!" : "") + $"[{Words(name)}]({Escape(Path.GetRelativePath(dir, file))})";
    static bool Equal(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    /// <summary>Before a note moves to another folder: its pictures are copied there (the text is changed when a name is taken). The old ones stay for other notes; "Pictures no note uses" finds what is left.</summary>
    public static void Follow(string note, string dir)
    {
        string? text = NotesLock.IsLockedFile(note) ? NotesLock.Open(File.ReadAllText(note)) : File.ReadAllText(note); if (text is null) return; var from = Path.GetDirectoryName(note)!; var next = text;
        foreach (var l in Links(text).DistinctBy(l => l.Target)) { if (!l.Target.StartsWith(NoteLibrary.Attachments + "/", StringComparison.Ordinal) || Resolve(from, l.Target) is not { } file) continue; var mark = Attach(dir, file); var target = At(mark, 1)?.Target; if (target is not null && target != l.Target) next = next.Replace("](" + l.Target, "](" + target); }
        if (next != text && !NotesLock.IsLockedFile(note)) File.WriteAllText(note, next, new UTF8Encoding(false));
    }
    /// <summary>Files in the Attachments folders that no note mentions. Null when a locked note might (it can't be read).</summary>
    public static List<string>? Unused(string root, IReadOnlyList<NoteInfo> notes, IReadOnlyDictionary<string, string> open)
    {
        if (notes.Any(n => n.Locked)) return null; var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var n in notes) foreach (var l in Links(open.TryGetValue(n.Path, out var o) ? o : File.ReadAllText(n.Path))) if (Resolve(Path.GetDirectoryName(n.Path), l.Target) is { } p) used.Add(p);
        return NoteLibrary.Folders.Prepend("").Select(f => Path.Combine(root, f, NoteLibrary.Attachments)).Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(f => !Path.GetFileName(f).StartsWith('.') && !used.Contains(f)).ToList();
    }

    // ───────── pictures for the screen ─────────

    static readonly Dictionary<string, (long Stamp, Bitmap? Picture, int Used)> Shown = new(); static int _turn;
    /// <summary>A picture ready to show, or null while it's being read (<paramref name="then"/> runs when it's there).</summary>
    public static Bitmap? Get(string path, Action then)
    {
        long stamp = File.GetLastWriteTimeUtc(path).Ticks; if (Shown.TryGetValue(path, out var s) && s.Stamp == stamp) { Shown[path] = s with { Used = ++_turn }; return s.Picture; } Shown[path] = (stamp, null, ++_turn);
        _ = Task.Run(() => Load(path, 1400)).ContinueWith(r => { Shown[path] = (stamp, r.Result, ++_turn); foreach (var old in Shown.Where(x => x.Value.Picture is not null).OrderByDescending(x => x.Value.Used).Skip(24).Select(x => x.Key).ToList()) Shown.Remove(old); then(); }, TaskScheduler.FromCurrentSynchronizationContext()); return null;
    }
    public static bool Failed(string path) => Shown.TryGetValue(path, out var s) && s.Picture is null;
    static Bitmap? Load(string path, int most) => Ui.Decode(path, most); internal static Bitmap? Now(string path) => Load(path, 1400);
    /// <summary>The picture inside the page itself, so the page loads nothing. Made small enough; the last ones are kept.</summary>
    public static string? Data(string path)
    {
        try
        {
            var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks; lock (InPage) if (InPage.TryGetValue(key, out var d)) return d; bool gif = path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) && new FileInfo(path).Length < 4_000_000; var b = gif ? File.ReadAllBytes(path) : Mac.Thumbnail(path, 1000); if (b is null) return null;
            var s = $"data:image/{(gif ? "gif" : b is [0xFF, 0xD8, ..] ? "jpeg" : "png")};base64," + Convert.ToBase64String(b); lock (InPage) { if (InPage.Count > 40) InPage.Clear(); InPage[key] = s; } return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    static readonly Dictionary<string, string> InPage = new();
    public static NotePicture? ForWord(string path) { if (Mac.Thumbnail(path, 1400) is not { } b) return null; using var c = SkiaSharp.SKCodec.Create(new MemoryStream(b)); return c is null ? null : new(b, b is [0xFF, 0xD8, ..], c.Info.Width, c.Info.Height); }
}

/// <summary>A row of a table: the cells' text.</summary>
sealed record NoteTable(IReadOnlyList<string> Head, IReadOnlyList<int> Sides, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Markdown as a page for the preview: what the export knows, and tables, pictures, links between notes and check boxes that can be clicked.</summary>
static partial class NotePage
{
    [GeneratedRegex(@"^\s*\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?\s*$")] private static partial Regex Bar();
    /// <summary>The text in pieces: tables, and what's between them.</summary>
    public static IEnumerable<object> Parts(string md)
    {
        var lines = md.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); var part = new StringBuilder(); bool code = false;
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart(); if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) code = !code;
            if (!code && lines[i].Contains('|') && i + 1 < lines.Length && lines[i + 1].Contains('-') && lines[i + 1].Contains('|') && Bar().IsMatch(lines[i + 1]))
            {
                var head = Cells(lines[i]); var sides = Cells(lines[i + 1]).Select(c => c.EndsWith(':') ? c.StartsWith(':') ? 1 : 2 : 0).ToList(); var rows = new List<IReadOnlyList<string>>(); i += 2; while (i < lines.Length && lines[i].Contains('|') && lines[i].Trim().Length > 0) rows.Add(Cells(lines[i++])); i--;
                if (part.Length > 0) { yield return part.ToString(); part.Clear(); } yield return new NoteTable(head, sides, rows); continue;
            }
            part.Append(lines[i]).Append('\n');
        }
        if (part.Length > 0) yield return part.ToString();
    }
    /// <summary>The blocks for a Word document; a table keeps its columns as evenly spaced text.</summary>
    public static IReadOnlyList<NoteBlock> Blocks(string md)
    {
        var all = new List<NoteBlock>(); foreach (var p in Parts(md)) if (p is NoteTable t) { var rows = t.Rows.Prepend(t.Head).ToList(); var wide = Enumerable.Range(0, t.Head.Count).Select(i => rows.Max(r => i < r.Count ? r[i].Length : 0)).ToList(); string Row(IReadOnlyList<string> r) => string.Join("   ", wide.Select((w, i) => (i < r.Count ? r[i] : "").PadRight(w))).TrimEnd(); all.Add(new(NoteBlockKind.Code, [], Lines: rows.Select(Row).ToList())); } else all.AddRange(NoteExport.ParseMarkdown((string)p)); return all;
    }
    static List<string> Cells(string line) { var t = line.Trim(); if (t.StartsWith('|')) t = t[1..]; if (t.EndsWith('|') && !t.EndsWith("\\|", StringComparison.Ordinal)) t = t[..^1]; return Regex.Split(t, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToList(); }

    /// <summary>The page's body. <paramref name="picture"/> gives a picture's address to show; check boxes link to <see cref="Tick"/> with their number.</summary>
    public const string Tick = "https://tick.arctolite.invalid/", Go = "https://go.arctolite.invalid/";
    public static string Html(string md, Func<string, string?> picture)
    {
        var s = new StringBuilder(); int box = 0; foreach (var p in Parts(md)) if (p is NoteTable t) Table(s, t, picture); else Text(s, NoteExport.ParseMarkdown((string)p), picture, ref box); return s.ToString();
    }
    static void Table(StringBuilder s, NoteTable t, Func<string, string?> picture)
    {
        string Side(int i) => i < t.Sides.Count && t.Sides[i] != 0 ? $" style=\"text-align:{(t.Sides[i] == 1 ? "center" : "right")}\"" : ""; s.Append("<div class=wide><table><tr>"); for (int i = 0; i < t.Head.Count; i++) s.Append("<th").Append(Side(i)).Append('>').Append(Runs(NoteExport.Inline(t.Head[i]), picture)).Append("</th>"); s.Append("</tr>");
        foreach (var r in t.Rows) { s.Append("<tr>"); for (int i = 0; i < t.Head.Count; i++) s.Append("<td").Append(Side(i)).Append('>').Append(i < r.Count ? Runs(NoteExport.Inline(r[i]), picture) : "").Append("</td>"); s.Append("</tr>"); } s.Append("</table></div>\n");
    }
    static void Text(StringBuilder s, IReadOnlyList<NoteBlock> blocks, Func<string, string?> picture, ref int box)
    {
        string? list = null; void Open(string k) { if (list == k) return; Close(); s.Append('<').Append(k).Append('>'); list = k; } void Close() { if (list is not null) s.Append("</").Append(list).Append(">\n"); list = null; } string In(int level) => level > 0 ? $" style=\"margin-left:{level * 22}px\"" : "";
        foreach (var b in blocks)
        {
            var text = Runs(b.Runs, picture);
            switch (b.Kind)
            {
                case NoteBlockKind.Bullet: Open("ul"); s.Append("<li").Append(In(b.Level)).Append('>').Append(text).Append("</li>"); continue;
                case NoteBlockKind.Numbered: Open("ol"); s.Append($"<li value=\"{b.Number}\"").Append(In(b.Level)).Append('>').Append(text).Append("</li>"); continue;
                case NoteBlockKind.Task: Open("ul"); s.Append($"<li class=\"task{(b.Checked ? " done" : "")}\"").Append(In(b.Level)).Append($"><a class=tick href=\"{Tick}{box++}\" aria-label=\"{(b.Checked ? "Done" : "Not done")}\">{(b.Checked ? "✓" : "")}</a><span>").Append(text).Append("</span></li>"); continue;
            }
            Close(); switch (b.Kind)
            {
                case NoteBlockKind.Heading: s.Append($"<h{b.Level}>").Append(text).Append($"</h{b.Level}>\n"); break; case NoteBlockKind.Quote: s.Append("<blockquote>").Append(text).Append("</blockquote>\n"); break; case NoteBlockKind.Rule: s.Append("<hr>\n"); break;
                case NoteBlockKind.Code: s.Append("<pre><code>").Append(WebUtility.HtmlEncode(string.Join('\n', b.Lines ?? []))).Append("</code></pre>\n"); break; default: s.Append("<p>").Append(text.Length == 0 ? "&nbsp;" : text).Append("</p>\n"); break;
            }
        }
        Close();
    }
    /// <summary>The runs with pictures told apart: the export reads "![a](b)" as a "!" and a link.</summary>
    public static IEnumerable<(NoteRun Run, bool Picture)> Pictures(IReadOnlyList<NoteRun> runs)
    { for (int i = 0; i < runs.Count; i++) { var r = runs[i]; if (r.Link is null && r.Text.EndsWith('!') && i + 1 < runs.Count && runs[i + 1].Link is not null) { if (r.Text.Length > 1) yield return (r with { Text = r.Text[..^1] }, false); yield return (runs[++i], true); } else yield return (r, false); } }
    static string Runs(IReadOnlyList<NoteRun> runs, Func<string, string?> picture)
    {
        var s = new StringBuilder(); foreach (var (r, pic) in Pictures(runs))
        {
            var t = WebUtility.HtmlEncode(r.Text); if (pic) { s.Append(picture(r.Link!) is { } src ? $"<img src=\"{src}\" alt=\"{t}\">" : $"<span class=gone>{(t.Length > 0 ? t : "Picture")} (not here)</span>"); continue; }
            if (r.Code) t = "<code>" + t + "</code>"; if (r.Italic) t = "<em>" + t + "</em>"; if (r.Bold) t = "<strong>" + t + "</strong>"; if (r.Strike) t = "<s>" + t + "</s>"; if (r.Link is { } u) t = $"<a href=\"{(IsWeb(u) ? WebUtility.HtmlEncode(u) : Go + Uri.EscapeDataString(u))}\">{t}</a>"; s.Append(t);
        }
        return s.ToString();
    }
    public static bool IsWeb(string u) => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
}
