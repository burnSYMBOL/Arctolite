namespace Arctolite.Core.Apps.Almanac;

// Pure maths, no I/O: everything here is unit-tested on any OS.

/// <summary>Angles in degrees, times as UTC <see cref="DateTime"/>s or Julian days.</summary>
public static class AstroMath
{
    public const double Rad = Math.PI / 180, Deg = 180 / Math.PI;
    public const double EarthRadiusKm = 6378.14, AuKm = 149597870.7;

    public static double Sin(double d) => Math.Sin(d * Rad);
    public static double Cos(double d) => Math.Cos(d * Rad);
    public static double Tan(double d) => Math.Tan(d * Rad);
    public static double Asin(double x) => Math.Asin(Math.Clamp(x, -1, 1)) * Deg;
    public static double Acos(double x) => Math.Acos(Math.Clamp(x, -1, 1)) * Deg;
    public static double Atan2(double y, double x) => Math.Atan2(y, x) * Deg;

    /// <summary>An angle in 0…360.</summary>
    public static double Norm(double d) { d %= 360; return d < 0 ? d + 360 : d; }

    /// <summary>An angle in −180…180.</summary>
    public static double Signed(double d) { d = Norm(d); return d > 180 ? d - 360 : d; }

    static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The Julian day of a UTC time (treated as UT).</summary>
    public static double Jd(DateTime utc) => 2451545.0 + (Utc(utc) - J2000).Ticks / (double)TimeSpan.TicksPerDay;

    public static DateTime FromJd(double jd) => J2000.AddTicks((long)Math.Round((jd - 2451545.0) * TimeSpan.TicksPerDay));

    /// <summary>A time as UTC (local times are converted, unspecified ones are taken as UTC).</summary>
    public static DateTime Utc(DateTime t) => t.Kind switch
    {
        DateTimeKind.Utc => t,
        DateTimeKind.Local => t.ToUniversalTime(),
        _ => DateTime.SpecifyKind(t, DateTimeKind.Utc),
    };

    /// <summary>
    /// ΔT = TT − UT in seconds. Measured values to 2025 (about 69 s, nearly flat since 2017); the Earth's rotation
    /// hasn't been slowing lately, so later years keep 69.3 s (the error is a few seconds at most in the 2030s).
    /// </summary>
    public static double DeltaT(double year)
    {
        if (year >= 2020) return 69.3;
        if (year >= 2005) return 64.7 + (year - 2005) * 0.31;
        if (year >= 1986) { double t = year - 2000; return 63.86 + 0.3345 * t - 0.060374 * t * t + 0.0017275 * t * t * t + 0.000651814 * t * t * t * t + 0.00002373599 * t * t * t * t * t; }
        if (year >= 1961) { double t = year - 1975; return 45.45 + 1.067 * t - t * t / 260 - t * t * t / 718; }
        return 32 * Math.Pow((year - 1820) / 100, 2) - 20; // long-term parabola (only for very old dates)
    }

    public static double Year(DateTime utc) => utc.Year + (utc.DayOfYear - 0.5) / 365.25;

    /// <summary>Julian centuries of Terrestrial Time since J2000 for a UTC time.</summary>
    public static double T(DateTime utc) => (Jd(utc) + DeltaT(Year(utc)) / 86400 - 2451545.0) / 36525;

    /// <summary>A TT Julian day (as in Meeus' formulas) to UTC.</summary>
    public static DateTime FromJde(double jde)
    {
        var approx = FromJd(jde);
        return approx.AddSeconds(-DeltaT(Year(approx)));
    }

    /// <summary>Greenwich mean sidereal time in degrees (Meeus 12.4).</summary>
    public static double Gmst(DateTime utc)
    {
        double jd = Jd(utc), t = (jd - 2451545.0) / 36525;
        return Norm(280.46061837 + 360.98564736629 * (jd - 2451545.0) + 0.000387933 * t * t - t * t * t / 38710000);
    }

