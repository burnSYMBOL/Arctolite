using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.Tests;

/// <summary>
/// Arctolite Calendar's Sky &amp; Earth layers: holiday rules (against the US OPM, gov.uk and official calendars),
/// planets (JPL Horizons spot checks), Zambretti, NOAA tides and Open-Meteo climate parsing, and the layer builder.
/// </summary>
public class CalendarLayersTests
{
    static DateOnly D(int y, int m, int d) => new(y, m, d);
    static DateTime U(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);
    static TimeZoneInfo Z(double hours) => TimeZoneInfo.CreateCustomTimeZone("UTC" + hours, TimeSpan.FromHours(hours), "UTC" + hours, "UTC" + hours);

    static Holiday Find(string country, int year, string name, string? region = null) =>
        Holidays.For(country, year, region).First(h => h.Name.StartsWith(name, StringComparison.Ordinal));

    // ───────── holidays ─────────

    [Theory]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    [InlineData(2038, 4, 25)]
    [InlineData(2008, 3, 23)]
    public void Easter_computus(int y, int m, int d) => Assert.Equal(D(y, m, d), Holidays.Easter(y));

    [Fact]
    public void Us_federal_holidays_2026()
    {
        Assert.Equal(D(2026, 1, 19), Find("US", 2026, "Martin Luther King").Date);
        Assert.Equal(D(2026, 2, 16), Find("US", 2026, "Washington's Birthday").Date);
        Assert.Equal(D(2026, 5, 25), Find("US", 2026, "Memorial Day").Date);
        Assert.Equal(D(2026, 9, 7), Find("US", 2026, "Labor Day").Date);
        Assert.Equal(D(2026, 10, 12), Find("US", 2026, "Columbus Day").Date);
        Assert.Equal(D(2026, 11, 26), Find("US", 2026, "Thanksgiving").Date);
        Assert.Equal(D(2027, 11, 25), Find("US", 2027, "Thanksgiving").Date);
        Assert.Equal(D(2026, 5, 10), Find("US", 2026, "Mother's Day").Date);
        Assert.Equal(D(2026, 6, 21), Find("US", 2026, "Father's Day").Date);
        Assert.Equal(D(2026, 10, 31), Find("US", 2026, "Halloween").Date);
        Assert.Equal(HolidayKind.Observance, Find("US", 2026, "Valentine's Day").Kind);
        Assert.Equal(D(2027, 3, 28), Find("US", 2027, "Easter Sunday").Date);
    }

    [Fact]
    public void Us_observed_dates_move_off_weekends()
    {
        // 4 July 2026 is a Saturday: the day off is Friday the 3rd.
        var july = Find("US", 2026, "Independence Day");
        Assert.Equal(D(2026, 7, 3), july.Date);
        Assert.Equal(D(2026, 7, 4), july.Actual);
        Assert.True(july.Observed);
        // Juneteenth 2027 (Saturday) → Friday 18th; Christmas 2027 (Saturday) → Friday 24th.
        Assert.Equal(D(2027, 6, 18), Find("US", 2027, "Juneteenth").Date);
        Assert.Equal(D(2027, 12, 24), Find("US", 2027, "Christmas Day").Date);
        // 1 January 2028 is a Saturday: observed on Friday 31 December 2027, listed once.
        var nye = Holidays.Between("US", D(2027, 12, 1), D(2028, 1, 31)).Where(h => h.Name.StartsWith("New Year's Day")).ToList();
        Assert.Single(nye);
        Assert.Equal(D(2027, 12, 31), nye[0].Date);
        // Veterans Day 2029 is a Sunday → Monday 12th.
        Assert.Equal(D(2029, 11, 12), Find("US", 2029, "Veterans Day").Date);
        // Juneteenth only from 2021.
        Assert.DoesNotContain(Holidays.For("US", 2020), h => h.Name.StartsWith("Juneteenth"));
    }

