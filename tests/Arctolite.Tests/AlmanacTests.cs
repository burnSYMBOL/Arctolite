using Arctolite.Core.Apps.Almanac;

namespace Arctolite.Tests;

/// <summary>
/// Astronomy against published values: USNO (aa.usno.navy.mil API: rise/set, seasons, phases), JPL Horizons
/// (Moon, Sun and planet places) and NASA/Espenak's eclipse catalogue.
/// </summary>
public class AlmanacTests
{
    static DateTime U(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);
    static TimeZoneInfo Z(double hours) => TimeZoneInfo.CreateCustomTimeZone("UTC" + hours, TimeSpan.FromHours(hours), "UTC" + hours, "UTC" + hours);

    static void Near(string expectedLocal, DateTime? utc, TimeZoneInfo tz, double minutes = 2)
    {
        Assert.NotNull(utc);
        var local = LocalDay.ToLocal(utc!.Value, tz);
        var parts = expectedLocal.Split(':');
        var want = local.Date.AddHours(int.Parse(parts[0])).AddMinutes(int.Parse(parts[1]));
        Assert.True(Math.Abs((local - want).TotalMinutes) <= minutes, $"expected {expectedLocal}, got {local:HH:mm:ss}");
    }

    [Theory]
    // date, lat, lon, UTC offset, sunrise, sunset, civil dawn, civil dusk (USNO)
    [InlineData(2025, 6, 21, 51.5074, -0.1278, 0, "03:43", "20:22", "02:55", "21:09")]
    [InlineData(2025, 12, 21, 40.7128, -74.0060, -5, "07:17", "16:32", "06:46", "17:03")]
    [InlineData(2026, 3, 15, -33.8688, 151.2093, 11, "06:54", "19:14", "06:29", "19:39")]
    [InlineData(2025, 1, 15, 64.1466, -21.9426, 0, "10:54", "16:21", "09:47", "17:28")]
    [InlineData(2026, 12, 5, 47.6062, -122.3321, -8, "07:42", "16:18", "07:06", "16:54")]
    public void Sunrise_and_sunset_match_usno(int y, int m, int d, double lat, double lon, double tz, string rise, string set, string dawn, string dusk)
    {
        var zone = Z(tz);
        var s = SunTimes.Day(new DateOnly(y, m, d), new GeoPoint(lat, lon), zone);
        Near(rise, s.Sunrise, zone);
        Near(set, s.Sunset, zone);
        Near(dawn, s.CivilDawn, zone);
        Near(dusk, s.CivilDusk, zone);
        Assert.True(s.DayLength > TimeSpan.Zero);
        Assert.True(s.NauticalDawn < s.CivilDawn);
        // London in June never gets astronomically dark; Reykjavik in January never gets 6° up (no golden "hour" edge).
        if (s.AstronomicalDawn is { } astro) Assert.True(astro < s.NauticalDawn);
        else Assert.Equal(51.5074, lat);
        if (s.GoldenHourEveningStart is { } golden) Assert.True(golden < s.Sunset);
        else Assert.True(s.NoonAltitude < 6);
    }

    [Theory]
    // moonrise, moonset (USNO); "-" = none that day
    [InlineData(2025, 6, 21, 51.5074, -0.1278, 0, "00:35", "15:54")]
    [InlineData(2025, 12, 21, 40.7128, -74.0060, -5, "08:51", "17:50")]
    [InlineData(2026, 3, 15, -33.8688, 151.2093, 11, "02:32", "17:07")]
    [InlineData(2025, 1, 15, 64.1466, -21.9426, 0, "18:18", "12:11")]
    [InlineData(2026, 12, 5, 47.6062, -122.3321, -8, "04:34", "14:01")]
    public void Moonrise_and_moonset_match_usno(int y, int m, int d, double lat, double lon, double tz, string rise, string set)
    {
        var zone = Z(tz);
        var md = MoonInfo.Day(new DateOnly(y, m, d), new GeoPoint(lat, lon), zone);
        Near(rise, md.Moonrise, zone);
        Near(set, md.Moonset, zone);
    }

