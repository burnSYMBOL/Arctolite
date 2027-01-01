using System.Globalization;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The iPhone-style library grid: square thumbnails edge to edge with thin gaps, newest at the bottom, the month shown
/// at the top as you scroll, and pinch (or ⌘ + scroll, ⌘+ and ⌘−) to show more or fewer per row. Only the thumbnails on
/// screen exist, so libraries with tens of thousands of photos scroll smoothly.
/// </summary>
public sealed class PhotoGrid : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    const double GapPx = 2, Below = 96;   // room above the tab bar
    readonly Canvas _canvas = new();
    readonly Dictionary<int, Cell> _cells = new();
    readonly Stack<Cell> _pool = new();
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>();
    int _columns = 5, _focus = -1; double _cell, _pinch = 1, _wheel;

    /// <summary>Clicked a photo (its index, and the keys held).</summary>
    public event Action<int, KeyModifiers>? Opened;
    /// <summary>Right-clicked a photo.</summary>
    public event Action<int, Control>? MenuAsked;
    /// <summary>Pinched to a new number of photos per row.</summary>
    public event Action<int>? ColumnsChanged;
    /// <summary>The month at the top of the screen changed.</summary>
    public event Action<string>? MonthChanged;
    public Func<string, bool> IsFavorite { get; set; } = _ => false;
    /// <summary>How many stars a photo has (0: none).</summary>
    public Func<string, int> Stars { get; set; } = _ => 0;
    /// <summary>Picked: a check mark on the photo.</summary>
    public Func<string, bool> IsSelected { get; set; } = _ => false;
    /// <summary>Choosing photos: every photo shows an empty circle until it is picked.</summary>
    public bool Picking { get; set; }

    /// <summary>A photo is dragged with the mouse: out of the window, into Finder, a message…</summary>
    public Action<int, PointerPressedEventArgs>? Drag { get; set; }

    public PhotoGrid()
    {
        Content = _canvas; VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; Focusable = false; Background = Brushes.Transparent;
        _canvas.HorizontalAlignment = HorizontalAlignment.Left; _canvas.VerticalAlignment = VerticalAlignment.Top;
        ScrollChanged += (_, e) => { if (e.ExtentDelta == default && e.ViewportDelta == default) _atEnd = AtEnd; else if (_atEnd && !AtEnd) Dispatcher.UIThread.Post(() => { if (_atEnd) this.ScrollToBottom(); }, DispatcherPriority.Loaded); Realize(); };   // at the newest, it stays there when the window changes
        SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - _canvas.Width) > 0.5) Relayout(); else Realize(); };
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; Pinched(1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y)); });
        AutomationProperties.SetName(this, "Photos");
    }

    bool _atEnd; bool AtEnd => Offset.Y >= Extent.Height - Viewport.Height - 2;
    public int Columns { get => _columns; set { _columns = Math.Clamp(value, 2, 14); Relayout(); } }
    public IReadOnlyList<PhotoItem> Items => _items;
    internal int Live => _cells.Count; internal int Built => _cells.Count + _pool.Count;
    internal bool Loading => _cells.Values.Any(c => c.Waiting);
    /// <summary>The photo the arrow keys are on (−1: none).</summary>
    public int Focused { get => _focus; set { _focus = value < 0 ? -1 : Math.Min(value, _items.Count - 1); foreach (var c in _cells.Values) c.Ring = c.Index == _focus; if (_focus >= 0) ScrollIntoView(_focus); } }

    /// <summary>Shows these photos: at the newest (at the bottom, like the iPhone), or where the same photo was before.</summary>
    public void SetItems(IReadOnlyList<PhotoItem> items, bool scrollToEnd = true)
    {
        bool atEnd = scrollToEnd || Offset.Y >= Extent.Height - Viewport.Height - 2; var anchor = atEnd || _cell <= 0 || _items.Count == 0 ? null : _items[FirstVisible()].Path; double into = Offset.Y % (_cell + GapPx);
        var focus = _focus >= 0 && _focus < _items.Count ? _items[_focus].Path : null; _items = items; RecycleAll(); Size(); UpdateLayout();
        _atEnd = atEnd; if (atEnd) this.ScrollToBottom(); else if (anchor is not null && IndexOf(anchor) is var i and >= 0) this.ScrollToVerticalOffset(i / _columns * (_cell + GapPx) + into);
        _focus = focus is null ? -1 : IndexOf(focus); Realize();
    }
    public int IndexOf(string path) { for (int i = 0; i < _items.Count; i++) if (_items[i].Path == path) return i; return -1; }

    /// <summary>Redraws hearts and check marks.</summary>
    public void RefreshBadges() { foreach (var c in _cells.Values) Paint(c); }
    /// <summary>A photo's small picture is asked for again (it was turned or edited).</summary>
    public void Refresh(string path) { Thumbs.Forget(path); foreach (var c in _cells.Values) if (c.Item?.Path == path) { c.Let(); Paint(c); } }

    int FirstVisible() => _items.Count == 0 ? 0 : Math.Clamp((int)(Offset.Y / (_cell + GapPx)) * _columns, 0, _items.Count - 1);
    void Size()
    {
        double w = Math.Max(1, Bounds.Width); _cell = (w - GapPx * (_columns - 1)) / _columns; int rows = (_items.Count + _columns - 1) / _columns; _canvas.Width = w; _canvas.Height = rows * (_cell + GapPx) + Below;
    }
    /// <summary>New width or number per row: the photo in the middle stays in view.</summary>
    void Relayout()
    {
        if (Bounds.Width <= 0) return; bool end = Extent.Height <= Viewport.Height || Offset.Y >= Extent.Height - Viewport.Height - 2; int mid = _cell <= 0 ? 0 : (int)((Offset.Y + Viewport.Height / 2) / (_cell + GapPx)) * (_oldColumns > 0 ? _oldColumns : _columns); _oldColumns = _columns; RecycleAll(); Size();
        void Place() { if (end) this.ScrollToBottom(); else this.ScrollToVerticalOffset(mid / _columns * (_cell + GapPx) - Viewport.Height / 2 + _cell / 2); Realize(); }
        Realize(); Dispatcher.UIThread.Post(Place, DispatcherPriority.Loaded);
    }
    int _oldColumns;

    void Realize()
    {
        if (_items.Count == 0 || _cell <= 0) { RecycleAll(); return; } double view = Math.Max(Viewport.Height, Bounds.Height), step = _cell + GapPx; int spare = 2;
        int first = Math.Max(0, (int)(Offset.Y / step) - spare) * _columns, last = Math.Min(_items.Count - 1, ((int)((Offset.Y + view) / step) + spare + 1) * _columns - 1);
        List<int>? out_ = null; foreach (var i in _cells.Keys) if (i < first || i > last) (out_ ??= new()).Add(i); if (out_ is not null) foreach (var i in out_) { Recycle(_cells[i]); _cells.Remove(i); }
        for (int i = first; i <= last; i++)
        {
            if (_cells.ContainsKey(i)) continue; var c = _pool.Count > 0 ? _pool.Pop() : NewCell(); c.Index = i; c.Width = c.Height = _cell; Canvas.SetLeft(c, i % _columns * step); Canvas.SetTop(c, i / _columns * step); c.IsVisible = true; if (c.Parent is null) _canvas.Children.Add(c); _cells[i] = c; Paint(c);
        }
        var month = _items[FirstVisible()].Date.ToString("MMMM yyyy", CultureInfo.CurrentCulture); if (month != _month) { _month = month; MonthChanged?.Invoke(month); }
    }
    string _month = ""; public string Month => _items.Count == 0 ? "" : _month;

    Cell NewCell()
    {
        var c = new Cell { Cursor = Cursors.Hand }; Point? down = null; double from = 0; PointerPressedEventArgs? press = null;
        c.PointerPressed += (_, e) => { if (e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) { down = e.GetPosition(this); from = Offset.Y; press = e; } };
        c.PointerMoved += (_, e) => { if (press is not { } start || down is not { } d || Drag is null || e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) return; var p = e.GetPosition(this); if (Math.Abs(p.X - d.X) + Math.Abs(p.Y - d.Y) < 14 || c.Index < 0) return; press = null; down = null; Drag(c.Index, start); };
        c.PointerReleased += (_, e) =>
        {
            if (c.Index < 0) return; if (e.InitialPressMouseButton == MouseButton.Right || e.InitialPressMouseButton == MouseButton.Left && e.KeyModifiers == KeyModifiers.Control) { press = null; e.Handled = true; MenuAsked?.Invoke(c.Index, c); return; }
            if (e.InitialPressMouseButton != MouseButton.Left || down is not { } d) return; down = null; var p = e.GetPosition(this); if (Math.Abs(p.X - d.X) > 12 || Math.Abs(p.Y - d.Y) > 12 || Math.Abs(Offset.Y - from) > 4) return; e.Handled = true; Opened?.Invoke(c.Index, e.KeyModifiers);
        };
        c.PointerEntered += (_, _) => c.Hover = true; c.PointerExited += (_, _) => c.Hover = false; return c;
    }

    void Paint(Cell c)
    {
        var item = _items[c.Index]; bool same = ReferenceEquals(c.Item, item); c.Item = item; c.Favorite = IsFavorite(item.Path); c.Stars = Stars(item.Path); c.Picked = IsSelected(item.Path); c.Picking = Picking; c.Ring = c.Index == _focus; c.InvalidateVisual();
        AutomationProperties.SetName(c, (item.IsVideo ? "Video, " : "Photo, ") + item.Name + ", " + item.Date.ToString("D", CultureInfo.CurrentCulture) + (c.Stars > 0 ? $", {c.Stars} {(c.Stars == 1 ? "star" : "stars")}" : "")); AutomationProperties.SetItemStatus(c, c.Picked ? "Selected" : "");
        if (!same) { c.Moving = item.Motion is not null; LookForMotion(c, item); } if (same && c.Small is not null) return;
        int px = (int)(_cell * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 2) * 1.2); if (Thumbs.Take(item) is { } had) { c.Hold(had); if (had.Px >= Thumbs.Step(px)) return; }
        c.Want = item.Path; Thumbs.Get(item, px, () => c.Want == item.Path, s => { if (!ReferenceEquals(c.Item, item)) { Thumbs.Release(s); return; } c.Want = null; c.Hold(s); });
    }
    /// <summary>The LIVE badge: a paired video is known from the scan; a video inside the file is looked for in the background.</summary>
    static void LookForMotion(Cell c, PhotoItem item)
    {
        if (c.Moving || item.IsVideo || item.InCloud || !MotionPhoto.CanHaveMotion(item.Path)) return; if (MotionPhoto.Known(item.Path, out var live)) { c.Moving = live; return; }
        _ = Task.Run(() => { if (ReferenceEquals(c.Item, item) && MotionPhoto.EmbeddedOffset(item.Path) > 0) Dispatcher.UIThread.Post(() => { if (ReferenceEquals(c.Item, item)) { c.Moving = true; c.InvalidateVisual(); } }); });
    }

    void Recycle(Cell c) { c.IsVisible = false; c.Index = -1; c.Item = null; c.Hover = false; c.Let(); _pool.Push(c); }
    void RecycleAll() { foreach (var c in _cells.Values) Recycle(c); _cells.Clear(); }

    public void ScrollIntoView(int index)
    {
        if (_cell <= 0 || index < 0) return; double y = index / _columns * (_cell + GapPx), room = Viewport.Height - Below + 16; if (y < Offset.Y) this.ScrollToVerticalOffset(y); else if (y + _cell > Offset.Y + room) this.ScrollToVerticalOffset(y + _cell - room);
    }
    /// <summary>Puts the photo's row at the top.</summary>
    public void ScrollToRow(int index) { if (_cell <= 0 || index < 0) return; _atEnd = false; this.ScrollToVerticalOffset(index / _columns * (_cell + GapPx)); Realize(); }
    /// <summary>The photo's place on screen, for a menu.</summary>
    public Control? CellOf(int index) => _cells.GetValueOrDefault(index);

    // ───────── pinch for more or fewer photos per row ─────────

    void Pinched(double s) { if (!double.IsFinite(s) || s <= 0) return; _pinch *= s; if (_pinch > 1.2) { _pinch = 1; ChangeColumns(-1); } else if (_pinch < 0.83) { _pinch = 1; ChangeColumns(1); } }
    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0) return; e.Handled = true; _wheel += e.Delta.Y; if (Math.Abs(_wheel) < 0.9) return; ChangeColumns(_wheel > 0 ? -1 : 1); _wheel = 0;
    }
    public void ChangeColumns(int delta) { int c = Math.Clamp(_columns + delta, 2, 14); if (c == _columns) return; Columns = c; ColumnsChanged?.Invoke(c); }

    /// <summary>One photo of the grid, drawn as a whole (one control per photo keeps thousands of them light).</summary>
    public sealed class Cell : Control
    {
        static readonly IBrush Empty = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)).ToImmutable(), Shade = new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.FromArgb(0, 0, 0, 0), 0), new(Color.FromArgb(0x88, 0, 0, 0), 1) } }.ToImmutable(), Dark = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)).ToImmutable(), Light = new SolidColorBrush(Color.FromArgb(0x18, 255, 255, 255)).ToImmutable();
        public int Index = -1, Stars; public PhotoItem? Item; public bool Favorite, Picked, Picking, Moving; public Thumbs.Small? Small { get; private set; } internal volatile string? Want; public bool Waiting => Want is not null;
        bool _hover, _ring; public bool Hover { get => _hover; set { if (_hover != value) { _hover = value; InvalidateVisual(); } } } public bool Ring { get => _ring; set { if (_ring != value) { _ring = value; InvalidateVisual(); } } }
        public Cell() { RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality); }
        public void Hold(Thumbs.Small? s) { if (!ReferenceEquals(s, Small)) Thumbs.Release(Small); else if (s is not null) Thumbs.Release(s); Small = s; InvalidateVisual(); }
        public void Let() { Want = null; if (Small is not null) { Thumbs.Release(Small); Small = null; } }

        static void Icon(DrawingContext dc, string name, Rect r, IBrush fill) { if (Symbols.Picture(name, (int)Math.Ceiling(r.Width * 2)) is not { } p) return; using (dc.PushOpacityMask(new ImageBrush(p) { Stretch = Stretch.Fill }, r)) dc.FillRectangle(fill, r); }
        static FormattedText Words(string t, double size, IBrush b, FontWeight w) => new(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Skin.UiFont, FontStyle.Normal, w), size, b);
        public override void Render(DrawingContext dc)
        {
            var r = new Rect(Bounds.Size); dc.FillRectangle(Empty, r); if (Item is not { } item) return; bool tiny = r.Width < 90; double k = tiny ? 0.8 : 1;
            if (Small?.Picture is { } pic)
            {
                double w = pic.Size.Width, h = pic.Size.Height, s = Math.Min(w, h); using (dc.PushOpacity(Picked ? 0.7 : 1)) dc.DrawImage(pic, new Rect((w - s) / 2, (h - s) / 2, s, s), r);
            }
            else if (item.InCloud) Icon(dc, "icloud.and.arrow.down", Mid(r, 30 * k), Skin.SubText);
            else if (Small is not null || item.IsVideo) { Icon(dc, item.IsVideo ? "film" : "photo", Mid(r, 30 * k), Skin.SubText); if (!tiny) { var t = Words(Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant(), 11, Skin.SubText, FontWeight.SemiBold); dc.DrawText(t, new Point((r.Width - t.Width) / 2, r.Height / 2 + 20)); } }
            if (Hover) dc.FillRectangle(Light, r);
            if (Favorite || item.IsVideo || Stars > 0) dc.FillRectangle(Shade, new Rect(0, r.Height * 0.66, r.Width, r.Height * 0.34));
            if (Favorite) Icon(dc, "heart.fill", new Rect(6, r.Height - 6 - 15 * k, 15 * k, 15 * k), Brushes.White);
            if (Stars > 0) { double x = Favorite ? 6 + 20 * k : 6, s = 13 * k; if (r.Width >= 150) for (int i = 0; i < Stars; i++) Icon(dc, "star.fill", new Rect(x + i * (s + 1.5), r.Height - 7 - s, s, s), Brushes.White); else { Icon(dc, "star.fill", new Rect(x, r.Height - 7 - s, s, s), Brushes.White); if (!tiny) { var t = Words(Stars.ToString(CultureInfo.CurrentCulture), 11.5, Brushes.White, FontWeight.SemiBold); dc.DrawText(t, new Point(x + s + 3, r.Height - 6 - t.Height)); } } }
            if (item.IsVideo)
            {
                double right = r.Width - 6; if (Small is { Seconds: > 0 } v && !tiny) { var t = Words(PhotoLibrary.Length(v.Seconds), 11.5, Brushes.White, FontWeight.SemiBold); right -= t.Width; dc.DrawText(t, new Point(right, r.Height - 6 - t.Height)); right -= 4; }
                if (!Picking) Icon(dc, "play.fill", new Rect(right - 13 * k, r.Height - 6.5 - 13 * k, 13 * k, 13 * k), Brushes.White);
            }
            if (Moving && !tiny) { var t = Words("LIVE", 9.5, Brushes.White, FontWeight.Bold); dc.DrawRectangle(Dark, null, new Rect(5, 5, t.Width + 10, t.Height + 3), 5, 5); dc.DrawText(t, new Point(10, 6.5)); }
            if (Picked || Picking)
            {
                double d = tiny ? 18 : 24; var at = new Rect(r.Width - d - 6, 6, d, d); if (Picked) { dc.DrawEllipse(Skin.AccentBrush, new Pen(Brushes.White, 2), at.Center, d / 2, d / 2); Icon(dc, "checkmark", Mid(at, d * 0.62), Skin.OnAccent); } else dc.DrawEllipse(Dark, new Pen(Brushes.White, 1.5), at.Center, d / 2 - 1, d / 2 - 1);
            }
            if (Ring) { dc.DrawRectangle(null, new Pen(Brushes.Black, 5), r.Deflate(2.5)); dc.DrawRectangle(null, new Pen(Brushes.White, 3), r.Deflate(1.5)); }
        }
        static Rect Mid(Rect r, double s) => new(r.Center.X - s / 2, r.Center.Y - s / 2, s, s);
    }
}
