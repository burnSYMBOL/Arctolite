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

/// <summary>Shows the hub's banners (UI thread). The stacking and timing rules are <see cref="BannerQueue"/> (Core).</summary>
internal static class BannerHost
{
    static BannerWindow? _win;
    static readonly BannerQueue Queue = new();
    static DispatcherTimer? _timer;

    static int Seconds => NotificationHub.Settings.BannerSeconds;

    public static void Show(HubNotification n)
    {
        NoteBrushes.Hook();
        if (!Queue.Push(n.Clone(), DateTime.UtcNow, Seconds)) return;
        Render(appear: n.Id);
    }

    public static void Withdraw(string app, string tag)
    {
        var gone = Queue.Visible.Where(v => string.Equals(v.App, app, StringComparison.OrdinalIgnoreCase) && v.Tag == tag).ToList();
        foreach (var g in gone) Queue.Remove(g.Id, DateTime.UtcNow, Seconds);
        if (gone.Count > 0) Render();
    }

    /// <summary>Swiped away or ×: the banner goes, the notification stays in Notification Center.</summary>
    internal static void Close(string id)
    {
        if (Queue.Remove(id, DateTime.UtcNow, Seconds)) Render();
    }

    /// <summary>Tapped: open it (and it leaves Notification Center, like on a phone).</summary>
    internal static void Tap(HubNotification n)
    {
        Close(n.Id);
        NotificationHub.Open(n);
    }

    static void Render(string? appear = null)
    {
        try
        {
            var visible = Queue.Visible;
            _win ??= new BannerWindow();
            _win.Show(visible, appear);
            if (_timer is null)
            {
                _timer = MakeTimer();
                // 3.17: banners don't count down while nobody can see them (display off, locked); expired ones go on the
                // first tick after that.
                Arctolite.UI.Seen.PresenceTimers.Pause(_timer, _win, stillWanted: () => Queue.Visible.Count > 0);
            }
            if (visible.Count > 0) _timer.Start(); else _timer.Stop();
        }
        catch (Exception ex) { Log.Warn("Banner: " + ex.Message); }
    }

    static DispatcherTimer MakeTimer()
    {
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) =>
        {
            bool held = _win?.Held == true;
            if (held) Queue.Extend(DateTime.UtcNow, Seconds);
            if (Queue.Expire(DateTime.UtcNow, Seconds, held)) Render();
        };
        return t;
    }
}

/// <summary>
/// The banner window: top centre of the screen the user is on, topmost, never takes focus (the app in front keeps the
/// keyboard), rounded cards with the app's icon, title and text, stacked newest on top. Tap opens the notification's
/// app at its deep link; swipe up or × puts it away (it stays in Notification Center); resting the pointer on it
/// keeps it. Its brushes are its own (<see cref="NoteBrushes"/>).
/// </summary>
internal sealed class BannerWindow : Window
{
    const double CardWidth = 420;
    readonly StackPanel _stack = new() { Margin = new Thickness(18, 10, 18, 24) };
    readonly Dictionary<string, Border> _cards = new();
    IntPtr _hwnd;

    public BannerWindow()
    {
        Title = "Arctolite notifications";
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        // Sized to its cards (SizeToContent): on the composited path only the thin shadow margins take input too.
        CompositedWindow.Setup(this, "Notification banner");
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Focusable = false;
        Content = _stack;
        Stylus.SetIsPressAndHoldEnabled(this, false);
    }

    /// <summary>The pointer is on a banner (it stays while it is).</summary>
    public bool Held => IsVisible && IsMouseOver;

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

