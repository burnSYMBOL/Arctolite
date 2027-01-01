using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arctolite.UI.Apps.Maps;

/// <summary>One turn of a way.</summary>
public sealed record RouteStep(string Text, string Icon, double Metres, double Lat, double Lon);
/// <summary>A way from place to place: its line, how far and how long, and the turns.</summary>
public sealed record RouteFound(double Metres, double Seconds, List<double[]> Line, List<RouteStep> Steps, string Via);

/// <summary>
/// The two free OpenStreetMap services Maps can ask, each only after the person said yes: Nominatim (addresses; one request a
/// second at most, never while typing, answers kept) and OSRM on FOSSGIS' servers (routes). Both ask for an honest name in the
/// request, credit, and a way to turn them off or point elsewhere without a new version: that's in Settings.
/// </summary>
public static class OsmServices
{
    public const string SearchHome = "https://nominatim.openstreetmap.org", RouteHome = "https://routing.openstreetmap.de/routed-{mode}";
    public const string FixTheMap = "https://www.openstreetmap.org/fixthemap";
    static string Server(string own, string usual) => Good(own) ? own.Trim().TrimEnd('/') : usual;
    /// <summary>Another server: https, or this Mac itself.</summary>
    public static bool Good(string? s) => Uri.TryCreate(s?.Trim().Replace("{mode}", "car"), UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback) && u.UserInfo.Length == 0;

    /// <summary>One request at a time to a service, a second apart, for the whole app.</summary>
    sealed class Turn { readonly SemaphoreSlim _one = new(1, 1); DateTime _last; public async Task<T> Take<T>(Func<Task<T>> f, CancellationToken ct) { await _one.WaitAsync(ct); try { var wait = _last.AddMilliseconds(1100) - DateTime.UtcNow; if (wait > TimeSpan.Zero) await Task.Delay(wait, ct); _last = DateTime.UtcNow; return await f(); } finally { _last = DateTime.UtcNow; _one.Release(); } } }
    static readonly Turn _search = new(), _route = new(); static readonly Dictionary<string, (DateTime At, string Text)> _kept = new();
    internal static void Forget() { lock (_kept) _kept.Clear(); }

