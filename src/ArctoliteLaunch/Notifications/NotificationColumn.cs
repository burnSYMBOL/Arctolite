using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Notifications;
using Arctolite.Services;
using N = Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Notifications;

/// <summary>
/// Notification Center: a column beside Arctolite Center (left by default, or right — Settings › Notifications) that
/// opens and closes with it. Live Activities on top, then notifications grouped by app, newest first. Tap opens one,
/// × or a sideways swipe dismisses it, "Clear all" empties the list; everything else stays until dismissed.
/// <para>
/// It never takes focus (so Arctolite Center, which closes when it loses focus, stays open while you use the column).
/// Its brushes are its own (<see cref="NoteBrushes"/>).
/// </para>
/// </summary>
internal sealed class NotificationColumn : Window
{
    static NotificationColumn? _win;
    static GlassCenterWindow? _center;

    /// <summary>Called once when the launcher creates Arctolite Center.</summary>
    public static void Attach(GlassCenterWindow center)
    {
        if (_center == center) return;
        _center = center;
        center.Shown += () => center.Dispatcher.BeginInvoke(() => { try { Open(center); } catch (Exception ex) { Log.Warn("Notification column: " + ex.Message); } }, DispatcherPriority.Loaded);
        center.Hidden += () => _win?.Close(animate: true);
    }

    static void Open(GlassCenterWindow center)
    {
        if (NotificationHub.Settings.Column == ColumnSide.Off) return;
        NoteBrushes.Hook();
        _win ??= new NotificationColumn();
        _win.ShowBeside(center);
    }

    static void CloseCenter() => _center?.Close(animate: true);

    const double MaxWidth_ = 380, MinWidth_ = 300;
    readonly StackPanel _list = new();
    readonly ScrollViewer _scroll;
    readonly TranslateTransform _slide = new();
    readonly Border _root;
    readonly Ticker _tick = new(Arctolite.Core.Power.TickKind.Clock) { Interval = TimeSpan.FromSeconds(1) }; // 3.18: countdowns flip with the second
    readonly StackPanel _liveHost = new();
    readonly LiveCardsView _live;
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    IntPtr _hwnd;
    readonly bool _composited;
    bool _closing;
    ColumnSide _side;

