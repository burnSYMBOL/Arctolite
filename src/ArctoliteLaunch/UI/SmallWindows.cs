using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A slim, always-on-top, non-activating handle on a screen edge. Tap it or swipe it inward to open the launcher —
/// the touch-friendly way in, since Windows reserves true edge swipes for itself.
/// </summary>
public sealed class EdgeHandleWindow : Window
{
    readonly Border _pill;
    EdgeHandle _edge = EdgeHandle.Left;
    Point _down;
    bool _pressed;

    public event Action? Activate;
    /// <summary>Scrolled over (opens without toggling, when set).</summary>
    public event Action? Scrolled;
    /// <summary>Where along a top edge the handle sits (0 = left, 0.5 = center, 1 = right).</summary>
    public double TopPosition { get; set; } = 0.5;
    public string Label { set => System.Windows.Automation.AutomationProperties.SetName(this, value); }
    /// <summary>A round glass button with an icon instead of a slim pill (easier to see and hit).</summary>
    public bool ButtonStyle { get; set; }
    /// <summary>Icon shown in button style.</summary>
    public string ButtonGlyph { set => _glyph.Text = value; }
    readonly TextBlock _glyph = new() { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

    public EdgeHandleWindow()
    {
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        // The whole window takes input either way (the 1/255 background below): composited by DWM when it can be.
        CompositedWindow.Setup(this, "Launcher edge handle");
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Title = $"{Brand.Name} handle";
        _pill = new Border
        {
            CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        // A wider transparent hit area around the thin visible pill makes it easy to hit with a finger.
        Content = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Children = { _pill } };
        System.Windows.Automation.AutomationProperties.SetName(this, $"Open {Brand.Name}");
        Stylus.SetIsPressAndHoldEnabled(this, false);
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        };
        MouseLeftButtonDown += (_, e) => { _pressed = true; _down = e.GetPosition(this); CaptureMouse(); _pill.Opacity = 1; };
        MouseMove += (_, e) =>
        {
            if (!_pressed) return;
            var d = e.GetPosition(this) - _down;
            bool inward = _edge switch { EdgeHandle.Left => d.X > 24, EdgeHandle.Right => d.X < -24, _ => d.Y > 24 };
            if (inward) Fire();
        };
        MouseLeftButtonUp += (_, _) => { if (_pressed) Fire(); };
        // Scrolling over the handle (mouse wheel or two fingers) opens it too.
        MouseWheel += (_, e) => { e.Handled = true; if (Scrolled is not null) Scrolled(); else Activate?.Invoke(); };
        LostMouseCapture += (_, _) => { _pressed = false; _pill.Opacity = 0.8; };
    }

    void Fire()
    {
        _pressed = false;
        ReleaseMouseCapture();
        Activate?.Invoke();
    }

    /// <summary>Positions the handle on the given screen edge (bounds in physical pixels).</summary>
    public void Place(EdgeHandle edge, System.Drawing.Rectangle workArea, double dpiScale)
    {
        _edge = edge;
        if (ButtonStyle && edge == EdgeHandle.Top)
        {
            Width = 64; Height = 58;
            _pill.Width = _pill.Height = 46;
            _pill.CornerRadius = new CornerRadius(23);
            _pill.Background = new SolidColorBrush(Color.FromArgb(Theme.Flat ? (byte)0xFF : (byte)0xB0, 0x20, 0x24, 0x30));
            _pill.BorderBrush = Theme.Flat ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
            _pill.Child = _glyph;
            _glyph.Visibility = Visibility.Visible;
            _pill.Opacity = 0.92;
            double bx = workArea.X / dpiScale, bw = workArea.Width / dpiScale;
            Left = bx + Math.Clamp((bw - Width) * TopPosition, 0, bw - Width);
            Top = workArea.Y / dpiScale;
            _pill.HorizontalAlignment = HorizontalAlignment.Center;
            _pill.VerticalAlignment = VerticalAlignment.Top;
            _pill.Margin = new Thickness(0, 6, 0, 0);
            return;
        }
        _glyph.Visibility = Visibility.Collapsed;
        _pill.CornerRadius = new CornerRadius(4);
        _pill.Background = new SolidColorBrush(Color.FromArgb(Theme.Flat ? (byte)0xFF : (byte)0x90, 0xFF, 0xFF, 0xFF));
        _pill.BorderBrush = Theme.Flat ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
        double thick = 22, len = 140;
        bool vertical = edge is EdgeHandle.Left or EdgeHandle.Right;
        Width = vertical ? thick : len;
        Height = vertical ? len : thick;
        _pill.Width = vertical ? 6 : 90;
        _pill.Height = vertical ? 90 : 6;
        _pill.Opacity = 0.8;
        double wx = workArea.X / dpiScale, wy = workArea.Y / dpiScale, ww = workArea.Width / dpiScale, wh = workArea.Height / dpiScale;
        Left = edge switch { EdgeHandle.Left => wx, EdgeHandle.Right => wx + ww - Width, _ => wx + Math.Clamp((ww - Width) * TopPosition, 0, ww - Width) };
        Top = edge switch { EdgeHandle.Top => wy, _ => wy + (wh - Height) / 2 };
        _pill.HorizontalAlignment = edge == EdgeHandle.Left ? HorizontalAlignment.Left : edge == EdgeHandle.Right ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        _pill.VerticalAlignment = edge == EdgeHandle.Top ? VerticalAlignment.Top : VerticalAlignment.Center;
        _pill.Margin = new Thickness(2);
    }
}

/// <summary>Live frame-rate and timing readout. Hooks the render loop only while visible.</summary>
public sealed class PerfOverlay : Border
{
    readonly TextBlock _text = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Foreground = Brushes.White };
    int _frames;
    DateTime _since = DateTime.UtcNow;
    bool _hooked;
    double _fps;

    public Func<string>? Extra { get; set; }

    public PerfOverlay()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0));
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(10, 6, 10, 6);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(16);
        IsHitTestVisible = false;
        Child = _text;
        Visibility = Visibility.Collapsed;
    }

    Seen.FrameLoop? _loop;

    public void SetActive(bool on)
    {
        Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        // 3.17: a FrameLoop, so it also stops while nobody can see it and when unloaded.
        _loop ??= new Seen.FrameLoop(this, OnRendering, () => { _since = DateTime.UtcNow; _frames = 0; });
        if (on && !_hooked) { _since = DateTime.UtcNow; _frames = 0; }
        _hooked = on;
        _loop.Running = on;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        _frames++;
        var dt = (DateTime.UtcNow - _since).TotalSeconds;
        if (dt < 0.5) return;
        _fps = _frames / dt;
        _frames = 0;
        _since = DateTime.UtcNow;
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        _text.Text = $"{_fps:0} fps  •  {proc.WorkingSet64 / 1048576.0:0} MB  •  {Extra?.Invoke()}";
    }
}
