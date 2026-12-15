using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>What widgets need from the launcher.</summary>
public sealed class WidgetEnv
{
    public required Func<AppSettings> Settings { get; init; }
    /// <summary>Apply and save (re-lays out widgets).</summary>
    public required Action Save { get; init; }
    /// <summary>Save only (typing in a note).</summary>
    public required Action SaveQuietly { get; init; }
    public required SheetHost Sheets { get; init; }
    public required Action<string, string?, Action?> ShowToast { get; init; }
    public required Action<string?, IReadOnlyList<MenuItemSpec>, Rect> Menu { get; init; }
    public required Func<int> Page { get; init; }
    public required Func<int> PageCount { get; init; }
    public required FrameworkElement Root { get; init; }
    public required Func<Window> Owner { get; init; }
    public required Func<bool> LauncherVisible { get; init; }
    public void Toast(string message) => ShowToast(message, null, null);
    /// <summary>A message that also reaches you when Arctolite Launch is tucked away (Windows notification).</summary>
    public required Action<string, string> Notify { get; init; }
    /// <summary>Where a dragged widget's picture is drawn (edit mode).</summary>
    public Canvas? DragLayer { get; init; }
    /// <summary>Starts edit mode on Home (jiggle).</summary>
    public Action? StartEditing { get; init; }
    /// <summary>Tucks the launcher away (before opening something of Windows' own, like the Widgets board).</summary>
    public Action? HideLauncher { get; init; }
}

/// <summary>
/// Widgets beside the apps on Home, like iOS: small, medium or large; on the left or right; on every page or one page.
/// Touch and hold (or right-click) a widget for its customize sheet. Settings › Appearance › Widgets adds more.
/// </summary>
public sealed class WidgetManager
{
    public const double Unit = 146, Gap = 10, ColumnWidth = Unit * 2 + Gap;

    readonly WidgetEnv _env;
    readonly Dictionary<string, WidgetView> _views = new();
    readonly WrapPanel _leftPanel = new() { Width = ColumnWidth + Gap }, _rightPanel = new() { Width = ColumnWidth + Gap };
    /// <summary>The columns: above the dock, scrolling with a rubber band when the widgets don't fit (3.19.1).</summary>
    internal readonly ElasticColumn Left, Right;
    /// <summary>Space kept free for the widgets beside the apps (the widgets themselves float over the window, down to the top of the dock, and scroll when they need more room).</summary>
    public readonly Border LeftSpace = new(), RightSpace = new();
    public double LeftWidth => LeftSpace.Width;
    /// <summary>Widget room on a side with no widgets, which the apps may use.</summary>
    public double FreeLeft { get; private set; }
    public double FreeRight { get; private set; }
    public double RightWidth => RightSpace.Width;
    /// <summary>Widgets are showing in the right column (3.8's default has none: the search bar then fills the top bar's free room).</summary>
    public bool HasRightWidgets { get; private set; }
    /// <summary>Raised when the space the widgets take changed (the dock keeps clear of it).</summary>
    public event Action? SpaceChanged;
    bool _twoColumns;
    double _w, _h;

    public WidgetManager(WidgetEnv env)
    {
        _env = env;
        Left = Column(_leftPanel, new Thickness(LeftEdge, 10, 0, 10));
        Right = Column(_rightPanel, new Thickness(0, 10, RightEdge, 10));
        Left.HorizontalAlignment = HorizontalAlignment.Left;
        Right.HorizontalAlignment = HorizontalAlignment.Right;
        // A press that turns into a scroll, or a customise sheet opening, settles the other one.
        Left.PanStarted += CancelHolds;
        Right.PanStarted += CancelHolds;
        CustomizeOpened += () => { Left.CancelPress(); Right.CancelPress(); };
        LeftSpace.Width = RightSpace.Width = 0;
    }

    /// <summary>The columns' distance from the screen's left and right edges (to the cards).</summary>
    const double LeftEdge = 28, RightEdge = 18;
    /// <summary>
    /// 3.15: room kept round the cards inside each column (the accent glow's reach), so a card's glow isn't cut off by
    /// the column's viewport on any side; the column's margin is that much less (see <see cref="Place"/>), so the cards
    /// don't move. The room is transparent and takes no input.
    /// </summary>
    static double GlowRoom => Arctolite.Core.Tints.AccentGlowLogic.Room;

    static ElasticColumn Column(WrapPanel panel, Thickness margin) =>
        new(new Border { Padding = new Thickness(GlowRoom), Child = panel }, GlowRoom) { Margin = margin, Visibility = Visibility.Collapsed };

    void CancelHolds() { foreach (var v in _views.Values) v.CancelHold(); }

    internal WidgetEnv Env => _env;
    internal WidgetSettings W => _env.Settings().Widgets;

    /// <summary>Window size or settings changed.</summary>
    public void Configure(double windowWidth, double windowHeight)
    {
        _w = windowWidth; _h = windowHeight;
        Rebuild();
    }

    /// <summary>Only widgets shown on one page need a rebuild when the page changes (no churn while swiping otherwise).</summary>
    public void PageChanged() { if (W.Items.Any(i => i.Page is not null)) Rebuild(); }

    /// <summary>Shows the right widgets in each column for the current page and window size.</summary>
    public void Rebuild()
    {
        var w = W;
        Left.LayoutTransform = Right.LayoutTransform = new ScaleTransform(w.Scale, w.Scale);
        PlaceColumns();
        double colW = (ColumnWidth + Gap) * w.Scale + 40;
        bool any = w.Enabled && w.Items.Count > 0 && _w >= 900 && _h >= 560;
        // Both columns when there's room for them and the apps; otherwise everything goes in the left one.
        _twoColumns = _w - 2 * colW >= 560;
        bool hasLeft = any && w.Items.Any(i => i.Side == WidgetSide.Left || !_twoColumns);
        bool hasRight = any && _twoColumns && w.Items.Any(i => i.Side == WidgetSide.Right);
        bool rightChanged = HasRightWidgets != hasRight;
        HasRightWidgets = hasRight;
        Left.Visibility = hasLeft ? Visibility.Visible : Visibility.Collapsed;
        Right.Visibility = hasRight ? Visibility.Visible : Visibility.Collapsed;
        // (The cards' own space: the glow room round them overlaps the screen edge and the apps' gap, as glows do.)
        double lw = hasLeft ? (ColumnWidth + Gap) * w.Scale + LeftEdge : 0;
        double rw = hasRight ? (ColumnWidth + Gap) * w.Scale + RightEdge : 0;
        // A side without widgets is free for apps (extra columns there; the rest of the grid stays centred on the
        // screen), or, if you prefer, kept empty so the apps are exactly centred.
        double oldFreeL = FreeLeft, oldFreeR = FreeRight;
        double freeL, freeR;
        (lw, rw, freeL, freeR) = WidgetDefaults.ColumnSpace(lw, rw, _twoColumns, w.KeepAppsCentered);
        FreeLeft = freeL; FreeRight = freeR;
        bool changed = rightChanged || Math.Abs(LeftSpace.Width - lw) > 0.5 || Math.Abs(RightSpace.Width - rw) > 0.5 || double.IsNaN(LeftSpace.Width)
            || Math.Abs(oldFreeL - FreeLeft) > 0.5 || Math.Abs(oldFreeR - FreeRight) > 0.5;
        LeftSpace.Width = lw; RightSpace.Width = rw;
        if (changed) SpaceChanged?.Invoke();

        int page = _env.Page();
        var shown = any ? w.Items.Where(i => i.Page is null || i.Page == page).ToList() : new();
        Fill(_leftPanel, shown.Where(i => i.Side == WidgetSide.Left || !_twoColumns));
        Fill(_rightPanel, _twoColumns ? shown.Where(i => i.Side == WidgetSide.Right) : Enumerable.Empty<WidgetItem>());
        if (shown.Any(i => i.Kind == WidgetKind.Weather)) WeatherState.RefreshIfStale(w);
        // Forget widgets that were removed.
        foreach (var id in _views.Keys.Where(id => w.Items.All(i => i.Id != id)).ToList()) { _views[id].Removed(); _views.Remove(id); }
    }

