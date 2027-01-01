using System.Globalization;
using System.Net;
using Arctolite.Core.Apps.Maps;

namespace Arctolite.Tests;

public class OpeningHoursTests
{
    // 2026-12-07 is a Monday.
    static DateTime At(int day, int h, int m = 0) => new(2026, 12, day, h, m, 0);
    const int Mon = 7, Tue = 8, Wed = 9, Thu = 10, Fri = 11, Sat = 12, Sun = 13;

    static OpenState S(string oh, DateTime t, Func<DateOnly, bool>? ph = null) => OpeningHours.Parse(oh)!.State(t, ph);

    [Fact]
    public void Always_open()
    {
        var oh = OpeningHours.Parse("24/7")!;
        Assert.True(oh.AlwaysOpen);
        Assert.Equal(OpenState.Open, oh.State(At(Sun, 3)));
        Assert.Equal("Open 24 hours", oh.Describe(At(Sun, 3)));
        Assert.True(OpeningHours.Parse("Mo-Su 00:00-24:00")!.AlwaysOpen);
    }

    [Fact]
    public void Weekdays_saturday_and_public_holidays()
    {
        const string oh = "Mo-Fr 08:00-18:00; Sa 09:00-14:00; PH off";
        Assert.Equal(OpenState.Open, S(oh, At(Mon, 8)));
        Assert.Equal(OpenState.Open, S(oh, At(Fri, 17, 59)));
        Assert.Equal(OpenState.Closed, S(oh, At(Fri, 18)));
        Assert.Equal(OpenState.Closed, S(oh, At(Tue, 7, 59)));
        Assert.Equal(OpenState.Open, S(oh, At(Sat, 13)));
        Assert.Equal(OpenState.Closed, S(oh, At(Sat, 14, 30)));
        Assert.Equal(OpenState.Closed, S(oh, At(Sun, 12)));
        // A public holiday on a Tuesday.
        bool Holiday(DateOnly d) => d == new DateOnly(2026, 12, 8);
        Assert.Equal(OpenState.Closed, S(oh, At(Tue, 10), Holiday));
        Assert.Equal(OpenState.Open, S(oh, At(Wed, 10), Holiday));
    }

    [Fact]
    public void Lunch_break_and_additional_rules()
    {
        const string oh = "Mo-Fr 08:00-12:00,13:00-17:30, Sa 10:00-12:00";
        Assert.Equal(OpenState.Open, S(oh, At(Wed, 11)));
        Assert.Equal(OpenState.Closed, S(oh, At(Wed, 12, 30)));
        Assert.Equal(OpenState.Open, S(oh, At(Wed, 17)));
        Assert.Equal(OpenState.Open, S(oh, At(Sat, 11)));
        Assert.Equal(OpenState.Closed, S(oh, At(Sun, 11)));
    }

    [Fact]
    public void Later_rule_overrides_earlier_for_its_days()
    {
        const string oh = "Mo-Su 10:00-20:00; We off; Su 12:00-16:00";
        Assert.Equal(OpenState.Open, S(oh, At(Tue, 19)));
        Assert.Equal(OpenState.Closed, S(oh, At(Wed, 12)));
        Assert.Equal(OpenState.Closed, S(oh, At(Sun, 11)));
        Assert.Equal(OpenState.Open, S(oh, At(Sun, 13)));
    }

    [Fact]
    public void Past_midnight()
    {
        const string oh = "Fr-Sa 18:00-02:00";
        Assert.Equal(OpenState.Open, S(oh, At(Fri, 23)));
        Assert.Equal(OpenState.Open, S(oh, At(Sat, 1, 30)));
        Assert.Equal(OpenState.Closed, S(oh, At(Sat, 2)));
        Assert.Equal(OpenState.Open, S(oh, At(Sun, 0, 15)));
        Assert.Equal(OpenState.Closed, S(oh, At(Mon, 0, 15)));
        Assert.Equal(OpenState.Open, S("Mo-Su 06:00-24:00", At(Mon, 23, 59)));
    }

