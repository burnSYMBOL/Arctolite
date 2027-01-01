namespace Arctolite.UI.Apps.Maps;

/// <summary>Places of a kind around a spot, from OpenStreetMap (Overpass), with "open now" worked out from their hours. Results are pins on the OpenStreetMap map.</summary>
public sealed partial class MapsWindow
{
    List<NearbyPlace> _nearby = new(); static IBrush OpenInk => Skin.IsDark ? OpenDark : OpenLight; static readonly SolidColorBrush OpenDark = new(Color.FromRgb(0x4C, 0xC9, 0x7A)), OpenLight = new(Color.FromRgb(0x1E, 0x7E, 0x42));
    static string KindIcon(string key) => "sf:" + key switch { "food" => "fork.knife", "coffee" => "cup.and.saucer", "groceries" => "cart", "fuel" => "fuelpump", "charging" => "bolt.car", "pharmacy" => "cross.case", "atm" => "banknote", "bars" => "wineglass", "hotels" => "bed.double", "parking" => "parkingsign", "toilets" => "toilet", "hospital" => "cross", _ => "mappin" };
    static (OpenState State, string Text, IBrush Ink) Hours(NearbyPlace p) { var now = DateTime.Now; var h = p.Hours; var s = h?.State(now) ?? OpenState.Unknown; return (s, h?.Describe(now) ?? (p.HoursText is { } t ? "Hours: " + Plain(t) : ""), s == OpenState.Open ? OpenInk : s == OpenState.Closed ? Skin.Danger : Skin.SubText); }

