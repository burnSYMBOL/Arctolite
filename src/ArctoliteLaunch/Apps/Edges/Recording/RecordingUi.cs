using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Recording;
using Arctolite.Services;
using Arctolite.UI.Apps.Edges.Input;
using static Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI.Apps.Edges.Recording;

/// <summary>Small helpers shared by the recording windows.</summary>
internal static class RecUi
{
    public static Border Pill(string glyph, string? text, string name, Action act, Brush? fill = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (glyph.Length > 0) row.Children.Add(Ui.Icon(glyph, 15, fill is null ? Theme.Text : Theme.OnAccent));
        if (text is not null)
        {
            var t = Ui.Text(text, 14, fill is null ? Theme.Text : Theme.OnAccent, FontWeights.SemiBold);
            if (glyph.Length > 0) t.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(t);
        }
        var b = new Border { Child = row, MinWidth = 40, Height = 40, CornerRadius = new CornerRadius(20), Padding = new Thickness(text is null ? 0 : 14, 0, text is null ? 0 : 16, 0), Margin = new Thickness(4, 0, 0, 0), Background = fill ?? Theme.GlassFill, Cursor = Cursors.Hand, ToolTip = name };
        AutomationProperties.SetName(b, name);
        b.MouseLeftButtonUp += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; act(); };
        b.TouchDown += (_, e) => e.Handled = true;
        b.TouchUp += (_, e) => { e.Handled = true; act(); };
        return b;
    }

    public static void SetPill(Border b, string glyph, string? text, bool on)
    {
        if (b.Child is StackPanel sp)
        {
            if (sp.Children.Count > 0 && sp.Children[0] is TextBlock g && glyph.Length > 0) g.Text = glyph;
            if (text is not null && sp.Children.Count > 1 && sp.Children[1] is TextBlock t) t.Text = text;
            foreach (var tb in sp.Children.OfType<TextBlock>()) tb.Foreground = on ? Theme.OnAccent : Theme.Text;
        }
        b.Background = on ? Theme.AccentBrush : Theme.GlassFill;
        AutomationProperties.SetItemStatus(b, on ? "On" : "Off");
    }

    /// <summary>Makes a window ignore the mouse and touch (clicks go to what's under it).</summary>
    public static void ClickThrough(IntPtr h)
    {
        var ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
        SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED));
    }
}

/// <summary>The bar that asks what to record: the whole screen, a window or a region, with sound and mic switches.</summary>
internal sealed class RecordPicker : NoActivateWindow
{
    static RecordPicker? _open;
    public static bool IsOpen => _open is { IsVisible: true };
    readonly Border _card = new() { CornerRadius = new CornerRadius(26), Padding = new Thickness(8), BorderThickness = new Thickness(1) };
    readonly Border _sound, _mic;

    public static void ShowPicker()
    {
        _open?.Close();
        _open = new RecordPicker();
        GetCursorPos(out var c);
        var (_, work, scale) = MonitorAt(c.X, c.Y);
        int w = (int)(640 * scale), h = (int)(60 * scale);
        _open.PlacePx(work.Left + (work.W - w) / 2, work.Top + (int)(14 * scale), w, h);
        _open.ShowQuietly();
    }

    public static void CloseIfOpen() { _open?.Close(); _open = null; }

