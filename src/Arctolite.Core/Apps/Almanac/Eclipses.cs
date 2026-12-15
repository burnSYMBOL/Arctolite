using static Arctolite.Core.Apps.Almanac.AstroMath;

namespace Arctolite.Core.Apps.Almanac;

public enum EclipseKind { Solar, Lunar }
public enum EclipseType { Partial, Annular, Total, Hybrid, Penumbral }

/// <summary>
/// An eclipse found by Meeus' method (Astronomical Algorithms ch. 54): from each new or full moon whose argument of
/// latitude F puts the Moon near a node, the time of greatest eclipse, γ (the shadow axis' least distance from the
/// Earth's centre, in Earth radii) and u (the umbral cone's radius in the fundamental plane).
/// </summary>
public sealed record Eclipse(
    EclipseKind Kind, EclipseType Type, DateTime GreatestUtc, double Gamma, double U, double Magnitude,
    double PenumbralMagnitude, TimeSpan PartialSemiDuration, TimeSpan TotalSemiDuration, TimeSpan PenumbralSemiDuration)
{
    /// <summary>The matching row of NASA's catalogue (regions, Saros), when the eclipse is in the bundled table.</summary>
    public NasaEclipse? Nasa => NasaEclipses.Match(this);

    public string TypeName => Type switch
    {
        EclipseType.Total => "Total", EclipseType.Annular => "Annular", EclipseType.Hybrid => "Hybrid", EclipseType.Penumbral => "Penumbral", _ => "Partial",
    } + (Kind == EclipseKind.Solar ? " solar eclipse" : " lunar eclipse");
}

public static class Eclipses
{
    /// <summary>Every solar and lunar eclipse between two times, in order.</summary>
    public static List<Eclipse> Between(DateTime startUtc, DateTime endUtc, bool solar = true, bool lunar = true)
    {
        startUtc = Utc(startUtc);
        endUtc = Utc(endUtc);
        var list = new List<Eclipse>();
        int k0 = (int)Math.Floor((Year(startUtc) - 2000) * 12.3685) - 1, k1 = (int)Math.Ceiling((Year(endUtc) - 2000) * 12.3685) + 1;
        for (int k = k0; k <= k1; k++)
        {
            if (solar && Compute(k, false) is { } s && s.GreatestUtc >= startUtc && s.GreatestUtc < endUtc) list.Add(s);
            if (lunar && Compute(k + 0.5, true) is { } l && l.GreatestUtc >= startUtc && l.GreatestUtc < endUtc) list.Add(l);
        }
        return list.OrderBy(e => e.GreatestUtc).ToList();
    }

