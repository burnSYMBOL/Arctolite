using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// 3.21: brightness for Edges, on every screen Arctolite can reach: the built-in panel through Windows (WMI) and
/// external monitors that answer DDC/CI (the same as Arctolite Center). The screens are found once, in the background,
/// and again when the displays change. Reading and setting never block the UI thread.
/// </summary>
internal static class EdgesBrightness
{
    static readonly object Gate = new();
    static DisplayBrightness? _db;
    static List<BrightnessTarget>? _targets;
    static bool _hooked;

    /// <summary>The screens (slow the first time: call off the UI thread).</summary>
    static List<BrightnessTarget> Targets()
    {
        lock (Gate)
        {
            if (!_hooked)
            {
                _hooked = true;
                try
                {
                    Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) =>
                    {
                        DisplayBrightness? old;
                        lock (Gate) { old = _db; _db = null; _targets = null; }
                        try { old?.Dispose(); } catch { }
                    };
                }
                catch { }
            }
            if (_targets is not null) return _targets;
            _db ??= new DisplayBrightness();
            try { _targets = _db.Discover(); }
            catch (Exception ex) { Log.Info("Edges brightness: " + ex.Message); _targets = new(); }
            if (_targets.Count == 0) Log.Note("Arctolite Edges: no screen here lets Windows or DDC/CI change its brightness");
            return _targets;
        }
    }

    /// <summary>The brightness now (the built-in screen's, else the first monitor's), or null when none can be changed. Slow.</summary>
    public static int? Read()
    {
        var t = Targets();
        if (t.Count == 0) return null;
        if (t.FirstOrDefault(x => x.BuiltIn) is not null && SystemStatus.GetBrightness() is { } live) return live;
        return t[0].Percent;
    }

    /// <summary>Sets every screen (only the newest value is sent while a finger moves). Safe from the UI thread once Read ran.</summary>
    public static void Set(int percent)
    {
        List<BrightnessTarget>? list;
        DisplayBrightness? db;
        lock (Gate) { list = _targets; db = _db; }
        if (list is null || db is null)
        {
            Task.Run(() => { Targets(); Set(percent); });
            return;
        }
        foreach (var t in list) db.Set(t, percent);
    }
}

/// <summary>
/// 3.21: the Volume and Brightness slider card, for a slider action run by a tap, a hold, Orbit or the Assist menu
/// (a swipe or slide sets the level live along the edge instead). A glass card near the finger with Arctolite's own
/// slider (3.21.1: with the accent glow, like every Arctolite slider) for touch, pen and mouse (and the wheel); it never
/// takes focus and closes itself 3 s after the last change.
/// </summary>
internal sealed class LevelPanel : EdgesOverlay
{
    const double W = 360, H = 128;
    static LevelPanel? _open;

    /// <summary>3.21.3: the open slider card (kept above the launcher by Edges' topmost guard), or null.</summary>
    public static LevelPanel? Current => _open is { IsVisible: true } p ? p : null;

    readonly LevelKind _kind;
    readonly GlassSlider _slider;
    readonly TextBlock _value;
    bool _loading = true;
    readonly DispatcherTimer _close = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer _raise = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    int _level = -1;