    RecordPicker() : base(framed: true, excludeFromCapture: true)
    {
        Title = "Arctolite screen recording";
        AutomationProperties.SetName(this, "Screen recording: choose what to record");
        Width = 640; Height = 60;
        _card.BorderBrush = LiquidBrushes.Rim;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var s = RecordingStore.S;
        row.Children.Add(RecUi.Pill("", "Screen", "Record the whole screen", () => Pick(RecordTarget.Screen)));
        row.Children.Add(RecUi.Pill("", "Window", "Record a window", () => Pick(RecordTarget.Window)));
        row.Children.Add(RecUi.Pill("", "Region", "Record part of the screen", () => Pick(RecordTarget.Region)));
        row.Children.Add(new Border { Width = 14 });
        _sound = RecUi.Pill("", null, "Record system audio", () => { RecordingStore.Update(x => x.SystemAudio = !x.SystemAudio); Sync(); });
        _sound.Width = 40;
        _mic = RecUi.Pill("", null, "Record the microphone", () => { RecordingStore.Update(x => x.Microphone = !x.Microphone); Sync(); });
        _mic.Width = 40;
        row.Children.Add(_sound);
        row.Children.Add(_mic);
        row.Children.Add(new Border { Width = 14 });
        row.Children.Add(RecUi.Pill("", null, "Cancel", () => { Close(); _open = null; }));
        ((Border)row.Children[^1]).Width = 40;
        _card.Child = row;
        Content = _card;
        Sync();
        Paint();
    }

    void Sync()
    {
        RecUi.SetPill(_sound, RecordingStore.S.SystemAudio ? "" : "", null, RecordingStore.S.SystemAudio);
        RecUi.SetPill(_mic, RecordingStore.S.Microphone ? "" : "", null, RecordingStore.S.Microphone);
    }

    protected override void GlassChanged() => Paint();
    void Paint() => _card.Background = CardTint();

    void Pick(RecordTarget t)
    {
        var r = RectPx;
        Close();
        _open = null;
        ScreenRecorder.Choose(t, new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 });
    }
}

/// <summary>
/// Picks a window or drags out a region: a dimmed layer over every monitor (one window each, so mixed display
/// scaling is exact). Esc or right-click cancels.
/// </summary>
internal sealed class SelectionOverlay : Window
{
    public enum Mode { Region, Window }