    /// <summary>The eclipse at lunation <paramref name="k"/> (integer: new moon; +0.5: full moon), or null.</summary>
    public static Eclipse? Compute(double k, bool lunar)
    {
        double t = k / 1236.85, t2 = t * t, t3 = t2 * t, t4 = t3 * t;
        double f = 160.7108 + 390.67050284 * k - 0.0016118 * t2 - 0.00000227 * t3 + 0.000000011 * t4;
        if (Math.Abs(Sin(f)) > 0.36) return null;
        double jde = 2451550.09766 + 29.530588861 * k + 0.00015437 * t2 - 0.000000150 * t3 + 0.00000000073 * t4;
        double m = 2.5534 + 29.10535670 * k - 0.0000014 * t2 - 0.00000011 * t3;
        double mp = 201.5643 + 385.81693528 * k + 0.0107582 * t2 + 0.00001238 * t3 - 0.000000058 * t4;
        double om = 124.7746 - 1.56375588 * k + 0.0020672 * t2 + 0.00000215 * t3;
        double e = 1 - 0.002516 * t - 0.0000074 * t2;
        double f1 = f - 0.02665 * Sin(om);
        double a1 = 299.77 + 0.107408 * k - 0.009173 * t2;

        double c = (lunar ? -0.4065 : -0.4075) * Sin(mp) + (lunar ? 0.1727 : 0.1721) * e * Sin(m)
            + 0.0161 * Sin(2 * mp) - 0.0097 * Sin(2 * f1) + 0.0073 * e * Sin(mp - m) - 0.0050 * e * Sin(mp + m)
            - 0.0023 * Sin(mp - 2 * f1) + 0.0021 * e * Sin(2 * m) + 0.0012 * Sin(mp + 2 * f1) + 0.0006 * e * Sin(2 * mp + m)
            - 0.0004 * Sin(3 * mp) - 0.0003 * e * Sin(m + 2 * f1) + 0.0003 * Sin(a1) - 0.0002 * e * Sin(m - 2 * f1)
            - 0.0002 * e * Sin(2 * mp - m) - 0.0002 * Sin(om);
        double greatest = jde + c;

        double p = 0.2070 * e * Sin(m) + 0.0024 * e * Sin(2 * m) - 0.0392 * Sin(mp) + 0.0116 * Sin(2 * mp) - 0.0073 * e * Sin(mp + m) + 0.0067 * e * Sin(mp - m) + 0.0118 * Sin(2 * f1);
        double q = 5.2207 - 0.0048 * e * Cos(m) + 0.0020 * e * Cos(2 * m) - 0.3299 * Cos(mp) - 0.0060 * e * Cos(mp + m) + 0.0041 * e * Cos(mp - m);
        double w = Math.Abs(Cos(f1));
        double gamma = (p * Cos(f1) + q * Sin(f1)) * (1 - 0.0048 * w);
        double u = 0.0059 + 0.0046 * e * Cos(m) - 0.0182 * Cos(mp) + 0.0004 * Cos(2 * mp) - 0.0005 * Cos(m + mp);
        double ag = Math.Abs(gamma);
        var when = FromJde(greatest);

        if (!lunar)
        {
            if (ag > 1.5433 + u) return null;
            EclipseType type;
            double mag;
            if (ag < 0.9972 + Math.Abs(u) && ag >= 0.9972)
            {
                // Non-central: the umbral cone's edge touches the Earth near a pole while its axis misses.
                type = u < 0 ? EclipseType.Total : EclipseType.Annular;
                mag = double.NaN;
            }
            else if (ag < 0.9972)
            {
                if (u < 0) type = EclipseType.Total;
                else if (u > 0.0047) type = EclipseType.Annular;
                else type = u < 0.00464 * Math.Sqrt(1 - gamma * gamma) ? EclipseType.Hybrid : EclipseType.Annular;
                mag = double.NaN; // central: the magnitude depends on the place on the path
            }
            else
            {
                type = EclipseType.Partial;
                mag = (1.5433 + u - ag) / (0.5461 + 2 * u);
            }
            return new Eclipse(EclipseKind.Solar, type, when, gamma, u, mag, double.NaN, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
        }

        double penMag = (1.5573 + u - ag) / 0.5450;
        double umbMag = (1.0128 - u - ag) / 0.5450;
        // Meeus' magnitudes are approximate (±0.01): a grazing penumbral eclipse can come out a hair below zero
        // (NASA lists 2027 Jul 18 at 0.001). It's invisible to the eye either way; it's listed for completeness.
        if (penMag <= -0.01) return null;
        penMag = Math.Max(penMag, 0.001);
        double n = 0.5458 + 0.0400 * Cos(mp);
        TimeSpan Semi(double r) => r > ag ? TimeSpan.FromMinutes(60 / n * Math.Sqrt(r * r - gamma * gamma)) : TimeSpan.Zero;
        var lt = umbMag <= 0 ? EclipseType.Penumbral : umbMag >= 1 ? EclipseType.Total : EclipseType.Partial;
        return new Eclipse(EclipseKind.Lunar, lt, when, gamma, u, umbMag, penMag, Semi(1.0128 - u), Semi(0.4678 - u), Semi(1.5573 + u));
    }

    // ───────── seen from a place ─────────

    public enum Visibility { Yes, Partly, No }

    /// <summary>
    /// A lunar eclipse from a place: Yes when the Moon is up at greatest eclipse, Partly when it's up for some of the
    /// eclipse (rising or setting during it), No when it's below the horizon throughout. The Moon's altitude at
    /// greatest eclipse comes too.
    /// </summary>
    public static (Visibility Visible, double AltitudeAtGreatest) LunarVisibility(Eclipse e, GeoPoint at)
    {
        double Alt(DateTime t) => Ephemeris.MoonAltitude(t, at.Latitude, at.Longitude);
        double h = Alt(e.GreatestUtc);
        // The upper limb with refraction clears the horizon at about −0.8° true altitude of the centre.
        if (h > -0.8) return (Visibility.Yes, h);
        // The part worth seeing: the umbral phases when there are any, else the penumbral eclipse.
        var half = e.Type == EclipseType.Penumbral ? e.PenumbralSemiDuration : e.PartialSemiDuration;
        for (var t = e.GreatestUtc - half; t <= e.GreatestUtc + half; t = t.AddMinutes(5))
            if (Alt(t) > -0.8) return (Visibility.Partly, h);
        return (Visibility.No, h);
    }

    /// <summary>A solar eclipse from a place (computed from the Sun's and the Moon's places; within a few percent).</summary>
    public sealed record LocalSolar(bool Visible, double Magnitude, double Obscuration, DateTime? MaxUtc, DateTime? StartUtc, DateTime? EndUtc, double SunAltitudeAtMax, bool Central);

    public static LocalSolar SolarFromPlace(Eclipse e, GeoPoint at)
    {
        (double Sep, double Rs, double Rm, double Alt) State(DateTime t)
        {
            var s = Ephemeris.Sun(t);
            var m = Ephemeris.Moon(t);
            var (mra, mdec) = AstroMath.Topocentric(m.Ra, m.Dec, m.DistanceEarthRadii, t, at.Latitude, at.Longitude);
            var (alt, _) = Horizontal(s.Ra, s.Dec, t, at.Latitude, at.Longitude);
            double sep = Separation(s.Ra, s.Dec, mra, mdec);
            double rs = 959.63 / 3600 / s.DistanceAu;
            // Topocentric distance is shorter by about R⊕·sin(alt): the Moon looks a little bigger when high.
            double rm = Asin(1737.4 / (m.DistanceKm - EarthRadiusKm * Sin(Math.Max(alt, 0))));
            return (sep, rs, rm, alt);
        }
        var from = e.GreatestUtc.AddHours(-4);
        var to = e.GreatestUtc.AddHours(4);
        double Overlap(DateTime t) { var x = State(t); return x.Rs + x.Rm - x.Sep; }
        var contacts = Search.Crossings(Overlap, from, to, TimeSpan.FromMinutes(4));
        DateTime? start = contacts.FirstOrDefault(c => c.Rising).Utc is var s0 && s0 != default ? s0 : null;
        DateTime? end = contacts.LastOrDefault(c => !c.Rising).Utc is var e0 && e0 != default ? e0 : null;
        if (start is null || end is null) return new LocalSolar(false, 0, 0, null, null, null, double.NaN, false);
        var max = Search.Minimum(t => State(t).Sep - State(t).Rs - State(t).Rm, start.Value, end.Value);
        var st = State(max);
        // Only what happens with the Sun up counts: if it's down at maximum, use the best moment while it's up.
        if (st.Alt < SunTimes.RiseAltitude)
        {
            DateTime? best = null;
            double bestOverlap = 0;
            for (var t = start.Value; t <= end.Value; t = t.AddMinutes(2))
            {
                var x = State(t);
                if (x.Alt >= SunTimes.RiseAltitude && x.Rs + x.Rm - x.Sep > bestOverlap) { bestOverlap = x.Rs + x.Rm - x.Sep; best = t; }
            }
            if (best is null) return new LocalSolar(false, 0, 0, max, start, end, st.Alt, false);
            max = best.Value;
            st = State(max);
        }
        double magnitude = (st.Rs + st.Rm - st.Sep) / (2 * st.Rs);
        return new LocalSolar(true, magnitude, Obscuration(st.Rs, st.Rm, st.Sep), max, start, end, st.Alt, st.Sep < Math.Abs(st.Rm - st.Rs));
    }

    /// <summary>The fraction of the Sun's disc (radius <paramref name="rs"/>) covered by the Moon's (radius <paramref name="rm"/>) at a centre distance.</summary>
    public static double Obscuration(double rs, double rm, double d)
    {
        if (d >= rs + rm) return 0;
        if (d <= Math.Abs(rm - rs)) return rm >= rs ? 1 : rm * rm / (rs * rs);
        double a = rs * rs * Math.Acos((d * d + rs * rs - rm * rm) / (2 * d * rs));
        double b = rm * rm * Math.Acos((d * d + rm * rm - rs * rs) / (2 * d * rm));
        double c = 0.5 * Math.Sqrt((-d + rs + rm) * (d + rs - rm) * (d - rs + rm) * (d + rs + rm));
        return Math.Clamp((a + b - c) / (Math.PI * rs * rs), 0, 1);
    }
}
