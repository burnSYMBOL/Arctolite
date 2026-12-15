using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Arctolite.UI;

/// <summary>
/// The "liquid glass" material. WPF has no backdrop-filter, but the launcher always knows what's behind its panels
/// (its own wallpaper), so <see cref="BackgroundHost"/> renders a small, heavily blurred, color-boosted copy of the
/// background here. Each <see cref="GlassPanel"/> paints the matching piece of it, slightly magnified like a lens,
/// under a tint, a top sheen and a bright specular rim.
/// </summary>
public static class GlassBackdrop
{
    public static BitmapSource? Image { get; private set; }
    /// <summary>Only panels inside this window sample the backdrop (it's mapped to this window's client area).</summary>
    public static Window? Host
    {
        get => _host;
        set
        {
            _host = value;
            if (value is not null) value.IsVisibleChanged += (_, _) => HostVisibilityChanged?.Invoke();
        }
    }
    static Window? _host;
    /// <summary>Glass panels stop tracking their position while the launcher is hidden (no background work).</summary>
    public static event Action? HostVisibilityChanged;
    public static bool Enabled { get; set; } = true;
    public static event Action? Changed;

    public static void Set(BitmapSource? image)
    {
        Image = image;
        Changed?.Invoke();
    }

    /// <summary>Box-blurs (3 passes ≈ gaussian) and boosts saturation of a small premultiplied BGRA image.</summary>
    public static BitmapSource Frost(BitmapSource small, int radius = 3, double saturation = 1.4)
    {
        int w = small.PixelWidth, h = small.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        small.CopyPixels(px, stride, 0);
        var tmp = new byte[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BlurLine(px, tmp, w, h, radius, horizontal: true);
            BlurLine(tmp, px, w, h, radius, horizontal: false);
        }
        for (int i = 0; i < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2], a = px[i + 3];
            double gray = 0.299 * r + 0.587 * g + 0.114 * b;
            px[i] = (byte)Math.Clamp(gray + (b - gray) * saturation, 0, a);
            px[i + 1] = (byte)Math.Clamp(gray + (g - gray) * saturation, 0, a);
            px[i + 2] = (byte)Math.Clamp(gray + (r - gray) * saturation, 0, a);
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, stride);
        bmp.Freeze();
        return bmp;
    }

    static void BlurLine(byte[] src, byte[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, len = horizontal ? w : h;
        int win = r * 2 + 1;
        var sum = new int[4];
        for (int line = 0; line < lines; line++)
        {
            int Index(int k)
            {
                k = Math.Clamp(k, 0, len - 1);
                return horizontal ? (line * w + k) * 4 : (k * w + line) * 4;
            }
            Array.Clear(sum);
            for (int k = -r; k <= r; k++) { int j = Index(k); for (int c = 0; c < 4; c++) sum[c] += src[j + c]; }
            for (int k = 0; k < len; k++)
            {
                int o = Index(k);
                for (int c = 0; c < 4; c++) dst[o + c] = (byte)(sum[c] / win);
                int add = Index(k + r + 1), rem = Index(k - r);
                for (int c = 0; c < 4; c++) sum[c] += src[add + c] - src[rem + c];
            }
        }
    }
}

/// <summary>Shared, theme-aware brushes for the glass rim and sheen (mutated in place when the theme changes).</summary>
public static class LiquidBrushes
{
    public static readonly LinearGradientBrush Rim = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
    public static readonly LinearGradientBrush Sheen = new() { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
    public static readonly LinearGradientBrush Shade = new() { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };

    static LiquidBrushes() => Apply(true);

    public static void Apply(bool dark, bool flat = false)
    {
        // Flat look: no glass edge, sheen or shade anywhere these brushes are used.
        Color W(byte a) => Color.FromArgb(flat ? (byte)0 : a, 255, 255, 255);
        Color K(byte a) => Color.FromArgb(flat ? (byte)0 : a, 0, 0, 0);
        Rim.GradientStops = new GradientStopCollection
        {
            new(W(dark ? (byte)0xB0 : (byte)0xF0), 0), new(W(dark ? (byte)0x30 : (byte)0x90), 0.28),
            new(W(dark ? (byte)0x10 : (byte)0x40), 0.6), new(W(dark ? (byte)0x60 : (byte)0xC0), 1),
        };
        Sheen.GradientStops = new GradientStopCollection
        {
            new(W(dark ? (byte)0x30 : (byte)0x70), 0), new(W(dark ? (byte)0x0C : (byte)0x22), 0.55), new(W(0), 1),
        };
        Shade.GradientStops = new GradientStopCollection
        {
            new(K(0), 0), new(K(0), 0.6), new(K(dark ? (byte)0x38 : (byte)0x18), 1),
        };
    }
}

/// <summary>
/// A liquid-glass surface: blurred backdrop (optional), tint (= <see cref="Border.Background"/>), sheen and rim.
/// Drop-in replacement for a <see cref="Border"/>; a non-default BorderBrush (e.g. focus or accent) is drawn on top.
/// </summary>
public class GlassPanel : Border
{
    static readonly List<WeakReference<GlassPanel>> Live = new();
    static readonly DispatcherTimer Tracker = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };

    /// <summary>Sample the wallpaper backdrop. Off for small or fast-moving surfaces (tiles), which use tint + sheen only.</summary>
    public bool SampleBackdrop { get; set; } = true;
    /// <summary>
    /// Re-sample only once the panel has stopped moving (app icons): while a page slides the frost moves with the icon
    /// instead of being redrawn every frame, then catches up as soon as it settles.
    /// </summary>
    public bool SampleWhenSettled { get; set; }
    /// <summary>Draw just the frosted backdrop: no tint, sheen or rim (the icon on top brings its own).</summary>
    public bool BackdropOnly { get; set; }
    Rect _prevTickBounds = Rect.Empty;
    /// <summary>Fades this panel's whole glass (tint, blur, sheen, rim) by itself, e.g. an icon's glass plate.</summary>
    public double? SurfaceOpacity { get; set; }
    /// <summary>How much the backdrop is magnified (lens effect).</summary>
    public double Refraction { get; set; } = 0.06;

    readonly ImageBrush _back = new() { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
    Rect _lastBounds = Rect.Empty;

    static GlassPanel()
    {
        Tracker.Tick += (_, _) => TrackAll();
        GlassBackdrop.Changed += () => ForEachLive(p => p.InvalidateVisual());
        Theme.Changed += () => ForEachLive(p => p.InvalidateVisual());
        GlassBackdrop.HostVisibilityChanged += () =>
        {
            if (GlassBackdrop.Host?.IsVisible == true) { if (Live.Count > 0) Tracker.Start(); }
            else Tracker.Stop();
        };
    }

    public GlassPanel()
    {
        Loaded += (_, _) => { Live.Add(new WeakReference<GlassPanel>(this)); if (!Tracker.IsEnabled) Tracker.Start(); };
        Unloaded += (_, _) => Live.RemoveAll(w => !w.TryGetTarget(out var p) || p == this);
    }

    static void ForEachLive(Action<GlassPanel> a)
    {
        foreach (var w in Live.ToList()) if (w.TryGetTarget(out var p)) a(p);
    }

    /// <summary>Keeps the backdrop aligned while panels move (animations, sheets, menus) — cheap: only visible sampling panels.</summary>
    static void TrackAll()
    {
        Live.RemoveAll(w => !w.TryGetTarget(out _));
        if (Live.Count == 0 || GlassBackdrop.Host is { IsVisible: false }) { Tracker.Stop(); return; }
        if (!HostSeen()) { Tracker.Stop(); return; } // 3.17: restarts (and re-aligns) when the host is seen again
        if (GlassBackdrop.Image is null) return;
        HookWake();
        bool moved = false;
        foreach (var w in Live)
        {
            if (!w.TryGetTarget(out var p) || !p.SampleBackdrop || !p.IsVisible) continue;
            var b = p.BoundsInHost();
            if (b is not { } r || Near(r, p._lastBounds)) { if (b is { } same) p._prevTickBounds = same; continue; }
            moved = true;
            if (p.SampleWhenSettled && !Near(r, p._prevTickBounds)) { p._prevTickBounds = r; continue; } // still moving
            p._prevTickBounds = r;
            p.InvalidateVisual();
        }
        // 3.22.2: nothing moved for half a second: look 4 times a second instead of 30 (it used to check every glass
        // panel 30 times a second for as long as Home showed). Input, or a move it notices, speeds it up again at once.
        if (moved) { _idleTicks = 0; if (Tracker.Interval != Fast) Tracker.Interval = Fast; }
        else if (++_idleTicks >= 15 && Tracker.Interval != Slow) Tracker.Interval = Slow;
    }

    static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(33), Slow = TimeSpan.FromMilliseconds(250);
    static int _idleTicks;
    static Window? _wakeHost;

    /// <summary>3.22.2: touch, clicks and the wheel on the backdrop's window bring the 30-a-second check back (a move it sees itself does too).</summary>
    static void HookWake()
    {
        if (GlassBackdrop.Host is not { } host || ReferenceEquals(host, _wakeHost)) return;
        if (_wakeHost is { } old)
        {
            old.PreviewMouseDown -= Wake; old.PreviewTouchDown -= Wake; old.PreviewMouseWheel -= Wake;
        }
        _wakeHost = host;
        host.PreviewMouseDown += Wake; host.PreviewTouchDown += Wake; host.PreviewMouseWheel += Wake;
    }

    static void Wake(object? sender, EventArgs e) => WakeNow();

    static void WakeNow()
    {
        _idleTicks = 0;
        if (Tracker.Interval != Fast) Tracker.Interval = Fast;
    }

    static Seen.Presence? _hostPresence;

    /// <summary>Whether somebody can see the backdrop's host window (minimised, covered, other desktop … : no tracking).</summary>
    static bool HostSeen()
    {
        if (GlassBackdrop.Host is not { } host) return true;
        if (_hostPresence?.Window != host)
        {
            _hostPresence = Seen.Presence.For(host);
            var p = _hostPresence;
            p.Changed += (_, _) => { if (p.IsSeen && ReferenceEquals(_hostPresence, p) && Live.Count > 0 && host.IsVisible && !Tracker.IsEnabled) { Tracker.Start(); TrackAll(); } };
        }
        return _hostPresence.IsSeen;
    }

    static bool Near(Rect a, Rect b) => !b.IsEmpty && Math.Abs(a.X - b.X) < 0.75 && Math.Abs(a.Y - b.Y) < 0.75 && Math.Abs(a.Width - b.Width) < 0.75 && Math.Abs(a.Height - b.Height) < 0.75;

    Rect? BoundsInHost()
    {
        if (GlassBackdrop.Host is not { } host || host.Content is not FrameworkElement root || !IsVisible) return null;
        if (Window.GetWindow(this) != host || root.ActualWidth < 1) return null;
        try { return TransformToAncestor(root).TransformBounds(new Rect(RenderSize)); }
        catch { return null; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width < 1 || size.Height < 1) return;
        var rect = new Rect(size);
        double r = Math.Min(CornerRadius.TopLeft, Math.Min(size.Width, size.Height) / 2);
        bool liquid = GlassBackdrop.Enabled && !Theme.HighContrast;
        // Home's own surfaces follow the glass slider all the way down to nothing (menus keep their full glass).
        bool home = ReferenceEquals(Background, Theme.HomeSurface) || ReferenceEquals(Background, Theme.HomeSurfaceStrong);
        double amount = SurfaceOpacity ?? (home ? Theme.GlassAmount : 1);
        if (amount < 0.01) liquid = false;

        if (liquid && SampleBackdrop && GlassBackdrop.Image is { } img && BoundsInHost() is { } b && GlassBackdrop.Host?.Content is FrameworkElement root)
        {
            _lastBounds = b;
            double W = root.ActualWidth, H = root.ActualHeight;
            var view = new Rect(b.X / W, b.Y / H, b.Width / W, b.Height / H);
            view.Inflate(-view.Width * Refraction / 2, -view.Height * Refraction / 2);
            if (_back.ImageSource != img) _back.ImageSource = img;
            _back.Viewbox = view;
            if (amount < 0.99) dc.PushOpacity(amount);
            dc.DrawRoundedRectangle(_back, null, rect, r, r);
            if (amount < 0.99) dc.Pop();
        }
        if (BackdropOnly) return;
        if (Background is not null)
        {
            if (SurfaceOpacity is { } so) dc.PushOpacity(so);
            dc.DrawRoundedRectangle(Background, null, rect, r, r);
            if (SurfaceOpacity is not null) dc.Pop();
        }

        if (liquid)
        {
            if (amount < 0.99) dc.PushOpacity(amount);
            var clip = new RectangleGeometry(rect, r, r);
            dc.PushClip(clip);
            dc.DrawRectangle(LiquidBrushes.Sheen, null, new Rect(0, 0, size.Width, Math.Min(size.Height, Math.Max(28, size.Height * 0.5))));
            dc.DrawRectangle(LiquidBrushes.Shade, null, rect);
            dc.Pop();
            double t = 1.25;
            var inner = rect; inner.Inflate(-t / 2, -t / 2);
            dc.DrawRoundedRectangle(null, new Pen(LiquidBrushes.Rim, t), inner, Math.Max(0, r - t / 2), Math.Max(0, r - t / 2));
            if (amount < 0.99) dc.Pop();
        }
        // Focus / accent / classic border on top.
        var bt = BorderThickness.Left;
        bool plainStroke = ReferenceEquals(BorderBrush, Theme.GlassStroke);
        if (BorderBrush is not null && bt > 0 && (!liquid || !plainStroke) && !((home || SurfaceOpacity is not null) && plainStroke && amount < 0.5))
        {
            var inner = rect; inner.Inflate(-bt / 2, -bt / 2);
            dc.DrawRoundedRectangle(null, new Pen(BorderBrush, bt), inner, Math.Max(0, r - bt / 2), Math.Max(0, r - bt / 2));
        }
    }
}