    [Fact]
    public void Day_lists_wraps_and_open_end()
    {
        Assert.Equal(OpenState.Open, S("Mo,We,Fr 09:00-12:00", At(Fri, 10)));
        Assert.Equal(OpenState.Closed, S("Mo,We,Fr 09:00-12:00", At(Thu, 10)));
        Assert.Equal(OpenState.Open, S("Fr-Mo 10:00-16:00", At(Sun, 10)));
        Assert.Equal(OpenState.Closed, S("Fr-Mo 10:00-16:00", At(Tue, 10)));
        Assert.Equal(OpenState.Open, S("Sa 18:00+", At(Sat, 23)));
        Assert.Equal(OpenState.Open, S("Mo-Fr", At(Mon, 3)));
        Assert.Equal(OpenState.Open, S("08:00-20:00", At(Sun, 9)));
    }

    [Fact]
    public void Months_dates_comments_and_unknown()
    {
        Assert.Equal(OpenState.Closed, S("Jan-Mar off; Apr-Dec Mo-Su 10:00-18:00", new DateTime(2026, 2, 10, 12, 0, 0)));
        Assert.Equal(OpenState.Open, S("Jan-Mar off; Apr-Dec Mo-Su 10:00-18:00", At(Mon, 12)));
        Assert.Equal(OpenState.Closed, S("Mo-Su 09:00-17:00; Dec 24-26 off", At(Sat, 12).AddDays(12))); // Dec 24
        Assert.Equal(OpenState.Open, S("Mo-Fr 09:00-17:00 \"by appointment\"", At(Mon, 10)));
        Assert.Equal(OpenState.Unknown, S("Mo-Fr unknown", At(Mon, 10)));
        Assert.Equal(OpenState.Open, S("Mo-Fr 08:00-17:00 || Sa-Su 10:00-12:00", At(Sat, 11)));
    }

    [Theory]
    [InlineData("sunrise-sunset")]
    [InlineData("Mo[1] 10:00-12:00")]
    [InlineData("week 1-26 Mo 10:00-12:00")]
    [InlineData("Mo-Fr 25:00-26:00")]
    [InlineData("call us")]
    [InlineData("")]
    public void Unsupported_is_null(string text) => Assert.Null(OpeningHours.Parse(text));

    [Fact]
    public void Next_change_and_description()
    {
        var c = CultureInfo.GetCultureInfo("en-GB");
        var oh = OpeningHours.Parse("Mo-Fr 08:00-18:00; Sa 09:00-14:00; PH off")!;
        Assert.Equal(At(Mon, 18), oh.NextChange(At(Mon, 10)));
        Assert.Equal(At(Sun + 1, 8), oh.NextChange(At(Sun, 20)));
        Assert.Equal("Open · closes 18:00", oh.Describe(At(Mon, 10), culture: c));
        Assert.Equal("Closed · opens tomorrow 08:00", oh.Describe(At(Sun, 20), culture: c));
        Assert.Equal("Closed · opens 09:00", oh.Describe(At(Sat, 7), culture: c));
        Assert.Equal("Closed · opens Mon 08:00", oh.Describe(At(Sat, 15), culture: c));
        // Past midnight: closes the next morning.
        var bar = OpeningHours.Parse("Fr-Sa 18:00-02:00")!;
        Assert.Equal(new DateTime(2026, 12, 12, 2, 0, 0), bar.NextChange(At(Fri, 23)));
    }
}

public class NearbySearchTests
{
    const string Json = """
        {"elements":[
          {"type":"node","id":1,"lat":48.8590,"lon":2.2950,"tags":{"amenity":"cafe","name":"Near","opening_hours":"24/7","cuisine":"coffee_shop;bagel"}},
          {"type":"way","id":2,"center":{"lat":48.8650,"lon":2.3000},"tags":{"amenity":"cafe","name":"Far","addr:street":"Rue X","addr:housenumber":"3","addr:postcode":"75007","addr:city":"Paris","website":"example.com"}},
          {"type":"node","id":3,"lat":48.86,"lon":2.29,"tags":{"amenity":"cafe"}},
          {"type":"node","id":1,"lat":48.8590,"lon":2.2950,"tags":{"amenity":"cafe","name":"Near"}},
          {"type":"node","id":4,"lat":48.8600,"lon":2.2960,"tags":{"amenity":"cafe","name":"Closed","opening_hours":"Mo-Fr 08:00-09:00"}}
        ]}
        """;