    [Fact]
    public void Polar_day_and_night()
    {
        var tromso = new GeoPoint(69.65, 18.96);
        var summer = SunTimes.Day(new DateOnly(2026, 6, 21), tromso, Z(2));
        Assert.True(summer.PolarDay);
        Assert.Null(summer.Sunrise);
        Assert.Equal(TimeSpan.FromHours(24), summer.DayLength);
        var winter = SunTimes.Day(new DateOnly(2026, 12, 21), tromso, Z(1));
        Assert.True(winter.PolarNight);
        Assert.Equal(TimeSpan.Zero, winter.DayLength);
        Assert.NotNull(winter.CivilDawn); // twilight still comes
    }

    [Theory]
    [InlineData(2025, "03-20 09:01", "06-21 02:42", "09-22 18:19", "12-21 15:03")]
    [InlineData(2026, "03-20 14:46", "06-21 08:24", "09-23 00:05", "12-21 20:50")]
    [InlineData(2030, "03-20 13:52", "06-21 07:31", "09-22 23:27", "12-21 20:09")]
    [InlineData(2040, "03-20 00:11", "06-20 17:46", "09-22 09:45", "12-21 06:33")]
    public void Seasons_match_usno(int year, string march, string june, string september, string december)
    {
        var expected = new[] { march, june, september, december };
        foreach (var e in Enum.GetValues<SeasonEvent>())
        {
            var want = DateTime.SpecifyKind(DateTime.ParseExact(year + "-" + expected[(int)e], "yyyy-MM-dd HH:mm", null), DateTimeKind.Utc);
            Assert.True(Math.Abs((Seasons.Time(year, e) - want).TotalMinutes) <= 2, $"{e} {year}: {Seasons.Time(year, e):O}");
        }
    }

