using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>The star map's page: the sky, what was clicked, the time below it, and the buttons at its edge.</summary>
public sealed partial class AlmanacWindow
{
    StarMap? _map; DateTime _mapUtc; bool _mapLive, _mapSet, _mapNarrow; DateOnly _mapNight; GlassSlider? _mapTime; TextBlock? _mapWhen, _mapNote; StackPanel? _mapCard; Border? _mapCardBox; GlassButton? _mapNow;
    static readonly IBrush MapPane = new SolidColorBrush(Color.FromArgb(0xD8, 0x14, 0x1A, 0x28)).Frozen_(), MapInk = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xFA)).Frozen_(), MapDim = new SolidColorBrush(Color.FromRgb(0xA9, 0xB4, 0xCA)).Frozen_(), RedInk = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x44)).Frozen_(), RedDim = new SolidColorBrush(Color.FromRgb(0xC2, 0x3A, 0x2C)).Frozen_(), RedPane = new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x03, 0x02)).Frozen_();
    static readonly IBrush MapFoot = new SolidColorBrush(Color.FromRgb(0x0E, 0x13, 0x1E)).Frozen_(), RedFoot = new SolidColorBrush(Color.FromRgb(0x0C, 0x02, 0x01)).Frozen_();
    static IBrush Ink => S.MapRed ? RedInk : MapInk; static IBrush Dim => S.MapRed ? RedDim : MapDim; static IBrush Pane => S.MapRed ? RedPane : MapPane;
    internal StarMap? Map => _map; internal DateTime MapUtc => _mapUtc;

    FrameworkElement MapPage(AlmanacPlace place)
    {
        bool first = _map is null; _map ??= NewMap(); (_map.Parent as Panel)?.Children.Remove(_map); _map.At = place.Point; if (!_mapSet) { if (!MapDark(DateTime.UtcNow, place)) Tonight(place); else { _mapLive = true; _mapUtc = DateTime.UtcNow; } _mapSet = true; } else if (_mapLive) _mapUtc = DateTime.UtcNow;
        if (first) _map.Look(place.Point.Latitude < 0 ? 0 : 180, 38, 105);
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") }; root.Children.Add(_map);
        _mapCard = new StackPanel(); _mapCardBox = new Border { Child = _mapCard, Background = Pane, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12, 12, 14), Margin = new Thickness(14), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 330, IsVisible = false }; root.Children.Add(_mapCardBox);

        var side = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0), Spacing = 8 };
        void Side(string glyph, string name, Action act) { var b = TimeKit.Pressable(Ui.Icon(glyph, 17, Ink), act, name, (Brush)Pane); b.Width = b.Height = 42; b.CornerRadius = new CornerRadius(21); ToolTip.SetTip(b, name); side.Children.Add(b); }
        Side(Glyph.Search, "Find in the sky", () => _ = MapFind()); Side("sf:plus", "Zoom in", () => _map.Zoom(1.4)); Side("sf:minus", "Zoom out", () => _map.Zoom(1 / 1.4)); Side("sf:circle.dashed", "Whole sky", () => _map.WholeSky()); Side("sf:square.3.layers.3d", "Show or hide", MapLayers); Side(S.MapRed ? "sf:eye.fill" : "sf:eye", S.MapRed ? "Red night light off" : "Red night light", () => { S.MapRed = !S.MapRed; AlmanacApp.Save(); ShowTab(4); }); root.Children.Add(side);

        // The time: noon to noon, so one night lies in the middle.
        var bar = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") }; GlassButton Small(string? glyph, string? text, string name, Action act) { var c = glyph is not null ? (UIElement)Ui.Icon(glyph, 15, Ink) : Ui.Text(text!, 14, Ink, FontWeights.SemiBold); if (c is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Center; var b = TimeKit.Pressable(c, act, name, new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))); b.Height = 38; b.MinWidth = 42; b.Padding = new Thickness(glyph is null ? 12 : 4, 0, glyph is null ? 12 : 4, 0); return b; }
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; left.Children.Add(Small(Glyph.ChevronLeft, null, "The night before", () => MapNight(-1))); left.Children.Add(Small(Glyph.ChevronRight, null, "The next night", () => MapNight(1))); bar.Children.Add(left);
        _mapWhen = Ui.Text("", 16, Ink, FontWeights.SemiBold); _mapWhen.HorizontalAlignment = HorizontalAlignment.Center; var when = TimeKit.Pressable(_mapWhen, () => _ = MapPickTime(), "Choose the day and time"); when.Height = 38; when.Margin = new Thickness(8, 0, 8, 0); Grid.SetColumn(when, 1); bar.Children.Add(when);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; _mapNow = Small(null, "Now", "Now", () => { _mapLive = true; _mapUtc = DateTime.UtcNow; MapTime(); }); right.Children.Add(_mapNow); right.Children.Add(Small(null, "Tonight", "Tonight", () => { Tonight(_place!); MapTime(); })); Grid.SetColumn(right, 2); bar.Children.Add(right);
        _mapTime = new GlassSlider(0, 1440, 0, 5) { Margin = new Thickness(0, 6, 0, 0) }; AutomationProperties.SetName(_mapTime, "Time of night"); _mapTime.SetFill(S.MapRed ? RedDim : GoldBrush); _mapTime.SetThumb(Ink); _mapTime.SetTrack(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))); _mapTime.ValueChanged += v => { _mapLive = false; _mapUtc = LocalDay.StartOf(_mapNight, Tz).AddHours(12).AddMinutes(v); MapTime(slider: false); }; Grid.SetRow(_mapTime, 1); Grid.SetColumnSpan(_mapTime, 3); bar.Children.Add(_mapTime);
        var foot = new StackPanel(); foot.Children.Add(bar); _mapNote = Ui.Text("", 12, Dim, wrap: true); _mapNote.TextAlignment = TextAlignment.Center; foot.Children.Add(_mapNote);
        foot.MaxWidth = 680; var below = new Border { Child = foot, Background = S.MapRed ? RedFoot : MapFoot, Padding = new Thickness(14, 10, 14, 8) }; Grid.SetRow(below, 1); root.Children.Add(below);
        _tabBar.Opacity = S.MapRed ? 0.25 : 1; root.SizeChanged += (_, e) => { if (e.NewSize.Width < 620 != _mapNarrow) { _mapNarrow = !_mapNarrow; MapTime(); } }; MapTime(); return root;
    }

    StarMap NewMap() { var m = new StarMap(); m.Picked += t => { m.Selected = t; MapCard(); }; return m; }
    bool MapDark(DateTime utc, AlmanacPlace p) => Ephemeris.SunAltitude(utc, p.Point.Latitude, p.Point.Longitude) < -6;

    /// <summary>When it's dark tonight (or at ten, where it never gets dark).</summary>
    void Tonight(AlmanacPlace p) { _mapLive = false; var day = Today; if (Now.Hour < 5) day = day.AddDays(-1); var sun = SunTimes.Day(day, p.Point, p.Tz); var ten = LocalDay.StartOf(day, p.Tz).AddHours(22); _mapUtc = sun.AstronomicalDusk is { } d && d < ten.AddHours(3) ? d.AddMinutes(15) : ten; }

    internal void MapGo(DateTime utc) { _mapLive = false; _mapSet = true; _mapUtc = utc; if (_tab == 4) MapTime(); }

    /// <summary>Once a minute, while the map shows the present.</summary>
    void MapTick() { if (!_mapLive || WindowState == WindowState.Minimized || Sheets.IsOpen) return; _mapUtc = DateTime.UtcNow; MapTime(); }

    void MapNight(int by) { _mapLive = false; _mapUtc = LocalDay.ToLocal(_mapUtc, Tz) is var t ? LocalDay.StartOf(DateOnly.FromDateTime(t).AddDays(by), Tz) + t.TimeOfDay : _mapUtc; MapTime(); }

    void MapTime(bool slider = true)
    {
        if (_map is null || _place is not { } place || _mapWhen is null) return; _map.Utc = _mapUtc; var t = LocalDay.ToLocal(_mapUtc, Tz); if (slider) { _mapNight = DateOnly.FromDateTime(t.AddHours(-12)); _mapTime!.Value = (_mapUtc - LocalDay.StartOf(_mapNight, Tz).AddHours(12)).TotalMinutes; }
        _mapWhen.Text = t.ToString(_mapNarrow ? "d MMM" : "ddd d MMM yyyy", CultureInfo.CurrentCulture) + ", " + TimeKit.Time(t); AutomationProperties.SetItemStatus(_mapNow!, _mapLive ? "Selected" : ""); ((_mapNow!.Child as TextBlock)!).Foreground = _mapLive ? (S.MapRed ? RedInk : GoldBrush) : Ink;
        double sun = Ephemeris.SunAltitude(_mapUtc, place.Point.Latitude, place.Point.Longitude); _mapNote!.Text = sun > -0.8 ? "The Sun is up then: these stars are there, but can’t be seen." : sun > -6 ? "Twilight: only the brightest can be seen." : ""; _mapNote.IsVisible = _mapNote.Text.Length > 0; MapCard();
        AutomationProperties.SetName(_map, "Star map. Above the horizon: " + string.Join(", ", MapUp().Take(8)));
    }

    IEnumerable<string> MapUp() => SkyThing.All.Where(x => x.Kind is SkyKind.Moon or SkyKind.Planet || x.Of is Star { Mag: < 1.3, Name.Length: > 0 }).Where(x => x.Altitude(_mapUtc, _place!.Point) > 0).Select(x => x.Name);

    // ───────── what was clicked ─────────
    void MapCard()
    {
        if (_map is null || _mapCard is null || _mapCardBox is null || _place is not { } place) return; _mapCard.Children.Clear(); _mapCardBox.IsVisible = _map.Selected is not null; if (_map.Selected is not { } x) return;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") }; var name = Ui.Text(x.Name, 20, Ink, FontWeights.Bold, wrap: true); name.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(name); var close = TimeKit.Pressable(Ui.Icon(Glyph.Close, 13, Dim), () => { _map.Selected = null; MapCard(); }, "Close"); close.Width = close.Height = 36; Grid.SetColumn(close, 1); head.Children.Add(close); _mapCard.Children.Add(head);
        void Say(string t, bool strong = false) { if (t.Length == 0) return; var b = Ui.Text(t, 13.5, strong ? Ink : Dim, wrap: true); b.Margin = new Thickness(0, 4, 6, 0); _mapCard.Children.Add(b); }
        foreach (var l in MapFacts(x)) Say(l); var (rise, set, up) = x.RiseSet(_mapUtc, place.Point); var (r, d) = x.Where(_mapUtc, place.Point); var (alt, az) = AstroMath.Horizontal(r, d, _mapUtc, place.Point.Latitude, place.Point.Longitude);
        Say(up ? $"{Math.Max(0, alt):0}° up in the {Compass(az)}" : "Below the horizon", true); var t = new List<string>(); foreach (var (w, at) in new[] { ("rises", rise), ("sets", set) }.Where(y => y.Item2 is not null).OrderBy(y => y.Item2)) t.Add(w + " " + T(at)); Say(t.Count > 0 ? char.ToUpperInvariant(t[0][0]) + string.Join(", ", t)[1..] : up ? "Never sets here." : "Never rises here.");
        var acts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; void Act(string text, Action a) { var b = TimeKit.Pressable(Ui.Text(text, 13.5, Ink, FontWeights.SemiBold), a, text, new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))); b.Height = 36; b.Padding = new Thickness(12, 0, 12, 0); b.Margin = new Thickness(0, 0, 8, 0); b.HorizontalAlignment = HorizontalAlignment.Left; acts.Children.Add(b); }
        if (up) Act("Center it", () => _map.Turn(x)); else if (rise is { } ri) Act("Show it when it’s up", () => { _mapLive = false; _mapUtc = ri.AddHours(1.5); if (x.Altitude(_mapUtc, place.Point) < 1) _mapUtc = ri.AddMinutes(10); MapTime(); _map.Turn(x); }); if (acts.Children.Count > 0) _mapCard.Children.Add(acts);
    }

    IEnumerable<string> MapFacts(SkyThing x)
    {
        static string Far(double ly) => ly <= 0 ? "" : ly >= 1_000_000 ? $"{ly / 1_000_000:0.#} million light years away" : ly < 20 ? $"{ly:0.#} light years away" : $"{ly:N0} light years away";
        switch (x.Of)
        {
            case Star s: var c = StarSky.Constellation(s.Con); yield return $"{char.ToUpperInvariant(StarSky.TintName(s.Bv)[0])}{StarSky.TintName(s.Bv)[1..]} star in {c.Name}, {c.Meaning}" + (s.Name.Length > 0 && s.Designation.Length > 0 ? $" ({s.Designation})" : ""); yield return string.Join(" · ", new[] { Far(s.LightYears), $"magnitude {s.Mag:0.0}" }.Where(y => y.Length > 0)); break;
            case Figure f: yield return "Constellation: " + f.Meaning; var b = StarSky.Stars.Where(s => s.Con == f.Code && s.Name.Length > 0).Take(3).Select(s => s.Name).ToList(); if (b.Count > 0) yield return "Brightest named stars: " + string.Join(", ", b); break;
            case DeepSky d: yield return $"{d.Kind} ({d.Code}) · {Far(d.LightYears)} · magnitude {d.Mag:0.0}"; yield return d.Text; break;
            case Planet p: var i = Planets.Detail(p, _mapUtc); yield return $"Planet · magnitude {i.Magnitude:0.0} · {Millions(i.DistanceAu)} away"; yield return "In " + Near(i.Ra, i.Dec); break;
            default: if (x.Kind == SkyKind.Moon) { var m = MoonInfo.At(_mapUtc, _place!.Point); yield return $"{m.PhaseName}, {m.Illumination * 100:0}% lit · {Km(m.DistanceKm)} away"; yield return "In " + Near(m.Ra, m.Dec); } else { var s = Ephemeris.Sun(_mapUtc); yield return $"Our star · {Millions(s.DistanceAu)} away"; yield return "In " + Near(s.Ra, s.Dec) + ". Never look at it without proper eclipse glasses."; } break;
        }
    }
    static string Millions(double au) => AlmanacApp.Miles ? $"{au * 92.956:0.#} million mi" : $"{au * 149.598:0.#} million km";
    /// <summary>The constellation something stands in, by the nearest stars.</summary>
    static string Near(double ra, double dec) { var at = V3.At(ra, dec); return StarSky.Constellation(StarSky.Stars.OrderByDescending(s => s.At.Dot(at)).First().Con).Name; }

    // ───────── finding, showing, time ─────────
    /// <summary>Shows a thing at a time, from an event ("Show on the Star Map").</summary>
    void MapShow(string name, DateTime utc) { _mapSet = true; _mapLive = false; _mapUtc = utc; ShowTab(4); if (SkyThing.Named(name) is not { } x || _map is null) return; _map.Selected = x; MapCard(); _map.Turn(x, 75); }

    async Task MapFind()
    {
        var x = await Sheets.Show<SkyThing>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Find in the sky", "A planet, star, constellation or galaxy: Saturn, Vega, Orion, the lion, M31")); var box = new GlassTextBox("Name", "", 17); s.Children.Add(box); var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            void Fill()
            {
                list.Children.Clear(); var t = box.Text.Trim(); var found = t.Length < 2 ? SkyThing.All.Where(y => y.Kind is SkyKind.Moon or SkyKind.Planet).ToList() : SkyThing.Find(t); if (found.Count == 0) { list.Children.Add(Ui.Text("Nothing in the star map has that name.", 15, Skin.SubText, wrap: true)); return; }
                foreach (var y in found) { bool up = y.Altitude(_mapUtc, _place!.Point) > 0; var b = new GlassButton(null, $"{y.Name} · {y.Of switch { Star st => "star in " + StarSky.Constellation(st.Con).Name, Figure f => f.Meaning, DeepSky d => d.Kind.ToLowerInvariant(), _ => y.Kind == SkyKind.Planet ? "planet" : y.Name == "Sun" ? "our star" : "our moon" }}{(up ? "" : " · below the horizon")}") { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) }; b.Click += () => done(y); list.Children.Add(b); }
            }
            Fill(); box.Box.TextChanged += (_, _) => Fill(); box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && SkyThing.Find(box.Text, 1) is [var y]) { e.Handled = true; done(y); } }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no)); box.Loaded += (_, _) => box.Box.Focus(); return s;
        }, 520);
        if (x is null || _map is null) return; _map.Selected = x; MapCard(); if (x.Altitude(_mapUtc, _place!.Point) > -1) _map.Turn(x);
    }

    void MapLayers()
    {
        MenuItemSpec I(string name, bool on, Action<bool> set) => new(on ? Glyph.Check : "", name, () => { set(!on); AlmanacApp.Save(); _map?.Redraw(); });
        ShowMenu([I("Constellation lines", S.MapLines, v => S.MapLines = v), I("Names", S.MapNames, v => S.MapNames = v), I("Milky Way", S.MapMilkyWay, v => S.MapMilkyWay = v), I("Clusters and galaxies", S.MapClusters, v => S.MapClusters = v), I("Height lines", S.MapGrid, v => S.MapGrid = v), I("Ground", S.MapGround, v => S.MapGround = v)], null, "Show on the map");
    }

    async Task MapPickTime()
    {
        var t = LocalDay.ToLocal(_mapUtc, Tz); if (await TimeKit.PickDate(Sheets, t.Date, "Which day?") is not { } day || await TimeKit.PickTime(Sheets, t.TimeOfDay, "What time?") is not { } time) return;
        _mapLive = false; _mapUtc = LocalDay.StartOf(DateOnly.FromDateTime(day), Tz) + time; MapTime();
    }
}

static class MapBrushes { public static SolidColorBrush Frozen_(this SolidColorBrush b) { b.Freeze(); return b; } }
