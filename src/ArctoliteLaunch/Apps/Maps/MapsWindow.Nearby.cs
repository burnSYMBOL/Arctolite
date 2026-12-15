using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Maps;
using Arctolite.Services;
using Arctolite.UI.Apps.News;

namespace Arctolite.UI.Apps.Maps;

/// <summary>
/// Nearby search: places of a kind around the map's centre from OpenStreetMap (Overpass API), with "open now" worked
/// out from their opening_hours by <see cref="OpeningHours"/>. Results are pins on the OpenStreetMap map.
/// </summary>
public sealed partial class MapsWindow
{
    static readonly NearbySearch Nearby = new(MapsApp.Http);
    List<NearbyPlace> _nearby = new();
    static readonly SolidColorBrush OpenBrush = new(Color.FromRgb(0x2E, 0x9D, 0x57)), ClosedBrush = new(Color.FromRgb(0xD0, 0x45, 0x35));

    /// <summary>Where "nearby" is: the given spot, the map's centre, or (when there's no map yet) the PC's location.</summary>
    async Task<(double Lat, double Lon)?> NearbyCentre()
    {
        if (_osm && _osmView is { } v) return (v.Lat, v.Lon);
        if (!_osm && MapsUrls.ParseView(Source) is { } g) return (g.Latitude, g.Longitude);
        return await Locate() is { } here ? (here.lat, here.lng) : null;
    }

    async Task ShowNearby(double? lat = null, double? lon = null)
    {
        EndSearch();
        if (lat is null || lon is null)
        {
            if (await NearbyCentre() is not { } c) { Toast("Move the map to where you want to look first"); return; }
            (lat, lon) = (c.Lat, c.Lon);
        }
        double la = lat.Value, lo = lon.Value;
        MapsApp.Reload();
        var category = NearbySearch.Category(D.NearbyCategory) ?? NearbySearch.Categories[0];
        bool openNow = D.NearbyOpenNow;
        int radius = 1500;
        NearbyPlace? chosen = null;
        bool showAll = false;
        using var cts = new CancellationTokenSource();

        await Sheet<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Nearby", "Places from OpenStreetMap around " + (_osm ? "the map's centre" : "this spot") + ". Opening hours are as mapped by volunteers; check before you go."));
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var openChip = new GlassButton("", "Open now") { Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(0, 0, 8, 8) };
            var status = Ui.Text("", 14, Theme.SubText, wrap: true);
            status.Margin = new Thickness(4, 4, 4, 8);
            var rows = new StackPanel();
            var wider = new GlassButton(null, "Look further (5 km)") { Height = 48, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            List<NearbyPlace> all = new();
            int gen = 0;

            void Fill()
            {
                rows.Children.Clear();
                var now = DateTime.Now;
                var shown = openNow ? NearbySearch.OpenNow(all, now).ToList() : all;
                if (all.Count > 0)
                    status.Text = shown.Count == 0 ? "None of them is open now (or their hours aren't mapped)." : $"{shown.Count} place{(shown.Count == 1 ? "" : "s")} within {NearbySearch.Distance(radius)}";
                foreach (var p in shown)
                {
                    var hours = p.Hours;
                    var state = hours?.State(now) ?? OpenState.Unknown;
                    var detail = string.Join(" · ", new[] { NearbySearch.Distance(p.DistanceM), p.Kind, hours?.Describe(now) ?? (p.HoursText is null ? null : "Hours: " + p.HoursText) }.Where(s => !string.IsNullOrEmpty(s)));
                    var row = PlaceRow(state == OpenState.Open ? "" : state == OpenState.Closed ? "" : category.Glyph, p.Name, detail,
                        () => { chosen = p; done(true); }, Theme.Text, state == OpenState.Open ? OpenBrush : state == OpenState.Closed ? ClosedBrush : Theme.SubText, Theme.GlassFill);
                    rows.Children.Add(row);
                }
                wider.Visibility = radius < 5000 && all.Count < 8 && all.Count >= 0 && status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            async Task Load()
            {
                int my = ++gen;
                rows.Children.Clear();
                wider.Visibility = Visibility.Collapsed;
                status.Text = $"Looking for {category.Name.ToLowerInvariant()} nearby…";
                try
                {
                    var found = await Nearby.SearchAsync(category, la, lo, radius, cts.Token);
                    if (my != gen) return;
                    all = found;
                    _nearby = found;
                    if (found.Count == 0) status.Text = $"Nothing found within {NearbySearch.Distance(radius)}.";
                    Fill();
                    if (found.Count == 0) wider.Visibility = radius < 5000 ? Visibility.Visible : Visibility.Collapsed;
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (my != gen) return;
                    Log.Info("Maps nearby: " + ex.Message);
                    status.Text = Online ? "Couldn't search: " + ex.Message : "Nearby search needs the internet.";
                }
            }

            var catButtons = new List<(NearbyCategory, GlassButton)>();
            foreach (var c in NearbySearch.Categories)
            {
                var b = new GlassButton(c.Glyph, c.Name) { Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () =>
                {
                    category = c;
                    foreach (var (cc, bb) in catButtons) bb.SetAccent(cc == category);
                    _ = Load();
                };
                catButtons.Add((c, b));
                chips.Children.Add(b);
            }
            foreach (var (cc, bb) in catButtons) bb.SetAccent(cc == category);
            openChip.SetAccent(openNow);
            openChip.Click += () => { openNow = !openNow; openChip.SetAccent(openNow); Fill(); };
            AutomationProperties.SetName(openChip, "Only places open now");
            chips.Children.Add(openChip);
            wider.Click += () => { radius = 5000; _ = Load(); };

            root.Children.Add(chips);
            root.Children.Add(status);
            var scroll = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            var inner = new StackPanel();
            inner.Children.Add(rows);
            inner.Children.Add(wider);
            scroll.Content = inner;
            root.Children.Add(scroll);
            var map = new GlassButton("", "Show on map");
            map.Click += () => { showAll = true; done(true); };
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(map, close));
            _ = Load();
            return root;
        }, 700);
        cts.Cancel();

        MapsApp.Reload();
        D.NearbyCategory = category.Key;
        D.NearbyOpenNow = openNow;
        MapsApp.Save();
        if (showAll && _nearby.Count > 0)
        {
            var list = openNow ? NearbySearch.OpenNow(_nearby, DateTime.Now).ToList() : _nearby;
            if (list.Count == 0) list = _nearby;
            _nearby = list;
            FitNearby(list);
        }
        else if (chosen is not null) await ShowPoi(chosen);
    }

