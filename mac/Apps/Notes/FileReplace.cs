using Avalonia.Controls.Templates;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>What replacing would do to one file: how often, and the first lines before and after.</summary>
sealed record FileChange(string Path, string Text, int Count, IReadOnlyList<(int Line, string Before, string After)> Lines, string? Why);

/// <summary>Replacing in many files: first worked out without touching anything, then done file by file. Works on any thread.</summary>
static class FileReplace
{
    public const int Shown = 4;
    /// <summary>The same way the search looks: line by line, very long lines left out.</summary>
    public static (string Text, int Count, List<(int, string, string)> Lines) Change(string text, Regex re, string with, bool expression, int lines = Shown)
    {
        var b = new StringBuilder(text.Length + 64); int n = 0, line = 0, from = 0; var some = new List<(int, string, string)>();
        while (true)
        {
            int end = text.IndexOf('\n', from); bool last = end < 0; if (last) end = text.Length; line++; var raw = text[from..end]; int here = 0; string made = raw;
            if (raw.Length is > 0 and <= 20_000) made = re.Replace(raw, m => { if (m.Length == 0) return m.Value; here++; return expression ? m.Result(with) : with; }); if (here > 0) { n += here; if (some.Count < lines) some.Add((line, raw.Trim(), made.Trim())); }
            b.Append(made); if (last) break; b.Append('\n'); from = end + 1;
        }
        return (n == 0 ? text : b.ToString(), n, some);
    }
    public static List<FileChange> Plan(IReadOnlyList<string> files, Regex re, string with, bool expression, IReadOnlyDictionary<string, string> open, CancellationToken stop)
    {
        var all = new List<FileChange>(); foreach (var f in files)
        {
            stop.ThrowIfCancellationRequested(); if (NotesLock.IsLockedFile(f)) continue; string text; try { if (!open.TryGetValue(f, out text!)) { var i = new FileInfo(f); if (i.Length is 0 or > 5_000_000 || Binary(f)) continue; text = NoteFiles.Read(f).Text; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
            var (_, n, lines) = Change(text, re, with, expression); if (n > 0) all.Add(new(f, text, n, lines, NoteFiles.IsReadOnly(f) ? "Can’t be changed (read-only)" : null));
        }
        return all;
    }
    static bool Binary(string f) { using var s = File.OpenRead(f); Span<byte> b = stackalloc byte[4000]; int n = s.ReadAtLeast(b, b.Length, false); return b[..n].Contains((byte)0) && !(n > 1 && (b[0], b[1]) is (0xFF, 0xFE) or (0xFE, 0xFF)); }
}

public sealed partial class NotesWindow
{
    // ───────── replacing in many files ─────────

    /// <summary>What a file was before: its bytes as they were, or (open in a tab) its text.</summary>
    sealed record Undone(string Path, byte[]? Bytes, FileStamp After, string Before, string Now); static List<Undone>? _replaced; internal static bool CanUndoReplace => _replaced is { Count: > 0 };

    /// <summary>Asks what to put there, shows every change, and makes the ones left ticked.</summary>
    internal async Task ReplaceEverywhere(IReadOnlyList<string> files, string query, bool exact, bool expression, string where)
    {
        if (Finder.Pattern(query, expression, exact, false, out var why) is null) { Toast(why is null ? "Type what to look for first." : "That expression isn’t complete."); return; }
        var re = new Regex(expression ? query : Regex.Escape(query), (exact ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); var skip = new HashSet<string>(); List<FileChange> plan = []; using var closed = new CancellationTokenSource(); CancellationTokenSource? now = null;
        var with = await Sheets.Show<string?>(done =>
        {
            var box = new GlassTextBox("Nothing: the words are taken out", "", 15); AutomationProperties.SetName(box.Box, "Replace with"); var say = Ui.Text("Looking…", 13, Skin.SubText, wrap: true); say.Margin = new Thickness(4, 10, 0, 8); var go = new GlassButton(null, "Replace", accent: true) { IsEnabled = false }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); go.Click += () => done(box.Text);
            var list = new ItemsControl { ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()) }; list.ItemTemplate = new FuncDataTemplate<object>((x, _) => x is null ? null : Row(x), false);
            void Say() { var on = plan.Where(c => c.Why is null && !skip.Contains(c.Path)).ToList(); int n = on.Sum(c => c.Count); go.IsEnabled = n > 0; go.Text = n == 0 ? "Replace" : $"Replace {n:N0}"; say.Text = plan.Count == 0 ? $"“{query}” isn’t in {where}." : $"{n:N0} {(n == 1 ? "place" : "places")} in {on.Count:N0} {(on.Count == 1 ? "file" : "files")}. Nothing is changed until you click Replace."; }
            Control Row(object x)
            {
                if (x is FileChange c)
                {
                    bool on = c.Why is null && !skip.Contains(c.Path); var tick = Ui.Icon(on ? "sf:checkmark.circle.fill" : "sf:circle", 18, on ? Skin.AccentInk : Skin.SubText); tick.Width = 30; var name = Ui.Text(NoteLibrary.Notes.FirstOrDefault(n => n.Path == c.Path) is { } note ? note.Title : Path.GetFileName(c.Path), 14, Skin.Text, FontWeight.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; var count = Ui.Text(c.Why ?? c.Count.ToString("N0"), 13, Skin.SubText); count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(10, 0, 4, 0); DockPanel.SetDock(tick, Dock.Left); DockPanel.SetDock(count, Dock.Right);
                    var b = Calendar.TimeKit.Pressable(new DockPanel { Children = { tick, count, name } }, () => { if (c.Why is not null) return; if (!skip.Remove(c.Path)) skip.Add(c.Path); list.ItemsSource = null; list.ItemsSource = Rows(); Say(); }, $"{Path.GetFileName(c.Path)}, {(on ? "will be changed" : "stays as it is")}"); b.MinHeight = 38; b.Padding = new Thickness(6, 2); b.Margin = new Thickness(0, 4, 8, 0); return b;
                }
                if (x is string more) { var t = Ui.Text(more, 12.5, Skin.SubText); t.Margin = new Thickness(42, 2, 8, 4); return t; }
                var (line, before, after) = ((int, string, string))x; TextBlock Part(string s, IBrush ink, string sign) { var t = Ui.Text(sign + " " + NotesStore.Cut(s, 220), 12.5, ink); t.FontFamily = Skin.MonoFont; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; } var l = new StackPanel { Margin = new Thickness(42, 2, 8, 4), Children = { Part(before, P.IsLight ? Brushes.Firebrick : Brushes.Salmon, "−"), Part(after, P.IsLight ? Brushes.DarkGreen : Brushes.LightGreen, "+") } }; AutomationProperties.SetName(l, $"Line {line}: {before} becomes {after}"); return l;
            }
            List<object> Rows() { var l = new List<object>(); foreach (var c in plan) { l.Add(c); foreach (var x in c.Lines) l.Add(x); int shown = c.Lines.Count; if (c.Count > shown && shown == FileReplace.Shown) l.Add("and more in this file"); } return l; }
            async Task Work() { now?.Cancel(); var c = now = CancellationTokenSource.CreateLinkedTokenSource(closed.Token); var w = box.Text; var open = OpenText(); go.IsEnabled = false; try { var p = await Task.Run(() => FileReplace.Plan(files, re, w, expression, open, c.Token), c.Token); if (c.IsCancellationRequested) return; plan = p; list.ItemsSource = Rows(); Say(); } catch (OperationCanceledException) { } catch (RegexMatchTimeoutException) { say.Text = "That expression takes too long."; } catch (ArgumentException) { say.Text = "That replacement isn’t complete."; } }
            var soon = new Debouncer(TimeSpan.FromMilliseconds(250)); box.Box.TextChanged += (_, _) => { go.IsEnabled = false; soon.Run(() => Go(Work())); }; box.Loaded += (_, _) => { box.Box.Focus(); Go(Work()); };
            var root = new DockPanel { Height = Math.Max(260, Bounds.Height - 150) }; foreach (var top in new Control[] { SheetHost.Header($"Replace “{NotesStore.Cut(query, 60)}” in {where}", expression ? "$1 stands for the first part in brackets." : null), box, say }) { DockPanel.SetDock(top, Dock.Top); root.Children.Add(top); } var end = SheetHost.Buttons(no, go); DockPanel.SetDock(end, Dock.Bottom); root.Children.Add(end); root.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); return root;
        }, 680); closed.Cancel(); if (with is not null) await ReplaceIn(plan.Where(c => c.Why is null && !skip.Contains(c.Path)).ToList(), re, with, expression);
    }

    /// <summary>Makes the changes. A file that isn't what was shown any more is left alone; the old text stays in the version history too.</summary>
    async Task ReplaceIn(IReadOnlyList<FileChange> plan, Regex re, string with, bool expression)
    {
        int places = 0, left = 0; var done = new List<Undone>();
        foreach (var c in plan)
        {
            var made = await Task.Run(() => FileReplace.Change(c.Text, re, with, expression, 0)); if (made.Count == 0 || made.Text == c.Text) continue;
            if (OpenIn(c.Path) is var (w, t)) { if (t.Document.Text != c.Text || t.Waiting is not null) { left++; continue; } Keep(c.Path, c.Text, true, false); await w.PutWhole(t, made.Text); done.Add(new(c.Path, null, default, c.Text, made.Text)); places += made.Count; continue; }
            var r = await Task.Run<Undone?>(() =>
            {
                try { var f = NoteFiles.Read(c.Path); if (f.Text != c.Text || !NoteFiles.Fits(made.Text, f.Encoding)) return null; var bytes = File.ReadAllBytes(c.Path); var end = NoteFiles.Write(c.Path, NoteFiles.Encode(made.Text, f.Encoding, f.Eol, f.Mixed), f.Stamp, create: false); return end.End == SaveEnd.Ok ? new(c.Path, bytes, end.Stamp, c.Text, made.Text) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
            });
            if (r is null) { left++; continue; } Keep(c.Path, c.Text, true, false); done.Add(r); places += made.Count;
        }
        if (done.Count > 0) _replaced = done; _side.NotesChanged(); var say = $"Replaced {places:N0} in {done.Count:N0} {(done.Count == 1 ? "file" : "files")}" + (left > 0 ? $"; {left:N0} couldn’t be changed or had changed meanwhile" : ""); if (done.Count > 0) Toast(say, "Undo", () => Go(UndoReplace())); else Toast(left > 0 ? "Nothing was replaced: the files had changed meanwhile or can’t be written." : "Nothing was replaced.");
    }
    /// <summary>Puts every file back as it was, unless it was changed again since.</summary>
    internal async Task UndoReplace()
    {
        if (_replaced is not { Count: > 0 } all) { Toast("There’s no replacement to take back."); return; } _replaced = null; int back = 0;
        foreach (var u in all)
        {
            if (OpenIn(u.Path) is var (w, t) && t.Waiting is null) { if (t.Document.Text != u.Now) continue; await w.PutWhole(t, u.Before); back++; continue; }
            if (await Task.Run(() => { try { if (u.Bytes is { } b) return NoteFiles.Write(u.Path, b, u.After, create: false).End == SaveEnd.Ok; var f = NoteFiles.Read(u.Path); return f.Text == u.Now && NoteFiles.Write(u.Path, NoteFiles.Encode(u.Before, f.Encoding, f.Eol, f.Mixed), f.Stamp, create: false).End == SaveEnd.Ok; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; } })) back++;
        }
        _side.NotesChanged(); Toast(back == all.Count ? $"Taken back in {back:N0} {(back == 1 ? "file" : "files")}" : $"Taken back in {back:N0} of {all.Count:N0} files; the others were changed since. Their version history has the old text.");
    }
    static (NotesWindow, NotesTab)? OpenIn(string path) { foreach (var w in NotesApp.Windows) if (w.FindTab(path) is { Waiting: null } t) return (w, t); return null; }
    /// <summary>Another text for an open tab as one step to undo; it's saved when it was saved before.</summary>
    async Task PutWhole(NotesTab t, string text)
    {
        bool dirty = t.IsDirty; await PutText(t, text); if (!dirty || AutoSaves(t)) await AutoSaveTab(t, false, now: false);
    }
}
