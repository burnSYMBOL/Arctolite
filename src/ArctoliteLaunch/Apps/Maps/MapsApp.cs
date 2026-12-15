using System.Windows;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Maps.Offline;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Maps;

/// <summary>How the map itself is coloured (Google follows the page's light/dark preference where it offers a dark map).</summary>
public enum MapColors { MatchLook = 0, Light = 1, Dark = 2 }

/// <summary>Which map fills the window: Google Maps' website, or Arctolite's OpenStreetMap map (works offline).</summary>
public enum MapEngine { Google = 0, OpenStreetMap = 1 }

/// <summary>Everything Arctolite Maps saves (maps.json in its data folder).</summary>
public sealed class MapsData : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public MapColors Colors { get; set; } = MapColors.MatchLook;
    /// <summary>3.15: "Dark map (approximation)": Google's map canvas darkened by a filter when the map colours are dark (Google has no dark map on the desktop). On by default.</summary>
    public bool GoogleDarkMap { get; set; } = true;
    public BaseMap Base { get; set; } = BaseMap.Map;
    public MapOverlay Overlay { get; set; } = MapOverlay.None;
    /// <summary>The travel mode the directions sheet starts with.</summary>
    public TravelMode Mode { get; set; } = TravelMode.Drive;
    /// <summary>Where the map was when the last window closed.</summary>
    public string? LastUrl { get; set; }
    public MapsLibrary Library { get; set; } = new();
    public MapEngine Engine { get; set; } = MapEngine.Google;
    /// <summary>The OpenStreetMap map uses only the downloaded areas, never the internet.</summary>
    public bool OfflineOnly { get; set; }
    /// <summary>Where the OpenStreetMap map was (MapLibre zoom).</summary>
    public double OsmLat { get; set; } = 48.8584;
    public double OsmLon { get; set; } = 2.2945;
    public double OsmZoom { get; set; } = 3;
    /// <summary>Nearby search: the last category and whether only open places are listed.</summary>
    public string NearbyCategory { get; set; } = "food";
    public bool NearbyOpenNow { get; set; }
}

/// <summary>
/// Arctolite Maps: Google Maps' own website (no API key) in Edge's engine, with Arctolite's big touch controls around
/// it: search with recent searches and saved places, zoom, my location, layers, directions, Street View, sharing.
/// </summary>
public static class MapsApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("maps");

    static readonly SharedFile<MapsData> File_ = new(Info, "maps.json", d => { d.Library ??= new(); d.Library.Normalize(); });
    public static MapsData Data => File_.Value;
    public static MapsLibrary Library => Data.Library;
    static readonly List<MapsWindow> Windows = new();

    /// <summary>Downloaded areas for the OpenStreetMap map (Maps\Offline).</summary>
    public static readonly OfflineStore Offline = new(System.IO.Path.Combine(AppHost.DataDir(Info), "Offline"));

    /// <summary>For OpenFreeMap and Overpass: an agent string naming the app, as their usage rules ask.</summary>
    public static readonly System.Net.Http.HttpClient Http = MakeHttp();

    static System.Net.Http.HttpClient MakeHttp()
    {
        var h = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.None, // OfflineStore unpacks gzip itself (to count the bytes sent)
        }) { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(MapsHttp.UserAgent);
        return h;
    }

    // ───────── offline downloads (shared by every window) ─────────

    public sealed class AreaDownload
    {
        public required string Name { get; init; }
        public string? UpdateId { get; init; }
        public OfflineProgress Progress { get; set; }
        public CancellationTokenSource Cancel { get; } = new();
    }

    /// <summary>The download running now (one at a time, as each must be started by the user).</summary>
    public static AreaDownload? Downloading { get; private set; }
    /// <summary>A download started, moved on or ended (raised on the UI thread).</summary>
    public static event Action? DownloadChanged;

    /// <summary>Downloads (or updates) an area. Returns the area, or null when cancelled; throws with a message when it fails.</summary>
    public static async Task<OfflineArea?> DownloadArea(GeoBounds bounds, string name, string? updateId)
    {
        if (Downloading is not null) throw new InvalidOperationException("Another area is downloading. Wait for it to finish first.");
        var d = Downloading = new AreaDownload { Name = name, UpdateId = updateId };
        DownloadChanged?.Invoke();
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("maps.offline", "maps", "Downloading map", name);
        var progress = new Progress<OfflineProgress>(p => { d.Progress = p; DownloadChanged?.Invoke(); if (p.Total > 0) live.Report((double)p.Done / p.Total); });
        try
        {
            var area = await Task.Run(() => Offline.DownloadAsync(Http, bounds, name, updateId, progress, d.Cancel.Token));
            if (!Arctolite.UI.Notifications.AppAlerts.InFront("MapsWindow"))
                Arctolite.UI.Notifications.AppAlerts.Finished("maps", "Offline map ready", $"“{area.Name}” is on this PC.", "offline-" + area.Name);
            return area;
        }
        catch (OperationCanceledException) when (d.Cancel.IsCancellationRequested) { return null; }
        finally
        {
            Downloading = null;
            DownloadChanged?.Invoke();
        }
    }

    public static void CancelDownload() => Downloading?.Cancel.Cancel();

    /// <summary>Saves and tells the other windows (their star and search suggestions).</summary>
    public static void Save()
    {
        File_.Save();
        foreach (var w in Windows.ToList()) w.DataChanged();
    }

    /// <summary>Reads maps.json again when another process (an older separate copy of the app) changed it.</summary>
    public static bool Reload() => File_.Refresh();

    /// <summary>
    /// Opens a window. The argument may be a <c>geo:</c> link, a Google Maps address, coordinates ("48.85, 2.29") or
    /// an address to search for; with a window already open, that window goes there instead.
    /// </summary>
    public static void Open(string? arg)
    {
        Reload();
        var target = MapsArgument.Parse(arg);
        if (target is not null && Windows.LastOrDefault() is { } open)
        {
            open.Go(target);
            open.BringForward();
            return;
        }
        var w = new MapsWindow(target);
        Windows.Add(w);
        w.Closed += (_, _) => Windows.Remove(w);
        w.Show();
        w.Activate();
    }
}