    static async Task<string> Ask(Turn turn, string url, string who, CancellationToken ct)
    {
        lock (_kept) if (_kept.TryGetValue(url, out var k) && DateTime.UtcNow - k.At < TimeSpan.FromHours(24)) return k.Text;
        return await turn.Take(async () =>
        {
            using var q = new HttpRequestMessage(HttpMethod.Get, url); q.Headers.AcceptLanguage.ParseAdd(CultureInfo.CurrentUICulture.Name is { Length: > 1 } l ? l + ", en;q=0.5" : "en"); using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(20)); string text;
            try { using var r = await MapsApp.Http.SendAsync(q, limit.Token); text = await r.Content.ReadAsStringAsync(limit.Token); if (r.StatusCode is (HttpStatusCode)429 or HttpStatusCode.ServiceUnavailable) throw new HttpRequestException(who + " is busy. Try again in a minute."); if (r.StatusCode is HttpStatusCode.Forbidden) throw new HttpRequestException(who + " doesn't answer this app at the moment."); if (r.StatusCode != HttpStatusCode.BadRequest) r.EnsureSuccessStatusCode(); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException(who + " didn't answer."); }
            lock (_kept) { _kept[url] = (DateTime.UtcNow, text); if (_kept.Count > 200) foreach (var o in _kept.OrderBy(x => x.Value.At).Take(40).Select(x => x.Key).ToList()) _kept.Remove(o); } return text;
        }, ct);
    }

    // ───────── addresses ─────────
    static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) && s.Trim().Length > 0 ? s.Trim() : null; static double N(JsonNode? n) => n is JsonValue v ? v.TryGetValue(out double d) ? d : v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN : double.NaN;
    /// <summary>Looks a name or an address up, once per press of Return. What's sent: the words and the part of the map on screen.</summary>
    public static async Task<List<FoundPlace>> Search(string text, GeoBounds? view, CancellationToken ct)
    {
        var url = Server(MapsApp.Data.SearchServer, SearchHome) + "/search?format=jsonv2&limit=12&q=" + Uri.EscapeDataString(text.Trim()); if (view is { IsValid: true } b) url += "&viewbox=" + string.Join(',', new[] { b.West, b.North, b.East, b.South }.Select(v => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture)));
        var l = new List<FoundPlace>(); if (Parse(await Ask(_search, url, "OpenStreetMap's search", ct)) is not JsonArray a) return l; foreach (var x in a) if (x is JsonObject o && Place(o) is { } p) l.Add(p); return l;
    }
    /// <summary>The address of one spot.</summary>
    public static async Task<FoundPlace?> At(double lat, double lon, CancellationToken ct) => Parse(await Ask(_search, FormattableString.Invariant($"{Server(MapsApp.Data.SearchServer, SearchHome)}/reverse?format=jsonv2&zoom=18&lat={Math.Round(lat, 5)}&lon={Math.Round(lon, 5)}"), "OpenStreetMap's search", ct)) is JsonObject o ? Place(o) is { } p ? p with { Lat = lat, Lon = lon } : null : null;
    static JsonNode? Parse(string s) { try { return JsonNode.Parse(s); } catch (JsonException) { throw new HttpRequestException("The answer couldn't be read."); } }
    static FoundPlace? Place(JsonObject o)
    {
        double lat = N(o["lat"]), lon = N(o["lon"]); if (!MapsUrls.ValidLatLng(lat, lon) || S(o["display_name"]) is not { } full) return null; var parts = full.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); var name = S(o["name"]); int skip = 0;
        if (name is null) { name = parts.Length > 1 && parts[0].Length < 7 && char.IsAsciiDigit(parts[0][0]) ? parts[1] + " " + parts[0] : parts[0]; skip = name.StartsWith(parts[0], StringComparison.Ordinal) ? 1 : 2; } else if (parts[0] == name) skip = 1;
        var kind = TilePlaces.KindOf(S(o["addresstype"]) is { } t && t is not ("place" or "building" or "road" or "amenity" or "shop" or "tourism" or "leisure") ? t : S(o["type"]) is { } y && y is not ("yes" or "house" or "residential") ? y : S(o["addresstype"]) is "road" ? "street" : "address"); return new(name, kind + (parts.Length > skip ? " · " + string.Join(", ", parts[skip..]) : ""), lat, lon, full);
    }

    // ───────── routes ─────────
    static string Way(TravelMode m) => m switch { TravelMode.Walk => "foot", TravelMode.Bike => "bike", _ => "car" };
    /// <summary>The ways through these points in this order. <paramref name="avoid"/>: motorway, toll, ferry; where the server can't, it says so (second value).</summary>
    public static async Task<(List<RouteFound> Ways, bool AvoidIgnored)> Route(IReadOnlyList<(double Lat, double Lon)> points, TravelMode mode, IReadOnlyList<string> avoid, bool miles, CancellationToken ct)
    {
        var url = Server(MapsApp.Data.RouteServer, RouteHome).Replace("{mode}", Way(mode)) + "/route/v1/driving/" + string.Join(';', points.Select(p => MapsUrls.Coord(Math.Round(p.Lon, 6)) + "," + MapsUrls.Coord(Math.Round(p.Lat, 6)))) + "?overview=full&geometries=geojson&steps=true" + (points.Count == 2 ? "&alternatives=2" : ""); bool ignored = false; const string who = "The route service";
        var o = Parse(await Ask(_route, url + (avoid.Count > 0 ? "&exclude=" + string.Join(',', avoid) : ""), who, ct)) as JsonObject; if (avoid.Count > 0 && S(o?["code"]) is "InvalidValue" or "InvalidQuery" or "InvalidOptions") { ignored = true; o = Parse(await Ask(_route, url, who, ct)) as JsonObject; }
        if (S(o?["code"]) is not "Ok") throw new HttpRequestException(S(o?["code"]) switch { "NoRoute" => "There's no way between these places" + (mode == TravelMode.Drive ? " by car." : mode == TravelMode.Walk ? " on foot." : " by bike."), "NoSegment" => "One of these places has no road or path nearby.", "TooBig" => "That's too many places for the route service.", _ => "The route service didn't find a way." });
        var ways = new List<RouteFound>(); foreach (var r in o!["routes"] as JsonArray ?? []) { if (r is not JsonObject w || Line(w["geometry"]) is not { Count: > 1 } line) continue; var steps = new List<RouteStep>(); var legs = (w["legs"] as JsonArray)?.OfType<JsonObject>().ToList() ?? []; var via = new List<string>(); for (int i = 0; i < legs.Count; i++) { if (S(legs[i]["summary"]) is { } s) via.Add(s); foreach (var st in (legs[i]["steps"] as JsonArray)?.OfType<JsonObject>() ?? []) if (Step(st, i, legs.Count) is { } one) steps.Add(one); } ways.Add(new(N(w["distance"]), N(w["duration"]), line, steps, string.Join(", ", via.Take(2)))); }
        return ways.Count > 0 ? (ways, ignored) : throw new HttpRequestException("The route service didn't find a way.");
    }
    static List<double[]>? Line(JsonNode? g) => ((g as JsonObject)?["coordinates"] as JsonArray)?.OfType<JsonArray>().Where(a => a.Count >= 2).Select(a => new[] { N(a[0]), N(a[1]) }).Where(p => MapsUrls.ValidLatLng(p[1], p[0])).ToList();
    static RouteStep? Step(JsonObject s, int leg, int legs)
    {
        if (s["maneuver"] is not JsonObject m || m["location"] is not JsonArray { Count: >= 2 } at) return null; string type = S(m["type"]) ?? "", mod = S(m["modifier"]) ?? ""; var name = S(s["name"]); var no = S(s["ref"]); var road = name is not null && no is not null && !name.Contains(no) ? $"{name} ({no})" : name ?? no; var to = S(s["destinations"]); string on = road is null ? "" : " onto " + road, along = road is null ? "" : " on " + road; if (road is null && to is not null) on = along = " towards " + to;
        string turn = mod switch { "uturn" => "Make a U-turn", "sharp right" => "Turn sharp right", "right" => "Turn right", "slight right" => "Bear right", "sharp left" => "Turn sharp left", "left" => "Turn left", "slight left" => "Bear left", _ => "Continue" }, side = mod.Contains("left") ? "left" : mod.Contains("right") ? "right" : "";
        string nth(double n) => (int)n switch { 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", 5 => "fifth", var k => k + "th" }; var exit = N(m["exit"]);
        var text = type switch
        {
            "depart" => (road is null ? "Start" : "Start on " + road), "arrive" => leg == legs - 1 ? "You've arrived" + (side.Length > 0 ? ", on the " + side : "") : $"Stop {leg + 1}" + (side.Length > 0 ? ", on the " + side : ""), "merge" => "Merge" + (side.Length > 0 ? " " + side : "") + on, "on ramp" => "Take the slip road" + (side.Length > 0 ? " on the " + side : "") + on, "off ramp" => "Take the exit" + (side.Length > 0 ? " on the " + side : "") + on,
            "fork" => "Keep " + (side.Length > 0 ? side : "straight on") + on, "end of road" => (side.Length > 0 ? "At the end of the road turn " + side : turn) + on, "roundabout" or "rotary" => "At the roundabout " + (double.IsNaN(exit) ? "continue" : $"take the {nth(exit)} exit") + on, "roundabout turn" => "At the roundabout " + char.ToLowerInvariant(turn[0]) + turn[1..] + on, "exit roundabout" or "exit rotary" => "Leave the roundabout" + on, "new name" => "Continue" + along, "notification" => "Continue" + along, _ => turn == "Continue" ? "Continue" + along : turn + on
        };
        if (S(s["mode"]) == "ferry" && type != "arrive") text = "Take the ferry" + (road is null ? "" : " " + road);
        var icon = type switch { "depart" => "sf:location.north.line", "arrive" => leg == legs - 1 ? "sf:flag.checkered" : "sf:mappin", "roundabout" or "rotary" or "roundabout turn" or "exit roundabout" or "exit rotary" => "sf:arrow.triangle.2.circlepath", _ when S(s["mode"]) == "ferry" => "sf:ferry", _ => mod switch { "uturn" => "sf:arrow.uturn.down", "slight right" => "sf:arrow.up.right", "slight left" => "sf:arrow.up.left", _ when side == "right" => "sf:arrow.turn.up.right", _ when side == "left" => "sf:arrow.turn.up.left", _ => "sf:arrow.up" } };
        return new(text, icon, N(s["distance"]) is var d && double.IsFinite(d) ? d : 0, N(at[1]), N(at[0]));
    }
}
