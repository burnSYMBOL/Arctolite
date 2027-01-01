using System.Text.Json;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.Tests;

public class WeatherAlertTests
{
    // Trimmed from a live api.weather.gov/alerts/active?point=… answer (Dec 2026).
    const string Nws = """
        {"type":"FeatureCollection","features":[
          {"id":"https://api.weather.gov/alerts/urn:oid:a.1","properties":{"id":"urn:oid:a.1","areaDesc":"Annette Island",
            "onset":"2026-12-05T14:45:00-09:00","effective":"2026-12-05T14:45:00-09:00","expires":"2026-12-05T22:45:00-09:00","ends":"2026-12-06T03:00:00-09:00",
            "status":"Actual","messageType":"Update","severity":"Moderate","event":"Wind Advisory","senderName":"NWS Juneau AK",
            "headline":"Wind Advisory issued December 5 at 2:45PM AKST until December 6 at 3:00AM AKST by NWS Juneau AK",
            "description":"* WHAT...Southerly winds 20 to 30 mph with gusts up to 45 mph\nexpected.\n\n* WHERE...Annette Island.","instruction":"Secure outdoor objects."}},
          {"id":"b","properties":{"id":"urn:oid:b.1","areaDesc":"Hennepin","onset":"2026-12-06T18:00:00-06:00","ends":"2026-12-07T12:00:00-06:00",
            "status":"Actual","messageType":"Alert","severity":"Severe","event":"Winter Storm Warning","senderName":"NWS Twin Cities","headline":"h","description":"Heavy snow.","instruction":""}},
          {"id":"c","properties":{"id":"urn:oid:c.1","status":"Test","severity":"Extreme","event":"Tornado Warning"}},
          {"id":"d","properties":{"id":"urn:oid:d.1","status":"Actual","messageType":"Cancel","severity":"Extreme","event":"Tornado Warning"}}
        ]}
        """;

