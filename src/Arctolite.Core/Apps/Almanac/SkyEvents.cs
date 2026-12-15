using Arctolite.Core.Apps.AI.Tools;
using static Arctolite.Core.Apps.Almanac.AstroMath;

namespace Arctolite.Core.Apps.Almanac;

/// <summary>A place on Earth (degrees; east and north positive).</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>A crossing of a threshold: when (UTC) and whether the value went up through it.</summary>
public readonly record struct Crossing(DateTime Utc, bool Rising);

/// <summary>Finding when a smoothly changing quantity crosses zero.</summary>
public static class Search
{
    /// <summary>
    /// Every time <paramref name="f"/> changes sign between <paramref name="startUtc"/> and <paramref name="endUtc"/>
    /// (sampled every <paramref name="step"/>, then bisected to a second). Jumps larger than <paramref name="maxJump"/>
    /// between samples (an angle wrapping round) aren't crossings.
    /// </summary>
    public static List<Crossing> Crossings(Func<DateTime, double> f, DateTime startUtc, DateTime endUtc, TimeSpan step, double maxJump = double.MaxValue)
    {
        var list = new List<Crossing>();
        var t0 = startUtc;
        double v0 = f(t0);
        while (t0 < endUtc)
        {
            var t1 = t0 + step > endUtc ? endUtc : t0 + step;
            double v1 = f(t1);
            if (Math.Sign(v0) != Math.Sign(v1) && v1 != 0 && Math.Abs(v1 - v0) <= maxJump)
            {
                DateTime a = t0, b = t1;
                double va = v0;
                while ((b - a).TotalSeconds > 1)
                {
                    var mid = a + (b - a) / 2;
                    double vm = f(mid);
                    if (Math.Sign(vm) == Math.Sign(va)) { a = mid; va = vm; } else b = mid;
                }
                list.Add(new Crossing(a + (b - a) / 2, v1 > v0));
            }
            t0 = t1;
            v0 = v1;
        }
        return list;
    }

    /// <summary>The time of the smallest value of <paramref name="f"/> in a bracket (golden-section search, to a second).</summary>
    public static DateTime Minimum(Func<DateTime, double> f, DateTime a, DateTime b)
    {
        const double g = 0.6180339887498949;
        double lo = 0, hi = (b - a).TotalSeconds;
        double x1 = hi - g * (hi - lo), x2 = lo + g * (hi - lo);
        double f1 = f(a.AddSeconds(x1)), f2 = f(a.AddSeconds(x2));
        while (hi - lo > 1)
        {
            if (f1 < f2) { hi = x2; x2 = x1; f2 = f1; x1 = hi - g * (hi - lo); f1 = f(a.AddSeconds(x1)); }
            else { lo = x1; x1 = x2; f1 = f2; x2 = lo + g * (hi - lo); f2 = f(a.AddSeconds(x2)); }
        }
        return a.AddSeconds((lo + hi) / 2);
    }
}

/// <summary>The local calendar day in a time zone, as a UTC range (handles daylight-saving days of 23 or 25 hours).</summary>
public static class LocalDay
{
    public static (DateTime StartUtc, DateTime EndUtc) Range(DateOnly date, TimeZoneInfo tz) => (StartOf(date, tz), StartOf(date.AddDays(1), tz));

