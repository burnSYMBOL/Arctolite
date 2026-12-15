using Arctolite.Core.Apps.AI.Tools;
using static Arctolite.Core.Apps.Almanac.AstroMath;

namespace Arctolite.Core.Apps.Almanac;

public enum Planet { Mercury, Venus, Mars, Jupiter, Saturn }

/// <summary>
/// The bright planets from Keplerian orbital elements with secular rates and the main Jupiter–Saturn perturbations
/// (Paul Schlyter's "How to compute planetary positions"): within a fraction of a degree, plenty for "is it up?".
/// </summary>
public static class Planets
{
    public static string Name(Planet p) => p.ToString();

    /// <summary>Heliocentric ecliptic rectangular coordinates (AU) of a planet, d = days since 2000 Jan 0.0.</summary>
    static (double X, double Y, double Z) Heliocentric(Planet p, double d, out double mj, out double ms)
    {
        mj = Norm(19.8950 + 0.0830853001 * d);
        ms = Norm(316.9670 + 0.0334442282 * d);
        var (n, i, w, a, e, m) = p switch
        {
            Planet.Mercury => (48.3313 + 3.24587E-5 * d, 7.0047 + 5.00E-8 * d, 29.1241 + 1.01444E-5 * d, 0.387098, 0.205635 + 5.59E-10 * d, 168.6562 + 4.0923344368 * d),
            Planet.Venus => (76.6799 + 2.46590E-5 * d, 3.3946 + 2.75E-8 * d, 54.8910 + 1.38374E-5 * d, 0.723330, 0.006773 - 1.302E-9 * d, 48.0052 + 1.6021302244 * d),
            Planet.Mars => (49.5574 + 2.11081E-5 * d, 1.8497 - 1.78E-8 * d, 286.5016 + 2.92961E-5 * d, 1.523688, 0.093405 + 2.516E-9 * d, 18.6021 + 0.5240207766 * d),
            Planet.Jupiter => (100.4542 + 2.76854E-5 * d, 1.3030 - 1.557E-7 * d, 273.8777 + 1.64505E-5 * d, 5.20256, 0.048498 + 4.469E-9 * d, mj),
            _ => (113.6634 + 2.38980E-5 * d, 2.4886 - 1.081E-7 * d, 339.3939 + 2.97661E-5 * d, 9.55475, 0.055546 - 9.499E-9 * d, ms),
        };
        m = Norm(m);
        double ea = m + Deg * e * Sin(m) * (1 + e * Cos(m));
        for (int k = 0; k < 8; k++) ea -= (ea - Deg * e * Sin(ea) - m) / (1 - e * Cos(ea));
        double xv = a * (Cos(ea) - e), yv = a * Math.Sqrt(1 - e * e) * Sin(ea);
        double v = Atan2(yv, xv), r = Math.Sqrt(xv * xv + yv * yv);
        double lon = Norm(v + w), lat;
        double xh = r * (Cos(n) * Cos(lon) - Sin(n) * Sin(lon) * Cos(i));
        double yh = r * (Sin(n) * Cos(lon) + Cos(n) * Sin(lon) * Cos(i));
        double zh = r * Sin(lon) * Sin(i);
        if (p is Planet.Jupiter or Planet.Saturn)
        {
            double l = Atan2(yh, xh);
            lat = Atan2(zh, Math.Sqrt(xh * xh + yh * yh));
            if (p == Planet.Jupiter)
                l += -0.332 * Sin(2 * mj - 5 * ms - 67.6) - 0.056 * Sin(2 * mj - 2 * ms + 21) + 0.042 * Sin(3 * mj - 5 * ms + 21)
                    - 0.036 * Sin(mj - 2 * ms) + 0.022 * Cos(mj - ms) + 0.023 * Sin(2 * mj - 3 * ms + 52) - 0.016 * Sin(mj - 5 * ms - 69);
            else
            {
                l += 0.812 * Sin(2 * mj - 5 * ms - 67.6) - 0.229 * Cos(2 * mj - 4 * ms - 2) + 0.119 * Sin(mj - 2 * ms - 3)
                    + 0.046 * Sin(2 * mj - 6 * ms - 69) + 0.014 * Sin(mj - 3 * ms + 32);
                lat += -0.020 * Cos(2 * mj - 4 * ms - 2) + 0.018 * Sin(2 * mj - 6 * ms - 49);
            }
            xh = r * Cos(l) * Cos(lat);
            yh = r * Sin(l) * Cos(lat);
            zh = r * Sin(lat);
        }
        return (xh, yh, zh);
    }

