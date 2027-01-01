using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.Camera;

/// <summary>What a scanned code contains, in words, and what clicking "Open" does.</summary>
public sealed record CodeContent(string Kind, string Display, string? OpenUri, string? CopyText, string? SecondaryCopy = null, string? SecondaryLabel = null)
{
    /// <summary>
    /// Reads a code's text: web addresses, email, phone and text-message links, Wi-Fi logins ("WIFI:S:name;P:pass;;"),
    /// map locations ("geo:"), contact cards, and plain text or product numbers.
    /// </summary>
    public static CodeContent From(string text, bool isQr)
    {
        var t = text.Trim();
        if (Uri.TryCreate(t, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return new CodeContent("Website", uri.Host + (uri.PathAndQuery.Length > 1 ? uri.PathAndQuery : ""), uri.AbsoluteUri, t);
        if (Regex.IsMatch(t, @"^www\.[^\s]+\.[a-z]{2,}", RegexOptions.IgnoreCase))
            return new CodeContent("Website", t, "https://" + t, t);
        if (t.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return new CodeContent("Email", t[7..].Split('?')[0], t, t[7..].Split('?')[0]);
        if (t.StartsWith("MATMSG:", StringComparison.OrdinalIgnoreCase))
        {
            var to = Field(t, "TO");
            return new CodeContent("Email", to ?? t, to is null ? null : "mailto:" + to, to ?? t);
        }
        if (t.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
            return new CodeContent("Phone number", t[4..], Dial("tel:", t[4..]), t[4..]);
        if (t.StartsWith("sms:", StringComparison.OrdinalIgnoreCase) || t.StartsWith("smsto:", StringComparison.OrdinalIgnoreCase))
        {
            var number = t[(t.IndexOf(':') + 1)..].Split(':', '?')[0];
            return new CodeContent("Text message", number, Dial("sms:", number), number);
        }
        if (t.StartsWith("WIFI:", StringComparison.OrdinalIgnoreCase))
        {
            var ssid = Field(t, "S") ?? "";
            var pass = Field(t, "P");
            var type = Field(t, "T");
            var display = "Network “" + ssid + "”" + (string.IsNullOrEmpty(type) || type.Equals("nopass", StringComparison.OrdinalIgnoreCase) ? "" : " (" + type + ")");
            return new CodeContent("Wi-Fi network", display, "x-apple.systempreferences:com.apple.wifi-settings-extension", ssid, pass, pass is null ? null : "Copy Password");
        }
        if (t.StartsWith("geo:", StringComparison.OrdinalIgnoreCase))
        {
            var coords = t[4..].Split('?')[0];
            return new CodeContent("Location", coords, "https://maps.apple.com/?q=" + Uri.EscapeDataString(coords), coords);
        }
        if (t.StartsWith("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase))
        {
            var name = Regex.Match(t, @"^FN[^:]*:(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            return new CodeContent("Contact", name.Length > 0 ? name : "Contact card", null, t);
        }
        if (!isQr && Regex.IsMatch(t, @"^\d{8,14}$"))
            return new CodeContent("Product barcode", t, "https://duckduckgo.com/?q=" + t, t);
        return new CodeContent(isQr ? "Text" : "Barcode", t, null, t);
    }

    /// <summary>A number to call or text: only what a number is made of goes to the phone app (nothing for anything else).</summary>
    static string? Dial(string scheme, string number) { var n = Uri.UnescapeDataString(number); return Regex.IsMatch(n, @"^\+?[\d\s().-]{2,24}$") ? scheme + Regex.Replace(n, @"[^\d+]", "") : null; }

    /// <summary>A field of a "KEY:value;KEY:value;;" code; backslash escapes are honoured.</summary>
    static string? Field(string text, string key)
    {
        var m = Regex.Match(text, @"(?:^|[:;])" + key + @":((?:\\.|[^;])*)", RegexOptions.IgnoreCase);
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1") : null;
    }
}
