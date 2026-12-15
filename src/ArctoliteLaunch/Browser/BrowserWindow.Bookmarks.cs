using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>
/// Bookmarks like Chrome's: a bookmarks bar under the address bar (favorites, folders as drop-down menus;
/// Ctrl+Shift+B), the star asking which folder, a bookmark manager (folders, search, edit, move, drag to reorder),
/// history grouped by day with search and delete, and import from Chrome, Edge, Brave, Vivaldi, Opera, Firefox or a
/// bookmarks file, plus export to the HTML file every browser reads.
/// </summary>
public sealed partial class BrowserWindow
{
    readonly Border _bookmarksBar = new() { Height = 42, Padding = new Thickness(10, 0, 10, 4), Visibility = Visibility.Collapsed };
    readonly StackPanel _bookmarksRow = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    string _bookmarksSig = "";

    // ───────── the bookmarks bar ─────────

    void BuildBookmarksBar()
    {
        var scroll = new ScrollViewer { Content = _bookmarksRow, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly };
        HorizontalScroll.Enable(scroll);
        _bookmarksBar.Child = scroll;
        AutomationProperties.SetName(_bookmarksBar, "Bookmarks bar");
        // The find bar's row (under the bar, and under the tab strip when there is one); the bookmarks bar goes above
        // the find bar in that same row, so the rows stay: bar, tab strip, bookmarks bar + find bar, page.
        int row = Grid.GetRow(_findBar), at = _root.Children.IndexOf(_findBar);
        _root.Children.Remove(_findBar);
        var holder = new StackPanel();
        holder.Children.Add(_bookmarksBar);
        holder.Children.Add(_findBar);
        Grid.SetRow(holder, row);
        _root.Children.Insert(at < 0 ? Math.Min(_root.Children.Count, _root.Children.IndexOf(_chrome) + 1) : Math.Min(at, _root.Children.Count), holder);
        // Shown with the full bar (not the compact pill, the tab grid or a full-screen video).
        _expanded.IsVisibleChanged += (_, _) => UpdateBookmarksBarVisibility();
        RefreshBookmarksBar();
    }

    void UpdateBookmarksBarVisibility() =>
        _bookmarksBar.Visibility = _s.ShowBookmarksBar && _expanded.IsVisible && _overview.Visibility != Visibility.Visible && !_tabsTucked ? Visibility.Visible : Visibility.Collapsed;

    void ToggleBookmarksBar()
    {
        _s.ShowBookmarksBar = !_s.ShowBookmarksBar;
        _saveQuietly();
        foreach (var w in Open_) w.UpdateBookmarksBarVisibility();
        Toast(_s.ShowBookmarksBar ? "Bookmarks bar on" : "Bookmarks bar off");
    }

    void ApplyBookmarksBarLook()
    {
        _bookmarksBar.Background = _chrome.Background;
        RefreshBookmarksBar();
    }

    void RefreshBookmarksBarIfChanged()
    {
        var d = BrowserData.Shared;
        var sig = d.Bookmarks.Count + "|" + d.Folders.Count + "|" + string.Join("\u0001", d.Bookmarks.Where(b => b.Folder.Length == 0).Take(40).Select(b => b.Title + b.Url)) + "|" + string.Join("\u0001", d.Folders.Where(f => !f.Contains(BookmarkImport.FolderSep)));
        if (sig != _bookmarksSig) RefreshBookmarksBar();
    }

    void RefreshBookmarksBar()
    {
        var d = BrowserData.Shared;
        _bookmarksSig = d.Bookmarks.Count + "|" + d.Folders.Count + "|" + string.Join("\u0001", d.Bookmarks.Where(b => b.Folder.Length == 0).Take(40).Select(b => b.Title + b.Url)) + "|" + string.Join("\u0001", d.Folders.Where(f => !f.Contains(BookmarkImport.FolderSep)));
        _bookmarksRow.Children.Clear();
        foreach (var f in BrowserLibrary.Folders().Where(f => !f.Contains(BookmarkImport.FolderSep)))
        {
            var folder = f;
            GlassButton chip = null!;
            chip = BarChip(Glyph.Folder, f, () => _ = FolderMenu(folder, chip));
            _bookmarksRow.Children.Add(chip);
        }
        foreach (var b in d.Bookmarks.Where(b => b.Folder.Length == 0).Take(40))
        {
            var url = b.Url;
            var chip = BarChip(Glyph.Globe, b.Title.Length > 0 ? b.Title : Omnibox.Strip(url), () => Go(url));
            chip.ToolTip = b.Title + "\n" + url;
            var entry = b;
            chip.MouseRightButtonUp += (_, e) => { e.Handled = true; _ = BookmarkActions(entry, chip); };
            _bookmarksRow.Children.Add(chip);
        }
        if (_bookmarksRow.Children.Count == 0)
        {
            var hint = Ui.Text("Bookmarks you add to Favorites appear here. Tap ☆ in the address bar.", 12.5, _sub);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(6, 0, 0, 0);
            _bookmarksRow.Children.Add(hint);
        }
        var all = BarChip(Glyph.Library, "All bookmarks", () => _ = LibrarySheet(0));
        all.Margin = new Thickness(10, 0, 0, 0);
        _bookmarksRow.Children.Add(all);
    }

