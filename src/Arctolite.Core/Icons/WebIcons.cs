using System.Text.Json;
using System.Text.Json.Serialization;
using AngleSharp.Html.Parser;

namespace Arctolite.Core.Icons;

/// <summary>The two icon websites people can take an app's icon from (only ever on their own action).</summary>
public enum IconSite
{
    IosIconGallery,
    AppIconsCo,
    /// <summary>Drawn on this PC by Arctolite in the iOS look (3.11: Calendar's live date, Settings for Assist); nothing downloaded.</summary>
    Arctolite,
}

/// <summary>A site's name, start page and what Arctolite does there (see <see cref="WebIcons.Info"/>).</summary>
public sealed record IconSiteInfo(IconSite Site, string Name, string Home, string SearchPage, string Host);

/// <summary>An icon page read by <see cref="WebIcons.ParseIconPage"/>: the picture to download and who made it.</summary>
public sealed record WebIconPage(IconSite Site, string PageUrl, string ImageUrl, string Name, string? Designer, string? Developer);

/// <summary>One icon in iOS Icon Gallery's own search list (/search/data.json, what its Search page loads).</summary>
public sealed record GalleryEntry(string Id, string Name, string? Designer, string? Developer, string Date, string? Thumb)
{
    public string PageUrl => WebIcons.IconPageUrl(IconSite.IosIconGallery, Id);
    public string ImageUrl => WebIcons.GalleryImageUrl(Id);
    public string ThumbUrl => WebIcons.GalleryImageUrl(Id, 128);
}

/// <summary>Where a downloaded icon came from, kept next to it (shown in Settings › Icons and the Change icon sheet).</summary>
public sealed class WebIconCredit
{
    public string AppId { get; set; } = "";
    public IconSite Site { get; set; }
    public string PageUrl { get; set; } = "";
    public string ImageUrl { get; set; } = "";
    public string IconName { get; set; } = "";
    public string? Designer { get; set; }
    public string? Developer { get; set; }
    /// <summary>The saved PNG (in the data folder's WebIcons folder).</summary>
    public string File { get; set; } = "";
    public DateTime SavedAt { get; set; }
    /// <summary>
    /// Put there by "Use iOS-style icons for Arctolite apps" (turning it off gives these apps their Arctolite icons
    /// back). False: picked for this one app by the person, a per-app choice that switch leaves alone.
    /// </summary>
    public bool Auto { get; set; }