    public static DateTime StartOf(DateOnly date, TimeZoneInfo tz)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A midnight that doesn't exist (clocks jump at 00:00 in a few zones): the day starts when it resumes.
        for (int i = 0; i < 4 && tz.IsInvalidTime(local); i++) local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }

    public static DateTime ToLocal(DateTime utc, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeFromUtc(Utc(utc), tz);

    public static DateOnly DateOf(DateTime utc, TimeZoneInfo tz) => DateOnly.FromDateTime(ToLocal(utc, tz));

    /// <summary>
    /// True when a place is far from <paramref name="tz"/> (its solar time differs from the zone's clock by more than
    /// three hours), so times shown in that zone need saying so: "sunrise 23:40" for Tokyo seen from Berlin.
    /// </summary>
    public static bool FarFromZone(double longitude, TimeZoneInfo tz, DateTime utc)
    {
        double solar = longitude / 15.0, zone = tz.GetUtcOffset(Utc(utc)).TotalHours;
        double d = Math.Abs(solar - zone) % 24;
        return Math.Min(d, 24 - d) > 3;
    }

    /// <summary>"UTC+1", "UTC−3:30", "UTC" for a zone's offset at a moment.</summary>
    public static string OffsetLabel(TimeZoneInfo tz, DateTime utc)
    {
        var o = tz.GetUtcOffset(Utc(utc));
        if (o == TimeSpan.Zero) return "UTC";
        var a = o.Duration();
        return "UTC" + (o < TimeSpan.Zero ? "\u2212" : "+") + a.Hours + (a.Minutes != 0 ? ":" + a.Minutes.ToString("00") : "");
    }
}

// ═══════════════════════════════════════════════════════════════════════════════════════════════ the Sun's day

/// <summary>A day of sunlight at a place (all times UTC; null when it doesn't happen that day).</summary>
public sealed record SunDay(
    DateOnly Date, DateTime? Sunrise, DateTime? Sunset, DateTime? SolarNoon, TimeSpan DayLength, bool PolarDay, bool PolarNight,
    DateTime? CivilDawn, DateTime? CivilDusk, DateTime? NauticalDawn, DateTime? NauticalDusk, DateTime? AstronomicalDawn, DateTime? AstronomicalDusk,
    DateTime? GoldenHourMorningEnd, DateTime? GoldenHourEveningStart, double NoonAltitude);

public static class SunTimes
{
    /// <summary>Sunrise/sunset: the upper limb on the horizon with standard refraction (−0.833°).</summary>
    public const double RiseAltitude = -0.8333;

    public static SunDay Day(DateOnly date, GeoPoint at, TimeZoneInfo tz)
    {
        var (start, end) = LocalDay.Range(date, tz);
        double Alt(DateTime t) => Ephemeris.SunAltitude(t, at.Latitude, at.Longitude);
        (DateTime? Up, DateTime? Down) Pair(double h)
        {
            var c = Search.Crossings(t => Alt(t) - h, start, end, TimeSpan.FromMinutes(20));
            return (c.Where(x => x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(), c.Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).LastOrDefault());
        }
        var rs = Search.Crossings(t => Alt(t) - RiseAltitude, start, end, TimeSpan.FromMinutes(20));
        var noon = Search.Crossings(t => -HourAngle(Ephemeris.Sun(t).Ra, t, at.Longitude), start, end, TimeSpan.FromHours(1), maxJump: 180)
            .Where(c => !c.Rising).Select(c => (DateTime?)c.Utc).FirstOrDefault();
        // Daylight: the time the Sun is above the rise altitude during the day (works for polar days and nights too).
        var length = TimeSpan.Zero;
        bool up = Alt(start) > RiseAltitude;
        var last = start;
        foreach (var c in rs)
        {
            if (up) length += c.Utc - last;
            up = c.Rising;
            last = c.Utc;
        }
        if (up) length += end - last;
        bool polarDay = rs.Count == 0 && Alt(start) > RiseAltitude, polarNight = rs.Count == 0 && !polarDay;
        var civil = Pair(-6);
        var nautical = Pair(-12);
        var astro = Pair(-18);
        var golden = Pair(6);
        double noonAlt = noon is { } n ? Alt(n) : double.NaN;
        return new SunDay(date,
            rs.Where(x => x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(),
            rs.Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).LastOrDefault(),
            noon, length, polarDay, polarNight,
            civil.Up, civil.Down, nautical.Up, nautical.Down, astro.Up, astro.Down,
            golden.Up, golden.Down, noonAlt);
    }
}

// ═══════════════════════════════════════════════════════════════════════════════════════════════ the Moon

public enum MoonPhase { NewMoon, WaxingCrescent, FirstQuarter, WaxingGibbous, FullMoon, WaningGibbous, LastQuarter, WaningCrescent }

