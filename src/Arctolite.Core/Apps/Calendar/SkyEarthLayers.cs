using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>The optional read-only layers Arctolite Calendar can show over your own events.</summary>
public enum CalendarLayer { Holidays, Moon, Sun, Planets, Eclipses, MeteorShowers, Seasons, Tides, WeatherHistory }

/// <summary>How much a view shows: the year view only marks days, the month view shows whole-day things, the day and week timelines everything.</summary>
public enum LayerDetail { Year, Month, Timeline }

/// <summary>
/// One layer item, in the viewer's local wall-clock time (like <see cref="Occurrence"/>). Timed items that are an
/// instant (sunrise, a tide, the exact full moon) have <see cref="End"/> = <see cref="Start"/>.
/// </summary>
public sealed record LayerItem(CalendarLayer Layer, string Key, string Title, DateTime Start, DateTime End, bool AllDay, string? Notes = null);

/// <summary>What the layers need to know: where, which time zone, which holidays, and data downloaded earlier.</summary>
public sealed class LayerContext
{
    public GeoPoint? Place { get; init; }
    public string PlaceName { get; init; } = "";
    public TimeZoneInfo Tz { get; init; } = TimeZoneInfo.Local;
    public string Country { get; init; } = "US";
    public string? Region { get; init; }
    public bool Observances { get; init; } = true;
    /// <summary>Holidays downloaded for countries without built-in rules (by year; null: not downloaded).</summary>
    public Func<int, IReadOnlyList<Holiday>?>? OnlineHolidays { get; init; }
    public IReadOnlyList<TideEvent>? Tides { get; init; }
    public string? TideStationName { get; init; }
    public bool Southern => Place is { } p && p.Latitude < 0;
}

/// <summary>Builds the layers' items for a date range (pure: no I/O; downloaded data comes in through the context).</summary>
public static class SkyEarthLayers
{
    public static string Name(CalendarLayer l) => l switch
    {
        CalendarLayer.Holidays => "Holidays", CalendarLayer.Moon => "Moon", CalendarLayer.Sun => "Sun", CalendarLayer.Planets => "Planets",
        CalendarLayer.Eclipses => "Eclipses", CalendarLayer.MeteorShowers => "Meteor showers", CalendarLayer.Seasons => "Seasons",
        CalendarLayer.Tides => "Tides", _ => "Weather history",
    };

    public static string Description(CalendarLayer l) => l switch
    {
        CalendarLayer.Holidays => "Public holidays and common observances (computed; other countries from Nager.Date)",
        CalendarLayer.Moon => "New, first quarter, full and last quarter moons, with the phase on each day",
        CalendarLayer.Sun => "Sunrise and sunset in the day and week views",
        CalendarLayer.Planets => "Oppositions, greatest elongations and planets close together",
        CalendarLayer.Eclipses => "Solar and lunar eclipses, and whether you'll see them",
        CalendarLayer.MeteorShowers => "Peak nights of the major meteor showers",
        CalendarLayer.Seasons => "Equinoxes and solstices",
        CalendarLayer.Tides => "High and low tides near US coasts (NOAA)",
        _ => "Normal high and low temperatures for your place (Open-Meteo)",
    };

    /// <summary>The colour each layer starts with.</summary>
    public static string DefaultColor(CalendarLayer l) => l switch
    {
        CalendarLayer.Holidays => "#34C759", CalendarLayer.Moon => "#8E8E93", CalendarLayer.Sun => "#FF9500", CalendarLayer.Planets => "#AF52DE",
        CalendarLayer.Eclipses => "#FF2D55", CalendarLayer.MeteorShowers => "#5856D6", CalendarLayer.Seasons => "#30B0C7",
        CalendarLayer.Tides => "#007AFF", _ => "#A2845E",
    };

    /// <summary>Layers that are on until switched off.</summary>
    public static bool DefaultOn(CalendarLayer l) => l is CalendarLayer.Holidays or CalendarLayer.Moon or CalendarLayer.Seasons or CalendarLayer.Eclipses or CalendarLayer.MeteorShowers;

    /// <summary>Layers that need a place (they say so when there isn't one).</summary>
    public static bool NeedsPlace(CalendarLayer l) => l is CalendarLayer.Sun or CalendarLayer.Tides or CalendarLayer.WeatherHistory;

