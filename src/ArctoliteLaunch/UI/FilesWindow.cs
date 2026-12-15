using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Files: a touch-first file manager. Big tiles, tap to open, touch and hold to select, and a bar of large
/// buttons for copy, cut, paste, move, rename and delete. A second pane (like a two-panel file commander) is there
/// when you want it — it's offered after you copy or cut, or when you choose "Copy to…" — and stays out of the way
/// otherwise. Copy, move and delete use Windows' own engine, and the clipboard is shared with File Explorer.
/// </summary>
public sealed partial class FilesWindow : Window
{
    public const string AppId = "Arctolite.Files";
    /// <summary>Set by the standalone Arctolite Files exe: its own taskbar identity and window icon.</summary>
    public static Action<IntPtr>? ApplyIdentity { get; set; }
    public static ImageSource? WindowIcon { get; set; }
    /// <summary>Opens a video or song in Arctolite Player (set by Arctolite Launch and the Arctolite Player app). False = not handled.</summary>
    public static Func<string, bool>? MediaOpener { get; set; }
    /// <summary>Opens a picture in Arctolite Photos (set by Arctolite Launch and the Arctolite Photos app). False = not handled.</summary>
    public static Func<string, bool>? ImageOpener { get; set; }
    static readonly List<FilesWindow> Open_ = new();
    /// <summary>
    /// The standalone Arctolite Files app sets this: it switches the whole app light or dark for the chosen look. Inside
    /// Arctolite Launch (null), light or dark follows Arctolite Launch's own appearance.
    /// </summary>
    public static Action<FilesLook>? LookChanged { get; set; }

    /// <summary>
    /// The look actually shown: Light needs a light theme and Dark / OLED a dark one (inside Arctolite Launch the theme
    /// is Arctolite Launch's). "Match Windows" (Auto) is Light or Dark with the theme, which follows Windows then.
    /// </summary>
    internal static FilesLook Effective(FilesLook look) => look switch
    {
        FilesLook.Light when Theme.IsDark => FilesLook.Dark,
        FilesLook.Dark or FilesLook.Oled when !Theme.IsDark => FilesLook.Light,
        FilesLook.Light or FilesLook.Dark or FilesLook.Oled => look,
        _ => Theme.IsDark ? FilesLook.Dark : FilesLook.Light,
    };

    /// <summary>Menus are solid, so they're easy to read on any background.</summary>
    internal static Brush MenuBrush(FilesLook look) => new SolidColorBrush(Effective(look) switch
    {
        FilesLook.Light => Color.FromRgb(0xFF, 0xFF, 0xFF),
        FilesLook.Oled => Color.FromRgb(0x1C, 0x1C, 0x1E),
        _ => Color.FromRgb(0x2C, 0x2C, 0x2E),
    });

