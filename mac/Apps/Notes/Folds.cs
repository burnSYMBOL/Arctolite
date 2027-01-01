using System.Text.RegularExpressions;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;

namespace Arctolite.UI.Apps.Notes;

/// <summary>What can be folded, by language: brackets, indentation, Markdown headings or tags. Worked out on a copy, away from the window's thread.</summary>
static class Folds
{
    public const int Biggest = 5_000_000;
    static readonly HashSet<string> ByIndent = ["Python", "YAML", "Ruby", "Lua", "Shell Script", "Visual Basic", "Batch File"], ByTag = ["XML", "HTML"], None = [NotesSyntax.PlainText, "Diff"];

    public static List<NewFolding> Find(string language, string text, int tab, CancellationToken stop)
    {
        if (None.Contains(language) || text.Length > Biggest) return []; var f = language == "Markdown" ? Headings(text) : ByTag.Contains(language) ? Tags(text, stop) : ByIndent.Contains(language) ? Indented(text, tab) : Brackets(text, language, stop);
        f.RemoveAll(x => text.AsSpan(x.StartOffset, x.EndOffset - x.StartOffset).IndexOf('\n') < 0); f.Sort((a, b) => a.StartOffset != b.StartOffset ? a.StartOffset.CompareTo(b.StartOffset) : b.EndOffset.CompareTo(a.EndOffset)); return f;
    }

    static List<NewFolding> Brackets(string t, string language, CancellationToken stop)
    {
        var f = new List<NewFolding>(); var open = new Stack<(char C, int At)>(); bool hash = language is "PowerShell" or "PHP" or "INI / TOML", ticks = language is "JavaScript" or "TypeScript" or "Go";
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i], n = i + 1 < t.Length ? t[i + 1] : '\0'; if ((i & 0xFFFFF) == 0) stop.ThrowIfCancellationRequested();
            if (c == '/' && n == '/' && language != "CSS" || c == '#' && hash) { i = t.IndexOf('\n', i); if (i < 0) break; }
            else if (c == '/' && n == '*') { int e = t.IndexOf("*/", i + 2, StringComparison.Ordinal); if (e < 0) break; f.Add(new(i, e + 2) { Name = "/* … */" }); i = e + 1; }
            else if (c is '"' or '\'' || c == '`' && ticks) { for (i++; i < t.Length && t[i] != c && (t[i] != '\n' || c == '`'); i++) if (t[i] == '\\') i++; }
            else if (c is '{' or '[' or '(') open.Push((c, i));
            else if (c is '}' or ']' or ')') { char want = c == '}' ? '{' : c == ']' ? '[' : '('; while (open.Count > 0 && open.Peek().C != want) open.Pop(); if (open.Count > 0) { var o = open.Pop(); if (c != ')') f.Add(new(o.At, i + 1) { Name = o.C + "…" + c }); } }
        }
        return f;
    }

    static List<NewFolding> Indented(string t, int tab)
    {
        var f = new List<NewFolding>(); var open = new Stack<(int Indent, int End)>(); int at = 0, lastEnd = 0, lastIndent = 0;
        while (at <= t.Length)
        {
            int e = t.IndexOf('\n', at); if (e < 0) e = t.Length; int i = at, col = 0; for (; i < e && t[i] is ' ' or '\t'; i++) col += t[i] == '\t' ? tab - col % tab : 1;
            if (i < e && t[i] != '\r')
            {
                if (col > lastIndent && lastEnd > 0) open.Push((lastIndent, lastEnd)); while (open.Count > 0 && open.Peek().Indent >= col) { var o = open.Pop(); f.Add(new(o.End, lastEnd) { Name = " …" }); } lastIndent = col; lastEnd = e;
            }
            at = e + 1;
        }
        while (open.Count > 0) { var o = open.Pop(); if (lastEnd > o.End) f.Add(new(o.End, lastEnd) { Name = " …" }); } return f;
    }

    static List<NewFolding> Headings(string t)
    {
        var f = new List<NewFolding>(); var open = new Stack<(int Level, int End)>(); int at = 0, before = 0, fence = -1;
        void Close(int level) { while (open.Count > 0 && open.Peek().Level >= level) { var o = open.Pop(); if (before > o.End) f.Add(new(o.End, before) { Name = " …" }); } }
        while (at <= t.Length)
        {
            int e = t.IndexOf('\n', at); if (e < 0) e = t.Length; var l = t.AsSpan(at, e - at).TrimEnd('\r');
            if (l.TrimStart().StartsWith("```")) { if (fence < 0) fence = e; else { f.Add(new(fence, e) { Name = " …" }); fence = -1; } }
            else if (fence < 0 && l.StartsWith("#")) { int n = 0; while (n < l.Length && l[n] == '#') n++; if (n <= 6 && n < l.Length && l[n] == ' ') { Close(n); open.Push((n, e)); } }
            if (l.Trim().Length > 0) before = e; at = e + 1;
        }
        Close(0); return f;
    }

    static List<NewFolding> Tags(string t, CancellationToken stop)
    {
        var f = new List<NewFolding>(); var open = new List<(string Name, int At)>(); int i = 0;
        while ((i = t.IndexOf('<', i)) >= 0 && i + 1 < t.Length)
        {
            stop.ThrowIfCancellationRequested(); if (string.CompareOrdinal(t, i, "<!--", 0, 4) == 0) { int c = t.IndexOf("-->", i + 4, StringComparison.Ordinal); if (c < 0) break; f.Add(new(i, c + 3) { Name = "<!-- … -->" }); i = c + 3; continue; }
            bool close = t[i + 1] == '/'; int s = i + (close ? 2 : 1), n = s; while (n < t.Length && (char.IsLetterOrDigit(t[n]) || t[n] is '-' or '_' or ':' or '.')) n++; if (n == s) { i++; continue; } var name = t[s..n];
            int e = n; char q = '\0'; for (; e < t.Length && (q != 0 || t[e] != '>'); e++) if (q != 0) { if (t[e] == q) q = '\0'; } else if (t[e] is '"' or '\'') q = t[e]; if (e >= t.Length) break;
            if (close) { int k = open.FindLastIndex(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (k >= 0) { f.Add(new(open[k].At, e + 1) { Name = "<" + open[k].Name + " …>" }); open.RemoveRange(k, open.Count - k); } }
            else if (t[e - 1] != '/') { open.Add((name, i)); if (open.Count > 2000) open.RemoveAt(0); }
            i = e + 1;
        }
        return f;
    }
}