    /// <summary>Right ascension and declination (of date) and distance from the Earth (AU).</summary>
    public static (double Ra, double Dec, double DistanceAu, double Elongation) Position(Planet p, DateTime utc)
    {
        var d = Detail(p, utc);
        return (d.Ra, d.Dec, d.DistanceAu, d.Elongation);
    }

    /// <summary>
    /// A planet's place and how it looks: geocentric ecliptic longitude/latitude, distances from the Earth and Sun,
    /// elongation (east = an evening object), phase angle and visual magnitude.
    /// </summary>
    public sealed record PlanetDetail(Planet Planet, DateTime Utc, double Ra, double Dec, double EclipticLongitude, double EclipticLatitude,
        double DistanceAu, double SunDistanceAu, double Elongation, bool East, double PhaseAngle, double Magnitude)
    {
        /// <summary>The lit fraction of the disc (0–1).</summary>
        public double Illumination => (1 + Cos(PhaseAngle)) / 2;
    }

    public static PlanetDetail Detail(Planet p, DateTime utc)
    {
        double d = Jd(utc) - 2451543.5;
        var (x, y, z) = Heliocentric(p, d, out _, out _);
        // The Sun seen from the Earth (Schlyter's elements, consistent with the planets').
        double ws = 282.9404 + 4.70935E-5 * d, es = 0.016709 - 1.151E-9 * d, msun = Norm(356.0470 + 0.9856002585 * d);
        double eas = msun + Deg * es * Sin(msun) * (1 + es * Cos(msun));
        double xvs = Cos(eas) - es, yvs = Math.Sqrt(1 - es * es) * Sin(eas);
        double vs = Atan2(yvs, xvs), rs = Math.Sqrt(xvs * xvs + yvs * yvs);
        double lonSun = Norm(vs + ws);
        double xs = rs * Cos(lonSun), ys = rs * Sin(lonSun);
        double xg = x + xs, yg = y + ys, zg = z;
        double ecl = 23.4393 - 3.563E-7 * d;
        double xe = xg, ye = yg * Cos(ecl) - zg * Sin(ecl), ze = yg * Sin(ecl) + zg * Cos(ecl);
        double ra = Norm(Atan2(ye, xe)), dec = Atan2(ze, Math.Sqrt(xe * xe + ye * ye));
        double dist = Math.Sqrt(xg * xg + yg * yg + zg * zg);
        double r = Math.Sqrt(x * x + y * y + z * z);
        double elong = Acos((rs * rs + dist * dist - r * r) / (2 * rs * dist));
        double lon = Norm(Atan2(yg, xg)), lat = Atan2(zg, Math.Sqrt(xg * xg + yg * yg));
        bool east = Signed(lon - lonSun) > 0;
        double phase = Acos((r * r + dist * dist - rs * rs) / (2 * r * dist));
        return new PlanetDetail(p, Utc(utc), ra, dec, lon, lat, dist, r, elong, east, phase, Magnitude(p, r, dist, phase, lon, lat, utc));
    }

    /// <summary>
    /// Visual magnitude (Meeus ch. 41, the Astronomical Almanac's formulas). Saturn includes its rings' tilt
    /// (Meeus ch. 45), which is why it's dimmer in the years the rings are edge-on (2025).
    /// </summary>
    public static double Magnitude(Planet p, double r, double delta, double i, double lon, double lat, DateTime utc)
    {
        double l = 5 * Math.Log10(r * delta);
        switch (p)
        {
            case Planet.Mercury: return -0.42 + l + 0.0380 * i - 0.000273 * i * i + 0.000002 * i * i * i;
            case Planet.Venus: return -4.40 + l + 0.0009 * i + 0.000239 * i * i - 0.00000065 * i * i * i;
            case Planet.Mars: return -1.52 + l + 0.016 * i;
            case Planet.Jupiter: return -9.40 + l + 0.005 * i;
            default:
                double t = (Jd(utc) - 2451545.0) / 36525;
                double incl = 28.075216 - 0.012998 * t + 0.000004 * t * t;
                double node = 169.508470 + 1.394681 * t + 0.000412 * t * t;
                double sinB = Sin(incl) * Cos(lat) * Sin(lon - node) - Cos(incl) * Sin(lat);
                double b = Math.Abs(Math.Asin(Math.Clamp(sinB, -1, 1)));
                return -8.88 + l - 2.60 * Math.Sin(b) + 1.25 * Math.Sin(b) * Math.Sin(b);
        }
    }

