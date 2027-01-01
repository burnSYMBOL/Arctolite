using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Almanac;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>What's usual at a place: monthly averages of 1991 to 2020, asked for once and kept.</summary>
sealed class Normals
{
    public int FromYear { get; set; } public int ToYear { get; set; } public double Latitude { get; set; } public double Longitude { get; set; }
    public List<double> High { get; set; } = []; public List<double> Low { get; set; } = []; public List<double> Rain { get; set; } = [];
    public static string File(string id) => System.IO.Path.Combine("cache", id + ".normals.json");
    public static Normals? Load(WeatherLocation l) => System.IO.File.Exists(System.IO.Path.Combine(AppHost.DataDir(WeatherApp.Info), File(l.Id))) && AppHost.Load<Normals>(WeatherApp.Info, File(l.Id)) is { High.Count: 12, Low.Count: 12 } n && Math.Abs(n.Latitude - l.Latitude) < 0.1 && Math.Abs(n.Longitude - l.Longitude) < 0.1 ? n : null;
    public static Normals From(ClimateNormals c, WeatherLocation l) { static double Z(double v) => double.IsFinite(v) ? Math.Round(v, 2) : 0; return new() { FromYear = c.FromYear, ToYear = c.ToYear, Latitude = l.Latitude, Longitude = l.Longitude, High = [.. c.Months.Select(m => Z(m.HighC))], Low = [.. c.Months.Select(m => Z(m.LowC))], Rain = [.. c.Months.Select(m => Z(m.PrecipMm))] }; }
    /// <summary>A date's own value between the middles of its month and the next one over.</summary>
    public static double On(List<double> months, DateTime d) { double at = d.Month - 1 + (d.Day - 0.5) / DateTime.DaysInMonth(d.Year, d.Month) - 0.5; int a = (int)Math.Floor(at); double t = at - a; return months[(a + 12) % 12] * (1 - t) + months[(a + 13) % 12] * t; }
}

/// <summary>The cards new in 1.2 and what a click on a small card opens.</summary>
sealed partial class WeatherWindow
{
    // ───────── rain in the next two hours ─────────

    Control SoonCard(WeatherEntry e, Forecast f)
    {
        var s = new StackPanel(); s.Children.Add(WeatherCards.T(Soon.Say(e.More, NowAt(f))!, 17, weight: FontWeights.SemiBold, wrap: true)); s.Children.Add(Soon.Chart(e.More, NowAt(f)));
        if (!Soon.Fine(e.Loc.Latitude, e.Loc.Longitude)) { var n = WeatherCards.T("Here the quarter hours are worked out from an hourly forecast, so times are rough.", 12, sub: true, wrap: true); n.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(n); }
        return WeatherCards.Card("Next two hours", s, "sf:umbrella.fill");
    }

    // ───────── warnings whose area may not be this one ─────────

