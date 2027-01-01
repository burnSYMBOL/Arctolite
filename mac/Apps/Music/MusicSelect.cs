using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

static class Chain { public static T With<T>(this T c, Action<T> with) { with(c); return c; } }

/// <summary>Several songs at once: picking them (⌘-click, ⇧-click or "Select"), the bar for what to do with them, and dragging them.</summary>
public sealed partial class MusicWindow
{
    /// <summary>The songs of the page on screen in their order, and the playlist they can be moved around in.</summary>
    sealed record PageSongs(IReadOnlyList<string> Paths, Playlist? List);
    PageSongs? _page; bool _picking; string? _pickedLast; KeyModifiers _mods; readonly HashSet<string> _picked = new(StringComparer.OrdinalIgnoreCase); readonly Border _pickBar = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 0, 16, 86), Height = 52, CornerRadius = new CornerRadius(26), Padding = new Thickness(18, 0, 8, 0), BorderThickness = new Thickness(1), BoxShadow = Ui.Shadow(18, 4, 0x38), IsVisible = false }; TextBlock _pickCount = new();
    internal IReadOnlyCollection<string> Picked => _picked;

    void BuildPickBar()
    {
        if (_pickBar.Parent is null) { Body.Children.Add(_pickBar); AddHandler(PointerPressedEvent, (_, e) => _mods = e.KeyModifiers, RoutingStrategies.Tunnel, true); AddHandler(PointerReleasedEvent, (_, e) => _mods = e.KeyModifiers, RoutingStrategies.Tunnel, true); AddHandler(KeyDownEvent, (_, e) => _mods = default, RoutingStrategies.Tunnel, true); }
        _pickBar.Background = P.Bar; _pickBar.BorderBrush = P.Line; var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; _pickCount = Ui.Text("", 14, P.Text, FontWeights.SemiBold); _pickCount.Margin = new Thickness(0, 0, 10, 0); row.Children.Add(_pickCount); GlassButton? more = null;
        void B(string glyph, string name, Action act) { var b = IconButton(glyph, name, () => { if (_picked.Count == 0) Toast("Pick some songs first: click them."); else act(); }, 38); b.SetForeground(P.Text); row.Children.Add(b); more = b; }
        B(G.Play, "Play the picked songs", () => PlayPaths(PickedPaths(), 0)); B(G.Next, "Play the picked songs next", () => { _player.PlayNext(PickedPaths()); Toast("Plays next"); EndPick(); }); B(G.Queue, "Add the picked songs to the queue", () => { _player.AddToQueue(PickedPaths()); Toast("Added to the queue"); EndPick(); }); B(G.Add, "Add the picked songs to a playlist", () => AddToPlaylist(PickedPaths()));
        B("sf:pencil", "Edit info of the picked songs", () => EditInfo(PickedPaths())); B(G.More, "More for the picked songs", () => ManyMenu(PickedPaths(), more)); var done = new GlassButton(null, "Done") { MinHeight = 38, Margin = new Thickness(6, 0, 0, 0) }; AutomationProperties.SetName(done, "Done picking"); done.Click += () => EndPick(); row.Children.Add(done); _pickBar.Child = row; CountPicks();
    }
    void CountPicks() { _pickCount.Text = _picked.Count == 0 ? "Click songs" : Songs(_picked.Count); _pickBar.IsVisible = _picking; Toasts.Margin = new Thickness(0, 0, 0, _picking ? 150 : 96); }

    /// <summary>The picked songs in the page's order.</summary>
    List<string> PickedPaths() => _page is { } p ? p.Paths.Where(_picked.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : _picked.ToList();
    void StartPick() { if (_picking) return; _picking = true; _picked.Clear(); _pickedLast = null; CountPicks(); Repaint(); }
    void EndPick(bool repaint = true) { if (!_picking) return; _picking = false; _picked.Clear(); _pickedLast = null; CountPicks(); if (repaint) Repaint(); }
    void Repaint() { if (_refreshSearch is { } r) r(); else KeepScroll(); }
    void RepaintRows() { CountPicks(); if (_refreshSearch is { } r) r(); else _liveList?.Refresh(); }
    void Pick_(string path) { StartPick(); _picked.Add(path); _pickedLast = path; RepaintRows(); }
    void PickAll() { if (_page is not { Paths.Count: > 0 } p) { Toast("Open a page with songs first."); return; } StartPick(); foreach (var x in p.Paths) _picked.Add(x); RepaintRows(); }

    /// <summary>A click on a song: it plays; with ⌘ or ⇧, or while picking, it's picked.</summary>
    void RowTap(string path, Action play)
    {
        bool cmd = _mods.HasFlag(KeyModifiers.Meta), shift = _mods.HasFlag(KeyModifiers.Shift); if (!_picking && !cmd && !shift) { play(); return; } StartPick(); var all = _page?.Paths;
        if (shift && all is not null && _pickedLast is { } last) { int a = -1, b = -1; for (int i = 0; i < all.Count; i++) { if (a < 0 && Words.Same(all[i], last)) a = i; if (b < 0 && Words.Same(all[i], path)) b = i; } if (a >= 0 && b >= 0) for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _picked.Add(all[i]); }
        else if (!_picked.Remove(path)) _picked.Add(path);
        _pickedLast = path; RepaintRows();
    }
    void RowMenu(string path, Action<List<MenuItemSpec>>? extra) { if (_picking && _picked.Contains(path) && _picked.Count > 1) ManyMenu(PickedPaths(), null); else SongMenu(path, null, extra: extra); }
    Control PickMark(string path) { bool on = _picked.Contains(path); var i = Ui.Icon(on ? "sf:checkmark.circle.fill" : "sf:circle", 19, on ? P.AccentInk : P.SubText); i.HorizontalAlignment = HorizontalAlignment.Left; return i; }
    void Dress(Border row, string path, int at)
    {
        if (_picking && _picked.Contains(path)) { var a = Skin.Accent; row.Background = new SolidColorBrush(Color.FromArgb(0x30, a.R, a.G, a.B)); AutomationProperties.SetItemStatus(row, "Selected"); } var list = _liveList; var pl = _page?.List;
        Draggable(row, () => _picking && _picked.Contains(path) ? PickedPaths() : [path], at, pl is { Smart: null } && at >= 0 && list is not null ? (list, pl.Paths.Count, (from, to) => MoveMany(pl, from, to)) : null);
    }

    /// <summary>What can be done with several songs (an artist, a genre, a page, the picked ones).</summary>
    void PageMenu(IReadOnlyList<string> paths, Control? anchor, string? title = null)
    {
        if (paths.Count == 0) { Toast("There are no songs here yet."); return; } var items = new List<MenuItemSpec> { new(G.Play, "Play", () => PlayPaths(paths, 0)), new(G.Shuffle, "Shuffle", () => PlayPaths(paths, -1)), new(G.Next, "Play Next", () => { _player.PlayNext(paths); Toast("Plays next"); }), new(G.Queue, "Add to Queue", () => { _player.AddToQueue(paths); Toast("Added to the queue"); }), new(G.Add, "Add to a Playlist…", () => AddToPlaylist(paths)), new("-", "-", null), new("sf:heart", "Favourite", () => SetFavourite(paths, true)), new("sf:star", "Rating…", () => RateMenu(paths, anchor)), new("sf:pencil", "Edit Info and Cover…", () => EditInfo(paths)) };
        if (_page is not null && title is null) items.Add(new("sf:checkmark.circle", "Select Songs", StartPick, Hint: "⌘-click")); ShowMenu(items, anchor, title ?? Songs(paths.Count));
    }
    void ManyMenu(List<string> paths, Control? anchor)
    {
        var items = new List<MenuItemSpec> { new(G.Shuffle, "Shuffle", () => PlayPaths(paths, -1)), new("sf:heart", "Favourite", () => SetFavourite(paths, true)), new("sf:heart.slash", "Not Favourites", () => SetFavourite(paths, false)), new("sf:star", "Rating…", () => RateMenu(paths, anchor)), new("sf:pencil", "Edit Info and Cover…", () => EditInfo(paths)), new("sf:checkmark.circle", "Select All", PickAll, Hint: "⌘A") };
        if (_page?.List is { Smart: null } pl) items.Add(new(G.Close, "Remove from the Playlist", () => { var was = pl.Paths.ToList(); pl.Paths.RemoveAll(x => paths.Contains(x, StringComparer.OrdinalIgnoreCase)); SaveSoon(); EndPick(); Toast($"Removed {Songs(paths.Count)}", "Undo", () => { pl.Paths = was; SaveSoon(); KeepScroll(); }); }));
        items.Add(new(G.Delete, "Move the Files to the Trash…", () => TrashSongs(paths), Danger: true)); ShowMenu(items, anchor, Songs(paths.Count));
    }

    /// <summary>Moves some songs of a playlist to before the song now at <paramref name="to"/>.</summary>
    void MoveMany(Playlist pl, List<int> from, int to) { var was = pl.Paths.ToList(); var moving = from.Where(i => i >= 0 && i < was.Count).Order().ToList(); if (moving.Count == 0) return; var take = moving.ToHashSet(); var rest = was.Where((_, i) => !take.Contains(i)).ToList(); rest.InsertRange(Math.Clamp(to - moving.Count(i => i < to), 0, rest.Count), moving.Select(i => was[i])); if (rest.SequenceEqual(was)) return; pl.Paths = rest; SaveSoon(); KeepScroll(); Toast("Moved", "Undo", () => { pl.Paths = was; SaveSoon(); KeepScroll(); }); }

    // ───────── dragging ─────────

    /// <summary>Lets songs be dragged with the mouse: to a playlist or the queue (a panel shows while dragging), or to another place in their own list.</summary>
    /// <param name="at">The row's place in the list.</param><param name="order">The list, how many rows it has, and moving rows (from which places, to before which).</param>
    internal void Draggable(Control row, Func<List<string>> what, int at = -1, (VirtualGrid Grid, int Count, Action<List<int>, int> Move)? order = null, bool tray = true)
    {
        Point? down = null; row.PointerPressed += (_, e) => down = e.Pointer.Type != PointerType.Touch && e.GetCurrentPoint(row).Properties.IsLeftButtonPressed ? e.GetPosition(row) : null; row.PointerReleased += (_, _) => down = null;
        row.PointerMoved += (_, e) => { if (down is not { } d || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return; var p = e.GetPosition(row); if (Math.Abs(p.X - d.X) <= 12 && Math.Abs(p.Y - d.Y) <= 12) return; down = null; StartDrag(e, what(), at, order, tray); };
    }

    void StartDrag(PointerEventArgs e, List<string> paths, int at, (VirtualGrid Grid, int Count, Action<List<int>, int> Move)? order, bool tray)
    {
        if (paths.Count == 0 || _small.IsVisible) return; Menu.Close(); var layer = new Canvas { Background = Brushes.Transparent, Cursor = Cursors.Hand }; Grid.SetRowSpan(layer, 9); Grid.SetColumnSpan(layer, 9); Root.Children.Add(layer); var spots = new List<(Border Box, Action Drop)>(); (Border Box, Action Drop)? over = null; int to = -1; bool done = false;
        var ghost = new Border { Background = Skin.AccentBrush, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6), IsHitTestVisible = false, BoxShadow = Ui.Shadow(12, 3, 0x40), Child = Ui.Text(paths.Count == 1 ? Library.Find(paths[0])?.Title ?? Path.GetFileNameWithoutExtension(paths[0]) : Songs(paths.Count), 13, Skin.OnAccent, FontWeights.SemiBold), MaxWidth = 260 };
        var line = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = Skin.AccentBrush, IsVisible = false, IsHitTestVisible = false }; layer.Children.Add(line);
        if (tray)
        {
            var list = new StackPanel { Spacing = 4 }; void Spot(string glyph, string name, Action drop) { var r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0) }; r.Children.Add(Ui.Icon(glyph, 14, P.AccentInk)); var t = Ui.Text(name, 14, P.Text); t.Margin = new Thickness(10, 0, 0, 0); t.MaxWidth = 170; r.Children.Add(t); var b = new Border { Height = 40, CornerRadius = new CornerRadius(10), Child = r, Background = Brushes.Transparent }; AutomationProperties.SetName(b, "Drop on " + name); list.Children.Add(b); spots.Add((b, drop)); }
            var cap = Ui.Text("Drop on", 13, P.SubText, FontWeights.SemiBold); cap.Margin = new Thickness(10, 4, 0, 4); list.Children.Add(cap); Spot(G.Next, "Play Next", () => { _player.PlayNext(paths); Toast("Plays next"); }); Spot(G.Queue, "Add to Queue", () => { _player.AddToQueue(paths); Toast("Added to the queue"); }); Spot("sf:heart", "Favourites", () => SetFavourite(paths, true)); Spot(G.Add, "New Playlist…", () => NewPlaylist(paths));
            foreach (var pl in Settings.Playlists.Where(p => p.Smart is null && p != _page?.List).Reverse().Take(Math.Max(1, (int)((Bounds.Height - 330) / 44)))) Spot(G.List, pl.Name, () => AddTo(pl, paths));
            var box = new Border { Width = 240, Background = P.Bar, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(8), Child = list, BoxShadow = Ui.Shadow(24, 6, 0x50) }; Canvas.SetRight(box, 14); Canvas.SetTop(box, 60); layer.Children.Add(box);
        }
        layer.Children.Add(ghost); var pointer = e.Pointer; var scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; double speed = 0; Point last = e.GetPosition(layer); scroll.Tick += (_, _) => { if (order is { } o) { o.Grid.ScrollToVerticalOffset(o.Grid.Offset.Y + speed); Move(last); } };
        void Move(Point p)
        {
            last = p; Canvas.SetLeft(ghost, p.X + 12); Canvas.SetTop(ghost, p.Y + 10); (Border, Action)? hit = null; foreach (var s in spots) if (s.Box.TranslatePoint(default, layer) is { } c && new Rect(c, s.Box.Bounds.Size).Contains(p)) hit = s;
            if (hit?.Item1 != over?.Box) { if (over is { } o) o.Box.Background = Brushes.Transparent; if (hit is { } h) h.Item1.Background = P.CardHover; over = hit; } to = -1; line.IsVisible = false; double want = 0;
            if (over is null && order is { } l && l.Grid.TranslatePoint(default, layer) is { } g && new Rect(g, l.Grid.Bounds.Size).Contains(p))
            {
                double first = l.Grid.RowTop(0), high = Math.Max(1, l.Grid.RowTop(1) - first), y = p.Y - g.Y + l.Grid.Offset.Y; if (y > first - high) { to = Math.Clamp((int)Math.Round((y - first) / high), 0, l.Count); double ly = g.Y + first + to * high - l.Grid.Offset.Y; line.IsVisible = ly > g.Y; line.Width = Math.Max(40, l.Grid.Bounds.Width - l.Grid.Pad.Left - l.Grid.Pad.Right); Canvas.SetLeft(line, g.X + l.Grid.Pad.Left); Canvas.SetTop(line, ly - 2); }
                want = p.Y - g.Y < 50 ? -14 : g.Y + l.Grid.Bounds.Height - p.Y < 90 ? 14 : 0;
            }
            speed = want; if (want == 0) scroll.Stop(); else if (!scroll.IsEnabled) scroll.Start();
        }
        void End(bool ok)
        {
            if (done) return; done = true; scroll.Stop(); Root.Children.Remove(layer); if (!ok) return; if (over is { } o) { o.Drop(); if (_picking) EndPick(); return; } if (to < 0 || order is not { } l) return;
            var from = tray && _picking && _page is { List: not null } p && at >= 0 && at < p.Paths.Count && _picked.Contains(p.Paths[at]) ? Enumerable.Range(0, p.Paths.Count).Where(i => _picked.Contains(p.Paths[i])).ToList() : [at]; if (from is [var one] && (to == one || to == one + 1)) return; if (!tray && from[0] < to) to--; /* (the queue wants the place it ends up at) */ l.Move(from, to);
        }
        layer.PointerMoved += (_, a) => Move(a.GetPosition(layer)); layer.PointerReleased += (_, a) => { a.Handled = true; Move(a.GetPosition(layer)); End(true); a.Pointer.Capture(null); }; layer.PointerCaptureLost += (_, _) => End(false); pointer.Capture(layer); Move(last);
    }
    void AddTo(Playlist pl, IReadOnlyList<string> paths) { pl.Paths.AddRange(paths); SaveSoon(); Toast($"Added to “{pl.Name}”", "Undo", () => { if (pl.Paths.Count >= paths.Count) pl.Paths.RemoveRange(pl.Paths.Count - paths.Count, paths.Count); SaveSoon(); Repaint(); }); }
}