    double _leftInset, _rightInset;

    /// <summary>
    /// 3.20.1: how far up from the widget layer's bottom each column's viewport must stop, worked out by the launcher from
    /// the dock's and bottom search bar's real rectangles (Core <c>WidgetColumnSpace.BottomInset</c>): 0 when nothing at
    /// the bottom overlaps that column sideways, so it runs down to the screen's bottom margin.
    /// </summary>
    public void SetBottomInsets(double left, double right)
    {
        if (!Arctolite.Core.Layout.WidgetColumnSpace.Changed(_leftInset, left) && !Arctolite.Core.Layout.WidgetColumnSpace.Changed(_rightInset, right)) return;
        _leftInset = double.IsFinite(left) ? Math.Max(0, left) : 0;
        _rightInset = double.IsFinite(right) ? Math.Max(0, right) : 0;
        PlaceColumns();
    }

    void PlaceColumns()
    {
        var w = W;
        // At the bottom, at least the glow room (the column's clear glow band), and above anything it overlaps.
        Place(Left, LeftEdge, w.LeftTop, 0, Math.Max(w.LeftBottom, GlowRoom * w.Scale), w.Scale, _leftInset);
        Place(Right, 0, w.RightTop, RightEdge, Math.Max(w.RightBottom, GlowRoom * w.Scale), w.Scale, _rightInset);
    }

    /// <summary>The cards' span across the screen (the column less its glow room), in <paramref name="ancestor"/>'s coordinates.</summary>
    internal (double Left, double Right)? CardSpan(ElasticColumn col, Visual ancestor)
    {
        if (!col.IsVisible || col.ActualWidth <= 1) return null;
        try
        {
            var r = col.TransformToAncestor(ancestor).TransformBounds(new Rect(col.RenderSize));
            double g = GlowRoom * W.Scale;
            return r.Width > 2 * g ? (r.Left + g, r.Right - g) : (r.Left, r.Right);
        }
        catch (InvalidOperationException) { return null; } // not in that visual tree (yet)
    }

    /// <summary>A column's margin for cards at these distances, less the glow room round them (scaled with the widgets).</summary>
    static void Place(FrameworkElement col, double left, double top, double right, double bottom, double scale, double minBottom)
    {
        var (l, t, r, b) = WidgetDefaults.GlowRoomMargin(left, top, right, bottom, GlowRoom, scale);
        var m = new Thickness(l, t, r, Math.Max(b, minBottom));
        if (col.Margin != m) col.Margin = m;
    }

    bool _editing, _wiggle = true;

    /// <summary>Edit mode on Home: widgets jiggle and can be dragged to the other side, reordered or removed.</summary>
    public void SetEditing(bool on, bool wiggle)
    {
        _editing = on;
        _wiggle = wiggle;
        if (!on) CancelDrag();
        Left.PanEnabled = Right.PanEnabled = !on;
        foreach (var v in _views.Values) v.SetEditing(on, wiggle);
    }

    // ───────── dragging in edit mode ─────────

