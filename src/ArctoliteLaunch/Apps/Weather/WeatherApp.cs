using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Weather;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Apps.Weather;

/// <summary>Arctolite Weather's settings.</summary>
public sealed class WeatherSettings : ITextLookSettings
{
    public string Look { get; set; } = "Auto";
    /// <summary>Saved cities (the current location isn't stored here).</summary>
    public List<WeatherLocation> Locations { get; set; } = new();
    /// <summary>Show a "My Location" page first.</summary>
    public bool UseCurrentLocation { get; set; } = true;
    /// <summary>Use Windows location (precise, asks permission) instead of the internet connection's rough city.</summary>
    public bool PreciseLocation { get; set; }
    /// <summary>Last known current location (shown at once next time).</summary>
    public WeatherLocation? LastCurrent { get; set; }
    /// <summary>"Auto" follows Arctolite Launch's weather widget (or the region); "C" / "F".</summary>
    public string Temperature { get; set; } = "Auto";
    /// <summary>"Auto", "kmh", "mph", "ms", "kn".</summary>
    public string Wind { get; set; } = "Auto";
    /// <summary>"Auto", "mm", "in".</summary>
    public string Precipitation { get; set; } = "Auto";
    /// <summary>Moving rain, snow, clouds and stars behind the forecast.</summary>
    public bool Effects { get; set; } = true;
    /// <summary>A Windows notification for new Severe and Extreme official alerts at the first place (My Location or the first city).</summary>
    public bool AlertNotifications { get; set; } = true;
    public int LastPage { get; set; }
}

/// <summary>Arctolite Weather: iOS-style forecasts for your places, with radar and air quality (Open-Meteo, RainViewer).</summary>
public static class WeatherApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("weather");

    /// <summary>Opens a window (inside Arctolite). An argument is a city to look up.</summary>
    public static void Open(string? arg)
    {
        if (arg is not null && arg.StartsWith("arctolite-weather:", StringComparison.OrdinalIgnoreCase)) arg = null; // from an alert notification: just open
        var w = new WeatherWindow();
        w.Show();
        w.Activate();
        if (!string.IsNullOrWhiteSpace(arg)) w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = w.AddCity(arg));
    }

    /// <summary>The launcher's °C/°F choice from its settings file (null when there isn't one).</summary>
    internal static TemperatureUnit? LauncherUnit()
    {
        try
        {
            if (!File.Exists(Storage.SettingsFile)) return null;
            var s = Arctolite.Core.Persistence.Json.Deserialize<AppSettings>(File.ReadAllText(Storage.SettingsFile));
            return s?.Widgets?.Unit;
        }
        catch { return null; }
    }
}

/// <summary>A place's forecast as downloaded (raw answers are kept so times are worked out fresh each time).</summary>
sealed class WeatherCache
{
    public string? ForecastJson { get; set; }
    public string? AirJson { get; set; }
    public DateTimeOffset Fetched { get; set; }
}

sealed class WeatherEntry
{
    public WeatherLocation Loc = new();
    public WeatherCache Cache = new();
    public string? Error;
    public bool Loading;
    public Forecast? Forecast;
    public AirQuality? Air;
    public AlertCache Alerts = new();
    public bool AlertsLoading;

    /// <summary>Official alerts still in force.</summary>
    public List<WeatherAlert> ActiveAlerts => AlertFeeds.Current(Alerts.Alerts, DateTimeOffset.UtcNow);

    public void Parse()
    {
        try { Forecast = Cache.ForecastJson is null ? null : ForecastParser.Parse(Cache.ForecastJson); } catch (Exception ex) { Log.Info("Forecast: " + ex.Message); Forecast = null; }
        try { Air = Cache.AirJson is null ? null : ForecastParser.ParseAirQuality(Cache.AirJson); } catch { Air = null; }
    }
}