    Control ElsewhereRow(WeatherEntry e)
    {
        int n = e.Alerts.Elsewhere.Count; var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = Brushes.Transparent }; var i = Ui.Icon("sf:exclamationmark.triangle", 16, WeatherCards.Fg); i.Margin = new Thickness(0, 0, 10, 0); g.Children.Add(i);
        var t = WeatherCards.T($"Official warnings in {e.Alerts.Country} for {n} area{(n == 1 ? "" : "s")}, none of them known to be {e.Loc.Name}'s.", 14, wrap: true); Grid.SetColumn(t, 1); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t); var c = Ui.Icon(Glyph.ChevronRight, 12, WeatherCards.Sub); Grid.SetColumn(c, 2); c.Margin = new Thickness(10, 0, 0, 0); g.Children.Add(c);
        var b = new Border { Child = g, Background = WeatherCards.CardFill, BorderBrush = WeatherCards.CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 12), Margin = new Thickness(6, 0, 6, 8) };
        Music.Kit.Pressable(b, () => _ = PickArea(e)); AutomationProperties.SetName(b, "Warnings elsewhere in " + e.Alerts.Country); return b;
    }
    internal async Task PickArea(WeatherEntry e)
    {
        var all = e.Alerts.Elsewhere; var pick = await Sheets.Show<AreaWarning>(done =>
        {
            var s = new DockPanel(); var h = SheetHost.Header("Warnings in " + e.Alerts.Country, $"{e.Alerts.Country}'s warnings name areas without saying where they end. If {e.Loc.Name} lies in one of these, click it: Weather then shows and announces that area's warnings, now and later."); DockPanel.SetDock(h, Dock.Top); s.Children.Add(h);
            var close = new GlassButton(null, "Close"); close.Click += () => done(null); var foot = SheetHost.Buttons(close); DockPanel.SetDock(foot, Dock.Bottom); s.Children.Add(foot);
            var find = new GlassTextBox("Find an area", "", 15); DockPanel.SetDock(find, Dock.Top); if (all.Count > 8) s.Children.Add(find); var list = new StackPanel { Margin = new Thickness(0, 8, 8, 0) };
            void Fill()
            {
                list.Children.Clear(); var q = EuropeAlerts.Same(find.Text); var some = all.Where(a => q.Length == 0 || EuropeAlerts.Same(a.Area).Contains(q)).ToList();
                foreach (var a in some.Take(80)) { var b = new GlassButton("sf:exclamationmark.triangle.fill", a.Area + "  ·  " + a.Event) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6) }; b.Click += () => done(a); list.Children.Add(b); }
                if (some.Count == 0) list.Children.Add(Ui.Text("No area like that has a warning now.", 14, Skin.SubText)); else if (some.Count > 80) list.Children.Add(Ui.Text($"And {some.Count - 80} more: type part of the name.", 13, Skin.SubText));
            }
            find.Box.TextChanged += (_, _) => Fill(); Fill(); s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420 }); return s;
        }, 600);
        if (pick is null) return; if (!_s.Areas.TryGetValue(e.Loc.Id, out var names)) _s.Areas[e.Loc.Id] = names = []; names.Add(pick.Area); if (!_s.PickedAreas.Contains(e.Loc.Id)) _s.PickedAreas.Add(e.Loc.Id); Save();
        await FetchAlerts(e, force: true); Rebuild(e); Status(); Toast($"{e.Loc.Name} is in {pick.Area}", "Undo", () => { names.Remove(pick.Area); _s.PickedAreas.Remove(e.Loc.Id); Save(); _ = RefreshAlerts(e, force: true); });
    }

    // ───────── the Moon, yesterday, what's usual ─────────

    static TimeZoneInfo ZoneOf(Forecast f) { try { return TimeZoneInfo.FindSystemTimeZoneById(f.TimeZone); } catch (Exception x) when (x is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { return TimeZoneInfo.CreateCustomTimeZone("place", TimeSpan.FromSeconds(f.UtcOffsetSeconds), null, null); } }
    static string InDays(DateTime utc) { int d = (int)Math.Round((utc - DateTime.UtcNow).TotalDays); return d <= 0 ? "today" : d == 1 ? "tomorrow" : $"in {d} days"; }
    (string Value, string Detail, Control Drawing, string Note) MoonNow(WeatherEntry e, Forecast f)
    {
        var at = new GeoPoint(e.Loc.Latitude, e.Loc.Longitude); var m = MoonInfo.At(DateTime.UtcNow, at); var disc = new MoonDisc(64) { HorizontalAlignment = HorizontalAlignment.Left }; disc.Set(m.Illumination, m.ScreenAngle(at.Latitude), m.NorthAngle(at.Latitude));
        return ($"{m.Illumination * 100:0}%", m.PhaseName, disc, "Full Moon " + InDays(MoonInfo.Next(MoonPhase.FullMoon, DateTime.UtcNow)) + ".");
    }
    static string Differs(double by, Units u, string same, string warmer, string cooler) { double d = Math.Round(u.Temp == TempUnit.Fahrenheit ? by * 9 / 5 : by); return d == 0 ? same : $"{Math.Abs(d):0}° {(d > 0 ? warmer : cooler)}"; }

    async Task LoadUsual(WeatherEntry e)
    {
        if (e.UsualLoading) return; e.UsualLoading = true; Toast("Getting the averages…");
        try { var n = Normals.From(await Task.Run(async () => ClimateHistory.Parse(await WeatherService.GetTextAsync(ClimateHistory.Url(e.Loc.Latitude, e.Loc.Longitude)))), e.Loc); if (n.High.Count != 12) throw new InvalidDataException(); e.Usual = n; SaveCache(n, Normals.File(e.Loc.Id)); Rebuild(e); }
        catch (Exception x) { Log.Info("Averages: " + x.Message); Toast("Couldn't get the averages. Check your connection and try again."); }
        finally { e.UsualLoading = false; }
    }

    // ───────── what a small card opens ─────────

    internal enum Card { Air, Pollen, Uv, Sun, Wind, Rain, Feels, Humidity, Visibility, Pressure, Moon, Usual }
    sealed record View(string Title, string About, Func<DateTime, IReadOnlyList<(DateTime, double)>> Points, Func<double, string> Say, Color Tint, bool Bars = false, double? Floor = null, double Least = 1, Func<DateTime, IReadOnlyList<(DateTime, double)>>? Second = null, string? SecondName = null, Func<DateTime, string>? Sum = null);

    View? ViewOf(WeatherEntry e, Forecast f, Card c, string? pollen = null)
    {
        var u = _units; var x = e.More; IReadOnlyList<(DateTime, double)> H(DateTime d, Func<HourPoint, double> v) => [.. f.HoursOf(d).Select(h => (h.Time, v(h)))]; IReadOnlyList<(DateTime, double)> R(DateTime d, string name) => [.. x.Hourly(name).Where(r => r.At.Date == d.Date)];
        static string Span(IReadOnlyList<(DateTime, double)> p, Func<double, string> say) { var v = p.Select(q => q.Item2).Where(double.IsFinite).ToList(); return v.Count == 0 ? "" : say(v.Min()) is var a && say(v.Max()) is var b && a == b ? a + " all day" : $"{a} to {b}"; }
        string Num(double v) => $"{v:0}";
        return c switch
        {
            Card.Air => new("Air quality", "The US air quality index: up to 50 is good, over 100 is unhealthy for sensitive people, over 150 for everyone.", d => R(d, "us_aqi"), Num, Color.FromRgb(0x34, 0xC7, 0x59), Floor: 0, Least: 50, Sum: d => Span(R(d, "us_aqi"), Num) + (R(d, "us_aqi").Select(r => r.Item2).Where(double.IsFinite).DefaultIfEmpty(0).Max() is var m ? " · at worst " + WeatherText.AqiLevel(m).ToLowerInvariant() : "")),
            Card.Pollen when pollen is not null => new("Pollen", "Grains in a cubic metre of air, from Europe's Copernicus service (CAMS). It's worked out for the season only.", d => R(d, pollen), v => $"{v:0} /m³", Color.FromRgb(0xE0, 0xA8, 0x1E), Bars: true, Floor: 0, Least: 10, Sum: d => "Most: " + (R(d, pollen).Select(r => r.Item2).Where(double.IsFinite).DefaultIfEmpty(0).Max() is var m ? $"{m:0} grains, {PollenLevel(pollen, m)}" : "")),
            Card.Uv => new("UV index", "From 3 on, protect your skin around midday; from 8 on, stay in the shade.", d => H(d, h => h.Uv), v => $"{v:0.#}", Color.FromRgb(0xFF, 0x9F, 0x0A), Bars: true, Floor: 0, Least: 4, Sum: d => f.Days.FirstOrDefault(y => y.Date == d) is { } y && double.IsFinite(y.UvMax) ? $"Up to {y.UvMax:0} · {WeatherText.UvLevel(y.UvMax)}" : ""),
            Card.Wind => new("Wind", "The line is the wind, the dashed one its gusts.", d => H(d, h => h.Wind), u.WindText, Color.FromRgb(0x32, 0xAD, 0xE6), Floor: 0, Least: 15, Second: d => H(d, h => h.Gusts), SecondName: "gusts", Sum: d => f.Days.FirstOrDefault(y => y.Date == d) is { } y ? $"Up to {u.WindText(y.WindMax)}" + (double.IsFinite(y.GustMax) ? $", gusts up to {u.WindText(y.GustMax)}" : "") + (WeatherText.Compass(y.WindDir) is { Length: > 0 } w ? ", mostly from the " + w : "") : ""),
            Card.Rain => new("Precipitation", "What falls in each hour, as water (snow is melted for it).", d => H(d, h => h.Precip), u.PrecipText, Color.FromRgb(0x2F, 0x9B, 0xFF), Bars: true, Floor: 0, Least: 2, Sum: d => f.Days.FirstOrDefault(y => y.Date == d) is { } y ? u.PrecipText(y.PrecipSum) + " in the day" + (double.IsFinite(y.PrecipChance) ? $", {y.PrecipChance:0}% chance" : "") + (y.SnowSum > 0 ? u.Precip == PrecipUnit.Inch ? $", snow {y.SnowSum / 2.54:0.#} in" : $", snow {y.SnowSum:0.#} cm" : "") : ""),
            Card.Feels => new("Feels like", "Wind and humidity make it feel warmer or colder than the thermometer (dashed) says.", d => H(d, h => h.FeelsLike), u.Deg, Color.FromRgb(0xFF, 0x7A, 0x45), Least: 5, Second: d => H(d, h => h.Temp), SecondName: "temperature", Sum: d => Span(H(d, h => h.FeelsLike), u.Deg)),
            Card.Humidity => new("Humidity", "How full of water the air is. The dew point tells better how it feels: over 18 °C (65 °F) is sticky.", d => R(d, "relative_humidity_2m"), v => $"{v:0}%", Color.FromRgb(0x30, 0xB0, 0xC7), Floor: 0, Least: 100, Sum: d => Span(R(d, "relative_humidity_2m"), v => $"{v:0}%") + (Span(R(d, "dew_point_2m"), u.Deg) is { Length: > 0 } dew ? " · dew point " + dew : "")),
            Card.Visibility => new("Visibility", "How far you can see.", d => R(d, "visibility"), u.VisibilityText, Color.FromRgb(0x8E, 0x8E, 0xF3), Floor: 0, Least: 5000, Sum: d => Span(R(d, "visibility"), u.VisibilityText)),
            Card.Pressure => new("Pressure", "At sea level. Falling pressure often brings rain and wind, rising pressure clears up.", d => R(d, "pressure_msl"), PressureText, Color.FromRgb(0xAF, 0x7A, 0xE8), Least: 8, Sum: d => Span(R(d, "pressure_msl"), PressureText)),
            _ => null,
        };
    }
    /// <summary>Rough steps used by European pollen services (grass from 30, birch and the other trees from 50 grains is a lot).</summary>
    static string PollenLevel(string kind, double grains) { double many = kind is "grass_pollen" or "mugwort_pollen" or "ragweed_pollen" ? 30 : 50; return grains < 1 ? "none" : grains < many / 5 ? "low" : grains < many ? "medium" : grains < many * 4 ? "high" : "very high"; }
    static (string Kind, string Name, double Most)? WorstPollen(WeatherEntry e, DateTime day)
    {
        var all = Extra.Pollen.Select(p => (p.Key, p.Name, Most: e.More.Hourly(p.Key).Where(r => r.At.Date == day.Date).Select(r => r.Value).Where(double.IsFinite).DefaultIfEmpty(-1).Max())).Where(p => p.Most >= 0).ToList(); if (all.Count == 0) return null; string[] steps = ["none", "low", "medium", "high", "very high"]; return all.MaxBy(p => (Array.IndexOf(steps, PollenLevel(p.Key, p.Most)), p.Most));
    }

    internal async Task ShowCard(WeatherEntry e, Card c)
    {
        if (Sheets.IsOpen || e.Forecast is not { } f) return; if (c == Card.Moon) { await ShowMoon(e, f); return; } if (c == Card.Sun) { await ShowSun(e, f); return; } if (c == Card.Usual) { if (e.Usual is null) await LoadUsual(e); else await ShowUsual(e, f, e.Usual); return; }
        var now = NowAt(f); string? pollen = c == Card.Pollen ? WorstPollen(e, now)?.Kind : null; if (ViewOf(e, f, c, pollen) is not { } v) return;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; s.Children.Add(SheetHost.Header(v.Title, e.Loc.Name)); var days = f.Days.Select(d => d.Date).Where(d => v.Points(d).Count(p => double.IsFinite(p.Item2)) > 1).ToList();
            if (days.Count == 0) s.Children.Add(Ui.Text("There are no hourly values to show yet. Refresh the forecast and look again.", 14, Skin.SubText, wrap: true));
            else
            {
                List<(string Key, string Name)> kinds = c == Card.Pollen ? [.. Extra.Pollen.Where(p => e.More.Hourly(p.Key).Count > 0)] : []; ChoiceChips? k = null; if (kinds.Count > 0) s.Children.Add(k = new ChoiceChips([.. kinds.Select(p => p.Name)], Math.Max(0, kinds.FindIndex(p => p.Key == pollen))));
                var chips = new ChoiceChips([.. days.Select(d => d == now.Date ? "Today" : d.ToString("ddd d", CultureInfo.CurrentCulture))], 0); s.Children.Add(chips); var sum = Ui.Text("", 17, Skin.Text, FontWeights.SemiBold, wrap: true); sum.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(sum);
                var read = Ui.Text("", 13, Skin.SubText); read.Margin = new Thickness(0, 4, 0, 8); s.Children.Add(read); var host = new Border { Height = 190 }; s.Children.Add(host); int day = 0; chips.SelectionChanged += i => { day = i; Draw(); };
                void Draw() { var d = days[Math.Min(day, days.Count - 1)]; const string Idle = "Move over the chart for each hour."; sum.Text = v.Sum?.Invoke(d) ?? ""; read.Text = Idle; var chart = new HourChart(v.Points(d), v.Say, v.Tint, v.Bars, d == now.Date ? now : null, v.Second?.Invoke(d), v.SecondName, v.Floor, v.Least); chart.Read += t => read.Text = t ?? Idle; host.Child = chart; }
                Draw(); if (k is not null) k.SelectionChanged += i => { v = ViewOf(e, f, c, kinds[i].Key)!; Draw(); };
            }
            var about = Ui.Text(v.About, 13, Skin.SubText, wrap: true); about.Margin = new Thickness(0, 14, 0, 0); s.Children.Add(about); return Closing(s, () => done(true));
        }, 680);
    }
    Control Closing(Control content, Action close) { var b = new GlassButton(null, "Close", accent: true); b.Click += close; var foot = SheetHost.Buttons(b); var d = new DockPanel(); DockPanel.SetDock(foot, Dock.Bottom); d.Children.Add(foot); d.Children.Add(new ScrollViewer { Content = content, MaxHeight = Math.Max(300, Bounds.Height - 180), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); return d; }
    static Grid Rows(IEnumerable<string[]> rows, string columns)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) }; int r = 0; foreach (var row in rows) { g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); for (int c = 0; c < row.Length; c++) { var t = Ui.Text(row[c], r == 0 ? 12 : 14, r == 0 ? Skin.SubText : Skin.Text, r > 0 && c == 0 ? FontWeights.SemiBold : null); t.Margin = new Thickness(0, 6, 12, 6); Grid.SetRow(t, r); Grid.SetColumn(t, c); g.Children.Add(t); } r++; } return g;
    }

    Task ShowMoon(WeatherEntry e, Forecast f) => Sheets.Show<bool?>(done =>
    {
        var zone = ZoneOf(f); var at = new GeoPoint(e.Loc.Latitude, e.Loc.Longitude); var now = DateTime.UtcNow; var m = MoonInfo.At(now, at); var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; s.Children.Add(SheetHost.Header("Moon", e.Loc.Name)); string At(DateTime? t) => t is { } x ? Clock(LocalDay.ToLocal(x, zone)) : "–";
        var top = new StackPanel { Orientation = Orientation.Horizontal }; var disc = new MoonDisc(150) { Margin = new Thickness(0, 0, 22, 0) }; disc.Set(m.Illumination, m.ScreenAngle(at.Latitude), m.NorthAngle(at.Latitude)); top.Children.Add(disc);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(Ui.Text(m.PhaseName, 22, Skin.Text, FontWeights.SemiBold)); words.Children.Add(Ui.Text($"{m.Illumination * 100:0}% lit, {(m.Waxing ? "growing" : "shrinking")}", 15, Skin.Text)); words.Children.Add(Ui.Text($"{m.DistanceKm:N0} km away" + (_units.Wind == WindUnit.Mph ? $" ({m.DistanceKm / 1.609344:N0} miles)" : ""), 14, Skin.SubText)); words.Children.Add(Ui.Text(m.Altitude > 0 ? "Above the horizon now" : "Below the horizon now", 14, Skin.SubText)); top.Children.Add(words); s.Children.Add(top);
        s.Children.Add(SettingsCaption("Next")); s.Children.Add(Rows(new[] { new[] { "Phase", "Day", "" } }.Concat(new[] { MoonPhase.NewMoon, MoonPhase.FirstQuarter, MoonPhase.FullMoon, MoonPhase.LastQuarter }.Select(p => (p, t: MoonInfo.Next(p, now))).OrderBy(x => x.t).Select(x => new[] { MoonInfo.Name(x.p), LocalDay.ToLocal(x.t, zone).ToString("dddd, d MMMM", CultureInfo.CurrentCulture), InDays(x.t) })), "150,*,Auto"));
        s.Children.Add(SettingsCaption("Rising and setting")); var first = LocalDay.DateOf(now, zone); s.Children.Add(Rows(new[] { new[] { "Day", "Rises", "Sets", "Lit" } }.Concat(Enumerable.Range(0, 10).Select(i => first.AddDays(i)).Select(d => { var y = MoonInfo.Day(d, at, zone); return new[] { d == first ? "Today" : d.ToString("ddd d", CultureInfo.CurrentCulture), At(y.Moonrise), At(y.Moonset), $"{MoonInfo.ForDay(d, zone).Illumination * 100:0}%" }; })), "150,*,*,Auto"));
        return Closing(s, () => done(true));
    }, 600);

    Task ShowSun(WeatherEntry e, Forecast f) => Sheets.Show<bool?>(done =>
    {
        var zone = ZoneOf(f); var at = new GeoPoint(e.Loc.Latitude, e.Loc.Longitude); var first = LocalDay.DateOf(DateTime.UtcNow, zone); string At(DateTime? t) => t is { } x ? Clock(LocalDay.ToLocal(x, zone)) : "–"; var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; s.Children.Add(SheetHost.Header("Sunrise and sunset", e.Loc.Name)); var today = SunTimes.Day(first, at, zone); var yesterday = SunTimes.Day(first.AddDays(-1), at, zone);
        static string Long(TimeSpan t) => $"{(int)t.TotalHours} h {t.Minutes:00} min"; double more = (today.DayLength - yesterday.DayLength).TotalSeconds; string change = Math.Abs(more) < 20 ? "as long as yesterday" : $"{(Math.Abs(more) >= 60 ? $"{(int)Math.Abs(more) / 60} min {(int)Math.Abs(more) % 60} s" : $"{Math.Abs(more):0} s")} {(more > 0 ? "longer" : "shorter")} than yesterday";
        s.Children.Add(Ui.Text(today.PolarDay ? "The sun doesn't set today." : today.PolarNight ? "The sun doesn't rise today." : $"{Long(today.DayLength)} of daylight, {change}", 17, Skin.Text, FontWeights.SemiBold, wrap: true));
        s.Children.Add(Rows([["Today", ""], ["First light", At(today.CivilDawn)], ["Sunrise", At(today.Sunrise)], ["Golden hour until", At(today.GoldenHourMorningEnd)], ["Highest", At(today.SolarNoon) + $", {today.NoonAltitude:0}° up"], ["Golden hour from", At(today.GoldenHourEveningStart)], ["Sunset", At(today.Sunset)], ["Last light", At(today.CivilDusk)]], "170,*"));
        s.Children.Add(SettingsCaption("Next days")); s.Children.Add(Rows(new[] { new[] { "Day", "Sunrise", "Sunset", "Daylight" } }.Concat(Enumerable.Range(1, 9).Select(i => first.AddDays(i)).Select(d => { var y = SunTimes.Day(d, at, zone); return new[] { d.ToString("ddd d", CultureInfo.CurrentCulture), At(y.Sunrise), At(y.Sunset), Long(y.DayLength) }; })), "170,*,*,Auto")); return Closing(s, () => done(true));
    }, 600);

    Task ShowUsual(WeatherEntry e, Forecast f, Normals n) => Sheets.Show<bool?>(done =>
    {
        var u = _units; var s = new StackPanel { Margin = new Thickness(0, 0, 8, 0) }; s.Children.Add(SheetHost.Header("What's usual here", $"{e.Loc.Name}, averages of {n.FromYear} to {n.ToYear}")); int m = NowAt(f).Month;
        double lo = n.Low.Min(), hi = n.High.Max(); var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,52,*,52,90") };
        for (int i = 0; i < 12; i++)
        {
            g.RowDefinitions.Add(new RowDefinition(new GridLength(34))); void Put(int c, Control t) { t.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(t, i); Grid.SetColumn(t, c); g.Children.Add(t); } var w = i + 1 == m ? FontWeights.Bold : FontWeights.Normal;
            Put(0, Ui.Text(CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(i + 1), 14, Skin.Text, w)); var a = Ui.Text(u.Deg(n.Low[i]), 14, Skin.SubText); a.HorizontalAlignment = HorizontalAlignment.Right; Put(1, a); Put(2, WeatherCards.RangeBar(n.Low[i], n.High[i], lo, hi, null)); Put(3, Ui.Text(u.Deg(n.High[i]), 14, Skin.Text, w)); var r = Ui.Text(u.PrecipText(n.Rain[i]), 13, Skin.SubText); r.HorizontalAlignment = HorizontalAlignment.Right; Put(4, r);
        }
        s.Children.Add(g); var note = Ui.Text("Average low, average high and precipitation of each month. From Open-Meteo's historical weather (ERA5, Copernicus).", 12, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(note); return Closing(s, () => done(true));
    }, 640);

    /// <summary>The forecast in a few plain lines, to send to somebody.</summary>
    internal string InWords(WeatherEntry e)
    {
        var f = e.Forecast!; var u = _units; var l = new List<string> { $"{e.Loc.Name}: {u.Deg(f.Temp)}, {Wmo.Describe(f.Code, f.IsDay)}" }; if (Soon.Any(e.More, NowAt(f))) l.Add(Soon.Say(e.More, NowAt(f))!); foreach (var a in e.ActiveAlerts.Take(3)) l.Add("⚠ " + a.Event);
        foreach (var d in f.Days.Take(5)) l.Add($"{(d.Date == f.LocalNow.Date ? "Today" : d.Date.ToString("dddd", CultureInfo.CurrentCulture))}: {Wmo.Describe(d.Code, true)}, {u.Deg(d.Low)} to {u.Deg(d.High)}" + (d.PrecipChance >= 30 ? $", {d.PrecipChance:0}% chance of rain or snow" : "")); l.Add("Weather data by Open-Meteo.com"); return string.Join("\n", l);
    }
}
