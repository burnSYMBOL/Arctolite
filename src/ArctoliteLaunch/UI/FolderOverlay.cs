using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;
using Arctolite.ViewModels;

namespace Arctolite.UI;

/// <summary>
/// An open folder: expands from its icon, blurs/dims the home screen, shows an editable name and a paged grid.
/// Apps can be launched, reordered, and dragged out onto the home screen.
/// </summary>
public sealed class FolderOverlay : Grid
{
    readonly LauncherViewModel _vm;
    readonly HomeView _home;
    readonly Rectangle _backdrop = new() { Fill = Theme.Dim, Opacity = 0 };
    readonly Border _panel;
    readonly ScaleTransform _panelScale = new(1, 1);
    readonly TranslateTransform _panelMove = new();
    readonly TextBox _title;
    readonly Grid _area = new() { ClipToBounds = true, Background = Brushes.Transparent };
    readonly Canvas _strip = new();
    readonly TranslateTransform _stripX = new();
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) }; // (the area already has AreaPad below the icons)
    readonly List<TileView> _views = new();
    readonly DispatcherTimer _longPress = new();
    readonly DispatcherTimer _dragTick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    GridMetrics _m = new();
    string? _folderId;
    Rect _origin;
    int _page;
    BlurEffect? _blur;

    // pointer state
    int _pid = int.MinValue;
    bool _touch, _longFired, _panning, _dragging, _handoff;
    Point _down, _last;
    double _panStart;
    TileView? _pressed;
    long _downTicks;
    TileView? _ghost;
    Point _grab;
    string? _dragApp;
    LayoutDoc? _before;
    DateTime? _outsideSince;
    DateTime? _edgeSince;
    int _lastIndex = -1;
    DateTime _indexSince;

    public Canvas? DragLayer { get; set; }
    public FrameworkElement? Root { get; set; }
    public bool IsOpen => _folderId is not null;
    public string? FolderTileId => _folderId;
    /// <summary>The page showing inside the open folder.</summary>
    public int Page => _page;
    /// <summary>Raised when the folder closes (by any means).</summary>
    public event Action? Closed;

    public event Action<string, TileView>? AppActivated;
    public event Action<TileView, Rect, string>? ContextMenuRequested;
    public event Action? CloseMenuRequested;

    LayoutSettings L => _vm.Data.Settings.Layout;

    /// <summary>
    /// Room round the icons inside the clipped area, for the selection glow or outline (it reaches past the tile), lift
    /// and badges: with the icon's own 4 DIP top margin, the accent glow's full reach (AccentGlowLogic.Room).
    /// </summary>
    const double AreaPad = Arctolite.Core.Tints.AccentGlowLogic.Room - 4;

    public FolderOverlay(LauncherViewModel vm, HomeView home)
    {
        _vm = vm;
        _home = home;
        Visibility = Visibility.Collapsed;
        Children.Add(_backdrop);

        _title = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.Text, CaretBrush = Theme.Text,
            FontFamily = Theme.DisplayFont, FontSize = Theme.Fs(30), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(AreaPad, 0, AreaPad, Math.Max(0, 14 - AreaPad)), SelectionBrush = Theme.AccentInk, MaxLength = 60,
        };
        System.Windows.Automation.AutomationProperties.SetName(_title, "Folder name");
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitName(); Keyboard.ClearFocus(); e.Handled = true; } };
        _title.LostKeyboardFocus += (_, _) => CommitName();

        _strip.RenderTransform = _stripX;
        _area.Children.Add(_strip);
        var stack = new StackPanel();
        stack.Children.Add(_title);
        stack.Children.Add(_area);
        stack.Children.Add(_dots);
        _panel = Ui.Glass(36, strong: false);
        _panel.Background = Theme.FolderFill;
        _panel.Padding = new Thickness(28 - AreaPad, 22, 28 - AreaPad, 18 - AreaPad);
        _panel.Child = stack;
        _panel.HorizontalAlignment = HorizontalAlignment.Center;
        _panel.VerticalAlignment = VerticalAlignment.Center;
        _panel.RenderTransformOrigin = new Point(0.5, 0.5);
        _panel.RenderTransform = new TransformGroup { Children = { _panelScale, _panelMove } };
        Children.Add(_panel);

        _longPress.Tick += (_, _) => { _longPress.Stop(); OnLongPress(); };
        _dragTick.Tick += (_, _) => DragTick();
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _vm.Icons.IconReady += id => { if (IsOpen && _views.Any(v => v.AppId == id)) Refresh(false); };
    }

    FolderModel? Folder => _folderId is null ? null : _vm.Engine.FindTile(_folderId)?.Tile.Folder;

    public void Open(TileView folderTile, Rect iconRect, int page = 0)
    {
        _folderId = folderTile.TileId;
        _origin = iconRect;
        _page = Math.Max(0, page); // (Refresh keeps it within the folder's pages)
        _handoff = false;
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        _title.Text = Folder?.Name ?? "Folder";
        Refresh(false);
        UpdateLayout();

        // Expand from the folder icon.
        var panelSize = new Size(_panel.ActualWidth, _panel.ActualHeight);
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double s0 = Math.Max(0.05, iconRect.Width / Math.Max(1, panelSize.Width));
        var o = new Point(iconRect.X + iconRect.Width / 2 - center.X, iconRect.Y + iconRect.Height / 2 - center.Y);
        Anim.Set(_panelScale, ScaleTransform.ScaleXProperty, s0);
        Anim.Set(_panelScale, ScaleTransform.ScaleYProperty, s0);
        Anim.Set(_panelMove, TranslateTransform.XProperty, o.X);
        Anim.Set(_panelMove, TranslateTransform.YProperty, o.Y);
        Anim.Set(_panel, OpacityProperty, 0.4);
        Anim.Scale(_panelScale, 1, 340, Anim.Spring);
        Anim.To(_panelMove, TranslateTransform.XProperty, 0, 340, Anim.Spring);
        Anim.To(_panelMove, TranslateTransform.YProperty, 0, 340, Anim.Spring);
        Anim.Fade(_panel, 1, 160);
        Anim.Fade(_backdrop, 1, 260);
        if (L.FolderBlur > 0 && !Anim.LowPower)
        {
            _blur = new BlurEffect { Radius = 0, RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian };
            _home.Effect = _blur;
            Anim.To(_blur, BlurEffect.RadiusProperty, L.FolderBlur, 280);
        }
        _views.FirstOrDefault()?.Focus();
    }

    public void Close(bool animate = true, bool keepForHandoff = false)
    {
        if (_folderId is null) return;
        CommitName();
        var homeTile = _home.FindTile(_folderId);
        var target = homeTile is not null ? _home.IconRectInRoot(homeTile) : _origin;
        _folderId = null;
        IsHitTestVisible = keepForHandoff;
        Closed?.Invoke();
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double s1 = Math.Max(0.05, target.Width / Math.Max(1, _panel.ActualWidth));
        void Finish()
        {
            if (_handoff) return;
            Visibility = Visibility.Collapsed;
            _home.Effect = null;
            _blur = null;
        }
        if (_blur is not null) Anim.To(_blur, BlurEffect.RadiusProperty, 0, 240);
        Anim.Fade(_backdrop, 0, 240);
        if (!animate || target.IsEmpty) { Anim.Fade(_panel, 0, 1); Finish(); return; }
        Anim.Scale(_panelScale, s1, 260, Anim.EaseOut);
        Anim.To(_panelMove, TranslateTransform.XProperty, target.X + target.Width / 2 - center.X, 260, Anim.EaseOut);
        Anim.To(_panelMove, TranslateTransform.YProperty, target.Y + target.Height / 2 - center.Y, 260, Anim.EaseOut);
        Anim.Fade(_panel, 0, 260, Finish);
    }

    void CommitName()
    {
        if (_folderId is null) return;
        var name = string.IsNullOrWhiteSpace(_title.Text) ? "Folder" : _title.Text.Trim();
        if (Folder is { } f && f.Name != name)
        {
            var id = _folderId;
            _vm.Mutate(e => { e.RenameFolder(id, name); return true; }, animate: false);
        }
    }

    /// <summary>Rebuilds the folder grid from the model.</summary>
    public void Refresh(bool animate)
    {
        var folder = Folder;
        if (folder is null) { if (IsOpen && !_dragging) Close(); return; }
        var ls = L.Clone();
        ls.LandscapeColumns = ls.PortraitColumns = L.FolderColumns;
        ls.LandscapeRows = ls.PortraitRows = L.FolderRows;
        ls.AutoGrid = false;
        ls.FixedColumns = true; // a folder has its own column count
        ls.MarginHorizontal = ls.MarginVertical = 0;
        ls.HorizontalSpacing = Math.Min(L.HorizontalSpacing, 36);
        ls.VerticalSpacing = Math.Min(L.VerticalSpacing, 26);
        ls.GridAlignment = GridAlignment.Top;
        double icon = L.IconSize * 0.92;
        var natural = GridMetrics.Compute(10000, 10000, ls, false, Theme.FontScale, Theme.MinTarget, icon);
        double needW = natural.Cols * natural.TileW + (natural.Cols - 1) * (natural.PitchX - natural.TileW);
        double needH = natural.Rows * natural.TileH + (natural.Rows - 1) * (natural.PitchY - natural.TileH);
        double maxW = Math.Max(200, (Root?.ActualWidth ?? 1200) * 0.86 - 60), maxH = Math.Max(200, (Root?.ActualHeight ?? 800) * 0.72 - 120);
        // The (clipped, paged) area keeps a margin round the icons so a selected app's outline, its lift and the edit
        // badges are never cut off: not under the folder name on the first row, nor at the sides of a page. The panel's
        // own padding is that much less, so the folder looks the same.
        double w = Math.Min(needW, maxW) + 2 * AreaPad, h = Math.Min(needH, maxH) + 2 * AreaPad;
        _area.Width = w; _area.Height = h;
        ls.MarginHorizontal = ls.MarginVertical = AreaPad;
        _m = GridMetrics.Compute(w, h, ls, false, Theme.FontScale, Theme.MinTarget, icon);
        int cap = _m.Capacity;
        var ids = _vm.FolderApps(folder);
        int pages = Math.Max(1, (ids.Count + cap - 1) / cap);
        _page = Math.Clamp(_page, 0, pages - 1);
        _title.IsReadOnly = false;

        while (_views.Count < ids.Count)
        {
            var v = new TileView();
            v.SetFocusBrush(Theme.AccentBrush); // when the selection glow falls back to an outline, a folder's is the accent, not white
            v.Activated += tv => { if (tv.AppId is not null) AppActivated?.Invoke(tv.AppId, tv); };
            v.ContextRequested += tv => ContextMenuRequested?.Invoke(tv, _home.RectInRoot(tv), _folderId ?? "");
            _views.Add(v);
            _strip.Children.Add(v);
        }
        while (_views.Count > ids.Count)
        {
            var v = _views[^1];
            _views.RemoveAt(_views.Count - 1);
            _strip.Children.Remove(v);
        }
        for (int i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            var app = _vm.Library.Get(id);
            var v = _views[i];
            var name = app is null ? id : _vm.Library.DisplayName(app);
            v.SetApp(id, id, name, app is null ? _vm.Icons.Placeholder(name) : _vm.Icons.Get(app, name));
            v.Configure(_m, L);
            v.Page = i / cap; v.Slot = i % cap;
            var o = _m.SlotOrigin(v.Slot);
            v.MoveTo(new Point(v.Page * w + o.X, o.Y), animate);
            v.SetEditing(_vm.Editing && !folder.IsSmart, _vm.Data.Settings.Animations.Wiggle, false);
            if (_dragging && id == _dragApp) Anim.Set(v, OpacityProperty, 0);
            else if (v.Opacity < 0.05) Anim.Set(v, OpacityProperty, 1);
        }
        _strip.Width = pages * w;
        Anim.Set(_stripX, TranslateTransform.XProperty, -_page * w);
        _dots.Children.Clear();
        if (pages > 1)
            for (int i = 0; i < pages; i++)
                _dots.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(4), Fill = Theme.Text, Opacity = i == _page ? 1 : 0.35 });
        if (!_title.IsKeyboardFocused) _title.Text = folder.Name;
    }

    public void Flip(int dir) => GoTo(_page + dir);

    void GoTo(int page)
    {
        var folder = Folder;
        if (folder is null) return;
        int pages = Math.Max(1, (_vm.FolderApps(folder).Count + _m.Capacity - 1) / _m.Capacity);
        _page = Math.Clamp(page, 0, pages - 1);
        Anim.To(_stripX, TranslateTransform.XProperty, -_page * _area.Width, 300, Anim.Decelerate);
        for (int i = 0; i < _dots.Children.Count; i++) ((UIElement)_dots.Children[i]).Opacity = i == _page ? 1 : 0.35;
    }

    public bool MoveFocus(TileView from, Key key)
    {
        int idx = _views.IndexOf(from);
        if (idx < 0) return false;
        int next = key switch { Key.Left => idx - 1, Key.Right => idx + 1, Key.Up => idx - _m.Cols, Key.Down => idx + _m.Cols, _ => idx };
        if (next < 0 || next >= _views.Count) return false;
        if (next / _m.Capacity != _page) GoTo(next / _m.Capacity);
        _views[next].Focus();
        if (_vm.Data.Settings.Accessibility.AnnounceNames) Ui.Announce(_views[next], _views[next].Label);
        return true;
    }

    public bool Contains(DependencyObject? d)
    {
        for (; d is not null; d = VisualTreeHelper.GetParent(d)) if (d == this) return true;
        return false;
    }

    // ───────── pointer handling ─────────

    TileView? TileAt(Point areaPoint)
    {
        var (slot, _) = _m.SlotAt(areaPoint);
        if (!_m.Contains(slot, areaPoint)) return null;
        return _views.FirstOrDefault(v => v.Page == _page && v.Slot == slot);
    }

    bool InPanel(Point rootPoint)
    {
        var p = TranslatePoint(rootPoint, _panel);
        return p.X >= 0 && p.Y >= 0 && p.X <= _panel.ActualWidth && p.Y <= _panel.ActualHeight;
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInTitle(d)) return;
        e.Handled = true;
        if (_pid != int.MinValue) return;
        CaptureTouch(e.TouchDevice);
        Down(e.TouchDevice.Id, e.GetTouchPoint(this).Position, true);
    }

    protected override void OnTouchMove(TouchEventArgs e) { if (e.TouchDevice.Id == _pid) { e.Handled = true; Move(e.GetTouchPoint(this).Position); } }
    protected override void OnTouchUp(TouchEventArgs e) { if (e.TouchDevice.Id == _pid) { e.Handled = true; var p = e.GetTouchPoint(this).Position; Up(p, false); ReleaseTouchCapture(e.TouchDevice); } }
    protected override void OnLostTouchCapture(TouchEventArgs e) { if (e.TouchDevice.Id == _pid) Up(_last, true); }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e) || (e.OriginalSource is DependencyObject d && IsInTitle(d))) return;
        e.Handled = true;
        var p = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Right)
        {
            var t = TileAt(TranslatePoint(p, _area));
            if (t is not null) ContextMenuRequested?.Invoke(t, _home.RectInRoot(t), _folderId ?? "");
            return;
        }
        if (e.ChangedButton != MouseButton.Left || _pid != int.MinValue) return;
        CaptureMouse();
        Down(-1, p, false);
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (!Ui.FromTouch(e) && _pid == -1) Move(e.GetPosition(this)); }
    protected override void OnMouseUp(MouseButtonEventArgs e) { if (!Ui.FromTouch(e) && _pid == -1 && e.ChangedButton == MouseButton.Left) { e.Handled = true; var p = e.GetPosition(this); Up(p, false); ReleaseMouseCapture(); } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_pid == -1) Up(_last, true); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { e.Handled = true; GoTo(_page + (e.Delta < 0 ? 1 : -1)); }

    bool IsInTitle(DependencyObject d)
    {
        for (; d is not null && d != this; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)) if (d == _title) return true;
        return false;
    }

    void Down(int id, Point p, bool touch)
    {
        if (!IsOpen) return;
        _pid = id; _touch = touch; _down = _last = p; _longFired = false; _panning = false;
        _downTicks = Environment.TickCount64;
        _pressed = InPanel(p) ? TileAt(TranslatePoint(p, _area)) : null;
        _pressed?.Press(true);
        _longPress.Interval = TimeSpan.FromMilliseconds(_vm.Data.Settings.Gestures.LongPressMs);
        if (_pressed is not null) _longPress.Start();
    }

    void Move(Point p)
    {
        _last = p;
        if (_dragging) { DragMove(p); return; }
        var d = p - _down;
        double th = _touch ? _vm.Data.Settings.Gestures.DragThreshold : 5;
        if (!_panning && d.Length < th) return;
        _longPress.Stop();
        if (!_panning && _pressed is not null && (_vm.Editing || _longFired) && Folder?.IsSmart != true)
        {
            if (_longFired) CloseMenuRequested?.Invoke();
            BeginDrag(_pressed, p);
            return;
        }
        if (!_panning)
        {
            _pressed?.Press(false);
            _pressed = null;
            if (_longFired) return;
            _panning = true;
            _panStart = _stripX.X;
            Anim.Set(_stripX, TranslateTransform.XProperty, _panStart);
        }
        _stripX.X = _panStart + d.X;
    }

    void Up(Point p, bool cancelled)
    {
        _longPress.Stop();
        _pid = int.MinValue;
        if (_dragging) { EndDrag(cancelled); return; }
        var d = p - _down;
        if (_panning)
        {
            _panning = false;
            double v = d.X / Math.Max(1, Environment.TickCount64 - _downTicks);
            GoTo(_page + (Math.Abs(d.X) > _area.Width * 0.3 || Math.Abs(v) > 0.5 ? (d.X < 0 ? 1 : -1) : 0));
            return;
        }
        _pressed?.Press(false);
        if (cancelled || _longFired) { _pressed = null; return; }
        if (_pressed is not null) { if ((!_vm.Editing || Folder?.IsSmart == true) && _pressed.AppId is not null) AppActivated?.Invoke(_pressed.AppId, _pressed); }
        else if (!InPanel(p)) Close();          // tap outside the folder closes it
        _pressed = null;
    }

    void OnLongPress()
    {
        if (_pressed is null || _panning) return;
        _longFired = true;
        if (_vm.Editing && Folder?.IsSmart != true) { _longFired = false; return; }
        _pressed.Press(false);
        _pressed.Pop();
        ContextMenuRequested?.Invoke(_pressed, _home.RectInRoot(_pressed), _folderId ?? "");
    }

    void BeginDrag(TileView v, Point p)
    {
        if (DragLayer is null || Root is null || v.AppId is null) return;
        _vm.Editing = true;
        _home.RefreshEditing();
        _dragging = true;
        _dragApp = v.AppId;
        _before = _vm.Engine.Doc.DeepClone();
        var r = _home.RectInRoot(v);
        var rp = TranslatePoint(p, Root);
        _grab = new Point(rp.X - r.X, rp.Y - r.Y);
        _ghost = v.CloneForDrag(_m, L);
        DragLayer.Children.Add(_ghost);
        _ghost.MoveTo(new Point(r.X, r.Y), false);
        Anim.Scale(_ghost.ScaleT, 1.12, 200, Anim.Spring);
        Anim.Set(v, OpacityProperty, 0);
        _outsideSince = null;
        _lastIndex = _views.IndexOf(v);
        _indexSince = DateTime.UtcNow;
        _dragTick.Start();
    }

    void DragMove(Point p)
    {
        if (_handoff) { _home.ExternalDragMove(TranslatePoint(p, Root!)); return; }
        if (_ghost is null || Root is null) return;
        var rp = TranslatePoint(p, Root);
        _ghost.MoveTo(new Point(rp.X - _grab.X, rp.Y - _grab.Y), false);
    }

    void DragTick()
    {
        if (!_dragging || _handoff || Root is null) { _dragTick.Stop(); return; }
        var rootP = TranslatePoint(_last, Root);
        if (!InPanel(rootP))
        {
            _outsideSince ??= DateTime.UtcNow;
            if ((DateTime.UtcNow - _outsideSince.Value).TotalMilliseconds > 260) HandOffToHome(rootP);
            return;
        }
        _outsideSince = null;
        var ap = TranslatePoint(_last, _area);
        const double edge = 30;
        bool atL = ap.X < edge && _page > 0, atR = ap.X > _area.Width - edge;
        if (atL || atR)
        {
            _edgeSince ??= DateTime.UtcNow;
            if ((DateTime.UtcNow - _edgeSince.Value).TotalMilliseconds >= _vm.Data.Settings.Gestures.EdgeFlipDelayMs)
            {
                _edgeSince = DateTime.UtcNow;
                GoTo(_page + (atR ? 1 : -1));
            }
            return;
        }
        _edgeSince = null;
        var (slot, _) = _m.SlotAt(ap);
        int index = Math.Min(_page * _m.Capacity + slot, (Folder?.AppIds.Count ?? 1) - 1);
        if (index != _lastIndex) { _lastIndex = index; _indexSince = DateTime.UtcNow; return; }
        if ((DateTime.UtcNow - _indexSince).TotalMilliseconds < 120 || _folderId is null || _dragApp is null) return;
        if (Folder!.AppIds.IndexOf(_dragApp) == index) return;
        _vm.Engine.MoveWithinFolder(_folderId, _dragApp, index);
        ReorderViews();
        Refresh(true);
    }

    void ReorderViews()
    {
        var folder = Folder;
        if (folder is null) return;
        var byApp = _views.ToDictionary(v => v.AppId ?? "", v => v);
        _views.Clear();
        foreach (var id in folder.AppIds) if (byApp.TryGetValue(id, out var v)) _views.Add(v);
    }

    void HandOffToHome(Point rootP)
    {
        if (_folderId is null || _dragApp is null || _ghost is null || _before is null) return;
        var folderId = _folderId;
        _vm.Engine.RemoveFromFolder(folderId, _dragApp);
        var tile = TileModel.ForApp(_dragApp);
        int page = _vm.CurrentPage;
        _vm.Engine.InsertTile(tile, page, _vm.Engine.Capacity - 1);
        _handoff = true;
        var ghost = _ghost;
        _ghost = null;
        Close(animate: true, keepForHandoff: true);
        _home.BeginExternalDrag(tile.Id, ghost, rootP, _grab, _before);
    }

    void EndDrag(bool cancelled)
    {
        _dragTick.Stop();
        _dragging = false;
        if (_handoff)
        {
            _handoff = false;
            _home.ExternalDragEnd(cancelled);
            Visibility = Visibility.Collapsed;
            _home.Effect = null;
            _blur = null;
            return;
        }
        var ghost = _ghost; _ghost = null;
        var app = _dragApp; _dragApp = null;
        if (cancelled && _before is not null) _vm.Engine.Replace(_before);
        else if (_before is not null && Json.Serialize(_before) != Json.Serialize(_vm.Engine.Doc)) _vm.Commit(_before);
        ReorderViews();
        Refresh(true);
        var target = _views.FirstOrDefault(v => v.AppId == app);
        if (ghost is null || DragLayer is null) return;
        if (target is null) { DragLayer.Children.Remove(ghost); return; }
        var o = _m.SlotOrigin(target.Slot);
        var dest = _area.TranslatePoint(new Point(o.X, o.Y), Root!);
        Anim.Set(target, OpacityProperty, 0);
        Anim.To(ghost.MoveT, TranslateTransform.XProperty, dest.X, 260, Anim.Spring);
        Anim.To(ghost.MoveT, TranslateTransform.YProperty, dest.Y, 260, Anim.Spring);
        Anim.Scale(ghost.ScaleT, 1, 260, Anim.Spring, () => { DragLayer.Children.Remove(ghost); Anim.Set(target, OpacityProperty, 1); });
    }
}
