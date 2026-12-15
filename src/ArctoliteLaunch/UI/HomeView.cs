using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;
using Arctolite.ViewModels;

namespace Arctolite.UI;

/// <summary>
/// The paged icon grid. Handles touch, pen and mouse natively (not simulated): tap, long-press, horizontal paging with
/// velocity and rubber-banding, vertical swipes, pinch-to-resize, and drag-and-drop with live reflow, folder creation
/// and edge page-flipping. All tiles live on one horizontal strip; paging is a GPU translate of that strip.
/// </summary>
public sealed class HomeView : Grid
{
    enum Mode { None, Pressing, Panning, Vertical, Dragging, Pinching, LibraryScroll }

    readonly LauncherViewModel _vm;
    readonly Grid _pageArea = new() { ClipToBounds = true, Background = Brushes.Transparent };
    readonly Canvas _strip = new();
    readonly TranslateTransform _stripX = new();
    readonly TranslateTransform _areaY = new();
    readonly ScaleTransform _pinch = new(1, 1);
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10) };
    readonly Dictionary<string, TileView> _tiles = new();
    readonly HashSet<string> _landing = new();
    readonly HashSet<int> _iconPages = new();
    readonly DispatcherTimer _longPress = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer _dragTick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    GridMetrics _m = new();

    // Pointer state
    Mode _mode;
    int _primaryId = int.MinValue;
    readonly Dictionary<int, Point> _pointers = new();
    Point _downPos, _lastPos;
    TileView? _pressed;
    bool _longFired;
    bool _isTouch;
    double _panStart;
    readonly List<(long t, Point p)> _samples = new();
    double _pinchStartDist, _pinchBaseIcon;

    // Drag state
    string? _dragTileId;
    string? _dragAppId;
    TileView? _ghost;
    Point _grabOffset;
    LayoutDoc? _dragBefore;
    int _lastSlot = -1;
    DateTime _slotSince;
    DateTime? _edgeSince;
    /// <summary>The app being hovered to make (or fill) a folder, and for how long (<see cref="HomeDrop"/>).</summary>
    readonly FolderHover _hover = new();
    int _hoverLook;
    bool _externalDrag;

    public Canvas? DragLayer { get; set; }
    public FrameworkElement? Root { get; set; }

    public event Action<TileView>? AppActivated;
    public event Action<TileView>? FolderActivated;
    public event Action<TileView?, Rect>? ContextMenuRequested;
    public event Action? CloseMenuRequested;
    public event Action<bool>? VerticalSwipe; // true = down
    /// <summary>One vertical scroll gesture (mouse wheel or two fingers): true = down.</summary>
    public event Action<bool>? VerticalScroll;
    public event Action<double>? PinchResized;
    public event Action<TileView>? BadgeTapped;
    public event Action? PageChanged;
    public event Action? AddAppsRequested;
    /// <summary>Is a root-coordinate point over the dock? (Dragging an app there adds it to the dock.)</summary>
    public Func<Point, bool>? DockHitTest { get; set; }
    public event Action<string, Point>? DroppedOnDock;
    public event Action<bool>? DockHover;
    bool _overDock;

    StackPanel? _emptyState;

    LayoutSettings L => _vm.Data.Settings.Layout;
    GestureSettings G => _vm.Data.Settings.Gestures;

    public HomeView(LauncherViewModel vm)
    {
        _vm = vm;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        System.Windows.Automation.AutomationProperties.SetName(this, "Home screen");
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _strip.RenderTransform = _stripX;
        _pageArea.Children.Add(_strip);
        _pageArea.RenderTransform = new TransformGroup { Children = { _pinch, _areaY } };
        SetRow(_pageArea, 1);
        Children.Add(_pageArea);
        Children.Add(_dots);
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);

        _longPress.Tick += (_, _) => { _longPress.Stop(); OnLongPress(); };
        _dragTick.Tick += (_, _) => DragTick();
        _pageArea.SizeChanged += (_, _) => Rebuild(false);
        _vm.Icons.IconReady += OnIconReady;
    }

    public GridMetrics Metrics => _m;
    double W => Math.Max(1, _pageArea.ActualWidth);

    // ───────────────────────────── App Library ─────────────────────────────

    AppLibraryView? _library;
    bool _onLibrary;

    /// <summary>
    /// The App Library, shown as a page of its own after the last Home page (3.10; Settings › Layout › App Library):
    /// with three pages of apps it's the fourth (<see cref="Arctolite.Core.Layout.LibraryPagePosition"/>).
    /// </summary>
    public AppLibraryView? Library
    {
        get => _library;
        set
        {
            if (_library is not null) _strip.Children.Remove(_library);
            _library = value;
            if (value is not null) { value.Visibility = Visibility.Collapsed; _strip.Children.Add(value); }
            Rebuild(false);
        }
    }

    /// <summary>The library page is there (switched on, and not while editing Home).</summary>
    bool LibraryOn => _library is not null && L.AppLibrary && !_vm.Editing;
    /// <summary>Home pages plus the library page.</summary>
    int Pages => Arctolite.Core.Layout.LibraryPagePosition.Count(_vm.Engine.PageCount, LibraryOn);
    /// <summary>The library's position in the strip (after the last Home page).</summary>
    int LibraryIndex => Arctolite.Core.Layout.LibraryPagePosition.LibraryIndex(_vm.Engine.PageCount);
    /// <summary>A Home page's position in the strip (its own number: the library comes after every Home page).</summary>
    int StripIndex(int homePage) => Arctolite.Core.Layout.LibraryPagePosition.IndexOf(homePage, _vm.Engine.PageCount, LibraryOn);
    /// <summary>The position showing in the strip: a Home page or the library (see <see cref="StripIndex"/>).</summary>
    public int CurrentIndex => _onLibrary && LibraryOn ? LibraryIndex : StripIndex(_vm.CurrentPage);
    /// <summary>Shows a Home page (a page of the layout, wherever the library sits).</summary>
    public void GoToHomePage(int homePage, bool animate = true) => GoToPage(StripIndex(Math.Clamp(homePage, 0, Math.Max(0, _vm.Engine.PageCount - 1))), animate: animate);
    /// <summary>The library is showing or next to the page showing (it may slide into view).</summary>
    bool LibraryNear => LibraryOn && Math.Abs(CurrentIndex - LibraryIndex) <= 1;
    public bool OnLibrary => _onLibrary && LibraryOn;
    /// <summary>Shows the App Library page (the tutorial's demo swipes there). False when it's switched off.</summary>
    public bool GoToLibrary(bool animate = true)
    {
        if (!LibraryOn) return false;
        GoToPage(LibraryIndex, animate: animate);
        return true;
    }

    Point ToLibrary(Point pageAreaPoint) => _library is null ? pageAreaPoint : _pageArea.TranslatePoint(pageAreaPoint, _library);

    // ───────────────────────────── rendering ─────────────────────────────

    readonly Dictionary<string, IReadOnlyList<string>> _folderApps = new();

    /// <summary>Folder contents, computed once per rebuild (smart folders sort the whole library).</summary>
    IReadOnlyList<string> FolderAppsOf(TileModel t)
    {
        if (t.Folder is not { IsSmart: true } f) return t.Folder?.AppIds ?? (IReadOnlyList<string>)Array.Empty<string>();
        if (!_folderApps.TryGetValue(t.Id, out var ids)) _folderApps[t.Id] = ids = _vm.FolderApps(f);
        return ids;
    }

    /// <summary>
    /// The grid's side margins (set by the launcher from the widget space, see <see cref="Arctolite.Core.Layout.HomeGridEdges"/>);
    /// negative = the grid's own side margin. The grid always spans the whole page area between the widget columns.
    /// </summary>
    public double EdgeLeft { get; set; } = -1;
    public double EdgeRight { get; set; } = -1;

    public void Rebuild(bool animate)
    {
        _folderApps.Clear();
        if (_pageArea.ActualWidth < 10 || _pageArea.ActualHeight < 10) return;
        bool portrait = Root is not null ? Root.ActualHeight > Root.ActualWidth : ActualHeight > ActualWidth;
        _m = GridMetrics.Compute(_pageArea.ActualWidth, _pageArea.ActualHeight, L, portrait, Theme.FontScale, Theme.MinTarget, 0, EdgeLeft, EdgeRight);
        // The page dots stay centred under the grid.
        double dotsShift = EdgeLeft >= 0 || EdgeRight >= 0 ? _m.OriginX + (_m.Cols * _m.PitchX - (_m.PitchX - _m.TileW)) / 2 - _pageArea.ActualWidth / 2 : 0;
        _dots.Margin = new Thickness(Math.Max(0, 2 * dotsShift), _dots.Margin.Top, Math.Max(0, -2 * dotsShift), _dots.Margin.Bottom);
        if (_mode != Mode.Dragging) _vm.ConfigureGrid(portrait, _m.Capacity);
        // Automatic columns change with the widget space or the window: the pages are packed again so the new
        // columns fill up (raised once per change, outside a drag or edit).
        if (_lastCols > 0 && _m.Cols != _lastCols && _mode == Mode.None && !_vm.Editing) ColumnsChanged?.Invoke();
        _lastCols = _m.Cols;

        var engine = _vm.Engine;
        UpdateIconPixels();
        var seen = new HashSet<string>();
        for (int p = 0; p < engine.PageCount; p++)
        {
            foreach (var t in engine.Page(p).Tiles)
            {
                bool isNew = !_tiles.TryGetValue(t.Id, out var view);
                if (view is null)
                {
                    view = CreateTile();
                    _tiles[t.Id] = view;
                    _strip.Children.Add(view);
                }
                if (!Fill(view, t, p)) { seen.Add(t.Id); view.Visibility = Visibility.Collapsed; continue; }
                seen.Add(t.Id);
                view.Configure(_m, L);
                var o = _m.SlotOrigin(t.Slot);
                var pos = new Point(StripIndex(p) * W + o.X, o.Y);
                bool moved = view.Page != p || view.Slot != t.Slot;
                view.Page = p;
                view.Slot = t.Slot;
                if (isNew)
                {
                    view.MoveTo(pos, false);
                    if (animate) { view.Opacity = 0; Anim.Fade(view, 1, 220); }
                }
                else view.MoveTo(pos, animate && (moved || view.Position != pos));
                if (t.Id == _dragTileId) Anim.Set(view, OpacityProperty, 0);
                else if (!isNew && view.Opacity < 0.05 && !_landing.Contains(t.Id)) Anim.Set(view, OpacityProperty, 1);
                view.SetEditing(_vm.Editing, _vm.Data.Settings.Animations.Wiggle, !view.IsFolder);
            }
        }
        foreach (var id in _tiles.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            var v = _tiles[id];
            _tiles.Remove(id);
            if (animate && Anim.Active)
            {
                Anim.Scale(v.ScaleT, 0.4, 180);
                Anim.Fade(v, 0, 180, () => _strip.Children.Remove(v));
            }
            else _strip.Children.Remove(v);
        }
        if (_library is not null)
        {
            bool on = LibraryOn;
            if (!on && _onLibrary) { _onLibrary = false; _library.Reset(); }
            _library.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _library.Width = W;
            _library.Height = _pageArea.ActualHeight;
            Canvas.SetLeft(_library, LibraryIndex * W);
            Canvas.SetTop(_library, 0);
        }
        _strip.Width = Pages * W;
        _strip.Height = _pageArea.ActualHeight;
        if (_vm.CurrentPage >= engine.PageCount) _vm.CurrentPage = engine.PageCount - 1;
        if (_mode is not Mode.Panning and not Mode.Dragging && !_tpActive) SnapTo(CurrentIndex, animate && _mode == Mode.None, 0);
        BuildDots();
        PlaceDots();
        UpdateVirtualization();
        UpdateEmptyState(_vm.Library.Count > 0 && engine.Doc.Pages.All(p => p.Tiles.Count == 0)); // not before the first scan
        MetricsChanged?.Invoke();
    }

    /// <summary>Raised after every layout pass (the grid's size or position may have changed).</summary>
    public event Action? MetricsChanged;
    /// <summary>The number of columns changed (automatic columns follow the widget space): the launcher packs the pages.</summary>
    public event Action? ColumnsChanged;
    int _lastCols;

    /// <summary>
    /// The icons' horizontal extent in this view's coordinates: the left edge of the first column's icons to the right
    /// edge of the last column's (the search bar spans exactly this). Null before the first layout.
    /// </summary>
    public (double Left, double Right)? IconBand()
    {
        if (_m.Cols <= 0 || _m.Icon <= 0 || _pageArea.ActualWidth < 10) return null;
        var off = VisualTreeHelper.GetOffset(_pageArea);
        double inset = (_m.TileW - _m.Icon) / 2;
        double left = off.X + _m.OriginX + inset;
        double right = off.X + _m.OriginX + (_m.Cols - 1) * _m.PitchX + _m.TileW - inset;
        return right - left < 40 ? null : (left, right);
    }

    /// <summary>A friendly prompt with a big Add button when Home has no apps (e.g. after starting empty).</summary>
    void UpdateEmptyState(bool empty)
    {
        if (!empty)
        {
            if (_emptyState is not null) _emptyState.Visibility = Visibility.Collapsed;
            return;
        }
        if (_emptyState is null)
        {
            _emptyState = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var title = Ui.Text("Your Home screen is empty", 26, Theme.Text, FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            var sub = Ui.Text("Add the apps you use most. Everything else is one search away.", 15, Theme.SubText);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            sub.Margin = new Thickness(0, 6, 0, 20);
            var btn = new GlassButton(Glyph.Add, "Add apps", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 52, Padding = new Thickness(26, 0, 26, 0) };
            btn.Click += () => AddAppsRequested?.Invoke();
            _emptyState.Children.Add(title);
            _emptyState.Children.Add(sub);
            _emptyState.Children.Add(btn);
            SetRow(_emptyState, 1);
            Children.Add(_emptyState);
        }
        _emptyState.Visibility = Visibility.Visible;
    }

    void PlaceDots()
    {
        SetRow(_dots, L.PageIndicator == IndicatorPosition.Top ? 0 : 2);
    }

    TileView CreateTile()
    {
        var v = new TileView();
        v.Activated += tv => Activate(tv);
        v.ContextRequested += tv => ContextMenuRequested?.Invoke(tv, RectInRoot(tv));
        v.BadgeTapped += tv => BadgeTapped?.Invoke(tv);
        return v;
    }

    bool Fill(TileView view, TileModel t, int page)
    {
        bool loadIcon = Math.Abs(page - _vm.CurrentPage) <= 1 || _iconPages.Contains(page);
        if (t.IsFolder)
        {
            var apps = FolderAppsOf(t);
            var previews = apps.Take(9).Select(id => _vm.Library.Get(id)).Where(a => a is not null)
                .Select(a => loadIcon ? _vm.Icons.Get(a!, _vm.Library.DisplayName(a!), _iconPx) : _vm.Icons.Placeholder(_vm.Library.DisplayName(a!))).ToList();
            view.SetFolder(t.Id, t.Folder!.Name, previews, apps.Count, t.Folder.IsSmart);
            return true;
        }
        var app = _vm.Library.Get(t.AppId!);
        if (app is null) return false;
        var name = _vm.Library.DisplayName(app);
        if (view.AppId != app.Id || view.Label != name || view.IconSource is null || loadIcon)
            view.SetApp(t.Id, app.Id, name, loadIcon ? _vm.Icons.Get(app, name, _iconPx) : view.IconSource ?? _vm.Icons.Placeholder(name));
        return true;
    }

    void OnIconReady(string appId)
    {
        foreach (var v in _tiles.Values)
        {
            if (v.AppId == appId && _vm.Library.Get(appId) is { } app) v.SetIcon(_vm.Icons.Get(app, _vm.Library.DisplayName(app), _iconPx));
        }
        // Folders containing the app refresh their previews.
        for (int p = 0; p < _vm.Engine.PageCount; p++)
            foreach (var t in _vm.Engine.Page(p).Tiles.Where(t => t.IsFolder && FolderAppsOf(t).Take(9).Contains(appId)))
                if (_tiles.TryGetValue(t.Id, out var fv)) Fill(fv, t, p);
    }

    // ───────── 3.18: icons decoded at the tile size ─────────

    /// <summary>The pixel size Home's icons are decoded at (tile icon × DPI, with headroom); 0 = the full 256 px.</summary>
    int _iconPx;
    int _prefetchedPx = -1;

    void UpdateIconPixels()
    {
        int px = 0;
        // 3.18 review: Settings › Advanced › Compatibility rendering keeps the 3.17 path (full 256 px icons).
        try { px = _m.Icon > 0 && !CompositedWindow.Compatibility ? Arctolite.Core.Icons.IconDiskCache.Pixels(_m.Icon, ImageDecode.DpiScale(this)) : 0; }
        catch (Exception ex) { Arctolite.Services.Log.Info("Icon size: " + ex.Message); }
        if (px == _iconPx) return;
        if (_iconPx > 0) _vm.Icons.KeepOnlySize(px); // the old size's bitmaps go
        _iconPx = px;
        // The pages not shown yet are decoded off the UI thread now, so swiping to them finds their icons ready.
        if (px > 0 && px != _prefetchedPx)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                if (_iconPx != px || _prefetchedPx == px) return;
                _prefetchedPx = px;
                var apps = new List<AppEntry>();
                for (int p = 0; p < _vm.Engine.PageCount; p++)
                    foreach (var t in _vm.Engine.Page(p).Tiles)
                    {
                        if (t.IsFolder) apps.AddRange(FolderAppsOf(t).Take(9).Select(id => _vm.Library.Get(id)).OfType<AppEntry>());
                        else if (t.AppId is { } id && _vm.Library.Get(id) is { } a) apps.Add(a);
                    }
                _vm.Icons.Prefetch(apps, px);
            });
    }

    void EnsureIcons(int page)
    {
        if (page < 0 || page >= _vm.Engine.PageCount || !_iconPages.Add(page)) return;
        foreach (var t in _vm.Engine.Page(page).Tiles)
            if (_tiles.TryGetValue(t.Id, out var v)) Fill(v, t, page);
    }

    /// <summary>Only the current page and its neighbours are rendered; others are hidden (cheap virtualisation).</summary>
    void UpdateVirtualization()
    {
        int cur = _vm.CurrentPage;
        EnsureIcons(cur); EnsureIcons(cur - 1); EnsureIcons(cur + 1);
        foreach (var v in _tiles.Values)
        {
            if (v.Visibility == Visibility.Collapsed && _vm.Library.Get(v.AppId ?? "") is null && !v.IsFolder) continue;
            v.Visibility = Math.Abs(v.Page - cur) <= 1 || _mode == Mode.Dragging ? Visibility.Visible : Visibility.Hidden;
        }
    }

    void BuildDots()
    {
        int n = Pages;
        if (_dots.Children.Count != n)
        {
            _dots.Children.Clear();
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                var hit = new Border { Width = 26, Height = 30, Background = Brushes.Transparent, Cursor = Cursors.Hand };
                var dot = new Border { Width = L.PageDotSize, Height = L.PageDotSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                hit.Child = dot;
                hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; GoToPage(idx); };
                System.Windows.Automation.AutomationProperties.SetName(hit, $"Page {idx + 1} of {n}");
                _dots.Children.Add(hit);
            }
        }
        // Liquid glass by default: small hollow rings, the current page filled. Or solid dots, or a pill.
        double d = L.PageDotSize;
        var style = L.PageDots;
        var c = Theme.Text.Color;
        for (int i = 0; i < _dots.Children.Count; i++)
        {
            var hit = (Border)_dots.Children[i];
            var dot = (Border)hit.Child;
            bool cur = i == CurrentIndex;
            hit.Width = Math.Max(24, d * 2.6);
            bool lib = LibraryOn && i == LibraryIndex;
            System.Windows.Automation.AutomationProperties.SetName(hit, lib ? "App Library" : $"Page {i + 1} of {_dots.Children.Count}");
            if (lib)
            {
                // The App Library is a different kind of page, so its indicator is a small 2×2 grid glyph, not a dot.
                LibraryGlyph(dot, d, cur, style, c);
                continue;
            }
            dot.Child = null;
            dot.Height = d;
            dot.CornerRadius = new CornerRadius(d / 2);
            switch (style)
            {
                case PageDotStyle.Glass:
                    dot.Background = new SolidColorBrush(Color.FromArgb(cur ? (byte)0xE6 : (byte)0x1F, c.R, c.G, c.B));
                    dot.BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B));
                    dot.BorderThickness = new Thickness(Math.Max(1, d / 6));
                    dot.Opacity = 1;
                    Anim.Set(dot, WidthProperty, d);
                    break;
                case PageDotStyle.Solid:
                    dot.Background = Theme.Text; dot.BorderThickness = new Thickness(0);
                    dot.Opacity = cur ? 1 : 0.35;
                    Anim.Set(dot, WidthProperty, d);
                    break;
                default:
                    dot.Background = Theme.Text; dot.BorderThickness = new Thickness(0);
                    dot.Opacity = cur ? 1 : 0.35;
                    Anim.To(dot, WidthProperty, cur ? d * 2.5 : d, 220, Anim.EaseOut);
                    break;
            }
        }
        _dots.Opacity = L.PageDotOpacity;
        _dots.Visibility = n <= 1 && !_vm.Editing ? Visibility.Hidden : (L.PageIndicator == IndicatorPosition.Hidden ? Visibility.Collapsed : Visibility.Visible);
    }

    /// <summary>Draws the App Library's page indicator: four small rounded squares (a grid), filled/bright when it's
    /// the page showing, faint otherwise — matching the chosen dot style's on/off look. Own brushes (never Theme's).</summary>
    static void LibraryGlyph(Border dot, double d, bool cur, PageDotStyle style, Color c)
    {
        double size = Math.Max(8, d * 1.5), cell = (size - 2) / 2;
        Anim.Set(dot, WidthProperty, size);
        dot.Height = size;
        dot.CornerRadius = new CornerRadius(0);
        dot.Background = Brushes.Transparent;
        dot.BorderThickness = new Thickness(0);
        dot.Opacity = style == PageDotStyle.Glass ? 1 : (cur ? 1 : 0.35);
        byte fillA = style == PageDotStyle.Glass ? (cur ? (byte)0xE6 : (byte)0x1F) : (byte)0xFF;
        var fill = new SolidColorBrush(Color.FromArgb(fillA, c.R, c.G, c.B));
        var edge = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B));
        if (dot.Child is not System.Windows.Controls.Primitives.UniformGrid grid)
        {
            grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2 };
            for (int k = 0; k < 4; k++) grid.Children.Add(new Border());
            dot.Child = grid;
        }
        foreach (Border sq in grid.Children)
        {
            sq.Width = cell; sq.Height = cell;
            sq.CornerRadius = new CornerRadius(Math.Max(1, cell / 3.5));
            sq.Background = fill;
            sq.BorderBrush = edge;
            sq.BorderThickness = new Thickness(style == PageDotStyle.Glass ? Math.Max(0.8, cell / 5) : 0);
        }
    }

    public void GoToPage(int page, double velocity = 0, bool animate = true)
    {
        if (_tpActive) { _tpActive = false; _tpIdle.Stop(); }
        page = Math.Clamp(page, 0, Math.Max(0, Pages - 1));
        var homePage = Arctolite.Core.Layout.LibraryPagePosition.PageAt(page, _vm.Engine.PageCount, LibraryOn);
        bool toLibrary = homePage is null;
        if (_onLibrary && !toLibrary) _library?.Reset(); // leaving the library: back to its folders next time
        _onLibrary = toLibrary;
        if (_library is not null) { _library.Active = toLibrary; if (toLibrary) _library.EnsureFresh(); }
        if (homePage is { } hp) _vm.CurrentPage = hp;
        SnapTo(page, animate, velocity);
        BuildDots();
        UpdateVirtualization();
        PageChanged?.Invoke();
    }

    void SnapTo(int page, bool animate, double velocity)
    {
        double target = -page * W;
        if (!animate) { Anim.Set(_stripX, TranslateTransform.XProperty, target); return; }
        double dist = Math.Abs(_stripX.X - target);
        double v = Math.Max(Math.Abs(velocity), 1.2); // DIP per ms
        double ms = Math.Clamp(dist / v * 1.6, 160, 380);
        Anim.To(_stripX, TranslateTransform.XProperty, target, ms, Anim.Decelerate);
    }

    /// <summary>Staggered entrance for the visible page (launcher opening).</summary>
    public void PlayEntrance()
    {
        if (!Anim.Active || !_vm.Data.Settings.Animations.StaggeredEntrance) return;
        var visible = _tiles.Values.Where(v => v.Page == _vm.CurrentPage).OrderBy(v => v.Slot).ToList();
        int i = 0;
        foreach (var v in visible)
        {
            double delay = Math.Min(i++ * 14, 260);
            Anim.Set(v.ScaleT, ScaleTransform.ScaleXProperty, 0.82);
            Anim.Set(v.ScaleT, ScaleTransform.ScaleYProperty, 0.82);
            Anim.Set(v, OpacityProperty, 0);
            Anim.To(v.ScaleT, ScaleTransform.ScaleXProperty, 1, 420, Anim.Spring, null, 0.82, delay);
            Anim.To(v.ScaleT, ScaleTransform.ScaleYProperty, 1, 420, Anim.Spring, null, 0.82, delay);
            Anim.To(v, OpacityProperty, 1, 240, Anim.EaseOut, null, 0, delay);
        }
    }

    public void RefreshEditing()
    {
        foreach (var v in _tiles.Values) v.SetEditing(_vm.Editing, _vm.Data.Settings.Animations.Wiggle, !v.IsFolder);
        if (_library is not null && (_library.Visibility == Visibility.Visible) != LibraryOn)
        {
            // Editing hides the library page (and Done brings it back): back to the last Home page if it was showing.
            if (_onLibrary && !LibraryOn) { _onLibrary = false; _library.Reset(); }
            Rebuild(false);
            return;
        }
        BuildDots();
    }

    public TileView? FindTile(string tileId) => _tiles.GetValueOrDefault(tileId);
    /// <summary>Every tile view (all pages; the interactive tutorial picks one on screen).</summary>
    public IEnumerable<TileView> Tiles => _tiles.Values;
    public TileView? FindApp(string appId) => _tiles.Values.FirstOrDefault(v => v.AppId == appId);

    public Rect RectInRoot(FrameworkElement e)
    {
        if (Root is null) return Rect.Empty;
        try
        {
            var t = e.TransformToAncestor(Root);
            return t.TransformBounds(new Rect(0, 0, e.ActualWidth > 0 ? e.ActualWidth : e.Width, e.ActualHeight > 0 ? e.ActualHeight : e.Height));
        }
        catch { return Rect.Empty; }
    }

    /// <summary>Screen rect of a tile's icon (for the folder zoom and launch animations).</summary>
    public Rect IconRectInRoot(TileView v)
    {
        var r = RectInRoot(v);
        if (r.IsEmpty) return r;
        double sx = r.Width / Math.Max(1, v.Width);
        return new Rect(r.X + (r.Width - _m.Icon * sx) / 2, r.Y + 4 * sx, _m.Icon * sx, _m.Icon * sx);
    }

    // ───────────────────────────── activation & keyboard ─────────────────────────────

    void Activate(TileView v)
    {
        if (v.IsFolder) FolderActivated?.Invoke(v);
        else AppActivated?.Invoke(v);
    }

    public void FocusFirstTile()
    {
        var first = _tiles.Values.Where(v => v.Page == _vm.CurrentPage && v.Visibility == Visibility.Visible).OrderBy(v => v.Slot).FirstOrDefault();
        first?.Focus();
    }

    /// <summary>Arrow-key navigation across slots and pages.</summary>
    public bool MoveFocus(TileView from, Key key)
    {
        int cols = _m.Cols, cap = _m.Capacity;
        int page = from.Page, slot = from.Slot;
        int target = key switch { Key.Left => slot - 1, Key.Right => slot + 1, Key.Up => slot - cols, Key.Down => slot + cols, _ => slot };
        if (key == Key.Left && slot % cols == 0) { page--; target = slot + cols - 1; }
        if (key == Key.Right && slot % cols == cols - 1) { page++; target = slot - cols + 1; }
        if (page < 0 || page >= _vm.Engine.PageCount) return false;
        if (target < 0 || target >= cap) return false;
        var tiles = _tiles.Values.Where(v => v.Page == page && v.Visibility != Visibility.Collapsed).ToList();
        var exact = tiles.FirstOrDefault(v => v.Slot == target)
                    ?? tiles.OrderBy(v => Math.Abs(v.Slot - target)).FirstOrDefault();
        if (exact is null) return false;
        if (page != _vm.CurrentPage) GoToHomePage(page);
        exact.Focus();
        if (_vm.Data.Settings.Accessibility.AnnounceNames) Ui.Announce(exact, exact.Label);
        return true;
    }

    // ───────────────────────────── pointer input ─────────────────────────────

    /// <summary>The tile under a point in root coordinates (for file drops).</summary>
    public TileView? TileAtRoot(Point rootPoint) => Root is null || !IsVisible ? null : TileAt(Root.TranslatePoint(rootPoint, _pageArea));

    TileView? TileAt(Point pageAreaPoint)
    {
        if (OnLibrary) return null; // the library page has no Home tiles
        var (slot, _) = _m.SlotAt(pageAreaPoint);
        if (!_m.Contains(slot, pageAreaPoint)) return null;
        return _tiles.Values.FirstOrDefault(v => v.Page == _vm.CurrentPage && v.Slot == slot && v.Visibility == Visibility.Visible);
    }

    bool FromDots(object source)
    {
        for (var d = source as DependencyObject; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
            if (d == _dots || (_emptyState is not null && d == _emptyState)) return true;
        return false;
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        if (FromDots(e.OriginalSource)) return;
        if (OnLibrary && _library!.IsInteractive(e.OriginalSource)) return; // the library's search field and Back button
        var tp = e.GetTouchPoint(_pageArea);
        if (G.PalmRejection && (tp.Size.Width > 90 || tp.Size.Height > 90)) { e.Handled = true; return; } // a palm, not a finger
        e.Handled = true;
        CaptureTouch(e.TouchDevice);
        PointerDown(e.TouchDevice.Id, tp.Position, true);
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        if (!_pointers.ContainsKey(e.TouchDevice.Id)) return;
        e.Handled = true;
        PointerMove(e.TouchDevice.Id, e.GetTouchPoint(_pageArea).Position);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        if (!_pointers.ContainsKey(e.TouchDevice.Id)) return;
        e.Handled = true;
        var p = e.GetTouchPoint(_pageArea).Position;
        PointerUp(e.TouchDevice.Id, p);
        ReleaseTouchCapture(e.TouchDevice);
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        if (_pointers.ContainsKey(e.TouchDevice.Id)) PointerUp(e.TouchDevice.Id, _lastPos, cancelled: true);
    }

    const int MouseId = -1;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e)) return;
        if (OnLibrary && _library!.IsInteractive(e.OriginalSource)) return;
        if (e.ChangedButton == MouseButton.Right && OnLibrary)
        {
            e.Handled = true;
            if (!_library!.HoldAt(ToLibrary(e.GetPosition(_pageArea)))) ContextMenuRequested?.Invoke(null, new Rect(e.GetPosition(Root), new Size(1, 1)));
            return;
        }
        if (e.ChangedButton == MouseButton.Right)
        {
            e.Handled = true;
            var p = e.GetPosition(_pageArea);
            var tile = TileAt(p);
            ContextMenuRequested?.Invoke(tile, tile is null ? new Rect(e.GetPosition(Root), new Size(1, 1)) : RectInRoot(tile));
            return;
        }
        if (e.ChangedButton != MouseButton.Left || FromDots(e.OriginalSource)) return;
        e.Handled = true;
        CaptureMouse();
        // A pen arrives as the mouse: it gets the finger's wobble allowance, so press-and-hold to drag isn't a swipe.
        PointerDown(MouseId, e.GetPosition(_pageArea), e.StylusDevice is not null);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Ui.FromTouch(e) || !_pointers.ContainsKey(MouseId)) return;
        PointerMove(MouseId, e.GetPosition(_pageArea));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e) || e.ChangedButton != MouseButton.Left || !_pointers.ContainsKey(MouseId)) return;
        e.Handled = true;
        var p = e.GetPosition(_pageArea);
        PointerUp(MouseId, p);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pointers.ContainsKey(MouseId)) PointerUp(MouseId, _lastPos, cancelled: true);
    }

    // ───────────────────────────── mouse wheel and touchpad ─────────────────────────────

    DateTime _lastWheelEvent, _lastWheelFlip;
    double _wheelAcc;
    bool _wheelLocked;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_mode != Mode.None || _tpActive) return; // a diagonal two-finger swipe also sends vertical wheel input
        if (OnLibrary && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { _library!.ScrollBy(-e.Delta); return; } // the library scrolls
        // Ctrl + wheel (also what a touchpad pinch sends) resizes icons.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (G.TouchpadPinchToResize) WheelZoom(e.Delta);
            return;
        }
        // Shift + wheel always changes pages. Otherwise vertical scrolling does what's chosen in settings
        // (by default: down = Arctolite Center, up = open windows), wherever the pointer is.
        bool pages = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || (G.DownAction == VerticalAction.Pages && G.UpAction == VerticalAction.Pages);
        var now = DateTime.UtcNow;
        double quiet = (now - _lastWheelEvent).TotalMilliseconds;
        _lastWheelEvent = now;
        bool notched = e.Delta % 120 == 0; // a real mouse wheel; touchpads send small smooth deltas
        if (quiet > 180) { _wheelLocked = false; _wheelAcc = 0; }
        if (notched && (now - _lastWheelFlip).TotalMilliseconds > 280) _wheelLocked = false;
        if (_wheelLocked) return;
        _wheelAcc += e.Delta;
        if (Math.Abs(_wheelAcc) < 120) return;
        int dir = _wheelAcc < 0 ? 1 : -1;
        _wheelAcc = 0;
        _wheelLocked = true; // one action per touchpad swipe (including its inertia)
        _lastWheelFlip = now;
        if (pages) GoToPage(CurrentIndex + dir);
        else VerticalScroll?.Invoke(dir > 0); // wheel down (negative delta) = "down"
    }

    readonly DispatcherTimer _tpIdle = new() { Interval = TimeSpan.FromMilliseconds(130) };
    bool _tpActive;
    int _tpStartPage;
    double _tpOffset;

    /// <summary>Two-finger horizontal touchpad scroll: the pages follow the fingers, then snap.</summary>
    public void TouchpadScroll(int delta)
    {
        if (_mode != Mode.None || _vm.Engine.PageCount == 0) return;
        if (!_tpActive)
        {
            _tpActive = true;
            _tpStartPage = CurrentIndex;
            if (LibraryNear) _library!.EnsureFresh();
            _tpOffset = _stripX.X + _tpStartPage * W; // keep any in-flight snap position
            Anim.Set(_stripX, TranslateTransform.XProperty, _stripX.X);
            if (_tpIdle.Tag is null) { _tpIdle.Tag = true; _tpIdle.Tick += (_, _) => EndTouchpadScroll(); }
        }
        _tpOffset = Math.Clamp(_tpOffset - delta * 1.1 * G.TouchpadSensitivity, -W, W);
        double x = -_tpStartPage * W + _tpOffset;
        double min = -(Pages - 1) * W, max = 0;
        if (x > max) x = max + Rubber(x - max);
        if (x < min) x = min - Rubber(min - x);
        Anim.Set(_stripX, TranslateTransform.XProperty, x); // wins over any snap animation started meanwhile
        _tpIdle.Stop();
        _tpIdle.Start();
    }

    void EndTouchpadScroll()
    {
        _tpIdle.Stop();
        if (!_tpActive) return;
        _tpActive = false;
        if (_mode != Mode.None) return; // a finger or the mouse took over the pages
        int page = _tpStartPage;
        if (_tpOffset < -W * 0.15) page++;
        else if (_tpOffset > W * 0.15) page--;
        GoToPage(page);
    }

    /// <summary>Flip one page (three-finger swipe, keyboard). dir = +1 next, -1 previous.</summary>
    public void Flip(int dir)
    {
        if (_mode != Mode.None) return;
        if (_tpActive) { _tpIdle.Stop(); _tpActive = false; }
        GoToPage(CurrentIndex + dir);
    }

    readonly DispatcherTimer _zoomIdle = new() { Interval = TimeSpan.FromMilliseconds(350) };
    bool _zooming;

    void WheelZoom(int delta)
    {
        if (!_zooming)
        {
            _zooming = true;
            _pinchBaseIcon = L.IconSize;
            Anim.Set(_pinch, ScaleTransform.ScaleXProperty, 1);
            Anim.Set(_pinch, ScaleTransform.ScaleYProperty, 1);
            var pos = Mouse.GetPosition(_pageArea);
            _pinch.CenterX = pos.X; _pinch.CenterY = pos.Y;
            if (_zoomIdle.Tag is null)
            {
                _zoomIdle.Tag = true;
                _zoomIdle.Tick += (_, _) =>
                {
                    _zoomIdle.Stop();
                    _zooming = false;
                    double newSize = Math.Round(Math.Clamp(_pinchBaseIcon * _pinch.ScaleX, 40, 220) / 4) * 4;
                    Anim.Scale(_pinch, 1, 200);
                    if (Math.Abs(newSize - _pinchBaseIcon) >= 4) PinchResized?.Invoke(newSize);
                };
            }
        }
        double s = Math.Clamp(_pinch.ScaleX * Math.Pow(1.0015, delta), 40 / _pinchBaseIcon, 220 / _pinchBaseIcon);
        _pinch.ScaleX = _pinch.ScaleY = s;
        _zoomIdle.Stop();
        _zoomIdle.Start();
    }

    void PointerDown(int id, Point p, bool touch)
    {
        if (_tpActive) { _tpActive = false; _tpIdle.Stop(); }
        _pointers[id] = p;
        if (_pointers.Count == 2 && touch && G.PinchToResize && !OnLibrary && _mode is Mode.Pressing or Mode.Panning)
        {
            StartPinch();
            return;
        }
        if (_pointers.Count > 1) return;
        _primaryId = id;
        _isTouch = touch;
        _downPos = _lastPos = p;
        _longFired = false;
        _samples.Clear();
        AddSample(p);
        _mode = Mode.Pressing;
        _pressed = TileAt(p);
        _pressed?.Press(true);
        if (OnLibrary) _library!.PressAt(ToLibrary(p));
        _longPress.Interval = TimeSpan.FromMilliseconds(G.LongPressMs);
        _longPress.Start();
    }

    void PointerMove(int id, Point p)
    {
        _pointers[id] = p;
        if (_mode == Mode.Pinching) { UpdatePinch(); return; }
        if (id != _primaryId) return;
        _lastPos = p;
        AddSample(p);
        var d = p - _downPos;
        switch (_mode)
        {
            case Mode.Pressing:
                double threshold = _isTouch ? G.DragThreshold : 5;
                if (d.Length < threshold) return;
                _longPress.Stop();
                if (_pressed is not null && (_vm.Editing || _longFired))
                {
                    if (_longFired) CloseMenuRequested?.Invoke();
                    _vm.Editing = true;
                    RefreshEditing();
                    BeginDrag(_pressed, p);
                    return;
                }
                _pressed?.Press(false);
                _pressed = null;
                if (OnLibrary) _library!.Release();
                if (_longFired) return;
                if (OnLibrary && Math.Abs(d.Y) > Math.Abs(d.X))
                {
                    _mode = Mode.LibraryScroll; // up and down on the library scrolls it
                    _libScrollLast = p.Y;
                    return;
                }
                if (LibraryNear) _library!.EnsureFresh(); // it may slide into view
                if (Math.Abs(d.X) >= Math.Abs(d.Y))
                {
                    _mode = Mode.Panning;
                    _panStart = _stripX.X;
                    Anim.Set(_stripX, TranslateTransform.XProperty, _panStart);
                }
                else if (!_vm.Editing && ((d.Y > 0 && G.DownAction is not (VerticalAction.Nothing or VerticalAction.Pages)) || (d.Y < 0 && G.UpAction is not (VerticalAction.Nothing or VerticalAction.Pages))))
                {
                    _mode = Mode.Vertical;
                    Anim.Set(_areaY, TranslateTransform.YProperty, 0);
                    Anim.Set(_pageArea, OpacityProperty, 1);
                }
                else
                {
                    _mode = Mode.Panning;
                    _panStart = _stripX.X;
                    Anim.Set(_stripX, TranslateTransform.XProperty, _panStart);
                }
                break;
            case Mode.Panning:
                double x = _panStart + d.X;
                double min = -(Pages - 1) * W, max = 0;
                if (x > max) x = max + Rubber(x - max);
                if (x < min) x = min - Rubber(min - x);
                _stripX.X = x;
                break;
            case Mode.Vertical:
                double dy = d.Y;
                _areaY.Y = dy > 0 ? Rubber(dy) * 1.2 : -Rubber(-dy) * 1.2;
                _pageArea.Opacity = dy < 0 ? Math.Max(0.4, 1 + dy / 600) : 1;
                break;
            case Mode.Dragging:
                DragMove(p);
                break;
            case Mode.LibraryScroll:
                _library?.ScrollBy(_libScrollLast - p.Y);
                _libScrollLast = p.Y;
                break;
        }
    }

    double _libScrollLast;

    static double Rubber(double over) => 0.55 * over / (1 + over / 400) ;

    void PointerUp(int id, Point p, bool cancelled = false)
    {
        _pointers.Remove(id);
        if (_mode == Mode.Pinching)
        {
            if (_pointers.Count < 2) EndPinch();
            return;
        }
        if (id != _primaryId) return;
        _longPress.Stop();
        var mode = _mode;
        _mode = Mode.None;
        _primaryId = int.MinValue;
        var d = p - _downPos;
        switch (mode)
        {
            case Mode.Pressing:
                _pressed?.Press(false);
                if (OnLibrary) { if (!cancelled && !_longFired) _library!.TapAt(ToLibrary(p)); else _library!.Release(); break; }
                if (cancelled || _longFired) break;
                if (_pressed is not null)
                {
                    if (_vm.Editing && !_pressed.IsFolder) { /* tap in edit mode does nothing for apps */ }
                    else Activate(_pressed);
                }
                else if (_vm.Editing)
                {
                    _vm.Editing = false; // tap on empty background leaves edit mode
                    RefreshEditing();
                }
                break;
            case Mode.Panning:
                double v = Velocity().X;
                int page = CurrentIndex;
                if (!cancelled && (Math.Abs(v) > 0.35 || Math.Abs(d.X) > W * 0.4))
                    page += d.X < 0 ? 1 : -1;
                GoToPage(page, v);
                break;
            case Mode.Vertical:
                double vy = Velocity().Y;
                bool fire = !cancelled && (Math.Abs(d.Y) > 110 || Math.Abs(vy) > 0.7);
                Anim.To(_areaY, TranslateTransform.YProperty, 0, 320, Anim.Spring);
                Anim.Fade(_pageArea, 1, 200);
                if (fire)
                {
                    if (d.Y > 0) VerticalSwipe?.Invoke(true);
                    else if (d.Y < 0) VerticalSwipe?.Invoke(false);
                }
                break;
            case Mode.Dragging:
                EndDrag(cancelled);
                break;
            case Mode.LibraryScroll:
                // A flick keeps the list moving a little, like a phone.
                double fv = Velocity().Y;
                if (!cancelled && Math.Abs(fv) > 0.4) _library?.ScrollBy(-fv * 220);
                break;
        }
        _pressed = null;
    }

    void OnLongPress()
    {
        if (_mode != Mode.Pressing) return;
        _longFired = true;
        if (OnLibrary) { _library!.HoldAt(ToLibrary(_lastPos)); return; }
        if (_pressed is not null)
        {
            if (_vm.Editing) { _longFired = false; return; } // in edit mode a hold just waits for the drag
            _pressed.Press(false);
            _pressed.Pop();
            ContextMenuRequested?.Invoke(_pressed, RectInRoot(_pressed));
        }
        else
        {
            _vm.Editing = true;
            RefreshEditing();
        }
    }

    void AddSample(Point p)
    {
        long now = Environment.TickCount64;
        _samples.Add((now, p));
        while (_samples.Count > 2 && now - _samples[0].t > 100) _samples.RemoveAt(0);
    }

    Vector Velocity()
    {
        if (_samples.Count < 2) return new Vector();
        var a = _samples[0]; var b = _samples[^1];
        double dt = Math.Max(1, b.t - a.t);
        return (b.p - a.p) / dt;
    }

    // ───────────────────────────── pinch ─────────────────────────────

    void StartPinch()
    {
        _longPress.Stop();
        _pressed?.Press(false);
        _pressed = null;
        if (_mode == Mode.Panning) GoToPage(CurrentIndex);
        _mode = Mode.Pinching;
        var pts = _pointers.Values.Take(2).ToArray();
        _pinchStartDist = Math.Max(20, (pts[0] - pts[1]).Length);
        Anim.Set(_pinch, ScaleTransform.ScaleXProperty, 1);
        Anim.Set(_pinch, ScaleTransform.ScaleYProperty, 1);
        _pinchBaseIcon = L.IconSize;
        var mid = new Point((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
        _pinch.CenterX = mid.X; _pinch.CenterY = mid.Y;
    }

    void UpdatePinch()
    {
        if (_pointers.Count < 2) return;
        var pts = _pointers.Values.Take(2).ToArray();
        double s = Math.Clamp((pts[0] - pts[1]).Length / _pinchStartDist, 40 / _pinchBaseIcon, 220 / _pinchBaseIcon);
        _pinch.ScaleX = _pinch.ScaleY = s;
    }

    void EndPinch()
    {
        _mode = Mode.None;
        _primaryId = int.MinValue;
        double s = _pinch.ScaleX;
        double newSize = Math.Round(Math.Clamp(_pinchBaseIcon * s, 40, 220) / 4) * 4;
        Anim.Scale(_pinch, 1, 200);
        if (Math.Abs(newSize - _pinchBaseIcon) >= 4) PinchResized?.Invoke(newSize);
        foreach (var k in _pointers.Keys.ToList()) _pointers.Remove(k);
    }

    // ───────────────────────────── drag and drop ─────────────────────────────

    void BeginDrag(TileView view, Point p)
    {
        if (DragLayer is null || Root is null) return;
        _mode = Mode.Dragging;
        _dragTileId = view.TileId;
        _dragAppId = view.AppId;
        _dragBefore = _vm.Engine.Doc.DeepClone();
        _lastSlot = view.Slot;
        _slotSince = DateTime.UtcNow;
        ClearFolderIntent();
        _edgeSince = null;

        var rect = RectInRoot(view);
        var rootP = _pageArea.TranslatePoint(p, Root);
        _grabOffset = new Point(rootP.X - rect.X, rootP.Y - rect.Y);
        _ghost = view.CloneForDrag(_m, L);
        DragLayer.Children.Add(_ghost);
        _ghost.MoveTo(new Point(rect.X, rect.Y), false);
        Anim.Scale(_ghost.ScaleT, 1.12, 200, Anim.Spring);
        view.Press(false);
        Anim.Set(view, OpacityProperty, 0);
        _dragTick.Start();
        UpdateVirtualization();
    }

    /// <summary>Starts a drag that began inside an open folder (the folder already moved the app onto the home grid).</summary>
    public void BeginExternalDrag(string tileId, TileView ghost, Point rootPoint, Point grabOffset, LayoutDoc before)
    {
        if (DragLayer is null || Root is null) return;
        Rebuild(false);
        _mode = Mode.Dragging;
        _externalDrag = true;
        _dragTileId = tileId;
        _dragAppId = _vm.Engine.FindTile(tileId)?.Tile.AppId;
        _dragBefore = before;
        _ghost = ghost;
        _grabOffset = grabOffset;
        _lastSlot = -1;
        _slotSince = DateTime.UtcNow;
        ClearFolderIntent();
        if (_tiles.TryGetValue(tileId, out var v)) Anim.Set(v, OpacityProperty, 0);
        _lastPos = Root.TranslatePoint(rootPoint, _pageArea);
        _dragTick.Start();
    }

    public void ExternalDragMove(Point rootPoint)
    {
        if (_mode != Mode.Dragging || Root is null) return;
        var p = Root.TranslatePoint(rootPoint, _pageArea);
        _lastPos = p;
        DragMove(p);
    }

    public void ExternalDragEnd(bool cancelled)
    {
        if (_mode != Mode.Dragging) return;
        _mode = Mode.None;
        EndDrag(cancelled);
    }

    void DragMove(Point p)
    {
        if (_ghost is null || Root is null) return;
        var rootP = _pageArea.TranslatePoint(p, Root);
        _ghost.MoveTo(new Point(rootP.X - _grabOffset.X, rootP.Y - _grabOffset.Y), false);
    }

    void DragTick()
    {
        if (_mode != Mode.Dragging || _dragTileId is null) { _dragTick.Stop(); return; }
        var p = _lastPos;
        var now = DateTime.UtcNow;
        const double edge = 44;
        bool atLeft = p.X < edge, atRight = p.X > W - edge;
        if (atLeft || atRight)
        {
            ClearFolderIntent();
            _edgeSince ??= now;
            if ((now - _edgeSince.Value).TotalMilliseconds >= G.EdgeFlipDelayMs)
            {
                _edgeSince = now;
                int next = _vm.CurrentPage + (atRight ? 1 : -1);
                if (next >= 0)
                {
                    if (next >= _vm.Engine.PageCount)
                    {
                        var last = _vm.Engine.Page(_vm.Engine.PageCount - 1);
                        if (last.Tiles.Count == 1 && last.Tiles[0].Id == _dragTileId) return; // already alone on the last page
                        _vm.Engine.EnsurePage(next);
                        Rebuild(false);
                    }
                    GoToHomePage(next);
                    _lastSlot = -1;
                }
            }
            return;
        }
        _edgeSince = null;

        bool overDock = _dragAppId is not null && Root is not null && DockHitTest?.Invoke(_pageArea.TranslatePoint(p, Root)) == true;
        if (overDock != _overDock) { _overDock = overDock; DockHover?.Invoke(overDock); }
        if (overDock) { ClearFolderIntent(); return; }

        // Where the dragged icon's centre is (not the finger, which may hold it by a corner): over another app's icon
        // a folder starts forming, and after a moment's hold dropping makes the folder (or puts it in that folder).
        var ic = DraggedIconCenter(p);
        var g = _m.Drop;
        int slot = g.SlotAt(ic.X, ic.Y);
        var target = HomeDrop.MergeTarget(_vm.Engine, g, _vm.CurrentPage, ic.X, ic.Y, _dragTileId, _dragAppId, _hover.Target);
        if (target is not null)
        {
            if (_hover.Target is { } old && old != target.Id) ClearFolderIntent();
            var state = _hover.Update(target.Id, Environment.TickCount64);
            ShowFolderLook(target.Id, state == FolderHoverState.Armed ? 2 : 1);
            return;
        }
        ClearFolderIntent();

        if (slot != _lastSlot) { _lastSlot = slot; _slotSince = now; return; }
        if ((now - _slotSince).TotalMilliseconds < 120) return;
        var cur = _vm.Engine.FindTile(_dragTileId);
        if (cur is null) return;
        if (cur.Value.Page == _vm.CurrentPage && cur.Value.Tile.Slot == slot) return;
        if (_vm.Engine.MoveTile(_dragTileId, _vm.CurrentPage, slot))
            Rebuild(true);
    }

    /// <summary>The centre of the dragged icon, in page-area coordinates, for the pointer at <paramref name="p"/>.</summary>
    Point DraggedIconCenter(Point p) => new(p.X - _grabOffset.X + _m.TileW / 2, p.Y - _grabOffset.Y + 4 + _m.Icon / 2);

    void ShowFolderLook(string tileId, int level)
    {
        if (level == _hoverLook) return;
        _hoverLook = level;
        if (_tiles.TryGetValue(tileId, out var tv)) tv.SetFolderForming(level);
    }

    void ClearFolderIntent()
    {
        if (_hover.Target is not null && _tiles.TryGetValue(_hover.Target, out var tv)) tv.SetFolderForming(0);
        _hover.Reset();
        _hoverLook = 0;
    }

    void EndDrag(bool cancelled)
    {
        _dragTick.Stop();
        var ghost = _ghost;
        var tileId = _dragTileId;
        var appId = _dragAppId;
        var before = _dragBefore;
        _ghost = null;
        _dragTileId = null;
        _externalDrag = false;
        _mode = Mode.None;
        if (_overDock) { _overDock = false; DockHover?.Invoke(false); }
        if (ghost is null || tileId is null || before is null) { Rebuild(true); return; }

        Point? into = null;
        Point rootDrop = Root is not null ? _pageArea.TranslatePoint(_lastPos, Root) : default;
        if (!cancelled && appId is not null && DockHitTest?.Invoke(rootDrop) == true)
        {
            // Dropped on the dock: the app goes in the dock and stays where it was on the page.
            _vm.Engine.Replace(before);
            DroppedOnDock?.Invoke(appId, rootDrop);
        }
        else if (cancelled)
        {
            _vm.Engine.Replace(before);
        }
        else if (_hover.State == FolderHoverState.Armed && _hover.Target is { } targetId && appId is not null)
        {
            // Held over another app: a folder of the two (or into the folder).
            if (_tiles.TryGetValue(targetId, out var tv) && HomeDrop.Merge(_vm.Engine, tileId, appId, targetId, _vm.CategoryFor) is not null)
            {
                var r = IconRectInRoot(tv);
                into = new Point(r.X + r.Width / 2 - ghost.Width / 2, r.Y + r.Height / 2 - ghost.Height / 2 + 10);
            }
        }
        ClearFolderIntent();
        _vm.Engine.Normalize();
        if (Json.Serialize(before) != Json.Serialize(_vm.Engine.Doc)) _vm.Commit(before);
        Rebuild(true);

        // Fly the ghost to where the tile ended up (or into the folder), then drop it.
        Point dest;
        if (into is { } i) dest = i;
        else if (_tiles.TryGetValue(tileId, out var final))
        {
            var o = _m.SlotOrigin(final.Slot);
            var pageOffset = (StripIndex(final.Page) - CurrentIndex) * W;
            dest = _pageArea.TranslatePoint(new Point(o.X + pageOffset, o.Y), Root!);
        }
        else dest = new Point(ghost.MoveT.X, ghost.MoveT.Y);

        var finalView = _tiles.GetValueOrDefault(tileId);
        if (finalView is not null) { _landing.Add(tileId); Anim.Set(finalView, OpacityProperty, 0); }
        Anim.To(ghost.MoveT, TranslateTransform.XProperty, dest.X, 300, Anim.Spring);
        Anim.To(ghost.MoveT, TranslateTransform.YProperty, dest.Y, 300, Anim.Spring);
        Anim.Scale(ghost.ScaleT, into is null ? 1 : 0.3, 300, Anim.EaseOut, () =>
        {
            DragLayer?.Children.Remove(ghost);
            _landing.Remove(tileId);
            if (finalView is not null) Anim.Set(finalView, OpacityProperty, 1);
        });
        if (into is not null) Anim.Fade(ghost, 0, 300);
        UpdateVirtualization();
    }

    public bool IsDragging => _mode == Mode.Dragging;
}
