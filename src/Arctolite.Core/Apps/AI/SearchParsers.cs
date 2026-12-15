using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Arctolite.Core.Apps.AI;

/// <summary>Why a result page couldn't be used (the engine backs off from the provider for the blocking kinds).</summary>
public enum SearchBlock { None, Captcha, Consent, RateLimited, JsRequired, Unsupported }

/// <summary>
/// Reads the organic results out of each search engine's HTML result page (ads, "people also ask", videos carousels
/// and the engines' own links are skipped) and recognises pages that aren't results: CAPTCHAs, consent walls,
/// "unusual traffic" notices and JavaScript-only challenges. Nothing here tries to get past such a page — the
/// searcher just moves on to the next provider.
/// </summary>
public static partial class SearchParsers
{
    static readonly HtmlParser Parser = new(new HtmlParserOptions { IsScripting = false, IsKeepingSourceReferences = false });

    public static IHtmlDocument Parse(string html) => Parser.ParseDocument(html);

    public static List<SearchHit> Parse(SearchProviderKind kind, string html, int max = 10) => kind switch
    {
        SearchProviderKind.Google => Google(html, max),
        SearchProviderKind.DuckDuckGo => DuckDuckGo(html, max),
        SearchProviderKind.Bing => Bing(html, max),
        SearchProviderKind.Brave => Brave(html, max),
        SearchProviderKind.Startpage => Startpage(html, max),
        SearchProviderKind.Yahoo => Yahoo(html, max),
        SearchProviderKind.Yandex => Yandex(html, max),
        _ => new(),
    };

    // ---------------------------------------------------------------- block pages

    [GeneratedRegex(@"unusual traffic|automated queries|not a robot|g-recaptcha|h-captcha|hcaptcha|cf-turnstile|captcha|solve the challenge|one last step|anomaly-modal|bots use duckduckgo|challenge-form|verify you are human|are you a robot|confirm you'?re a human|detected unusual|blocked.{0,40}request", RegexOptions.IgnoreCase)]
    private static partial Regex CaptchaRx();
    [GeneratedRegex(@"before you continue to google|consent\.google\.|consent\.yahoo\.com|guce\.yahoo|we value your privacy|cookie consent|accept all cookies|consent\.youtube", RegexOptions.IgnoreCase)]
    private static partial Regex ConsentRx();
    [GeneratedRegex(@"enablejs|please click here if you are not redirected|turn on javascript|enable javascript|javascript is (disabled|required)|requires javascript|anubis|making sure you'?re not a bot|verifying your request|just a moment\.\.\.|checking your browser|noscript>\s*<meta[^>]+refresh", RegexOptions.IgnoreCase)]
    private static partial Regex JsRx();
    [GeneratedRegex(@"browser isn'?t supported|update your browser|unsupported browser", RegexOptions.IgnoreCase)]
    private static partial Regex UnsupportedRx();

    /// <summary>
    /// Whether a response is a block page rather than results. <paramref name="hitsFound"/> &gt; 0 means real results
    /// were parsed, in which case only hard signals (status, redirect target) count — a result snippet may well
    /// mention the word "captcha".
    /// </summary>
    public static SearchBlock DetectBlock(int status, Uri? finalUri, string? html, int hitsFound)
    {
        var url = finalUri?.AbsoluteUri ?? "";
        if (status == 429) return SearchBlock.RateLimited;
        if (Regex.IsMatch(url, @"/sorry/|showcaptcha|captcha|/challenge|checkpoint", RegexOptions.IgnoreCase)) return SearchBlock.Captcha;
        if (Regex.IsMatch(url, @"consent\.|guce\.|/consent", RegexOptions.IgnoreCase)) return SearchBlock.Consent;
        if (hitsFound > 0) return SearchBlock.None;
        if (status is 403 or 503 && html is not null && CaptchaRx().IsMatch(html)) return SearchBlock.Captcha;
        if (status is 403 or 503) return SearchBlock.RateLimited;
        if (string.IsNullOrEmpty(html)) return SearchBlock.None;
        // Only look at the visible part and the first bit of markup (big result pages are slow to scan otherwise).
        var head = html.Length > 200_000 ? html[..200_000] : html;
        if (CaptchaRx().IsMatch(head)) return SearchBlock.Captcha;
        if (ConsentRx().IsMatch(head)) return SearchBlock.Consent;
        if (JsRx().IsMatch(head)) return SearchBlock.JsRequired;
        if (UnsupportedRx().IsMatch(head)) return SearchBlock.Unsupported;
        return SearchBlock.None;
    }