    GlassButton BarChip(string glyph, string text, Action act)
    {
        var b = new GlassButton(glyph, text.Length > 28 ? text[..27] + "…" : text, glyphSize: 12) { MinHeight = 34, Height = 34, Margin = new Thickness(0, 0, 4, 0), BorderThickness = new Thickness(0) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(_fg);
        AutomationProperties.SetName(b, text);
        b.Click += act;
        return b;
    }

    /// <summary>A folder on the bar: its bookmarks and subfolders as a menu.</summary>
    async Task FolderMenu(string folder, FrameworkElement anchor)
    {
        var d = BrowserData.Shared;
        var items = new List<MenuItemSpec>();
        foreach (var sub in BrowserLibrary.Folders().Where(f => f.StartsWith(folder + BookmarkImport.FolderSep, StringComparison.Ordinal) && !f[(folder.Length + BookmarkImport.FolderSep.Length)..].Contains(BookmarkImport.FolderSep)))
        {
            var s = sub;
            items.Add(new(Glyph.Folder, BrowserLibrary.FolderName(s) + " ›", () => Dispatcher.BeginInvoke(() => _ = FolderMenu(s, anchor))));
        }
        foreach (var b in d.Bookmarks.Where(b => b.Folder == folder).Take(60))
        {
            var url = b.Url;
            items.Add(new(Glyph.Globe, b.Title.Length > 0 ? b.Title : url, () => Go(url)));
        }
        if (items.Count == 0) items.Add(new("", "(empty)", null, Enabled: false));
        items.Add(new("-", "-", null));
        var marked = d.Bookmarks.Where(b => b.Folder == folder).Select(b => b.Url).ToList();
        if (marked.Count > 0) items.Add(new(Glyph.Grid, $"Open all ({marked.Count}) in tabs", () => { foreach (var u in marked.Take(30)) NewTab(u, activate: false); Toast($"{Math.Min(30, marked.Count)} tabs opened"); }));
        items.Add(new(Glyph.Library, "Show in bookmark manager", () => _ = LibrarySheet(0, folder)));
        await Menu(BrowserLibrary.FolderName(folder), items, anchor);
    }

    async Task BookmarkActions(BrowserData.Entry e, FrameworkElement anchor)
    {
        var url = e.Url;
        await Menu(e.Title, new List<MenuItemSpec>
        {
            new(Glyph.Open, "Open in new tab", () => NewTab(url)),
            new(Glyph.NewWindow, "Open in new window", () => OpenNewWindow(url)),
            new(Glyph.Edit, "Edit…", () => _ = EditEntry(e)),
            new(Glyph.Delete, "Delete", () => { BrowserLibrary.Remove(url); RefreshBookmarksBar(); UpdateChrome(); }, Danger: true),
        }, anchor);
    }

    // ───────── the star: add, then choose name and folder ─────────

    /// <summary>The star / Ctrl+D: adds the page to Favorites (if it isn't there), then shows where it went.</summary>
    async Task EditBookmark(bool addIfMissing)
    {
        var t = _cur;
        if (t is null || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Toast("Open a website first."); return; }
        bool added = false;
        if (BrowserLibrary.Find(t.Url) is null)
        {
            if (!addIfMissing) return;
            BrowserLibrary.Add(t.Title, t.Url, BrowserLibrary.Favorites);
            added = true;
            UpdateChrome();
        }
        if (BrowserLibrary.Find(t.Url) is { } e) await EditEntry(e, added);
    }

    async Task EditEntry(BrowserData.Entry e, bool justAdded = false)
    {
        var folders = new List<string> { "" };
        folders.AddRange(BrowserLibrary.Folders());
        var result = await Sheet<(string title, string url, string folder, bool remove)?>(() => Sheets.Show<(string, string, string, bool)?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(justAdded ? "Bookmark added" : "Edit bookmark"));
            var name = new GlassTextBox("Name", e.Title);
            root.Children.Add(name);
            var addr = new GlassTextBox("Address", e.Url) { Margin = new Thickness(0, 8, 0, 0) };
            root.Children.Add(addr);
            var fl = Ui.Text("Folder", 14, Theme.SubText, FontWeights.SemiBold);
            fl.Margin = new Thickness(0, 14, 0, 6);
            root.Children.Add(fl);
            string chosen = e.Folder;
            var chips = new ChoiceChips(folders.Select(f => f.Length == 0 ? "Favorites (bar)" : f).ToArray(), Math.Max(0, folders.IndexOf(e.Folder)));
            chips.SelectionChanged += i => chosen = folders[i];
            root.Children.Add(new ScrollViewer { Content = chips, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var newFolder = new GlassButton(Glyph.Add, "New folder…", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 42, Margin = new Thickness(0, 8, 0, 0) };
            newFolder.Click += () => done((name.Box.Text, addr.Box.Text, "\u0001new", false));
            root.Children.Add(newFolder);
            var remove = new GlassButton(Glyph.Delete, "Remove", danger: true);
            remove.Click += () => done((name.Box.Text, addr.Box.Text, chosen, true));
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done((name.Box.Text, addr.Box.Text, chosen, false));
            root.Children.Add(SheetHost.Buttons(remove, ok));
            return root;
        }, 520));
        if (result is not { } r) return;
        if (r.remove) { BrowserLibrary.Remove(e.Url); Toast("Bookmark removed"); }
        else
        {
            var folder = r.folder;
            if (folder == "\u0001new")
            {
                var n = await Sheet(() => Sheets.Prompt("New folder", "Name", "", "Create"));
                folder = string.IsNullOrWhiteSpace(n) ? e.Folder : BookmarkImport.Clean(n);
            }
            var url = Omnibox.ToUrl(r.url) ?? e.Url;
            if (BrowserLibrary.Find(e.Url) is { } cur) BrowserLibrary.Update(cur, r.title, url, folder);
            if (r.folder == "\u0001new") Toast("Saved in " + BrowserLibrary.FolderName(folder));
        }
        RefreshBookmarksBar();
        UpdateChrome();
    }

