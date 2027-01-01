using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Services.Browser;

/// <summary>Settings only the Mac has, around those of Windows.</summary>
public sealed class BrowserPrefs
{
    public BrowserSettings Web { get; set; } = new() { BlockAds = false, HideTabsWhileScrolling = false, DownloadCard = true };
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The start page asked whether to switch the ad blocker on.</summary>
    public bool AdsAsked { get; set; }
    public bool PlaySoundByThemselves { get; set; }
    /// <summary>Search engines the user added, and the one of them that is always used ("" = a built-in one).</summary>
    public List<Arctolite.UI.Browser.OwnEngine> Engines { get; set; } = new(); public string SearchOwn { get; set; } = "";
    /// <summary>The folder for the shared file ("" = off), and this Mac's name in it.</summary>
    public string SyncFolder { get; set; } = ""; public string SyncId { get; set; } = "";
    /// <summary>Tabs as a list at the side, its width, and folded to icons.</summary>
    public bool VerticalTabs { get; set; } public double SideWidth { get; set; } = 230; public bool SideFolded { get; set; } public List<BrowserProfile> Profiles { get; set; } = new();
    public List<ExtensionRecord> Extensions { get; set; } = new();
    /// <summary>Passwords: offer to save, offer to fill in, Touch ID before filling in; whether any was ever saved (so the Keychain isn't touched without need).</summary>
    public bool SavePasswords { get; set; } = true; public bool OfferPasswords { get; set; } = true; public bool TouchBeforeFilling { get; set; } public bool PasswordsUsed { get; set; } public bool FillAddresses { get; set; } = true;
    /// <summary>The user said Google may translate without being asked each time (never in private tabs).</summary>
    public bool GoogleTranslates { get; set; }
    /// <summary>A page in a language Arctolite Translate has here: the browser offers to translate it (nothing is sent).</summary>
    public bool OfferTranslation { get; set; } = true; public List<string> AlwaysTranslate { get; set; } = new(); public List<string> NeverTranslate { get; set; } = new();
}

/// <summary>An extension the user added (a folder of its own in the browser's data).</summary>
public sealed class ExtensionRecord { /// <summary>Its letters in the Chrome Web Store, when it came from there.</summary>
    public string Store { get; set; } = ""; public string Folder { get; set; } = ""; public string Name { get; set; } = ""; public bool On { get; set; } = true; public bool Private { get; set; } public List<string> Allowed { get; set; } = new(); public List<string> Sites { get; set; } = new(); }

/// <summary>Where the browser keeps its things.</summary>
public static class BrowserEngine
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("browser");
    public static string DataDir => AppHost.DataDir(Info);
    static BrowserPrefs? _prefs;
    public static BrowserPrefs Prefs => _prefs ??= Fix(AppHost.Load<BrowserPrefs>(Info));
    public static BrowserSettings S => Prefs.Web;
    static readonly Debouncer Later = new(TimeSpan.FromSeconds(1));
    public static void Save() => Later.Run(SaveNow);
    public static void SaveNow() { Later.Cancel(); AppHost.Save(Info, Prefs); }
    static BrowserPrefs Fix(BrowserPrefs p)
    {
        p.Web ??= new(); var w = p.Web; w.Tabs = (w.Tabs ?? []).Where(t => t?.Url is not null).ToList(); w.RecentlyClosed = (w.RecentlyClosed ?? []).Where(t => t?.Url is not null).Take(25).ToList(); w.TabGroups ??= []; w.AllowAdsOn ??= []; w.MutedSites ??= []; w.PopupsAllowedOn ??= []; w.StartupPages ??= []; w.HomePage ??= "";
        w.SiteZoom = SiteZoom.Sanitize(w.SiteZoom); w.SitePermissions = SitePermissions.Sanitize(w.SitePermissions); w.Toolbar = w.Toolbar is { Count: > 0 } ? ToolbarLayout.Sanitize(w.Toolbar) : []; w.DefaultZoom = SiteZoom.Clamp(w.DefaultZoom); w.ReaderFontSize = Math.Clamp(w.ReaderFontSize, 12, 40); p.Extensions ??= []; p.Engines = Arctolite.UI.Browser.Engines.Fix(p.Engines); if (p.SearchOwn is null || p.Engines.All(e => e.Id != p.SearchOwn)) p.SearchOwn = ""; p.Profiles = (p.Profiles ?? []).Where(x => x?.Id is { Length: > 0 }).ToList(); p.SideWidth = double.IsFinite(p.SideWidth) ? Math.Clamp(p.SideWidth, 160, 420) : 230; p.AlwaysTranslate ??= []; p.NeverTranslate ??= [];
        return p;
    }
    /// <summary>For the checks: forgets what's in memory, as after a restart.</summary>
    internal static void Forget() { Later.Cancel(); _prefs = null; BrowserData.Forget(); LaterList.Forget(); SyncFile.Forget(); }

    /// <summary>Pages are told the browser is the Safari of this Mac: that is the engine they get.</summary>
    public static string Agent { get; } = "Version/" + SafariVersion() + " Safari/605.1.15";
    static string SafariVersion()
    {
        try { var t = File.ReadAllText("/Applications/Safari.app/Contents/Info.plist"); var m = System.Text.RegularExpressions.Regex.Match(t, @"CFBundleShortVersionString</key>\s*<string>([\d.]{2,12})<"); if (m.Success) return m.Groups[1].Value; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Environment.OSVersion.Version.Major + ".0";
    }
}