    [Fact]
    public void Reads_nws_alerts_most_serious_first_without_tests_or_cancels()
    {
        var a = AlertFeeds.ParseNws(Nws);
        Assert.Equal(2, a.Count);
        Assert.Equal("Winter Storm Warning", a[0].Event);
        Assert.Equal(AlertSeverity.Severe, a[0].Severity);
        Assert.True(a[0].IsSevere);
        var wind = a[1];
        Assert.Equal("Wind Advisory", wind.Event);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 3, 0, 0, TimeSpan.FromHours(-9)), wind.Ends); // "ends" beats "expires"
        Assert.Equal("* WHAT...Southerly winds 20 to 30 mph with gusts up to 45 mph expected.\n\n* WHERE...Annette Island.", wind.Description);
        Assert.Equal("NWS Juneau AK", wind.Sender);
    }

    [Fact]
    public void Only_new_severe_alerts_notify_once()
    {
        var a = AlertFeeds.ParseNws(Nws);
        var seen = new HashSet<string>();
        Assert.Single(AlertFeeds.NewSevere(a, seen));
        Assert.Empty(AlertFeeds.NewSevere(a, seen));
    }

    [Fact]
    public void Alert_overlaps_a_day_and_expires()
    {
        var a = AlertFeeds.ParseNws(Nws)[0]; // Sun 18:00 → Mon 12:00 (UTC-6)
        var off = TimeSpan.FromHours(-6);
        Assert.True(a.Overlaps(new DateTimeOffset(2026, 12, 6, 0, 0, 0, off), new DateTimeOffset(2026, 12, 7, 0, 0, 0, off)));
        Assert.True(a.Overlaps(new DateTimeOffset(2026, 12, 7, 0, 0, 0, off), new DateTimeOffset(2026, 12, 8, 0, 0, 0, off)));
        Assert.False(a.Overlaps(new DateTimeOffset(2026, 12, 8, 0, 0, 0, off), new DateTimeOffset(2026, 12, 9, 0, 0, 0, off)));
        Assert.Empty(AlertFeeds.Current(new[] { a }, new DateTimeOffset(2026, 12, 7, 13, 0, 0, off)));
        Assert.Single(AlertFeeds.Current(new[] { a }, new DateTimeOffset(2026, 12, 7, 11, 0, 0, off)));
    }

    [Fact]
    public void Alert_times_in_the_places_own_time()
    {
        var a = AlertFeeds.ParseNws(Nws)[0];
        var now = new DateTime(2026, 12, 6, 9, 0, 0); // local (UTC-6)
        Assert.Equal("From today 6 pm until tomorrow noon", AlertFeeds.TimeText(a, -6 * 3600, now, clock24: false));
        Assert.Equal("Until tomorrow 12:00", AlertFeeds.TimeText(a, -6 * 3600, new DateTime(2026, 12, 6, 20, 0, 0), clock24: true));
    }

    // Shape of api.weather.gc.ca/collections/weather-alerts items (two areas in the box; only one holds the point).
    const string Eccc = """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-72,48],[-71,48],[-71,49],[-72,49],[-72,48]]]},
           "properties":{"alert_code":"WSW","alert_type":"warning","alert_name_en":"snowfall warning","feature_name_en":"Alma - Desbiens area","feature_id":"f1",
             "publication_datetime":"2026-12-05T20:37:06.125Z","validity_datetime":"2026-12-07T00:00:00.000Z","event_end_datetime":"2026-12-07T21:00:00.000Z",
             "expiration_datetime":"2026-12-06T12:37:06.125Z","alert_text_en":"Snowfall, with total amounts of 15 to 25 cm,\nis expected.","risk_colour_en":"None","status_en":"issued"}},
          {"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-72,48],[-71,48],[-71,49],[-72,49],[-72,48]]]},
           "properties":{"alert_code":"WSW","alert_type":"warning","alert_name_en":"snowfall warning","feature_name_en":"Alma - Desbiens area","feature_id":"f1b",
             "publication_datetime":"2026-12-05T20:37:06.125Z","event_end_datetime":"2026-12-07T21:00:00.000Z","alert_text_en":"dup","status_en":"issued"}},
          {"type":"Feature","geometry":{"type":"MultiPolygon","coordinates":[[[[-75,45],[-74,45],[-74,46],[-75,46],[-75,45]]]]},
           "properties":{"alert_code":"SPS","alert_type":"statement","alert_name_en":"special weather statement","feature_name_en":"Elsewhere","feature_id":"f2","status_en":"issued"}},
          {"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-72,48],[-71,48],[-71,49],[-72,49],[-72,48]]]},
           "properties":{"alert_code":"FRW","alert_type":"warning","alert_name_en":"freezing rain warning","feature_name_en":"Alma","risk_colour_en":"red","status_en":"cancelled"}}
        ]}
        """;

    [Fact]
    public void Reads_canadian_alerts_for_the_point_only()
    {
        var a = AlertFeeds.ParseEccc(Eccc, 48.5, -71.6);
        var only = Assert.Single(a);
        Assert.Equal("Snowfall Warning", only.Event);
        Assert.Equal(AlertSeverity.Severe, only.Severity);
        Assert.Equal("Snowfall Warning for Alma - Desbiens area", only.Headline);
        Assert.Equal("Snowfall, with total amounts of 15 to 25 cm, is expected.", only.Description);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), only.Onset);
        Assert.Empty(AlertFeeds.ParseEccc(Eccc, 10, 10));
    }

    [Fact]
    public void Polygon_test_respects_holes()
    {
        using var doc = JsonDocument.Parse("""{"type":"Polygon","coordinates":[[[0,0],[10,0],[10,10],[0,10],[0,0]],[[4,4],[6,4],[6,6],[4,6],[4,4]]]}""");
        Assert.True(AlertFeeds.Contains(doc.RootElement, 2, 2));
        Assert.False(AlertFeeds.Contains(doc.RootElement, 5, 5));
        Assert.False(AlertFeeds.Contains(doc.RootElement, 12, 5));
    }

    [Theory]
    [InlineData(44.98, -93.27, "Minnesota, United States", AlertSource.NationalWeatherService)]
    [InlineData(45.42, -75.69, "Ontario, Canada", AlertSource.EnvironmentCanada)]
    [InlineData(48.85, 2.35, "Île-de-France, France", AlertSource.None)]
    [InlineData(19.43, -99.13, "Mexico City, Mexico", AlertSource.None)]
    [InlineData(21.3, -157.85, "", AlertSource.NationalWeatherService)] // Honolulu, no details (My Location)
    [InlineData(51.5, -0.12, "", AlertSource.None)]
    [InlineData(double.NaN, 0, "", AlertSource.None)]
    public void Picks_the_alert_service(double lat, double lon, string detail, AlertSource want) =>
        Assert.Equal(want, AlertFeeds.SourceFor(lat, lon, detail));

    [Fact]
    public void Urls_are_by_point()
    {
        Assert.Equal("https://api.weather.gov/alerts/active?point=44.9812,-93.2711", AlertFeeds.NwsUrl(44.98123456, -93.27111));
        Assert.Contains("bbox=-71.61,48.49,-71.59,48.51", AlertFeeds.EcccUrl(48.5, -71.6));
        Assert.True(AlertFeeds.MaybeCanada(45.42, -75.69));
        Assert.False(AlertFeeds.MaybeCanada(25.7, -80.2));
    }
}