    WidgetView? _drag;
    Point _dragDown, _grab;
    bool _dragging;
    FrameworkElement? _ghost;
    readonly Border _marker = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.AccentBrush, IsHitTestVisible = false };

    internal void DragStart(WidgetView v, Point p)
    {
        if (!_editing) return;
        CancelDrag();
        _drag = v;
        _dragDown = p;
        _dragging = false;
    }

    internal void DragMove(Point p)
    {
        if (_drag is null || _env.DragLayer is not { } layer) return;
        double s = W.Scale;
        if (!_dragging)
        {
            if ((p - _dragDown).Length < 8) return;
            _dragging = true;
            try { _grab = _drag.TranslatePoint(new Point(), _env.Root); } catch { _grab = p; }
            _ghost = EditMode.Ghost(_drag.Face, s * 1.04);
            layer.Children.Add(_ghost);
            if (_marker.Parent is null) layer.Children.Add(_marker);
            _drag.Opacity = 0.35;
        }
        if (_ghost is not null)
        {
            double w = _ghost.Width, h = _ghost.Height;
            // The ghost scales around its middle: shift it so it starts where the widget was picked up.
            double gs = s * 1.04;
            Canvas.SetLeft(_ghost, _grab.X + p.X - _dragDown.X - w / 2 + gs * w / 2);
            Canvas.SetTop(_ghost, _grab.Y + p.Y - _dragDown.Y - h / 2 + gs * h / 2);
        }
        var (side, before) = Target(p);
        var panel = PanelFor(side);
        // Near the column's top or bottom: scroll it so every place can be reached.
        var col = panel == _leftPanel ? Left : Right;
        try { col.Nudge(_env.Root.TranslatePoint(p, col).Y); } catch (InvalidOperationException) { }
        // The cards' own area (the panel inside the column's glow room).
        Rect colRect;
        try { colRect = panel.TransformToAncestor(_env.Root).TransformBounds(new Rect(panel.RenderSize)); }
        catch { return; }
        double y;
        if (before is not null && _views.TryGetValue(before.Id, out var bv) && bv.Parent == panel)
            y = bv.TransformToAncestor(_env.Root).TransformBounds(new Rect(bv.RenderSize)).Top - (W.VerticalGap / 2 + 2) * s; // in the middle of the gap
        else
        {
            var last = panel.Children.OfType<WidgetView>().LastOrDefault(x => x != _drag);
            y = last is null ? colRect.Top : last.TransformToAncestor(_env.Root).TransformBounds(new Rect(last.RenderSize)).Bottom + 3 * s;
        }
        _marker.Width = ColumnWidth * s;
        Canvas.SetLeft(_marker, colRect.Left);
        Canvas.SetTop(_marker, y);
        _marker.Visibility = Visibility.Visible;
    }

    WrapPanel PanelFor(WidgetSide side) => side == WidgetSide.Left || !_twoColumns ? _leftPanel : _rightPanel;

    /// <summary>The side (by which half of the screen the finger is in) and the widget it goes in front of.</summary>
    (WidgetSide side, WidgetItem? before) Target(Point p)
    {
        var side = !_twoColumns ? (_drag?.Item.Side ?? WidgetSide.Left) : p.X < _env.Root.ActualWidth / 2 ? WidgetSide.Left : WidgetSide.Right;
        foreach (var v in PanelFor(side).Children.OfType<WidgetView>())
        {
            if (v == _drag) continue;
            Rect r;
            try { r = v.TransformToAncestor(_env.Root).TransformBounds(new Rect(v.RenderSize)); } catch { continue; }
            if (p.Y < r.Top || (p.Y < r.Bottom && p.X < r.Left + r.Width / 2)) return (side, v.Item);
        }
        return (side, null);
    }

    internal void DragEnd(Point p)
    {
        var v = _drag;
        bool moved = _dragging;
        var (side, before) = moved ? Target(p) : default;
        CancelDrag();
        if (v is null || !moved) return;
        var live = W.Items;
        int from = live.FindIndex(x => x.Id == v.Item.Id);
        if (from < 0) return;
        var item = live[from];
        live.RemoveAt(from);
        item.Side = side;
        int at;
        if (before is not null && live.FindIndex(x => x.Id == before.Id) is var b and >= 0) at = b;
        else
        {
            // After the last widget showing in that column.
            int page = _env.Page();
            int last = live.FindLastIndex(x => (x.Side == side || !_twoColumns) && (x.Page is null || x.Page == page));
            at = last < 0 ? live.Count : last + 1;
        }
        live.Insert(Math.Clamp(at, 0, live.Count), item);
        _env.SaveQuietly();
        Rebuild();
    }

    internal void DragCancel(WidgetView v) { if (_drag == v) CancelDrag(); }

    void CancelDrag()
    {
        if (_drag is not null) _drag.Opacity = 1;
        _drag = null;
        _dragging = false;
        if (_ghost?.Parent is Panel gp) gp.Children.Remove(_ghost);
        _ghost = null;
        if (_marker.Parent is Panel mp) mp.Children.Remove(_marker);
    }

    /// <summary>The minus badge or the menu: take a widget off Home (with Undo).</summary>
    internal void Remove(WidgetItem item)
    {
        var info = Info(item.Kind);
        int at = W.Items.FindIndex(x => x.Id == item.Id);
        if (at < 0) return;
        W.Items.RemoveAt(at);
        _env.SaveQuietly();
        Rebuild();
        _env.ShowToast($"{info.Name} removed", "Undo", () =>
        {
            var live = W.Items;
            if (live.Any(x => x.Id == item.Id)) return;
            live.Insert(Math.Clamp(at, 0, live.Count), item);
            _env.SaveQuietly();
            Rebuild();
        });
    }

    void Fill(WrapPanel panel, IEnumerable<WidgetItem> items)
    {
        panel.Children.Clear();
        foreach (var item in items)
        {
            if (!_views.TryGetValue(item.Id, out var v) || v.Item.Kind != item.Kind)
            {
                v = Create(item);
                _views[item.Id] = v;
            }
            v.Item = item;
            if (v.Parent is Panel old) old.Children.Remove(v);
            v.ApplySize();
            v.SetEditing(_editing, _wiggle);
            panel.Children.Add(v);
        }
    }

    /// <summary>
    /// A live widget for a draft item that isn't on Home yet (the gallery's preview, 3.10): drawn like the real one,
    /// but not touchable (no hold menu, no edit shield) and not ticked by Home (the gallery ticks it while it shows).
    /// </summary>
    internal WidgetView CreatePreview(WidgetItem draft)
    {
        var v = Create(draft);
        v.IsHitTestVisible = false;
        v.Focusable = false;
        v.ApplySize();
        return v;
    }

    WidgetView Create(WidgetItem item) => item.Kind switch
    {
        WidgetKind.Calendar => new CalendarWidget(this, item),
        WidgetKind.Weather => new WeatherWidget(this, item),
        WidgetKind.Notes => new NotesWidget(this, item),
        WidgetKind.NowPlaying => new NowPlayingWidget(this, item),
        WidgetKind.Clock => new ClockWidget(this, item),
        WidgetKind.WorldClock => new WorldClockWidget(this, item),
        WidgetKind.Calculator => new CalculatorWidget(this, item),
        WidgetKind.SystemMonitor => new SystemMonitorWidget(this, item),
        WidgetKind.Battery => new BatteryWidget(this, item),
        WidgetKind.Photos => new PhotosWidget(this, item),
        WidgetKind.Puzzle => new PuzzleWidget(this, item),
        WidgetKind.BluetoothBattery => new BluetoothBatteryWidget(this, item),
        WidgetKind.Countdown => new CountdownWidget(this, item),
        WidgetKind.Rainmeter => new RainmeterWidget(this, item),
        WidgetKind.WindowsWidgets => new WindowsWidgetsWidget(this, item),
        WidgetKind.Charging => new ChargingWidget(this, item),
        _ => new TimerWidget(this, item),
    };

    /// <summary>Every second while the launcher is open.</summary>
    public void Tick()
    {
        var now = DateTime.Now;
        bool open = _env.LauncherVisible();
        foreach (var v in _views.Values.ToList())
        {
            // A running timer keeps counting (and rings) even when Home is hidden or it's on another page.
            if (!(open && v.IsVisible) && !(v is TimerWidget { IsRunning: true })) continue;
            try { v.Tick(now); } catch (Exception ex) { Log.Warn("Widget tick: " + ex.Message); }
        }
    }

    /// <summary>Settings that change how widgets look (calendar colour, theme) were changed.</summary>
    public void RefreshAll() { foreach (var v in _views.Values) v.Refresh(); }

    // ───────── catalogue ─────────

    public sealed record Kind(WidgetKind Id, string Name, string Description, string Glyph, WidgetSize DefaultSize, WidgetSize[] Sizes);

    static readonly WidgetSize[] AllSizes = { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large };

    public static readonly IReadOnlyList<Kind> Catalogue = new Kind[]
    {
        new(WidgetKind.Calendar, "Calendar", "Today and the month at a glance", "", WidgetSize.Large, AllSizes),
        new(WidgetKind.Weather, "Weather", "Temperature, conditions and the next days", "", WidgetSize.Medium, AllSizes),
        new(WidgetKind.Notes, "Sticky Note", "A quick note that stays on Home", "", WidgetSize.Medium, AllSizes),
        new(WidgetKind.NowPlaying, "Now Playing", "Spotify, YouTube and more: play, pause, skip, stop", "", WidgetSize.Medium, AllSizes),
        new(WidgetKind.Clock, "Clock", "A classic clock face", "", WidgetSize.Small, AllSizes),
        new(WidgetKind.WorldClock, "World Clock", "The time in other cities", "", WidgetSize.Medium, AllSizes),
        new(WidgetKind.Calculator, "Calculator", "A pocket calculator", "", WidgetSize.Large, new[] { WidgetSize.Large }),
        new(WidgetKind.SystemMonitor, "System Monitor", "CPU, memory, drives, network and GPU, live", "", WidgetSize.Medium, AllSizes),
        new(WidgetKind.Battery, "Battery", "Charge level and time left", Glyph.Battery, WidgetSize.Small, new[] { WidgetSize.Small, WidgetSize.Medium }),
        new(WidgetKind.Charging, "Charging", "The watts your laptop takes and the time until it's full", Glyph.Charging, WidgetSize.Small, new[] { WidgetSize.Small, WidgetSize.Medium }),
        new(WidgetKind.Photos, "Photos", "A slideshow from your Pictures", Glyph.Picture, WidgetSize.Medium, AllSizes),
        new(WidgetKind.Puzzle, "Tile Puzzle", "The classic sliding tile game", "", WidgetSize.Large, new[] { WidgetSize.Small, WidgetSize.Large }),
        new(WidgetKind.Timer, "Timer", "Count down from a few minutes", "", WidgetSize.Small, AllSizes),
        new(WidgetKind.BluetoothBattery, "Bluetooth Batteries", "Charge of your headphones, mouse, keyboard and controllers", Glyph.Bluetooth, WidgetSize.Medium, AllSizes),
        new(WidgetKind.Countdown, "Countdown", "Days to go until the dates that matter", "\uE787", WidgetSize.Small, AllSizes),
        new(WidgetKind.Rainmeter, "Rainmeter Skin", "Show a Rainmeter skin (clocks, meters, system info)", "\uE771", WidgetSize.Medium, AllSizes),
        new(WidgetKind.WindowsWidgets, "Windows Widgets", "Opens Windows' own Widgets board", "\uF0E2", WidgetSize.Small, new[] { WidgetSize.Small, WidgetSize.Medium }),
    };

    public static Kind Info(WidgetKind k) => Catalogue.First(c => c.Id == k);

    /// <summary>The widget gallery: pick one, customise it (live preview, size, its options, column and page), add it.</summary>
    public async Task AddWidget()
    {
        var item = await WidgetGallery.Show(this);
        if (item is null) return;
        var k = Info(item.Kind);
        if (!k.Sizes.Contains(item.Size)) item.Size = k.DefaultSize;
        if (!_twoColumns) item.Side = WidgetSide.Left;
        var w = W;
        w.Enabled = true;
        w.Items.Add(item);
        _env.Save();
        _env.Toast($"{k.Name} added. Touch and hold it (or right-click it) to change it later.");
    }

    // ───────── customizing (touch and hold, right-click and Settings) ─────────

    bool _customizing;

    /// <summary>A widget's customize sheet was opened by touch and hold or right-click (the interactive tutorial notices).</summary>
    public event Action? CustomizeOpened;

    /// <summary>The widget views (the interactive tutorial points at one on screen).</summary>
    public IEnumerable<WidgetView> Views => _views.Values;

    /// <summary>Touch and hold or right-click: the widget's customize sheet (size, look, its own settings, place, remove).</summary>
    public void ShowMenu(WidgetView v)
    {
        if (_customizing) return; // a second hold while the sheet is opening
        _customizing = true;
        CustomizeOpened?.Invoke();
        _ = Run();
        async Task Run()
        {
            try { await WidgetCustomize.Show(this, v); }
            catch (Exception ex) { Log.Warn("Widget customize: " + ex.Message); }
            finally { _customizing = false; }
        }
    }

    /// <summary>Settings: the same customize sheet as touch-and-hold.</summary>
    public async Task EditInSheet(WidgetItem item)
    {
        if (!_views.TryGetValue(item.Id, out var v)) { v = Create(item); _views[item.Id] = v; }
        await WidgetCustomize.Show(this, v);
    }

    /// <summary>The page Home is on, and how many there are (for "Show only on this page").</summary>
    internal int CurrentPage => _env.Page();
    internal int PageCount => _env.PageCount();
    internal bool TwoColumns => _twoColumns;

    /// <summary>Moves a widget up or down the list (its column's order).</summary>
    internal void MoveBy(WidgetItem item, int delta)
    {
        var live = W.Items;
        int at = live.FindIndex(x => x.Id == item.Id);
        if (at < 0) return;
        var it = live[at];
        live.RemoveAt(at);
        live.Insert(Math.Clamp(at + delta, 0, live.Count), it);
        _env.Save();
    }
}

