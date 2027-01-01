using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Weather;
using Arctolite.UI.Apps.Almanac;
using Arctolite.Services;
using HolidayRules = Arctolite.Core.Apps.Calendar.Holidays;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>Arctolite Calendar's Sky &amp; Earth: the layers in Calendars, a layer's settings, and the info panel for a day.</summary>
public sealed partial class CalendarWindow
{
    /// <summary>A moon (Segoe MDL2 "QuietHours").</summary>
    const string SkyGlyph = "";
    static TimeZoneInfo Tz => TimeZoneInfo.Local;
    static string Tm(DateTime? utc) => utc is { } u ? TimeKit.Time(LocalDay.ToLocal(u, Tz)) : "—";
    static string Len(TimeSpan t) => $"{(int)t.TotalHours} h {t.Minutes:00} min";

    // ───────── the layers in Calendars ─────────

    void LayerSection(StackPanel s, Action<string> edit)
    {
        s.Children.Add(TimeKit.Caption("Sky & Earth"));
        var rows = new List<UIElement>();
        var place = CalendarLayers.Place;
        foreach (var l in CalendarLayers.All)
        {
            var layer = l;
            var g = new Grid { MinHeight = 56, Margin = new Thickness(14, 0, 8, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = TimeKit.Dot(CalendarLayers.Color(l), 14);
            dot.Margin = new Thickness(0, 0, 12, 0);
            g.Children.Add(dot);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text(SkyEarthLayers.Name(l), 16));
            string detail = l == CalendarLayer.Holidays ? HolidayRules.CountryName(CalendarLayers.Country) + (HolidayRules.HasRules(CalendarLayers.Country) ? " · computed" : S.OnlineHolidays ? " · Nager.Date" : " · not downloaded yet")
                : SkyEarthLayers.NeedsPlace(l) && place is null ? "Needs a place" : SkyEarthLayers.Description(l);
            texts.Children.Add(Ui.Text(detail, 12, Skin.SubText));
            var tap = TimeKit.Pressable(texts, () => edit(layer.ToString()), SkyEarthLayers.Name(l) + " settings");
            tap.HorizontalContentAlignmentLeft = true;
            Grid.SetColumn(tap, 1);
            g.Children.Add(tap);
            var sw = new ToggleSwitch(CalendarLayers.IsOn(l));
            AutomationProperties.SetName(sw, "Show " + SkyEarthLayers.Name(l));
            sw.Toggled += on => CalendarLayers.Set(layer, on);
            Grid.SetColumn(sw, 2);
            g.Children.Add(sw);
            rows.Add(g);
        }
        s.Children.Add(TimeKit.Group(rows.ToArray()));
        var where = Ui.Text(place is null ? "No place yet: open Sun, Planets or Tides here to choose one for sunrise, planets, tides and climate."
            : $"Place: {place.Name} ({place.Source.ToLowerInvariant()})", 12, Skin.SubText, wrap: true);
        where.Margin = new Thickness(14, -6, 14, 12);
        s.Children.Add(where);
    }

    async Task EditLayer(CalendarLayer l)
    {
        string color = CalendarLayers.Color(l);
        bool on = CalendarLayers.IsOn(l);
        string country = CalendarLayers.Country, region = CalendarApp.Settings.HolidayRegion ?? "";
        bool observances = CalendarApp.Settings.HolidayObservances;
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(SkyEarthLayers.Name(l), SkyEarthLayers.Description(l)));
            var sw = new ToggleSwitch(on);
            sw.Toggled += v => on = v;
            s.Children.Add(TimeKit.Group(TimeKit.Row("Show in Calendar", sw)));
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, h => color = h));
            var extra = new List<GlassButton>();
            switch (l)
            {
                case CalendarLayer.Holidays:
                {
                    var countryRow = TimeKit.Row("Country", Ui.Text(HolidayRules.CountryName(country), 15, Skin.SubText), () => done("country"));
                    var obs = new ToggleSwitch(observances);
                    obs.Toggled += v => observances = v;
                    var rows = new List<UIElement> { countryRow, TimeKit.Row("Observances (not days off)", obs) };
                    var regions = HolidayRules.Regions(country);
                    if (regions.Count > 0)
                    {
                        var name = regions.FirstOrDefault(r => r.Code == region).Name ?? regions[0].Name;
                        rows.Insert(1, TimeKit.Row("Region", Ui.Text(name, 15, Skin.SubText), () => done("region")));
                    }
                    s.Children.Add(Ui.Text("", 4));
                    s.Children.Add(TimeKit.Group(rows.ToArray()));
                    var note = HolidayRules.HasRules(country)
                        ? (country == "IN" ? "Computed on this Mac from each holiday's rule. India's festivals on lunar calendars (Diwali, Holi, Eid…) change every year and aren't included." : "Computed on this Mac from each holiday's rule; works offline.")
                        : (S.OnlineHolidays ? "Downloaded from Nager.Date (free, about 120 countries) and kept for offline use. " : "This country's holidays come from Nager.Date (free, about 120 countries); nothing is downloaded until you click Download. ") + CalendarLayers.HolidayStatus;
                    s.Children.Add(Ui.Text(note, 13, Skin.SubText, wrap: true));
                    if (!HolidayRules.HasRules(country))
                    {
                        var r = new GlassButton(Glyph.Refresh, S.OnlineHolidays ? "Download again" : "Download");
                        r.Click += () => done("refresh");
                        extra.Add(r);
                    }
                    break;
                }
                case CalendarLayer.Tides:
                    s.Children.Add(Ui.Text((CalendarLayers.TideStatus.Length > 0 ? CalendarLayers.TideStatus + "\n\n" : "") +
                        "High and low tides from NOAA's predictions (US coasts, Hawaii, Alaska and territories) for the nearest station within 50 km, kept for offline use. Not for navigation.", 13, Skin.SubText, wrap: true));
                    break;
                case CalendarLayer.WeatherHistory:
                    s.Children.Add(Ui.Text("Average daily highs and lows, rain and records for each month over 1991–2020 (Open-Meteo's historical weather, ERA5), downloaded once for your place. " +
                        "Shown in the Sky & Earth panel and under the month's name. " + CalendarLayers.ClimateStatus, 13, Skin.SubText, wrap: true));
                    break;
                case CalendarLayer.Sun:
                    s.Children.Add(Ui.Text("Sunrise and sunset in the day and week views, with the night shaded. Twilight and day length are in the Sky & Earth panel.", 13, Skin.SubText, wrap: true));
                    break;
                case CalendarLayer.Moon:
                    s.Children.Add(Ui.Text("Small moons on the days of new, first quarter, full and last quarter moons; the exact times in the day and week views.", 13, Skin.SubText, wrap: true));
                    break;
                case CalendarLayer.Planets:
                    s.Children.Add(Ui.Text("Mercury to Saturn: oppositions (best views), greatest elongations of Mercury and Venus, conjunctions with the Sun, and two planets within 3° of each other.", 13, Skin.SubText, wrap: true));
                    break;
            }
            if (SkyEarthLayers.NeedsPlace(l) || l is CalendarLayer.Planets or CalendarLayer.Eclipses)
            {
                var place = CalendarLayers.Place;
                var p = Ui.Text(place is null ? "No place chosen yet." : $"For {place.Name} ({place.Source.ToLowerInvariant()}).", 13, Skin.SubText, wrap: true);
                p.Margin = new Thickness(0, 8, 0, 0);
                s.Children.Add(p);
                var choose = new GlassButton(Glyph.Globe, CalendarLayers.Place is null ? "Choose a place…" : "Change place…");
                choose.Click += () => done("place");
                extra.Add(choose);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done("save");
            s.Children.Add(SheetHost.Buttons(extra.Append(cancel).Append(ok).ToArray()));
            return TimeKit.Sheet(s, 720);
        }, 560);
        if (result is null) return;
        var st = CalendarApp.Settings;
        if (result == "place") { await ChoosePlace(); await EditLayer(l); return; }
        if (result == "country")
        {
            var all = HolidayRules.BuiltIn.ToList();
            const string More = "Other countries… (asks Nager.Date)";
            int i = await TimeKit.PickOne(Sheets, "Holidays for", all.Select(c => c.Name).Append(More).ToList(), all.FindIndex(c => c.Code == country), "These are computed on this Mac and work offline.");
            if (i == all.Count)
            {
                i = -1;
                try
                {
                    all = NagerDate.ParseCountries(await WeatherService.GetTextAsync(NagerDate.CountriesUrl)).Where(c => !HolidayRules.HasRules(c.Code)).OrderBy(c => c.Name).ToList();
                    i = await TimeKit.PickOne(Sheets, "Holidays for", all.Select(c => c.Name).ToList(), all.FindIndex(c => c.Code == country), "Downloaded from Nager.Date the first time a year is shown, then kept for offline use.");
                    if (i >= 0) st.OnlineHolidays = true;
                }
                catch (Exception ex) { Toast("Couldn't reach Nager.Date (offline?)"); Log.Info("Holiday countries: " + ex.Message); }
            }
            if (i >= 0) { st.HolidayCountry = all[i].Code; st.HolidayRegion = null; }
        }
        else if (result == "region")
        {
            var regions = HolidayRules.Regions(country);
            int i = await TimeKit.PickOne(Sheets, "Region", regions.Select(r => r.Name).ToList(), regions.ToList().FindIndex(r => r.Code == region));
            if (i >= 0) st.HolidayRegion = regions[i].Code;
        }
        if (l == CalendarLayer.Holidays) st.HolidayObservances = observances;
        CalendarLayers.Set(l, on, color);
        if (result == "refresh") { st.OnlineHolidays = true; CalendarApp.SaveSettings(); Toast("Downloading holidays…"); await CalendarLayers.RefreshHolidays(_date.Year); Toast(CalendarLayers.HolidayStatus); }
        if (result is "country" or "region") await EditLayer(l);
    }

    // ───────── the Sky & Earth panel ─────────

    async Task ShowSkySheet(DateTime day)
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SkyPanel(day, Skin.Text, Skin.SubText, sheet: true));
            var close = new GlassButton(null, "Close", accent: true);
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return TimeKit.Sheet(s, 760);
        }, 560);
    }

    /// <summary>The day the Sky &amp; Earth button opens: the day shown, else today when it's on screen, else the first day shown.</summary>
    DateTime SkyDay() => _view switch
    {
        0 => _date,
        1 => DateTime.Today >= TimeKit.WeekStart(_date) && DateTime.Today < TimeKit.WeekStart(_date).AddDays(7) ? DateTime.Today : TimeKit.WeekStart(_date),
        2 => DateTime.Today.Year == _date.Year && DateTime.Today.Month == _date.Month ? DateTime.Today : new DateTime(_date.Year, _date.Month, 1),
        _ => DateTime.Today.Year == _date.Year ? DateTime.Today : new DateTime(_date.Year, 1, 1),
    };

    void ToggleSky()
    {
        if (_view == 0 && _host.Bounds.Width >= SkyDockWidth)
        {
            S.SkyPanel = !S.SkyPanel;
            CalendarApp.SaveSettings();
            Rebuild();
        }
        else _ = ShowSkySheet(SkyDay());
    }

    const double SkyDockWidth = 1000;

    /// <summary>Everything about the sky and the Earth for a day at the place (Almanac's engine).</summary>
    FrameworkElement SkyPanel(DateTime day, Brush fg, Brush sub, bool sheet)
    {
        var s = new StackPanel();
        var date = DateOnly.FromDateTime(day);
        var place = CalendarLayers.Place;
        var ci = CultureInfo.CurrentCulture;

        TextBlock H(string text)
        {
            var t = Ui.Text(text.ToUpper(ci), 12, sub, FontWeights.SemiBold);
            t.Margin = new Thickness(0, 16, 0, 6);
            return t;
        }
        FrameworkElement Line(string label, string value)
        {
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var v = Ui.Text(value, 14, fg, FontWeights.SemiBold);
            DockPanel.SetDock(v, Dock.Right);
            d.Children.Add(v);
            d.Children.Add(Ui.Text(label, 14, sub));
            return d;
        }
        TextBlock Note(string text) { var t = Ui.Text(text, 13, sub, wrap: true); t.Margin = new Thickness(0, 2, 0, 2); return t; }

        var title = Ui.Text("Sky & Earth", sheet ? 24 : 20, fg, FontWeights.Bold);
        s.Children.Add(title);
        s.Children.Add(Note(day.ToString("dddd d MMMM yyyy", ci) + (place is null ? "" : " · " + place.Name)));
        if (place is null)
        {
            s.Children.Add(Note("Choose a place for sunrise and sunset, twilight, the planets, tides and climate. Moon phases, eclipses, meteor showers and seasons work anywhere."));
            var choose = new GlassButton(Glyph.Globe, "Choose a place…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            choose.Click += () => _ = ChoosePlace();
            s.Children.Add(choose);
        }
        else if (LocalDay.FarFromZone(place.Point.Longitude, Tz, DateTime.UtcNow))
            s.Children.Add(Note("Times are in this Mac's time zone (" + LocalDay.OffsetLabel(Tz, DateTime.UtcNow) + ")."));

        // The Sun.
        if (place is not null)
        {
            var sd = SunTimes.Day(date, place.Point, Tz);
            var yesterday = SunTimes.Day(date.AddDays(-1), place.Point, Tz);
            s.Children.Add(H("Sun"));
            if (sd.PolarDay) s.Children.Add(Note("The Sun doesn't set today (midnight sun)."));
            else if (sd.PolarNight) s.Children.Add(Note("The Sun doesn't rise today (polar night)."));
            s.Children.Add(Line("Sunrise", Tm(sd.Sunrise)));
            s.Children.Add(Line("Sunset", Tm(sd.Sunset)));
            var diff = sd.DayLength - yesterday.DayLength;
            s.Children.Add(Line("Day length", Len(sd.DayLength) + $" ({(diff >= TimeSpan.Zero ? "+" : "−")}{Math.Abs(diff.TotalMinutes):0.0} min)"));
            if (sd.SolarNoon is { } noon) s.Children.Add(Line("Solar noon", $"{Tm(noon)} · {sd.NoonAltitude:0}° up"));
            s.Children.Add(Line("Civil twilight", $"{Tm(sd.CivilDawn)} – {Tm(sd.CivilDusk)}"));
            s.Children.Add(Line("Nautical twilight", $"{Tm(sd.NauticalDawn)} – {Tm(sd.NauticalDusk)}"));
            s.Children.Add(Line("Astronomical twilight", $"{Tm(sd.AstronomicalDawn)} – {Tm(sd.AstronomicalDusk)}"));
            if (sd.GoldenHourMorningEnd is not null || sd.GoldenHourEveningStart is not null)
                s.Children.Add(Line("Golden hours", $"until {Tm(sd.GoldenHourMorningEnd)} · from {Tm(sd.GoldenHourEveningStart)}"));
            if (sd.AstronomicalDusk is null && !sd.PolarNight) s.Children.Add(Note("It doesn't get fully dark tonight (no astronomical night)."));
        }

        // The Moon.
        {
            var (start, end) = LocalDay.Range(date, Tz);
            var noonUtc = start + (end - start) / 2;
            var m = MoonInfo.At(noonUtc, place?.Point);
            var (phase, illum, exact, waxing) = MoonInfo.ForDay(date, Tz);
            s.Children.Add(H("Moon"));
            var row = new DockPanel();
            var disc = new MoonDisc(52) { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            bool south = place?.Point.Latitude < 0;
            disc.Set(illum, MoonShape.CalendarAngle(waxing, south), south ? 180 : 0, detail: true);
            DockPanel.SetDock(disc, Dock.Left);
            row.Children.Add(disc);
            var info = new StackPanel();
            info.Children.Add(Ui.Text(MoonInfo.Name(phase) + (exact is { } x ? " at " + Tm(x) : ""), 16, fg, FontWeights.SemiBold));
            info.Children.Add(Note($"{illum * 100:0}% lit · {m.AgeDays:0.0} days old · {m.DistanceKm:N0} km"));
            if (place is not null)
            {
                var md = MoonInfo.Day(date, place.Point, Tz);
                info.Children.Add(Note($"Rises {Tm(md.Moonrise)} · sets {Tm(md.Moonset)}" + (md.Transit is { } tr ? $" · highest {Tm(tr)}" : "")));
            }
            row.Children.Add(info);
            s.Children.Add(row);
            var from = start;
            var nextNew = MoonInfo.Next(MoonPhase.NewMoon, from);
            var nextFull = MoonInfo.Next(MoonPhase.FullMoon, from);
            s.Children.Add(Line("Next new moon", LocalDay.ToLocal(nextNew, Tz).ToString("ddd d MMM", ci) + " " + Tm(nextNew)));
            s.Children.Add(Line("Next full moon", LocalDay.ToLocal(nextFull, Tz).ToString("ddd d MMM", ci) + " " + Tm(nextFull)));
        }

        // The planets tonight.
        if (place is not null)
        {
            s.Children.Add(H("Planets tonight"));
            var night = Planets.Night(date, place.Point, Tz);
            var seen = night.Where(n => n.Visible).ToList();
            foreach (var n in seen)
            {
                var d = Planets.Detail(n.Planet, n.BestUtc ?? LocalDay.Range(date, Tz).StartUtc.AddHours(22));
                s.Children.Add(Line(Planets.Name(n.Planet), $"{n.When} · best {Tm(n.BestUtc)}, {n.BestAltitude:0}° {Planets.Compass(n.BestAzimuth)}"));
                s.Children.Add(Note($"Magnitude {d.Magnitude:0.0} · {d.Elongation:0}° from the Sun · rises {Tm(n.RiseUtc)}, sets {Tm(n.SetUtc)}"));
            }
            var hidden = night.Where(n => !n.Visible).Select(n => Planets.Name(n.Planet)).ToList();
            if (seen.Count == 0) s.Children.Add(Note("No bright planets in a dark sky tonight."));
            if (hidden.Count > 0) s.Children.Add(Note("Not visible tonight: " + string.Join(", ", hidden) + "."));
            var when = new GlassButton(null, "When can I see…?") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            when.Click += () => _ = PlanetOutlook(date, place);
            s.Children.Add(when);
        }

        // Coming up: eclipses and meteor showers.
        {
            s.Children.Add(H("Coming up"));
            var startUtc = LocalDay.StartOf(date, Tz);
            foreach (var e in Eclipses.Between(startUtc, startUtc.AddYears(3)).Take(3))
            {
                string vis = "";
                if (place is not null)
                {
                    if (e.Kind == EclipseKind.Lunar) vis = Eclipses.LunarVisibility(e, place.Point).Visible switch { Eclipses.Visibility.Yes => "visible", Eclipses.Visibility.Partly => "partly visible", _ => "not visible here" };
                    else { var ls = Eclipses.SolarFromPlace(e, place.Point); vis = ls.Visible ? $"{ls.Obscuration * 100:0}% covered here" : "not visible here"; }
                }
                s.Children.Add(Line(e.TypeName, LocalDay.ToLocal(e.GreatestUtc, Tz).ToString("d MMM yyyy", ci)));
                if (vis.Length > 0) s.Children.Add(Note(char.ToUpper(vis[0]) + vis[1..]));
            }
            foreach (var (shower, peak, light) in MeteorShowers.Upcoming(date, Tz).Take(2))
                s.Children.Add(Line($"{shower.Name} (up to {shower.Zhr}/h)", peak.ToString("ddd d MMM", ci) + $" · moon {light * 100:0}%"));
        }

        // Seasons.
        {
            s.Children.Add(H("Seasons " + date.Year.ToString(ci)));
            bool south = place?.Point.Latitude < 0;
            foreach (var ev in Enum.GetValues<SeasonEvent>())
            {
                var t = Seasons.Time(date.Year, ev);
                s.Children.Add(Line(Seasons.Name(ev, south), LocalDay.ToLocal(t, Tz).ToString("ddd d MMM", ci) + " " + Tm(t)));
            }
        }

        // Tides.
        if (CalendarLayers.IsOn(CalendarLayer.Tides) && place is not null)
        {
            s.Children.Add(H("Tides"));
            var tides = CalendarLayers.TidesOn(day);
            foreach (var t in tides) s.Children.Add(Line(t.High ? "High tide" : "Low tide", $"{Tm(t.Utc)} · {t.HeightM:0.00} m"));
            s.Children.Add(Note(tides.Count == 0 && CalendarLayers.TideStatus.Length == 0 ? "Getting the tides…" : CalendarLayers.TideStatus));
            if (tides.Count == 0) _ = CalendarLayers.EnsureOnline(day.Date, day.Date.AddDays(1));
        }

        // Climate normals.
        if (place is not null)
        {
            s.Children.Add(H("Normal for " + day.ToString("MMMM", ci)));
            if (CalendarLayers.Climate(place.Point)?.For(day.Month) is { } n)
            {
                s.Children.Add(Line("Average high / low", $"{CalendarLayers.Temp(n.HighC)} / {CalendarLayers.Temp(n.LowC)}"));
                s.Children.Add(Line("Rain", $"{CalendarLayers.Rain(n.PrecipMm)} · {n.WetDays:0} wet days"));
                s.Children.Add(Line("Records", $"{CalendarLayers.Temp(n.RecordHighC)} / {CalendarLayers.Temp(n.RecordLowC)}"));
                var c = CalendarLayers.Climate(place.Point)!;
                s.Children.Add(Note($"{c.FromYear}–{c.ToYear} averages · Open-Meteo historical weather (ERA5)"));
            }
            else if (CalendarLayers.IsOn(CalendarLayer.WeatherHistory))
            {
                s.Children.Add(Note(CalendarLayers.ClimateStatus.Length > 0 ? CalendarLayers.ClimateStatus : "Downloading the averages…"));
                _ = LoadClimateThenRedraw(place);
            }
            else s.Children.Add(Note("Turn on the Weather history layer (Calendars) to download your place's averages."));
        }

        // Zambretti (today only: it's a forecast for the next 12 hours).
        if (day.Date == DateTime.Today)
        {
            s.Children.Add(H("Barometer forecast"));
            var holder = new StackPanel();
            s.Children.Add(holder);
            void Get() { holder.Children.Clear(); holder.Children.Add(Note("Reading the pressure…")); _ = FillZambretti(holder, place, fg, sub); }
            if (S.OnlinePressure || place is null) Get();
            else
            {
                holder.Children.Add(Note("Macs have no barometer. Open-Meteo knows the air pressure where you are; it's asked only if you want this."));
                var get = new GlassButton(Glyph.Globe, "Use Open-Meteo") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                get.Click += () => { S.OnlinePressure = true; CalendarApp.SaveSettings(); Get(); };
                holder.Children.Add(get);
            }
        }

        var credit = Note("Computed on this Mac with Arctolite Almanac's engine (Meeus' Astronomical Algorithms).");
        credit.Margin = new Thickness(0, 16, 0, 0);
        credit.FontSize = Skin.Fs(11);
        s.Children.Add(credit);
        return s;
    }

    /// <summary>The place for sunrise, planets, tides and climate: searched by name (Open-Meteo), or roughly from the connection.</summary>
    async Task ChoosePlace()
    {
        var now = CalendarLayers.Place;
        var picked = await Sheets.Show<(string Name, double Lat, double Lon)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Place", now is null ? "Search for a town or city." : $"Now: {now.Name} · {now.Source}"));
            var box = new GlassTextBox("City or town", "", 17);
            s.Children.Add(box);
            var status = Ui.Text("", 14, Skin.SubText, wrap: true);
            status.Margin = new Thickness(4, 8, 0, 4);
            s.Children.Add(status);
            var results = new StackPanel();
            s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            int search = 0;
            async void Find()
            {
                int mine = ++search;
                var text = box.Text.Trim();
                results.Children.Clear();
                if (text.Length < 2) { status.Text = ""; return; }
                status.Text = "Searching…";
                try
                {
                    var found = await WeatherService.SearchCity(text);
                    if (mine != search) return;
                    status.Text = found.Count == 0 ? "No places found." : "";
                    foreach (var p in found)
                    {
                        var b = new GlassButton(Glyph.Globe, p.Detail.Length > 0 ? $"{p.Name}, {p.Detail}" : p.Name) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                        b.Click += () => done((p.Name, p.Lat, p.Lon));
                        results.Children.Add(b);
                    }
                }
                catch (Exception ex) { if (mine == search) status.Text = "Couldn't search: " + ex.Message; }
            }
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            debounce.Tick += (_, _) => { debounce.Stop(); Find(); };
            box.Box.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { debounce.Stop(); Find(); } };
            box.Unloaded += (_, _) => debounce.Stop();
            var here = new GlassButton(Glyph.Globe, "Find Me from My Connection");
            here.Click += async () =>
            {
                status.Text = "Looking up the town your connection is in…";
                try { var (name, lat, lon) = await WeatherService.CurrentLocationAsync(); done((name.Length > 0 ? name : "My Location", lat, lon)); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(here, cancel));
            box.Loaded += (_, _) => box.Box.Focus();
            return s;
        }, 560);
        if (picked is not { } at) return;
        S.PlaceName = at.Name; S.Latitude = at.Lat; S.Longitude = at.Lon;
        CalendarApp.SaveSettings();
        CalendarLayers.Invalidate();
        _climateRequested = false;
        CalendarApp.NotifyChanged();
    }

    bool _climateRequested;
    async Task LoadClimateThenRedraw(AlmanacPlace place)
    {
        if (_climateRequested) return;
        _climateRequested = true;
        if (await CalendarLayers.LoadClimate(place) is not null) CalendarApp.NotifyChanged();
    }

    async Task FillZambretti(StackPanel holder, AlmanacPlace? place, Brush fg, Brush sub)
    {
        var (r, note) = await Pressure.ForecastAsync(place);
        holder.Children.Clear();
        if (r is null)
        {
            holder.Children.Add(Ui.Text(note, 13, sub, wrap: true));
            return;
        }
        var f = r.Forecast;
        holder.Children.Add(Ui.Text($"{f.Text}" + (f.Exceptional ? " (exceptional pressure)" : ""), 16, fg, FontWeights.SemiBold, wrap: true));
        string trend = r.HaveTrend ? f.Trend switch { PressureTrend.Rising => $"rising {r.Change:+0.0} hPa in 3 h", PressureTrend.Falling => $"falling {r.Change:0.0} hPa in 3 h", _ => "steady" } : "trend not known yet";
        holder.Children.Add(Ui.Text($"Zambretti {f.Letter} · {f.SeaLevelHpa:0} hPa, {trend}", 13, sub, wrap: true));
        holder.Children.Add(Ui.Text(r.Source, 12, sub, wrap: true));
    }

    /// <summary>"When can I see Mars?": each planet's visibility windows over the next year.</summary>
    async Task PlanetOutlook(DateOnly from, AlmanacPlace place)
    {
        var ci = CultureInfo.CurrentCulture;
        var rows = await Task.Run(() => Enum.GetValues<Planet>().Select(p => (p, Planets.Windows(p, from, 365, place.Point, Tz))).ToList());
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("When can I see…", $"The planets from {place.Name} over the next year (in a dark sky, 5° or more above the horizon)."));
            foreach (var (p, windows) in rows)
            {
                s.Children.Add(TimeKit.Caption(Planets.Name(p)));
                var lines = windows.Count == 0 ? new UIElement[] { TimeKit.Row("Not well placed this year", null) }
                    : windows.Select(w => (UIElement)TimeKit.Row($"{w.From.ToString("d MMM", ci)} – {w.To.ToString("d MMM yyyy", ci)}",
                        Ui.Text($"{w.When} · mag {w.BrightestMagnitude:0.0}", 14, Skin.SubText))).ToArray();
                s.Children.Add(TimeKit.Group(lines));
            }
            var close = new GlassButton(null, "Close", accent: true);
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return TimeKit.Sheet(s, 760);
        }, 600);
    }
}