    /// <summary>Nutation in longitude and obliquity (degrees; Meeus ch. 22, the 0.5″ version).</summary>
    public static (double Dpsi, double Deps) Nutation(double t)
    {
        double om = 125.04452 - 1934.136261 * t, l = 280.4665 + 36000.7698 * t, lp = 218.3165 + 481267.8813 * t;
        double dpsi = -17.20 * Sin(om) - 1.32 * Sin(2 * l) - 0.23 * Sin(2 * lp) + 0.21 * Sin(2 * om);
        double deps = 9.20 * Cos(om) + 0.57 * Cos(2 * l) + 0.10 * Cos(2 * lp) - 0.09 * Cos(2 * om);
        return (dpsi / 3600, deps / 3600);
    }

    /// <summary>Mean obliquity of the ecliptic (Meeus 22.2).</summary>
    public static double MeanObliquity(double t) => 23.4392911 - (46.8150 * t + 0.00059 * t * t - 0.001813 * t * t * t) / 3600;

    /// <summary>Ecliptic (of date) to equatorial: right ascension and declination in degrees.</summary>
    public static (double Ra, double Dec) ToEquatorial(double lon, double lat, double obliquity)
    {
        double ra = Atan2(Sin(lon) * Cos(obliquity) - Tan(lat) * Sin(obliquity), Cos(lon));
        double dec = Asin(Sin(lat) * Cos(obliquity) + Cos(lat) * Sin(obliquity) * Sin(lon));
        return (Norm(ra), dec);
    }

    /// <summary>Altitude and azimuth (from north through east) of a body for an observer; no refraction.</summary>
    public static (double Alt, double Az) Horizontal(double ra, double dec, DateTime utc, double lat, double lon)
    {
        double h = HourAngle(ra, utc, lon);
        double alt = Asin(Sin(lat) * Sin(dec) + Cos(lat) * Cos(dec) * Cos(h));
        double az = Atan2(-Sin(h) * Cos(dec), Cos(lat) * Sin(dec) - Sin(lat) * Cos(dec) * Cos(h));
        return (alt, Norm(az));
    }

    /// <summary>The local hour angle (degrees, −180…180) of a right ascension.</summary>
    public static double HourAngle(double ra, DateTime utc, double lon) => Signed(Gmst(utc) + lon - ra);

    /// <summary>The parallactic angle q (Meeus 14.1): the tilt between "up" and celestial north at a body.</summary>
    public static double ParallacticAngle(double ra, double dec, DateTime utc, double lat, double lon)
    {
        double h = HourAngle(ra, utc, lon);
        return Atan2(Sin(h), Tan(lat) * Cos(dec) - Sin(dec) * Cos(h));
    }

    /// <summary>
    /// Geocentric to topocentric place for a body <paramref name="distanceEarthRadii"/> away (Meeus ch. 40), at sea
    /// level. Only the Moon's parallax (up to 1°) matters; the Sun's is 9″.
    /// </summary>
    public static (double Ra, double Dec) Topocentric(double ra, double dec, double distanceEarthRadii, DateTime utc, double lat, double lon)
    {
        double u = Math.Atan(0.99664719 * Tan(lat)) * Deg;
        double rhoSin = 0.99664719 * Sin(u), rhoCos = Cos(u);
        double sinPi = 1 / distanceEarthRadii;
        double h = HourAngle(ra, utc, lon);
        double dRa = Atan2(-rhoCos * sinPi * Sin(h), Cos(dec) - rhoCos * sinPi * Cos(h));
        double dec2 = Atan2((Sin(dec) - rhoSin * sinPi) * Cos(dRa), Cos(dec) - rhoCos * sinPi * Cos(h));
        return (Norm(ra + dRa), dec2);
    }

    /// <summary>The angle between two points on the sky (degrees).</summary>
    public static double Separation(double ra1, double dec1, double ra2, double dec2) =>
        Acos(Sin(dec1) * Sin(dec2) + Cos(dec1) * Cos(dec2) * Cos(ra1 - ra2));

