using System.Net;
using System.Runtime.InteropServices;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Maps;

/// <summary>How the map itself is coloured.</summary>
public enum MapColors { MatchLook = 0, Light = 1, Dark = 2 }
/// <summary>Which map fills the window: Google Maps' website, or Arctolite's OpenStreetMap map (works offline).</summary>
public enum MapEngine { Google = 0, OpenStreetMap = 1 }

/// <summary>Everything Arctolite Maps saves (maps.json in its data folder), the same fields as on Windows.</summary>
public sealed class MapsData
{
    public AppLook Look { get; set; } = AppLook.Auto; public MapColors Colors { get; set; } = MapColors.MatchLook;
    /// <summary>"Dark map (approximation)": Google's map darkened by a filter when the map colours are dark (Google has no dark map on computers).</summary>
    public bool GoogleDarkMap { get; set; } = true;
    public BaseMap Base { get; set; } = BaseMap.Map; public MapOverlay Overlay { get; set; } = MapOverlay.None; public TravelMode Mode { get; set; } = TravelMode.Drive;
    /// <summary>Where the map was when the window closed.</summary>
    public string? LastUrl { get; set; }
    public MapsLibrary Library { get; set; } = new(); public MapEngine Engine { get; set; } = MapEngine.Google;
    /// <summary>The OpenStreetMap map uses only the downloaded areas, never the internet.</summary>
    public bool OfflineOnly { get; set; }
    public double OsmLat { get; set; } = 48.8584; public double OsmLon { get; set; } = 2.2945; public double OsmZoom { get; set; } = 3;
    public string NearbyCategory { get; set; } = "food"; public bool NearbyOpenNow { get; set; }
    /// <summary>May addresses be looked up at OpenStreetMap's search service, and routes asked for from OSRM? Both off until the person says yes.</summary>
    public bool OsmSearch { get; set; } public bool OsmRoutes { get; set; }
    /// <summary>Other servers for these (empty: the usual ones), so they can be changed without a new version.</summary>
    public string SearchServer { get; set; } = ""; public string RouteServer { get; set; } = "";
    /// <summary>Miles or kilometres; not chosen: as the Mac's region has it.</summary>
    public bool? Miles { get; set; }
    public bool Buildings { get; set; } public bool AvoidTolls { get; set; } public bool AvoidMotorways { get; set; } public bool AvoidFerries { get; set; }
    public List<Trip> Trips { get; set; } = new(); public List<KeptTrack> Tracks { get; set; } = new();
}

