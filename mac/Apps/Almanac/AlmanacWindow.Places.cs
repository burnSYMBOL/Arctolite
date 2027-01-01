using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>The places: a menu to switch between the kept ones, and a sheet that finds a new one in the built-in list, by typed coordinates or on the internet.</summary>
public sealed partial class AlmanacWindow
{
    void PlaceMenu()
    {
        var kept = AlmanacApp.Kept(); if (kept.Count == 0) { ChoosePlace(); return; }
        var items = kept.Select(p => new MenuItemSpec(_place is { } n && p.Same(n.Point.Latitude, n.Point.Longitude) ? Glyph.Check : "", p.Name, () => UsePlace(p))).ToList();
        items.Add(new MenuItemSpec("", "-", null)); items.Add(new MenuItemSpec(Glyph.Add, "Add a place…", ChoosePlace)); items.Add(new MenuItemSpec("sf:list.bullet", "Edit places…", () => _ = EditPlaces()));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().FirstOrDefault(), "Places");
    }

    void UsePlace(SavedPlace p) { AlmanacApp.SetPlace(p.Name, p.Latitude, p.Longitude, p.Zone); Reload(); }

    async void ChoosePlace()
    {
        var picked = await Sheets.Show<SavedPlace>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(AlmanacApp.Kept().Count > 0 ? "Add a place" : "Your place", "Big cities, states and capitals are found without the internet. You can type coordinates too: 39.10, -84.51"));
            var box = new GlassTextBox("Town, state or coordinates", "", 17); s.Children.Add(box);
            var status = Ui.Text("", 14, Skin.SubText, wrap: true); status.Margin = new Thickness(4, 8, 0, 4); s.Children.Add(status);
            var results = new StackPanel(); s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            int search = 0;
            void Add(string name, string detail, double lat, double lon, string? zone)
            {
                var b = new GlassButton("", detail.Length > 0 ? $"{name}, {detail}" : name) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                b.Click += () => done(new SavedPlace { Name = name, Latitude = lat, Longitude = lon, Zone = zone }); results.Children.Add(b);
            }
            void Find()
            {
                search++; var text = box.Text.Trim(); results.Children.Clear(); status.Text = ""; if (text.Length < 2) return;
                if (PlaceList.Parse(text) is { } at) { Typed(at); return; }
                if (text.Count(char.IsAsciiDigit) > 2 && !text.Any(char.IsLetter)) { status.Text = "That doesn’t look like coordinates yet. First the latitude (−90 to 90), then the longitude (−180 to 180): 39.10, -84.51"; return; }
                var had = PlaceList.Search(text); foreach (var p in had) Add(p.Name, p.Detail, p.Lat, p.Lon, p.Zone);
                if (had.Count == 0) status.Text = "Not in the built-in list.";
                var more = new GlassButton("sf:globe", "Search the internet for “" + (text.Length > 30 ? text[..30] + "…" : text) + "”") { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true }; AutomationProperties.SetName(more, "Search the internet"); more.Click += Online; results.Children.Add(more);
            }
            void Typed(GeoPoint at)
            {
                status.Text = PlaceList.Label(at.Latitude, at.Longitude); var zones = PlaceList.ZonesNear(at.Latitude, at.Longitude); string? zone = zones.FirstOrDefault().Zone;
                var name = new GlassTextBox("A name for it", zones.FirstOrDefault() is { Km: < 60 } z ? "Near " + z.Town : "My place", 15) { Margin = new Thickness(0, 4, 0, 8) }; results.Children.Add(name);
                var opts = zones.Select(x => x.Town + " time").Append("This Mac’s time").ToList(); var chips = new ChoiceChips(opts, 0); chips.SelectionChanged += i => zone = i < zones.Count ? zones[i].Zone : null; results.Children.Add(Ui.Text("Show times in", 13, Skin.SubText)); results.Children.Add(chips);
                var use = new GlassButton(Glyph.Check, "Use this point", accent: true) { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; use.Click += () => done(new SavedPlace { Name = name.Text.Trim() is { Length: > 0 } n ? n : "My place", Latitude = at.Latitude, Longitude = at.Longitude, Zone = zone }); results.Children.Add(use);
            }
            async void Online()
            {
                int mine = ++search; var text = box.Text.Trim(); if (text.Length < 2) return; results.Children.Clear(); status.Text = "Searching…";
                try
                {
                    var found = await WeatherService.SearchCity(text); if (mine != search) return;
                    status.Text = found.Count == 0 ? "No places found. Check the spelling, or type coordinates." : ""; foreach (var p in found) Add(p.Name, p.Detail, p.Lat, p.Lon, p.Zone ?? PlaceList.ZonesNear(p.Lat, p.Lon).FirstOrDefault().Zone);
                }
                catch (Exception ex) { if (mine == search) status.Text = "Couldn’t search: " + ex.Message + " The built-in list and coordinates work without the internet."; }
            }
            box.Box.TextChanged += (_, _) => Find();
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (PlaceList.Parse(box.Text) is null) Online(); } };
            var here = new GlassButton("sf:location", "Find Me from My Connection");
            here.Click += async () =>
            {
                int mine = ++search; results.Children.Clear(); status.Text = "Looking up the town your connection is in…";
                try { var (name, lat, lon) = await WeatherService.CurrentLocationAsync(); if (mine == search) done(new SavedPlace { Name = name.Length > 0 ? name : "My Location", Latitude = lat, Longitude = lon }); }
                catch (Exception ex) { if (mine == search) status.Text = ex.Message; }
            };
            var cancel = new GlassButton(null, "Cancel"); cancel.Click += () => done(null); s.Children.Add(SheetHost.Buttons(here, cancel)); box.Loaded += (_, _) => box.Box.Focus(); return s;
        }, 560);
        if (picked is not null) UsePlace(picked);
    }

    /// <summary>Names, order and removal of the kept places.</summary>
    Task EditPlaces() => Sheets.Show<object>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Places", "The chosen place decides rise and set times, eclipses and the star map.")); var list = new StackPanel(); s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        void Fill()
        {
            list.Children.Clear(); var kept = AlmanacApp.Kept(); if (kept.Count == 0) { list.Children.Add(Ui.Text("No places kept.", 15, Skin.SubText)); return; }
            foreach (var p in kept.ToList())
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 10) };
                var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Ui.Text(p.Name, 16)); t.Children.Add(Ui.Text(PlaceList.Label(p.Latitude, p.Longitude) + " · " + (p.Zone?.Replace('_', ' ') ?? "this Mac’s time"), 12, Skin.SubText)); g.Children.Add(t);
                var name = new GlassButton(Glyph.Edit, null) { Width = 40, Height = 40, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(name, "Rename " + p.Name); name.Click += async () => { if (await Sheets.Prompt("Rename place", "Name", p.Name) is { } n && n.Trim().Length > 0) { bool chosen = S.Latitude is { } la && S.Longitude is { } lo && p.Same(la, lo); p.Name = n.Trim(); if (chosen) S.PlaceName = p.Name; AlmanacApp.Save(); Fill(); } }; Grid.SetColumn(name, 1); g.Children.Add(name);
                var gone = new GlassButton(Glyph.Delete, null) { Width = 40, Height = 40, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(gone, "Remove " + p.Name); gone.Click += () => { AlmanacApp.RemovePlace(p); Fill(); }; Grid.SetColumn(gone, 2); g.Children.Add(gone); list.Children.Add(g);
            }
        }
        Fill(); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(ok)); return s;
    }, 560).ContinueWith(_ => Reload(), TaskScheduler.FromCurrentSynchronizationContext());
}
