namespace Arctolite.UI.Apps.Maps;

/// <summary>The bar on top: search with suggestions from this Mac's own places and searches (nothing is sent while typing), directions, saved places.</summary>
public sealed partial class MapsWindow
{
    readonly Border _search = new() { CornerRadius = new CornerRadius(24), Height = 48, Padding = new Thickness(16, 0, 4, 0), BorderThickness = new Thickness(1) }; readonly TextBox _box = new() { FontSize = 16, Padding = new Thickness(10, 0), VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 44 }; TextBlock _searchIcon = null!; GlassButton _clear = null!, _route = null!, _routeSmall = null!;
    readonly Grid _suggest = new() { IsVisible = false, Background = Brushes.Transparent }; readonly Border _suggestCard = new() { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(10), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 4, 12, 16) }; readonly StackPanel _suggestList = new();
    bool _searching, _quiet;

    void BuildBar()
    {
        ExtendClientAreaTitleBarHeightHint = 64; var row = (DockPanel)TopBar.Child!; row.Children.RemoveAt(row.Children.Count - 1); _box.Classes.Add("plain"); _box.FontFamily = Skin.UiFont; AutomationProperties.SetName(_box, "Search");
        _searchIcon = Ui.Icon(Glyph.Search, 17, P.SubText); _clear = IconButton(Glyph.Close, "Clear", ClearSearch, 40); _clear.Margin = default; _clear.IsVisible = false; var d = new DockPanel(); DockPanel.SetDock(_searchIcon, Dock.Left); DockPanel.SetDock(_clear, Dock.Right); d.Children.Add(_searchIcon); d.Children.Add(_clear); d.Children.Add(_box); _search.Child = d; _search.PointerPressed += (_, e) => { if (e.Source is Visual v && (v == _clear || _clear.IsVisualAncestorOf(v))) return; e.Handled = true; _box.Focus(); };
        _route = new GlassButton("sf:arrow.triangle.turn.up.right.diamond", "Directions", accent: true) { Height = 44, CornerRadius = new CornerRadius(22), Margin = new Thickness(12, 0, 0, 0), ToolTip = "Directions (⌘D)" }; _routeSmall = new GlassButton("sf:arrow.triangle.turn.up.right.diamond", null, accent: true, circle: true) { Width = 44, Height = 44, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Directions (⌘D)", IsVisible = false }; AutomationProperties.SetName(_routeSmall, "Directions"); _route.Click += () => _ = Directions(null); _routeSmall.Click += () => _ = Directions(null);
        Actions.Children.Add(_route); Actions.Children.Add(_routeSmall); void Add(string icon, string name, Action act) { var b = IconButton(icon, name, act, 40); Actions.Children.Add(b); } Add("sf:bookmark", "Saved places", () => _ = ShowSaved()); Add("sf:link", "Copy link to this map", CopyLink); Add(Glyph.More, "More", MoreMenu); row.Children.Add(_search);
        _suggestCard.Child = new ScrollViewer { Content = _suggestList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; _suggest.Children.Add(_suggestCard); _suggest.PointerPressed += (_, e) => { if (e.Source == _suggest) { e.Handled = true; EndSearch(); } };
        _box.GotFocus += (_, _) => BeginSearch(); _box.TextChanged += (_, _) => { if (_quiet) return; _clear.IsVisible = _searching || _box.Text?.Length > 0; if (_searching) FillSuggestions(); }; _box.OnPreviewKeyDown(BoxKey); FillHint();
    }
    void PaintBar() { _search.Background = P.Card; _search.BorderBrush = P.Line; _box.Foreground = P.Text; _box.CaretBrush = P.Text; _searchIcon.Foreground = P.SubText; _clear.SetForeground(P.Text); _suggestCard.Background = Skin.Surface; _suggestCard.BorderBrush = P.Line; _suggestCard.BoxShadow = Ui.Shadow(30, 10); foreach (var b in Actions.Children.OfType<GlassButton>()) if (b != _route && b != _routeSmall) b.SetForeground(P.Text); else b.SetAccent(true); }
    void FitBar() { bool small = Bounds.Width < 860; _route.IsVisible = !small; _routeSmall.IsVisible = small; _suggestCard.Width = Math.Min(720, Math.Max(280, Bounds.Width - 24 - 76)); }
    void FillHint() => _box.PlaceholderText = _osm ? Online ? "Search this map" : "Search this map and your places" : "Search Google Maps";
    void SetSearchText(string text) { _quiet = true; _box.Text = text; _quiet = false; _clear.IsVisible = text.Length > 0 || _searching; }

    void BeginSearch() { if (_searching) return; _searching = true; _clear.IsVisible = true; _search.BorderBrush = P.AccentInk; _google?.LeavePage(); _map?.LeavePage(); _suggest.IsVisible = true; FillSuggestions(); Dispatcher.UIThread.Post(_box.SelectAll, DispatcherPriority.Input); }
    void EndSearch() { if (!_searching) return; _searching = false; _search.BorderBrush = P.Line; _suggest.IsVisible = false; _suggestList.Children.Clear(); _clear.IsVisible = _box.Text?.Length > 0; Focusable = true; Focus(); if (!MacApp.Headless && !Sheets.IsOpen && _said is null) (_osm ? _map : _google)?.FocusPage(); }
    void ClearSearch() { if (_box.Text?.Length > 0) { _box.Text = ""; _box.Focus(); } else EndSearch(); }
    void Submit(string text) { EndSearch(); if (MapsArgument.Parse(Plain(text, 2000)) is { } t) Go(t); }
    void GoSaved(SavedPlace p) { EndSearch(); SetSearchText(p.Name); if (_osm && p.HasPoint) OsmGo(p.Latitude!.Value, p.Longitude!.Value, 16); else if (_osm && p.Query.Trim().Length > 0) _ = SearchHere(p.Query.Trim()); else Navigate(p.Url); }
    void BoxKey(object? s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; Submit(_box.Text ?? ""); } else if (e.Key == Key.Escape && _searching) { e.Handled = true; EndSearch(); } else if (e.Key == Key.Down && _searching) { e.Handled = true; _suggestList.GetVisualDescendants().OfType<GlassButton>().FirstOrDefault(b => b.Focusable && b.IsEffectivelyVisible)?.Focus(NavigationMethod.Directional); }
    }

    void FillSuggestions()
    {
        if (!_searching) return; _suggestList.Children.Clear(); var text = (_box.Text ?? "").Trim();
        if (text.Length == 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; void Chip(string icon, string label, Action act) { var b = new GlassButton(icon, label) { Height = 44, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 8, 8) }; b.Click += act; chips.Children.Add(b); }
            Chip(Glyph.Home, Lib.Home is null ? "Set Home" : "Home", () => { if (Lib.Home is { } h) GoSaved(h); else _ = SetNow(PlaceKind.Home); }); Chip("sf:briefcase", Lib.Work is null ? "Set Work" : "Work", () => { if (Lib.Work is { } w) GoSaved(w); else _ = SetNow(PlaceKind.Work); }); Chip("sf:location", "My location", () => { EndSearch(); _ = GoToMyLocation(); }); Chip("sf:bookmark", "Saved", () => { EndSearch(); _ = ShowSaved(); }); _suggestList.Children.Add(chips);
        }
        else
        {
            if (_osm) SuggestLocal(text); _suggestList.Children.Add(PlaceRow(Glyph.Search, $"Search for “{Plain(text)}”", MapsUrls.TryParseLatLng(text, out _, out _) ? "Coordinates" : _osm ? "In the map data on this Mac" + (D.OsmSearch && Online ? ", then online" : "") : "", () => Submit(text)));
            if (_osm && Online && text.Length > 1) { _suggestList.Children.Add(PlaceRow("sf:globe", "Search OpenStreetMap online", D.OsmSearch ? "" : "Asks before anything is sent", () => { EndSearch(); Lib.AddRecent(text); MapsApp.Save(); _ = SearchHere(text, true); })); _suggestList.Children.Add(PlaceRow("sf:map", "Search Google Maps", "", () => { EndSearch(); Lib.AddRecent(text); MapsApp.Save(); Navigate(MapsUrls.Search(text)); })); }
        }
        var rows = Lib.Suggest(text, 12); foreach (var s in rows) _suggestList.Children.Add(s.Kind == SuggestionKind.Recent ? PlaceRow("sf:clock.arrow.circlepath", s.Text, s.Detail, () => Submit(s.Text), () => { Lib.RemoveRecent(s.Text); Saved(); }, Glyph.Close, "Remove from recent searches") : PlaceRow(s.Kind == SuggestionKind.Home ? Glyph.Home : s.Kind == SuggestionKind.Work ? "sf:briefcase" : Glyph.StarFill, s.Text, s.Detail, () => GoSaved(s.Place!)));
        if (text.Length == 0 && rows.Count == 0) { var h = Ui.Text("Search for a place, an address or a business, or paste a Google Maps link. Coordinates like 48.858, 2.294 work too. Your recent searches and saved places show up here.", 14, Skin.SubText, wrap: true); h.Margin = new Thickness(6, 4, 6, 8); _suggestList.Children.Add(h); }
    }
    async Task SetNow(PlaceKind k) { EndSearch(); if (await SetSpecial(k)) Toast(k == PlaceKind.Home ? "Home is set" : "Work is set"); }

    /// <summary>A big row: icon, name and detail, and maybe a button of its own at the end (a right click or a held finger does the same as ⋯).</summary>
    static Control PlaceRow(string icon, string title, string detail, Action go, Action? more = null, string moreIcon = Glyph.More, string moreName = "Options", IBrush? mark = null)
    {
        var g = new DockPanel { MinHeight = 52 }; var i = Ui.Icon(icon, 17, mark ?? Skin.SubText); i.Width = 24; i.Margin = new Thickness(14, 0, 12, 0); DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 12, 7) }; t.Children.Add(Ui.Text(Plain(title), 15, weight: FontWeight.SemiBold)); if (detail.Length > 0) t.Children.Add(Ui.Text(Plain(detail, 300), 12.5, mark ?? Skin.SubText)); g.Children.Add(t);
        var b = new GlassButton(null) { Child = g, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = default, CornerRadius = new CornerRadius(14), AccentGlowAllowed = false }; AutomationProperties.SetName(b, Plain(title)); AutomationProperties.SetHelpText(b, Plain(detail, 300)); b.Click += go; var o = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (more is not null) { var m = new GlassButton(moreIcon, null, circle: true) { Width = 44, Height = 44, Margin = new Thickness(6, 0, 0, 0), ToolTip = moreName }; m.SetRest(Brushes.Transparent); m.SetForeground(Skin.SubText); AutomationProperties.SetName(m, moreName); m.Click += more; DockPanel.SetDock(m, Dock.Right); o.Children.Add(m); if (moreIcon == Glyph.More) b.OnRightClick(more); } o.Children.Add(b); return o;
    }

    // ───────── menus and keys ─────────
    sealed record Command(string Menu, string Name, Key Key, KeyModifiers With, Action<MapsWindow> Do, bool Line = false);
    const KeyModifiers M = KeyModifiers.Meta, Sh = KeyModifiers.Shift, Ct = KeyModifiers.Control;
    static readonly Command[] Commands =
    [
        new("File", "Import Places…", Key.O, M, w => _ = w.Import()), new("File", "Copy Link", Key.C, M | Sh, w => w.CopyLink()), new("File", "Share…", Key.None, 0, w => w.ShareNow()), new("File", "Print…", Key.P, M, w => _ = w.Print()), new("File", "Open in Browser", Key.None, 0, w => w.OpenHere()),
        new("Map", "Search", Key.F, M, w => w._box.Focus()), new("Map", "Directions…", Key.D, M, w => _ = w.Directions(null)), new("Map", "My Location", Key.L, M, w => _ = w.GoToMyLocation()), new("Map", "Nearby…", Key.B, M | Sh, w => _ = w.ShowNearby()), new("Map", "Street View", Key.None, 0, w => w.StreetView()), new("Map", "Measure Distance", Key.M, M | Sh, w => w.StartMeasure()),
        new("Map", "Save or Remove This Place", Key.S, M, w => w.ToggleSaved(), true), new("Map", "Saved Places…", Key.P, M | Sh, w => _ = w.ShowSaved()), new("Map", "Offline Maps…", Key.None, 0, w => _ = w.ShowOfflineMaps()), new("Map", "Clear Recent Searches", Key.None, 0, w => w.ClearRecent()),
        new("View", "Zoom In", Key.OemPlus, M, w => _ = w.Zoom(1)), new("View", "Zoom Out", Key.OemMinus, M, w => _ = w.Zoom(-1)), new("View", "Layers…", Key.K, M | Sh, w => _ = w.ShowLayers()), new("View", "Google Maps or OpenStreetMap", Key.None, 0, w => w.SetEngine(w._osm ? MapEngine.Google : MapEngine.OpenStreetMap)), new("View", "Reload", Key.R, M, w => w.Reload(), true), new("View", "Full Screen", Key.F, M | Ct, w => w.ToggleFullScreen()),
    ];
    Command? _last; long _when;
    /// <summary>A key can arrive twice: from the menu bar and as a key. It counts once.</summary>
    void Once(Command c) { long now = Environment.TickCount64; if (_last == c && now - _when < 120) return; _last = c; _when = now; c.Do(this); }
    bool Do(Key k, KeyModifiers m)
    {
        if (Sheets.IsOpen || Menu.IsOpen) return false; if (k == Key.W && m == M) { Close(); return true; } if (k is Key.OemPlus or Key.Add && m is M or (M | Sh)) (k, m) = (Key.OemPlus, M); if (k == Key.Subtract && m == M) k = Key.OemMinus;
        if (Commands.FirstOrDefault(c => c.Key != Key.None && c.Key == k && c.With == m) is not { } hit) return false; Once(hit); return true;
    }
    void OnKey(object? s, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return; if (Do(e.Key, e.KeyModifiers)) { e.Handled = true; return; } if (FocusManager?.GetFocusedElement() is TextBox || e.KeyModifiers is not (KeyModifiers.None or Sh)) return;
        if (e.Key == Key.OemQuestion && e.KeyModifiers == 0) { _box.Focus(); e.Handled = true; } else if (e.Key is Key.OemPlus or Key.Add) { _ = Zoom(1); e.Handled = true; } else if (e.Key is Key.OemMinus or Key.Subtract) { _ = Zoom(-1); e.Handled = true; } else if (e.Key == Key.Escape && _searching) { EndSearch(); e.Handled = true; } else if (e.Key == Key.Escape && _side.IsVisible) { CloseSide(); e.Handled = true; } else if (e.Key is Key.Back or Key.Delete && _measure is { Count: > 0 } l) { l.RemoveAt(l.Count - 1); FillMeasure(); e.Handled = true; }
    }
    internal static void FillMenuBar(NativeMenu bar, Func<MapsWindow?> front)
    {
        var tops = new Dictionary<string, NativeMenu>(); NativeMenu Top(string name) { if (tops.TryGetValue(name, out var m)) return m; m = tops[name] = new NativeMenu(); bar.Items.Add(new NativeMenuItem(name) { Menu = m }); return m; }
        Top("File"); var edit = Top("Edit"); void Act(string text, string what, Action<TextBox> box) { var i = new NativeMenuItem(text); i.Click += (_, _) => { if (WebPane.Act(what)) return; if (front()?.FocusManager?.GetFocusedElement() is TextBox b) box(b); }; edit.Items.Add(i); } // (their keys work everywhere already: shown here without, so nothing is pasted twice)
        Act("Undo", "undo:", b => b.Undo()); Act("Redo", "redo:", b => b.Redo()); edit.Items.Add(new NativeMenuItemSeparator()); Act("Cut", "cut:", b => b.Cut()); Act("Copy", "copy:", b => b.Copy()); Act("Paste", "paste:", b => b.Paste()); Act("Select All", "selectAll:", b => b.SelectAll());
        foreach (var c in Commands) { var m = Top(c.Menu); if (c.Line && m.Items.Count > 0) m.Items.Add(new NativeMenuItemSeparator()); var i = new NativeMenuItem(c.Name) { Gesture = c.Key == Key.None ? null : new KeyGesture(c.Key, c.With) }; i.Click += (_, _) => { if (front() is { } w && !w.Sheets.IsOpen) w.Once(c); }; m.Items.Add(i); }
    }
    void OpenHere() => OpenOutside(_osm && _osmView is { } o ? PlaceLinks.OpenStreetMap(o.Lat, o.Lon, (int)Math.Round(o.Zoom + 1)) : MapsUrls.IsMapsUrl(Source) ? MapsUrls.ShareLink(Source!) : MapsUrls.Home);
    void ClearRecent() { if (Lib.Recent.Count == 0 && D.Trips.Count == 0) { Toast("There are no recent searches"); return; } var old = Lib.Recent.ToList(); var trips = D.Trips.ToList(); Lib.ClearRecent(); D.Trips.Clear(); OsmServices.Forget(); Saved(); Toast("Recent searches cleared", "Undo", () => { Lib.Recent.AddRange(old.Where(o => !Lib.Recent.Contains(o))); D.Trips.AddRange(trips); Saved(); }); }
    void MoreMenu()
    {
        EndSearch(); var anchor = Actions.Children[^1]; ShowMenu([new("sf:globe", ArctoliteApps.Installed("browser") ? "Open in Arctolite Browser" : "Open in browser", OpenHere), new(Glyph.Copy, "Copy link", CopyLink, Hint: "⇧⌘C"), new("sf:square.and.arrow.up", "Share…", ShareNow), new("sf:printer", "Print…", () => _ = Print(), Hint: "⌘P"), new(Glyph.Refresh, "Reload", Reload, Hint: "⌘R"), new("", "-", null),
            _osm ? new("sf:globe", "Show Google Maps", () => SetEngine(MapEngine.Google)) : new("sf:map", "Show the OpenStreetMap map", () => SetEngine(MapEngine.OpenStreetMap)), new("sf:mappin.and.ellipse", "Nearby…", () => _ = ShowNearby(), Hint: "⇧⌘B"), new("sf:arrow.down.circle", "Offline maps…", () => _ = ShowOfflineMaps()), new("sf:ruler", "Measure distance", () => StartMeasure(), Hint: "⇧⌘M"), new("sf:square.and.arrow.down", "Import places or tracks…", () => _ = Import(), Hint: "⌘O"), new("", "-", null),
            new("sf:clock.arrow.circlepath", "Clear recent searches", ClearRecent, Enabled: Lib.Recent.Count > 0 || D.Trips.Count > 0), new("sf:arrow.up.left.and.arrow.down.right", IsFullScreen ? "Leave full screen" : "Full screen", ToggleFullScreen, Hint: "⌃⌘F"), new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,")], anchor);
    }
    internal void ShowSettings() => _ = SettingsSheet(D.Look, l => { D.Look = l; MapsApp.Save(); }, s =>
    {
        s.Children.Add(SettingsCaption("Map colours")); var c = new ChoiceChips(["Match look", "Light", "Dark"], (int)D.Colors); c.SelectionChanged += i => { D.Colors = (MapColors)i; MapsApp.Save(); Colour(); if (_osm) OpenOsm(_autoOffline); }; s.Children.Add(c);
        s.Children.Add(SwitchRow("Darken Google's map", "Google has no dark map on computers, so with dark colours its map is inverted (colours stay close). Satellite, Street View and photos never are.", D.GoogleDarkMap, v => { D.GoogleDarkMap = v; MapsApp.Save(); Colour(); }));
        s.Children.Add(SwitchRow("OpenStreetMap map: downloads only", "Never uses the internet for it, only the areas you downloaded.", D.OfflineOnly, v => { D.OfflineOnly = v; MapsApp.Save(); if (_osm) OpenOsm(_autoOffline); }));
        s.Children.Add(SettingsCaption("Distances")); var u = new ChoiceChips(["As this Mac", "Kilometres", "Miles"], D.Miles is { } mi ? mi ? 2 : 1 : 0); u.SelectionChanged += i => { D.Miles = i == 0 ? null : i == 2; MapsApp.Save(); if (_osmReady) Post(new { cmd = "units", unit = Miles ? "imperial" : "metric" }); _again?.Invoke(); }; s.Children.Add(u);
        s.Children.Add(SettingsCaption("OpenStreetMap services (free, run by volunteers)")); void Server(string name, string usual, Func<string> get, Action<string> set) { var b = Button("sf:server.rack", name, async () => { if (await Sheets.Prompt(name, "Address (empty: the usual one)", get().Length > 0 ? get() : usual) is not { } t) return; t = t.Trim(); if (t == usual) t = ""; if (t.Length > 0 && !OsmServices.Good(t)) { Toast("A server's address starts with https://"); return; } set(t); MapsApp.Save(); OsmServices.Forget(); Toast(t.Length == 0 ? "The usual server is used" : "Saved"); }); b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 8); s.Children.Add(b); }
        s.Children.Add(SwitchRow("Search OpenStreetMap online", "Asks Nominatim when you press Return on the OpenStreetMap map, never while you type.", D.OsmSearch, v => { D.OsmSearch = v; MapsApp.Save(); FillHint(); })); Server("Search server…", OsmServices.SearchHome, () => D.SearchServer, v => D.SearchServer = v);
        s.Children.Add(SwitchRow("Draw routes on the OpenStreetMap map", "Asks routing.openstreetmap.de, by FOSSGIS, for the way. It keeps requests in its log.", D.OsmRoutes, v => { D.OsmRoutes = v; MapsApp.Save(); })); Server("Route server…", OsmServices.RouteHome, () => D.RouteServer, v => D.RouteServer = v);
        s.Children.Add(SettingsCaption("What leaves this Mac")); s.Children.Add(Ui.Text("Google sees what you do on its map, as in any browser. OpenStreetMap maps come from OpenFreeMap, Nearby asks Overpass; both get the place you look at, nothing else. The two services above get what you search and where you go, only when they are on. Your places, notes, photos and searches stay here.", 12.5, Skin.SubText, wrap: true));
    });
}