/// <summary>A widget: a liquid-glass card in one of three iOS sizes. Touch and hold or right-click for its menu.</summary>
public abstract class WidgetView : Border
{
    protected readonly WidgetManager M;
    public WidgetItem Item;
    protected readonly GlassPanel Card;
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(550) };
    Point _touchDown;
    Point _down;
    bool _held;
    WidgetSize? _builtSize;

    protected WidgetView(WidgetManager m, WidgetItem item)
    {
        M = m;
        Item = item;
        Margin = new Thickness(0, 0, WidgetManager.Gap, WidgetManager.Gap);
        Card = Ui.Glass(26);
        Card.Background = Theme.HomeSurfaceStrong;
        Card.Padding = new Thickness(14);
        // Edit mode: a shield over the widget takes drags, and a minus badge removes it.
        _shield.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (_shield.CaptureMouse()) M.DragStart(this, e.GetPosition(Env.Root)); };
        _shield.MouseMove += (_, e) => { if (_shield.IsMouseCaptured) M.DragMove(e.GetPosition(Env.Root)); };
        _shield.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!_shield.IsMouseCaptured) return; M.DragEnd(e.GetPosition(Env.Root)); _shield.ReleaseMouseCapture(); };
        _shield.LostMouseCapture += (_, _) => M.DragCancel(this);
        _badge = EditMode.MinusBadge(WidgetManager.Info(item.Kind).Name, () => M.Remove(Item), 28);
        _badge.Margin = new Thickness(-9, -9, 0, 0);
        var host = new Grid();
        host.Children.Add(Card);
        host.Children.Add(_bare);
        host.Children.Add(_shield);
        host.Children.Add(_badge);
        Child = host;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _rot;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            _held = true;
            Mouse.Capture(null); // a button or note under the finger lets go, so the menu gets the next tap
            M.ShowMenu(this);
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            // The (late, promoted) press of a touch whose hold already opened the customise sheet: used up.
            if (_held && e.StylusDevice is not null) { e.Handled = true; return; }
            _down = e.GetPosition(this); _held = false; _hold.Stop();
            if (_editing) return; // edit mode: the shield drags it instead
            // While you're writing in a note, holding selects text (right-click still customizes it); otherwise a
            // hold on the note customizes it like any widget.
            if (e.OriginalSource is DependencyObject d && FindTextBox(d) is { IsKeyboardFocusWithin: true }) return;
            _hold.Start();
        };
        PreviewMouseMove += (_, e) => { if (_hold.IsEnabled && (e.GetPosition(this) - _down).Length > 10) _hold.Stop(); };
        // A finger panning a list in the widget raises no promoted mouse moves, so watch the touch itself: a scroll
        // never turns into a hold.
        // 3.19.1: the column's touch scrolling (a manipulation) holds back the promoted mouse press until the finger
        // lifts, so a touch-and-hold is timed from the touch itself.
        PreviewTouchDown += (_, e) =>
        {
            _touchDown = e.GetTouchPoint(this).Position;
            _held = false; _hold.Stop();
            if (_editing) return;
            if (e.OriginalSource is DependencyObject d && FindTextBox(d) is { IsKeyboardFocusWithin: true }) return;
            _hold.Start();
        };
        PreviewTouchMove += (_, e) => { if (_hold.IsEnabled && (e.GetTouchPoint(this).Position - _touchDown).Length > 10) _hold.Stop(); };
        PreviewTouchUp += (_, _) => _hold.Stop();
        ManipulationStarted += (_, _) => _hold.Stop();
        PreviewMouseLeftButtonUp += (_, e) => { _hold.Stop(); if (_held) { e.Handled = true; _held = false; } };
        PreviewMouseRightButtonUp += (_, e) =>
        {
            // Typing in a note: keep the text box's own Cut/Copy/Paste menu.
            if (e.OriginalSource is DependencyObject d && FindTextBox(d) is { IsKeyboardFocusWithin: true }) return;
            e.Handled = true; M.ShowMenu(this);
        };
        Unloaded += (_, _) => _hold.Stop();
        AutomationProperties.SetName(this, WidgetManager.Info(item.Kind).Name + " widget. Touch and hold, or right-click, to customize.");
        // The accent glow round the card: its own choice, or Settings › Appearance › "Glow on widgets" (off by default).
        _halo = AccentGlow.Create(this, () => Arctolite.Core.Tints.AccentGlowLogic.WidgetGlows(AccentGlow.WidgetGlow, Item.AccentGlow) && !_editing);
    }

    readonly GlowHalo _halo;

    /// <summary>The column started scrolling under the finger: no touch-and-hold menu for this press.</summary>
    internal void CancelHold() => _hold.Stop();

    /// <summary>The card's accent glow first, behind the card.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        _halo.Render(dc, RenderSize, _bare.Visibility == Visibility.Visible ? 18 : Card.CornerRadius.TopLeft);
        base.OnRender(dc);
    }

    /// <summary>This widget's glow choice changed (its customise sheet): show or hide it now.</summary>
    public void GlowChanged()
    {
        InvalidateVisual();
        AccentFx.Refresh();
    }

    TextBox? FindTextBox(DependencyObject d)
    {
        for (var x = d; x is not null && x != this; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is TextBox tb) return tb;
        return null;
    }

    readonly Border _shield = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.SizeAll };
    readonly GlassPanel _badge;
    readonly RotateTransform _rot = new();
    bool _editing;

    /// <summary>The card itself (what a drag shows).</summary>
    internal FrameworkElement Face => _bare.Visibility == Visibility.Visible ? _bare : Card;

    /// <summary>Edit mode: jiggle, minus badge, drag to move (the widget's own buttons rest meanwhile).</summary>
    public void SetEditing(bool on, bool wiggle)
    {
        _editing = on;
        _shield.Visibility = _badge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        EditMode.Jiggle(_rot, on, wiggle, 0.7);
        GlowChanged(); // no glow while editing (the cards jiggle)
        if (on) _hold.Stop();
    }

    protected WidgetEnv Env => M.Env;
    protected WidgetSettings W => M.W;
    protected WidgetSize Size => Item.Size;

    /// <summary>Lays the widget out for its size (only rebuilt when the size changes or a refresh is asked for).</summary>
    public void ApplySize()
    {
        var sizes = WidgetManager.Info(Item.Kind).Sizes;
        if (!sizes.Contains(Item.Size)) Item.Size = sizes[0];
        Width = Item.Size == WidgetSize.Small ? WidgetManager.Unit : WidgetManager.ColumnWidth;
        var compact = CompactHeight;
        Height = compact ?? (Item.Size == WidgetSize.Large ? WidgetManager.ColumnWidth : WidgetManager.Unit);
        Margin = new Thickness(0, 0, WidgetManager.Gap, M.W.VerticalGap); // more room between widgets top to bottom
        if (_builtSize == Item.Size && !_dirty && _builtCompact == compact.HasValue) return;
        _builtSize = Item.Size;
        _builtCompact = compact.HasValue;
        _dirty = false;
        Card.Background = Theme.HomeSurfaceStrong; // Build may give it a fill of its own (a note's colour)
        var content = Build(Item.Size);
        Card.Background = WidgetLooks.Apply(Card.Background, Item.Look);
        if (compact is not null)
        {
            // No glass card: just the content (Now Playing with nothing playing).
            Card.Child = null;
            Card.Visibility = Visibility.Collapsed;
            _bare.Child = content;
            _bare.Visibility = Visibility.Visible;
        }
        else
        {
            _bare.Child = null;
            _bare.Visibility = Visibility.Collapsed;
            Card.Visibility = Visibility.Visible;
            Card.Child = content;
        }
    }

    bool _dirty, _builtCompact;
    readonly Border _bare = new() { Visibility = Visibility.Collapsed };
    /// <summary>A height here means: no glass card, only the content, this tall.</summary>
    protected virtual double? CompactHeight => null;
    /// <summary>Redraws the content (new data, a colour or location changed).</summary>
    public void Refresh() { _dirty = true; ApplySize(); }

    protected abstract UIElement Build(WidgetSize size);
    public virtual void Tick(DateTime now) { }
    /// <summary>Extra menu choices for this kind of widget.</summary>
    public virtual IEnumerable<(string glyph, string text, Action act)> Extras() => Array.Empty<(string, string, Action)>();
    /// <summary>The widget was removed from Home for good.</summary>
    public virtual void Removed() { }

    protected static TextBlock T(string text, double size, Brush? fg = null, FontWeight? weight = null)
    {
        var t = Ui.Text(text, size, fg ?? Theme.Text, weight);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    protected static GlassButton RoundButton(string glyph, string name, Action act, double size = 40, bool accent = false)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.38, accent: accent) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }
}

