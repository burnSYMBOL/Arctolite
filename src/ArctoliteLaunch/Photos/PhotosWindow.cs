using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI.Photos;

/// <summary>
/// Arctolite Photos: your pictures like on an iPhone. Library (every photo, newest at the bottom, pinch for bigger or
/// smaller thumbnails) and Albums (Favorites, Videos, Screenshots and each folder), and a full-screen viewer with
/// pinch-to-zoom and swipe. Big touch buttons throughout, plus IrfanView's handy extras.
/// </summary>
public sealed class PhotosWindow : Window
{
    public const string AppId = "Arctolite.Photos";
    public static Action<IntPtr>? ApplyIdentity { get; set; }
    public static System.Windows.Media.ImageSource? WindowIcon { get; set; }
    /// <summary>Videos open here (Arctolite Player inside Arctolite Launch); null = Windows' usual app.</summary>
    public static Action<string>? VideoOpener { get; set; }
    /// <summary>How file-type registration starts this app (Arctolite Launch: "--photos").</summary>
    public static (string exe, string args, string? icon) Launcher { get; set; } = (PinService.PinTarget, "--photos", AppIdentity.IconFile);
    static readonly List<PhotosWindow> Open_ = new();

    readonly PhotosSettings _s;
    readonly Action _save;
    readonly Grid _root = new() { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0D)) };
    readonly PhotoGrid _grid = new();
    readonly ScrollViewer _albumsView = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Visibility = Visibility.Collapsed };
    readonly WrapPanel _albums = new() { Margin = new Thickness(24, 120, 24, 140) };
    readonly PhotoViewer _viewer = new();
    readonly CompareView _compare = new();
    /// <summary>Choosing two photos to compare (null when not).</summary>
    List<PhotoItem>? _pick;
    readonly Border _pickBar, _tabBar;
    readonly TextBlock _heading, _month, _status;
    readonly GlassButton _back, _libraryTab, _albumsTab;
    readonly Grid _menuLayer = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
    readonly Canvas _menuCanvas = new();
    readonly SheetHost _sheets = new() { Surface = Theme.Surface };
    readonly ToastHost _toast = new() { Surface = Theme.Surface };
    List<PhotoItem> _all = new();
    IReadOnlyList<PhotoItem> _shown = Array.Empty<PhotoItem>();
    string? _albumName;
    CancellationTokenSource? _scan;

    /// <param name="save">Apply and save settings (library folders).</param>
    /// <param name="saveQuietly">Save only (hearts, thumbnail size, slideshow speed): never re-applies the launcher.</param>
    public static PhotosWindow OpenNew(PhotosSettings s, Action save, Action saveQuietly, string? file)
    {
        var w = new PhotosWindow(s, save, saveQuietly, file);
        w.Show();
        w.Activate();
        return w;
    }

    public static bool IsPhotosWindow(IntPtr hwnd) => Open_.Any(w => new WindowInteropHelper(w).Handle == hwnd);

    readonly Action _saveQuietly;

    bool _fullScreen;

    /// <summary>Full screen: covers the taskbar too. Again: a maximized window. Remembered for next time.</summary>
    public void ToggleFullScreen() => SetFullScreen(!_fullScreen);

    void SetFullScreen(bool on, bool remember = true)
    {
        _fullScreen = on;
        if (on) { WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: false)); Topmost = IsActive || !IsVisible; }
        else { Topmost = false; WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: true)); }
        _winButtons?.Refresh();
        _viewerButtons?.Refresh();
        if (remember) WindowButtons.RememberFullScreen("photos", on);
    }

    PhotosWindow(PhotosSettings s, Action save, Action saveQuietly, string? file)
    {
        Arctolite.UI.Apps.AppContexts.Register(this, () => _viewer.IsOpen && _viewer.Current is { IsVideo: false } cp ? new Arctolite.UI.Apps.AppContextInfo { CurrentFile = cp.Path, Description = System.IO.Path.GetFileName(cp.Path) } : null); // quick-ask bar
        _s = s;
        _save = save;
        _saveQuietly = saveQuietly;
        Title = "Arctolite Photos";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Background = Brushes.Black;
        FontFamily = Theme.UiFont;
        if ((WindowIcon ?? AppIcons.Window("Photos")) is { } icon) Icon = icon;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        Stylus.SetIsPressAndHoldEnabled(this, false);
        var wa = SystemParameters.WorkArea;
        Left = wa.Left; Top = wa.Top; Width = wa.Width; Height = wa.Height;
        AllowDrop = true;
        Content = _root;

        _grid.Columns = s.Columns;
        _grid.IsFavorite = IsFavorite;
        _grid.Opened += i => { if (_pick is not null) Pick(i); else _viewer.Open(_shown, i); };
        _grid.IsSelected = p => _pick?.Any(x => string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase)) == true;
        _grid.ColumnsChanged += c => { _s.Columns = c; _saveQuietly(); };
        _grid.MonthChanged += m => _month.Text = m;
        _root.Children.Add(_grid);
        _albumsView.Content = _albums;
        _root.Children.Add(_albumsView);

        // Top: big title (iOS large title), the month you're in, and buttons.
        _heading = Ui.Text("Library", 34, Brushes.White, FontWeights.Bold);
        _heading.FontFamily = Theme.DisplayFont;
        _month = Ui.Text("", 15, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), FontWeights.SemiBold);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(_heading);
        titles.Children.Add(_month);
        _back = Btn(Glyph.ChevronLeft, "Back to albums", () => ShowAlbums(), 52);
        _back.Margin = new Thickness(0, 0, 14, 0);
        _back.Visibility = Visibility.Collapsed;
        var winButtons = _winButtons = new WindowButtons(this, ToggleFullScreen, () => _fullScreen, 46);
        winButtons.SetForeground(Brushes.White);
        var gear = Btn(Glyph.Settings, "Arctolite Photos settings", () => _ = ShowSettings(), 52);
        var add = Btn(Glyph.Add, "Add a folder to the library", () => _ = AddFolder(), 52);
        var compare = Btn("\uE745", "Compare two photos side by side", () => StartPick(null), 52);
        var topRow = new DockPanel();
        DockPanel.SetDock(_back, Dock.Left);
        topRow.Children.Add(_back);
        winButtons.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(winButtons, Dock.Right);
        topRow.Children.Add(winButtons);
        _topButtons.AddRange(new[] { gear, add, compare, _back });
        foreach (var b in new[] { gear, add, compare }) { b.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); topRow.Children.Add(b); }
        topRow.Background = Brushes.Transparent;
        WindowButtons.EnableDrag(topRow, this, () => !_fullScreen);
        topRow.Children.Add(titles);
        var top = _top = new Border
        {
            Child = topRow, Padding = new Thickness(28, 18, 22, 40), VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(Color.FromArgb(0xE0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90),
        };
        _root.Children.Add(top);

        // Bottom: the floating glass tab bar.
        _libraryTab = TabBtn("", "Library", () => ShowLibrary());
        _albumsTab = TabBtn("", "Albums", () => ShowAlbums());
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_libraryTab);
        tabs.Children.Add(_albumsTab);
        var tabBar = _tabBar = new Border
        {
            Child = tabs, Padding = new Thickness(8), CornerRadius = new CornerRadius(34), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 26), Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x24, 0x24, 0x28)), BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.5 },
        };
        _root.Children.Add(tabBar);

        // Choosing two photos to compare: a glass bar in place of the tabs.
        var pickText = _pickText = Ui.Text("Select two photos to compare", 16, Brushes.White, FontWeights.SemiBold);
        pickText.VerticalAlignment = VerticalAlignment.Center;
        pickText.Margin = new Thickness(18, 0, 16, 0);
        var pickCancel = new GlassButton(null, "Cancel") { MinHeight = 48 };
        pickCancel.Click += EndPick;
        var pickRow = new StackPanel { Orientation = Orientation.Horizontal };
        pickRow.Children.Add(pickText);
        pickRow.Children.Add(pickCancel);
        _pickBar = new Border
        {
            Child = pickRow, Padding = new Thickness(8), CornerRadius = new CornerRadius(32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 26), Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x24, 0x24, 0x28)), BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.5 }, Visibility = Visibility.Collapsed,
        };
        _root.Children.Add(_pickBar);

        _status = Ui.Text("", 18, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), wrap: true);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextAlignment = TextAlignment.Center;
        _status.Margin = new Thickness(40);
        _status.IsHitTestVisible = false;
        _root.Children.Add(_status);

        _viewer.IsFavorite = IsFavorite;
        _viewer.ToggleFavorite = ToggleFavorite;
        _viewer.PlayVideo = p => { if (VideoOpener is { } play) play(p); else FileOps.Open(p, out _); };
        _viewer.Toast = m => _toast.Show(m);
        _viewer.ShowMenu = (items, anchor) => { ShowMenu(items, anchor); return Task.CompletedTask; };
        _viewer.Confirm = (t, m) => _sheets.Confirm(t, m, "Delete", danger: true);
        _viewer.ConfirmAction = (t, m, ok) => _sheets.Confirm(t, m, ok);
        _viewer.SlideSeconds = s.SlideSeconds;
        _viewer.ViewMode = s.ViewMode;
        _viewer.ViewModeChanged += m => { _s.ViewMode = m; _saveQuietly(); };
        _viewer.CloseApp = Close;
        _viewer.CompareWith = first => { _viewer.Close(); StartPick(first); };
        var viewerButtons = _viewerButtons = new WindowButtons(this, ToggleFullScreen, () => _fullScreen, 46);
        viewerButtons.SetForeground(Brushes.White);
        _viewer.WindowControls = viewerButtons;
        _viewer.Closed += i => { _grid.RefreshBadges(); if (i >= 0 && i < _grid.Items.Count && ReferenceEquals(_grid.Items, _shown)) _grid.ScrollIntoView(i); };
        _viewer.Changed += () => { _dirty = true; };
        _viewer.FavoriteChanged += () => _grid.RefreshBadges();
        _viewer.IsVisibleChanged += (_, _) => { if (!_viewer.IsOpen && _dirty) { _dirty = false; Reload(keepView: true); } };
        _root.Children.Add(_viewer);
        _compare.LinkedChanged += on => { _s.CompareLinked = on; _saveQuietly(); };
        _compare.Closed += () => _grid.RefreshBadges();
        _root.Children.Add(_compare);

        _menuLayer.Children.Add(_menuCanvas);
        _menuLayer.MouseDown += (_, e) => { if (e.OriginalSource == _menuLayer || e.OriginalSource == _menuCanvas) CloseMenu(); };
        _root.Children.Add(_menuLayer);
        _root.Children.Add(_sheets);
        _root.Children.Add(_toast);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _menuLayer.Visibility == Visibility.Visible) { CloseMenu(); e.Handled = true; return; }
            if (e.Key == Key.F11) { ToggleFullScreen(); e.Handled = true; return; }
            if (_viewer.IsOpen || _sheets.IsOpen || _compare.IsOpen) return;
            if (e.Key == Key.Escape && _pick is not null) { EndPick(); e.Handled = true; return; }
            if ((e.Key == Key.System ? e.SystemKey : e.Key) == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) { Close(); e.Handled = true; }
            else if (e.Key == Key.Escape && _albumName is not null) { ShowAlbums(); e.Handled = true; }
        };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) OpenFile(f[0]); };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            if (ApplyIdentity is { } apply) apply(h); else AppIdentity.ApplyToWindow(h, AppId, "Arctolite Photos", "--photos");
            ApplyLook();
            // Full screen by default (covering the taskbar), unless the user left it last time.
            if (WindowButtons.StartsFullScreen("photos")) SetFullScreen(true, remember: false);
        };
        ApplyLook();
        SystemTheme.Hook();
        SystemTheme.Changed += ApplyLook;
        WindowButtons.KeepAboveTaskbarWhileActive(this, () => _fullScreen);
        Closed += (_, _) => { Open_.Remove(this); _scan?.Cancel(); _viewer.Shutdown(); SystemTheme.Changed -= ApplyLook; };
        Open_.Add(this);
        SelectTab(library: true);
        if (file is not null && System.IO.File.Exists(file)) Loaded += (_, _) => OpenFile(file);
        Reload(keepView: false);
    }

    bool _dirty;

    // ───────── look ─────────

    AppPalette _p = AppPalette.For(AppLook.Dark);
    WindowButtons? _winButtons, _viewerButtons;
    Border? _top;
    TextBlock? _pickText;
    readonly List<GlassButton> _topButtons = new();

    AppLook Look => Looks.FromNumber(_s.Look);

    /// <summary>Colours for the chosen look (the photo viewer stays black: photos look best on black).</summary>
    void ApplyLook()
    {
        _p = AppPalette.For(Look);
        SystemTheme.SetDarkFrame(this, !_p.IsLight);
        Background = Brushes.Black;
        _root.Background = _p.Background;
        _heading.Foreground = _p.Text;
        _month.Foreground = _p.SubText;
        _status.Foreground = _p.SubText;
        _winButtons?.SetForeground(_p.Text);
        foreach (var b in _topButtons) b.SetForeground(_p.Text);
        if (_pickText is not null) _pickText.Foreground = _p.Text;
        _tabBar.Background = _pickBar.Background = _p.Bar;
        // The top fades from the look's background so the title reads over photos scrolling under it.
        var c = _p.Background.Color;
        if (_top is not null) _top.Background = new LinearGradientBrush(Color.FromArgb(0xE0, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
        if (_albumsView.Visibility == Visibility.Visible && _albumName is null) ShowAlbums();
    }

    void SetLook(AppLook look)
    {
        _s.Look = (int)look;
        _saveQuietly();
        foreach (var w in Open_) w.ApplyLook();
    }

    // ───────── compare two photos ─────────

    /// <summary>Starts choosing two photos to compare (one may already be chosen, from the viewer's "Compare with…").</summary>
    void StartPick(PhotoItem? first)
    {
        if (_albumsView.Visibility == Visibility.Visible) ShowLibrary(scrollToEnd: false);
        _pick = new List<PhotoItem>();
        if (first is { IsVideo: false }) _pick.Add(first);
        _tabBar.Visibility = Visibility.Collapsed;
        _pickBar.Visibility = Visibility.Visible;
        UpdatePickText();
        _grid.RefreshBadges();
        if (first is not null) { int i = IndexIn(_grid.Items, first.Path); if (i >= 0) _grid.ScrollIntoView(i); }
    }

    void EndPick()
    {
        _pick = null;
        _pickBar.Visibility = Visibility.Collapsed;
        _tabBar.Visibility = Visibility.Visible;
        _grid.RefreshBadges();
    }

    void UpdatePickText()
    {
        var text = (TextBlock)((StackPanel)_pickBar.Child).Children[0];
        text.Text = _pick is { Count: 1 } ? "Now select a second photo" : "Select two photos to compare";
    }

    static int IndexIn(IReadOnlyList<PhotoItem> items, string path)
    {
        for (int i = 0; i < items.Count; i++) if (string.Equals(items[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    void Pick(int index)
    {
        if (_pick is null || index < 0 || index >= _grid.Items.Count) return;
        var item = _grid.Items[index];
        if (item.IsVideo) { _toast.Show("Videos can't be compared: choose photos"); return; }
        int at = _pick.FindIndex(p => string.Equals(p.Path, item.Path, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) _pick.RemoveAt(at); else _pick.Add(item);
        _grid.RefreshBadges();
        UpdatePickText();
        if (_pick.Count < 2) return;
        var (a, b) = (_pick[0], _pick[1]);
        EndPick();
        _compare.Open(a, b, _grid.Items, _s.CompareLinked);
    }

    static GlassButton Btn(string glyph, string name, Action act, double size = 56)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.36) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    static GlassButton TabBtn(string glyph, string name, Action act)
    {
        var b = new GlassButton(glyph, name, glyphSize: 20) { MinHeight = 58, MinWidth = 150, Padding = new Thickness(24, 0, 26, 0), CornerRadius = new CornerRadius(29), Margin = new Thickness(2, 0, 2, 0) };
        b.Click += act;
        return b;
    }

    void SelectTab(bool library)
    {
        _libraryTab.SetAccent(library);
        _albumsTab.SetAccent(!library);
    }

    // ───────── library, albums ─────────

    /// <summary>Scans the library folders again (after a delete, rotate, or a folder change).</summary>
    void Reload(bool keepView)
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        if (_all.Count == 0) _status.Text = "Finding your photos…";
        var roots = PhotoLibrary.Roots(_s.Folders);
        Task.Run(() => PhotoLibrary.Scan(roots, cts.Token), cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || t.Status != TaskStatus.RanToCompletion) return;
            _all = t.Result;
            _status.Text = _all.Count == 0 ? "No photos yet.\nTap + to add a folder, or put pictures in your Pictures folder." : "";
            if (_albumName is not null && keepView) OpenAlbum(_albumName, Album(_albumName), keepScroll: true);
            else if (_albumsView.Visibility == Visibility.Visible) ShowAlbums();
            else ShowLibrary(scrollToEnd: !keepView);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void ShowLibrary(bool scrollToEnd = true)
    {
        _albumName = null;
        SelectTab(library: true);
        _heading.Text = "Library";
        _back.Visibility = Visibility.Collapsed;
        _albumsView.Visibility = Visibility.Collapsed;
        _grid.Visibility = Visibility.Visible;
        _shown = _all;
        _grid.SetItems(_shown, scrollToEnd);
        _month.Text = _all.Count == 0 ? "" : $"{_all.Count(p => !p.IsVideo):N0} photos, {_all.Count(p => p.IsVideo):N0} videos";
    }

    List<PhotoItem> Album(string name) => name switch
    {
        "Favorites" => _all.Where(p => IsFavorite(p.Path)).ToList(),
        "Videos" => _all.Where(p => p.IsVideo).ToList(),
        "Screenshots" => _all.Where(p => p.Folder.Contains("Screenshot", StringComparison.OrdinalIgnoreCase)).ToList(),
        "Recents" => _all,
        _ => _all.Where(p => string.Equals(p.Folder, name, StringComparison.OrdinalIgnoreCase)).ToList(),
    };

    void ShowAlbums()
    {
        _albumName = null;
        SelectTab(library: false);
        _heading.Text = "Albums";
        _month.Text = "";
        _back.Visibility = Visibility.Collapsed;
        _grid.Visibility = Visibility.Collapsed;
        _albumsView.Visibility = Visibility.Visible;
        _albums.Children.Clear();
        void Card(string title, string key, List<PhotoItem> items, string? glyph = null)
        {
            if (items.Count == 0 && key is not "Favorites") return;
            var cover = new Border { Width = 220, Height = 220, CornerRadius = new CornerRadius(18), ClipToBounds = true, Background = _p.Card };
            if (items.Count > 0)
            {
                var latest = items[^1];
                var img = new Image { Stretch = Stretch.UniformToFill };
                cover.Child = img;
                if (PhotoGrid.Cached(latest.Path) is { } b) img.Source = b;
                else _ = PhotoLibrary.ThumbnailAsync(latest.Path, 440, () => true).ContinueWith(t => { if (t.Result is { } bmp) img.Source = bmp; }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            else cover.Child = new TextBlock { FontFamily = Theme.IconFont, Text = glyph ?? "", FontSize = 54, Foreground = _p.Text, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var name = Ui.Text(title, 16, _p.Text, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(2, 8, 0, 0);
            var count = Ui.Text(items.Count.ToString("N0", CultureInfo.CurrentCulture), 14, _p.SubText);
            count.Margin = new Thickness(2, 0, 0, 0);
            var sp = new StackPanel { Width = 220, Margin = new Thickness(0, 0, 22, 26), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            sp.Children.Add(cover);
            sp.Children.Add(name);
            sp.Children.Add(count);
            AutomationProperties.SetName(sp, $"{title}, {items.Count} items");
            Point down = default;
            double offset = 0;
            sp.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(this); offset = _albumsView.VerticalOffset; };
            sp.MouseLeftButtonUp += (_, e) => { if ((e.GetPosition(this) - down).Length < 12 && Math.Abs(_albumsView.VerticalOffset - offset) < 4) OpenAlbum(key, Album(key)); };
            _albums.Children.Add(sp);
        }
        Card("Recents", "Recents", _all);
        Card("Favorites", "Favorites", Album("Favorites"), "");
        Card("Videos", "Videos", Album("Videos"));
        Card("Screenshots", "Screenshots", Album("Screenshots"));
        foreach (var folder in _all.GroupBy(p => p.Folder, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Max(p => p.Date)))
            Card(System.IO.Path.GetFileName(folder.Key.TrimEnd('\\')), folder.Key, folder.ToList());
    }

    void OpenAlbum(string key, List<PhotoItem> items, bool keepScroll = false)
    {
        _albumName = key;
        SelectTab(library: false);
        _heading.Text = key.Contains('\\') ? System.IO.Path.GetFileName(key.TrimEnd('\\')) : key;
        _month.Text = $"{items.Count:N0} items";
        _back.Visibility = Visibility.Visible;
        _albumsView.Visibility = Visibility.Collapsed;
        _grid.Visibility = Visibility.Visible;
        _shown = items;
        _grid.SetItems(items, scrollToEnd: !keepScroll);
    }

    /// <summary>Opening one picture (from Arctolite Files or "Open with"): straight to the viewer, swiping through its folder.</summary>
    public void OpenFile(string file)
    {
        var folder = System.IO.Path.GetDirectoryName(file) ?? "";
        var items = PhotoLibrary.Folder(folder);
        int i = items.FindIndex(p => string.Equals(p.Path, file, StringComparison.OrdinalIgnoreCase));
        if (i < 0) { items.Insert(0, new PhotoItem { Path = file, Date = System.IO.File.GetLastWriteTime(file), IsVideo = PhotoLibrary.IsVideo(file) }); i = 0; }
        _shown = items;
        _viewer.Open(items, i);
    }

    // ───────── favourites ─────────

    HashSet<string>? _favSet;
    bool IsFavorite(string path) => (_favSet ??= new HashSet<string>(_s.Favorites, StringComparer.OrdinalIgnoreCase)).Contains(path);

    void ToggleFavorite(string path)
    {
        _favSet ??= new HashSet<string>(_s.Favorites, StringComparer.OrdinalIgnoreCase);
        if (_favSet.Remove(path)) _s.Favorites.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        else { _favSet.Add(path); _s.Favorites.Add(path); }
        _saveQuietly();
    }

    // ───────── folders and settings ─────────

    async Task AddFolder()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Add a folder to your photo library" };
        if (dlg.ShowDialog(this) != true) return;
        if (!_s.Folders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase)) { _s.Folders.Add(dlg.FolderName); _save(); }
        _toast.Show("Added " + System.IO.Path.GetFileName(dlg.FolderName.TrimEnd('\\')));
        Reload(keepView: false);
        await Task.CompletedTask;
    }

    async Task ShowSettings()
    {
        await _sheets.Show<bool?>(done =>
        {
            var page = new StackPanel();
            page.Children.Add(SheetHost.Header("Arctolite Photos", "Your Pictures folder is always in the library. Add more folders here (a camera card, an external drive…)."));
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                foreach (var f in _s.Folders.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var remove = new GlassButton(Glyph.Minus, "Remove", danger: true) { MinHeight = 44 };
                    var folder = f;
                    remove.Click += () => { _s.Folders.Remove(folder); _save(); Fill(); Reload(keepView: false); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    var t = Ui.Text(folder, 14, Theme.Text);
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    t.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(t);
                    list.Children.Add(row);
                }
                if (_s.Folders.Count == 0) list.Children.Add(Ui.Text("Only Pictures (and OneDrive's Pictures) for now.", 13, Theme.SubText));
            }
            Fill();
            page.Children.Add(list);
            var add = new GlassButton(Glyph.Add, "Add a folder…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            add.Click += () => { done(true); _ = AddFolder(); };
            page.Children.Add(add);
            var lookLabel = Ui.Text("Look", 15, Theme.Text, FontWeights.SemiBold);
            lookLabel.Margin = new Thickness(0, 18, 0, 6);
            page.Children.Add(lookLabel);
            var looks = new LookChooser(Look);
            looks.Chosen += SetLook;
            page.Children.Add(looks);
            var label = Ui.Text("Slideshow speed", 15, Theme.Text, FontWeights.SemiBold);
            label.Margin = new Thickness(0, 18, 0, 6);
            page.Children.Add(label);
            int[] secs = { 2, 4, 6, 10 };
            var chips = new ChoiceChips(new[] { "2 s", "4 s", "6 s", "10 s" }, Math.Max(0, Array.IndexOf(secs, _s.SlideSeconds)));
            chips.SelectionChanged += i => { _s.SlideSeconds = secs[i]; _viewer.SlideSeconds = secs[i]; _saveQuietly(); };
            page.Children.Add(chips);
            var defLabel = Ui.Text("Default photo viewer", 15, Theme.Text, FontWeights.SemiBold);
            defLabel.Margin = new Thickness(0, 18, 0, 4);
            page.Children.Add(defLabel);
            page.Children.Add(Ui.Text("Show Arctolite Photos in “Open with” for every picture type, then choose it as the default in Windows Settings (Windows asks you to confirm that there).", 12.5, Theme.SubText, wrap: true));
            var def = new GlassButton(Glyph.Picture, "Make Arctolite Photos the default…", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            def.Click += () =>
            {
                var (exe, args, icon) = Launcher;
                if (AppAssociations.Photos.Register(exe, args, icon)) { AppAssociations.Photos.OpenDefaultAppsSettings(); _toast.Show("Choose Arctolite Photos in Settings"); }
                else _toast.Show("Couldn't register the picture types");
            };
            page.Children.Add(def);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            page.Children.Add(SheetHost.Buttons(ok));
            return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 560);
    }

    // ───────── menus ─────────

    void ShowMenu(IReadOnlyList<(string glyph, string text, Action act)> items, FrameworkElement anchor)
    {
        CloseMenu();
        var stack = new StackPanel();
        foreach (var (glyph, text, act) in items)
        {
            var b = new GlassButton(glyph, text, glyphSize: 16) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 52, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            var a = act;
            b.Click += () => { CloseMenu(); a(); };
            stack.Children.Add(b);
        }
        var card = new Border
        {
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly },
            Width = 320, Padding = new Thickness(6), CornerRadius = new CornerRadius(22), Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x24, 0x24, 0x28)),
            BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1), MaxHeight = Math.Max(200, ActualHeight - 100),
        };
        _menuCanvas.Children.Add(card);
        _menuLayer.Visibility = Visibility.Visible;
        Canvas.SetLeft(card, Math.Max(8, _root.ActualWidth - 340));
        Canvas.SetTop(card, 84);
    }

    void CloseMenu() { _menuCanvas.Children.Clear(); _menuLayer.Visibility = Visibility.Collapsed; }
}
