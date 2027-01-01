using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI;

public enum GridKind { Tiles, List, Column, Strip }

/// <summary>
/// The things in a folder as tiles, rows or a narrow column: choosing (click, ⌘, ⇧, a frame drawn around them, check marks
/// in selection mode), the keyboard, dragging. Only what is on screen exists.
/// </summary>
public sealed class FileGrid : Grid
{
    readonly AppPalette _p; readonly GridKind _kind; readonly VirtualGrid _v = new() { Pad = new(12, 4, 12, 24) }; readonly Canvas _over = new() { IsHitTestVisible = false }; readonly Grid _head = new(); readonly Dictionary<int, Cell> _cells = []; readonly Border _frame;
    List<Entry> _items = []; Dictionary<string, int> _at = []; int _cursor = -1, _anchor = -1; bool _picking; string _typed = ""; long _typedAt; bool _places; HashSet<string> _faint = [];
    public HashSet<string> Selected { get; private set; } = new(StringComparer.Ordinal);
    public IReadOnlyList<Entry> Items => _items;
    public List<Entry> Chosen => _items.Where(i => Selected.Contains(i.Path)).ToList();
    public Entry? Cursor => _cursor >= 0 && _cursor < _items.Count ? _items[_cursor] : null;
    public event Action? SelectionChanged; public event Action<SortBy>? SortTapped; public event Action<Entry>? Opened; public event Action<Entry?>? MenuWanted; public event Action<Entry, bool>? OpenAside; public event Action? Touched;
    /// <summary>Files are dragged away (with the press that started it).</summary>
    public event Action<PointerPressedEventArgs, List<Entry>>? DragOut;
    static double Tile => FilesApp.Settings.Files.TileSize; static double RowHeight => FilesApp.Settings.Roomy ? 48 : 36;
    /// <summary>The highlighted way in a column of folders above the current one.</summary>
    public string? Way { get; set; }
    /// <summary>These are things in the Trash; and what the date in the list is about.</summary>
    public bool InTrash { get; set; } public string DateName { get; set; } = "Date modified";
    /// <summary>How it is sorted (the headings show it).</summary>
    public SortBy Sort { get; set; } public bool Down_ { get; set; }
    List<(int Start, string Name, int Count)> _groups = []; public IReadOnlyList<(int Start, string Name, int Count)> Groups => _groups;

    public FileGrid(AppPalette p, GridKind kind)
    {
        _p = p; _kind = kind; RowDefinitions.Add(new(GridLength.Auto)); RowDefinitions.Add(new(GridLength.Star)); Background = Brushes.Transparent; Focusable = true; FocusAdorner = null; if (kind == GridKind.Column) _v.Pad = new(6, 4, 6, 12); if (kind == GridKind.Strip) { _v.Across = true; _v.Pad = new(12, 4, 12, 12); } SetRow(_v, 1); SetRow(_over, 1); Children.Add(_head); Children.Add(_v); Children.Add(_over); _v.Focusable = false;
        _frame = new Border { Background = Skin.AccentSoft, BorderBrush = p.AccentInk, BorderThickness = new(1), CornerRadius = new(3), IsVisible = false }; _over.Children.Add(_frame);
        AddHandler(PointerPressedEvent, Down, RoutingStrategies.Bubble); AddHandler(PointerMovedEvent, Moved); AddHandler(PointerReleasedEvent, Up); PointerCaptureLost += (_, _) => { _down = null; Lasso(false); };
        AddHandler(InputElement.PointerTouchPadGestureMagnifyEvent, (_, e) => { if (_kind != GridKind.Tiles) return; e.Handled = true; Zoom(Tile * (1 + e.Delta.X)); });
        KeyDown += Keys; TextInput += (_, e) => { if (e.Text is { Length: > 0 } t && !char.IsControl(t[0]) && !(t == " " && _typed == "")) { e.Handled = true; TypeTo(t); } };
        _v.SizeChanged += (_, _) => { if (_kind == GridKind.List) Head(); };
    }
    public void Zoom(double to) { to = Math.Clamp(to, 96, 240); if (Math.Abs(to - Tile) < 1) return; FilesApp.Settings.Files.TileSize = to; Fill(); }

    // ───────── what is shown ─────────