/// <summary>What Maps keeps and fetches: settings and places, the downloaded areas, and the OpenStreetMap map's own pages.</summary>
static class MapsApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("maps");
    static SharedFile<MapsData> _file = Open(); static SharedFile<MapsData> Open() => new(Info, "maps.json", d => { d.Library ??= new(); d.Library.Normalize(); d.Trips = (d.Trips ?? new()).Where(t => t?.Stops is { Count: > 1 }).Take(10).ToList(); d.Tracks = (d.Tracks ?? new()).Where(t => t is { Id.Length: > 0 }).ToList(); d.SearchServer ??= ""; d.RouteServer ??= ""; });
    public static MapsData Data => _file.Value; public static MapsLibrary Library => Data.Library; public static void Save() => _file.Save();
    static OfflineStore? _offline;
    /// <summary>Downloaded areas for the OpenStreetMap map.</summary>
    public static OfflineStore Offline => _offline ??= new(Path.Combine(AppHost.DataDir(Info), "Offline"));
    /// <summary>For the checks: as if the app had just been started.</summary>
    internal static void Forget() { _file = Open(); _offline?.CloseReaders(); _offline = null; TilePlaces.Forget(); OsmServices.Forget(); }

    /// <summary>For the checks: answers instead of the internet.</summary>
    internal static HttpMessageHandler? Wire { get; set; }
    static HttpClient? _http;
    /// <summary>For OpenFreeMap and Overpass: names the app, as their usage rules ask. (OfflineStore unpacks gzip itself, to count the bytes sent.)</summary>
    public static HttpClient Http => _http ??= Make();
    static HttpClient Make() { var h = new HttpClient(Wire ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.None, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60) }; h.DefaultRequestHeaders.UserAgent.ParseAdd($"ArctoliteMaps/{Storage.Version} (Arctolite Maps for Mac; offline maps, search and routes; +https://github.com/arctolite)"); return h; }
    static NearbySearch? _nearby; public static NearbySearch Nearby => _nearby ??= new(Http);

    // ───────── is there a way to the internet? ─────────
    internal static bool? OnlineStandIn { get; set; }
    public static bool Online => OnlineStandIn ?? Reachable();
    const string SC = "/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration";
    [DllImport(SC)] static extern nint SCNetworkReachabilityCreateWithAddress(nint a, byte[] address); [DllImport(SC)] static extern byte SCNetworkReachabilityGetFlags(nint r, out uint flags); [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(nint o);
    /// <summary>macOS' own answer for "anywhere" (0.0.0.0): nothing is sent.</summary>
    static bool Reachable() { var a = new byte[16]; a[0] = 16; a[1] = 2; var r = SCNetworkReachabilityCreateWithAddress(0, a); if (r == 0) return true; try { return SCNetworkReachabilityGetFlags(r, out var f) == 0 || (f & 2) != 0 && (f & 4) == 0; } finally { CFRelease(r); } }

    // ───────── offline downloads: one at a time, each started by the user ─────────
    public sealed class AreaDownload { public required string Name { get; init; } public OfflineProgress Progress { get; set; } public CancellationTokenSource Cancel { get; } = new(); }
    public static AreaDownload? Downloading { get; private set; }
    /// <summary>A download started, moved on or ended (on the UI thread).</summary>
    public static event Action? DownloadChanged;
    /// <summary>Downloads (or updates) an area. The area, or null when cancelled; throws with a message when it fails.</summary>
    public static async Task<OfflineArea?> DownloadArea(GeoBounds bounds, string name, string? updateId)
    {
        if (Downloading is not null) throw new InvalidOperationException("Another area is downloading. Wait for it to finish first."); var d = Downloading = new AreaDownload { Name = name }; DownloadChanged?.Invoke(); var http = Http; var store = Offline;
        var progress = new Progress<OfflineProgress>(p => { if (Downloading != d) return; d.Progress = p; DownloadChanged?.Invoke(); });
        try { return await Task.Run(() => store.DownloadAsync(http, bounds, name, updateId, progress, d.Cancel.Token)); } catch (OperationCanceledException) when (d.Cancel.IsCancellationRequested) { return null; } finally { Downloading = null; DownloadChanged?.Invoke(); }
    }

    // ───────── the OpenStreetMap map's pages ─────────

    /// <summary>The map's own address. Windows answers for a made-up https host; here the same names live under the app's own scheme.</summary>
    public const string Pages = "arctolite://maps/";
    public static bool UseLiveTiles => !Data.OfflineOnly && Online;
    static byte[]? PageFile(string name) { using var s = typeof(MapsApp).Assembly.GetManifestResourceStream("MapLibre." + name); if (s is null) return null; using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
    /// <summary>Answers the map page (on WebKit's threads, never the UI's): downloaded areas first, then, if allowed, OpenFreeMap.</summary>
    public static (byte[] Data, string Mime)? Answer(string url)
    {
        if (!url.StartsWith(Pages, StringComparison.OrdinalIgnoreCase)) return null; var r = OfflineStyle.Classify(OfflineStyle.Base + url[Pages.Length..]);
        try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)); return Task.Run(() => Find(r, cts.Token)).GetAwaiter().GetResult(); } catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or System.Text.Json.JsonException) { Log.Info("Map file: " + e.Message); return null; }
    }
    static async Task<(byte[], string)?> Find(LocalRequest r, CancellationToken ct)
    {
        var store = Offline; bool live = UseLiveTiles; (byte[], string)? As(byte[]? d, string type) => d is null ? null : (d, type);
        switch (r.Kind)
        {
            case LocalKind.Page: return As(PageFile(r.Name!), OfflineStyle.ContentType(r.Name!));
            case LocalKind.Style:
                var raw = await store.AssetAsync(Http, OfflineStore.StyleAsset(r.Name!), r.Name == "dark" ? OpenFreeMap.DarkStyle : OpenFreeMap.LightStyle, live, ct) ?? store.ReadAsset(OfflineStore.StyleAsset("light")); if (raw is null) return null;
                return As(System.Text.Encoding.UTF8.GetBytes(OfflineStyle.Rewrite(System.Text.Encoding.UTF8.GetString(raw), offlineOnly: !live, maxZoom: live ? OpenFreeMap.MaxZoom : store.Snapshot().OfflineMaxZoom)), "application/json");
            case LocalKind.Tile:
                if (store.ReadTile(r.Z, r.X, r.Y) is { } kept) return As(kept, "application/x-protobuf"); if (!live) return null;
                var tile = await store.FetchLiveTileAsync(Http, r.Z, r.X, r.Y, ct); if (tile is not null) TilePlaces.Saw(r.Z, r.X, r.Y, tile); return As(tile, "application/x-protobuf");
            case LocalKind.Font: return As(await store.AssetAsync(Http, OfflineStore.FontAsset(r.Name!, r.Z), OfflineStore.FontUrl(r.Name!, r.Z), live, ct), "application/x-protobuf");
            case LocalKind.Sprite: return As(await store.AssetAsync(Http, OfflineStore.SpriteAsset(r.Name!), OfflineStore.SpriteBase + r.Name, live, ct), OfflineStyle.ContentType(r.Name!));
            default: return null;
        }
    }
}
