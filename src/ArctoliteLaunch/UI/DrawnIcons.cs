using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Icons;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Icons Arctolite draws itself at runtime (3.11), with WPF's DrawingVisual and RenderTargetBitmap and only brushes
/// made here (never Theme's shared ones): the live Calendar icon with today's date, in Arctolite's own tear-off
/// calendar style or iOS's look (white squircle, red weekday, big day), and iOS's Settings gear for Assist. Every
/// bitmap is 256 px, frozen. Render on the UI thread (RenderTargetBitmap needs an STA thread with a dispatcher).
/// </summary>
public static class DrawnIcons
{
    const int S = 256;
    static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    static readonly Dictionary<(DateOnly, bool), BitmapSource> CalendarCache = new();
    static BitmapSource? _settings;

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    static SolidColorBrush Solid(uint argb) { var b = new SolidColorBrush(C(argb)); b.Freeze(); return b; }
    static LinearGradientBrush Vertical(double y0, double y1, params uint[] colors)
    {
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, y0), EndPoint = new Point(0, y1) };
        for (int i = 0; i < colors.Length; i++) b.GradientStops.Add(new GradientStop(C(colors[i]), colors.Length == 1 ? 0 : (double)i / (colors.Length - 1)));
        b.Freeze();
        return b;
    }
    static LinearGradientBrush Horizontal(double x0, double x1, params uint[] colors)
    {
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x0, 0), EndPoint = new Point(x1, 0) };
        for (int i = 0; i < colors.Length; i++) b.GradientStops.Add(new GradientStop(C(colors[i]), (double)i / (colors.Length - 1)));
        b.Freeze();
        return b;
    }
    static RectangleGeometry R(double x, double y, double w, double h, double r) => new(new Rect(x, y, w, h), r, r);

    /// <summary>Text centred on <paramref name="cx"/> with its baseline at <paramref name="baseline"/>, shrunk to fit <paramref name="maxWidth"/>.</summary>
    static void Text(DrawingContext dc, string s, double cx, double baseline, double size, Brush brush, FontWeight weight, double maxWidth)
    {
        var tf = new Typeface(Font, FontStyles.Normal, weight, FontStretches.Normal);
        FormattedText Make(double em) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, em, brush, 1.0);
        var ft = Make(size);
        if (ft.WidthIncludingTrailingWhitespace > maxWidth) ft = Make(size * maxWidth / ft.WidthIncludingTrailingWhitespace);
        dc.DrawText(ft, new Point(cx - ft.WidthIncludingTrailingWhitespace / 2, baseline - ft.Baseline));
    }

    static BitmapSource Render(Action<DrawingContext> draw, bool squircle)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc);
        var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        // Straight BGRA (what the rest of the icon code and PNG files use), cut to iOS's squircle when asked.
        var conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
        var px = new byte[S * S * 4];
        conv.CopyPixels(px, S * 4, 0);
        if (squircle) SquircleMask.Apply(px, S);
        var bmp = BitmapSource.Create(S, S, 96, 96, PixelFormats.Bgra32, null, px, S * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Runs <paramref name="f"/> on the UI thread (RenderTargetBitmap needs it).</summary>
    static T OnUi<T>(Func<T> f)
    {
        var d = Application.Current?.Dispatcher;
        return d is null || d.CheckAccess() ? f() : d.Invoke(f);
    }

    // ───────── Calendar ─────────

    /// <summary>The Calendar icon for today (cached per day and look).</summary>
    public static BitmapSource CalendarToday(bool ios) => Calendar(CalendarIconText.For(DateTime.Now), ios);

    public static BitmapSource Calendar(CalendarIconFace face, bool ios) => OnUi(() =>
    {
        lock (CalendarCache)
        {
            if (CalendarCache.TryGetValue((face.Date, ios), out var hit)) return hit;
            // Only today's (and yesterday's, while the change goes round) are worth keeping.
            foreach (var k in CalendarCache.Keys.Where(k => k.Item1 < face.Date.AddDays(-1)).ToList()) CalendarCache.Remove(k);
            var bmp = ios ? Render(dc => IosCalendar(dc, face), squircle: true) : Render(dc => OwnCalendar(dc, face), squircle: false);
            CalendarCache[(face.Date, ios)] = bmp;
            return bmp;
        }
    });

    /// <summary>iOS's Calendar icon: white, the weekday small in red on top, the day big in black below.</summary>
    static void IosCalendar(DrawingContext dc, CalendarIconFace f)
    {
        dc.DrawRectangle(Solid(0xFFFFFFFF), null, new Rect(0, 0, S, S));
        double wk = 44 * CalendarIconText.WeekdayScale(f.Weekday);
        Text(dc, f.Weekday, S / 2.0, 70, wk, Solid(0xFFFF3B30), FontWeights.SemiBold, S * 0.78);
        Text(dc, f.Day, S / 2.0, 212, 150, Solid(0xFF1C1C1E), FontWeights.Normal, S * 0.86);
    }

    /// <summary>
    /// Arctolite's own Calendar (IconGen's tear-off calendar: pages behind, a glossy red-orange header with two rings),
    /// on a transparent background like the other Arctolite icons, with today's weekday and day.
    /// </summary>
    static void OwnCalendar(DrawingContext dc, CalendarIconFace f)
    {
        // The pages behind, and a soft shadow under the front page.
        dc.DrawGeometry(Solid(0xFFC9CDD3), null, R(40, 40, 184, 186, 14));
        dc.DrawGeometry(Solid(0xFFE2E5E9), null, R(38, 37, 184, 186, 14));
        for (int i = 4; i >= 1; i--) dc.DrawGeometry(Solid(0x0A000000), null, R(36 - i, 36 - i / 2.0, 184 + 2 * i, 186 + 2 * i, 14 + i));
        var page = R(36, 34, 184, 186, 14);
        dc.DrawGeometry(Vertical(92, 220, 0xFFFFFFFF, 0xFFEEF0F3), null, page);
        dc.PushClip(page);
        dc.DrawRectangle(Vertical(34, 94, 0xFFFF7A50, 0xFFFF3D00, 0xFFC62800), null, new Rect(30, 30, 196, 64));
        dc.DrawRectangle(Vertical(34, 64, 0x70FFFFFF, 0x00FFFFFF), null, new Rect(30, 34, 196, 30));
        dc.DrawRectangle(Solid(0x30000000), null, new Rect(30, 94, 196, 4));
        dc.Pop();
        double wk = 34 * CalendarIconText.WeekdayScale(f.Weekday);
        Text(dc, f.Weekday, 128, 82, wk, Solid(0xFFFFFFFF), FontWeights.Bold, 150);
        Text(dc, f.Day, 128, 198, 104, Solid(0xFF2B2E33), FontWeights.SemiBold, 160);
        var chrome = Horizontal(0, 10, 0xFF8C9298, 0xFFF4F6F8, 0xFFB5BAC0, 0xFF6E747A);
        foreach (var x in new double[] { 84, 172 })
        {
            dc.DrawEllipse(Solid(0xFF6A1A00), null, new Point(x, 46), 6, 6);
            dc.PushTransform(new TranslateTransform(x - 5, 0));
            dc.DrawGeometry(chrome, null, R(0, 18, 10, 34, 5));
            dc.Pop();
        }
    }

    // ───────── Settings (Assist in the iOS look) ─────────

    /// <summary>iOS's Settings icon: a grey squircle with the dark gear and its light inner ring and spokes.</summary>
    public static BitmapSource Settings() => OnUi(() => _settings ??= Render(SettingsGear, squircle: true));

    static Geometry Gear(double cx, double cy, double inner, double outer, int teeth, double toothShare)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double step = 2 * Math.PI / teeth, half = step * toothShare / 2;
            Point P(double r, double a) => new(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
            for (int i = 0; i < teeth; i++)
            {
                double a = i * step - Math.PI / 2;
                // Valley, then a tooth with slightly narrower top than base.
                var p0 = P(inner, a - step / 2 + 0.001);
                if (i == 0) c.BeginFigure(p0, true, true); else c.LineTo(p0, true, true);
                c.LineTo(P(inner, a - half * 1.25), true, true);
                c.LineTo(P(outer, a - half * 0.8), true, true);
                c.LineTo(P(outer, a + half * 0.8), true, true);
                c.LineTo(P(inner, a + half * 1.25), true, true);
            }
        }
        g.Freeze();
        return g;
    }

    static void SettingsGear(DrawingContext dc)
    {
        const double cx = 128, cy = 128;
        dc.DrawRectangle(Vertical(0, S, 0xFFE4E6EA, 0xFFB4B8BE, 0xFF8E9399), null, new Rect(0, 0, S, S));
        // The big gear: dark, many fine teeth.
        dc.DrawGeometry(Vertical(20, 236, 0xFF5D6167, 0xFF3A3D42, 0xFF26282C), null, Gear(cx, cy, 92, 108, 36, 0.5));
        dc.DrawEllipse(Vertical(36, 220, 0xFF4A4D52, 0xFF2C2E32), null, new Point(cx, cy), 93, 93);
        // The light ring, its dark inside, and the small gear of spokes in the middle.
        dc.DrawEllipse(Vertical(50, 206, 0xFFF2F3F5, 0xFFC3C7CC, 0xFF9DA2A8), null, new Point(cx, cy), 78, 78);
        dc.DrawEllipse(Vertical(58, 198, 0xFF2E3034, 0xFF45484D), null, new Point(cx, cy), 68, 68);
        var light = Vertical(64, 192, 0xFFF4F5F7, 0xFFC9CCD1, 0xFFA3A8AE);
        for (int i = 0; i < 6; i++)
        {
            dc.PushTransform(new RotateTransform(i * 60 + 30, cx, cy));
            dc.DrawGeometry(light, null, R(cx - 7, cy - 66, 14, 66, 6));
            dc.Pop();
        }
        dc.DrawGeometry(light, null, Gear(cx, cy, 24, 31, 12, 0.5));
        dc.DrawEllipse(light, null, new Point(cx, cy), 25, 25);
        dc.DrawEllipse(Vertical(116, 140, 0xFF3A3D42, 0xFF5A5E64), null, new Point(cx, cy), 10, 10);
    }

    // ───────── as PNG (the iOS look's saved icon file) ─────────

    /// <summary>The drawn icon as a 256 px PNG (for the iOS look's icon file; Calendar as of today).</summary>
    public static byte[] Png(DrawnKind kind)
    {
        var bmp = kind == DrawnKind.Calendar ? CalendarToday(ios: true) : Settings();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}

