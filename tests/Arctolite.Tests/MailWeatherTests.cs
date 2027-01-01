using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.Tests;

public class MailLogicTests
{
    static MailHeader H(string id, string subject, int day, string? inReplyTo = null, params string[] refs) => new()
    {
        MessageId = id, Subject = subject, Date = new DateTimeOffset(2026, 3, day, 9, 0, 0, TimeSpan.Zero), InReplyTo = inReplyTo,
        References = refs.Length > 0 ? refs.ToList() : null, Uid = (uint)day,
    };

    [Fact]
    public void Threads_by_references_and_subject()
    {
        var a = H("<a@x>", "Lunch?", 1);
        var b = H("<b@x>", "Re: Lunch?", 2, "<a@x>");
        var c = H("<c@x>", "RE: Fwd: Lunch?", 3); // no headers, same subject, a reply
        var d = H("<d@x>", "Invoice", 4);
        var e = H("<e@x>", "Invoice", 20); // same subject but not a reply: separate
        var f = H("<f@x>", "Re: something else", 5, null, "<d@x>");
        var threads = MailText.Thread(new[] { e, d, c, b, a, f });
        Assert.Equal(3, threads.Count);
        Assert.Equal(new[] { e }, threads[0].Messages);
        Assert.Equal(new[] { d, f }, threads[1].Messages);
        Assert.Equal(new[] { a, b, c }, threads[2].Messages);
    }

    [Fact]
    public void Base_subject_strips_prefixes()
    {
        Assert.Equal("hello", MailText.BaseSubject("Re: AW: Fwd: [team] Hello"));
        Assert.Equal("re: hello", MailText.ReplySubject("re: hello").ToLowerInvariant());
        Assert.Equal("Re: Hello", MailText.ReplySubject("Hello"));
        Assert.Equal("Fwd: Hello", MailText.ForwardSubject("Hello"));
    }

    [Fact]
    public void Reply_all_skips_me_and_duplicates()
    {
        var (to, cc) = MailText.ReplyAll("Anna <anna@x.com>", new[] { "me@y.com", "Ben <ben@x.com>" }, new[] { "ANNA@x.com", "cara@z.com" }, new[] { "Me <me@y.com>" });
        Assert.Equal(new[] { "Anna <anna@x.com>" }, to);
        Assert.Equal(new[] { "Ben <ben@x.com>", "cara@z.com" }, cc);
    }

    [Fact]
    public void Quotes_plain_text()
    {
        var q = MailText.QuotePlain("Hi\n> old", "On x, A wrote:");
        Assert.Equal("\n\nOn x, A wrote:\n> Hi\n>> old\n", q);
    }

    [Fact]
    public void Splits_addresses()
    {
        var list = MailText.SplitAddresses("a@x.com, \"Doe, John\" <john@y.com>; c@z.com");
        Assert.Equal(new[] { "a@x.com", "\"Doe, John\" <john@y.com>", "c@z.com" }, list);
        Assert.True(MailText.IsValidAddress("\"Doe, John\" <john@y.com>"));
        Assert.False(MailText.IsValidAddress("john@"));
    }

    [Fact]
    public void Parses_mailto()
    {
        var m = MailtoLink.Parse("mailto:a@x.com,b@y.com?cc=c@z.com&subject=Hello%20there&body=Line%201%0D%0ALine%202&bcc=d@w.com");
        Assert.NotNull(m);
        Assert.Equal(new[] { "a@x.com", "b@y.com" }, m!.To);
        Assert.Equal(new[] { "c@z.com" }, m.Cc);
        Assert.Equal(new[] { "d@w.com" }, m.Bcc);
        Assert.Equal("Hello there", m.Subject);
        Assert.Equal("Line 1\nLine 2", m.Body);
        Assert.Null(MailtoLink.Parse("https://x"));
    }

    [Fact]
    public void Address_book_suggests_most_used()
    {
        var book = new AddressBook();
        book.Seen("Anna Smith", "anna@x.com", DateTimeOffset.Now);
        book.Seen("Andy", "andy@x.com", DateTimeOffset.Now, 5);
        book.Seen(null, "noreply@x.com", DateTimeOffset.Now);
        Assert.Equal(new[] { "andy@x.com", "anna@x.com" }, book.Suggest("an").Select(e => e.Address).ToArray());
        Assert.Equal("anna@x.com", Assert.Single(book.Suggest("smi")).Address);
        Assert.Empty(book.Suggest("noreply"));
    }

    [Fact]
    public void Providers_by_domain()
    {
        Assert.Equal("gmail", MailProviders.ForAddress("x@gmail.com").Key);
        Assert.Equal("outlook", MailProviders.ForAddress("x@Hotmail.com").Key);
        Assert.Equal("icloud", MailProviders.ForAddress("x@me.com").Key);
        Assert.Equal("other", MailProviders.ForAddress("x@company.example").Key);
        Assert.Equal(("imap.company.example", "smtp.company.example"), MailProviders.Guess("x@company.example"));
    }

