using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.Player.Casting;

/// <summary>A DLNA / UPnP TV or speaker that can play a URL (a MediaRenderer with an AVTransport service).</summary>
public sealed record DlnaRenderer(string Usn, string Name, string Model, Uri Location, Uri AvTransportControl, Uri? RenderingControl)
{
    public string Host => Location.Host;
}

/// <summary>
/// Finds DLNA MediaRenderers with SSDP (an M-SEARCH to 239.255.255.250:1900, then each answer's device description).
/// </summary>
public static class Ssdp
{
    public const string MediaRenderer = "urn:schemas-upnp-org:device:MediaRenderer:1";
    public const string AvTransport = "urn:schemas-upnp-org:service:AVTransport:1";
    public const string RenderingControlType = "urn:schemas-upnp-org:service:RenderingControl:1";
    static readonly IPEndPoint Group = new(IPAddress.Parse("239.255.255.250"), 1900);

    public static string SearchMessage(string st = MediaRenderer, int mx = 2) =>
        "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: " + mx.ToString(CultureInfo.InvariantCulture) + "\r\nST: " + st + "\r\nUSER-AGENT: Windows/10 UPnP/1.1 ArctolitePlayer/3.5\r\n\r\n";

    /// <summary>The headers of an SSDP answer (names upper-cased), or null when it isn't one.</summary>
    public static Dictionary<string, string>? ParseResponse(string text)
    {
        var lines = text.Split("\r\n");
        if (lines.Length == 0 || !(lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) || lines[0].StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase))) return null;
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            int c = l.IndexOf(':');
            if (c <= 0) continue;
            h[l[..c].Trim().ToUpperInvariant()] = l[(c + 1)..].Trim();
        }
        return h.ContainsKey("LOCATION") ? h : null;
    }

    /// <summary>
    /// Reads a device description: its friendly name and the AVTransport / RenderingControl control URLs, made
    /// absolute against URLBase or the description's own address. Null without an AVTransport service.
    /// </summary>
    public static DlnaRenderer? ParseDescription(string xml, Uri location, string usn)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); } catch { return null; }
        XNamespace ns = "urn:schemas-upnp-org:device-1-0";
        var root = doc.Root;
        if (root is null) return null;
        var baseUri = Uri.TryCreate((string?)root.Element(ns + "URLBase"), UriKind.Absolute, out var ub) ? ub : location;
        // The renderer may be an embedded device: search every device for the services.
        var devices = root.Descendants(ns + "device").ToList();
        var dev = devices.FirstOrDefault(d => ((string?)d.Element(ns + "deviceType") ?? "").StartsWith("urn:schemas-upnp-org:device:MediaRenderer", StringComparison.OrdinalIgnoreCase)) ?? devices.FirstOrDefault();
        if (dev is null) return null;
        Uri? Control(string typePrefix)
        {
            var svc = devices.SelectMany(d => d.Element(ns + "serviceList")?.Elements(ns + "service") ?? Enumerable.Empty<XElement>())
                .FirstOrDefault(s => ((string?)s.Element(ns + "serviceType") ?? "").StartsWith(typePrefix, StringComparison.OrdinalIgnoreCase));
            var url = (string?)svc?.Element(ns + "controlURL");
            if (string.IsNullOrWhiteSpace(url)) return null;
            return Uri.TryCreate(baseUri, url.Trim(), out var u) && u.Scheme is "http" or "https" ? u : null;
        }
        var av = Control("urn:schemas-upnp-org:service:AVTransport:");
        if (av is null) return null;
        var name = ((string?)dev.Element(ns + "friendlyName"))?.Trim();
        var model = string.Join(" ", new[] { (string?)dev.Element(ns + "manufacturer"), (string?)dev.Element(ns + "modelName") }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
        return new DlnaRenderer(usn, string.IsNullOrEmpty(name) ? location.Host : name, model, location, av, Control("urn:schemas-upnp-org:service:RenderingControl:"));
    }

    /// <summary>
    /// Sends M-SEARCH twice and collects renderers that answer within <paramref name="wait"/>. Only private LAN
    /// addresses are followed (a description URL elsewhere is ignored).
    /// </summary>
    public static async Task<List<DlnaRenderer>> DiscoverAsync(HttpClient http, TimeSpan wait, Action<DlnaRenderer>? found = null, CancellationToken ct = default)
    {
        var result = new List<DlnaRenderer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        var msg = Encoding.ASCII.GetBytes(SearchMessage());
        await udp.SendAsync(msg, msg.Length, Group).ConfigureAwait(false);
        var until = DateTime.UtcNow + wait;
        bool second = false;
        var fetches = new List<Task>();
        while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            if (!second && DateTime.UtcNow > until - wait / 2) { second = true; try { await udp.SendAsync(msg, msg.Length, Group).ConfigureAwait(false); } catch { } }
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(until - DateTime.UtcNow + TimeSpan.FromMilliseconds(10));
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            var h = ParseResponse(Encoding.UTF8.GetString(r.Buffer));
            if (h is null || !Uri.TryCreate(h["LOCATION"], UriKind.Absolute, out var loc) || loc.Scheme != "http") continue;
            if (!IPAddress.TryParse(loc.Host, out var ip) || !IsPrivate(ip)) continue;
            var usn = h.TryGetValue("USN", out var u) ? u.Split("::")[0] : loc.ToString();
            if (!seen.Add(usn)) continue;
            fetches.Add(Task.Run(async () =>
            {
                try
                {
                    using var fc = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    fc.CancelAfter(TimeSpan.FromSeconds(4));
                    var xml = await http.GetStringAsync(loc, fc.Token).ConfigureAwait(false);
                    if (ParseDescription(xml, loc, usn) is { } dev)
                    {
                        lock (result) result.Add(dev);
                        found?.Invoke(dev);
                    }
                }
                catch { }
            }, ct));
        }
        try { await Task.WhenAll(fetches).ConfigureAwait(false); } catch { }
        lock (result) return result.ToList();
    }

    /// <summary>10/8, 172.16/12, 192.168/16, 169.254/16 (link-local).</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>The address of this PC that the renderer can reach (the interface Windows would use to talk to it).</summary>
    public static IPAddress? LocalAddressFor(string remoteHost)
    {
        try
        {
            if (!IPAddress.TryParse(remoteHost, out var remote)) return null;
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(new IPEndPoint(remote, 1900)); // UDP connect only picks the route: nothing is sent
            return (s.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch { return null; }
    }
}

/// <summary>Position and state read back from a renderer.</summary>
public sealed record DlnaStatus(string State, TimeSpan Position, TimeSpan Duration);

/// <summary>UPnP AVTransport (and RenderingControl volume) over SOAP: play a URL, pause, seek, stop.</summary>
public sealed class DlnaControl
{
    readonly HttpClient _http;
    public DlnaRenderer Renderer { get; }

    public DlnaControl(DlnaRenderer renderer, HttpClient http) { Renderer = renderer; _http = http; }

    public static string Envelope(string service, string action, IEnumerable<(string name, string value)> args)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>")
          .Append("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>")
          .Append("<u:").Append(action).Append(" xmlns:u=\"").Append(service).Append("\">");
        foreach (var (n, v) in args) sb.Append('<').Append(n).Append('>').Append(SecurityElement.Escape(v)).Append("</").Append(n).Append('>');
        sb.Append("</u:").Append(action).Append("></s:Body></s:Envelope>");
        return sb.ToString();
    }

    /// <summary>DIDL-Lite metadata for the URL (title and type), which many TVs require.</summary>
    public static string Didl(string url, string title, string mime, long? sizeBytes = null, TimeSpan? duration = null)
    {
        string upnpClass = mime.StartsWith("audio/", StringComparison.Ordinal) ? "object.item.audioItem.musicTrack" : "object.item.videoItem";
        var res = new StringBuilder("<res protocolInfo=\"http-get:*:").Append(mime).Append(":").Append(DlnaFlags(mime)).Append('"');
        if (sizeBytes is { } sz) res.Append(" size=\"").Append(sz.ToString(CultureInfo.InvariantCulture)).Append('"');
        if (duration is { } d && d > TimeSpan.Zero) res.Append(" duration=\"").Append(FormatTime(d)).Append(".000\"");
        res.Append('>').Append(SecurityElement.Escape(url)).Append("</res>");
        return "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">"
               + "<item id=\"0\" parentID=\"-1\" restricted=\"1\"><dc:title>" + SecurityElement.Escape(title) + "</dc:title><upnp:class>" + upnpClass + "</upnp:class>"
               + res + "</item></DIDL-Lite>";
    }

    /// <summary>DLNA.ORG flags: seekable by byte range, streaming transfer.</summary>
    public static string DlnaFlags(string mime) => "DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000";

    public static string FormatTime(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}");
    }

    public static TimeSpan ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Contains("NOT_IMPLEMENTED", StringComparison.OrdinalIgnoreCase)) return TimeSpan.Zero;
        var parts = s.Trim().Split(':');
        if (parts.Length != 3) return TimeSpan.Zero;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)) return TimeSpan.Zero;
        return new TimeSpan(h, m, 0) + TimeSpan.FromSeconds(sec);
    }

    async Task<XDocument> Call(Uri control, string service, string action, params (string, string)[] args)
    {
        var body = Envelope(service, action, new[] { ("InstanceID", "0") }.Concat(args));
        using var req = new HttpRequestMessage(HttpMethod.Post, control) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        req.Content.Headers.ContentType!.CharSet = "utf-8";
        req.Headers.TryAddWithoutValidation("SOAPACTION", "\"" + service + "#" + action + "\"");
        using var res = await _http.SendAsync(req).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{Renderer.Name} refused {action} ({(int)res.StatusCode})");
        try { return XDocument.Parse(text); } catch { return new XDocument(); }
    }

    Task<XDocument> Av(string action, params (string, string)[] args) => Call(Renderer.AvTransportControl, Ssdp.AvTransport, action, args);

    public async Task LoadAsync(string url, string title, string mime, long? size, TimeSpan? duration)
    {
        try { await Av("Stop").ConfigureAwait(false); } catch { } // some TVs refuse a new URL while playing
        await Av("SetAVTransportURI", ("CurrentURI", url), ("CurrentURIMetaData", Didl(url, title, mime, size, duration))).ConfigureAwait(false);
    }

    public Task PlayAsync() => Av("Play", ("Speed", "1"));
    public Task PauseAsync() => Av("Pause");
    public Task StopAsync() => Av("Stop");
    public Task SeekAsync(TimeSpan to) => Av("Seek", ("Unit", "REL_TIME"), ("Target", FormatTime(to)));

    public async Task SetVolumeAsync(int percent)
    {
        if (Renderer.RenderingControl is not { } rc) return;
        await Call(rc, Ssdp.RenderingControlType, "SetVolume", ("Channel", "Master"), ("DesiredVolume", Math.Clamp(percent, 0, 100).ToString(CultureInfo.InvariantCulture))).ConfigureAwait(false);
    }

    public async Task<DlnaStatus> StatusAsync()
    {
        var info = await Av("GetTransportInfo").ConfigureAwait(false);
        var pos = await Av("GetPositionInfo").ConfigureAwait(false);
        string Value(XDocument d, string name) => d.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? "";
        return new DlnaStatus(Value(info, "CurrentTransportState"), ParseTime(Value(pos, "RelTime")), ParseTime(Value(pos, "TrackDuration")));
    }
}