// ───────────────────────────── Calendar ─────────────────────────────

/// <summary>iOS calendar: small = today's date, medium = date + month, large = the full month. Swipe or scroll for other months.</summary>
public sealed class CalendarWidget : WidgetView
{
    DateTime _shown = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    DateTime _builtFor = DateTime.Today;
    public CalendarWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    SolidColorBrush Accent => new(Theme.Parse(W.CalendarColor, Color.FromRgb(0x8E, 0x8E, 0x93)));

    void Show(DateTime month) { _shown = new DateTime(month.Year, month.Month, 1); Refresh(); }

    public override void Tick(DateTime now)
    {
        if (_builtFor == DateTime.Today) return;
        if (_shown.Year == _builtFor.Year && _shown.Month == _builtFor.Month) _shown = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _builtFor = DateTime.Today;
        Refresh();
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return (Glyph.Personalize, "Calendar color…", async () =>
        {
            string? picked = null;
            await Env.Sheets.Show<bool?>(done =>
            {
                var sp = new StackPanel();
                sp.Children.Add(SheetHost.Header("Calendar color", "The month name and today's circle."));
                var picker = new ColorPicker(W.CalendarColor);
                picker.ColorChanged += c => picked = c;
                sp.Children.Add(picker);
                var ok = new GlassButton(null, "Done", accent: true);
                ok.Click += () => done(true);
                sp.Children.Add(SheetHost.Buttons(ok));
                return sp;
            }, 480);
            if (picked is not null) { W.CalendarColor = picked; Env.Save(); M.RefreshAll(); }
        });
        if (_shown.Month != DateTime.Today.Month || _shown.Year != DateTime.Today.Year) yield return (Glyph.Home, "Back to today", () => Show(DateTime.Today));
    }

