using System.Net.NetworkInformation;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// Arctolite Maps' window: a big search bar on top, the map, and a column of round buttons beside it (nothing of the app's lies
/// on Google's page). Two maps: Google Maps' website and the OpenStreetMap map (MapsWindow.Osm.cs); only the one on screen
/// exists. Addresses and titles from the pages are strangers' words: they are shown as text and never obeyed.
/// </summary>
public sealed partial class MapsWindow : AppWindow
{
    static MapsData D => MapsApp.Data; static MapsLibrary Lib => MapsApp.Library; static bool Online => MapsApp.Online;
    readonly Grid _mapCell = new() { ClipToBounds = true }, _status = new() { IsVisible = false }; WebPane? _google; string? _wanted; bool _osm, _offline, _locating, _closed, _started, _asked;
    readonly Border _consent = new() { IsVisible = false }, _downloadBar = new() { IsVisible = false }; readonly StackPanel _banners = new();
    readonly Border _rail = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) }; readonly StackPanel _railStack = new(); readonly List<GlassButton> _railButtons = new(); GlassButton? _starButton, _locateButton, _streetButton;

    public MapsWindow() : base(MapsApp.Info, MapsApp.Data.Look, 1200, 820)
    {
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; WebPane.Pages = MapsApp.Answer; BuildBar();
        Body.RowDefinitions = new("Auto,*"); Body.ColumnDefinitions = new("*,Auto"); _banners.Children.Add(_consent); _banners.Children.Add(_downloadBar); Grid.SetColumnSpan(_banners, 2); Body.Children.Add(_banners); Grid.SetRow(_mapCell, 1); Body.Children.Add(_mapCell); Grid.SetRow(_rail, 1); Grid.SetColumn(_rail, 1); Body.Children.Add(_rail); _mapCell.Children.Add(_status); _mapCell.Children.Add(_side); _mapCell.Children.Add(_suggest); BuildRail(); Repaint();
        foreach (var b in new[] { _consent, _downloadBar }) { b.CornerRadius = new CornerRadius(16); b.Padding = new Thickness(16, 8, 8, 8); b.Margin = new Thickness(12, 0, 12, 10); }
        LookChanged += () => { Repaint(); Colour(); if (_osm) OpenOsm(_autoOffline); }; SizeChanged += (_, _) => Fit(); _mapCell.SizeChanged += (_, _) => FitSide(); MapsApp.DownloadChanged += OnDownload; OnDownload(); this.OnPreviewKeyDown(OnKey); NetworkChange.NetworkAddressChanged += OnNetwork;
        Deactivated += (_, _) => Keep(); Closed += (_, _) => OnClosed(); if (MapsUrls.IsMapsUrl(D.LastUrl)) _wanted = D.LastUrl; Say("sf:map", "Opening the map…", null); Opened += (_, _) => Dispatcher.UIThread.Post(Start, DispatcherPriority.Background);
    }
    /// <summary>The first map, once the window is there (and a link the app was opened with has had its say: <see cref="_asked"/>).</summary>
    void Start()
    {
        if (_started || _closed) return; _started = true; if (!WebPane.Available) { Say("sf:exclamationmark.triangle", "A part of the app is missing", "The map can't be shown without it. Install Arctolite Maps again."); return; }
        if (D.Engine == MapEngine.OpenStreetMap) { var v = _asked ? MapsUrls.ParseView(_wanted) : null; if (!_asked || v is not null) { _wanted = null; if (v is { } a) OpenOsm(at: (a.Latitude, a.Longitude, Math.Max(1, a.Zoom - 1))); else OpenOsm(); return; } }
        var url = _wanted ?? MapsUrls.Home; _wanted = null; Navigate(url);
    }

    // ───────── going somewhere ─────────

    /// <summary>Goes to a Google Maps address, or to the same point on the OpenStreetMap map when that is on screen.</summary>
    internal void Navigate(string url)
    {
        if (!_started) { _wanted = url; _asked = true; return; }
        if (_osm)
        {
            if (MapsUrls.ParseView(url) is { } v && !MapsUrls.Describe(url).IsDirections) { OsmGo(v.Latitude, v.Longitude, Math.Max(3, v.Zoom - 1)); return; }
            if (!Online) { Toast("You're offline: searching and directions need the internet. Downloaded maps and saved places still work."); return; } LeaveOsm(url); return;
        }
        if (!Online) { _wanted = url; ShowOffline(); return; }
        _offline = false; _wanted = url; var p = Google(); if (PageStandIn is { } f) p.Html(f(url), url); else p.Go(url);
    }
    /// <summary>For the checks: pages instead of Google's.</summary>
    internal static Func<string, string>? PageStandIn { get; set; }

    internal void Go(MapsTarget t)
    {
        if (t.ToUrl() is not { } url) { NotMaps(t.Url); return; } if (t.RecentText is { } r) { Lib.AddRecent(r); MapsApp.Save(); } if (t.Kind != MapsTargetKind.Url) SetSearchText(t.Label ?? t.Query ?? t.RecentText ?? ""); if (_osm && t.Kind == MapsTargetKind.Search && t.Query is { } q) { _ = SearchHere(q); return; } if (_osm && _osmReady && t.Kind == MapsTargetKind.Point) { ShowFound(new(t.Label is { } n ? Plain(n) : $"Spot {MapsUrls.Coord(Math.Round(t.Latitude, 4))}, {MapsUrls.Coord(Math.Round(t.Longitude, 4))}", "", t.Latitude, t.Longitude), move: false); OsmGo(t.Latitude, t.Longitude, Math.Max(3, t.Zoom - 1)); return; } Navigate(url);
    }
    void NotMaps(string? url) { if (!string.IsNullOrEmpty(url)) Toast("That isn't a Google Maps link", "Open in browser", () => OpenOutside(url)); }
    /// <summary>A link from another app (geo:…, arctolite-maps:text): anyone may have made it. It only ever moves the map.</summary>
    internal void FromOutside(string address)
    {
        if (address.Length > 4000) return; const string own = "arctolite-maps:"; if (address.StartsWith(own, StringComparison.OrdinalIgnoreCase)) address = MapsUrls.Decode(address[own.Length..].TrimStart('/')); else if (!address.StartsWith("geo:", StringComparison.OrdinalIgnoreCase)) return;
        Sheets.CancelTop(); BringForward(); if (MapsArgument.Parse(Plain(address, 2000)) is { } t) Go(t);
    }
    internal void BringForward() { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (!MacApp.Headless) Activate(); }
    /// <summary>A website: in Arctolite Browser if it's there, otherwise in the Mac's own browser. Web addresses only.</summary>
    static void OpenOutside(string url) { if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return; if (ArctoliteApps.Installed("browser")) ArctoliteApps.Open("browser", u.AbsoluteUri); else Mac.OpenUrl(u.AbsoluteUri); }
    /// <summary>Text from a page or a link on one line, without anything that hides or turns text around.</summary>
    static string Plain(string? s, int most = 200) { s = new string((s ?? "").Select(c => char.IsControl(c) ? ' ' : c).Where(c => c is not (>= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u206F' or '\uFEFF')).ToArray()).Trim(); return s.Length > most ? s[..most] + "…" : s; }

    // ───────── Google Maps ─────────

    static readonly string Agent = "Version/" + SafariVersion() + " Safari/605.1.15";
    static string SafariVersion() { try { var v = Mac.Pool(() => { var b = Mac.Send(Mac.C("NSBundle"), Mac.S("bundleWithPath:"), Mac.Str("/Applications/Safari.app")); return b == 0 ? "" : Mac.Text(Mac.Send(b, Mac.S("objectForInfoDictionaryKey:"), Mac.Str("CFBundleShortVersionString"))); }); if (v.Length is > 0 and < 12) return v; } catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { } return "18.0"; }

    WebPane Google()
    {
        if (_google is { } have) return have; var p = _google = new WebPane(WebPane.Kind.Normal, Agent); Scripts(p); p.Dark = MapDark; _mapCell.Children.Insert(0, p); static bool Is(string u, params string[] s) => s.Any(x => u.StartsWith(x, StringComparison.OrdinalIgnoreCase));
        p.Going += g =>
        {
            if (g.NewWindow) return; if (!g.Main) { if (!Is(g.Url, "http:", "https:", "about:", "blob:", "data:")) g.Cancel = true; return; }
            if (MapsUrls.Classify(g.Url) == MapsNav.Stay && !Is(g.Url, "data:")) return; g.Cancel = true; if (g.Clicked) { var u = g.Url; Dispatcher.UIThread.Post(() => Outside(u)); } // (a script's redirect elsewhere is just stopped)
        };
        p.NewWindow = (u, clicked) => { Dispatcher.UIThread.Post(() => { if (_google != p) return; if (MapsUrls.IsMapsUrl(u)) Navigate(u); else if (clicked) Outside(u); }); return false; };
        p.Showing += u => { if (_google != p) return; _wanted = null; Hush(); PaintGoogle(); OnPlace(); }; p.Changed += () => { if (_google == p && _said is null) { PaintGoogle(); OnPlace(); } };
        p.Failed += (u, words, code) =>
        {
            if (_google != p) return; if (u.Length > 0) _wanted = u; bool far = code is -1009 or -1001 or -1003 or -1004 or -1005 or -1006 or -1018 or -1020; if (far && !Online) ShowOffline();
            else if (far) Say("sf:wifi.exclamationmark", "Google Maps can't be reached", Plain(words), ("Try again", Retry), ("OpenStreetMap map", () => SetEngine(MapEngine.OpenStreetMap))); else Say("sf:exclamationmark.triangle", "The map couldn't load", Plain(words), ("Try again", Retry));
        };
        p.Gone += () => { if (_google == p) Say("sf:exclamationmark.triangle", "The map stopped", "macOS closed the page.", ("Reload", Retry)); };
        p.Permission += q => q.No(); p.Login += q => q.No(); p.Download += d => { d.Cancel(); Toast("Downloads aren't possible here. Open the map in a browser for that."); }; p.Inside += m => _ = Where(m); p.Dialog += q => _ = Asked(q); p.Shortcut = Do;
        return p;
    }
    void Outside(string url) { if (url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) Copy(Plain(MapsUrls.Decode(url[4..].Replace("+", "%2B")), 40), "Phone number copied"); else OpenOutside(url); }
    /// <summary>alert, confirm and "leave this page?" from the page. Leaving is always fine.</summary>
    async Task Asked(WebAsk q) { if (q.Kind == "alert") { Toast(Plain(q.Text)); q.Yes(); } else if (q.Kind == "leave") q.Yes(); else if (q.Kind != "confirm" || Sheets.IsOpen) q.No(); else if (await Sheets.Confirm("Google Maps asks", Plain(q.Text, 500))) q.Yes(); else q.No(); }
    bool _whereYes;
    /// <summary>Google's own "Your location" asks through here: the user decides, once per run.</summary>
    async Task Where(WebInside m)
    {
        if (!m.Main || !Uri.TryCreate(m.Site, UriKind.Absolute, out var u) || !MapsUrls.IsGoogleHost(u.Host) || !_whereYes && (Sheets.IsOpen || !(_whereYes = await Sheets.Confirm("Tell Google Maps where you are?", "Its page asks for this Mac's location. It may know it until you close Maps.", "Allow", cancel: "Don't allow")))) { m.Reply("{\"code\":1}"); return; }
        var (lat, lon, acc, trouble) = await WebPane.WhereAmI(); if (trouble is not null) { m.Reply(trouble == "unknown" ? "{\"code\":2}" : "{\"code\":1}"); NoPlace(trouble); return; } m.Reply(FormattableString.Invariant($"{{\"lat\":{lat:R},\"lon\":{lon:R},\"acc\":{acc:R}}}"));
    }

    /// <summary>The address on screen while it's Google's map (null on the OpenStreetMap map).</summary>
    internal string? Source => _osm ? null : _google?.Url is { Length: > 0 } u ? u : null;
    void OnPlace() { bool ask = MapsUrls.IsConsent(Source); if (ask != _consent.IsVisible) BuildConsent(ask); UpdateStar(); if (!_searching && MapsUrls.Describe(Source) is { Title: { Length: > 0 } t, IsDirections: false }) SetSearchText(Plain(t)); }

    // Google has no dark map on computers: the filter Windows uses (on the older page's #scene and the canvases of the one Google serves since 2026), as a style sheet only this app's own scripts can reach. Never on satellite, Street View or photos.
    bool MapDark => D.Colors switch { MapColors.Light => false, MapColors.Dark => true, _ => !P.IsLight };
    const string DarkScript = "globalThis.arcDark = on => { const D = document; let s = globalThis.arcSheet; if (!s) { s = globalThis.arcSheet = new CSSStyleSheet(); s.replaceSync('#scene, .widget-scene, [role=\"application\"] > canvas { filter: " + MapsDarkMap.Filter + " !important; }'); } const all = [...D.adoptedStyleSheets], has = all.includes(s); if (on && !has) D.adoptedStyleSheets = [...all, s]; else if (!on && has) D.adoptedStyleSheets = all.filter(x => x !== s); };";
    static void Scripts(WebPane p) { p.AddScript(DarkScript, WebPane.World.Inside); p.LetAskWhere(); if (MacApp.Headless) p.AddScript(FramesScript); }
    void PaintGoogle() { if (_google is { } p) _ = p.Run($"globalThis.arcDark?.({(MapsDarkMap.Applies(MapDark, D.GoogleDarkMap, _osm, p.Url) ? "true" : "false")})", inside: true); }
    void Colour() { if (_google is { } p) { p.Dark = MapDark; PaintGoogle(); } }

    /// <summary>Only when the user presses the button: presses the consent page's own "Reject all" (found by its words, or by the form that turns the optional cookies off).</summary>
    async Task RejectAll()
    {
        if (_google is not { } p || !MapsUrls.IsConsent(p.Url)) return; const string js = """
            (() => {
              const rx = /^(reject all|alle ablehnen|tout refuser|rifiuta tutto|rechazar todo|alles afwijzen|rejeitar tudo|recusar tudo|odrzuć wszystko|avvisa alla|afvis alle|avvis alle|hylkää kaikki|odmítnout vše|elutasítja az összeset|respinge tot|reddet|отклонить все|すべて拒否|모두 거부|全部拒绝)$/i;
              for (const el of document.querySelectorAll('button, input[type=submit], [role=button]')) { const t = (el.innerText || el.value || el.getAttribute('aria-label') || '').trim(); if (rx.test(t)) { el.click(); return true; } }
              for (const f of document.forms) if (f.querySelector('input[name=set_eom][value=true]')) { const b = f.querySelector('button, input[type=submit]'); if (b) b.click(); else f.submit(); return true; }
              return false;
            })()
            """;
        if (await p.Run(js, inside: true) != "true") Toast("There's no Reject all here: choose on the page");
    }
    void BuildConsent(bool show)
    {
        _consent.IsVisible = show; if (!show) { _consent.Child = null; return; } _consent.Background = P.Card; var row = new DockPanel(); var no = new GlassButton(null, "Reject all") { Height = 44 }; no.Click += () => _ = RejectAll(); DockPanel.SetDock(no, Dock.Right); row.Children.Add(no); var i = Ui.Icon("sf:hand.raised", 20, P.SubText); i.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(i, Dock.Left); row.Children.Add(i);
        var t = Text("Google asks about cookies. Choose on the page below, or press Reject all to turn off the optional ones.", 14, wrap: true); t.Margin = new Thickness(0, 0, 12, 0); row.Children.Add(t); _consent.Child = row;
    }

    // ───────── instead of the map: loading, offline, trouble ─────────
    (string Icon, string Title, string? Text, (string, Action)[] Buttons)? _said;
    void Say(string icon, string title, string? text, params (string Label, Action Act)[] buttons)
    {
        _said = (icon, title, text, buttons); _status.Children.Clear(); _status.Background = P.Background; var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24) }; s.Children.Add(Ui.Icon(icon, 46, P.SubText)); var t = Text(title, 21, weight: FontWeight.SemiBold, wrap: true); t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 14, 0, 6); s.Children.Add(t);
        if (text is not null) { var x = Text(text, 14.5, sub: true, wrap: true); x.TextAlignment = TextAlignment.Center; s.Children.Add(x); }
        if (buttons.Length > 0) { var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) }; for (int i = 0; i < buttons.Length; i++) { var b = new GlassButton(null, buttons[i].Label, accent: i == 0) { Height = 44, Margin = new Thickness(6) }; b.Click += buttons[i].Act; row.Children.Add(b); } s.Children.Add(row); }
        _status.Children.Add(new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); _status.IsVisible = true; if (_google is { } g) g.IsVisible = false; if (_map is { } m) m.IsVisible = false;
    }
    void Hush() { _said = null; _status.IsVisible = false; _status.Children.Clear(); if (_google is { } g) g.IsVisible = true; if (_map is { } m) m.IsVisible = true; }
    void ShowOffline()
    {
        if (_osm) return; _offline = true; if (MapsApp.Offline.HasAreas) { OpenOsm(auto: true); return; }
        Say("sf:wifi.slash", "You're offline", "Google Maps needs the internet. Download an area while you're online (Offline maps) to see it without a connection. Your saved places and recent searches are still here, and the map comes back by itself when you're connected.", ("Try again", Retry), ("Saved places", () => _ = ShowSaved()), ("Offline maps", () => _ = ShowOfflineMaps()));
    }
    void Retry() { if (!_started) return; if (_osm) { OpenOsm(_autoOffline); return; } var url = _wanted ?? Source ?? MapsUrls.Home; if (Online) Say("sf:map", "Opening the map…", null); Navigate(url); }
    void Reload() { if (_osm) OpenOsm(_autoOffline); else if (_offline || _said is not null || _google is not { } p) Retry(); else p.Reload(); }
    readonly Debouncer _calm = new(TimeSpan.FromSeconds(2)); void OnNetwork(object? s, EventArgs e) => Dispatcher.UIThread.Post(() => { if (!_closed) _calm.Run(NetworkMoved); }); // (macOS tells on a thread of its own)
    internal void NetworkMoved() { if (_closed) return; FillHint(); if (!Online) return; if (_osm && _autoOffline && D.Engine == MapEngine.Google) Toast("You're back online", "Google Maps", () => LeaveOsm()); else if (_offline && !_osm) Retry(); }

    (string?, double, double, double) _kept;
    /// <summary>Writes down where the map is, if that changed.</summary>
    void Keep() { SaveOsmView(); if (MapsUrls.IsMapsUrl(Source)) D.LastUrl = Source; var now = (D.LastUrl, D.OsmLat, D.OsmLon, D.OsmZoom); if (_kept == now) return; _kept = now; MapsApp.Save(); }
    void OnClosed() { Keep(); _closed = true; _calm.Cancel(); _type.Cancel(); _typing?.Cancel(); _looking?.Cancel(); _routing?.Cancel(); NetworkChange.NetworkAddressChanged -= OnNetwork; MapsApp.DownloadChanged -= OnDownload; DropMap(); DropGoogle(); MapsApp.Downloading?.Cancel.Cancel(); }
    void DropGoogle() { if (_google is not { } g) return; _google = null; _mapCell.Children.Remove(g); g.Close(); BuildConsent(false); }

    // ───────── the column of buttons ─────────
    void BuildRail()
    {
        GlassButton Add(string icon, string name, Action act, string keys = "") { var b = IconButton(icon, name, act, 52); b.Margin = new Thickness(2); if (keys.Length > 0) b.ToolTip = $"{name} ({keys})"; _railStack.Children.Add(b); _railButtons.Add(b); return b; }
        Add(Glyph.Add, "Zoom in", () => _ = Zoom(1), "+"); Add("sf:minus", "Zoom out", () => _ = Zoom(-1), "−"); _railStack.Children.Add(new Border { Height = 1, Margin = new Thickness(10, 4) }); _locateButton = Add("sf:location", "My location", () => _ = GoToMyLocation(), "⌘L"); Add("sf:square.3.layers.3d", "Layers", () => _ = ShowLayers());
        _streetButton = Add("sf:figure.stand", "Street View", StreetView); _starButton = Add(Glyph.Star, "Save this place", ToggleSaved, "⌘S"); Add("sf:mappin.and.ellipse", "Nearby", () => _ = ShowNearby()); Add("sf:arrow.down.circle", "Offline maps", () => _ = ShowOfflineMaps()); _rail.Child = new ScrollViewer { Content = _railStack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    }
    /// <summary>Large buttons where there's room; never under 36 points.</summary>
    void Fit() { double free = Bounds.Height - 64 - 40, n = Math.Max(1, _railButtons.Count(b => b.IsVisible)), size = Math.Clamp(Math.Floor(free / n) - 4, 36, 52); foreach (var b in _railButtons) b.Width = b.Height = b.MinWidth = b.MinHeight = size; _rail.Height = Math.Min(n * (size + 4) + 17, Math.Max(100, Bounds.Height - 64 - 16)); _rail.CornerRadius = new CornerRadius(size / 2 + 6); FitBar(); }
    void Repaint()
    {
        var bar = P.Bar; TopBar.Background = bar; PaintBar(); _rail.Background = P.Card; _rail.Padding = new Thickness(4); foreach (var b in _railButtons) b.SetForeground(P.Text); foreach (var l in _railStack.Children.OfType<Border>()) l.Background = P.Line; Body.Background = bar; // (OLED: truly black, these stay lit all day)
        _mapCell.Background = P.Background;
        if (_consent.IsVisible) BuildConsent(true); OnDownload(); if (_said is { } s) Say(s.Icon, s.Title, s.Text, s.Buttons); FillSuggestions(); UpdateStar(); _again?.Invoke();
    }

    async Task Zoom(int dir)
    {
        if (_osm) { Post(new { cmd = "zoom", delta = dir }); return; } if (_google is not { } p || _said is not null) return; // Google's own buttons zoom smoothly in place; without them the address is changed
        string way = dir > 0 ? "In" : "Out"; var js = $"(() => {{ const b = [...document.querySelectorAll('#widget-zoom-{way.ToLowerInvariant()}, button[jsaction*=\"onZoom{way}Click\"], button[aria-label=\"Zoom {way.ToLowerInvariant()}\"]')].find(b => b.getClientRects().length && !b.disabled); if (b) b.click(); return !!b; }})()"; // (the older page's id, the newer page's action in any language, its name)
        if (await p.Run(js, inside: true) != "true" && MapsUrls.ZoomBy(Source, dir) is { } url) Navigate(url);
    }
    void StreetView()
    {
        if (MapsUrls.Describe(Source).View is not { } v) { Toast("Search for a place or move the map first"); return; } // already there ("…,3a,75y…"): back to the map at the same spot
        Navigate(System.Text.RegularExpressions.Regex.IsMatch(Source!, @"@-?[\d.]+,-?[\d.]+,[\d.]+a,") ? MapsUrls.At(v.Latitude, v.Longitude, 18) : MapsUrls.StreetView(v.Latitude, v.Longitude));
    }

    // ───────── my location (asked for only by the user's click) ─────────
    void NoPlace(string trouble) { if (trouble == "unknown") Toast("macOS couldn't find where you are"); else Toast(trouble == "off" ? "Location is off for this Mac" : "macOS doesn't let Arctolite Maps know where you are", "Open settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_LocationServices")); }
    async Task<(double Lat, double Lon)?> Locate(bool quiet = false) { var (lat, lon, _, trouble) = await WebPane.WhereAmI(); if (trouble is null && MapsUrls.ValidLatLng(lat, lon)) return (lat, lon); if (!quiet) NoPlace(trouble ?? "unknown"); return null; }
    async Task GoToMyLocation()
    {
        if (_locating) return; _locating = true; if (_locateButton is { } b) b.Opacity = 0.5;
        try { if (await Locate() is not { } h || _closed) return; if (_osm) { OsmGo(h.Lat, h.Lon, 16); Post(new { cmd = "me", data = Features([Dot(h.Lat, h.Lon, new { })]) }); } else Navigate(MapsUrls.Pin(h.Lat, h.Lon, 17)); } finally { _locating = false; if (_locateButton is { } c) c.Opacity = 1; }
    }

    // ───────── the star ─────────
    static readonly SolidColorBrush Gold = new(Color.FromRgb(0xFF, 0xC8, 0x3D)), DarkGold = new(Color.FromRgb(0xC4, 0x86, 0x00));
    void UpdateStar() { if (_starButton is not { } b) return; var h = MapsUrls.Describe(Source); bool on = h.Query is not null && Lib.IsSaved(h.Query, h.View?.Latitude, h.View?.Longitude); b.GlyphText = on ? Glyph.StarFill : Glyph.Star; b.SetForeground(on ? P.IsLight ? DarkGold : Gold : P.Text); var n = on ? "Remove from Saved" : "Save this place"; AutomationProperties.SetName(b, n); b.ToolTip = n + " (⌘S)"; }
    void ToggleSaved()
    {
        if (_osm) { if (_sideKind == "place" && _found is [{ } f]) { if (!Lib.Places.Any(x => x.HasPoint && x.Name == Plain(f.Name) && TileMath.DistanceM(x.Latitude!.Value, x.Longitude!.Value, f.Lat, f.Lon) < 40)) { var n = Lib.Save(Plain(f.Name), null, f.Lat, f.Lon); Saved(); Toast($"Saved “{n.Name}”", "Details", () => _ = ShowPlace(n)); _again?.Invoke(); } else Toast("It's in Saved already"); return; } if (_osmView is { } o) _ = PressMenu(o.Lat, o.Lon); return; } var h = MapsUrls.Describe(Source); if (h.IsDirections || h.Query is null && h.View is null) { Toast("Search for a place first, then save it"); return; }
        if (h.Query is not null && Lib.Find(h.Query, h.View?.Latitude, h.View?.Longitude) is { } old) { Forget(old); return; }
        var p = h.Query is not null ? Lib.Save(Plain(h.Title ?? h.Query), h.Query, h.View?.Latitude, h.View?.Longitude) : Lib.Save("", null, h.View!.Value.Latitude, h.View.Value.Longitude); Saved(); Toast($"Saved “{p.Name}”", "Rename", () => _ = Rename(p));
    }
    /// <summary>Takes a place out of Saved, with a way back.</summary>
    void Forget(SavedPlace p) { int at = Lib.Places.IndexOf(p); Lib.Remove(p.Id); Saved(); Toast($"Removed “{p.Name}”", "Undo", () => { if (!Lib.Places.Contains(p)) Lib.Places.Insert(Math.Clamp(at, 0, Lib.Places.Count), p); Saved(); }); }
    async Task Rename(SavedPlace p) { var n = await Sheets.Prompt("Rename", "Name", p.Name); if (string.IsNullOrWhiteSpace(n)) return; Lib.Rename(p.Id, n); Saved(); }
    /// <summary>Saved places or searches changed.</summary>
    void Saved() { MapsApp.Save(); UpdateStar(); if (_osmReady) SendPins(); FillSuggestions(); }

    /// <summary>For the checks: what was copied last.</summary>
    internal static string Copied { get; private set; } = "";
    void Copy(string text, string done) { _ = Ui.Copy(this, text); Copied = text; Toast(done); }
    void CopyLink()
    {
        if (_osm && _osmView is { } o) Copy(PlaceLinks.OpenStreetMap(o.Lat, o.Lon, (int)Math.Round(o.Zoom + 1)), "Link copied (OpenStreetMap)"); else if (!MapsUrls.IsMapsUrl(Source)) Toast("Nothing to share yet"); else Copy(MapsUrls.ShareLink(Source!), "Link copied");
    }
}