    // ---------------------------------------------------------------- shared helpers

    static readonly string[] EngineHosts = { "bing.com", "duckduckgo.com", "search.yahoo.com", "search.brave.com", "startpage.com", "msn.com/en-us/search", "doubleclick.net", "googleadservices.com" };

    static string Text(IElement? e) => e is null ? "" : Collapse(e.TextContent);

    [GeneratedRegex(@"\s+")] private static partial Regex WsRx();
    public static string Collapse(string? s) => s is null ? "" : WsRx().Replace(s, " ").Trim();

    /// <summary>An absolute http(s) URL that isn't the search engine itself, or null.</summary>
    public static string? CleanUrl(string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        if (href.StartsWith("//", StringComparison.Ordinal)) href = "https:" + href;
        if (!Uri.TryCreate(href, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
        if (IsEngineUrl(u)) return null;
        // Drop the fragment (it doesn't change the page).
        return u.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
    }

    [GeneratedRegex(@"^(www\.)?google\.[a-z.]+$")] private static partial Regex GoogleHostRx();
    [GeneratedRegex(@"^(www\.)?yandex\.[a-z.]+$")] private static partial Regex YandexHostRx();

    /// <summary>The search engines' own pages (their search, redirect and ad links), never a result.</summary>
    static bool IsEngineUrl(Uri u)
    {
        var host = u.Host.ToLowerInvariant();
        var path = u.AbsolutePath.ToLowerInvariant();
        if (GoogleHostRx().IsMatch(host) || YandexHostRx().IsMatch(host))
            return path is "/" or "" || path.StartsWith("/search") || path.StartsWith("/url") || path.StartsWith("/aclk") || path.StartsWith("/sorry") || path.StartsWith("/clck") || path.StartsWith("/showcaptcha");
        foreach (var h in EngineHosts)
        {
            if (h.Contains('/')) { if ((host + path).Contains(h, StringComparison.Ordinal)) return true; }
            else if (host == h || host.EndsWith("." + h, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static SearchHit? Hit(SearchProviderKind kind, string? title, string? url, string? snippet, int rank)
    {
        url = CleanUrl(url);
        title = Collapse(title);
        if (url is null || title.Length == 0) return null;
        return new SearchHit(title, url, Collapse(snippet), kind, rank);
    }

    static void AddHit(List<SearchHit> list, SearchHit? hit, int max)
    {
        if (hit is null || list.Count >= max) return;
        if (list.Any(h => h.Url == hit.Url)) return;
        list.Add(hit with { Rank = list.Count + 1 });
    }

    static string? Query(string url, string name)
    {
        int q = url.IndexOf('?');
        if (q < 0) return null;
        var values = HttpUtility.ParseQueryString(url[(q + 1)..].Replace("&amp;", "&"));
        return values[name];
    }

    // ---------------------------------------------------------------- Google

    /// <summary>
    /// Google's result page — the full (JavaScript) layout's result blocks (a link holding an &lt;h3&gt;) and the basic
    /// HTML layout's (/url?q= links). Ads (#tads, #bottomads, [data-text-ad]) are skipped.
    /// </summary>
    public static List<SearchHit> Google(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var h3 in doc.QuerySelectorAll("a h3, a div[role=heading]"))
        {
            var a = h3.Closest("a");
            if (a is null || IsGoogleAd(a)) continue;
            var url = UnwrapGoogle(a.GetAttribute("href"));
            var block = a.Closest("div.g, div[data-hveid], div.MjjYud, div.tF2Cxc, div.Gx5Zad, div.ezO2md") ?? a.ParentElement?.ParentElement;
            string snippet = "";
            if (block is not null)
            {
                var s = block.QuerySelector("div.VwiC3b, div[data-sncf], span.aCOpRe, div[style*='-webkit-line-clamp'], div.BNeawe.s3v9rd, span.FrIlee");
                snippet = s is not null ? Text(s) : Collapse(block.TextContent).Replace(Text(h3), "").Trim();
            }
            AddHit(list, Hit(SearchProviderKind.Google, Text(h3), url, Truncate(snippet, 400), 0), max);
        }
        if (list.Count == 0)
        {
            // The basic HTML page (no <h3>): result links go through /url?q=.
            foreach (var a in doc.QuerySelectorAll("a[href^='/url?']"))
            {
                if (IsGoogleAd(a)) continue;
                var title = Text(a.QuerySelector("span.CVA68e, div.BNeawe, span") ?? a);
                var block = a.Closest("div.ezO2md, div.Gx5Zad, div.xpd") ?? a.ParentElement;
                var snippet = block?.QuerySelector("span.FrIlee, div.BNeawe.s3v9rd, div.kCrYT ~ div") is { } sn ? Text(sn) : "";
                AddHit(list, Hit(SearchProviderKind.Google, title, UnwrapGoogle(a.GetAttribute("href")), Truncate(snippet, 400), 0), max);
            }
        }
        return list;
    }

    static bool IsGoogleAd(IElement e) => e.Closest("#tads, #bottomads, #tvcap, [data-text-ad], .commercial-unit-desktop-top, .uEierd") is not null;

    /// <summary>"/url?q=https://example.com/&amp;sa=…" → "https://example.com/".</summary>
    public static string? UnwrapGoogle(string? href)
    {
        if (href is null) return null;
        if (href.StartsWith("/url?", StringComparison.Ordinal) || href.Contains("google.com/url?", StringComparison.Ordinal))
            return Query(href, "q") ?? Query(href, "url");
        return href;
    }

    // ---------------------------------------------------------------- DuckDuckGo (html and lite)

    public static List<SearchHit> DuckDuckGo(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var r in doc.QuerySelectorAll("div.result, div.web-result"))
        {
            if (r.ClassList.Contains("result--ad") || r.QuerySelector(".badge--ad") is not null) continue;
            var a = r.QuerySelector("a.result__a");
            if (a is null) continue;
            AddHit(list, Hit(SearchProviderKind.DuckDuckGo, Text(a), UnwrapDuckDuckGo(a.GetAttribute("href")), Text(r.QuerySelector(".result__snippet")), 0), max);
        }
        if (list.Count == 0)
        {
            // lite.duckduckgo.com: a table; each result is a row with a.result-link, then a snippet row.
            foreach (var a in doc.QuerySelectorAll("a.result-link"))
            {
                var row = a.Closest("tr");
                if (row is null || row.ClassList.Contains("result-sponsored")) continue;
                string snippet = "";
                for (var next = row.NextElementSibling; next is not null; next = next.NextElementSibling)
                {
                    if (next.QuerySelector("a.result-link") is not null) break;
                    if (next.QuerySelector("td.result-snippet") is { } td) { snippet = Text(td); break; }
                }
                AddHit(list, Hit(SearchProviderKind.DuckDuckGo, Text(a), UnwrapDuckDuckGo(a.GetAttribute("href")), snippet, 0), max);
            }
        }
        return list;
    }

    /// <summary>"//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com&amp;rut=…" → "https://example.com".</summary>
    public static string? UnwrapDuckDuckGo(string? href)
    {
        if (href is null) return null;
        if (href.Contains("duckduckgo.com/l/?", StringComparison.Ordinal) || href.StartsWith("/l/?", StringComparison.Ordinal))
            return Query(href, "uddg");
        if (href.Contains("duckduckgo.com/y.js", StringComparison.Ordinal)) return null; // an ad
        return href;
    }

    // ---------------------------------------------------------------- Bing

    public static List<SearchHit> Bing(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var li in doc.QuerySelectorAll("li.b_algo"))
        {
            var a = li.QuerySelector("h2 a");
            if (a is null) continue;
            var snippet = li.QuerySelector(".b_caption p, p[class*='b_lineclamp'], .b_algoSlug, .b_snippet, .b_caption");
            AddHit(list, Hit(SearchProviderKind.Bing, Text(a), UnwrapBing(a.GetAttribute("href")), Text(snippet), 0), max);
        }
        return list;
    }

    /// <summary>Bing's click-tracking link ("…/ck/a?…&amp;u=a1aHR0cHM6Ly9…") → the real address (base64url after "a1").</summary>
    public static string? UnwrapBing(string? href)
    {
        if (href is null) return null;
        if (!href.Contains("bing.com/ck/a", StringComparison.Ordinal)) return href;
        var u = Query(href, "u");
        if (u is null || u.Length < 3) return null;
        try
        {
            var b64 = u[2..].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        }
        catch (FormatException) { return null; }
    }

    // ---------------------------------------------------------------- Brave

    /// <summary>
    /// Brave Search. Brave may "cloak" result links (/go/v1/… redirects that only a script resolves); those are
    /// skipped — it's a deliberate restriction, so a cloaked page simply yields no results and the next provider runs.
    /// </summary>
    public static List<SearchHit> Brave(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var r in doc.QuerySelectorAll("div.snippet[data-type=web], div#results > div.snippet"))
        {
            if (r.QuerySelector(".ad, [data-type=ad]") is not null) continue;
            // The result's own (first) link; a cloaked one isn't followed — and no other link in the block is used instead.
            var a = r.QuerySelector("a[href]");
            if (a is null || !(a.GetAttribute("href") ?? "").StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            var title = r.QuerySelector(".title, .snippet-title, .search-snippet-title");
            var snippet = r.QuerySelector(".generic-snippet .content, .snippet-description, .snippet-content");
            AddHit(list, Hit(SearchProviderKind.Brave, Text(title ?? a), a.GetAttribute("href"), Text(snippet), 0), max);
        }
        return list;
    }

    // ---------------------------------------------------------------- Startpage

    public static List<SearchHit> Startpage(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var r in doc.QuerySelectorAll("div.result, div.w-gl__result"))
        {
            if (r.Closest(".sp-ads, .ads, [data-testid=ad]") is not null) continue;
            var a = r.QuerySelector("a.result-title, a.w-gl__result-title, a.result-link, h2 a, h3 a");
            if (a is null) continue;
            var title = r.QuerySelector("h2, h3, .wgl-title") ?? a;
            var snippet = r.QuerySelector("p.description, .w-gl__description, p");
            AddHit(list, Hit(SearchProviderKind.Startpage, Text(title), a.GetAttribute("href"), Text(snippet), 0), max);
        }
        return list;
    }

    // ---------------------------------------------------------------- Yahoo

    public static List<SearchHit> Yahoo(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        foreach (var r in doc.QuerySelectorAll("div.algo, div.relsrch"))
        {
            if (r.Closest("ol.searchCenterTopAds, ol.searchCenterBottomAds, .ads") is not null) continue;
            var a = r.QuerySelector(".compTitle a[href]");
            if (a is null) continue;
            var href = a.GetAttribute("href");
            if (href is not null && href.Contains("/cbclk", StringComparison.Ordinal)) continue; // an ad
            var h3 = r.QuerySelector(".compTitle h3");
            string title = h3 is not null ? Text(h3) : a.GetAttribute("aria-label") ?? Text(a);
            AddHit(list, Hit(SearchProviderKind.Yahoo, title, UnwrapYahoo(href), Text(r.QuerySelector(".compText")), 0), max);
        }
        return list;
    }

    /// <summary>"https://r.search.yahoo.com/…/RU=https%3a%2f%2fexample.com%2f/RK=2/RS=…" → "https://example.com/".</summary>
    public static string? UnwrapYahoo(string? href)
    {
        if (href is null) return null;
        int ru = href.IndexOf("/RU=", StringComparison.Ordinal);
        if (ru < 0) return href;
        int end = href.IndexOf("/RK=", ru, StringComparison.Ordinal);
        if (end < 0) end = href.IndexOf("/RS=", ru, StringComparison.Ordinal);
        var enc = end < 0 ? href[(ru + 4)..] : href[(ru + 4)..end];
        return Uri.UnescapeDataString(enc);
    }

    // ---------------------------------------------------------------- Yandex

    public static List<SearchHit> Yandex(string html, int max = 10)
    {
        var doc = Parse(html);
        var list = new List<SearchHit>();
        // The site-search page (yandex.com/search/site/).
        foreach (var li in doc.QuerySelectorAll("li.b-serp-item"))
        {
            var a = li.QuerySelector("h3 a, a.b-serp-item__title-link");
            if (a is null) continue;
            AddHit(list, Hit(SearchProviderKind.Yandex, Text(a), a.GetAttribute("href"), Text(li.QuerySelector(".b-serp-item__text")), 0), max);
        }
        // The main results page (yandex.com/search/), when it's served.
        foreach (var li in doc.QuerySelectorAll("li.serp-item"))
        {
            if (li.GetAttribute("data-fast-name") == "direct" || li.QuerySelector(".label_theme_direct, [data-fast-name=direct]") is not null) continue;
            var a = li.QuerySelector("a.OrganicTitle-Link, h2 a, .organic__url");
            if (a is null) continue;
            var snippet = li.QuerySelector(".OrganicTextContentSpan, .TextContainer, .organic__content-wrapper");
            AddHit(list, Hit(SearchProviderKind.Yandex, Text(a.QuerySelector("h2, span") ?? a), a.GetAttribute("href"), Text(snippet), 0), max);
        }
        return list;
    }

    static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";
}