    /// <summary>Atmospheric refraction (degrees) to add to a true altitude (Sæmundsson; standard air).</summary>
    public static double Refraction(double alt) => alt < -1.9 ? 0 : 1.02 / Math.Tan((alt + 10.3 / (alt + 5.11)) * Rad) / 60;
}

/// <summary>Where the Sun is (Meeus ch. 25, "low accuracy": about 0.01°).</summary>
public readonly record struct SunPosition(double Longitude, double Ra, double Dec, double DistanceAu);

/// <summary>Where the Moon is (Meeus ch. 47): apparent ecliptic place of date, equatorial place, distance.</summary>
public readonly record struct MoonPosition(double Longitude, double Latitude, double Ra, double Dec, double DistanceKm)
{
    public double DistanceEarthRadii => DistanceKm / AstroMath.EarthRadiusKm;
    /// <summary>Horizontal parallax in degrees.</summary>
    public double Parallax => AstroMath.Asin(AstroMath.EarthRadiusKm / DistanceKm);
    /// <summary>Apparent radius in degrees (geocentric).</summary>
    public double SemiDiameter => AstroMath.Asin(1737.4 / DistanceKm);
}

public static class Ephemeris
{
    // ───────── Sun ─────────

    public static SunPosition Sun(DateTime utc)
    {
        double t = AstroMath.T(utc);
        double l0 = 280.46646 + 36000.76983 * t + 0.0003032 * t * t;
        double m = 357.52911 + 35999.05029 * t - 0.0001537 * t * t;
        double e = 0.016708634 - 0.000042037 * t - 0.0000001267 * t * t;
        double c = (1.914602 - 0.004817 * t - 0.000014 * t * t) * AstroMath.Sin(m) + (0.019993 - 0.000101 * t) * AstroMath.Sin(2 * m) + 0.000289 * AstroMath.Sin(3 * m);
        double trueLon = l0 + c, v = m + c;
        double r = 1.000001018 * (1 - e * e) / (1 + e * AstroMath.Cos(v));
        var (dpsi, deps) = AstroMath.Nutation(t);
        double lambda = AstroMath.Norm(trueLon - 0.00569 + dpsi); // aberration + nutation
        double eps = AstroMath.MeanObliquity(t) + deps;
        var (ra, dec) = AstroMath.ToEquatorial(lambda, 0, eps);
        return new SunPosition(lambda, ra, dec, r);
    }

    // ───────── Moon ─────────