    [Fact]
    public void Principal_phases_match_usno_2026()
    {
        var expected = new (MoonPhase, DateTime)[]
        {
            (MoonPhase.FullMoon, U(2026, 1, 3, 10, 3)), (MoonPhase.LastQuarter, U(2026, 1, 10, 15, 48)), (MoonPhase.NewMoon, U(2026, 1, 18, 19, 52)),
            (MoonPhase.FirstQuarter, U(2026, 1, 26, 4, 47)), (MoonPhase.FullMoon, U(2026, 2, 1, 22, 9)), (MoonPhase.LastQuarter, U(2026, 2, 9, 12, 43)),
            (MoonPhase.NewMoon, U(2026, 2, 17, 12, 1)), (MoonPhase.FirstQuarter, U(2026, 2, 24, 12, 27)), (MoonPhase.FullMoon, U(2026, 3, 3, 11, 38)),
            (MoonPhase.LastQuarter, U(2026, 3, 11, 9, 38)), (MoonPhase.NewMoon, U(2026, 3, 19, 1, 23)), (MoonPhase.FirstQuarter, U(2026, 3, 25, 19, 18)),
        };
        var got = MoonInfo.PrincipalBetween(U(2026, 1, 1), U(2026, 4, 1));
        Assert.Equal(expected.Length, got.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Item1, got[i].Phase);
            Assert.True(Math.Abs((got[i].Utc - expected[i].Item2).TotalMinutes) <= 2, $"{got[i].Phase} {got[i].Utc:O}");
        }
    }

    [Fact]
    public void Moon_and_sun_places_match_horizons()
    {
        // JPL Horizons, apparent ecliptic of date, 2025-01-01 00:00 UT: Moon λ 293.9136°, β −4.6099°, 0.00255180357453 au.
        var m = Ephemeris.Moon(U(2025, 1, 1));
        Assert.Equal(293.9136, m.Longitude, 0.01);
        Assert.Equal(-4.6099, m.Latitude, 0.01);
        Assert.Equal(0.00255180357453 * AstroMath.AuKm, m.DistanceKm, 100.0);
        // 2024-01-01 00:00 UT: Sun λ 280.0390°, 0.98331828 au.
        var s = Ephemeris.Sun(U(2024, 1, 1));
        Assert.Equal(280.0390, s.Longitude, 0.015);
        Assert.Equal(0.98331828, s.DistanceAu, 0.0001);
        // Jupiter 2024-01-01 00:00 UT: RA 33.6855°, Dec 12.2640°.
        var j = Planets.Position(Planet.Jupiter, U(2024, 1, 1));
        Assert.True(AstroMath.Separation(j.Ra, j.Dec, 33.68549, 12.26398) < 0.1);
    }

    [Fact]
    public void Phase_names_illumination_and_age()
    {
        var full = MoonInfo.At(U(2026, 1, 3, 10, 3));
        Assert.Equal(MoonPhase.FullMoon, full.Phase);
        Assert.True(full.Illumination > 0.99);
        var newMoon = MoonInfo.At(U(2026, 1, 18, 19, 52));
        Assert.Equal(MoonPhase.NewMoon, newMoon.Phase);
        Assert.True(newMoon.Illumination < 0.01);
        Assert.True(newMoon.AgeDays < 0.01 || newMoon.AgeDays > 29);
        var crescent = MoonInfo.At(U(2026, 1, 21, 17, 0));
        Assert.Equal(MoonPhase.WaxingCrescent, crescent.Phase);
        Assert.InRange(crescent.AgeDays, 2.5, 3.5);
        var gibbous = MoonInfo.At(U(2026, 1, 6, 12, 0));
        Assert.Equal(MoonPhase.WaningGibbous, gibbous.Phase);
        Assert.False(gibbous.Waxing);
        // USNO: Seattle 2026-12-05, waning crescent, 10%.
        var seattle = MoonInfo.ForDay(new DateOnly(2026, 12, 5), Z(-8));
        Assert.Equal(MoonPhase.WaningCrescent, seattle.Phase);
        Assert.InRange(seattle.Illumination, 0.07, 0.13);
        // The calendar shows the principal phase on the day it happens.
        Assert.Equal(MoonPhase.FirstQuarter, MoonInfo.ForDay(new DateOnly(2026, 1, 26), Z(0)).Phase);
    }

    [Fact]
    public void Lit_side_faces_the_right_way_for_the_hemisphere()
    {
        // A waxing crescent in the evening: lit on the right from London, on the left from Sydney.
        var london = MoonInfo.At(U(2026, 1, 21, 17, 0), new GeoPoint(51.5, -0.13));
        Assert.True(-Math.Sin(london.ScreenAngle(51.5) * AstroMath.Rad) > 0.3);
        var sydney = MoonInfo.At(U(2026, 1, 21, 9, 0), new GeoPoint(-33.87, 151.21));
        Assert.True(-Math.Sin(sydney.ScreenAngle(-33.87) * AstroMath.Rad) < -0.3);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.85)]
    [InlineData(1.0)]
    public void Moon_shape_area_is_the_lit_fraction(double k)
    {
        var shape = MoonShape.LitOutline(k, 270, 400);
        Assert.Equal(k * Math.PI, MoonShape.Area(shape), 0.02);
        if (k is > 0 and < 1)
        {
            // Bright limb at 270° (counter-clockwise from up) is on the right of the screen.
            Assert.True(shape.Average(p => p.X) > 0);
            Assert.InRange(shape.Max(p => p.X), 0.99, 1.0001);
        }
    }

    [Fact]
    public void Eclipses_match_nasa_2021_to_2050()
    {
        var computed = Eclipses.Between(U(2021, 1, 1), U(2051, 1, 1));
        Assert.Equal(NasaEclipses.All.Count, computed.Count);
        foreach (var n in NasaEclipses.All)
        {
            var c = computed.Single(e => e.Kind == n.Kind && Math.Abs((e.GreatestUtc - n.GreatestUtc).TotalHours) < 24);
            Assert.True(Math.Abs((c.GreatestUtc - n.GreatestUtc).TotalMinutes) <= 3, $"{n.Date}: {c.GreatestUtc:O} vs {n.GreatestUtc:O}");
            Assert.Equal(n.Type, c.Type);
            Assert.Same(n, c.Nasa);
        }
        // At least the next 15 years are covered by the computation.
        Assert.True(Eclipses.Between(U(2026, 12, 5), U(2041, 12, 5)).Count >= 60);
    }

    [Fact]
    public void Known_eclipses()
    {
        var aug2026 = Eclipses.Between(U(2026, 8, 1), U(2026, 9, 1), lunar: false).Single();
        Assert.Equal(EclipseType.Total, aug2026.Type);
        Assert.Contains("Spain", aug2026.Nasa!.Path);
        var mar2025 = Eclipses.Between(U(2025, 3, 1), U(2025, 4, 1), solar: false).Single();
        Assert.Equal(EclipseType.Total, mar2025.Type);
        Assert.InRange(mar2025.Magnitude, 1.15, 1.2); // NASA: umbral magnitude 1.178
        Assert.InRange(mar2025.TotalSemiDuration.TotalMinutes * 2, 60, 70); // NASA: totality 65 min
    }

    [Fact]
    public void Lunar_eclipse_visibility()
    {
        var sep2025 = Eclipses.Between(U(2025, 9, 1), U(2025, 10, 1), solar: false).Single();
        Assert.Equal(Eclipses.Visibility.Yes, Eclipses.LunarVisibility(sep2025, new GeoPoint(-33.87, 151.21)).Visible); // Sydney
        Assert.Equal(Eclipses.Visibility.No, Eclipses.LunarVisibility(sep2025, new GeoPoint(40.71, -74.01)).Visible); // New York
        Assert.Equal(Eclipses.Visibility.Partly, Eclipses.LunarVisibility(sep2025, new GeoPoint(51.51, -0.13)).Visible); // London: rises eclipsed
        var mar2025 = Eclipses.Between(U(2025, 3, 1), U(2025, 4, 1), solar: false).Single();
        Assert.Equal(Eclipses.Visibility.Yes, Eclipses.LunarVisibility(mar2025, new GeoPoint(40.71, -74.01)).Visible);
    }

    [Fact]
    public void Solar_eclipse_from_a_place()
    {
        var apr2024 = Eclipses.Between(U(2024, 4, 1), U(2024, 5, 1), lunar: false).Single();
        var dallas = Eclipses.SolarFromPlace(apr2024, new GeoPoint(32.7767, -96.797));
        Assert.True(dallas.Visible && dallas.Central);
        Assert.Equal(1, dallas.Obscuration, 0.001);
        Assert.True(Math.Abs((dallas.MaxUtc!.Value - U(2024, 4, 8, 18, 42)).TotalMinutes) < 3); // totality began 18:40, ended 18:44
        var nyc = Eclipses.SolarFromPlace(apr2024, new GeoPoint(40.7128, -74.006));
        Assert.InRange(nyc.Obscuration, 0.86, 0.93); // published: 89.6%
        Assert.False(nyc.Central);
        var aug2026 = Eclipses.Between(U(2026, 8, 1), U(2026, 9, 1), lunar: false).Single();
        Assert.InRange(Eclipses.SolarFromPlace(aug2026, new GeoPoint(51.5074, -0.1278)).Obscuration, 0.85, 0.95); // London
        Assert.False(Eclipses.SolarFromPlace(aug2026, new GeoPoint(35.68, 139.69)).Visible); // Tokyo: night
        Assert.Equal(1, Eclipses.Obscuration(1, 1.05, 0));
        Assert.Equal(0, Eclipses.Obscuration(1, 1, 2.5));
    }

    [Fact]
    public void Supermoons_and_blue_moons()
    {
        var fm = MoonInfo.FullMoons(U(2026, 1, 1), U(2028, 1, 1), Z(0));
        Assert.Contains(fm, x => x.Utc.Date == new DateTime(2026, 5, 31) && x.BlueMoon is { } b && b.Contains("month"));
        Assert.Contains(fm, x => x.Utc.Date == new DateTime(2026, 12, 24) && x.Supermoon);
        Assert.Contains(fm, x => x.Utc.Date == new DateTime(2027, 5, 20) && x.BlueMoon is { } b && b.Contains("season"));
        Assert.Equal(1, fm.Count(x => x.Utc.Year == 2026 && x.BlueMoon is not null));
        Assert.Equal("Wolf Moon", fm[0].TraditionalName);
        var perigee = MoonInfo.NextApsis(U(2026, 12, 5, 12), perigee: true);
        Assert.Equal(new DateTime(2026, 12, 24), perigee.Utc.Date);
        Assert.InRange(perigee.DistanceKm, 356000, 357500);
    }

    [Fact]
    public void Planets_tonight_and_today_card()
    {
        var seattle = new GeoPoint(47.6062, -122.3321);
        var night = Planets.Night(new DateOnly(2026, 12, 5), seattle, Z(-8));
        Assert.Equal(5, night.Count);
        Assert.Equal("Before dawn", night.Single(p => p.Planet == Planet.Venus).When); // a morning star after its October conjunction
        Assert.True(night.Single(p => p.Planet == Planet.Saturn).Visible);
        foreach (var p in Enum.GetValues<Planet>())
        {
            var e = Planets.Position(p, U(2026, 12, 5)).Elongation;
            Assert.InRange(e, 0, p == Planet.Mercury ? 28.5 : p == Planet.Venus ? 47.5 : 180);
        }
        var card = AlmanacToday.Card(U(2026, 12, 5, 20), seattle, Z(-8));
        Assert.Equal(new DateOnly(2026, 12, 5), card.Date);
        Assert.Equal(MoonPhase.WaningCrescent, card.Moon.Phase);
        Assert.NotNull(card.SunDay.Sunrise);
        Assert.True(card.NextNewMoon > card.NowUtc && card.NextFullMoon > card.NextNewMoon);
        Assert.Contains("Waning Crescent", card.Summary(Z(-8), t => t.ToString("HH:mm")));
        Assert.Equal(12, MeteorShowers.All.Count);
        Assert.Equal("Geminids", MeteorShowers.Upcoming(new DateOnly(2026, 12, 5), Z(0))[0].Shower.Name);
    }
}

