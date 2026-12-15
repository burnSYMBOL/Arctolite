using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Maps;

namespace Arctolite.UI.Apps.Maps;

// Maps' search suggestions, sheets (directions, saved places, layers) and notices.
public sealed partial class MapsWindow
{
    sealed record DirRequest(string From, string To, TravelMode Mode);
    sealed record SavedPick(SavedPlace? Place, string? Recent, bool Directions, bool Details = false, PlaceList? List = null, bool Import = false);

    const string WorkGlyph = "", PinGlyph = "", SavedGlyph = "", LocationGlyph = "", SwapGlyph = "";

    // ───────── notices (instead of toasts, which would sit behind the live map) ─────────

    bool _noticeHooked;

    /// <summary>A message above the map for a few seconds, with an optional action ("Undo").</summary>
    public new void Toast(string message, string? action = null, Action? act = null)
    {
        if (!_noticeHooked) { _noticeHooked = true; _noticeTimer.Tick += (_, _) => HideNotice(); }
        _noticeTimer.Stop();
        _notice.Background = P.Card;
        var row = new DockPanel { LastChildFill = true };
        var close = IconButton(Glyph.Close, "Dismiss", HideNotice, 44);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        if (action is not null && act is not null)
        {
            var b = new GlassButton(null, action) { Height = 44, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += () => { HideNotice(); act(); };
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        var t = Text(message, 15, weight: FontWeights.SemiBold, wrap: true);
        t.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(t);
        _notice.Child = row;
        _notice.Visibility = Visibility.Visible;
        Ui.Announce(_notice, message);
        _noticeTimer.Interval = TimeSpan.FromSeconds(action is null ? 4 : 7);
        _noticeTimer.Start();
    }

    void HideNotice()
    {
        _noticeTimer.Stop();
        _notice.Visibility = Visibility.Collapsed;
        _notice.Child = null;
    }

    // ───────── search ─────────

    void BeginSearch()
    {
        if (_searching) return;
        _searching = true;
        _searchClear.Visibility = Visibility.Visible;
        _ = Freeze();
        _suggest.Background = P.Solid;
        _suggest.Visibility = Visibility.Visible;
        FillSuggestions();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _searchBox.SelectAll());
    }

    void EndSearch()
    {
        if (!_searching) return;
        _searching = false;
        _suggest.Visibility = Visibility.Collapsed;
        _suggestList.Children.Clear();
        _searchClear.Visibility = _searchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Thaw();
        if (_view.Visibility == Visibility.Visible) _view.Focus();
        else Keyboard.ClearFocus();
    }

    void ClearOrCancelSearch()
    {
        if (_searchBox.Text.Length > 0)
        {
            _searchBox.Text = "";
            _searchBox.Focus();
        }
        else EndSearch();
        if (!_searching) _searchClear.Visibility = Visibility.Collapsed;
    }

    void SetSearchText(string text)
    {
        _searchBox.Text = text;
        _searchClear.Visibility = text.Length > 0 || _searching ? Visibility.Visible : Visibility.Collapsed;
    }

    void Submit(string text)
    {
        var target = MapsArgument.Parse(text);
        EndSearch();
        if (target is null) return;
        Go(target);
    }

    void GoSaved(SavedPlace p)
    {
        EndSearch();
        SetSearchText(p.Name);
        Navigate(p.Url);
    }

    void FillSuggestions()
    {
        if (!_searching) return;
        _suggestList.Children.Clear();
        var text = _searchBox.Text.Trim();
        if (text.Length == 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            GlassButton Chip(string glyph, string label, Action act)
            {
                var b = new GlassButton(glyph, label) { Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(0, 0, 8, 8) };
                b.Click += act;
                chips.Children.Add(b);
                return b;
            }
            Chip(Glyph.Home, Lib.Home is null ? "Set Home" : "Home", () => { if (Lib.Home is { } h) GoSaved(h); else _ = SetSpecialThenRefresh(PlaceKind.Home); });
            Chip(WorkGlyph, Lib.Work is null ? "Set Work" : "Work", () => { if (Lib.Work is { } w) GoSaved(w); else _ = SetSpecialThenRefresh(PlaceKind.Work); });
            Chip(LocationGlyph, "My location", () => { EndSearch(); _ = GoToMyLocation(); });
            Chip(SavedGlyph, "Saved", () => { EndSearch(); _ = ShowSaved(); });
            _suggestList.Children.Add(chips);
        }
        else
        {
            _suggestList.Children.Add(PlaceRow(Glyph.Search, $"Search for “{text}”", MapsUrls.TryParseLatLng(text, out _, out _) ? "Coordinates" : "", () => Submit(text), P.Text, P.SubText, P.Card));
        }
        var rows = Lib.Suggest(text, 12);
        foreach (var s in rows)
        {
            var row = s.Kind switch
            {
                SuggestionKind.Recent => PlaceRow(Glyph.History, s.Text, s.Detail, () => Submit(s.Text), P.Text, P.SubText, P.Card,
                    more: () => { Lib.RemoveRecent(s.Text); MapsApp.Save(); }, moreGlyph: Glyph.Close, moreName: "Remove from recent searches"),
                _ => PlaceRow(s.Kind == SuggestionKind.Home ? Glyph.Home : s.Kind == SuggestionKind.Work ? WorkGlyph : Glyph.StarFill, s.Text, s.Detail, () => GoSaved(s.Place!), P.Text, P.SubText, P.Card),
            };
            _suggestList.Children.Add(row);
        }
        if (text.Length == 0 && rows.Count == 0)
        {
            var hint = Text("Search for a place, an address or a business, or paste a Google Maps link. Coordinates like 48.858, 2.294 work too. Your recent searches and saved places show up here.", 15, sub: true, wrap: true);
            hint.Margin = new Thickness(4, 8, 4, 0);
            _suggestList.Children.Add(hint);
        }
    }

    async Task SetSpecialThenRefresh(PlaceKind kind)
    {
        if (await SetSpecialFlow(kind)) Toast(kind == PlaceKind.Home ? "Home is set" : "Work is set");
        FillSuggestions();
    }

    /// <summary>A big tappable row: icon, name and detail, with an optional round button at the end (press and hold opens it too).</summary>
    FrameworkElement PlaceRow(string glyph, string title, string detail, Action tap, Brush fg, Brush sub, Brush rest,
        Action? more = null, string moreGlyph = Glyph.More, string moreName = "Options")
    {
        var g = new Grid { MinHeight = 60 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = Ui.Icon(glyph, 20, sub);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(16, 0, 14, 0);
        g.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
        var t = Ui.Text(title, 17, fg, FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(t);
        if (detail.Length > 0)
        {
            var d = Ui.Text(detail, 13, sub);
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            d.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(d);
        }
        Grid.SetColumn(texts, 1);
        g.Children.Add(texts);
        var b = new GlassButton(null) { Child = g, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(0) };
        b.SetRest(rest);
        AutomationProperties.SetName(b, detail.Length > 0 ? title + ", " + detail : title);
        b.Click += tap;
        var outer = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outer.Children.Add(b);
        if (more is not null)
        {
            var m = new GlassButton(moreGlyph, null, circle: true) { Width = 52, Height = 52, Margin = new Thickness(6, 0, 0, 0) };
            m.SetRest(Brushes.Transparent);
            m.SetForeground(sub);
            m.BorderThickness = new Thickness(0);
            m.ToolTip = moreName;
            AutomationProperties.SetName(m, moreName);
            m.Click += more;
            Grid.SetColumn(m, 1);
            outer.Children.Add(m);
            if (moreGlyph == Glyph.More) TouchHold.Attach(b, more);
        }
        return outer;
    }

    // ───────── directions ─────────

    async Task Directions(string? to)
    {
        EndSearch();
        var here = MapsUrls.Describe(Source);
        to ??= here.IsDirections ? "" : here.Query ?? "";
        var mode = D.Mode;
        var r = await Sheet<DirRequest>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Directions"));
            var from = new GlassTextBox("From", MapsArgument.MyLocation, 17);
            var toBox = new GlassTextBox("To: a place or an address", to, 17);
            GlassTextBox last = toBox;
            from.Box.GotKeyboardFocus += (_, _) => last = from;
            toBox.Box.GotKeyboardFocus += (_, _) => last = toBox;

            var me = new GlassButton(LocationGlyph, null) { Width = 52, Height = 52, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Start from my location" };
            AutomationProperties.SetName(me, "Start from my location");
            me.Click += () => from.Text = MapsArgument.MyLocation;
            var fromRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(me, Dock.Right);
            fromRow.Children.Add(me);
            fromRow.Children.Add(from);
            s.Children.Add(fromRow);

            var swap = new GlassButton(SwapGlyph, null) { Width = 52, Height = 52, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Swap start and destination" };
            AutomationProperties.SetName(swap, "Swap start and destination");
            swap.Click += () => (from.Text, toBox.Text) = (toBox.Text, from.Text);
            var toRow = new DockPanel();
            DockPanel.SetDock(swap, Dock.Right);
            toRow.Children.Add(swap);
            toRow.Children.Add(toBox);
            s.Children.Add(toRow);

            // Home, Work and saved places fill the box last touched.
            var chips = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in Lib.Places.OrderBy(p => p.Kind == PlaceKind.Place ? 1 : 0).Take(16))
            {
                var c = new GlassButton(p.Kind == PlaceKind.Home ? Glyph.Home : p.Kind == PlaceKind.Work ? WorkGlyph : Glyph.StarFill, p.Name)
                { Height = 46, CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 8, 0) };
                c.Click += () => last.Text = p.RouteText;
                chips.Children.Add(c);
            }
            if (chips.Children.Count > 0)
            {
                var strip = HorizontalScroll.Strip(chips);
                strip.Margin = new Thickness(0, 12, 0, 0);
                s.Children.Add(strip);
            }

            var modes = new UniformGrid { Columns = 4, Margin = new Thickness(0, 14, 0, 0) };
            var modeButtons = new List<(TravelMode, GlassButton)>();
            void Mark() { foreach (var (m, b) in modeButtons) b.SetAccent(m == mode); }
            foreach (var (m, label) in new[] { (TravelMode.Drive, "Drive"), (TravelMode.Walk, "Walk"), (TravelMode.Transit, "Transit"), (TravelMode.Bike, "Bike") })
            {
                var b = new GlassButton(null, label) { Height = 56, Margin = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                b.Click += () => { mode = m; Mark(); };
                modeButtons.Add((m, b));
                modes.Children.Add(b);
            }
            Mark();
            s.Children.Add(modes);

            void Go()
            {
                if (string.IsNullOrWhiteSpace(toBox.Text)) { toBox.Box.Focus(); return; }
                done(new DirRequest(from.Text, toBox.Text, mode));
            }
            toBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
            from.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) toBox.Box.Focus(); };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var go = new GlassButton("", "Go", accent: true);
            go.Click += Go;
            s.Children.Add(SheetHost.Buttons(cancel, go));
            s.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (toBox.Text.Length == 0) toBox.Box.Focus(); });
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 620);
        if (r is null) return;
        MapsApp.Reload();
        D.Mode = r.Mode;
        string? origin = r.From.Trim();
        if (MapsArgument.IsMyLocation(origin))
        {
            origin = await Locate(quiet: true) is { } p ? MapsUrls.LatLng(p.lat, p.lng) : null;
            if (origin is null) Toast("Location is off, so Google Maps will ask where to start", "Settings", OpenLocationSettings);
        }
        Lib.AddRecent(r.To);
        MapsApp.Save();
        SetSearchText(r.To.Trim());
        Navigate(MapsUrls.Directions(origin, r.To, r.Mode));
    }

    // ───────── saved places ─────────

    async Task ShowSaved()
    {
        EndSearch();
        MapsApp.Reload();
        var pick = await Sheet<SavedPick>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Saved", "Tap a place to see it on the map, or … for its notes, photos and lists. Save places with the star."));
            var list = new StackPanel();
            Brush fg = Theme.Text, sub = Theme.SubText, rest = Theme.GlassFill;

            TextBlock Section(string title)
            {
                var t = Ui.Text(title, 14, sub, FontWeights.SemiBold);
                t.Margin = new Thickness(4, 14, 0, 8);
                return t;
            }

            void Rebuild()
            {
                list.Children.Clear();
                foreach (var kind in new[] { PlaceKind.Home, PlaceKind.Work })
                {
                    var p = kind == PlaceKind.Home ? Lib.Home : Lib.Work;
                    string glyph = kind == PlaceKind.Home ? Glyph.Home : WorkGlyph, name = kind == PlaceKind.Home ? "Home" : "Work";
                    if (p is null)
                    {
                        list.Children.Add(PlaceRow(glyph, "Set " + name, "Choose an address", async () => { if (await SetSpecialFlow(kind)) Rebuild(); }, fg, sub, rest));
                        continue;
                    }
                    list.Children.Add(PlaceRow(glyph, name, p.Detail, () => done(new SavedPick(p, null, false)), fg, sub, rest, more: async () =>
                    {
                        int i = await Sheets.Pick(name, new[] { ("", "Directions"), (Glyph.Edit, "Change address"), (Glyph.Delete, "Remove") }, p.Detail);
                        if (i == 0) done(new SavedPick(p, null, true));
                        else if (i == 1) { if (await SetSpecialFlow(kind)) Rebuild(); }
                        else if (i == 2) { Lib.Remove(p.Id); MapsApp.Save(); Rebuild(); }
                    }));
                }

                var listsHead = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var import = new GlassButton(Glyph.Download, "Import") { Height = 44, Margin = new Thickness(8, 0, 0, 0) };
                import.Click += () => done(new SavedPick(null, null, false, Import: true));
                DockPanel.SetDock(import, Dock.Right);
                listsHead.Children.Add(import);
                var newList = new GlassButton(Glyph.Add, "New list") { Height = 44 };
                newList.Click += async () =>
                {
                    var n = await Sheets.Prompt("New list", "Name", "", "Create");
                    if (string.IsNullOrWhiteSpace(n)) return;
                    Lib.CreateList(n);
                    MapsApp.Save();
                    Rebuild();
                };
                DockPanel.SetDock(newList, Dock.Right);
                listsHead.Children.Add(newList);
                var listsTitle = Section("LISTS");
                listsTitle.VerticalAlignment = VerticalAlignment.Center;
                listsHead.Children.Add(listsTitle);
                list.Children.Add(listsHead);
                foreach (var l in Lib.Lists)
                {
                    int count = Lib.PlacesIn(l.Id).Count();
                    list.Children.Add(PlaceRow(Glyph.Library, l.Name, count == 1 ? "1 place" : $"{count} places", () => done(new SavedPick(null, null, false, List: l)), fg, sub, rest));
                }

                list.Children.Add(Section("PLACES"));
                var saved = Lib.Saved.ToList();
                if (saved.Count == 0)
                {
                    var none = Ui.Text("No saved places yet. Find a place on the map and tap the star to keep it here.", 15, sub, wrap: true);
                    none.Margin = new Thickness(4, 0, 4, 8);
                    list.Children.Add(none);
                }
                foreach (var p in saved)
                {
                    list.Children.Add(PlaceRow(Glyph.StarFill, p.Name, p.Detail, () => done(new SavedPick(p, null, false)), fg, sub, rest, more: async () =>
                    {
                        int i = await Sheets.Pick(p.Name, new[] { (Glyph.Info, "Notes, photos and lists"), ("", "Directions"), (Glyph.Rename, "Rename"), (Glyph.Home, "Set as Home"), (WorkGlyph, "Set as Work"), (Glyph.Delete, "Remove") }, p.Detail);
                        if (i == 0) { done(new SavedPick(p, null, false, Details: true)); return; }
                        if (i > 0) i--; // the details row came first
                        else return;
                        switch (i)
                        {
                            case 0: done(new SavedPick(p, null, true)); return;
                            case 1:
                                var n = await Sheets.Prompt("Rename", "Name", p.Name);
                                if (!string.IsNullOrWhiteSpace(n)) { Lib.Rename(p.Id, n); MapsApp.Save(); }
                                break;
                            case 2 or 3:
                                Lib.SetSpecial(i == 2 ? PlaceKind.Home : PlaceKind.Work, p.Query, p.Latitude, p.Longitude);
                                MapsApp.Save();
                                break;
                            case 4:
                                Lib.Remove(p.Id);
                                MapsApp.Save();
                                break;
                        }
                        Rebuild();
                    }));
                }

                if (Lib.Recent.Count > 0)
                {
                    var head = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                    var clear = new GlassButton(null, "Clear") { Height = 44 };
                    clear.Click += () => { Lib.ClearRecent(); MapsApp.Save(); Rebuild(); };
                    DockPanel.SetDock(clear, Dock.Right);
                    head.Children.Add(clear);
                    var title = Section("RECENT SEARCHES");
                    title.VerticalAlignment = VerticalAlignment.Center;
                    head.Children.Add(title);
                    list.Children.Add(head);
                    foreach (var q in Lib.Recent.Take(12).ToList())
                        list.Children.Add(PlaceRow(Glyph.History, q, "", () => done(new SavedPick(null, q, false)), fg, sub, rest,
                            more: () => { Lib.RemoveRecent(q); MapsApp.Save(); Rebuild(); }, moreGlyph: Glyph.Close, moreName: "Remove from recent searches"));
                }
            }

            Rebuild();
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 540, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(close));
            return root;
        }, 640);
        if (pick is null) return;
        if (pick.Import) { await ImportGeoJson(); return; }
        if (pick.List is { } pl) { await ShowList(pl); return; }
        if (pick.Details && pick.Place is { } dp) { await ShowPlace(dp); return; }
        if (pick.Recent is { } recent) { Submit(recent); return; }
        if (pick.Place is not { } place) return;
        if (pick.Directions) await Directions(place.RouteText);
        else GoSaved(place);
    }

    /// <summary>Home or Work: the place on the map, or a typed address. True when it was set.</summary>
    async Task<bool> SetSpecialFlow(PlaceKind kind)
    {
        await Freeze();
        string name = kind == PlaceKind.Home ? "Home" : "Work";
        var here = MapsUrls.Describe(Source);
        int choice = 0;
        if (here.Query is not null && !here.IsDirections)
        {
            choice = await Sheets.Pick("Set " + name, new[] { (Glyph.Edit, "Type an address"), (PinGlyph, $"Use “{here.Title}”") });
            if (choice < 0) return false;
        }
        if (choice == 1) Lib.SetSpecial(kind, here.Query, here.View?.Latitude, here.View?.Longitude);
        else
        {
            var current = (kind == PlaceKind.Home ? Lib.Home : Lib.Work)?.Query ?? "";
            var text = await Sheets.Prompt(name + " address", "Address", current);
            if (string.IsNullOrWhiteSpace(text)) return false;
            Lib.SetSpecial(kind, text);
        }
        MapsApp.Save();
        return true;
    }

    // ───────── layers and map colours ─────────

    async Task ShowLayers()
    {
        EndSearch();
        var basemap = D.Base;
        var overlay = D.Overlay;
        var colors = D.Colors;
        var darkMap = D.GoogleDarkMap;
        var ok = await Sheet<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Layers", "Google Maps' own map types and details."));
            s.Children.Add(Segment("Map type", new[] { (BaseMap.Map, "Map"), (BaseMap.Satellite, "Satellite"), (BaseMap.Terrain, "Terrain") }, () => basemap, v => basemap = v));
            s.Children.Add(Segment("Details", new[] { (MapOverlay.None, "None"), (MapOverlay.Traffic, "Traffic"), (MapOverlay.Transit, "Transit"), (MapOverlay.Bicycling, "Cycling") }, () => overlay, v => overlay = v));
            s.Children.Add(Segment("Map colours", new[] { (MapColors.MatchLook, "Match look"), (MapColors.Light, "Light"), (MapColors.Dark, "Dark") }, () => colors, v => colors = v));
            s.Children.Add(Segment("Dark map (approximation)", new[] { (true, "On"), (false, "Off") }, () => darkMap, v => darkMap = v));
            var note = Ui.Text("Google Maps' website has no dark map, so with dark colours its map is darkened by inverting it (colours stay close). Satellite, Street View and photos are never darkened. The OpenStreetMap map has a real dark style.", 13, Theme.SubText, wrap: true);
            note.Margin = new Thickness(2, 8, 2, 0);
            s.Children.Add(note);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var go = new GlassButton(null, "Show", accent: true);
            go.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(cancel, go));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 600);
        if (ok != true) return;
        MapsApp.Reload();
        bool layers = basemap != D.Base || overlay != D.Overlay || basemap != BaseMap.Map || overlay != MapOverlay.None;
        D.Base = basemap;
        D.Overlay = overlay;
        bool recolour = colors != D.Colors;
        D.Colors = colors;
        D.GoogleDarkMap = darkMap;
        MapsApp.Save();
        ApplyScheme();
        if (_osm && recolour) { OpenOsm(_autoOffline); return; } // the OpenStreetMap map's light or dark style
        if (layers) Navigate(MapsUrls.Layers(basemap, overlay, MapsUrls.ParseView(Source)));
    }

    /// <summary>A titled row of big choice buttons; the chosen one is filled.</summary>
    static FrameworkElement Segment<T>(string title, (T value, string label)[] options, Func<T> get, Action<T> set)
    {
        var s = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        var t = Ui.Text(title, 14, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(2, 4, 0, 8);
        s.Children.Add(t);
        var grid = new UniformGrid { Columns = options.Length };
        var buttons = new List<(T, GlassButton)>();
        void Mark() { foreach (var (v, b) in buttons) b.SetAccent(EqualityComparer<T>.Default.Equals(v, get())); }
        foreach (var (value, label) in options)
        {
            var b = new GlassButton(null, label) { Height = 60, Margin = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += () => { set(value); Mark(); };
            buttons.Add((value, b));
            grid.Children.Add(b);
        }
        Mark();
        s.Children.Add(grid);
        return s;
    }
}