/// <summary>
/// Keeps the live Calendar icon on today's date: checks again just after local midnight (and at least hourly), after
/// the PC wakes from sleep and when the time or time zone changes, and raises <see cref="DayChanged"/> on the UI
/// thread when the date the icon shows is out of date. Start once from the UI thread.
/// </summary>
public static class CalendarIconClock
{
    static DispatcherTimer? _timer;
    static DateOnly _shown = DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Raised on the UI thread when the local date changed.</summary>
    public static event Action? DayChanged;

    public static void Start()
    {
        if (_timer is not null || Application.Current?.Dispatcher is not { } d) return;
        _shown = DateOnly.FromDateTime(DateTime.Now);
        _timer = new DispatcherTimer(DispatcherPriority.Background, d) { Interval = CalendarIconText.UntilNextCheck(DateTime.Now) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
            {
                if (e.Mode == Microsoft.Win32.PowerModes.Resume) d.BeginInvoke(Check);
            };
            // WM_TIMECHANGE: the clock was set or the time zone changed.
            Microsoft.Win32.SystemEvents.TimeChanged += (_, _) => d.BeginInvoke(() => { TimeZoneInfo.ClearCachedData(); CultureInfo.CurrentCulture.ClearCachedData(); Check(); });
        }
        catch (Exception ex) { Log.Info("Calendar icon clock: " + ex.Message); }
    }

    /// <summary>Looks at the date now (also called when Home is shown again).</summary>
    public static void Check()
    {
        var now = DateTime.Now;
        if (_timer is { } t) { t.Interval = CalendarIconText.UntilNextCheck(now); t.Stop(); t.Start(); }
        if (!CalendarIconText.IsStale(_shown, now)) return;
        _shown = DateOnly.FromDateTime(now);
        try { DayChanged?.Invoke(); } catch (Exception ex) { Log.Warn("Calendar icon refresh: " + ex.Message); }
    }
}
