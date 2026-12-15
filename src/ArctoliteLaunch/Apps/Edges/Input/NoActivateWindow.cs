using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// A topmost window that never takes focus, so the app being typed into keeps it: WS_EX_NOACTIVATE (clicks and taps
/// don't activate it), WM_MOUSEACTIVATE → MA_NOACTIVATE for the mouse and pen, WM_POINTERACTIVATE → PA_NOACTIVATE for
/// touch, WS_EX_TOOLWINDOW (not in Alt+Tab or the taskbar), shown without activation.
/// WPF's own focus handling would call SetFocus on this window (and so activate it) when a focusable element is
/// clicked, so nothing inside may be focusable: <see cref="Unfocusable"/> runs over the content whenever it changes.
/// Positions are set in physical pixels (<see cref="PlacePx"/>) so it lands exactly on any mix of display scaling.
/// </summary>
internal class NoActivateWindow : Window
{
    public IntPtr Handle { get; private set; }
    readonly bool _framed;
    readonly bool _excludeFromCapture;

    /// <param name="framed">
    /// A DWM-framed window (rounded corners and a shadow from Windows) with a solid card (<see cref="CardTint"/>);
    /// false: a fully transparent window that draws everything itself (composited by DWM, or layered as in 3.16.3 —
    /// see <see cref="CompositedWindow"/>).
    /// </param>
    /// <param name="clickThrough">Unframed and made click-through (WS_EX_TRANSPARENT): keeps the layered 3.16.3 path.</param>
    public NoActivateWindow(bool framed = true, bool excludeFromCapture = false, bool clickThrough = false)
    {
        _framed = framed;
        _excludeFromCapture = excludeFromCapture;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (framed)
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });
        else
            CompositedWindow.Setup(this, GetType().Name, needsClickThrough: clickThrough);
        System.Windows.Input.Stylus.SetIsPressAndHoldEnabled(this, false);
        System.Windows.Input.Stylus.SetIsFlicksEnabled(this, false);
        System.Windows.Input.Stylus.SetIsTapFeedbackEnabled(this, false);
        // No keyboard focus may ever land here.
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(this, System.Windows.Input.KeyboardNavigationMode.None);
        Loaded += (_, _) => Unfocusable(this);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is DependencyObject d) Dispatcher.BeginInvoke(() => Unfocusable(d));
    }

    /// <summary>Makes every element under <paramref name="root"/> unfocusable (call again after adding controls).</summary>
    public static void Unfocusable(DependencyObject root)
    {
        if (root is UIElement u) u.Focusable = false;
        if (root is System.Windows.Controls.ScrollViewer sv) sv.Focusable = false;
        int n = 0;
        try { n = VisualTreeHelper.GetChildrenCount(root); } catch { }
        for (int i = 0; i < n; i++) Unfocusable(VisualTreeHelper.GetChild(root, i));
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) if (child is UIElement { Focusable: true } ue) ue.Focusable = false;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        var ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST));
        HwndSource.FromHwnd(Handle)?.AddHook(Hook);
        if (_excludeFromCapture) ExcludeFromCapture(Handle);
        if (_framed) ApplyFrame();
        Theme.Changed += ApplyFrameSoon;
        Closed += (_, _) => Theme.Changed -= ApplyFrameSoon;
    }

    void ApplyFrameSoon() { if (_framed && Handle != IntPtr.Zero) Dispatcher.BeginInvoke(ApplyFrame); }

    /// <summary>Windows' rounded frame and shadow (like Arctolite Center), dark or light to match; the card is solid.</summary>
    protected virtual void ApplyFrame()
    {
        var src = HwndSource.FromHwnd(Handle);
        if (src?.CompositionTarget is not null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        int round = 2;
        Platform.Native.DwmSetWindowAttribute(Handle, Platform.Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int dark = Theme.IsDark ? 1 : 0;
        Platform.Native.DwmSetWindowAttribute(Handle, Platform.Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        var margins = new Platform.Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        Platform.Native.DwmExtendFrameIntoClientArea(Handle, ref margins);
        GlassChanged();
    }

    /// <summary>The look changed: repaint the card.</summary>
    protected virtual void GlassChanged() { }

    /// <summary>The card's fill: solid, in the launcher's light, dark or OLED black.</summary>
    protected static Brush CardTint() => Theme.Surface;

    protected virtual IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE: handled = true; return new IntPtr(MA_NOACTIVATE);
            case WM_POINTERACTIVATE: handled = true; return new IntPtr(PA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    /// <summary>Moves and sizes the window in physical pixels without activating it.</summary>
    public void PlacePx(int x, int y, int w, int h)
    {
        if (Handle == IntPtr.Zero) { var helper = new WindowInteropHelper(this); helper.EnsureHandle(); Handle = helper.Handle; }
        _place = (x, y, w, h);
        SetWindowPos(Handle, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE);
        // Moving onto a monitor with another scale makes WPF resize the window for the new DPI (WM_DPICHANGED);
        // the size given here is already right for that monitor, so set it again.
        SetWindowPos(Handle, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE);
    }

    (int X, int Y, int W, int H)? _place;

    /// <summary>Moves without resizing (physical pixels).</summary>
    public void MovePx(int x, int y)
    {
        if (Handle == IntPtr.Zero) return;
        SetWindowPos(Handle, HWND_TOPMOST, x, y, 0, 0, SWP_NOACTIVATE | SWP_NOSIZE);
        if (_place is { } p) _place = (x, y, p.W, p.H);
    }

    /// <summary>The window's rectangle in physical pixels.</summary>
    public RECT RectPx { get { GetWindowRect(Handle, out var r); return r; } }

    /// <summary>Shows without taking focus (and keeps it topmost above other topmost windows that came since).</summary>
    public void ShowQuietly()
    {
        bool first = !IsVisible;
        if (first) Show();
        // WPF can apply its own size and place on the first Show: put back what PlacePx set.
        if (first && _place is { } p && Handle != IntPtr.Zero) SetWindowPos(Handle, HWND_TOPMOST, p.X, p.Y, p.W, p.H, SWP_NOACTIVATE);
        if (Handle != IntPtr.Zero) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
    }

    /// <summary>The DPI scale of the window's monitor.</summary>
    public double Scale => Handle == IntPtr.Zero ? 1 : InputNative.Describe(MonitorFromWindow(Handle, 2)).Scale;
}
