using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Browser;

/// <summary>
/// Arctolite Browser: a touch-first web browser in the style of Safari on the iPhone, on Edge's engine (WebView2).
/// The address bar and buttons sit at the bottom; scrolling down shrinks them to a small address pill, and only a
/// quick flick up (or reaching the top) brings them back. Full screen covers the taskbar too. Chrome and Edge
/// extensions, a built-in ad blocker and user scripts are supported.
/// </summary>
public sealed partial class BrowserWindow : Window
{
    public const string AppId = "Arctolite.Browser";
    /// <summary>Set by the standalone app: its own taskbar identity and icon.</summary>
    public static Action<IntPtr>? ApplyIdentity { get; set; }
    public static ImageSource? WindowIcon { get; set; }
    static readonly List<BrowserWindow> Open_ = new();
    public static int OpenCount => Open_.Count;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, byte> Handles = new();
    /// <summary>Safe from any thread.</summary>
    public static bool IsBrowserWindow(IntPtr hwnd) => Handles.ContainsKey(hwnd);
    public static void CloseAll() { foreach (var w in Open_.OrderByDescending(x => x._secondaryWindow).ToList()) w.Close(); } // 3.20: extra windows first, so the main window's tabs are the ones saved

    /// <summary>Opens a page in the browser (a new tab in an open window, or a new window).</summary>
    public static BrowserWindow OpenNew(BrowserSettings s, Action save, Action saveQuietly, string? url)
    {
        if (Open_.LastOrDefault() is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            if (url is not null) w.NewTab(url);
            return w;
        }
        var win = new BrowserWindow(s, save, saveQuietly, url);
        win.Show();
        win.Activate();
        return win;
    }

    sealed partial class Tab
    {
        /// <summary>Its web view (a new one when a tab that was unloaded to save memory wakes up).</summary>
        public WebView2 View = new() { Visibility = Visibility.Collapsed };
        public CoreWebView2? Core => Sleeping ? null : View.CoreWebView2;
        public string Url = "", Title = "", Host = "";
        /// <summary>The address being opened in this tab (its own request is never blocked).</summary>
        public string NavUri = "";
        public bool Private, Loading;
        /// <summary>Counted in the private session (its throwaway profile goes when the last counted tab closes).</summary>
        public bool Counted;
        public BitmapSource? Shot;
        public Task? Init;
        public readonly List<string> ScriptIds = new();
        /// <summary>Pinned: stays first, and comes back every time the browser opens.</summary>
        public bool Pinned;
        /// <summary>Its tab group ("" = Tabs).</summary>
        public string Group = "";
        /// <summary>When it was last showing (for sleeping and closing old tabs).</summary>
        public DateTime LastUsed = DateTime.Now;
        /// <summary>Unloaded to save memory: only its address, title and picture are kept; it loads again when opened.</summary>
        public bool Sleeping;
        /// <summary>Frozen by the engine (still in memory, wakes instantly).</summary>
        public bool Suspended;
        /// <summary>A video is playing in it (the picture-in-picture button shows).</summary>
        public bool VideoPlaying;
        /// <summary>Opened by an Arctolite app (News): the way back to it ("‹ News" in the bar).</summary>
        public BrowserReturn? Return;
    }