    [Fact]
    public void Uk_bank_holidays_and_substitute_days()
    {
        // England and Wales 2026 (gov.uk).
        var eng = Holidays.For("GB", 2026, "ENG", observances: false).Select(h => h.Date).ToList();
        Assert.Equal(new[] { D(2026, 1, 1), D(2026, 4, 3), D(2026, 4, 6), D(2026, 5, 4), D(2026, 5, 25), D(2026, 8, 31), D(2026, 12, 25), D(2026, 12, 28) }, eng);
        // 2022: Christmas on a Sunday → Boxing Day Monday 26th, Christmas substitute Tuesday 27th.
        var y22 = Holidays.For("GB", 2022, "ENG", observances: false);
        Assert.Equal(D(2022, 12, 27), y22.First(h => h.Name.StartsWith("Christmas")).Date);
        Assert.Equal(D(2022, 12, 26), y22.First(h => h.Name.StartsWith("Boxing")).Date);
        // 2021: Christmas Saturday, Boxing Day Sunday → Monday 27th and Tuesday 28th.
        var y21 = Holidays.For("GB", 2021, "ENG", observances: false);
        Assert.Equal(D(2021, 12, 27), y21.First(h => h.Name.StartsWith("Christmas")).Date);
        Assert.Equal(D(2021, 12, 28), y21.First(h => h.Name.StartsWith("Boxing")).Date);
        // Scotland: 2 January, first Monday of August, St Andrew's Day (30 Nov 2026 is a Monday), no Easter Monday.
        var sct = Holidays.For("GB", 2026, "SCT", observances: false);
        Assert.Contains(sct, h => h.Date == D(2026, 1, 2));
        Assert.Contains(sct, h => h.Date == D(2026, 8, 3) && h.Name.StartsWith("Summer"));
        Assert.Contains(sct, h => h.Date == D(2026, 11, 30) && h.Name.StartsWith("St Andrew"));
        Assert.DoesNotContain(sct, h => h.Name.StartsWith("Easter Monday"));
        Assert.Equal(D(2026, 3, 15), Find("GB", 2026, "Mothering Sunday").Date);
    }

    [Fact]
    public void Other_countries_rules()
    {
        Assert.Equal(D(2026, 5, 18), Find("CA", 2026, "Victoria Day").Date);
        Assert.Equal(D(2027, 5, 24), Find("CA", 2027, "Victoria Day").Date);
        Assert.Equal(D(2026, 10, 12), Find("CA", 2026, "Thanksgiving").Date);
        Assert.Equal(D(2029, 7, 2), Find("CA", 2029, "Canada Day").Date); // 1 July 2029 is a Sunday
        Assert.Equal(D(2026, 1, 26), Find("AU", 2026, "Australia Day").Date);
        Assert.Equal(D(2025, 1, 27), Find("AU", 2025, "Australia Day").Date); // Sunday → Monday
        Assert.Equal(D(2026, 5, 14), Find("DE", 2026, "Ascension Day").Date);
        Assert.Equal(D(2026, 11, 18), Find("DE", 2026, "Repentance").Date);
        Assert.Equal(D(2026, 5, 25), Find("FR", 2026, "Whit Monday").Date);
        Assert.Equal(D(2026, 5, 31), Find("FR", 2026, "Mother's Day").Date);
        Assert.Equal(D(2023, 6, 4), Find("FR", 2023, "Mother's Day").Date); // the last Sunday of May 2023 was Pentecost
        Assert.Equal(D(2026, 4, 2), Find("ES", 2026, "Maundy Thursday").Date);
        Assert.Equal(D(2026, 2, 2), Find("MX", 2026, "Constitution Day").Date);
        Assert.Equal(D(2026, 3, 16), Find("MX", 2026, "Benito Juárez").Date);
        Assert.Equal(D(2026, 11, 16), Find("MX", 2026, "Revolution Day").Date);
        Assert.Equal(D(2026, 1, 26), Find("IN", 2026, "Republic Day").Date);
        Assert.Empty(Holidays.For("ZZ", 2026));
        Assert.Equal(new[] { "ENG", "SCT", "NIR" }, Holidays.Regions("GB").Select(r => r.Code));
    }

    [Fact]
    public void Nager_date_answers_are_read()
    {
        const string json = """
            [{"date":"2026-01-01","localName":"元日","name":"New Year's Day","countryCode":"JP","fixed":false,"global":true,"counties":null,"launchYear":null,"types":["Public"]},
             {"date":"2026-03-19","localName":"San José","name":"Saint Joseph's Day","countryCode":"ES","fixed":true,"global":false,"counties":["ES-GA","ES-MC"],"launchYear":null,"types":["Public"]},
             {"date":"2026-05-10","localName":"Muttertag","name":"Mother's Day","countryCode":"AT","fixed":false,"global":true,"counties":null,"launchYear":null,"types":["Observance"]}]
            """;
        var list = NagerDate.Parse(json);
        Assert.Equal(3, list.Count);
        Assert.Equal("New Year's Day (元日)", list[0].Name);
        Assert.Equal(HolidayKind.Public, list[0].Kind);
        Assert.Equal(HolidayKind.Regional, list[1].Kind);
        Assert.Equal("ES-GA, ES-MC", list[1].Note);
        Assert.Equal(HolidayKind.Observance, list[2].Kind);
        Assert.Equal("https://date.nager.at/api/v3/PublicHolidays/2027/JP", NagerDate.Url("jp", 2027));
        Assert.Single(NagerDate.ParseCountries("""[{"countryCode":"JP","name":"Japan"}]"""));
    }