    readonly Mode _mode;
    readonly RECT _mon;
    readonly IntPtr _hmon;
    readonly Canvas _canvas = new();
    readonly System.Windows.Shapes.Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
    readonly Rectangle _frame = new() { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };
    readonly TextBlock _label = new() { Foreground = Brushes.White, FontSize = 13, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Padding = new Thickness(6, 2, 6, 2), Visibility = Visibility.Collapsed };
    static readonly List<SelectionOverlay> All = new();
    static Action<CaptureTarget?>? _done;
    POINT? _start;
    (IntPtr Hwnd, RECT Rect)? _hover;

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnum cb, IntPtr data);
    delegate bool MonitorEnum(IntPtr mon, IntPtr hdc, ref RECT r, IntPtr data);

    /// <summary>Covers every monitor; <paramref name="done"/> gets the choice (null: cancelled).</summary>
    public static void Pick(Mode mode, Action<CaptureTarget?> done)
    {
        CloseAll();
        _done = done;
        var mons = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref RECT _, IntPtr _) => { mons.Add(m); return true; }, IntPtr.Zero);
        foreach (var m in mons)
        {
            var o = new SelectionOverlay(mode, m);
            All.Add(o);
            o.Show();
        }
        GetCursorPos(out var c);
        var under = All.FirstOrDefault(o => c.X >= o._mon.Left && c.X < o._mon.Right && c.Y >= o._mon.Top && c.Y < o._mon.Bottom) ?? All.FirstOrDefault();
        under?.Activate();
    }

    static void CloseAll()
    {
        foreach (var o in All.ToList()) o.Close();
        All.Clear();
    }

    static void Finish(CaptureTarget? t)
    {
        var d = _done;
        _done = null;
        CloseAll();
        d?.Invoke(t);
    }

    SelectionOverlay(Mode mode, IntPtr hmon)
    {
        _mode = mode;
        _hmon = hmon;
        _mon = Describe(hmon).Bounds;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // hit-testable everywhere
        CompositedWindow.Setup(this, "Recording selection");
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = mode == Mode.Region ? Cursors.Cross : Cursors.Hand;
        Title = "Choose what to record";
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_frame);
        _canvas.Children.Add(_label);
        var hint = new TextBlock
        {
            Text = mode == Mode.Region ? "Drag to choose the part of the screen to record · Esc to cancel" : "Click the window to record · Esc to cancel",
            Foreground = Brushes.White, FontSize = 16, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Padding = new Thickness(14, 8, 14, 8),
        };
        Canvas.SetTop(hint, 24);
        _canvas.Children.Add(hint);
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowPos(h, HWND_TOPMOST, _mon.Left, _mon.Top, _mon.W, _mon.H, 0);
        };
        Loaded += (_, _) => { Canvas.SetLeft(hint, (ActualWidth - hint.ActualWidth) / 2); Redraw(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(null); };
        MouseRightButtonUp += (_, _) => Finish(null);
        MouseMove += (_, e) => OnMove();
        MouseLeftButtonDown += (_, e) => { GetCursorPos(out var c); _start = c; CaptureMouse(); };
        MouseLeftButtonUp += (_, e) => { ReleaseMouseCapture(); OnUp(); };
        TouchDown += (_, e) => { GetCursorPos(out var c); _start = c; };
    }

    Point ToLocal(int x, int y) => PointFromScreen(new Point(x, y));

    void OnMove()
    {
        GetCursorPos(out var c);
        if (_mode == Mode.Window)
        {
            // 3.18: hover hit-tests a list taken once per pick (was a full EnumWindows on every mouse move); the
            // click itself still asks Windows afresh (OnUp).
            _candidates ??= Candidates();
            var w = Hit(_candidates, c);
            if (w?.Hwnd != _hover?.Hwnd) { _hover = w; Redraw(); }
            return;
        }
        if (_start is null) return;
        Redraw();
    }

    void Redraw()
    {
        var full = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
        Rect? hole = null;
        string? size = null;
        if (_mode == Mode.Window && _hover is { } h)
        {
            hole = new Rect(ToLocal(h.Rect.Left, h.Rect.Top), ToLocal(h.Rect.Right, h.Rect.Bottom));
            size = $"{h.Rect.W} × {h.Rect.H}";
        }
        else if (_mode == Mode.Region && _start is { } s)
        {
            GetCursorPos(out var c);
            hole = new Rect(ToLocal(s.X, s.Y), ToLocal(c.X, c.Y));
            size = $"{Math.Abs(c.X - s.X)} × {Math.Abs(c.Y - s.Y)}";
        }
        if (hole is { } r)
        {
            _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r));
            _frame.Visibility = Visibility.Visible;
            _frame.Width = r.Width; _frame.Height = r.Height;
            Canvas.SetLeft(_frame, r.X); Canvas.SetTop(_frame, r.Y);
            _label.Text = size;
            _label.Visibility = Visibility.Visible;
            Canvas.SetLeft(_label, r.X);
            Canvas.SetTop(_label, Math.Max(0, r.Y - 26));
        }
        else
        {
            _dim.Data = full;
            _frame.Visibility = Visibility.Collapsed;
            _label.Visibility = Visibility.Collapsed;
        }
    }

    void OnUp()
    {
        GetCursorPos(out var c);
        try
        {
            if (_mode == Mode.Window)
            {
                var w = WindowAt(c);
                if (w is null) return;
                var item = CaptureItems.ForWindow(w.Value.Hwnd);
                Finish(new CaptureTarget(item, null, "window", MonitorFromWindow(w.Value.Hwnd, 2), null));
                return;
            }
            if (_start is not { } s) return;
            _start = null;
            var mon = new PixelRect(_mon.Left, _mon.Top, _mon.W, _mon.H);
            var region = CaptureGeometry.Region(s.X, s.Y, c.X, c.Y, mon);
            if (region is not { } r) { Redraw(); return; } // too small: try again
            var itemM = CaptureItems.ForMonitor(_hmon);
            Finish(new CaptureTarget(itemM, r, "region", _hmon, new PixelRect(mon.X + r.X, mon.Y + r.Y, r.W, r.H)));
        }
        catch (Exception ex)
        {
            Log.Warn("Recording pick: " + ex.Message);
            Finish(null);
            ScreenRecorder.ShowError("That can't be recorded: " + ex.Message);
        }
    }

    // ───── the top-level window under a point (not ours, not hidden, not the desktop) ─────

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr data);
    delegate bool EnumProc(IntPtr h, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetInt(IntPtr h, int attr, out int value, int size);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

    List<(IntPtr Hwnd, RECT Rect)>? _candidates;

    static (IntPtr Hwnd, RECT Rect)? WindowAt(POINT p) => Hit(Candidates(), p);

    /// <summary>The first (topmost) candidate under the point.</summary>
    static (IntPtr Hwnd, RECT Rect)? Hit(List<(IntPtr Hwnd, RECT Rect)> list, POINT p)
    {
        foreach (var (h, r) in list)
            if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) return (h, r);
        return null;
    }

    /// <summary>Recordable top-level windows in z-order with their frames.</summary>
    static List<(IntPtr Hwnd, RECT Rect)> Candidates()
    {
        var found = new List<(IntPtr, RECT)>();
        uint self = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == self && All.Any(o => new WindowInteropHelper(o).Handle == h)) return true;
            if (DwmGetInt(h, 14 /* CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & 0x40000 /* APPWINDOW */) == 0) return true;
            var cls = new System.Text.StringBuilder(64);
            GetClassNameW(h, cls, 64);
            if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (DwmGetWindowAttribute(h, 9 /* EXTENDED_FRAME_BOUNDS */, out var r, Marshal.SizeOf<RECT>()) != 0) GetWindowRect(h, out r);
            if (r.W < 40 || r.H < 40) return true;
            found.Add((h, r));
            return true;
        }, IntPtr.Zero);
        return found;
    }
}