/// <summary>The Moon at one moment.</summary>
public sealed record MoonState(
    DateTime Utc, MoonPhase Phase, double Illumination, double AgeDays, double Elongation, double PhaseAngle, bool Waxing,
    double DistanceKm, double BrightLimbAngle, double Ra, double Dec, double Altitude, double Azimuth, double ParallacticAngle)
{
    public string PhaseName => MoonInfo.Name(Phase);

    /// <summary>
    /// How far to turn the lit side from "straight up" (degrees, counter-clockwise on screen) as seen at the place:
    /// the bright limb's position angle minus the parallactic angle while the Moon is up; otherwise as it looks
    /// when it's highest (due south from the north, due north from the south).
    /// </summary>
    public double ScreenAngle(double latitude) => BrightLimbAngle + NorthAngle(latitude);

    /// <summary>Where the Moon's north points on screen (degrees counter-clockwise from up), on the same terms: for turning its face.</summary>
    public double NorthAngle(double latitude) => Altitude > -1 ? -ParallacticAngle : latitude >= Dec ? 0 : 180;
}

public sealed record MoonDay(DateOnly Date, DateTime? Moonrise, DateTime? Moonset, DateTime? Transit);

public static class MoonInfo
{
    public static string Name(MoonPhase p) => p switch
    {
        MoonPhase.NewMoon => "New Moon", MoonPhase.WaxingCrescent => "Waxing Crescent", MoonPhase.FirstQuarter => "First Quarter",
        MoonPhase.WaxingGibbous => "Waxing Gibbous", MoonPhase.FullMoon => "Full Moon", MoonPhase.WaningGibbous => "Waning Gibbous",
        MoonPhase.LastQuarter => "Last Quarter", _ => "Waning Crescent",
    };

    static readonly Astro.Phase[] Principal = { Astro.Phase.New, Astro.Phase.FirstQuarter, Astro.Phase.Full, Astro.Phase.LastQuarter };
    static MoonPhase ToName(Astro.Phase p) => p switch { Astro.Phase.New => MoonPhase.NewMoon, Astro.Phase.FirstQuarter => MoonPhase.FirstQuarter, Astro.Phase.Full => MoonPhase.FullMoon, _ => MoonPhase.LastQuarter };

    /// <summary>The next new moon, first quarter, full moon or last quarter at or after a time (UTC; Meeus ch. 49, within a minute or two).</summary>
    public static DateTime Next(MoonPhase principal, DateTime utc) => Astro.Next(principal switch
    {
        MoonPhase.NewMoon => Astro.Phase.New, MoonPhase.FirstQuarter => Astro.Phase.FirstQuarter, MoonPhase.FullMoon => Astro.Phase.Full,
        MoonPhase.LastQuarter => Astro.Phase.LastQuarter, _ => throw new ArgumentException("Not a principal phase", nameof(principal)),
    }, Utc(utc));

    /// <summary>The principal phases (in time order) between two times.</summary>
    public static List<(MoonPhase Phase, DateTime Utc)> PrincipalBetween(DateTime startUtc, DateTime endUtc)
    {
        var list = new List<(MoonPhase, DateTime)>();
        foreach (var p in Principal)
        {
            var t = Astro.Next(p, Utc(startUtc));
            while (t < endUtc)
            {
                list.Add((ToName(p), t));
                t = Astro.Next(p, t.AddDays(1));
            }
        }
        return list.OrderBy(x => x.Item2).ToList();
    }

    public static DateTime PreviousNewMoon(DateTime utc)
    {
        var t = Astro.Next(Astro.Phase.New, Utc(utc).AddDays(-31));
        while (Astro.Next(Astro.Phase.New, t.AddHours(1)) is var n && n <= utc) t = n;
        return t;
    }