public class DayStoryTests
{
    static readonly DateTime Day = new(2026, 12, 8);

    /// <summary>Cloudy morning, partly sunny afternoon, light snow from 7 pm, NW wind, a cold evening.</summary>
    static (DayPoint, List<HourPoint>) Wintry()
    {
        var hours = new List<HourPoint>();
        for (int h = 0; h < 24; h++)
        {
            int code = h < 12 ? 3 : h < 19 ? 2 : 71;
            bool snow = h >= 19;
            double temp = h < 19 ? 1 : -4.4;
            double feels = h < 19 ? -2 : -7.8;
            double wind = h == 15 ? 24 : 16;
            hours.Add(new HourPoint(Day.AddHours(h), temp, code, h is >= 7 and < 17, snow ? 70 : 5, snow ? 0.8 : 0, h is >= 10 and <= 14 ? 1 : 0,
                Snow: snow ? 0.8 : 0, Wind: wind, Gusts: h == 15 ? 40 : 20, WindDir: 315, FeelsLike: feels));
        }
        var day = new DayPoint(Day, 71, 3.33, -4.44, 70, 4, 1, null, null, 24, SnowSum: 4, GustMax: 40, WindDir: 315);
        return (day, hours);
    }

    [Fact]
    public void Writes_the_forecasters_paragraph_in_imperial()
    {
        var (day, hours) = Wintry();
        var text = DayStory.Describe(day, hours, Units.Imperial, clock24: false, now: Day.AddHours(6.5));
        Assert.Equal("Cloudy in the morning becoming partly sunny by afternoon. High 38°F, low 24°F. Light snow likely after 7 pm with 1–2 inches possible; winds NW 10–15 mph gusting to 25. Feels like 18°F tonight.", text);
    }

    [Fact]
    public void Metric_and_24_hour_for_another_day()
    {
        var (day, hours) = Wintry();
        var text = DayStory.Describe(day, hours, Units.Metric, clock24: true);
        Assert.Contains("High 3°C, low -4°C.", text);
        Assert.Contains("Light snow likely after 19:00 with 4–5 cm possible; winds NW 15–25 km/h gusting to 40.", text);
        Assert.EndsWith("Feels like -8°C in the evening.", text);
    }

    [Fact]
    public void Late_today_talks_about_tonight()
    {
        var (day, hours) = Wintry();
        var text = DayStory.Describe(day, hours, Units.Imperial, clock24: false, now: Day.AddHours(20.2));
        Assert.StartsWith("Cloudy tonight. Low 24°F tonight. Light snow likely through tonight", text);
    }