/// <summary>3, 2, 1 in the middle of the screen before recording starts (click-through, never in the video).</summary>
internal sealed class CountdownWindow : NoActivateWindow
{
    readonly TextBlock _n = new() { FontSize = 72, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    CountdownWindow() : base(framed: false, excludeFromCapture: true, clickThrough: true)
    {
        var circle = new Grid();
        circle.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0x18, 0x1A, 0x20)), Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), StrokeThickness = 2 });
        circle.Children.Add(_n);
        Content = circle;
        SourceInitialized += (_, _) => RecUi.ClickThrough(Handle);
    }

    /// <summary>Counts down on the monitor <paramref name="hmon"/>; false when cancelled.</summary>
    public static async Task<bool> Run(int seconds, IntPtr hmon, CancellationToken ct)
    {
        if (seconds <= 0) return true;
        var (mon, _, scale) = Describe(hmon);
        var w = new CountdownWindow { Width = 160, Height = 160 };
        int size = (int)(160 * scale);
        w.PlacePx(mon.Left + (mon.W - size) / 2, mon.Top + (mon.H - size) / 2, size, size);
        w.ShowQuietly();
        try
        {
            for (int i = seconds; i > 0; i--)
            {
                w._n.Text = i.ToString();
                await Task.Delay(1000, ct);
            }
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally { w.Close(); }
    }
}

/// <summary>A thin outline around a recorded region (click-through and never in the video).</summary>
internal sealed class RegionOutline : NoActivateWindow
{
    RegionOutline() : base(framed: false, excludeFromCapture: true, clickThrough: true)
    {
        Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(2) };
        SourceInitialized += (_, _) => RecUi.ClickThrough(Handle);
    }

    public static RegionOutline Around(PixelRect r)
    {
        var o = new RegionOutline();
        // Just outside the region, so it isn't recorded even where capture exclusion isn't supported.
        int pad = 3;
        o.PlacePx(r.X - pad, r.Y - pad, r.W + pad * 2, r.H + pad * 2);
        o.ShowQuietly();
        return o;
    }
}

