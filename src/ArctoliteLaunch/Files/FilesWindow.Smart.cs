using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Files: smart folders (saved searches in the side bar: "PDFs from this week", "Large videos",
/// "Tagged Work"…), made and changed with a sheet of big choices; and filtering the open folder by colour tag.
/// </summary>
public sealed partial class FilesWindow
{
    const string SmartGlyph = ""; // filter

    List<SmartFolder> SmartList
    {
        get
        {
            if (_s.SmartFolders is null) { _s.SmartFolders = SmartFolders.Defaults(); _save(); }
            return _s.SmartFolders;
        }
    }

    /// <summary>Where smart folders look unless told otherwise: your own folders (Desktop, Documents, Downloads, Pictures…).</summary>
    static List<string> DefaultSmartRoots() =>
        ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)).Select(p => p.Target).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    CancellationTokenSource? _smartRun;

    /// <summary>Runs a smart folder in the background and shows what it finds in the current tab.</summary>
    async Task ShowSmart(SmartFolder f)
    {
        _smartRun?.Cancel();
        var cts = _smartRun = new CancellationTokenSource();
        var pane = _active;
        pane.ShowResults(f.Name + " · searching…", new(), "Looking…");
        UpdateTitle();
        var names = Enumerable.Range(0, FileTags.ColorHex.Length).Select(TagName).ToList();
        var tagged = FileTags.Snapshot();
        var roots = DefaultSmartRoots();
        var firstDay = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        List<SmartCandidate> hits;
        try { hits = await Task.Run(() => SmartFolders.Search(f, roots, tagged, names, DateTime.Now, cts.Token, 2000, firstDay), cts.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { Toast("The smart folder couldn't search: " + ex.Message); return; }
        if (cts.IsCancellationRequested) return;
        var items = hits.Select(h => new FileItem { Path = h.Path, Name = Path.GetFileName(h.Path.TrimEnd('\\')), IsFolder = h.IsFolder, Size = h.Size, Modified = h.Modified }).ToList();
        string empty = f.UsesTags && f.TagMask(names) == 0
            ? $"No tag is called “{f.TagName}” yet.\nName one of the colours “{f.TagName}” (Options › Edit tag names) and tag your files with it."
            : "Nothing matches right now.\n" + SmartFolders.Describe(f);
        pane.ShowResults($"{f.Name} · {(hits.Count >= 2000 ? "2000+" : hits.Count.ToString())}", items, empty);
        UpdateTitle();
        BuildSidebarHighlight();
    }

    /// <summary>The side bar's Smart folders section.</summary>
    void AddSmartFoldersToSidebar(Func<string, string, Action, GlassButton> entry, Action<string> head)
    {
        head("Smart folders");
        foreach (var f in SmartList.ToList())
        {
            var folder = f;
            var b = entry(SmartGlyph, f.Name, () => _ = ShowSmart(folder));
            b.ToolTip = SmartFolders.Describe(f);
        }
        entry(Glyph.Edit, "Edit smart folders…", () => _ = EditSmartFolders());
    }

    async Task EditSmartFolders()
    {
        while (true)
        {
            var list = SmartList;
            // −1 cancel, −2 new, ≥0 edit; ≥1000 delete
            int? choice = await Sheets.Show<int?>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Smart folders", "Saved searches in the side bar. They look through your own folders (or the folder you choose) every time you open one."));
                foreach (var (f, i) in list.Select((f, i) => (f, i)))
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var del = new GlassButton(Glyph.Delete, null, circle: true, glyphSize: 15) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(8, 0, 0, 0) };
                    AutomationProperties.SetName(del, "Remove " + f.Name);
                    del.Click += () => done(1000 + i);
                    DockPanel.SetDock(del, Dock.Right);
                    row.Children.Add(del);
                    var b = new GlassButton(SmartGlyph, f.Name + "  ·  " + SmartFolders.Describe(f)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 50 };
                    b.Click += () => done(i);
                    row.Children.Add(b);
                    s.Children.Add(row);
                }
                var add = new GlassButton(Glyph.Add, "New smart folder…");
                add.Click += () => done(-2);
                var close = new GlassButton(null, "Done", accent: true);
                close.Click += () => done(-1);
                s.Children.Add(SheetHost.Buttons(add, close));
                return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            }, 620);
            if (choice is not { } pick || pick == -1) break;
            if (pick >= 1000)
            {
                var gone = list[pick - 1000];
                if (await Sheets.Confirm($"Remove “{gone.Name}”?", "Only the saved search goes; no files are touched.", "Remove", danger: true)) { list.Remove(gone); _save(); }
            }
            else if (pick == -2 || pick >= 0)
            {
                var edited = await SmartFolderEditor(pick >= 0 ? list[pick] : null);
                if (edited is not null)
                {
                    if (pick >= 0) list[pick] = edited; else list.Add(edited);
                    _save();
                }
            }
            else break;
            foreach (var w in Open_) w.BuildSidebar();
        }
        foreach (var w in Open_) w.BuildSidebar();
    }

    /// <summary>Makes or changes one smart folder: name, kind, extensions, name, date, size, tags and where to look.</summary>
    Task<SmartFolder?> SmartFolderEditor(SmartFolder? existing)
    {
        var f = existing is null ? new SmartFolder { Name = "" } : new SmartFolder
        {
            Name = existing.Name, Kinds = existing.Kinds.ToList(), Extensions = existing.Extensions.ToList(), NameContains = existing.NameContains, Modified = existing.Modified,
            MinSize = existing.MinSize, MaxSize = existing.MaxSize, Tags = existing.Tags, TagName = existing.TagName, Folders = existing.Folders.ToList(), IncludeFolders = existing.IncludeFolders,
        };
        string? here = _active.IsHome || _active.IsSearch || _active.IsArchive ? null : _active.Path;
        return Sheets.Show<SmartFolder?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New smart folder" : "Change smart folder", "Everything you choose has to match."));
            var name = new GlassTextBox("Name, like “Holiday photos”", f.Name, 15) { Margin = new Thickness(0, 0, 0, 10) };
            s.Children.Add(name);
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(2, 8, 0, 4); s.Children.Add(l); }

            Label("Kind of file");
            var kinds = new WrapPanel();
            foreach (var k in new[] { FileKind.Pictures, FileKind.Video, FileKind.Music, FileKind.Documents, FileKind.Archives, FileKind.Apps })
            {
                var kind = k;
                var b = new GlassButton(null, k == FileKind.Apps ? "Apps & code" : k.ToString()) { Margin = new Thickness(0, 0, 8, 8) };
                b.SetAccent(f.Kinds.Contains(k));
                b.Click += () => { if (!f.Kinds.Remove(kind)) f.Kinds.Add(kind); b.SetAccent(f.Kinds.Contains(kind)); };
                kinds.Children.Add(b);
            }
            s.Children.Add(kinds);
            var exts = new GlassTextBox("Or these types, like pdf, docx", string.Join(", ", f.Extensions), 15) { Margin = new Thickness(0, 0, 0, 8) };
            s.Children.Add(exts);
            var contains = new GlassTextBox("Name has (optional)", f.NameContains, 15) { Margin = new Thickness(0, 0, 0, 8) };
            s.Children.Add(contains);

            Label("Changed");
            var dates = new ChoiceChips(new[] { "Any time", "Today", "This week", "This month", "Last 30 days", "This year" },
                f.Modified switch { SmartDate.Today => 1, SmartDate.ThisWeek => 2, SmartDate.ThisMonth => 3, SmartDate.Last30Days => 4, SmartDate.ThisYear => 5, _ => 0 });
            dates.SelectionChanged += i => f.Modified = i switch { 1 => SmartDate.Today, 2 => SmartDate.ThisWeek, 3 => SmartDate.ThisMonth, 4 => SmartDate.Last30Days, 5 => SmartDate.ThisYear, _ => SmartDate.Any };
            s.Children.Add(dates);

            Label("Size");
            long[] sizes = { 0, 10L << 20, 100L << 20, 500L << 20, 1L << 30 };
            var sizeChips = new ChoiceChips(new[] { "Any size", "Over 10 MB", "Over 100 MB", "Over 500 MB", "Over 1 GB" }, Math.Max(0, Array.IndexOf(sizes, f.MinSize)));
            sizeChips.SelectionChanged += i => f.MinSize = sizes[i];
            s.Children.Add(sizeChips);

            Label("Tagged");
            var tags = new WrapPanel();
            for (int t = 0; t < FileTags.ColorHex.Length; t++)
            {
                int tag = t;
                var b = new GlassButton(" ", TagName(tag)) { Margin = new Thickness(0, 0, 8, 8) };
                b.SetIcon(Dot(tag, 14));
                bool On() => (f.Tags & (1 << tag)) != 0 || string.Equals(f.TagName, TagName(tag), StringComparison.CurrentCultureIgnoreCase);
                b.SetAccent(On());
                b.Click += () =>
                {
                    if (string.Equals(f.TagName, TagName(tag), StringComparison.CurrentCultureIgnoreCase)) f.TagName = "";
                    else f.Tags ^= 1 << tag;
                    b.SetAccent(On());
                };
                tags.Children.Add(b);
            }
            s.Children.Add(tags);

            Label("Look in");
            var whereOptions = new List<string> { "My folders" };
            if (here is not null) whereOptions.Add("This folder: " + Path.GetFileName(here.TrimEnd('\\')));
            if (f.Folders.Count > 0 && (here is null || !f.Folders.Contains(here, StringComparer.OrdinalIgnoreCase))) whereOptions.Add("Its own folder: " + Path.GetFileName(f.Folders[0].TrimEnd('\\')));
            int whereNow = f.Folders.Count == 0 ? 0 : here is not null && f.Folders.Contains(here, StringComparer.OrdinalIgnoreCase) ? 1 : whereOptions.Count - 1;
            var where = new ChoiceChips(whereOptions, whereNow);
            var keepFolders = f.Folders.ToList();
            s.Children.Add(where);

            var problem = Ui.Text("", 13, Theme.Danger, wrap: true);
            s.Children.Add(problem);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(Glyph.Check, "Save", accent: true);
            save.Click += () =>
            {
                f.Name = name.Text.Trim();
                f.Extensions = exts.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(e => e.TrimStart('.').ToLowerInvariant()).Distinct().ToList();
                f.NameContains = contains.Text.Trim();
                f.Folders = where.Selected == 0 ? new() : where.Selected == 1 && here is not null ? new() { here } : keepFolders;
                if (f.Name.Length == 0) { problem.Text = "Give it a name."; return; }
                if (SmartFolders.Describe(f) == "Everything") { problem.Text = "Choose at least one thing to look for."; return; }
                done(f);
            };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 640);
    }

    /// <summary>"Filter by tag": show only what has the chosen colour tags in the open folder.</summary>
    async Task FilterByTag()
    {
        if (_active.IsHome || _active.IsSearch) { Toast("Open a folder first."); return; }
        int mask = _active.TagFilter;
        var result = await Sheets.Show<int?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Show only items tagged", "Pick one or more colours. Items with any of them stay."));
            var wrap = new WrapPanel();
            for (int t = 0; t < FileTags.ColorHex.Length; t++)
            {
                int tag = t;
                var b = new GlassButton(" ", TagName(tag)) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 50 };
                b.SetIcon(Dot(tag, 16));
                b.SetAccent((mask & (1 << tag)) != 0);
                b.Click += () => { mask ^= 1 << tag; b.SetAccent((mask & (1 << tag)) != 0); };
                wrap.Children.Add(b);
            }
            s.Children.Add(wrap);
            var all = new GlassButton(null, "Show everything");
            all.Click += () => done(0);
            var ok = new GlassButton(Glyph.Check, "Show", accent: true);
            ok.Click += () => done(mask);
            s.Children.Add(SheetHost.Buttons(all, ok));
            return s;
        }, 560);
        if (result is { } m) _active.SetTagFilter(m);
    }
}

public sealed partial class FilesWindow
{
    /// <summary>"Always keep on this device" / "Free up space" for the selection in a cloud folder (folders: everything inside).</summary>
    async Task SetCloudPin(bool keep)
    {
        var sel = _active.Selected.ToList();
        if (sel.Count == 0 || _active.Cloud is null) return;
        Toast(keep ? "Keeping on this device… the cloud app downloads them in a moment." : "Freeing up space… the cloud app removes the local copies in a moment.");
        int n;
        try { n = await Task.Run(() => CloudSync.SetPin(sel, keep, CancellationToken.None)); }
        catch (Exception ex) { Toast("Couldn't change that: " + ex.Message); return; }
        if (n == 0) Toast(keep ? "They're already kept on this device." : "There was nothing to free up.");
        foreach (var p in AllPanes) if (p.Cloud is not null) _ = p.Reload(keepScroll: true);
    }
}
