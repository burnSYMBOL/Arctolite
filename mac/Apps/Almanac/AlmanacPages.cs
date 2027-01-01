using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

public sealed partial class AlmanacWindow
{
    // ───────── Today ─────────

    FrameworkElement TodayPage(AlmanacPlace place)
    {
        var today = Today;
        // Another day: the same time of day on that date, so the moon picture moves on by whole days.
        var utc = _day == today ? DateTime.UtcNow : LocalDay.StartOf(_day, Tz) + Now.TimeOfDay;
        var card = AlmanacToday.Card(utc, place.Point, Tz);
        var m = card.Moon;
        var root = new StackPanel { MaxWidth = 1000 };
        root.Children.Add(Stepper(_day.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture), _day == today ? "Today" : DayDistance(_day, today),
            () => Step(-1), () => Step(1), _day == today ? null : () => { _day = today; ShowTab(0); }));

        // The Moon, big, as it looks from here.
        var hero = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        var disc = new MoonDisc(230) { Margin = new Thickness(6, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center };
        disc.Set(m.Illumination, m.ScreenAngle(place.Point.Latitude), m.NorthAngle(place.Point.Latitude));
        AutomationProperties.SetName(disc, $"{m.PhaseName}, {m.Illumination * 100:0}% lit");
        hero.Children.Add(disc);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Text(m.PhaseName, 38, weight: FontWeights.Bold);
        name.FontFamily = Skin.DisplayFont;
        info.Children.Add(name);
        info.Children.Add(Text($"{m.Illumination * 100:0}% illuminated · {m.AgeDays:0.0} days old", 18, sub: true));
        var riseSet = Text($"Moonrise {T(card.MoonDay.Moonrise)} · Moonset {T(card.MoonDay.Moonset)}", 17);
        riseSet.Margin = new Thickness(0, 14, 0, 2);
        info.Children.Add(riseSet);
        info.Children.Add(Text($"{Km(m.DistanceKm)} away · {card.DistanceNote}", 15, sub: true, wrap: true));
        var where = m.Altitude > 0
            ? $"Up now: {m.Altitude:0}° above the {Compass(m.Azimuth)} horizon"
            : "Below the horizon now";
        if (_day == today) { var w = Text(where, 15, sub: true); w.Margin = new Thickness(0, 4, 0, 0); info.Children.Add(w); }
        Grid.SetColumn(info, 1);
        hero.Children.Add(info);
        hero.SizeChanged += (_, e) =>
        {
            // Narrow window: the Moon above the words.
            bool narrow = e.NewSize.Width < 620;
            Grid.SetColumn(info, narrow ? 0 : 1);
            Grid.SetRow(info, narrow ? 1 : 0);
            if (narrow && hero.RowDefinitions.Count == 0) { hero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); hero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); }
            Grid.SetColumnSpan(info, narrow ? 2 : 1);
            Grid.SetColumnSpan(disc, narrow ? 2 : 1);
            disc.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            info.Margin = narrow ? new Thickness(0, 18, 0, 0) : new Thickness(0);
        };
        root.Children.Add(hero);

        // Next phases (in time order) and the Moon's distance.
        var phases = new StackPanel();
        foreach (var (label, t) in new[] { ("New Moon", card.NextNewMoon), ("First Quarter", card.NextFirstQuarter), ("Full Moon", card.NextFullMoon), ("Last Quarter", card.NextLastQuarter) }.OrderBy(x => x.Item2))
            phases.Children.Add(Line(label, $"{D(t)}, {T(t)}"));
        phases.Children.Add(Rule());
        phases.Children.Add(Line("Perigee (closest)", $"{D(card.NextPerigee.Utc)} · {Km(card.NextPerigee.DistanceKm)}"));
        phases.Children.Add(Line("Apogee (farthest)", $"{D(card.NextApogee.Utc)} · {Km(card.NextApogee.DistanceKm)}"));

        var sd = card.SunDay;
        var sun = new StackPanel();
        if (sd.PolarDay) sun.Children.Add(Text("The Sun doesn't set today (midnight sun).", 15, wrap: true));
        else if (sd.PolarNight) sun.Children.Add(Text("The Sun doesn't rise today (polar night).", 15, wrap: true));
        string? Where(DateTime? at, string what) { if (at is not { } u) return null; var q = Ephemeris.Sun(u); double az = AstroMath.Horizontal(q.Ra, q.Dec, u, place.Point.Latitude, place.Point.Longitude).Az; return $"{what} in the {Compass(az)} ({az:0}°)"; }
        sun.Children.Add(Line("Sunrise", T(sd.Sunrise), Where(sd.Sunrise, "Comes up")));
        sun.Children.Add(Line("Sunset", T(sd.Sunset), Where(sd.Sunset, "Goes down")));
        var yesterday = SunTimes.Day(_day.AddDays(-1), place.Point, Tz).DayLength;
        var diff = sd.DayLength - yesterday;
        sun.Children.Add(Line("Day length", Span(sd.DayLength), Math.Abs(diff.TotalSeconds) < 30 ? "About the same as yesterday" : $"{(diff > TimeSpan.Zero ? "+" : "−")}{(int)Math.Abs(diff.TotalMinutes)} min {Math.Abs(diff.Seconds)} s on yesterday"));
        if (sd.SolarNoon is { } noon) sun.Children.Add(Line("Solar noon", T(noon), $"The Sun {sd.NoonAltitude:0}° up"));

        var tw = new StackPanel();
        tw.Children.Add(Line("Astronomical dawn", T(sd.AstronomicalDawn), "Sky fully dark until here (−18°)"));
        tw.Children.Add(Line("Nautical dawn", T(sd.NauticalDawn), "The horizon shows (−12°)"));
        tw.Children.Add(Line("Civil dawn", T(sd.CivilDawn), "Light enough to be outside (−6°)"));
        tw.Children.Add(Line("Golden hour ends", T(sd.GoldenHourMorningEnd), "Warm, low light until the Sun is 6° up"));
        tw.Children.Add(Rule());
        tw.Children.Add(Line("Golden hour begins", T(sd.GoldenHourEveningStart)));
        tw.Children.Add(Line("Civil dusk", T(sd.CivilDusk)));
        tw.Children.Add(Line("Nautical dusk", T(sd.NauticalDusk)));
        tw.Children.Add(Line("Astronomical dusk", T(sd.AstronomicalDusk)));

        var tonight = new Grid();
        var day = _day;
        Later(tonight, () => Planets.Night(day, place.Point, Tz), PlanetList);
        var eclipse = new Grid();
        Later(eclipse, () => NextEclipses(place, DateTime.UtcNow, 2), list =>
        {
            var s = new StackPanel();
            foreach (var x in list) s.Children.Add(EclipseSummary(x));
            var all = new GlassButton(null, "All eclipses") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            all.Click += () => ShowTab(2);
            s.Children.Add(all);
            return s;
        });

        root.Children.Add(Columns(
            Section("Moon phases", phases, ""),
            Section("Sun", sun, ""),
            Section("Twilight", tw, ""),
            Section("Planets tonight", tonight, ""),
            Section("Next eclipses", eclipse, "")));
        var note = Text($"Times for {place.Name} ({place.Point.Latitude:0.00}°, {place.Point.Longitude:0.00}°) {(S.Zone is null ? "in this Mac's time zone" : "on the clock there")}. Computed with Meeus' algorithms: rise and set times are good to about a minute.", 12, sub: true, wrap: true);
        note.Margin = new Thickness(4, 4, 4, 0);
        root.Children.Add(note);
        return Scroller(root);
    }

    static string Range(DateOnly a, DateOnly b) => a.ToString("d MMM", CultureInfo.CurrentCulture) + " – " + b.ToString("d MMM", CultureInfo.CurrentCulture);

    static string DayDistance(DateOnly day, DateOnly today)
    {
        int n = day.DayNumber - today.DayNumber;
        return n switch { 1 => "Tomorrow", -1 => "Yesterday", > 0 => $"In {n} days", _ => $"{-n} days ago" };
    }

    static string Compass(double az) => Planets.Compass(az) switch
    {
        "N" => "north", "NE" => "north-east", "E" => "east", "SE" => "south-east", "S" => "south", "SW" => "south-west", "W" => "west", _ => "north-west",
    };

    UIElement Rule() => new Border { Height = 1, Background = P.Line, Margin = new Thickness(0, 8, 0, 8) };

    UIElement PlanetList(List<Planets.Tonight> list)
    {
        var s = new StackPanel();
        var seen = list.Where(p => p.Visible).ToList();
        if (seen.Count == 0) s.Children.Add(Text("None of the bright planets is well placed tonight.", 15, sub: true, wrap: true));
        foreach (var p in seen)
        {
            var detail = p.BestUtc is { } b ? $"Best {T(b)}, {p.BestAltitude:0}° up in the {Compass(p.BestAzimuth)}" : "";
            var times = new List<string>();
            if (p.RiseUtc is { } r) times.Add("rises " + T(r));
            if (p.SetUtc is { } st) times.Add("sets " + T(st));
            s.Children.Add(Line(Planets.Name(p.Planet) + " · " + p.When, "", detail + (times.Count > 0 ? " · " + string.Join(", ", times) : "")));
        }
        var hidden = list.Where(p => !p.Visible).Select(p => Planets.Name(p.Planet)).ToList();
        if (hidden.Count > 0 && seen.Count > 0)
        {
            var h = Text("Not visible: " + string.Join(", ", hidden), 13, sub: true, wrap: true);
            h.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(h);
        }
        return s;
    }

    // ───────── Calendar ─────────

    FrameworkElement CalendarPage(AlmanacPlace place)
    {
        var root = new StackPanel { MaxWidth = 900 };
        var thisMonth = new DateOnly(Today.Year, Today.Month, 1);
        root.Children.Add(Stepper(_month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), null, () => Step(-1), () => Step(1),
            _month == thisMonth ? null : () => { _month = thisMonth; ShowTab(1); }));
        bool south = place.Point.Latitude < 0;
        var first = TimeKit.FirstDay;
        var head = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 6) };
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)(((int)first + i) % 7);
            var t = Text(CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(dow), 13, sub: true, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            head.Children.Add(t);
        }
        root.Children.Add(head);
        var grid = new UniformGrid { Columns = 7 };
        int lead = ((int)_month.DayOfWeek - (int)first + 7) % 7;
        int days = DateTime.DaysInMonth(_month.Year, _month.Month);
        var today = Today;
        for (int i = 0; i < lead; i++) grid.Children.Add(new Border());
        for (int d = 1; d <= days; d++)
        {
            var date = new DateOnly(_month.Year, _month.Month, d);
            var (phase, illum, exact, waxing) = MoonInfo.ForDay(date, Tz);
            var cell = new Grid { Height = 96 };
            var num = Text(d.ToString(CultureInfo.CurrentCulture), 14, weight: date == today ? FontWeights.Bold : FontWeights.Normal);
            num.Margin = new Thickness(8, 6, 0, 0);
            num.VerticalAlignment = VerticalAlignment.Top;
            if (date == today) num.Foreground = GoldBrush;
            cell.Children.Add(num);
            var disc = new MoonDisc(40) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            disc.Set(illum, MoonShape.CalendarAngle(waxing, south), south ? 180 : 0, detail: false);
            cell.Children.Add(disc);
            if (exact is { } ex)
            {
                var label = Text(phase switch { MoonPhase.NewMoon => "New", MoonPhase.FullMoon => "Full", MoonPhase.FirstQuarter => "1st Qtr", _ => "Last Qtr" } + " " + T(ex), 11, weight: FontWeights.SemiBold);
                label.Foreground = GoldBrush;
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.VerticalAlignment = VerticalAlignment.Bottom;
                label.Margin = new Thickness(0, 0, 0, 4);
                cell.Children.Add(label);
            }
            var border = new Border
            {
                Child = cell, CornerRadius = new CornerRadius(14), Margin = new Thickness(3),
                Background = date == _day ? P.CardHover : P.Card,
                BorderBrush = date == today ? GoldBrush : null, BorderThickness = new Thickness(date == today ? 1.5 : 0),
            };
            AutomationProperties.SetName(border, $"{date.ToString("D", CultureInfo.CurrentCulture)}: {MoonInfo.Name(phase)}, {illum * 100:0}% lit");
            var day = date;
            Kit.Pressable(border, () => { _day = day; ShowTab(0); }, pressed: P.CardHover);
            grid.Children.Add(border);
        }
        root.Children.Add(grid);

        // The month's phases and its full moon names.
        var (start, _) = LocalDay.Range(_month, Tz);
        var (end, _) = LocalDay.Range(_month.AddMonths(1), Tz);
        var list = new StackPanel();
        foreach (var (phase, t) in MoonInfo.PrincipalBetween(start, end))
            list.Children.Add(Line(MoonInfo.Name(phase), $"{D(t, "dddd d MMMM")}, {T(t)}"));
        foreach (var f in MoonInfo.FullMoons(start, end, Tz))
        {
            var tags = new List<string>();
            if (f.TraditionalName is { } n) tags.Add(n);
            if (f.BlueMoon is { } b) tags.Add(b);
            if (f.Supermoon) tags.Add("Supermoon");
            if (f.Micromoon) tags.Add("Micromoon");
            if (tags.Count > 0) list.Children.Add(Line("Full moon " + D(f.Utc, "d MMM"), string.Join(" · ", tags), $"{Km(f.DistanceKm)} away"));
        }
        var sec = Section("This month", list, "");
        sec.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(sec);
        var hint = Text("Click a day to see it on Today. Use ← → for other months.", 12, sub: true);
        hint.Margin = new Thickness(4, 10, 0, 0);
        root.Children.Add(hint);
        return Scroller(root);
    }

    // ───────── Eclipses ─────────

    /// <summary>An eclipse with what it looks like from the place.</summary>
    sealed record Seen(Eclipse E, Eclipses.Visibility Visible, string Detail, string? Duration);

    List<Seen> NextEclipses(AlmanacPlace place, DateTime fromUtc, int count, int years = 20)
    {
        var list = new List<Seen>();
        foreach (var e in Eclipses.Between(fromUtc.AddHours(-6), fromUtc.AddYears(years)))
        {
            list.Add(Describe(e, place));
            if (list.Count >= count) break;
        }
        return list;
    }

    Seen Describe(Eclipse e, AlmanacPlace place)
    {
        string? Dur(TimeSpan half) => half > TimeSpan.Zero ? (half.TotalMinutes * 2 >= 60 ? $"{(int)(half.TotalMinutes * 2 / 60)} h {(int)(half.TotalMinutes * 2 % 60)} min" : $"{half.TotalMinutes * 2:0} min") : null;
        if (e.Kind == EclipseKind.Lunar)
        {
            var (v, alt) = Eclipses.LunarVisibility(e, place.Point);
            string detail = v switch
            {
                Eclipses.Visibility.Yes => $"Visible from {place.Name}: the Moon is {alt:0}° up at greatest eclipse",
                Eclipses.Visibility.Partly => $"Partly visible from {place.Name}: the Moon rises or sets during the eclipse",
                _ => $"Not visible from {place.Name}: the Moon is below the horizon",
            };
            string? dur = e.Type switch
            {
                EclipseType.Total => $"Totality {Dur(e.TotalSemiDuration)} · in the shadow {Dur(e.PartialSemiDuration)}",
                EclipseType.Partial => $"Partial phase {Dur(e.PartialSemiDuration)} · {e.Magnitude * 100:0}% of the Moon in the shadow",
                _ => $"Penumbral only (a subtle shading) · {Dur(e.PenumbralSemiDuration)}",
            };
            return new Seen(e, v, detail, dur);
        }
        var local = Eclipses.SolarFromPlace(e, place.Point);
        if (!local.Visible) return new Seen(e, Eclipses.Visibility.No, $"Not visible from {place.Name}", e.Nasa is { Duration: { Length: > 1 } d } ? "Central for up to " + d : null);
        string what = local.Central && local.Obscuration >= 0.999 ? "total" : local.Central ? "annular" : "partial";
        var at = local.MaxUtc is { } mx ? TimeKit.Time(LocalDay.ToLocal(mx, Tz)) : "";
        var detail2 = $"From {place.Name}: {what}, {local.Obscuration * 100:0}% of the Sun covered at {at} (the Sun {local.SunAltitudeAtMax:0}° up)";
        if (local.StartUtc is { } s0 && local.EndUtc is { } e0)
            detail2 += $" · from {TimeKit.Time(LocalDay.ToLocal(s0, Tz))} to {TimeKit.Time(LocalDay.ToLocal(e0, Tz))}";
        return new Seen(e, local.Obscuration > 0.5 ? Eclipses.Visibility.Yes : Eclipses.Visibility.Partly, detail2, e.Nasa is { Duration: { Length: > 1 } d2 } ? "Central for up to " + d2 : null);
    }

    FrameworkElement EclipsesPage(AlmanacPlace place)
    {
        var root = new StackPanel { MaxWidth = 900 };
        var seg = Kit.Segmented(P, new[] { "All", "Solar", "Lunar", "Visible here" }, Math.Clamp(S.EclipseFilter, 0, 3), i => { S.EclipseFilter = i; AlmanacApp.Save(); ShowTab(2); });
        seg.MaxWidth = 520;
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        seg.Margin = new Thickness(0, 0, 0, 16);
        root.Children.Add(seg);
        var host = new Grid();
        root.Children.Add(host);
        int filter = S.EclipseFilter;
        Later(host, () => NextEclipses(place, DateTime.UtcNow, 500, 20), list =>
        {
            var s = new StackPanel();
            var shown = list.Where(x => filter switch
            {
                1 => x.E.Kind == EclipseKind.Solar,
                2 => x.E.Kind == EclipseKind.Lunar,
                3 => x.Visible != Eclipses.Visibility.No,
                _ => true,
            }).ToList();
            if (shown.Count == 0) s.Children.Add(Text("No eclipses to show in the next 20 years with this filter.", 15, sub: true));
            int year = 0;
            foreach (var x in shown)
            {
                int y = LocalDay.ToLocal(x.E.GreatestUtc, Tz).Year;
                if (y != year)
                {
                    year = y;
                    var h = Text(y.ToString(CultureInfo.CurrentCulture), 22, weight: FontWeights.Bold);
                    h.Margin = new Thickness(4, s.Children.Count == 0 ? 0 : 14, 0, 8);
                    s.Children.Add(h);
                }
                s.Children.Add(EclipseCard(x));
            }
            var credit = Text("Times and types are computed with Meeus' method (checked against NASA's catalogue: every eclipse 2021–2050 matches, within about a minute). Regions and paths: NASA eclipse predictions by Fred Espenak, NASA GSFC. Never look at the Sun without proper eclipse glasses.", 12, sub: true, wrap: true);
            credit.Margin = new Thickness(4, 12, 4, 0);
            s.Children.Add(credit);
            return s;
        });
        return Scroller(root);
    }

    FrameworkElement EclipseSummary(Seen x)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        s.Children.Add(Text($"{x.E.TypeName} · {D(x.E.GreatestUtc, "d MMM yyyy")}", 16, weight: FontWeights.SemiBold));
        s.Children.Add(Text(x.Detail, 13, sub: true, wrap: true));
        return s;
    }

    Border EclipseCard(Seen x)
    {
        var e = x.E;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(EclipseIcon(e));
        var s = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        s.Children.Add(Text(e.TypeName, 19, weight: FontWeights.SemiBold));
        var local = LocalDay.ToLocal(e.GreatestUtc, Tz);
        int days = (DateOnly.FromDateTime(local).DayNumber - Today.DayNumber);
        s.Children.Add(Text($"{local.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture)} · greatest at {TimeKit.Time(local)}" + (days > 0 ? $" · in {days:N0} day{(days == 1 ? "" : "s")}" : days == 0 ? " · today" : ""), 14, sub: true, wrap: true));
        var vis = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var dot = new Border
        {
            Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 6, 8, 0), VerticalAlignment = VerticalAlignment.Top,
            Background = x.Visible switch { Eclipses.Visibility.Yes => TimeKit.Green, Eclipses.Visibility.Partly => TimeKit.Orange, _ => P.SubText },
        };
        vis.Children.Add(dot);
        var vt = Text(x.Detail, 15, wrap: true);
        vt.MaxWidth = 640;
        vis.Children.Add(vt);
        s.Children.Add(vis);
        if (x.Duration is { } d) { var dt = Text(d, 14, sub: true, wrap: true); dt.Margin = new Thickness(18, 4, 0, 0); s.Children.Add(dt); }
        if (e.Nasa is { } n)
        {
            var where = Text("Seen from: " + n.Regions + (n.Path.Length > 0 ? " · " + n.Path : "") + $" · Saros {n.Saros}", 13, sub: true, wrap: true);
            where.Margin = new Thickness(18, 4, 0, 0);
            s.Children.Add(where);
        }
        if (e.GreatestUtc > DateTime.UtcNow)
        {
            var acts = new WrapPanel { Margin = new Thickness(18, 12, 0, 0) }; var open = new GlassButton("sf:bell", "Remind, calendar, map…") { Height = 38, MinHeight = 38 }; AutomationProperties.SetName(open, "More for " + e.TypeName + " " + D(e.GreatestUtc, "d MMM yyyy")); var place = _place!;
            open.Click += async () => { var l = await Task.Run(() => Moments.Between(place, e.GreatestUtc.AddHours(-12), e.GreatestUtc.AddHours(12))); if (l.FirstOrDefault(m => m.Kind == MomentKind.Eclipse) is { } m && !Sheets.IsOpen) await ShowMoment(m); }; acts.Children.Add(open); s.Children.Add(acts);
        }
        Grid.SetColumn(s, 1);
        g.Children.Add(s);
        var card = Card(g, 18, new Thickness(16));
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }

    /// <summary>A small picture: the Sun with the Moon across it, or the Moon reddened (total) or shaded.</summary>
    static FrameworkElement EclipseIcon(Eclipse e)
    {
        var c = new Grid { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top };
        if (e.Kind == EclipseKind.Solar)
        {
            c.Children.Add(new Ellipse { Width = 46, Height = 46, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x2E)) });
            double off = e.Type == EclipseType.Partial ? 16 : 0, size = e.Type == EclipseType.Annular ? 38 : 47;
            c.Children.Add(new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D)), RenderTransform = new TranslateTransform(off, -off / 2) });
        }
        else
        {
            var fill = e.Type == EclipseType.Total ? Color.FromRgb(0xB4, 0x3A, 0x22) : e.Type == EclipseType.Partial ? Color.FromRgb(0x8A, 0x6A, 0x5A) : Color.FromRgb(0xC8, 0xC2, 0xB4);
            c.Children.Add(new Ellipse { Width = 46, Height = 46, Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(0xFF, (byte)Math.Min(255, fill.R + 40), (byte)Math.Min(255, fill.G + 30), (byte)Math.Min(255, fill.B + 20)), 0), new GradientStop(fill, 1) } } });
        }
        return c;
    }

    // ───────── Sky ─────────

    sealed record SkyData(List<Moment> Coming, List<(Planet Planet, List<Planets.Window> Windows)> Windows, List<Planets.Tonight> Planets, List<(SeasonEvent Event, DateTime Utc)> Seasons, List<MoonInfo.FullMoon> FullMoons, List<(MeteorShower Shower, DateOnly Peak, double MoonLight)> Showers);

    FrameworkElement SkyPage(AlmanacPlace place)
    {
        var root = new StackPanel { MaxWidth = 1000 };
        var host = new Grid();
        root.Children.Add(host);
        var now = DateTime.UtcNow;
        var today = Today; var tz = Tz;
        Later(host, () => new SkyData(
            Moments.Between(place, now, now.AddYears(1)),
            Enum.GetValues<Planet>().Select(p => (p, Planets.Windows(p, today, 365, place.Point, tz))).ToList(),
            Planets.Night(today, place.Point, tz),
            Seasons.Between(now, now.AddYears(1).AddDays(1)),
            MoonInfo.FullMoons(now, now.AddMonths(13), tz),
            MeteorShowers.Upcoming(today, tz)), d =>
        {
            bool south = place.Point.Latitude < 0;
            var seasons = new StackPanel();
            foreach (var (ev, t) in d.Seasons)
                seasons.Children.Add(Line(Seasons.Name(ev, south), $"{D(t, "ddd d MMM yyyy")}, {T(t)}"));
            var moons = new StackPanel();
            foreach (var f in d.FullMoons)
            {
                var tags = new List<string>();
                if (f.Supermoon) tags.Add("Supermoon");
                if (f.Micromoon) tags.Add("Micromoon");
                if (f.BlueMoon is not null) tags.Add("Blue Moon");
                moons.Children.Add(Line((f.TraditionalName ?? "Blue Moon") + (tags.Count > 0 ? " · " + string.Join(", ", tags) : ""), $"{D(f.Utc, "ddd d MMM")}, {T(f.Utc)}", $"{Km(f.DistanceKm)} away" + (f.BlueMoon is { } b ? " · " + b : "")));
            }
            var showers = new StackPanel();
            foreach (var (sh, peak, light) in d.Showers)
            {
                var visible = south ? sh.RadiantDec < 40 : sh.RadiantDec > -30;
                showers.Children.Add(Line($"{sh.Name} · up to {sh.Zhr}/hour", peak.ToString("ddd d MMM", CultureInfo.CurrentCulture),
                    $"Radiant in {sh.Radiant} · best from {sh.BestFrom} · Moon {light * 100:0}% lit{(light > 0.6 ? " (bright: fewer meteors)" : "")}{(visible ? "" : " · low or not visible from here")}"));
            }
            var see = new StackPanel();
            foreach (var (p, spans) in d.Windows)
                see.Children.Add(Line(Planets.Name(p), "", spans.Count == 0 ? "Too close to the Sun to see this year" : string.Join("\n", spans.Take(6).Select(x => $"{Range(x.From, x.To)}: {x.When}"))));
            var page = new StackPanel();
            page.Children.Add(Section("Coming up", ComingUp(d.Coming), "sf:calendar"));
            page.Children.Add(Columns(
                Section("Planets tonight", PlanetList(d.Planets), ""),
                Section(south ? "Seasons (southern hemisphere)" : "Seasons", seasons, ""),
                Section("Full moons", moons, ""),
                Section("When to see the planets", see, "sf:globe.americas"),
                Section("Meteor showers", showers, "")));
            return page;
        });
        var note = Text("A supermoon here is a full moon closer than 360,000 km; a Blue Moon is the second full moon in a calendar month, or the third of four in a season. Meteor rates are for a dark sky with the radiant overhead (IMO).", 12, sub: true, wrap: true);
        note.Margin = new Thickness(4, 8, 4, 0);
        root.Children.Add(note);
        return Scroller(root);
    }
}
