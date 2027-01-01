using System.Net;
using System.Net.Http.Headers;
using Arctolite.Core.Apps.Player.Casting;

namespace Arctolite.Tests;

public class PlayerCastingTests
{
    const string Description = """
    <?xml version="1.0"?>
    <root xmlns="urn:schemas-upnp-org:device-1-0">
      <device>
        <deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType>
        <friendlyName>Living room TV</friendlyName>
        <manufacturer>Acme</manufacturer><modelName>X100</modelName>
        <serviceList>
          <service><serviceType>urn:schemas-upnp-org:service:RenderingControl:1</serviceType><controlURL>/upnp/control/rc</controlURL></service>
          <service><serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType><controlURL>upnp/control/avt</controlURL></service>
        </serviceList>
      </device>
    </root>
    """;

    [Fact]
    public void Ssdp_ParsesAnswersAndDescriptions()
    {
        var h = Ssdp.ParseResponse("HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nLocation: http://192.168.1.20:8080/desc.xml\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\nUSN: uuid:abc::urn:x\r\n\r\n");
        Assert.NotNull(h);
        Assert.Equal("http://192.168.1.20:8080/desc.xml", h!["LOCATION"]);
        Assert.Null(Ssdp.ParseResponse("M-SEARCH * HTTP/1.1\r\n\r\n"));
        Assert.Contains("ST: urn:schemas-upnp-org:device:MediaRenderer:1", Ssdp.SearchMessage());

        var r = Ssdp.ParseDescription(Description, new Uri("http://192.168.1.20:8080/dev/desc.xml"), "uuid:abc")!;
        Assert.Equal("Living room TV", r.Name);
        Assert.Equal("Acme X100", r.Model);
        Assert.Equal("http://192.168.1.20:8080/dev/upnp/control/avt", r.AvTransportControl.ToString());
        Assert.Equal("http://192.168.1.20:8080/upnp/control/rc", r.RenderingControl!.ToString());
        Assert.Null(Ssdp.ParseDescription(Description.Replace("AVTransport", "ConnectionManager"), new Uri("http://192.168.1.20/"), "x"));
        Assert.True(Ssdp.IsPrivate(IPAddress.Parse("192.168.0.5")));
        Assert.False(Ssdp.IsPrivate(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void Soap_EscapesAndFormats()
    {
        var env = DlnaControl.Envelope(Ssdp.AvTransport, "Seek", new[] { ("Target", "0:01:02"), ("X", "a<b&c") });
        Assert.Contains("<u:Seek xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\">", env);
        Assert.Contains("<X>a&lt;b&amp;c</X>", env);
        var didl = DlnaControl.Didl("http://h/t/a&b.mp4", "Tom & Jerry", "video/mp4", 100, TimeSpan.FromSeconds(75));
        Assert.Contains("<dc:title>Tom &amp; Jerry</dc:title>", didl);
        Assert.Contains("http-get:*:video/mp4:DLNA.ORG_OP=01", didl);
        Assert.Contains("duration=\"0:01:15.000\"", didl);
        Assert.Equal("1:02:03", DlnaControl.FormatTime(new TimeSpan(1, 2, 3)));
        Assert.Equal(TimeSpan.FromSeconds(3723.5), DlnaControl.ParseTime("1:02:03.500"));
        Assert.Equal(TimeSpan.Zero, DlnaControl.ParseTime("NOT_IMPLEMENTED"));
    }

    sealed class FakeTv : HttpMessageHandler
    {
        public readonly List<(string action, string body)> Calls = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var action = req.Headers.GetValues("SOAPACTION").First();
            Calls.Add((action, await req.Content!.ReadAsStringAsync(ct)));
            string body = action.Contains("GetPositionInfo") ? "<s:Envelope xmlns:s=\"x\"><s:Body><u:R xmlns:u=\"y\"><RelTime>0:00:42</RelTime><TrackDuration>0:20:00</TrackDuration></u:R></s:Body></s:Envelope>"
                        : action.Contains("GetTransportInfo") ? "<s:Envelope xmlns:s=\"x\"><s:Body><u:R xmlns:u=\"y\"><CurrentTransportState>PLAYING</CurrentTransportState></u:R></s:Body></s:Envelope>" : "<ok/>";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    [Fact]
    public async Task Control_SendsAvTransportActions()
    {
        var tv = new FakeTv();
        var r = Ssdp.ParseDescription(Description, new Uri("http://192.168.1.20:8080/desc.xml"), "u")!;
        var c = new DlnaControl(r, new HttpClient(tv));
        await c.LoadAsync("http://192.168.1.2:5000/t/a.mp4", "A", "video/mp4", 10, null);
        await c.PlayAsync();
        await c.SeekAsync(TimeSpan.FromSeconds(90));
        await c.SetVolumeAsync(150);
        var st = await c.StatusAsync();
        Assert.Equal(new[] { "Stop", "SetAVTransportURI", "Play", "Seek", "SetVolume", "GetTransportInfo", "GetPositionInfo" }, tv.Calls.Select(x => x.action.Trim('"').Split('#')[1]));
        Assert.Contains("<Target>0:01:30</Target>", tv.Calls[3].body);
        Assert.Contains("<DesiredVolume>100</DesiredVolume>", tv.Calls[4].body);
        Assert.Equal(("PLAYING", TimeSpan.FromSeconds(42), TimeSpan.FromMinutes(20)), (st.State, st.Position, st.Duration));
    }

    [Theory]
    [InlineData("bytes=0-99", 0, 99)]
    [InlineData("bytes=100-", 100, 999)]
    [InlineData("bytes=-10", 990, 999)]
    [InlineData("bytes=500-5000", 500, 999)]
    [InlineData("bytes=1000-", -1, -1)]
    public void Range_Parses(string header, long start, long end) => Assert.Equal((start, end), MediaFileServer.ParseRange(header, 1000));

    [Fact]
    public async Task Server_ServesOnlyTheTokenPathWithRanges()
    {
        var file = Path.Combine(Path.GetTempPath(), "arc cast " + Guid.NewGuid().ToString("N") + ".mp4");
        var data = Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray();
        await File.WriteAllBytesAsync(file, data);
        try
        {
            using var server = new MediaFileServer(file, IPAddress.Loopback);
            using var http = new HttpClient();
            var url = server.UrlFor(IPAddress.Loopback);
            Assert.Contains(server.Token, url);
            var all = await http.GetByteArrayAsync(url);
            Assert.Equal(data, all);

            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new RangeHeaderValue(1000, 1009);
            var part = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.Equal(data.Skip(1000).Take(10), await part.Content.ReadAsByteArrayAsync());
            Assert.Equal("bytes 1000-1009/5000", part.Content.Headers.ContentRange!.ToString());
            Assert.Equal("video/mp4", part.Content.Headers.ContentType!.MediaType);

            var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, url));
            Assert.Equal(5000, head.Content.Headers.ContentLength);
            var wrong = await http.GetAsync($"http://127.0.0.1:{server.Port}/{new string('0', 32)}/x.mp4");
            Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        }
        finally { File.Delete(file); }
    }
}