sealed partial class WeatherWindow : AppWindow
{
    readonly WeatherSettings _s;
    readonly List<WeatherEntry> _pages = new();
    int _index;
    readonly Grid _stage = new() { ClipToBounds = true };
    readonly Grid _backdrop = new();
    // The live sky (gradient, clouds, rain, snow, stars…) behind the whole window, title bar included; see WeatherSky.cs.
    readonly WeatherSkyStack _sky = new();
    readonly Grid _pageHost = new();
    readonly TranslateTransform _pageMove = new();
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _bottom = new() { Height = 56, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Grid _listView = new() { Visibility = Visibility.Collapsed };
    // 3.18: forecasts through the refresh gate (×2 on battery, ×4 on saver/metered, hidden windows catch up when seen);
    // official alerts on a shared ticker that is never stretched.
    RefreshGate _refreshGate = null!;
    readonly Ticker _alertTimer = new(Arctolite.Core.Power.TickKind.Critical) { Interval = TimeSpan.FromMinutes(10) };
    static int _openWindows;
    /// <summary>A Weather window is open (it checks alerts itself; the launcher's background check stands down).</summary>
    public static bool AnyOpen => _openWindows > 0;
    readonly Dictionary<string, FrameworkElement> _built = new();
    Units _units = Units.Metric;
    GlassButton? _refresh;
    bool _swiping;
    Point _swipeStart;
    int _touchId = -1;

    static readonly string[] Temps = { "Auto", "C", "F" }, Winds = { "Auto", "kmh", "mph", "ms", "kn" }, Precips = { "Auto", "mm", "in" };

    public WeatherWindow() : base(WeatherApp.Info, Looks.Parse(AppHost.Load<WeatherSettings>(WeatherApp.Info).Look), 980, 900)
    {
        _s = AppHost.Load<WeatherSettings>(WeatherApp.Info);
        if (Looks.Parse(_s.Look) is var look && look != P.Chosen) SetLook(look);
        ComputeUnits();

        // The sky fills the whole window behind everything (the top bar too); the page area holds the page and the dots.
        Grid.SetRowSpan(_sky, 2);
        Root.Children.Insert(0, _sky);
        _stage.Children.Add(_backdrop);
        _pageHost.RenderTransform = _pageMove;
        _stage.Children.Add(_pageHost);
        BuildBottom();
        _stage.Children.Add(_bottom);
        Body.Children.Add(_stage);
        Body.Children.Add(_listView);
        Body.Margin = new Thickness(0);

        AddAction("\uE8FD", "Locations (L)", () => ShowList(_listView.Visibility != Visibility.Visible));
        AddAction(Glyph.Add, "Add a city (Ctrl+N)", () => _ = AddCity(null));
        AddAction("\uE909", "Radar map (M)", OpenRadar);
        _refresh = AddAction(Glyph.Refresh, "Refresh (F5)", () => _ = RefreshPage(_index, force: true));
        GlassButton? more = null;
        more = AddAction(Glyph.More, "More", () => MoreMenu(more));

        // Swipe between places: finger or mouse, anywhere that isn't the sideways hourly strip.
        _stage.PreviewTouchDown += (_, e) => { if (!_swiping && !InHorizontalScroller(e.OriginalSource)) { _touchId = e.TouchDevice.Id; _swipeStart = e.GetTouchPoint(_stage).Position; _swiping = false; } };
        _stage.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != _touchId) return;
            if (SwipeMove(e.GetTouchPoint(_stage).Position)) { if (!_stage.AreAnyTouchesCaptured) e.TouchDevice.Capture(_stage); e.Handled = true; }
        };
        _stage.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != _touchId) return;
            _touchId = -1;
            if (_swiping) { e.Handled = true; _stage.ReleaseTouchCapture(e.TouchDevice); SwipeEnd(); }
        };
        _stage.LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == _touchId && _swiping) { _touchId = -1; SwipeEnd(); } };
        _stage.PreviewMouseLeftButtonDown += (_, e) => { if (!Ui.FromTouch(e) && !InHorizontalScroller(e.OriginalSource)) { _swipeStart = e.GetPosition(_stage); _swiping = false; _mouseDown = true; } };
        _stage.PreviewMouseMove += (_, e) =>
        {
            if (!_mouseDown || Ui.FromTouch(e) || e.LeftButton != MouseButtonState.Pressed) return;
            if (SwipeMove(e.GetPosition(_stage)) && !_stage.IsMouseCaptured) _stage.CaptureMouse();
        };
        _stage.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            _mouseDown = false;
            if (_stage.IsMouseCaptured) _stage.ReleaseMouseCapture();
            if (_swiping) { e.Handled = true; SwipeEnd(); }
        };

        PreviewKeyDown += OnKey;
        LookChanged += () => { _s.Look = LookName; ApplySky(); RenderList(); };
        // Rebuild the page (columns, sky effects) once resizing settles.
        var resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        resize.Tick += (_, _) => { resize.Stop(); _built.Clear(); if (_stage.Visibility == Visibility.Visible) ShowPage(_index, 0); };
        SizeChanged += (_, e) => { if (e.PreviousSize.Width > 0) { resize.Stop(); resize.Start(); } };
        _refreshGate = new RefreshGate(this, Arctolite.Core.Power.RefreshKind.Normal, () => TimeSpan.FromMinutes(15),
            () => Current is { } c ? c.Cache.Fetched : DateTimeOffset.MinValue,
            () => { if (WindowState != WindowState.Minimized) _ = RefreshPage(_index, force: false); });
        _refreshGate.Restart();
        // Official alerts: every 10 minutes for the page on screen and the home place (first page), which notifies.
        _alertTimer.Tick += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && !_s.AlertNotifications) return;
            _ = RefreshAlerts(0, force: true);
            if (_index != 0) _ = RefreshAlerts(_index, force: true);
        };
        _alertTimer.Start();
        _openWindows++;
        // Activated (or seen again) with a forecast over 15 minutes old: the refresh gate refreshes it (×4 on saver/metered).
        Closed += (_, _) =>
        {
            _refreshGate.Stop();
            _alertTimer.Stop();
            _openWindows--;
            foreach (UIElement old in _backdrop.Children) WeatherBackdrop.Stop(old);
            _s.LastPage = _index;
            Save();
        };

        LoadPages();
        _index = Math.Clamp(_s.LastPage, 0, Math.Max(0, _pages.Count - 1));
        ShowPage(_index, 0);
        Loaded += (_, _) => _ = Startup();
    }

    bool _mouseDown;
    string LookName => P.Chosen.ToString();
    WeatherEntry? Current => _index >= 0 && _index < _pages.Count ? _pages[_index] : null;

    void Save() => AppHost.Save(WeatherApp.Info, _s);

    // ───────── units ─────────

    void ComputeUnits()
    {
        bool imperial = _s.Temperature switch
        {
            "F" => true,
            "C" => false,
            _ => WeatherApp.LauncherUnit() switch
            {
                TemperatureUnit.Fahrenheit => true,
                TemperatureUnit.Celsius => false,
                _ => !RegionInfo.CurrentRegion.IsMetric,
            },
        };
        var temp = imperial ? TempUnit.Fahrenheit : TempUnit.Celsius;
        var wind = _s.Wind switch { "kmh" => WindUnit.Kmh, "mph" => WindUnit.Mph, "ms" => WindUnit.Ms, "kn" => WindUnit.Knots, _ => imperial ? WindUnit.Mph : WindUnit.Kmh };
        var precip = _s.Precipitation switch { "mm" => PrecipUnit.Mm, "in" => PrecipUnit.Inch, _ => imperial ? PrecipUnit.Inch : PrecipUnit.Mm };
        _units = new Units(temp, wind, precip);
    }

    // ───────── places ─────────

    void LoadPages()
    {
        _pages.Clear();
        if (_s.UseCurrentLocation)
        {
            var cur = _s.LastCurrent is { } lc ? new WeatherLocation { Id = "current", Name = lc.Name, Detail = lc.Detail, Latitude = lc.Latitude, Longitude = lc.Longitude, IsCurrent = true }
                                                : new WeatherLocation { Id = "current", Name = "My Location", IsCurrent = true, Latitude = double.NaN, Longitude = double.NaN };
            _pages.Add(Entry(cur));
        }
        foreach (var l in _s.Locations) _pages.Add(Entry(l));
    }

    static string CacheFile(string id) => Path.Combine("cache", id + ".json");
    static string AlertFile(string id) => Path.Combine("cache", id + ".alerts.json");

    WeatherEntry Entry(WeatherLocation l)
    {
        var e = new WeatherEntry { Loc = l, Cache = AppHost.Load<WeatherCache>(WeatherApp.Info, CacheFile(l.Id)), Alerts = AppHost.Load<AlertCache>(WeatherApp.Info, AlertFile(l.Id)) };
        e.Parse();
        return e;
    }

    async Task Startup()
    {
        if (_pages.Count == 0) { ShowPage(0, 0); return; }
        // The current place first (it may move), then whatever is showing, then the rest quietly.
        if (_s.UseCurrentLocation) await LocateCurrent();
        await RefreshPage(_index, force: false);
        for (int i = 0; i < _pages.Count; i++) if (i != _index) _ = RefreshPage(i, force: false);
    }

    async Task LocateCurrent()
    {
        var entry = _pages.FirstOrDefault(p => p.Loc.IsCurrent);
        if (entry is null) return;
        try
        {
            var (name, lat, lon) = await WeatherService.CurrentLocationAsync(_s.PreciseLocation);
            bool moved = !double.IsFinite(entry.Loc.Latitude) || Math.Abs(entry.Loc.Latitude - lat) > 0.02 || Math.Abs(entry.Loc.Longitude - lon) > 0.02;
            entry.Loc.Latitude = lat;
            entry.Loc.Longitude = lon;
            if (name.Length > 0) entry.Loc.Name = name;
            _s.LastCurrent = new WeatherLocation { Name = entry.Loc.Name, Latitude = lat, Longitude = lon };
            Save();
            if (moved) entry.Cache.Fetched = DateTimeOffset.MinValue;
        }
        catch (Exception ex)
        {
            if (!double.IsFinite(entry.Loc.Latitude))
            {
                entry.Error = ex is WeatherException ? ex.Message : "Couldn't find where you are. Add a city, or allow location in Settings.";
                Rebuild(entry);
            }
            Log.Info("Weather current location: " + ex.Message);
        }
    }

    async Task RefreshPage(int index, bool force)
    {
        if (index < 0 || index >= _pages.Count) return;
        var e = _pages[index];
        if (e.Loading) return;
        if (!force && e.Forecast is not null && (DateTimeOffset.UtcNow - e.Cache.Fetched).TotalMinutes < 15) { _ = RefreshAlerts(index, force: false); return; }
        if (e.Loc.IsCurrent && force) await LocateCurrent();
        if (!double.IsFinite(e.Loc.Latitude)) return;
        e.Loading = true;
        if (index == _index && _refresh is not null) _refresh.Opacity = 0.45;
        try
        {
            var forecast = WeatherService.GetTextAsync(ForecastParser.ForecastUrl(e.Loc.Latitude, e.Loc.Longitude));
            var air = WeatherService.GetTextAsync(ForecastParser.AirQualityUrl(e.Loc.Latitude, e.Loc.Longitude));
            var alerts = FetchAlerts(index, e, force);
            e.Cache.ForecastJson = await forecast;
            try { e.Cache.AirJson = await air; } catch (Exception ex) { Log.Info("Air quality: " + ex.Message); }
            await alerts; // (never throws)
            e.Cache.Fetched = DateTimeOffset.UtcNow;
            e.Error = null;
            e.Parse();
            try { Directory.CreateDirectory(Path.Combine(AppHost.DataDir(WeatherApp.Info), "cache")); } catch { }
            AppHost.Save(WeatherApp.Info, e.Cache, CacheFile(e.Loc.Id));
        }
        catch (Exception ex)
        {
            e.Error = ex is WeatherException ? ex.Message : "Couldn't get the forecast. Check your connection and tap Refresh.";
            Log.Info("Weather " + e.Loc.Name + ": " + ex.Message);
            if (force && index == _index) Toast(e.Error);
        }
        finally
        {
            e.Loading = false;
            if (_refresh is not null) _refresh.Opacity = 1;
        }
        Rebuild(e);
    }

    /// <summary>Downloads the place's official alerts if they're over 10 minutes old (or <paramref name="force"/>), then redraws.</summary>
    async Task RefreshAlerts(int index, bool force)
    {
        if (index < 0 || index >= _pages.Count) return;
        var e = _pages[index];
        string before = AlertSig(e);
        await FetchAlerts(index, e, force);
        if (AlertSig(e) != before) Rebuild(e);
    }

    static string AlertSig(WeatherEntry e) => string.Join("|", e.ActiveAlerts.Select(a => a.Id)) + "|" + e.Alerts.Note;

    /// <summary>Fetches and caches a place's alerts; the home place (first page) announces new severe ones. Never throws.</summary>
    async Task FetchAlerts(int index, WeatherEntry e, bool force)
    {
        if (e.AlertsLoading || !double.IsFinite(e.Loc.Latitude)) return;
        if (!force && (DateTimeOffset.UtcNow - e.Alerts.Fetched).TotalMinutes < 10) return;
        e.AlertsLoading = true;
        try
        {
            var c = await WeatherAlertService.FetchAsync(e.Loc.Latitude, e.Loc.Longitude, e.Loc.Detail);
            e.Alerts = c;
            try { Directory.CreateDirectory(Path.Combine(AppHost.DataDir(WeatherApp.Info), "cache")); } catch { }
            AppHost.Save(WeatherApp.Info, c, AlertFile(e.Loc.Id));
            if (_s.AlertNotifications && _pages.IndexOf(e) == 0) WeatherAlertService.Announce(e.Loc.Name, c.Alerts);
        }
        catch (Exception ex) { Log.Info("Weather alerts " + e.Loc.Name + ": " + ex.Message); } // the last list stays (until it expires)
        finally { e.AlertsLoading = false; }
    }

    void Rebuild(WeatherEntry e)
    {
        _built.Remove(e.Loc.Id);
        int i = _pages.IndexOf(e);
        if (i == _index) ShowPage(_index, 0);
        if (_listView.Visibility == Visibility.Visible) RenderList();
    }

    internal async Task AddCity(string? initial)
    {
        ShowList(false);
        var place = await Sheets.Show<WeatherService.Place?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Add a city", "Search by name: “Paris”, “Austin, TX” or “Springfield, Illinois”."));
            var box = new GlassTextBox("City", initial ?? "", 17);
            s.Children.Add(box);
            var status = Ui.Text("", 13, Theme.SubText, wrap: true);
            status.Margin = new Thickness(4, 8, 0, 4);
            s.Children.Add(status);
            var results = new StackPanel();
            s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            int gen = 0;
            async Task Search()
            {
                debounce.Stop();
                var q = box.Text.Trim();
                int my = ++gen;
                results.Children.Clear();
                if (q.Length < 2) { status.Text = ""; return; }
                status.Text = "Searching…";
                try
                {
                    var found = await WeatherService.SearchCity(q);
                    if (my != gen) return;
                    status.Text = found.Count == 0 ? "No places found. Try adding the state or country after a comma." : "";
                    foreach (var p in found)
                    {
                        var b = new GlassButton("\uE707", p.Detail.Length > 0 ? $"{p.Name}  ·  {p.Detail}" : p.Name) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6) };
                        b.Click += () => done(p);
                        results.Children.Add(b);
                    }
                }
                catch (Exception ex) { if (my == gen) status.Text = ex.Message; }
            }
            debounce.Tick += (_, _) => _ = Search();
            box.Box.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Search(); } };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => { debounce.Stop(); done(null); };
            s.Children.Add(SheetHost.Buttons(cancel));
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); if (box.Text.Length > 1) _ = Search(); };
            return s;
        }, 600);
        if (place is null) return;
        var existing = _pages.FindIndex(p => !p.Loc.IsCurrent && Math.Abs(p.Loc.Latitude - place.Lat) < 0.01 && Math.Abs(p.Loc.Longitude - place.Lon) < 0.01);
        if (existing >= 0) { ShowPage(existing, 0); return; }
        var loc = new WeatherLocation { Name = place.Name, Detail = place.Detail, Latitude = place.Lat, Longitude = place.Lon };
        _s.Locations.Add(loc);
        Save();
        _pages.Add(new WeatherEntry { Loc = loc });
        ShowPage(_pages.Count - 1, 1);
        await RefreshPage(_pages.Count - 1, force: true);
    }

    void RemovePage(WeatherEntry e)
    {
        if (e.Loc.IsCurrent)
        {
            _s.UseCurrentLocation = false;
        }
        else
        {
            _s.Locations.RemoveAll(l => l.Id == e.Loc.Id);
            try { File.Delete(Path.Combine(AppHost.DataDir(WeatherApp.Info), CacheFile(e.Loc.Id))); } catch { }
            try { File.Delete(Path.Combine(AppHost.DataDir(WeatherApp.Info), AlertFile(e.Loc.Id))); } catch { }
        }
        Save();
        _pages.Remove(e);
        _built.Remove(e.Loc.Id);
        _index = Math.Clamp(_index, 0, Math.Max(0, _pages.Count - 1));
        ShowPage(_index, 0);
        RenderList();
        Toast("Removed " + e.Loc.Name);
    }

    void MovePage(WeatherEntry e, int dir)
    {
        if (e.Loc.IsCurrent) return;
        int i = _s.Locations.FindIndex(l => l.Id == e.Loc.Id);
        int j = i + dir;
        if (i < 0 || j < 0 || j >= _s.Locations.Count) return;
        (_s.Locations[i], _s.Locations[j]) = (_s.Locations[j], _s.Locations[i]);
        Save();
        var cur = Current;
        LoadPagesKeepingData();
        _index = cur is null ? 0 : Math.Max(0, _pages.FindIndex(p => p.Loc.Id == cur.Loc.Id));
        RenderList();
    }

    void LoadPagesKeepingData()
    {
        var old = _pages.ToDictionary(p => p.Loc.Id);
        _pages.Clear();
        if (_s.UseCurrentLocation) _pages.Add(old.TryGetValue("current", out var c) ? c : Entry(new WeatherLocation { Id = "current", Name = "My Location", IsCurrent = true, Latitude = double.NaN, Longitude = double.NaN }));
        foreach (var l in _s.Locations) _pages.Add(old.TryGetValue(l.Id, out var e) ? e : Entry(l));
    }

    // ───────── pages ─────────

    /// <summary>Shows page <paramref name="index"/>; <paramref name="from"/> is the side it slides in from (−1, 0, 1).</summary>
    void ShowPage(int index, int from)
    {
        _index = Math.Clamp(index, 0, Math.Max(0, _pages.Count - 1));
        _pageHost.Children.Clear();
        UpdateDots();
        if (_pages.Count == 0)
        {
            _pageHost.Children.Add(EmptyState());
            ApplySky();
            return;
        }
        var e = _pages[_index];
        if (!_built.TryGetValue(e.Loc.Id, out var page)) _built[e.Loc.Id] = page = BuildPage(e);
        if (page.Parent is Panel p) p.Children.Remove(page);
        _pageHost.Children.Add(page);
        ApplySky();
        if (from != 0 && Anim.Enabled && !Anim.Reduced)
        {
            Anim.To(_pageMove, TranslateTransform.XProperty, 0, 320, Anim.Spring, from: from * Math.Min(240, ActualWidth / 3));
            page.Opacity = 0;
            Anim.Fade(page, 1, 200);
        }
        else Anim.Set(_pageMove, TranslateTransform.XProperty, 0);
        // Only fetch on its own when the last try didn't fail (Rebuild after a failure comes back here).
        if (e.Forecast is null && !e.Loading && e.Error is null) _ = RefreshPage(_index, force: false);
        AutomationProperties.SetName(_pageHost, e.Loc.Name);
        if (page is ScrollViewer sv) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (sv.Parent == _pageHost) SkyFollow(sv); });
    }

    /// <summary>Tells the sky how far the page has scrolled and where its cards' top edges are.</summary>
    void SkyFollow(ScrollViewer sv)
    {
        _sky.SetParallax(sv.VerticalOffset);
        var ledges = new List<(double, double, double)>();
        try
        {
            if (!_sky.IsVisible || !sv.IsVisible) return;
            double h = _sky.ActualHeight;
            foreach (var card in WeatherCards.CardsIn(sv))
            {
                if (!card.IsVisible || card.ActualWidth < 40) continue;
                var p = card.TranslatePoint(new Point(0, 0), _sky);
                if (p.Y < 60 || p.Y > h - 10) continue;
                // Inside the rounded corners.
                ledges.Add((p.X + 18, p.X + card.ActualWidth - 18, p.Y + 0.5));
            }
        }
        catch (InvalidOperationException) { /* not in the same tree (being swapped) */ }
        _sky.SetLedges(ledges);
    }

    FrameworkElement EmptyState()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, Margin = new Thickness(24) };
        var icon = WeatherIcon.Create(WeatherService.Sky.PartlyCloudy, true, 90);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var t = WeatherCards.T("Add a place", 26, weight: FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 16, 0, 8);
        s.Children.Add(t);
        var d = WeatherCards.T("Search for a city, or turn on “My Location” in the menu to see the weather where you are.", 15, sub: true, wrap: true);
        d.TextAlignment = TextAlignment.Center;
        s.Children.Add(d);
        var b = new GlassButton(Glyph.Add, "Add a city", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
        b.Click += () => _ = AddCity(null);
        s.Children.Add(b);
        var c = new GlassButton("\uE81D", "Use my location") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        c.Click += () => { _s.UseCurrentLocation = true; Save(); LoadPagesKeepingData(); ShowPage(0, 0); _ = Startup(); };
        s.Children.Add(c);
        return s;
    }

    /// <summary>The live sky for a place: the conditions now, the time of day from sunrise/sunset, wind, the Moon at night.</summary>
    static SkySpec SpecFor(WeatherEntry? e)
    {
        var f = e?.Forecast;
        if (f is not null) return WeatherSky.For(f, double.IsFinite(e!.Loc.Latitude) ? e.Loc.Latitude : 45, DateTime.UtcNow);
        int code = 2;
        bool day = DateTime.Now.Hour is >= 7 and < 19;
        return new SkySpec(WeatherCodes.Visual(code), day ? DayPart.Day : DayPart.Night, day ? 0.6 : -0.6);
    }

    void ApplySky()
    {
        var e = Current;
        var spec = SpecFor(e);
        // Only Weather's "Moving sky" and Arctolite's own motion settings stop it (WeatherSkyView checks those itself).
        _sky.Visibility = _listView.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        _sky.Show(e?.Loc.Id ?? "", spec, _s.Effects);
        WeatherCards.SetCardAlpha(SkyReadability.CardAlpha(spec));
        // The window's own background (under the sky, and while it starts) takes the sky's top colour.
        var top = new SolidColorBrush(_sky.Front.TopColor);
        top.Freeze();
        Background = top;
        TitleText.Foreground = WeatherCards.Fg;
        Subtitle.Foreground = WeatherCards.Sub;
        WindowControls.SetForeground(WeatherCards.Fg);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(WeatherCards.Fg);
        foreach (UIElement old in _backdrop.Children) WeatherBackdrop.Stop(old);
        _backdrop.Children.Clear();
        SetSubtitle(e is null ? null : e.Loading && e.Forecast is null ? "Updating…" : null);
    }

    void UpdateDots()
    {
        _dots.Children.Clear();
        for (int i = 0; i < _pages.Count; i++)
        {
            int idx = i;
            FrameworkElement dot = _pages[i].Loc.IsCurrent
                ? Ui.Icon("\uE81D", 10, i == _index ? WeatherCards.Fg : WeatherCards.Sub)
                : new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = i == _index ? WeatherCards.Fg : WeatherCards.Track };
            var hit = new Border { Background = Brushes.Transparent, Width = 22, Height = 44, Child = dot, Cursor = Cursors.Hand };
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            dot.VerticalAlignment = VerticalAlignment.Center;
            hit.MouseLeftButtonUp += (_, ev) => { ev.Handled = true; ShowPage(idx, Math.Sign(idx - _index)); };
            AutomationProperties.SetName(hit, _pages[i].Loc.Name);
            _dots.Children.Add(hit);
        }
        _bottom.Visibility = _pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    void BuildBottom()
    {
        var bar = new Border { Background = new SolidColorBrush(Color.FromArgb(0x40, 0x06, 0x0C, 0x18)), CornerRadius = new CornerRadius(22), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(4, 0, 4, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var prev = new GlassButton(Glyph.ChevronLeft, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
        prev.SetRest(Brushes.Transparent);
        prev.SetForeground(WeatherCards.Fg);
        prev.Click += () => Go(-1);
        AutomationProperties.SetName(prev, "Previous place");
        var next = new GlassButton(Glyph.ChevronRight, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
        next.SetRest(Brushes.Transparent);
        next.SetForeground(WeatherCards.Fg);
        next.Click += () => Go(1);
        AutomationProperties.SetName(next, "Next place");
        row.Children.Add(prev);
        row.Children.Add(_dots);
        row.Children.Add(next);
        bar.Child = row;
        _bottom.Children.Add(bar);
    }

    void Go(int dir)
    {
        int j = _index + dir;
        if (j < 0 || j >= _pages.Count) { Anim.To(_pageMove, TranslateTransform.XProperty, 0, 300, Anim.Spring, from: -dir * 30); return; }
        ShowPage(j, dir);
    }

    static bool InHorizontalScroller(object? source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ScrollViewer { Tag: "hscroll" }) return true;
        return false;
    }

    bool SwipeMove(Point p)
    {
        double dx = p.X - _swipeStart.X, dy = p.Y - _swipeStart.Y;
        if (!_swiping)
        {
            if (Math.Abs(dx) < 18 || Math.Abs(dx) < Math.Abs(dy) * 1.5 || _pages.Count < 2) return false;
            _swiping = true;
        }
        bool edge = dx > 0 && _index == 0 || dx < 0 && _index == _pages.Count - 1;
        Anim.Set(_pageMove, TranslateTransform.XProperty, edge ? dx * 0.3 : dx);
        // The next place's sky fades in as you drag towards it.
        if (!edge && Math.Abs(dx) > 2)
        {
            var next = _pages[_index + (dx < 0 ? 1 : -1)];
            _sky.Peek(next.Loc.Id, SpecFor(next), _s.Effects, Math.Abs(dx) / Math.Max(240, ActualWidth * 0.6));
        }
        else _sky.EndPeek();
        return true;
    }

    void SwipeEnd()
    {
        _swiping = false;
        double x = _pageMove.X;
        int dir = x < -Math.Max(80, ActualWidth * 0.18) ? 1 : x > Math.Max(80, ActualWidth * 0.18) ? -1 : 0;
        int j = _index + dir;
        if (dir != 0 && j >= 0 && j < _pages.Count) ShowPage(j, dir);
        else { Anim.To(_pageMove, TranslateTransform.XProperty, 0, 300, Anim.Spring); _sky.EndPeek(); }
    }

    FrameworkElement BuildPage(WeatherEntry e)
    {
        var u = _units;
        var col = new StackPanel { MaxWidth = 760, Margin = new Thickness(16, 0, 16, 80) };
        var f = e.Forecast;

        // Header: place, big temperature, condition, high / low.
        var head = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 18) };
        if (e.Loc.IsCurrent)
        {
            var my = WeatherCards.T("MY LOCATION", 12, sub: true, weight: FontWeights.SemiBold);
            my.HorizontalAlignment = HorizontalAlignment.Center;
            head.Children.Add(my);
        }
        var name = WeatherCards.T(e.Loc.Name, 32, weight: FontWeights.Normal);
        name.FontFamily = Theme.DisplayFont;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(name);
        if (f is null)
        {
            var msg = WeatherCards.T(e.Error ?? (e.Loading || double.IsFinite(e.Loc.Latitude) ? "Getting the forecast…" : "Finding where you are…"), 16, sub: true, wrap: true);
            msg.TextAlignment = TextAlignment.Center;
            msg.Margin = new Thickness(0, 30, 0, 0);
            head.Children.Add(msg);
            if (e.Error is not null)
            {
                var retry = new GlassButton(Glyph.Refresh, "Try again") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
                retry.Click += () => _ = RefreshPage(_pages.IndexOf(e), force: true);
                head.Children.Add(retry);
            }
            col.Children.Add(head);
            return Scroll(col);
        }
        var big = WeatherCards.T(u.Deg(f.Temp), 96, weight: FontWeights.Light);
        big.FontFamily = Theme.DisplayFont;
        big.HorizontalAlignment = HorizontalAlignment.Center;
        big.Margin = new Thickness(18, -6, 0, -6);
        head.Children.Add(big);
        var cond = WeatherCards.T(WeatherService.Describe(f.Code, f.IsDay), 20, weight: FontWeights.SemiBold);
        cond.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(cond);
        if (f.Today is { } today)
        {
            var hl = WeatherCards.T($"H:{u.Deg(today.High)}  L:{u.Deg(today.Low)}", 18, weight: FontWeights.SemiBold);
            hl.HorizontalAlignment = HorizontalAlignment.Center;
            head.Children.Add(hl);
        }
        AutomationProperties.SetName(head, $"{e.Loc.Name}: {u.Deg(f.Temp)}, {WeatherService.Describe(f.Code, f.IsDay)}");
        col.Children.Add(head);

        // Official alerts (winter storm, ice, tornado…): a coloured banner each, details on tap.
        if (e.ActiveAlerts is { Count: > 0 } active) col.Children.Add(AlertBanner(e, active, f));

        // Hourly strip.
        var hours = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var h in f.Hours.Take(49))
        {
            var c = new StackPanel { Width = 58, Margin = new Thickness(0, 0, 2, 0) };
            bool now = h == f.Hours[0];
            var t = WeatherCards.T(now ? "Now" : h.Time.Hour == 0 ? h.Time.ToString("ddd", CultureInfo.CurrentCulture) : HourLabel(h.Time), 15, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            c.Children.Add(t);
            var icon = WeatherIcon.Create(WeatherService.Kind(h.Code), h.IsDay, 30);
            icon.Margin = new Thickness(0, 8, 0, 0);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            c.Children.Add(icon);
            var pp = WeatherCards.T(h.PrecipChance >= 10 ? $"{h.PrecipChance:0}%" : " ", 12, weight: FontWeights.SemiBold);
            pp.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0xD1, 0xFF));
            pp.HorizontalAlignment = HorizontalAlignment.Center;
            c.Children.Add(pp);
            var temp = WeatherCards.T(u.Deg(h.Temp), 18, weight: FontWeights.SemiBold);
            temp.HorizontalAlignment = HorizontalAlignment.Center;
            temp.Margin = new Thickness(0, 4, 0, 0);
            c.Children.Add(temp);
            if (double.IsFinite(h.Wind)) c.Children.Add(WindMark(h.Wind, h.WindDir, u));
            AutomationProperties.SetName(c, $"{(now ? "Now" : h.Time.ToString("ddd HH:mm", CultureInfo.CurrentCulture))}: {u.Deg(h.Temp)}, {WeatherService.Describe(h.Code, h.IsDay)}"
                + (h.PrecipChance >= 10 ? $", {h.PrecipChance:0}% chance of precipitation" : "")
                + (double.IsFinite(h.Wind) ? $", wind {(WeatherText.Compass(h.WindDir) is { Length: > 0 } wd ? wd + " " : "")}{u.WindText(h.Wind)}" : ""));
            hours.Children.Add(c);
        }
        var hscroll = new ScrollViewer { Content = hours, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Tag = "hscroll" };
        hscroll.PreviewMouseWheel += (_, ev) =>
        {
            // Wheel over the strip scrolls it sideways only with Shift; otherwise the page scrolls.
            ev.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift) { hscroll.ScrollToHorizontalOffset(hscroll.HorizontalOffset - ev.Delta); return; }
            (hscroll.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(ev.MouseDevice, ev.Timestamp, ev.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = hscroll });
        };
        hscroll.ManipulationBoundaryFeedback += (_, ev) => ev.Handled = true;
        HorizontalScroll.Enable(hscroll); // touch (an up/down drag scrolls the page), touchpad sideways swipes
        var hourly = new StackPanel();
        var summary = WeatherCards.T(WeatherText.HourlySummary(f, WeatherService.Describe), 15, wrap: true);
        hourly.Children.Add(summary);
        hourly.Children.Add(new Border { Height = 1, Background = WeatherCards.CardLine, Margin = new Thickness(0, 10, 0, 10) });
        hourly.Children.Add(hscroll);
        col.Children.Add(WeatherCards.Card("48-hour forecast", hourly, "\uE823"));

        // Ten days.
        var days = new StackPanel();
        double min = f.Days.Where(d => double.IsFinite(d.Low)).Select(d => d.Low).DefaultIfEmpty(0).Min();
        double max = f.Days.Where(d => double.IsFinite(d.High)).Select(d => d.High).DefaultIfEmpty(1).Max();
        for (int i = 0; i < f.Days.Count; i++)
        {
            var d = f.Days[i];
            var g = new Grid { MinHeight = 48 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            var dn = WeatherCards.T(i == 0 ? "Today" : d.Date.ToString("ddd"), 18, weight: FontWeights.SemiBold);
            var dayAlerts = AlertsOn(e, f, d.Date);
            if (dayAlerts.Count > 0)
            {
                var nameRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                nameRow.Children.Add(dn);
                var warn = Ui.Icon("\uE7BA", 13, new SolidColorBrush(WeatherAlertService.Colour(dayAlerts.Max(a => a.Severity))));
                warn.Margin = new Thickness(6, 2, 0, 0);
                nameRow.Children.Add(warn);
                g.Children.Add(nameRow);
            }
            else g.Children.Add(dn);
            int dayIndex = i;
            g.Background = Brushes.Transparent;
            g.Cursor = Cursors.Hand;
            g.MouseLeftButtonUp += (_, ev) => { if (_swiping) return; ev.Handled = true; _ = ShowDay(e, dayIndex); };
            var ic = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var ico = WeatherIcon.Create(WeatherService.Kind(d.Code), true, 26);
            ico.HorizontalAlignment = HorizontalAlignment.Left;
            ic.Children.Add(ico);
            if (d.PrecipChance >= 30)
            {
                var pc = WeatherCards.T($"{d.PrecipChance:0}%", 11, weight: FontWeights.SemiBold);
                pc.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0xD1, 0xFF));
                ic.Children.Add(pc);
            }
            Grid.SetColumn(ic, 1);
            g.Children.Add(ic);
            var lo = WeatherCards.T(u.Deg(d.Low), 18, sub: true, weight: FontWeights.SemiBold);
            lo.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(lo, 2);
            g.Children.Add(lo);
            var bar = WeatherCards.RangeBar(d.Low, d.High, min, max, i == 0 ? f.Temp : null);
            Grid.SetColumn(bar, 3);
            g.Children.Add(bar);
            var hi = WeatherCards.T(u.Deg(d.High), 18, weight: FontWeights.SemiBold);
            hi.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(hi, 4);
            g.Children.Add(hi);
            AutomationProperties.SetName(g, $"{(i == 0 ? "Today" : d.Date.ToString("dddd"))}: {WeatherService.Describe(d.Code, true)}, low {u.Deg(d.Low)}, high {u.Deg(d.High)}" + (d.PrecipChance >= 30 ? $", {d.PrecipChance:0}% chance of rain" : "") + (dayAlerts.Count > 0 ? ", weather alert" : "") + ". Tap for details.");
            if (i > 0) days.Children.Add(new Border { Height = 1, Background = WeatherCards.CardLine });
            days.Children.Add(g);
        }
        var tapHint = WeatherCards.T("Tap a day for its details.", 12, sub: true);
        tapHint.Margin = new Thickness(0, 6, 0, 0);
        days.Children.Add(tapHint);
        col.Children.Add(WeatherCards.Card($"{f.Days.Count}-day forecast", days, "\uE787"));

        // Small cards.
        var tiles = new UniformGrid { Columns = ActualWidth > 900 ? 3 : 2 };
        if (e.Air is { } aq && double.IsFinite(aq.UsAqi))
            tiles.Children.Add(WeatherCards.Tile("Air quality", $"{aq.UsAqi:0}", WeatherText.AqiLevel(aq.UsAqi), null,
                WeatherCards.Scale(aq.UsAqi / 300.0, 0x34C759, 0xFFD60A, 0xFF9F0A, 0xFF453A, 0xAF52DE, 0x7E1F23),
                WeatherText.AqiAdvice(aq.UsAqi) + (double.IsFinite(aq.Pm25) ? $" PM2.5 {aq.Pm25:0} µg/m³." : "")));
        tiles.Children.Add(WeatherCards.Tile("UV index", double.IsFinite(f.Uv) ? $"{Math.Round(f.Uv):0}" : "--", WeatherText.UvLevel(f.Uv), "\uE706",
            WeatherCards.Scale(f.Uv / 11.0, 0x34C759, 0xFFD60A, 0xFF9F0A, 0xFF453A, 0xAF52DE),
            f.Today is { } td && double.IsFinite(td.UvMax) ? $"Up to {Math.Round(td.UvMax):0} today. {WeatherText.UvAdvice(td.UvMax)}" : WeatherText.UvAdvice(f.Uv)));
        var (sunLabel, sunTime, other) = WeatherText.NextSun(f);
        tiles.Children.Add(WeatherCards.Tile(sunLabel, sunTime?.ToString("HH:mm") ?? "--", null, "\uE706",
            WeatherCards.SunArc(f.Today?.Sunrise, f.Today?.Sunset, f.LocalNow),
            other is { } o ? (sunLabel == "Sunrise" ? "Sunset: " : "Sunrise: ") + o.ToString("HH:mm") : null));
        tiles.Children.Add(WeatherCards.Tile("Wind", u.WindText(f.WindSpeed), WeatherText.Compass(f.WindDirection) is { Length: > 0 } dir ? "from the " + dir : null, null,
            WeatherCards.Compass(f.WindDirection, $"{Math.Round(u.ToWind(f.WindSpeed)):0}\n{u.WindLabel}"),
            double.IsFinite(f.WindGusts) ? "Gusts " + u.WindText(f.WindGusts) : null));
        tiles.Children.Add(WeatherCards.Tile("Precipitation", u.PrecipText(f.Today?.PrecipSum ?? 0), "Today", null, null,
            f.Next24hPrecip > 0.05 ? $"{u.PrecipText(f.Next24hPrecip)} expected in the next 24 hours." : "None expected in the next 24 hours."));
        tiles.Children.Add(WeatherCards.Tile("Feels like", u.Deg(f.FeelsLike), null, null, null, WeatherText.FeelsNote(f.Temp, f.FeelsLike)));
        tiles.Children.Add(WeatherCards.Tile("Humidity", double.IsFinite(f.Humidity) ? $"{f.Humidity:0}%" : "--", null, null, null, WeatherText.HumidityNote(f.Humidity, f.DewPoint, u)));
        tiles.Children.Add(WeatherCards.Tile("Visibility", u.VisibilityText(f.Visibility), null, Glyph.View, null, WeatherText.VisibilityNote(f.Visibility)));
        tiles.Children.Add(WeatherCards.Tile("Pressure", u.PressureText(f.Pressure), null, Glyph.Speed, null, null));
        col.Children.Add(tiles);

        // Radar.
        var map = RadarPreview.Create(e.Loc.Latitude, e.Loc.Longitude, 260, dark: !(f.IsDay && P.IsLight));
        var mapFrame = new Border { CornerRadius = new CornerRadius(14), Child = map, Cursor = Cursors.Hand };
        mapFrame.SizeChanged += (_, ev) => mapFrame.Clip = new RectangleGeometry(new Rect(ev.NewSize), 14, 14);
        mapFrame.MouseLeftButtonUp += (_, ev) => { if (!_swiping) { ev.Handled = true; OpenRadar(); } };
        var mapStack = new StackPanel();
        mapStack.Children.Add(mapFrame);
        var attr = WeatherCards.T(RadarPreview.Attribution + " · Tap for the animated map", 11, sub: true, wrap: true);
        attr.Margin = new Thickness(2, 8, 0, 0);
        mapStack.Children.Add(attr);
        col.Children.Add(WeatherCards.Card("Precipitation radar", mapStack, "\uE909"));

        var credit = WeatherAlertService.Credit(e.Alerts.Source);
        var foot = WeatherCards.T($"Weather data by Open-Meteo.com (CC BY 4.0) · Updated {e.Cache.Fetched.LocalDateTime:HH:mm}"
            + (credit.Length > 0 ? " · " + credit : e.Alerts.Note is { } note ? " · " + note : "")
            + (e.Error is not null ? " · " + e.Error : ""), 12, sub: true, wrap: true);
        foot.TextAlignment = TextAlignment.Center;
        foot.Margin = new Thickness(0, 14, 0, 0);
        col.Children.Add(foot);
        return Scroll(col);
    }

    FrameworkElement Scroll(UIElement content)
    {
        var indicator = new Border();
        var stack = new StackPanel();
        stack.Children.Add(indicator);
        stack.Children.Add(content);
        var sv = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        var pull = new News.PullToRefresh(sv, indicator, WeatherCards.Fg);
        pull.Refresh += () => _ = RefreshPage(_index, force: true);
        // The sky follows the page: parallax as it scrolls, rain on the cards' top edges.
        sv.ScrollChanged += (_, _) => { if (sv.Parent == _pageHost) SkyFollow(sv); };
        return sv;
    }

    // ───────── list of places ─────────

    void ShowList(bool show)
    {
        _listView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _stage.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        // The list has its own look: the sky sleeps under it.
        _sky.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (show)
        {
            RenderList();
            Background = WindowBackground;
            TitleText.Foreground = P.Text;
            WindowControls.SetForeground(P.Text);
            foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
            Anim.FadeIn(_listView, 140);
        }
        else ApplySky();
    }

    void RenderList()
    {
        _listView.Children.Clear();
        var stack = new StackPanel { MaxWidth = 720, Margin = new Thickness(16, 0, 16, 40) };
        foreach (var e in _pages)
        {
            var f = e.Forecast;
            var g = new Grid { Margin = new Thickness(18, 14, 18, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(WeatherCards.T(e.Loc.IsCurrent ? "My Location" : e.Loc.Name, 22, weight: FontWeights.Bold));
            left.Children.Add(WeatherCards.T(e.Loc.IsCurrent ? e.Loc.Name : f is not null ? DateTime.UtcNow.AddSeconds(f.UtcOffsetSeconds).ToString("HH:mm") : e.Loc.Detail, 14, weight: FontWeights.SemiBold));
            var cond = WeatherCards.T(f is null ? e.Error ?? "" : WeatherService.Describe(f.Code, f.IsDay), 14, sub: true);
            cond.Margin = new Thickness(0, 18, 0, 0);
            left.Children.Add(cond);
            g.Children.Add(left);
            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var temp = WeatherCards.T(f is null ? "--" : _units.Deg(f.Temp), 46, weight: FontWeights.Light);
            temp.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(temp);
            if (f?.Today is { } td)
            {
                var hl = WeatherCards.T($"H:{_units.Deg(td.High)}  L:{_units.Deg(td.Low)}", 14, weight: FontWeights.SemiBold);
                hl.HorizontalAlignment = HorizontalAlignment.Right;
                right.Children.Add(hl);
            }
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            var card = new Border { CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 0, 10), Background = WeatherBackdrop.Brush(f?.Code ?? 2, f?.IsDay ?? true), Child = g, Cursor = Cursors.Hand, MinHeight = 110 };
            var row = new News.SwipeRow(card, Brushes.Transparent, null,
                new News.SwipeSpec(Glyph.Delete, e.Loc.IsCurrent ? "Hide" : "Delete", Color.FromRgb(0xFF, 0x3B, 0x30), () => RemovePage(e)));
            row.SizeChanged += (_, ev) => row.Clip = new RectangleGeometry(new Rect(ev.NewSize), 20, 20);
            row.Margin = new Thickness(0, 0, 0, 10);
            card.Margin = new Thickness(0);
            row.Tapped += () => { int i = _pages.IndexOf(e); ShowList(false); ShowPage(i, 0); };
            row.MenuRequested += anchor => ShowMenu(new List<MenuItemSpec>
            {
                new(Glyph.ChevronLeft, "Move up", () => MovePage(e, -1), !e.Loc.IsCurrent && _s.Locations.FindIndex(l => l.Id == e.Loc.Id) > 0),
                new(Glyph.ChevronRight, "Move down", () => MovePage(e, 1), !e.Loc.IsCurrent && _s.Locations.FindIndex(l => l.Id == e.Loc.Id) < _s.Locations.Count - 1),
                new(Glyph.Refresh, "Refresh", () => _ = RefreshPage(_pages.IndexOf(e), true)),
                new(Glyph.Delete, e.Loc.IsCurrent ? "Hide My Location" : "Delete", () => RemovePage(e), Danger: true),
            }, anchor, e.Loc.Name);
            AutomationProperties.SetName(row, $"{e.Loc.Name}: {(f is null ? "" : _units.Deg(f.Temp) + ", " + WeatherService.Describe(f.Code, f.IsDay))}");
            stack.Children.Add(row);
        }
        var add = new GlassButton(Glyph.Add, "Add a city", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        add.Click += () => _ = AddCity(null);
        stack.Children.Add(add);
        if (!_s.UseCurrentLocation)
        {
            var my = new GlassButton("\uE81D", "Show My Location") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            my.Click += () => { _s.UseCurrentLocation = true; Save(); LoadPagesKeepingData(); RenderList(); _ = Startup(); };
            stack.Children.Add(my);
        }
        var hint = Text("Swipe a place left to delete it; right-click or press and hold to reorder.", 13, sub: true, wrap: true);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 16, 0, 0);
        stack.Children.Add(hint);
        var sv = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        sv.ManipulationBoundaryFeedback += (_, ev) => ev.Handled = true;
        _listView.Children.Add(sv);
    }

    // ───────── menus and settings ─────────

    void MoreMenu(FrameworkElement? anchor)
    {
        var e = Current;
        ShowMenu(new List<MenuItemSpec>
        {
            new("\uE8FD", "Locations", () => ShowList(true), Hint: "L"),
            new(Glyph.Add, "Add a city…", () => _ = AddCity(null)),
            new("\uE909", "Radar map", OpenRadar, e is not null && double.IsFinite(e.Loc.Latitude), Hint: "M"),
            new("-", "-", null),
            new(Glyph.Settings, "Settings…", () => _ = SettingsSheet()),
        }, anchor);
    }

    async Task SettingsSheet()
    {
        bool changed = false;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Weather settings"));
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 12, 0, 4); s.Children.Add(l); }
            void Toggle(string title, string? detail, bool on, Action<bool> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); changed = true; };
                AutomationProperties.SetName(sw, title);
                DockPanel.SetDock(sw, Dock.Right);
                g.Children.Add(sw);
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                st.Children.Add(Ui.Text(title, 15, Theme.Text));
                if (detail is not null) st.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                g.Children.Add(st);
                s.Children.Add(g);
            }
            ChoiceChips Chips(string[] labels, string[] values, string current, Action<string> set)
            {
                var c = new ChoiceChips(labels, Math.Max(0, Array.IndexOf(values, current)));
                c.SelectionChanged += i => { set(values[i]); changed = true; };
                s.Children.Add(c);
                return c;
            }
            var launcher = WeatherApp.LauncherUnit();
            Label("TEMPERATURE");
            Chips(new[] { launcher is null ? "Automatic" : "Like the Home widget", "°C", "°F" }, Temps, _s.Temperature, v => _s.Temperature = v);
            Label("WIND");
            Chips(new[] { "Automatic", "km/h", "mph", "m/s", "knots" }, Winds, _s.Wind, v => _s.Wind = v);
            Label("PRECIPITATION");
            Chips(new[] { "Automatic", "mm", "inches" }, Precips, _s.Precipitation, v => _s.Precipitation = v);
            Label("LOCATION");
            Toggle("Show My Location", "A page for where this PC is, first in the list.", _s.UseCurrentLocation, v => _s.UseCurrentLocation = v);
            Toggle("Precise location (Windows)", "Uses Windows location (GPS or Wi-Fi). Off: roughly your city, from your internet connection. Turn on Location in Windows Settings › Privacy › Location if it's refused.", _s.PreciseLocation, v => _s.PreciseLocation = v);
            Label("ALERTS");
            Toggle("Severe weather notifications", "A Windows notification for new severe or extreme official alerts (winter storm, ice storm, tornado…) at the first place in your list. US and Canada.", _s.AlertNotifications, v => _s.AlertNotifications = v);
            Label("LOOK");
            var skyState = Ui.Text(_sky.Front.Motion.Describe(), 12, Theme.SubText, wrap: true);
            Toggle("Moving sky", "Rain, snow, clouds, fog, lightning and stars move behind the whole window. Only this switch and Arctolite's Reduce motion keep it still; battery saver lowers the frame rate.", _s.Effects, v =>
            {
                _s.Effects = v;
                ApplySky();
                skyState.Text = _sky.Front.Motion.Describe();
            });
            skyState.Margin = new Thickness(0, 0, 0, 6);
            s.Children.Add(skyState);
            void OnMotion() => skyState.Text = _sky.Front.Motion.Describe();
            _sky.MotionChanged += OnMotion;
            skyState.Unloaded += (_, _) => _sky.MotionChanged -= OnMotion;
            var look = new LookChooser(Looks.Parse(LookName));
            look.Chosen += l => { SetLook(l); _s.Look = l.ToString(); changed = true; };
            var lookNote = Ui.Text("For the places list, menus and the radar map; forecasts always follow the sky.", 12, Theme.SubText, wrap: true);
            s.Children.Add(look);
            s.Children.Add(lookNote);
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(close));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 600);
        if (!changed) return;
        Save();
        ComputeUnits();
        var id = Current?.Loc.Id;
        LoadPagesKeepingData();
        _built.Clear();
        _index = Math.Max(0, _pages.FindIndex(p => p.Loc.Id == id));
        ShowPage(_index, 0);
        if (_s.UseCurrentLocation) _ = Startup();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen || Keyboard.FocusedElement is TextBox) return;
        var mods = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Left or Key.PageUp when mods == ModifierKeys.None && _listView.Visibility != Visibility.Visible: Go(-1); e.Handled = true; break;
            case Key.Right or Key.PageDown when mods == ModifierKeys.None && _listView.Visibility != Visibility.Visible: Go(1); e.Handled = true; break;
            case Key.F5: _ = RefreshPage(_index, force: true); e.Handled = true; break;
            case Key.R when mods == ModifierKeys.Control: _ = RefreshPage(_index, force: true); e.Handled = true; break;
            case Key.N when mods == ModifierKeys.Control: _ = AddCity(null); e.Handled = true; break;
            case Key.L when mods == ModifierKeys.None: ShowList(_listView.Visibility != Visibility.Visible); e.Handled = true; break;
            case Key.M when mods == ModifierKeys.None: OpenRadar(); e.Handled = true; break;
            case Key.Escape when _listView.Visibility == Visibility.Visible: ShowList(false); e.Handled = true; break;
            case >= Key.D1 and <= Key.D9 when mods == ModifierKeys.None: ShowPage(e.Key - Key.D1, 0); e.Handled = true; break;
        }
    }

    // ───────── radar map ─────────

    void OpenRadar()
    {
        var e = Current;
        if (e is null || !double.IsFinite(e.Loc.Latitude)) { Toast("Add a place first"); return; }
        var w = new RadarWindow(e.Loc, P.Chosen) { Owner = this };
        w.Show();
    }
}