    async Task ShowNearby(double? lat = null, double? lon = null)
    {
        if (Sheets.IsOpen) return; EndSearch(); if (lat is null || lon is null) { if (_osm && _osmView is { } v) (lat, lon) = (v.Lat, v.Lon); else if (MapsUrls.ParseView(Source) is { } g) (lat, lon) = (g.Latitude, g.Longitude); else if (await Locate() is { } h) (lat, lon) = (h.Lat, h.Lon); else { Toast("Move the map to where you want to look first"); return; } }
        if (!Online) { Toast("Nearby search needs the internet"); return; } var kind = NearbySearch.Category(D.NearbyCategory) ?? NearbySearch.Categories[0]; bool open = D.NearbyOpenNow; int radius = 1500, gen = 0; List<NearbyPlace> all = new(); Action? then = null; using var stop = new CancellationTokenSource();
        await Sheets.Show<bool?>(done =>
        {
            void After(Action a) { then = a; done(true); } var s = new StackPanel(); var kinds = new WrapPanel(); var said = Note(""); said.Margin = new Thickness(4, 6, 4, 8); var rows = new StackPanel(); var wider = new GlassButton(null, $"Look further ({Dist(5000)})") { MinHeight = 44 }; wider.HorizontalAlignment = HorizontalAlignment.Left; wider.IsVisible = false; var only = new GlassButton("sf:clock", "Open now") { MinHeight = 40, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 8, 8) }; var show = new GlassButton("sf:map", "Show on map");
            void Fill()
            {
                rows.Children.Clear(); var l = open ? NearbySearch.OpenNow(all, DateTime.Now).ToList() : all; said.Text = all.Count == 0 ? $"Nothing found within {Dist(radius)}." : l.Count == 0 ? "None of them is open now (or their hours aren't known)." : $"{Places(l.Count)} within {Dist(radius)}"; show.IsEnabled = l.Count > 0; show.Opacity = l.Count > 0 ? 1 : 0.45; wider.IsVisible = radius < 5000 && all.Count < 8;
                foreach (var p in l) { var (st, text, ink) = Hours(p); rows.Children.Add(PlaceRow(st == OpenState.Open ? "sf:checkmark.circle" : st == OpenState.Closed ? "sf:moon.zzz" : KindIcon(kind.Key), p.Name, string.Join(" · ", new[] { Dist(p.DistanceM), p.Kind, text }.Where(x => x.Length > 0)), () => After(() => _ = ShowPoi(p)), mark: st == OpenState.Unknown ? null : ink)); }
            }
            async Task Load()
            {
                int my = ++gen; rows.Children.Clear(); wider.IsVisible = false; show.IsEnabled = false; show.Opacity = 0.45; said.Text = $"Looking for {kind.Name.ToLowerInvariant()}…";
                try { var f = await MapsApp.Nearby.SearchAsync(kind, lat!.Value, lon!.Value, radius, stop.Token, MacApp.Headless ? (_, _) => Task.CompletedTask : null); if (my != gen) return; all = f; Fill(); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { } catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException) { if (my == gen) said.Text = Online ? "Couldn't search: " + (e is OperationCanceledException ? "OpenStreetMap's search server didn't answer." : e.Message) : "Nearby search needs the internet."; }
            }
            var buttons = new List<(NearbyCategory, GlassButton)>(); void Mark() { foreach (var (c, b) in buttons) b.SetAccent(c == kind); only.SetAccent(open); } foreach (var c in NearbySearch.Categories) { var b = new GlassButton(KindIcon(c.Key), c.Name) { MinHeight = 40, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 8, 8) }; b.Click += () => { kind = c; radius = 1500; Mark(); _ = Load(); }; buttons.Add((c, b)); kinds.Children.Add(b); } only.Click += () => { open = !open; Mark(); Fill(); }; kinds.Children.Add(only); Mark();
            s.Children.Add(kinds); s.Children.Add(said); s.Children.Add(rows); s.Children.Add(wider); wider.Click += () => { radius = 5000; _ = Load(); }; show.Click += () => After(() => Pin(open ? NearbySearch.OpenNow(all, DateTime.Now).ToList() : all)); _ = Load(); return Frame("Nearby", "From OpenStreetMap. Hours are as volunteers mapped them; check before you go.", s, show, Button(null, "Done", () => done(null), true));
        }, 680);
        stop.Cancel(); D.NearbyCategory = kind.Key; D.NearbyOpenNow = open; MapsApp.Save(); then?.Invoke();
    }
    void SendNearby() => Post(new { cmd = "pois", data = Features(_nearby.Select(p => Dot(p.Latitude, p.Longitude, new { id = p.Id, name = Plain(p.Name), open = Hours(p).State switch { OpenState.Open => "open", OpenState.Closed => "closed", _ => "unknown" } })).ToList()) });
    /// <summary>These as pins on the OpenStreetMap map.</summary>
    void Pin(List<NearbyPlace> l) { if (l.Count == 0) return; _nearby = l; if (_osmReady) SendNearby(); FitTo(l.Min(p => p.Longitude), l.Min(p => p.Latitude), l.Max(p => p.Longitude), l.Max(p => p.Latitude), 0.001); }

    async Task ShowPoi(NearbyPlace p)
    {
        if (Sheets.IsOpen) return; Action? then = null;
        await Sheets.Show<bool?>(done =>
        {
            void After(Action a) { then = a; done(true); } var s = new StackPanel(); var (_, text, ink) = Hours(p); s.Children.Add(Ui.Text(text.Length > 0 ? text : "No opening hours known", 16, ink, FontWeight.SemiBold, wrap: true)); void Line(string label, string? v) { if (string.IsNullOrWhiteSpace(v)) return; s.Children.Add(Caption(label)); var t = Ui.Text(v, 14.5, wrap: true); t.Margin = new Thickness(2, 0); s.Children.Add(t); }
            if (p.HoursText is { } h) Line("Opening hours", string.Join('\n', h.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(14).Select(x => Plain(x)))); Line("Address", Plain(p.Address)); Line("Phone", Plain(p.Phone, 60)); if (p.Website is { } site) Line("Website", Plain(Uri.TryCreate(site, UriKind.Absolute, out var u) ? u.IdnHost : ""));
            var acts = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) }; void Act(string icon, string name, Action a, bool accent = false) { var b = Button(icon, name, () => After(a), accent); b.Margin = new Thickness(0, 0, 8, 8); acts.Children.Add(b); }
            Act("sf:map", "Show on map", () => { if (!_nearby.Contains(p)) _nearby = [p]; if (_osmReady) { SendNearby(); OsmGo(p.Latitude, p.Longitude, 17); } else Pin(_nearby.Contains(p) && _nearby.Count > 1 ? _nearby : [p]); }, true); Act("sf:arrow.triangle.turn.up.right.diamond", "Directions", () => _ = Directions(MapsUrls.LatLng(p.Latitude, p.Longitude)));
            Act(Glyph.Star, "Save", () => { var n = Lib.Save(Plain(p.Name), null, p.Latitude, p.Longitude); if (n.Notes.Length == 0) n.Notes = string.Join("\n", new[] { p.Address, p.HoursText is null ? null : "Hours: " + p.HoursText, p.Phone, p.Website }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Plain(x, 500))); Saved(); Toast($"Saved “{n.Name}”", "Details", () => _ = ShowPlace(n)); });
            if (p.Website is { } web) Act("sf:globe", "Website", () => OpenOutside(web)); if (p.Phone is { } tel) Act(Glyph.Copy, "Copy phone", () => Copy(Plain(tel, 60), "Phone number copied")); Act("sf:link", "Copy link", () => Copy(PlaceLinks.GoogleMaps(p.Latitude, p.Longitude), "Google Maps link copied")); s.Children.Add(acts); s.Children.Add(Ui.Text("Data © OpenStreetMap contributors (ODbL)", 12, Skin.SubText)); return Frame(Plain(p.Name), string.Join(" · ", new[] { Plain(p.Kind), Dist(p.DistanceM) + " away" }.Where(x => x.Length > 0)), s, Button(null, "Done", () => done(null)));
        }, 600);
        then?.Invoke();
    }
}