    LevelPanel(LevelKind kind, MonitorInfo mon) : base(false, "Arctolite Edges " + (kind == LevelKind.Volume ? "volume" : "brightness"))
    {
        _kind = kind;
        Monitor = mon;
        var card = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26),
            Padding = new Thickness(22, 16, 22, 18),
        };
        var stack = new StackPanel();
        var head = new DockPanel { LastChildFill = true };
        _value = Ui.Text("…", 18, EdgesUi.White, FontWeights.SemiBold);
        DockPanel.SetDock(_value, Dock.Right);
        head.Children.Add(_value);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(EdgesUi.Icon(kind == LevelKind.Volume ? EdgeActions.VolumeSlider : EdgeActions.BrightnessSlider, 20, EdgesUi.White));
        var name = Ui.Text(kind == LevelKind.Volume ? "Volume" : "Brightness", 18, EdgesUi.White, FontWeights.SemiBold);
        name.Margin = new Thickness(10, 0, 0, 0);
        title.Children.Add(name);
        head.Children.Add(title);
        stack.Children.Add(head);
        // Arctolite's own slider: the accent fill and glow, a big thumb, touch, pen and mouse.
        _slider = new GlassSlider(0, 100, 0, 1) { Height = 52, Margin = new Thickness(0, 8, 0, 0), IsEnabled = false };
        _slider.ValueChanged += v => { if (!_loading) Apply((int)Math.Round(v)); };
        _slider.Committed += _ => Restart();
        stack.Children.Add(_slider);
        card.Child = stack;
        Content = card;
        MouseWheel += (_, e) => { if (_level >= 0) { Apply(_level + (e.Delta > 0 ? 5 : -5)); SetSlider(_level); } };
        _close.Tick += (_, _) => { _close.Stop(); Close(); };
        // 3.21.3: while it's open it stays above every window (the launcher re-raises itself; Edges' guard only runs
        // while handles are shown).
        _raise.Tick += (_, _) => { if (Hwnd != IntPtr.Zero) EdgesWin32.RaiseTopmost(Hwnd); };
        _raise.Start();
        Closed += (_, _) => { _close.Stop(); _raise.Stop(); if (_open == this) _open = null; };
        Load();
    }

    /// <summary>Opens (or re-opens) the card near the pointer for <paramref name="kind"/>.</summary>
    public static void Open(LevelKind kind)
    {
        try
        {
            var (x, y) = EdgesWin32.Cursor();
            var mon = HandleGeometry.MonitorAt(EdgesWin32.Monitors(), x, y);
            if (mon is null) return;
            if (_open is { } o) { if (o._kind == kind) { o.Restart(); return; } o.Close(); }
            var p = new LevelPanel(kind, mon);
            _open = p;
            p.ShowAt(Place(mon, x, y));
            p.Restart();
            // 3.21.3: the launcher re-raises itself; the card must stay above it (or a drag on the slider went to the
            // widget underneath, seen through the launcher's glass).
            EdgesService.Current?.KeepOnTopSoon();
        }
        catch (Exception ex) { Log.Warn("Edges slider: " + ex.Message); }
    }

    /// <summary>Above the finger (below it near the top of the screen), kept inside the work area.</summary>
    static PxRect Place(MonitorInfo mon, int x, int y)
    {
        var a = mon.Work.IsEmpty ? mon.Bounds : mon.Work;
        int w = (int)Math.Round(W * mon.Scale), h = (int)Math.Round(H * mon.Scale), gap = (int)Math.Round(36 * mon.Scale);
        int left = Math.Clamp(x - w / 2, a.X + gap / 2, Math.Max(a.X, a.Right - w - gap / 2));
        int top = y - h - gap;
        if (top < a.Y + gap / 2) top = y + gap;
        top = Math.Clamp(top, a.Y + gap / 2, Math.Max(a.Y, a.Bottom - h - gap / 2));
        return new PxRect(left, top, w, h);
    }

    void Load()
    {
        if (_kind == LevelKind.Volume)
        {
            if (SystemVolume.Get() is { } v) Show((int)Math.Round(v.level * 100));
            else { _value.Text = "Can't be changed"; }
            return;
        }
        Task.Run(EdgesBrightness.Read).ContinueWith(t =>
        {
            if (!IsLoaded && !IsVisible) return;
            if ((t.IsFaulted ? null : t.Result) is { } b) Show(b);
            else _value.Text = "Can't be changed here";
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Apply(int pct)
    {
        pct = Math.Clamp(pct, 0, 100);
        if (pct == _level) { _close.Stop(); _close.Start(); return; }
        if (_kind == LevelKind.Volume) SystemVolume.Set(pct / 100f);
        else EdgesBrightness.Set(pct);
        Show(pct);
        _close.Stop();
        _close.Start();
    }

    void Show(int pct)
    {
        bool first = _level < 0;
        _level = pct;
        _value.Text = pct + " %";
        if (first) { SetSlider(pct); _slider.IsEnabled = true; _loading = false; }
    }

    void SetSlider(int pct)
    {
        bool was = _loading;
        _loading = true;
        try { _slider.Value = pct; } finally { _loading = was; }
    }

    /// <summary>Closes 3 s after the last change (kept open while the finger is on the slider).</summary>
    void Restart()
    {
        _close.Stop();
        if (!_slider.IsMouseCaptureWithin && !_slider.AreAnyTouchesCapturedWithin) _close.Start();
    }
}