    [Fact]
    public void Query_has_filters_radius_and_names()
    {
        var q = NearbySearch.Query(NearbySearch.Category("atm")!, 48.8584, 2.2945, 1500);
        Assert.StartsWith("[out:json][timeout:25];(", q);
        Assert.Contains("nwr[\"amenity\"=\"atm\"][\"name\"](around:1500,48.8584,2.2945);", q);
        Assert.Contains("nwr[\"amenity\"=\"bank\"][\"atm\"=\"yes\"][\"name\"](around:1500,48.8584,2.2945);", q);
        Assert.EndsWith("out center tags 120;", q);
        Assert.Contains("around:10000,", NearbySearch.Query(NearbySearch.Categories[0], 1, 1, 99999));
    }

    [Fact]
    public void Parse_sorts_dedupes_and_reads_tags()
    {
        var list = NearbySearch.Parse(Json, 48.8584, 2.2945);
        Assert.Equal(new[] { "Near", "Closed", "Far" }, list.Select(p => p.Name));
        var near = list[0];
        Assert.Equal("n1", near.Id);
        Assert.Equal("Coffee shop · Bagel", near.Kind);
        Assert.True(near.Hours!.AlwaysOpen);
        var far = list[2];
        Assert.Equal("w2", far.Id);
        Assert.Equal("Rue X 3, 75007 Paris", far.Address);
        Assert.Equal("https://example.com/", far.Website);
        Assert.Equal("Cafe", far.Kind);
        var open = NearbySearch.OpenNow(list, new DateTime(2026, 12, 7, 12, 0, 0)).ToList();
        Assert.Equal(new[] { "Near" }, open.Select(p => p.Name));
    }

    [Fact]
    public void Distance_text()
    {
        Assert.Equal("350 m", NearbySearch.Distance(347));
        Assert.Equal("1.2 km", NearbySearch.Distance(1234).Replace(',', '.'));
    }

    sealed class Fake : HttpMessageHandler
    {
        public int Calls;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string? Agent, Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            Agent = r.Headers.UserAgent.ToString();
            Body = await r.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(Status) { Content = new StringContent(Json) };
        }
    }

    [Fact]
    public async Task Client_caches_and_spaces_requests()
    {
        var fake = new Fake();
        var http = new HttpClient(fake);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteMaps/3.5");
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var waits = new List<TimeSpan>();
        var s = new NearbySearch(http, () => now);
        Task Delay(TimeSpan t, CancellationToken _) { waits.Add(t); now += t; return Task.CompletedTask; }
        var cafe = NearbySearch.Category("coffee")!;
        var a = await s.SearchAsync(cafe, 48.8584, 2.2941, 1500, default, Delay);
        var b = await s.SearchAsync(cafe, 48.85842, 2.29412, 1500, default, Delay); // the same spot, rounded
        Assert.Same(a, b);
        Assert.Equal(1, fake.Calls);
        Assert.StartsWith("data=", fake.Body);
        Assert.StartsWith("ArctoliteMaps/", fake.Agent);
        await s.SearchAsync(NearbySearch.Category("food")!, 48.8584, 2.2945, 1500, default, Delay);
        Assert.Equal(2, fake.Calls);
        Assert.Single(waits);
        Assert.Equal(NearbySearch.MinInterval, waits[0]);
        now += NearbySearch.CacheFor;
        await s.SearchAsync(cafe, 48.8584, 2.2941, 1500, default, Delay);
        Assert.Equal(3, fake.Calls); // the cache expired
    }

    [Fact]
    public async Task Busy_server_says_so()
    {
        var s = new NearbySearch(new HttpClient(new Fake { Status = (HttpStatusCode)429 }));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => s.SearchAsync(NearbySearch.Categories[0], 1, 1, 1000, default, (_, _) => Task.CompletedTask));
        Assert.Contains("busy", ex.Message);
    }
}
