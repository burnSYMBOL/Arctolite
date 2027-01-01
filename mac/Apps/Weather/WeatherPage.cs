using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>The pages (one per place), moving between them, and the list of places.</summary>
sealed partial class WeatherWindow
{
    UniformGrid? _tiles; int TileColumns => _stage.Bounds.Width > 900 ? 3 : 2;

    /// <summary>Shows page <paramref name="index"/>; <paramref name="from"/> is the side it slides in from (−1, 0, 1).</summary>
    void ShowPage(int index, int from)
    {
        _index = Math.Clamp(index, 0, Math.Max(0, _pages.Count - 1));
        double scrolled = from == 0 && _pageHost.Children.FirstOrDefault() is ScrollViewer was && Equals(was.Tag, Current?.Loc.Id) ? was.Offset.Y : 0;
        _pageHost.Children.Clear(); _pageHost.Opacity = 1;
        UpdateDots(); Plan();
        if (_pages.Count == 0) { _pageHost.Children.Add(EmptyState()); ApplySky(); return; }
        var e = _pages[_index];
        if (!_built.TryGetValue(e.Loc.Id, out var page)) { _built[e.Loc.Id] = page = BuildPage(e); page.Tag = e.Loc.Id; }
        _tiles = ((page as ScrollViewer)?.Content as StackPanel)?.Children.OfType<UniformGrid>().FirstOrDefault(); if (_tiles is { } t) t.Columns = TileColumns;
        _pageHost.Children.Add(page);
        ApplySky();
        if (from != 0 && Anim.Enabled && !Anim.Reduced)
        {
            Anim.To(_pageMove, TranslateTransform.XProperty, 0, 320, Anim.Spring, from: from * Math.Min(240, Bounds.Width / 3));
            Anim.To(_pageHost, OpacityProperty, 1, 200, from: 0);
        }
        else Anim.Set(_pageMove, TranslateTransform.XProperty, 0);
        // Only fetch on its own when the last try didn't fail (Rebuild after a failure comes back here).
        if (e.Forecast is null && !e.Loading && e.Error is null && IsVisible) _ = RefreshPage(_index, force: false);
        AutomationProperties.SetName(_pageHost, e.Loc.Name);
        if (page is ScrollViewer sv) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (sv.Parent != _pageHost) return; if (scrolled > 0) sv.ScrollToVerticalOffset(scrolled); SkyFollow(sv); });
    }

    /// <summary>Tells the sky how far the page has scrolled and where its cards' top edges are.</summary>
    void SkyFollow(ScrollViewer sv)
    {
        _sky.SetParallax(sv.Offset.Y);
        if (!_sky.IsVisible || !sv.IsEffectivelyVisible) return;
        var ledges = new List<(double, double, double)>(); double h = _sky.Bounds.Height;
        foreach (var card in WeatherCards.CardsIn(sv))
        {
            if (!card.IsVisible || card.Bounds.Width < 40 || card.TranslatePoint(default, _sky) is not { } p || p.Y < 60 || p.Y > h - 10) continue;
            ledges.Add((p.X + 18, p.X + card.Bounds.Width - 18, p.Y + 0.5)); // inside the rounded corners
        }
        _sky.SetLedges(ledges);
    }

    Control EmptyState()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, Margin = new Thickness(24) };
        var icon = WeatherIcon.Create(Wmo.Sky.PartlyCloudy, true, 90); icon.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(icon);
        var t = WeatherCards.T("Add a place", 26, weight: FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 16, 0, 8); s.Children.Add(t);
        var d = WeatherCards.T("Search for a city, or see the weather where you are. Nothing is sent anywhere before you choose.", 15, sub: true, wrap: true); d.TextAlignment = TextAlignment.Center; s.Children.Add(d);
        var b = new GlassButton(Glyph.Add, "Add a city", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) }; b.Click += () => _ = AddCity(null); s.Children.Add(b);
        s.Children.Add(OnSky("sf:location.fill", "Use My Location", () => _ = UseMyLocation(true)));
        s.Children.Add(OnSky(Glyph.Globe, "Find my town from my connection", () => _ = UseMyLocation(false)));
        var n = WeatherCards.T("macOS asks before Weather may use your location. The connection way asks ipwho.is which town your internet connection is in.", 12, sub: true, wrap: true); n.TextAlignment = TextAlignment.Center; n.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(n);
        return s;
    }

    /// <summary>A see-through button on the sky.</summary>
    static GlassButton OnSky(string? glyph, string text, Action act)
    {
        var b = new GlassButton(glyph, text) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) }; b.SetRest(new SolidColorBrush(Color.FromArgb(0x50, 0x0A, 0x14, 0x28))); b.SetForeground(WeatherCards.Fg); b.Click += act; return b;
    }

    /// <summary>The live sky for a place: the conditions now, the time of day from sunrise/sunset, wind, the Moon at night.</summary>
    static SkySpec SpecFor(WeatherEntry? e)
    {
        if (e?.Forecast is { } f) return WeatherSky.For(f, double.IsFinite(e.Loc.Latitude) ? e.Loc.Latitude : 45, DateTime.UtcNow);
        bool day = DateTime.Now.Hour is >= 7 and < 19;
        return new SkySpec(WeatherCodes.Visual(2), day ? DayPart.Day : DayPart.Night, day ? 0.6 : -0.6);
    }

    void ApplySky()
    {
        if (_listView.IsVisible) return; // the list has its own look; the sky sleeps under it
        var e = Current; var spec = SpecFor(e);
        _sky.IsVisible = true;
        _sky.Show(e?.Loc.Id ?? "", spec, _s.Effects);
        WeatherCards.SetCardAlpha(SkyReadability.CardAlpha(spec));
        // The window's own background (under the sky, and while it starts) takes the sky's top colour.
        Background = new SolidColorBrush(_sky.Front.TopColor);
        Paint(WeatherCards.Fg, WeatherCards.Sub);
        SetSubtitle(e is null ? null : e.Loading ? "Updating…" : e.Forecast is not null && e.Age.TotalMinutes > 60 ? "From " + Ago(e.Age) : null);
    }
    void Paint(IBrush fg, IBrush sub) { TitleText.Foreground = fg; Subtitle.Foreground = sub; foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(fg); }

    internal static string Ago(TimeSpan t) => t.TotalMinutes < 1.5 ? "a moment ago" : t.TotalMinutes < 90 ? $"{t.TotalMinutes:0} minutes ago" : t.TotalHours < 36 ? $"{t.TotalHours:0} hours ago" : $"{t.TotalDays:0} days ago";
    static string Clock(DateTime t) => DayStory.Clock(t, Clock24);

    void UpdateDots()
    {
        _dots.Children.Clear();
        double each = Math.Clamp((_stage.Bounds.Width - 150) / Math.Max(1, _pages.Count), 12, 36);
        for (int i = 0; i < _pages.Count; i++)
        {
            int idx = i;
            Control dot = _pages[i].Loc.IsCurrent ? Ui.Icon("sf:location.fill", 10, i == _index ? WeatherCards.Fg : WeatherCards.Sub)
                : new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = i == _index ? WeatherCards.Fg : WeatherCards.Track };
            var hit = new Border { Background = Brushes.Transparent, Width = each, Height = 44, Child = dot };
            dot.HorizontalAlignment = HorizontalAlignment.Center; dot.VerticalAlignment = VerticalAlignment.Center;
            Music.Kit.Pressable(hit, () => ShowPage(idx, Math.Sign(idx - _index))); hit.Focusable = false; // (the arrow keys do this)
            AutomationProperties.SetName(hit, "Show " + _pages[i].Loc.Name);
            _dots.Children.Add(hit);
        }
        _bottom.IsVisible = _pages.Count > 1;
    }

    void BuildBottom()
    {
        var bar = new Border { Background = new SolidColorBrush(Color.FromArgb(0x70, 0x06, 0x0C, 0x18)), CornerRadius = new CornerRadius(22), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(4, 0, 4, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        GlassButton Arrow(string glyph, string name, int dir) { var b = new GlassButton(glyph, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 }; b.SetRest(Brushes.Transparent); b.SetForeground(WeatherCards.Fg); b.Click += () => Go(dir); AutomationProperties.SetName(b, name); return b; }
        row.Children.Add(Arrow(Glyph.ChevronLeft, "Previous place", -1));
        row.Children.Add(_dots);
        row.Children.Add(Arrow(Glyph.ChevronRight, "Next place", 1));
        bar.Child = row;
        _bottom.Children.Add(bar);
    }

    void Go(int dir)
    {
        if (_listView.IsVisible) return; int j = _index + dir;
        if (j < 0 || j >= _pages.Count) { Anim.To(_pageMove, TranslateTransform.XProperty, 0, 300, Anim.Spring, from: -dir * Anim.Amount(30)); return; }
        ShowPage(j, dir);
    }

    // ───────── swiping between places: two fingers on the trackpad, a finger, or a drag with the mouse ─────────

    sealed class PageSwipe(WeatherWindow w) : ISwipeTarget
    {
        public void Move(double dx)
        {
            bool edge = dx > 0 && w._index == 0 || dx < 0 && w._index == w._pages.Count - 1;
            Anim.Set(w._pageMove, TranslateTransform.XProperty, edge ? dx * 0.3 : dx);
            // The next place's sky fades in as you drag towards it.
            if (!edge && Math.Abs(dx) > 2) { var next = w._pages[w._index + (dx < 0 ? 1 : -1)]; w._sky.Peek(next.Loc.Id, SpecFor(next), w._s.Effects, Math.Abs(dx) / Math.Max(240, w.Bounds.Width * 0.6)); }
            else w._sky.EndPeek();
        }
        public void End(double dx, double velocity)
        {
            double far = Math.Max(80, w.Bounds.Width * 0.18); int dir = dx < -far || dx < -30 && velocity < -0.6 ? 1 : dx > far || dx > 30 && velocity > 0.6 ? -1 : 0, j = w._index + dir;
            if (dir != 0 && j >= 0 && j < w._pages.Count) w.ShowPage(j, dir); else { Anim.To(w._pageMove, TranslateTransform.XProperty, 0, 300, Anim.Spring); w._sky.EndPeek(); }
        }
    }
    /// <summary>The hourly strip under the mouse: dragging it scrolls it (fingers and the wheel scroll it by themselves).</summary>
    sealed class StripDrag(ScrollViewer strip) : ISwipeTarget { readonly double _from = strip.Offset.X; public void Move(double dx) => strip.ScrollToHorizontalOffset(_from - dx); public void End(double dx, double velocity) { } }

    ScrollViewer? _strip; // the strip the mouse button went down on
    ISwipeTarget? SwipeAt(SwipeScroller sv, Point p)
    {
        if (_strip is { } held) return new StripDrag(held);
        if (sv.GetVisualsAt(p).Any(v => v.GetSelfAndVisualAncestors().OfType<ScrollViewer>().Any(x => Equals(x.Tag, "strip")))) return null;
        return _pages.Count < 2 ? null : new PageSwipe(this);
    }

    Control Page(Control content)
    {
        var sv = new SwipeScroller { Content = content, Background = Brushes.Transparent }; sv.SwipeTargetAt = p => SwipeAt(sv, p);
        sv.AddHandler(PointerPressedEvent, (_, e) => _strip = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(x => Equals(x.Tag, "strip")), RoutingStrategies.Tunnel);
        sv.AddHandler(PointerReleasedEvent, (_, _) => _strip = null, RoutingStrategies.Tunnel, true);
        // The sky follows the page: parallax as it scrolls, rain on the cards' top edges.
        sv.ScrollChanged += (_, _) => { if (sv.Parent == _pageHost) SkyFollow(sv); };
        return sv;
    }

    // ───────── a place's page ─────────

    Control BuildPage(WeatherEntry e)
    {
        var u = _units;
        var col = new StackPanel { MaxWidth = 760, Margin = new Thickness(16, 0, 16, 80) };
        var f = e.Forecast;
        void Middle(StackPanel p, TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; p.Children.Add(t); }

        // Header: place, big temperature, condition, high / low.
        var head = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 18) };
        if (e.Loc.IsCurrent) Middle(head, WeatherCards.T("MY LOCATION", 12, sub: true, weight: FontWeights.SemiBold));
        if (!e.Loc.IsCurrent || e.Loc.Name != "My Location") { var name = WeatherCards.T(e.Loc.Name, 32, weight: FontWeights.Normal, wrap: true); name.FontFamily = Skin.DisplayFont; Middle(head, name); }
        if (f is null)
        {
            var msg = WeatherCards.T(e.Error ?? (double.IsFinite(e.Loc.Latitude) ? "Getting the forecast…" : "Finding where you are…"), 16, sub: e.Error is null, wrap: true);
            msg.Margin = new Thickness(0, 30, 0, 0); msg.MaxWidth = 480; Middle(head, msg);
            if (e.Error is not null) head.Children.Add(OnSky(Glyph.Refresh, "Try again", () => { e.Error = null; _built.Remove(e.Loc.Id); ShowPage(_index, 0); _ = RefreshPage(_pages.IndexOf(e), force: true); }));
            if (e.Lost)
            {
                head.Children.Add(OnSky(Glyph.Add, "Add a city", () => _ = AddCity(null)));
                if (_s.PreciseLocation) { head.Children.Add(OnSky(Glyph.Globe, "Find my town from my connection", () => _ = UseMyLocation(false))); head.Children.Add(OnSky(Glyph.Settings, "Open System Settings", Whereabouts.OpenSettings)); }
                head.Children.Add(OnSky("sf:eye.slash", "Leave My Location out", () => RemovePage(e)));
            }
            col.Children.Add(head);
            return Page(col);
        }
        var big = WeatherCards.T(u.Deg(f.Temp), 96, weight: FontWeights.Light); big.FontFamily = Skin.DisplayFont; big.Margin = new Thickness(18, -6, 0, -6); Middle(head, big);
        Middle(head, WeatherCards.T(Wmo.Describe(f.Code, f.IsDay), 20, weight: FontWeights.SemiBold));
        if (f.Today is { } today) Middle(head, WeatherCards.T($"H:{u.Deg(today.High)}  L:{u.Deg(today.Low)}", 18, weight: FontWeights.SemiBold));
        AutomationProperties.SetName(head, $"{e.Loc.Name}: {u.Deg(f.Temp)}, {Wmo.Describe(f.Code, f.IsDay)}");
        col.Children.Add(head);

        // No connection: what's shown is from earlier, and that is said plainly.
        if (e.Age.TotalMinutes > 60) col.Children.Add(OldNote(e));

        // Official alerts (winter storm, ice, tornado…): a coloured banner each, details on a click.
        if (e.ActiveAlerts is { Count: > 0 } active) col.Children.Add(AlertBanner(e, active, f));
        else if (e.Alerts.Elsewhere.Count > 0) col.Children.Add(ElsewhereRow(e));
        if (Soon.Any(e.More, f.LocalNow)) col.Children.Add(SoonCard(e, f));

        // Hourly strip.
        var hours = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var h in f.Hours.Take(49))
        {
            var c = new StackPanel { Width = 58, Margin = new Thickness(0, 0, 2, 0) };
            bool now = h == f.Hours[0];
            Middle(c, WeatherCards.T(now ? "Now" : h.Time.Hour == 0 ? h.Time.ToString("ddd", CultureInfo.CurrentCulture) : HourLabel(h.Time), 15, weight: FontWeights.SemiBold));
            var icon = WeatherIcon.Create(Wmo.Kind(h.Code), h.IsDay, 30); icon.Margin = new Thickness(0, 8, 0, 0); icon.HorizontalAlignment = HorizontalAlignment.Center; c.Children.Add(icon);
            var pp = WeatherCards.T(h.PrecipChance >= 10 ? $"{h.PrecipChance:0}%" : " ", 12, weight: FontWeights.SemiBold); pp.Foreground = WeatherCards.Wet; Middle(c, pp);
            var temp = WeatherCards.T(u.Deg(h.Temp), 18, weight: FontWeights.SemiBold); temp.Margin = new Thickness(0, 4, 0, 0); Middle(c, temp);
            if (double.IsFinite(h.Wind)) c.Children.Add(WindMark(h.Wind, h.WindDir, u));
            AutomationProperties.SetName(c, $"{(now ? "Now" : h.Time.ToString("ddd ", CultureInfo.CurrentCulture) + Clock(h.Time))}: {u.Deg(h.Temp)}, {Wmo.Describe(h.Code, h.IsDay)}"
                + (h.PrecipChance >= 10 ? $", {h.PrecipChance:0}% chance of precipitation" : "")
                + (double.IsFinite(h.Wind) ? $", wind {(WeatherText.Compass(h.WindDir) is { Length: > 0 } wd ? wd + " " : "")}{u.WindText(h.Wind)}" : ""));
            hours.Children.Add(c);
            foreach (var (at, name, glyph) in f.Days.SelectMany(d => new[] { (d.Sunrise, "Sunrise", "sf:sunrise.fill"), (d.Sunset, "Sunset", "sf:sunset.fill") })) if (at is { } sun && sun > f.LocalNow && sun >= h.Time && sun < h.Time.AddHours(1))
            {
                var x = new StackPanel { Width = 66, Margin = new Thickness(0, 0, 2, 0) }; Middle(x, WeatherCards.T(Clock(sun).Replace(" ", ""), 15, weight: FontWeights.SemiBold)); var g = Ui.Icon(glyph, 22, new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x5A))); g.Margin = new Thickness(0, 12, 0, 0); g.HorizontalAlignment = HorizontalAlignment.Center; x.Children.Add(g);
                var what = WeatherCards.T(name, 13, weight: FontWeights.SemiBold); what.Margin = new Thickness(0, 19, 0, 0); Middle(x, what); AutomationProperties.SetName(x, name + " " + Clock(sun)); hours.Children.Add(x);
            }
        }
        var strip = new ScrollViewer { Content = hours, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Tag = "strip" };
        AutomationProperties.SetName(strip, "Hour by hour");
        var hourly = new StackPanel();
        // (Core writes 24-hour times; here they are as the Mac shows them.)
        hourly.Children.Add(WeatherCards.T(Regex.Replace(WeatherText.HourlySummary(f, Wmo.Describe), @"\b(\d\d):(\d\d)\b", m => Clock(DateTime.Today.AddHours(int.Parse(m.Groups[1].Value)).AddMinutes(int.Parse(m.Groups[2].Value)))), 15, wrap: true));
        hourly.Children.Add(new Border { Height = 1, Background = WeatherCards.CardLine, Margin = new Thickness(0, 10, 0, 10) });
        hourly.Children.Add(strip);
        col.Children.Add(WeatherCards.Card(f.Hours.Count >= 49 ? "48-hour forecast" : "Hour by hour", hourly, "sf:clock"));

        // Ten days.
        var days = new StackPanel();
        double min = f.Days.Where(d => double.IsFinite(d.Low)).Select(d => d.Low).DefaultIfEmpty(0).Min();
        double max = f.Days.Where(d => double.IsFinite(d.High)).Select(d => d.High).DefaultIfEmpty(1).Max();
        for (int i = 0; i < f.Days.Count; i++)
        {
            var d = f.Days[i];
            var g = new Grid { MinHeight = 48, Background = Brushes.Transparent, ColumnDefinitions = new ColumnDefinitions("92,48,50,*,50") };
            void At(int column, Control c) { Grid.SetColumn(c, column); c.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(c); }
            bool isToday = d.Date == f.LocalNow.Date;
            var dayAlerts = AlertsOn(e, f, d.Date);
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            nameRow.Children.Add(WeatherCards.T(isToday ? "Today" : d.Date.ToString("ddd", CultureInfo.CurrentCulture), 18, weight: FontWeights.SemiBold));
            if (dayAlerts.Count > 0) { var warn = Ui.Icon("sf:exclamationmark.triangle.fill", 13, new SolidColorBrush(WeatherAlertService.Colour(dayAlerts.Max(a => a.Severity)))); warn.Margin = new Thickness(6, 2, 0, 0); nameRow.Children.Add(warn); }
            At(0, nameRow);
            var ic = new StackPanel(); var ico = WeatherIcon.Create(Wmo.Kind(d.Code), true, 26); ico.HorizontalAlignment = HorizontalAlignment.Left; ic.Children.Add(ico);
            if (d.PrecipChance >= 30) { var pc = WeatherCards.T($"{d.PrecipChance:0}%", 11, weight: FontWeights.SemiBold); pc.Foreground = WeatherCards.Wet; ic.Children.Add(pc); }
            At(1, ic);
            var lo = WeatherCards.T(u.Deg(d.Low), 18, sub: true, weight: FontWeights.SemiBold); lo.HorizontalAlignment = HorizontalAlignment.Right; At(2, lo);
            At(3, WeatherCards.RangeBar(d.Low, d.High, min, max, isToday ? f.Temp : null));
            var hi = WeatherCards.T(u.Deg(d.High), 18, weight: FontWeights.SemiBold); hi.HorizontalAlignment = HorizontalAlignment.Right; At(4, hi);
            int dayIndex = i; var press = new Border { Child = g, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8) };
            Music.Kit.Pressable(press, () => _ = ShowDay(e, dayIndex));
            AutomationProperties.SetName(press, $"{(isToday ? "Today" : d.Date.ToString("dddd", CultureInfo.CurrentCulture))}: {Wmo.Describe(d.Code, true)}, low {u.Deg(d.Low)}, high {u.Deg(d.High)}" + (d.PrecipChance >= 30 ? $", {d.PrecipChance:0}% chance of rain" : "") + (dayAlerts.Count > 0 ? ", weather alert" : "") + ". Click for details.");
            if (i > 0) days.Children.Add(new Border { Height = 1, Background = WeatherCards.CardLine });
            days.Children.Add(press);
        }
        var hint = WeatherCards.T("Click a day, or any card below, for its details.", 12, sub: true); hint.Margin = new Thickness(0, 6, 0, 0); days.Children.Add(hint);
        col.Children.Add(WeatherCards.Card($"{f.Days.Count}-day forecast", days, "sf:calendar"));

        // Small cards.
        var tiles = new UniformGrid { Columns = TileColumns };
        void Tile(string header, string value, string? detail, string? glyph = null, Control? drawing = null, string? note = null, Card? open = null)
        {
            var t = WeatherCards.Tile(header, value, detail, glyph, drawing, note); tiles.Children.Add(t); if (open is not { } c) return;
            var named = AutomationProperties.GetName(t); Music.Kit.Pressable(t, () => _ = ShowCard(e, c)); AutomationProperties.SetName(t, named + " Click for details.");
        }
        if (e.Air is { } aq && double.IsFinite(aq.UsAqi))
            Tile("Air quality", $"{aq.UsAqi:0}", WeatherText.AqiLevel(aq.UsAqi), "sf:aqi.medium",
                WeatherCards.Scale(aq.UsAqi / 300.0, 0x34C759, 0xFFD60A, 0xFF9F0A, 0xFF453A, 0xAF52DE, 0x7E1F23),
                WeatherText.AqiAdvice(aq.UsAqi) + (double.IsFinite(aq.Pm25) ? $" PM2.5 {aq.Pm25:0} µg/m³." : ""), Card.Air);
        if (WorstPollen(e, f.LocalNow) is { } pl) Tile("Pollen", Capital(PollenLevel(pl.Kind, pl.Most)), pl.Most < 1 ? null : pl.Name, "sf:leaf", null, pl.Most < 1 ? "Hardly any in the air today." : $"Up to {pl.Most:0} grains in a cubic metre today.", Card.Pollen);
        Tile("UV index", double.IsFinite(f.Uv) ? $"{Math.Round(f.Uv):0}" : "--", WeatherText.UvLevel(f.Uv), "sf:sun.max",
            WeatherCards.Scale(f.Uv / 11.0, 0x34C759, 0xFFD60A, 0xFF9F0A, 0xFF453A, 0xAF52DE),
            f.Today is { } td && double.IsFinite(td.UvMax) ? $"Up to {Math.Round(td.UvMax):0} today. {WeatherText.UvAdvice(td.UvMax)}" : WeatherText.UvAdvice(f.Uv), Card.Uv);
        var (sunLabel, sunTime, other) = WeatherText.NextSun(f);
        Tile(sunLabel, sunTime is { } st ? Clock(st) : "--", null, sunLabel == "Sunrise" ? "sf:sunrise" : "sf:sunset", WeatherCards.SunArc(f.Today?.Sunrise, f.Today?.Sunset, f.LocalNow), other is { } o ? (sunLabel == "Sunrise" ? "Sunset: " : "Sunrise: ") + Clock(o) : null, Card.Sun);
        var moon = MoonNow(e, f); Tile("Moon", moon.Value, moon.Detail, "sf:moon.stars", moon.Drawing, moon.Note, Card.Moon);
        Tile("Wind", u.WindText(f.WindSpeed), WeatherText.Compass(f.WindDirection) is { Length: > 0 } dir ? "from the " + dir : null, "sf:wind",
            WeatherCards.Compass(f.WindDirection, double.IsFinite(f.WindSpeed) ? $"{Math.Round(u.ToWind(f.WindSpeed)):0}\n{u.WindLabel}" : "--"), double.IsFinite(f.WindGusts) ? "Gusts " + u.WindText(f.WindGusts) : null, Card.Wind);
        Tile("Precipitation", u.PrecipText(f.Today?.PrecipSum ?? 0), "Today", "sf:drop.fill", null, f.Next24hPrecip > 0.05 ? $"{u.PrecipText(f.Next24hPrecip)} expected in the next 24 hours." : "None expected in the next 24 hours.", Card.Rain);
        Tile("Feels like", u.Deg(f.FeelsLike), null, "sf:thermometer.medium", null, WeatherText.FeelsNote(f.Temp, f.FeelsLike), Card.Feels);
        if (double.IsFinite(f.Humidity)) Tile("Humidity", $"{f.Humidity:0}%", null, "sf:humidity", null, WeatherText.HumidityNote(f.Humidity, f.DewPoint, u), Card.Humidity);
        Tile("Visibility", u.VisibilityText(f.Visibility), null, "sf:eye", null, WeatherText.VisibilityNote(f.Visibility), Card.Visibility);
        if (double.IsFinite(f.Pressure)) Tile("Pressure", PressureText(f.Pressure), PressureTrend(e, f), "sf:gauge.with.dots.needle.50percent", open: Card.Pressure);
        if (e.More.Yesterday is { } y && double.IsFinite(y.High) && f.Today is { } t0) Tile("Yesterday", Differs(t0.High - y.High, u, "The same", "warmer", "cooler"), "today than yesterday", "sf:arrow.up.arrow.down", null, $"High today {u.Deg(t0.High)}, yesterday {u.Deg(y.High)}. Low today {u.Deg(t0.Low)}, yesterday {u.Deg(y.Low)}.");
        if (e.Usual is { } n && f.Today is { } t1) { double usual = Normals.On(n.High, f.LocalNow); Tile("Averages", Differs(t1.High - usual, u, "Usual", "warmer", "cooler"), "than usual for the date", "sf:chart.bar.xaxis", null, $"High today {u.Deg(t1.High)}; the average for these days is {u.Deg(usual)} ({n.FromYear} to {n.ToYear}).", Card.Usual); }
        else Tile("Averages", "Compare", null, "sf:chart.bar.xaxis", null, "Click to get what's usual here for the time of year, once, from Open-Meteo's records.", Card.Usual);
        col.Children.Add(tiles);

        // Radar.
        var frame = new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = RadarPreview.Create(e.Loc.Latitude, e.Loc.Longitude, 260, dark: !(f.IsDay && P.IsLight)) };
        Music.Kit.Pressable(frame, OpenRadar); AutomationProperties.SetName(frame, "Open the radar map");
        var map = new StackPanel(); map.Children.Add(frame);
        var attr = WeatherCards.T(RadarPreview.Attribution + " · Click for the animated map", 11, sub: true, wrap: true); attr.Margin = new Thickness(2, 8, 0, 0); map.Children.Add(attr);
        col.Children.Add(WeatherCards.Card("Precipitation radar", map, "sf:map"));

        var credit = WeatherAlertService.Credit(e.Alerts); var got = e.Cache.Fetched.LocalDateTime;
        var foot = WeatherCards.T($"Weather data by Open-Meteo.com (CC BY 4.0) · Updated {(got.Date == DateTime.Today ? "" : got.ToString("d MMM ", CultureInfo.CurrentCulture))}{Clock(got)}"
            + (credit.Length > 0 ? " · " + credit : e.Alerts.Note is { } note ? " · " + note : ""), 12, sub: true, wrap: true);
        foot.TextAlignment = TextAlignment.Center; foot.Margin = new Thickness(0, 14, 0, 0); col.Children.Add(foot);
        return Page(col);
    }

    static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];
    /// <summary>Against three hours ago.</summary>
    static string? PressureTrend(WeatherEntry e, Forecast f) { double was = e.More.At("pressure_msl", f.LocalNow.AddHours(-3)), now = e.More.At("pressure_msl", f.LocalNow), d = now - was; return !double.IsFinite(d) ? null : d > 1 ? "Rising" : d < -1 ? "Falling" : "Steady"; }

    /// <summary>The line above a forecast kept from earlier: how old it is, and why.</summary>
    Control OldNote(WeatherEntry e)
    {
        var g = new DockPanel(); var again = OnSky(Glyph.Refresh, "Refresh", () => _ = RefreshPage(_pages.IndexOf(e), force: true)); again.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(again, Dock.Right); g.Children.Add(again);
        var t = WeatherCards.T($"This forecast is from {Ago(e.Age)}." + (e.Loading ? " Getting a new one…" : e.Error is { } why ? " " + why : ""), 14, wrap: true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
        return new Border { Child = g, Background = WeatherCards.CardFill, BorderBrush = WeatherCards.CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 10), Margin = new Thickness(6, 0, 6, 8) };
    }

    // ───────── the list of places ─────────

    void ShowList(bool show)
    {
        if (!show && !_listView.IsVisible) return; bool was = _listView.IsVisible;
        _listView.IsVisible = show; _stage.IsVisible = !show; _sky.IsVisible = !show;
        if (!show) { _listView.Children.Clear(); ApplySky(); return; }
        RenderList(); Background = WindowBackground; Paint(P.Text, P.SubText); SetSubtitle(null);
        if (!was) Anim.To(_listView, OpacityProperty, 1, 140, from: 0);
    }

    /// <summary>A place in the list: click to see it, swipe left to delete it, ⋯ (or a right click) for the rest.</summary>
    sealed class PlaceRow : Grid, ISwipeTarget
    {
        const double Line = 90; readonly TranslateTransform _x = new(); readonly Border _under; readonly Action _delete;
        public PlaceRow(Control card, string what, Action delete)
        {
            _delete = delete; Margin = new Thickness(0, 0, 0, 10);
            var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) }; p.Children.Add(Ui.Icon(Glyph.Delete, 20, Brushes.White)); p.Children.Add(Ui.Text(what, 12, Brushes.White, FontWeights.SemiBold));
            _under = new Border { Background = TimeKit.Red, CornerRadius = new CornerRadius(20), Child = p, IsVisible = false }; Children.Add(_under); card.RenderTransform = _x; Children.Add(card);
        }
        public void Move(double dx) { dx = Math.Min(0, dx); if (dx < -Line) dx = -Line + (dx + Line) * 0.4; Anim.Set(_x, TranslateTransform.XProperty, dx); _under.IsVisible = dx < 0; _under.Opacity = dx <= -Line ? 1 : 0.6; }
        public void End(double dx, double velocity) { if (dx <= -Line) { _delete(); return; } Anim.To(_x, TranslateTransform.XProperty, 0, 220, Anim.EaseOut, () => _under.IsVisible = false); }
    }

    void RenderList()
    {
        double at = _listView.Children.OfType<ScrollViewer>().FirstOrDefault()?.Offset.Y ?? 0; _listView.Children.Clear();
        var stack = new StackPanel { MaxWidth = 720, Margin = new Thickness(16, 4, 16, 40) }; var rows = new List<PlaceRow>();
        foreach (var e in _pages)
        {
            var f = e.Forecast;
            var g = new Grid { Margin = new Thickness(18, 14, 8, 14), ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var left = new StackPanel(); var title = WeatherCards.T(e.Loc.IsCurrent ? "My Location" : e.Loc.Name, 22, weight: FontWeights.Bold); title.TextTrimming = TextTrimming.CharacterEllipsis; left.Children.Add(title);
            left.Children.Add(WeatherCards.T(e.Loc.IsCurrent ? e.Loc.Name == "My Location" ? "" : e.Loc.Name : f is not null ? Clock(DateTime.UtcNow.AddSeconds(f.UtcOffsetSeconds)) : e.Loc.Detail, 14, weight: FontWeights.SemiBold));
            var cond = WeatherCards.T(f is null ? e.Error ?? "" : Wmo.Describe(f.Code, f.IsDay) + (e.Age.TotalMinutes > 60 ? " · from " + Ago(e.Age) : ""), 14, wrap: true); cond.Margin = new Thickness(0, 18, 12, 0); left.Children.Add(cond); if (e.ActiveAlerts.OrderByDescending(a => a.Severity).FirstOrDefault() is { } worst) { cond.Margin = new Thickness(0, 6, 12, 0); left.Children.Add(WeatherCards.T("⚠ " + worst.Event, 14, weight: FontWeights.SemiBold, wrap: true)); } g.Children.Add(left);
            var right = new StackPanel(); var temp = WeatherCards.T(f is null ? "--" : _units.Deg(f.Temp), 46, weight: FontWeights.Light); temp.HorizontalAlignment = HorizontalAlignment.Right; right.Children.Add(temp);
            if (f?.Today is { } td) { var hl = WeatherCards.T($"H:{_units.Deg(td.High)}  L:{_units.Deg(td.Low)}", 14, weight: FontWeights.SemiBold); hl.HorizontalAlignment = HorizontalAlignment.Right; right.Children.Add(hl); }
            Grid.SetColumn(right, 1); g.Children.Add(right);
            int i = _s.Locations.FindIndex(l => l.Id == e.Loc.Id);
            List<MenuItemSpec> Items() =>
            [
                new("sf:arrow.up", "Move up", () => MovePage(e, -1), !e.Loc.IsCurrent && i > 0),
                new("sf:arrow.down", "Move down", () => MovePage(e, 1), !e.Loc.IsCurrent && i < _s.Locations.Count - 1),
                new(Glyph.Refresh, "Refresh", () => _ = RefreshPage(_pages.IndexOf(e), true)),
                new(Glyph.Delete, e.Loc.IsCurrent ? "Leave My Location out" : "Delete", () => RemovePage(e), Danger: true),
            ];
            GlassButton? dots = null; dots = IconButton(Glyph.More, "More about " + e.Loc.Name, () => ShowMenu(Items(), dots, e.Loc.Name), 40); dots.SetForeground(WeatherCards.Fg); dots.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(dots, 2); g.Children.Add(dots);
            var card = new Border { CornerRadius = new CornerRadius(20), Background = WeatherBackdrop.Brush(f?.Code ?? 2, f?.IsDay ?? true), Child = g, MinHeight = 110 };
            Music.Kit.Pressable(card, () => { int n = _pages.IndexOf(e); ShowList(false); ShowPage(n, 0); }, () => ShowMenu(Items(), null, e.Loc.Name));
            AutomationProperties.SetName(card, $"{e.Loc.Name}: {(f is null ? "no forecast yet" : _units.Deg(f.Temp) + ", " + Wmo.Describe(f.Code, f.IsDay))}");
            var row = new PlaceRow(card, e.Loc.IsCurrent ? "Hide" : "Delete", () => RemovePage(e)); rows.Add(row); stack.Children.Add(row);
        }
        var add = new GlassButton(Glyph.Add, "Add a city", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) }; add.Click += () => _ = AddCity(null); stack.Children.Add(add);
        if (!_s.UseCurrentLocation) { var my = new GlassButton("sf:location.fill", "Use My Location") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) }; my.Click += () => _ = UseMyLocation(true); stack.Children.Add(my); }
        if (_pages.Count > 0) { var hint = Text("Swipe a place left to delete it; the ⋯ button moves it up or down.", 13, sub: true, wrap: true); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(0, 16, 0, 0); stack.Children.Add(hint); }
        var sv = new SwipeScroller { Content = stack, Background = Brushes.Transparent };
        sv.SwipeTargetAt = p => rows.FirstOrDefault(r => r.TranslatePoint(default, sv) is { } o && new Rect(o, r.Bounds.Size).Contains(p));
        _listView.Children.Add(sv); if (at > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => sv.ScrollToVerticalOffset(at));
    }
}
