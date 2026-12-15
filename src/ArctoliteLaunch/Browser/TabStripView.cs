using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.UI.Browser;

/// <summary>What the tab strip shows for one tab (the window fills these in; the strip never touches the web view).</summary>
internal sealed class TabStripItem
{
    public required object Key { get; init; }
    public string Title = "", Host = "";
    public ImageSource? Icon;
    public bool Pinned, Private, Active, Loading, Playing, Muted, Asleep;
}

/// <summary>
/// 3.20: Arctolite Browser's tab strip, the Chrome/Firefox way, under the address bar: favicon, title, audio and close
/// on each tab; pinned tabs as small icon-only tabs at the left; the new-tab + after the last tab and the tab grid
/// ("all tabs") at the end. Tabs share the width down to a minimum, then the strip scrolls (arrows, the wheel, or a
/// finger). Drag a tab to move it (mouse: just drag; touch: touch and hold, then drag — a hold without dragging opens
/// its menu, so nothing needs a right-click). Middle-click closes, double-click the empty strip opens a new tab.
/// The tab showing gets the shared selection highlight (<see cref="SelectionRing"/>: the accent glow, or an outline,
/// per Settings › Appearance). Colours come from the browser bar's own brushes (<see cref="ApplyLook"/>); shared Theme
/// brushes are only ever assigned as plain values.
/// The tabs sit on a Canvas (no layout clip) whose clip is horizontal only, so the glow can spill over the toolbar.
/// </summary>
internal sealed class TabStripView : Grid
{
    readonly Canvas _viewport = new() { ClipToBounds = false };
    readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal };
    readonly TranslateTransform _scrollX = new();
    readonly MiniButton _left, _right, _add, _all;
    readonly Border _filler = new() { Background = Brushes.Transparent, MinWidth = 24 };
    readonly Dictionary<object, TabChip> _chips = new();
    readonly List<TabChip> _order = new();
    readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    TabChip? _hoverChip;
    bool _cardShown;
    DateTime _cardHidden = DateTime.MinValue;
    double _offset, _contentWidth, _viewWidth;
    bool _touch;

    internal Brush Fg = Brushes.White, Sub = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));
    internal readonly SolidColorBrush ActiveFill = new(Color.FromRgb(0x2C, 0x2C, 0x2E));
    internal readonly SolidColorBrush HoverFill = new(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    internal readonly SolidColorBrush PrivateFill = new(Color.FromArgb(0x55, 0x6E, 0x3C, 0xBC));
    internal readonly SolidColorBrush PrivateInk = new(Color.FromRgb(0xB9, 0x8C, 0xFF));
    internal readonly SolidColorBrush Divider = new(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    public event Action<object>? Activate, Close, Mute;
    public event Action<object, FrameworkElement>? Menu;
    public event Action<object, int>? Move;
    public event Action? NewTab, Overview;
    /// <summary>A press on the empty part of the strip (one click: move the window; the window decides).</summary>
    public event Action<MouseButtonEventArgs>? EmptyPressed;
    /// <summary>The mouse rested on a tab (preview card) or left it (null).</summary>
    public event Action<object?, FrameworkElement?>? Hover;

    public TabStripView()
    {
        _panel.RenderTransform = _scrollX;
        _viewport.Children.Add(_panel);
        _left = new MiniButton(this, Glyph.ChevronLeft, "Scroll tabs left", () => ScrollBy(-1));
        _right = new MiniButton(this, Glyph.ChevronRight, "Scroll tabs right", () => ScrollBy(1));
        _add = new MiniButton(this, Glyph.Add, "New tab (Ctrl+T)", () => NewTab?.Invoke());
        _all = new MiniButton(this, Glyph.Grid, "All tabs", () => Overview?.Invoke());
        foreach (var _ in Enumerable.Range(0, 6)) ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions[4].Width = new GridLength(1, GridUnitType.Star);
        Add(_left, 0); Add(_viewport, 1); Add(_right, 2); Add(_add, 3); Add(_filler, 4); Add(_all, 5);
        _left.Margin = new Thickness(4, 0, 0, 0);
        _all.Margin = new Thickness(0, 0, 8, 0);
        _filler.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; NewTab?.Invoke(); return; }
            EmptyPressed?.Invoke(e);
        };
        _filler.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; NewTab?.Invoke(); } };
        PreviewMouseWheel += (_, e) =>
        {
            if (_contentWidth <= _viewWidth + 0.5) return;
            e.Handled = true;
            SetOffset(_offset - e.Delta * 0.6);
        };
        _hoverTimer.Tick += (_, _) => { _hoverTimer.Stop(); if (_hoverChip is { IsMouseOver: true } c && !c.Dragging) { _cardShown = true; Hover?.Invoke(c.Item.Key, c); } };
        SizeChanged += (_, _) => Relayout();
        AutomationProperties.SetName(this, "Tabs");
        Touch = DetectTouch();
    }

    void Add(UIElement e, int col) { SetColumn(e, col); Children.Add(e); }

    /// <summary>A touch PC (any touchscreen): a taller strip and wider tabs.</summary>
    static bool DetectTouch()
    {
        try { foreach (TabletDevice d in Tablet.TabletDevices) if (d.Type == TabletDeviceType.Touch) return true; }
        catch (Exception) { }
        return false;
    }

    public bool Touch
    {
        get => _touch;
        set
        {
            _touch = value;
            Height = TabStripLayout.StripHeight(value);
            _viewport.Height = Height;
            foreach (var b in new[] { _left, _right, _add, _all }) b.Size(value ? 40 : 32);
            foreach (var c in _order) c.ApplySize();
            Relayout();
        }
    }

    internal double ChipHeight => Height - (_touch ? 8 : 8);

    /// <summary>The bar's look (light, dark, OLED): the window passes its own brushes.</summary>
    public void ApplyLook(Brush fg, Brush sub, Color activeFill, bool dark)
    {
        Fg = fg; Sub = sub;
        ActiveFill.Color = activeFill;
        var f = fg is SolidColorBrush sc ? sc.Color : Colors.White;
        HoverFill.Color = Color.FromArgb(dark ? (byte)0x1E : (byte)0x14, f.R, f.G, f.B);
        Divider.Color = Color.FromArgb(0x30, f.R, f.G, f.B);
        PrivateFill.Color = dark ? Color.FromArgb(0x55, 0x6E, 0x3C, 0xBC) : Color.FromArgb(0x40, 0x8E, 0x5C, 0xE0);
        PrivateInk.Color = dark ? Color.FromRgb(0xB9, 0x8C, 0xFF) : Color.FromRgb(0x6A, 0x2E, 0xC8);
        foreach (var b in new[] { _left, _right, _add, _all }) b.SetForeground(fg);
        foreach (var c in _order) c.Paint();
    }

    /// <summary>Shows these tabs (in this order), reusing the tab elements it already has.</summary>
    public void SetItems(IReadOnlyList<TabStripItem> items)
    {
        var keep = new HashSet<object>(items.Select(i => i.Key));
        foreach (var k in _chips.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            if (_hoverChip == _chips[k]) { _hoverChip = null; Hover?.Invoke(null, null); }
            _chips.Remove(k);
        }
        // Same tabs in the same order (the usual case: a title, an icon, loading): the elements stay where they are, so
        // a tab being pressed or dragged keeps its mouse capture.
        bool same = items.Count == _order.Count && items.Select(i => i.Key).SequenceEqual(_order.Select(c => c.Item.Key));
        if (!same) { _order.Clear(); _panel.Children.Clear(); }
        TabChip? active = null;
        bool pinnedBefore = false;
        foreach (var it in items)
        {
            if (!_chips.TryGetValue(it.Key, out var chip)) { chip = new TabChip(this); _chips[it.Key] = chip; }
            bool wasActive = chip.Item.Active;
            chip.Set(it);
            // A little more space after the pinned tabs.
            var margin = new Thickness(pinnedBefore && !it.Pinned ? 6 : 0, 0, TabStripLayout.Gap, 0);
            if (chip.Margin != margin) chip.Margin = margin;
            pinnedBefore = it.Pinned;
            if (!same) { _order.Add(chip); _panel.Children.Add(chip); }
            if (it.Active && (!wasActive || !same)) active = chip;
        }
        Relayout();
        if (active is not null) Dispatcher.BeginInvoke(() => BringIntoView(active), DispatcherPriority.Loaded);
    }

    /// <summary>Recomputes tab widths, the arrows and the scroll range.</summary>
    void Relayout()
    {
        if (ActualWidth <= 0) return;
        int pinned = _order.Count(c => c.Item.Pinned), normal = _order.Count - pinned;
        double fixedW = _add.Width + _all.Width + _all.Margin.Right + _filler.MinWidth + 8;
        double pinnedExtra = pinned > 0 && normal > 0 ? 6 : 0;
        double avail = Math.Max(0, ActualWidth - fixedW - pinnedExtra);
        var m = TabStripLayout.Measure(avail, pinned, normal, _touch);
        if (m.Overflow)
        {
            avail = Math.Max(0, avail - _left.Width - _right.Width - _left.Margin.Left);
            m = TabStripLayout.Measure(avail, pinned, normal, _touch);
        }
        _left.Visibility = _right.Visibility = m.Overflow ? Visibility.Visible : Visibility.Collapsed;
        foreach (var c in _order) { c.Width = c.Item.Pinned ? m.PinnedWidth : m.TabWidth; c.UpdateCloseVisibility(); }
        _contentWidth = m.ContentWidth + pinnedExtra;
        _viewWidth = m.Overflow ? avail : _contentWidth;
        _viewport.Width = _viewWidth;
        // Clip sideways only: the active tab's glow may spill up over the toolbar (the page below is its own window anyway).
        _viewport.Clip = new RectangleGeometry(new Rect(0, -30, _viewWidth, Height + 60));
        Canvas.SetTop(_panel, (Height - ChipHeight) / 2);
        SetOffset(_offset);
    }

    void SetOffset(double x)
    {
        _offset = Math.Clamp(x, 0, Math.Max(0, _contentWidth - _viewWidth));
        _scrollX.X = -_offset;
        _left.Opacity = _offset > 0.5 ? 1 : 0.35;
        _right.Opacity = _offset < _contentWidth - _viewWidth - 0.5 ? 1 : 0.35;
    }

    void ScrollBy(int dir) => SetOffset(_offset + dir * Math.Max(120, _viewWidth * 0.6));

    double LeftOf(TabChip c)
    {
        double x = 0;
        foreach (var o in _order) { x += o.Margin.Left; if (o == c) return x; x += o.Width + o.Margin.Right; }
        return x;
    }

    void BringIntoView(TabChip c)
    {
        if (!_order.Contains(c)) return;
        SetOffset(TabStripLayout.ScrollToShow(_offset, _viewWidth, LeftOf(c), c.Width));
    }

    // ───────── input on a tab (called by the tab) ─────────

    internal void Pressed(TabChip c) { HoverOff(); Activate?.Invoke(c.Item.Key); }
    internal void Closed(TabChip c) { HoverOff(); Close?.Invoke(c.Item.Key); }
    internal void Muted(TabChip c) => Mute?.Invoke(c.Item.Key);
    internal void MenuFor(TabChip c) { HoverOff(); Menu?.Invoke(c.Item.Key, c); }

    internal void HoverStart(TabChip c)
    {
        _hoverChip = c;
        _hoverTimer.Stop();
        // Moving along the strip with the card showing: the next tab's card comes at once.
        _hoverTimer.Interval = DateTime.UtcNow - _cardHidden < TimeSpan.FromMilliseconds(300) ? TimeSpan.FromMilliseconds(20) : TimeSpan.FromMilliseconds(450);
        _hoverTimer.Start();
    }

    internal void HoverEnd(TabChip c)
    {
        if (_hoverChip != c) return;
        _hoverTimer.Stop();
        _hoverChip = null;
        if (_cardShown) { _cardShown = false; _cardHidden = DateTime.UtcNow; }
        Hover?.Invoke(null, null);
    }

    void HoverOff() { _hoverTimer.Stop(); _cardShown = false; _cardHidden = DateTime.MinValue; if (_hoverChip is not null) { _hoverChip = null; Hover?.Invoke(null, null); } }

    /// <summary>A finger panned the strip by <paramref name="dx"/> since <paramref name="startOffset"/>.</summary>
    internal void Pan(double startOffset, double dx) => SetOffset(startOffset - dx);
    internal double Offset => _offset;

    /// <summary>Where a dragged tab would land (index among the tabs shown) with its left edge at <paramref name="left"/>.</summary>
    int DropIndex(TabChip dragged, double left)
    {
        // Within its own block (pinned tabs among the pinned): after every tab of the block whose middle it has passed.
        bool p = dragged.Item.Pinned;
        double center = left + dragged.Width / 2;
        int first = p ? 0 : _order.Count(c => c.Item.Pinned);
        return first + _order.Count(o => o != dragged && o.Item.Pinned == p && LeftOf(o) + o.Width / 2 < center);
    }

    internal void DragTo(TabChip c, double dx)
    {
        HoverOff();
        int from = _order.IndexOf(c);
        double left = LeftOf(c) + dx;
        // Auto-scroll while the tab is held past an edge.
        if (left - _offset < 0) SetOffset(_offset - 12);
        else if (left + c.Width - _offset > _viewWidth) SetOffset(_offset + 12);
        int to = DropIndex(c, left);
        c.Shift.X = dx;
        double step = c.Width + TabStripLayout.Gap;
        for (int i = 0; i < _order.Count; i++)
        {
            var o = _order[i];
            if (o == c) continue;
            o.Shift.X = to > from && i > from && i <= to ? -step : to < from && i >= to && i < from ? step : 0;
        }
    }

    internal void DragEnd(TabChip c, double dx, bool commit)
    {
        int from = _order.IndexOf(c);
        int to = DropIndex(c, LeftOf(c) + dx);
        foreach (var o in _order) o.Shift.X = 0;
        if (commit && to != from && from >= 0) Move?.Invoke(c.Item.Key, to);
    }

    // ───────── a small round icon button (close, mute, arrows, +, all tabs) ─────────

    internal sealed class MiniButton : Border
    {
        readonly TextBlock _glyph;
        readonly TabStripView _owner;
        readonly Action _click;
        bool _down;

        public MiniButton(TabStripView owner, string glyph, string name, Action click, double size = 32)
        {
            _owner = owner;
            _click = click;
            _glyph = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = owner.Fg };
            Child = _glyph;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Center;
            ToolTip = name;
            AutomationProperties.SetName(this, name);
            Focusable = false;
            Size(size);
        }

        public void Size(double size)
        {
            Width = Height = size;
            CornerRadius = new CornerRadius(size / 2);
            _glyph.FontSize = Math.Round(size * 0.36);
        }

        public string GlyphText { set => _glyph.Text = value; }
        public void SetForeground(Brush b) => _glyph.Foreground = b;

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); if (!Ui.FromTouch(e)) Background = _owner.HoverFill; }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Background = Brushes.Transparent; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            _down = true;
            CaptureMouse();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!_down) return;
            e.Handled = true;
            _down = false;
            ReleaseMouseCapture();
            var p = e.GetPosition(this);
            if (p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight) _click();
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => e.Handled = true;
        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _down = false; }
    }

    // ───────── one tab ─────────

    internal sealed class TabChip : Border
    {
        readonly TabStripView _owner;
        public TabStripItem Item = new() { Key = new object() };
        public readonly TranslateTransform Shift = new();
        readonly Grid _grid = new();
        readonly SelectionRing _ring = new();
        readonly Grid _box = new();
        readonly Image _icon = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock _globe = new() { FontFamily = Theme.IconFont, Text = Glyph.Globe, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TextBlock _privateMark = new() { FontFamily = Theme.IconFont, Text = Glyph.Hide, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        readonly Ellipse _spinner = new() { Width = 14, Height = 14, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 5, 3 }, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
        readonly RotateTransform _spin = new();
        readonly Grid _iconBox = new() { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel _lead = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly MiniButton _audio, _close;
        bool _hover, _spinning;
        // Pointer: press, drag (mouse moves; touch holds first), pan (touch moves), touch-and-hold menu.
        Point _downAt;
        bool _pressed, _isTouch, _held, _panning;
        public bool Dragging { get; private set; }
        double _panStart;
        readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(450) };

        public TabChip(TabStripView owner)
        {
            _owner = owner;
            RenderTransform = Shift;
            Cursor = Cursors.Arrow;
            VerticalAlignment = VerticalAlignment.Top;
            ClipToBounds = false;
            _spinner.RenderTransform = _spin;
            _iconBox.Children.Add(_globe);
            _iconBox.Children.Add(_icon);
            _iconBox.Children.Add(_spinner);
            _lead.Children.Add(_privateMark);
            _lead.Children.Add(_iconBox);
            _audio = new MiniButton(owner, Glyph.Volume, "Mute tab", () => _owner.Muted(this), 26);
            _close = new MiniButton(owner, Glyph.Close, "Close tab", () => _owner.Closed(this), 26);
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _box.Children.Add(_ring); // the whole tab's size, so its glow or outline goes round the tab
            _box.Children.Add(_grid);
            _grid.Children.Add(_lead);
            SetColumn(_title, 1); _grid.Children.Add(_title);
            SetColumn(_audio, 2); _grid.Children.Add(_audio);
            SetColumn(_close, 3); _grid.Children.Add(_close);
            _title.Margin = new Thickness(8, 0, 4, 0);
            Child = _box;
            _hold.Tick += (_, _) => OnHold();
            ApplySize();
            IsVisibleChanged += (_, _) => Spin();
        }

        static void SetColumn(UIElement e, int c) => Grid.SetColumn(e, c);

        public void ApplySize()
        {
            bool touch = _owner._touch;
            Height = _owner.ChipHeight;
            CornerRadius = new CornerRadius(Height / 2 > 14 ? 12 : Height / 2);
            _ring.Radius = CornerRadius.TopLeft;
            _grid.Margin = new Thickness(Item.Pinned ? 0 : 10, 0, Item.Pinned ? 0 : 4, 0);
            _audio.Size(touch ? 32 : 24);
            _close.Size(touch ? 34 : 24);
            _title.FontSize = Theme.Fs(touch ? 13.5 : 12.5);
        }

        public void Set(TabStripItem it)
        {
            bool wasActive = Item.Active;
            Item = it;
            ApplySize();
            string title = it.Title.Length > 0 ? it.Title : it.Host.Length > 0 ? it.Host : "New tab";
            _title.Text = title;
            _icon.Source = it.Icon;
            _icon.Visibility = it.Icon is not null && !it.Loading ? Visibility.Visible : Visibility.Collapsed;
            _globe.Visibility = it.Icon is null && !it.Loading ? Visibility.Visible : Visibility.Collapsed;
            _spinner.Visibility = it.Loading ? Visibility.Visible : Visibility.Collapsed;
            _privateMark.Visibility = it.Private && !it.Pinned ? Visibility.Visible : Visibility.Collapsed;
            _title.Visibility = it.Pinned ? Visibility.Collapsed : Visibility.Visible;
            _lead.HorizontalAlignment = it.Pinned ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            Grid.SetColumnSpan(_lead, it.Pinned ? 4 : 1);
            bool sound = it.Playing || it.Muted;
            _audio.GlyphText = it.Muted ? Glyph.Mute : Glyph.Volume;
            _audio.ToolTip = it.Muted ? "Unmute tab" : "Mute tab";
            AutomationProperties.SetName(_audio, it.Muted ? "Unmute tab" : "Mute tab");
            _audio.Visibility = sound && !it.Pinned ? Visibility.Visible : Visibility.Collapsed;
            // Pinned tabs: a small sound badge over the icon instead.
            _audio.HorizontalAlignment = HorizontalAlignment.Right;
            _ring.IsOn = it.Active;
            Panel.SetZIndex(this, it.Active ? 2 : 0);
            Opacity = it.Asleep && !it.Active ? 0.72 : 1;
            var name = (it.Private ? "Private tab: " : it.Pinned ? "Pinned tab: " : "Tab: ") + title + (it.Muted ? ", muted" : it.Playing ? ", playing sound" : "") + (it.Loading ? ", loading" : "");
            AutomationProperties.SetName(this, name);
            ToolTip = null; // the preview card shows the details
            UpdateCloseVisibility();
            Paint();
            Spin();
            if (wasActive != it.Active) InvalidateVisual();
        }

        internal void UpdateCloseVisibility()
        {
            bool show = !Item.Pinned && (Item.Active || _hover || Width >= 150 || _owner._touch && Width >= 130);
            _close.Visibility = show ? Visibility.Visible : Item.Pinned ? Visibility.Collapsed : Visibility.Hidden;
        }

        public void Paint()
        {
            var it = Item;
            Background = it.Active ? (it.Private ? _owner.PrivateFill : _owner.ActiveFill) : _hover ? _owner.HoverFill : it.Private ? _owner.PrivateFill : Brushes.Transparent;
            BorderThickness = new Thickness(it.Private ? 1 : 0);
            BorderBrush = it.Private ? _owner.PrivateInk : null;
            _title.Foreground = it.Active ? _owner.Fg : _owner.Sub;
            _title.FontWeight = it.Active ? FontWeights.SemiBold : FontWeights.Normal;
            _globe.Foreground = _owner.Sub;
            _privateMark.Foreground = _owner.PrivateInk;
            _spinner.Stroke = _owner.Fg;
            _audio.SetForeground(it.Muted ? _owner.Sub : _owner.Fg);
            _close.SetForeground(_owner.Fg);
        }

        /// <summary>The loading ring turns (its own transform; reduced motion or animations off: a still ring).</summary>
        void Spin()
        {
            bool want = Item.Loading && IsVisible && Anim.Enabled && !Anim.Reduced;
            if (want == _spinning) return;
            _spinning = want;
            if (want) _spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
            else _spin.BeginAnimation(RotateTransform.AngleProperty, null);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (Ui.FromTouch(e)) return;
            _hover = true;
            Paint();
            UpdateCloseVisibility();
            _owner.HoverStart(this);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Paint();
            UpdateCloseVisibility();
            _owner.HoverEnd(this);
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Handled) return;
            if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; _owner.Closed(this); return; }
            if (e.ChangedButton != MouseButton.Left) return;
            e.Handled = true;
            _downAt = e.GetPosition(_owner);
            _pressed = true;
            _isTouch = e.StylusDevice is not null;
            _held = _panning = false;
            Dragging = false;
            _panStart = _owner.Offset;
            CaptureMouse();
            _owner.HoverOff();
            if (_isTouch) { _hold.Stop(); _hold.Start(); }
            else _owner.Pressed(this); // mouse: the tab opens on press, like Chrome
        }

        void OnHold()
        {
            _hold.Stop();
            if (!_pressed || _panning) return;
            _held = true; // now dragging moves the tab; letting go without moving opens its menu
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_pressed || !IsMouseCaptured) return;
            var p = e.GetPosition(_owner);
            double dx = p.X - _downAt.X, dy = p.Y - _downAt.Y;
            if (_isTouch && !_held)
            {
                if (!_panning && Math.Abs(dx) > 8) { _panning = true; _hold.Stop(); }
                if (_panning) _owner.Pan(_panStart, dx);
                else if (Math.Abs(dy) > 12) _hold.Stop();
                return;
            }
            if (!Dragging && Math.Abs(dx) < 6) return;
            Dragging = true;
            _owner.DragTo(this, dx + (_owner.Offset - _panStart));
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton == MouseButton.Right)
            {
                e.Handled = true;
                if (e.StylusDevice is null) _owner.MenuFor(this); // touch's press-and-hold right-click: the hold below handles it
                return;
            }
            if (e.ChangedButton != MouseButton.Left || !_pressed) return;
            e.Handled = true;
            Finish(commit: true, e.GetPosition(_owner));
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (_pressed) Finish(commit: false, _downAt);
        }

        void Finish(bool commit, Point at)
        {
            _hold.Stop();
            bool wasDragging = Dragging, wasHeld = _held, wasPanning = _panning, touch = _isTouch;
            _pressed = false;
            Dragging = _held = _panning = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            double dx = at.X - _downAt.X + (_owner.Offset - _panStart);
            if (wasDragging) { _owner.DragEnd(this, dx, commit); return; }
            if (!commit || wasPanning) return;
            if (touch && wasHeld) { _owner.MenuFor(this); return; }
            if (touch) _owner.Pressed(this); // a tap
        }

        /// <summary>The glow drawn outside the tab isn't part of it: only the tab itself takes clicks and taps.</summary>
        protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
            !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);
    }
}