    // ───────── planets (JPL Horizons, geocentric apparent RA/Dec, magnitude, elongation) ─────────

    [Theory]
    // date, planet, RA°, Dec°, magnitude, elongation° (Horizons, 0h UT)
    [InlineData(2026, 12, 1, Planet.Mercury, 230.04595, -16.78359, -0.680, 16.8159)]
    [InlineData(2026, 12, 1, Planet.Venus, 206.52973, -9.40686, -4.872, 40.8138)]
    [InlineData(2026, 12, 1, Planet.Mars, 154.77989, 12.94468, 0.442, 96.8522)]
    [InlineData(2026, 12, 1, Planet.Jupiter, 149.29031, 13.33771, -2.190, 102.0017)]
    [InlineData(2026, 12, 1, Planet.Saturn, 8.38776, 0.80480, 0.608, 119.1975)]
    [InlineData(2027, 6, 15, Planet.Mars, 165.43902, 7.26379, 0.838, 80.0828)]
    [InlineData(2027, 6, 15, Planet.Jupiter, 145.09960, 14.91697, -1.860, 58.7257)]
    [InlineData(2027, 6, 15, Planet.Venus, 66.26078, 20.85334, -3.874, 15.8290)]
    public void Planets_match_horizons(int y, int m, int d, Planet p, double ra, double dec, double mag, double elong)
    {
        var x = Planets.Detail(p, U(y, m, d));
        double tol = p == Planet.Mercury ? 0.6 : 0.3;
        Assert.True(Math.Abs(AstroMath.Signed(x.Ra - ra)) * Math.Cos(dec * Math.PI / 180) < tol, $"{p} RA {x.Ra:0.000} vs {ra}");
        Assert.True(Math.Abs(x.Dec - dec) < tol, $"{p} Dec {x.Dec:0.000} vs {dec}");
        Assert.True(Math.Abs(x.Elongation - elong) < tol, $"{p} elongation {x.Elongation:0.00} vs {elong}");
        Assert.True(Math.Abs(x.Magnitude - mag) < 0.25, $"{p} magnitude {x.Magnitude:0.00} vs {mag}");
    }

    [Fact]
    public void Planet_events_mars_opposition_and_venus_elongation()
    {
        var feb = Planets.Events(U(2027, 2, 1), U(2027, 3, 1));
        var opp = Assert.Single(feb, e => e.Kind == Planets.EventKind.Opposition && e.Planet == Planet.Mars);
        Assert.True(Math.Abs((opp.Utc - U(2027, 2, 19, 12)).TotalDays) < 2, opp.Utc.ToString("u"));
        Assert.True(opp.Magnitude < -1.1);
        // Venus greatest eastern elongation (45.9°) on 15 August 2026 (Horizons: largest on the 15th).
        var aug = Planets.Events(U(2026, 8, 1), U(2026, 9, 1));
        var ge = Assert.Single(aug, e => e.Kind == Planets.EventKind.GreatestEastern && e.Planet == Planet.Venus);
        Assert.True(Math.Abs((ge.Utc - U(2026, 8, 15)).TotalDays) < 2.5, ge.Utc.ToString("u"));
        Assert.InRange(ge.Elongation, 45.3, 46.5);
    }

