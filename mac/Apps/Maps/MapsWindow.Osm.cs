using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// The OpenStreetMap map: MapLibre GL JS (built in, BSD licence) drawing OpenFreeMap's vector tiles in a page of the app's own
/// (<see cref="MapsApp.Answer"/>). It's what Maps shows without the internet, and where saved places and nearby results are pins.
/// It has a web panel of its own: Google's page has no way to the app that this one has.
/// </summary>
public sealed partial class MapsWindow
{
    WebPane? _map; bool _osmReady, _autoOffline; double[]? _fitWhenReady; internal bool OnOsm => _osm && _osmReady; internal WebPane? Shown => _osm ? _map : _google;
    /// <summary>What the map last said it shows.</summary>
    (double Lat, double Lon, double Zoom, GeoBounds Bounds)? _osmView;
    /// <summary>A trackpad's pinch reaches pages in WebKit as "gesture" events, which MapLibre doesn't know: it gets the turned wheel it does know, in steps so small that it takes them for a trackpad's.</summary>
    const string PinchScript = "(()=>{let last=1;for(const n of ['gesturestart','gesturechange','gestureend'])addEventListener(n,e=>{e.preventDefault();if(n==='gesturestart'){last=1;return}const s=e.scale/last,b=Math.min(1.9,Math.max(s,1/s)),d=(s>1?1:-1)*100*Math.log(2/b-1);last=e.scale;const c=document.querySelector('.maplibregl-canvas');for(let r=Math.abs(d);c&&r>0.01;r-=3.5)c.dispatchEvent(new WheelEvent('wheel',{deltaY:Math.sign(d)*Math.min(r,3.5),ctrlKey:true,clientX:e.clientX,clientY:e.clientY,bubbles:true,cancelable:true}))},{passive:false,capture:true})})()";

    /// <summary>For the checks: WebKit draws no frames for a page nobody sees (and slows its timers more and more), and maps wait for them.</summary>
    const string FramesScript = "(()=>{const c=new MessageChannel(),q=new Map();let n=0;c.port1.onmessage=e=>{const f=q.get(e.data);q.delete(e.data);f?.(performance.now())};window.requestAnimationFrame=f=>{q.set(++n,f);c.port2.postMessage(n);return n};window.cancelAnimationFrame=i=>q.delete(i)})()";

    WebPane MakeMap()
    {
        if (_map is { } have) return have; var p = _map = new WebPane(WebPane.Kind.Private); p.LikeWebView2(); p.AddScript(PinchScript); p.AddScript(MoreScript, atEnd: true); if (MacApp.Headless) p.AddScript(FramesScript); _mapCell.Children.Insert(0, p); static bool Own(string u) => u.StartsWith(MapsApp.Pages, StringComparison.OrdinalIgnoreCase) || u.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
        p.Going += g => { if (Own(g.Url) || g.NewWindow) return; g.Cancel = true; if (g.Clicked) { var u = g.Url; Dispatcher.UIThread.Post(() => OpenOutside(u)); } }; p.NewWindow = (u, clicked) => { if (clicked) Dispatcher.UIThread.Post(() => OpenOutside(u)); return false; };
        p.Message += (json, site, _) => { if (_map == p && p.Url.StartsWith(MapsApp.Pages, StringComparison.OrdinalIgnoreCase)) OnMap(json); }; p.Failed += (_, words, _) => { if (_map == p) Say("sf:exclamationmark.triangle", "The map couldn't load", Plain(words), ("Try again", Retry)); }; p.Gone += () => { if (_map == p) Say("sf:exclamationmark.triangle", "The map stopped", "macOS closed the page.", ("Reload", Retry)); }; p.Shortcut = Do; return p;
    }
    void DropMap() { if (_map is not { } m) return; _map = null; _osmReady = false; _mapCell.Children.Remove(m); m.Close(); }

