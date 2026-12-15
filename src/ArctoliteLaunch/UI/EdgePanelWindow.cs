using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// An edge panel that lives over every app, like on Samsung tablets:
///  • Top: a glass tab with the Arctolite Center icon — swipe down (or tap) for Arctolite Center.
///  • Bottom: a home-bar pill just above the taskbar — swipe up (or tap) for the open-windows view.
/// After 10 seconds without use it fades out completely and shrinks to a thin invisible strip along the edge, so it
/// never covers your apps but still catches a swipe from anywhere along that stretch of the edge. Hovering or
/// touching the strip brings the tab back. Scrolling over it works too.
/// </summary>
public sealed class EdgePanelWindow : Window
{
    public enum Side { Top, Bottom }

    readonly Side _side;
    readonly Border _tab;
    readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromSeconds(10) };
    bool _faded, _pressed, _moved, _sideways;
    Point _down;
    System.Drawing.Rectangle _screen, _work;
    double _fraction = 0.5;

    /// <summary>Swiped inward or tapped.</summary>
    public event Action? Triggered;
    /// <summary>Bottom pill: slid sideways (+1 = to the right = the previous app, -1 = back to the left). Fires again every
    /// 110 px of a long slide, so one slide can skip several apps.</summary>
    public event Action<int>? SwipedSideways;
    /// <summary>Scrolled over (mouse wheel / two fingers).</summary>
    public event Action? Scrolled;
    public bool AutoFade { get; set; } = true;
    /// <summary>Bottom pill: sliding sideways switches apps (off = sideways slides are ignored, swipes up still work).</summary>
    public bool SideSwipeEnabled { get; set; }

    const double TopTabW = 132, TopTabH = 32, BottomTabW = 170, BottomTabH = 24, StripH = 6;

    public EdgePanelWindow(Side side, string label)
    {
        _side = side;
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        // Every pixel takes input either way (the alpha-1 background below): composited by DWM when it can be.
        CompositedWindow.Setup(this, "Edge panel");
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Title = label;
        AutomationProperties.SetName(this, label);
        ToolTip = label;

        if (side == Side.Top)
        {
            _tab = new Border
            {
                Width = TopTabW, Height = TopTabH, CornerRadius = new CornerRadius(0, 0, 16, 16),
                Background = Theme.Flat ? Theme.GlassStrong : new SolidColorBrush(Color.FromArgb(0xC8, 0x1C, 0x20, 0x2A)),
                BorderBrush = Theme.Flat ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1, 0, 1, 1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.SlidersIcon(16, Brushes.White));
            var chevron = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = Brushes.White, Opacity = 0.7, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(chevron);
            _tab.Child = sp;
        }
        else
        {
            // A home-bar pill, like the bottom of an iPad or iPhone.
            _tab = new Border
            {
                Width = 120, Height = 6, CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7),
            };
        }
        // Alpha 1 keeps every pixel of the window hit-testable even when it looks fully transparent.
        Content = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Children = { _tab } };
        Stylus.SetIsPressAndHoldEnabled(this, false);

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
        _fade.Tick += (_, _) => { _fade.Stop(); FadeOut(); };
        MouseEnter += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            // A pointer that was simply resting there when the strip appeared doesn't count as "came to the edge".
            if (Native.GetCursorPos(out var cp) && _fadedAtCursor is { } f && f.X == cp.X && f.Y == cp.Y) return;
            Reveal();
        };
        MouseLeftButtonDown += (_, e) => { _pressed = true; _moved = false; _sideways = false; _down = e.GetPosition(this); CaptureMouse(); };
        MouseMove += (_, e) =>
        {
            if (!_pressed) return;
            var d = e.GetPosition(this) - _down;
            if (Math.Abs(d.Y) > 6 || Math.Abs(d.X) > 6) _moved = true;
            // Bottom pill: sliding along it switches apps (like the home bar on a phone).
            if (_side == Side.Bottom && SideSwipeEnabled && SwipedSideways is not null && Math.Abs(d.X) > (_sideways ? 110 : 36) && Math.Abs(d.X) > Math.Abs(d.Y) * 1.3)
            {
                _sideways = true;
                _down = new Point(e.GetPosition(this).X, _down.Y);
                if (_faded) Reveal();
                SwipedSideways(d.X > 0 ? 1 : -1);
                return;
            }
            if (_sideways) return;
            bool inward = _side == Side.Top ? d.Y > 22 : d.Y < -22;
            if (inward) { _pressed = false; ReleaseMouseCapture(); Fire(); }
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (!_pressed) return;
            _pressed = false;
            ReleaseMouseCapture();
            if (_moved) return;
            // A tap on the visible tab opens it; a tap on the invisible strip just brings the tab back.
            if (_faded) Reveal(); else Fire();
        };
        LostMouseCapture += (_, _) => _pressed = false;
        MouseWheel += (_, e) => { e.Handled = true; Reveal(); Scrolled?.Invoke(); };
    }

    void Fire()
    {
        Reveal();
        Triggered?.Invoke();
    }

    /// <summary>Positions the panel on a screen (bounds and work area in physical pixels).</summary>
    public void Place(System.Drawing.Rectangle screen, System.Drawing.Rectangle work, double fraction)
    {
        bool moved = screen != _screen || work != _work || Math.Abs(fraction - _fraction) > 0.001;
        _screen = screen;
        _work = work;
        _fraction = fraction;
        if (!IsVisible) Show();
        // Re-placing (it happens every few seconds) must not restart the fade timer.
        if (!_placed || (!AutoFade && _faded)) { _placed = true; Reveal(); }
        else if (moved) { if (_faded) ApplyStripBounds(); else ApplyTabBounds(); }
        else if (AutoFade && !_faded && !_fade.IsEnabled) _fade.Start(); // fading was just turned on
    }

    bool _placed;
    Native.POINT? _fadedAtCursor;

    [System.Runtime.InteropServices.DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>Scaling of the screen the panel belongs on (not the one it happens to be on right now).</summary>
    double TargetDpi()
    {
        try
        {
            var mon = Native.MonitorFromPoint(new Native.POINT { X = _screen.X + _screen.Width / 2, Y = _screen.Y + _screen.Height / 2 }, 2);
            if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0) return dx / 96.0;
        }
        catch { }
        return Dpi;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Windows rescaled the window while moving it between screens: put it back exactly.
        Dispatcher.BeginInvoke(() => { if (_faded) ApplyStripBounds(); else ApplyTabBounds(); }, DispatcherPriority.Background);
    }

    void ApplyTabBounds()
    {
        double w = _side == Side.Top ? TopTabW + 24 : BottomTabW, h = _side == Side.Top ? TopTabH + 4 : BottomTabH;
        SetBounds(w, h, TargetDpi());
    }

    double Dpi => Math.Max(0.5, VisualTreeHelper.GetDpi(this).DpiScaleX);

    void Reveal()
    {
        _faded = false;
        ApplyTabBounds();
        Anim.Fade(_tab, 1, 160);
        _fade.Stop();
        if (AutoFade) _fade.Start();
    }

    void FadeOut()
    {
        if (!AutoFade) return;
        Anim.Fade(_tab, 0, 600, () =>
        {
            if (_fade.IsEnabled) return; // revealed again meanwhile
            _faded = true;
            _fadedAtCursor = Native.GetCursorPos(out var cp) ? cp : null;
            ApplyStripBounds();
        });
    }

    /// <summary>Faded: a thin invisible strip along the middle stretch of the edge — catches swipes, covers almost nothing.</summary>
    void ApplyStripBounds()
    {
        double dpi = TargetDpi();
        double screenW = _screen.Width / dpi;
        double w = Math.Max(260, screenW * (_side == Side.Top ? 0.5 : 0.32));
        SetBounds(w, StripH, dpi);
    }

    /// <summary>Sizes and places the panel in physical pixels, using the target screen's scaling.</summary>
    void SetBounds(double w, double h, double dpi)
    {
        int wPx = (int)Math.Round(w * dpi), hPx = (int)Math.Round(h * dpi);
        int x = _screen.X + (int)Math.Round(Math.Clamp((_screen.Width - wPx) * _fraction, 0, Math.Max(0, _screen.Width - wPx)));
        int y = _side == Side.Top ? _screen.Y : _work.Bottom - hPx;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            var cur = Dpi;
            Width = wPx / cur; Height = hPx / cur; Left = x / cur; Top = y / cur;
            return;
        }
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, wPx, hPx, Native.SWP_NOACTIVATE);
    }
}