    public void Show(IReadOnlyList<HubNotification> visible, string? appear)
    {
        // Cards no longer visible leave (fading up); new ones slide in from above.
        foreach (var id in _cards.Keys.Where(k => visible.All(v => v.Id != k)).ToList())
        {
            var gone = _cards[id];
            _cards.Remove(id);
            if (Anim.Active) Anim.Fade(gone, 0, 160, () => _stack.Children.Remove(gone));
            else _stack.Children.Remove(gone);
        }
        for (int i = 0; i < visible.Count; i++)
        {
            var n = visible[i];
            if (_cards.TryGetValue(n.Id, out var existing))
            {
                int at = _stack.Children.IndexOf(existing);
                if (at != i && at >= 0) { _stack.Children.RemoveAt(at); _stack.Children.Insert(Math.Min(i, _stack.Children.Count), existing); }
                continue;
            }
            var card = Card(n);
            _cards[n.Id] = card;
            _stack.Children.Insert(Math.Min(i, _stack.Children.Count), card);
            if (n.Id == appear && Anim.Active)
            {
                var t = new TranslateTransform(0, -30);
                card.RenderTransform = t;
                card.Opacity = 0;
                Anim.To(t, TranslateTransform.YProperty, 0, 340, Anim.Spring);
                Anim.Fade(card, 1, 180);
            }
        }
        if (visible.Count == 0)
        {
            if (IsVisible) Dispatcher.BeginInvoke(() => { if (_cards.Count == 0) Hide(); }, DispatcherPriority.Background);
            return;
        }
        Place();
        if (!IsVisible) Show();
        if (_hwnd != IntPtr.Zero) N.SetWindowPos(_hwnd, N.HWND_TOPMOST, 0, 0, 0, 0, N.SWP_NOACTIVATE | N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_SHOWWINDOW);
    }

    /// <summary>Top centre of the work area of the screen with the window in front (or the pointer).</summary>
    void Place()
    {
        try
        {
            var fg = N.GetForegroundWindow();
            var screen = fg != IntPtr.Zero ? System.Windows.Forms.Screen.FromHandle(fg) : System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            var wa = screen.WorkingArea;
            double scale = 1;
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget is not null) scale = src.CompositionTarget.TransformToDevice.M11;
            else
            {
                var mon = N.MonitorFromPoint(new N.POINT { X = wa.X + 1, Y = wa.Y + 1 }, 2);
                if (N.GetDpiForMonitor(mon, 0, out var dx, out _) == 0) scale = dx / 96.0;
            }
            double w = CardWidth + 36;
            Left = wa.X / scale + (wa.Width / scale - w) / 2;
            Top = wa.Y / scale + 4;
        }
        catch (Exception ex) { Log.Warn("Banner place: " + ex.Message); }
    }

    Border Card(HubNotification n)
    {
        bool hide = !NotificationHub.InArctolite; // private text isn't shown over other apps
        var card = NoteUi.NotificationCard(n, hide, () => BannerHost.Close(n.Id), CardWidth);
        card.Margin = new Thickness(0, 0, 0, 8);
        card.Effect = NoteUi.Shadow();
        var slide = new TranslateTransform();
        Point down = default;
        bool pressed = false, dragging = false;
        card.RenderTransform = slide;
        void Begin(Point p) { down = p; pressed = true; dragging = false; card.CaptureMouse(); }
        void Move(Point p)
        {
            if (!pressed) return;
            var d = p - down;
            if (!dragging && Math.Abs(d.Y) > 8) dragging = true;
            if (dragging) slide.Y = Math.Min(0, d.Y) + Math.Max(0, d.Y) * 0.2; // up follows the finger, down resists
        }
        void End(Point p)
        {
            if (!pressed) return;
            pressed = false;
            card.ReleaseMouseCapture();
            var d = p - down;
            if (dragging && d.Y < -36)
            {
                Anim.To(slide, TranslateTransform.YProperty, -120, 160, Anim.EaseIn, () => BannerHost.Close(n.Id));
                return;
            }
            if (dragging) { Anim.To(slide, TranslateTransform.YProperty, 0, 200, Anim.Spring); return; }
            BannerHost.Tap(n);
        }
        card.MouseLeftButtonDown += (_, e) => { if (e.Handled) return; e.Handled = true; Begin(e.GetPosition(this)); };
        card.MouseMove += (_, e) => Move(e.GetPosition(this));
        card.MouseLeftButtonUp += (_, e) => { if (e.Handled) return; e.Handled = true; End(e.GetPosition(this)); };
        card.LostMouseCapture += (_, _) => { if (pressed) { pressed = false; Anim.To(slide, TranslateTransform.YProperty, 0, 200, Anim.Spring); } };
        card.MouseEnter += (_, _) => card.Background = NoteBrushes.CardHover;
        card.MouseLeave += (_, _) => card.Background = NoteBrushes.Card;
        return card;
    }
}
