using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Tells the window how much of its bottom the Windows touch keyboard covers, so the composer can sit above it.
/// Uses Windows.UI.ViewManagement.InputPane for this window through IInputPaneInterop::GetForWindow (the documented
/// way for desktop apps; GetForCurrentView only works in UWP), with its Showing/Hiding events and OccludedRect. Where
/// that isn't available it watches the classic touch keyboard window (TabTip's "IPTip_Main_Window") instead.
/// A floating (undocked) keyboard covers nothing.
/// </summary>
internal sealed class TouchKeyboardWatcher : IDisposable
{
    readonly Window _window;
    readonly Action<double> _report;
    readonly IntPtr _hwnd;
    Windows.UI.ViewManagement.InputPane? _pane;
    DispatcherTimer? _poll;
    double _last = -1;

    public TouchKeyboardWatcher(Window window, Action<double> report)
    {
        _window = window;
        _report = report;
        _hwnd = new WindowInteropHelper(window).Handle;
        try
        {
            _pane = Windows.UI.ViewManagement.InputPaneInterop.GetForWindow(_hwnd);
            _pane.Showing += OnShowing;
            _pane.Hiding += OnHiding;
            if (_pane.Visible) { var r = _pane.OccludedRect; FromPane(r.Y, r.Y + r.Height); }
        }
        catch (Exception ex)
        {
            Log.Info("Input pane: " + ex.Message + " (watching the touch keyboard window instead)");
            _pane = null;
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
            _poll.Tick += (_, _) => Poll();
            _poll.Start();
        }
    }

    void OnShowing(Windows.UI.ViewManagement.InputPane sender, Windows.UI.ViewManagement.InputPaneVisibilityEventArgs e)
    {
        var r = e.OccludedRect;
        _window.Dispatcher.BeginInvoke(() => FromPane(r.Y, r.Y + r.Height));
    }

    void OnHiding(Windows.UI.ViewManagement.InputPane sender, Windows.UI.ViewManagement.InputPaneVisibilityEventArgs e) =>
        _window.Dispatcher.BeginInvoke(() => Report(0));

    /// <summary>The pane's rectangle (pixels or DIPs, whichever fits the monitor) → the inset.</summary>
    void FromPane(double top, double bottom)
    {
        var scale = Scale();
        var mon = MonitorBottom();
        if (mon is null) { Report(0); return; }
        var (t, b) = ChatRules.KeyboardRectPx(top, bottom, mon.Value, scale);
        FromPixels(t, b, mon.Value, scale);
    }

    void FromPixels(double top, double bottom, double monitorBottom, double scale)
    {
        // Undocked keyboards float over the middle of the screen: nothing to make room for.
        if (bottom < monitorBottom - 40 * scale || bottom <= top) { Report(0); return; }
        if (!(_window.Content is FrameworkElement root) || !root.IsLoaded) { Report(0); return; }
        double windowBottom;
        try { windowBottom = root.PointToScreen(new Point(0, root.ActualHeight)).Y; }
        catch (InvalidOperationException) { Report(0); return; }
        Report(ChatRules.KeyboardInset(windowBottom, top, bottom, scale));
    }

    void Report(double inset)
    {
        if (Math.Abs(inset - _last) < 0.5) return;
        _last = inset;
        _report(inset);
    }

    double Scale()
    {
        try { return VisualTreeHelper.GetDpi(_window).DpiScaleY; } catch { return 1; }
    }

    void Poll()
    {
        if (!_window.IsActive) return;
        var h = FindWindow("IPTip_Main_Window", null);
        if (h == IntPtr.Zero || !IsWindowVisible(h) || (GetWindowLong(h, GWL_STYLE) & WS_DISABLED) != 0 || !GetWindowRect(h, out var r) || r.Bottom <= r.Top)
        {
            Report(0);
            return;
        }
        var mon = MonitorBottom();
        if (mon is null) { Report(0); return; }
        FromPixels(r.Top, r.Bottom, mon.Value, Scale());
    }

    /// <summary>The bottom of the monitor the window is on, in physical pixels.</summary>
    double? MonitorBottom()
    {
        var m = MonitorFromWindow(_hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return m != IntPtr.Zero && GetMonitorInfo(m, ref info) ? info.rcMonitor.Bottom : null;
    }

    public void Dispose()
    {
        _poll?.Stop();
        if (_pane is not null)
        {
            try { _pane.Showing -= OnShowing; _pane.Hiding -= OnHiding; } catch { }
            _pane = null;
        }
    }

    const int GWL_STYLE = -16;
    const int WS_DISABLED = 0x08000000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO info);
}
