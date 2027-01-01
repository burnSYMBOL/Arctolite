using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Links between notes, written [[Title]] as in other note apps: [[Title|other words]] and [[Title#Heading]] too. A note is
/// found by its first line or its file's name, in any folder of the Notes folder.
/// </summary>
static partial class NoteLinks
{
    [GeneratedRegex(@"`[^`\n]*`|\[\[(?<t>[^\[\]\n|#]*)(?:\#(?<h>[^\[\]\n|]*))?(?:\|(?<s>[^\[\]\n]*))?\]\]", RegexOptions.IgnorePatternWhitespace)] private static partial Regex Mark();
    public sealed record Link(int Start, int Length, string Target, string Heading, string Shown);
    static IEnumerable<Link> In(string line) => line.Contains("[[") ? Mark().Matches(line).Where(m => m.Value[0] == '[' && (m.Groups["t"].Value.Trim().Length > 0 || m.Groups["h"].Length > 0)).Select(m => new Link(m.Index, m.Length, m.Groups["t"].Value.Trim(), m.Groups["h"].Value.Trim(), m.Groups["s"].Value.Trim() is { Length: > 0 } s ? s : m.Groups["t"].Value.Trim() is { Length: > 0 } t ? t : m.Groups["h"].Value.Trim())) : [];
    public static IReadOnlyList<Link> Of(string line) => In(line).ToList();
    public static Link? At(string line, int column) => In(line).FirstOrDefault(l => column >= l.Start && column <= l.Start + l.Length);
    /// <summary>Every note a text links to, once each: [[names]], and the addresses of Markdown links to other notes. Nothing in code.</summary>
    public static IReadOnlyList<string> Targets(string text)
    {
        if (!text.Contains("[[") && !text.Contains("](")) return []; var all = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool code = false;
        foreach (var raw in text.Split('\n'))
        {
            var t = raw.TrimStart(); if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) { code = !code; continue; } if (code || raw.Length > 20_000) continue;
            foreach (var l in In(raw)) if (l.Target.Length > 0 && seen.Add("[[" + l.Target)) all.Add("[[" + l.Target); foreach (var l in NotePictures.Links(raw)) if (!l.Picture && NoteLibrary.IsNote(l.Target.Split('#')[0]) && !l.Target.Contains("://") && seen.Add(l.Target)) all.Add(l.Target);
        }
        return all;
    }
    static string Plain(string s) => s.Trim().Normalize(NormalizationForm.FormC);
    static bool Same(string a, string b) => string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);
    /// <summary>The note a name means: by its title, then by its file's name ("Work/Plan" says which folder). Of several, one in the same folder, then the newest.</summary>
    public static NoteInfo? Find(string name, string? from, IReadOnlyList<NoteInfo>? notes = null)
    {
        notes ??= NoteLibrary.Notes; if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) name = name[..^3]; var dir = from is null ? null : Path.GetDirectoryName(from); int cut = name.LastIndexOf('/');
        NoteInfo? Best(Func<NoteInfo, bool> fits) => notes.Where(n => !n.Locked && fits(n)).OrderByDescending(n => Path.GetDirectoryName(n.Path) == dir).ThenByDescending(n => n.Edited).FirstOrDefault(); static string Stem(NoteInfo n) => Path.GetFileNameWithoutExtension(n.Path);
        return Best(n => Same(n.Title, name)) ?? Best(n => Same(Stem(n), name)) ?? (cut > 0 ? Best(n => Same(n.Folder, name[..cut]) && (Same(Stem(n), name[(cut + 1)..]) || Same(n.Title, name[(cut + 1)..]))) ?? Best(n => Same(Stem(n), name[(cut + 1)..])) : null); // (moved to another folder since)
    }
    /// <summary>What goes between the brackets for a note: its title, or its file's name when another note has that title too or it has signs of its own.</summary>
    public static string NameOf(NoteInfo n) { var title = n.Title.Trim(); bool own = title.IndexOfAny(['[', ']', '|', '#']) < 0 && !title.EndsWith('…') && NoteLibrary.Notes.Count(o => !o.Locked && Same(o.Title, title)) == 1; var file = (n.Folder.Length > 0 ? n.Folder + "/" : "") + Path.GetFileNameWithoutExtension(n.Path); return own ? title : file + "|" + title.Replace('[', '(').Replace(']', ')').Replace('|', '/').TrimEnd('…'); }
    /// <summary>The notes that link to one. Looks at the disk for Markdown links: call it in the background.</summary>
    public static List<NoteInfo> To(string path, IReadOnlyList<NoteInfo> notes) => notes.Where(n => n.Path != path && n.Links.Any(l => l.StartsWith("[[", StringComparison.Ordinal) ? Find(l[2..], n.Path, notes)?.Path == path : NotePictures.Resolve(Path.GetDirectoryName(n.Path), l) == path)).OrderByDescending(n => n.Edited).ToList();

    /// <summary>A whole text with its [[links]] written out: to click (the preview) or as plain words (PDF, Word). Blocks of code stay.</summary>
    public static string Page(string text, bool click)
    {
        if (!text.Contains("[[")) return text; bool code = false; var lines = text.Split('\n'); for (int i = 0; i < lines.Length; i++) { var t = lines[i].TrimStart(); if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) code = !code; else if (!code && lines[i].Length <= 20_000) lines[i] = Written(lines[i], click); } return string.Join('\n', lines);
    }
    public const string Scheme = "note:";
    /// <summary>A line for the preview ([words](note:…), which it can click) or for paper (only the words).</summary>
    public static string Written(string line, bool click) => !line.Contains("[[") ? line : Mark().Replace(line, m => { if (m.Value[0] == '`' || At(m.Value, 0) is not { } l) return m.Value; return click ? $"[{l.Shown}]({Scheme}{Uri.EscapeDataString(l.Target)}{(l.Heading.Length > 0 ? "#" + Uri.EscapeDataString(l.Heading) : "")})" : l.Shown; });
}

public sealed partial class NotesWindow
{
    // ───────── links between notes ─────────

    /// <summary>"[[Title#Heading]]" or "note:Title#Heading": there; a note that isn't there yet can be made.</summary>
    async Task OpenNoteLink(string target)
    {
        string name, heading = ""; if (target.StartsWith(NoteLinks.Scheme, StringComparison.Ordinal)) { var p = target[NoteLinks.Scheme.Length..].Split('#', 2); name = Uri.UnescapeDataString(p[0]); if (p.Length > 1) heading = Uri.UnescapeDataString(p[1]); } else if (NoteLinks.At(target, 0) is { } l) (name, heading) = (l.Target, l.Heading); else return;
        var from = _active?.Path; if (name.Length > 0)
        {
            await NoteLibrary.Refresh(); var note = NoteLinks.Find(name, from); if (note is null)
            {
                if (name.Length > 120 || !await Sheets.Confirm($"Make a note called “{name}”?", "There’s no note with that name yet.", "Make it")) return; var dir = from is not null && from.StartsWith(NotesStore.Folder + "/", StringComparison.Ordinal) ? Path.GetDirectoryName(from) : null; var path = NotesStore.NewNotePath(dir);
                try { await File.WriteAllTextAsync(path, name + "\n\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The note couldn't be made: " + NoteFiles.Say(e)); return; } await OpenPath(path); if (_active?.Path == path) _ed.CaretOffset = Doc.TextLength; _side.NotesChanged(); return;
            }
            await OpenPath(note.Path);
        }
        if (heading.Length == 0 || NotesApp.LastActive is not { _active.Waiting: null } w) return; foreach (var line in w.Doc.Lines) if (line.Length is > 1 and < 500 && w.Doc.GetCharAt(line.Offset) == '#' && string.Equals(w.Doc.GetText(line).TrimStart('#').Trim(), heading, StringComparison.OrdinalIgnoreCase)) { w.GoToLine(line.LineNumber); return; } Toast($"There’s no heading “{heading}” there.");
    }

    (string? Path, List<NoteInfo> From) _linked = (null, []); int _linkTurn;
    /// <summary>Counts the notes that link to the shown one, for the bar at the bottom.</summary>
    internal async Task CountLinks()
    {
        int turn = ++_linkTurn; var path = _active is { IsQuickNote: true, IsLocked: false, Path: { } p } ? p : null; if (path is null) { if (_linked.From.Count > 0) { _linked = (null, []); UpdateStatus(); } return; }
        var notes = NoteLibrary.Notes; if (_linked.Path != path) { _linked = (path, []); UpdateStatus(); } var from = await Task.Run(() => NoteLinks.To(path, notes)); if (turn != _linkTurn || _active?.Path != path) return; _linked = (path, from); UpdateStatus();
    }
    string? LinkCount => _linked.From.Count switch { 0 => null, 1 => "1 note links here", var n => $"{n:N0} notes link here" };
    async Task ShowLinks()
    {
        if (_active is not { IsQuickNote: true, Path: { } path }) { Toast("This is for notes in the Notes list."); return; } await NoteLibrary.Refresh(); await CountLinks(); if (_active?.Path != path) return; var from = _linked.From; if (from.Count == 0) { Toast("No note links here yet. Type [[ in another note to link to this one."); return; }
        _quick.Show("Notes that link here", _ => from.Select(n => new QuickItem("sf:note.text", n.Title, n.Folder.Length > 0 ? n.Folder.Replace("/", " › ") : null, null, _ => Go(OpenPath(n.Path)))).ToList());
    }

    (string Path, string Title)? _called; void Calls(NotesTab t) { if (t is { IsQuickNote: true, IsLocked: false, Path: { } p, Waiting: null }) { if (_called?.Path != p) _called = (p, t.Title); } else _called = null; }
    /// <summary>A note other notes link to got another first line: their links can follow.</summary>
    async Task TitleLeft(NotesTab left)
    {
        var was = _called; _called = null; if (was is not { } w || left.Path != w.Path || left.Title == w.Title || w.Title.Length < 2 || left.Title == "New note") return; var title = left.Title;
        await NoteLibrary.Refresh(); var notes = NoteLibrary.Notes; if (notes.Any(n => n.Path != w.Path && string.Equals(n.Title, w.Title, StringComparison.OrdinalIgnoreCase)) || title.IndexOfAny(['[', ']', '|', '#']) >= 0 || title.EndsWith('…')) return; var old = "[[" + w.Title; var who = notes.Where(n => n.Path != w.Path && n.Links.Any(l => l.Equals(old, StringComparison.OrdinalIgnoreCase))).Select(n => n.Path).ToList(); if (who.Count == 0) return;
        Toast($"“{w.Title}” is now “{title}”. {(who.Count == 1 ? "1 note links" : who.Count + " notes link")} to the old name.", "Change the links", () => Go(Relink(who, w.Title, title)));
    }
    async Task Relink(List<string> files, string from, string to) { var re = new Regex(@"(?<=\[\[\s*)" + Regex.Escape(from) + @"(?=\s*[\]|#])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); await ReplaceIn(await Task.Run(() => FileReplace.Plan(files, re, to, false, OpenText(), default)), re, to, false); }
}