/// <summary>Keeps an editor's folds up to date: a moment after typing stops, in the background.</summary>
sealed class Folder(TextArea area)
{
    FoldingManager? _m; CancellationTokenSource? _stop; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(500) }; bool _hooked; NotesLanguage? _language; int _tab = 4;
    public FoldingManager? Manager => _m;
    public void Show(bool on, NotesLanguage language, int tab)
    {
        if (!_hooked) { _hooked = true; _soon.Tick += (_, _) => { _soon.Stop(); Work(); }; } _language = language; _tab = tab; _stop?.Cancel();
        // (Installing one adds a margin: off means none, and nothing to work out.)
        if (_m is not null) { FoldingManager.Uninstall(_m); _m = null; } if (!on || area.Document is null || language.Name == NotesSyntax.PlainText) return; _m = FoldingManager.Install(area); Work();
    }
    /// <summary>Before the editor gets another document: the folds belong to the old one.</summary>
    public void Leave() { _soon.Stop(); _stop?.Cancel(); if (_m is not null) { FoldingManager.Uninstall(_m); _m = null; } }
    public void Soon() { if (_m is null) return; _soon.Stop(); _soon.Start(); }
    async void Work()
    {
        if (_m is not { } m || area.Document is not { } d || _language is not { } l) return; _stop?.Cancel(); if (d.TextLength > Folds.Biggest) return; var c = _stop = new(); var s = d.CreateSnapshot(); var v = d.Version;
        try { var f = await Task.Run(() => Folds.Find(l.Name, s.Text, _tab, c.Token)); if (_m == m && area.Document == d && !c.IsCancellationRequested) { if (d.Version.CompareAge(v) == 0) m.UpdateFoldings(f, -1); else Soon(); } }
        catch (OperationCanceledException) { }
    }
    /// <summary>Folds or opens what the cursor is in. False when there's nothing.</summary>
    public bool Fold(bool shut, int at) { if (_m is null || area.Document is not { } d) return false; var line = d.GetLineByOffset(at); var all = _m.GetFoldingsContaining(at).Concat(_m.AllFoldings.Where(f => f.StartOffset >= line.Offset && f.StartOffset <= line.EndOffset)).Where(f => f.IsFolded != shut).ToList(); if ((shut ? all.MaxBy(f => f.StartOffset) : all.MinBy(f => f.StartOffset)) is not { } one) return false; if (shut && at > one.StartOffset) area.Caret.Offset = one.StartOffset; one.IsFolded = shut; return true; }
    public void All(bool shut) { foreach (var f in _m?.AllFoldings.ToList() ?? []) f.IsFolded = shut; }
}