    /// <summary>"Safari · Apple · iOS Icon Gallery", or with "designed by …" when the site names a designer.</summary>
    public string Line => string.Join(" · ", new[] { IconName, Designer is null ? Developer : "designed by " + Designer, WebIcons.Info(Site).Name }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>webicons.json: the one-time notice and the credits of every downloaded icon (by app id).</summary>
public sealed class WebIconStore
{
    public bool NoticeAccepted { get; set; }
    /// <summary>Settings › Icons › "Use iOS-style icons for Arctolite apps" is on.</summary>
    public bool IosStyle { get; set; }
    /// <summary>
    /// Apps given their own Arctolite icon back by hand while iOS-style icons were on: the switch (and "Get missing
    /// icons") leaves them alone. Forgotten when the switch is turned off.
    /// </summary>
    public HashSet<string> IosStyleExcluded { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, WebIconCredit> Credits { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static WebIconStore Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<WebIconStore>(json, Json) ?? new();
            s.Credits = new Dictionary<string, WebIconCredit>((s.Credits ?? new()).Where(kv => kv.Value is not null && kv.Key.Length > 0), StringComparer.OrdinalIgnoreCase);
            s.IosStyleExcluded = new HashSet<string>((s.IosStyleExcluded ?? new()).Where(x => !string.IsNullOrEmpty(x)), StringComparer.OrdinalIgnoreCase);
            return s;
        }
        catch (JsonException) { return new(); }
    }
}

/// <summary>
/// Icons from iOS Icon Gallery (iosicongallery.com) and AppIcons.co, nothing bundled: page and picture addresses,
/// reading an icon page, searching iOS Icon Gallery's own search list, and which names to look for per Arctolite app.
/// <para>
/// What each site allows (checked December 2026): iosicongallery.com has no robots.txt and no terms page (everything
/// allowed for robots); its Search page loads one public list, /search/data.json, which Arctolite loads the same way
/// (once, cached for a week). AppIcons.co's robots.txt allows everything, its terms forbid overloading, scraping at
/// scale and bypassing rate limits, and its search is the site's own script (no search address), so it's used in the
/// in-app browser where the person searches themselves, plus a few single icon pages pinned by hand
/// (<see cref="Pinned"/>, re-checked robots.txt December 2026), each fetched once on the person's action. Both show App Store artwork that belongs to the apps'
/// developers: for personal use, never redistributed.
/// </para>
/// </summary>
public static class WebIcons
{
    public const string GalleryHost = "www.iosicongallery.com";
    public const string AppIconsHost = "appicons.co";
    public const string GallerySearchIndexUrl = "https://www.iosicongallery.com/search/data.json";

    /// <summary>At least this long between two requests to the sites (pages, the search list and pictures).</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1.1);

    /// <summary>How long the search list is kept before it's loaded again.</summary>
    public static readonly TimeSpan IndexMaxAge = TimeSpan.FromDays(7);

    /// <summary>Pictures bigger than this aren't icons (the downloads are about 50–800 KB).</summary>
    public const long MaxImageBytes = 6_000_000;

    /// <summary>An icon page bigger than this isn't one (AppIcons.co's are about 50 KB).</summary>
    public const long MaxPageBytes = 3_000_000;

    /// <summary>How long a downloaded icon page (for a pinned icon) is kept before it's read again.</summary>
    public static readonly TimeSpan PageMaxAge = TimeSpan.FromDays(30);

    public static IconSiteInfo Info(IconSite site) => site switch
    {
        IconSite.AppIconsCo => new(site, "AppIcons.co", "https://appicons.co/", "https://appicons.co/", AppIconsHost),
        IconSite.Arctolite => new(site, "drawn by Arctolite", "", "", ""),
        _ => new(site, "iOS Icon Gallery", "https://www.iosicongallery.com/", "https://www.iosicongallery.com/search/", GalleryHost),
    };

    /// <summary>
    /// What to search for to make each Arctolite app (by its key) look like iOS, best first: Browser → Safari, Player →
    /// Apple TV and so on. Later ones are alternatives (Music → Spotify).
    /// </summary>
    public static IReadOnlyList<string> Suggestions(string appKey) => appKey switch
    {
        "browser" => new[] { "Safari" },
        "music" => new[] { "Apple Music", "Music", "Spotify" },
        "photos" => new[] { "Photos" },
        "files" => new[] { "Files" },
        "player" => new[] { "Apple TV", "TV", "Videos" },
        "notes" => new[] { "Notes" },
        "reader" => new[] { "Apple Books", "Books", "iBooks" },
        "calendar" => new[] { "Calendar" },
        "calculator" => new[] { "Calculator" },
        "weather" => new[] { "Weather" },
        "camera" => new[] { "Camera" },
        "clock" => new[] { "Clock" },
        "mail" => new[] { "Mail" },
        "news" => new[] { "Apple News", "News" },
        "reminders" => new[] { "Reminders" },
        "whiteboard" => new[] { "Freeform" },
        "ai" => new[] { "Image Playground", "Siri" },
        "maps" => new[] { "Apple Maps", "Maps" },
        "messages" => new[] { "Messages" },
        "podcasts" => new[] { "Apple Podcasts", "Podcasts" },
        "translate" => new[] { "Translate" },
        "memos" => new[] { "Voice Memos" },
        "bible" => new[] { "Bible" },
        "almanac" => new[] { "Night Sky", "Moon" },
        "edges" => new[] { "Shortcuts" },
        "center" => new[] { "Control Center", "Settings" },
        "assist" => new[] { "Settings" },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// Every app (by key) "Use iOS-style icons" gives an icon: the Arctolite apps and the Center tile, in Home's order.
    /// </summary>
    public static readonly IReadOnlyList<string> IosStyleKeys = new[]
    {
        "files", "player", "photos", "browser", "music", "notes", "reader", "calendar", "calculator", "weather", "camera",
        "clock", "mail", "news", "reminders", "whiteboard", "ai", "maps", "messages", "podcasts", "translate", "memos",
        "bible", "almanac", "edges", "center", "assist",
    };

    /// <summary>
    /// Close iOS icons for when the gallery has no exact equivalent (no Voice Memos, ChatGPT or Control Center in its
    /// list): another app that does the same job, best first. Each one was checked against iOS Icon Gallery's list
    /// (December 2026, see the WebIcons test fixture); names not there today (YouVersion Bible, PCalc, Lunar) are kept
    /// for when the gallery adds them.
    /// </summary>
    public static IReadOnlyList<string> Fallbacks(string appKey) => appKey switch
    {
        "browser" => new[] { "Chrome" },
        "music" => new[] { "Spotify" },
        "player" => new[] { "Infuse Pro" },
        "notes" => new[] { "Bear" },
        "reader" => new[] { "iBooks" },
        "calendar" => new[] { "Fantastical Calendar" },
        "calculator" => new[] { "Calcbot", "PCalc" },
        "weather" => new[] { "Hello Weather" },
        "mail" => new[] { "Gmail" },
        "news" => new[] { "Reeder" },
        "reminders" => new[] { "Clear" },
        "whiteboard" => new[] { "Notability" },
        "ai" => new[] { "Claude", "Gemini", "Petey" },
        "maps" => new[] { "Google Maps" },
        "podcasts" => new[] { "Overcast" },
        "translate" => new[] { "Google Translate", "iTranslate Voice" },
        "memos" => new[] { "Music Memos", "Voice Recorder & Audio Editor" },
        "bible" => new[] { "YouVersion Bible", "Holy Bible" },
        "almanac" => new[] { "Lunar", "Sky Guide", "SkyView" },
        "edges" => new[] { "Tips" },
        "center" => new[] { "Home", "Controller for HomeKit" },
        "assist" => new[] { "Shortcuts" },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// Icons pinned to one known page for an app, used instead of a gallery search: the exact app where iOS Icon Gallery
    /// doesn't have it (Voice Memos) or has only a lesser match (Bible by Luni rather than YouVersion's Bible). Each is
    /// one AppIcons.co icon page, found once by hand (December 2026, through
    /// the site's documented lookup by App Store id) and downloaded only when the person asks: that one page and its
    /// picture, paced like every other request, with its credit kept. No searching or crawling of the site.
    /// Checked, no page there: Night Sky (Almanac), Image Playground, Settings and Control Center (not on the App Store).
    /// 3.11: AI's ChatGPT pin is gone: AI takes Apple's Image Playground from iOS Icon Gallery instead.
    /// </summary>
    public static PinnedIcon? Pinned(string appKey) => appKey switch
    {
        // Apple's Voice Memos (App Store id 1069512134).
        "memos" => new(IconSite.AppIconsCo, "https://appicons.co/icons/155142", "Voice Memos", "Apple"),
        // Bible by Life.Church, "YouVersion" (id 282935706): the Bible app most people know.
        "bible" => new(IconSite.AppIconsCo, "https://appicons.co/icons/43708", "Bible", "Life.Church"),
        _ => null,
    };

    /// <summary>
    /// Icons the iOS look draws on this PC instead of downloading (3.11): Calendar, whose iOS icon shows today's date
    /// (a downloaded picture would be stuck on one day), and Assist, which takes iOS's Settings icon (Settings isn't on
    /// the App Store, so neither site has it). Nothing is fetched for these.
    /// </summary>
    public static DrawnIcon? Drawn(string appKey) => appKey switch
    {
        "calendar" => new(DrawnKind.Calendar, "Calendar", "Apple"),
        "assist" => new(DrawnKind.Settings, "Settings", "Apple"),
        _ => null,
    };

    /// <summary>Which drawn icon a credit's page address ("arctolite:drawn/settings") stands for; null for a web page.</summary>
    public static DrawnKind? DrawnKindOf(string? pageUrl) =>
        pageUrl is not null && pageUrl.StartsWith("arctolite:drawn/", StringComparison.Ordinal)
        && Enum.TryParse<DrawnKind>(pageUrl["arctolite:drawn/".Length..], ignoreCase: true, out var k) && new DrawnIcon(k, "", "").PageUrl == pageUrl ? k : null;

    /// <summary>
    /// The icon the iOS look gives an app: its drawn icon (<see cref="Drawn"/>), its pinned page (<see cref="Pinned"/>) first, else the gallery's exact
    /// equivalent or curated stand-in (<see cref="AutoMatch"/>). Null: nothing suitable.
    /// </summary>
    public static IosIconChoice? Choose(IReadOnlyList<GalleryEntry> all, string appKey)
    {
        if (Drawn(appKey) is { } d) return new IosIconChoice(d.PageUrl, d.Name, d.Developer, null, false, null, null, d);
        if (Pinned(appKey) is { } pin) return new IosIconChoice(pin.PageUrl, pin.Name, pin.Developer, null, false, null, pin);
        if (AutoMatch(all, appKey) is { } m) return new IosIconChoice(m.Entry.PageUrl, m.Entry.Name, m.Entry.Developer, m.Entry.Designer, m.IsFallback, m.Entry, null);
        return null;
    }

    /// <summary>The first suggestion, or the app's own name ("Arctolite Music" → "Music").</summary>
    public static string SuggestedQuery(string appKey, string shortName) =>
        Suggestions(appKey) is { Count: > 0 } s ? s[0] : shortName;

    // ----- addresses -----

    public static string IconPageUrl(IconSite site, string id) => site == IconSite.AppIconsCo
        ? $"https://appicons.co/icons/{Uri.EscapeDataString(id)}"
        : $"https://www.iosicongallery.com/icons/{Uri.EscapeDataString(id)}/";

    /// <summary>iOS Icon Gallery's picture, resized by its own image CDN (the size its pages use), or the 1024 px original.</summary>
    public static string GalleryImageUrl(string id, int width = 512) => width >= 1024
        ? $"https://cdn.jim-nielsen.com/icongallery/ios/{Uri.EscapeDataString(id)}/1024.png"
        : $"https://cdn.jim-nielsen.com/.netlify/images?url=/icongallery/ios/{Uri.EscapeDataString(id)}/1024.png&w={width}";

    /// <summary>
    /// An icon page's site and id: https://appicons.co/icons/155186 (also /zh-cn/icons/…) or
    /// https://www.iosicongallery.com/icons/safari-2025-10-20/. Anything else (lists, search, other sites) is false.
    /// </summary>
    public static bool TryParseIconPageUrl(string? url, out IconSite site, out string id)
    {
        site = default;
        id = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        var host = u.Host.ToLowerInvariant();
        var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (host is "appicons.co" or "www.appicons.co")
        {
            int i = parts.Length > 0 && parts[0].Length == 5 && parts[0][2] == '-' ? 1 : 0; // a language: /zh-cn/icons/…
            if (parts.Length != i + 2 || parts[i] != "icons" || parts[i + 1].Length == 0 || !parts[i + 1].All(char.IsAsciiDigit)) return false;
            site = IconSite.AppIconsCo;
            id = parts[i + 1];
            return true;
        }
        if (host is "www.iosicongallery.com" or "iosicongallery.com")
        {
            if (parts.Length != 2 || parts[0] != "icons" || !IsSlug(Uri.UnescapeDataString(parts[1]))) return false;
            site = IconSite.IosIconGallery;
            id = Uri.UnescapeDataString(parts[1]);
            return true;
        }
        return false;
    }

    static bool IsSlug(string s) => s.Length is > 0 and < 200 && s.All(c => c != '/' && c != '\\' && c != '?' && c != '#' && !char.IsControl(c) && !char.IsWhiteSpace(c));

    /// <summary>
    /// Pictures are only downloaded from the sites' own image servers, over https: iOS Icon Gallery's CDN and Apple's
    /// App Store artwork server that AppIcons.co shows. Whatever a page says, nothing else is fetched.
    /// </summary>
    public static bool IsAllowedImageUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort) return false;
        var h = u.Host.ToLowerInvariant();
        if (h == "cdn.jim-nielsen.com") return u.AbsolutePath.StartsWith("/icongallery/ios/") || u.AbsolutePath == "/.netlify/images" && u.Query.Contains("url=/icongallery/ios/");
        // is1-ssl.mzstatic.com … is5-ssl.mzstatic.com
        if (h.EndsWith(".mzstatic.com") && h.StartsWith("is") && h.Split('.')[0] is { } first && first.EndsWith("-ssl")) return u.AbsolutePath.StartsWith("/image/thumb/");
        return false;
    }

    /// <summary>
    /// App Store artwork in the size and type wanted: AppIcons.co's pages show "…/512x512bb.jpg"; the same address
    /// with "512x512bb.png" is the lossless picture.
    /// </summary>
    public static string AppStoreImage(string url, int size = 512)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Host.EndsWith(".mzstatic.com")) return url;
        var path = u.AbsolutePath;
        int slash = path.LastIndexOf('/');
        if (slash < 0) return url;
        var last = path[(slash + 1)..];
        if (!System.Text.RegularExpressions.Regex.IsMatch(last, @"^\d+x\d+[a-z]*\.(jpg|jpeg|png|webp)$")) return url;
        return $"{u.Scheme}://{u.Host}{path[..(slash + 1)]}{size}x{size}bb.png";
    }

