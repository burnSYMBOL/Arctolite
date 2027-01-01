using System.Globalization;
using System.Text;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Maps;

/// <summary>When a trip is: now, leaving at a time, or being there by one.</summary>
public enum TripTime { Now = 0, LeaveAt = 1, ArriveBy = 2 }
/// <summary>A trip as asked for: the places in order, how to travel, what to keep off. Kept as a recent trip.</summary>
public sealed class Trip
{
    public List<string> Stops { get; set; } = new(); public TravelMode Mode { get; set; } public TripTime When { get; set; } public DateTime? At { get; set; } public bool Tolls { get; set; } public bool Motorways { get; set; } public bool Ferries { get; set; }
    public string Words => string.Join(" → ", Stops.Select(s => MapsArgument.IsMyLocation(s) ? MapsArgument.MyLocation : s)); public bool Same(Trip o) => Mode == o.Mode && Stops.SequenceEqual(o.Stops, StringComparer.CurrentCultureIgnoreCase);
}

/// <summary>Directions: the sheet with stops, their order, times and what to avoid; on Google Maps, or drawn on the OpenStreetMap map.</summary>
public sealed partial class MapsWindow
{
    const int MostStops = 11; // (Google's links take nine between start and end)

    async Task Directions(string? to, Trip? was = null)
    {
        if (Sheets.IsOpen) return; EndSearch(); var here = MapsUrls.Describe(Source); if (to is null && was is null) to = _osm ? _sideKind == "place" && _found is [{ } f] ? f.Name : "" : here.IsDirections ? "" : here.Query ?? "";
        var mode = was?.Mode ?? D.Mode; var when = was?.When ?? TripTime.Now; var at = was?.At is { } w && w > DateTime.Now ? w : DateTime.Now.AddMinutes(65 - DateTime.Now.Minute % 5); at = at.AddSeconds(-at.Second); bool tolls = was?.Tolls ?? D.AvoidTolls, motorways = was?.Motorways ?? D.AvoidMotorways, ferries = was?.Ferries ?? D.AvoidFerries, ours = _osm;
        var r = await Sheets.Show<Trip>(done =>
        {
            var s = new StackPanel(); var rows = new StackPanel(); var options = new StackPanel(); s.Children.Add(rows); var stops = (was?.Stops ?? [MapsArgument.MyLocation, Plain(to)]).ToList(); var boxes = new List<GlassTextBox>(); int last = Math.Max(0, stops.FindIndex(x => x.Length == 0)); if (stops[last].Length > 0) last = stops.Count - 1; var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; bool filling = false;
            GlassButton Small(string icon, string name, Action act, bool on = true) { var b = new GlassButton(icon, null) { Width = 44, Height = 46, Margin = new Thickness(6, 0, 0, 0), ToolTip = name, IsEnabled = on, Opacity = on ? 1 : 0.35 }; AutomationProperties.SetName(b, name); b.Click += act; return b; }
            string Name(int i) => i == 0 ? "From" : i == stops.Count - 1 ? "To" : "Stop " + i;
            void Rows(int focus = -1)
            {
                rows.Children.Clear(); boxes.Clear(); for (int n = 0; n < stops.Count; n++)
                {
                    int i = n; var b = new GlassTextBox(i == 0 ? "From" : i == stops.Count - 1 ? "To: a place or an address" : "Stop on the way", stops[i], 16); AutomationProperties.SetName(b.Box, Name(i)); b.Box.MinHeight = 46; boxes.Add(b); b.Box.GotFocus += (_, _) => { if (last == i) return; last = i; Chips(); }; b.Box.TextChanged += (_, _) => { if (filling || i >= stops.Count) return; stops[i] = b.Text; if (b.Box.IsFocused) Chips(); };
                    b.Box.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; int empty = stops.FindIndex(x => x.Trim().Length == 0); if (i < stops.Count - 1 && empty > 0) boxes[empty].Box.Focus(); else Go(); }; var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; void Right(GlassButton x) { DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); }
                    if (stops.Count == 2) { if (i == 0) Right(Small("sf:location", "Start from my location", () => { stops[0] = MapsArgument.MyLocation; Rows(); })); else Right(Small("sf:arrow.up.arrow.down", "Swap start and destination", () => { stops.Reverse(); Rows(); })); }
                    else { Right(Small(Glyph.Close, "Remove " + Name(i).ToLowerInvariant(), () => { stops.RemoveAt(i); last = Math.Min(last, stops.Count - 1); Rows(); })); Right(Small("sf:chevron.down", "Move " + Name(i).ToLowerInvariant() + " down", () => { (stops[i], stops[i + 1]) = (stops[i + 1], stops[i]); Rows(); }, i < stops.Count - 1)); Right(Small("sf:chevron.up", "Move " + Name(i).ToLowerInvariant() + " up", () => { (stops[i], stops[i - 1]) = (stops[i - 1], stops[i]); Rows(); }, i > 0)); }
                    d.Children.Add(b); rows.Children.Add(d);
                }
                var more = new WrapPanel(); void Tool(string icon, string text, Action a, bool on = true) { var b = Button(icon, text, a); b.MinHeight = 40; b.IsEnabled = on; b.Opacity = on ? 1 : 0.45; b.Margin = new Thickness(0, 0, 8, 8); more.Children.Add(b); } Tool(Glyph.Add, "Add a stop", () => { stops.Insert(stops.Count - 1, ""); last = stops.Count - 2; Rows(last); }, stops.Count < MostStops); if (stops.Count > 2) Tool("sf:arrow.up.arrow.down", "Reverse", () => { stops.Reverse(); Rows(); }); if (stops.Count > 2 && !MapsArgument.IsMyLocation(stops[0])) Tool("sf:location", "Start from my location", () => { stops[0] = MapsArgument.MyLocation; Rows(); }); rows.Children.Add(more); Chips(); if (focus >= 0) Dispatcher.UIThread.Post(() => { if (focus < boxes.Count) boxes[focus].Box.Focus(); });
            }
            // Home, Work and saved places fill the box last used; what's typed there chooses among them, recent searches and the map's own names
            int turn = 0; void Chips()
            {
                int my = ++turn; chips.Children.Clear(); var typed = last < stops.Count ? stops[last].Trim() : ""; if (MapsArgument.IsMyLocation(typed) || Lib.Places.Any(p => p.RouteText == typed || p.Name == typed)) typed = ""; var taken = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase); void Chip(string icon, string text, string fill) { if (!taken.Add(text) || chips.Children.Count >= 12) return; var c = new GlassButton(icon, Short(Plain(text))) { Height = 40, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 8, 8) }; c.Click += () => { if (last >= boxes.Count) return; filling = true; stops[last] = boxes[last].Text = fill; filling = false; Chips(); }; chips.Children.Add(c); }
                if (typed.Length == 0) foreach (var p in Lib.Places.OrderBy(p => p.Kind == PlaceKind.Place ? 1 : 0).Take(12)) Chip(p.Kind == PlaceKind.Home ? Glyph.Home : p.Kind == PlaceKind.Work ? "sf:briefcase" : Glyph.StarFill, p.Name, p.RouteText); else foreach (var x in Lib.Suggest(typed, 8)) if (x.Place is { } p) Chip(Glyph.StarFill, p.Name, p.RouteText); else Chip("sf:clock.arrow.circlepath", x.Text, x.Text);
                if (typed.Length >= 2 && ours) _ = Names(); async Task Names() { await Task.Delay(130); if (my != turn) return; var l = await Local(typed, Middle, 6, default); if (my != turn) return; foreach (var p in l) { var full = p.Name + (p.Detail.Split(" · ") is [_, var town, ..] ? ", " + town : ""); _known[full] = (p.Lat, p.Lon); Chip(IconOf(p), full, full); } }
            }
            s.Children.Add(chips); s.Children.Add(Segment("", [(TravelMode.Drive, "Drive"), (TravelMode.Walk, "Walk"), (TravelMode.Transit, "Transit"), (TravelMode.Bike, "Bike")], () => mode, v => { mode = v; Options(); }));
            s.Children.Add(options); void Options()
            {
                options.Children.Clear(); var time = new WrapPanel(); options.Children.Add(Segment("When", [(TripTime.Now, "Leave now"), (TripTime.LeaveAt, "Leave at"), (TripTime.ArriveBy, "Arrive by")], () => when, v => { when = v; Options(); })); if (when != TripTime.Now)
                {
                    time.Margin = new Thickness(0, 10, 0, 0); var c = CultureInfo.CurrentCulture; var day = Button("sf:calendar", at.Date == DateTime.Today ? "Today" : at.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : at.ToString("ddd d MMM", c), async () => { if (await TimeKit.PickDate(Sheets, at, "Day") is { } x) { at = x.Date + at.TimeOfDay; Options(); } }); day.Margin = new Thickness(0, 0, 8, 0); AutomationProperties.SetName(day, "Day"); time.Children.Add(day); var hour = Button("sf:clock", at.ToString("t", c), async () => { if (await TimeKit.PickTime(Sheets, at.TimeOfDay) is { } x) { at = at.Date + x; Options(); } }); AutomationProperties.SetName(hour, "Time"); time.Children.Add(hour); options.Children.Add(time);
                }
                options.Children.Add(Caption("Avoid")); var avoid = new WrapPanel(); void Keep(string text, bool on, Action<bool> set) { var b = Button(on ? Glyph.Check : null, text, () => { set(!on); Options(); }); b.MinHeight = 40; b.SetAccent(on); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.Margin = new Thickness(0, 0, 8, 0); avoid.Children.Add(b); } if (mode == TravelMode.Drive) { Keep("Tolls", tolls, v => tolls = v); Keep("Motorways", motorways, v => motorways = v); } Keep("Ferries", ferries, v => ferries = v); if (mode != TravelMode.Transit) options.Children.Add(avoid); else options.Children.RemoveAt(options.Children.Count - 1);
                if (mode != TravelMode.Transit) options.Children.Add(Segment("Show the way on", [(false, "Google Maps"), (true, "OpenStreetMap map")], () => ours, v => { ours = v; Options(); })); var n = Note(mode == TravelMode.Transit ? "Buses and trains come from Google Maps." : ours ? "Drawn here with the turns listed, from a free route service. It doesn't know today's traffic." : when != TripTime.Now && mode != TravelMode.Drive ? "Google plans times for driving and transit only." : "Google knows the traffic, closures and tolls."); n.FontSize = 12.5; n.Margin = new Thickness(2, 10, 2, 0); options.Children.Add(n);
            }
            Options(); if (was is null && D.Trips.Count > 0) { s.Children.Add(Caption("Recent trips")); foreach (var t in D.Trips.Take(4)) s.Children.Add(PlaceRow("sf:clock.arrow.circlepath", t.Words, t.Mode.ToString(), () => done(new() { Stops = [.. t.Stops], Mode = t.Mode, Tolls = tolls, Motorways = motorways, Ferries = ferries, When = when, At = when == TripTime.Now ? null : at }))); }
            void Go() { var l = stops.Select((x, i) => i == 0 && MapsArgument.IsMyLocation(x) ? MapsArgument.MyLocation : Plain(x, 1000)).ToList(); if (l[^1].Length == 0) { boxes[^1].Box.Focus(); return; } for (int i = l.Count - 2; i > 0; i--) if (l[i].Length == 0) l.RemoveAt(i); done(new() { Stops = l, Mode = mode, When = when, At = when == TripTime.Now ? null : at, Tolls = tolls, Motorways = motorways, Ferries = ferries }); }
            Rows(); s.Loaded += (_, _) => { if (stops[^1].Length == 0) boxes[^1].Box.Focus(); }; return Frame("Directions", null, s, Button(null, "Cancel", () => done(null)), Button("sf:arrow.triangle.turn.up.right.diamond", "Go", Go, true));
        }, 620);
        if (r is null) return; D.Mode = r.Mode; (D.AvoidTolls, D.AvoidMotorways, D.AvoidFerries) = (r.Tolls, r.Motorways, r.Ferries); if (!MapsArgument.IsMyLocation(r.Stops[^1])) Lib.AddRecent(r.Stops[^1]); D.Trips.RemoveAll(t => t.Same(r)); D.Trips.Insert(0, new() { Stops = r.Stops, Mode = r.Mode }); if (D.Trips.Count > 10) D.Trips.RemoveRange(10, D.Trips.Count - 10); Saved();
        if (ours && r.Mode != TravelMode.Transit) await DrawRoute(r); else await OnGoogle(r);
    }

    // ───────── on Google Maps ─────────
    async Task OnGoogle(Trip t)
    {
        var l = t.Stops.Select(x => _known.TryGetValue(x, out var k) ? MapsUrls.LatLng(k.Lat, k.Lon) : x).ToList(); if (l.Any(MapsArgument.IsMyLocation)) { var h = await Locate(quiet: true); for (int i = 0; i < l.Count; i++) if (MapsArgument.IsMyLocation(l[i])) l[i] = h is { } p ? MapsUrls.LatLng(p.Lat, p.Lon) : ""; if (h is null) Toast("Your location isn't known here, so Google Maps asks where to start"); }
        var url = GoogleTrip(l, t); if (url.Length > 2048) { Toast("These addresses are too long for one Google Maps link. Take a stop out, or use shorter names."); return; } SetSearchText(t.Stops[^1]); Navigate(url);
    }
    /// <summary>
    /// Google's own link for a trip. Stops and what to avoid are in its documented form ("api=1"); a time isn't, so then it's the
    /// form Google's page itself uses (4m…: 1b avoid motorways, 2b tolls, 3b ferries, 6e 0 leave or 1 arrive, 7e2 8j the local time, 3e how).
    /// </summary>
    internal static string GoogleTrip(IReadOnlyList<string> stops, Trip t)
    {
        static string E(string s) => Uri.EscapeDataString(s); bool timed = t.When != TripTime.Now && t.At is not null && t.Mode is TravelMode.Drive or TravelMode.Transit && t.When != TripTime.Now;
        if (timed)
        {
            var o = new List<string>(); if (t.Mode == TravelMode.Drive) { if (t.Motorways) o.Add("!1b1"); if (t.Tolls) o.Add("!2b1"); if (t.Ferries) o.Add("!3b1"); } long local = (long)(DateTime.SpecifyKind(t.At!.Value, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds; o.Add($"!6e{(t.When == TripTime.ArriveBy ? 1 : 0)}"); o.Add("!7e2"); o.Add("!8j" + local.ToString(CultureInfo.InvariantCulture)); int inner = o.Count + 2;
            return $"{MapsUrls.Home}/dir/{string.Join('/', stops.Select(E))}/data=!4m{inner + 1}!4m{inner}!2m{o.Count}{string.Concat(o)}!3e{(t.Mode == TravelMode.Transit ? 3 : 0)}";
        }
        var b = new StringBuilder(MapsUrls.Directions(stops[0].Length > 0 ? stops[0] : null, stops[^1], t.Mode)); if (stops.Count > 2) b.Append("&waypoints=").Append(E(string.Join('|', stops.Skip(1).Take(stops.Count - 2).Select(s => s.Replace('|', ' '))))); var avoid = new List<string>(); if (t.Mode == TravelMode.Drive && t.Motorways) avoid.Add("highways"); if (t.Mode == TravelMode.Drive && t.Tolls) avoid.Add("tolls"); if (t.Mode != TravelMode.Transit && t.Ferries) avoid.Add("ferries"); if (avoid.Count > 0) b.Append("&avoid=").Append(E(string.Join(',', avoid))); return b.ToString();
    }

    // ───────── on the OpenStreetMap map ─────────
    sealed record Drawn(Trip Trip, List<(string Name, double Lat, double Lon)> Stops, List<RouteFound> Ways, bool AvoidIgnored) { public int Chosen { get; set; } }
    Drawn? _drawn; CancellationTokenSource? _routing;
    async Task<bool> MayRoute() { if (D.OsmRoutes) return true; if (!await Sheets.Confirm("Draw routes on this map?", "The start, the stops and the destination of each route go to routing.openstreetmap.de, a free service by the German OpenStreetMap association FOSSGIS. It keeps them in its server log. You can turn this off in Settings.", "Turn on", cancel: "Not now")) return false; D.OsmRoutes = true; MapsApp.Save(); return true; }
    /// <summary>Where a place in the sheet is: my location, coordinates, a saved place, a name in the map's data, else OpenStreetMap's search.</summary>
    async Task<(string Name, double Lat, double Lon)?> Whereis(string text, CancellationToken ct)
    {
        if (MapsArgument.IsMyLocation(text)) return await Locate() is { } h ? (MapsArgument.MyLocation, h.Lat, h.Lon) : null; if (MapsUrls.TryParseLatLng(text, out var la, out var lo)) return (text, la, lo); if (_known.TryGetValue(text, out var k)) return (text, k.Lat, k.Lon); if (Lib.Places.FirstOrDefault(p => p.HasPoint && (p.RouteText.Equals(text, StringComparison.CurrentCultureIgnoreCase) || p.Name.Equals(text, StringComparison.CurrentCultureIgnoreCase))) is { } s) return (s.Name, s.Latitude!.Value, s.Longitude!.Value);
        var l = await Local(text, Middle, 5, ct); var f = TilePlaces.Fold(text); if (l.FirstOrDefault(p => TilePlaces.Fold(p.Name) == f) is { } exact) return (exact.Name, exact.Lat, exact.Lon); if (!await MaySearch()) { Toast($"“{Short(Plain(text))}” isn't in the map data on this Mac. Turn on online search to find it, or pick the way on Google Maps."); return null; }
        var o = await OsmServices.Search(text, _osmView?.Bounds, ct); if (o.Count == 0) { Toast($"“{Short(Plain(text))}” wasn't found. Try it with the town."); return null; } return (o[0].Name + (o[0].Detail.Split(" · ") is [_, var rest] ? ", " + rest.Split(", ")[0] : ""), o[0].Lat, o[0].Lon);
    }
    async Task DrawRoute(Trip t)
    {
        if (!Online) { Toast("Finding a way needs the internet. The map and your places work without."); return; } if (!await MayRoute()) return; if (!_osm) OpenOsm(); _routing?.Cancel(); var stop = _routing = new(); Toast("Finding the way…");
        try
        {
            var pts = new List<(string Name, double Lat, double Lon)>(); foreach (var x in t.Stops) { if (await Whereis(x, stop.Token) is not { } p) return; pts.Add(p); } if (stop.IsCancellationRequested || _closed) return; var avoid = new List<string>(); if (t.Mode == TravelMode.Drive && t.Motorways) avoid.Add("motorway"); if (t.Mode == TravelMode.Drive && t.Tolls) avoid.Add("toll"); if (t.Ferries) avoid.Add("ferry");
            var (ways, ignored) = await OsmServices.Route([.. pts.Select(p => (p.Lat, p.Lon))], t.Mode, avoid, Miles, stop.Token); if (stop.IsCancellationRequested || _closed || !_osm) return; Toasts.Hide(); _drawn = new(t, pts, ways, ignored); FillRoute(true);
        }
        catch (OperationCanceledException) { } catch (HttpRequestException e) { if (!stop.IsCancellationRequested && !_closed) Toast("No route: " + Plain(e.Message), "Google Maps", () => _ = OnGoogle(t)); }
    }
    void ChooseWay(int i) { if (_drawn is not { } d || i < 0 || i >= d.Ways.Count || _sideKind != "route") return; d.Chosen = i; FillRoute(false); }
    static string TimeWords(Trip t, double seconds) { var c = CultureInfo.CurrentCulture; string At(DateTime d) => d.Date == DateTime.Today ? d.ToString("t", c) : d.ToString("ddd t", c); return t.When == TripTime.ArriveBy && t.At is { } by ? $"Leave by {At(by.AddSeconds(-seconds))} to be there at {At(by)}" : $"Arrives {At((t.When == TripTime.LeaveAt && t.At is { } a ? a : DateTime.Now).AddSeconds(seconds))}"; }
    void FillRoute(bool fit, bool all = false)
    {
        if (_drawn is not { } d) return; var s = new StackPanel(); var way = d.Ways[d.Chosen]; for (int n = 0; n < d.Ways.Count; n++) { int i = n; var w = d.Ways[i]; var row = (DockPanel)Row(i == d.Chosen ? "sf:checkmark.circle.fill" : "sf:circle", $"{Lasts(w.Seconds)} · {Dist(w.Metres)}", (w.Via.Length > 0 ? "via " + w.Via + " · " : "") + TimeWords(d.Trip, w.Seconds), () => { if (i != d.Chosen) ChooseWay(i); }, i == d.Chosen ? Skin.Text : null); AutomationProperties.SetItemStatus(row.Children[^1], i == d.Chosen ? "Selected" : ""); s.Children.Add(row); }
        if (d.AvoidIgnored) s.Children.Add(Note("This service couldn't keep off what you chose to avoid. Google Maps can.")); s.Children.Add(Caption("Turns")); int most = all ? way.Steps.Count : 60; foreach (var x in way.Steps.Take(most)) s.Children.Add(Row(x.Icon, x.Text, x.Metres > 0 ? Dist(x.Metres) : "", () => OsmGo(x.Lat, x.Lon, 16.5))); if (way.Steps.Count > most) s.Children.Add(Button(null, $"Show all {way.Steps.Count} turns", () => FillRoute(false, true)));
        s.Children.Add(Credit("Times are without traffic. Routes by OSRM on FOSSGIS' servers, data © OpenStreetMap contributors (ODbL).")); s.Children.Add(FixLink()); var more = Button(Glyph.More, "More", () => { }); more.Click += () => ShowMenu([new("sf:square.and.arrow.up", "Share…", ShareRoute), new("sf:printer", "Print…", () => _ = Print(), Hint: "⌘P"), new(Glyph.Upload, "Export GPX…", ExportRoute), new("sf:arrow.up.arrow.down", "The way back", () => _ = DrawRoute(new() { Stops = [.. d.Trip.Stops.AsEnumerable().Reverse()], Mode = d.Trip.Mode, Tolls = d.Trip.Tolls, Motorways = d.Trip.Motorways, Ferries = d.Trip.Ferries })), new("sf:globe", "Show on Google Maps", () => _ = OnGoogle(d.Trip))], more);
        ShowSide("route", string.Join(" → ", d.Stops.Select(p => Short(Plain(p.Name)))), d.Trip.Mode switch { TravelMode.Walk => "On foot", TravelMode.Bike => "By bike", _ => "By car" }, s, () => FillRoute(false, all), Button(Glyph.Edit, "Change", () => _ = Directions(null, d.Trip)), more);
        _found = [.. d.Stops.Select(p => new FoundPlace(p.Name, "", p.Lat, p.Lon))]; Lay("track", []); Lay("alts", [.. d.Ways.Select((w, i) => (w, i)).Where(x => x.i != d.Chosen).Select(x => LineOf(x.w.Line, new { id = x.i.ToString() }))]); Lay("way", [LineOf(way.Line, new { })]); Lay("found", [.. d.Stops.Select((p, i) => Dot(p.Lat, p.Lon, new { id = i.ToString(), mark = ((char)('A' + i)).ToString(), name = Plain(p.Name, 40) }))]); if (fit) Round(way.Line.Select(p => (p[1], p[0])));
    }
    string RouteText() { var d = _drawn!; var w = d.Ways[d.Chosen]; var b = new StringBuilder(); b.AppendLine(string.Join(" → ", d.Stops.Select(p => p.Name))); b.AppendLine($"{Lasts(w.Seconds)} · {Dist(w.Metres)}").AppendLine(); int n = 1; foreach (var s in w.Steps) b.AppendLine($"{n++}. {s.Text}" + (s.Metres > 0 ? $" ({Dist(s.Metres)})" : "")); return b.ToString().TrimEnd(); }
    void ShareRoute() { if (_drawn is not { } d) return; var url = GoogleTrip([.. d.Stops.Select(p => MapsUrls.LatLng(p.Lat, p.Lon))], new() { Mode = d.Trip.Mode }); var text = RouteText(); if (!ShareMenu.Address(this, url, text)) Copy(text + "\n\n" + url, "The route is copied"); }
    void ExportRoute() { if (_drawn is not { } d) return; var w = d.Ways[d.Chosen]; var name = string.Join(" to ", new[] { d.Stops[0].Name, d.Stops[^1].Name }); _ = SaveGpx(name, d.Stops.Select(p => new SavedPlace { Name = p.Name, Latitude = p.Lat, Longitude = p.Lon }), [new Track(name, [.. w.Line.Select(p => new TrackPoint(p[1], p[0], null, null))])]); }
}