/// <summary>The floating recording control: a red dot and the time, pause, microphone and stop. Drag to move it.</summary>
internal sealed class RecordingControl : NoActivateWindow
{
    readonly Border _card = new() { CornerRadius = new CornerRadius(24), Padding = new Thickness(10, 4, 6, 4), BorderThickness = new Thickness(1) };
    readonly Ellipse _dot = new() { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _time = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), MinWidth = 48 };
    readonly Border _pause, _mic;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public RecordingControl(bool hasMic) : base(framed: true, excludeFromCapture: true)
    {
        Title = "Arctolite recording";
        AutomationProperties.SetName(this, "Screen recording controls");
        _card.BorderBrush = LiquidBrushes.Rim;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_time);
        _pause = RecUi.Pill("", null, "Pause", () => ScreenRecorder.TogglePause());
        _pause.Width = 40;
        row.Children.Add(_pause);
        _mic = RecUi.Pill("", null, "Microphone on or off", () => ScreenRecorder.ToggleMic());
        _mic.Width = 40;
        if (hasMic) row.Children.Add(_mic);
        var stop = RecUi.Pill("", null, "Stop recording", () => _ = ScreenRecorder.Stop(), new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)));
        stop.Width = 40;
        row.Children.Add(stop);
        _card.Child = row;
        Content = _card;
        SizeToContent = SizeToContent.WidthAndHeight;
        _tick.Tick += (_, _) => Refresh();
        _tick.Start();
        Closed += (_, _) => _tick.Stop();
        // Drag by the dot/time.
        _card.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not (Border or TextBlock or Ellipse) || IsInside(e.OriginalSource as DependencyObject, _pause) || IsInside(e.OriginalSource as DependencyObject, _mic)) return;
            GetCursorPos(out var start);
            var r = RectPx;
            void Move(object s, MouseEventArgs a) { GetCursorPos(out var c); MovePx(r.Left + c.X - start.X, r.Top + c.Y - start.Y); }
            void Up(object s, MouseButtonEventArgs a) { MouseMove -= Move; MouseLeftButtonUp -= Up; ReleaseMouseCapture(); }
            CaptureMouse();
            MouseMove += Move;
            MouseLeftButtonUp += Up;
        };
        Paint();
        Refresh();
    }

    static bool IsInside(DependencyObject? d, DependencyObject parent)
    {
        for (; d is not null; d = VisualTreeHelper.GetParent(d)) if (d == parent) return true;
        return false;
    }

    protected override void GlassChanged() => Paint();
    void Paint() { _card.Background = CardTint(); _time.Foreground = Theme.Text; }

    bool _blink;

    public void Refresh()
    {
        _time.Text = RecordingFiles.Elapsed(ScreenRecorder.Elapsed);
        _blink = !_blink;
        _dot.Opacity = ScreenRecorder.IsPaused ? 0.35 : (_blink ? 1 : 0.55);
        RecUi.SetPill(_pause, ScreenRecorder.IsPaused ? "" : "", null, ScreenRecorder.IsPaused);
        AutomationProperties.SetName(_pause, ScreenRecorder.IsPaused ? "Resume" : "Pause");
        RecUi.SetPill(_mic, ScreenRecorder.MicMuted ? "" : "", null, !ScreenRecorder.MicMuted);
    }

    /// <summary>Top middle of the recorded monitor.</summary>
    public void PlaceOn(IntPtr hmon)
    {
        var (_, work, scale) = Describe(hmon);
        // Measure first so it appears in place.
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int w = (int)Math.Ceiling(Math.Max(160, _card.DesiredSize.Width) * scale), h = (int)Math.Ceiling(Math.Max(48, _card.DesiredSize.Height) * scale);
        PlacePx(work.Left + (work.W - w) / 2, work.Top + (int)(10 * scale), w, h);
        ShowQuietly();
    }
}

