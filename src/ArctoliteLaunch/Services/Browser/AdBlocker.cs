using System.Net.Http;
using System.Text;

namespace Arctolite.Services.Browser;

/// <summary>
/// Arctolite Browser's own ad and tracker blocker, using the same public filter lists as uBlock Origin and AdGuard
/// (EasyList, EasyPrivacy, Peter Lowe's list). It blocks requests to ad and tracking servers and hides ad boxes with
/// element-hiding rules. Lists are downloaded in the background and refreshed every few days.
/// </summary>
public static class AdBlocker
{
    static readonly (string name, string url)[] Lists =
    {
        ("easylist", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy", "https://easylist.to/easylist/easyprivacy.txt"),
        ("peterlowe", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext"),
    };

    static string Dir => Path.Combine(BrowserEngine.DataDir, "Filters");
    static readonly object Gate = new();
    static HashSet<string> _block = new(StringComparer.OrdinalIgnoreCase), _allow = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Servers blocked only when another site loads them ($third-party).</summary>
    static HashSet<string> _blockThird = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Sites the lists exempt: entirely ($document), from all hiding ($elemhide), or from generic hiding ($generichide).</summary>
    static HashSet<string> _siteOff = new(StringComparer.OrdinalIgnoreCase), _noHide = new(StringComparer.OrdinalIgnoreCase), _noGeneric = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> TypeOptions = new(StringComparer.OrdinalIgnoreCase)
        { "script", "image", "stylesheet", "xmlhttprequest", "subdocument", "media", "font", "object", "ping", "websocket", "other", "third-party", "3p", "important" };
    static List<string> _generic = new();
    static Dictionary<string, List<string>> _siteHide = new(StringComparer.OrdinalIgnoreCase), _siteUnhide = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> CssCache = new(StringComparer.OrdinalIgnoreCase);
    static Task? _loading;

    public static int RuleCount { get; private set; }
    public static DateTime? Updated { get; private set; }

    /// <summary>Loads the saved lists, and downloads fresh ones when they're older than four days (in the background).</summary>
    public static Task EnsureLoaded() => _loading ??= Task.Run(async () =>
    {
        try
        {
            Directory.CreateDirectory(Dir);
            Parse();
            var oldest = Lists.Select(l => Path.Combine(Dir, l.name + ".txt")).Select(f => File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue).Min();
            if (DateTime.UtcNow - oldest > TimeSpan.FromDays(4)) { await Download(); Parse(); }
        }
        catch (Exception ex) { Log.Warn("Ad blocker: " + ex.Message); }
    });

    /// <summary>Downloads the lists again now.</summary>
    public static async Task<bool> UpdateNow()
    {
        bool ok = await Download();
        await Task.Run(Parse);
        return ok;
    }

    static async Task<bool> Download()
    {
        using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(40) }; // 3.18: compressed
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteBrowser-Filters/1.0");
        bool all = true;
        foreach (var (name, url) in Lists)
        {
            try
            {
                var text = await http.GetStringAsync(url);
                if (text.Length < 200) { all = false; continue; }
                var f = Path.Combine(Dir, name + ".txt");
                await File.WriteAllTextAsync(f + ".tmp", text);
                File.Move(f + ".tmp", f, true);
            }
            catch (Exception ex) { all = false; Log.Info("Filter list " + name + ": " + ex.Message); }
        }
        return all;
    }

    static void Parse()
    {
        var block = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blockThird = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var siteOff = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var noHide = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var noGeneric = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var generic = new HashSet<string>();
        var siteHide = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var siteUnhide = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        DateTime newest = DateTime.MinValue;
        foreach (var (name, _) in Lists)
        {
            var f = Path.Combine(Dir, name + ".txt");
            if (!File.Exists(f)) continue;
            newest = new[] { newest, File.GetLastWriteTime(f) }.Max();
            foreach (var raw in File.ReadLines(f))
            {
                var line = raw.Trim();
                if (line.Length < 3 || line[0] is '!' or '[') continue;
                int hide = line.IndexOf("##", StringComparison.Ordinal), unhide = line.IndexOf("#@#", StringComparison.Ordinal);
                if (unhide > 0) { AddSites(siteUnhide, line[..unhide], line[(unhide + 3)..]); continue; }
                if (hide >= 0)
                {
                    var sel = line[(hide + 2)..];
                    if (sel.StartsWith('+') || sel.Contains(":-abp-") || sel.Contains(":has-text") || sel.Contains(":xpath") || sel.Contains(":upward") || sel.Contains(":remove")) continue; // extended syntax: skipped
                    if (hide == 0) generic.Add(sel);
                    else AddSites(siteHide, line[..hide], sel);
                    continue;
                }
                if (line.Contains("#?#") || line.Contains("#$#") || line.Contains("#%#")) continue;
                // Network rules: only whole-server rules ("||ads.example.com^"), the bulk of what blocks ads and trackers.
                bool exception = line.StartsWith("@@");
                var rule = exception ? line[2..] : line;
                if (!rule.StartsWith("||")) continue;
                int dollar = rule.IndexOf('$');
                var options = dollar >= 0 ? rule[(dollar + 1)..] : "";
                var pattern = dollar >= 0 ? rule[..dollar] : rule;
                if (!pattern.EndsWith('^')) continue;
                var host = pattern[2..^1];
                if (host.Length < 3 || host.IndexOfAny(new[] { '/', '*', '^', '|' }) >= 0) continue;
                var opts = options.Length == 0 ? Array.Empty<string>() : options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (exception)
                {
                    // Exceptions for a whole site: switch the blocker (or its hiding) off there.
                    if (opts.Any(o => o is "document" or "all")) { siteOff.Add(host); continue; }
                    if (opts.Contains("elemhide") || opts.Contains("ehide")) { noHide.Add(host); continue; }
                    if (opts.Contains("generichide") || opts.Contains("ghide")) { noGeneric.Add(host); continue; }
                    if (opts.All(o => TypeOptions.Contains(o))) allow.Add(host);
                    continue;
                }
                // Only rules whose every option is understood (anything else could block the wrong things).
                if (!opts.All(o => TypeOptions.Contains(o))) continue;
                (opts.Any(o => o is "third-party" or "3p") ? blockThird : block).Add(host);
            }
        }
        lock (Gate)
        {
            _block = block; _allow = allow; _generic = generic.ToList(); _siteHide = siteHide; _siteUnhide = siteUnhide;
            _blockThird = blockThird; _siteOff = siteOff; _noHide = noHide; _noGeneric = noGeneric;
            CssCache.Clear();
            RuleCount = block.Count + blockThird.Count + generic.Count + siteHide.Values.Sum(v => v.Count);
            Updated = newest == DateTime.MinValue ? null : newest;
        }
    }

    static void AddSites(Dictionary<string, List<string>> map, string sites, string sel)
    {
        foreach (var site in sites.Split(','))
        {
            var s = site.Trim();
            if (s.Length == 0 || s.StartsWith('~')) continue;
            if (!map.TryGetValue(s, out var list)) map[s] = list = new();
            list.Add(sel);
        }
    }

    /// <summary>Should a request to this address be blocked? (Never the page itself.)</summary>
    public static bool ShouldBlock(Uri uri, string pageHost)
    {
        if (uri.Scheme is not ("http" or "https" or "ws" or "wss")) return false;
        var host = uri.Host;
        lock (Gate)
        {
            if (_block.Count + _blockThird.Count == 0 || Matches(_siteOff, pageHost)) return false;
            bool thirdParty = !SameSite(host, pageHost);
            for (var h = host; h.Length > 0;)
            {
                if (_allow.Contains(h)) return false;
                if (_block.Contains(h)) return true;
                if (thirdParty && _blockThird.Contains(h)) return true;
                int dot = h.IndexOf('.');
                if (dot < 0) break;
                h = h[(dot + 1)..];
            }
        }
        return false;
    }

    static bool Matches(HashSet<string> set, string host)
    {
        for (var h = host; h.Length > 0;)
        {
            if (set.Contains(h)) return true;
            int dot = h.IndexOf('.');
            if (dot < 0) break;
            h = h[(dot + 1)..];
        }
        return false;
    }

    /// <summary>Roughly "the same site": the last two parts of the name match (three for names like example.co.uk).</summary>
    static bool SameSite(string a, string b)
    {
        static string Site(string h)
        {
            var p = h.Split('.');
            if (p.Length <= 2) return h;
            int n = p[^2].Length <= 3 && p[^1].Length == 2 ? 3 : 2; // co.uk, com.au…
            return string.Join('.', p[^Math.Min(n, p.Length)..]);
        }
        return string.Equals(Site(a), Site(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The CSS that hides ad boxes on a site.</summary>
    public static string CssFor(string host)
    {
        lock (Gate)
        {
            if (CssCache.TryGetValue(host, out var cached)) return cached;
            if (Matches(_siteOff, host) || Matches(_noHide, host)) return "";
            bool generic = !Matches(_noGeneric, host);
            var unhide = new HashSet<string>();
            var hide = new List<string>();
            for (var h = host; h.Length > 0;)
            {
                if (_siteUnhide.TryGetValue(h, out var u)) unhide.UnionWith(u);
                if (_siteHide.TryGetValue(h, out var s)) hide.AddRange(s);
                int dot = h.IndexOf('.');
                if (dot < 0) break;
                h = h[(dot + 1)..];
            }
            var sb = new StringBuilder();
            // In groups, so one selector the browser doesn't understand doesn't cancel the rest.
            foreach (var chunk in (generic ? _generic.Concat(hide) : hide).Where(x => !unhide.Contains(x)).Distinct().Chunk(60))
                sb.Append(string.Join(",", chunk)).Append("{display:none!important}\n");
            var css = sb.ToString();
            if (CssCache.Count > 200) CssCache.Clear();
            CssCache[host] = css;
            return css;
        }
    }

    /// <summary>Fast-forwards the ads inside YouTube videos and presses Skip (YouTube's own player can't be filtered by server).</summary>
    public const string YouTubeSkipper = """
        (() => {
          if (!/(^|\.)youtube\.com$/.test(location.hostname)) return;
          let wasMuted = null; // the video's own mute state, put back after the ad
          const tick = () => {
            const p = document.querySelector('.html5-video-player');
            const v = p && p.querySelector('video');
            if (p && p.classList.contains('ad-showing')) {
              if (v) {
                if (wasMuted === null) wasMuted = v.muted;
                v.muted = true;
                if (isFinite(v.duration) && v.duration > 0) v.currentTime = v.duration;
              }
              const skip = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern');
              if (skip) skip.click();
            } else if (wasMuted !== null) {
              if (v) v.muted = wasMuted;
              wasMuted = null;
            }
          };
          setInterval(tick, 300);
        })();
        """;
}