    /// <summary>A planet's rise, highest point (transit) and set on a local day (UTC times; null when it doesn't happen that day).</summary>
    public sealed record PlanetDay(Planet Planet, DateTime? Rise, DateTime? Transit, DateTime? Set, double TransitAltitude);

    public static PlanetDay Day(Planet p, DateOnly date, GeoPoint at, TimeZoneInfo tz)
    {
        var (start, end) = LocalDay.Range(date, tz);
        double F(DateTime t) { var pos = Position(p, t); return Horizontal(pos.Ra, pos.Dec, t, at.Latitude, at.Longitude).Alt + 0.5667; }
        var c = Search.Crossings(F, start, end, TimeSpan.FromMinutes(30));
        var transit = Search.Crossings(t => -HourAngle(Position(p, t).Ra, t, at.Longitude), start, end, TimeSpan.FromHours(1), maxJump: 180)
            .Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault();
        double talt = transit is { } tt ? F(tt) - 0.5667 : double.NaN;
        return new PlanetDay(p, c.Where(x => x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(), transit,
            c.Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault(), talt);
    }

    public enum EventKind { Opposition, Conjunction, InferiorConjunction, SuperiorConjunction, GreatestEastern, GreatestWestern, PlanetConjunction }

    /// <summary>A dated planet event: opposition, conjunction with the Sun, greatest elongation, or two planets close together.</summary>
    public sealed record SkyEvent(EventKind Kind, Planet Planet, DateTime Utc, double Elongation, double Magnitude, Planet? Other = null, double Separation = 0)
    {
        public string Title => Kind switch
        {
            EventKind.Opposition => $"{Name(Planet)} at opposition",
            EventKind.Conjunction or EventKind.SuperiorConjunction => $"{Name(Planet)} behind the Sun (conjunction)",
            EventKind.InferiorConjunction => $"{Name(Planet)} between Earth and Sun (inferior conjunction)",
            EventKind.GreatestEastern => $"{Name(Planet)} at greatest elongation east ({Elongation:0}°, evening)",
            EventKind.GreatestWestern => $"{Name(Planet)} at greatest elongation west ({Elongation:0}°, morning)",
            _ => $"{Name(Planet)} and {Name(Other!.Value)} {Separation:0.0}° apart",
        };

        public string Description => Kind switch
        {
            EventKind.Opposition => $"Opposite the Sun: closest and brightest (magnitude {Magnitude:0.0}), up all night.",
            EventKind.Conjunction or EventKind.SuperiorConjunction or EventKind.InferiorConjunction => "Lost in the Sun's glare for a few days or weeks either side.",
            EventKind.GreatestEastern => $"Farthest from the Sun in the evening sky: look low in the west after sunset (magnitude {Magnitude:0.0}).",
            EventKind.GreatestWestern => $"Farthest from the Sun in the morning sky: look low in the east before sunrise (magnitude {Magnitude:0.0}).",
            _ => "A close pairing (conjunction) of two planets; a lovely sight in binoculars.",
        };
    }

    /// <summary>
    /// Planet events between two times: oppositions and conjunctions with the Sun (Mars, Jupiter, Saturn), inferior
    /// and superior conjunctions and greatest elongations (Mercury, Venus), and planets passing within
    /// <paramref name="pairWithin"/>° of each other (not counting pairs within 12° of the Sun).
    /// </summary>
    public static List<SkyEvent> Events(DateTime startUtc, DateTime endUtc, double pairWithin = 3)
    {
        startUtc = Utc(startUtc); endUtc = Utc(endUtc);
        var list = new List<SkyEvent>();
        var step = TimeSpan.FromDays(1);
        var from = startUtc - 2 * step;
        foreach (var p in Enum.GetValues<Planet>())
        {
            bool inner = p is Planet.Mercury or Planet.Venus;
            double E(DateTime t) => Detail(p, t).Elongation;
            for (var t = from; t < endUtc + step; t += step)
            {
                double a = E(t - step), b = E(t), c = E(t + step);
                bool max = b >= a && b > c, min = b <= a && b < c;
                if (!max && !min) continue;
                var best = Search.Minimum(x => max ? -E(x) : E(x), t - step, t + step);
                if (best < startUtc || best >= endUtc) continue;
                var d = Detail(p, best);
                EventKind kind;
                if (inner)
                {
                    if (max) kind = d.East ? EventKind.GreatestEastern : EventKind.GreatestWestern;
                    else kind = d.DistanceAu < d.SunDistanceAu ? EventKind.InferiorConjunction : EventKind.SuperiorConjunction;
                    if (min && d.Elongation > 12) continue; // a shallow dip, not a conjunction
                }
                else
                {
                    if (max && d.Elongation < 150) continue;
                    if (min && d.Elongation > 12) continue;
                    kind = max ? EventKind.Opposition : EventKind.Conjunction;
                }
                if (list.Any(x => x.Planet == p && x.Kind == kind && Math.Abs((x.Utc - best).TotalDays) < 5)) continue;
                list.Add(new SkyEvent(kind, p, best, d.Elongation, d.Magnitude));
            }
        }
        var planets = Enum.GetValues<Planet>();
        for (int i = 0; i < planets.Length; i++)
            for (int j = i + 1; j < planets.Length; j++)
            {
                var (p, q) = (planets[i], planets[j]);
                double S(DateTime t) { var a = Detail(p, t); var b = Detail(q, t); return Separation(a.Ra, a.Dec, b.Ra, b.Dec); }
                for (var t = from; t < endUtc + step; t += step)
                {
                    double a = S(t - step), b = S(t), c = S(t + step);
                    if (!(b <= a && b < c) || b > pairWithin + 1) continue;
                    var best = Search.Minimum(S, t - step, t + step);
                    double sep = S(best);
                    if (best < startUtc || best >= endUtc || sep > pairWithin) continue;
                    var dp = Detail(p, best);
                    if (dp.Elongation < 12) continue;
                    list.Add(new SkyEvent(EventKind.PlanetConjunction, p, best, dp.Elongation, Math.Min(dp.Magnitude, Detail(q, best).Magnitude), q, sep));
                }
            }
        return list.OrderBy(e => e.Utc).ToList();
    }

    /// <summary>A stretch of days when a planet can be seen, and when in the night.</summary>
    public sealed record Window(Planet Planet, DateOnly From, DateOnly To, string When, double BrightestMagnitude);

    /// <summary>
    /// When a planet can be seen in the coming <paramref name="days"/> ("when can I see Mars?"): sampled every
    /// <paramref name="stepDays"/> days, a planet counts as seen in the evening when it's 5° or more up 40 minutes
    /// after sunset (Mercury: 8°), in the morning likewise 40 minutes before sunrise, and through the night when it's
    /// up at local midnight too.
    /// </summary>
    public static List<Window> Windows(Planet p, DateOnly from, int days, GeoPoint at, TimeZoneInfo tz, int stepDays = 3)
    {
        var samples = new List<(DateOnly Date, string? When, double Mag)>();
        double minAlt = p == Planet.Mercury ? 8 : 5;
        for (int i = 0; i <= days; i += stepDays)
        {
            var date = from.AddDays(i);
            var (start, _) = LocalDay.Range(date, tz);
            var noon = start.AddHours(12);
            var a0 = Astro.Sun(date, at.Latitude, at.Longitude);
            var a1 = Astro.Sun(date.AddDays(1), at.Latitude, at.Longitude);
            if (a0.Set is not { } set || a1.Rise is not { } rise) { samples.Add((date, null, double.NaN)); continue; }
            double Alt(DateTime t) { var pos = Position(p, t); return Horizontal(pos.Ra, pos.Dec, t, at.Latitude, at.Longitude).Alt; }
            var evening = set.AddMinutes(40);
            var morning = rise.AddMinutes(-40);
            var midnight = evening + (morning - evening) / 2;
            bool ev = Alt(evening) >= minAlt && Ephemeris.SunAltitude(evening, at.Latitude, at.Longitude) < -4;
            bool mo = Alt(morning) >= minAlt && Ephemeris.SunAltitude(morning, at.Latitude, at.Longitude) < -4;
            bool mid = Alt(midnight) >= minAlt;
            string? when = ev && mo ? (mid ? "All night" : "Evening and morning") : ev ? (mid ? "Evening until late" : "Evening") : mo ? (mid ? "From late evening" : "Morning") : mid ? "Around midnight" : null;
            samples.Add((date, when, Detail(p, noon).Magnitude));
        }
        var result = new List<Window>();
        int k = 0;
        while (k < samples.Count)
        {
            if (samples[k].When is null) { k++; continue; }
            int j = k;
            while (j + 1 < samples.Count && samples[j + 1].When is not null) j++;
            // Name the stretch by its most common part of the night.
            var when = samples.Skip(k).Take(j - k + 1).GroupBy(x => Simplify(x.When!)).OrderByDescending(g => g.Count()).First().Key;
            result.Add(new Window(p, samples[k].Date, samples[j].Date, when, samples.Skip(k).Take(j - k + 1).Min(x => x.Mag)));
            k = j + 1;
        }
        return result;

        static string Simplify(string w) => w switch { "Evening until late" => "Evening", "From late evening" => "Late night to dawn", "Evening and morning" => "All night", "Around midnight" => "Late night", _ => w };
    }

    /// <summary>How a planet does tonight at a place.</summary>
    public sealed record Tonight(Planet Planet, bool Visible, string When, DateTime? BestUtc, double BestAltitude, double BestAzimuth, DateTime? RiseUtc, DateTime? SetUtc, double Elongation);

    /// <summary>
    /// The bright planets tonight: from the end of civil twilight this evening to its start tomorrow morning, a
    /// planet counts as visible when it's at least 5° up while the Sun is 6° or more below the horizon (Mercury
    /// needs 8° and the sky darker than −8°: it's always low in twilight). "Evening", "Morning", "Most of the night".
    /// </summary>
    public static List<Tonight> Night(DateOnly date, GeoPoint at, TimeZoneInfo tz)
    {
        var (start, _) = LocalDay.Range(date, tz);
        var from = start.AddHours(12);
        var to = from.AddHours(24);
        var result = new List<Tonight>();
        foreach (var p in Enum.GetValues<Planet>())
        {
            double minAlt = p == Planet.Mercury ? 8 : 5, sunLimit = p == Planet.Mercury ? -8 : -6;
            DateTime? best = null, firstSeen = null, lastSeen = null;
            double bestAlt = -90, bestAz = 0;
            int darkSamples = 0, seenSamples = 0;
            DateTime? darkStart = null, darkEnd = null;
            for (var t = from; t <= to; t = t.AddMinutes(10))
            {
                if (Ephemeris.SunAltitude(t, at.Latitude, at.Longitude) > sunLimit) continue;
                darkSamples++;
                darkStart ??= t;
                darkEnd = t;
                var pos = Position(p, t);
                var (alt, az) = Horizontal(pos.Ra, pos.Dec, t, at.Latitude, at.Longitude);
                if (alt < minAlt) continue;
                seenSamples++;
                firstSeen ??= t;
                lastSeen = t;
                if (alt > bestAlt) { bestAlt = alt; bestAz = az; best = t; }
            }
            double F(DateTime t) { var pos = Position(p, t); return Horizontal(pos.Ra, pos.Dec, t, at.Latitude, at.Longitude).Alt + 0.5667; }
            var c = Search.Crossings(F, from, to, TimeSpan.FromMinutes(30));
            DateTime? rise = c.Where(x => x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault();
            DateTime? set = c.Where(x => !x.Rising).Select(x => (DateTime?)x.Utc).FirstOrDefault();
            double elong = Position(p, from.AddHours(6)).Elongation;
            string when = "Not visible tonight";
            if (seenSamples > 0 && darkStart is { } ds && darkEnd is { } de)
            {
                var mid = ds + (de - ds) / 2;
                bool evening = firstSeen <= ds.AddMinutes(30), morning = lastSeen >= de.AddMinutes(-30);
                when = seenSamples >= darkSamples * 0.75 ? "Most of the night"
                    : evening && !morning ? "Evening"
                    : morning && !evening ? "Before dawn"
                    : lastSeen <= mid ? "Evening" : firstSeen >= mid ? "Before dawn" : "Late evening";
            }
            result.Add(new Tonight(p, seenSamples > 0, when, best, bestAlt, bestAz, rise, set, elong));
        }
        return result;
    }

    /// <summary>"SW" for an azimuth.</summary>
    public static string Compass(double az) => new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[(int)Math.Round(Norm(az) / 45) % 8];
}

/// <summary>A yearly meteor shower (International Meteor Organization's working list; peaks vary by a day or so).</summary>
public sealed record MeteorShower(string Name, int PeakMonth, int PeakDay, int StartMonth, int StartDay, int EndMonth, int EndDay, int Zhr, string Parent, string Radiant, string BestFrom, double RadiantDec);

public static class MeteorShowers
{
    public static IReadOnlyList<MeteorShower> All { get; } = new MeteorShower[]
    {
        new("Quadrantids", 1, 3, 12, 28, 1, 12, 80, "Asteroid 2003 EH1", "Boötes", "Northern Hemisphere", 49),
        new("Lyrids", 4, 22, 4, 14, 4, 30, 18, "Comet C/1861 G1 Thatcher", "Lyra", "Northern Hemisphere", 33),
        new("Eta Aquariids", 5, 6, 4, 19, 5, 28, 50, "Comet 1P/Halley", "Aquarius", "Southern Hemisphere and tropics", -1),
        new("Southern Delta Aquariids", 7, 30, 7, 12, 8, 23, 25, "Comet 96P/Machholz", "Aquarius", "Southern Hemisphere", -16),
        new("Perseids", 8, 12, 7, 17, 8, 24, 100, "Comet 109P/Swift–Tuttle", "Perseus", "Northern Hemisphere", 58),
        new("Draconids", 10, 8, 10, 6, 10, 10, 10, "Comet 21P/Giacobini–Zinner", "Draco", "Northern Hemisphere (evening)", 54),
        new("Orionids", 10, 21, 10, 2, 11, 7, 20, "Comet 1P/Halley", "Orion", "Both hemispheres", 16),
        new("Southern Taurids", 10, 10, 9, 10, 11, 20, 5, "Comet 2P/Encke", "Taurus", "Both hemispheres", 9),
        new("Northern Taurids", 11, 12, 10, 20, 12, 10, 5, "Comet 2P/Encke", "Taurus", "Both hemispheres", 22),
        new("Leonids", 11, 17, 11, 6, 11, 30, 15, "Comet 55P/Tempel–Tuttle", "Leo", "Both hemispheres", 22),
        new("Geminids", 12, 14, 12, 4, 12, 20, 150, "Asteroid 3200 Phaethon", "Gemini", "Both hemispheres (best in the north)", 33),
        new("Ursids", 12, 22, 12, 17, 12, 26, 10, "Comet 8P/Tuttle", "Ursa Minor", "Northern Hemisphere", 75),
    };

    /// <summary>The next peaks from a date (each shower once, in date order), with the Moon's light on that night (0–1).</summary>
    public static List<(MeteorShower Shower, DateOnly Peak, double MoonLight)> Upcoming(DateOnly from, TimeZoneInfo tz)
    {
        var list = new List<(MeteorShower, DateOnly, double)>();
        foreach (var s in All)
        {
            var peak = new DateOnly(from.Year, s.PeakMonth, s.PeakDay);
            if (peak < from) peak = peak.AddYears(1);
            var (start, _) = LocalDay.Range(peak, tz);
            double light = MoonInfo.At(start.AddHours(24)).Illumination; // the night of the peak (local midnight after it)
            list.Add((s, peak, light));
        }
        return list.OrderBy(x => x.Item2).ToList();
    }
}