    /// <summary>Shows a list, keeping what is selected and still there.</summary>
    /// <param name="places">Things from different folders: say where each one is.</param>
    public void Show(List<Entry> items, bool places = false, double? scroll = null, List<(int Start, string Name, int Count)>? groups = null)
    {
        _groups = _kind == GridKind.Strip ? [] : groups ?? [];
        var cursor = Cursor?.Path; _items = items; _places = places; _at = new(items.Count, StringComparer.Ordinal); for (int i = 0; i < items.Count; i++) _at[items[i].Path] = i; int had = Selected.Count; Selected.RemoveWhere(s => !_at.ContainsKey(s)); _cursor = cursor is not null && _at.TryGetValue(cursor, out var c) ? c : -1; _anchor = _cursor;
        double y = scroll ?? _v.Offset.Y; Fill(); Dispatcher.UIThread.Post(() => _v.ScrollToVerticalOffset(y), DispatcherPriority.Loaded); if (had != Selected.Count) SelectionChanged?.Invoke();
    }
    Control GroupHead(int g)
    {
        var (_, name, n) = _groups[g]; var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(8, 0, 8, 7), Spacing = 8 }; r.Children.Add(Ui.Text(name, 14, _p.Text, FontWeight.SemiBold)); var c = Ui.Text(n.ToString("N0"), 12, _p.SubText); c.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(c); var b = new Border { Child = r, BorderBrush = _p.Line, BorderThickness = new(0, 0, 0, 1) }; AutomationProperties.SetName(b, $"{name}, {Words.Count(n)}"); AutomationProperties.SetHeadingLevel(b, 2); return b;
    }
    void Fill() { Head(); _cells.Clear(); _v.Groups(_groups.Select(g => g.Start).ToList(), GroupHead, 42); if (_kind == GridKind.Tiles) _v.Set(_items.Count, Build, w => w * 0.72 + 46, Tile, 8); else if (_kind == GridKind.Strip) _v.Set(_items.Count, Build, _ => 100, 92, 6); else _v.Set(_items.Count, Build, _ => _kind == GridKind.List ? RowHeight : Math.Max(36, RowHeight)); }
    public double Scroll => _v.Offset.Y;
    /// <summary>A size or tag became known.</summary>
    public void Update(Entry e) { if (_at.TryGetValue(e.Path, out var i) && _cells.TryGetValue(i, out var c)) c.Facts(); }
    public void Faint(IEnumerable<string> paths) { _faint = paths.ToHashSet(StringComparer.Ordinal); Paint(); }
    void Paint() { foreach (var c in _cells.Values) c.Paint(); }
    Control Build(int i) { var c = new Cell(this, _items[i], i); _cells[i] = c; c.DetachedFromVisualTree += (_, _) => { if (_cells.GetValueOrDefault(i) == c) _cells.Remove(i); }; return c; }

    bool Wide(int need) => _v.Bounds.Width > need; bool ShowKind => !_places && Wide(470 + 170 * Dates.Count); bool ShowSize => Wide(420); bool ShowPlace => _places && Wide(560);
    static readonly double[] Widths = [170, 84, 150];
    /// <summary>The dates there is room for; the one it's sorted by comes first when there isn't room for all that are wanted.</summary>
    List<SortBy> Dates { get { var m = FilesApp.Settings; var want = new List<SortBy> { SortBy.Date }; if (m.CreatedColumn || Sort == SortBy.Created) want.Add(SortBy.Created); if (m.AddedColumn || Sort == SortBy.Added) want.Add(SortBy.Added); int room = Math.Max(0, (int)((_v.Bounds.Width - 331 - (_places ? 60 : 0)) / 170)); return want.Count <= room ? want : want.OrderBy(w => w == Sort ? 0 : 1).Take(room).Order().ToList(); } }
    void Head()
    {
        _head.Children.Clear(); _head.ColumnDefinitions.Clear(); if (_kind != GridKind.List || _items.Count == 0) return; _head.Margin = new(12, 0, 12, 0); _head.Height = 36; int col = 0;
        void Add(string text, SortBy? by, GridLength w) { _head.ColumnDefinitions.Add(new(w)); bool on = by == Sort; var t = Ui.Text(text, 12, on ? _p.Text : _p.SubText, on ? FontWeight.SemiBold : FontWeight.Medium); var r = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; r.Children.Add(t); if (on) { var a = Ui.Icon(Down_ ? "sf:chevron.down" : "sf:chevron.up", 9, _p.Text); a.Margin = new(5, 0, 0, 0); r.Children.Add(a); } var b = new Border { Child = r, Background = Brushes.Transparent, Padding = new(col == 0 ? 44 : 6, 0, 0, 0) }; if (by is { } f) { Kit.Pressable(b, () => SortTapped?.Invoke(f)); AutomationProperties.SetName(b, "Sort by " + Order.Label(f)); b.ToolTip = "Sort by " + Order.Label(f).ToLowerInvariant(); } SetColumn(b, col++); _head.Children.Add(b); }
        Add("Name", SortBy.Name, GridLength.Star); if (ShowPlace) Add(InTrash ? "Was in" : "Where", null, new(200)); foreach (var x in Dates) Add(x == SortBy.Date ? DateName : Order.Label(x), x, new(Widths[0])); if (ShowSize) Add("Size", SortBy.Size, new(Widths[1])); if (ShowKind) Add("Kind", SortBy.Type, new(Widths[2]));
        _head.Children.Add(new Border { Height = 1, Background = _p.Line, VerticalAlignment = VerticalAlignment.Bottom, [ColumnSpanProperty] = col });
    }

    /// <summary>One thing: its picture, its name and what there is to say about it.</summary>
    sealed class Cell : Border
    {
        readonly FileGrid _g; public readonly Entry E; public readonly int I; readonly Image _pic = new() { Stretch = Stretch.Uniform }; readonly TextBlock _name; readonly TextBlock? _size; readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; readonly Border _check; bool _gone, _over;
        public Cell(FileGrid g, Entry e, int i)
        {
            _g = g; E = e; I = i; Background = Brushes.Transparent; CornerRadius = new(g._kind is GridKind.Tiles or GridKind.Strip ? 12 : 8); ClipToBounds = true; AutomationProperties.SetName(this, e.Shown); var p = g._p; _name = Ui.Text(e.Shown, 13, p.Text); _name.TextTrimming = TextTrimming.CharacterEllipsis; RenderOptions.SetBitmapInterpolationMode(_pic, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            _check = new Border { Width = 22, Height = 22, CornerRadius = new(11), BorderThickness = new(1.5), IsVisible = false }; int px;
            if (g._kind == GridKind.Tiles)
            {
                var d = new Grid { RowDefinitions = new("*,Auto,Auto"), Margin = new(8, 8, 8, 6) }; _name.TextAlignment = TextAlignment.Center; _name.TextWrapping = TextWrapping.Wrap; _name.MaxLines = 2; _name.Height = 34; _name.Margin = new(0, 6, 0, 0); SetRow(_name, 1); _dots.Height = 9; SetRow(_dots, 2); d.Children.Add(_pic); d.Children.Add(_name); d.Children.Add(_dots); _check.HorizontalAlignment = HorizontalAlignment.Left; _check.VerticalAlignment = VerticalAlignment.Top; d.Children.Add(_check); Child = d; px = Tile > 170 ? 512 : 256;
            }
            else if (g._kind == GridKind.Strip) { var d = new Grid { RowDefinitions = new("*,Auto"), Margin = new(6, 6, 6, 4) }; _name.TextAlignment = TextAlignment.Center; _name.FontSize = 11.5; _name.Margin = new(0, 4, 0, 0); SetRow(_name, 1); _dots.VerticalAlignment = VerticalAlignment.Bottom; d.Children.Add(_pic); d.Children.Add(_name); d.Children.Add(_dots); _check.HorizontalAlignment = HorizontalAlignment.Left; _check.VerticalAlignment = VerticalAlignment.Top; d.Children.Add(_check); Child = d; px = 256; }
            else
            {
                var d = new Grid(); void Col(GridLength w, Control c) { d.ColumnDefinitions.Add(new(w)); SetColumn(c, d.ColumnDefinitions.Count - 1); d.Children.Add(c); }
                _pic.Width = _pic.Height = RowHeight > 40 ? 30 : 22; _check.Margin = new(6, 0, 2, 0); var lead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; lead.Children.Add(_check); _pic.Margin = new(8, 0, 8, 0); lead.Children.Add(_pic); Col(GridLength.Auto, lead); var n = new DockPanel(); DockPanel.SetDock(_dots, Dock.Right); _dots.Margin = new(6, 0, 6, 0); n.Children.Add(_dots); n.Children.Add(_name); Col(GridLength.Star, n);
                TextBlock Sub(string t) { var x = Ui.Text(t, 12, p.SubText); x.TextTrimming = TextTrimming.CharacterEllipsis; x.Margin = new(6, 0, 6, 0); return x; }
                if (g._kind == GridKind.List) { if (g.ShowPlace) { var w = Sub(g.InTrash && e.From is null ? "Not noted" : Names.Shown(Spots.Short(Disk.Parent(e.From ?? e.Path)))); w.TextTrimming = TextTrimming.PrefixCharacterEllipsis; Col(new(200), w); } foreach (var x in g.Dates) Col(new(Widths[0]), Sub(Words.Date(Order.DateOf(e, x)))); if (g.ShowSize) Col(new(Widths[1]), _size = Sub("")); if (g.ShowKind) Col(new(Widths[2]), Sub(e.Type)); }
                else { var arrow = Ui.Icon("sf:chevron.right", 10, p.SubText); arrow.Margin = new(2, 0, 8, 0); arrow.IsVisible = e.IsFolder; Col(GridLength.Auto, arrow); }
                Child = d; px = 64;
            }
            if (e.Hidden) _pic.Opacity = 0.5; this.ToolTip = e.Shown.Length > 24 ? e.Shown : null; Facts(); Paint(); Picture(px); DetachedFromVisualTree += (_, _) => _gone = true; PointerEntered += (_, _) => { _over = true; Paint(); }; PointerExited += (_, _) => { _over = false; Paint(); };
        }
        async void Picture(int px) { if (Pictures.Ready(E, px) is { } r) { _pic.Source = r; return; } if (await Pictures.Icon(E, px) is { } i && _pic.Source is null) _pic.Source = i; if (_gone) return; await Task.Delay(60); if (!_gone && await Pictures.Thumb(E, px, () => !_gone) is { } t) _pic.Source = t; }
        public void Facts()
        {
            if (_size is not null) _size.Text = E.Size < 0 ? "–" : Words.Size(E.Size); _dots.Children.Clear(); for (int b = 0; b < 7; b++) if ((E.Tags & 1 << b) != 0) _dots.Children.Add(new Ellipse { Width = 9, Height = 9, Margin = new(1.5, 0), Fill = new SolidColorBrush(Files.Tags.Colours[b].Color) });
            foreach (var l in E.Labels.Take(2)) { var c = Ui.Icon("sf:tag", 10, _g._p.SubText); c.Margin = new(3, 0, 0, 0); c.ToolTip = l; _dots.Children.Add(c); } if (E.To.InCloud) { var c = Ui.Icon("sf:icloud", 11, _g._p.SubText); c.Margin = new(4, 0, 0, 0); c.ToolTip = "Only in iCloud: it's downloaded when it's opened or copied"; _dots.Children.Add(c); } if (E.Seen.Locked) { var c = Ui.Icon("sf:lock.fill", 10, _g._p.SubText); c.Margin = new(4, 0, 0, 0); _dots.Children.Add(c); }
        }
        public void Paint()
        {
            bool on = _g.Selected.Contains(E.Path), way = _g.Way == E.Path, target = _g._target == I; Background = target ? Skin.AccentSoft : on ? _g._p.IsLight ? OnLight : OnDark : way ? Skin.Pressed : _over ? Skin.Hover : Brushes.Transparent; BorderBrush = _g._p.AccentInk; BorderThickness = new(target || on && (_g._kind is GridKind.Tiles or GridKind.Strip) ? 1.5 : 0); _name.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            Opacity = _g._faint.Contains(E.Path) ? 0.45 : 1; _check.IsVisible = _g._picking; if (_g._picking) { _check.BorderBrush = on ? _g._p.AccentInk : _g._p.SubText; _check.Background = on ? _g._p.AccentInk : _g._p.Background; _check.Child = on ? Ui.Icon("sf:checkmark", 11, _g._p.Background) : null; } AutomationProperties.SetItemStatus(this, on ? "Selected" : "");
        }
        static readonly IBrush OnLight = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)), OnDark = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
    }

    // ───────── choosing ─────────

    /// <summary>Selection mode: a click puts a check mark on or takes it off (nothing opens), as with a finger on Windows.</summary>
    public bool Picking { get => _picking; set { if (_picking == value) return; _picking = value; Paint(); } }
    public void Select(IEnumerable<string> paths, bool show = false) { Selected = paths.Where(_at.ContainsKey).ToHashSet(StringComparer.Ordinal); if (Selected.Count > 0) { _cursor = _anchor = Selected.Min(s => _at[s]); if (show) Bring(_cursor); } Paint(); SelectionChanged?.Invoke(); }
    public void SelectAll() => Select(_items.Select(i => i.Path)); public void SelectNone() { if (Selected.Count == 0) return; Selected.Clear(); Paint(); SelectionChanged?.Invoke(); }
    void Put(int i, bool toggle, bool range)
    {
        if (i < 0 || i >= _items.Count) return; var p = _items[i].Path;
        if (range && _anchor >= 0) { if (!toggle) Selected.Clear(); for (int k = Math.Min(_anchor, i); k <= Math.Max(_anchor, i); k++) Selected.Add(_items[k].Path); } else if (toggle) { if (!Selected.Remove(p)) Selected.Add(p); _anchor = i; } else { Selected.Clear(); Selected.Add(p); _anchor = i; } _cursor = i; Paint(); SelectionChanged?.Invoke();
    }
    int Columns => _kind != GridKind.Tiles ? 1 : Math.Max(1, (int)((Math.Max(50, _v.Bounds.Width - _v.Pad.Left - _v.Pad.Right) + 8) / (Tile + 8)));
    void Bring(int i) { if (_kind == GridKind.Strip) { _v.ScrollToItem(i); return; } double top = _v.RowTop(i), h = _v.RowStep; if (h <= 0) { _v.ScrollToItem(i); return; } if (top < _v.Offset.Y) _v.ScrollToVerticalOffset(top - (_groups.Any(g => g.Start <= i && i < g.Start + Columns) ? 46 : 4)); else if (top + h > _v.Offset.Y + _v.Viewport.Height) _v.ScrollToVerticalOffset(top + h - _v.Viewport.Height + 4); }

    void Keys(object? _, KeyEventArgs e)
    {
        if (e.Handled || _items.Count == 0) return; bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift); if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return; int c = Columns, page = Math.Max(1, (int)(_v.Viewport.Height / Math.Max(1, _v.RowStep))) * c, to = _cursor;
        switch (e.Key) { case Key.Down: to = _cursor < 0 ? 0 : _v.Across ? _cursor + 1 : _v.Beside(_cursor, 1); break; case Key.Up: to = _cursor < 0 ? _items.Count - 1 : _v.Across ? _cursor - 1 : _v.Beside(_cursor, -1); break; case Key.Left when _kind is GridKind.Tiles or GridKind.Strip: to = _cursor < 0 ? 0 : _cursor - 1; break; case Key.Right when _kind is GridKind.Tiles or GridKind.Strip: to = _cursor + 1; break; case Key.Home: to = 0; break; case Key.End: to = _items.Count - 1; break; case Key.PageDown: to = Math.Min(_items.Count - 1, Math.Max(0, _cursor) + page); break; case Key.PageUp: to = Math.Max(0, _cursor - page); break; default: return; }
        e.Handled = true; if (to < 0 || to >= _items.Count) return; Put(to, false, shift); Bring(to);
    }
    public void Reveal(string path) { if (_at.TryGetValue(path, out var i)) Bring(i); }
    /// <summary>Selects the next (or previous) thing, for the preview.</summary>
    public bool Step(int by) { int to = _cursor + by; if (to < 0 || to >= _items.Count) return false; Put(to, false, false); Bring(to); return true; }
    void TypeTo(string t)
    {
        _typed = Environment.TickCount64 - _typedAt > 1000 ? t : _typed + t; _typedAt = Environment.TickCount64; int i = _items.FindIndex(x => x.Shown.StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase)); if (i < 0) i = _items.FindIndex(x => string.Compare(x.Shown, _typed, StringComparison.CurrentCultureIgnoreCase) > 0); if (i >= 0) { Put(i, false, false); Bring(i); }
    }

    // ───────── mouse, trackpad, finger ─────────

    PointerPressedEventArgs? _press; Point? _down; int _on = -1; bool _was, _later, _lasso; HashSet<string> _before = [];
    int Under(Point p) { foreach (var (i, c) in _cells) if (c.TranslatePoint(default, this) is { } o && new Rect(o, c.Bounds.Size).Contains(p)) return i; return -1; }
    void Down(object? _, PointerPressedEventArgs e)
    {
        var q = e.GetCurrentPoint(this); var p = q.Position; if (e.Source is Visual v && v.FindAncestorOfType<ScrollBar>(true) is not null || p.Y < _head.Bounds.Height) return; Focus(); Touched?.Invoke(); int i = Under(p); _on = i; bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (q.Properties.IsRightButtonPressed || q.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; if (i >= 0 && !Selected.Contains(_items[i].Path)) Put(i, false, false); else if (i < 0) SelectNone(); var it = i >= 0 ? _items[i] : null; _down = null; Dispatcher.UIThread.Post(() => MenuWanted?.Invoke(it)); return; }
        if (q.Properties.IsMiddleButtonPressed) { if (i >= 0 && _items[i].IsFolder) OpenAside?.Invoke(_items[i], false); return; } if (!q.Properties.IsLeftButtonPressed) return; e.Handled = true; _down = p; _press = e; _later = false; _was = i >= 0 && Selected.Contains(_items[i].Path);
        if (i < 0) { _before = cmd || shift || _picking ? [.. Selected] : []; if (_before.Count == 0) SelectNone(); return; }
        if (_picking && !shift) { _later = true; return; }
        if (e.ClickCount == 2 && !cmd && !shift) { _down = null; Opened?.Invoke(_items[i]); return; } if (_was && !cmd && !shift) { _later = true; return; } // it may be the start of dragging all of them
        Put(i, cmd, shift);
    }
    void Moved(object? _, PointerEventArgs e)
    {
        if (_down is not { } d) return; var p = e.GetPosition(this); if (!_lasso && Math.Abs(p.X - d.X) < 6 && Math.Abs(p.Y - d.Y) < 6) return;
        if (_on < 0) { if (e.Pointer.Type == PointerType.Touch) { _down = null; return; } _lasso = true; var r = new Rect(new(Math.Min(d.X, p.X), Math.Min(d.Y, p.Y)), new Point(Math.Max(d.X, p.X), Math.Max(d.Y, p.Y))); _frame.IsVisible = true; _frame.Width = r.Width; _frame.Height = r.Height; Canvas.SetLeft(_frame, r.X); Canvas.SetTop(_frame, r.Y - _head.Bounds.Height); var now = new HashSet<string>(_before, StringComparer.Ordinal); foreach (var c in _cells.Values) if (c.TranslatePoint(default, this) is { } o && new Rect(o, c.Bounds.Size).Deflate(_kind == GridKind.Tiles ? 10 : 2).Intersects(r)) now.Add(c.E.Path); if (!now.SetEquals(Selected)) { Selected = now; Paint(); SelectionChanged?.Invoke(); } return; }
        // A finger that wasn't on something already chosen is scrolling, never moving files.
        _down = null; if (e.Pointer.Type == PointerType.Touch && !_was || _press is not { } press || _on >= _items.Count) return; if (!Selected.Contains(_items[_on].Path)) { if (_picking) return; Put(_on, false, false); } DragOut?.Invoke(press, Chosen);
    }
    void Up(object? _, PointerReleasedEventArgs e) { if (e.InitialPressMouseButton != MouseButton.Left) return; if (_down is not null && _later && _on >= 0) Put(_on, _picking, false); _down = null; Lasso(false); }
    void Lasso(bool on) { _lasso = on; _frame.IsVisible = on; }

    // ───────── things dragged over it ─────────

    int _target = -1;
    /// <summary>The folder under a point (what is dragged would go into it); null: the folder shown.</summary>
    public Entry? Target(Point? at) { int i = at is { } p ? Under(p) : -1; if (i >= 0 && !_items[i].IsFolder) i = -1; if (i != _target) { _target = i; Paint(); } return i < 0 ? null : _items[i]; }
}