    NotificationColumn()
    {
        Title = "Notification Center";
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        // Composited by DWM, the whole window rectangle takes input, so it's only as tall as its cards (SizeToContent,
        // up to the screen's height; the list scrolls past that): the empty space under them stays click-through as
        // with 3.16.3's layered window, where a click there goes to the app underneath (and closes Arctolite Center).
        _composited = CompositedWindow.Setup(this, "Notification Center") == Arctolite.Core.Settings.TransparencyPath.Composited;
        if (_composited) SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _scroll = new ScrollViewer
        {
            Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly, Focusable = false, Padding = new Thickness(10, 4, 10, 10),
        };
        _root = new Border { Child = _scroll, RenderTransform = _slide };
        Content = _root;
        _live = new LiveCardsView(_liveHost, double.NaN, new Thickness(0, 0, 0, 8), shadow: true)
        {
            Built = (card, a) => { if (a.App.Length > 0) card.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => CloseCenter()), handledEventsToo: true); },
        };
        _tick.Tick += (_, _) => _live.Tick();
        // 3.17: live rows ("2 min ago", progress) don't update while nobody can see the column; they catch up when seen.
        _tick.PauseWhileUnseen(this, resumed: () => _live.Tick(), stillWanted: () => IsVisible && !_closing);
        NotificationHub.HistoryChanged += () => { if (IsVisible && !_closing) Rebuild(); };
        NotificationHub.SettingsChanged += () => { if (IsVisible && !_closing) Rebuild(); };
        // Live Activities update in place (a download's progress doesn't rebuild the list).
        LiveActivities.Subscribe(() => { if (IsVisible && !_closing) _live.Refresh(NotificationHub.Live.Items); });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = (long)N.GetWindowLongPtr(_hwnd, N.GWL_EXSTYLE) | N.WS_EX_TOOLWINDOW | N.WS_EX_NOACTIVATE;
        N.SetWindowLongPtr(_hwnd, N.GWL_EXSTYLE, new IntPtr(ex));
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
    }

    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case N.WM_MOUSEACTIVATE: handled = true; return new IntPtr(N.MA_NOACTIVATE);
            case N.WM_POINTERACTIVATE: handled = true; return new IntPtr(N.PA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    void ShowBeside(GlassCenterWindow center)
    {
        _closing = false;
        _side = NotificationHub.Settings.Column;
        // Center's screen, in DIPs.
        double scale = 1;
        var src = PresentationSource.FromVisual(center);
        if (src?.CompositionTarget is not null) scale = src.CompositionTarget.TransformToDevice.M11;
        var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(center).Handle);
        var wa = screen.WorkingArea;
        double left = wa.X / scale, top = wa.Y / scale, w = wa.Width / scale, h = wa.Height / scale;
        // As wide as fits beside Center (it sits at the top centre), within 300–380.
        double room = (w - center.ActualWidth) / 2 - 20;
        Width = Math.Clamp(room, MinWidth_, MaxWidth_);
        if (_composited) MaxHeight = Math.Max(300, h - 20); // sized to its cards, up to this
        else Height = Math.Max(300, h - 20);
        Top = top + 10;
        Left = _side == ColumnSide.Right ? left + w - Width - 10 : left + 10;
        Rebuild();
        _scroll.ScrollToTop();
        double from = _side == ColumnSide.Right ? 60 : -60;
        Anim.Set(_slide, TranslateTransform.XProperty, from);
        Anim.Set(_root, OpacityProperty, 0);
        if (!IsVisible) Show();
        if (_hwnd != IntPtr.Zero) N.SetWindowPos(_hwnd, N.HWND_TOPMOST, 0, 0, 0, 0, N.SWP_NOACTIVATE | N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_SHOWWINDOW);
        Anim.To(_slide, TranslateTransform.XProperty, 0, 340, Anim.Spring);
        Anim.Fade(_root, 1, 160);
        _tick.Start();
    }

    void Close(bool animate)
    {
        if (!IsVisible || _closing) return;
        _closing = true;
        _tick.Stop();
        void Done() { if (_closing) { Hide(); _closing = false; _list.Children.Clear(); _live.Clear(); } }
        if (!animate || !Anim.Active) { Done(); return; }
        Anim.To(_slide, TranslateTransform.XProperty, _side == ColumnSide.Right ? 60 : -60, 180, Anim.EaseIn);
        Anim.Fade(_root, 0, 170, Done);
    }

    // ───────── content ─────────

    void Rebuild()
    {
        _list.Children.Clear();
        var groups = NotificationHub.Groups();
        _list.Children.Add(Header(groups.Sum(g => g.Items.Count)));
        _list.Children.Add(_liveHost);
        _live.Refresh(NotificationHub.Live.Items);

        if (groups.Count == 0)
        {
            var empty = NoteUi.Text("No notifications", 15, NoteBrushes.SubText);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 28, 0, 0);
            var pill = new Border { Background = NoteBrushes.Card, CornerRadius = new CornerRadius(22), Padding = new Thickness(16, 18, 16, 22), Child = empty, Margin = new Thickness(0, 4, 0, 0) };
            _list.Children.Add(pill);
            return;
        }
        foreach (var g in groups) _list.Children.Add(Group(g));
    }

    FrameworkElement Header(int count)
    {
        // Title on its own row (it was squeezed and ellipsised beside the buttons in a narrow column), buttons below.
        var box = new StackPanel { Margin = new Thickness(4, 6, 0, 10) };
        var title = NoteUi.Text("Notifications", 22, Brushes.White, FontWeights.SemiBold);
        title.FontFamily = Theme.DisplayFont;
        title.TextTrimming = TextTrimming.None;
        box.Children.Add(Scrim(title, 22, new Thickness(14, 4, 14, 6))); // white on a solid black pill: readable over any wallpaper
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var dnd = NotificationHub.DoNotDisturb;
        var dndBtn = NoteUi.TextButton(dnd ? "Do not disturb: on" : "Do not disturb", () => NotificationHub.SetDoNotDisturb(!NotificationHub.DoNotDisturb),
            dnd ? NoteBrushes.Accent : NoteBrushes.Card, dnd ? Brushes.White : NoteBrushes.Text);
        dndBtn.Margin = new Thickness(6, 0, 0, 0);
        if (count > 0)
        {
            var clear = NoteUi.TextButton("Clear all", NotificationHub.ClearAll, NoteBrushes.Card);
            clear.Margin = new Thickness(6, 0, 0, 0);
            bar.Children.Add(clear);
        }
        bar.Children.Add(dndBtn);
        box.Children.Add(bar);
        return box;
    }

    /// <summary>Puts white header text on a rounded, solid 100% black pill (#FF000000) so it reads over any wallpaper;
    /// a 60% scrim still let light wallpapers wash it out. Own frozen brush — not a shared Theme brush.</summary>
    static Border Scrim(TextBlock text, double radius, Thickness padding)
    {
        text.Effect = null;
        text.Foreground = Brushes.White;
        text.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Background = ScrimBrush, CornerRadius = new CornerRadius(radius), Padding = padding, Child = text,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    static readonly Brush ScrimBrush = MakeScrim();
    static Brush MakeScrim() { var b = new SolidColorBrush(Color.FromArgb(0xFF, 0, 0, 0)); b.Freeze(); return b; }

    FrameworkElement Group(NotificationGroup g)
    {
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var head = new DockPanel { Margin = new Thickness(6, 2, 0, 4) };
        var x = NoteUi.RoundButton(NoteUi.CloseGlyph, "Clear " + NoteUi.ShortName(g.AppName), () => NotificationHub.DismissApp(g.App), 26);
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(x);
        bool expanded = _expanded.Contains(g.App);
        int shown = expanded ? g.Items.Count : Math.Min(3, g.Items.Count);
        if (g.Items.Count > 3)
        {
            var more = NoteUi.TextButton(expanded ? "Show less" : $"+{g.Items.Count - 3} more", () => { if (!_expanded.Remove(g.App)) _expanded.Add(g.App); Rebuild(); }, NoteBrushes.Card);
            more.Margin = new Thickness(0, 0, 4, 0);
            DockPanel.SetDock(more, Dock.Right);
            head.Children.Add(more);
        }
        var name = NoteUi.Text(NoteUi.ShortName(g.AppName), 14, Brushes.White, FontWeights.SemiBold);
        head.Children.Add(Scrim(name, 14, new Thickness(10, 3, 10, 4)));
        box.Children.Add(head);
        foreach (var n in g.Items.Take(shown)) box.Children.Add(Card(n));
        return box;
    }

    Border Card(HubNotification n)
    {
        var card = NoteUi.NotificationCard(n, hideBody: false, () => NotificationHub.Dismiss(n.Id));
        card.Margin = new Thickness(0, 0, 0, 6);
        var slide = new TranslateTransform();
        card.RenderTransform = slide;
        Point down = default;
        bool pressed = false, dragging = false;
        card.MouseLeftButtonDown += (_, e) => { if (e.Handled) return; e.Handled = true; down = e.GetPosition(this); pressed = true; dragging = false; card.CaptureMouse(); };
        card.MouseMove += (_, e) =>
        {
            if (!pressed) return;
            var d = e.GetPosition(this) - down;
            if (!dragging && Math.Abs(d.X) > 10 && Math.Abs(d.X) > Math.Abs(d.Y)) dragging = true;
            if (dragging) slide.X = d.X;
        };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || !pressed) return;
            e.Handled = true;
            pressed = false;
            card.ReleaseMouseCapture();
            var d = e.GetPosition(this) - down;
            if (dragging && Math.Abs(d.X) > 90)
            {
                Anim.To(slide, TranslateTransform.XProperty, Math.Sign(d.X) * (ActualWidth + 40), 160, Anim.EaseIn, () => NotificationHub.Dismiss(n.Id));
                return;
            }
            if (dragging) { Anim.To(slide, TranslateTransform.XProperty, 0, 200, Anim.Spring); return; }
            CloseCenter();
            NotificationHub.Open(n);
        };
        card.LostMouseCapture += (_, _) => { if (pressed) { pressed = false; Anim.To(slide, TranslateTransform.XProperty, 0, 200, Anim.Spring); } };
        card.MouseEnter += (_, _) => card.Background = NoteBrushes.CardHover;
        card.MouseLeave += (_, _) => card.Background = NoteBrushes.Card;
        return card;
    }
}