    /// <summary>Opens the OpenStreetMap map where Google's map was (or where it was last).</summary>
    void OpenOsm(bool auto = false, (double Lat, double Lon, double Zoom)? at = null)
    {
        if (!_started) return; _autoOffline = auto; double lat = D.OsmLat, lon = D.OsmLon, zoom = D.OsmZoom; if (at is { } p) (lat, lon, zoom) = p; else if (!_osm && MapsUrls.ParseView(_wanted ?? Source) is { } v) (lat, lon, zoom) = (v.Latitude, v.Longitude, Math.Max(1, v.Zoom - 1)); else if (_osmView is { } o) (lat, lon, zoom) = (o.Lat, o.Lon, o.Zoom);
        if (at is null && !MapsApp.UseLiveTiles && MapsApp.Offline.Snapshot().Areas.Where(x => x.Tiles > 0).ToList() is { Count: > 0 } areas && !areas.Any(x => x.Bounds.Contains(lat, lon))) (lat, lon, zoom) = (areas[0].Bounds.CenterLat, areas[0].Bounds.CenterLon, 12); // only downloaded areas draw: start in one
        if (MapsUrls.IsMapsUrl(Source)) D.LastUrl = Source; if (!_osm && !auto) SetSearchText(""); _osm = true; _osmReady = false; DropGoogle(); FillHint(); UpdateStar(); _streetButton!.IsVisible = false; Fit(); var pane = MakeMap(); Hush(); var c = Skin.Luma(Skin.Accent) < 0.2 ? Skin.ArctoliteBlue : Skin.Accent; // (black pins would drown in a dark map)
        pane.Go($"{MapsApp.Pages}map.html?theme={(MapDark ? "dark" : "light")}&lat={MapsUrls.Coord(lat)}&lon={MapsUrls.Coord(lon)}&z={zoom.ToString("0.##", CultureInfo.InvariantCulture)}&accent=%23{c.R:X2}{c.G:X2}{c.B:X2}");
    }
    /// <summary>Back to Google Maps, at the same spot unless <paramref name="url"/> says where.</summary>
    void LeaveOsm(string? url = null)
    {
        if (!_osm) return; SaveOsmView(); url ??= _osmView is { } v ? MapsUrls.At(v.Lat, v.Lon, v.Zoom + 1) : D.LastUrl ?? MapsUrls.Home; _osm = _autoOffline = false; _looking?.Cancel(); _routing?.Cancel(); HideSide(); DropMap(); _osmView = null; FillHint(); _streetButton!.IsVisible = true; Fit(); Say("sf:map", "Opening the map…", null); Navigate(url);
    }
    internal void SetEngine(MapEngine e) { if (e == MapEngine.Google && _osm && !Online) { Toast("Google Maps needs the internet"); return; } D.Engine = e; MapsApp.Save(); if (e == MapEngine.Google) LeaveOsm(); else if (!_osm) OpenOsm(); }
    void SaveOsmView() { if (_osmView is { } v) (D.OsmLat, D.OsmLon, D.OsmZoom) = (v.Lat, v.Lon, v.Zoom); }
    void Post(object message) { if (_osm) _map?.Post(JsonSerializer.Serialize(message)); }
    void OsmGo(double lat, double lon, double? zoom = null) => Post(new { cmd = "view", lat, lon, zoom });

    void OnMap(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject m) return; double N(string k) => m[k]!.GetValue<double>(); string? S(string k) => m[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
            switch (S("type"))
            {
                case "ready": _osmReady = true; SendMore(); SendPins(); SendAreas(); SendNearby(); if (_fitWhenReady is { } f) { _fitWhenReady = null; Post(new { cmd = "fit", bounds = f }); } if (_roundWhenReady is { } r) { _roundWhenReady = null; Post(new { cmd = "round", bounds = r, left = _side.IsVisible ? _side.Width + 50 : 60 }); } if (_autoOffline) Toast(MapsApp.Offline.HasAreas ? "You're offline: showing your downloaded maps" : "You're offline"); break;
                case "moved": { var b = m["bounds"]!.AsArray(); double lat = N("lat"), lon = N("lon"), zoom = N("zoom"); if (MapsUrls.ValidLatLng(lat, lon)) _osmView = (lat, lon, zoom, new GeoBounds(b[0]!.GetValue<double>(), b[1]!.GetValue<double>(), b[2]!.GetValue<double>(), b[3]!.GetValue<double>())); break; }
                case "pin": if (_measure is null && Lib.Places.FirstOrDefault(p => p.Id == S("id")) is { } place) _ = ShowPlace(place); break;
                case "poi": if (_measure is null && _nearby.FirstOrDefault(p => p.Id == S("id")) is { } poi) _ = ShowPoi(poi); break;
                case "press": if (_measure is null && MapsUrls.ValidLatLng(N("lat"), N("lon"))) _ = PressMenu(N("lat"), N("lon")); break;
                case "error": Log.Info("Map page: " + S("message")); break; default: OnMore(S("type"), m, N, S); break;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException or FormatException or ArgumentOutOfRangeException) { Log.Info("Map message: " + e.Message); }
    }
    /// <summary>A right click or a held finger on the map (and the star): save the spot, look around it, or see it on Google Maps.</summary>
    async Task PressMenu(double lat, double lon)
    {
        if (Sheets.IsOpen) return; EndSearch(); var where = MapsUrls.Coord(Math.Round(lat, 5)) + ", " + MapsUrls.Coord(Math.Round(lon, 5));
        switch (await Sheets.Pick("This spot", [(Glyph.Star, "Save this place"), (Glyph.Search, "What's nearby"), ("sf:arrow.triangle.turn.up.right.diamond", "Directions to here"), ("sf:globe", "Open in Google Maps"), (Glyph.Copy, "Copy coordinates"), (Glyph.Info, "What's here?"), ("sf:ruler", "Measure from here"), .. _sideKind == "route" ? new[] { ("sf:plus.circle", "Add to the route") } : []], where))
        {
            case 0: if (await Sheets.Prompt("Save this place", "Name", "") is { } name) { var p = Lib.Save(name, null, lat, lon); Saved(); Toast($"Saved “{p.Name}”", "Details", () => _ = ShowPlace(p)); } break;
            case 1: await ShowNearby(lat, lon); break; case 2: await Directions(MapsUrls.LatLng(lat, lon)); break; case 3: if (Online) LeaveOsm(MapsUrls.Pin(lat, lon)); else Toast("Google Maps needs the internet"); break; case 4: Copy(where, "Coordinates copied"); break; case 5: await WhatsHere(lat, lon); break; case 6: StartMeasure((lat, lon)); break; case 7: if (_drawn is { } d && d.Trip.Stops.Count < MostStops) { var t = d.Trip; var l = t.Stops.ToList(); l.Insert(l.Count - 1, MapsUrls.LatLng(Math.Round(lat, 5), Math.Round(lon, 5))); await DrawRoute(new() { Stops = l, Mode = t.Mode, When = t.When, At = t.At, Tolls = t.Tolls, Motorways = t.Motorways, Ferries = t.Ferries }); } break;
        }
    }

    // ───────── pins and outlines ─────────
    static object Dot(double lat, double lon, object props) => new { type = "Feature", geometry = new { type = "Point", coordinates = new[] { lon, lat } }, properties = props }; static object Features(IReadOnlyList<object> f) => new { type = "FeatureCollection", features = f };
    static object Box(GeoBounds b, object props) => new { type = "Feature", geometry = new { type = "Polygon", coordinates = new[] { new[] { new[] { b.West, b.South }, new[] { b.East, b.South }, new[] { b.East, b.North }, new[] { b.West, b.North }, new[] { b.West, b.South } } } }, properties = props };
    void SendPins() => Post(new { cmd = "pins", data = Features(Lib.Places.Where(p => p.HasPoint).Select(p => Dot(p.Latitude!.Value, p.Longitude!.Value, new { id = p.Id, name = p.Name })).ToList()) });
    void SendAreas() { if (_osmReady) Post(new { cmd = "areas", data = Features(MapsApp.Offline.Snapshot().Areas.Select(a => Box(a.Bounds, new { id = a.Id, name = a.Name })).ToList()) }); }
    void ShowPick(GeoBounds? b) => Post(new { cmd = "pick", data = Features(b is { } x ? [Box(x, new { })] : []) });
    /// <summary>The OpenStreetMap map (opened if needed), fitted around some points.</summary>
    void FitTo(double w, double s, double e, double n, double edge) { double[] box = [w - edge, s - edge, e + edge, n + edge]; if (_osm && _osmReady) Post(new { cmd = "fit", bounds = box }); else { _fitWhenReady = box; if (!_osm) OpenOsm(at: ((s + n) / 2, (w + e) / 2, 13)); } }
}