    protected override UIElement Build(WidgetSize size)
    {
        var today = DateTime.Today;
        _builtFor = today;
        var culture = CultureInfo.CurrentCulture;
        var accent = Accent;
        var dayBlock = new StackPanel();
        dayBlock.Children.Add(T(culture.DateTimeFormat.GetDayName(today.DayOfWeek).ToUpper(culture), 13, accent, FontWeights.Bold));
        var big = T(today.Day.ToString(culture), size == WidgetSize.Small ? 56 : 48, Theme.Text, FontWeights.Light);
        big.FontFamily = Theme.DisplayFont;
        big.Margin = new Thickness(-2, -6, 0, -6);
        dayBlock.Children.Add(big);
        dayBlock.Children.Add(T(culture.DateTimeFormat.GetMonthName(today.Month) + " " + today.Year, 13, Theme.SubText, FontWeights.SemiBold));
        AutomationProperties.SetName(this, "Calendar: " + today.ToString("D", culture));
        if (size == WidgetSize.Small) return dayBlock;

        var month = Month(size == WidgetSize.Large ? 34 : 16, size == WidgetSize.Large ? 14 : 10.5, accent);
        if (size == WidgetSize.Medium)
        {
            var row = new DockPanel();
            dayBlock.Width = 104;
            DockPanel.SetDock(dayBlock, Dock.Left);
            row.Children.Add(dayBlock);
            row.Children.Add(month);
            return row;
        }
        return month;
    }

    FrameworkElement Month(double cellH, double font, Brush accent)
    {
        var today = DateTime.Today;
        var culture = CultureInfo.CurrentCulture;
        var fmt = culture.DateTimeFormat;
        // Header and day names on top; the weeks share the rest of the card evenly (no empty band at the bottom).
        var stack = new DockPanel { LastChildFill = true };
        // Month name, then ‹ › buttons (the only way to change month: no swiping or scrolling by accident).
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, cellH > 20 ? 6 : 1) };
        double ab = cellH > 20 ? 34 : 24;
        GlassButton Arrow(string glyph, string name, int delta)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: ab * 0.36) { Width = ab, Height = ab, MinWidth = ab, MinHeight = ab, Margin = new Thickness(4, 0, 0, 0) };
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += () => Show(_shown.AddMonths(delta));
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        head.Children.Add(Arrow(Glyph.ChevronRight, "Next month", 1));
        head.Children.Add(Arrow(Glyph.ChevronLeft, "Previous month", -1));
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(T(fmt.GetMonthName(_shown.Month).ToUpper(culture), font + 1, accent, FontWeights.Bold));
        if (_shown.Year != today.Year) title.Children.Add(T("  " + _shown.Year, font + 1, Theme.SubText, FontWeights.SemiBold));
        head.Children.Add(title);
        DockPanel.SetDock(head, Dock.Top);
        stack.Children.Add(head);
        var names = new UniformGrid { Columns = 7 };
        for (int i = 0; i < 7; i++)
        {
            var d = (DayOfWeek)(((int)fmt.FirstDayOfWeek + i) % 7);
            var t = T(fmt.GetShortestDayName(d).ToUpperInvariant(), font - 1.5, Theme.SubText, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(t);
        }
        DockPanel.SetDock(names, Dock.Top);
        stack.Children.Add(names);
        var days = new UniformGrid { Columns = 7, VerticalAlignment = VerticalAlignment.Stretch };
        int offset = ((int)_shown.DayOfWeek - (int)fmt.FirstDayOfWeek + 7) % 7;
        int inMonth = DateTime.DaysInMonth(_shown.Year, _shown.Month);
        int cells = (offset + inMonth + 6) / 7 * 7;
        days.Rows = cells / 7;
        for (int i = 0; i < cells; i++)
        {
            int day = i - offset + 1;
            var cell = new Grid { MinHeight = Math.Min(cellH, 13) };
            if (day >= 1 && day <= inMonth)
            {
                var date = new DateTime(_shown.Year, _shown.Month, day);
                bool isToday = date == today;
                if (isToday) cell.Children.Add(new Ellipse { Width = cellH - 2, Height = cellH - 2, Fill = accent });
                bool weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                var t = T(day.ToString(culture), font, isToday ? Brushes.White : weekend ? Theme.SubText : Theme.Text, isToday ? FontWeights.Bold : FontWeights.Medium);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                cell.Children.Add(t);
            }
            days.Children.Add(cell);
        }
        stack.Children.Add(days);
        return stack;
    }
}

// ───────────────────────────── Weather ─────────────────────────────

/// <summary>Shared weather state: one download feeds every weather widget.</summary>
static class WeatherState
{
    public static WeatherService.Report? Last;
    public static string? LastKey, Error, LoadingKey;
    public static DateTime LastTry;
    public static event Action? Changed;
    static CancellationTokenSource? _cts;

    public static string Key(WidgetSettings w) => $"{w.WeatherMode}|{w.Latitude}|{w.Longitude}|{WeatherService.UseFahrenheit(w.Unit)}";