    [Theory]
    [InlineData("INBOX", FolderRole.Inbox)]
    [InlineData("[Gmail]/Sent Mail", FolderRole.Sent)]
    [InlineData("INBOX.Drafts", FolderRole.Drafts)]
    [InlineData("Deleted Items", FolderRole.Trash)]
    [InlineData("Junk E-mail", FolderRole.Junk)]
    [InlineData("[Gmail]/All Mail", FolderRole.All)]
    [InlineData("Projects", FolderRole.Other)]
    public void Folder_roles_from_names(string name, FolderRole role) => Assert.Equal(role, MailFolderInfo.RoleFromName(name));

    [Fact]
    public void Folder_cache_trims_oldest()
    {
        var c = new FolderCache { Headers = Enumerable.Range(1, 10).Select(i => new MailHeader { Uid = (uint)i }).ToList() };
        c.Trim(3);
        Assert.Equal(new uint[] { 10, 9, 8 }, c.Headers.Select(h => h.Uid).ToArray());
    }
}

public class WeatherTests
{
    const string Json = """
        {"latitude":52.52,"longitude":13.41,"utc_offset_seconds":3600,"timezone":"Europe/Berlin",
         "current":{"time":"2026-12-04T10:00","temperature_2m":3.4,"relative_humidity_2m":81,"apparent_temperature":-0.5,"is_day":1,"precipitation":0.2,"weather_code":61,"cloud_cover":100,"pressure_msl":1012.3,"wind_speed_10m":18.0,"wind_direction_10m":250,"wind_gusts_10m":40.0,"dew_point_2m":0.5},
         "hourly":{"time":["2026-12-04T09:00","2026-12-04T10:00","2026-12-04T11:00","2026-12-04T12:00"],
                   "temperature_2m":[3.0,3.4,4.0,null],"weather_code":[3,61,63,2],"is_day":[1,1,1,1],
                   "precipitation_probability":[10,80,90,20],"precipitation":[0,0.2,1.5,0],"uv_index":[0.1,0.5,1.0,1.2],"visibility":[20000,15000,8000,24000]},
         "daily":{"time":["2026-12-04","2026-12-05"],"weather_code":[63,3],"temperature_2m_max":[5.1,6.0],"temperature_2m_min":[1.0,-2.0],
                  "sunrise":["2026-12-04T07:56","2026-12-05T07:57"],"sunset":["2026-12-04T15:54","2026-12-05T15:54"],
                  "uv_index_max":[1.2,1.0],"precipitation_sum":[4.0,0.0],"precipitation_probability_max":[90,10],"wind_speed_10m_max":[30,12]}}
        """;

    [Fact]
    public void Parses_forecast_from_the_current_hour()
    {
        var f = ForecastParser.Parse(Json, new DateTime(2026, 12, 4, 9, 20, 0, DateTimeKind.Utc)); // 10:20 local
        Assert.Equal(3.4, f.Temp);
        Assert.Equal(61, f.Code);
        Assert.True(f.IsDay);
        Assert.Equal(3, f.Hours.Count);
        Assert.Equal(10, f.Hours[0].Time.Hour);
        Assert.True(double.IsNaN(f.Hours[2].Temp));
        Assert.Equal(15000, f.Visibility);
        Assert.Equal(2, f.Days.Count);
        Assert.Equal(new DateTime(2026, 12, 4, 15, 54, 0), f.Days[0].Sunset);
        Assert.Equal(1.7, f.Next24hPrecip, 3);
        var (label, time, _) = WeatherText.NextSun(f);
        Assert.Equal("Sunset", label);
        Assert.Equal(15, time!.Value.Hour);
    }

    [Fact]
    public void Converts_units()
    {
        var us = Units.Imperial;
        Assert.Equal("32°", us.Deg(0));
        Assert.Equal("--", us.Deg(double.NaN));
        Assert.Equal("10 mph", us.WindText(16.09344));
        Assert.Equal("29.92 inHg", us.PressureText(1013.25).Replace(',', '.'));
        Assert.Equal("6.2 mi", us.VisibilityText(10000).Replace(',', '.'));
        var m = Units.Metric;
        Assert.Equal("21°", m.Deg(20.6));
        Assert.Equal("1.5 mm", m.PrecipText(1.5).Replace(',', '.'));
        Assert.Equal("1013 hPa", m.PressureText(1013.25));
    }

    [Fact]
    public void Describes_levels()
    {
        Assert.Equal("WSW", WeatherText.Compass(250));
        Assert.Equal("N", WeatherText.Compass(359));
        Assert.Equal("Moderate", WeatherText.UvLevel(4));
        Assert.Equal("Good", WeatherText.AqiLevel(42));
        Assert.Equal("Unhealthy", WeatherText.AqiLevel(180));
    }

    [Fact]
    public void Parses_air_quality_and_geocoding()
    {
        var aq = ForecastParser.ParseAirQuality("""{"current":{"us_aqi":57,"european_aqi":30,"pm2_5":12.3,"pm10":20,"ozone":40,"nitrogen_dioxide":10}}""");
        Assert.Equal(57, aq.UsAqi);
        var places = ForecastParser.ParseGeocoding("""{"results":[{"name":"Austin","latitude":30.27,"longitude":-97.74,"admin1":"Texas","country":"United States"},{"name":"Bad"}]}""");
        var p = Assert.Single(places);
        Assert.Equal("Texas, United States", p.Detail);
    }
}
