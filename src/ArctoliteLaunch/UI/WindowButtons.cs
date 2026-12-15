using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Arctolite.UI;

/// <summary>
/// Small, quiet window buttons for the Arctolite apps: full screen, minimize, maximize / restore, close — all four,
/// always (also while full screen, where maximize / restore leaves full screen for a maximized window). "Maximize"
/// fills the screen above the taskbar; "full screen" covers the taskbar too. Every Arctolite app opens full screen
/// unless the user left full screen in it last time (<see cref="StartsFullScreen"/>).
/// </summary>
public sealed class WindowButtons : StackPanel
{
    readonly Window _w;
    readonly Action _toggleFull;
    readonly Func<bool> _isFull;
    readonly GlassButton _full, _min, _max, _close;
    static readonly ConditionalWeakTable<Window, StrongBox<Rect>> Restore = new();

    public WindowButtons(Window w, Action toggleFullScreen, Func<bool> isFullScreen, double size = 40)
    {
        _w = w;
        _toggleFull = toggleFullScreen;
        _isFull = isFullScreen;
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        GlassButton B(string glyph, string name, Action act)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.32) { Width = size, Height = size, MinWidth = size, MinHeight = size, BorderThickness = new Thickness(0), Margin = new Thickness(2, 0, 0, 0) };
            b.SetRest(Brushes.Transparent);
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += act;
            Children.Add(b);
            return b;
        }
        _full = B("", "Full screen", () => { _toggleFull(); Update(); });
        _min = B("", "Minimize", () => _w.WindowState = WindowState.Minimized);
        _max = B("", "Maximize", ToggleMaximize);
        _close = B("", "Close", () => _w.Close());
        Tame(_w);
        _w.SizeChanged += (_, _) => Update();
        _w.LocationChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
    }

    static readonly ConditionalWeakTable<Window, object> Tamed = new();

    /// <summary>
    /// Aero Snap (drag to the top edge, Win+Up) truly maximizes a borderless window, which then hangs past the screen
    /// edges: it's turned into our "maximized" (exactly the work area) instead, remembering the size it had.
    /// </summary>
    static void Tame(Window w)
    {
        if (Tamed.TryGetValue(w, out _)) return;
        Tamed.Add(w, new object());
        w.StateChanged += (_, _) =>
        {
            if (w.WindowState != WindowState.Maximized) return;
            var rb = w.RestoreBounds;
            if (!rb.IsEmpty && rb.Width > 200) Restore.GetOrCreateValue(w).Value = rb;
            w.Dispatcher.BeginInvoke(() => { if (w.WindowState == WindowState.Maximized) Place(w, ScreenRect(w, work: true)); });
        };
    }

    /// <summary>Drag the window by an empty part of a bar (when it isn't maximized); double-click it to maximize or restore.</summary>
    public static void EnableDrag(FrameworkElement bar, Window w, Func<bool>? allowed = null)
    {
        bar.MouseLeftButtonDown += (_, e) =>
        {
            // Not when the press is on a button, a text box or anything else that does something.
            for (var d = e.OriginalSource as DependencyObject; d is not null && d != bar; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is GlassButton or TextBox or ScrollViewer or Slider || d is FrameworkElement { Cursor: { } c } && c != Cursors.Arrow) return; // the address pill and other tappable things
            if (allowed is not null && !allowed()) return;
            if (e.ClickCount == 2) { ToggleMaximize(w); e.Handled = true; return; }
            if (IsMaximized(w)) return;
            try { w.DragMove(); } catch { }
        };
    }

    public void SetForeground(Brush fg) { foreach (var b in new[] { _full, _min, _max, _close }) b.SetForeground(fg); }

    /// <summary>The screen the window is on: its work area (above the taskbar) or the whole screen, in WPF units.</summary>
    public static Rect ScreenRect(Window w, bool work)
    {
        var h = new WindowInteropHelper(w).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(h);
        var r = work ? screen.WorkingArea : screen.Bounds;
        double dpi = VisualTreeHelper.GetDpi(w).DpiScaleX;
        return new Rect(r.X / dpi, r.Y / dpi, r.Width / dpi, r.Height / dpi);
    }

    public static void Place(Window w, Rect r) { w.WindowState = WindowState.Normal; w.Left = r.X; w.Top = r.Y; w.Width = r.Width; w.Height = r.Height; }

    /// <summary>Filling the work area (the Arctolite apps' "maximized": a borderless window placed there).</summary>
    public static bool IsMaximized(Window w)
    {
        if (w.WindowState == WindowState.Maximized) return true;
        try
        {
            var a = ScreenRect(w, work: true);
            return Math.Abs(w.Left - a.X) < 2 && Math.Abs(w.Top - a.Y) < 2 && Math.Abs(w.Width - a.Width) < 3 && Math.Abs(w.Height - a.Height) < 3;
        }
        catch { return false; }
    }

    /// <summary>Maximize, or back to the size it had before (or a comfortable window in the middle).</summary>
    public static void ToggleMaximize(Window w)
    {
        var box = Restore.GetOrCreateValue(w);
        if (IsMaximized(w))
        {
            var a = ScreenRect(w, work: true);
            var r = box.Value.Width > 300 && box.Value.Height > 200 ? box.Value
                : new Rect(a.X + a.Width * 0.12, a.Y + a.Height * 0.1, a.Width * 0.76, a.Height * 0.8);
            Place(w, r);
        }
        else
        {
            box.Value = new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight);
            Place(w, ScreenRect(w, work: true));
        }
    }

    void ToggleMaximize()
    {
        // Full screen: leave it, which gives a maximized window.
        if (_isFull()) _toggleFull();
        else ToggleMaximize(_w);
        Update();
    }

    /// <summary>Redraws the buttons' glyphs (after full screen changed from outside).</summary>
    public void Refresh() => Update();

    void Update()
    {
        bool full = _isFull();
        _full.GlyphText = full ? "" : "";
        AutomationProperties.SetName(_full, full ? "Exit full screen" : "Full screen");
        _full.ToolTip = full ? "Exit full screen" : "Full screen";
        bool max = full || IsMaximized(_w);
        _max.GlyphText = max ? "" : "";
        string maxName = full ? "Leave full screen (maximized window)" : max ? "Restore" : "Maximize";
        AutomationProperties.SetName(_max, maxName);
        _max.ToolTip = maxName;
    }

    // ───────── full screen by default (one shared file: %LOCALAPPDATA%\Arctolite\windows.json) ─────────

    static Dictionary<string, bool>? _fullPrefs;
    static string FullPrefsFile => System.IO.Path.Combine(Arctolite.Services.Storage.AppsRoot, "windows.json"); // next to the exe for a portable copy

    static Dictionary<string, bool> FullPrefs()
    {
        if (_fullPrefs is not null) return _fullPrefs;
        try { _fullPrefs = Apps.FullScreenPrefs.Parse(System.IO.File.Exists(FullPrefsFile) ? System.IO.File.ReadAllText(FullPrefsFile) : null); }
        catch { _fullPrefs = new(); }
        return _fullPrefs;
    }

    /// <summary>The app (by key: "music", "files"…) opens full screen: always, unless the user left full screen there last time.</summary>
    public static bool StartsFullScreen(string appKey)
    {
        _fullPrefs = null; // another Arctolite app may have changed it
        return Apps.FullScreenPrefs.StartsFullScreen(FullPrefs(), appKey);
    }

    /// <summary>Remembers that the user went into (true) or left (false) full screen in this app.</summary>
    public static void RememberFullScreen(string appKey, bool fullScreen)
    {
        _fullPrefs = null; // re-read: another Arctolite app may have saved its own choice meanwhile (don't write over it)
        var prefs = FullPrefs();
        if (prefs.TryGetValue(appKey.ToLowerInvariant(), out var was) && was == fullScreen) return;
        Apps.FullScreenPrefs.Remember(prefs, appKey, fullScreen);
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FullPrefsFile)!);
            var tmp = FullPrefsFile + "." + Environment.ProcessId + ".tmp"; // per app: two apps saving at once don't collide
            System.IO.File.WriteAllText(tmp, Apps.FullScreenPrefs.Serialize(prefs));
            System.IO.File.Move(tmp, FullPrefsFile, true);
        }
        catch (Exception ex) { Services.Log.Warn("Full screen setting: " + ex.Message); }
    }

    static readonly ConditionalWeakTable<Window, object> OnTop = new();

    /// <summary>
    /// A full-screen window stays above the taskbar while it's the active window, and lets other windows (Arctolite
    /// Launch, another app) come in front once you switch away.
    /// </summary>
    public static void KeepAboveTaskbarWhileActive(Window w, Func<bool> isFullScreen)
    {
        if (OnTop.TryGetValue(w, out _)) return;
        OnTop.Add(w, new object());
        ArctoliteWindows.Register(w); // every Arctolite app window comes through here
        w.Activated += (_, _) => { if (isFullScreen()) w.Topmost = true; };
        w.Deactivated += (_, _) => { if (w.Topmost && isFullScreen()) w.Topmost = false; };
        // Opened full screen (topmost from the start) but never activated — shown behind another app: don't stay on top of it.
        w.ContentRendered += (_, _) => w.Dispatcher.BeginInvoke(() => { if (!w.IsActive && w.Topmost && isFullScreen()) w.Topmost = false; },
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
