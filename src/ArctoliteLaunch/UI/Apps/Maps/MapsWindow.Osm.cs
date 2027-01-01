using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Maps.Offline;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// The OpenStreetMap map: MapLibre GL JS (bundled, BSD licence) drawing OpenFreeMap's vector tiles in the same web
/// view as Google Maps. Its page, styles, fonts and tiles come from a made-up host that this window answers itself:
/// tiles from the downloaded areas first, then (online, unless "offline only") from OpenFreeMap. It's what Maps
/// shows when there's no internet and an area is downloaded, and it's where saved places and nearby results are pins.
/// </summary>
public sealed partial class MapsWindow
{
    bool _osm, _osmReady, _autoOffline;
    /// <summary>The OpenStreetMap map's last reported view.</summary>
    (double Lat, double Lon, double Zoom, GeoBounds Bounds, double Width, double Height)? _osmView;

    static bool Online => NetworkInterface.GetIsNetworkAvailable();
    bool UseLiveTiles => !D.OfflineOnly && Online;

    static bool IsLocal(string? uri) => uri is not null && uri.StartsWith(OfflineStyle.Base, StringComparison.OrdinalIgnoreCase);

    /// <summary>Hooks the local host up to a new web view (called once from InitWeb).</summary>
    void HookLocalHost(CoreWebView2 core)
    {
        // Requests from the page's workers too where the WebView2 runtime supports it (the page fetches on its own
        // thread anyway, through MapLibre's protocol handler).
        try { core.AddWebResourceRequestedFilter(OfflineStyle.Base + "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All); }
        catch (Exception) { core.AddWebResourceRequestedFilter(OfflineStyle.Base + "*", CoreWebView2WebResourceContext.All); }
        core.WebResourceRequested += OnLocalRequest;
        core.WebMessageReceived += OnMapMessage;
        MapsApp.Offline.Changed += OnOfflineChanged;
    }

    void OnOfflineChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnOfflineChanged); return; }
        if (_osmReady) SendAreas();
    }

    /// <summary>Opens the OpenStreetMap map where Google's map was (or where it was last).</summary>
    void OpenOsm(bool auto = false, (double Lat, double Lon, double Zoom)? at = null)
    {
        if (_core is null) return;
        _autoOffline = auto;
        double lat = D.OsmLat, lon = D.OsmLon, zoom = D.OsmZoom;
        if (at is { } p) (lat, lon, zoom) = p;
        else if (!_osm && MapsUrls.ParseView(Source) is { } v) { lat = v.Latitude; lon = v.Longitude; zoom = Math.Max(1, v.Zoom - 1); }
        else if (_osmView is { } o) { lat = o.Lat; lon = o.Lon; zoom = o.Zoom; }
        if (at is null && !UseLiveTiles)
        {
            // Without the internet only downloaded areas draw: start in one if this spot isn't (the newest).
            var areas = MapsApp.Offline.Snapshot().Areas.Where(x => x.Tiles > 0).ToList();
            if (areas.Count > 0 && !areas.Any(x => x.Bounds.Contains(lat, lon)))
            {
                var a = areas[0];
                lat = a.Bounds.CenterLat; lon = a.Bounds.CenterLon; zoom = 12;
            }
        }
        _osm = true;
        _osmReady = false;
        HideStatus();
        var theme = Scheme() == CoreWebView2PreferredColorScheme.Dark ? "dark" : "light";
        var c = Theme.Accent;
        var url = OfflineStyle.Base + "map.html?theme=" + theme
            + "&lat=" + MapsUrls.Coord(lat) + "&lon=" + MapsUrls.Coord(lon) + "&z=" + zoom.ToString("0.##", CultureInfo.InvariantCulture)
            + "&accent=" + Uri.EscapeDataString($"#{c.R:X2}{c.G:X2}{c.B:X2}");
        try { _core.Navigate(url); } catch (Exception ex) { Log.Info("Maps OSM: " + ex.Message); }
        UpdateEngineUi();
    }

    /// <summary>Back to Google Maps at the same spot (online only).</summary>
    void LeaveOsm(string? url = null)
    {
        if (!_osm) return;
        SaveOsmView();
        _osm = false;
        _osmReady = false;
        _autoOffline = false;
        UpdateEngineUi();
        if (url is null && _osmView is { } v) url = MapsUrls.At(v.Lat, v.Lon, v.Zoom + 1);
        if (!Online) { ShowOffline(); return; }
        try { _core?.Navigate(url ?? D.LastUrl ?? MapsUrls.Home); } catch (ArgumentException) { _core?.Navigate(MapsUrls.Home); }
    }

    void SetEngine(MapEngine engine)
    {
        MapsApp.Reload();
        D.Engine = engine;
        MapsApp.Save();
        if (engine == MapEngine.OpenStreetMap) { if (!_osm) OpenOsm(); }
        else LeaveOsm();
    }

    void SaveOsmView()
    {
        if (_osmView is not { } v) return;
        D.OsmLat = v.Lat; D.OsmLon = v.Lon; D.OsmZoom = v.Zoom;
    }

    void UpdateEngineUi()
    {
        _searchHint.Text = _osm ? (Online ? "Search places (opens Google Maps)" : "Search saved places") : "Search Google Maps";
        if (_streetButton is not null) _streetButton.Visibility = _osm ? Visibility.Collapsed : Visibility.Visible;
    }

    void PostMap(object message)
    {
        if (!_osm || _core is null) return;
        try { _core.PostWebMessageAsJson(JsonSerializer.Serialize(message)); } catch (Exception ex) { Log.Info("Maps OSM message: " + ex.Message); }
    }

    /// <summary>Moves the OpenStreetMap map (MapLibre zoom).</summary>
    void OsmGo(double lat, double lon, double? zoom = null) => PostMap(new { cmd = "view", lat, lon, zoom });

    // ───────── messages from the page ─────────

    void OnMapMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsLocal(e.Source)) return;
        JsonNode? m;
        try { m = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        switch (m?["type"]?.GetValue<string>())
        {
            case "ready":
                _osmReady = true;
                ShowMap();
                SendPins();
                SendAreas();
                SendNearbyPins();
                if (_fitWhenReady is { } fit) { PostMap(new { cmd = "fit", bounds = fit }); _fitWhenReady = null; }
                if (_autoOffline) Toast(MapsApp.Offline.HasAreas ? "You're offline: showing your downloaded maps" : "You're offline");
                break;
            case "moved":
                try
                {
                    var b = m["bounds"]!.AsArray();
                    _osmView = (m["lat"]!.GetValue<double>(), m["lon"]!.GetValue<double>(), m["zoom"]!.GetValue<double>(),
                        new GeoBounds(b[0]!.GetValue<double>(), b[1]!.GetValue<double>(), b[2]!.GetValue<double>(), b[3]!.GetValue<double>()),
                        m["width"]!.GetValue<double>(), m["height"]!.GetValue<double>());
                }
                catch { }
                break;
            case "pin":
                if (Lib.Places.FirstOrDefault(p => p.Id == m["id"]?.GetValue<string>()) is { } place) _ = ShowPlace(place);
                break;
            case "poi":
                if (_nearby.FirstOrDefault(p => p.Id == m["id"]?.GetValue<string>()) is { } poi) _ = ShowPoi(poi);
                break;
            case "press":
                try { _ = PressMenu(m["lat"]!.GetValue<double>(), m["lon"]!.GetValue<double>()); } catch { }
                break;
            case "error":
                Log.Info("Maps OSM page: " + m["message"]?.GetValue<string>());
                break;
        }
    }

    /// <summary>Touch and hold on the OpenStreetMap map: save, look nearby, or open the spot in Google Maps.</summary>
    async Task PressMenu(double lat, double lon)
    {
        await Freeze();
        var where = MapsUrls.Coord(lat) + ", " + MapsUrls.Coord(lon);
        int i = await Sheets.Pick("This spot", new[] { (Glyph.Star, "Save this place"), (Glyph.Search, "What's nearby"), (Glyph.Globe, "Open in Google Maps"), (Glyph.Copy, "Copy coordinates") }, where);
        switch (i)
        {
            case 0:
                var name = await Sheets.Prompt("Save place", "Name", "");
                if (name is null) return;
                MapsApp.Reload();
                var p = Lib.Save(name, null, lat, lon);
                MapsApp.Save();
                Toast($"Saved “{p.Name}”");
                break;
            case 1: await ShowNearby(lat, lon); break;
            case 2: if (Online) LeaveOsm(MapsUrls.Pin(lat, lon)); else Toast("Google Maps needs the internet"); break;
            case 3: try { Clipboard.SetText(where); Toast("Coordinates copied"); } catch { } break;
        }
    }

    // ───────── pins and outlines ─────────

    static object Point(double lat, double lon, object props) => new
    {
        type = "Feature",
        geometry = new { type = "Point", coordinates = new[] { lon, lat } },
        properties = props,
    };

    void SendPins()
    {
        var features = Lib.Places.Where(p => p.HasPoint).Select(p => Point(p.Latitude!.Value, p.Longitude!.Value, new { id = p.Id, name = p.Name })).ToList();
        PostMap(new { cmd = "pins", data = new { type = "FeatureCollection", features } });
    }

    void SendAreas()
    {
        var features = MapsApp.Offline.Snapshot().Areas.Select(a => (object)new
        {
            type = "Feature",
            geometry = new { type = "Polygon", coordinates = new[] { Ring(a.Bounds) } },
            properties = new { id = a.Id, name = a.Name },
        }).ToList();
        PostMap(new { cmd = "areas", data = new { type = "FeatureCollection", features } });
    }

    static double[][] Ring(GeoBounds b) => new[]
    {
        new[] { b.West, b.South }, new[] { b.East, b.South }, new[] { b.East, b.North }, new[] { b.West, b.North }, new[] { b.West, b.South },
    };

    void ShowPick(GeoBounds? b)
    {
        var features = b is { } box ? new List<object> { new { type = "Feature", geometry = new { type = "Polygon", coordinates = new[] { Ring(box) } }, properties = new { } } } : new List<object>();
        PostMap(new { cmd = "pick", data = new { type = "FeatureCollection", features } });
    }

    // ───────── the page's requests ─────────

    void OnLocalRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var req = OfflineStyle.Classify(e.Request.Uri);
        if (req.Kind == LocalKind.Outside) return;
        var core = _core;
        if (core is null) return;
        var deferral = e.GetDeferral();
        bool live = UseLiveTiles, online = Online;
        _ = Task.Run(async () =>
        {
            (byte[]? data, string type) answer;
            try { answer = await Answer(req, live, online); }
            catch (Exception ex) { Log.Info("Maps local request: " + ex.Message); answer = (null, "text/plain"); }
            await Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var (data, type) = answer;
                    var headers = "Content-Type: " + type + "\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-cache";
                    e.Response = data is null
                        ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", headers)
                        : core.Environment.CreateWebResourceResponse(new MemoryStream(data), 200, "OK", headers);
                }
                catch (Exception ex) { Log.Info("Maps local response: " + ex.Message); }
                finally { deferral.Complete(); }
            });
        });
    }

    static readonly System.Reflection.Assembly Asm = typeof(MapsWindow).Assembly;

    static byte[]? PageFile(string name)
    {
        using var s = Asm.GetManifestResourceStream("MapLibre." + name);
        if (s is null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The answer to one of the page's requests (runs off the UI thread).</summary>
    static async Task<(byte[]? data, string type)> Answer(LocalRequest r, bool live, bool online)
    {
        var store = MapsApp.Offline;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        switch (r.Kind)
        {
            case LocalKind.Page:
                return (PageFile(r.Name!), OfflineStyle.ContentType(r.Name!));
            case LocalKind.Style:
            {
                var url = r.Name == "dark" ? OpenFreeMap.DarkStyle : OpenFreeMap.LightStyle;
                var raw = await store.AssetAsync(MapsApp.Http, OfflineStore.StyleAsset(r.Name!), url, online, cts.Token)
                          ?? store.ReadAsset(OfflineStore.StyleAsset("light"));
                if (raw is null) return (null, "application/json");
                var json = OfflineStyle.Rewrite(System.Text.Encoding.UTF8.GetString(raw), offlineOnly: !live,
                    maxZoom: live ? OpenFreeMap.MaxZoom : store.Snapshot().OfflineMaxZoom);
                return (System.Text.Encoding.UTF8.GetBytes(json), "application/json");
            }
            case LocalKind.Tile:
            {
                var data = store.ReadTile(r.Z, r.X, r.Y);
                if (data is null && live) data = await store.FetchLiveTileAsync(MapsApp.Http, r.Z, r.X, r.Y, cts.Token);
                return (data, "application/x-protobuf");
            }
            case LocalKind.Font:
                return (await store.AssetAsync(MapsApp.Http, OfflineStore.FontAsset(r.Name!, r.Z), OfflineStore.FontUrl(r.Name!, r.Z), online, cts.Token), "application/x-protobuf");
            case LocalKind.Sprite:
                return (await store.AssetAsync(MapsApp.Http, OfflineStore.SpriteAsset(r.Name!), OfflineStore.SpriteBase + r.Name, online, cts.Token), OfflineStyle.ContentType(r.Name!));
            default:
                return (null, "text/plain");
        }
    }
}
