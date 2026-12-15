using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Arctolite Files: colour tags, the Tools menu (batch rename, duplicates, storage map, hashes, terminal) and options.</summary>
public sealed partial class FilesWindow
{
    string TagName(int tag) => tag < _s.TagNames.Count && !string.IsNullOrWhiteSpace(_s.TagNames[tag]) ? _s.TagNames[tag] : FilesSavedTab.DefaultTagNames[tag];

    static Ellipse Dot(int tag, double size = 16) => new() { Width = size, Height = size, Fill = FileTags.Brush(tag), Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };

    // ───────── colour tags ─────────

    /// <summary>The side bar's tag entries: everything with that tag, in the current tab.</summary>
    async Task ShowTagged(int tag)
    {
        var pane = _active;
        var items = await Task.Run(() =>
        {
            var list = new List<FileItem>();
            foreach (var p in FileTags.PathsWith(tag))
            {
                try
                {
                    if (Directory.Exists(p)) { var d = new DirectoryInfo(p); list.Add(new FileItem { Path = d.FullName, Name = d.Name.Length > 0 ? d.Name : d.FullName, IsFolder = true, Modified = d.LastWriteTime }); }
                    else { var f = new FileInfo(p); list.Add(new FileItem { Path = f.FullName, Name = f.Name, Size = f.Length, Modified = f.LastWriteTime }); }
                }
                catch { }
            }
            return list;
        });
        pane.ShowResults($"{TagName(tag)} tag", items);
        UpdateTitle();
        BuildSidebarHighlight();
    }

