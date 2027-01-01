using System.Net;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.News;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// Gets a story's HTML ready for <see cref="ArticleView"/>. First videos become a picture that links to the video, and
/// pictures that wait for a script get their real address; then <see cref="HtmlSanitizer"/> keeps only harmless tags.
/// </summary>
public static partial class ArticleHtml
{
    /// <summary>The class on a picture that stands for a video.</summary>
    public const string VideoClass = "arctolite-video";

    [GeneratedRegex(@"<iframe\b((?:[^>""']|""[^""]*""|'[^']*')*)>(?:.*?</iframe\s*>)?", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Frame();
    [GeneratedRegex(@"<lite-youtube\b((?:[^>""']|""[^""]*""|'[^']*')*)>(?:.*?</lite-youtube\s*>)?", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex LiteYouTube();
    [GeneratedRegex(@"<video\b((?:[^>""']|""[^""]*""|'[^']*')*)>(.*?)</video\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex VideoTag();
    [GeneratedRegex(@"<img\b((?:[^>""']|""[^""]*""|'[^']*')*)>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Img();
    [GeneratedRegex(@"(?:^|\s)([a-zA-Z][\w:-]*)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))", RegexOptions.Singleline)] private static partial Regex Attr();
    [GeneratedRegex(@"youtube(?:-nocookie)?\.com/(?:embed|v|shorts)/([\w-]{6,20})", RegexOptions.IgnoreCase)] private static partial Regex YouTube();
    [GeneratedRegex(@"player\.vimeo\.com/video/(\d+)", RegexOptions.IgnoreCase)] private static partial Regex Vimeo();
    [GeneratedRegex(@"dailymotion\.com/embed/video/(\w+)", RegexOptions.IgnoreCase)] private static partial Regex Dailymotion();
    [GeneratedRegex(@"feedburner|feedblitz|doubleclick|googlesyndication|google-analytics|scorecardresearch|quantserve|/pixel|pixel\.|tracking|tracker|1x1|/stats?/|stats\.wordpress|pixel\.wp\.com|b\.gif|spacer\.|blank\.gif|counter\.", RegexOptions.IgnoreCase)] private static partial Regex Tracker();

    static string? A(string attrs, string name)
    {
        foreach (Match m in Attr().Matches(attrs))
            if (m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                return WebUtility.HtmlDecode(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
        return null;
    }

    static string Video(string page, string? picture) =>
        $"<a href=\"{WebUtility.HtmlEncode(page)}\"><img class=\"{VideoClass}\" alt=\"Play the video\"{(string.IsNullOrEmpty(picture) ? "" : $" src=\"{WebUtility.HtmlEncode(picture)}\"")}></a>";

    public static string YouTubeVideo(string id) => Video("https://www.youtube.com/watch?v=" + id, "https://i.ytimg.com/vi/" + id + "/hqdefault.jpg");

    /// <summary>Videos and waiting pictures as plain links and pictures (still unsafe HTML: clean it afterwards).</summary>
    public static string Prepare(string html, string? page)
    {
        if (html.Contains("<iframe", StringComparison.OrdinalIgnoreCase)) html = Frame().Replace(html, m =>
        {
            var src = A(m.Groups[1].Value, "src"); if (src is null or "" or "about:blank") src = A(m.Groups[1].Value, "data-src") ?? A(m.Groups[1].Value, "data-lazy-src");
            if (src is null) return "";
            if (YouTube().Match(src) is { Success: true } y && y.Groups[1].Value != "videoseries") return YouTubeVideo(y.Groups[1].Value);
            if (Vimeo().Match(src) is { Success: true } v) return Video("https://vimeo.com/" + v.Groups[1].Value, null);
            if (Dailymotion().Match(src) is { Success: true } d) return Video("https://www.dailymotion.com/video/" + d.Groups[1].Value, "https://www.dailymotion.com/thumbnail/video/" + d.Groups[1].Value);
            return "";
        });
        if (html.Contains("<lite-youtube", StringComparison.OrdinalIgnoreCase)) html = LiteYouTube().Replace(html, m => A(m.Groups[1].Value, "videoid") is { Length: > 5 } id && id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') ? YouTubeVideo(id) : "");
        if (html.Contains("<video", StringComparison.OrdinalIgnoreCase)) html = VideoTag().Replace(html, m =>
        {
            var src = A(m.Groups[1].Value, "src") is { Length: > 0 } s && !s.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ? s : Regex.Match(m.Groups[2].Value, @"<source\b([^>]*)>", RegexOptions.IgnoreCase) is { Success: true } so ? A(so.Groups[1].Value, "src") : null;
            return (src ?? page) is { Length: > 0 } to ? Video(to, A(m.Groups[1].Value, "poster")) : "";
        });
        return Img().Replace(html, m =>
        {
            var a = m.Groups[1].Value; var src = A(a, "src");
            if (src is { Length: > 0 } && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(src, "placeholder|blank|spacer|lazy", RegexOptions.IgnoreCase)) return m.Value;
            var real = A(a, "data-src") ?? A(a, "data-lazy-src") ?? A(a, "data-original") ?? A(a, "data-srcset")?.Split(' ', ',')[0];
            return string.IsNullOrEmpty(real) || real.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? m.Value : $"<img src=\"{WebUtility.HtmlEncode(real)}\" {a}>";
        });
    }

    /// <summary>A story's own HTML, safe to show.</summary>
    public static string Clean(string html, string? link) => HtmlSanitizer.Clean(Prepare(html, link), new SanitizeOptions { BaseUri = Uri.TryCreate(link, UriKind.Absolute, out var u) ? u : null });

    /// <summary>Reader view: the article on a downloaded page (null: none found).</summary>
    public static ReadablePage? Extract(string page, Uri at) => Readability.Extract(Prepare(page, at.AbsoluteUri), at, careful: true);

    /// <summary>A picture that only counts readers: its size says so, or its address.</summary>
    public static bool IsTracker(HtmlNode img)
    {
        static bool Tiny(string? v) => double.TryParse(v?.Replace("px", "").Trim(), System.Globalization.CultureInfo.InvariantCulture, out var n) && n <= 3;
        return Tiny(img.Attr("width")) || Tiny(img.Attr("height")) || img.Attr("src") is { } s && !s.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && Tracker().IsMatch(s);
    }

    /// <summary>The picture's best address for <paramref name="wide"/> pixels: from srcset when it has one, else src.</summary>
    public static string? Source(HtmlNode img, int wide)
    {
        string? best = null; double bestW = 0;
        foreach (var c in (img.Attr("srcset") ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (bits.Length != 2 || !bits[1].EndsWith('w') || !double.TryParse(bits[1][..^1], System.Globalization.CultureInfo.InvariantCulture, out var w)) continue;
            if (best is null || bestW < wide && w > bestW || bestW >= wide && w >= wide && w < bestW) { best = bits[0]; bestW = w; }
        }
        var src = img.Attr("src");
        return best is not null && (bestW >= 600 || src is null) ? best : src ?? best;
    }
}