    /// <summary>The Moon at a moment; <paramref name="at"/> adds where it is in the sky.</summary>
    public static MoonState At(DateTime utc, GeoPoint? at = null)
    {
        utc = Utc(utc);
        var m = Ephemeris.Moon(utc);
        var s = Ephemeris.Sun(utc);
        double elong = Norm(m.Longitude - s.Longitude);
        double cosPsi = Cos(m.Latitude) * Cos(m.Longitude - s.Longitude);
        double psi = Acos(cosPsi);
        double rKm = s.DistanceAu * AuKm;
        double i = Atan2(rKm * Sin(psi), m.DistanceKm - rKm * Cos(psi));
        double k = (1 + Cos(i)) / 2;
        double chi = Norm(Atan2(Cos(s.Dec) * Sin(s.Ra - m.Ra), Sin(s.Dec) * Cos(m.Dec) - Cos(s.Dec) * Sin(m.Dec) * Cos(s.Ra - m.Ra)));
        bool waxing = elong < 180;
        double age = (utc - PreviousNewMoon(utc)).TotalDays;
        double alt = double.NaN, az = double.NaN, q = 0;
        if (at is { } p)
        {
            var (tra, tdec) = AstroMath.Topocentric(m.Ra, m.Dec, m.DistanceEarthRadii, utc, p.Latitude, p.Longitude);
            (alt, az) = Horizontal(tra, tdec, utc, p.Latitude, p.Longitude);
            q = ParallacticAngle(tra, tdec, utc, p.Latitude, p.Longitude);
        }
        return new MoonState(utc, PhaseAt(utc, elong), k, age, elong, i, waxing, m.DistanceKm, chi, m.Ra, m.Dec, alt, az, q);
    }

    /// <summary>
    /// The phase name at a moment: a principal phase within 12 hours of its exact time (so each lasts about a day),
    /// else crescent or gibbous by the Moon's angle from the Sun.
    /// </summary>
    public static MoonPhase PhaseAt(DateTime utc, double elongation)
    {
        foreach (var p in Principal)
        {
            var next = Astro.Next(p, utc.AddHours(-12));
            if (Math.Abs((next - utc).TotalHours) <= 12) return ToName(p);
        }
        return elongation switch { < 90 => MoonPhase.WaxingCrescent, < 180 => MoonPhase.WaxingGibbous, < 270 => MoonPhase.WaningGibbous, _ => MoonPhase.WaningCrescent };
    }

    /// <summary>
    /// The phase for a calendar day (the month calendar): the principal phase whose exact time falls on that local
    /// day, else the phase at local noon.
    /// </summary>
    public static (MoonPhase Phase, double Illumination, DateTime? ExactUtc, bool Waxing) ForDay(DateOnly date, TimeZoneInfo tz)
    {
        var (start, end) = LocalDay.Range(date, tz);
        var mid = start + (end - start) / 2;
        var state = At(mid);
        var exact = PrincipalBetween(start, end).FirstOrDefault();
        if (exact.Utc != default) return (exact.Phase, At(exact.Utc).Illumination, exact.Utc, state.Waxing);
        var phase = state.Elongation switch { < 90 => MoonPhase.WaxingCrescent, < 180 => MoonPhase.WaxingGibbous, < 270 => MoonPhase.WaningGibbous, _ => MoonPhase.WaningCrescent };
        return (phase, state.Illumination, null, state.Waxing);
    }