    // Meeus table 47.A: multiples of D, M, M', F; Σl (1e-6°); Σr (1e-3 km).
    static readonly int[,] LonDist =
    {
        { 0, 0, 1, 0, 6288774, -20905355 }, { 2, 0, -1, 0, 1274027, -3699111 }, { 2, 0, 0, 0, 658314, -2955968 }, { 0, 0, 2, 0, 213618, -569925 },
        { 0, 1, 0, 0, -185116, 48888 }, { 0, 0, 0, 2, -114332, -3149 }, { 2, 0, -2, 0, 58793, 246158 }, { 2, -1, -1, 0, 57066, -152138 },
        { 2, 0, 1, 0, 53322, -170733 }, { 2, -1, 0, 0, 45758, -204586 }, { 0, 1, -1, 0, -40923, -129620 }, { 1, 0, 0, 0, -34720, 108743 },
        { 0, 1, 1, 0, -30383, 104755 }, { 2, 0, 0, -2, 15327, 10321 }, { 0, 0, 1, 2, -12528, 0 }, { 0, 0, 1, -2, 10980, 79661 },
        { 4, 0, -1, 0, 10675, -34782 }, { 0, 0, 3, 0, 10034, -23210 }, { 4, 0, -2, 0, 8548, -21636 }, { 2, 1, -1, 0, -7888, 24208 },
        { 2, 1, 0, 0, -6766, 30824 }, { 1, 0, -1, 0, -5163, -8379 }, { 1, 1, 0, 0, 4987, -16675 }, { 2, -1, 1, 0, 4036, -12831 },
        { 2, 0, 2, 0, 3994, -10445 }, { 4, 0, 0, 0, 3861, -11650 }, { 2, 0, -3, 0, 3665, 14403 }, { 0, 1, -2, 0, -2689, -7003 },
        { 2, 0, -1, 2, -2602, 0 }, { 2, -1, -2, 0, 2390, 10056 }, { 1, 0, 1, 0, -2348, 6322 }, { 2, -2, 0, 0, 2236, -9884 },
        { 0, 1, 2, 0, -2120, 5751 }, { 0, 2, 0, 0, -2069, 0 }, { 2, -2, -1, 0, 2048, -4950 }, { 2, 0, 1, -2, -1773, 4130 },
        { 2, 0, 0, 2, -1595, 0 }, { 4, -1, -1, 0, 1215, -3958 }, { 0, 0, 2, 2, -1110, 0 }, { 3, 0, -1, 0, -892, 3258 },
        { 2, 1, 1, 0, -810, 2616 }, { 4, -1, -2, 0, 759, -1897 }, { 0, 2, -1, 0, -713, -2117 }, { 2, 2, -1, 0, -700, 2354 },
        { 2, 1, -2, 0, 691, 0 }, { 2, -1, 0, -2, 596, 0 }, { 4, 0, 1, 0, 549, -1423 }, { 0, 0, 4, 0, 537, -1117 },
        { 4, -1, 0, 0, 520, -1571 }, { 1, 0, -2, 0, -487, -1739 }, { 2, 1, 0, -2, -399, 0 }, { 0, 0, 2, -2, -381, -4421 },
        { 1, 1, 1, 0, 351, 0 }, { 3, 0, -2, 0, -340, 0 }, { 4, 0, -3, 0, 330, 0 }, { 2, -1, 2, 0, 327, 0 },
        { 0, 2, 1, 0, -323, 1165 }, { 1, 1, -1, 0, 299, 0 }, { 2, 0, 3, 0, 294, 0 }, { 2, 0, -1, -2, 0, 8752 },
    };

    // Meeus table 47.B: multiples of D, M, M', F; Σb (1e-6°). The 30 largest terms.
    static readonly int[,] Lat =
    {
        { 0, 0, 0, 1, 5128122 }, { 0, 0, 1, 1, 280602 }, { 0, 0, 1, -1, 277693 }, { 2, 0, 0, -1, 173237 }, { 2, 0, -1, 1, 55413 },
        { 2, 0, -1, -1, 46271 }, { 2, 0, 0, 1, 32573 }, { 0, 0, 2, 1, 17198 }, { 2, 0, 1, -1, 9266 }, { 0, 0, 2, -1, 8822 },
        { 2, -1, 0, -1, 8216 }, { 2, 0, -2, -1, 4324 }, { 2, 0, 1, 1, 4200 }, { 2, 1, 0, -1, -3359 }, { 2, -1, -1, 1, 2463 },
        { 2, -1, 0, 1, 2211 }, { 2, -1, -1, -1, 2065 }, { 0, 1, -1, -1, -1870 }, { 4, 0, -1, -1, 1828 }, { 0, 1, 0, 1, -1794 },
        { 0, 0, 0, 3, -1749 }, { 0, 1, -1, 1, -1565 }, { 1, 0, 0, 1, -1491 }, { 0, 1, 1, 1, -1475 }, { 0, 1, 1, -1, -1410 },
        { 0, 1, 0, -1, -1344 }, { 1, 0, 0, -1, -1335 }, { 0, 0, 3, 1, 1107 }, { 4, 0, 0, -1, 1021 }, { 4, 0, -1, 1, 833 },
    };

