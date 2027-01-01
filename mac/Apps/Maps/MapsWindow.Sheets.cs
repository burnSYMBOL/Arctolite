namespace Arctolite.UI.Apps.Maps;

/// <summary>Sheets and their parts, saved places, layers.</summary>
public sealed partial class MapsWindow
{
    /// <summary>A sheet's frame: title on top, buttons at the bottom, the rest scrolls when the window is small.</summary>
    static Control Frame(string title, string? sub, Control body, params GlassButton[] buttons) { var d = new DockPanel(); var h = SheetHost.Header(title, sub); DockPanel.SetDock(h, Dock.Top); d.Children.Add(h); var b = SheetHost.Buttons(buttons); foreach (var x in buttons) x.MinHeight = 40; DockPanel.SetDock(b, Dock.Bottom); d.Children.Add(b); body.Margin = new Thickness(10, 4, 14, 4); d.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(-10, -4, -14, -4) }); /* (room for the glow around chosen buttons) */ return d; }
    static GlassButton Button(string? icon, string text, Action act, bool accent = false) { var b = new GlassButton(icon, text, accent: accent) { MinHeight = 44 }; b.Click += act; return b; }
    static TextBlock Caption(string text) { var t = Ui.Text(text, 13, Skin.SubText, FontWeight.SemiBold); t.Margin = new Thickness(2, 14, 0, 8); return t; }
    static TextBlock Note(string text) { var t = Ui.Text(text, 14, Skin.SubText, wrap: true); t.Margin = new Thickness(4, 0, 4, 8); return t; }
    /// <summary>A titled row of equal buttons; the chosen one is filled.</summary>
    static Control Segment<T>(string title, (T Value, string Label)[] options, Func<T> get, Action<T> set)
    {
        var s = new StackPanel(); if (title.Length > 0) s.Children.Add(Caption(title)); var g = new Avalonia.Controls.Primitives.UniformGrid { Columns = options.Length, Margin = new Thickness(-3, 0) }; var all = new List<(T, GlassButton)>(); void Mark() { foreach (var (v, b) in all) { bool on = EqualityComparer<T>.Default.Equals(v, get()); b.SetAccent(on); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); } }
        foreach (var (v, label) in options) { var b = new GlassButton(null, label) { Height = 46, Margin = new Thickness(3, 0), Padding = new Thickness(4, 0), HorizontalAlignment = HorizontalAlignment.Stretch }; b.Click += () => { set(v); Mark(); }; all.Add((v, b)); g.Children.Add(b); } Mark(); s.Children.Add(g); return s;
    }

    static string Short(string s) => s.Length > 26 ? s[..25] + "…" : s;

    // ───────── saved places ─────────
    async Task ShowSaved()
    {
        if (Sheets.IsOpen) return; EndSearch(); Action? then = null;
        await Sheets.Show<bool?>(done =>
        {
            var l = new StackPanel(); var rows = new StackPanel(); string filter = ""; bool all = false; void After(Action a) { then = a; done(true); }
            void Fill()
            {
                l.Children.Clear();
                foreach (var kind in new[] { PlaceKind.Home, PlaceKind.Work })
                {
                    var p = kind == PlaceKind.Home ? Lib.Home : Lib.Work; string icon = kind == PlaceKind.Home ? Glyph.Home : "sf:briefcase", name = kind.ToString(); if (p is null) { l.Children.Add(PlaceRow(icon, "Set " + name, "Choose an address", async () => { if (await SetSpecial(kind)) Fill(); })); continue; }
                    l.Children.Add(PlaceRow(icon, name, p.Query.Trim().Length > 0 ? p.Query : p.Detail, () => After(() => GoSaved(p)), async () => { switch (await Sheets.Pick(name, [("sf:arrow.triangle.turn.up.right.diamond", "Directions"), (Glyph.Edit, "Change address"), (Glyph.Delete, "Remove")], p.Query)) { case 0: After(() => _ = Directions(p.RouteText)); break; case 1: if (await SetSpecial(kind)) Fill(); break; case 2: Forget(p); Fill(); break; } }));
                }
                Control Head(string text, params GlassButton[] b) { var d = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; foreach (var x in b) { x.MinHeight = 40; x.Margin = new Thickness(8, 0, 0, 6); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); } d.Children.Add(Caption(text)); return d; }
                l.Children.Add(Head("Lists", Button(Glyph.Download, "Import", () => After(() => _ = Import())), Button(Glyph.Add, "New list", async () => { if (await Sheets.Prompt("New list", "Name", "", "Create") is { } n && !string.IsNullOrWhiteSpace(n)) { Lib.CreateList(Plain(n)); Saved(); Fill(); } })));
                foreach (var x in Lib.Lists.ToList()) l.Children.Add(PlaceRow("sf:list.bullet", x.Name, Places(Lib.PlacesIn(x.Id).Count()), () => After(() => _ = ShowList(x)))); l.Children.Add(Head("Tracks", Button(Glyph.Download, "Import GPX or KML", () => After(() => _ = Import())))); if (D.Tracks.Count == 0) l.Children.Add(Note("Walks and rides from a watch or a hiking app: import their GPX files to see them here, with length and heights.")); foreach (var t in D.Tracks.Take(all ? 5000 : 8)) l.Children.Add(PlaceRow("sf:point.topleft.down.to.point.bottomright.curvepath", t.Name, Dist(t.Metres), () => After(() => _ = OpenTrack(t)), async () => { if (await Sheets.Pick(t.Name, [("sf:map", "Show on the map"), (Glyph.Rename, "Rename"), (Glyph.Delete, "Remove")], Dist(t.Metres)) is var i && i == 0) After(() => _ = OpenTrack(t)); else if (i == 1) { if (await Sheets.Prompt("Rename", "Name", t.Name) is { } n && !string.IsNullOrWhiteSpace(n)) { t.Name = Plain(n, 200); MapsApp.Save(); Fill(); } } else if (i == 2) { await RemoveTrack(t); Fill(); } }));
                l.Children.Add(Caption("Places")); var saved = Lib.Saved.ToList(); int total = saved.Count; if (total > 12) { var find = new GlassTextBox("Find in saved places", filter, 15); find.Box.MinHeight = 44; find.Margin = new Thickness(0, 0, 0, 8); find.Box.TextChanged += (_, _) => { filter = find.Text; List(); }; l.Children.Add(find); } l.Children.Add(rows); List(); void List() { rows.Children.Clear(); saved = [.. Lib.Saved.Where(p => filter.Trim().Length == 0 || (p.Name + " " + p.Query + " " + p.Notes).Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase))]; int most = all ? 3000 : 60; if (saved.Count == 0) rows.Children.Add(Note(total == 0 ? "No saved places yet. Find a place on the map and press the star to keep it here." : "None of them has these words."));
                foreach (var p in saved.Take(most)) rows.Children.Add(PlaceRow(Glyph.StarFill, p.Name, p.Detail, () => After(() => GoSaved(p)), async () =>
                {
                    switch (await Sheets.Pick(p.Name, [(Glyph.Info, "Notes, photos and lists"), ("sf:arrow.triangle.turn.up.right.diamond", "Directions"), (Glyph.Rename, "Rename"), (Glyph.Home, "Set as Home"), ("sf:briefcase", "Set as Work"), (Glyph.Delete, "Remove")], p.Detail))
                    { case 0: After(() => _ = ShowPlace(p)); return; case 1: After(() => _ = Directions(p.RouteText)); return; case 2: await Rename(p); break; case 3: Lib.SetSpecial(PlaceKind.Home, p.Query, p.Latitude, p.Longitude); Saved(); break; case 4: Lib.SetSpecial(PlaceKind.Work, p.Query, p.Latitude, p.Longitude); Saved(); break; case 5: Forget(p); break; }
                    Fill();
                })); if (saved.Count > most) rows.Children.Add(Button(null, $"Show all {saved.Count}", () => { all = true; List(); })); }
                if (Lib.Recent.Count == 0) return; l.Children.Add(Head("Recent searches", Button(null, "Clear", () => { ClearRecent(); Fill(); }))); foreach (var q in Lib.Recent.Take(12).ToList()) l.Children.Add(PlaceRow("sf:clock.arrow.circlepath", q, "", () => After(() => Submit(q)), () => { Lib.RemoveRecent(q); Saved(); Fill(); }, Glyph.Close, "Remove from recent searches"));
            }
            Fill(); return Frame("Saved", "Click a place to see it on the map, or ⋯ for its notes, photos and lists. The star saves places.", l, Button(null, "Done", () => done(null), true));
        }, 620);
        then?.Invoke();
    }
    static string Places(int n) => n == 1 ? "1 place" : $"{n} places";

    /// <summary>Home or Work: the place on the map, or a typed address. True when it was set.</summary>
    async Task<bool> SetSpecial(PlaceKind k)
    {
        var name = k.ToString(); var here = MapsUrls.Describe(Source); int i = 0; if (here.Query is not null && !here.IsDirections && (i = await Sheets.Pick("Set " + name, [(Glyph.Edit, "Type an address"), ("sf:mappin", $"Use “{Short(Plain(here.Title))}”")])) < 0) return false;
        if (i == 1) Lib.SetSpecial(k, here.Query, here.View?.Latitude, here.View?.Longitude); else { var t = await Sheets.Prompt(name + " address", "Address", (k == PlaceKind.Home ? Lib.Home : Lib.Work)?.Query ?? ""); if (string.IsNullOrWhiteSpace(t)) return false; Lib.SetSpecial(k, Plain(t, 500)); } Saved(); return true;
    }

    // ───────── layers ─────────
    async Task ShowLayers()
    {
        if (Sheets.IsOpen) return; EndSearch(); var (map, over, colours, dark) = (D.Base, D.Overlay, D.Colors, D.GoogleDarkMap); bool osm = _osm, tall = D.Buildings;
        if (await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); if (!osm) { s.Children.Add(Segment("Map type", [(BaseMap.Map, "Map"), (BaseMap.Satellite, "Satellite"), (BaseMap.Terrain, "Terrain")], () => map, v => map = v)); s.Children.Add(Segment("Details", [(MapOverlay.None, "None"), (MapOverlay.Traffic, "Traffic"), (MapOverlay.Transit, "Transit"), (MapOverlay.Bicycling, "Cycling")], () => over, v => over = v)); }
            s.Children.Add(Segment("Map colours", [(MapColors.MatchLook, "Match look"), (MapColors.Light, "Light"), (MapColors.Dark, "Dark")], () => colours, v => colours = v)); if (!osm) s.Children.Add(Segment("Dark map (approximation)", [(true, "On"), (false, "Off")], () => dark, v => dark = v));
            var n = Note(osm ? "The OpenStreetMap map has a light and a dark style. Satellite, traffic and transit are on Google Maps." : "Google has no dark map on computers, so with dark colours its map is inverted (colours stay close). Satellite, Street View and photos never are."); n.FontSize = 12.5; n.Margin = new Thickness(2, 12, 2, 0); s.Children.Add(n); if (osm) s.Children.Insert(1, Segment("Buildings", [(false, "Flat"), (true, "With height, tilted")], () => tall, v => tall = v)); return Frame("Layers", null, s, Button(null, "Cancel", () => done(null)), Button(null, "Show", () => done(true), true));
        }, 580) != true) return;
        bool layers = !osm && (map != D.Base || over != D.Overlay || map != BaseMap.Map || over != MapOverlay.None), recolour = colours != D.Colors; (D.Base, D.Overlay, D.Colors, D.GoogleDarkMap) = (map, over, colours, dark); if (osm && tall != D.Buildings) { D.Buildings = tall; Post(new { cmd = "tall", on = tall }); } MapsApp.Save(); Colour(); if (_osm) { if (recolour) OpenOsm(_autoOffline); } else if (layers) Navigate(MapsUrls.Layers(map, over, MapsUrls.ParseView(Source)));
    }
}
