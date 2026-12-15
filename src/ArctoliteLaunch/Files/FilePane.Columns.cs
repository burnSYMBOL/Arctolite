using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The column view (like Finder's): the folders leading to this one, each as a column with the way down highlighted,
/// then this folder's own items, then — when one item is selected — a preview of it. Tapping a folder in any column
/// opens it as the next column (it becomes this tab's folder, so Back, paste, new folder and the path bar all work as
/// usual); tapping a file in an earlier column opens that column's folder with the file selected. The view scrolls
/// sideways to keep the newest column in sight. Also here: folder sizes and colour tag dots for the list views.
/// </summary>
public sealed partial class FilePane
{
    const double ColumnWidth = 290, CurrentColumnWidth = 360, PreviewWidth = 320;
    /// <summary>How many folders above this one get a column (the path bar reaches the rest).</summary>
    const int MaxAncestorColumns = 4;

    ScrollViewer? _colScroll;
    Border? _preview;
    bool _touchScrolled;
    static readonly Dictionary<string, List<FileItem>> ColumnCache = new(StringComparer.OrdinalIgnoreCase); // UI thread only

    bool ColumnsMode => View == FilesView.Columns && !IsHome && !IsSearch && !IsArchive;

    /// <summary>The scroller of this folder's own items: the pane itself, or in columns the current column.</summary>
    ScrollViewer ListScroll => ColumnsMode && _colScroll is not null ? _colScroll : _scroll;

    void SetScrollMode(bool columns)
    {
        HorizontalScroll.Enable(_scroll); // columns scroll sideways: touchpad swipes and the wheel too (once)
        _scroll.HorizontalScrollBarVisibility = columns ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _scroll.VerticalScrollBarVisibility = columns ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        _scroll.PanningMode = columns ? PanningMode.HorizontalOnly : PanningMode.VerticalOnly;
        if (!columns) { _colScroll = null; _preview = null; }
    }

    static ScrollViewer ColumnScroller(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        PanningMode = PanningMode.VerticalOnly, Focusable = false,
    };

    Border ColumnFrame(UIElement content, double width) => new()
    {
        Child = content, Width = width, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(2, 0, 2, 0),
        BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(0, 0, 1, 0),
    };

    /// <summary>Builds all the columns; <paramref name="current"/> holds this folder's rows (made by the list view's code).</summary>
    UIElement BuildColumns(Panel current)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal };
        var chain = new List<string>();
        for (var d = new DirectoryInfo(Path); d is not null; d = d.Parent) chain.Insert(0, d.FullName.Length > 3 ? d.FullName.TrimEnd('\\') : d.FullName);
        // chain = [root, …, parent, this]: a column for each of the last few parents, showing its children.
        int first = Math.Max(0, chain.Count - 1 - MaxAncestorColumns);
        for (int i = first; i < chain.Count - 1; i++) strip.Children.Add(AncestorColumn(chain[i], chain[i + 1]));
        _colScroll = ColumnScroller(current);
        strip.Children.Add(ColumnFrame(_colScroll, CurrentColumnWidth));
        _preview = new Border { Width = PreviewWidth, Visibility = Visibility.Collapsed, Padding = new Thickness(18, 8, 18, 8) };
        strip.Children.Add(_preview);
        UpdatePreview();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _scroll.ScrollToRightEnd());
        return strip;
    }

    /// <summary>One parent folder's column, with <paramref name="next"/> (the way down) highlighted.</summary>
    UIElement AncestorColumn(string folder, string next)
    {
        var list = new StackPanel();
        var scroller = ColumnScroller(list);
        int gen = _generation;
        void Fill(List<FileItem> items)
        {
            list.Children.Clear();
            var sorted = Sorted(items);
            int shown = 0;
            foreach (var item in sorted)
            {
                if (++shown > 400) { list.Children.Add(new TextBlock { Text = $"…and {sorted.Count - 400} more", Margin = new Thickness(14, 8, 8, 8), Foreground = Theme.SubText, FontFamily = Theme.UiFont }); break; }
                var row = ColumnRow(item, string.Equals(item.Path.TrimEnd('\\'), next.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase), folder);
                list.Children.Add(row);
            }
            // Bring the highlighted row into view once it's laid out.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                foreach (var c in list.Children) if (c is FrameworkElement { Tag: true } fe) { fe.BringIntoView(); break; }
            });
        }
        if (ColumnCache.TryGetValue(folder, out var cached)) Fill(cached);
        else list.Children.Add(new TextBlock { Text = "Loading…", Margin = new Thickness(14, 10, 8, 8), Foreground = Theme.SubText, FontFamily = Theme.UiFont });
        bool hidden = _s.ShowHidden;
        _ = Task.Run(() => List(folder, hidden)).ContinueWith(t =>
        {
            if (gen != _generation || t.Status != TaskStatus.RanToCompletion) return;
            bool same = cached is not null && cached.Count == t.Result.Count && cached.Select(i => i.Path).SequenceEqual(t.Result.Select(i => i.Path));
            ColumnCache[folder] = t.Result;
            if (ColumnCache.Count > 64) ColumnCache.Remove(ColumnCache.Keys.First(k => k != folder));
            if (!same) Fill(t.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return ColumnFrame(scroller, ColumnWidth);
    }

    /// <summary>A row in a parent's column: icon, name, and a chevron for folders. Touch friendly (52 px).</summary>
    FrameworkElement ColumnRow(FileItem item, bool onPath, string folder)
    {
        var row = new GlowBorder
        {
            Glowing = onPath, Height = 52, CornerRadius = new CornerRadius(12), Margin = new Thickness(2, 1, 2, 1), Padding = new Thickness(10, 4, 10, 4), Cursor = Cursors.Hand,
            Background = onPath ? Theme.AccentSoft : Brushes.Transparent, Tag = onPath,
        };
        AutomationProperties.SetName(row, item.Name);
        var dock = new DockPanel();
        var icon = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), Stretch = Stretch.Uniform };
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        if (item.IsFolder)
        {
            var chev = Ui.Icon(Glyph.ChevronRight, 11, Theme.SubText);
            chev.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(chev, Dock.Right);
            dock.Children.Add(chev);
        }
        if (TagDots(item.Path, 9) is { } dots) { dots.Margin = new Thickness(6, 0, 0, 0); dots.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(dots, Dock.Right); dock.Children.Add(dots); }
        var name = Ui.Text(item.Name, 14, Theme.Text, onPath ? FontWeights.SemiBold : null);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(name);
        row.Child = dock;
        int gen = _generation;
        IconWorker.Run(() => gen != _generation ? null : LoadIcon(item, 32)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result is { } img) icon.Source = img;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        row.MouseEnter += (_, e) => { if (!Ui.FromTouch(e) && !onPath) row.Background = Theme.Hover; };
        row.MouseLeave += (_, _) => { if (!onPath) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            if (Ui.FromTouch(e) && _touchScrolled) return; // a scroll, not a tap
            Activated?.Invoke();
            if (item.IsFolder) { Navigate(item.Path); return; }
            // A file in a parent's column: open that folder with the file selected.
            if (Navigate(folder)) await Reveal(item.Path);
        };
        row.MouseRightButtonUp += (_, e) => e.Handled = true;
        return row;
    }

    // ───────── preview column ─────────

    /// <summary>Shows the one selected item in the preview column (or hides it).</summary>
    void UpdatePreview()
    {
        if (_preview is null || !ColumnsMode) return;
        var sel = SelectedItems;
        if (sel.Count != 1) { _preview.Visibility = Visibility.Collapsed; _preview.Child = null; return; }
        var item = sel[0];
        var stack = new StackPanel();
        var img = new Image { Width = 180, Height = 180, Stretch = Stretch.Uniform, Margin = new Thickness(0, 10, 0, 14), HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(img);
        var name = Ui.Text(item.Name, 17, Theme.Text, FontWeights.SemiBold, wrap: true);
        name.TextAlignment = TextAlignment.Center;
        stack.Children.Add(name);
        var kind = Ui.Text(item.IsFolder ? "Folder" : TypeName(item.Path), 13, Theme.SubText);
        kind.HorizontalAlignment = HorizontalAlignment.Center;
        kind.Margin = new Thickness(0, 4, 0, 14);
        stack.Children.Add(kind);
        if (TagDots(item.Path, 12) is { } dots) { dots.HorizontalAlignment = HorizontalAlignment.Center; dots.Margin = new Thickness(0, 0, 0, 12); stack.Children.Add(dots); }
        TextBlock Line(string label, string value)
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var l = Ui.Text(label, 13, Theme.SubText);
            l.Width = 92;
            DockPanel.SetDock(l, Dock.Left);
            g.Children.Add(l);
            var v = Ui.Text(value, 13, Theme.Text, wrap: true);
            g.Children.Add(v);
            stack.Children.Add(g);
            return v;
        }
        var size = Line("Size", item.IsFolder ? FolderSizeText(item) : $"{FileOps.Size(item.Size)}");
        if (item.IsFolder)
        {
            int gen = _generation;
            _ = FolderSizes.GetAsync(item.Path, item.Modified, CancellationToken.None).ContinueWith(t =>
            {
                if (gen == _generation && t.Status == TaskStatus.RanToCompletion) size.Text = t.Result is { } b ? FileOps.Size(b) : "Unknown";
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        var created = Line("Created", "");
        Line("Modified", item.Modified == default ? "" : item.Modified.ToString("f"));
        var where = Line("Where", System.IO.Path.GetDirectoryName(item.Path) ?? "");
        where.TextTrimming = TextTrimming.CharacterEllipsis;
        var open = new GlassButton(Glyph.Open, item.IsFolder ? "Open" : "Open") { MinHeight = 48, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        open.Click += () => Open(item);
        stack.Children.Add(open);
        _preview.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        _preview.Visibility = Visibility.Visible;
        int g2 = _generation;
        var path = item.Path;
        IconWorker.Run(() => g2 != _generation ? null : LoadIcon(item, 256)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result is { } bmp && g2 == _generation) img.Source = bmp;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        _ = Task.Run(() => { try { return item.IsFolder ? Directory.GetCreationTime(path) : File.GetCreationTime(path); } catch { return default; } })
            .ContinueWith(t => { if (t.Result != default) created.Text = t.Result.ToString("f"); }, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _scroll.ScrollToRightEnd());
    }

    // ───────── folder sizes ─────────

    CancellationTokenSource? _sizes;

    void CancelSizes() { _sizes?.Cancel(); _sizes = null; }

    bool SizesWanted => _s.FolderSizes && !IsHome && !IsSearch && !IsArchive && View != FilesView.Tiles;

    /// <summary>Folders sort by their size once it's known (unknown ones count as empty).</summary>
    long SizeOf(FileItem i) => !i.IsFolder ? i.Size : _s.FolderSizes ? FolderSizes.Peek(i.Path, i.Modified) ?? 0 : 0;

    string FolderSizeText(FileItem item)
    {
        if (!_s.FolderSizes || IsSearch || IsArchive || item.IsDrive || item.IsPlace) return "";
        return FolderSizes.Peek(item.Path, item.Modified) is { } s ? FileOps.Size(s) : "Calculating…";
    }

    /// <summary>Works out the shown folders' sizes one by one in the background; with "sort by size" the list re-sorts once they're in.</summary>
    async void StartFolderSizes()
    {
        CancelSizes();
        if (!SizesWanted) return;
        var folders = _shown.Take(_limit).Where(i => i.IsFolder && FolderSizes.Peek(i.Path, i.Modified) is null).ToList();
        if (folders.Count == 0) return;
        var cts = _sizes = new CancellationTokenSource();
        int gen = _generation;
        bool any = false;
        foreach (var f in folders)
        {
            var size = await FolderSizes.GetAsync(f.Path, f.Modified, cts.Token);
            if (cts.IsCancellationRequested || gen != _generation) return;
            any |= size is not null;
            if (_views.TryGetValue(f.Path, out var v) && v.SizeText is { } t) t.Text = size is { } b ? FileOps.Size(b) : "";
        }
        if (any && _s.Sort == FilesSort.Size && gen == _generation)
        {
            double o = ListScroll.VerticalOffset;
            Render(null);
            ListScroll.ScrollToVerticalOffset(o);
        }
    }

    // ───────── colour tags ─────────

    /// <summary>Small coloured dots for an item's tags (null when it has none).</summary>
    static StackPanel? TagDots(string path, double size)
    {
        int bits = FileTags.Get(path);
        if (bits == 0) return null;
        var p = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        foreach (var t in FileTags.Tags(bits))
            p.Children.Add(new Ellipse { Width = size, Height = size, Fill = FileTags.Brush(t), Margin = new Thickness(p.Children.Count == 0 ? 0 : -size * 0.3, 0, 0, 0), Stroke = Theme.GlassStrong, StrokeThickness = 1 });
        return p;
    }

    void OnTagsChanged()
    {
        if (IsHome) return;
        double o = ListScroll.VerticalOffset;
        Render(null);
        ListScroll.ScrollToVerticalOffset(o);
    }

    CancellationTokenSource? _adopt;
    /// <summary>Folders already checked for stream tags this session (by their listing), so a refresh doesn't re-read every stream.</summary>
    static readonly HashSet<string> StreamsChecked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Picks up tags that other apps carried along in NTFS streams (see <see cref="FileTags"/>).</summary>
    void AdoptStreamTags(string folder, List<FileItem> items)
    {
        if (!_s.TagsInStreams) return;
        var key = $"{folder}|{items.Count}|{(items.Count == 0 ? 0 : items.Max(i => i.Modified.Ticks))}";
        if (!StreamsChecked.Add(key)) return;
        if (StreamsChecked.Count > 2000) StreamsChecked.Clear();
        _adopt?.Cancel();
        var cts = _adopt = new CancellationTokenSource();
        var paths = items.Select(i => i.Path).ToList();
        _ = Task.Run(() => FileTags.AdoptFromStreams(paths, folder, cts.Token)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result && !cts.IsCancellationRequested && Path == folder && !IsSearch) OnTagsChanged();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