    [Fact]
    public void Planet_day_and_windows()
    {
        // Mars near opposition from New York: up most of the night, highest around local midnight.
        var ny = new GeoPoint(40.7128, -74.006);
        var tz = Z(-5);
        var day = Planets.Day(Planet.Mars, D(2027, 2, 19), ny, tz);
        Assert.NotNull(day.Transit);
        var transitLocal = LocalDay.ToLocal(day.Transit!.Value, tz);
        Assert.True(transitLocal.Hour is 23 or 0 or 1, transitLocal.ToString("HH:mm"));
        Assert.True(day.TransitAltitude > 50);
        // Rising after dark in early February, up all night at opposition: one unbroken window.
        var windows = Planets.Windows(Planet.Mars, D(2027, 2, 1), 30, ny, tz);
        var w = Assert.Single(windows);
        Assert.Equal(D(2027, 2, 1), w.From);
        Assert.True(w.BrightestMagnitude < -1.1);
        Assert.Equal("All night", Assert.Single(Planets.Windows(Planet.Mars, D(2027, 2, 19), 0, ny, tz)).When);
        Assert.Equal("Late night to dawn", Assert.Single(Planets.Windows(Planet.Mars, D(2027, 2, 1), 0, ny, tz)).When);
        // Venus near inferior conjunction (October 2026) is lost in the Sun.
        Assert.Empty(Planets.Windows(Planet.Venus, D(2026, 10, 24), 0, ny, tz));
    }

    // ───────── Zambretti ─────────

    [Theory]
    [InlineData(1030, PressureTrend.Rising, 7, 'A', "Settled fine")]
    [InlineData(990, PressureTrend.Falling, 1, 'X', "Rain, very unsettled")]
    [InlineData(1013, PressureTrend.Steady, 1, 'E', "Fine, possible showers")]
    [InlineData(1002, PressureTrend.Rising, 1, 'G', "Fairly fine, possible showers early")]
    [InlineData(1020, PressureTrend.Falling, 1, 'D', "Fine, becoming less settled")]
    public void Zambretti_dial(double hpa, PressureTrend trend, int month, char letter, string text)
    {
        var f = Zambretti.Forecast(hpa, trend, month);
        Assert.Equal(letter, f.Letter);
        Assert.Equal(text, f.Text);
        Assert.False(f.Exceptional);
    }

    [Fact]
    public void Zambretti_season_wind_hemisphere_and_trend()
    {
        // Summer in the north moves a rising reading up the dial (better), a falling one down (worse).
        Assert.True(Zambretti.Forecast(1005, PressureTrend.Rising, 7).Letter < Zambretti.Forecast(1005, PressureTrend.Rising, 1).Letter);
        Assert.True(Zambretti.Forecast(1005, PressureTrend.Falling, 7).Letter > Zambretti.Forecast(1005, PressureTrend.Falling, 1).Letter);
        // A northerly helps in the north; in the south a southerly does the same.
        Assert.True(Zambretti.Forecast(1005, PressureTrend.Steady, 1, 0).Letter < Zambretti.Forecast(1005, PressureTrend.Steady, 1, 180).Letter);
        Assert.Equal(Zambretti.Forecast(1005, PressureTrend.Steady, 1, 0, northern: true).Letter, Zambretti.Forecast(1005, PressureTrend.Steady, 7, 180, northern: false).Letter);
        // Off the dial.
        Assert.True(Zambretti.Forecast(940, PressureTrend.Steady, 1).Exceptional);
        Assert.Equal(PressureTrend.Rising, Zambretti.TrendOf(2.0));
        Assert.Equal(PressureTrend.Steady, Zambretti.TrendOf(-1.0));
        Assert.Equal(PressureTrend.Falling, Zambretti.TrendOf(-3));
        var t0 = U(2026, 12, 5, 9);
        var hist = new List<(DateTime, double)> { (t0, 1015), (t0.AddHours(1), 1014), (t0.AddHours(2), 1013), (t0.AddHours(3), 1011.5) };
        var tr = Zambretti.TrendFrom(hist);
        Assert.NotNull(tr);
        Assert.Equal(PressureTrend.Falling, tr!.Value.Trend);
        Assert.Equal(-3.5, tr.Value.Change, 3);
        Assert.Null(Zambretti.TrendFrom(new List<(DateTime, double)> { (t0, 1015) }));
        // Station pressure at 300 m (about 977 hPa) is about 1013 at sea level.
        Assert.InRange(Zambretti.SeaLevel(977.2, 300, 15), 1011, 1015);
        Assert.Equal(1000, Zambretti.SeaLevel(1000, 0));
    }

    // ───────── tides and climate ─────────