    public static MoonPosition Moon(DateTime utc)
    {
        double t = AstroMath.T(utc), t2 = t * t, t3 = t2 * t, t4 = t3 * t;
        double lp = 218.3164477 + 481267.88123421 * t - 0.0015786 * t2 + t3 / 538841 - t4 / 65194000;
        double d = 297.8501921 + 445267.1114034 * t - 0.0018819 * t2 + t3 / 545868 - t4 / 113065000;
        double m = 357.5291092 + 35999.0502909 * t - 0.0001536 * t2 + t3 / 24490000;
        double mp = 134.9633964 + 477198.8675055 * t + 0.0087414 * t2 + t3 / 69699 - t4 / 14712000;
        double f = 93.2720950 + 483202.0175233 * t - 0.0036539 * t2 - t3 / 3526000 + t4 / 863310000;
        double a1 = 119.75 + 131.849 * t, a2 = 53.09 + 479264.290 * t, a3 = 313.45 + 481266.484 * t;
        double e = 1 - 0.002516 * t - 0.0000074 * t2;

        double sl = 0, sr = 0, sb = 0;
        for (int i = 0; i < LonDist.GetLength(0); i++)
        {
            double arg = LonDist[i, 0] * d + LonDist[i, 1] * m + LonDist[i, 2] * mp + LonDist[i, 3] * f;
            double k = Math.Abs(LonDist[i, 1]) switch { 1 => e, 2 => e * e, _ => 1 };
            sl += LonDist[i, 4] * k * AstroMath.Sin(arg);
            sr += LonDist[i, 5] * k * AstroMath.Cos(arg);
        }
        for (int i = 0; i < Lat.GetLength(0); i++)
        {
            double arg = Lat[i, 0] * d + Lat[i, 1] * m + Lat[i, 2] * mp + Lat[i, 3] * f;
            double k = Math.Abs(Lat[i, 1]) switch { 1 => e, 2 => e * e, _ => 1 };
            sb += Lat[i, 4] * k * AstroMath.Sin(arg);
        }
        sl += 3958 * AstroMath.Sin(a1) + 1962 * AstroMath.Sin(lp - f) + 318 * AstroMath.Sin(a2);
        sb += -2235 * AstroMath.Sin(lp) + 382 * AstroMath.Sin(a3) + 175 * AstroMath.Sin(a1 - f) + 175 * AstroMath.Sin(a1 + f) + 127 * AstroMath.Sin(lp - mp) - 115 * AstroMath.Sin(lp + mp);

        var (dpsi, deps) = AstroMath.Nutation(t);
        double lon = AstroMath.Norm(lp + sl / 1e6 + dpsi);
        double lat = sb / 1e6;
        double dist = 385000.56 + sr / 1000;
        var (ra, dec) = AstroMath.ToEquatorial(lon, lat, AstroMath.MeanObliquity(t) + deps);
        return new MoonPosition(lon, lat, ra, dec, dist);
    }

    /// <summary>The Moon's place seen from a spot on the Earth (parallax applied).</summary>
    public static (double Ra, double Dec) MoonTopocentric(DateTime utc, double lat, double lon)
    {
        var m = Moon(utc);
        return AstroMath.Topocentric(m.Ra, m.Dec, m.DistanceEarthRadii, utc, lat, lon);
    }

    /// <summary>The Sun's true altitude (no refraction) at a place.</summary>
    public static double SunAltitude(DateTime utc, double lat, double lon)
    {
        var s = Sun(utc);
        return AstroMath.Horizontal(s.Ra, s.Dec, utc, lat, lon).Alt;
    }

    /// <summary>The Moon's topocentric true altitude (parallax applied, no refraction).</summary>
    public static double MoonAltitude(DateTime utc, double lat, double lon)
    {
        var (ra, dec) = MoonTopocentric(utc, lat, lon);
        return AstroMath.Horizontal(ra, dec, utc, lat, lon).Alt;
    }
}