    [Fact]
    public void Tonight_runs_into_the_early_morning()
    {
        var (day, hours) = Wintry();
        hours.Add(new HourPoint(Day.AddDays(1).AddHours(4), -9, 3, false, 0, 0, 0, FeelsLike: -15));
        hours.Add(new HourPoint(Day.AddDays(1).AddHours(10), 5, 3, true, 0, 0, 0, FeelsLike: 5)); // tomorrow morning: not tonight
        var text = DayStory.Describe(day, hours, Units.Metric, clock24: true, now: Day.AddHours(21));
        Assert.Contains("Low -9°C tonight.", text);
        Assert.EndsWith("Feels like -15°C tonight.", text);
    }

    [Fact]
    public void Dry_calm_sunny_day_is_short()
    {
        var hours = Enumerable.Range(0, 24).Select(h => new HourPoint(Day.AddHours(h), 20, 0, true, 0, 0, 3, 0, 5, 8, 90, 20)).ToList();
        var day = new DayPoint(Day, 0, 24, 12, 0, 0, 8, null, null, 8);
        Assert.Equal("Sunny. High 75°F, low 54°F. UV index up to 8 (very high) around midday.", DayStory.Describe(day, hours, Units.Imperial, false));
    }

    [Fact]
    public void Rain_window_and_amounts()
    {
        var hours = Enumerable.Range(0, 24).Select(h =>
        {
            bool wet = h is >= 13 and < 17;
            return new HourPoint(Day.AddHours(h), 12, wet ? 63 : 3, true, wet ? 45 : 10, wet ? 2.5 : 0, 1);
        }).ToList();
        var day = new DayPoint(Day, 63, 14, 9, 45, 10, 1, null, null, 10);
        var text = DayStory.Describe(day, hours, Units.Metric, clock24: true);
        Assert.Contains("A chance of rain between 13:00 and 17:00 with around 10 mm possible.", text);
        Assert.StartsWith("Cloudy.", text);
    }

    [Theory]
    [InlineData(0.5, "up to an inch")]
    [InlineData(4.0, "1–2 inches")]
    [InlineData(20.0, "6–8 inches")]
    public void Snow_amounts_in_inches(double cm, string want) => Assert.Equal(want, DayStory.SnowAmount(cm, Units.Imperial));

    [Fact]
    public void Clock_words()
    {
        Assert.Equal("noon", DayStory.Clock(Day.AddHours(12), false));
        Assert.Equal("midnight", DayStory.Clock(Day, false));
        Assert.Equal("7 pm", DayStory.Clock(Day.AddHours(19), false));
        Assert.Equal("6:30 am", DayStory.Clock(Day.AddHours(6.5), false));
        Assert.Equal("19:00", DayStory.Clock(Day.AddHours(19), true));
    }

    [Fact]
    public void Forecast_keeps_48_hours_and_every_hour_by_day()
    {
        var times = string.Join(",", Enumerable.Range(0, 72).Select(i => "\"" + Day.AddHours(i).ToString("yyyy-MM-ddTHH:mm") + "\""));
        var temps = string.Join(",", Enumerable.Range(0, 72).Select(i => "1"));
        var json = "{\"utc_offset_seconds\":0,\"hourly\":{\"time\":[" + times + "],\"temperature_2m\":[" + temps + "],\"snowfall\":[" + temps + "],\"wind_gusts_10m\":[" + temps + "]}}";
        var f = ForecastParser.Parse(json, Day.AddHours(5.5));
        Assert.Equal(49, f.Hours.Count);
        Assert.Equal(5, f.Hours[0].Time.Hour);
        Assert.Equal(72, f.AllHours.Count);
        Assert.Equal(24, f.HoursOf(Day.AddDays(1)).Count);
        Assert.Equal(1, f.AllHours[0].Snow);
        Assert.True(double.IsNaN(f.AllHours[0].Wind));
    }
}