/// <summary>"Screen recording saved" with Open, Show in folder and Share (bottom right; goes away by itself).</summary>
internal sealed class RecordingDoneCard : NoActivateWindow
{
    static RecordingDoneCard? _open;
    readonly Border _card = new() { CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 12, 12, 12), BorderThickness = new Thickness(1) };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly string? _path;

    public static void Show(string title, string? path, IReadOnlyList<string> notes, IntPtr hmon)
    {
        _open?.Close();
        var c = _open = new RecordingDoneCard(title, path, notes);
        var (_, work, scale) = Describe(hmon == IntPtr.Zero ? MonitorFromWindow(GetForegroundWindow(), 2) : hmon);
        // Placed at its corner first (with a guessed height), then fitted to its content.
        int w = (int)(380 * scale), h = (int)(150 * scale), m = (int)(16 * scale);
        c.PlacePx(work.Right - w - m, work.Bottom - h - m, w, h);
        c.ShowQuietly();
        c.UpdateLayout();
        h = (int)(c.ActualHeight * scale);
        c.PlacePx(work.Right - w - m, work.Bottom - h - m, w, h);
    }

    RecordingDoneCard(string title, string? path, IReadOnlyList<string> notes) : base(framed: true, excludeFromCapture: true)
    {
        _path = path;
        Title = title;
        AutomationProperties.SetName(this, title);
        Width = 380;
        SizeToContent = SizeToContent.Height;
        _card.BorderBrush = LiquidBrushes.Rim;
        var sp = new StackPanel();
        var head = new DockPanel();
        var close = RecUi.Pill("", null, "Close", Close);
        close.Width = 32; close.Height = 32;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(Ui.Text(title, 15, Theme.Text, FontWeights.SemiBold));
        sp.Children.Add(head);
        if (path is not null) { var f = Ui.Text(System.IO.Path.GetFileName(path), 13, Theme.SubText); f.TextTrimming = TextTrimming.CharacterEllipsis; sp.Children.Add(f); }
        foreach (var n in notes) { var t = Ui.Text(n, 12, Theme.SubText, wrap: true); t.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(t); }
        if (path is not null)
        {
            var buttons = new WrapPanel { Margin = new Thickness(-4, 10, 0, 0) };
            buttons.Children.Add(RecUi.Pill("", "Open", "Open the recording", () => { Open(path); Close(); }, Theme.AccentBrush));
            buttons.Children.Add(RecUi.Pill("", "Show in folder", "Show in folder", () => { ShowInFolder(path); Close(); }));
            buttons.Children.Add(RecUi.Pill("", "Share", "Share", () => Share(path)));
            sp.Children.Add(buttons);
        }
        _card.Child = sp;
        Content = _card;
        _hide.Tick += (_, _) => Close();
        _hide.Start();
        MouseEnter += (_, _) => _hide.Stop();
        MouseLeave += (_, _) => _hide.Start();
        Closed += (_, _) => { _hide.Stop(); if (_open == this) _open = null; };
        Paint();
    }

    protected override void GlassChanged() => Paint();
    void Paint() => _card.Background = CardTint();

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open recording: " + ex.Message); }
    }

    public static void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Show recording: " + ex.Message); }
    }

    /// <summary>Windows' share sheet for the file (DataTransferManager for this window).</summary>
    void Share(string path)
    {
        _hide.Stop();
        try
        {
            var dtm = Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.GetForWindow(Handle);
            dtm.DataRequested += async (_, e) =>
            {
                var d = e.Request.GetDeferral();
                try
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                    e.Request.Data.Properties.Title = System.IO.Path.GetFileName(path);
                    e.Request.Data.SetStorageItems(new[] { file });
                }
                catch (Exception ex) { e.Request.FailWithDisplayText(ex.Message); }
                finally { d.Complete(); }
            };
            Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.ShowShareUIForWindow(Handle);
        }
        catch (Exception ex)
        {
            Log.Warn("Share recording: " + ex.Message);
            ShowInFolder(path);
        }
    }
}