    /// <summary>Moonrise, moonset and transit on a local day (Meeus ch. 15's h0 = 0.7275π − 0.567°).</summary>
    public static MoonDay Day(DateOnly date, GeoPoint at, TimeZoneInfo tz)
    {
        var (start, end) = LocalDay.Range(date, tz);
        double F(DateTime t)
        {
            var m = Ephemeris.Moon(t);
            double h0 = 0.7275 * m.Parallax - 0.5667;
            return Horizontal(m.Ra, m.Dec, t, at.Latitude, at.Longitude).Alt - h0;
        }
        var c = Search.Crossings(F, start, end, TimeSpan.FromMinutes(20));
        var transit = Search.Crossings(t => -HourAngle(Ephemeris.Moon(t).Ra, t, at.Longitude), start, end, TimeSpan.FromHours(1), maxJump: 180)
            .Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault();
        return new MoonDay(date, c.Where(x => x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(), c.Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(), transit);
    }

    /// <summary>The next perigee (closest) or apogee (farthest) after a time, with the distance in km.</summary>
    public static (DateTime Utc, double DistanceKm) NextApsis(DateTime utc, bool perigee)
    {
        utc = Utc(utc);
        double sign = perigee ? 1 : -1;
        double F(DateTime t) => sign * Ephemeris.Moon(t).DistanceKm;
        var step = TimeSpan.FromHours(6);
        var t0 = utc;
        double v0 = F(t0), v1 = F(t0 + step);
        for (int i = 0; i < 160; i++)
        {
            var t2 = t0 + 2 * step;
            double v2 = F(t2);
            if (v1 <= v0 && v1 <= v2)
            {
                var best = Search.Minimum(F, t0, t2);
                if (best >= utc) return (best, Ephemeris.Moon(best).DistanceKm);
            }
            t0 += step;
            v0 = v1;
            v1 = v2;
        }
        throw new InvalidOperationException("No apsis found");
    }

    /// <summary>A full moon closer than this (at the exact time) is called a supermoon here (as timeanddate.com does).</summary>
    public const double SupermoonKm = 360000;
    /// <summary>A full moon farther than this is a micromoon.</summary>
    public const double MicromoonKm = 405000;

    public sealed record FullMoon(DateTime Utc, double DistanceKm, bool Supermoon, bool Micromoon, string? BlueMoon, string? TraditionalName);

    /// <summary>
    /// The full moons from <paramref name="startUtc"/> to <paramref name="endUtc"/>, marking supermoons, micromoons and
    /// blue moons (the second full moon in a calendar month in <paramref name="tz"/>, or the third of four in an
    /// astronomical season), with their traditional (northern) month names.
    /// </summary>
    public static List<FullMoon> FullMoons(DateTime startUtc, DateTime endUtc, TimeZoneInfo tz)
    {
        // Look a season either side so seasonal blue moons near the edges are counted right.
        var all = new List<DateTime>();
        var t = Astro.Next(Astro.Phase.Full, Utc(startUtc).AddDays(-100));
        while (t < endUtc.AddDays(100)) { all.Add(t); t = Astro.Next(Astro.Phase.Full, t.AddDays(1)); }
        var monthly = new HashSet<DateTime>();
        foreach (var g in all.GroupBy(x => { var l = LocalDay.ToLocal(x, tz); return (l.Year, l.Month); }))
            foreach (var x in g.Skip(1)) monthly.Add(x);
        var seasonal = new HashSet<DateTime>();
        var seasons = Seasons.Between(Utc(startUtc).AddDays(-200), endUtc.AddDays(200));
        for (int i = 0; i + 1 < seasons.Count; i++)
        {
            var inSeason = all.Where(x => x >= seasons[i].Utc && x < seasons[i + 1].Utc).ToList();
            if (inSeason.Count == 4) seasonal.Add(inSeason[2]);
        }
        var result = new List<FullMoon>();
        foreach (var x in all.Where(x => x >= startUtc && x < endUtc))
        {
            double d = Ephemeris.Moon(x).DistanceKm;
            string? blue = monthly.Contains(x) ? "Blue Moon (second full moon this month)" : seasonal.Contains(x) ? "Blue Moon (third of four this season)" : null;
            var local = LocalDay.ToLocal(x, tz);
            result.Add(new FullMoon(x, d, d < SupermoonKm, d > MicromoonKm, blue, monthly.Contains(x) ? null : TraditionalNames[local.Month - 1]));
        }
        return result;
    }

    static readonly string[] TraditionalNames =
    {
        "Wolf Moon", "Snow Moon", "Worm Moon", "Pink Moon", "Flower Moon", "Strawberry Moon",
        "Buck Moon", "Sturgeon Moon", "Harvest Moon", "Hunter's Moon", "Beaver Moon", "Cold Moon",
    };
}

// ═══════════════════════════════════════════════════════════════════════════════════════════════ seasons

public enum SeasonEvent { MarchEquinox, JuneSolstice, SeptemberEquinox, DecemberSolstice }

public static class Seasons
{
    // Meeus table 27.C: A, B, C for S = Σ A cos(B + C·T).
    static readonly double[,] Terms =
    {
        { 485, 324.96, 1934.136 }, { 203, 337.23, 32964.467 }, { 199, 342.08, 20.186 }, { 182, 27.85, 445267.112 },
        { 156, 73.14, 45036.886 }, { 136, 171.52, 22518.443 }, { 77, 222.54, 65928.934 }, { 74, 296.72, 3034.906 },
        { 70, 243.58, 9037.513 }, { 58, 119.81, 33718.147 }, { 52, 297.17, 150.678 }, { 50, 21.02, 2281.226 },
        { 45, 247.54, 29929.562 }, { 44, 325.15, 31555.956 }, { 29, 60.93, 4443.417 }, { 18, 155.12, 67555.328 },
        { 17, 288.79, 4562.452 }, { 16, 198.04, 62894.029 }, { 14, 199.76, 31436.921 }, { 12, 95.39, 14577.848 },
        { 12, 287.11, 31931.756 }, { 12, 320.81, 34777.259 }, { 9, 227.73, 1222.114 }, { 8, 15.45, 16859.074 },
    };