    public static void RefreshIfStale(WidgetSettings w)
    {
        var key = Key(w);
        // 3.18: the first time, the report saved last time goes on screen at once (read in the background) and the
        // download waits until Home's start-up has settled; with nothing saved, it downloads right away as before.
        if (!_cacheTried && Last is null) { _cacheTried = true; LoadCacheThenRefresh(w, key); return; }
        if (LoadingKey == key) return;
        bool changed = key != LastKey;
        bool old = Last is null || (DateTime.Now - Last.Fetched).TotalMinutes > 30;
        if (changed || (old && (DateTime.Now - LastTry).TotalMinutes > 5)) _ = Refresh(w);
    }

    // ───────── the last report on disk (3.18: shown at start-up before the first download) ─────────

    sealed record CachedReport(string Key, WeatherService.Report Report);
    static bool _cacheTried;
    static string CachePath => Path.Combine(Storage.DataDir, "weather-widget-cache.json");
    static readonly System.Text.Json.JsonSerializerOptions CacheJson = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    static void LoadCacheThenRefresh(WidgetSettings w, string key)
    {
        var ui = Dispatcher.CurrentDispatcher;
        Task.Run(() =>
        {
            try
            {
                if (!File.Exists(CachePath)) return null;
                var c = System.Text.Json.JsonSerializer.Deserialize<CachedReport>(File.ReadAllText(CachePath), CacheJson);
                // Only for the same place and units, and not older than a day.
                return c is not null && c.Key == key && c.Report?.Days is not null && (DateTime.Now - c.Report.Fetched).TotalHours < 24 ? c : null;
            }
            catch (Exception ex) { Log.Warn("Weather cache: " + ex.Message); return null; }
        }).ContinueWith(t => ui.BeginInvoke(() =>
        {
            var c = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            if (c is not null && Last is null) { Last = c.Report; LastKey = c.Key; Changed?.Invoke(); }
            if (Last is null || StartupWork.Settled) RefreshIfStale(w);
            else StartupWork.Add("weather widget", Arctolite.Core.Startup.StartupStage.Later, () => RefreshIfStale(w));
        }), TaskScheduler.Default);
    }

    static void SaveCache(string key, WeatherService.Report r) => Task.Run(() =>
    {
        try
        {
            var tmp = CachePath + ".tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(new CachedReport(key, r), CacheJson));
            File.Move(tmp, CachePath, true);
        }
        catch (Exception ex) { Log.Warn("Weather cache: " + ex.Message); }
    });

    public static async Task Refresh(WidgetSettings w)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var key = Key(w);
        LoadingKey = key;
        LastTry = DateTime.Now;
        if (key != LastKey) { Error = null; Changed?.Invoke(); }
        try
        {
            var r = await WeatherService.GetAsync(w, cts.Token);
            if (cts.IsCancellationRequested) return;
            Last = r; LastKey = key; Error = null;
            SaveCache(key, r);
            _ = Arctolite.UI.Apps.Weather.WeatherAlertService.CheckHomeInBackground(); // Arctolite Weather's severe-alert notifications (at most every 10 min)
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            if (LastKey != key) Last = null; // an old report is for another place
            LastKey = key;
            Error = ex is WeatherException ? ex.Message : "Weather isn't available right now. Check your connection, or tap to change the location.";
            Log.Note("Weather: " + ex.Message);
        }
        finally { if (_cts == cts) LoadingKey = null; }
        Changed?.Invoke();
    }
}

/// <summary>iOS weather: place, temperature, conditions, high/low; medium adds the next days, large lists them. Its location is in its menu (3.21.2: a tap does nothing).</summary>
public sealed class WeatherWidget : WidgetView
{
    public WeatherWidget(WidgetManager m, WidgetItem item) : base(m, item)
    {
        // 3.21.2: a tap or click does nothing; the location is in its right-click / touch-and-hold menu.
        Loaded += (_, _) => { WeatherState.Changed += OnChanged; WeatherState.RefreshIfStale(W); Refresh(); };
        Unloaded += (_, _) => WeatherState.Changed -= OnChanged;
    }

    void OnChanged() => Refresh();

    DateTime _lastCheck;
    public override void Tick(DateTime now)
    {
        if ((now - _lastCheck).TotalSeconds < 60) return;
        _lastCheck = now;
        WeatherState.RefreshIfStale(W);
    }

    public override IEnumerable<(string, string, Action)> Extras()
    {
        yield return ("", "Weather location…", () => _ = ChooseLocation());
        yield return (Glyph.Refresh, "Refresh weather", () => _ = WeatherState.Refresh(W));
    }

    static string Deg(double v) => double.IsFinite(v) ? Math.Round(v).ToString("0", CultureInfo.CurrentCulture) + "°" : "--";

    protected override UIElement Build(WidgetSize size)
    {
        var w = W;
        var r = WeatherState.Last is { } last && WeatherState.LastKey == WeatherState.Key(w) ? last : null;
        if (r is null)
        {
            var sp = new StackPanel();
            sp.Children.Add(T("Weather", 16, Theme.Text, FontWeights.SemiBold));
            var msg = Ui.Text(WeatherState.Error ?? "Loading weather…", 12.5, Theme.SubText, wrap: true);
            msg.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(msg);
            AutomationProperties.SetName(this, "Weather: " + msg.Text);
            return sp;
        }
        string place = r.Place.Length > 0 ? r.Place : w.WeatherMode == WeatherLocationMode.Manual ? (w.City ?? "Weather") : "My Location";
        var top = new DockPanel();
        var icon = WeatherIcon.Create(WeatherService.Kind(r.Code), r.IsDay, size == WidgetSize.Large ? 50 : size == WidgetSize.Medium ? 36 : 34);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Right);
        top.Children.Add(icon);
        var left = new StackPanel();
        var placeRow = new StackPanel { Orientation = Orientation.Horizontal };
        var placeText = T(place, size == WidgetSize.Small ? 14 : 16, Theme.Text, FontWeights.SemiBold);
        placeText.MaxWidth = size == WidgetSize.Small ? 92 : 220;
        placeRow.Children.Add(placeText);
        if (w.WeatherMode != WeatherLocationMode.Manual) { var pin = Ui.Icon("", 10); pin.Margin = new Thickness(5, 2, 0, 0); pin.VerticalAlignment = VerticalAlignment.Center; placeRow.Children.Add(pin); }
        left.Children.Add(placeRow);
        var temp = T(Deg(r.Temp), size == WidgetSize.Small ? 36 : 42, Theme.Text, FontWeights.Light);
        temp.FontFamily = Theme.DisplayFont;
        temp.Margin = new Thickness(0, -4, 0, -4);
        left.Children.Add(temp);
        top.Children.Add(left);
        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(T(WeatherService.Describe(r.Code, r.IsDay), 13, Theme.Text, FontWeights.SemiBold));
        stack.Children.Add(T($"H:{Deg(r.High)}  L:{Deg(r.Low)}", 13, Theme.SubText, FontWeights.SemiBold));
        AutomationProperties.SetName(this, $"Weather in {place}: {Deg(r.Temp)}, {WeatherService.Describe(r.Code, r.IsDay)}. Right-click or touch and hold for its menu.");
        if (size == WidgetSize.Small) return stack;

