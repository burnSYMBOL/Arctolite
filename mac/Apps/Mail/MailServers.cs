using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Arctolite.Core.Apps.Mail;

namespace Arctolite.UI.Apps.Mail;

/// <summary>A provider's servers as Mozilla's free list knows them.</summary>
sealed record MailServers(string Imap, int ImapPort, MailSecurity ImapSafety, string Smtp, int SmtpPort, MailSecurity SmtpSafety, string User)
{
    const string List = "https://autoconfig.thunderbird.net/v1.1/"; static HttpClient? _http;
    /// <summary>For the checks: answers instead of the internet (null: not in the list).</summary>
    public static Func<string, Task<string?>>? Pretend { get; set; }

    /// <summary>The part behind the @, the way it stands in the internet's own names; null when there is none.</summary>
    public static string? DomainOf(string address) { var d = address[(address.LastIndexOf('@') + 1)..].Trim().TrimEnd('.').ToLowerInvariant(); try { d = new IdnMapping().GetAscii(d); } catch (ArgumentException) { return null; } return address.Contains('@') && IsHost(d) ? d : null; }
    static bool IsHost(string h) => h.Length is > 3 and < 254 && Regex.IsMatch(h, @"^(?!-)[a-z0-9-]{1,63}(\.[a-z0-9-]{1,63})+$") && !IPAddress.TryParse(h, out _);

    /// <summary>Asks the list, once, about a domain. Nothing else is sent. Null: it doesn't know it (or only without encryption).</summary>
    public static async Task<MailServers?> Ask(string address, CancellationToken stop)
    {
        if (DomainOf(address) is not { } domain) return null; var url = List + domain; string? xml; if (Pretend is { } p) xml = await p(url); else { _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 300_000 }; using var r = await _http.GetAsync(url, stop); if (r.StatusCode == HttpStatusCode.NotFound) return null; r.EnsureSuccessStatusCode(); xml = await r.Content.ReadAsStringAsync(stop); } return xml is null ? null : Read(xml, address);
    }
    internal static MailServers? Read(string xml, string address)
    {
        XDocument d; try { using var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 300_000 }); d = XDocument.Load(r); } catch (XmlException) { throw new FormatException("The answer couldn't be read."); }
        (string Host, int Port, MailSecurity Safety, string User)? Best(string tag, string type) => d.Descendants(tag).Where(x => (string?)x.Attribute("type") == type).Select(x => (Host: x.Element("hostname")?.Value.Trim().ToLowerInvariant() ?? "", Port: int.TryParse(x.Element("port")?.Value, out var n) ? n : 0, Socket: x.Element("socketType")?.Value.Trim().ToUpperInvariant(), User: x.Element("username")?.Value.Trim() ?? "")).Where(x => IsHost(x.Host) && x.Port is > 0 and < 65536 && x.Socket is "SSL" or "STARTTLS").OrderBy(x => x.Socket == "SSL" ? 0 : 1).Select(x => ((string, int, MailSecurity, string)?)(x.Host, x.Port, x.Socket == "SSL" ? MailSecurity.SslOnConnect : MailSecurity.StartTls, x.User)).FirstOrDefault();
        if (Best("incomingServer", "imap") is not { } i || Best("outgoingServer", "smtp") is not { } o) return null; int at = address.LastIndexOf('@'); var user = i.User.Replace("%EMAILADDRESS%", address.Trim()).Replace("%EMAILLOCALPART%", address[..at].Trim()).Replace("%EMAILDOMAIN%", address[(at + 1)..].Trim()); return new(i.Host, i.Port, i.Safety, o.Host, o.Port, o.Safety, user.Contains('%') || user.Length > 200 ? "" : user);
    }
}