    /// <summary>Tag the selected items: a sheet of the seven colours (tap to add or remove).</summary>
    async Task TagSelected()
    {
        if (ReadOnlyHere()) return;
        var paths = _active.Selected.ToList();
        if (paths.Count == 0) { Toast("Select something to tag first."); return; }
        bool edit = await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Tags", paths.Count == 1 ? Path.GetFileName(paths[0].TrimEnd('\\')) : FilePane.Count(paths.Count)));
            var rows = new StackPanel();
            for (int t = 0; t < FileTags.ColorHex.Length; t++)
            {
                int tag = t;
                var b = new GlassButton(" ", TagName(tag)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 50, Margin = new Thickness(0, 0, 0, 6) };
                b.SetIcon(Dot(tag, 18));
                void Paint()
                {
                    int have = paths.Count(p => (FileTags.Get(p) & (1 << tag)) != 0);
                    b.SetAccent(have == paths.Count);
                    b.Text = have > 0 && have < paths.Count ? $"{TagName(tag)} (some)" : TagName(tag);
                    AutomationProperties.SetItemStatus(b, have == paths.Count ? "On" : have > 0 ? "On for some" : "Off");
                }
                b.Click += () =>
                {
                    bool all = paths.All(p => (FileTags.Get(p) & (1 << tag)) != 0);
                    FileTags.Set(paths, tag, !all);
                    Paint();
                };
                Paint();
                rows.Children.Add(b);
            }
            s.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var names = new GlassButton(Glyph.Edit, "Edit names…");
            names.Click += () => done(true);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(false);
            s.Children.Add(SheetHost.Buttons(names, ok));
            return s;
        }, 440);
        if (edit) await EditTagNames();
    }

    async Task EditTagNames()
    {
        var names = await Sheets.Show<List<string>?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Tag names", "Give the colours names of your own, like “Urgent” or “Taxes”."));
            var boxes = new List<GlassTextBox>();
            for (int t = 0; t < FileTags.ColorHex.Length; t++)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var dot = Dot(t, 20);
                dot.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var box = new GlassTextBox(FilesSavedTab.DefaultTagNames[t], TagName(t), 15);
                boxes.Add(box);
                row.Children.Add(box);
                s.Children.Add(row);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () => done(boxes.Select((b, i) => string.IsNullOrWhiteSpace(b.Text) ? FilesSavedTab.DefaultTagNames[i] : b.Text.Trim()[..Math.Min(40, b.Text.Trim().Length)]).ToList());
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return s;
        }, 460);
        if (names is null) return;
        _s.TagNames = names;
        _save();
        foreach (var w in Open_) w.BuildSidebar();
    }

    // ───────── menus ─────────

    void ShowToolsMenu()
    {
        var sel = _active.SelectedItems;
        bool folder = !_active.IsHome && !_active.IsSearch;
        ShowMenu(new Point(ActualWidth - 330, 64), "Tools", new()
        {
            (Glyph.Rename, sel.Count > 0 ? $"Batch rename {FilePane.Count(sel.Count)}…" : "Batch rename…", () => _ = BatchRenameSelected()),
            (Glyph.Copy, "Find duplicate files…", () => _ = FindDuplicates()),
            ("", "Storage map…", () => _ = StorageMap()),
            (Glyph.Shield, "File hashes…", () =>
            {
                var file = _active.SelectedItems.FirstOrDefault(i => !i.Opens);
                if (_active.SelectedItems.Count != 1 || file is null) Toast("Select one file first, then choose File hashes.");
                else _ = ShowHashes(file.Path);
            }),
            ("", "Open terminal here", () => { if (folder) OpenTerminal(_active.Path); else Toast("Open a folder first."); }),
        });
    }

    void ShowOptionsMenu()
    {
        void Toggle(Action flip, bool reload)
        {
            flip();
            _save();
            FileTags.UseStreams = _s.TagsInStreams;
            if (reload) foreach (var p in AllPanes) _ = p.Reload(true);
        }
        string Check(bool on) => on ? Glyph.Check : "";
        var everything = FileSearch.EverythingRunning ? "Search with Everything" : "Search with Everything (not running)";
        ShowMenu(new Point(ActualWidth - 330, 64), "Options", new()
        {
            (Check(_s.FolderSizes), "Show folder sizes (list and columns)", () => Toggle(() => _s.FolderSizes = !_s.FolderSizes, true)),
            (Check(_s.RestoreTabs), "Reopen my tabs next time", () => Toggle(() => { _s.RestoreTabs = !_s.RestoreTabs; if (!_s.RestoreTabs) _s.SavedTabs = new(); else _savedKey = ""; }, false)),
            (Check(_s.TagsInStreams), "Keep tags inside files too (NTFS)", () => Toggle(() => _s.TagsInStreams = !_s.TagsInStreams, false)),
            (Check(_s.UseEverything), everything, () => Toggle(() => _s.UseEverything = !_s.UseEverything, false)),
            (Check(_s.UseWindowsSearch), "Search with the Windows index", () => Toggle(() => _s.UseWindowsSearch = !_s.UseWindowsSearch, false)),
            (Check(_s.SelectionGlow), "Glow on selection", () => Toggle(() => { _s.SelectionGlow = !_s.SelectionGlow; SelectionGlow.Files = _s.SelectionGlow; }, false)),
            ("-", "-", null),
            (TagGlyph, "Edit tag names…", () => _ = EditTagNames()),
        });
    }

    void OpenTerminal(string folder)
    {
        if (!FileOps.OpenTerminal(folder, out var err)) Toast("Couldn't open a terminal: " + err);
    }

    // ───────── tools ─────────

    async Task BatchRenameSelected()
    {
        if (ReadOnlyHere()) return;
        var items = _active.SelectedItems.Where(i => !i.IsDrive && !i.IsPlace).ToList();
        if (items.Count == 0) { Toast("Select the files or folders to rename first."); return; }
        var done = await BatchRenameSheet.Show(Sheets, items);
        if (done is null || done.Count == 0) return;
        FileTags.Moved(done);
        FileUndo.Renamed(done);
        foreach (var (f, _) in done) FolderSizes.Forget(Path.GetDirectoryName(f) ?? "");
        ToastUndo($"Renamed {FilePane.Count(done.Count)}", true);
        _active.ClearSelection();
        foreach (var p in AllPanes) _ = p.Reload(keepScroll: true);
    }

    async Task FindDuplicates()
    {
        var start = _active.IsHome || _active.IsSearch ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : _active.Path;
        await DuplicatesSheet.Show(this, Sheets, start, _s.ShowHidden, async paths =>
        {
            bool ok = await FileOps.RecycleAsync(paths, Hwnd);
            var gone = paths.Where(p => !File.Exists(p)).ToList();
            foreach (var p in gone) FolderSizes.Forget(Path.GetDirectoryName(p) ?? "");
            if (gone.Count > 0) FileUndo.Recycled(gone);
            foreach (var p in AllPanes) _ = p.Reload(keepScroll: true);
            return gone;
        }, path => _ = RevealInFiles(path));
    }

    async Task StorageMap()
    {
        string? folder = _active.IsHome || _active.IsSearch ? null : _active.Path;
        if (folder is null)
        {
            var drives = _drives.Count > 0 ? _drives : new();
            if (drives.Count == 0) { Toast("Open a folder or drive first."); return; }
            int i = await Sheets.Pick("Storage map of…", drives.Select(d => (d.glyph, d.label)).ToList());
            if (i < 0) return;
            folder = drives[i].root;
        }
        await StorageMapSheet.Show(Sheets, folder, path => _ = RevealInFiles(path));
    }

    /// <summary>Opens the item's folder in the current tab with the item selected (or the folder itself).</summary>
    async Task RevealInFiles(string path)
    {
        Sheets.CancelTop();
        if (Directory.Exists(path)) { _active.Navigate(path); return; }
        var parent = Path.GetDirectoryName(path);
        if (parent is not null && _active.Navigate(parent)) await _active.Reveal(path);
    }

    /// <summary>MD5, SHA-1, SHA-256 and SHA-512 of a file, worked out in one read, with copy buttons and a clipboard check.</summary>
    async Task ShowHashes(string path)
    {
        var cts = new CancellationTokenSource();
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            long length = 0;
            try { length = new FileInfo(path).Length; } catch { }
            s.Children.Add(SheetHost.Header("File hashes", $"{Path.GetFileName(path)} · {FileOps.Size(length)}"));
            var status = Ui.Text("Reading the file…", 14, Theme.SubText);
            s.Children.Add(status);
            var fill = new Border { Background = Theme.AccentBrush, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 14) };
            track.Children.Add(new Border { Background = Theme.Track, CornerRadius = new CornerRadius(4) });
            track.Children.Add(fill);
            s.Children.Add(track);
            var names = new[] { "MD5", "SHA-1", "SHA-256", "SHA-512" };
            var boxes = new TextBox[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var label = Ui.Text(names[i], 14, Theme.Text, FontWeights.SemiBold);
                label.Width = 80;
                label.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(label, Dock.Left);
                row.Children.Add(label);
                int idx = i;
                var copy = new GlassButton(Glyph.Copy, null, circle: true, glyphSize: 14) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
                AutomationProperties.SetName(copy, "Copy " + names[i]);
                copy.Click += () => { try { Clipboard.SetText(boxes[idx].Text); Toast(names[idx] + " copied"); } catch { } };
                DockPanel.SetDock(copy, Dock.Right);
                row.Children.Add(copy);
                var box = boxes[i] = new TextBox
                {
                    IsReadOnly = true, Background = Theme.GlassFill, Foreground = Theme.Text, BorderThickness = new Thickness(0), FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = Theme.Fs(13), TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10, 8, 10, 8), VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 46,
                    Text = "…",
                };
                AutomationProperties.SetName(box, names[i]);
                row.Children.Add(box);
                s.Children.Add(row);
            }
            var result = Ui.Text("", 14, Theme.Text, wrap: true);
            result.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(result);
            var compare = new GlassButton("", "Compare with clipboard") { IsEnabled = false };
            compare.Click += () =>
            {
                string clip = "";
                try { clip = Clipboard.GetText(); } catch { }
                clip = new string(clip.Where(char.IsLetterOrDigit).ToArray());
                if (clip.Length == 0) { result.Text = "The clipboard has no text to compare."; result.Foreground = Theme.SubText; return; }
                int hit = Array.FindIndex(boxes, b => string.Equals(b.Text, clip, StringComparison.OrdinalIgnoreCase));
                result.Text = hit >= 0 ? $"✓ Matches the {names[hit]} hash." : "✗ Doesn't match any of these hashes.";
                result.Foreground = hit >= 0 ? new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)) : Theme.Danger;
            };
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(compare, close));

            var progress = new Progress<double>(f => { fill.Width = Math.Max(0, track.ActualWidth * f); });
            _ = Task.Run(() =>
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
                var algos = new[] { HashAlgorithmName.MD5, HashAlgorithmName.SHA1, HashAlgorithmName.SHA256, HashAlgorithmName.SHA512 }.Select(IncrementalHash.CreateHash).ToArray();
                var buf = new byte[1 << 20];
                long read = 0, total = Math.Max(1, fs.Length);
                var tick = Environment.TickCount64;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    foreach (var a in algos) a.AppendData(buf, 0, n);
                    read += n;
                    if (Environment.TickCount64 - tick > 100) { tick = Environment.TickCount64; ((IProgress<double>)progress).Report(read / (double)total); }
                }
                var hex = algos.Select(a => Convert.ToHexString(a.GetHashAndReset()).ToLowerInvariant()).ToArray();
                foreach (var a in algos) a.Dispose();
                return hex;
            }, cts.Token).ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion)
                {
                    for (int i = 0; i < boxes.Length; i++) boxes[i].Text = t.Result[i];
                    fill.Width = track.ActualWidth;
                    status.Text = "Done.";
                    compare.IsEnabled = true;
                    foreach (var r in s.Children.OfType<DockPanel>()) foreach (var b in r.Children.OfType<GlassButton>()) b.IsEnabled = true;
                }
                else if (!t.IsCanceled) status.Text = "Couldn't read the file: " + t.Exception?.GetBaseException().Message;
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return s;
        }, 640);
        cts.Cancel();
    }
}