    // ───────── the library: bookmark manager and history ─────────

    /// <summary>Bookmarks (0) or History (1) — the bookmarks button, Ctrl+Shift+O and Ctrl+H.</summary>
    async Task LibrarySheet(int tab, string? folder = null)
    {
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Bookmarks and history"));
            var chips = new ChoiceChips(new[] { "Bookmarks", "History" }, tab);
            root.Children.Add(chips);
            var search = new GlassTextBox("Search", "") { Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(search);
            var folderBar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            root.Children.Add(folderBar);
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, MaxHeight = Math.Max(240, ActualHeight * 0.5), Margin = new Thickness(0, 8, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            root.Children.Add(scroll);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            root.Children.Add(buttons);
            string current = folder ?? "";
            int which = tab, historyLimit = 200;

            GlassButton Btn(string glyph, string text, Action act, bool accent = false, bool danger = false)
            {
                var b = new GlassButton(glyph, text, accent, danger, glyphSize: 14) { Margin = new Thickness(8, 0, 0, 8), MinHeight = 44 };
                b.Click += act;
                buttons.Children.Add(b);
                return b;
            }

            void Fill()
            {
                list.Children.Clear();
                folderBar.Children.Clear();
                buttons.Children.Clear();
                var q = search.Box.Text.Trim();
                if (which == 0) FillBookmarks(q); else FillHistory(q);
                Btn(null!, "Done", () => done(null), accent: true);
            }

            void FillBookmarks(string q)
            {
                folderBar.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                var all = new List<string> { "" };
                all.AddRange(BrowserLibrary.Folders());
                if (!all.Contains(current)) current = "";
                foreach (var f in all)
                {
                    var ff = f;
                    var depth = f.Length == 0 ? 0 : f.Split(BookmarkImport.FolderSep).Length - 1;
                    var chip = new GlassButton(f.Length == 0 ? Glyph.StarFill : Glyph.Folder, new string(' ', depth * 2) + BrowserLibrary.FolderName(f), glyphSize: 12) { Margin = new Thickness(0, 0, 6, 6), MinHeight = 40 };
                    chip.SetAccent(f == current);
                    chip.Click += () => { current = ff; Fill(); };
                    folderBar.Children.Add(chip);
                }
                var d = BrowserData.Shared;
                var items = q.Length > 0 ? d.Bookmarks.Where(b => BrowsingHistory.Matches(b.Title, b.Url, q)).ToList() : d.Bookmarks.Where(b => b.Folder == current).ToList();
                foreach (var e in items) list.Children.Add(BookmarkRow(e, q.Length > 0, Fill, done));
                if (items.Count == 0) list.Children.Add(Ui.Text(q.Length > 0 ? "No bookmarks match." : current.Length == 0 ? "No favorites yet. Tap ☆ in the address bar on any page." : "This folder is empty.", 14, Theme.SubText, wrap: true));
                Btn(Glyph.Add, "New folder…", () => done(async () =>
                {
                    var n = await Sheet(() => Sheets.Prompt("New folder", "Name", "", "Create"));
                    if (!string.IsNullOrWhiteSpace(n)) { var f = BookmarkImport.Join(current, BookmarkImport.Clean(n)); BrowserLibrary.EnsureFolder(f); BrowserData.Shared.SaveSoon(); RefreshBookmarksBar(); }
                    await LibrarySheet(0, current);
                }));
                if (current.Length > 0)
                {
                    var f = current;
                    Btn(Glyph.Rename, "Rename folder…", () => done(async () =>
                    {
                        var n = await Sheet(() => Sheets.Prompt("Rename folder", "Name", BrowserLibrary.FolderName(f), "Rename"));
                        if (!string.IsNullOrWhiteSpace(n)) { BrowserLibrary.RenameFolder(f, n); RefreshBookmarksBar(); }
                        await LibrarySheet(0);
                    }));
                    Btn(Glyph.Delete, "Delete folder…", () => done(async () =>
                    {
                        int count = BrowserData.Shared.Bookmarks.Count(b => b.Folder == f || b.Folder.StartsWith(f + BookmarkImport.FolderSep, StringComparison.Ordinal));
                        if (await Sheet(() => Sheets.Confirm($"Delete “{BrowserLibrary.FolderName(f)}”?", count == 0 ? "The folder is empty." : $"Its {count} bookmark{(count == 1 ? "" : "s")} (and subfolders) are deleted too.", "Delete", danger: true)))
                        { BrowserLibrary.DeleteFolder(f); RefreshBookmarksBar(); UpdateChrome(); }
                        await LibrarySheet(0);
                    }), danger: true);
                }
                Btn(Glyph.Download, "Import…", () => done(ImportSheet));
                Btn(Glyph.Upload, "Export…", () => done(ExportBookmarks));
            }

            void FillHistory(string q)
            {
                folderBar.Visibility = Visibility.Collapsed;
                var d = BrowserData.Shared;
                var matching = Enumerable.Reverse(d.History).Where(h => BrowsingHistory.Matches(h.Title, h.Url, q)).Take(historyLimit).ToList();
                foreach (var (label, entries) in BrowsingHistory.GroupByDay(matching, h => h.When, DateTime.Now))
                {
                    var head = Ui.Text(label, 14, Theme.SubText, FontWeights.SemiBold);
                    head.Margin = new Thickness(4, 12, 0, 4);
                    list.Children.Add(head);
                    foreach (var h in entries) list.Children.Add(HistoryRow(h, Fill, done));
                }
                if (matching.Count == 0) list.Children.Add(Ui.Text(q.Length > 0 ? "Nothing in your history matches." : "Your history is empty.", 14, Theme.SubText, wrap: true));
                else if (matching.Count >= historyLimit)
                {
                    var more = new GlassButton(null, "Show more") { HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 44, Margin = new Thickness(0, 8, 0, 0) };
                    more.Click += () => { historyLimit += 300; Fill(); };
                    list.Children.Add(more);
                }
                Btn(Glyph.Delete, "Clear browsing data…", () => done(ClearDataDialog));
            }

            chips.SelectionChanged += i => { which = i; search.Box.Text = ""; Fill(); };
            search.Box.TextChanged += (_, _) => Fill();
            Fill();
            return root;
        }, 680));
        if (action is not null) await action();
    }

    FrameworkElement BookmarkRow(BrowserData.Entry e, bool showFolder, Action refill, Action<Func<Task>?> done)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent };
        var more = new GlassButton(Glyph.More, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
        AutomationProperties.SetName(more, e.Title + " options");
        more.Click += () => done(async () =>
        {
            var options = new List<(string, string)> { (Glyph.Edit, "Edit (name, address, folder)…"), (Glyph.Open, "Open in new tab"), ("", "Move up"), ("", "Move down"), (Glyph.Copy, "Copy link"), (Glyph.Delete, "Delete") };
            int i = await Sheet(() => Sheets.Pick(e.Title, options));
            switch (i)
            {
                case 0: await EditEntry(e); break;
                case 1: NewTab(e.Url, activate: false); Toast("Opened in a new tab"); break;
                case 2: BrowserLibrary.Move(e, -1); break;
                case 3: BrowserLibrary.Move(e, +1); break;
                case 4: try { Clipboard.SetText(e.Url); Toast("Link copied"); } catch { } break;
                case 5: BrowserLibrary.Remove(e.Url); UpdateChrome(); break;
            }
            RefreshBookmarksBar();
            if (i >= 0) await LibrarySheet(0, e.Folder);
        });
        DockPanel.SetDock(more, Dock.Right);
        row.Children.Add(more);
        // Drag the grip (mouse, pen or finger) onto another bookmark to put it there.
        var grip = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 16, Foreground = Theme.SubText, Width = 36, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Cursor = Cursors.SizeNS, Background = Brushes.Transparent };
        AutomationProperties.SetName(grip, "Drag to reorder");
        DockPanel.SetDock(grip, Dock.Left);
        row.Children.Add(grip);
        row.Tag = e;
        grip.MouseLeftButtonDown += (_, a) => { grip.CaptureMouse(); a.Handled = true; row.Opacity = 0.6; };
        grip.MouseLeftButtonUp += (_, a) =>
        {
            grip.ReleaseMouseCapture();
            row.Opacity = 1;
            if (row.Parent is not Panel list) return;
            var p = a.GetPosition(list);
            foreach (var other in list.Children.OfType<DockPanel>())
            {
                if (other == row || other.Tag is not BrowserData.Entry target) continue;
                var top = other.TranslatePoint(new Point(0, 0), list).Y;
                if (p.Y >= top && p.Y < top + other.ActualHeight) { BrowserLibrary.MoveBefore(e, target); RefreshBookmarksBar(); refill(); return; }
            }
        };
        var label = (e.Title.Length > 0 ? e.Title : e.Url) + (showFolder ? "   · " + BrowserLibrary.FolderName(e.Folder) : "");
        var b = new GlassButton(Glyph.Globe, label, glyphSize: 14) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 48, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        b.ToolTip = e.Url;
        var url = e.Url;
        b.Click += () => { done(null); Go(url); };
        row.Children.Add(b);
        return row;
    }

    FrameworkElement HistoryRow(BrowserData.Entry h, Action refill, Action<Func<Task>?> done)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var del = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 12) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
        AutomationProperties.SetName(del, "Remove from history: " + h.Title);
        del.Click += () => { BrowserData.Shared.History.Remove(h); BrowserData.Shared.SaveSoon(); refill(); };
        DockPanel.SetDock(del, Dock.Right);
        row.Children.Add(del);
        var time = Ui.Text(h.When.ToString("t"), 12.5, Theme.SubText);
        time.VerticalAlignment = VerticalAlignment.Center;
        time.Width = 64;
        DockPanel.SetDock(time, Dock.Left);
        row.Children.Add(time);
        var host = Uri.TryCreate(h.Url, UriKind.Absolute, out var u) ? u.Host : h.Url;
        var b = new GlassButton(null, (h.Title.Length > 0 ? h.Title : h.Url) + "   · " + host, glyphSize: 14) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 46, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        b.ToolTip = h.Url;
        var url = h.Url;
        b.Click += () => { done(null); Go(url); };
        void More() => done(async () =>
        {
            int i = await Sheet(() => Sheets.Pick(h.Title, new List<(string, string)> { (Glyph.Open, "Open in new tab"), (Glyph.Star, "Bookmark"), (Glyph.Copy, "Copy link"), (Glyph.Delete, "Delete every visit to " + host) }));
            if (i == 0) { NewTab(url, activate: false); Toast("Opened in a new tab"); }
            if (i == 1) { BrowserLibrary.Add(h.Title, url, BrowserLibrary.Favorites); RefreshBookmarksBar(); UpdateChrome(); Toast("Added to Favorites"); }
            if (i == 2) { try { Clipboard.SetText(url); Toast("Link copied"); } catch { } }
            if (i == 3) { BrowserData.Shared.History.RemoveAll(x => Uri.TryCreate(x.Url, UriKind.Absolute, out var xu) && xu.Host == host); BrowserData.Shared.SaveSoon(); _omniCache = null; }
            if (i >= 0) await LibrarySheet(1);
        });
        // ··· (and right-click): open in a new tab, bookmark, copy, forget the whole site.
        var more = new GlassButton(Glyph.More, null, circle: true, glyphSize: 13) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
        AutomationProperties.SetName(more, "More for " + h.Title);
        more.Click += More;
        DockPanel.SetDock(more, Dock.Right);
        row.Children.Insert(1, more);
        b.MouseRightButtonUp += (_, a) => { a.Handled = true; More(); };
        row.Children.Add(b);
        return row;
    }

    // ───────── import and export ─────────

    async Task ImportSheet()
    {
        Toast("Looking for other browsers…");
        List<BrowserProfileSource> profiles;
        try { profiles = await BrowserLibrary.FindProfilesAsync(); } catch (Exception ex) { Log.Info("Import: " + ex.Message); profiles = new(); }
        var options = profiles.Select(p => (Glyph.Globe, $"{p.Browser} — {p.Profile}" + (p.HistoryFile is null ? " (bookmarks)" : ""))).ToList();
        options.Add((Glyph.Document, "A bookmarks file (.html)…"));
        int i = await Sheet(() => Sheets.Pick("Import bookmarks and history", options, profiles.Count == 0 ? "No other browsers found on this PC. Export bookmarks to an HTML file in the other browser, then pick it here." : "Bookmarks and history are copied. Close the other browser first for the newest history."));
        if (i < 0) return;
        if (i == profiles.Count) { await ImportHtml(); return; }
        var p = profiles[i];
        bool withHistory = p.HistoryFile is not null && await Sheet(() => Sheets.Confirm("Import history too?", $"Bring the pages you visited in {p.Browser} into Arctolite's history (newest 3,000).", "Bookmarks and history", cancel: "Bookmarks only"));
        Toast($"Importing from {p.Browser}…");
        try
        {
            var (bm, visits) = await BrowserLibrary.ReadProfileAsync(p, bookmarks: true, history: withHistory);
            var (b, v) = BrowserLibrary.Apply(bm, visits, "Imported from " + p.Browser);
            _omniCache = null;
            RefreshBookmarksBar();
            UpdateChrome();
            Toast($"Imported {b} bookmark{(b == 1 ? "" : "s")}" + (withHistory ? $" and {v} history page{(v == 1 ? "" : "s")}" : "") + $" from {p.Browser}");
        }
        catch (Exception ex) { Log.Warn("Import: " + ex.Message); Toast($"Couldn't read {p.Browser}'s data: {ex.Message}"); }
    }

    async Task ImportHtml()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Bookmarks (*.html;*.htm)|*.html;*.htm|All files|*.*", Title = "Choose a bookmarks file" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var path = dlg.FileName;
            var list = await Task.Run(() => BookmarkImport.ParseNetscapeHtml(File.ReadAllText(path)));
            if (list.Count == 0) { Toast("No bookmarks found in that file."); return; }
            var (b, _) = BrowserLibrary.Apply(list, Array.Empty<ImportedVisit>(), "Imported");
            RefreshBookmarksBar();
            UpdateChrome();
            Toast($"Imported {b} bookmark{(b == 1 ? "" : "s")} into “Imported”");
        }
        catch (Exception ex) { Toast("Couldn't read that file: " + ex.Message); }
    }

    async Task ExportBookmarks()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "Bookmarks (*.html)|*.html", FileName = $"Arctolite bookmarks {DateTime.Now:yyyy-MM-dd}.html", Title = "Export bookmarks", AddExtension = true };
        if (dlg.ShowDialog(this) != true) return;
        try { await BrowserLibrary.WriteHtmlAsync(dlg.FileName); Toast("Bookmarks exported. Any browser can import this file."); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }
}