    static DateTime Local(DateTime utc, TimeZoneInfo tz) => DateTime.SpecifyKind(LocalDay.ToLocal(utc, tz), DateTimeKind.Unspecified);
    static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
    static string T(DateTime local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The items of one layer from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    public static List<LayerItem> Build(CalendarLayer layer, DateOnly from, DateOnly to, LayerContext ctx, LayerDetail detail)
    {
        var list = new List<LayerItem>();
        var tz = ctx.Tz;
        var startUtc = LocalDay.StartOf(from, tz);
        var endUtc = LocalDay.StartOf(to, tz);
        switch (layer)
        {
            case CalendarLayer.Holidays:
                foreach (var h in HolidaysFor(ctx, from, to))
                {
                    var notes = new StringBuilder(h.Kind switch { HolidayKind.Public => "Public holiday", HolidayKind.Regional => "Regional holiday", _ => "Observance (not a day off)" });
                    if (h.Note is { Length: > 0 } n) notes.Append(" · ").Append(n);
                    if (h.Observed) notes.Append("\nThe day off for ").Append(h.Actual!.Value.ToString("dddd d MMMM", CultureInfo.CurrentCulture));
                    notes.Append('\n').Append(Holidays.HasRules(ctx.Country) ? "Computed on this PC for " : "From Nager.Date for ").Append(Holidays.CountryName(ctx.Country));
                    list.Add(new LayerItem(layer, $"hol:{h.Date:yyyyMMdd}:{h.Name}", h.Name, Day(h.Date), Day(h.Date.AddDays(1)), true, notes.ToString()));
                }
                break;

            case CalendarLayer.Moon:
                if (detail == LayerDetail.Month) break; // the month view draws the phases as small moons instead
                var fulls = MoonInfo.FullMoons(startUtc, endUtc, tz).ToDictionary(f => f.Utc);
                foreach (var (phase, utc) in MoonInfo.PrincipalBetween(startUtc, endUtc))
                {
                    var local = Local(utc, tz);
                    string title = MoonInfo.Name(phase);
                    var notes = new StringBuilder();
                    if (fulls.TryGetValue(utc, out var f))
                    {
                        if (f.TraditionalName is { } tn) title += " · " + tn;
                        if (f.Supermoon) title += " (supermoon)";
                        if (f.BlueMoon is { } blue) notes.Append(blue).Append('\n');
                        notes.Append($"{f.DistanceKm:N0} km away").Append(f.Micromoon ? " (micromoon)" : "").Append('\n');
                    }
                    notes.Append("Exact at ").Append(T(local));
                    if (ctx.Place is { } at)
                    {
                        var md = MoonInfo.Day(DateOnly.FromDateTime(local), at, tz);
                        if (md.Moonrise is { } mr) notes.Append(" · moonrise ").Append(T(Local(mr, tz)));
                        if (md.Moonset is { } ms) notes.Append(" · moonset ").Append(T(Local(ms, tz)));
                    }
                    list.Add(new LayerItem(layer, $"moon:{utc:yyyyMMddHHmm}", title, local, local, false, notes.ToString()));
                }
                break;

            case CalendarLayer.Sun:
                if (detail != LayerDetail.Timeline || ctx.Place is not { } sp) break;
                for (var d = from; d < to; d = d.AddDays(1))
                {
                    var s = SunTimes.Day(d, sp, tz);
                    string len = $"Day length {(int)s.DayLength.TotalHours} h {s.DayLength.Minutes} min";
                    if (s.Sunrise is { } r)
                        list.Add(new LayerItem(layer, $"sun:{d:yyyyMMdd}:rise", "Sunrise", Local(r, tz), Local(r, tz), false,
                            len + (s.CivilDawn is { } cd ? $"\nCivil dawn {T(Local(cd, tz))}" : "") + (s.GoldenHourMorningEnd is { } g ? $" · golden hour until {T(Local(g, tz))}" : "")));
                    if (s.Sunset is { } st)
                        list.Add(new LayerItem(layer, $"sun:{d:yyyyMMdd}:set", "Sunset", Local(st, tz), Local(st, tz), false,
                            len + (s.GoldenHourEveningStart is { } g2 ? $"\nGolden hour from {T(Local(g2, tz))}" : "") + (s.CivilDusk is { } cu ? $" · civil dusk {T(Local(cu, tz))}" : "")));
                    if (s.PolarDay || s.PolarNight)
                        list.Add(new LayerItem(layer, $"sun:{d:yyyyMMdd}:polar", s.PolarDay ? "Midnight sun (no sunset)" : "Polar night (no sunrise)", Day(d), Day(d.AddDays(1)), true));
                }
                break;

            case CalendarLayer.Planets:
                foreach (var e in Planets.Events(startUtc, endUtc))
                {
                    var local = Local(e.Utc, tz);
                    list.Add(new LayerItem(layer, $"planet:{e.Kind}:{e.Planet}:{e.Other}:{e.Utc:yyyyMMdd}", e.Title, local.Date, local.Date.AddDays(1), true,
                        e.Description + $"\nExact at {T(local)}"));
                }
                break;

            case CalendarLayer.Eclipses:
                foreach (var e in Eclipses.Between(startUtc, endUtc))
                {
                    var local = Local(e.GreatestUtc, tz);
                    string vis = "";
                    var notes = new StringBuilder();
                    if (ctx.Place is { } ep)
                    {
                        if (e.Kind == EclipseKind.Lunar)
                        {
                            var (v, alt) = Eclipses.LunarVisibility(e, ep);
                            vis = v switch { Eclipses.Visibility.Yes => " (visible)", Eclipses.Visibility.Partly => " (partly visible)", _ => " (not visible here)" };
                            notes.Append(v == Eclipses.Visibility.No ? "The Moon is below your horizon." : $"Moon {alt:0}° up at greatest eclipse.");
                        }
                        else
                        {
                            var ls = Eclipses.SolarFromPlace(e, ep);
                            vis = ls.Visible ? ls.Central && e.Type is EclipseType.Total or EclipseType.Annular or EclipseType.Hybrid ? $" ({e.Type.ToString().ToLowerInvariant()} here!)" : $" ({ls.Obscuration * 100:0}% covered here)" : " (not visible here)";
                            if (ls.Visible && ls.StartUtc is { } s0 && ls.EndUtc is { } s1 && ls.MaxUtc is { } mx)
                                notes.Append($"From {T(Local(s0, tz))} to {T(Local(s1, tz))}, greatest at {T(Local(mx, tz))} (Sun {ls.SunAltitudeAtMax:0}° up).\nNever look at the Sun without eclipse glasses.");
                        }
                    }
                    if (e.Nasa is { } n) notes.Append(notes.Length > 0 ? "\n" : "").Append("Seen from: ").Append(n.Regions);
                    var half = e.Kind == EclipseKind.Lunar ? (e.Type == EclipseType.Penumbral ? e.PenumbralSemiDuration : e.PartialSemiDuration) : TimeSpan.Zero;
                    list.Add(new LayerItem(layer, $"ecl:{e.GreatestUtc:yyyyMMddHHmm}", e.TypeName + vis, local - half, local + half, false,
                        (notes.Length > 0 ? notes + "\n" : "") + $"Greatest eclipse {T(local)}"));
                }
                break;

            case CalendarLayer.MeteorShowers:
                for (int y = from.Year; y <= to.Year; y++)
                    foreach (var s in MeteorShowers.All)
                    {
                        var peak = new DateOnly(y, s.PeakMonth, s.PeakDay);
                        if (peak < from || peak >= to) continue;
                        var (ps, _) = LocalDay.Range(peak, tz);
                        double light = MoonInfo.At(ps.AddHours(24)).Illumination;
                        var active = $"{new DateOnly(2001, s.StartMonth, s.StartDay):d MMM} – {new DateOnly(2001, s.EndMonth, s.EndDay):d MMM}";
                        list.Add(new LayerItem(layer, $"meteor:{s.Name}:{y}", $"{s.Name} peak", Day(peak), Day(peak.AddDays(1)), true,
                            $"Up to {s.Zhr} meteors an hour under a dark sky, best after midnight. Moon {light * 100:0}% lit" +
                            (light > 0.6 ? " (its light hides the fainter ones)" : "") + $".\nRadiant in {s.Radiant}; best from the {s.BestFrom}.\nActive {active}. From {s.Parent}."));
                    }
                break;

            case CalendarLayer.Seasons:
                foreach (var (ev, utc) in Seasons.Between(startUtc, endUtc))
                {
                    var local = Local(utc, tz);
                    var sd = ctx.Place is { } pl ? SunTimes.Day(DateOnly.FromDateTime(local), pl, tz) : null;
                    list.Add(new LayerItem(layer, $"season:{ev}:{utc:yyyy}", Seasons.Name(ev, ctx.Southern), local, local, false,
                        $"Exact at {T(local)}" + (sd is null ? "" : $"\nDay length {(int)sd.DayLength.TotalHours} h {sd.DayLength.Minutes} min")));
                }
                break;

            case CalendarLayer.Tides:
                if (detail != LayerDetail.Timeline || ctx.Tides is null) break;
                foreach (var t in ctx.Tides.Where(t => t.Utc >= startUtc && t.Utc < endUtc))
                {
                    var local = Local(t.Utc, tz);
                    list.Add(new LayerItem(layer, $"tide:{t.Utc:yyyyMMddHHmm}", $"{(t.High ? "High" : "Low")} tide {t.HeightM:0.0} m", local, local, false,
                        $"At {ctx.TideStationName ?? "the nearest station"} (NOAA prediction, above mean lower low water)"));
                }
                break;
        }
        return list;
    }

    /// <summary>The holidays in a range: built-in rules when the country has them, else what was downloaded.</summary>
    public static List<Holiday> HolidaysFor(LayerContext ctx, DateOnly from, DateOnly to)
    {
        if (Holidays.HasRules(ctx.Country)) return Holidays.Between(ctx.Country, from, to, ctx.Region, ctx.Observances);
        var list = new List<Holiday>();
        for (int y = from.Year; y <= to.Year; y++)
            if (ctx.OnlineHolidays?.Invoke(y) is { } l)
                list.AddRange(l.Where(h => h.Date >= from && h.Date < to && (ctx.Observances || h.Kind != HolidayKind.Observance)));
        return list;
    }

    /// <summary>The principal moon phase on each local day of a range (for the small moons in day cells).</summary>
    public static Dictionary<DateOnly, (MoonPhase Phase, DateTime LocalTime)> PhaseDays(DateOnly from, DateOnly to, TimeZoneInfo tz)
    {
        var map = new Dictionary<DateOnly, (MoonPhase, DateTime)>();
        foreach (var (phase, utc) in MoonInfo.PrincipalBetween(LocalDay.StartOf(from, tz), LocalDay.StartOf(to, tz)))
        {
            var local = Local(utc, tz);
            map[DateOnly.FromDateTime(local)] = (phase, local);
        }
        return map;
    }
}