        var culture = CultureInfo.CurrentCulture;
        var days = r.Days.Skip(1).Take(size == WidgetSize.Medium ? 4 : 5).ToList();
        if (size == WidgetSize.Medium)
        {
            // Wide: today on the left, the next five days on the right.
            var row = new DockPanel();
            stack.Width = 124;
            DockPanel.SetDock(stack, Dock.Left);
            row.Children.Add(stack);
            var grid = new UniformGrid { Columns = Math.Max(1, days.Count), Rows = 1, VerticalAlignment = VerticalAlignment.Center };
            foreach (var d in days)
            {
                var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var n = T(culture.DateTimeFormat.GetAbbreviatedDayName(d.Date.DayOfWeek), 11.5, Theme.SubText, FontWeights.SemiBold);
                n.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(n);
                var ic = WeatherIcon.Create(WeatherService.Kind(d.Code), true, 24);
                ic.Margin = new Thickness(0, 4, 0, 4);
                col.Children.Add(ic);
                var hi = T(Deg(d.High), 12.5, Theme.Text, FontWeights.SemiBold); hi.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(hi);
                var lo = T(Deg(d.Low), 11.5, Theme.SubText); lo.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(lo);
                grid.Children.Add(col);
            }
            row.Children.Add(grid);
            return row;
        }
        // Large: a row per day with a temperature bar, like the iOS forecast.
        stack.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke, Margin = new Thickness(0, 10, 0, 6) });
        double min = days.Count > 0 ? days.Min(d => d.Low) : 0, max = days.Count > 0 ? days.Max(d => d.High) : 1;
        foreach (var d in days)
        {
            var row = new DockPanel { Height = 30 };
            var n = T(culture.DateTimeFormat.GetAbbreviatedDayName(d.Date.DayOfWeek), 13.5, Theme.Text, FontWeights.SemiBold); n.Width = 46; n.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(n, Dock.Left); row.Children.Add(n);
            var ic = WeatherIcon.Create(WeatherService.Kind(d.Code), true, 22); ic.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(ic, Dock.Left); row.Children.Add(ic);
            var lo = T(Deg(d.Low), 13, Theme.SubText); lo.Width = 36; lo.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(lo, Dock.Left); row.Children.Add(lo);
            var hi = T(Deg(d.High), 13, Theme.Text, FontWeights.SemiBold); hi.Width = 36; hi.TextAlignment = TextAlignment.Right; hi.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(hi, Dock.Right); row.Children.Add(hi);
            var bar = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Center };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = Theme.Track });
            double span = Math.Max(1, max - min), a = (d.Low - min) / span, b = (d.High - min) / span;
            var fill = new Border { CornerRadius = new CornerRadius(2.5), Background = new LinearGradientBrush(Color.FromRgb(0x5A, 0xC8, 0xFA), Color.FromRgb(0xFF, 0xCC, 0x00), 0), HorizontalAlignment = HorizontalAlignment.Left };
            bar.SizeChanged += (_, _) => { if (double.IsFinite(a) && double.IsFinite(b)) { fill.Margin = new Thickness(bar.ActualWidth * a, 0, 0, 0); fill.Width = Math.Max(6, bar.ActualWidth * (b - a)); } };
            bar.Children.Add(fill);
            row.Children.Add(bar);
            stack.Children.Add(row);
        }
        return stack;
    }

    async Task ChooseLocation()
    {
        var w = W;
        bool f = WeatherService.UseFahrenheit(w.Unit);
        var options = new List<(string, string)>
        {
            (w.WeatherMode == WeatherLocationMode.Network ? Glyph.Check : Glyph.Wifi, "Use my Wi-Fi / internet connection (about where you are)"),
            (w.WeatherMode == WeatherLocationMode.Device ? Glyph.Check : "", "Use my location (Windows location, most precise)"),
            (w.WeatherMode == WeatherLocationMode.Manual ? Glyph.Check : Glyph.Edit, w.WeatherMode == WeatherLocationMode.Manual && w.City is { } c ? $"City: {c} — change…" : "Enter a city…"),
            ("", f ? "Show °C instead" : "Show °F instead"),
            (Glyph.Refresh, "Refresh now"),
        };
        bool blocked = WeatherState.Error == WeatherService.BlockedMessage;
        if (blocked) options.Add((Glyph.Shield, $"Open firewall settings (allow {Brand.Name})"));
        int i = await Env.Sheets.Pick("Weather", options, blocked ? WeatherService.BlockedMessage : "Choose where the weather is for. Only the city or coordinates are sent to the free Open-Meteo weather service.");
        switch (i)
        {
            case 0: w.WeatherMode = WeatherLocationMode.Network; break;
            case 1: w.WeatherMode = WeatherLocationMode.Device; break;
            case 2: if (!await EnterCity(w)) return; break;
            case 3: w.Unit = f ? TemperatureUnit.Celsius : TemperatureUnit.Fahrenheit; break;
            case 4: await WeatherState.Refresh(w); return;
            case 5:
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("windowsdefender://network") { UseShellExecute = true }); }
                catch { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("control.exe", "firewall.cpl") { UseShellExecute = true }); } catch { } }
                return;
            default: return;
        }
        Env.Save();
        WeatherState.RefreshIfStale(w);
    }

    async Task<bool> EnterCity(WidgetSettings w)
    {
        var text = await Env.Sheets.Prompt("Enter a city", "City, or City, State — like Cincinnati, OH or Paris, France", w.City ?? "", "Search");
        if (string.IsNullOrWhiteSpace(text)) return false;
        List<WeatherService.Place> found;
        try { found = await WeatherService.SearchCity(text); }
        catch (Exception ex) { Log.Note("City search: " + ex.Message); Env.Toast(ex is WeatherException ? ex.Message : "Couldn't search for cities: " + ex.Message); return false; }
        if (found.Count == 0) { Env.Toast($"No place called “{text.Trim()}” was found."); return false; }
        int pick = found.Count == 1 ? 0 : await Env.Sheets.Pick("Which one?", found.Select(p => ("", p.Detail.Length > 0 ? $"{p.Name}, {p.Detail}" : p.Name)).ToList());
        if (pick < 0) return false;
        var place = found[pick];
        w.WeatherMode = WeatherLocationMode.Manual;
        w.City = place.Name;
        w.Latitude = place.Lat;
        w.Longitude = place.Lon;
        return true;
    }

}
