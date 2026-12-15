using System.Net;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>Web snippets on a board: cleaning up a typed address, and a page's title from its HTML.</summary>
public static partial class WebSnippet
{
    /// <summary>
    /// A typed or pasted address as an http(s) URL ("example.com/x" → "https://example.com/x"); null when it isn't
    /// one (spaces, no dot in the host, other schemes such as file: or javascript:).
    /// </summary>
    public static string? NormalizeUrl(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Any(char.IsWhiteSpace)) return null;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return null;
        if (!u.Host.Contains('.') && u.Host != "localhost") return null;
        return u.AbsoluteUri;
    }

    /// <summary>The host without "www." ("https://www.example.com/a" → "example.com").</summary>
    public static string Host(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var h = u.Host;
        return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h;
    }

    [GeneratedRegex(@"<meta\s+[^>]*(?:property|name)\s*=\s*[""']og:title[""'][^>]*content\s*=\s*[""']([^""']*)[""']|<meta\s+[^>]*content\s*=\s*[""']([^""']*)[""'][^>]*(?:property|name)\s*=\s*[""']og:title[""']", RegexOptions.IgnoreCase)]
    private static partial Regex OgTitle();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTag();

    /// <summary>The page's title: og:title, else &lt;title&gt;, decoded and on one line; null when there's none.</summary>
    public static string? ParseTitle(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        string? raw = null;
        var og = OgTitle().Match(html);
        if (og.Success) raw = og.Groups[1].Success && og.Groups[1].Length > 0 ? og.Groups[1].Value : og.Groups[2].Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            var m = TitleTag().Match(html);
            if (m.Success) raw = m.Groups[1].Value;
        }
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = Regex.Replace(WebUtility.HtmlDecode(raw), @"\s+", " ").Trim();
        if (t.Length > 200) t = t[..199] + "…";
        return t.Length == 0 ? null : t;
    }
}