/// <summary>Bookmarks and history, saved as JSON in the browser's folder.</summary>
public sealed class BrowserData
{
    public sealed record Entry(string Title, string Url, DateTime When)
    {
        /// <summary>A bookmark's folder ("" = Favorites, the bookmarks bar; nested folders joined with " / ").</summary>
        public string Folder { get; init; } = "";
    }

    public List<Entry> Bookmarks { get; set; } = new();
    public List<Entry> History { get; set; } = new();
    /// <summary>History of the other profiles.</summary>
    public Dictionary<string, List<Entry>> Others { get; set; } = new();
    public List<Entry> HistoryOf(string profile) => profile.Length == 0 ? History : Others.TryGetValue(profile, out var l) ? l : Others[profile] = new();
    /// <summary>Bookmark folders, including empty ones, in display order (see BrowserLibrary).</summary>
    public List<string> Folders { get; set; } = new();
    /// <summary>Counts changes, so views know when to look again.</summary>
    internal int Version;

    static string FilePath => Path.Combine(BrowserEngine.DataDir, "data.json");
    static BrowserData? _shared;
    static readonly Debouncer Later = new(TimeSpan.FromSeconds(2));
    public static BrowserData Shared
    {
        get
        {
            if (_shared is not null) return _shared;
            try { if (File.Exists(FilePath)) _shared = JsonSerializer.Deserialize<BrowserData>(File.ReadAllText(FilePath)); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn("Browser data: " + e.Message); try { File.Copy(FilePath, FilePath + ".broken", true); } catch (IOException) { } }
            _shared ??= new(); _shared.Bookmarks = (_shared.Bookmarks ?? []).Where(b => b?.Url is not null).Select(b => b with { Title = b.Title ?? "" }).ToList(); _shared.History = (_shared.History ?? []).Where(b => b?.Url is not null).Select(b => b with { Title = b.Title ?? "" }).ToList(); _shared.Folders ??= []; _shared.Others ??= []; foreach (var k in _shared.Others.Keys.ToList()) _shared.Others[k] = (_shared.Others[k] ?? []).Where(b => b?.Url is not null).Select(b => b with { Title = b.Title ?? "" }).ToList();
            return _shared;
        }
    }
    internal static void Forget() { Later.Cancel(); _shared = null; }
    public void SaveSoon() { Version++; Later.Run(SaveNow); SyncFile.Soon(); }
    public void SaveNow() { Later.Cancel(); try { Storage.Put(FilePath, JsonSerializer.SerializeToUtf8Bytes(this)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Browser data: " + e.Message); } }
    public static void Flush() { if (_shared is { } s && s.Version > 0) s.SaveNow(); }

    /// <summary>The page's title often comes after the page.</summary>
    public void Named(string url, string title, string profile = "") { var History = HistoryOf(profile); for (int i = History.Count - 1; i >= Math.Max(0, History.Count - 12); i--) if (History[i].Url == url) { if (title.Length > 0 && History[i].Title != title) { History[i] = History[i] with { Title = title }; SaveSoon(); } return; } }
    public void Visited(string title, string url, string profile = "")
    {
        var History = HistoryOf(profile);
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || url.Length > 4000) return;
        if (title.Length > 300) title = title[..300];
        if (History.Count > 0 && History[^1].Url == url) History[^1] = History[^1] with { Title = title, When = DateTime.Now };
        else History.Add(new Entry(title, url, DateTime.Now));
        if (History.Count > 3000) History.RemoveRange(0, History.Count - 3000);
        SaveSoon();
    }

    /// <summary>Sites you visit most (for the start page).</summary>
    public IReadOnlyList<Entry> Frequent(int n, string profile = "") => HistoryOf(profile)
        .Where(h => Uri.TryCreate(h.Url, UriKind.Absolute, out _))
        .GroupBy(h => new Uri(h.Url).Host)
        .OrderByDescending(g => g.Count())
        .Take(n)
        .Select(g => g.OrderByDescending(x => x.When).First() with { Url = new Uri(g.First().Url).GetLeftPart(UriPartial.Authority) + "/" })
        .ToList();
}