    /// <summary>The exact time (UTC) of an equinox or solstice (Meeus ch. 27; within about a minute for 2000–3000).</summary>
    public static DateTime Time(int year, SeasonEvent e)
    {
        double y = (year - 2000) / 1000.0, y2 = y * y, y3 = y2 * y, y4 = y3 * y;
        double jde0 = e switch
        {
            SeasonEvent.MarchEquinox => 2451623.80984 + 365242.37404 * y + 0.05169 * y2 - 0.00411 * y3 - 0.00057 * y4,
            SeasonEvent.JuneSolstice => 2451716.56767 + 365241.62603 * y + 0.00325 * y2 + 0.00888 * y3 - 0.00030 * y4,
            SeasonEvent.SeptemberEquinox => 2451810.21715 + 365242.01767 * y - 0.11575 * y2 + 0.00337 * y3 + 0.00078 * y4,
            _ => 2451900.05952 + 365242.74049 * y - 0.06223 * y2 - 0.00823 * y3 + 0.00032 * y4,
        };
        double t = (jde0 - 2451545.0) / 36525;
        double w = 35999.373 * t - 2.47;
        double dl = 1 + 0.0334 * Cos(w) + 0.0007 * Cos(2 * w);
        double s = 0;
        for (int i = 0; i < Terms.GetLength(0); i++) s += Terms[i, 0] * Cos(Terms[i, 1] + Terms[i, 2] * t);
        return FromJde(jde0 + 0.00001 * s / dl);
    }

    public static string Name(SeasonEvent e, bool southern = false) => (e, southern) switch
    {
        (SeasonEvent.MarchEquinox, false) => "Spring equinox", (SeasonEvent.MarchEquinox, true) => "Autumn equinox",
        (SeasonEvent.JuneSolstice, false) => "Summer solstice", (SeasonEvent.JuneSolstice, true) => "Winter solstice",
        (SeasonEvent.SeptemberEquinox, false) => "Autumn equinox", (SeasonEvent.SeptemberEquinox, true) => "Spring equinox",
        (SeasonEvent.DecemberSolstice, false) => "Winter solstice", _ => "Summer solstice",
    };

    /// <summary>Every equinox and solstice in a range, in order.</summary>
    public static List<(SeasonEvent Event, DateTime Utc)> Between(DateTime startUtc, DateTime endUtc)
    {
        var list = new List<(SeasonEvent, DateTime)>();
        for (int y = startUtc.Year - 1; y <= endUtc.Year + 1; y++)
            foreach (var e in Enum.GetValues<SeasonEvent>())
            {
                var t = Time(y, e);
                if (t >= startUtc && t < endUtc) list.Add((e, t));
            }
        return list.OrderBy(x => x.Item2).ToList();
    }
}