    /// <summary>Background, bars and menus for the chosen look (all solid).</summary>
    void ApplyLook()
    {
        var look = Effective(_s.Look);
        _root.Background = look switch
        {
            FilesLook.Oled => new SolidColorBrush(Colors.Black),
            FilesLook.Light => new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)),
            _ => new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
        };
        _actionBar.Background = _pasteBar.Background = MenuBrush(_s.Look);
        if (_src is not null) { int dark = Theme.IsDark ? 1 : 0; Native.DwmSetWindowAttribute(_src.Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)); }
    }

    bool _fullScreen;
    /// <summary>Full screen (the whole monitor, taskbar too), or a maximized window. Remembered for next time.</summary>
    void ToggleFullScreen() => SetFullScreen(!_fullScreen);

    void SetFullScreen(bool on, bool remember = true)
    {
        _fullScreen = on;
        if (on) { WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: false)); Topmost = IsActive || !IsVisible; }
        else { Topmost = false; WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: true)); }
        _winButtons.Refresh();
        if (remember) WindowButtons.RememberFullScreen("files", on);
    }

    /// <summary>Settles a new look: saves it, lets the app switch light/dark if it can, and redraws every window.</summary>
    void SetLook(FilesLook look)
    {
        _s.Look = look;
        _save();
        LookChanged?.Invoke(look);
        foreach (var w in Open_) w.ApplyLook();
        if (Effective(look) != look)
            Toast(look == FilesLook.Light ? $"Light needs dark text in {Brand.Name}: check Settings › Appearance and Invert text color." : $"Dark and OLED need light text in {Brand.Name}: check Settings › Appearance and Invert text color.");
    }

    /// <summary>Light, Dark, OLED black (a check on the one in effect), then "Match Windows".</summary>
    void ShowLookMenu()
    {
        var cur = Looks.FromFiles(_s.Look);
        var items = LookMenus.Items(Looks.FollowsWindows(cur) ? AppLook.Auto : Looks.FromFiles(Effective(_s.Look)), l => SetLook(Looks.ToFiles(l)))
            .Where(m => m.Text != "-").Select(m => (m.Glyph, m.Text, m.Action)).ToList();
        ShowMenu(new Point(ActualWidth - 330, 64), Looks.FollowsWindows(cur) ? "Appearance · " + Looks.MatchesWindows : "Appearance", items);
    }

    readonly FilesSettings _s;
    readonly Action _save;
    GlassButton? _sortBtn;
    readonly Grid _root = new();
    readonly Grid _body = new();
    readonly ColumnDefinition _sidebarCol = new() { Width = new GridLength(240) };
    readonly Grid _panesHost = new();
    // Room on each side for the current place's accent glow (the side bar's scroller would cut it off).
    readonly StackPanel _sidebar = new() { Margin = new Thickness(12, 8, 12, 10) };
    /// <summary>The sides (one, or two side by side), each with its own tabs.</summary>
    readonly List<FileTabs> _sides = new();
    /// <summary>The tab showing on each side.</summary>
    List<FilePane> _panes => _sides.Select(s => s.Current).ToList();
    /// <summary>Every tab on every side.</summary>
    IEnumerable<FilePane> AllPanes => _sides.SelectMany(s => s.Panes).ToList();
    readonly Border _actionBar, _pasteBar;
    readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal };
    readonly TextBlock _selCount = Ui.Text("", 15, Theme.Text, FontWeights.SemiBold);
    readonly TextBlock _pasteText = Ui.Text("", 15, Theme.Text);
    readonly GlassButton _pasteHere, _sideBySide, _viewBtn, _selectBtn, _dualBtn, _toolbarPaste, _undoBtn;
    readonly WindowButtons _winButtons;
    const string ListGlyph = "\uE8FD", ColumnsGlyph = "\uE89A", TagGlyph = "\uE8EC";
    readonly GlassTextBox _search;
    readonly TextBlock _title;
    readonly Grid _menuLayer = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
    readonly Canvas _menuCanvas = new();
    public readonly SheetHost Sheets = new();
    readonly QuickLook _quick;
    readonly ToastHost _toast = new();
    FilePane _active = null!;
    bool _sidebarForced;
    HwndSource? _src;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    const int WM_CLIPBOARDUPDATE = 0x031D;

    /// <summary>Opens a new Arctolite Files window at a folder (null or "" = This PC).</summary>
    public static FilesWindow OpenNew(FilesSettings s, Action save, string? path)
    {
        var w = new FilesWindow(s, save, path);
        w.Show();
        w.Activate();
        return w;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, byte> Handles = new();
    /// <summary>Safe from any thread.</summary>
    public static bool IsFilesWindow(IntPtr hwnd) => Handles.ContainsKey(hwnd);

    public static void CloseAll() { foreach (var w in Open_.ToList()) w.Close(); }
    public static int OpenCount => Open_.Count;

    /// <param name="path">The folder to open; null or "" = This PC, or the tabs from last time when that's on.</param>
    FilesWindow(FilesSettings s, Action save, string? path)
    {
        _s = s;
        SelectionGlow.Files = s.SelectionGlow;
        _save = save;
        Title = "Arctolite Files";
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        Background = Brushes.Transparent;
        MinWidth = 520; MinHeight = 420;
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(1280, wa.Width * 0.86);
        Height = Math.Min(820, wa.Height * 0.86);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // Full screen by default, like a tablet app (SourceInitialized; leaving it gives a maximized window).
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 64, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
        Stylus.SetIsPressAndHoldEnabled(this, false);
        FontFamily = Theme.UiFont;
        if ((WindowIcon ?? AppIcons.Window("Files")) is { } icon) Icon = icon;
        // The modern scroll bar for every view in the window: the side bar, each folder, list/tiles/columns, search results.
        ScrollBars.Apply(this);

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = _root;

        // ── toolbar (also the title bar) ──
        var bar = new DockPanel { Margin = new Thickness(10, 8, 8, 6), LastChildFill = true };
        GlassButton Tool(string glyph, string name, Action act, Dock dock = Dock.Right)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 17) { Width = 48, Height = 48, Margin = new Thickness(4, 0, 0, 0) };
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += act;
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            DockPanel.SetDock(b, dock);
            bar.Children.Add(b);
            return b;
        }
        var menuBtn = Tool("", "Show or hide the side bar", ToggleSidebar, Dock.Left);
        menuBtn.Margin = new Thickness(0, 0, 10, 0);
        _title = Ui.Text("Arctolite Files", 18, Theme.Text, FontWeights.SemiBold);
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.FontFamily = Theme.DisplayFont;
        DockPanel.SetDock(_title, Dock.Left);
        bar.Children.Add(_title);
        // Window buttons: full screen, minimize, maximize / restore, close (the same everywhere in Arctolite).
        _winButtons = new WindowButtons(this, ToggleFullScreen, () => _fullScreen, 42) { Margin = new Thickness(6, 0, 0, 0) };
        WindowChrome.SetIsHitTestVisibleInChrome(_winButtons, true);
        DockPanel.SetDock(_winButtons, Dock.Right);
        bar.Children.Add(_winButtons);
        var gap = new Border { Width = 12 };
        DockPanel.SetDock(gap, Dock.Right);
        bar.Children.Add(gap);
        Tool(Glyph.More, "More options", () => ShowMoreMenu());
        _dualBtn = Tool(Glyph.Layout, "Two panes side by side", ToggleDual);
        _sortBtn = Tool(Glyph.Sort, "Sort by", ShowSortMenu);
        _sortBtn.ToolTip = FileSortChoice.Describe(_s) + " (tap to change)";
        _viewBtn = Tool(Glyph.Grid, "Switch between tiles, list and columns", ToggleView);
        _selectBtn = Tool("", "Select items", () => { _active.SetSelectMode(!_active.SelectMode); UpdateBars(); });
        Tool("", "New folder", () => _ = NewFolder());
        _toolbarPaste = Tool("", "Paste", () => _ = Paste(_active));
        _undoBtn = Tool(Glyph.Undo, "Undo (Ctrl+Z)", () => _ = Undo());
        _undoBtn.Visibility = FileUndo.Next is null ? Visibility.Collapsed : Visibility.Visible;
        _search = new GlassTextBox("Search this folder", "", 15) { Width = 280, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(_search, true);
        DockPanel.SetDock(_search, Dock.Right);
        bar.Children.Add(_search);
        _search.Box.TextChanged += (_, _) => _active.SetFilter(_search.Text);
        _search.Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _search.Text.Trim().Length > 0) { e.Handled = true; _ = _active.SearchDeep(_search.Text); }
            if (e.Key == Key.Escape) { e.Handled = true; _search.Text = ""; _active.Focus(); }
        };
        bar.Children.Add(new Border()); // fills the middle (a place to drag the window)
        Grid.SetRow(bar, 0);
        _root.Children.Add(bar);

        // ── side bar + panes ──
        _body.ColumnDefinitions.Add(_sidebarCol);
        _body.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new ScrollViewer { Content = _sidebar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        _body.Children.Add(side);
        _panesHost.Margin = new Thickness(4, 4, 12, 8);
        Grid.SetColumn(_panesHost, 1);
        _body.Children.Add(_panesHost);
        Grid.SetRow(_body, 1);
        _root.Children.Add(_body);

        // ── bottom bars: paste bar and the selection actions ──
        var bottom = new StackPanel { Margin = new Thickness(12, 0, 12, 10) };
        _pasteHere = new GlassButton("", "Paste here", accent: true) { MinHeight = 50 };
        _pasteHere.Click += () => _ = Paste(_active);
        _sideBySide = new GlassButton(Glyph.Layout, "Side by side") { MinHeight = 50, Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetHelpText(_sideBySide, "Open a second pane to pick where the files go");
        _sideBySide.Click += () => { if (_panes.Count < 2) OpenSecondPane(); };
        var pasteClose = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 13) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(pasteClose, "Hide");
        pasteClose.Click += () => { _pasteDismissed = _clipKey; UpdatePasteBar(); };
        var pasteRow = new DockPanel();
        var clipIcon = Ui.Icon("", 20);
        clipIcon.Margin = new Thickness(4, 0, 12, 0);
        DockPanel.SetDock(clipIcon, Dock.Left);
        pasteRow.Children.Add(clipIcon);
        var pasteBtns = new StackPanel { Orientation = Orientation.Horizontal };
        pasteBtns.Children.Add(_pasteHere);
        pasteBtns.Children.Add(_sideBySide);
        pasteBtns.Children.Add(pasteClose);
        DockPanel.SetDock(pasteBtns, Dock.Right);
        pasteRow.Children.Add(pasteBtns);
        _pasteText.VerticalAlignment = VerticalAlignment.Center;
        _pasteText.TextTrimming = TextTrimming.CharacterEllipsis;
        pasteRow.Children.Add(_pasteText);
        _pasteBar = Bar(pasteRow);
        _pasteBar.Margin = new Thickness(0, 0, 0, 8);
        bottom.Children.Add(_pasteBar);

        var actRow = new DockPanel();
        _selCount.VerticalAlignment = VerticalAlignment.Center;
        _selCount.Margin = new Thickness(6, 0, 14, 0);
        DockPanel.SetDock(_selCount, Dock.Left);
        actRow.Children.Add(_selCount);
        actRow.Children.Add(HorizontalScroll.Enable(new ScrollViewer { Content = _actions, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly }));
        _actionBar = Bar(actRow);
        bottom.Children.Add(_actionBar);
        Grid.SetRow(bottom, 2);
        _root.Children.Add(bottom);

        // ── overlays ──
        _menuLayer.Children.Add(_menuCanvas);
        _menuLayer.MouseDown += (_, e) => { if (e.OriginalSource == _menuLayer || e.OriginalSource == _menuCanvas) CloseMenu(); };
        _quick = new QuickLook(dir => _active.StepSelection(dir), item => _active.Open(item), () => MenuBrush(_s.Look));
        _quick.Closed += () => _active.Focus();
        _quick.Materialize = item => _active.MaterializeAsync(item);
        foreach (var o in new UIElement[] { _quick, _menuLayer, Sheets, _toast }) { Grid.SetRowSpan(o, 3); _root.Children.Add(o); }

        FileTags.UseStreams = _s.TagsInStreams;
        bool restore = string.IsNullOrEmpty(path) && Open_.Count == 0 && _s.RestoreTabs && _s.SavedTabs.Count > 0;
        if (restore)
        {
            foreach (var group in _s.SavedTabs.GroupBy(t => t.Pane).OrderBy(g => g.Key).Take(2))
            {
                var tabs = group.ToList();
                AddSide(tabs.Select(t => (t.Path, t.View)).ToList(), Math.Max(0, tabs.FindIndex(t => t.Active)));
            }
            SetActive(_sides[0].Current);
        }
        else _active = AddSide(new[] { (path ?? FilePane.HomePath, _s.View) }).Current;
        Open_.Add(this);
        BuildSidebar();
        _ = RefreshDrives();
        ApplyLayout();
        UpdateBars();

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Handles[h] = 0;
            _src = HwndSource.FromHwnd(h);
            _src?.AddHook(WndProc);
            ApplyGlass(h);
            // Windows would draw its own minimize / maximize / close over ours: without a system menu it doesn't.
            const int GWL_STYLE = -16, WS_SYSMENU = 0x00080000;
            var style = (long)Native.GetWindowLongPtr(h, GWL_STYLE);
            Native.SetWindowLongPtr(h, GWL_STYLE, new IntPtr(style & ~WS_SYSMENU));
            if (ApplyIdentity is { } apply) apply(h); else AppIdentity.ApplyToWindow(h, AppId, "Arctolite Files", "--files");
            if (WindowButtons.StartsFullScreen("files")) SetFullScreen(true, remember: false);
            else WindowButtons.Place(this, WindowButtons.ScreenRect(this, work: true));
            try { AddClipboardFormatListener(h); } catch { }
        };
        Activated += (_, _) => { UpdatePasteBar(); _ = RefreshDrives(); };
        Deactivated += (_, _) => SaveTabs();
        Closing += (_, _) => SaveTabs();
        FileUndo.Changed += UpdateUndoButton;
        Closed += (_, _) => { FileUndo.Changed -= UpdateUndoButton; FileTags.Save(); };
        StateChanged += (_, _) => ApplyStateChrome();
        Loaded += (_, _) => ApplyStateChrome();
        WindowButtons.KeepAboveTaskbarWhileActive(this, () => _fullScreen);
        Theme.Changed += ApplyLook;
        Closed += (_, _) => Theme.Changed -= ApplyLook;
        SizeChanged += (_, _) => ApplyLayout();
        PreviewKeyDown += OnKey;
        Closed += (_, _) =>
        {
            Open_.Remove(this);
            Handles.TryRemove(new WindowInteropHelper(this).Handle, out _);
            try { RemoveClipboardFormatListener(new WindowInteropHelper(this).Handle); } catch { }
            _src?.RemoveHook(WndProc);
        };
    }

    /// <summary>A maximized borderless window reaches past the screen edge by its resize border: pull the content in.</summary>
    void ApplyStateChrome()
    {
        var t = SystemParameters.WindowResizeBorderThickness;
        _root.Margin = WindowState == WindowState.Maximized ? new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4) : new Thickness(0);
    }

    static Border Bar(UIElement content) => new()
    {
        Child = content, CornerRadius = new CornerRadius(22), Padding = new Thickness(10, 8, 8, 8), Visibility = Visibility.Collapsed,
        Background = Theme.GlassStrong, BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
    };

    void ApplyGlass(IntPtr h)
    {
        if (_src?.CompositionTarget is not null) _src.CompositionTarget.BackgroundColor = Colors.Transparent;
        int round = 2;
        Native.DwmSetWindowAttribute(h, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        ApplyLook(); // the background and dark mode
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) Dispatcher.BeginInvoke(UpdatePasteBar, DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    void Toast(string text) => _toast.Show(text);

    /// <summary>A toast with an Undo button (when there's something to undo).</summary>
    void ToastUndo(string text, bool undoable)
    {
        if (undoable) _toast.Show(text, "Undo", () => _ = Undo()); else _toast.Show(text);
    }

    void UpdateUndoButton()
    {
        var next = FileUndo.Next;
        _undoBtn.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        _undoBtn.ToolTip = next is null ? "Undo" : $"Undo: {next.Label} (Ctrl+Z)";
        AutomationProperties.SetName(_undoBtn, next is null ? "Undo" : "Undo: " + next.Label);
    }

    /// <summary>Ctrl+Z: puts back the last move, rename or delete done in Arctolite Files.</summary>
    async Task Undo()
    {
        if (FileUndo.Next is null) { Toast("There's nothing to undo."); return; }
        var msg = await FileUndo.UndoAsync();
        Toast(msg);
        foreach (var p in AllPanes) _ = p.Reload(keepScroll: true);
    }
    IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    // ───────── panes ─────────

    /// <summary>Makes a folder view (one tab) and hooks it up to the window.</summary>
    FilePane MakePane(string path)
    {
        var p = new FilePane(_s, Toast, closable: _sides.Count > 1) { Owner = () => Hwnd };
        p.Activated += () => SetActive(p);
        p.SelectionChanged += () => { if (p == _active) UpdateBars(); };
        p.Navigated += () =>
        {
            if (p == _active)
            {
                if (_search.Text.Length > 0 && !p.IsSearch) _search.Text = "";
                UpdateTitle();
            }
            BuildSidebarHighlight();
        };
        p.ContextRequested += (item, pt) => ShowContextMenu(p, item, p.TranslatePoint(pt, _root));
        p.CloseRequested += () => { if (SideOf(p) is { } side) CloseSide(side); };
        p.Changed += () => { foreach (var other in AllPanes) if (other != p) _ = other.Reload(keepScroll: true); };
        p.OpenInNewTab += folder => { if (SideOf(p) is { } side) side.Add(folder, select: false); };
        if (!p.Navigate(path, history: false)) p.Navigate(FilePane.HomePath, history: false);
        return p;
    }

    FileTabs? SideOf(FilePane p) => _sides.FirstOrDefault(s => s.Panes.Contains(p));
    FileTabs ActiveSide => SideOf(_active) ?? _sides[0];

    /// <summary>Adds a side with tabs at the given folders (the first one shown unless <paramref name="show"/> says otherwise).</summary>
    FileTabs AddSide(IReadOnlyList<(string path, FilesView view)> tabs, int show = 0)
    {
        var side = new FileTabs(MakePane);
        side.CurrentChanged += () => SetActive(side.Current);
        side.Emptied += () => { if (_sides.Count > 1) CloseSide(side); };
        side.TabsChanged += UpdateClosable;
        side.TabMenuRequested += (pane, pt) => ShowTabMenu(side, pane, side.TranslatePoint(pt, _root));
        side.TabClosed += (path, view) =>
        {
            _closedTabs.Add((path, view));
            if (_closedTabs.Count > 20) _closedTabs.RemoveAt(0);
        };
        _sides.Add(side);
        _panesHost.Children.Add(side);
        var made = new List<FilePane>();
        foreach (var (path, view) in tabs.Count > 0 ? tabs : new[] { (FilePane.HomePath, _s.View) })
        {
            var pane = side.Add(path, select: made.Count == 0);
            if (pane.View != view) { pane.View = view; _ = pane.Reload(keepScroll: false); }
            made.Add(pane);
        }
        side.Select(made[Math.Clamp(show, 0, made.Count - 1)]);
        UpdateClosable();
        return side;
    }

    /// <summary>The × on a pane's header (two sides), and on the last tab (only when another side is open).</summary>
    void UpdateClosable()
    {
        foreach (var side in _sides)
        {
            side.AllowCloseLast = _sides.Count > 1;
            side.Paint();
            foreach (var p in side.Panes) p.SetClosable(_sides.Count > 1);
        }
    }

    void SetActive(FilePane p)
    {
        if (_active == p) return;
        var old = _active;
        _active = p;
        old?.SetFilter("");
        foreach (var x in _panes) x.SetActive(x == p, _sides.Count > 1);
        _search.Text = "";
        UpdateTitle();
        UpdateBars();
        BuildSidebarHighlight();
    }

    FilePane? Other => _sides.Count > 1 ? _sides.First(s => s != ActiveSide).Current : null;

    /// <summary>The second pane — opened on request, never by default.</summary>
    FilePane OpenSecondPane(string? at = null)
    {
        if (_sides.Count > 1) return Other!;
        var side = AddSide(new[] { (at ?? _active.Path, _active.View) });
        ApplyLayout();
        foreach (var x in _panes) x.SetActive(x == _active, true);
        UpdateBars();
        return side.Current;
    }

    void CloseSide(FileTabs side)
    {
        if (_sides.Count < 2) return;
        foreach (var p in side.Panes) p.HidePickBar();
        _sides.Remove(side);
        _panesHost.Children.Remove(side);
        _active = _sides[0].Current;
        UpdateClosable();
        _active.SetActive(true, false);
        ApplyLayout();
        UpdateTitle();
        UpdateBars();
        BuildSidebarHighlight();
    }

    void ToggleDual()
    {
        if (_sides.Count > 1) CloseSide(_sides[1]);
        else SetActive(OpenSecondPane());
    }

    /// <summary>Two sides sit side by side, or one above the other on a narrow (portrait) window.</summary>
    void ApplyLayout()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        bool narrow = w < 760;
        _sidebarCol.Width = new GridLength(_s.ShowSidebar && !narrow || _sidebarForced ? 240 : 0);
        _title.Visibility = w < 1000 ? Visibility.Collapsed : Visibility.Visible;
        _search.Width = w < 900 ? 170 : 280;
        _panesHost.ColumnDefinitions.Clear();
        _panesHost.RowDefinitions.Clear();
        bool stacked = _sides.Count > 1 && w - _sidebarCol.Width.Value < 900;
        for (int i = 0; i < _sides.Count; i++)
        {
            if (stacked) _panesHost.RowDefinitions.Add(new RowDefinition());
            else _panesHost.ColumnDefinitions.Add(new ColumnDefinition());
            var p = _sides[i];
            Grid.SetColumn(p, stacked ? 0 : i);
            Grid.SetRow(p, stacked ? i : 0);
            p.Margin = i == 0 ? new Thickness(0) : stacked ? new Thickness(0, 10, 0, 0) : new Thickness(10, 0, 0, 0);
        }
        _dualBtn.SetAccent(_sides.Count > 1);
    }

    // ───────── tabs ─────────

    void NewTab(string? path = null)
    {
        var side = ActiveSide;
        side.Add(path ?? _active.Path);
    }

    void CloseTab()
    {
        var side = ActiveSide;
        if (side.Count > 1) side.Close(_active);
        else if (_sides.Count > 1) CloseSide(side);
        else Close(); // the last tab: close the window, like a browser
    }

    /// <summary>Recently closed tabs (newest last), for Ctrl+Shift+T.</summary>
    readonly List<(string path, FilesView view)> _closedTabs = new();

    void ReopenClosedTab()
    {
        while (_closedTabs.Count > 0)
        {
            var (path, view) = _closedTabs[^1];
            _closedTabs.RemoveAt(_closedTabs.Count - 1);
            if (path.Length > 0 && !Directory.Exists(path)) continue;
            var pane = ActiveSide.Add(path);
            if (pane.View != view) { pane.View = view; _ = pane.Reload(keepScroll: false); UpdateBars(); }
            return;
        }
        Toast("There's no closed tab to reopen.");
    }

    void ShowTabMenu(FileTabs side, FilePane pane, Point at)
    {
        var items = new List<(string glyph, string text, Action? act)>
        {
            (Glyph.Add, "New tab", () => side.Add(pane.Path)),
            (Glyph.Copy, "Duplicate tab", () => side.Duplicate(pane)),
        };
        int idx = side.IndexOf(pane);
        if (idx > 0) items.Add((Glyph.Back, "Move tab left", () => side.Move(pane, -1)));
        if (idx >= 0 && idx < side.Count - 1) items.Add((Glyph.Forward, "Move tab right", () => side.Move(pane, 1)));
        if (_closedTabs.Count > 0) items.Add((Glyph.History, "Reopen closed tab", ReopenClosedTab));
        if (_sides.Count > 1 && !pane.IsSearch)
        {
            var other = _sides.First(s => s != side);
            items.Add(("", "Open on the other side", () => other.Add(pane.Path)));
        }
        if (side.Count > 1) items.Add(("", "Close other tabs", () => side.CloseOthers(pane)));
        if (side.Count > 1 || _sides.Count > 1) items.Add((Glyph.Close, "Close tab", () => { if (side.Count > 1) side.Close(pane); else CloseSide(side); }));
        ShowMenu(at, pane.DisplayName, items);
    }

    /// <summary>Snapshot of every side's tabs for "restore tabs next time".</summary>
    List<FilesSavedTab> TabSnapshot()
    {
        var list = new List<FilesSavedTab>();
        for (int i = 0; i < _sides.Count; i++)
        {
            var side = _sides[i];
            foreach (var p in side.Panes)
                list.Add(new FilesSavedTab { Pane = i, Path = p.IsHome ? "" : p.Path, View = p.View, Active = p == side.Current });
        }
        return list;
    }

    string _savedKey = "";

    void SaveTabs()
    {
        if (!_s.RestoreTabs || _sides.Count == 0) return;
        var snap = TabSnapshot();
        var key = string.Join("|", snap.Select(t => $"{t.Pane}:{t.Path}:{t.View}:{t.Active}"));
        if (key == _savedKey) return;
        _savedKey = key;
        _s.SavedTabs = snap;
        _save();
    }

    /// <summary>Space or the Preview button: Quick Look at the selected item (the first one when nothing is selected).</summary>
    void ShowQuickLook()
    {
        var item = _active.SelectedItems.FirstOrDefault() ?? _active.StepSelection(1);
        if (item is null) { Toast("Select a file to preview."); return; }
        _quick.Show(item);
    }

    void ToggleSidebar()
    {
        double w = ActualWidth;
        if (w < 760) _sidebarForced = !_sidebarForced;
        else { _s.ShowSidebar = !_s.ShowSidebar; _sidebarForced = false; _save(); }
        ApplyLayout();
    }

    void UpdateTitle() => Title = "Arctolite Files — " + _active.DisplayName;

    // ───────── side bar ─────────

    readonly List<(GlassButton b, string path)> _sideButtons = new();
    List<(string glyph, string label, string root)> _drives = new();
    string _drivesKey = "";

    /// <summary>Drive details can be slow (a sleeping network drive), so they're read in the background.</summary>
    async Task RefreshDrives()
    {
        var (drives, clouds) = await Task.Run(() =>
        {
            var list = new List<(string glyph, string label, string root)>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady) continue;
                        var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? (d.DriveType == DriveType.Removable ? "USB drive" : d.DriveType == DriveType.Network ? "Network drive" : "Local Disk") : d.VolumeLabel;
                        list.Add((d.DriveType == DriveType.Removable ? "\uE88E" : d.DriveType == DriveType.Network ? Glyph.Network : "\uEDA2", $"{label} ({d.Name.TrimEnd('\\')})", d.RootDirectory.FullName));
                    }
                    catch { }
                }
            }
            catch { }
            List<Arctolite.Core.Files.CloudFolder> cloud;
            try { cloud = CloudSync.Detect(); } catch { cloud = new(); }
            return (list, cloud);
        });
        var key = string.Join("|", drives.Select(d => d.label)) + "#" + string.Join("|", clouds.Select(c => c.Name + "=" + c.Path));
        if (key == _drivesKey) return;
        _drivesKey = key;
        _drives = drives;
        bool cloudsChanged = !clouds.SequenceEqual(FilePane.Clouds);
        FilePane.Clouds = clouds;
        BuildSidebar();
        if (cloudsChanged) foreach (var p in AllPanes) if (Arctolite.Core.Files.CloudFolders.RootOf(p.Path, clouds) is not null) _ = p.Reload(keepScroll: true);
    }

    void BuildSidebar()
    {
        _sidebar.Children.Clear();
        _sideButtons.Clear();
        void Head(string t)
        {
            var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold);
            l.Margin = new Thickness(8, 12, 0, 6);
            _sidebar.Children.Add(l);
        }
        GlassButton Entry(string glyph, string text, string? path, Action? act = null)
        {
            var b = new GlowGlassButton(glyph, text, glyphSize: 16) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 48, Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            b.Click += () => { if (act is not null) act(); else if (path is not null) _active.Navigate(path); };
            if (path is { Length: > 0 })
            {
                b.AllowDrop = true;
                b.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? ((e.KeyStates & DragDropKeyStates.ControlKey) != 0 ? DragDropEffects.Copy : DragDropEffects.Move) : DragDropEffects.None; e.Handled = true; };
                b.Drop += async (_, e) =>
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
                    bool move = (e.KeyStates & DragDropKeyStates.ControlKey) == 0 && ((e.KeyStates & DragDropKeyStates.ShiftKey) != 0 || FileOps.DefaultIsMove(files, path));
                    e.Effects = move ? DragDropEffects.None : DragDropEffects.Copy;
                    await Transfer(files, path, move);
                };
            }
            if (path is not null) _sideButtons.Add((b, path));
            _sidebar.Children.Add(b);
            return b;
        }
        Entry(Glyph.Monitor, "This PC", FilePane.HomePath);
        Head("Places");
        foreach (var p in ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
            Entry(p.Key switch { "desktop" => "", "documents" => Glyph.Document, "downloads" => Glyph.Download, "pictures" => Glyph.Picture, "music" => "", "videos" => "", "onedrive" => "", _ => Glyph.Folder }, p.Name, p.Target);
        if (FilePane.Clouds.Count > 0) Head("Cloud");
        foreach (var c in FilePane.Clouds) Entry("\uE753", c.Name, c.Path);
        if (_drives.Count > 0) Head("Drives");
        foreach (var (glyph, label, root) in _drives) Entry(glyph, label, root);
        Head("Tags");
        for (int t = 0; t < FileTags.ColorHex.Length; t++)
        {
            int tag = t;
            var b = Entry(" ", TagName(tag), null, () => _ = ShowTagged(tag));
            b.SetIcon(new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Fill = FileTags.Brush(tag), Margin = new Thickness(5, 0, 5, 0) });
            AutomationProperties.SetName(b, TagName(tag) + " tag");
        }
        AddSmartFoldersToSidebar((glyph, text, act) => Entry(glyph, text, null, act), Head);
        Head("More");
        Entry(Glyph.Delete, "Recycle Bin", null, () => ExplorerLocations.Open("shell:RecycleBinFolder", out _));
        Entry(Glyph.Folder, "Open in File Explorer", null, () => ExplorerLocations.Open(_active.IsHome ? "shell:MyComputerFolder" : _active.Path, out _));
        BuildSidebarHighlight();
    }

    void BuildSidebarHighlight()
    {
        foreach (var (b, path) in _sideButtons)
        {
            bool on = !_active.IsSearch && string.Equals(path.TrimEnd('\\'), _active.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            b.Background = on ? Theme.AccentSoft : Brushes.Transparent;
            if (b is GlowGlassButton g) g.Glowing = on; // the accent glow (Options › Glow on selection)
        }
    }

    // ───────── bottom bars ─────────

    void UpdateBars()
    {
        var sel = _active.Selected;
        bool show = sel.Count > 0 || _active.SelectMode;
        _selectBtn.SetAccent(_active.SelectMode);
        // The button shows what a tap switches to: tiles → list → columns → tiles.
        _viewBtn.GlyphText = _active.View switch { FilesView.Tiles => ListGlyph, FilesView.List => ColumnsGlyph, _ => Glyph.Grid };
        foreach (var x in _panes) x.SetActive(x == _active, _panes.Count > 1);
        _actionBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        _selCount.Text = sel.Count == 0 ? "Tap items to select" : $"{sel.Count} selected";
        _actions.Children.Clear();
        GlassButton A(string glyph, string text, Action act, bool accent = false, bool danger = false)
        {
            var b = new GlassButton(glyph, text, accent: accent, danger: danger, glyphSize: 16) { MinHeight = 52, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += act;
            _actions.Children.Add(b);
            return b;
        }
        A("\uE8B3", "Select all", () => _active.SelectAll());
        A(Glyph.Close, "Done", () => _active.ClearSelection());
        if (_active.IsArchive)
        {
            // Inside an archive: look, open, and take things out.
            if (sel.Count > 0)
            {
                A(Glyph.Open, "Open", () => _active.OpenSelected());
                A(Glyph.View, "Preview", ShowQuickLook);
                A(Glyph.Download, $"Extract {FilePane.Count(sel.Count)}…", () => _ = ExtractFromPane(all: false), accent: true);
            }
            A(Glyph.Download, "Extract all…", () => _ = ExtractFromPane(all: true));
            return;
        }
        if (sel.Count == 0) return;
        A(Glyph.Open, "Open", () => _active.OpenSelected());
        A(Glyph.View, "Preview", ShowQuickLook);
        A(Glyph.Copy, "Copy", () => CopyToClipboard(cut: false));
        A("", "Cut", () => CopyToClipboard(cut: true));
        if (Other is { } other)
        {
            string arrow = _panes.IndexOf(other) > _panes.IndexOf(_active) ? "" : "";
            A(arrow, "Copy to other side", () => _ = SendToOther(move: false));
            A(arrow, "Move to other side", () => _ = SendToOther(move: true));
        }
        A("", "Copy to…", () => _ = CopyOrMoveTo(move: false));
        A("", "Move to…", () => _ = CopyOrMoveTo(move: true));
        if (sel.Count == 1) A(Glyph.Rename, "Rename", () => _ = Rename());
        else A(Glyph.Rename, "Rename all…", () => _ = BatchRenameSelected());
        A(TagGlyph, "Tags", () => _ = TagSelected());
        if (_active.Cloud is { SupportsPin: true })
        {
            A("\uEC61", "Always keep on this device", () => _ = SetCloudPin(keep: true));
            A("\uE753", "Free up space", () => _ = SetCloudPin(keep: false));
        }
        A(Glyph.Delete, "Delete", () => _ = Delete());
        A(Glyph.More, "More", () =>
        {
            var items = _active.SelectedItems;
            if (items.Count > 0) ShowContextMenu(_active, items[0], new Point(ActualWidth - 320, ActualHeight - 120));
        });
    }

    string? _clipKey, _pasteDismissed;
    bool _clipChecked;

    int _pasteGen;

    /// <summary>Reads the clipboard on the UI thread (it must), but checks the files exist in the background (a sleeping network drive can take seconds).</summary>
    async void UpdatePasteBar()
    {
        int gen = ++_pasteGen;
        var (raw, cut) = FileOps.GetClipboardRaw();
        var files = raw.Count == 0 ? raw : await Task.Run(() => raw.Where(f => { try { return File.Exists(f) || Directory.Exists(f); } catch { return false; } }).ToList());
        if (gen != _pasteGen) return;
        _clipKey = files.Count == 0 ? null : (cut ? "x|" : "c|") + string.Join("|", files);
        // Whatever was on the clipboard before Arctolite Files opened isn't announced (the Paste button still has it).
        if (!_clipChecked) { _clipChecked = true; _pasteDismissed = _clipKey; }
        _toolbarPaste.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool show = files.Count > 0 && _clipKey != _pasteDismissed;
        _pasteBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var from = Path.GetFileName(Path.GetDirectoryName(files[0].TrimEnd('\\'))?.TrimEnd('\\') ?? "");
        _pasteText.Text = $"{FilePane.Count(files.Count)} {(cut ? "cut" : "copied")}{(from.Length > 0 ? " from " + from : "")} — open a folder and paste{(cut ? " to move them" : "")}";
        _pasteHere.Text = cut ? "Move here" : "Paste here";
        _sideBySide.Visibility = _panes.Count < 2 && _s.OfferSideBySide ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────── commands ─────────

    void CopyToClipboard(bool cut)
    {
        if (ReadOnlyHere()) return;
        var sel = _active.Selected;
        if (sel.Count == 0) return;
        if (!FileOps.SetClipboard(sel, cut)) { Toast("Couldn't use the clipboard right now. Try again."); return; }
        _clipChecked = true; // this copy is yours: always announced
        _pasteDismissed = null;
        _active.ClearSelection();
        UpdatePasteBar();
        // The second pane is offered here, not forced: tap "Side by side" in the paste bar to get it.
        if (_panes.Count < 2 && _s.OfferSideBySide)
        {
            if (_sideBySide.RenderTransform is ScaleTransform st)
            {
                Anim.To(st, ScaleTransform.ScaleXProperty, 1, 520, Anim.Spring, from: 1.18);
                Anim.To(st, ScaleTransform.ScaleYProperty, 1, 520, Anim.Spring, from: 1.18);
            }
            Toast($"{(cut ? "Cut" : "Copied")} {FilePane.Count(sel.Count)}. Open where they should go and tap {(cut ? "Move here" : "Paste here")} — or tap Side by side.");
        }
        else Toast($"{(cut ? "Cut" : "Copied")} {FilePane.Count(sel.Count)}.");
    }

    async Task Paste(FilePane pane)
    {
        var (files, cut) = FileOps.GetClipboard();
        if (files.Count == 0) { Toast("There's nothing to paste."); return; }
        if (pane.IsHome || pane.IsSearch) { Toast("Open a folder first, then paste."); return; }
        if (pane.IsArchive) { Toast("Things can't be pasted into an archive. Open a folder first."); return; }
        bool ok = await Transfer(files, pane.Path, cut);
        if (ok && cut) { FileOps.ClearClipboard(); UpdatePasteBar(); } // moved: there's nothing left to paste
    }

    async Task<bool> Transfer(IReadOnlyList<string> files, string dest, bool move)
    {
        var started = DateTime.UtcNow;
        bool ok = move ? await FileOps.MoveAsync(files, dest, Hwnd) : await FileOps.CopyAsync(files, dest, Hwnd);
        var moved = FileOps.AfterTransfer(files, dest, move);
        var name = Path.GetFileName(dest.TrimEnd('\\'));
        // A long copy finished while you were elsewhere: a notification (tap opens the folder).
        if (ok && !IsActive && DateTime.UtcNow - started > TimeSpan.FromSeconds(8))
            Arctolite.UI.Notifications.AppAlerts.Finished("files", move ? "Move finished" : "Copy finished",
                $"{FilePane.Count(files.Count)} to {(name.Length > 0 ? name : dest)}", "", dest);
        if (ok) ToastUndo($"{(move ? "Moved" : "Copied")} {FilePane.Count(files.Count)} to {(name.Length > 0 ? name : dest)}", move && moved.Count > 0);
        foreach (var p in AllPanes) { if (p.Selected.Count > 0 && move) p.ClearSelection(); _ = p.Reload(keepScroll: true); }
        return ok;
    }

    async Task SendToOther(bool move)
    {
        var other = Other;
        var sel = _active.Selected;
        if (other is null || sel.Count == 0) return;
        if (other.IsHome || other.IsSearch) { Toast("Open a folder on the other side first."); return; }
        if (move) _active.ClearSelection();
        await Transfer(sel, other.Path, move);
    }

    async Task CopyOrMoveTo(bool move)
    {
        var sel = _active.Selected;
        if (sel.Count == 0) return;
        string verb = move ? "Move" : "Copy";
        var options = new List<(string glyph, string text)>();
        var targets = new List<Func<Task>>();
        var other = Other;
        if (other is not null && !other.IsHome && !other.IsSearch)
        {
            options.Add(("", "The other side: " + other.DisplayName));
            targets.Add(() => SendToOther(move));
        }
        options.Add((Glyph.Layout, other is null ? "Pick a folder side by side (two panes)" : "Pick a folder on the other side"));
        targets.Add(() =>
        {
            var target = OpenSecondPane();
            var items = sel.ToList();
            target.ShowPickBar($"{verb} {FilePane.Count(items.Count)} here", async dest =>
            {
                if (move) _active.ClearSelection();
                await Transfer(items, dest, move);
            });
            Toast($"Open the folder you want on the {(_panes.IndexOf(target) == 1 ? "other side" : "left")}, then tap “{verb} {FilePane.Count(items.Count)} here”.");
            return Task.CompletedTask;
        });
        foreach (var p in ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
        {
            var t = p.Target;
            options.Add((Glyph.Folder, p.Name));
            targets.Add(() => Transfer(sel, t, move));
        }
        options.Add((Glyph.FolderOpen, "Choose another folder…"));
        targets.Add(async () =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = $"{verb} {FilePane.Count(sel.Count)} to…" };
            if (dlg.ShowDialog(this) == true) await Transfer(sel, dlg.FolderName, move);
        });
        int i = await Sheets.Pick($"{verb} {FilePane.Count(sel.Count)} to…", options);
        if (i >= 0) await targets[i]();
    }

    async Task Rename()
    {
        if (ReadOnlyHere()) return;
        var items = _active.SelectedItems;
        if (items.Count > 1) { await BatchRenameSelected(); return; } // F2 on several: batch rename
        if (items.Count != 1) return;
        var item = items[0];
        var current = Path.GetFileName(item.Path.TrimEnd('\\'));
        // Select the name but not the extension, so typing doesn't change the file type by accident.
        int keep = item.IsFolder || Path.GetExtension(current).Length == 0 ? current.Length : current.Length - Path.GetExtension(current).Length;
        var name = await Sheets.Prompt("Rename", "New name", current, "Rename", keep);
        if (name is null || name == current) return;
        var dest = FileOps.Rename(item.Path, name, out var err);
        if (dest is null) { Toast("Couldn't rename: " + err); return; }
        FileTags.Moved(new[] { (item.Path, dest) });
        FileUndo.Renamed(new[] { (item.Path.TrimEnd('\\'), dest) });
        FolderSizes.Forget(Path.GetDirectoryName(dest) ?? "");
        await _active.Reveal(dest);
    }

    async Task Delete()
    {
        if (ReadOnlyHere()) return;
        var sel = _active.Selected;
        if (sel.Count == 0) return;
        var what = sel.Count == 1 ? "“" + Path.GetFileName(sel[0].TrimEnd('\\')) + "”" : FilePane.Count(sel.Count);
        if (!await Sheets.Confirm($"Delete {what}?", "It goes to the Recycle Bin, so you can get it back.", "Delete", danger: true)) return;
        _active.ClearSelection();
        bool ok = await FileOps.RecycleAsync(sel, Hwnd);
        var gone = sel.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
        foreach (var p in gone) FolderSizes.Forget(Path.GetDirectoryName(p.TrimEnd('\\')) ?? "");
        if (gone.Count > 0) FileUndo.Recycled(gone);
        if (ok) ToastUndo($"Moved {FilePane.Count(sel.Count)} to the Recycle Bin", gone.Count > 0);
        foreach (var p in AllPanes) _ = p.Reload(keepScroll: true);
    }

    async Task NewFolder()
    {
        if (_active.IsHome || _active.IsSearch) { Toast("Open a folder first."); return; }
        if (ReadOnlyHere()) return;
        var created = FileOps.NewFolder(_active.Path, out var err);
        if (created is null) { Toast("Couldn't make a folder here: " + err); return; }
        var name = await Sheets.Prompt("New folder", "Folder name", Path.GetFileName(created), "Create");
        if (!string.IsNullOrWhiteSpace(name) && name != Path.GetFileName(created))
        {
            var renamed = FileOps.Rename(created, name, out var rerr);
            if (renamed is null) Toast("Kept the name “New folder”: " + rerr);
            else created = renamed;
        }
        await _active.Reveal(created);
    }

    void ToggleView() => SetView(_active.View switch { FilesView.Tiles => FilesView.List, FilesView.List => FilesView.Columns, _ => FilesView.Tiles });

    /// <summary>Changes this tab's view (new tabs start with the last one picked).</summary>
    void SetView(FilesView v)
    {
        _active.View = v;
        _s.View = v;
        _save();
        _ = _active.Reload(keepScroll: false);
        UpdateBars();
    }

    void ShowSortMenu()
    {
        void Set(FilesSort s)
        {
            FileSortChoice.Tap(_s, s);
            _save();
            if (_sortBtn is not null) _sortBtn.ToolTip = FileSortChoice.Describe(_s) + " (tap to change)";
            foreach (var p in AllPanes) _ = p.Reload(keepScroll: false);
        }
        string Mark(FilesSort s) => _s.Sort == s ? (_s.SortDescending ? "" : "") : "";
        ShowMenu(new Point(ActualWidth - 380, 64), FileSortChoice.Describe(_s), new()
        {
            (Mark(FilesSort.Name), "Name", () => Set(FilesSort.Name)),
            (Mark(FilesSort.Date), "Date modified", () => Set(FilesSort.Date)),
            (Mark(FilesSort.Size), "Size", () => Set(FilesSort.Size)),
            (Mark(FilesSort.Type), "Type", () => Set(FilesSort.Type)),
        });
    }

    void ShowMoreMenu()
    {
        ShowMenu(new Point(ActualWidth - 330, 64), null, new()
        {
            (_s.ShowHidden ? Glyph.Check : "", "Show hidden files", () => { _s.ShowHidden = !_s.ShowHidden; _save(); foreach (var p in AllPanes) _ = p.Reload(true); }),
            (_s.OfferSideBySide ? Glyph.Check : "", "Offer side by side after copying", () => { _s.OfferSideBySide = !_s.OfferSideBySide; _save(); UpdatePasteBar(); }),
            ("", "Bigger tiles", () => { _s.TileSize = Math.Min(220, _s.TileSize + 22); _save(); foreach (var p in AllPanes) _ = p.Reload(true); }),
            ("", "Smaller tiles", () => { _s.TileSize = Math.Max(100, _s.TileSize - 22); _save(); foreach (var p in AllPanes) _ = p.Reload(true); }),
            (Theme.IsDark ? "\uE706" : "\uE708", "Appearance: " + Looks.Name(Looks.FromFiles(_s.Look)) + "…", ShowLookMenu),
            (TagGlyph, _active.TagFilter != 0 ? "Filter by tag (on)…" : "Filter by tag…", () => _ = FilterByTag()),
            ("-", "-", null),
            (Glyph.Repair, "Tools…", ShowToolsMenu),
            ("", "Options…", ShowOptionsMenu),
            ("-", "-", null),
            (Glyph.Add, "New tab", () => NewTab()),
            (Glyph.NewWindow, "New window", () => OpenNew(_s, _save, _active.Path)),
            (Glyph.Folder, "Open this folder in File Explorer", () => ExplorerLocations.Open(_active.IsHome ? "shell:MyComputerFolder" : _active.Path, out _)),
            (Glyph.Refresh, "Refresh", () => { foreach (var p in AllPanes) _ = p.Reload(true); _drivesKey = ""; _ = RefreshDrives(); }),
        });
    }

    void ShowContextMenu(FilePane pane, FileItem? item, Point at)
    {
        SetActive(pane);
        var items = new List<(string glyph, string text, Action? act)>();
        if (pane.IsArchive)
        {
            if (item is not null && !item.IsFolder) items.Add((Glyph.Open, "Open", () => pane.OpenSelected()));
            if (item is not null && item.IsFolder) items.Add((Glyph.Open, "Open", () => pane.Navigate(item.Path)));
            if (item is not null) items.Add((Glyph.View, "Quick Look (Space)", () => _quick.Show(item)));
            if (pane.Selected.Count > 0) items.Add((Glyph.Download, $"Extract {FilePane.Count(pane.Selected.Count)}…", () => _ = ExtractFromPane(all: false)));
            items.Add((Glyph.Download, "Extract all…", () => _ = ExtractFromPane(all: true)));
            items.Add(("\uE8B3", "Select all", () => pane.SelectAll()));
            ShowMenu(at, item?.Name ?? pane.DisplayName, items);
            return;
        }
        if (item is null)
        {
            var (clip, cut) = FileOps.GetClipboard();
            if (clip.Count > 0 && !pane.IsHome && !pane.IsSearch) items.Add(("", cut ? "Move here" : "Paste", () => _ = Paste(pane)));
            if (!pane.IsHome && !pane.IsSearch) items.Add(("", "New folder", () => _ = NewFolder()));
            if (!pane.IsHome) items.Add(("", "Select all", () => pane.SelectAll()));
            if (pane.View != FilesView.Tiles) items.Add((Glyph.Grid, "Show as tiles", () => SetView(FilesView.Tiles)));
            if (pane.View != FilesView.List) items.Add((ListGlyph, "Show as a list", () => SetView(FilesView.List)));
            if (pane.View != FilesView.Columns) items.Add((ColumnsGlyph, "Show as columns", () => SetView(FilesView.Columns)));
            items.Add((Glyph.Sort, "Sort by…", ShowSortMenu));
            if (!pane.IsHome && !pane.IsSearch) items.Add((TagGlyph, "Filter by tag…", () => _ = FilterByTag()));
            items.Add((Glyph.Layout, _panes.Count > 1 ? "One pane" : "Two panes side by side", ToggleDual));
            items.Add((Glyph.Add, "New tab", () => NewTab()));
            if (!pane.IsHome && !pane.IsSearch)
            {
                items.Add(("-", "-", null));
                items.Add(("\uE756", "Open terminal here", () => OpenTerminal(pane.Path)));
                items.Add((Glyph.Folder, "Open in File Explorer", () => ExplorerLocations.Open(pane.Path, out _)));
                items.Add((Glyph.Info, "Properties", () => FileOps.Properties(pane.Path, Hwnd)));
            }
            ShowMenu(at, pane.DisplayName, items);
            return;
        }
        var sel = pane.Selected;
        bool many = sel.Count > 1;
        string path = item.Path;
        items.Add((Glyph.Open, many ? $"Open {sel.Count}" : "Open", () => pane.OpenSelected()));
        if (item.Opens && !many)
        {
            if (Other is { } o) items.Add(("", "Open on the other side", () => o.Navigate(path)));
            else items.Add((Glyph.Layout, "Open side by side", () => OpenSecondPane(path)));
            items.Add((Glyph.Add, "Open in a new tab", () => ActiveSide.Add(path, select: false)));
            items.Add((Glyph.NewWindow, "Open in a new window", () => OpenNew(_s, _save, path)));
        }
        if (pane.IsSearch && !many && Path.GetDirectoryName(path.TrimEnd('\\')) is { Length: > 0 } parent)
            items.Add((Glyph.FolderOpen, "Show in its folder", async () => { if (pane.Navigate(parent)) await pane.Reveal(path); }));
        if (!item.Opens && !many) items.Add(("", "Open with…", () => FileOps.OpenWith(path)));
        if (!many && !item.IsFolder && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available && Arctolite.UI.Apps.AI.Suite.SuiteLink.CanAskAbout(path))
            items.Add((Glyph.Smart, Arctolite.UI.Apps.AI.Suite.SuiteLink.IsImage(path) ? "Ask Arctolite AI about this picture" : "Ask Arctolite AI about this file", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutFile(path)));
        if (!item.IsDrive && !item.IsPlace)
        {
            items.Add(("-", "-", null));
            items.Add((Glyph.Copy, "Copy", () => CopyToClipboard(false)));
            items.Add(("", "Cut", () => CopyToClipboard(true)));
            items.Add(("", "Copy to…", () => _ = CopyOrMoveTo(false)));
            items.Add(("", "Move to…", () => _ = CopyOrMoveTo(true)));
            if (!many) items.Add((Glyph.Rename, "Rename", () => _ = Rename()));
            else items.Add((Glyph.Rename, "Rename all…", () => _ = BatchRenameSelected()));
            items.Add((TagGlyph, "Tags…", () => _ = TagSelected()));
            if (pane.Cloud is { SupportsPin: true })
            {
                items.Add(("\uEC61", "Always keep on this device", () => _ = SetCloudPin(keep: true)));
                items.Add(("\uE753", "Free up space", () => _ = SetCloudPin(keep: false)));
            }
            if (!many && !item.IsFolder) items.Add((Glyph.Shield, "File hashes…", () => _ = ShowHashes(path)));
            if (!many && !item.IsFolder && Arctolite.Core.Files.ArchiveFiles.IsArchive(path))
            {
                items.Add((Glyph.FolderOpen, "Browse the archive", () => pane.Navigate(path)));
                items.Add((Glyph.Download, "Extract here", () => _ = ExtractArchiveFile(path, choose: false)));
                items.Add((Glyph.Download, "Extract to…", () => _ = ExtractArchiveFile(path, choose: true)));
            }
            else items.Add((Glyph.Upload, "Compress to a zip", () => _ = CompressSelected(pane)));
            items.Add(("-", "-", null));
            items.Add(("", "Copy path", () => { try { Clipboard.SetText(string.Join(Environment.NewLine, sel)); Toast(many ? "Paths copied" : "Path copied"); } catch { } }));
            items.Add((Glyph.Folder, "Show in File Explorer", () => Shell.OpenFolderAndSelect(path)));
        }
        if (!many) items.Add((Glyph.Info, "Properties", () => FileOps.Properties(path, Hwnd)));
        if (!item.IsDrive && !item.IsPlace) items.Add((Glyph.Delete, "Delete", () => _ = Delete()));
        ShowMenu(at, many ? $"{sel.Count} items" : item.Name, items);
    }

    /// <summary>A glass menu of big rows at a point (kept on screen).</summary>
    void ShowMenu(Point at, string? title, List<(string glyph, string text, Action? act)> items)
    {
        CloseMenu();
        var stack = new StackPanel();
        if (title is not null)
        {
            var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
            t.Margin = new Thickness(12, 4, 12, 8);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(t);
        }
        foreach (var (glyph, text, act) in items)
        {
            if (text == "-") { stack.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke, Margin = new Thickness(8, 4, 8, 4) }); continue; }
            var b = new GlassButton(glyph.Length > 0 ? glyph : " ", text, glyphSize: 15)
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 46, Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            };
            var a = act;
            b.Click += () => { CloseMenu(); a?.Invoke(); };
            stack.Children.Add(b);
        }
        var card = new Border
        {
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly },
            Width = 290, Padding = new Thickness(6), CornerRadius = new CornerRadius(20), Background = MenuBrush(_s.Look), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
            MaxHeight = Math.Max(200, ActualHeight - 40),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.45, Color = Colors.Black },
        };
        _menuCanvas.Children.Add(card);
        _menuLayer.Visibility = Visibility.Visible;
        card.Measure(new Size(290, card.MaxHeight));
        double h = card.DesiredSize.Height;
        Canvas.SetLeft(card, Math.Clamp(at.X, 8, Math.Max(8, _root.ActualWidth - 298)));
        Canvas.SetTop(card, Math.Clamp(at.Y, 8, Math.Max(8, _root.ActualHeight - h - 8)));
        card.Opacity = 0;
        Anim.Fade(card, 1, 120);
    }

    void CloseMenu()
    {
        _menuCanvas.Children.Clear();
        _menuLayer.Visibility = Visibility.Collapsed;
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        // Alt+F4 first, whatever has focus (without a system menu Windows doesn't turn it into Close for us).
        if ((e.Key == Key.System ? e.SystemKey : e.Key) == Key.F4 && mods == ModifierKeys.Alt) { Close(); e.Handled = true; return; }
        if (e.Key == Key.F11) { ToggleFullScreen(); e.Handled = true; return; }
        bool typing = Keyboard.FocusedElement is TextBox;
        // Quick Look: Space or Esc closes, the arrows move between files, Enter opens.
        if (_quick.IsOpen && !Sheets.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Space or Key.Escape: _quick.Close(); break;
                case Key.Left or Key.Up: _quick.Step(-1); break;
                case Key.Right or Key.Down: _quick.Step(1); break;
                case Key.Enter: if (_quick.Item is { } it) { _quick.Close(); _active.Open(it); } break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (_menuLayer.Visibility == Visibility.Visible) { CloseMenu(); e.Handled = true; return; }
            if (Sheets.IsOpen) { Sheets.CancelTop(); e.Handled = true; return; }
            if (typing) return;
            if (_active.IsSearch) { _active.ExitSearch(); e.Handled = true; return; }
            if (_active.InSelection) { _active.ClearSelection(); e.Handled = true; }
            return;
        }
        if (Sheets.IsOpen || _menuLayer.Visibility == Visibility.Visible) return;
        if (mods == ModifierKeys.Control && e.Key == Key.F) { _search.Box.Focus(); _search.Box.SelectAll(); e.Handled = true; return; }
        // Tabs: these work even while typing in the search box.
        if (mods.HasFlag(ModifierKeys.Control))
        {
            Action? tabAct = e.Key switch
            {
                Key.Tab when mods == ModifierKeys.Control => () => ActiveSide.Step(1),
                Key.Tab when mods == (ModifierKeys.Control | ModifierKeys.Shift) => () => ActiveSide.Step(-1),
                Key.T when mods == ModifierKeys.Control => () => NewTab(),
                Key.W or Key.F4 when mods == ModifierKeys.Control => CloseTab,
                Key.T when mods == (ModifierKeys.Control | ModifierKeys.Shift) => ReopenClosedTab,
                Key.PageDown when mods == ModifierKeys.Control => () => ActiveSide.Step(1),
                Key.PageUp when mods == ModifierKeys.Control => () => ActiveSide.Step(-1),
                Key.PageDown when mods == (ModifierKeys.Control | ModifierKeys.Shift) => () => ActiveSide.Move(_active, 1),
                Key.PageUp when mods == (ModifierKeys.Control | ModifierKeys.Shift) => () => ActiveSide.Move(_active, -1),
                >= Key.D1 and <= Key.D8 when mods == ModifierKeys.Control => () => ActiveSide.SelectAt(e.Key - Key.D1),
                Key.D9 when mods == ModifierKeys.Control => () => ActiveSide.SelectAt(int.MaxValue),
                _ => null,
            };
            if (tabAct is not null) { e.Handled = true; tabAct(); return; }
        }
        if (typing) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.C when mods == ModifierKeys.Control: CopyToClipboard(false); break;
            case Key.X when mods == ModifierKeys.Control: CopyToClipboard(true); break;
            case Key.V when mods == ModifierKeys.Control: _ = Paste(_active); break;
            case Key.A when mods == ModifierKeys.Control: _active.SelectAll(); break;
            case Key.N when mods == (ModifierKeys.Control | ModifierKeys.Shift): _ = NewFolder(); break;
            case Key.N when mods == ModifierKeys.Control: OpenNew(_s, _save, _active.Path); break;
            case Key.Delete: _ = Delete(); break;
            case Key.F2: _ = Rename(); break;
            case Key.Space when mods == ModifierKeys.None && !_active.IsHome: ShowQuickLook(); break;
            case Key.F5: _ = _active.Reload(true); break;
            case Key.Enter when Keyboard.FocusedElement is not GlassButton: _active.OpenSelected(); break;
            case Key.Back: _active.GoBack(); break;
            case Key.Left when mods == ModifierKeys.Alt: _active.GoBack(); break;
            case Key.Right when mods == ModifierKeys.Alt: _active.GoForward(); break;
            case Key.Up when mods == ModifierKeys.Alt: _active.GoUp(); break;
            case Key.Tab when _sides.Count > 1 && mods == ModifierKeys.None: SetActive(Other!); break;
            case Key.Z when mods == ModifierKeys.Control: _ = Undo(); break;
            default: return;
        }
        e.Handled = true;
    }
}
