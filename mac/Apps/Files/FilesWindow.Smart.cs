using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Files: smart folders (saved searches in the side bar: "PDFs from this week", "Large videos",
/// "Tagged Work"…), made and changed with a sheet of big choices; and filtering the open folder by colour tag.
/// </summary>
public sealed partial class FilesWindow
{
    const string SmartGlyph = "sf:line.3.horizontal.decrease.circle";

    static List<SmartFolder> SmartList => FilesApp.Settings.Files.SmartFolders!;
    static List<string> SmartRoots() => new[] { "Desktop", "Documents", "Downloads", "Pictures", "Movies", "Music" }.Select(Spots.Of).Append(Spots.Cloud).Where(Directory.Exists).ToList();

    /// <summary>What a smart folder finds (in the background).</summary>
    internal static async Task<(List<Entry> Found, string Empty)> RunSmart(SmartFolder f, CancellationToken stop)
    {
        var names = FilesApp.Settings.Files.TagNames; int mask = f.TagMask(names); var tagged = new Dictionary<string, int>(StringComparer.Ordinal); if (f.UsesTags) for (int t = 0; t < 7; t++) if ((mask & 1 << t) != 0) foreach (var p in await Files.Tags.Everywhere(t, stop)) tagged[p] = tagged.GetValueOrDefault(p) | 1 << t;
        if (f.TextContains.Length > 0)
        {
            var got = new HashSet<string>(StringComparer.Ordinal); var ask = Finding.InText(Finding.Words(f.TextContains)); foreach (var root in f.Folders.Count > 0 ? f.Folders.Cast<string?>() : [null]) await Spotlight.Ask(ask, root, p => got.Add(p), stop);
            return (await Task.Run(() => got.Where(p => !Packages.Within(p, "/") && (!p.StartsWith(Spots.Of("Library") + "/") || p.StartsWith(Spots.Cloud))).Select(p => Entry.At(p)).OfType<Entry>().Where(e => !e.Hidden && SmartFolders.Matches(f, new(e.Path, e.IsFolder, Math.Max(0, e.Size), e.Modified, tagged.GetValueOrDefault(e.Path)), DateTime.Now, mask)).OrderByDescending(e => e.Modified).Take(2000).ToList(), stop), "Nothing has these words in it right now.\n" + SmartFolders.Describe(f));
        }
        var hits = await Task.Run(() => SmartFolders.Search(f, SmartRoots(), tagged, names, DateTime.Now, stop, 2000, System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek).Where(h => !Packages.Within(h.Path, "/")).Select(h => Entry.At(h.Path)).OfType<Entry>().ToList(), stop);
        return (hits, f.UsesTags && mask == 0 ? $"No tag is called “{f.TagName}” yet.\nName one of the colours “{f.TagName}” (⋯ › Tag names…) and tag your files with it." : "Nothing matches right now.\n" + SmartFolders.Describe(f));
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
                    var del = new GlassButton("sf:trash", null, circle: true, glyphSize: 15) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(8, 0, 0, 0) };
                    AutomationProperties.SetName(del, "Remove " + f.Name);
                    del.Click += () => done(1000 + i);
                    DockPanel.SetDock(del, Dock.Right);
                    row.Children.Add(del);
                    var b = new GlassButton(SmartGlyph, f.Name + "  ·  " + SmartFolders.Describe(f)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 50 };
                    b.Click += () => done(i);
                    row.Children.Add(b);
                    s.Children.Add(row);
                }
                var add = new GlassButton("sf:plus", "New smart folder…");
                add.Click += () => done(-2);
                var close = new GlassButton(null, "Done", accent: true);
                close.Click += () => done(-1);
                s.Children.Add(SheetHost.Buttons(add, close));
                return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            }, 620);
            if (choice is not { } pick || pick == -1) break;
            if (pick >= 1000)
            {
                var gone = list[pick - 1000];
                if (await Sheets.Confirm($"Remove “{gone.Name}”?", "Only the saved search goes; no files are touched.", "Remove", danger: true)) { list.Remove(gone); FilesApp.Save(); }
            }
            else if (pick == -2 || pick >= 0)
            {
                var edited = await SmartFolderEditor(pick >= 0 ? list[pick] : null);
                if (edited is not null)
                {
                    if (pick >= 0) list[pick] = edited; else list.Add(edited);
                    FilesApp.Save();
                }
            }
            else break;
            BuildSidebar();
        }
        BuildSidebar();
    }

    /// <summary>Makes or changes one smart folder: name, kind, extensions, name, date, size, tags and where to look.</summary>
    Task<SmartFolder?> SmartFolderEditor(SmartFolder? existing)
    {
        var f = existing is null ? new SmartFolder { Name = "" } : new SmartFolder
        {
            Name = existing.Name, Kinds = existing.Kinds.ToList(), Extensions = existing.Extensions.ToList(), NameContains = existing.NameContains, Modified = existing.Modified,
            MinSize = existing.MinSize, MaxSize = existing.MaxSize, Tags = existing.Tags, TagName = existing.TagName, Folders = existing.Folders.ToList(), IncludeFolders = existing.IncludeFolders, TextContains = existing.TextContains, AnyOrder = existing.AnyOrder,
        };
        string? here = _active.Folder;
        return Sheets.Show<SmartFolder?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New smart folder" : "Change smart folder", "Everything you choose has to match."));
            var name = new GlassTextBox("Name, like “Holiday photos”", f.Name, 15) { Margin = new Thickness(0, 0, 0, 10) };
            s.Children.Add(name);
            void Label(string t) { var l = Ui.Text(t, 13, Skin.SubText, FontWeights.SemiBold); l.Margin = new Thickness(2, 8, 0, 4); s.Children.Add(l); }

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
            var inText = new GlassTextBox("Words in the text (optional)", f.TextContains, 15) { Margin = new Thickness(0, 0, 0, 8) };
            s.Children.Add(inText);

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
            for (int t = 0; t < 7; t++)
            {
                int tag = t;
                var b = new GlassButton(" ", TagCalled(tag)) { Margin = new Thickness(0, 0, 8, 8) };
                b.SetIcon(Dot(tag, 14));
                bool On() => (f.Tags & (1 << tag)) != 0 || string.Equals(f.TagName, TagCalled(tag), StringComparison.CurrentCultureIgnoreCase);
                b.SetAccent(On());
                b.Click += () =>
                {
                    if (string.Equals(f.TagName, TagCalled(tag), StringComparison.CurrentCultureIgnoreCase)) f.TagName = "";
                    else f.Tags ^= 1 << tag;
                    b.SetAccent(On());
                };
                tags.Children.Add(b);
            }
            s.Children.Add(tags);

            Label("Look in");
            var whereOptions = new List<string> { "My folders" };
            if (here is not null) whereOptions.Add("This folder: " + Path.GetFileName(here.TrimEnd('/')));
            if (f.Folders.Count > 0 && (here is null || !f.Folders.Contains(here, StringComparer.OrdinalIgnoreCase))) whereOptions.Add("Its own folder: " + Path.GetFileName(f.Folders[0].TrimEnd('/')));
            int whereNow = f.Folders.Count == 0 ? 0 : here is not null && f.Folders.Contains(here, StringComparer.OrdinalIgnoreCase) ? 1 : whereOptions.Count - 1;
            var where = new ChoiceChips(whereOptions, whereNow);
            var keepFolders = f.Folders.ToList();
            s.Children.Add(where);

            var problem = Ui.Text("", 13, Skin.Danger, wrap: true);
            s.Children.Add(problem);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton("sf:checkmark", "Save", accent: true);
            save.Click += () =>
            {
                f.Name = name.Text.Trim();
                f.Extensions = exts.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(e => e.TrimStart('.').ToLowerInvariant()).Distinct().ToList();
                f.NameContains = contains.Text.Trim(); f.TextContains = inText.Text.Trim();
                f.Folders = where.Selected == 0 ? new() : where.Selected == 1 && here is not null ? new() { here } : keepFolders;
                if (f.Name.Length == 0) { problem.Text = "Give it a name."; return; }
                if (SmartFolders.Describe(f) == "Everything") { problem.Text = "Choose at least one thing to look for."; return; }
                done(f);
            };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }, 640);
    }

    /// <summary>"Filter by tag": show only what has the chosen colour tags in the open folder.</summary>
    async Task FilterByTag()
    {
        if (_active.Folder is null) { Toast("Open a folder first."); return; }
        int mask = _active.TagFilter;
        var result = await Sheets.Show<int?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Show only items tagged", "Pick one or more colours. Items with any of them stay."));
            var wrap = new WrapPanel();
            for (int t = 0; t < 7; t++)
            {
                int tag = t;
                var b = new GlassButton(" ", TagCalled(tag)) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 50 };
                b.SetIcon(Dot(tag, 16));
                b.SetAccent((mask & (1 << tag)) != 0);
                b.Click += () => { mask ^= 1 << tag; b.SetAccent((mask & (1 << tag)) != 0); };
                wrap.Children.Add(b);
            }
            s.Children.Add(wrap);
            var all = new GlassButton(null, "Show everything");
            all.Click += () => done(0);
            var ok = new GlassButton("sf:checkmark", "Show", accent: true);
            ok.Click += () => done(mask);
            s.Children.Add(SheetHost.Buttons(all, ok));
            return s;
        }, 560);
        if (result is { } m) _active.SetTagFilter(m);
    }
}