    void SendNearbyPins()
    {
        var now = DateTime.Now;
        var features = _nearby.Select(p => Point(p.Latitude, p.Longitude, new
        {
            id = p.Id,
            name = p.Name,
            open = (p.Hours?.State(now) ?? OpenState.Unknown) switch { OpenState.Open => "open", OpenState.Closed => "closed", _ => "unknown" },
        })).ToList();
        PostMap(new { cmd = "pois", data = new { type = "FeatureCollection", features } });
    }

    /// <summary>The results as pins on the OpenStreetMap map (opened if needed), fitted around them.</summary>
    void FitNearby(IReadOnlyCollection<NearbyPlace> places)
    {
        if (places.Count == 0) return;
        var box = new[] { places.Min(p => p.Longitude) - 0.001, places.Min(p => p.Latitude) - 0.001, places.Max(p => p.Longitude) + 0.001, places.Max(p => p.Latitude) + 0.001 };
        if (!_osm)
        {
            OpenOsm(at: ((box[1] + box[3]) / 2, (box[0] + box[2]) / 2, 14));
            _fitWhenReady = box;
        }
        else
        {
            SendNearbyPins();
            PostMap(new { cmd = "fit", bounds = box });
        }
    }

    async Task ShowPoi(NearbyPlace p)
    {
        string? action = null;
        var now = DateTime.Now;
        await Sheet<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(p.Name, string.Join(" · ", new[] { p.Kind, NearbySearch.Distance(p.DistanceM) + " away" }.Where(s => s.Length > 0))));
            var hours = p.Hours;
            var state = hours?.State(now) ?? OpenState.Unknown;
            var stateText = Ui.Text(hours?.Describe(now) ?? (p.HoursText is null ? "No opening hours mapped" : "Hours: " + p.HoursText), 18,
                state == OpenState.Open ? OpenBrush : state == OpenState.Closed ? ClosedBrush : Theme.SubText, FontWeights.SemiBold, wrap: true);
            root.Children.Add(stateText);
            void Line(string label, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                root.Children.Add(Label(label));
                var t = Ui.Text(value, 15, Theme.Text, wrap: true);
                t.Margin = new Thickness(2, 0, 2, 0);
                root.Children.Add(t);
            }
            if (hours is not null || p.HoursText is not null) Line("OPENING HOURS", p.HoursText!.Replace(";", ";\n").Replace("\n ", "\n"));
            Line("ADDRESS", p.Address);
            Line("PHONE", p.Phone);

            var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            void Act(string glyph, string label, string key, bool accent = false)
            {
                var b = new GlassButton(glyph, label, accent: accent) { Height = 52, Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () => { action = key; done(true); };
                actions.Children.Add(b);
            }
            Act("", "Show on map", "map", accent: true);
            Act("", "Directions", "directions");
            Act(Glyph.Star, "Save", "save");
            if (p.Website is not null) Act(Glyph.Globe, "Website", "web");
            if (p.Phone is not null) Act(Glyph.Copy, "Copy phone", "phone");
            Act(Glyph.Copy, "Copy link", "link");
            root.Children.Add(actions);
            var src = Ui.Text("Data © OpenStreetMap contributors (ODbL)", 12, Theme.SubText);
            src.Margin = new Thickness(2, 8, 0, 0);
            root.Children.Add(src);
            var close = new GlassButton(null, "Done");
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(close));
            return new ScrollViewer { Content = root, MaxHeight = 720, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 620);

        switch (action)
        {
            case "map":
                if (!_nearby.Contains(p)) _nearby = new() { p };
                if (_osm) { SendNearbyPins(); OsmGo(p.Latitude, p.Longitude, 17); }
                else FitNearby(new[] { p });
                break;
            case "directions": await Directions(MapsUrls.LatLng(p.Latitude, p.Longitude)); break;
            case "save":
                MapsApp.Reload();
                var saved = Lib.Save(p.Name, null, p.Latitude, p.Longitude);
                if (saved.Notes.Length == 0)
                    saved.Notes = string.Join("\n", new[] { p.Address, p.HoursText is null ? null : "Hours: " + p.HoursText, p.Phone, p.Website }.Where(s => s is not null));
                MapsApp.Save();
                Toast($"Saved “{saved.Name}”", "Details", () => _ = ShowPlace(saved));
                break;
            case "web": WebLinks.Open(p.Website!); break;
            case "phone": Copy(p.Phone!, "Phone number copied"); break;
            case "link": Copy(PlaceLinks.GoogleMaps(p.Latitude, p.Longitude), "Google Maps link copied"); break;
        }
    }
}