    [Fact]
    public void Noaa_tides_are_read_and_the_nearest_station_found()
    {
        const string json = """
            { "predictions" : [
            {"t":"2026-12-05 05:13", "v":"1.287", "type":"H"},{"t":"2026-12-05 09:55", "v":"0.696", "type":"L"},{"t":"2026-12-05 16:25", "v":"1.905", "type":"H"}
            ]}
            """;
        var tides = NoaaTides.ParsePredictions(json);
        Assert.Equal(3, tides.Count);
        Assert.Equal(U(2026, 12, 5, 5, 13), tides[0].Utc);
        Assert.Equal(DateTimeKind.Utc, tides[0].Utc.Kind);
        Assert.True(tides[0].High);
        Assert.False(tides[1].High);
        Assert.Equal(1.905, tides[2].HeightM, 3);
        Assert.Throws<InvalidDataException>(() => NoaaTides.ParsePredictions("""{"error":{"message":"No Predictions data was found."}}"""));

        const string stations = """
            {"count":3,"stations":[
              {"state":"CA","id":"9414290","name":"San Francisco","lat":37.8063,"lng":-122.4659,"type":"R"},
              {"state":"CA","id":"9414750","name":"Alameda","lat":37.7717,"lng":-122.3000,"type":"R"},
              {"state":"WA","id":"9447130","name":"Seattle","lat":47.6026,"lng":-122.3393,"type":"R"}]}
            """;
        var list = NoaaTides.ParseStations(stations);
        Assert.Equal(3, list.Count);
        var near = NoaaTides.Nearest(list, 37.79, -122.40);
        Assert.NotNull(near);
        Assert.Equal("9414290", near!.Value.Station.Id); // San Francisco ~6 km, Alameda ~9 km
        Assert.Null(NoaaTides.Nearest(list, 39.74, -104.99)); // Denver: no coast within 50 km
        Assert.InRange(NoaaTides.DistanceKm(51.5074, -0.1278, 48.8566, 2.3522), 340, 348);
        Assert.Contains("station=9414290", NoaaTides.PredictionsUrl("9414290", D(2026, 12, 5), 7));
        Assert.Contains("begin_date=20261205&range=168", NoaaTides.PredictionsUrl("9414290", D(2026, 12, 5), 7));
    }

    [Fact]
    public void Climate_normals_average_by_month()
    {
        const string json = """
            {"latitude":40.74,"longitude":-74.04,"elevation":27.0,"daily":{
              "time":["1991-01-01","1991-01-02","1992-01-01","1991-07-01","1991-07-02"],
              "temperature_2m_max":[2.0,4.0,6.0,30.0,null],
              "temperature_2m_min":[-4.0,-2.0,0.0,20.0,22.0],
              "precipitation_sum":[0.0,3.0,0.0,10.0,0.5]}}
            """;
        var n = ClimateHistory.Parse(json);
        Assert.Equal(1991, n.FromYear);
        Assert.Equal(1992, n.ToYear);
        Assert.Equal(27, n.ElevationM);
        var jan = n.For(1)!;
        Assert.Equal(4.0, jan.HighC, 6);
        Assert.Equal(-2.0, jan.LowC, 6);
        Assert.Equal(1.0 * 31, jan.PrecipMm, 6);
        Assert.Equal(6.0, jan.RecordHighC);
        Assert.Equal(-4.0, jan.RecordLowC);
        Assert.Equal(30.0, n.For(7)!.HighC, 6); // the null day is skipped
        Assert.True(double.IsNaN(n.For(3)!.HighC));
        Assert.Contains("start_date=1991-01-01&end_date=2020-12-31", ClimateHistory.Url(40.7, -74));
        var p = ClimateHistory.ParsePressure("""{"hourly":{"time":["2026-12-05T21:00","2026-12-05T22:00","2026-12-06T02:00"],"pressure_msl":[1037.3,1038.0,1040],"wind_direction_10m":[104,110,120]}}""", U(2026, 12, 6, 1));
        Assert.Equal(2, p.Count);
        Assert.Equal(1038.0, p[1].Hpa);
    }

    // ───────── the layers ─────────

    static LayerContext Ny => new() { Place = new GeoPoint(40.7128, -74.006), Tz = Z(-5), Country = "US" };

