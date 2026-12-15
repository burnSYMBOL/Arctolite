using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>One entry in an Arctolite Files pane: a file, a folder, a drive, or a quick place on the Home view.</summary>
public sealed class FileItem
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public bool IsFolder { get; init; }
    public bool IsDrive { get; init; }
    public bool IsPlace { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public string Detail { get; set; } = "";
    public double? Used { get; init; }
    /// <summary>Inside an archive (its path is the archive's path plus the path inside it).</summary>
    public bool InArchive { get; init; }
    /// <summary>The file's attributes as listed (cloud placeholders: online-only, pinned…); 0 when not known.</summary>
    public FileAttributes Attributes { get; init; }
    public bool Opens => IsFolder || IsDrive || IsPlace;
}

/// <summary>
/// One folder view of Arctolite Files: big tiles or a roomy list, made for fingers. Tap to open; touch and hold (or tap
/// an item's circle) to start selecting; with a mouse, click selects and double-click opens. Files can be dragged
/// out to other apps or the other pane, and dropped in from anywhere.
/// </summary>
public sealed partial class FilePane : Grid
{
    /// <summary>The "This PC" overview: quick places and drives.</summary>
    public const string HomePath = "";

    sealed class ItemView : GlowBorder
    {
        public FileItem Item = null!;
        public readonly Image Icon = new() { Stretch = Stretch.Uniform };
        public readonly Border Check = new() { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(2) };
        public readonly ScaleTransform Pulse = new(1, 1);
        /// <summary>The size column of a list row (folders fill it in once their size is known).</summary>
        public TextBlock? SizeText;
    }

    static readonly StaWorker IconWorker = new("Arctolite Files icons");
    static readonly Dictionary<string, BitmapSource?> IconCache = new(StringComparer.OrdinalIgnoreCase); // worker thread only

    readonly FilesSettings _s;
    readonly Action<string> _toast;
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
    readonly StackPanel _breadcrumb = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly ScrollViewer _crumbScroll;
    readonly GlassButton _backBtn, _fwdBtn, _upBtn, _closeBtn;
    readonly TextBlock _empty;
    readonly Border _pickBar;
    readonly GlassButton _pickGo;
    readonly Border _frame;
    readonly Stack<string> _back = new(), _fwd = new();
    readonly Dictionary<string, ItemView> _views = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer _longPress = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer _reloadSoon = new() { Interval = TimeSpan.FromMilliseconds(450) };
    List<FileItem> _all = new(), _shown = new();
    FileSystemWatcher? _watcher;
    volatile int _generation;
    int _loadGen;
    int _limit = 300;
    string _filter = "";
    string? _searchTitle;
    bool _selectMode;
    int _anchor = -1;
    ItemView? _touchItem;
    Point _touchStart;
    double _touchOffset;
    bool _longFired;
    Point _mouseDown;
    ItemView? _mouseItem;
    ItemView? _dropTarget;
    CancellationTokenSource? _search;

    public string Path { get; private set; } = HomePath;
    public bool IsHome => Path.Length == 0;
    public bool IsSearch => _searchTitle is not null;
    public bool InSelection => _selectMode || _selected.Count > 0;
    public IReadOnlyList<string> Selected => _shown.Where(i => _selected.Contains(i.Path)).Select(i => i.Path).ToList();
    public IReadOnlyList<FileItem> SelectedItems => _shown.Where(i => _selected.Contains(i.Path)).ToList();
    public string DisplayName => IsSearch ? _searchTitle! : IsHome ? "This PC" : NameOf(Path);
    public Func<IntPtr> Owner { get; set; } = () => IntPtr.Zero;
    /// <summary>This tab's own view: tiles, list or columns (new tabs start with the last one chosen).</summary>
    public FilesView View { get; set; }
    /// <summary>Where the search results came from ("Everything", "Windows Search", "This folder"), or null.</summary>
    public string? SearchSource { get; private set; }

    public event Action? SelectionChanged;
    public event Action? Navigated;
    /// <summary>Touched or clicked: this is the pane the toolbar and sidebar act on.</summary>
    public event Action? Activated;
    /// <summary>Right-click (or the item's menu): the item, or null for the empty area, at a point in the pane.</summary>
    public event Action<FileItem?, Point>? ContextRequested;
    public event Action? CloseRequested;
    /// <summary>Files dropped onto this pane (or a folder in it) were copied or moved.</summary>
    public event Action? Changed;
    /// <summary>Middle-click on a folder: open it in a new tab.</summary>
    public event Action<string>? OpenInNewTab;

    // ───────── picker mode (Arctolite's own Open / Save dialogs: UI/Files/ArctolitePicker.cs) ─────────

    /// <summary>Picker mode: opening a file (a tap, double-click or Enter) hands it here instead of opening it.</summary>
    public Action<FileItem>? Picked { get; set; }
    /// <summary>Picker mode: which files show (folders, drives and places always do); null shows everything.</summary>
    public Func<FileItem, bool>? PickShows { get; set; }
    /// <summary>Picker mode with several files: a tap on a file selects it (instead of picking it at once).</summary>
    public bool TapToggles { get; set; }
    /// <summary>Asks for a typed location outside Arctolite Files' own window (the picker's sheet).</summary>
    public Func<string, Task<string?>>? PromptPath { get; set; }

    public FilePane(FilesSettings settings, Action<string> toast, bool closable)
    {
        _s = settings;
        _toast = toast;
        View = settings.View;
        Focusable = true;
        FocusVisualStyle = null;
        AllowDrop = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _frame = new Border { CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(0x26, 0, 0, 0)) };
        SetRowSpan(_frame, 3);
        Children.Add(_frame);