    readonly BrowserSettings _s;
    readonly Action _save, _saveQuietly;
    readonly Grid _root = new();
    readonly Grid _pages = new();
    readonly Image _frozen = new() { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed };
    readonly ScrollViewer _start = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Visibility = Visibility.Collapsed };
    readonly Grid _overview = new() { Visibility = Visibility.Collapsed };
    readonly Border _chrome = new() { ClipToBounds = true };
    readonly Grid _expanded = new();
    readonly Border _compact;
    readonly TextBlock _compactText;
    readonly Border _pill;
    readonly TextBlock _host, _note;
    readonly TextBox _address;
    readonly GlowLoadBar _progress = new() { Height = 3, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2), Margin = new Thickness(18, 0, 0, 1), Width = 0 };
    readonly StackPanel _suggest = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 4, 10, 8) };
    readonly GlassButton _back, _forward, _share, _books, _tabsBtn, _reload, _aa, _cancel, _star, _keys, _extMore, _moon;
    readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _extBar = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly ContextMenuLayer _menu = new();
    readonly TextBlock _tabsCount = new() { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = "1" };
    readonly Border _tabsBox = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    WindowButtons? _winButtons;
    /// <summary>Holds the window buttons at the top right while the bar is compact.</summary>
    /// <summary>Holds the window buttons at the top right of the full bar.</summary>
    readonly StackPanel _winHost = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    readonly StackPanel _compactRight = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    public readonly SheetHost Sheets = new();
    readonly List<Tab> _tabs = new();
    readonly System.Windows.Threading.DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    Tab? _cur;
    bool _barsShown = true, _editing, _htmlFull, _frozenNow;
    string _mode = "window";
    HwndSource? _src;
    // The bar's own colours (its look can differ from the rest of the app: light, dark, OLED black, glass).
    SolidColorBrush _fg = new(Colors.White), _sub = new(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), _pillFill = new(Color.FromRgb(0x2C, 0x2C, 0x2E));

    const double ExpandedH = 66, CompactH = 40;

    BrowserWindow(BrowserSettings s, Action save, Action saveQuietly, string? url)
    {
        Arctolite.UI.Apps.AppContexts.Register(this, () => _cur is { Private: false } ct && Uri.TryCreate(ct.Url, UriKind.Absolute, out var cu) && cu.Scheme is "http" or "https" ? new Arctolite.UI.Apps.AppContextInfo { CurrentUrl = cu, Description = "“" + ct.Title + "”" } : null); // quick-ask bar
        _s = s; _save = save; _saveQuietly = saveQuietly;
        Title = "Arctolite Browser";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        ShowInTaskbar = true;
        FontFamily = Theme.UiFont;
        if ((WindowIcon ?? AppIcons.Window("Browser")) is { } icon) Icon = icon;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _progress.Background = Theme.AccentInkOnDark; // set for the bar's look in ApplyLook (shown when the accent glow is off)

        // ── pages: the tabs' web views, the start page, the frozen picture used while a menu is open ──
        _pages.Children.Add(_start);
        _pages.Children.Add(_frozen);
        _pages.Children.Add(_overview);
        // Rows: the bar, the find bar (under it, like Safari's), the page.
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_pages, 2);
        _root.Children.Add(_pages);

        // ── the bar along the top: back, forward | address pill | extensions, share, bookmarks, tabs ──
        _host = Ui.Text("", 16, _fg, FontWeights.SemiBold);
        _host.TextTrimming = TextTrimming.CharacterEllipsis;
        _host.HorizontalAlignment = HorizontalAlignment.Center;
        _host.VerticalAlignment = VerticalAlignment.Center;
        _note = Ui.Text("", 14, _fg, FontWeights.SemiBold);
        _note.HorizontalAlignment = HorizontalAlignment.Center;
        _note.VerticalAlignment = VerticalAlignment.Center;
        _note.TextTrimming = TextTrimming.CharacterEllipsis;
        _note.Visibility = Visibility.Collapsed;
        _noteTimer.Tick += (_, _) => { _noteTimer.Stop(); _note.Visibility = Visibility.Collapsed; if (!_editing) _host.Visibility = Visibility.Visible; };
        _address = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = _fg, CaretBrush = _fg, FontFamily = Theme.UiFont,
            FontSize = Theme.Fs(16), VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, SelectionBrush = Theme.AccentBrush,
        };
        AutomationProperties.SetName(_address, "Address or search");
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Go(_address.Text); }
            else if (e.Key == Key.Escape) { e.Handled = true; EndEdit(); }
        };
        _address.TextChanged += (_, _) => { if (_editing) ShowSuggestions(); };
        _aa = Round("", "Page menu", () => _ = PageMenu(), 40);
        _reload = Round(Glyph.Refresh, "Reload", () => { if (_cur?.Loading == true) _cur.Core?.Stop(); else _cur?.Core?.Reload(); }, 40);
        // A hollow glass star: tap to keep this site in your favorites (filled when it is).
        _star = Round("", "Add to favorites", ToggleFavorite, 40);
        // Picture in picture: shown while a video plays on the page.
        _pipBtn = Round("\uE8A7", "Picture in picture", () => _ = PictureInPicture(), 40);
        _pipBtn.Visibility = Visibility.Collapsed;
        // The touch keyboard, for the address bar or any box on the page.
        _keys = Round(Glyph.Keyboard, "Touch keyboard", () => _ = ShowKeyboard(), 40);
        _keys.Focusable = false;
        _cancel = new GlassButton(null, "Cancel") { Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 0), MinHeight = 44 };
        _cancel.Click += EndEdit;
        var pillRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_aa, Dock.Left);
        pillRow.Children.Add(_aa);
        foreach (var b in new[] { _reload, _star, _pipBtn, _keys }) { DockPanel.SetDock(b, Dock.Right); pillRow.Children.Add(b); }
        var center = new Grid { Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent, Cursor = Cursors.IBeam };
        center.Children.Add(_host);
        center.Children.Add(_note);
        center.Children.Add(_address);
        center.MouseLeftButtonUp += (_, _) => { if (!_editing) BeginEdit(); };
        pillRow.Children.Add(center);
        var pillGrid = new Grid();
        pillGrid.Children.Add(_progress); // under the row, so its glow sits behind the address and buttons
        pillGrid.Children.Add(pillRow);
        _pill = new Border { CornerRadius = new CornerRadius(24), Height = 50, Padding = new Thickness(5, 0, 5, 0), Child = pillGrid, MaxWidth = 900 };

        _back = Round("", "Back", () => { if (_cur?.Core?.CanGoBack == true) _cur.Core.GoBack(); else if (GoRestoredBack(_cur)) { } else if (_cur?.Return is not null) ReturnToApp(); }, 46);
        _forward = Round("", "Forward", () => { if (_cur?.Core?.CanGoForward == true) _cur.Core.GoForward(); }, 46);
        Arctolite.UI.Apps.AppCommands.Register(this, "browser", (Core.Apps.Edges.AppCommandIds.Back, () => { if (_cur?.Core?.CanGoBack == true) _cur.Core.GoBack(); }), (Core.Apps.Edges.AppCommandIds.Forward, () => { if (_cur?.Core?.CanGoForward == true) _cur.Core.GoForward(); })); // edge swipes
        _share = Round("", "Share", () => _ = ShareMenu(), 46);
        _books = Round("", "Bookmarks and history", () => _ = ShowBookmarks(), 46);
        // Tabs: a rounded square with the number of open tabs inside, like Safari.
        _tabsBtn = Round(" ", "Tabs", () => _ = ShowOverview(), 46);
        _tabsCount.FontFamily = Theme.UiFont;
        _tabsBox.Child = _tabsCount;
        _tabsBtn.SetIcon(_tabsBox);
        _extMore = Round("", "Extensions", () => _ = ExtensionsSheet(), 46);
        // Dark websites: the built-in dark page mode on or off with one tap (or Dark Reader's switch and settings when it's installed).
        _moon = Round("\uE708", "Dark websites", () => _ = MoonTapped(), 46);
        _dlBtn = Round(" ", "Downloads", () => _ = DownloadsSheet(), 46);
        _dlBtn.SetIcon(_dlRing);
        _dlBtn.Visibility = Visibility.Collapsed;
        _left.Children.Add(_back);
        _left.Children.Add(_forward);
        _left.Children.Add(_tabsBtn);
        _right.Children.Add(_extBar);
        foreach (var b in new[] { _moon, _dlBtn, _extMore, _share, _books }) _right.Children.Add(b);
        BuildPasswordButton();
        // Full screen, minimize, maximize and close.
        _winButtons = new WindowButtons(this, ToggleFullScreen, () => _mode == "full", 40) { Margin = new Thickness(6, 0, 0, 0) };
        _winHost.Children.Add(_winButtons); // their own slot, so they stay while the address is being edited
        _left.Margin = new Thickness(8, 0, 8, 0);
        _right.Margin = new Thickness(8, 0, 8, 0);
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8), LastChildFill = true };
        DockPanel.SetDock(_left, Dock.Left);
        DockPanel.SetDock(_winHost, Dock.Right);
        DockPanel.SetDock(_right, Dock.Right);
        DockPanel.SetDock(_cancel, Dock.Right);
        row.Children.Add(_left);
        row.Children.Add(_winHost);
        row.Children.Add(_right);
        row.Children.Add(_cancel);
        row.Children.Add(_pill);
        row.Background = Brushes.Transparent;
        WindowButtons.EnableDrag(row, this, () => _mode != "full" && !_editing);
        var exp = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        exp.Children.Add(row);
        exp.Children.Add(_suggest);
        _expanded.Children.Add(exp);

        _compactText = Ui.Text("", 13, _fg, FontWeights.SemiBold);
        _compactText.TextTrimming = TextTrimming.CharacterEllipsis;
        _compact = new Border
        {
            Child = _compactText, Padding = new Thickness(18, 5, 18, 5), CornerRadius = new CornerRadius(15),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(_compact, "Show the address bar and buttons");
        _compact.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetBars(true); };
        var chromeGrid = new Grid();
        chromeGrid.Children.Add(_expanded);
        chromeGrid.Children.Add(_compact);
        // The window buttons move here while the bar is the compact pill, so they're always reachable.
        chromeGrid.Children.Add(_compactRight);
        _chrome.Child = chromeGrid;
        _chrome.Height = ExpandedH;
        _root.Children.Add(_chrome);
        BuildFindBar();
        Grid.SetRow(_findBar, 1);
        _root.Children.Add(_findBar);

        foreach (var o in new UIElement[] { _menu, Sheets, _toastHost }) { Grid.SetRowSpan(o, 3); _root.Children.Add(o); }
        _menu.Surface = Sheets.Surface = _toastHost.Surface = Theme.Surface; // solid menus and sheets over any page
        _menu.Closed += Thaw;
        Sheets.AllClosed += Thaw;
        BuildTabStrip(); // 3.20: the tab strip under the bar (BrowserWindow.TabStrip.cs)
        Content = _root;

        BuildOverviewChrome();
        ApplyLook();
        Theme.Changed += ApplyLook;
        Closed += (_, _) => Theme.Changed -= ApplyLook;
        SystemTheme.Hook();
        SystemTheme.Changed += ApplyLook;
        Closed += (_, _) => SystemTheme.Changed -= ApplyLook;
        // Narrow (portrait) windows: the extension buttons step aside so the address stays wide (they're in the puzzle button).
        SizeChanged += (_, _) => { _extBar.Visibility = ActualWidth >= 900 ? Visibility.Visible : Visibility.Collapsed; UpdateMoon(); };
        _pill.MinWidth = 200;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            _src = HwndSource.FromHwnd(h);
            Handles[h] = 0;
            Closed += (_, _) => Handles.TryRemove(h, out _);
            if (ApplyIdentity is { } apply) apply(h); else AppIdentity.ApplyToWindow(h, AppId, "Arctolite Browser", "--browser");
            ApplyLook();
            // Full screen by default (covering the taskbar), unless the user left it last time.
            bool full = WindowButtons.StartsFullScreen("browser");
            Place(ScreenRect(work: !full));
            if (full) { _mode = "full"; Topmost = true; }
        };
        Loaded += async (_, _) => await Start(url);
        Closing += (_, _) => RememberTabs(final: true);
        Closed += (_, _) => { Open_.Remove(this); _tabTimer.Stop(); Downloads.Changed -= UpdateDownloadsButton; foreach (var t in _tabs) { try { t.View.Dispose(); } catch { } if (t.Counted) { t.Counted = false; BrowserEngine.PrivateTabClosed(); } } };
        Downloads.Changed += UpdateDownloadsButton;
        HookDownloads(); // 3.20 downloads: the card, notifications (BrowserWindow.Downloads.cs)
        PreviewKeyDown += OnKey;
        WindowButtons.KeepAboveTaskbarWhileActive(this, () => (_mode == "full" || _htmlFull) && !_overlayShown); // 3.20.1: not while its menu window has the focus
        Open_.Add(this);
        BuildFeatures(); // 3.20: omnibox, bookmarks bar, site button, zoom (BrowserWindow.Features.cs)
        BuildToolbar(); BuildAutoHideTabs(); // 3.20.1: customisable toolbar, tabs hide while scrolling (BrowserWindow.Toolbar.cs, .AutoHideTabs.cs)
    }

    /// <summary>The look drawn: Light, Dark or OLED black ("match Windows" is Light or Dark from Windows' setting).</summary>
    BrowserLook ShownLook => _s.Look is BrowserLook.Light or BrowserLook.Dark or BrowserLook.Oled ? _s.Look : Looks.WindowsLight ? BrowserLook.Light : BrowserLook.Dark;

    bool LookDark => ShownLook != BrowserLook.Light;

    /// <summary>Colours for the chosen look: light, dark or OLED black (pure black), or whichever Windows uses. All solid.</summary>
    void ApplyLook()
    {
        var look = ShownLook;
        bool dark = look != BrowserLook.Light;
        Color fg = dark ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x1E);
        _fg.Color = fg;
        _sub.Color = Color.FromArgb(0xA0, _fg.Color.R, _fg.Color.G, _fg.Color.B);
        _pillFill.Color = look switch
        {
            BrowserLook.Light => Color.FromRgb(0xE4, 0xE4, 0xE9),
            BrowserLook.Oled => Color.FromRgb(0x1C, 0x1C, 0x1E),
            _ => Color.FromRgb(0x2C, 0x2C, 0x2E),
        };
        _chrome.Background = look switch
        {
            BrowserLook.Light => new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF9)),
            BrowserLook.Oled => Brushes.Black,
            _ => new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)),
        };
        Background = look switch
        {
            BrowserLook.Light => new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)),
            BrowserLook.Oled => Brushes.Black,
            _ => new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x12)),
        };
        // What a page shows while it loads.
        var pageColor = look switch
        {
            BrowserLook.Light => Color.FromRgb(0xF2, 0xF2, 0xF7),
            BrowserLook.Oled => Colors.Black,
            _ => Color.FromRgb(0x10, 0x10, 0x12),
        };
        _pill.Background = _pillFill;
        _compact.Background = _pillFill;
        _overview.Background = look switch
        {
            BrowserLook.Oled => Brushes.Black,
            _ => new SolidColorBrush(dark ? Color.FromRgb(0x0C, 0x0C, 0x0E) : Color.FromRgb(0xE9, 0xE9, 0xEE)),
        };
        _tabsBox.BorderBrush = _fg;
        _tabsCount.Foreground = _fg;
        _winButtons?.SetForeground(_fg);
        foreach (var b in new[] { _back, _forward, _share, _books, _tabsBtn, _reload, _aa, _star, _keys, _extMore, _moon, _pipBtn, _dlBtn, _pwBtn ?? _moon })
        {
            b.SetRest(Brushes.Transparent);
            b.BorderThickness = new Thickness(0);
            b.SetForeground(_fg);
        }
        _cancel.SetForeground(_fg);
        _cancel.SetRest(_pillFill);
        foreach (var b in _extBar.Children.OfType<GlassButton>()) { b.SetRest(Brushes.Transparent); b.BorderThickness = new Thickness(0); }
        if (_privateBtn is not null) { _privateBtn.SetForeground(_fg); if (!_privateMode) _privateBtn.SetRest(_pillFill); }
        if (_src is not null) { int d = dark ? 1 : 0; Native.DwmSetWindowAttribute(_src.Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref d, sizeof(int)); }
        foreach (var t in _tabs)
        {
            t.View.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, pageColor.R, pageColor.G, pageColor.B);
            ApplyPageScheme(t);
        }
        _dlRing.Foreground = _fg;
        _progress.Background = BarInk;
        UpdateMoon();
        ApplyFindLook();
        ApplyFeatureLook(); // 3.20
        if (_start.Visibility == Visibility.Visible) BuildStartPage();
        ApplyStripLook(); // 3.20 tab strip
        ApplyToolbarLook(); // 3.20.1
    }

    /// <summary>
    /// What pages are told about dark mode: the built-in dark page mode asks sites for their dark (or light) look with
    /// the browser's; off — or with the Dark Reader extension on, so nothing is darkened twice — sites choose for themselves.
    /// </summary>
    CoreWebView2PreferredColorScheme PageScheme() => !Arctolite.Core.Apps.Browser.DarkPages.BuiltInActive(_s.DarkPages, DarkReaderOn) ? CoreWebView2PreferredColorScheme.Auto : LookDark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;

    /// <summary>Gives every open tab the scheme now — the page showing included, no reload or new page needed.</summary>
    void ApplyPageScheme()
    {
        foreach (var t in _tabs) ApplyPageScheme(t);
    }

    /// <summary>
    /// The profile's preferred scheme (new pages, dialogs, menus) plus the same as an emulated media feature on the tab,
    /// which re-evaluates the open page's (prefers-color-scheme) styles and matchMedia listeners immediately and stays
    /// through reloads and navigations. The profile setting alone only reached pages loaded in a fresh renderer.
    /// </summary>
    void ApplyPageScheme(Tab t)
    {
        if (t.Core is not { } core) return;
        try { core.Profile.PreferredColorScheme = PageScheme(); } catch (Exception ex) { Log.Info("Page scheme: " + ex.Message); }
        _ = EmulateScheme(core);
    }

    async Task EmulateScheme(CoreWebView2 core)
    {
        var json = Arctolite.Core.Apps.Browser.DarkPages.EmulatedMediaParams(Arctolite.Core.Apps.Browser.DarkPages.Scheme(_s.DarkPages, DarkReaderOn, LookDark));
        try { await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", json); }
        catch (Exception ex) { Log.Info("Page scheme (emulated): " + ex.Message); }
    }

    // ───────── dark websites: built in, or the real Dark Reader ─────────

    /// <summary>The Dark Reader extension, when it's installed (found by store id, id or name).</summary>
    (CoreWebView2BrowserExtension ext, BrowserEngine.ExtensionInfo info)? _darkReader;

    bool DarkReaderOn
    {
        get { try { return _darkReader is { } d && d.ext.IsEnabled; } catch { return false; } }
    }

    /// <summary>
    /// The moon: without Dark Reader it shows (accent) whether the built-in dark page mode is on and switches it. With
    /// Dark Reader it's there while Dark Reader's own button isn't (turned off, or its button hidden), for its switch and settings.
    /// </summary>
    void UpdateMoon()
    {
        if (_moon is null) return;
        if (_darkReader is { } d)
        {
            bool on = DarkReaderOn;
            bool ownButton = on && d.info.Popup is not null && !_s.HiddenExtensionButtons.Contains(d.info.Id) && ActualWidth >= 900;
            _moon.Visibility = ownButton ? Visibility.Collapsed : Visibility.Visible;
            PaintMoon(on);
            var tip = on ? "Dark Reader is on: its switch and settings" : "Dark Reader is off: turn it on, or its settings";
            _moon.ToolTip = tip;
            AutomationProperties.SetName(_moon, tip);
            return;
        }
        _moon.Visibility = Visibility.Visible;
        PaintMoon(_s.DarkPages);
        var t = _s.DarkPages ? "Dark websites: on (tap to turn off)" : "Dark websites: off (tap to turn on)";
        _moon.ToolTip = t;
        AutomationProperties.SetName(_moon, t);
    }

    /// <summary>Accent ink for the bar's look: the accent where it stands out, else near-white (dark) or near-black (light).</summary>
    Brush BarInk => LookDark ? Theme.AccentInkOnDark : Theme.AccentInkOnLight;

    /// <summary>
    /// The moon on: readable accent ink (a black accent on a dark bar would vanish) on a soft tint of that ink with a
    /// thin ring of it, so "on" still differs from "off" when the ink is the bar's own text colour.
    /// </summary>
    void PaintMoon(bool on)
    {
        if (!on)
        {
            _moon.SetForeground(_fg);
            _moon.SetRest(Brushes.Transparent);
            _moon.BorderThickness = new Thickness(0);
            return;
        }
        var ink = BarInk;
        var c = ink is SolidColorBrush sc ? sc.Color : Colors.White;
        _moon.SetForeground(ink);
        _moon.SetRest(new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)));
        _moon.BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, c.R, c.G, c.B));
        _moon.BorderThickness = new Thickness(1.5);
    }

    async Task MoonTapped()
    {
        if (_darkReader is { } d)
        {
            bool on = DarkReaderOn;
            var items = new List<MenuItemSpec>
            {
                new(on ? Glyph.Check : "", "Dark Reader on", () => _ = SetDarkReader(!on)),
                new(Glyph.Settings, "Dark Reader settings", () => _ = OpenDarkReaderSettings()),
            };
            await Menu("Dark Reader", items, _moon);
            return;
        }
        SetBuiltInDark(!_s.DarkPages);
        Toast(_s.DarkPages
            ? LookDark ? "Dark websites on: sites with a dark look use it" : "Dark websites on: sites go dark while the browser's look is dark"
            : "Dark websites off");
    }

    void SetBuiltInDark(bool on)
    {
        _s.DarkPages = on;
        _saveQuietly();
        ApplyPageScheme();
        UpdateMoon();
    }

    async Task SetDarkReader(bool on)
    {
        if (_darkReader is not { } d) return;
        try
        {
            await d.ext.EnableAsync(on);
            await RefreshExtensionBar();
            _cur?.Core?.Reload();
            Toast(on ? "Dark Reader on" : "Dark Reader off" + (_s.DarkPages ? ": the built-in dark websites mode is back" : ""));
        }
        catch (Exception ex) { Toast("Couldn't switch Dark Reader: " + ex.Message); }
    }

    /// <summary>Dark Reader's own settings: its options page in a tab if it has one, else its panel (where its settings are).</summary>
    Task OpenDarkReaderSettings()
    {
        if (_darkReader is not { } d) return Task.CompletedTask;
        if (!DarkReaderOn) { Toast("Turn Dark Reader on first to open its settings."); return Task.CompletedTask; }
        var info = d.info.Popup is null ? d.info with { Popup = Arctolite.Core.Apps.Browser.DarkPages.DarkReaderPopup } : d.info;
        return info.Options is not null ? OpenExtensionPage(info, popup: false) : OpenExtensionPage(info, popup: true, anchor: _moon.IsVisible ? _moon : null);
    }

    static GlassButton Round(string glyph, string name, Action act, double size)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.38) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>A short message in the address pill (anything drawn over the page itself would be hidden behind it).</summary>
    readonly ToastHost _toastHost = new();
    string? _pendingNote;

    void Toast(string m)
    {
        // Over a sheet, a menu or the tab grid (the page isn't showing then), the usual message bubble shows.
        if (Sheets.IsOpen || _menu.IsOpen || _overview.Visibility == Visibility.Visible || _htmlFull) { MenuToastHost.Show(m); return; }
        if (_editing) { _pendingNote = m; return; } // don't throw away what's being typed: shown when typing ends
        SetBars(true);
        _note.Text = m;
        AutomationProperties.SetName(_note, m);
        _note.Visibility = Visibility.Visible;
        _host.Visibility = Visibility.Collapsed;
        _noteTimer.Stop();
        _noteTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(m.Length / 14.0, 2.5, 6));
        _noteTimer.Start();
    }

    void ToggleFavorite()
    {
        var t = _cur;
        if (t is null || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Toast("Open a website first."); return; }
        BrowserData.Shared.ToggleBookmark(t.Title, t.Url);
        bool saved = BrowserData.Shared.IsBookmarked(t.Url);
        UpdateChrome();
        Toast(saved ? "Added to favorites" : "Removed from favorites");
    }

    /// <summary>Shows Windows' touch keyboard; the address bar or the page keeps the place you were typing.</summary>
    async Task ShowKeyboard()
    {
        // No page showing (start page): the keyboard is for the address bar.
        if (!_editing && (_cur is null || _cur.View.Visibility != Visibility.Visible)) BeginEdit();
        else if (!_editing) _cur?.View.Focus();
        await DeviceStatus.ToggleTouchKeyboard();
    }

    async Task Start(string? url)
    {
        if (!BrowserEngine.RuntimeAvailable)
        {
            _start.Visibility = Visibility.Visible;
            _start.Content = Message("Arctolite Browser needs Microsoft Edge WebView2", "It's part of Windows 11. On Windows 10, install the free “WebView2 Runtime” from Microsoft, then open Arctolite Browser again.");
            return;
        }
        _ = AdBlocker.EnsureLoaded();
        // Last time's tabs come back (pinned ones always), and an address it was opened with gets a tab of its own after them.
        if (!_secondaryWindow) RestoreTabs(); // 3.20: a second window (Ctrl+N) starts fresh
        StartupPages(url); // 3.20: start-up pages and crash recovery
        if (url is not null) NewTab(url);
        else if ((_tabs.LastOrDefault(t => t.Group == _group) ?? _tabs.LastOrDefault()) is { } last) Activate(last);
        else NewTab(_s.HomePage);
        UpdateDownloadsButton();
        StartTabTimer();
        // 3.18: the window minimised, hidden or covered for 30 s: the tab in front is suspended too (background tabs
        // already sleep by the Tabs settings) — never while it plays, loads or anything downloads.
        WebViewSleep.Attach(_pages, () => _cur is { Sleeping: false } c ? c.View : null,
            busy: () => Downloads.AnyRunning || _cur is { Loading: true } or { VideoPlaying: true },
            keepHidden: () => _frozenNow || _overview.Visibility == Visibility.Visible);
        await RefreshExtensionBar();
        await Task.CompletedTask;
    }

    static FrameworkElement Message(string title, string text)
    {
        var sp = new StackPanel { MaxWidth = 560, Margin = new Thickness(30, 120, 30, 30), HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(Ui.Text(title, 24, Theme.Text, FontWeights.SemiBold, wrap: true));
        var t = Ui.Text(text, 15, Theme.SubText, wrap: true);
        t.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(t);
        return sp;
    }

    // ───────── window: work area (taskbar showing) or full screen (covers the taskbar) ─────────

    Rect ScreenRect(bool work)
    {
        var h = new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(h);
        var r = work ? screen.WorkingArea : screen.Bounds;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new Rect(r.X / dpi, r.Y / dpi, r.Width / dpi, r.Height / dpi);
    }

    void Place(Rect r) { Left = r.X; Top = r.Y; Width = r.Width; Height = r.Height; }

    Rect _beforeFull, _beforeHtml;

    /// <summary>Full screen (taskbar too), or a maximized window. Remembered: the browser opens that way next time.</summary>
    public void ToggleFullScreen()
    {
        if (_mode == "full") { _mode = "window"; Topmost = false; WindowButtons.Place(this, ScreenRect(work: true)); }
        else { _beforeFull = _htmlFull ? _beforeHtml : new Rect(Left, Top, ActualWidth, ActualHeight); _mode = "full"; WindowButtons.Place(this, ScreenRect(work: false)); Topmost = true; }
        WindowButtons.RememberFullScreen("browser", _mode == "full");
        _winButtons?.Refresh();
    }

    /// <summary>A video (or page) asked for full screen: the whole screen, no bars at all.</summary>
    void SetHtmlFullScreen(bool on)
    {
        if (on == _htmlFull) return;
        _htmlFull = on;
        if (on) CloseFind();
        if (on) { if (_mode != "full") { _beforeHtml = new Rect(Left, Top, ActualWidth, ActualHeight); WindowButtons.Place(this, ScreenRect(work: false)); Topmost = true; } _chrome.Visibility = Visibility.Collapsed; }
        else
        {
            if (_mode != "full") { Topmost = false; WindowButtons.Place(this, _beforeHtml.Width > 200 ? _beforeHtml : ScreenRect(work: true)); }
            if (_overview.Visibility != Visibility.Visible) _chrome.Visibility = Visibility.Visible;
            _barsShown = false;
            SetBars(true); // and the page knows the bars are back
        }
    }

    // ───────── tabs ─────────

    /// <param name="sleeping">Restored at start without loading (it loads when you open it).</param>
    Tab NewTab(string? url, bool activate = true, bool isPrivate = false, string? group = null, bool sleeping = false)
    {
        var t = new Tab { Private = isPrivate, Url = url ?? "", Group = isPrivate ? "" : group ?? _group, Sleeping = sleeping && !string.IsNullOrEmpty(url), Return = sleeping ? null : TakeReturn(url) };
        _tabs.Add(t);
        _pages.Children.Insert(0, t.View);
        if (!t.Sleeping) t.Init = InitTab(t, url);
        if (activate) Activate(t);
        UpdateTabCount();
        return t;
    }

    async Task InitTab(Tab t, string? url)
    {
        try
        {
            var env = await BrowserEngine.Environment();
            CoreWebView2ControllerOptions opts;
            if (t.Private)
            {
                // InPrivate, or — with extensions allowed in private tabs — the session's throwaway profile (BrowserEngine).
                opts = BrowserEngine.PrivateOptions(env, tab: !t.Counted);
                t.Counted = true;
            }
            else opts = env.CreateCoreWebView2ControllerOptions();
            t.View.DefaultBackgroundColor = Background is SolidColorBrush bg ? System.Drawing.Color.FromArgb(255, bg.Color.R, bg.Color.G, bg.Color.B) : System.Drawing.Color.White;
            await t.View.EnsureCoreWebView2Async(env, opts);
            if (t.Private) { await BrowserEngine.PrivateReady(t.Core!.Profile); _ = EnsurePrivateBridge(); }
            await Setup(t);
            if (!string.IsNullOrEmpty(url)) t.Core!.Navigate(url);
        }
        catch (Exception ex)
        {
            Log.Warn("Browser tab: " + ex.Message);
            Toast("This tab couldn't start: " + ex.Message);
        }
    }

    void Activate(Tab t)
    {
        if (_cur is { } before && before != t) { before.LastUsed = DateTime.Now; CloseFind(); OnTabDeactivating(before); }
        _cur = t;
        t.LastUsed = DateTime.Now;
        if (!t.Private) _group = t.Group;
        Wake(t);
        SetHtmlFullScreen(t.Core?.ContainsFullScreenElement == true); // leaving a full-screen video's tab leaves full screen
        foreach (var x in _tabs) x.View.Visibility = x == t && !_frozenNow && _overview.Visibility != Visibility.Visible && x.Url.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowStartIfBlank();
        UpdateChrome();
        SetBars(true);
        UpdatePip();
    }

    /// <summary>A new tab shows your favorites (ready to type), the home page, or your own address (Settings).</summary>
    void OpenNewTab(bool isPrivate)
    {
        string? url = _s.NewTab switch
        {
            NewTabPage.HomePage => _s.HomePage,
            NewTabPage.Custom when _s.NewTabUrl.Length > 0 => _s.NewTabUrl,
            _ => null,
        };
        NewTab(url, isPrivate: isPrivate);
        if (url is null) Dispatcher.BeginInvoke(BeginEdit);
    }

    void ShowStartIfBlank()
    {
        bool blank = _cur is null || _cur.Url.Length == 0;
        if (blank && _overview.Visibility != Visibility.Visible) { BuildStartPage(); _start.Visibility = Visibility.Visible; if (_cur is not null) _cur.View.Visibility = Visibility.Collapsed; }
        else _start.Visibility = Visibility.Collapsed;
    }

    void CloseTab(Tab t)
    {
        int i = _tabs.IndexOf(t);
        if (i < 0) return;
        RememberClosed(t);
        ForgetTab(t); // 3.20: its picture and timers go
        _tabs.RemoveAt(i);
        _pages.Children.Remove(t.View);
        try { t.View.Dispose(); } catch { }
        if (t.Counted) { t.Counted = false; BrowserEngine.PrivateTabClosed(); }
        if (_tabs.Count == 0) { if (_closingWindow) { RememberTabs(); return; } NewTab(null); RememberTabs(); return; }
        if (_cur == t)
        {
            // The next tab in the same group (or private set) when there is one.
            var near = _tabs.Skip(i).Concat(_tabs.Take(i).Reverse()).FirstOrDefault(x => x.Private == t.Private && (t.Private || x.Group == t.Group));
            Activate(near ?? _tabs[Math.Min(i, _tabs.Count - 1)]);
        }
        UpdateTabCount();
        RememberTabs();
    }

    void UpdateTabCount()
    {
        int n = _tabs.Count;
        _tabsCount.Text = n > 99 ? ":)" : n.ToString(CultureInfo.CurrentCulture);
        _tabsCount.FontSize = n > 9 ? 10.5 : 12.5;
        AutomationProperties.SetName(_tabsBtn, $"Tabs ({_tabs.Count})");
        _tabsBtn.ToolTip = $"{_tabs.Count} tab{(_tabs.Count == 1 ? "" : "s")}";
        RefreshStrip(); // 3.20
    }

    /// <summary>Saves the open tabs (as you browse, so they survive even if the app is ended abruptly).</summary>
    void RememberTabs(bool final = false)
    {
        if (_secondaryWindow) { if (final) BrowserData.Shared.SaveNow(); return; } // 3.20: only the main window's tabs come back
        var keep = _tabs.Where(t => !t.Private && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
        var urls = keep.Where(t => !t.Pinned).Select(t => t.Url).ToList();
        var saved = keep.Select(t => new SavedTab { Url = t.Url, Title = t.Title, Group = t.Group, Pinned = t.Pinned, LastUsed = t.LastUsed }).ToList();
        bool changed = !urls.SequenceEqual(_s.OpenTabs) || _s.CurrentGroup != _group || saved.Count != _s.Tabs.Count ||
            saved.Zip(_s.Tabs).Any(p => p.First.Url != p.Second.Url || p.First.Group != p.Second.Group || p.First.Pinned != p.Second.Pinned || p.First.Title != p.Second.Title);
        if (changed || final)
        {
            _s.OpenTabs = urls;
            _s.Tabs = saved;
            _s.CurrentGroup = _group;
            _saveQuietly();
        }
        if (final) { BrowserData.Shared.SaveNow(); Downloads.SaveNow(); }
    }

    // ───────── one tab's engine: scripts, blocker, events ─────────

    /// <summary>Runs in every page: tells the window when to hide or show the bars (Safari's rules), and fetches the ad-hiding styles.</summary>
    const string GlassScript = """
        (() => {
          const wv = window.chrome && window.chrome.webview;
          if (!wv || window.top !== window) return;
          let mode = 'show', lastEl = null, lastY = 0, down = 0, ups = [];
          const set = m => { if (m !== mode) { mode = m; wv.postMessage({ t: 'bars', show: m === 'show' }); } };
          wv.addEventListener('message', e => {
            const d = e.data;
            if (d === 'bars:show') mode = 'show';
            else if (d === 'bars:hide') mode = 'hide';
            else if (d && d.t === 'css' && d.css) {
              const add = () => { const st = document.createElement('style'); st.textContent = d.css; (document.head || document.documentElement).appendChild(st); };
              if (document.documentElement) add(); else document.addEventListener('DOMContentLoaded', add, { once: true });
            }
          });
          addEventListener('scroll', e => {
            const el = (e.target === document || e.target === window) ? (document.scrollingElement || document.documentElement) : e.target;
            if (!el || typeof el.scrollTop !== 'number') return;
            // Only the page itself (or a scroller that fills most of it), not small boxes.
            if (el !== document.scrollingElement && el !== document.documentElement && el.clientHeight < innerHeight * 0.5) return;
            const y = el.scrollTop, now = performance.now();
            if (el !== lastEl) { lastEl = el; lastY = y; return; }
            const dy = y - lastY; lastY = y;
            if (y <= 4) { down = 0; ups = []; set('show'); return; }
            if (dy > 0) { down += dy; ups = []; if (down > 24) set('hide'); }
            else if (dy < 0) {
              // Up: only a quick flick (about 450 px within a quarter second) brings the bars back.
              down = 0;
              ups.push([now, -dy]);
              ups = ups.filter(u => now - u[0] < 250);
              if (ups.reduce((a, u) => a + u[1], 0) > 450) set('show');
            }
          }, { capture: true, passive: true });
          wv.postMessage({ t: 'css', host: location.hostname });
        })();
        """;

    /// <summary>Scroll bars fade away after five seconds without scrolling, and come back while you scroll.</summary>
    const string ScrollBarScript = """
        (() => {
          const add = () => {
            const st = document.createElement('style');
            st.textContent = 'html.gb-idle, html.gb-idle * { scrollbar-color: transparent transparent !important; } html.gb-idle ::-webkit-scrollbar-thumb { background: transparent !important; }';
            (document.head || document.documentElement).appendChild(st);
            const root = document.documentElement;
            let timer = 0;
            const wake = () => { root.classList.remove('gb-idle'); clearTimeout(timer); timer = setTimeout(() => root.classList.add('gb-idle'), 5000); };
            addEventListener('scroll', wake, { capture: true, passive: true });
            addEventListener('wheel', wake, { passive: true });
            wake();
          };
          if (document.documentElement) add(); else document.addEventListener('DOMContentLoaded', add, { once: true });
        })();
        """;

    async Task Setup(Tab t)
    {
        var core = t.Core!;
        var st = core.Settings;
        st.IsSwipeNavigationEnabled = true;
        st.IsPinchZoomEnabled = true;
        st.IsStatusBarEnabled = true;
        st.IsPasswordAutosaveEnabled = _s.SavePasswords; // 3.20: settings (Autofill and passwords, Advanced)
        st.IsGeneralAutofillEnabled = _s.AutofillForms;
        st.AreDevToolsEnabled = _s.DevTools;
        ApplyPageScheme(t);
        try { core.Profile.DefaultDownloadFolderPath = Downloads.Folder(_s.DownloadFolder); } catch (Exception ex) { Log.Info("Download folder: " + ex.Message); }
        await AddScripts(t);
        HookTools(t, core);
        SetupFeatures(t, core); // 3.20: permissions, per-site zoom

        // The blocker: requests to ad and tracking servers never leave.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) =>
        {
            try
            {
                if (!_s.BlockAds || Allowed(t.Host)) return;
                var uri = e.Request.Uri;
                if (e.ResourceContext == CoreWebView2WebResourceContext.Document && uri == t.NavUri) return; // the page itself, never (ad frames are fair game)
                if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && AdBlocker.ShouldBlock(u, t.Host))
                    e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
            }
            catch { }
        };

        core.WebMessageReceived += async (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var m = doc.RootElement;
                if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("t", out var tp)) return;
                switch (tp.GetString())
                {
                    case "bars":
                        if (t == _cur && !_editing) SetBars(m.GetProperty("show").GetBoolean(), fromPage: true);
                        break;
                    case "video":
                        t.VideoPlaying = m.TryGetProperty("playing", out var pl) && pl.ValueKind == JsonValueKind.True;
                        if (t == _cur) UpdatePip();
                        break;
                    case "ptr":
                        // Pulled down at the top of the page and let go: reload (only the tab showing, and only from its page).
                        if (t == _cur && _s.PullToRefresh && !_editing) { try { core.Reload(); } catch { } }
                        break;
                    case "css":
                    {
                        // The page's real address decides (a page can't ask for another site's list), and the reply only
                        // goes back if the same page is still showing.
                        var source = e.Source;
                        var host = Uri.TryCreate(source, UriKind.Absolute, out var su) ? su.Host : "";
                        if (_s.BlockAds && !Allowed(host) && host.Length > 0)
                        {
                            var css = await Task.Run(() => AdBlocker.CssFor(host));
                            if (css.Length > 0 && core.Source == source) core.PostWebMessageAsJson(JsonSerializer.Serialize(new { t = "css", css }));
                        }
                        break;
                    }
                    case "gmxhr":
                        if (m.TryGetProperty("token", out var tok) && tok.GetString() == UserScripts.Token)
                        {
                            var source = e.Source;
                            var reply = await UserScripts.Fetch(m.Clone());
                            if (core.Source == source) core.PostWebMessageAsJson(JsonSerializer.Serialize(reply));
                        }
                        break;
                    case "gmset" or "gmdel":
                        if (m.TryGetProperty("token", out var tk) && tk.GetString() == UserScripts.Token && m.TryGetProperty("key", out var key) && m.TryGetProperty("name", out var nm))
                        {
                            var value = tp.GetString() == "gmset" && m.TryGetProperty("value", out var v) ? v.GetString() : null;
                            if (UserScripts.SetValue(key.GetString() ?? "", nm.GetString() ?? "", value)) ScriptsChangedSoon();
                        }
                        break;
                }
            }
            catch (Exception ex) { Log.Info("Browser message: " + ex.Message); }
        };

        core.NavigationStarting += (_, e) =>
        {
            WatchTampermonkey(t, e.Uri);
            // A user script link (Greasy Fork, OpenUserJS…): offer to install it instead of showing its code.
            // (Except an official AdGuard link the Extensions sheet is handing to Tampermonkey.)
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.AbsolutePath.EndsWith(".user.js", StringComparison.OrdinalIgnoreCase)
                && !PassToTampermonkey(t, e.Uri))
            {
                e.Cancel = true;
                _ = InstallScriptFromUrl(u.ToString());
                return;
            }
            t.Loading = true;
            t.NavUri = e.Uri;
            if (u is not null) t.Host = u.Host;
            if (!e.IsRedirected && t.VideoPlaying) { t.VideoPlaying = false; if (t == _cur) UpdatePip(); }
            if (t == _cur) { SetBars(true); UpdateChrome(); if (_findOpen) CloseFind(); }
        };
        core.SourceChanged += (_, _) =>
        {
            t.Url = core.Source ?? "";
            if (Uri.TryCreate(t.Url, UriKind.Absolute, out var u)) t.Host = u.Host;
            if (t == _cur) { if (t.Url.Length > 0 && t.View.Visibility != Visibility.Visible && !_frozenNow && _overview.Visibility != Visibility.Visible) { _start.Visibility = Visibility.Collapsed; t.View.Visibility = Visibility.Visible; } UpdateChrome(); }
        };
        core.DocumentTitleChanged += (_, _) => { t.Title = core.DocumentTitle ?? ""; if (t == _cur) UpdateChrome(); };
        core.HistoryChanged += (_, _) => { if (t == _cur) UpdateChrome(); };
        core.ContentLoading += (_, _) => { if (t == _cur) Progress(0.35); };
        core.DOMContentLoaded += (_, _) => { if (t == _cur) Progress(0.75); };
        // Belt and braces: the emulated scheme normally survives navigations, but a new renderer gets it again as its page starts.
        core.ContentLoading += (_, _) => { if (Arctolite.Core.Apps.Browser.DarkPages.Scheme(_s.DarkPages, DarkReaderOn, LookDark) is not null) _ = EmulateScheme(core); };
        core.NavigationCompleted += (_, e) =>
        {
            t.Loading = false;
            if (t == _cur) { Progress(1); UpdateChrome(); }
            if (e.IsSuccess && !t.Private) { BrowserData.Shared.Visited(core.DocumentTitle ?? "", core.Source ?? ""); RememberTabs(); }
        };
        core.ContainsFullScreenElementChanged += (_, _) => { if (t == _cur || !core.ContainsFullScreenElement) SetHtmlFullScreen(t == _cur && core.ContainsFullScreenElement); };
        core.NewWindowRequested += async (_, e) =>
        {
            // Links that open a new window open a new tab instead.
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var nu) && nu.Scheme is "http" or "https" && nu.AbsolutePath.EndsWith(".user.js", StringComparison.OrdinalIgnoreCase))
            {
                e.Handled = true; // no empty tab: just the install question
                _ = InstallScriptFromUrl(nu.ToString());
                return;
            }
            // An extension asking for its pop-out window (Bitwarden's "pop out"): a small panel window, not a tab.
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var xu) && xu.Scheme == "chrome-extension"
                && Arctolite.Core.Apps.Browser.ExtensionPageShims.RouteWindow(e.Uri, e.WindowFeatures.HasSize, xu.Host)?.kind == "popout")
            {
                e.Handled = true;
                OpenFromPanel(xu.Host, e.Uri, true, e.WindowFeatures.HasSize ? e.WindowFeatures.Width : 0, e.WindowFeatures.HasSize ? e.WindowFeatures.Height : 0, t.Private && BrowserEngine.PrivateUsesProfile);
                return;
            }
            if (HandleNewWindow(t, e)) return; // 3.20: pop-up blocker and pop-up windows
            var deferral = e.GetDeferral();
            try
            {
                var nt = NewTab(null, activate: true, isPrivate: t.Private);
                nt.Url = e.Uri ?? "";
                if (nt.Init is not null) await nt.Init;
                if (nt.Core is not null) { e.NewWindow = nt.Core; e.Handled = true; }
            }
            catch (Exception ex) { Log.Info("New tab: " + ex.Message); }
            finally { deferral.Complete(); }
        };
        core.WindowCloseRequested += (_, _) => CloseTab(t);
        core.ProcessFailed += (_, e) => { if (t == _cur) { SetHtmlFullScreen(false); Toast("This page stopped working. Tap reload."); } };
        HookTabEvents(t, core); // 3.20: favicon, sound, history and live pictures for the tab strip and grid
        HookAutoHideTabs(t, core); // 3.20.1: its scroll reports
    }

    bool Allowed(string host) => host.Length > 0 && _s.AllowAdsOn.Any(a => host.Equals(a, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + a, StringComparison.OrdinalIgnoreCase));

    /// <summary>The page script, the YouTube ad skipper and the user scripts (again after scripts change: from the next page on).</summary>
    async Task AddScripts(Tab t)
    {
        var core = t.Core;
        if (core is null) return;
        foreach (var id in t.ScriptIds) { try { core.RemoveScriptToExecuteOnDocumentCreated(id); } catch { } }
        t.ScriptIds.Clear();
        var scripts = new List<string> { GlassScript, VideoWatchScript };
        if (_s.PullToRefresh) scripts.Add(PullToRefreshScript);
        if (_s.HideTabsWhileScrolling) scripts.Add(TabScrollScript); // 3.20.1
        if (_s.HideScrollBars) scripts.Add(ScrollBarScript);
        if (_s.BlockAds && _s.SkipYouTubeAds) scripts.Add(AdBlocker.YouTubeSkipper);
        if (_s.UserScripts) scripts.AddRange(UserScripts.Injections());
        foreach (var js in scripts)
        {
            try { t.ScriptIds.Add(await core.AddScriptToExecuteOnDocumentCreatedAsync(js)); }
            catch (Exception ex) { Log.Info("Page script: " + ex.Message); }
        }
    }

    async Task RefreshScripts() { foreach (var t in _tabs) await AddScripts(t); }

    System.Windows.Threading.DispatcherTimer? _scriptsTimer;
    /// <summary>A script saved a value: pages opened from now on see it (batched, so busy scripts don't thrash).</summary>
    void ScriptsChangedSoon()
    {
        if (_scriptsTimer is null)
        {
            _scriptsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _scriptsTimer.Tick += async (_, _) => { _scriptsTimer.Stop(); await RefreshScripts(); };
        }
        _scriptsTimer.Stop();
        _scriptsTimer.Start();
    }

    // ───────── the bars ─────────

    /// <summary>Expanded (address pill and toolbar) or compact (a small address pill), like Safari.</summary>
    void SetBars(bool show, bool fromPage = false)
    {
        if (_htmlFull) return;
        if (_editing) show = true;
        if (show && !fromPage) RevealTabs(); // 3.20.1: tab switch, new page, the address bar
        bool changed = show != _barsShown;
        _barsShown = show;
        if (!fromPage) try { _cur?.Core?.PostWebMessageAsString(show ? "bars:show" : "bars:hide"); } catch { }
        if (!changed) return;
        double to = show ? ExpandedH : CompactH;
        _expanded.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _compact.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        // Full screen, minimize, maximize and close stay at the top right in both bars.
        if (_winButtons is not null)
        {
            var into = show ? _winHost : _compactRight;
            if (_winButtons.Parent != into)
            {
                (_winButtons.Parent as Panel)?.Children.Remove(_winButtons);
                into.Children.Add(_winButtons);
            }
        }
        if (Anim.Reduced || double.IsNaN(_chrome.Height)) { _chrome.BeginAnimation(HeightProperty, null); _chrome.Height = to; return; }
        double from = _chrome.ActualHeight > 0 ? _chrome.ActualHeight : to;
        _chrome.BeginAnimation(HeightProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(170)) { EasingFunction = Anim.EaseOut, FillBehavior = FillBehavior.Stop });
        _chrome.Height = to;
    }

    void Progress(double f)
    {
        double full = Math.Max(0, _pill.ActualWidth - 36);
        _progress.BeginAnimation(WidthProperty, null);
        _progress.Width = f >= 1 ? 0 : full * f;
        _progress.Visibility = f >= 1 ? Visibility.Collapsed : Visibility.Visible;
    }

    void UpdateChrome()
    {
        var t = _cur;
        string host = "";
        if (t is not null && Uri.TryCreate(t.Url, UriKind.Absolute, out var u)) host = u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
        _host.Text = host.Length > 0 ? host : "Search or enter website"; // 3.20: the lock is the site button now
        _host.Foreground = host.Length > 0 ? _fg : _sub;
        bool fav = t is not null && t.Url.Length > 0 && BrowserData.Shared.IsBookmarked(t.Url);
        _star.GlyphText = fav ? "\uE735" : "\uE734"; // filled when it's a favorite
        AutomationProperties.SetName(_star, fav ? "Remove from favorites" : "Add to favorites");
        _star.ToolTip = fav ? "Remove from favorites" : "Add to favorites";
        _star.Visibility = !_editing && t is not null && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        _compactText.Text = host.Length > 0 ? host : "Arctolite Browser";
        if (t?.Private == true) { _host.Text = "Private · " + _host.Text; _compactText.Text = "Private · " + _compactText.Text; }
        _back.Opacity = t?.Core?.CanGoBack == true || t?.Return is not null || HasRestoredBack(t) ? 1 : 0.35;
        UpdateReturnPill();
        _forward.Opacity = t?.Core?.CanGoForward == true ? 1 : 0.35;
        _reload.GlyphText = t?.Loading == true ? "" : Glyph.Refresh;
        AutomationProperties.SetName(_reload, t?.Loading == true ? "Stop" : "Reload");
        Title = t is not null && t.Title.Length > 0 ? t.Title + " — Arctolite Browser" : "Arctolite Browser";
        OnChromeUpdated(); // 3.20: tab strip and the tab's picture
        UpdateFeatureChrome(); // 3.20
        UpdateToolbarChrome(); // 3.20.1
    }

    // ───────── typing an address ─────────

    void BeginEdit()
    {
        _editing = true;
        SetBars(true);
        _chrome.BeginAnimation(HeightProperty, null);
        _chrome.Height = double.NaN; // grows for the suggestions
        _host.Visibility = Visibility.Collapsed;
        _address.Visibility = Visibility.Visible;
        _address.Text = _cur?.Url ?? "";
        _note.Visibility = Visibility.Collapsed;
        _left.Visibility = _right.Visibility = Visibility.Collapsed;
        _cancel.Visibility = Visibility.Visible;
        _aa.Visibility = _reload.Visibility = _star.Visibility = _pipBtn.Visibility = Visibility.Collapsed;
        _address.Focus();
        _address.SelectAll();
        ShowSuggestions();
    }

    void EndEdit()
    {
        _editing = false;
        _address.Visibility = Visibility.Collapsed;
        _host.Visibility = Visibility.Visible;
        _left.Visibility = _right.Visibility = Visibility.Visible;
        _cancel.Visibility = Visibility.Collapsed;
        _aa.Visibility = _reload.Visibility = _star.Visibility = Visibility.Visible;
        _suggest.Visibility = Visibility.Collapsed;
        _suggest.Children.Clear();
        _chrome.Height = ExpandedH;
        _barsShown = true;
        try { _cur?.Core?.PostWebMessageAsString("bars:show"); } catch { }
        UpdateChrome();
        UpdatePip();
        _cur?.View.Focus();
        if (_pendingNote is { } note) { _pendingNote = null; Toast(note); }
    }

    void ShowSuggestions() => ShowOmnibox(); // 3.20: BrowserWindow.Omnibox.cs

    static bool LooksLikeUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" or "edge" ||
        !text.Contains(' ') && (text.Contains('.') && !text.EndsWith('.') || text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));

    string SearchUrl(string q) => _s.Search switch
    {
        SearchEngine.Bing => "https://www.bing.com/search?q=",
        SearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=",
        SearchEngine.Brave => "https://search.brave.com/search?q=",
        _ => "https://www.google.com/search?q=",
    } + Uri.EscapeDataString(q);

    /// <summary>Opens what was typed: an address, or a search.</summary>
    public void Go(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        string url = ResolveTyped(text); // 3.20: search shortcuts, localhost, IP addresses
        if (_editing) EndEdit();
        var t = _cur ?? NewTab(null);
        Navigate(t, url);
    }

    async void Navigate(Tab t, string url)
    {
        t.Url = url;
        if (t == _cur) { _start.Visibility = Visibility.Collapsed; if (!_frozenNow) t.View.Visibility = Visibility.Visible; UpdateChrome(); }
        if (t.Init is not null) await t.Init;
        try { t.Core?.Navigate(url); } catch (Exception ex) { Toast("Couldn't open that address: " + ex.Message); }
    }

    // ───────── start page ─────────

    void BuildStartPage()
    {
        var root = new StackPanel { MaxWidth = 900, Margin = new Thickness(28, 60, 28, 28), HorizontalAlignment = HorizontalAlignment.Center };
        AddStartSearch(root); // 3.20: a search box on the new tab page
        void Section(string title, IEnumerable<BrowserData.Entry> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var h = Ui.Text(title, 22, _fg, FontWeights.Bold);
            h.Margin = new Thickness(6, 18, 0, 12);
            root.Children.Add(h);
            var wrap = new WrapPanel();
            foreach (var e in list)
            {
                var url = e.Url;
                var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : url;
                var tile = new StackPanel { Width = 104, Margin = new Thickness(6, 0, 6, 16), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                var icon = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(18), Background = _pillFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center };
                icon.Child = new TextBlock { Text = host.Length > 0 ? char.ToUpperInvariant(host[0]).ToString() : "?", FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = _fg, FontFamily = Theme.DisplayFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                tile.Children.Add(icon);
                var name = Ui.Text(e.Title.Length > 0 ? e.Title : host, 12.5, _fg);
                name.TextAlignment = TextAlignment.Center;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.Margin = new Thickness(0, 6, 0, 0);
                tile.Children.Add(name);
                AutomationProperties.SetName(tile, e.Title.Length > 0 ? e.Title : host);
                tile.MouseLeftButtonUp += (_, _) => Go(url);
                wrap.Children.Add(tile);
            }
            root.Children.Add(wrap);
        }
        Section("Favorites", BrowserData.Shared.Bookmarks.Take(24));
        Section("Frequently Visited", BrowserData.Shared.Frequent(12));
        if (root.Children.Count == 0)
        {
            var hi = Ui.Text("Arctolite Browser", 30, _fg, FontWeights.Bold);
            hi.HorizontalAlignment = HorizontalAlignment.Center;
            root.Children.Add(hi);
            var sub = Ui.Text("Tap the address bar above to search or type a website.", 15, _sub, wrap: true);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            sub.Margin = new Thickness(0, 10, 0, 0);
            root.Children.Add(sub);
        }
        _start.Content = root;
    }

    // ───────── menus over the page: the live page is swapped for a picture while they're open ─────────

    int _freezeGen;

    async Task Freeze()
    {
        if (UseOverlay()) return; // 3.20.1: menus and sheets in their own window over the live page (BrowserWindow.Overlay.cs)
        if (_frozenNow) return;
        _frozenNow = true;
        int gen = ++_freezeGen;
        var t = _cur;
        if (t?.Core is not null && t.View.Visibility == Visibility.Visible)
        {
            var shot = await Capture(t);
            if (gen != _freezeGen || !_frozenNow) return; // thawed meanwhile: leave the live page showing
            if (shot is not null) { _frozen.Source = shot; _frozen.Visibility = Visibility.Visible; await PictureOnScreen(); if (gen != _freezeGen || !_frozenNow) return; } // 3.20.1: no black frame
            t.View.Visibility = Visibility.Hidden;
        }
    }

    void Thaw()
    {
        if (_overlay is not null) { HideOverlay(); return; } // 3.20.1: goes once nothing is open in it
        if (!_frozenNow || _menu.IsOpen || Sheets.IsOpen) return;
        _frozenNow = false;
        _freezeGen++;
        _frozen.Visibility = Visibility.Collapsed;
        _frozen.Source = null;
        if (_overview.Visibility != Visibility.Visible && _cur is { } t && t.Url.Length > 0) t.View.Visibility = Visibility.Visible;
    }

    static async Task<BitmapSource?> Capture(Tab t)
    {
        try
        {
            using var ms = new MemoryStream();
            await t.Core!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp; // 3.20: the full-size picture is only for the menu backdrop (tab pictures: BrowserWindow.Thumbs.cs)
        }
        catch { return null; }
    }

    async Task Menu(string? title, List<MenuItemSpec> items, FrameworkElement anchor)
    {
        await Freeze();
        if (!anchor.IsVisible && _aa.IsVisible) anchor = _aa; // 3.20.1: a button taken off the toolbar: from the ⋯ menu's place
        Rect r;
        try { r = anchor.TransformToAncestor(_root).TransformBounds(new Rect(anchor.RenderSize)); } catch { r = new Rect(20, ActualHeight - 140, 40, 40); }
        _menu.Show(title, items, r);
    }

    async Task<T?> Sheet<T>(Func<Task<T?>> show)
    {
        await Freeze();
        return await show(); // closing it thaws the page (AllClosed)
    }

    async Task PageMenu()
    {
        var t = _cur;
        var host = t?.Host ?? "";
        var items = new List<MenuItemSpec>();
        if (t?.Core is not null && t.Url.Length > 0)
        {
            items.Add(new("", "Bigger text", () => t.View.ZoomFactor = Math.Min(3, t.View.ZoomFactor + 0.1)));
            items.Add(new("", "Smaller text", () => t.View.ZoomFactor = Math.Max(0.3, t.View.ZoomFactor - 0.1)));
            if (Math.Abs(t.View.ZoomFactor - 1) > 0.01) items.Add(new("", $"Actual size ({t.View.ZoomFactor * 100:0}%)", () => t.View.ZoomFactor = 1));
            items.Add(new(Glyph.Search, "Find on page", OpenFind, Hint: "Ctrl+F"));
            AddFeatureMenuItems(items, t); // 3.20
            if (Arctolite.UI.Apps.AI.Suite.SuiteLink.Available && !t.Private && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !Translator.IsTranslated(t.Url))
            {
                var page = t.Url;
                items.Add(new(Glyph.Smart, "Ask Arctolite AI about this page", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutUrl(page)));
                items.Add(new(Glyph.Smart, "Summarise page", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutUrl(page, "Summarise this page.")));
                items.Add(new("\uE8C1", "Translate page with Arctolite AI", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.TranslatePage(page)));
            }
            if (Translator.IsTranslated(t.Url)) items.Add(new("\uE8C1", "Show original", ShowOriginal));
            else if (t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) items.Add(new("\uE8C1", "Translate to " + Translator.NameOf(Translator.Target(_s.TranslateTo)), TranslatePage));
            items.Add(new("\uE8A7", "Picture in picture", () => _ = PictureInPicture()));
            if (!t.Private) items.Add(new(Glyph.Pin, t.Pinned ? "Unpin tab" : "Pin tab", () => TogglePin(t)));
            if (host.Length > 0)
            {
                bool off = Allowed(host);
                items.Add(new("", off ? $"Block ads on {host}" : $"Allow ads on {host}", () =>
                {
                    if (off) _s.AllowAdsOn.RemoveAll(a => host.EndsWith(a, StringComparison.OrdinalIgnoreCase));
                    else _s.AllowAdsOn.Add(host.StartsWith("www.") ? host[4..] : host);
                    _saveQuietly();
                    t.Core.Reload();
                }));
            }
            items.Add(new("-", "-", null));
        }
        AddHiddenToolbarItems(items, t); // 3.20.1: what the toolbar no longer shows
        items.Add(new(Glyph.Home, "Home page", () => Go(_s.HomePage)));
        items.Add(new(Glyph.Download, "Downloads", () => _ = DownloadsSheet(), Hint: "Ctrl+J"));
        if (_s.RecentlyClosed.Count > 0) items.Add(new(Glyph.History, "Recently closed tabs…", () => _ = RecentlyClosedSheet()));
        items.Add(new("", "Extensions…", () => _ = ExtensionsSheet()));
        items.Add(new("", "User scripts…", () => _ = ScriptsSheet()));
        items.Add(new(_mode == "full" ? "" : "", _mode == "full" ? "Exit full screen" : "Full screen (hide the taskbar)", ToggleFullScreen));
        items.Add(new(Glyph.Settings, "Browser settings…", () => _ = SettingsSheet()));
        items.Add(new("", "Minimize", () => WindowState = WindowState.Minimized));
        items.Add(new(Glyph.Close, "Close Arctolite Browser", Close));
        await Menu(t?.Title is { Length: > 0 } title ? title : null, items, _aa);
    }

    async Task ShareMenu()
    {
        var t = _cur;
        if (t is null || t.Url.Length == 0) { Toast("Open a page first."); return; }
        bool saved = BrowserData.Shared.IsBookmarked(t.Url);
        await Menu(null, new List<MenuItemSpec>
        {
            new(Glyph.Copy, "Copy link", () => { try { Clipboard.SetText(t.Url); Toast("Link copied"); } catch { } }),
            new(saved ? "" : "", saved ? "Remove bookmark" : "Add bookmark", () => { BrowserData.Shared.ToggleBookmark(t.Title, t.Url); UpdateChrome(); Toast(saved ? "Bookmark removed" : "Bookmarked"); }),
            new(Glyph.NewWindow, "Open in your usual browser", () => FileOps.Open(t.Url, out _)),
            new("", "Print…", () => { try { t.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); } catch { } }),
        }, _share);
    }

    // ───────── bookmarks and history ─────────

    Task ShowBookmarks() => LibrarySheet(0); // 3.20: bookmark manager and history (BrowserWindow.Bookmarks.cs)

    // ───────── tab overview: every tab as a card; tap to open, swipe up or × to close ─────────

    readonly WrapPanel _cards = new() { HorizontalAlignment = HorizontalAlignment.Center };
    GlassButton? _privateBtn;
    bool _privateMode;

    void BuildOverviewChrome()
    {
        _overview.Background = new SolidColorBrush(Theme.IsDark ? Color.FromRgb(0x0C, 0x0C, 0x0E) : Color.FromRgb(0xE9, 0xE9, 0xEE));
        // Rows: the tab groups, the tabs, the buttons.
        _overview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _overview.RowDefinitions.Add(new RowDefinition());
        _overview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var groups = new ScrollViewer { Content = _groupBar, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Margin = new Thickness(16, 14, 16, 0) };
        HorizontalScroll.Enable(groups); // touch, touchpad swipes, wheel
        _overview.Children.Add(groups);
        var cardsScroll = new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(16, 12, 16, 16) };
        Grid.SetRow(cardsScroll, 1);
        _overview.Children.Add(cardsScroll);
        var bar = new Grid { Margin = new Thickness(16, 8, 16, 14) };
        _privateBtn = new GlassButton(Glyph.Hide, "Private", glyphSize: 15) { MinHeight = 48 };
        _privateBtn.Click += () => { _privateMode = !_privateMode; _privateBtn.SetAccent(_privateMode); FillCards(); };
        // Recently closed tabs (Ctrl+Shift+T reopens the last one).
        var closed = Round(Glyph.History, "Recently closed tabs", () => _ = RecentlyClosedSheet(), 48);
        closed.Margin = new Thickness(8, 0, 0, 0);
        _closedBtn = closed;
        var leftButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        leftButtons.Children.Add(_privateBtn);
        leftButtons.Children.Add(closed);
        var add = Round(Glyph.Add, "New tab", () =>
        {
            // Straight to the new tab (in the group showing), not first back to the tab you were on.
            _overview.Visibility = Visibility.Collapsed;
            if (!_htmlFull) _chrome.Visibility = Visibility.Visible;
            OpenNewTab(_privateMode);
            RememberTabs();
        }, 52);
        add.HorizontalAlignment = HorizontalAlignment.Center;
        var done = new GlassButton(null, "Done", accent: true) { HorizontalAlignment = HorizontalAlignment.Right, MinHeight = 48, MinWidth = 96 };
        done.Click += HideOverview;
        bar.Children.Add(leftButtons);
        bar.Children.Add(add);
        bar.Children.Add(done);
        Grid.SetRow(bar, 2);
        _overview.Children.Add(bar);
    }

    async Task ShowOverview()
    {
        CloseFind();
        if (_cur is { } t && t.Core is not null && t.View.Visibility == Visibility.Visible) await RefreshThumb(t, Arctolite.Core.Apps.Browser.ThumbReason.Overview); // 3.20: a fresh, small picture
        _privateMode = _cur?.Private == true;
        _privateBtn?.SetAccent(_privateMode);
        _overview.Visibility = Visibility.Visible;
        _chrome.Visibility = Visibility.Collapsed;
        FillCards();
        await PictureOnScreen(); // 3.20.1: the grid is on screen before the page's window goes (no black frame)
        if (_overview.Visibility != Visibility.Visible) return;
        foreach (var x in _tabs) x.View.Visibility = Visibility.Collapsed;
        _start.Visibility = Visibility.Collapsed;
    }

    void HideOverview()
    {
        _overview.Visibility = Visibility.Collapsed;
        if (!_htmlFull) _chrome.Visibility = Visibility.Visible;
        // Another tab group was chosen: its most recent tab (or a new one in it).
        var pick = _cur;
        if (!_privateMode && (pick is null || pick.Private || pick.Group != _group))
        {
            pick = _tabs.Where(x => !x.Private && x.Group == _group).OrderByDescending(x => x.LastUsed).FirstOrDefault();
            if (pick is null) { OpenNewTab(false); RememberTabs(); return; }
        }
        if (pick is not null) Activate(pick);
        RememberTabs();
    }

    void FillCards()
    {
        _cards.Children.Clear();
        FillGroups();
        double w = Math.Clamp((ActualWidth - 80) / Math.Max(2, Math.Floor(ActualWidth / 300)), 200, 360);
        foreach (var t in _tabs.Where(x => x.Private == _privateMode && (_privateMode || x.Group == _group)))
        {
            var tab = t;
            var card = new Grid { Width = w, Height = w * 1.25 + 34, Margin = new Thickness(10), Cursor = Cursors.Hand, RenderTransform = new TranslateTransform() };
            var shot = new Border { CornerRadius = new CornerRadius(18), ClipToBounds = true, Height = w * 1.25, VerticalAlignment = VerticalAlignment.Top, Background = Theme.GlassFill, BorderThickness = new Thickness(tab == _cur ? 3 : 1), BorderBrush = tab == _cur ? Theme.AccentBrush : Theme.GlassStroke };
            if (tab.Shot is not null) shot.Child = new Image { Source = tab.Shot, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
            else shot.Child = ThumbPlaceholder(tab, 40); // 3.20: the site's icon until its page is captured
            card.Children.Add(shot);
            var name = Ui.Text(tab.Title.Length > 0 ? tab.Title : tab.Url.Length > 0 ? tab.Url : "Start Page", 13, _fg, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Bottom;
            name.Margin = new Thickness(6, 0, 6, 6);
            card.Children.Add(name);
            var x = Round(Glyph.Close, "Close tab", () => { CloseTab(tab); FillCards(); }, 36);
            x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(0, 8, 8, 0);
            card.Children.Add(x);
            // Pinned, or asleep to save memory: small badges in the corner.
            var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 8, 0, 0), IsHitTestVisible = false };
            if (tab.Pinned) badges.Children.Add(Badge(Glyph.Pin, "Pinned"));
            if (tab.Sleeping || tab.Suspended) badges.Children.Add(Badge(Glyph.Sleep, "Asleep"));
            card.Children.Add(badges);
            AutomationProperties.SetName(card, name.Text);
            // Tap to open; swipe up to close.
            // Touch and hold (or right-click): pin, move to a group, close.
            Point down = default;
            bool dragging = false, held = false;
            var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            hold.Tick += (_, _) =>
            {
                hold.Stop();
                held = true;
                dragging = false;
                card.ReleaseMouseCapture();
                ((TranslateTransform)card.RenderTransform).Y = 0;
                _ = CardMenu(tab, card);
            };
            card.MouseRightButtonUp += (_, e) => { e.Handled = true; if (!held) _ = CardMenu(tab, card); };
            card.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is DependencyObject d && IsInside(d, x)) return; down = e.GetPosition(_overview); dragging = true; held = false; hold.Start(); card.CaptureMouse(); };
            card.MouseMove += (_, e) =>
            {
                if (!dragging) return;
                var p = e.GetPosition(_overview);
                if ((p - down).Length > 10) hold.Stop();
                ((TranslateTransform)card.RenderTransform).Y = Math.Min(0, p.Y - down.Y);
            };
            card.MouseLeftButtonUp += (_, e) =>
            {
                hold.Stop();
                if (held) { held = false; return; }
                if (!dragging) return;
                dragging = false;
                card.ReleaseMouseCapture();
                double dy = e.GetPosition(_overview).Y - down.Y, dx = e.GetPosition(_overview).X - down.X;
                if (dy < -90) { CloseTab(tab); FillCards(); return; }
                ((TranslateTransform)card.RenderTransform).Y = 0;
                if (Math.Abs(dy) < 12 && Math.Abs(dx) < 12) { _cur = tab; HideOverview(); }
            };
            _cards.Children.Add(card);
        }
        if (_cards.Children.Count == 0)
        {
            var t = Ui.Text(_privateMode ? "No private tabs. Tap + for one: it keeps no history, cookies or data." : _group.Length > 0 ? $"No tabs in “{_group}” yet. Tap + for one." : "No tabs.", 16, _sub, wrap: true);
            t.Margin = new Thickness(20, 80, 20, 0);
            _cards.Children.Add(t);
        }
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var x = d; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x)) if (x == parent) return true;
        return false;
    }

    // ───────── extensions ─────────

    async Task ExtensionsSheet()
    {
        // Extensions belong to the normal profile, never a private tab's throwaway one.
        var t = _tabs.FirstOrDefault(x => !x.Private && x == _cur) ?? _tabs.FirstOrDefault(x => !x.Private && !x.Sleeping) ?? _tabs.FirstOrDefault(x => !x.Private) ?? NewTab(null);
        Wake(t);
        if (t.Init is not null) await t.Init;
        if (t.Core is null) { Toast("The browser engine isn't ready."); return; }
        var profile = t.Core.Profile;
        List<(CoreWebView2BrowserExtension ext, BrowserEngine.ExtensionInfo info)> installed;
        try { installed = await BrowserEngine.ListAsync(profile); }
        catch (Exception ex) { Toast("Extensions aren't available: " + ex.Message); return; }
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Extensions", "Chrome and Edge extensions. Most that work inside pages (dark modes, YouTube tools, blockers) run here; some need features only full browsers have."));
            var list = new StackPanel();
            foreach (var (ext, info) in installed)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var more = new GlassButton(Glyph.More, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
                AutomationProperties.SetName(more, info.Name + " options");
                more.Click += () => done(() => ExtensionMenu(ext, info));
                DockPanel.SetDock(more, Dock.Right);
                row.Children.Add(more);
                var sw = new ToggleSwitch(ext.IsEnabled) { Margin = new Thickness(0, 0, 10, 0) };
                AutomationProperties.SetName(sw, info.Name + " on or off");
                sw.Toggled += async on => { try { await ext.EnableAsync(on); await BrowserEngine.RememberEnabledAsync(ext.Id, on); await RefreshExtensionBar(); } catch (Exception ex) { Toast(ex.Message); } };
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var open = new GlassButton("", info.Name, glyphSize: 15) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 48, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                open.ToolTip = info.Popup is not null ? "Open its panel" : "Its settings";
                open.Click += () => done(() => OpenExtensionPage(info, popup: info.Popup is not null));
                row.Children.Add(open);
                list.Children.Add(row);
            }
            if (installed.Count == 0) list.Children.Add(Ui.Text("No extensions yet.", 14, Theme.SubText));
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(200, ActualHeight * 0.35), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var sug = Ui.Text("Add with one tap", 14, Theme.SubText, FontWeights.SemiBold);
            sug.Margin = new Thickness(0, 14, 0, 6);
            root.Children.Add(sug);
            var wrap = new WrapPanel();
            foreach (var (name, id, what) in BrowserEngine.Suggested)
            {
                if (Arctolite.Core.Apps.Browser.DarkPages.IsInstalled(id, name, installed.Select(i => (i.info.Id, i.info.Name, i.info.StoreId)))) continue;
                var b = new GlassButton(Glyph.Add, name, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 44 };
                b.ToolTip = what;
                b.Click += () => done(() => Install(profile, () => BrowserEngine.InstallFromStoreAsync(profile, id, edge: false), name));
                wrap.Children.Add(b);
            }
            root.Children.Add(wrap);
            var us = Ui.Text("Userscripts (for Tampermonkey)", 14, Theme.SubText, FontWeights.SemiBold);
            us.Margin = new Thickness(0, 8, 0, 2);
            root.Children.Add(us);
            var usHint = Ui.Text("AdGuard's official scripts. Adds Tampermonkey first if needed; you confirm the install in Tampermonkey.", 12.5, Theme.SubText, wrap: true);
            usHint.Margin = new Thickness(0, 0, 0, 6);
            root.Children.Add(usHint);
            var usWrap = new WrapPanel();
            foreach (var s in Arctolite.Core.Apps.Browser.TampermonkeyScripts.Official)
            {
                var b = new GlassButton(Glyph.Add, s.Name, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 44 };
                b.ToolTip = s.What;
                AutomationProperties.SetName(b, "Install " + s.Name + " in Tampermonkey");
                b.Click += () => done(() => InstallWithTampermonkey(profile, s));
                usWrap.Children.Add(b);
            }
            root.Children.Add(usWrap);
            var link = new GlassButton("", "From a store link…");
            link.Click += () => done(async () =>
            {
                var text = await Sheet(() => Sheets.Prompt("Add an extension", "Paste its Chrome Web Store or Edge Add-ons link", "", "Add"));
                if (string.IsNullOrWhiteSpace(text)) return;
                if (BrowserEngine.ParseStoreLink(text) is not { } p) { Toast("That doesn't look like a Chrome Web Store or Edge Add-ons link."); return; }
                await Install(profile, () => BrowserEngine.InstallFromStoreAsync(profile, p.id, p.edge), "The extension");
            });
            var file = new GlassButton(Glyph.FolderOpen, "From a file…");
            file.Click += () => done(async () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Extensions (*.crx;*.zip)|*.crx;*.zip|All files|*.*", Title = "Choose an extension package" };
                if (dlg.ShowDialog(this) != true) return;
                await Install(profile, () => BrowserEngine.InstallFromPathAsync(profile, dlg.FileName), Path.GetFileNameWithoutExtension(dlg.FileName));
            });
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(link, file, ok));
            return root;
        }, 640));
        if (action is not null) await action();
    }

    async Task Install(CoreWebView2Profile profile, Func<Task<CoreWebView2BrowserExtension>> install, string name)
    {
        Toast($"Adding {name}…");
        try
        {
            var ext = await install();
            Toast($"{ext.Name} added. Its button is in the bar.");
            _cur?.Core?.Reload();
            if (BrowserEngine.AllowsPrivate(ext.Id)) await BrowserEngine.ApplyPrivateAllowAsync(ext.Id, true); // an open private session gets it too
            await RefreshExtensionBar();
            if (Arctolite.Core.Apps.Browser.KnownExtensions.PasswordManager(ext.Id, ext.Name, null) == Arctolite.Core.Apps.Browser.PasswordManagerKind.ICloudPasswords) await CheckICloudForWindows();
        }
        catch (Exception ex) { Toast($"Couldn't add {name}: {ex.Message}"); }
    }

    async Task ExtensionMenu(CoreWebView2BrowserExtension ext, BrowserEngine.ExtensionInfo info, FrameworkElement? anchor = null)
    {
        var items = new List<MenuItemSpec>();
        if (info.Popup is not null) items.Add(new("", "Open its panel", () => OpenExtensionPage(info, popup: true)));
        if (info.Options is not null) items.Add(new(Glyph.Settings, "Settings", () => OpenExtensionPage(info, popup: false)));
        var profile = _tabs.FirstOrDefault(x => !x.Private && x.Core is not null)?.Core?.Profile;
        if (info.StoreId is { } id && profile is not null) items.Add(new(Glyph.Refresh, "Update", () => _ = Install(profile, () => BrowserEngine.InstallFromStoreAsync(profile, id, info.Edge), info.Name)));
        if (info.Folder.Length > 0)
        {
            bool inPrivate = BrowserEngine.AllowsPrivate(info.Id);
            items.Add(new(Glyph.Hide, inPrivate ? "Allowed in private tabs ✓ (tap to turn off)" : "Allow in private tabs", async () =>
            {
                await BrowserEngine.SetAllowPrivateAsync(info.Id, !inPrivate);
                Toast(!inPrivate ? info.Name + " also runs in private tabs (its data there is deleted when they close)" : info.Name + " is off in private tabs");
            }));
        }
        if (Arctolite.Core.Apps.Browser.KnownExtensions.PasswordManager(info.Id, info.Name, info.StoreId) == Arctolite.Core.Apps.Browser.PasswordManagerKind.ICloudPasswords)
            items.Add(new("\uE8D7", "Open the iCloud Passwords app", () => _ = OpenICloudApp(null)));
        bool hidden = _s.HiddenExtensionButtons.Contains(info.Id);
        if (info.Popup is not null)
            items.Add(new(hidden ? "\uE718" : "\uE77A", hidden ? "Show its button in the bar" : "Hide its button (keep the extension)", () =>
            {
                if (hidden) _s.HiddenExtensionButtons.Remove(info.Id); else _s.HiddenExtensionButtons.Add(info.Id);
                _saveQuietly();
                _ = RefreshExtensionBar();
                Toast(hidden ? info.Name + " is back in the bar" : info.Name + " still works; its button is in the puzzle menu");
            }));
        items.Add(new(Glyph.Delete, "Uninstall extension…", async () =>
        {
            if (!await Sheet(() => Sheets.Confirm($"Uninstall {info.Name}?", "The extension and its settings are removed from Arctolite Browser. To keep it and just tidy the bar, choose “Hide its button” instead.", "Uninstall", danger: true))) return;
            try { await BrowserEngine.RemoveAsync(ext); _s.HiddenExtensionButtons.Remove(info.Id); _saveQuietly(); Toast(info.Name + " uninstalled"); await RefreshExtensionBar(); } catch (Exception ex) { Toast(ex.Message); }
        }, Danger: true));
        await Menu(info.Name, items, anchor ?? _aa);
    }

    /// <summary>An extension's panel (its toolbar popup) in a small window, or its settings page in a tab.</summary>
    Task OpenExtensionPage(BrowserEngine.ExtensionInfo info, bool popup, FrameworkElement? anchor = null)
    {
        var page = popup ? info.Popup : info.Options ?? info.Popup;
        if (page is null) { Toast(info.Name + " has no panel or settings page."); return Task.CompletedTask; }
        var url = $"chrome-extension://{info.Id}/{page.TrimStart('/')}";
        if (!popup) { NewTab(url); return Task.CompletedTask; }
        // On a private tab: the private session's own copy of the extension (when it's allowed there).
        bool forPrivate = _cur?.Private == true;
        if (forPrivate && !(BrowserEngine.PrivateUsesProfile && BrowserEngine.AllowsPrivate(info.Id)))
        {
            Toast(BrowserEngine.AllowsPrivate(info.Id) ? info.Name + " works in private tabs opened from now on (close all private tabs, then open a new one)." : info.Name + " is off in private tabs (Extensions › ··· › Allow in private tabs).");
            return Task.CompletedTask;
        }
        // Just under its button in the bar, like a browser's extension panel.
        var w = NewPanel(url, info.Name, info.Id, popout: false, forPrivate);
        double pw = 400, ph = Math.Max(200, Math.Min(600, ActualHeight - _chrome.ActualHeight - 40));
        double right = ActualWidth - 12;
        try { if (anchor is not null) right = anchor.TransformToAncestor(this).Transform(new Point(anchor.ActualWidth, 0)).X; } catch { }
        w.Width = pw; w.Height = ph;
        w.Left = Left + Math.Clamp(right - pw, 8, Math.Max(8, ActualWidth - pw - 8));
        w.Top = Top + _chrome.ActualHeight + 6;
        w.Show();
        return Task.CompletedTask;
    }

    /// <summary>
    /// A button in the bar for each extension that has a panel (AdGuard, Dark Reader, Enhancer for YouTube…), with its own
    /// icon: tap it for the extension's panel, where its per-site switches are. More than five: the puzzle button lists them.
    /// </summary>
    async Task RefreshExtensionBar()
    {
        try
        {
            var t = _tabs.FirstOrDefault(x => !x.Private && !x.Sleeping);
            if (t?.Init is not null) await t.Init;
            if (t?.Core is null) return;
            var list = await BrowserEngine.ListAsync(t.Core.Profile);
            foreach (var (_, inf) in list) _extNames[inf.Id] = inf.Name;
            await RefreshPasswordHelpers(list);
            var dr = list.FirstOrDefault(x => Arctolite.Core.Apps.Browser.DarkPages.IsDarkReader(x.info.Id, x.info.Name, x.info.StoreId));
            _darkReader = dr.ext is null ? null : dr;
            ApplyPageScheme();
            UpdateMoon();
            _extBar.Children.Clear();
            foreach (var (ext, info) in list.Where(x => x.ext.IsEnabled && x.info.Popup is not null && !_s.HiddenExtensionButtons.Contains(x.info.Id)).Take(5))
            {
                var b = new GlassButton(" ", null, circle: true) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46, BorderThickness = new Thickness(0) };
                b.SetRest(Brushes.Transparent);
                AutomationProperties.SetName(b, info.Name);
                b.ToolTip = info.Name;
                b.Tag = info.Id;
                var iconPath = BrowserEngine.IconPath(info.Folder);
                FrameworkElement face;
                try
                {
                    if (iconPath is null) throw new FileNotFoundException();
                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.UriSource = new Uri(iconPath); bmp.DecodePixelWidth = 48; bmp.EndInit(); bmp.Freeze();
                    face = new Image { Source = bmp, Width = 22, Height = 22 };
                    RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);
                }
                catch { face = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 18, Foreground = _fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
                b.SetIcon(face);
                var i = info;
                // Tap: its panel. Right-click or touch and hold: hide the button, settings, uninstall.
                bool held = false;
                var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
                hold.Tick += (_, _) => { hold.Stop(); held = true; b.ReleaseMouseCapture(); _ = ExtensionMenu(ext, i, b); };
                Point holdAt = default;
                b.PreviewMouseLeftButtonDown += (_, e) => { held = false; holdAt = e.GetPosition(b); hold.Start(); };
                b.PreviewMouseMove += (_, e) => { if (hold.IsEnabled && (e.GetPosition(b) - holdAt).Length > 10) hold.Stop(); };
                b.PreviewMouseLeftButtonUp += (_, _) => hold.Stop();
                b.MouseLeave += (_, _) => hold.Stop();
                b.MouseRightButtonUp += (_, e) => { if (held) e.Handled = true; }; // the press-and-hold right-click after a hold: menu already open
                b.Click += () => { if (held) { held = false; return; } _ = OpenExtensionPage(i, popup: true, anchor: b); };
                b.MouseRightButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; _ = ExtensionMenu(ext, i, b); };
                _extBar.Children.Add(b);
            }
        }
        catch (Exception ex) { Log.Info("Extension buttons: " + ex.Message); }
    }

    // ───────── user scripts ─────────

    DateTime _lastInstallAsk;

    async Task InstallScriptFromUrl(string url)
    {
        // A page can't pile up install questions: one at a time, a few seconds apart.
        if (Sheets.IsOpen || DateTime.UtcNow - _lastInstallAsk < TimeSpan.FromSeconds(3)) return;
        _lastInstallAsk = DateTime.UtcNow;
        string code;
        try { code = await UserScripts.Download(url); }
        catch (Exception ex) { Toast("Couldn't download the script: " + ex.Message); return; }
        var meta = UserScripts.Meta(code);
        var name = meta.FirstOrDefault(m => m.key == "name").value;
        if (string.IsNullOrWhiteSpace(name)) { Toast("That file isn't a user script."); return; }
        var all = meta.Where(m => m.key is "match" or "include").Select(m => m.value).ToList();
        var matches = string.Join(", ", all.Take(12)) + (all.Count > 12 ? $" and {all.Count - 12} more" : "");
        if (all.Any(x => x is "*" or "<all_urls>" or "*://*/*" or "http*://*/*" or "https://*/*")) matches = "EVERY website (" + matches + ")";
        bool ok = await Sheet(() => Sheets.Confirm($"Install “{name}”?",
            (meta.FirstOrDefault(m => m.key == "description").value is { Length: > 0 } d ? d + "\n\n" : "") + "Runs on: " + (matches.Length > 0 ? matches : "every page") +
            "\n\nOnly install scripts you trust: a script can read and change the pages it runs on.", "Install"));
        if (!ok) return;
        try { UserScripts.Install(code, url); await RefreshScripts(); Toast($"“{name}” installed. Reload a page to use it."); }
        catch (Exception ex) { Toast(ex.Message); }
    }

    async Task ScriptsSheet()
    {
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("User scripts", "Like Tampermonkey: open any .user.js link (Greasy Fork, OpenUserJS) and it offers to install. Scripts run on the pages they name."));
            var list = new StackPanel();
            foreach (var s in UserScripts.All())
            {
                var file = s.File;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var del = new GlassButton(Glyph.Delete, null, circle: true, glyphSize: 13) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
                AutomationProperties.SetName(del, "Remove " + s.Name);
                del.Click += () => done(async () => { UserScripts.Remove(file); await RefreshScripts(); Toast(s.Name + " removed"); });
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                var sw = new ToggleSwitch(s.Enabled) { Margin = new Thickness(0, 0, 10, 0) };
                sw.Toggled += async on => { UserScripts.SetEnabled(file, on); await RefreshScripts(); };
                AutomationProperties.SetName(sw, s.Name + " on or off");
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(Ui.Text(s.Name + (s.Version.Length > 0 ? "  " + s.Version : ""), 15, Theme.Text, FontWeights.SemiBold));
                if (s.Description.Length > 0) { var dsc = Ui.Text(s.Description, 12.5, Theme.SubText); dsc.TextTrimming = TextTrimming.CharacterEllipsis; info.Children.Add(dsc); }
                row.Children.Add(info);
                list.Children.Add(row);
            }
            if (list.Children.Count == 0) list.Children.Add(Ui.Text("No scripts yet.", 14, Theme.SubText));
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(200, ActualHeight * 0.45), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var find = new GlassButton(Glyph.Search, "Find scripts");
            find.Click += () => done(() => { Go("https://greasyfork.org"); return Task.CompletedTask; });
            var file2 = new GlassButton(Glyph.FolderOpen, "From a file…");
            file2.Click += () => done(async () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "User scripts (*.user.js;*.js)|*.user.js;*.js", Title = "Choose a user script" };
                if (dlg.ShowDialog(this) != true) return;
                try { var n = UserScripts.Install(await File.ReadAllTextAsync(dlg.FileName), null); await RefreshScripts(); Toast($"“{n}” installed. Reload a page to use it."); }
                catch (Exception ex) { Toast(ex.Message); }
            });
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(find, file2, ok));
            return root;
        }, 620));
        if (action is not null) await action();
    }

    // ───────── settings ─────────

    async Task SettingsSheet()
    {
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Browser settings"));
            var body = new StackPanel();
            void Switch(string text, string? sub, bool value, Action<bool> set)
            {
                var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                var sw = new ToggleSwitch(value);
                sw.Toggled += v => { set(v); _saveQuietly(); };
                AutomationProperties.SetName(sw, text);
                DockPanel.SetDock(sw, Dock.Right);
                d.Children.Add(sw);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.Text(text, 15));
                if (sub is not null) sp.Children.Add(Ui.Text(sub, 12, Theme.SubText, wrap: true));
                d.Children.Add(sp);
                body.Children.Add(d);
            }
            var engLabel = Ui.Text("Search with", 15);
            engLabel.Margin = new Thickness(0, 4, 0, 6);
            body.Children.Add(engLabel);
            var engines = new ChoiceChips(new[] { "Google", "Bing", "DuckDuckGo", "Brave" }, (int)_s.Search);
            engines.SelectionChanged += i => { _s.Search = (SearchEngine)i; _saveQuietly(); };
            body.Children.Add(engines);
            void Label(string text) { var l = Ui.Text(text, 15); l.Margin = new Thickness(0, 14, 0, 6); body.Children.Add(l); }
            Label("Bar look");
            var looks = new LookChooser(Looks.FromBrowser(_s.Look));
            looks.Chosen += l =>
            {
                _s.Look = Looks.ToBrowser(l);
                _saveQuietly();
                ApplyLook();
            };
            body.Children.Add(looks);
            Label("Home page");
            var homeText = Ui.Text(_s.HomePage, 13, Theme.SubText);
            homeText.TextTrimming = TextTrimming.CharacterEllipsis;
            body.Children.Add(homeText);
            var homeRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            GlassButton Small(string text, Action act) { var b = new GlassButton(null, text) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 42 }; b.Click += act; homeRow.Children.Add(b); return b; }
            Small("Google", () => { _s.HomePage = "https://www.google.com/"; homeText.Text = _s.HomePage; _saveQuietly(); });
            var curUrl = _cur?.Url ?? "";
            if (curUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                Small("Use this page", () => { _s.HomePage = curUrl; homeText.Text = curUrl; _saveQuietly(); });
            Small("Type an address…", () => done(async () =>
            {
                var u = await Sheet(() => Sheets.Prompt("Home page", "Address", _s.HomePage, "Save"));
                if (u is null) return;
                if (!u.Contains("://")) u = "https://" + u.Trim();
                if (Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme is "http" or "https") { _s.HomePage = x.ToString(); _saveQuietly(); Toast("Home page set"); }
                else Toast("That isn't a web address.");
            }));
            body.Children.Add(homeRow);
            Label("New tabs open");
            var nt = new ChoiceChips(new[] { "My favorites", "The home page", "An address of my own" }, (int)_s.NewTab);
            nt.SelectionChanged += i =>
            {
                if (i == 2)
                {
                    done(async () =>
                    {
                        var u = await Sheet(() => Sheets.Prompt("New tab page", "Address", _s.NewTabUrl.Length > 0 ? _s.NewTabUrl : _cur?.Url ?? "", "Save"));
                        if (u is null) return;
                        if (!u.Contains("://")) u = "https://" + u.Trim();
                        if (Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme is "http" or "https") { _s.NewTabUrl = x.ToString(); _s.NewTab = NewTabPage.Custom; _saveQuietly(); Toast("New tabs open " + x.Host); }
                        else Toast("That isn't a web address.");
                    });
                    return;
                }
                _s.NewTab = (NewTabPage)i;
                _saveQuietly();
            };
            body.Children.Add(nt);
            Switch("Block ads and trackers", $"Built in, with the EasyList, EasyPrivacy and Peter Lowe lists ({AdBlocker.RuleCount:N0} rules" + (AdBlocker.Updated is { } u ? ", updated " + u.ToString("d", CultureInfo.CurrentCulture) : "") + "). Turn it off for one site in the page menu.", _s.BlockAds, v => { _s.BlockAds = v; _ = RefreshScripts(); });
            Switch("Skip YouTube video ads", "Fast-forwards the ads inside YouTube videos and presses Skip.", _s.SkipYouTubeAds, v => { _s.SkipYouTubeAds = v; _ = RefreshScripts(); });
            Switch("User scripts", "Run the scripts in Page menu › User scripts.", _s.UserScripts, v => { _s.UserScripts = v; _ = RefreshScripts(); });
            Switch("Let extensions talk to Windows apps", "Experimental. Extensions such as iCloud Passwords reach their Windows app (iCloud for Windows) through Arctolite, the way Chrome lets them. Only apps that registered for that extension; Arctolite doesn't read what they exchange.", _s.NativeAppBridge, v => { _s.NativeAppBridge = v; _ = RefreshExtensionBar(); });
            if (_darkReader is not null)
            {
                Switch("Dark websites (built in)", DarkReaderOn
                    ? "Stands aside while the Dark Reader extension is on, so pages aren't darkened twice."
                    : "Sites that offer a dark look use it when Arctolite Browser is dark (Dark Reader is off).", _s.DarkPages, SetBuiltInDark);
                var drSettings = new GlassButton(Glyph.Settings, "Dark Reader settings", glyphSize: 14) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), MinHeight = 44 };
                drSettings.Click += () => done(() => OpenDarkReaderSettings());
                body.Children.Add(drSettings);
            }
            else Switch("Dark websites", "Sites that offer a dark look use it when Arctolite Browser is dark. Also the moon button in the bar. For every site, there's the Dark Reader extension (Extensions).", _s.DarkPages, SetBuiltInDark);
            Switch("Fade scroll bars", "Scroll bars disappear five seconds after you stop scrolling.", _s.HideScrollBars, v => { _s.HideScrollBars = v; _ = RefreshScripts(); });
            Switch("Open in full screen", "Covers the taskbar too. Switch any time with the full screen button, the page menu or F11 (the browser remembers).", WindowButtons.StartsFullScreen("browser"), v => WindowButtons.RememberFullScreen("browser", v));
            TabLayoutSetting(body); // 3.20: tab strip or tab button
            ToolbarSettings(body, done); // 3.20.1: hide tabs while scrolling, customize toolbar
            Switch("Pull down to reload", "On a touchscreen, pull down at the top of a page and let go to reload it.", _s.PullToRefresh, v => { _s.PullToRefresh = v; _ = RefreshScripts(); });
            Label("Sleeping tabs");
            body.Children.Add(Ui.Text("Tabs you haven't looked at for a while are frozen, then unloaded, to save memory. They come back when you open them.", 12, Theme.SubText, wrap: true));
            int[] sleepMins = { 0, 15, 30, 60, 120 };
            var sleep = new ChoiceChips(new[] { "Never", "15 min", "30 min", "1 hour", "2 hours" }, Math.Max(0, Array.IndexOf(sleepMins, _s.SleepTabsMinutes))) { Margin = new Thickness(0, 6, 0, 0) };
            sleep.SelectionChanged += i => { _s.SleepTabsMinutes = sleepMins[i]; _saveQuietly(); };
            body.Children.Add(sleep);
            Label("Close tabs automatically");
            var closeOld = new ChoiceChips(new[] { "Never", "After a day", "After a week", "After a month" }, (int)_s.CloseTabsAfter);
            closeOld.SelectionChanged += i => { _s.CloseTabsAfter = (CloseOldTabs)i; _saveQuietly(); TabTick(); };
            body.Children.Add(closeOld);
            DownloadSettings(body, Label, Switch, done); // 3.20 (BrowserWindow.Downloads.cs)
            Label("Translate pages to");
            var langBtn = new GlassButton("\uE8C1", Translator.NameOf(Translator.Target(_s.TranslateTo)) + (_s.TranslateTo.Length == 0 ? " (Windows' language)" : "")) { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 42 };
            langBtn.Click += () => done(async () =>
            {
                var options = new List<(string, string)> { ("\uE909", "Windows' language (" + Translator.NameOf(Translator.FromCulture(CultureInfo.CurrentUICulture)) + ")") };
                options.AddRange(Translator.Languages.Select(l => ("\uE8C1", l.name)));
                int i = await Sheet(() => Sheets.Pick("Translate pages to", options));
                if (i < 0) return;
                _s.TranslateTo = i == 0 ? "" : Translator.Languages[i - 1].code;
                _saveQuietly();
                Toast("Pages translate to " + Translator.NameOf(Translator.Target(_s.TranslateTo)));
            });
            body.Children.Add(langBtn);
            AddFeatureSettings(body, done); // 3.20: start-up, address bar, bookmarks, privacy, autofill, zoom
            root.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(260, ActualHeight * 0.6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var update = new GlassButton(Glyph.Refresh, "Update ad lists");
            update.Click += () => done(async () => { Toast("Updating the ad lists…"); bool ok = await AdBlocker.UpdateNow(); Toast(ok ? $"Ad lists updated ({AdBlocker.RuleCount:N0} rules)." : "Some lists couldn't be downloaded. Check your connection."); });
            var clear = new GlassButton(Glyph.Delete, "Clear browsing data…");
            clear.Click += () => done(ClearData);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(update, clear, ok));
            return root;
        }, 640));
        if (action is not null) await action();
    }

    Task ClearData() => ClearDataDialog(); // 3.20: time ranges and kinds (BrowserWindow.SiteSettings.cs)

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && _menu.IsOpen) { _menu.Close(); e.Handled = true; return; } // a right-click menu first
        // 3.20, one order: tabs (BrowserWindow.TabStrip.cs), then page features (BrowserWindow.Features.cs), then the rest below.
        if (TabShortcutKey(key, mods) || FeatureKey(e, key, mods)) { e.Handled = true; return; }
        // An extension's own shortcut (Bitwarden: Ctrl+Shift+L fills from its panel), unless the browser uses that key.
        bool reserved = ctrl && (mods.HasFlag(ModifierKeys.Shift) ? key is Key.T or Key.N : key is Key.T or Key.F or Key.J or Key.W or Key.L or Key.D or Key.Tab);
        if ((ctrl || mods.HasFlag(ModifierKeys.Alt)) && !reserved && !Sheets.IsOpen && TryExtensionShortcut(e)) { e.Handled = true; return; }
        switch (key)
        {
            case Key.T when ctrl && mods.HasFlag(ModifierKeys.Shift): ReopenLast(); break;
            case Key.T when ctrl: OpenNewTab(false); break;
            case Key.F when ctrl: OpenFind(); break;
            case Key.F3: if (_findOpen) FindStep(!mods.HasFlag(ModifierKeys.Shift)); else OpenFind(); break;
            case Key.J when ctrl: _ = DownloadsSheet(); break;
            case Key.N when ctrl && mods.HasFlag(ModifierKeys.Shift): OpenNewTab(true); break;
            case Key.W when ctrl: if (_cur is not null) CloseTab(_cur); break;
            case Key.L when ctrl: BeginEdit(); break;
            case Key.D when ctrl: if (_cur is { Url.Length: > 0 } c) { BrowserData.Shared.ToggleBookmark(c.Title, c.Url); UpdateChrome(); Toast(BrowserData.Shared.IsBookmarked(c.Url) ? "Bookmarked" : "Bookmark removed"); } break;
            case Key.Tab when ctrl:
                if (_tabs.Count > 1 && _cur is not null) { int i = _tabs.IndexOf(_cur); Activate(_tabs[(i + (mods.HasFlag(ModifierKeys.Shift) ? _tabs.Count - 1 : 1)) % _tabs.Count]); }
                break;
            case Key.F11: ToggleFullScreen(); break;
            case Key.F5: _cur?.Core?.Reload(); break;
            case Key.Left when mods == ModifierKeys.Alt: if (_cur?.Core?.CanGoBack == true) _cur.Core.GoBack(); break;
            case Key.Right when mods == ModifierKeys.Alt: if (_cur?.Core?.CanGoForward == true) _cur.Core.GoForward(); break;
            case Key.Escape when _editing: EndEdit(); break;
            case Key.Escape when _findOpen: CloseFind(); break;
            case Key.Escape when _overview.Visibility == Visibility.Visible: HideOverview(); break;
            case Key.Escape when _htmlFull: try { _ = _cur?.Core?.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen()"); } catch { } SetHtmlFullScreen(false); break;
            default: return;
        }
        e.Handled = true;
    }
}
