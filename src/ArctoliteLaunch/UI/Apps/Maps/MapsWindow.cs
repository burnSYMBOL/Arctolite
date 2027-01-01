using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Maps;
using Arctolite.Services;
using Arctolite.UI.Apps.News;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// One Arctolite Maps window. Google Maps' website fills the middle (pinch, pan and its own controls work with touch
/// as on a phone); around it sit Arctolite's controls: a big search bar on top, a column of round buttons on the
/// right (zoom, my location, layers, Street View, save) and Saved, Share and More in the title bar.
///
/// WPF can't draw over a WebView2 (it's a separate native window), so nothing overlaps the live map: while a menu,
/// sheet or the search suggestions are open, the map is swapped for a still picture of itself (as Arctolite
/// Browser does) and comes back when they close.
/// </summary>
public sealed partial class MapsWindow : AppWindow
{
    static MapsData D => MapsApp.Data;
    static MapsLibrary Lib => MapsApp.Library;

    readonly WebView2 _view = new() { Visibility = Visibility.Hidden };
    CoreWebView2? _core;
    readonly Grid _mapCell = new() { ClipToBounds = true };
    readonly Image _frozen = new() { Stretch = Stretch.Fill, Visibility = Visibility.Collapsed };
    readonly Grid _status = new() { Visibility = Visibility.Collapsed };
    readonly Grid _suggest = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _suggestList = new() { MaxWidth = 760, Margin = new Thickness(16, 12, 16, 24) };
    readonly Border _consent = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 0, 16, 10), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 10, 10, 10) };
    readonly Border _notice = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 0, 16, 10), CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 6, 6, 6), MinHeight = 56 };
    readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Border _searchCard = new() { CornerRadius = new CornerRadius(28), MinHeight = 56, Padding = new Thickness(18, 0, 6, 0) };
    readonly TextBox _searchBox = new();
    readonly TextBlock _searchHint;
    readonly TextBlock _searchIcon;
    readonly GlassButton _searchClear, _directionsButton;
    readonly Border _rail = new() { CornerRadius = new CornerRadius(32), Padding = new Thickness(4), Margin = new Thickness(10, 0, 12, 12), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _railStack = new();
    readonly List<GlassButton> _railButtons = new();
    GlassButton? _starButton, _locateButton, _streetButton;

    string? _pending, _lastAttempt;
    bool _mapShown, _offline, _searching, _frozenNow, _locating, _initFailed;
    int _freezeGen;
    readonly NetworkAvailabilityChangedEventHandler _netChanged;

    public MapsWindow(MapsTarget? target) : base(MapsApp.Info, MapsApp.Data.Look, 1200, 820)
    {
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // search
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // consent banner
        Body.RowDefinitions.Add(new RowDefinition()); // map + rail

        // ── search bar ──
        _searchIcon = Ui.Icon(Glyph.Search, 20, P.SubText);
        _searchIcon.VerticalAlignment = VerticalAlignment.Center;
        _searchHint = Ui.Text("Search Google Maps", 17, P.SubText);
        _searchHint.IsHitTestVisible = false;
        _searchHint.VerticalAlignment = VerticalAlignment.Center;
        _searchHint.Margin = new Thickness(14, 0, 0, 0);
        _searchBox.Background = Brushes.Transparent;
        _searchBox.BorderThickness = new Thickness(0);
        _searchBox.FontFamily = Theme.UiFont;
        _searchBox.FontSize = Theme.Fs(17);
        _searchBox.VerticalContentAlignment = VerticalAlignment.Center;
        _searchBox.Padding = new Thickness(10, 12, 6, 12);
        _searchBox.MinHeight = 54;
        _searchBox.SelectionBrush = P.AccentText;
        AutomationProperties.SetName(_searchBox, "Search Google Maps");
        _searchClear = IconButton(Glyph.Close, "Clear", ClearOrCancelSearch, 46);
        _searchClear.Margin = new Thickness(2, 0, 0, 0);
        _searchClear.Visibility = Visibility.Collapsed;
        var field = new Grid();
        field.Children.Add(_searchHint);
        field.Children.Add(_searchBox);
        var searchRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_searchIcon, Dock.Left);
        DockPanel.SetDock(_searchClear, Dock.Right);
        searchRow.Children.Add(_searchIcon);
        searchRow.Children.Add(_searchClear);
        searchRow.Children.Add(field);
        _searchCard.Child = searchRow;
        _searchCard.MouseLeftButtonUp += (_, e) =>
        {
            // A tap anywhere on the bar starts typing, except on its clear button.
            if (e.OriginalSource is Visual v && (v == _searchClear || _searchClear.IsAncestorOf(v))) return;
            _searchBox.Focus();
        };

        _directionsButton = new GlassButton("", "Directions", accent: true) { Height = 56, CornerRadius = new CornerRadius(28), Margin = new Thickness(10, 0, 0, 0) };
        _directionsButton.Click += () => _ = Directions(null);
        var top = new DockPanel { Margin = new Thickness(16, 0, 16, 12), LastChildFill = true };
        DockPanel.SetDock(_directionsButton, Dock.Right);
        top.Children.Add(_directionsButton);
        top.Children.Add(_searchCard);
        Body.Children.Add(top);

        _searchBox.GotKeyboardFocus += (_, _) => BeginSearch();
        _searchBox.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = _searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_searching) FillSuggestions();
        };
        _searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Submit(_searchBox.Text); }
            else if (e.Key == Key.Escape && _searching) { e.Handled = true; EndSearch(); }
            else if (e.Key == Key.Down && _searching) { e.Handled = true; _suggestList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }
        };

        // ── notices and the consent banner, above the map (WPF can't show anything on top of the live map) ──
        // Google's cookie page is shown as it is; Arctolite never answers it by itself.
        var banners = new StackPanel();
        banners.Children.Add(_notice);
        banners.Children.Add(_consent);
        banners.Children.Add(_downloadBar);
        MapsApp.DownloadChanged += OnDownloadChanged;
        OnDownloadChanged();
        Grid.SetRow(banners, 1);
        Body.Children.Add(banners);

        // ── the map and the control column ──
        var stage = new Grid();
        stage.ColumnDefinitions.Add(new ColumnDefinition());
        stage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(stage, 2);
        Body.Children.Add(stage);
        var mapFrame = new Border { CornerRadius = new CornerRadius(0), Margin = new Thickness(0), Child = _mapCell };
        stage.Children.Add(mapFrame);
        _mapCell.Children.Add(_frozen);
        _mapCell.Children.Add(_view);
        // 3.18: Maps minimised or covered for 30 s: the map is suspended until it's seen (it keeps its own profile).
        Arctolite.UI.WebViewSleep.Attach(_mapCell, _view, keepHidden: () => _frozenNow || !_mapShown || _offline);
        _mapCell.Children.Add(_status);
        _suggest.Children.Add(new ScrollViewer
        {
            Content = _suggestList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
        });
        _mapCell.Children.Add(_suggest);
        BuildRail();
        Grid.SetColumn(_rail, 1);
        stage.Children.Add(_rail);

        // ── title bar ──
        AddAction("", "Saved places", () => _ = ShowSaved());
        AddAction("", "Copy link to this map", CopyLink);
        GlassButton? more = null;
        more = AddAction(Glyph.More, "More", () => MoreMenu(more));

        Recolor();
        LookChanged += () => { Recolor(); ApplyScheme(); FillSuggestions(); if (_osm) OpenOsm(_autoOffline); };
        Sheets.AllClosed += Thaw;
        Menu.Closed += Thaw;
        PreviewKeyDown += OnKey;
        Activated += (_, _) => { if (MapsApp.Reload()) DataChanged(); };

        _netChanged = (_, e) => Dispatcher.BeginInvoke(() =>
        {
            UpdateEngineUi();
            if (!e.IsAvailable) return;
            if (_osm && _autoOffline && D.Engine == MapEngine.Google) Toast("You're back online", "Google Maps", () => LeaveOsm());
            else if (_offline && !_osm) Retry();
        });
        NetworkChange.NetworkAvailabilityChanged += _netChanged;
        Closed += (_, _) => OnClosed();

        string start = MapsUrls.Home;
        if (target is not null)
        {
            if (target.ToUrl() is { } u) { start = u; Remember(target); }
            else Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => NotMaps(target.Url));
        }
        else if (MapsUrls.IsMapsUrl(D.LastUrl)) start = D.LastUrl!;
        _pending = start;
        ShowStatus("", "Opening Google Maps…", null);
        Loaded += async (_, _) => await InitWeb();
    }

    // ───────── the web view ─────────

    static Task<CoreWebView2Environment>? _env;

    static Task<CoreWebView2Environment> Env()
    {
        if (_env is { IsFaulted: true } or { IsCanceled: true }) _env = null;
        return _env ??= Create();
        static async Task<CoreWebView2Environment> Create()
        {
            var dir = Path.Combine(AppHost.DataDir(MapsApp.Info), "WebView2");
            try { return await CoreWebView2Environment.CreateAsync(null, dir); }
            catch { _env = null; throw; }
        }
    }

    async Task InitWeb()
    {
        _initFailed = false;
        try
        {
            _view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, P.Solid.Color.R, P.Solid.Color.G, P.Solid.Color.B);
            var env = await Env();
            await _view.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            _initFailed = true;
            ShowStatus("", "Maps needs Microsoft Edge WebView2",
                "It's part of Windows 11 and most Windows 10 PCs. Install the WebView2 Runtime from Microsoft, then open Maps again.",
                ("Get WebView2", () => WebLinks.Open("https://developer.microsoft.com/microsoft-edge/webview2/")));
            return;
        }
        catch (Exception ex)
        {
            _initFailed = true;
            Log.Warn("Maps web view: " + ex.Message);
            ShowStatus("", "The map couldn't start", ex.Message, ("Try again", Retry));
            return;
        }
        var core = _core = _view.CoreWebView2;
        var st = core.Settings;
        st.AreDevToolsEnabled = false;
        st.IsStatusBarEnabled = false;
        st.AreDefaultContextMenusEnabled = false; // Google's own right-click menu ("What's here?", "Directions from") still works
        st.IsSwipeNavigationEnabled = false; // a sideways drag on the map pans it; it must never go back a page
        st.IsZoomControlEnabled = false; // Ctrl+wheel and the browser's page zoom would scale Google's buttons, not the map
        st.IsPinchZoomEnabled = false; // the same for pinch: the map gets the pinch itself and zooms
        st.IsPasswordAutosaveEnabled = false;
        st.IsGeneralAutofillEnabled = false;
        ApplyScheme();
        HookLocalHost(core);
        // Google Maps has no dark map on the desktop: the "Dark map (approximation)" filter, in every Google page.
        try { await core.AddScriptToExecuteOnDocumentCreatedAsync(MapsDarkMap.Script(DarkMapWanted)); }
        catch (Exception ex) { Log.Info("Maps dark map: " + ex.Message); }

        core.NavigationStarting += (_, e) =>
        {
            if (IsLocal(e.Uri)) return; // the OpenStreetMap map (Arctolite's own page)
            if (MapsUrls.Classify(e.Uri) == MapsNav.Outside)
            {
                e.Cancel = true;
                if (e.IsUserInitiated) WebLinks.Open(e.Uri); // a script's redirect elsewhere is just stopped
                return;
            }
            _lastAttempt = e.Uri;
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (MapsUrls.IsMapsUrl(e.Uri)) core.Navigate(e.Uri);
            else if (e.IsUserInitiated) WebLinks.Open(e.Uri); // a script's pop-up never opens the browser by itself
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess) { _offline = false; ShowMap(); ApplyDarkMap(); return; }
            switch (e.WebErrorStatus)
            {
                case CoreWebView2WebErrorStatus.OperationCanceled:
                    return;
                case CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.CannotConnect
                    or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.Timeout
                    or CoreWebView2WebErrorStatus.ServerUnreachable:
                    ShowOffline();
                    return;
                default:
                    // Other errors: Google's (or Edge's) own error page explains it; keep it visible.
                    ShowMap();
                    return;
            }
        };
        core.SourceChanged += (_, _) => OnSourceChanged();
        core.HistoryChanged += (_, _) => OnSourceChanged();
        core.PermissionRequested += (_, e) =>
        {
            // Google's own "your location" button may ask; Edge shows its usual question. Nothing else is allowed.
            if (e.PermissionKind != CoreWebView2PermissionKind.Geolocation) e.State = CoreWebView2PermissionState.Deny;
        };
        core.ProcessFailed += (_, e) =>
        {
            Log.Warn("Maps page process: " + e.ProcessFailedKind);
            ShowStatus("", "The map stopped", "Edge's engine closed the page.", ("Reload", Retry));
        };

        if (D.Engine == MapEngine.OpenStreetMap && (_pending is null || _pending == MapsUrls.Home || MapsUrls.ParseView(_pending) is not null))
        {
            // The OpenStreetMap map (at the place asked for, when it's a point).
            if (MapsUrls.ParseView(_pending) is { } pv) { D.OsmLat = pv.Latitude; D.OsmLon = pv.Longitude; D.OsmZoom = Math.Max(1, pv.Zoom - 1); }
            _pending = null;
            OpenOsm();
            return;
        }
        if (!NetworkInterface.GetIsNetworkAvailable()) { _lastAttempt = _pending; ShowOffline(); return; }
        var url = _pending ?? MapsUrls.Home;
        _pending = null;
        try { core.Navigate(url); }
        catch (ArgumentException) { core.Navigate(MapsUrls.Home); }
    }

    /// <summary>Light or dark pages, as the Maps colours setting and the look say.</summary>
    CoreWebView2PreferredColorScheme Scheme() => D.Colors switch
    {
        MapColors.Light => CoreWebView2PreferredColorScheme.Light,
        MapColors.Dark => CoreWebView2PreferredColorScheme.Dark,
        _ => P.IsLight ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark,
    };

    void ApplyScheme()
    {
        try
        {
            _view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, P.Solid.Color.R, P.Solid.Color.G, P.Solid.Color.B);
            if (_core is not null) _core.Profile.PreferredColorScheme = Scheme();
        }
        catch (Exception ex) { Log.Info("Maps colours: " + ex.Message); }
        ApplyDarkMap();
    }

    /// <summary>
    /// "Dark map (approximation)": Google's map canvas inverted (hues kept) in a dark look or with Map colours: Dark,
    /// unless it's off in Layers. Never on satellite, Street View or photos (the page script checks the address as it
    /// changes); the OpenStreetMap map uses a real dark style instead (see <see cref="MapsDarkMap"/>).
    /// </summary>
    bool DarkMapWanted => MapsDarkMap.Wanted(Scheme() == CoreWebView2PreferredColorScheme.Dark, D.GoogleDarkMap, openStreetMap: false);

    async void ApplyDarkMap()
    {
        if (_core is null) return;
        try { await _core.ExecuteScriptAsync(MapsDarkMap.SetScript(DarkMapWanted)); }
        catch (Exception ex) { Log.Info("Maps dark map: " + ex.Message); }
    }

    /// <summary>Goes to a Google Maps address (queued until the page is ready).</summary>
    public void Navigate(string url)
    {
        if (_core is null) { _pending = url; if (_initFailed) Retry(); return; }
        if (_osm)
        {
            // A point shows on the OpenStreetMap map; a search or directions need Google Maps (and the internet).
            if (MapsUrls.ParseView(url) is { } v && !MapsUrls.Describe(url).IsDirections) { OsmGo(v.Latitude, v.Longitude, Math.Max(3, v.Zoom - 1)); return; }
            if (!Online) { Toast("You're offline: searching and directions need the internet. Downloaded maps and saved places still work."); return; }
            _lastAttempt = url;
            LeaveOsm(url);
            return;
        }
        if (_offline && !NetworkInterface.GetIsNetworkAvailable()) { _lastAttempt = url; Toast("You're offline: Maps will go there when you're back online"); return; }
        try { _core.Navigate(url); }
        catch (ArgumentException) { Toast("That address can't be opened"); }
    }

    /// <summary>Goes where an argument or a search points.</summary>
    public void Go(MapsTarget target)
    {
        if (target.ToUrl() is not { } url) { NotMaps(target.Url); return; }
        Remember(target);
        if (target.Kind != MapsTargetKind.Url) SetSearchText(target.Label ?? target.Query ?? target.RecentText ?? "");
        Navigate(url);
    }

    static void Remember(MapsTarget target)
    {
        if (target.RecentText is not { } recent) return;
        Lib.AddRecent(recent);
        MapsApp.Save();
    }

    void NotMaps(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        Toast("That isn't a Google Maps link", "Open in Browser", () => WebLinks.Open(url));
    }

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    string? Source { get { try { return _core?.Source; } catch { return null; } } }

    void OnSourceChanged()
    {
        var src = Source;
        bool consent = MapsUrls.IsConsent(src);
        if (consent != (_consent.Visibility == Visibility.Visible)) BuildConsent(consent);
        UpdateStar();
        if (!_searching && MapsUrls.Describe(src) is { Title: { Length: > 0 } title, IsDirections: false }) SetSearchText(title);
    }

    void ShowMap()
    {
        _mapShown = true;
        HideStatus();
        if (!_frozenNow) _view.Visibility = Visibility.Visible;
    }

    void ShowOffline()
    {
        if (_osm) return; // the OpenStreetMap map is a local page: it shows what's downloaded
        if (MapsApp.Offline.HasAreas && _core is not null) { _offline = true; OpenOsm(auto: true); return; }
        _offline = true;
        _view.Visibility = Visibility.Hidden;
        ShowStatus("", "You're offline",
            "Google Maps needs the internet. Download an area while you're online (Offline maps) to see it without a connection. Your saved places and recent searches are still here, and the map comes back by itself when you're connected.",
            ("Try again", Retry), ("Saved places", () => _ = ShowSaved()), ("Offline maps", () => _ = ShowOfflineMaps()));
    }

    void Retry()
    {
        HideStatus();
        if (_core is null)
        {
            ShowStatus("", "Opening Google Maps…", null);
            _ = InitWeb();
            return;
        }
        var url = _pending ?? _lastAttempt ?? Source ?? MapsUrls.Home;
        _pending = null;
        if (!NetworkInterface.GetIsNetworkAvailable()) { ShowOffline(); return; }
        _offline = false;
        try { if (url == Source) _core.Reload(); else _core.Navigate(url); }
        catch (Exception ex) { Log.Info("Maps retry: " + ex.Message); ShowStatus("", "The map couldn't load", "Close Maps and open it again.", null); }
    }

    void OnClosed()
    {
        NetworkChange.NetworkAvailabilityChanged -= _netChanged;
        MapsApp.Offline.Changed -= OnOfflineChanged;
        MapsApp.DownloadChanged -= OnDownloadChanged;
        try
        {
            MapsApp.Reload();
            if (_osm) { SaveOsmView(); MapsApp.Save(); }
            if (MapsUrls.IsMapsUrl(Source)) { D.LastUrl = Source; MapsApp.Save(); }
        }
        catch { }
        try { _view.Dispose(); } catch { }
    }

    // ───────── the status panel (loading, offline, no engine) ─────────

    (string glyph, string title, string? text, (string, Action)[] buttons)? _statusSpec;

    void ShowStatus(string glyph, string title, string? text, params (string label, Action act)[] buttons)
    {
        _statusSpec = (glyph, title, text, buttons);
        _status.Children.Clear();
        _status.Background = P.Solid;
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24) };
        var icon = Ui.Icon(glyph, 54, P.SubText);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var t = Text(title, 22, weight: FontWeights.SemiBold, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(t);
        if (text is not null)
        {
            var h = Text(text, 15, sub: true, wrap: true);
            h.TextAlignment = TextAlignment.Center;
            s.Children.Add(h);
        }
        if (buttons.Length > 0)
        {
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                var (label, act) = buttons[i];
                var b = new GlassButton(null, label, accent: i == 0) { Height = 52, Margin = new Thickness(6) };
                b.Click += act;
                row.Children.Add(b);
            }
            s.Children.Add(row);
        }
        _status.Children.Add(s);
        _status.Visibility = Visibility.Visible;
    }

    void HideStatus()
    {
        _statusSpec = null;
        _status.Visibility = Visibility.Collapsed;
        _status.Children.Clear();
    }

    // ───────── a picture of the map while something native covers it ─────────

    async Task Freeze()
    {
        if (_frozenNow) return;
        _frozenNow = true;
        int gen = ++_freezeGen;
        if (_core is not null && _view.Visibility == Visibility.Visible)
        {
            var shot = await Capture();
            if (gen != _freezeGen || !_frozenNow) return; // thawed meanwhile: the live map stays
            if (shot is not null) { _frozen.Source = shot; _frozen.Visibility = Visibility.Visible; }
            _view.Visibility = Visibility.Hidden;
        }
    }

    void Thaw()
    {
        if (!_frozenNow || Menu.IsOpen || Sheets.IsOpen || _searching) return;
        _frozenNow = false;
        _freezeGen++;
        _frozen.Visibility = Visibility.Collapsed;
        _frozen.Source = null;
        if (_mapShown && !_offline && _status.Visibility != Visibility.Visible) _view.Visibility = Visibility.Visible;
    }

    async Task<BitmapSource?> Capture()
    {
        try
        {
            using var ms = new MemoryStream();
            await _core!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>A sheet over the (frozen) map.</summary>
    async Task<T?> Sheet<T>(Func<Action<T?>, FrameworkElement> build, double width = 560)
    {
        await Freeze();
        return await Sheets.Show(build, width);
    }

    async void MapMenu(List<MenuItemSpec> items, FrameworkElement? anchor, string? title)
    {
        await Freeze();
        ShowMenu(items, anchor, title);
    }

    // ───────── the control column ─────────

    void BuildRail()
    {
        _railStack.Children.Clear();
        _railButtons.Clear();
        GlassButton Add(string glyph, string name, Action act)
        {
            var b = IconButton(glyph, name, act, 56);
            b.Margin = new Thickness(2);
            _railStack.Children.Add(b);
            _railButtons.Add(b);
            return b;
        }
        Add(Glyph.Add, "Zoom in (+)", () => _ = Zoom(1));
        Add(Glyph.Minus, "Zoom out (−)", () => _ = Zoom(-1));
        _railStack.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 6, 12, 6), Background = P.Line });
        _locateButton = Add("", "My location (Ctrl+L)", () => _ = GoToMyLocation());
        Add("", "Layers", () => _ = ShowLayers());
        _streetButton = Add("", "Street View", StreetView);
        _starButton = Add(Glyph.Star, "Save this place (Ctrl+S)", () => _ = ToggleSaved());
        Add(Glyph.Pin, "Nearby: food, coffee, fuel, pharmacy…", () => _ = ShowNearby());
        Add("\uE896", "Offline maps", () => _ = ShowOfflineMaps());
        _rail.Child = _railStack;
    }

    void Recolor()
    {
        _searchCard.Background = P.Card;
        _searchCard.BorderBrush = P.Line;
        _searchCard.BorderThickness = new Thickness(1);
        _searchBox.Foreground = P.Text;
        _searchBox.CaretBrush = P.Text;
        _searchHint.Foreground = P.SubText;
        _searchIcon.Foreground = P.SubText;
        _searchClear.SetForeground(P.Text);
        _rail.Background = P.Bar;
        foreach (var b in _railButtons) b.SetForeground(P.Text);
        if (_railStack.Children.OfType<Border>().FirstOrDefault() is { } line) line.Background = P.Line;
        _suggest.Background = P.Solid;
        if (_consent.Visibility == Visibility.Visible) BuildConsent(true);
        if (_statusSpec is { } s) ShowStatus(s.glyph, s.title, s.text, s.buttons);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        UpdateStar();
    }

    async Task Zoom(int dir)
    {
        if (_core is null) return;
        if (_osm) { PostMap(new { cmd = "zoom", delta = dir }); return; }
        // Google's own zoom buttons zoom smoothly in place; if they can't be found, the address is changed instead.
        string id = dir > 0 ? "widget-zoom-in" : "widget-zoom-out", label = dir > 0 ? "Zoom in" : "Zoom out";
        var js = "(() => { const b = document.getElementById('" + id + "') || document.querySelector('button[aria-label=\"" + label + "\"]');" +
                 " if (b && b.offsetParent !== null && !b.disabled) { b.click(); return true; } return false; })()";
        try { if (await _core.ExecuteScriptAsync(js) == "true") return; } catch { }
        if (MapsUrls.ZoomBy(Source, dir) is { } url) Navigate(url);
    }

    void StreetView()
    {
        var src = Source;
        var here = MapsUrls.Describe(src);
        if (here.View is not { } v) { Toast("Search for a place or move the map first"); return; }
        // Already in Street View ("…,3a,75y…"): back to the map at the same spot.
        if (src is not null && System.Text.RegularExpressions.Regex.IsMatch(src, @"@-?[\d.]+,-?[\d.]+,[\d.]+a,")) { Navigate(MapsUrls.At(v.Latitude, v.Longitude, 18)); return; }
        Navigate(MapsUrls.StreetView(v.Latitude, v.Longitude));
    }

    // ───────── my location ─────────

    /// <summary>The device's position from Windows location, or null (with a message) when it's off or unavailable.</summary>
    async Task<(double lat, double lng)?> Locate(bool quiet = false)
    {
        try
        {
            var access = await global::Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access != global::Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)
            {
                if (!quiet) Toast("Location is off for desktop apps", "Settings", OpenLocationSettings);
                return null;
            }
            var g = new global::Windows.Devices.Geolocation.Geolocator { DesiredAccuracy = global::Windows.Devices.Geolocation.PositionAccuracy.High };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var pos = await g.GetGeopositionAsync(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(12)).AsTask(cts.Token);
            var p = pos.Coordinate.Point.Position;
            if (!MapsUrls.ValidLatLng(p.Latitude, p.Longitude)) throw new InvalidDataException("bad position");
            return (p.Latitude, p.Longitude);
        }
        catch (Exception ex)
        {
            Log.Info("Maps location: " + ex.Message);
            if (!quiet) Toast("Windows couldn't find your location", "Settings", OpenLocationSettings);
            return null;
        }
    }

    static void OpenLocationSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true }); } catch { }
    }

    async Task GoToMyLocation()
    {
        if (_locating) return;
        _locating = true;
        if (_locateButton is not null) _locateButton.Opacity = 0.5;
        try
        {
            if (await Locate() is { } here)
            {
                if (_osm)
                {
                    OsmGo(here.lat, here.lng, 16);
                    PostMap(new { cmd = "me", data = new { type = "FeatureCollection", features = new[] { Point(here.lat, here.lng, new { }) } } });
                }
                else Navigate(MapsUrls.Pin(here.lat, here.lng, 17));
            }
        }
        finally
        {
            _locating = false;
            if (_locateButton is not null) _locateButton.Opacity = 1;
        }
    }

    // ───────── saving the place on the map ─────────

    void UpdateStar()
    {
        if (_starButton is null) return;
        var here = MapsUrls.Describe(Source);
        bool saved = here.Query is not null && Lib.IsSaved(here.Query, here.View?.Latitude, here.View?.Longitude);
        _starButton.GlyphText = saved ? Glyph.StarFill : Glyph.Star;
        _starButton.SetForeground(saved ? new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x3D)) : P.Text);
        AutomationProperties.SetName(_starButton, saved ? "Remove from Saved" : "Save this place");
        _starButton.ToolTip = saved ? "Remove from Saved (Ctrl+S)" : "Save this place (Ctrl+S)";
    }

    async Task ToggleSaved()
    {
        if (_osm)
        {
            if (_osmView is not { } ov) return;
            await PressMenu(ov.Lat, ov.Lon);
            return;
        }
        var here = MapsUrls.Describe(Source);
        if (here.Query is null && here.View is null) { Toast("Search for a place first, then save it"); return; }
        MapsApp.Reload();
        if (here.Query is not null && Lib.Find(here.Query, here.View?.Latitude, here.View?.Longitude) is { } existing)
        {
            int index = Lib.Places.IndexOf(existing);
            Lib.Remove(existing.Id);
            MapsApp.Save();
            Toast($"Removed “{existing.Name}”", "Undo", () => { Lib.Places.Insert(Math.Clamp(index, 0, Lib.Places.Count), existing); MapsApp.Save(); });
            return;
        }
        SavedPlace p = here.Query is not null
            ? Lib.Save(here.Title ?? here.Query, here.Query, here.View?.Latitude, here.View?.Longitude)
            : Lib.Save("", null, here.View!.Value.Latitude, here.View.Value.Longitude);
        MapsApp.Save();
        Toast($"Saved “{p.Name}”", "Rename", () => _ = Rename(p));
        await Task.CompletedTask;
    }

    async Task Rename(SavedPlace p)
    {
        await Freeze();
        var name = await Sheets.Prompt("Rename", "Name", p.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        Lib.Rename(p.Id, name);
        MapsApp.Save();
    }

    /// <summary>Saved places or searches changed (here or in another window).</summary>
    public void DataChanged()
    {
        UpdateStar();
        if (_osmReady) SendPins();
        if (_searching) FillSuggestions();
    }

    // ───────── sharing and the More menu ─────────

    void CopyLink()
    {
        if (_osm && _osmView is { } ov)
        {
            try { Clipboard.SetText(PlaceLinks.OpenStreetMap(ov.Lat, ov.Lon, (int)Math.Round(ov.Zoom + 1))); Toast("Link copied (OpenStreetMap)"); }
            catch { Toast("Couldn't copy the link"); }
            return;
        }
        var src = Source;
        if (string.IsNullOrEmpty(src) || !MapsUrls.IsMapsUrl(src)) { Toast("Nothing to share yet"); return; }
        try { Clipboard.SetText(MapsUrls.ShareLink(src)); Toast("Link copied"); }
        catch { Toast("Couldn't copy the link"); }
    }

    void MoreMenu(FrameworkElement? anchor)
    {
        var items = LookMenuItems(D.Look, SetLookSetting);
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(Glyph.Globe, "Open in Arctolite Browser", () =>
        {
            var src = Source;
            WebLinks.Open(MapsUrls.IsMapsUrl(src) ? MapsUrls.ShareLink(src!) : MapsUrls.Home);
        }));
        items.Add(new MenuItemSpec(Glyph.Copy, "Copy link", CopyLink));
        items.Add(_osm
            ? new MenuItemSpec(Glyph.Globe, "Show Google Maps", () => SetEngine(MapEngine.Google), Enabled: Online)
            : new MenuItemSpec("\uE826", "Show the OpenStreetMap map", () => SetEngine(MapEngine.OpenStreetMap)));
        items.Add(new MenuItemSpec(Glyph.Pin, "Nearby", () => _ = ShowNearby()));
        items.Add(new MenuItemSpec("\uE896", "Offline maps", () => _ = ShowOfflineMaps()));
        items.Add(new MenuItemSpec("", "Directions (Ctrl+D)", () => _ = Directions(null)));
        items.Add(new MenuItemSpec(Glyph.Refresh, "Reload (F5)", Reload));
        items.Add(new MenuItemSpec(IsFullScreen ? "" : "", IsFullScreen ? "Leave full screen (F11)" : "Full screen (F11)", ToggleFullScreen));
        items.Add(new MenuItemSpec(Glyph.History, "Clear recent searches", () =>
        {
            Lib.ClearRecent();
            MapsApp.Save();
            Toast("Recent searches cleared");
        }, Enabled: Lib.Recent.Count > 0));
        MapMenu(items, anchor, "Maps");
    }

    void SetLookSetting(AppLook look)
    {
        D.Look = look;
        MapsApp.Save();
        SetLook(look);
    }

    void Reload()
    {
        if (_osm) { OpenOsm(_autoOffline); return; }
        if (_offline || _core is null) { Retry(); return; }
        try { _core.Reload(); } catch { }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var mods = Keyboard.Modifiers;
        bool typing = Keyboard.FocusedElement is TextBox;
        switch (e.Key)
        {
            case Key.F when mods == ModifierKeys.Control:
            case Key.Oem2 when mods == ModifierKeys.None && !typing:
                _searchBox.Focus(); e.Handled = true; break;
            case Key.D when mods == ModifierKeys.Control: _ = Directions(null); e.Handled = true; break;
            case Key.L when mods == ModifierKeys.Control: _ = GoToMyLocation(); e.Handled = true; break;
            case Key.S when mods == ModifierKeys.Control: _ = ToggleSaved(); e.Handled = true; break;
            case Key.F5: Reload(); e.Handled = true; break;
            case Key.OemPlus or Key.Add when !typing: _ = Zoom(1); e.Handled = true; break;
            case Key.OemMinus or Key.Subtract when !typing: _ = Zoom(-1); e.Handled = true; break;
        }
    }

    // ───────── Google's cookie question ─────────

    void BuildConsent(bool show)
    {
        _consent.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { _consent.Child = null; return; }
        _consent.Background = P.Card;
        var row = new DockPanel { LastChildFill = true };
        var reject = new GlassButton(null, "Reject all") { Height = 48 };
        reject.Click += () => _ = RejectAll();
        DockPanel.SetDock(reject, Dock.Right);
        row.Children.Add(reject);
        var icon = Ui.Icon(Glyph.Shield, 22, P.SubText);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var t = Text("Google is asking about cookies. Choose on the page below, or tap Reject all to turn off the optional ones.", 15, wrap: true);
        t.VerticalAlignment = VerticalAlignment.Center;
        t.Margin = new Thickness(0, 0, 12, 0);
        row.Children.Add(t);
        _consent.Child = row;
    }

    /// <summary>
    /// Only when the user taps Reject all: presses the consent page's own "Reject all" button (matched by its text in
    /// several languages, or by the form that turns the optional cookies off).
    /// </summary>
    async Task RejectAll()
    {
        if (_core is null) return;
        const string js = """
            (() => {
              const rx = /^(reject all|alle ablehnen|tout refuser|rifiuta tutto|rechazar todo|alles afwijzen|rejeitar tudo|recusar tudo|odrzuć wszystko|avvisa alla|afvis alle|avvis alle|hylkää kaikki|odmítnout vše|elutasítja az összeset|respinge tot|reddet|отклонить все|すべて拒否|모두 거부|全部拒绝)$/i;
              for (const el of document.querySelectorAll('button, input[type=submit], [role=button]')) {
                const t = (el.innerText || el.value || el.getAttribute('aria-label') || '').trim();
                if (rx.test(t)) { el.click(); return true; }
              }
              for (const f of document.forms) {
                if (f.querySelector('input[name=set_eom][value=true]')) {
                  const b = f.querySelector('button, input[type=submit]');
                  if (b) b.click(); else f.submit();
                  return true;
                }
              }
              return false;
            })()
            """;
        try
        {
            if (await _core.ExecuteScriptAsync(js) != "true") Toast("Couldn't find Reject all here: choose on the page");
        }
        catch { Toast("Couldn't find Reject all here: choose on the page"); }
    }
}