    [Fact]
    public void Layers_build_holidays_seasons_moon_and_meteors()
    {
        var nov = SkyEarthLayers.Build(CalendarLayer.Holidays, D(2026, 11, 1), D(2026, 12, 1), Ny, LayerDetail.Month);
        var tg = Assert.Single(nov, i => i.Title == "Thanksgiving Day");
        Assert.True(tg.AllDay);
        Assert.Equal(new DateTime(2026, 11, 26), tg.Start);
        Assert.Equal(new DateTime(2026, 11, 27), tg.End);

        var dec = SkyEarthLayers.Build(CalendarLayer.Seasons, D(2026, 12, 1), D(2027, 1, 1), Ny, LayerDetail.Month);
        var sol = Assert.Single(dec);
        Assert.Equal("Winter solstice", sol.Title);
        Assert.Equal(new DateTime(2026, 12, 21), sol.Start.Date);
        Assert.False(sol.AllDay);
        var south = new LayerContext { Place = new GeoPoint(-33.87, 151.21), Tz = Z(11) };
        Assert.Equal("Summer solstice", SkyEarthLayers.Build(CalendarLayer.Seasons, D(2026, 12, 1), D(2027, 1, 1), south, LayerDetail.Month).Single().Title);

        // The month view draws moons in the cells; the timelines list the four phases.
        Assert.Empty(SkyEarthLayers.Build(CalendarLayer.Moon, D(2026, 12, 1), D(2027, 1, 1), Ny, LayerDetail.Month));
        var moons = SkyEarthLayers.Build(CalendarLayer.Moon, D(2026, 12, 1), D(2027, 1, 1), Ny, LayerDetail.Timeline);
        Assert.InRange(moons.Count, 4, 5);
        Assert.Contains(moons, m => m.Title.StartsWith("Full Moon"));
        var phaseDays = SkyEarthLayers.PhaseDays(D(2026, 12, 1), D(2027, 1, 1), Ny.Tz);
        Assert.Equal(moons.Count, phaseDays.Count);

        var gem = Assert.Single(SkyEarthLayers.Build(CalendarLayer.MeteorShowers, D(2026, 12, 1), D(2027, 1, 1), Ny, LayerDetail.Month), m => m.Title.StartsWith("Geminids"));
        Assert.Equal(new DateTime(2026, 12, 14), gem.Start);

        // Sunrise and sunset only in the timelines, and only with a place.
        var sun = SkyEarthLayers.Build(CalendarLayer.Sun, D(2026, 12, 5), D(2026, 12, 6), Ny, LayerDetail.Timeline);
        Assert.Equal(new[] { "Sunrise", "Sunset" }, sun.Select(s => s.Title));
        Assert.InRange(sun[0].Start.Hour, 6, 7);
        Assert.Empty(SkyEarthLayers.Build(CalendarLayer.Sun, D(2026, 12, 5), D(2026, 12, 6), Ny, LayerDetail.Month));
        Assert.Empty(SkyEarthLayers.Build(CalendarLayer.Sun, D(2026, 12, 5), D(2026, 12, 6), new LayerContext { Tz = Z(-5) }, LayerDetail.Timeline));

        // Countries without rules use downloaded holidays.
        var jp = new LayerContext { Country = "JP", Tz = Z(9), OnlineHolidays = y => y == 2026 ? new[] { new Holiday(D(2026, 1, 1), "New Year's Day", HolidayKind.Public) } : null };
        Assert.Single(SkyEarthLayers.Build(CalendarLayer.Holidays, D(2026, 1, 1), D(2027, 2, 1), jp, LayerDetail.Month));
    }

    [Fact]
    public void Layers_eclipses_and_tides()
    {
        // The total solar eclipse of 12 August 2026 over Spain.
        var madrid = new LayerContext { Place = new GeoPoint(40.4168, -3.7038), Tz = Z(2) };
        var e = Assert.Single(SkyEarthLayers.Build(CalendarLayer.Eclipses, D(2026, 8, 1), D(2026, 9, 1), madrid, LayerDetail.Month), x => x.Title.StartsWith("Total solar"));
        Assert.Equal(new DateTime(2026, 8, 12), e.Start.Date);
        Assert.DoesNotContain("not visible", e.Title);

        var tides = new LayerContext { Place = new GeoPoint(37.8, -122.4), Tz = Z(-8), TideStationName = "San Francisco",
            Tides = new[] { new TideEvent(U(2026, 12, 5, 16, 25), 1.905, true), new TideEvent(U(2026, 12, 5, 23, 20), -0.061, false) } };
        var items = SkyEarthLayers.Build(CalendarLayer.Tides, D(2026, 12, 5), D(2026, 12, 6), tides, LayerDetail.Timeline);
        Assert.Equal(2, items.Count);
        Assert.Equal("High tide 1.9 m", items[0].Title);
        Assert.Equal(new DateTime(2026, 12, 5, 8, 25, 0), items[0].Start);
        Assert.Empty(SkyEarthLayers.Build(CalendarLayer.Tides, D(2026, 12, 5), D(2026, 12, 6), tides, LayerDetail.Month));
    }
}