        // Header: back, forward, up, the path as tappable pieces, and (in two-pane mode) close.
        var head = new DockPanel { Margin = new Thickness(10, 10, 10, 6), LastChildFill = true };
        GlassButton Nav(string glyph, string name, Action act)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 16) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += () => { Activated?.Invoke(); act(); };
            return b;
        }
        _backBtn = Nav(Glyph.Back, "Back", GoBack);
        _fwdBtn = Nav(Glyph.Forward, "Forward", GoForward);
        _upBtn = Nav("\uE74A", "Up one folder", GoUp);
        _closeBtn = Nav(Glyph.Close, "Close this pane", () => CloseRequested?.Invoke());
        _closeBtn.Margin = new Thickness(6, 0, 0, 0);
        _closeBtn.Visibility = closable ? Visibility.Visible : Visibility.Collapsed;
        var editPath = Nav(Glyph.Edit, "Type a location", EditPath);
        editPath.Margin = new Thickness(6, 0, 0, 0);
        foreach (var b in new[] { _backBtn, _fwdBtn, _upBtn }) { DockPanel.SetDock(b, Dock.Left); head.Children.Add(b); }
        DockPanel.SetDock(_closeBtn, Dock.Right);
        head.Children.Add(_closeBtn);
        DockPanel.SetDock(editPath, Dock.Right);
        head.Children.Add(editPath);
        _crumbScroll = new ScrollViewer { Content = _breadcrumb, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Margin = new Thickness(4, 0, 0, 0) };
        HorizontalScroll.Enable(_crumbScroll);
        head.Children.Add(_crumbScroll);
        SetRow(head, 0);
        Children.Add(head);

        var content = new Grid();
        _scroll.Padding = new Thickness(8, 0, 8, 12);
        content.Children.Add(_scroll);
        _empty = Ui.Text("", 16, Theme.SubText, wrap: true);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.Margin = new Thickness(30);
        _empty.IsHitTestVisible = false;
        content.Children.Add(_empty);
        SetRow(content, 1);
        Children.Add(content);

        // "Copy 3 items here" — shown when the other pane is choosing a destination.
        _pickGo = new GlassButton(Glyph.Check, "Here", accent: true) { MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch };
        var pickCancel = new GlassButton(Glyph.Close, "Cancel") { MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
        var pickRow = new DockPanel();
        DockPanel.SetDock(pickCancel, Dock.Right);
        pickRow.Children.Add(pickCancel);
        pickRow.Children.Add(_pickGo);
        _pickBar = new Border { Child = pickRow, Margin = new Thickness(10, 0, 10, 10), Visibility = Visibility.Collapsed };
        pickCancel.Click += () => HidePickBar();
        _pickGo.Click += async () =>
        {
            if (IsHome || IsSearch || _pick is null) { _toast("Open a folder first, then tap here."); return; }
            var act = _pick;
            HidePickBar();
            await act(Path);
        };
        var bottom = new StackPanel();
        bottom.Children.Add(BuildTagBar());
        bottom.Children.Add(_pickBar);
        SetRow(bottom, 2);
        Children.Add(bottom);

        _longPress.Tick += (_, _) => LongPressed();
        _reloadSoon.Tick += (_, _) => { _reloadSoon.Stop(); _ = Reload(keepScroll: true); };

        // Touch: long-press tracking lives here (the scroll view takes over the touch once it pans).
        PreviewTouchDown += (_, e) =>
        {
            Activated?.Invoke();
            _touchItem = ItemFrom(e.OriginalSource);
            _touchStart = e.GetTouchPoint(this).Position;
            _touchOffset = ListScroll.VerticalOffset;
            _touchScrolled = false;
            _longFired = false;
            _longPress.Stop();
            if (_touchItem is not null) _longPress.Start();
        };
        PreviewTouchMove += (_, e) => { if ((e.GetTouchPoint(this).Position - _touchStart).Length > 12) _longPress.Stop(); };
        PreviewTouchUp += (_, _) => _longPress.Stop();
        // Bubbles up from the column view's own lists too.
        _scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.VerticalChange) > 0.5 || Math.Abs(e.HorizontalChange) > 0.5) { _longPress.Stop(); _touchScrolled = true; } };
        PreviewMouseDown += (_, e) => { if (!Ui.FromTouch(e)) Activated?.Invoke(); };
        MouseLeftButtonUp += (_, e) =>
        {
            // A click on empty space clears the selection (mouse only: a stray tap shouldn't undo careful picking).
            if (e.Handled || Ui.FromTouch(e) || ItemFrom(e.OriginalSource) is not null) return;
            if (!_selectMode && _selected.Count > 0) ClearSelection();
        };
        MouseRightButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            var v = ItemFrom(e.OriginalSource);
            if (v is not null && !_selected.Contains(v.Item.Path)) SelectOnly(v);
            ContextRequested?.Invoke(v?.Item, e.GetPosition(this));
        };

        DragOver += OnDragOver;
        DragLeave += (_, _) => SetDropTarget(null);
        Drop += OnDrop;
        Loaded += (_, _) => FileTags.Changed += OnTagsChanged;
        Unloaded += (_, _) => { _watcher?.Dispose(); _watcher = null; CancelSearch(); CancelSizes(); FileTags.Changed -= OnTagsChanged; };
    }

    public void SetActive(bool active, bool dual) =>
        _frame.BorderBrush = active && dual ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    public void SetClosable(bool on) => _closeBtn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    static string NameOf(string path)
    {
        var n = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        return string.IsNullOrEmpty(n) ? path : n;
    }

    // ───────── navigation ─────────

    /// <summary>Opens a folder. False (and nothing changes) when it isn't there.</summary>
    public bool Navigate(string path, bool history = true)
    {
        path = path.Trim().Trim('"');
        if (path.Length > 0)
        {
            try { path = System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)); } catch { _toast("That location isn't valid."); return false; }
            if (path.Length > 3) path = path.TrimEnd('\\');
            if (!Directory.Exists(path))
            {
                // A zip, 7z, RAR or tar (or a folder inside one) opens like a folder.
                if (SplitArchivePath(path) is not { } inside) { _toast("That folder isn't there any more (or the drive isn't connected)."); return false; }
                _archive = inside.archive;
                _inner = inside.inner;
            }
            else { _archive = null; _inner = ""; }
        }
        else { _archive = null; _inner = ""; }
        CancelSearch();
        if (history && (path != Path || IsSearch)) { _back.Push(Path); _fwd.Clear(); }
        Path = path;
        _searchTitle = null;
        _filter = "";
        _selectMode = false;
        _selected.Clear();
        _anchor = -1;
        _limit = 300;
        SetTagFilter(0, render: false);
        Watch();
        _ = Reload(keepScroll: false);
        Navigated?.Invoke();
        SelectionChanged?.Invoke();
        return true;
    }

    /// <summary>Duplicate tab: takes another pane's view and Back/Forward history (its folder is already open here).</summary>
    public void CopyStateFrom(FilePane other)
    {
        _back.Clear(); _fwd.Clear();
        foreach (var p in other._back.Reverse()) _back.Push(p);
        foreach (var p in other._fwd.Reverse()) _fwd.Push(p);
        if (View != other.View) { View = other.View; _ = Reload(keepScroll: false); }
        UpdateNavButtons();
    }

    public void GoBack()
    {
        if (IsSearch) { ExitSearch(); return; }
        // Skip entries whose folder has gone; history only changes once a navigation works.
        while (_back.Count > 0)
        {
            var from = Path;
            if (Navigate(_back.Pop(), history: false)) { _fwd.Push(from); return; }
        }
        UpdateNavButtons();
    }

    public void GoForward()
    {
        while (_fwd.Count > 0)
        {
            var from = Path;
            if (Navigate(_fwd.Pop(), history: false)) { _back.Push(from); return; }
        }
        UpdateNavButtons();
    }

    public void GoUp()
    {
        if (IsSearch) { ExitSearch(); return; }
        if (IsHome) return;
        var parent = Directory.GetParent(Path)?.FullName;
        Navigate(parent ?? HomePath);
    }

    async void EditPath()
    {
        string? typed;
        if (Window.GetWindow(this) is FilesWindow w) typed = await w.Sheets.Prompt("Go to a location", "A folder path, like C:\\Users or %USERPROFILE%\\Music", IsHome ? "" : Path, "Go");
        else if (PromptPath is { } ask) typed = await ask(IsHome ? "" : Path);
        else return;
        if (!string.IsNullOrWhiteSpace(typed)) Navigate(typed);
    }

    void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (IsHome || IsArchive) return;
        try
        {
            var w = new FileSystemWatcher(Path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
            };
            void Poke(object? _, EventArgs __) => Dispatcher.BeginInvoke(() => { _reloadSoon.Stop(); _reloadSoon.Start(); });
            w.Created += Poke; w.Deleted += Poke; w.Renamed += Poke; w.Changed += Poke;
            w.Error += (_, _) => Dispatcher.BeginInvoke(() => { _reloadSoon.Stop(); _reloadSoon.Start(); });
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch (Exception ex) { Log.Info("Folder watch: " + ex.Message); }
    }

    // ───────── loading ─────────

    public async Task Reload(bool keepScroll)
    {
        if (IsSearch) return; // search results stay until you leave them
        int gen = ++_loadGen;
        var path = Path;
        bool hidden = _s.ShowHidden;
        string? archive = _archive;
        string inner = _inner;
        double offset = ListScroll.VerticalOffset;
        if (!keepScroll) { _empty.Text = "Loading…"; _empty.Visibility = Visibility.Visible; }
        List<FileItem> items;
        string? error = null;
        try { items = await Task.Run(() => path.Length == 0 ? ListHome() : archive is not null ? ListArchive(archive, inner) : List(path, hidden)); }
        catch (UnauthorizedAccessException) { items = new(); error = "You don't have permission to open this folder."; }
        catch (Exception ex) { items = new(); error = "This folder couldn't be opened: " + ex.Message; }
        if (gen != _loadGen || path != Path || IsSearch) return;
        _all = items;
        Render(error);
        if (keepScroll) ListScroll.ScrollToVerticalOffset(offset); else ListScroll.ScrollToTop();
        if (path.Length > 0 && error is null && archive is null) AdoptStreamTags(path, items);
    }

    static List<FileItem> List(string path, bool showHidden)
    {
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
        var list = new List<FileItem>();
        foreach (var fsi in new DirectoryInfo(path).EnumerateFileSystemInfos("*", opts))
        {
            try
            {
                bool dir = (fsi.Attributes & FileAttributes.Directory) != 0;
                string name = fsi.Name;
                if (!dir && name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                list.Add(new FileItem { Path = fsi.FullName, Name = name, IsFolder = dir, Size = dir ? 0 : ((FileInfo)fsi).Length, Modified = fsi.LastWriteTime, Attributes = fsi.Attributes });
            }
            catch { }
        }
        return list;
    }

    /// <summary>Quick places, then every drive with how full it is.</summary>
    static List<FileItem> ListHome()
    {
        var list = new List<FileItem>();
        foreach (var p in ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
            list.Add(new FileItem { Path = p.Target, Name = p.Name, IsPlace = true, IsFolder = true, Detail = "Folder" });
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.DriveType switch { DriveType.Removable => "USB drive", DriveType.Network => "Network drive", DriveType.CDRom => "Disc", _ => "Local Disk" } : d.VolumeLabel;
                double used = d.TotalSize > 0 ? 1 - d.AvailableFreeSpace / (double)d.TotalSize : 0;
                list.Add(new FileItem
                {
                    Path = d.RootDirectory.FullName, Name = $"{label} ({d.Name.TrimEnd('\\')})", IsDrive = true, IsFolder = true, Used = used,
                    Detail = $"{FileOps.Size(d.AvailableFreeSpace)} free of {FileOps.Size(d.TotalSize)}",
                });
            }
            catch { }
        }
        return list;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);

    List<FileItem> Sorted(IEnumerable<FileItem> items)
    {
        if (IsHome) return items.ToList();
        int dir = _s.SortDescending ? -1 : 1;
        Comparison<FileItem> cmp = _s.Sort switch
        {
            FilesSort.Date => (a, b) => dir * a.Modified.CompareTo(b.Modified),
            FilesSort.Size => (a, b) => dir * SizeOf(a).CompareTo(SizeOf(b)),
            FilesSort.Type => (a, b) => dir * string.Compare(System.IO.Path.GetExtension(a.Path), System.IO.Path.GetExtension(b.Path), StringComparison.OrdinalIgnoreCase),
            _ => (a, b) => dir * StrCmpLogicalW(a.Name, b.Name),
        };
        var list = items.ToList();
        list.Sort((a, b) =>
        {
            if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1; // folders first
            int c = cmp(a, b);
            return c != 0 ? c : StrCmpLogicalW(a.Name, b.Name);
        });
        return list;
    }

    /// <summary>Filters what's shown by name (the search box). Enter in the box searches subfolders too.</summary>
    public void SetFilter(string text)
    {
        if (IsSearch || text.Trim() == _filter) return;
        _filter = text.Trim();
        _limit = 300;
        Render(null);
    }

    void Render(string? error)
    {
        _generation++;
        var src = _filter.Length == 0 ? _all : _all.Where(i => i.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase));
        if (_tagFilter != 0) src = src.Where(i => (FileTags.Get(i.Path) & _tagFilter) != 0);
        if (PickShows is { } shows) src = src.Where(i => i.Opens || shows(i));
        _shown = IsSearch ? (PickShows is { } pickShows ? _all.Where(i => i.Opens || pickShows(i)).ToList() : _all) : Sorted(src);
        var shownPaths = new HashSet<string>(_shown.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        _selected.RemoveWhere(p => !shownPaths.Contains(p));
        _anchor = -1; // indexes changed
        _views.Clear();
        bool tiles = View == FilesView.Tiles && !IsSearch;
        CancelSizes();
        PrepareCloud();
        // Room above and below for a selected item's glow, which the scroller would otherwise cut off.
        Panel panel = tiles ? new WrapPanel { Margin = new Thickness(4, 8, 4, 8) } : new StackPanel { Margin = new Thickness(4, 8, 4, 8) };
        if (IsHome) panel = BuildHome();
        else foreach (var item in _shown.Take(_limit)) panel.Children.Add(MakeView(item, tiles));
        if (_shown.Count > _limit)
        {
            var more = new GlassButton(Glyph.More, $"Show {Math.Min(300, _shown.Count - _limit)} more (of {_shown.Count})") { Margin = new Thickness(8, 12, 8, 8), HorizontalAlignment = HorizontalAlignment.Left };
            more.Click += () => { double o = ListScroll.VerticalOffset; _limit += 300; Render(null); ListScroll.ScrollToVerticalOffset(o); };
            panel.Children.Add(more);
        }
        SetScrollMode(ColumnsMode);
        _scroll.Content = ColumnsMode ? BuildColumns(panel) : panel;
        _empty.Text = error ?? (_shown.Count > 0 ? "" : _tagFilter != 0 ? "Nothing here has that tag." : _filter.Length > 0 ? $"Nothing here matches “{_filter}”.\nPress Enter to look in subfolders too." : IsSearch ? "Nothing found." : "This folder is empty.\nDrop files here, or paste.");
        _empty.Visibility = _empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCrumbs();
        UpdateNavButtons();
        RefreshSelectionVisuals();
        StartFolderSizes();
        StartCloudStatus();
    }

    Panel BuildHome()
    {
        var stack = new StackPanel();
        void Group(string title, IEnumerable<FileItem> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var t = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
            t.Margin = new Thickness(10, 10, 0, 8);
            stack.Children.Add(t);
            var wrap = new WrapPanel();
            foreach (var i in list) wrap.Children.Add(MakeView(i, tiles: !i.IsDrive, wide: i.IsDrive));
            stack.Children.Add(wrap);
        }
        Group("Places", _shown.Where(i => i.IsPlace));
        Group("Drives", _shown.Where(i => i.IsDrive));
        return stack;
    }

    void UpdateNavButtons()
    {
        _backBtn.IsEnabled = _back.Count > 0 || IsSearch; _backBtn.Opacity = _backBtn.IsEnabled ? 1 : 0.4;
        _fwdBtn.IsEnabled = _fwd.Count > 0; _fwdBtn.Opacity = _fwdBtn.IsEnabled ? 1 : 0.4;
        _upBtn.IsEnabled = !IsHome || IsSearch; _upBtn.Opacity = _upBtn.IsEnabled ? 1 : 0.4;
    }

    void UpdateCrumbs()
    {
        _breadcrumb.Children.Clear();
        void Crumb(string text, string? target, bool last)
        {
            var b = new GlassButton(null, text) { MinHeight = 42, Padding = new Thickness(14, 0, 14, 0), Background = last ? Theme.Hover : Brushes.Transparent, BorderThickness = new Thickness(0) };
            if (target is not null) b.Click += () => { Activated?.Invoke(); if (target != Path || IsSearch) Navigate(target); };
            _breadcrumb.Children.Add(b);
            if (!last)
            {
                var sep = Ui.Icon(Glyph.ChevronRight, 11, Theme.SubText);
                sep.Margin = new Thickness(2, 0, 2, 0);
                _breadcrumb.Children.Add(sep);
            }
        }
        if (IsSearch) { Crumb(IsHome ? "This PC" : NameOf(Path), Path, false); Crumb(_searchTitle!, null, true); }
        else
        {
            Crumb("This PC", HomePath, IsHome);
            if (!IsHome)
            {
                var parts = new List<string>();
                for (var d = new DirectoryInfo(Path); d is not null; d = d.Parent) parts.Insert(0, d.FullName);
                for (int i = 0; i < parts.Count; i++) Crumb(i == 0 ? parts[i].TrimEnd('\\') : NameOf(parts[i]), parts[i], i == parts.Count - 1);
            }
        }
        _crumbScroll.UpdateLayout();
        _crumbScroll.ScrollToRightEnd();
    }

    // ───────── items ─────────

    ItemView MakeView(FileItem item, bool tiles, bool wide = false)
    {
        var v = new ItemView { Item = item, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(4) };
        v.RenderTransformOrigin = new Point(0.5, 0.5);
        v.RenderTransform = v.Pulse;
        AutomationProperties.SetName(v, item.Name);
        var check = v.Check;
        check.Child = Ui.Icon(Glyph.Check, 14, Theme.OnAccent);
        check.HorizontalAlignment = HorizontalAlignment.Left;
        check.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(check, "Select " + item.Name);
        double ts = _s.TileSize;

        if (wide)
        {
            // Drives: icon, name, a fullness bar and free space.
            v.Width = 300; v.Height = 92; v.Padding = new Thickness(12);
            var row = new DockPanel();
            v.Icon.Width = v.Icon.Height = 48;
            v.Icon.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(v.Icon, Dock.Left);
            row.Children.Add(v.Icon);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Text(item.Name, 15, Theme.Text, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(name);
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 6, 0, 4) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Theme.Track });
            var used = item.Used ?? 0;
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = used > 0.9 ? Theme.Danger : Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = used });
            bar.SizeChanged += (_, _) => { if (bar.Children[1] is Border fill) fill.Width = bar.ActualWidth * used; };
            sp.Children.Add(bar);
            sp.Children.Add(Ui.Text(item.Detail, 12, Theme.SubText));
            row.Children.Add(sp);
            v.Child = row;
            check.Visibility = Visibility.Collapsed;
        }
        else if (tiles)
        {
            v.Width = ts; v.Height = ts + 18; v.Padding = new Thickness(6);
            var g = new Grid();
            double icon = Math.Round(ts * 0.5);
            v.Icon.Width = v.Icon.Height = icon;
            v.Icon.VerticalAlignment = VerticalAlignment.Top;
            v.Icon.Margin = new Thickness(0, 10, 0, 0);
            g.Children.Add(v.Icon);
            var name = new TextBlock
            {
                Text = item.Name, FontSize = Theme.Fs(13), Foreground = Theme.Text, FontFamily = Theme.UiFont, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, icon + 18, 2, 0), MaxHeight = Theme.Fs(13) * 2.8,
            };
            g.Children.Add(name);
            if (!item.IsPlace) g.Children.Add(check);
            if (TagDots(item.Path, 10) is { } dots) { dots.HorizontalAlignment = HorizontalAlignment.Right; dots.VerticalAlignment = VerticalAlignment.Top; dots.Margin = new Thickness(0, 4, 4, 0); g.Children.Add(dots); }
            if (CloudBadge(item, 14) is { } cloud) { cloud.HorizontalAlignment = HorizontalAlignment.Right; cloud.VerticalAlignment = VerticalAlignment.Top; cloud.Margin = new Thickness(0, icon - 6, 6, 0); g.Children.Add(cloud); }
            v.Child = g;
            v.ToolTip = item.IsFolder ? item.Name : $"{item.Name}\n{FileOps.Size(item.Size)} · {item.Modified:g}";
        }
        else
        {
            v.Height = 62; v.Padding = new Thickness(10, 6, 14, 6); v.Margin = new Thickness(2, 1, 2, 1); v.CornerRadius = new CornerRadius(14);
            var row = new DockPanel();
            check.VerticalAlignment = VerticalAlignment.Center;
            check.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(check, Dock.Left);
            row.Children.Add(check);
            v.Icon.Width = v.Icon.Height = 38;
            v.Icon.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(v.Icon, Dock.Left);
            row.Children.Add(v.Icon);
            var right = Ui.Text(item.IsFolder ? FolderSizeText(item) : FileOps.Size(item.Size), 13, Theme.SubText);
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(12, 0, 0, 0);
            right.MinWidth = 64;
            right.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            v.SizeText = right;
            if (TagDots(item.Path, 10) is { } dots) { dots.VerticalAlignment = VerticalAlignment.Center; dots.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(dots, Dock.Right); row.Children.Add(dots); }
            if (CloudBadge(item, 15) is { } cloud) { cloud.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(cloud, Dock.Right); row.Children.Add(cloud); }
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Text(item.Name, 15, Theme.Text);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(name);
            var detail = IsSearch ? System.IO.Path.GetDirectoryName(item.Path) ?? "" : item.IsFolder ? $"Folder · {item.Modified:g}" : $"{TypeName(item.Path)} · {item.Modified:g}";
            var d = Ui.Text(detail, 12, Theme.SubText);
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(d);
            row.Children.Add(sp);
            v.Child = row;
        }

        v.MouseEnter += (_, e) => { if (!Ui.FromTouch(e) && !_selected.Contains(item.Path)) v.Background = Theme.Hover; if (!Ui.FromTouch(e)) ShowCheck(v, true); };
        v.MouseLeave += (_, _) => { if (!_selected.Contains(item.Path)) v.Background = Brushes.Transparent; ShowCheck(v, InSelection || _selected.Contains(item.Path)); };
        v.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            _mouseDown = e.GetPosition(this);
            _mouseItem = v;
            if (e.ClickCount == 2 && !IsInside(e.OriginalSource, check)) { e.Handled = true; _mouseItem = null; Open(item); }
        };
        v.MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || !item.Opens) return;
            e.Handled = true;
            OpenInNewTab?.Invoke(item.Path);
        };
        v.MouseMove += (_, e) =>
        {
            // Mouse drag: carry the files to the other pane, the desktop, or any app.
            if (_mouseItem != v || e.LeftButton != MouseButtonState.Pressed || Ui.FromTouch(e) || item.IsPlace || item.IsDrive || item.InArchive) return;
            if ((e.GetPosition(this) - _mouseDown).Length < 10) return;
            _mouseItem = null;
            if (!_selected.Contains(item.Path)) SelectOnly(v);
            var paths = Selected.ToArray();
            if (paths.Length == 0) return;
            try { DragDrop.DoDragDrop(v, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            catch (Exception ex) { Log.Warn("Drag files: " + ex.Message); }
        };
        v.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool onCheck = IsInside(e.OriginalSource, check) && check.Visibility == Visibility.Visible;
            if (Ui.FromTouch(e))
            {
                if (_longFired) { _longFired = false; return; }
                if (_touchScrolled || Math.Abs(ListScroll.VerticalOffset - _touchOffset) > 4) return; // that was a scroll, not a tap
                if (item.IsPlace || item.IsDrive) { Open(item); return; }
                if (onCheck || InSelection || (TapToggles && !item.IsFolder)) Toggle(v); else Open(item);
                return;
            }
            if (_mouseItem != v) return;
            _mouseItem = null;
            if (item.IsPlace || item.IsDrive) { Open(item); return; }
            var mods = Keyboard.Modifiers;
            // In columns, one click on a folder opens it in the next column (like Finder); Ctrl, Shift or its circle still select.
            if (ColumnsMode && item.IsFolder && mods == ModifierKeys.None && !_selectMode && !onCheck) { Open(item); return; }
            if (onCheck || mods.HasFlag(ModifierKeys.Control) || _selectMode) Toggle(v);
            else if (mods.HasFlag(ModifierKeys.Shift) && _anchor >= 0) SelectRange(v);
            else SelectOnly(v);
        };

        _views[item.Path] = v;
        RequestIcon(v, tiles || wide ? (int)Math.Round(Math.Max(64, ts * 0.5) * 1.5) : 48);
        PaintSelection(v);
        return v;
    }

    static bool IsInside(object source, DependencyObject ancestor)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == ancestor) return true;
        return false;
    }

    ItemView? ItemFrom(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != this; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ItemView v) return v;
        return null;
    }

    static string TypeName(string path)
    {
        var ext = System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return ext.Length == 0 ? "File" : ext + " file";
    }

    // Image types and media get real thumbnails; most other types share one icon per extension.
    static readonly HashSet<string> ThumbExts = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".tif", ".tiff", ".jfif", ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".pdf", ".psd", ".svg" };
    static readonly HashSet<string> OwnIcon = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".cpl", ".scr" };

    void RequestIcon(ItemView v, int px)
    {
        int gen = _generation;
        var item = v.Item;
        IconWorker.Run(() => gen != _generation ? null : LoadIcon(item, px)).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result is { } img && gen == _generation) v.Icon.Source = img;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static BitmapSource? LoadIcon(FileItem item, int px)
    {
        try
        {
            if (item.IsDrive || item.IsPlace) return Shell.GetImage(item.Path, px, iconOnly: true);
            if (item.InArchive)
            {
                var k = "zip|" + (item.IsFolder ? "<folder>" : System.IO.Path.GetExtension(item.Name));
                if (!IconCache.TryGetValue(k, out var ti)) IconCache[k] = ti = TypeIcon(item.Name, item.IsFolder);
                return ti;
            }
            var ext = item.IsFolder ? "<folder>" : System.IO.Path.GetExtension(item.Path);
            if (!item.IsFolder && ThumbExts.Contains(ext)) return Shell.GetImage(item.Path, px, iconOnly: false);
            if (!item.IsFolder && (OwnIcon.Contains(ext) || ext.Length == 0)) return Shell.GetImage(item.Path, px, iconOnly: true);
            var key = ext + "|" + px;
            if (!IconCache.TryGetValue(key, out var img)) IconCache[key] = img = Shell.GetImage(item.Path, px, iconOnly: true);
            return img;
        }
        catch { return null; }
    }

    // ───────── selection ─────────

    void ShowCheck(ItemView v, bool show)
    {
        if (v.Item.IsPlace || v.Item.IsDrive) return;
        // In the list the circle always keeps its space; on tiles it floats over the corner.
        v.Check.Visibility = show ? Visibility.Visible : ((View != FilesView.Tiles || IsSearch) && !IsHome ? Visibility.Hidden : Visibility.Collapsed);
    }

    void PaintSelection(ItemView v)
    {
        bool on = _selected.Contains(v.Item.Path);
        v.Background = on ? Theme.AccentSoft : Brushes.Transparent;
        v.BorderBrush = on ? Theme.AccentBrush : Brushes.Transparent;
        v.Glowing = on; // the accent glow (Options › Glow on selection, and Settings › Appearance › Accent glow)
        v.Check.Background = on ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
        v.Check.BorderBrush = on ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF));
        if (v.Check.Child is UIElement tick) tick.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        ShowCheck(v, InSelection);
        AutomationProperties.SetItemStatus(v, on ? "Selected" : "");
    }

    void RefreshSelectionVisuals() { foreach (var v in _views.Values) PaintSelection(v); }

    void Changed_() { RefreshSelectionVisuals(); UpdatePreview(); SelectionChanged?.Invoke(); }

    void Toggle(ItemView v)
    {
        if (!_selected.Add(v.Item.Path)) _selected.Remove(v.Item.Path);
        _anchor = _shown.IndexOf(v.Item);
        Changed_();
    }

    void SelectOnly(ItemView v)
    {
        _selected.Clear();
        _selected.Add(v.Item.Path);
        _anchor = _shown.IndexOf(v.Item);
        Changed_();
    }

    void SelectRange(ItemView v)
    {
        int to = _shown.IndexOf(v.Item);
        if (to < 0 || _anchor < 0 || _anchor >= _shown.Count) { SelectOnly(v); return; }
        _selected.Clear();
        for (int i = Math.Min(_anchor, to); i <= Math.Max(_anchor, to); i++) _selected.Add(_shown[i].Path);
        Changed_();
    }

    void LongPressed()
    {
        _longPress.Stop();
        if (_touchItem is not { } v || v.Item.IsPlace || v.Item.IsDrive) return;
        _longFired = true;
        _selected.Add(v.Item.Path);
        _anchor = _shown.IndexOf(v.Item);
        Changed_();
        Anim.To(v.Pulse, ScaleTransform.ScaleXProperty, 1, 260, Anim.Spring, from: 0.92);
        Anim.To(v.Pulse, ScaleTransform.ScaleYProperty, 1, 260, Anim.Spring, from: 0.92);
    }

    /// <summary>The toolbar's Select button: tap items to pick them, even with nothing picked yet.</summary>
    public void SetSelectMode(bool on)
    {
        _selectMode = on;
        if (!on) _selected.Clear();
        Changed_();
    }

    public bool SelectMode => _selectMode;

    public void SelectAll()
    {
        if (IsHome) return;
        foreach (var i in _shown) _selected.Add(i.Path);
        Changed_();
    }

    public void ClearSelection()
    {
        _selected.Clear();
        _selectMode = false;
        Changed_();
    }

    /// <summary>
    /// Quick Look's arrows: selects the item before (−1) or after (+1) the selected one (the first one when nothing is
    /// selected), brings it into view and returns it; null at either end.
    /// </summary>
    public FileItem? StepSelection(int dir)
    {
        if (IsHome || _shown.Count == 0) return null;
        var cur = SelectedItems.FirstOrDefault();
        int i = cur is null ? (dir > 0 ? 0 : _shown.Count - 1) : _shown.IndexOf(cur) + dir;
        if (i < 0 || i >= _shown.Count) return null;
        if (i >= _limit) { _limit = i + 300; Render(null); }
        var item = _shown[i];
        _selected.Clear();
        _selected.Add(item.Path);
        _anchor = i;
        Changed_();
        if (_views.TryGetValue(item.Path, out var v)) v.BringIntoView();
        return item;
    }

    /// <summary>After a rename or new folder: select that item and bring it into view.</summary>
    public async Task Reveal(string path)
    {
        await Reload(keepScroll: true);
        if (!_views.TryGetValue(path, out var v)) return;
        _selected.Clear();
        _selected.Add(path);
        Changed_();
        v.BringIntoView();
    }

    public void Open(FileItem item)
    {
        if (item.Opens) { Navigate(item.Path); return; }
        if (Picked is { } pick) { if (!item.InArchive) pick(item); return; }
        if (item.InArchive) { OpenFromArchive(item); return; }
        // An archive opens like a folder (Extract, or Open with…, for the rest).
        if (Arctolite.Core.Files.ArchiveFiles.IsArchive(item.Path) && File.Exists(item.Path)) { Navigate(item.Path); return; }
        // A shortcut to a folder opens the folder here.
        if (item.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try { if (Shell.ReadLink(item.Path)?.Target is { } t && Directory.Exists(t)) { Navigate(t); return; } } catch { }
        }
        if (FilesWindow.ImageOpener is { } view && PhotoLibrary.IsImage(item.Path) && view(item.Path)) return;
        if (FilesWindow.MediaOpener is { } play && PlayerEngine.ShouldPlay(item.Path) && play(item.Path)) return;
        if (!FileOps.Open(item.Path, out var err)) _toast("Couldn't open it: " + err);
    }

    public void OpenSelected()
    {
        var items = SelectedItems;
        if (items.Count == 1) { Open(items[0]); return; }
        foreach (var i in items.Where(i => !i.Opens)) FileOps.Open(i.Path, out _);
    }

    // ───────── search in subfolders ─────────

    void CancelSearch() { _search?.Cancel(); _search = null; }

    /// <summary>
    /// Looks through this folder and everything inside it for names containing the text: with Everything when it's
    /// running (instant), else the Windows Search index, else by walking the folders (see <see cref="FileSearch"/>).
    /// </summary>
    public async Task SearchDeep(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        CancelSearch();
        var cts = _search = new CancellationTokenSource();
        bool home = IsHome;
        var here = Path;
        _searchTitle = $"Search: “{text}”";
        SearchSource = null;
        _selected.Clear();
        _selectMode = false;
        _all = new();
        _filter = "";
        Render(null);
        _empty.Text = "Searching…";
        _empty.Visibility = Visibility.Visible;
        Navigated?.Invoke();
        bool hidden = _s.ShowHidden;
        const int Max = 1000;

        // Indexes first: Everything, then Windows Search.
        try
        {
            var indexed = await FileSearch.IndexedAsync(text, home ? null : here, _s.UseEverything, _s.UseWindowsSearch, Max, cts.Token);
            if (cts.IsCancellationRequested || !IsSearch) return;
            if (indexed is { } r && r.hits.Count > 0)
            {
                var items = r.hits.Select(h => new FileItem { Path = h.Path, Name = System.IO.Path.GetFileName(h.Path.TrimEnd('\\')) is { Length: > 0 } n ? n : h.Path, IsFolder = h.IsFolder, Size = h.Size, Modified = h.Modified }).ToList();
                FinishSearch(text, items, Services.SearchSource.Everything == r.source ? "Everything" : "Windows Search", r.hits.Count >= Max);
                return;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { Log.Info("Indexed search: " + ex.Message); }

        var found = new List<FileItem>();
        var progress = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        progress.Tick += (_, _) => { lock (found) { if (found.Count > 0 && _empty.Visibility == Visibility.Visible) _empty.Text = $"Searching… {found.Count} found so far"; } };
        progress.Start();
        try
        {
            await Task.Run(() =>
            {
                var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
                var roots = home ? DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList() : new List<string> { here };
                foreach (var root in roots)
                {
                    // Every entry is visited (not just matches) so Back / Esc / closing stops the search right away.
                    foreach (var fsi in new DirectoryInfo(root).EnumerateFileSystemInfos("*", opts))
                    {
                        if (cts.IsCancellationRequested) return;
                        if (!fsi.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            bool dir = (fsi.Attributes & FileAttributes.Directory) != 0;
                            lock (found) found.Add(new FileItem { Path = fsi.FullName, Name = fsi.Name, IsFolder = dir, Size = dir ? 0 : ((FileInfo)fsi).Length, Modified = fsi.LastWriteTime });
                            if (found.Count >= Max) return;
                        }
                        catch { }
                    }
                }
            }, cts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info("Search: " + ex.Message); }
        catch (OperationCanceledException) { }
        finally { progress.Stop(); }
        if (cts.IsCancellationRequested || !IsSearch) return;
        FinishSearch(text, found, home ? "This PC" : "This folder", found.Count >= Max);
    }

    void FinishSearch(string text, List<FileItem> found, string source, bool capped)
    {
        _all = found.OrderBy(f => f.IsFolder ? 0 : 1).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        SearchSource = source;
        _searchTitle = $"“{text}” · {(capped ? "1000+" : _all.Count.ToString())} found · {source}";
        Render(null);
        Navigated?.Invoke();
    }

    /// <summary>Shows a list of items that aren't one folder (everything with a colour tag, a smart folder), like search results.</summary>
    public void ShowResults(string title, List<FileItem> items, string? emptyText = null)
    {
        CancelSearch();
        _searchTitle = title;
        SearchSource = null;
        _selected.Clear();
        _selectMode = false;
        _filter = "";
        _all = items.OrderBy(f => f.IsFolder ? 0 : 1).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Render(null);
        if (_all.Count == 0) { _empty.Text = emptyText ?? "Nothing has this tag yet.\nSelect files or folders and tap Tags to add it."; _empty.Visibility = Visibility.Visible; }
        Navigated?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void ExitSearch()
    {
        if (!IsSearch) return;
        CancelSearch();
        _searchTitle = null;
        _ = Reload(keepScroll: false);
        Navigated?.Invoke();
    }

    // ───────── choosing a destination ("copy 3 items here") ─────────

    Func<string, Task>? _pick;

    public void ShowPickBar(string label, Func<string, Task> act)
    {
        _pick = act;
        _pickGo.Text = label;
        _pickBar.Visibility = Visibility.Visible;
    }

    public void HidePickBar() { _pick = null; _pickBar.Visibility = Visibility.Collapsed; }
    public bool PickBarOpen => _pick is not null;

    // ───────── drop files in ─────────

    string? DropFolder(DragEventArgs e, out ItemView? onto)
    {
        onto = ItemFrom(e.OriginalSource);
        if (onto is not null && onto.Item.Opens && !onto.Item.InArchive) return onto.Item.Path;
        onto = null;
        return IsHome || IsSearch || IsArchive ? null : Path;
    }

    static string[]? DroppedFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;

    bool WantsMove(DragEventArgs e, string[] files, string dest)
    {
        bool ctrl = (e.KeyStates & DragDropKeyStates.ControlKey) != 0, shift = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
        bool move = ctrl ? false : shift || FileOps.DefaultIsMove(files, dest);
        if (move && !e.AllowedEffects.HasFlag(DragDropEffects.Move)) move = false;
        return move;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = DroppedFiles(e);
        var dest = files is null ? null : DropFolder(e, out var onto);
        if (files is null || dest is null || files.All(f => FileOps.SameFolder(System.IO.Path.GetDirectoryName(f.TrimEnd('\\')) ?? "", dest))
            || files.Any(f => Directory.Exists(f) && FileOps.IsInside(f, dest)))
        {
            e.Effects = DragDropEffects.None;
            SetDropTarget(null);
            return;
        }
        DropFolder(e, out var target);
        SetDropTarget(target);
        e.Effects = WantsMove(e, files, dest) ? DragDropEffects.Move : DragDropEffects.Copy;
    }

    void SetDropTarget(ItemView? v)
    {
        if (_dropTarget == v) return;
        if (_dropTarget is not null) PaintSelection(_dropTarget);
        _dropTarget = v;
        if (v is not null) { v.Background = Theme.AccentSoft; v.BorderBrush = Theme.AccentBrush; }
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        SetDropTarget(null);
        var files = DroppedFiles(e);
        var dest = files is null ? null : DropFolder(e, out _);
        if (files is null || dest is null) return;
        bool move = WantsMove(e, files, dest);
        // We do the move ourselves, so tell the source not to delete anything afterwards.
        e.Effects = move ? DragDropEffects.None : DragDropEffects.Copy;
        Activated?.Invoke();
        bool ok = move ? await FileOps.MoveAsync(files, dest, Owner()) : await FileOps.CopyAsync(files, dest, Owner());
        FileOps.AfterTransfer(files, dest, move);
        if (ok) _toast($"{(move ? "Moved" : "Copied")} {Count(files.Length)} to {NameOf(dest)}");
        Changed?.Invoke();
        if (!IsHome) await Reload(keepScroll: true);
    }

    public static string Count(int n) => n == 1 ? "1 item" : $"{n} items";
}
