using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Services.Browser;

/// <summary>
/// The ad and tracker blocker with the filter lists uBlock Origin and AdGuard use (EasyList, EasyPrivacy, Peter Lowe's
/// list). Nothing is downloaded before the user switches it on; then the lists are looked after every four days, while
/// the browser runs. WebKit compiles them once per version and keeps the result.
/// </summary>
public static class AdBlocker
{
    static readonly (string Name, string Url)[] Lists =
    [
        ("easylist", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy", "https://easylist.to/easylist/easyprivacy.txt"),
        ("peterlowe", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext"),
    ];
    /// <summary>What WebKit has compiled (its names), and how it went.</summary>
    public sealed class State { public List<string> Names { get; set; } = new(); public int Used { get; set; } public int Skipped { get; set; } public DateTime Updated { get; set; } }
    static string Dir => Path.Combine(BrowserEngine.DataDir, "Filters"); static State? _now;
    public static State Now => _now ??= AppHost.Load<State>(BrowserEngine.Info, "Filters/state.json");
    public static bool Ready => Now.Names.Count > 0;
    /// <summary>What it is doing ("Downloading the lists…"), "" when nothing.</summary>
    public static string Doing { get; private set; } = ""; public static string? Trouble { get; private set; }
    /// <summary>Something above changed (on the UI thread).</summary>
    public static event Action? Changed;
    /// <summary>For the checks: the lists' texts instead of a download.</summary>
    public static Func<string, Task<string>>? Fetch { get; set; }
    static Task? _work;
    internal static void Forget() { _now = null; Trouble = null; }

    /// <summary>Lists older than four days are fetched again. Only call when the blocker is on.</summary>
    public static Task EnsureLoaded() => Ready && DateTime.Now - Now.Updated < TimeSpan.FromDays(4) ? Task.CompletedTask : Update();
    public static Task Update() => _work is { IsCompleted: false } w ? w : _work = Work();

    static async Task Work()
    {
        void Say(string s) { Doing = s; Changed?.Invoke(); }
        try
        {
            Trouble = null; Say("Downloading the filter lists…"); int got = 0; Directory.CreateDirectory(Dir);
            using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = 40_000_000 }; http.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteBrowser-Filters/1.0");
            foreach (var (name, url) in Lists)
                try { var text = Fetch is { } f ? await f(name) : await http.GetStringAsync(url); if (text.Length < 200 && Fetch is null || text.TrimStart().StartsWith('<')) continue; await Task.Run(() => Storage.Put(Path.Combine(Dir, name + ".txt"), Encoding.UTF8.GetBytes(text))); got++; }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { Log.Info("Filter list " + name + ": " + e.Message); }
            if (got == 0) { Trouble = "The filter lists couldn't be downloaded. Check your connection."; if (Ready) { Now.Updated = DateTime.Now.AddDays(-3); Keep(); } return; }
            Say("Preparing the blocker…"); await Compile(Lists.Select(l => Path.Combine(Dir, l.Name + ".txt")).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble = "The filter lists couldn't be saved: " + e.Message; }
        finally { Say(""); }
    }
    static void Keep() => AppHost.Save(BrowserEngine.Info, Now, "Filters/state.json");

    static async Task Compile(List<string> files)
    {
        var (lists, used, skipped, version) = await Task.Run(() =>
        {
            var r = new AdRules(); var l = r.Convert(files.Where(File.Exists).SelectMany(File.ReadLines)); using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); foreach (var x in l) h.AppendData(Encoding.UTF8.GetBytes(x.Json)); return (l, r.Used, r.Skipped, Convert.ToHexString(h.GetHashAndReset())[..12].ToLowerInvariant());
        });
        // A pane of its own compiles (WebKit works in the background); tabs take the finished lists by name.
        var pane = new WebPane(WebPane.Kind.Private | WebPane.Kind.NoScripts); var names = new List<string>(); try { foreach (var (n, json) in lists) { var name = $"arctolite-{version}-{n}"; if (await pane.Rules(name, json)) names.Add(name); else Log.Warn("Filter list part refused: " + n); } } finally { pane.Close(); }
        if (names.Count == 0) { Trouble = "macOS couldn't use the filter lists."; return; }
        var old = Now.Names.Except(names).ToList(); _now = new State { Names = names, Used = used, Skipped = skipped, Updated = DateTime.Now }; Keep(); Changed?.Invoke(); foreach (var o in old) WebPane.ForgetRules(o);
    }

    /// <summary>The site, or one above it, is in the list (sites where ads are allowed).</summary>
    public static bool Covers(IEnumerable<string> sites, string host) => sites.Any(s => host.Equals(s, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));

    /// <summary>Fast-forwards the ads inside YouTube videos and presses Skip (YouTube's own player can't be filtered by server). It looks only when the player says something changed.</summary>
    public const string YouTubeSkipper = """
        (() => {
          if (!/(^|\.)youtube\.com$/.test(location.hostname)) return;
          let wasMuted = null, seen = null; // the video's own mute state, put back after the ad
          const look = () => {
            const p = document.querySelector('.html5-video-player');
            if (p && p !== seen) { seen = p; new MutationObserver(look).observe(p, { attributes: true, attributeFilter: ['class'] }); p.addEventListener('timeupdate', () => { if (p.classList.contains('ad-showing')) look(); }, true); p.addEventListener('durationchange', look, true); }
            const v = p && p.querySelector('video');
            if (p && p.classList.contains('ad-showing')) {
              if (v) { if (wasMuted === null) wasMuted = v.muted; v.muted = true; if (isFinite(v.duration) && v.duration > 0 && v.currentTime < v.duration - 0.2) v.currentTime = v.duration; }
              const skip = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern'); if (skip) skip.click();
            } else if (wasMuted !== null) { if (v) v.muted = wasMuted; wasMuted = null; }
          };
          look(); document.addEventListener('yt-navigate-finish', look); document.addEventListener('loadstart', look, true);
        })();
        """;
}