/// <summary>
/// The animated precipitation map: Leaflet (loaded from a CDN) with OpenStreetMap/CARTO tiles and RainViewer's radar
/// frames for the past two hours, playing in a loop. Runs in Edge's engine; links in the credits open in the browser.
/// </summary>
sealed class RadarWindow : AppWindow
{
    readonly WebView2 _view = new();

    public RadarWindow(WeatherLocation loc, AppLook look) : base(WeatherApp.Info, look, 1000, 760)
    {
        TitleText.Text = "Radar";
        SetSubtitle(loc.Name);
        var status = Text("Loading the map…", 15, sub: true);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        Body.Children.Add(status);
        Body.Children.Add(_view);
        Arctolite.UI.WebViewSleep.Attach(Body, _view); // 3.18: the radar sleeps while nobody can see it
        _view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, P.Solid.Color.R, P.Solid.Color.G, P.Solid.Color.B);
        Closed += (_, _) => { try { _view.Dispose(); } catch { } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled && !Sheets.IsOpen) { Close(); e.Handled = true; } };
        Loaded += async (_, _) =>
        {
            try
            {
                var frames = await RadarPreview.FramesJson();
                // 3.18: the content environment shared with Mail, News, Reader and Notes (else Weather's own folder).
                var env = await Arctolite.UI.WebViewEnvironments.ContentAsync(Path.Combine(AppHost.DataDir(WeatherApp.Info), "WebView2"));
                await _view.EnsureCoreWebView2Async(env);
                var core = _view.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.NavigationStarting += (_, a) =>
                {
                    if (a.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || a.Uri == "about:blank") return;
                    a.Cancel = true;
                    News.WebLinks.Open(a.Uri);
                };
                core.NewWindowRequested += (_, a) => { a.Handled = true; News.WebLinks.Open(a.Uri); };
                core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
                core.NavigateToString(Html(loc, frames, P.IsLight));
                status.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                status.Text = "The map couldn't load: " + (ex is WeatherException ? ex.Message : ex.Message);
                Log.Info("Radar map: " + ex.Message);
            }
        };
    }

    static string Html(WeatherLocation loc, string framesJson, bool light)
    {
        // The frame list is checked JSON (not page text), so it's safe to embed as a script value.
        using (JsonDocument.Parse(framesJson)) { }
        framesJson = framesJson.Replace("</", "<\\/");
        string lat = ForecastParser.Inv(loc.Latitude), lon = ForecastParser.Inv(loc.Longitude);
        string tiles = light ? "https://{s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png" : "https://{s}.basemaps.cartocdn.com/dark_all/{z}/{x}/{y}{r}.png";
        string bg = light ? "#f2f2f7" : "#0b0b0d", fg = light ? "#1c1c1e" : "#fff", panel = light ? "rgba(255,255,255,.88)" : "rgba(28,28,32,.85)";
        return $$"""
            <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" crossorigin="">
            <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js" crossorigin=""></script>
            <style>
              html,body,#map{height:100%;margin:0;background:{{bg}};font-family:"Segoe UI Variable Text","Segoe UI",sans-serif;}
              #bar{position:absolute;left:50%;bottom:22px;transform:translateX(-50%);z-index:1000;display:flex;gap:12px;align-items:center;
                   background:{{panel}};color:{{fg}};border-radius:24px;padding:6px 16px 6px 6px;box-shadow:0 8px 30px rgba(0,0,0,.35);}
              #play{width:44px;height:44px;border-radius:22px;border:0;background:#0a84ff;color:#fff;font-size:18px;cursor:pointer;}
              #slider{width:min(46vw,360px);height:28px;}
              #time{min-width:64px;font-weight:600;font-variant-numeric:tabular-nums;}
            </style></head><body>
            <div id="map"></div>
            <div id="bar"><button id="play" aria-label="Play or pause">❚❚</button><input id="slider" type="range" min="0" max="0" value="0" aria-label="Time"><span id="time"></span></div>
            <script>
            const data = {{framesJson}};
            const map = L.map('map', { zoomControl: true, attributionControl: true }).setView([{{lat}}, {{lon}}], 7);
            L.tileLayer('{{tiles}}', { maxZoom: 12, subdomains: 'abcd',
              attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors &copy; <a href="https://carto.com/attributions">CARTO</a> · Radar &copy; <a href="https://www.rainviewer.com/">RainViewer</a>' }).addTo(map);
            L.circleMarker([{{lat}}, {{lon}}], { radius: 7, color: '#fff', weight: 3, fillColor: '#0a84ff', fillOpacity: 1 }).addTo(map);
            const frames = (data.radar && data.radar.past || []).concat(data.radar && data.radar.nowcast || []);
            const layers = frames.map(f => L.tileLayer(data.host + f.path + '/256/{z}/{x}/{y}/2/1_1.png', { opacity: 0, maxNativeZoom: 7, maxZoom: 12, zIndex: 10 }));
            let i = Math.max(0, (data.radar && data.radar.past ? data.radar.past.length : 1) - 1), playing = true, timer = null;
            const slider = document.getElementById('slider'), time = document.getElementById('time'), play = document.getElementById('play');
            slider.max = Math.max(0, frames.length - 1);
            function show(n) {
              if (!frames.length) { time.textContent = 'No radar'; return; }
              layers.forEach((l, k) => { if (k === n) { if (!map.hasLayer(l)) l.addTo(map); l.setOpacity(0.8); } else if (map.hasLayer(l)) l.setOpacity(0); });
              // Preload the next frame.
              const next = layers[(n + 1) % layers.length]; if (!map.hasLayer(next)) next.addTo(map);
              const d = new Date(frames[n].time * 1000);
              time.textContent = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) + (data.radar.nowcast && n >= data.radar.past.length ? ' ⟶' : '');
              slider.value = n; i = n;
            }
            function tick() { show((i + 1) % frames.length); timer = setTimeout(tick, i === frames.length - 1 ? 1500 : 600); }
            play.onclick = () => { playing = !playing; play.textContent = playing ? '❚❚' : '▶'; clearTimeout(timer); if (playing) tick(); };
            slider.oninput = () => { playing = false; play.textContent = '▶'; clearTimeout(timer); show(+slider.value); };
            show(i); if (frames.length > 1) timer = setTimeout(tick, 800);
            </script></body></html>
            """;
    }
}