public class AlmanacTimeZoneLabelTests
{
    static readonly TimeZoneInfo Plus1 = TimeZoneInfo.CreateCustomTimeZone("t+1", TimeSpan.FromHours(1), "t+1", "t+1");
    static readonly TimeZoneInfo Minus330 = TimeZoneInfo.CreateCustomTimeZone("t-330", TimeSpan.FromMinutes(-210), "t-330", "t-330");

    [Theory]
    [InlineData(13.4, false)]   // Berlin in UTC+1
    [InlineData(-9.1, false)]   // Lisbon: 1.6 h of solar difference
    [InlineData(139.7, true)]   // Tokyo
    [InlineData(-74.0, true)]   // New York
    [InlineData(-179.0, true)]
    public void Far_places_are_flagged(double lon, bool far) =>
        Assert.Equal(far, Arctolite.Core.Apps.Almanac.LocalDay.FarFromZone(lon, Plus1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));

    [Fact]
    public void Wraps_around_the_date_line()
    {
        var plus12 = TimeZoneInfo.CreateCustomTimeZone("t+12", TimeSpan.FromHours(12), "t+12", "t+12");
        Assert.False(Arctolite.Core.Apps.Almanac.LocalDay.FarFromZone(-179, plus12, DateTime.UtcNow)); // solar −11.9 h ≈ +12.1 h
    }

    [Fact]
    public void Offset_labels()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("UTC+1", Arctolite.Core.Apps.Almanac.LocalDay.OffsetLabel(Plus1, t));
        Assert.Equal("UTC−3:30", Arctolite.Core.Apps.Almanac.LocalDay.OffsetLabel(Minus330, t));
        Assert.Equal("UTC", Arctolite.Core.Apps.Almanac.LocalDay.OffsetLabel(TimeZoneInfo.Utc, t));
    }
}