    // ----- icon pages -----

    /// <summary>
    /// Reads an icon page (as saved, or the in-app browser's document): its main picture, the app's name and the
    /// designer and developer when the page names them. Null when it isn't an icon page or has no usable picture.
    /// </summary>
    public static WebIconPage? ParseIconPage(IconSite site, string html, string pageUrl)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var doc = new HtmlParser().ParseDocument(html);
        string? Meta(string prop) => doc.QuerySelector($"meta[property='{prop}']")?.GetAttribute("content") ?? doc.QuerySelector($"meta[name='{prop}']")?.GetAttribute("content");

        if (site == IconSite.AppIconsCo)
        {
            // The big picture is <img id="icon">; the others on the page are "more like this" suggestions.
            var src = doc.QuerySelector("img#icon")?.GetAttribute("src");
            if (src is null || !IsAllowedImageUrl(src)) return null;
            var title = Meta("og:title") ?? doc.Title ?? "";
            var name = Trim(StripSuffix(title, " App Store Icon"));
            // "… the Spotify: Music and Podcasts App Store icon by Spotify in Music as PNG …"
            string? dev = null;
            var desc = Meta("description") ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(desc, @"App Store icon by (.+?) in [^.]+? as PNG");
            if (m.Success) dev = Trim(m.Groups[1].Value);
            dev ??= DefinitionAfter(doc, "Developer");
            return new WebIconPage(site, pageUrl, AppStoreImage(src), name.Length > 0 ? name : "App icon", null, dev);
        }
        else
        {
            // The page's picture: its og:image (512 px from the gallery's CDN), else the main <img>.
            var src = Meta("og:image");
            if (src is null || !IsAllowedImageUrl(src))
                src = doc.QuerySelectorAll("img").Select(i => i.GetAttribute("src")).FirstOrDefault(s => s is not null && s.Contains("/icongallery/ios/") && IsAllowedImageUrl(s));
            if (src is null) return null;
            if (TryParseIconPageUrl(pageUrl, out var s2, out var id) && s2 == IconSite.IosIconGallery) src = GalleryImageUrl(id);
            var name = Trim(Meta("og:title") ?? StripSuffix(doc.Title ?? "", " | iOS Icon Gallery"));
            return new WebIconPage(site, pageUrl, src, name.Length > 0 ? name : "App icon", DefinitionAfter(doc, "Designer"), DefinitionAfter(doc, "Developer"));
        }
    }

    /// <summary>The text of the &lt;dd&gt; after a &lt;dt&gt; with this label ("Designer" → "Matthew Skiles").</summary>
    static string? DefinitionAfter(AngleSharp.Dom.IDocument doc, string label)
    {
        foreach (var dt in doc.QuerySelectorAll("dt"))
        {
            if (!string.Equals(Trim(dt.TextContent), label, StringComparison.OrdinalIgnoreCase)) continue;
            var dd = dt.NextElementSibling;
            if (dd?.LocalName != "dd") continue;
            var t = Trim(dd.TextContent);
            return t.Length is > 0 and < 120 ? t : null;
        }
        return null;
    }

    static string StripSuffix(string s, string suffix)
    {
        int i = s.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
        return i > 0 ? s[..i] : s;
    }

    static string Trim(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();

    // ----- iOS Icon Gallery's search list -----

    /// <summary>iOS Icon Gallery's /search/data.json: every icon's id, name, designer, developer and date.</summary>
    public static List<GalleryEntry> ParseGalleryIndex(string json)
    {
        var list = new List<GalleryEntry>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                string? S(string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var id = S("id");
                var name = S("name");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || !IsSlug(id)) continue;
                list.Add(new GalleryEntry(id, name.Trim(), NullIfEmpty(S("designer")), NullIfEmpty(S("developer")), S("date") ?? "", S("src")));
            }
        }
        catch (JsonException) { }
        return list;
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    static string Norm(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Replace("  ", " ").Trim();

    /// <summary>How well an icon's name matches a search: 100 the same name, 95 "Apple …", 70 starts with it, 50 a whole word, 30 anywhere.</summary>
    public static int Score(GalleryEntry e, string query)
    {
        var q = Norm(query);
        if (q.Length == 0) return 0;
        var n = Norm(e.Name);
        // "Spotify: Music and Podcasts" counts as "Spotify"; "Gmail - Email by Google" as "Gmail".
        var head = Norm(e.Name.Split(new[] { ':', '–', '—', '|' }, 2)[0].Split(" - ", 2)[0]);
        if (n == q || head == q) return 100;
        if (n == "apple " + q || q == "apple " + n) return 95;
        if (n.StartsWith(q + " ")) return 70;
        if ((" " + n + " ").Contains(" " + q + " ")) return 50;
        if (n.Contains(q)) return 30;
        return 0;
    }

    /// <summary>
    /// Icons matching a search, best first: the closer the name the better; on a tie Apple's own app, then the newest
    /// version. The same app's older versions come after its newest.
    /// </summary>
    public static List<GalleryEntry> Search(IReadOnlyList<GalleryEntry> all, string query, int max = 24) =>
        all.Select(e => (e, s: Score(e, query)))
            .Where(x => x.s > 0)
            .OrderByDescending(x => x.s)
            .ThenByDescending(x => IsApple(x.e) ? 1 : 0)
            .ThenByDescending(x => x.e.Date, StringComparer.Ordinal)
            .Take(max)
            .Select(x => x.e)
            .ToList();

    static bool IsApple(GalleryEntry e) => e.Developer is { } d && (d == "Apple" || d.StartsWith("Apple Inc", StringComparison.Ordinal));

    /// <summary>
    /// The icon the iOS look uses for an app: the best exact match (score 95 or more) of its suggestions, in order.
    /// Null when nothing matches closely enough (that app is left for the person to search).
    /// </summary>
    public static GalleryEntry? BestMatch(IReadOnlyList<GalleryEntry> all, string appKey)
    {
        foreach (var q in Suggestions(appKey))
        {
            var hit = Search(all, q, 1).FirstOrDefault();
            if (hit is not null && Score(hit, q) >= 95) return hit;
        }
        return null;
    }

    /// <summary>
    /// The icon "Use iOS-style icons" gives an app: its exact iOS equivalent when the gallery has one (Browser →
    /// Safari), else the closest stand-in from <see cref="Fallbacks"/> (Voice Memos → Music Memos). Every name must
    /// match closely (score 95 or more), so a random "Calculator 17 - Math Solver" never wins. Null: nothing suitable.
    /// </summary>
    public static IosIconMatch? AutoMatch(IReadOnlyList<GalleryEntry> all, string appKey)
    {
        if (BestMatch(all, appKey) is { } exact) return new IosIconMatch(exact, false);
        foreach (var q in Fallbacks(appKey))
        {
            var hit = Search(all, q, 1).FirstOrDefault();
            if (hit is not null && Score(hit, q) >= 95) return new IosIconMatch(hit, true);
        }
        return null;
    }

    /// <summary>
    /// Is the app's current icon the person's own choice for it (a picture, an icon pack, an icon they searched for)?
    /// iOS-style icons never replace those. An icon the switch itself put there isn't.
    /// </summary>
    public static bool IsOwnChoice(WebIconStore store, string appId, string? customIconPath) =>
        customIconPath is not null &&
        !(store.Credits.TryGetValue(appId, out var c) && c.Auto && string.Equals(c.File, customIconPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>What turning iOS-style icons on (or "Get missing icons") does with one app.</summary>
    public enum IosStyleStep { Apply, AlreadyDone, KeepOwnChoice, Excluded }

    public static IosStyleStep PlanIosStyle(WebIconStore store, string appId, string? customIconPath, GalleryEntry match) =>
        PlanIosStyle(store, appId, customIconPath, match.PageUrl);

    public static IosStyleStep PlanIosStyle(WebIconStore store, string appId, string? customIconPath, string matchPageUrl)
    {
        if (store.IosStyleExcluded.Contains(appId)) return IosStyleStep.Excluded;
        if (IsOwnChoice(store, appId, customIconPath)) return IosStyleStep.KeepOwnChoice;
        if (customIconPath is not null && store.Credits.TryGetValue(appId, out var c) && c.PageUrl == matchPageUrl) return IosStyleStep.AlreadyDone;
        return IosStyleStep.Apply;
    }

    /// <summary>
    /// Is this app's icon already this iOS icon (downloaded from that page and still showing)? Then "Use the iOS icon"
    /// has nothing to do.
    /// </summary>
    public static bool ShowsIcon(WebIconStore store, string appId, string? customIconPath, string pageUrl) =>
        customIconPath is not null && store.Credits.TryGetValue(appId, out var c) && c.PageUrl == pageUrl &&
        string.Equals(c.File, customIconPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Change icon sheet's "Use the iOS icon" for one app: while iOS-style icons are on it counts as the switch's
    /// own icon (and the app leaves the hand-made exceptions); otherwise it's the person's choice for that app.
    /// Returns whether to save it as the switch's (Auto).
    /// </summary>
    public static bool UseIosIconForOne(WebIconStore store, string appId)
    {
        if (!store.IosStyle) return false;
        store.IosStyleExcluded.Remove(appId);
        return true;
    }

    /// <summary>The apps whose icon the switch put there (and still shows): turning it off gives these their Arctolite icons back.</summary>
    public static List<string> IosStyleToRestore(WebIconStore store, Func<string, string?> customIconPath) =>
        store.Credits.Values.Where(c => c.Auto && string.Equals(customIconPath(c.AppId), c.File, StringComparison.OrdinalIgnoreCase)).Select(c => c.AppId).ToList();

    // ----- the in-app browser -----

    /// <summary>
    /// Script for the in-app browser that puts a search into the site's own search box (the person sees it and picks
    /// a result; nothing is opened for them). iOS Icon Gallery filters as you type; AppIcons.co searches its catalogue.
    /// </summary>
    public static string PrefillSearchScript(IconSite site, string query)
    {
        var q = JsonSerializer.Serialize(query.Length > 100 ? query[..100] : query);
        var selector = site == IconSite.AppIconsCo ? "input[type=search]" : "#js-search-input";
        return "(function(){var q=" + q + ";var tries=0;function go(){var i=document.querySelector('" + selector + "');" +
               "if(!i){if(++tries<40)setTimeout(go,250);return;}" +
               "var set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;set.call(i,q);" +
               "i.dispatchEvent(new Event('input',{bubbles:true}));i.focus();}go();})();";
    }

    /// <summary>Script returning the page's HTML (read by <see cref="ParseIconPage"/> when the person taps "Use this icon").</summary>
    public const string ReadPageScript = "document.documentElement.outerHTML";

    /// <summary>Only these sites open in the in-app browser; links elsewhere open in the person's browser instead.</summary>
    public static bool IsSiteAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        u.Host.ToLowerInvariant() is "appicons.co" or "www.appicons.co" or "www.iosicongallery.com" or "iosicongallery.com";

    /// <summary>A file-name-safe key for an app id ("custom:arctolitemusic" → "custom-arctolitemusic").</summary>
    public static string FileKey(string appId) => new string(appId.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray()).Trim('-') is { Length: > 0 } k ? k : "app";
}

/// <summary>An icon picked for an app: the gallery entry, and whether it's a stand-in rather than the app's iOS equivalent.</summary>
public sealed record IosIconMatch(GalleryEntry Entry, bool IsFallback);

/// <summary>Which icon Arctolite draws itself in the iOS look.</summary>
public enum DrawnKind { Calendar, Settings }

/// <summary>An iOS icon Arctolite draws (see <see cref="WebIcons.Drawn"/>); <see cref="PageUrl"/> only identifies it.</summary>
public sealed record DrawnIcon(DrawnKind Kind, string Name, string Developer)
{
    public string PageUrl => "arctolite:drawn/" + Kind.ToString().ToLowerInvariant();
}

/// <summary>One known icon page an app's iOS icon always comes from (see <see cref="WebIcons.Pinned"/>).</summary>
public sealed record PinnedIcon(IconSite Site, string PageUrl, string Name, string Developer);

/// <summary>
/// The iOS icon picked for an app (<see cref="WebIcons.Choose"/>): a gallery entry (picture known right away) or a
/// pinned page (its picture is read from the page when it's downloaded).
/// </summary>
public sealed record IosIconChoice(string PageUrl, string Name, string? Developer, string? Designer, bool IsFallback, GalleryEntry? Gallery, PinnedIcon? Pin, DrawnIcon? Drawn = null)
{
    public IconSite Site => Drawn is not null ? IconSite.Arctolite : Pin?.Site ?? IconSite.IosIconGallery;
    /// <summary>"Voice Memos · Apple", "Safari · Apple · designed by …".</summary>
    public string Line => string.Join(" · ", new[] { Name, Developer, Designer is null ? null : "designed by " + Designer }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>Spaces out requests to the icon sites (at least <see cref="WebIcons.MinInterval"/> apart). Thread-safe.</summary>
public sealed class RequestPacer
{
    readonly TimeSpan _gap;
    readonly Func<DateTime> _now;
    DateTime _next = DateTime.MinValue;
    readonly object _lock = new();

    public RequestPacer(TimeSpan gap, Func<DateTime>? clock = null)
    {
        _gap = gap;
        _now = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>Books the next slot and returns how long to wait before using it (zero when the last request was long enough ago).</summary>
    public TimeSpan Reserve()
    {
        lock (_lock)
        {
            var now = _now();
            var at = _next > now ? _next : now;
            _next = at + _gap;
            return at - now;
        }
    }

    public async Task WaitAsync(CancellationToken ct = default)
    {
        var wait = Reserve();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
    }
}
