namespace Arctolite.Core.Apps.Weather;

/// <summary>What falls from the sky.</summary>
public enum PrecipKind { None, Drizzle, Rain, Snow, Sleet, Hail }

/// <summary>The part of the day the sky colours follow.</summary>
public enum DayPart { Night, Dawn, Day, Dusk }

/// <summary>
/// The look of a weather code: how cloudy, what falls and how hard, thunder, fog. <see cref="Cloud"/>,
/// <see cref="Intensity"/> and <see cref="Fog"/> are 0–1.
/// </summary>
public readonly record struct WeatherVisual(int Code, double Cloud, PrecipKind Precip, double Intensity, bool Thunder, double Fog, bool Freezing);

/// <summary>Open-Meteo (WMO) weather codes → what the live sky shows.</summary>
public static class WeatherCodes
{
    /// <param name="code">The WMO code (0 clear … 99 thunderstorm with heavy hail).</param>
    /// <param name="cloudCover">Cloud cover in % when known (refines the cloud amount within the code's range).</param>
    /// <param name="precipMmPerHour">Precipitation now, mm in the last hour (water equivalent), when known.</param>
    public static WeatherVisual Visual(int code, double cloudCover = double.NaN, double precipMmPerHour = double.NaN)
    {
        // (cloud min, cloud max, kind, intensity, thunder, fog, freezing)
        var (lo, hi, kind, inten, thunder, fog, freezing) = code switch
        {
            0 => (0.0, 0.12, PrecipKind.None, 0.0, false, 0.0, false),
            1 => (0.08, 0.4, PrecipKind.None, 0.0, false, 0.0, false),
            2 => (0.3, 0.72, PrecipKind.None, 0.0, false, 0.0, false),
            3 => (0.78, 1.0, PrecipKind.None, 0.0, false, 0.0, false),
            45 => (0.4, 1.0, PrecipKind.None, 0.0, false, 0.8, false),
            48 => (0.4, 1.0, PrecipKind.None, 0.0, false, 1.0, true),
            51 => (0.75, 1.0, PrecipKind.Drizzle, 0.3, false, 0.15, false),
            53 => (0.8, 1.0, PrecipKind.Drizzle, 0.55, false, 0.2, false),
            55 => (0.85, 1.0, PrecipKind.Drizzle, 0.85, false, 0.25, false),
            56 => (0.8, 1.0, PrecipKind.Drizzle, 0.4, false, 0.2, true),
            57 => (0.85, 1.0, PrecipKind.Drizzle, 0.75, false, 0.25, true),
            61 => (0.75, 1.0, PrecipKind.Rain, 0.3, false, 0.0, false),
            63 => (0.85, 1.0, PrecipKind.Rain, 0.6, false, 0.05, false),
            65 => (0.9, 1.0, PrecipKind.Rain, 0.95, false, 0.15, false),
            66 => (0.85, 1.0, PrecipKind.Sleet, 0.4, false, 0.05, true),
            67 => (0.9, 1.0, PrecipKind.Sleet, 0.8, false, 0.1, true),
            71 => (0.75, 1.0, PrecipKind.Snow, 0.3, false, 0.05, false),
            73 => (0.85, 1.0, PrecipKind.Snow, 0.6, false, 0.1, false),
            75 => (0.9, 1.0, PrecipKind.Snow, 0.95, false, 0.25, false),
            77 => (0.8, 1.0, PrecipKind.Snow, 0.35, false, 0.1, false),
            80 => (0.55, 0.9, PrecipKind.Rain, 0.35, false, 0.0, false),
            81 => (0.65, 1.0, PrecipKind.Rain, 0.65, false, 0.0, false),
            82 => (0.8, 1.0, PrecipKind.Rain, 1.0, false, 0.1, false),
            85 => (0.6, 1.0, PrecipKind.Snow, 0.45, false, 0.05, false),
            86 => (0.8, 1.0, PrecipKind.Snow, 0.9, false, 0.2, false),
            95 => (0.85, 1.0, PrecipKind.Rain, 0.7, true, 0.0, false),
            96 => (0.9, 1.0, PrecipKind.Hail, 0.65, true, 0.0, false),
            99 => (0.95, 1.0, PrecipKind.Hail, 1.0, true, 0.0, false),
            _ => (0.6, 0.95, PrecipKind.None, 0.0, false, 0.0, false),
        };
        double cloud = double.IsFinite(cloudCover) ? Math.Clamp(cloudCover / 100, lo, hi) : (lo + hi) / 2;
        if (kind != PrecipKind.None && double.IsFinite(precipMmPerHour) && precipMmPerHour > 0)
        {
            // Snow's water equivalent is small: a light 0.5 mm/h is already steady snow.
            double p = kind is PrecipKind.Snow ? precipMmPerHour * 3 : precipMmPerHour;
            double measured = Math.Clamp(0.12 + 0.88 * Math.Log(1 + p) / Math.Log(1 + 16), 0, 1);
            inten = (inten + measured) / 2;
        }
        return new WeatherVisual(code, cloud, kind, inten, thunder, fog, freezing);
    }
}

/// <summary>Where the Sun is in the day, for the sky's colours.</summary>
public static class SkyClock
{
    /// <summary>Dawn and dusk run from this long before sunrise (after sunset) to <see cref="GoldenAfter"/> after it (before).</summary>
    public static readonly TimeSpan TwilightBefore = TimeSpan.FromMinutes(50), GoldenAfter = TimeSpan.FromMinutes(40);

    /// <summary>
    /// The day part and the Sun's height, −1 (deep night) … 0 (horizon) … 1 (noon), from the local time and the day's
    /// sunrise and sunset (<paramref name="isDay"/> decides when they're unknown, as in a polar day or night).
    /// </summary>
    public static (DayPart Part, double SunHeight) Of(DateTime localNow, DateTime? sunrise, DateTime? sunset, bool isDay)
    {
        if (sunrise is not { } rise || sunset is not { } set || set <= rise)
            return isDay ? (DayPart.Day, 0.6) : (DayPart.Night, -0.6);
        // The day's arc: a sine from sunrise to sunset; the night's mirror from sunset to the next sunrise.
        double height;
        if (localNow >= rise && localNow <= set)
            height = Math.Sin(Math.PI * (localNow - rise).TotalMinutes / (set - rise).TotalMinutes);
        else
        {
            var nightStart = localNow > set ? set : set.AddDays(-1);
            var nightEnd = localNow > set ? rise.AddDays(1) : rise;
            double frac = Math.Clamp((localNow - nightStart).TotalMinutes / Math.Max(1, (nightEnd - nightStart).TotalMinutes), 0, 1);
            height = -Math.Sin(Math.PI * frac);
        }
        DayPart part;
        if (Near(localNow, rise) is var dr && dr >= -TwilightBefore && dr <= GoldenAfter) part = DayPart.Dawn;
        else if (Near(localNow, set) is var ds && ds <= TwilightBefore && ds >= -GoldenAfter) part = DayPart.Dusk;
        else part = localNow > rise && localNow < set ? DayPart.Day : DayPart.Night;
        return (part, Math.Clamp(height, -1, 1));

        // Signed offset of now from an event on the same clock day (or the next/previous day's, whichever is closer).
        static TimeSpan Near(DateTime now, DateTime ev)
        {
            var d = now - ev;
            if (d > TimeSpan.FromHours(12)) d -= TimeSpan.FromDays(1);
            if (d < TimeSpan.FromHours(-12)) d += TimeSpan.FromDays(1);
            return d;
        }
    }
}

/// <summary>Everything the live sky needs to know about the conditions and the time.</summary>
/// <param name="Weather">The conditions (<see cref="WeatherCodes.Visual"/>).</param>
/// <param name="Part">Dawn, day, dusk or night.</param>
/// <param name="SunHeight">−1 … 1 (<see cref="SkyClock.Of"/>).</param>
/// <param name="WindKmh">Wind speed, km/h (NaN: calm).</param>
/// <param name="WindFromDeg">Where the wind comes from, degrees (meteorological; NaN: from the west).</param>
/// <param name="MoonIllumination">The Moon's lit fraction tonight (NaN: don't draw it).</param>
/// <param name="MoonWaxing">The Moon is waxing (lit on the right from the north).</param>
public readonly record struct SkySpec(WeatherVisual Weather, DayPart Part, double SunHeight, double WindKmh = double.NaN,
    double WindFromDeg = double.NaN, double MoonIllumination = double.NaN, bool MoonWaxing = true, bool Southern = false);

/// <summary>The sky's gradient (top, middle, bottom, ARGB) and how dark a scrim the text needs over it.</summary>
public static class SkyPalette
{
    static readonly (uint Top, uint Mid, uint Bottom) Night = (0xFF040814, 0xFF0B1631, 0xFF1D2F57),
        DawnSky = (0xFF24366A, 0xFF9D6C93, 0xFFF4B07C),
        DuskSky = (0xFF1E2A58, 0xFF8E4B78, 0xFFEE8455),
        DaySky = (0xFF1F63BE, 0xFF4A90DA, 0xFF9CCAF0),
        GreyDay = (0xFF55606E, 0xFF77828F, 0xFF9DA7B2),
        GreyNight = (0xFF101318, 0xFF1C2028, 0xFF2D323B),
        Storm = (0xFF15181F, 0xFF262B35, 0xFF3D434F),
        FogDay = (0xFF9AA3AC, 0xFFB4BCC4, 0xFFCBD1D7),
        FogNight = (0xFF2B3038, 0xFF3A4049, 0xFF4B525C);

    public static (uint Top, uint Mid, uint Bottom) Gradient(SkySpec s)
    {
        var w = s.Weather;
        // Clear sky for the day part (night → dawn/dusk → day by the Sun's height).
        var clear = s.Part switch
        {
            DayPart.Dawn => Mix(DawnSky, s.SunHeight > 0 ? DaySky : Night, Math.Clamp(Math.Abs(s.SunHeight) * 2.2, 0, 0.6)),
            DayPart.Dusk => Mix(DuskSky, s.SunHeight > 0 ? DaySky : Night, Math.Clamp(Math.Abs(s.SunHeight) * 2.2, 0, 0.6)),
            DayPart.Day => Mix(DaySky, DawnSky, Math.Clamp(0.25 - s.SunHeight, 0, 0.25)),
            _ => Night,
        };
        bool dark = s.Part == DayPart.Night || s.SunHeight < -0.05;
        var grey = w.Thunder ? Storm : dark ? GreyNight : GreyDay;
        double overcast = Math.Pow(w.Cloud, 1.6) * 0.9 + (w.Precip != PrecipKind.None ? 0.1 + 0.15 * w.Intensity : 0);
        var sky = Mix(clear, grey, Math.Clamp(overcast, 0, 1));
        if (w.Fog > 0) sky = Mix(sky, dark ? FogNight : FogDay, Math.Clamp(w.Fog * 0.75, 0, 0.8));
        return sky;
    }

    /// <summary>The scrim's opacity behind the header text: more over a bright sky (fog, snow by day, clear noon).</summary>
    public static double ScrimAlpha(SkySpec s)
    {
        var (top, mid, _) = Gradient(s);
        double lum = (Luma(top) + Luma(mid)) / 2;
        return Math.Clamp((lum - 0.25) * 0.9, 0.08, 0.42);
    }

    public static double Luma(uint argb) =>
        (0.2126 * ((argb >> 16) & 0xFF) + 0.7152 * ((argb >> 8) & 0xFF) + 0.0722 * (argb & 0xFF)) / 255;

    static (uint, uint, uint) Mix((uint T, uint M, uint B) a, (uint T, uint M, uint B) b, double t) =>
        (Lerp(a.T, b.T, t), Lerp(a.M, b.M, t), Lerp(a.B, b.B, t));

    public static uint Lerp(uint a, uint b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        uint C(int sh) => (uint)Math.Round(((a >> sh) & 0xFF) + ((((b >> sh) & 0xFF) - (double)((a >> sh) & 0xFF)) * t)) << sh;
        return C(24) | C(16) | C(8) | C(0);
    }
}

/// <summary>One thing to draw. Coordinates in the view's units; colours ARGB (alpha = the strongest point).</summary>
public enum ShapeKind
{
    /// <summary>A soft ellipse: <c>Argb</c> at the centre fading to nothing at radii (R1, R2).</summary>
    Blob,
    /// <summary>A solid circle of radius R1.</summary>
    Disc,
    /// <summary>A cloud puff: like <see cref="Blob"/> but with a fuller body and a soft edge (see <see cref="SkyFrame.PuffStops"/>).</summary>
    Puff,
    /// <summary>A round-capped line (X,Y)→(X2,Y2), width R1.</summary>
    Line,
    /// <summary>An ellipse outline, radii (R1, R2), 1 unit wide.</summary>
    Ring,
    /// <summary>A sunbeam from (X,Y) at angle X2 (degrees), length R1, half-width R2 at its end, fading out along it.</summary>
    Ray,
    /// <summary>A lightning bolt: the polyline <c>Frame.Bolt</c> (R2 = 0) or branch <c>Frame.Branches[R2 − 1]</c>, width R1 (drawn with a glow).</summary>
    Bolt,
    /// <summary>The Moon at (X,Y), radius R1, lit fraction X2, bright limb angle Y2.</summary>
    Moon,
    /// <summary>A tail: a line (X,Y)→(X2,Y2), bright at (X2,Y2), fading to nothing at (X,Y), width R1 (meteors, rain, wind).</summary>
    Streak,
    /// <summary>
    /// The shapes up to the matching <see cref="GroupEnd"/> never change relative to each other (a cloud): a renderer may
    /// draw them once into a sprite and reuse it. The sprite covers (X ± R1, Y ± R2); X2 is the group's id (a new id
    /// whenever its contents change). Renderers that don't cache just draw the shapes in between.
    /// </summary>
    GroupStart,
    /// <summary>Ends a <see cref="GroupStart"/>. (A group with Y2 = 1 is the backdrop: the sky's gradient plus the
    /// shapes in it, covering the whole view; it comes first and changes only when the view scrolls or resizes.)</summary>
    GroupEnd,
}

public struct Shape
{
    public ShapeKind Kind;
    public double X, Y, X2, Y2, R1, R2;
    public uint Argb;
}

/// <summary>One frame of the live sky: the gradient, the shapes in drawing order, a lightning flash.</summary>
public sealed class SkyFrame
{
    public uint Top, Mid, Bottom;
    public readonly List<Shape> Shapes = new(2048);
    public readonly List<(double X, double Y)> Bolt = new();
    /// <summary>The bolt's forks (each a polyline), for <see cref="ShapeKind.Bolt"/> shapes with R2 ≥ 1.</summary>
    public readonly List<List<(double X, double Y)>> Branches = new();
    /// <summary>The lightning flash over everything (0–1).</summary>
    public double Flash;
    /// <summary>The scrim's opacity behind the header (drawn by the view from the top down).</summary>
    public double Scrim;
    /// <summary>How far down the top scrim reaches (view units).</summary>
    public double ScrimHeight;

    /// <summary>A <see cref="ShapeKind.Blob"/>'s radial profile: (offset 0–1, share of the centre's alpha).</summary>
    public static readonly (double Offset, double Alpha)[] BlobStops = { (0, 1), (0.45, 0.55), (1, 0) };
    /// <summary>A <see cref="ShapeKind.Puff"/>'s radial profile: a fuller body, then a soft edge.</summary>
    public static readonly (double Offset, double Alpha)[] PuffStops = { (0, 1), (0.55, 0.88), (0.8, 0.45), (1, 0) };
}

/// <summary>
/// The live weather sky, made to fill a whole window behind the forecast: a gradient for the time of day and the
/// conditions; three parallax layers of soft translucent cumulus; rain in depth (faint far streaks to long bright near
/// ones) that slants and surges with wind gusts and splashes on the bottom edge and on the cards' top edges
/// (<see cref="SetLedges"/>); drizzle; snow in depth with out-of-focus near flakes; sleet; hail; drifting, breathing
/// fog; thunderstorms whose strikes light up the clouds (with forked bolts, or in-cloud flashes); the Sun with turning
/// rays, god rays through broken cloud and a lens flare; or a night of twinkling stars, the Moon and the odd shooting
/// star. <see cref="Parallax"/> moves the layers at different speeds as the page scrolls. Pure simulation:
/// <see cref="Step"/> moves it on, <see cref="Draw"/> lists what to draw (Skia draws it on Windows and in the preview
/// tool). Particle counts are capped.
/// </summary>
public sealed class WeatherScene
{
    public const int MaxDrops = 640, MaxFlakes = 480, MaxStars = 260, MaxSplashes = 90, MaxWisps = 10;

    readonly Random _rnd;
    readonly SkySpec _s;
    double _w, _h, _t;

    struct Particle { public double X, Y, Z, Vx, Vy, Phase, Size; public uint Tint; }
    struct Puff { public double Dx, Dy, R; public bool Top; }
    sealed class Cloud
    {
        public double X, Y, Scale, Speed, Width;
        public int Layer;
        public long Id;
        public Puff[] Puffs = Array.Empty<Puff>();
        // The puffs' bounds around (X, Y): the sprite's centre offset and half extents.
        public double Cx, Cy, Hx, Hy;
    }
    struct Splash { public double X, Y, Age, Size, Life, Tilt; public bool Ledge; }
    struct Bank { public double X, Y, W, H, Speed, Phase; public int Depth; }
    struct Wisp { public double X, Y, Len, Age, Life, Speed; }

    readonly List<Particle> _drops = new(), _flakes = new(), _stars = new();
    readonly List<Cloud> _clouds = new();
    readonly List<Splash> _splashes = new();
    readonly List<Bank> _fog = new();
    readonly List<Wisp> _wisps = new();
    readonly List<(double X0, double X1, double Y)> _ledges = new();
    readonly double _windPx;     // horizontal drift, px/s at full depth
    readonly double _gustiness;  // 0 (steady) … 1 (a gale): how much the gusts surge
    readonly double _gp1, _gp2, _gp3;
    // Group ids are unique across every scene in the process, so a renderer reused for a new scene never shows an old sprite.
    static long _groupIds;
    static long NextGroupId() => Interlocked.Increment(ref _groupIds);
    long _backdropId;
    (long, long, long) _backdropKey = (-1, -1, -1);
    double _nextMeteor, _meteorAge = -1, _mx, _my, _mvx, _mvy;
    double _nextStrike, _strikeAge = -1, _strikeX;
    bool _strikeBolt;
    int _strikes;
    readonly List<(double X, double Y)> _bolt = new();
    readonly List<List<(double X, double Y)>> _branches = new();

    public SkySpec Spec => _s;
    public double Time => _t;
    public int DropCount => _drops.Count;
    public int FlakeCount => _flakes.Count;
    public int StarCount => _stars.Count;
    public int CloudCount => _clouds.Count;
    public int SplashCount => _splashes.Count;
    public bool MeteorActive => _meteorAge >= 0;
    public bool StrikeActive => _strikeAge >= 0;
    /// <summary>How far the page has scrolled (view units): far layers move less than near ones.</summary>
    public double Parallax { get; set; }
    /// <summary>The wind's surge now: 1 (lull) … about 2.3 (a strong gust in a gale).</summary>
    public double Gust => 1 + _gustiness * Math.Max(0, GustNoise(_t)) * 1.3;

    public WeatherScene(SkySpec spec, double width, double height, int seed = 1)
    {
        _s = spec;
        _rnd = new Random(seed);
        _w = Math.Max(1, width);
        _h = Math.Max(1, height);
        double wind = double.IsFinite(spec.WindKmh) ? spec.WindKmh : 6;
        double from = double.IsFinite(spec.WindFromDeg) ? spec.WindFromDeg : 270;
        // The wind blows towards from+180°; on screen only the east–west part shows (east to the right).
        double towardsEast = Math.Sin((from + 180) * Math.PI / 180);
        _windPx = towardsEast * Math.Min(wind, 90) * 4.5;
        _gustiness = Math.Clamp((wind - 8) / 40, 0, 1);
        _gp1 = _rnd.NextDouble() * 6.3; _gp2 = _rnd.NextDouble() * 6.3; _gp3 = _rnd.NextDouble() * 6.3;
        Populate();
        _nextMeteor = 2.5 + _rnd.NextDouble() * 5;
        _nextStrike = 1.2 + _rnd.NextDouble() * 3;
    }

    /// <summary>Smooth gusts: a few slow sines, −1 … 1.</summary>
    double GustNoise(double t) => 0.55 * Math.Sin(t * 0.31 + _gp1) + 0.3 * Math.Sin(t * 0.83 + _gp2) + 0.15 * Math.Sin(t * 1.9 + _gp3);

    /// <summary>The view changed size: keep the scene, spread it over the new area.</summary>
    public void Resize(double width, double height)
    {
        width = Math.Max(1, width); height = Math.Max(1, height);
        if (Math.Abs(width - _w) < 1 && Math.Abs(height - _h) < 1) return;
        double sx = width / _w, sy = height / _h;
        _w = width; _h = height;
        void Scale(List<Particle> list) { for (int i = 0; i < list.Count; i++) { var p = list[i]; p.X *= sx; p.Y *= sy; list[i] = p; } }
        Scale(_drops); Scale(_flakes); Scale(_stars);
        _fog.Clear();
        _clouds.Clear();
        _splashes.Clear();
        _ledges.Clear();
        PopulateClouds();
        PopulateFog();
    }

    /// <summary>
    /// Top edges that near rain lands on (the cards over the sky), in view units: (left, right, y). Replaces the last
    /// set; empty for none.
    /// </summary>
    public void SetLedges(IEnumerable<(double X0, double X1, double Y)> ledges)
    {
        _ledges.Clear();
        foreach (var l in ledges)
            if (l.X1 > l.X0 + 4 && l.Y > 0 && l.Y < _h) _ledges.Add(l);
    }

    bool Night => _s.Part == DayPart.Night || _s.SunHeight < -0.08;

    void Populate()
    {
        var w = _s.Weather;
        PopulateClouds();
        PopulateFog();
        // Stars: through the gaps on a clear or partly cloudy night; a few tinted blue or gold.
        if (Night && w.Cloud < 0.7)
        {
            int n = (int)(MaxStars * (1 - w.Cloud) * Math.Clamp(_w * _h / (1400.0 * 900), 0.4, 1));
            for (int i = 0; i < n; i++)
            {
                double r = _rnd.NextDouble();
                uint tint = r < 0.12 ? 0xCFE0FFU : r < 0.2 ? 0xFFE9C8U : 0xF4F7FFU;
                _stars.Add(new Particle { X = _rnd.NextDouble() * _w, Y = Math.Pow(_rnd.NextDouble(), 1.3) * _h * 0.85, Z = _rnd.NextDouble(),
                    Size = 0.5 + Math.Pow(_rnd.NextDouble(), 3) * 1.7, Phase = _rnd.NextDouble() * Math.PI * 2, Vx = 0.6 + _rnd.NextDouble() * 2.6, Tint = tint });
            }
        }
        double area = Math.Clamp(_w * _h / (1280.0 * 800), 0.5, 1.6);
        int drops = w.Precip switch
        {
            PrecipKind.Rain => (int)((140 + 460 * w.Intensity) * area),
            PrecipKind.Drizzle => (int)((140 + 260 * w.Intensity) * area),
            PrecipKind.Sleet => (int)((70 + 160 * w.Intensity) * area),
            PrecipKind.Hail => (int)((60 + 150 * w.Intensity) * area),
            _ => 0,
        };
        for (int i = 0; i < Math.Min(drops, MaxDrops); i++) _drops.Add(NewDrop(true));
        int flakes = w.Precip switch
        {
            PrecipKind.Snow => (int)((90 + 390 * w.Intensity) * area),
            PrecipKind.Sleet => (int)((40 + 80 * w.Intensity) * area),
            _ => 0,
        };
        for (int i = 0; i < Math.Min(flakes, MaxFlakes); i++) _flakes.Add(NewFlake(true));
    }

    void PopulateClouds()
    {
        var w = _s.Weather;
        if (w.Cloud < 0.05) return;
        // Far, middle and near layers; more and bigger clouds as the cover grows (and as the view widens).
        double wide = Math.Clamp(_w / 1280, 0.7, 1.8);
        int[] perLayer = { (int)Math.Round(w.Cloud * 4 * wide), (int)Math.Round(w.Cloud * 4.5 * wide), (int)Math.Round((w.Cloud * 3.5 + 0.4) * wide) };
        for (int layer = 0; layer < 3; layer++)
            for (int i = 0; i < perLayer[layer]; i++)
                _clouds.Add(NewCloud(layer, _rnd.NextDouble() * (_w + 600) - 300));
    }

    void PopulateFog()
    {
        var fog = _s.Weather.Fog;
        // Heavy rain and snow bring a little haze too.
        if (_s.Weather.Precip is PrecipKind.Rain or PrecipKind.Snow && _s.Weather.Intensity > 0.6) fog = Math.Max(fog, (_s.Weather.Intensity - 0.6) * 0.5);
        if (fog <= 0.05) return;
        int n = 4 + (int)(fog * 6);
        for (int i = 0; i < n; i++)
        {
            int depth = i % 2;
            _fog.Add(new Bank
            {
                X = _rnd.NextDouble() * _w, Y = _h * (0.3 + 0.65 * _rnd.NextDouble()), W = _w * (0.5 + _rnd.NextDouble() * 0.7),
                H = _h * (0.1 + _rnd.NextDouble() * 0.16), Speed = (depth == 0 ? 3 : 7) + _rnd.NextDouble() * 6 + _windPx * (depth == 0 ? 0.03 : 0.07),
                Phase = _rnd.NextDouble() * Math.PI * 2, Depth = depth,
            });
        }
    }

    Cloud NewCloud(int layer, double x)
    {
        double scale = (layer switch { 0 => 0.55, 1 => 0.8, _ => 1.15 }) * (0.75 + _rnd.NextDouble() * 0.6) * Math.Clamp(_w / 1200, 0.6, 1.6);
        double baseW = 260 * scale;
        var puffs = new List<Puff>();
        // A flat-ish base of overlapping puffs and a few bigger ones heaped on top (cumulus).
        int baseN = 4 + _rnd.Next(3);
        for (int i = 0; i < baseN; i++)
            puffs.Add(new Puff { Dx = (i / (double)(baseN - 1) - 0.5) * baseW, Dy = _rnd.NextDouble() * 8 * scale, R = (42 + _rnd.NextDouble() * 26) * scale });
        int topN = 2 + _rnd.Next(3);
        for (int i = 0; i < topN; i++)
            puffs.Add(new Puff { Dx = (_rnd.NextDouble() - 0.5) * baseW * 0.7, Dy = -(30 + _rnd.NextDouble() * 40) * scale, R = (50 + _rnd.NextDouble() * 34) * scale, Top = true });
        double yBand = layer switch { 0 => 0.04, 1 => 0.1, _ => 0.17 };
        double speed = (layer + 1) * 3.5 + _windPx * (0.06 + 0.05 * layer);
        // Bounds of what DrawClouds draws: shaded bases (R·1.35 × R·1.05, a quarter R lower) and lit puffs (R·1.2 × R·1.1).
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        foreach (var p in puffs)
        {
            x0 = Math.Min(x0, p.Dx - p.R * 1.35); x1 = Math.Max(x1, p.Dx + p.R * 1.35);
            y0 = Math.Min(y0, p.Dy - p.R * 0.1 - p.R * 1.1); y1 = Math.Max(y1, p.Dy + p.R * 0.25 + p.R * 1.05);
        }
        return new Cloud
        {
            X = x, Y = _h * (yBand + _rnd.NextDouble() * (_s.Weather.Cloud > 0.8 ? 0.42 : 0.28)), Scale = scale, Layer = layer, Speed = speed,
            Puffs = puffs.ToArray(), Width = baseW + 200 * scale, Id = NextGroupId(),
            Cx = (x0 + x1) / 2, Cy = (y0 + y1) / 2, Hx = (x1 - x0) / 2 + 2, Hy = (y1 - y0) / 2 + 2,
        };
    }

    Particle NewDrop(bool anywhere)
    {
        var kind = _s.Weather.Precip;
        double inten = _s.Weather.Intensity;
        // Depth: most drops are far and faint, a few near ones are long and bright.
        double z = 0.08 + 0.92 * Math.Pow(_rnd.NextDouble(), 1.35);
        double speed = kind switch
        {
            PrecipKind.Drizzle => 300 + 220 * z,
            PrecipKind.Hail => 700 + 420 * z,
            PrecipKind.Sleet => 560 + 300 * z,
            _ => (700 + 900 * z) * (0.9 + 0.2 * inten),
        };
        double vx = _windPx * z * (kind == PrecipKind.Drizzle ? 0.6 : 1);
        double y = anywhere ? _rnd.NextDouble() * _h : -60 - _rnd.NextDouble() * 120;
        // Start far enough upwind that slanted rain still covers the whole width (gusts included).
        double slant = vx * (1 + _gustiness * 1.3) / speed * _h;
        double x = _rnd.NextDouble() * (_w + Math.Abs(slant)) - (slant > 0 ? slant : 0);
        double size = kind switch
        {
            PrecipKind.Drizzle => 4 + 9 * z,
            PrecipKind.Hail => 1.5 + 2.6 * z,
            PrecipKind.Sleet => 1.6 + 1.8 * z,
            _ => (10 + 46 * Math.Pow(z, 1.5)) * (0.8 + 0.4 * inten),
        };
        return new Particle { X = x, Y = y, Z = z, Vx = vx, Vy = speed, Size = size, Phase = _rnd.NextDouble() };
    }

    Particle NewFlake(bool anywhere)
    {
        double z = 0.1 + 0.9 * Math.Pow(_rnd.NextDouble(), 1.2);
        // The nearest few are out of focus (big soft discs that fall faster past the "lens").
        bool bokeh = z > 0.93;
        double y = anywhere ? _rnd.NextDouble() * _h : -30 - _rnd.NextDouble() * 60;
        return new Particle
        {
            X = _rnd.NextDouble() * (_w + 240) - 120, Y = y, Z = z, Vy = bokeh ? 120 + _rnd.NextDouble() * 60 : 20 + 72 * z, Vx = _windPx * 0.35 * z,
            Size = bokeh ? 10 + _rnd.NextDouble() * 14 : 1.0 + 4.6 * z * z, Phase = _rnd.NextDouble() * Math.PI * 2,
        };
    }

    /// <summary>Moves the scene on by <paramref name="dt"/> seconds (capped at 0.1 s, so a hiccup doesn't teleport the rain).</summary>
    public void Step(double dt)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        _t += dt;
        var w = _s.Weather;
        double gust = Gust;

        foreach (var c in _clouds)
        {
            c.X += c.Speed * (1 + (gust - 1) * 0.25) * dt;
            if (c.Speed >= 0 && c.X + c.Cx - c.Hx > _w + 40) Respawn(c, -c.Hx - c.Cx - 20);
            else if (c.Speed < 0 && c.X + c.Cx + c.Hx < -40) Respawn(c, _w + c.Hx - c.Cx + 20);
        }
        for (int i = 0; i < _fog.Count; i++)
        {
            var b = _fog[i];
            b.X += b.Speed * dt;
            if (b.X - b.W / 2 > _w) b.X = -b.W / 2;
            if (b.X + b.W / 2 < 0) b.X = _w + b.W / 2;
            _fog[i] = b;
        }
        bool splashes = w.Precip is PrecipKind.Rain or PrecipKind.Hail or PrecipKind.Sleet or PrecipKind.Drizzle;
        for (int i = 0; i < _drops.Count; i++)
        {
            var p = _drops[i];
            double y0 = p.Y;
            p.X += p.Vx * gust * dt;
            p.Y += p.Vy * dt;
            // Near drops land on the cards' top edges.
            if (splashes && p.Z > 0.6 && _ledges.Count > 0)
            {
                bool landed = false;
                foreach (var l in _ledges)
                {
                    if (y0 < l.Y && p.Y >= l.Y && p.X >= l.X0 && p.X <= l.X1)
                    {
                        // About half: the rest fall past in front, like rain seen beside the card.
                        if (p.Phase < 0.55)
                        {
                            AddSplash(p.X, l.Y, p.Z, ledge: true);
                            landed = true;
                        }
                        break;
                    }
                }
                if (landed) { _drops[i] = NewDrop(false); continue; }
            }
            if (p.Y > _h + 20)
            {
                // Splashes on the "ground" (the bottom band of the view), more for near drops.
                if (splashes && _rnd.NextDouble() < (w.Precip == PrecipKind.Drizzle ? 0.15 : 0.55) * p.Z)
                    AddSplash(p.X - p.Vx * 0.02, _h - Math.Pow(_rnd.NextDouble(), 1.5) * _h * 0.08 - 3, p.Z, ledge: false);
                p = NewDrop(false);
            }
            _drops[i] = p;
        }
        for (int i = _splashes.Count - 1; i >= 0; i--)
        {
            var s = _splashes[i];
            s.Age += dt;
            if (s.Age > s.Life) _splashes.RemoveAt(i); else _splashes[i] = s;
        }
        for (int i = 0; i < _flakes.Count; i++)
        {
            var p = _flakes[i];
            p.Phase += dt * (0.7 + p.Z);
            p.X += (p.Vx * gust + Math.Sin(p.Phase) * (6 + 16 * p.Z)) * dt;
            p.Y += (p.Vy + Math.Cos(p.Phase * 0.7) * 6 * p.Z) * dt;
            if (p.Y > _h + 30 || p.X < -140 || p.X > _w + 140) p = NewFlake(false);
            _flakes[i] = p;
        }

        // Wind gusts: faint wisps racing across while a gust blows.
        for (int i = _wisps.Count - 1; i >= 0; i--)
        {
            var g = _wisps[i];
            g.Age += dt;
            g.X += g.Speed * dt;
            if (g.Age > g.Life) _wisps.RemoveAt(i); else _wisps[i] = g;
        }
        if (_gustiness > 0.15 && gust > 1.2 && _wisps.Count < MaxWisps && _rnd.NextDouble() < dt * 3 * _gustiness)
        {
            double dir = _windPx >= 0 ? 1 : -1;
            double len = 120 + _rnd.NextDouble() * 220;
            _wisps.Add(new Wisp
            {
                X = dir > 0 ? -len + _rnd.NextDouble() * _w * 0.5 : _w + len - _rnd.NextDouble() * _w * 0.5, Y = _h * (0.15 + _rnd.NextDouble() * 0.8),
                Len = len, Life = 1.1 + _rnd.NextDouble() * 0.9, Speed = dir * (380 + 420 * _gustiness) * (0.8 + _rnd.NextDouble() * 0.4),
            });
        }

        // A shooting star now and then on a clear night.
        if (MeteorsAllowed)
        {
            if (_meteorAge >= 0)
            {
                _meteorAge += dt;
                _mx += _mvx * dt; _my += _mvy * dt;
                if (_meteorAge > 0.9) { _meteorAge = -1; _nextMeteor = _t + 7 + _rnd.NextDouble() * 14; }
            }
            else if (_t >= _nextMeteor)
            {
                _meteorAge = 0;
                bool left = _rnd.NextDouble() < 0.5;
                _mx = _w * (left ? 0.15 + _rnd.NextDouble() * 0.45 : 0.4 + _rnd.NextDouble() * 0.45);
                _my = _h * (0.04 + _rnd.NextDouble() * 0.22);
                double ang = (18 + _rnd.NextDouble() * 22) * Math.PI / 180, sp = 700 + _rnd.NextDouble() * 500;
                _mvx = (left ? 1 : -1) * Math.Cos(ang) * sp;
                _mvy = Math.Sin(ang) * sp;
            }
        }

        // Lightning: a strike every few seconds (a forked bolt, or a flash inside the clouds) with a double flicker.
        if (w.Thunder)
        {
            if (_strikeAge >= 0)
            {
                _strikeAge += dt;
                if (_strikeAge > 0.6) { _strikeAge = -1; _nextStrike = _t + 2.5 + _rnd.NextDouble() * 7; }
            }
            else if (_t >= _nextStrike)
            {
                _strikeAge = 0;
                // The first strike is always a bolt; after that about a third flash inside the clouds.
                _strikeBolt = _strikes++ == 0 || _rnd.NextDouble() > 0.35;
                _strikeX = _w * (0.12 + _rnd.NextDouble() * 0.76);
                if (_strikeBolt) MakeBolt(_strikeX);
            }
        }
    }

    void Respawn(Cloud c, double x)
    {
        var n = NewCloud(c.Layer, x);
        c.X = n.X; c.Y = n.Y; c.Puffs = n.Puffs; c.Width = n.Width; c.Scale = n.Scale; c.Id = n.Id;
        c.Cx = n.Cx; c.Cy = n.Cy; c.Hx = n.Hx; c.Hy = n.Hy;
    }

    void AddSplash(double x, double y, double z, bool ledge)
    {
        if (_splashes.Count >= MaxSplashes) return;
        var kind = _s.Weather.Precip;
        double size = kind == PrecipKind.Drizzle ? 0.45 : kind == PrecipKind.Hail ? 0.8 : 0.6 + 0.6 * z * (0.7 + 0.5 * _s.Weather.Intensity);
        _splashes.Add(new Splash { X = x, Y = y, Age = 0, Size = size, Life = 0.3 + 0.15 * z, Tilt = (_rnd.NextDouble() - 0.5) * 0.6 + _windPx / 600, Ledge = ledge });
    }

    bool MeteorsAllowed => Night && _s.Weather.Cloud < 0.35 && _s.Weather.Precip == PrecipKind.None && _s.Weather.Fog < 0.3;

    void MakeBolt(double x)
    {
        _bolt.Clear();
        _branches.Clear();
        double y = _h * 0.08;
        double end = _h * (0.6 + _rnd.NextDouble() * 0.35);
        _bolt.Add((x, y));
        while (y < end)
        {
            y += 14 + _rnd.NextDouble() * 26;
            x += (_rnd.NextDouble() - 0.5) * 46;
            _bolt.Add((x, y));
            // Forks: short crooked branches off the main channel.
            if (_bolt.Count > 3 && _branches.Count < 4 && _rnd.NextDouble() < 0.22)
            {
                var br = new List<(double X, double Y)> { (x, y) };
                double bx = x, by = y, dir = _rnd.NextDouble() < 0.5 ? -1 : 1;
                int n = 3 + _rnd.Next(5);
                for (int i = 0; i < n; i++)
                {
                    by += 10 + _rnd.NextDouble() * 20;
                    bx += dir * (8 + _rnd.NextDouble() * 22);
                    br.Add((bx, by));
                }
                _branches.Add(br);
            }
        }
    }

    /// <summary>The lightning flash's brightness at a strike's age (a quick double flicker).</summary>
    public static double FlashAt(double age) => age < 0 ? 0
        : age < 0.06 ? 0.55 : age < 0.12 ? 0.1 : age < 0.2 ? 0.4 : age < 0.6 ? 0.4 * (1 - (age - 0.2) / 0.4) : 0;

    /// <summary>Parallax offset for a layer of this depth (0 far … 1 near).</summary>
    double Shift(double depth) => -Math.Clamp(Parallax, 0, _h * 2) * (0.03 + 0.3 * depth);

    /// <summary>Lists this moment's shapes into <paramref name="f"/> (cleared first).</summary>
    public void Draw(SkyFrame f)
    {
        f.Shapes.Clear();
        f.Bolt.Clear();
        f.Branches.Clear();
        var w = _s.Weather;
        (f.Top, f.Mid, f.Bottom) = SkyPalette.Gradient(_s);
        f.Scrim = SkyPalette.ScrimAlpha(_s);
        f.ScrimHeight = Math.Min(_h, Math.Max(420, _h * 0.55));
        bool night = Night;
        double minSide = Math.Min(_w, _h);
        double gust = Gust;
        double far = Shift(0);

        // The backdrop: the gradient with the glow of the Sun or the Moon and an overcast deck. None of it moves except
        // with the page's scrolling, so a renderer can keep it as one picture.
        double through = Math.Clamp(1 - Math.Pow(w.Cloud, 1.3) * 1.05 - w.Fog * 0.5, 0, 1);
        double sx = _w * 0.8, sy = _h * (0.6 - 0.5 * Math.Clamp(_s.SunHeight, 0, 1)) + far;
        bool sun = !night && _s.SunHeight > -0.05 && through > 0.05;
        bool low = _s.Part is DayPart.Dawn or DayPart.Dusk;
        uint warm = low ? 0xFFB070U : 0xFFF2C4U;
        bool moon = night && double.IsFinite(_s.MoonIllumination) && through > 0.1;
        double mx = _w * 0.82, my = _h * 0.15 + far;
        var bkey = ((long)Math.Round(Parallax), (long)Math.Round(_w), (long)Math.Round(_h));
        if (bkey != _backdropKey) { _backdropKey = bkey; _backdropId = NextGroupId(); }
        f.Shapes.Add(new Shape { Kind = ShapeKind.GroupStart, X = _w / 2, Y = _h / 2, R1 = _w / 2, R2 = _h / 2, X2 = _backdropId, Y2 = 1, Argb = 0xFFFFFFFF });
        if (sun)
        {
            // High in the sky at noon, near the horizon at sunrise and sunset.
            Add(f, ShapeKind.Blob, sx, sy, 0, 0, minSide * 0.85, minSide * 0.85, Argb(0.42 * through, warm));
            Add(f, ShapeKind.Blob, sx, sy, 0, 0, minSide * 0.22, minSide * 0.22, Argb(0.6 * through, low ? 0xFFD9A8U : 0xFFF8E6U));
        }
        if (moon)
        {
            double k = Math.Clamp(_s.MoonIllumination, 0, 1);
            Add(f, ShapeKind.Blob, mx, my, 0, 0, minSide * 0.32, minSide * 0.32, Argb((0.05 + 0.15 * k) * through, 0xC9D6F0));
            Add(f, ShapeKind.Blob, mx, my, 0, 0, 76, 76, Argb((0.1 + 0.25 * k) * through, 0xDCE5F7));
        }
        DrawDeck(f);
        f.Shapes.Add(new Shape { Kind = ShapeKind.GroupEnd });

        // Stars, twinkling.
        foreach (var s in _stars)
        {
            double tw = 0.55 + 0.45 * Math.Sin(_t * s.Vx + s.Phase) * Math.Sin(_t * s.Vx * 0.37 + s.Phase * 2);
            double a = Math.Clamp((0.45 + 0.55 * s.Z) * (0.55 + 0.45 * tw) * (1 - w.Cloud * 0.7), 0, 1);
            double y = s.Y + far;
            Add(f, ShapeKind.Disc, s.X, y, 0, 0, s.Size * 0.75, 0, Argb(a, s.Tint));
            if (s.Size > 1.2) Add(f, ShapeKind.Blob, s.X, y, 0, 0, s.Size * 4, s.Size * 4, Argb(a * 0.32, 0xCFDCFF));
        }

        // A shooting star: a bright head with a fading tail.
        if (_meteorAge >= 0)
        {
            double fade = _meteorAge < 0.15 ? _meteorAge / 0.15 : 1 - Math.Clamp((_meteorAge - 0.55) / 0.35, 0, 1);
            double len = Math.Min(190, 50 + _meteorAge * 420);
            double sp = Math.Sqrt(_mvx * _mvx + _mvy * _mvy);
            double tx = _mx - _mvx / sp * len, ty = _my - _mvy / sp * len;
            Add(f, ShapeKind.Streak, tx, ty + far, _mx, _my + far, 2.2, 0, Argb(0.95 * fade, 0xFFFFFF));
            Add(f, ShapeKind.Blob, _mx, _my + far, 0, 0, 10, 10, Argb(0.75 * fade, 0xE8F0FF));
        }

        // The Sun with slowly turning rays, god rays through broken cloud, or the Moon.
        if (sun)
        {
            int rays = 16;
            for (int i = 0; i < rays; i++)
            {
                double ang = i * 360.0 / rays + _t * 2.2 + Math.Sin(_t * 0.3 + i) * 3;
                double len = minSide * (0.5 + 0.3 * ((i * 37) % 7) / 7.0);
                double pulse = 0.85 + 0.15 * Math.Sin(_t * 0.7 + i * 1.7);
                Add(f, ShapeKind.Ray, sx, sy, ang, 0, len, 6 + (i % 3) * 6, Argb((0.045 + 0.02 * (i % 2)) * through * pulse, warm));
            }
            Add(f, ShapeKind.Blob, sx, sy, 0, 0, 56, 56, Argb(0.9 * through, low ? 0xFFE0B0U : 0xFFFBEAU));
            Add(f, ShapeKind.Disc, sx, sy, 0, 0, 28, 0, Argb(0.7 + 0.3 * through, low ? 0xFFE6C2U : 0xFFFEF6U));
        }
        if (moon)
        {
            double k = Math.Clamp(_s.MoonIllumination, 0, 1);
            double limb = (_s.MoonWaxing ^ _s.Southern) ? 270 : 90;
            Add(f, ShapeKind.Moon, mx, my, k, limb, 34, 0, Argb(through, 0xFFFFFF));
        }

        // Clouds, far to near (the far ones paler and more see-through).
        DrawClouds(f, 0);
        DrawClouds(f, 1);

        // God rays: shafts of sunlight slanting down through the gaps in broken cloud.
        if (sun && w.Cloud is > 0.12 and < 0.8 && w.Precip == PrecipKind.None)
        {
            double strength = Math.Sin(Math.PI * Math.Clamp((w.Cloud - 0.12) / 0.68, 0, 1)) * through;
            for (int i = 0; i < 7; i++)
            {
                double ang = 100 + i * 8.5 + Math.Sin(_t * 0.11 + i * 2.1) * 2.5;
                double a = (0.03 + 0.03 * (0.5 + 0.5 * Math.Sin(_t * 0.23 + i * 1.3))) * strength;
                Add(f, ShapeKind.Ray, sx, sy, ang, 0, _h * 1.4, 50 + (i % 3) * 45, Argb(a, warm));
            }
        }

        // Lightning lights the clouds from inside.
        double flash = _strikeAge >= 0 ? FlashAt(_strikeAge) * (_strikeBolt ? 1 : 0.6) : 0;
        if (flash > 0.01)
        {
            double cy = _h * 0.2 + Shift(0.3);
            Add(f, ShapeKind.Blob, _strikeX, cy, 0, 0, _w * 0.5, _h * 0.38, Argb(Math.Min(1, flash * 1.3), 0xDCD8FF));
            Add(f, ShapeKind.Blob, _strikeX, cy, 0, 0, _w * 0.18, _h * 0.16, Argb(Math.Min(1, flash * 1.6), 0xF4F0FF));
        }

        // Fog banks drift low across the view, breathing slowly (far ones behind the rain).
        DrawFog(f, 0, night);

        // Far and middle precipitation behind the near clouds; the near drops and flakes in front.
        DrawSnow(f, false);
        DrawDrops(f, false, night, gust);

        DrawClouds(f, 2);
        if (flash > 0.01)
            Add(f, ShapeKind.Blob, _strikeX, _h * 0.26 + Shift(0.6), 0, 0, _w * 0.35, _h * 0.22, Argb(Math.Min(1, flash * 0.7), 0xE6E2FF));

        if (_strikeAge >= 0 && _strikeBolt && _strikeAge < 0.3)
        {
            double a = Math.Clamp(1 - _strikeAge / 0.3, 0, 1);
            f.Bolt.AddRange(_bolt);
            f.Branches.AddRange(_branches);
            Add(f, ShapeKind.Bolt, 0, 0, 0, 0, 2.6, 0, Argb(a, 0xF4F2FF));
            for (int i = 0; i < _branches.Count; i++) Add(f, ShapeKind.Bolt, 0, 0, 0, 0, 1.3, i + 1, Argb(a * 0.8, 0xF4F2FF));
        }

        DrawDrops(f, true, night, gust);
        DrawSnow(f, true);
        DrawSplashes(f, night);

        foreach (var g in _wisps)
        {
            double fade = Math.Sin(Math.PI * Math.Clamp(g.Age / g.Life, 0, 1));
            double dir = g.Speed >= 0 ? 1 : -1;
            Add(f, ShapeKind.Streak, g.X - dir * g.Len, g.Y, g.X, g.Y + Math.Sin(g.Age * 3) * 4, 1.8, 0, Argb(0.24 * fade, night ? 0xB8C4D8U : 0xF2F6FFU));
        }

        DrawFog(f, 1, night);

        // A lens flare on a clear, sunny sky: faint ghosts along the line from the Sun through the middle.
        if (sun && w.Cloud < 0.5 && w.Fog < 0.3)
        {
            double cx = _w / 2, cyy = _h * 0.45, k = (1 - w.Cloud * 2) * through;
            (double t, double r, uint c, double a)[] ghosts = { (0.45, 16, 0xFFE6A0, 0.1), (0.8, 46, 0xA8D8FF, 0.05), (1.15, 24, 0xFFB8E0, 0.07), (1.55, 70, 0xB8FFD0, 0.035), (1.85, 12, 0xFFF0C0, 0.1) };
            foreach (var (t, r, c, a) in ghosts)
                Add(f, ShapeKind.Blob, sx + (cx - sx) * t, sy + (cyy - sy) * t, 0, 0, r, r, Argb(a * k, c));
        }

        f.Flash = _strikeAge >= 0 ? FlashAt(_strikeAge) * (_strikeBolt ? 1 : 0.55) : 0;
    }

    void DrawFog(SkyFrame f, int depth, bool night)
    {
        if (_fog.Count == 0) return;
        double fog = Math.Max(_s.Weather.Fog, 0.3);
        double off = Shift(depth == 0 ? 0.45 : 0.7);
        uint col = night ? 0x9AA3AEU : 0xE6EAEEU;
        foreach (var b in _fog)
        {
            if (b.Depth != depth) continue;
            double breathe = 0.75 + 0.25 * Math.Sin(_t * 0.21 + b.Phase);
            double y = b.Y + Math.Sin(_t * 0.13 + b.Phase) * _h * 0.012 + off;
            Add(f, ShapeKind.Blob, b.X, y, 0, 0, b.W / 2, b.H / 2, Argb((0.16 + 0.3 * fog) * breathe * (depth == 0 ? 0.8 : 1), col));
        }
        // A ground fog band along the bottom.
        if (depth == 1 && _s.Weather.Fog > 0.3)
            Add(f, ShapeKind.Blob, _w / 2 + Math.Sin(_t * 0.05) * _w * 0.05, _h * 1.02, 0, 0, _w * 0.85, _h * 0.32, Argb(0.25 + 0.3 * _s.Weather.Fog, col));
    }

    void DrawSnow(SkyFrame f, bool near)
    {
        foreach (var p in _flakes)
        {
            if (p.Z > 0.75 != near) continue;
            if (p.Size >= 10)
            {
                // Out of focus: a big faint disc with a soft edge.
                Add(f, ShapeKind.Puff, p.X, p.Y, 0, 0, p.Size, p.Size, Argb(0.22, 0xFFFFFF));
                continue;
            }
            double a = 0.45 + 0.55 * p.Z;
            if (p.Size > 2.2) Add(f, ShapeKind.Puff, p.X, p.Y, 0, 0, p.Size * 1.5, p.Size * 1.5, Argb(a, 0xFFFFFF));
            else Add(f, ShapeKind.Disc, p.X, p.Y, 0, 0, p.Size, 0, Argb(a * 0.9, 0xFFFFFF));
        }
    }

    void DrawDrops(SkyFrame f, bool near, bool night, double gust)
    {
        var w = _s.Weather;
        uint rainRgb = night ? 0xA9BBD6U : 0xDDE8F6U;
        double inten = w.Intensity;
        foreach (var p in _drops)
        {
            if (p.Z > 0.7 != near) continue;
            double vx = p.Vx * gust;
            switch (w.Precip)
            {
                case PrecipKind.Hail:
                    Add(f, ShapeKind.Disc, p.X, p.Y, 0, 0, p.Size, 0, Argb(0.55 + 0.3 * p.Z, 0xF4F8FF));
                    break;
                case PrecipKind.Sleet when p.Size < 2.6:
                    Add(f, ShapeKind.Line, p.X, p.Y, p.X - vx * 0.012, p.Y - p.Vy * 0.012, 1.6, 0, Argb(0.45 + 0.35 * p.Z, 0xEAF2FF));
                    break;
                default:
                {
                    double len = p.Size, sp = Math.Sqrt(vx * vx + p.Vy * p.Vy);
                    double tx = p.X - vx / sp * len, ty = p.Y - p.Vy / sp * len;
                    if (w.Precip == PrecipKind.Drizzle)
                        Add(f, ShapeKind.Line, p.X, p.Y, tx, ty, 0.8, 0, Argb(0.18 + 0.32 * p.Z, rainRgb));
                    else
                    {
                        double a = (0.16 + 0.5 * p.Z) * (0.8 + 0.4 * inten) * (night ? 1.15 : 1);
                        double width = 0.6 + 1.7 * p.Z * p.Z;
                        // Near drops are motion-blurred streaks; far ones thin lines.
                        if (p.Z > 0.7) Add(f, ShapeKind.Streak, tx, ty, p.X, p.Y, width, 0, Argb(a, rainRgb));
                        else Add(f, ShapeKind.Line, p.X, p.Y, tx, ty, width, 0, Argb(a, rainRgb));
                    }
                    break;
                }
            }
        }
        // Heavy rain: a pale spray haze over the ground.
        if (near && w.Precip == PrecipKind.Rain && inten > 0.5)
            Add(f, ShapeKind.Blob, _w / 2, _h, 0, 0, _w * 0.8, _h * 0.12, Argb((inten - 0.5) * 0.5, rainRgb));
    }

    void DrawSplashes(SkyFrame f, bool night)
    {
        uint rgb = night ? 0xB4C4DCU : 0xE6EEF8U;
        foreach (var s in _splashes)
        {
            double t = s.Age / s.Life;
            double r = (3 + 15 * t) * s.Size;
            double a = 0.65 * (1 - t);
            // A flattened ring spreading on the ground (not on a card's edge), and a crown of droplets thrown up and out.
            if (!s.Ledge) Add(f, ShapeKind.Ring, s.X, s.Y, 0, 0, r, r * 0.3, Argb(a * 0.8, rgb));
            else Add(f, ShapeKind.Line, s.X - r * 0.7, s.Y, s.X + r * 0.7, s.Y, 1, 0, Argb(a * 0.5, rgb));
            double up = (s.Ledge ? 9 : 11) * s.Size * Math.Sin(Math.PI * t);
            for (int k = -1; k <= 1; k++)
            {
                double dx = (k + s.Tilt) * r * 0.75;
                double dy = up * (k == 0 ? 1.35 : 1);
                Add(f, ShapeKind.Disc, s.X + dx, s.Y - dy, 0, 0, 0.9 + 0.5 * s.Size * (1 - t), 0, Argb(a, rgb));
            }
        }
    }

    void DrawClouds(SkyFrame f, int layer)
    {
        var w = _s.Weather;
        var (top, bottom) = CloudColors();
        double layerAlpha = layer switch { 0 => 0.42, 1 => 0.6, _ => 0.78 };
        if (w.Cloud > 0.85) layerAlpha = Math.Min(0.95, layerAlpha + 0.15);
        // In fog the clouds above are only a vague shape.
        layerAlpha *= 1 - Math.Clamp(w.Fog, 0, 1) * 0.55;
        double off = Shift(0.12 + 0.18 * layer);
        foreach (var c in _clouds)
        {
            if (c.Layer != layer) continue;
            double cy = c.Y + off;
            // One group per cloud: the shapes inside never change relative to each other, so it can be a sprite.
            f.Shapes.Add(new Shape { Kind = ShapeKind.GroupStart, X = c.X + c.Cx, Y = cy + c.Cy, X2 = c.Id, R1 = c.Hx, R2 = c.Hy, Argb = 0xFFFFFFFF });
            // The shaded base first, then the lit puffs over it, a touch higher.
            foreach (var p in c.Puffs)
                if (!p.Top) Add(f, ShapeKind.Puff, c.X + p.Dx, cy + p.Dy + p.R * 0.25, 0, 0, p.R * 1.35, p.R * 1.05, Argb(layerAlpha * 0.75, bottom));
            foreach (var p in c.Puffs)
                Add(f, ShapeKind.Puff, c.X + p.Dx, cy + p.Dy - p.R * 0.1, 0, 0, p.R * 1.2, p.R * 1.1, Argb(layerAlpha * (p.Top ? 0.85 : 0.7), top));
            f.Shapes.Add(new Shape { Kind = ShapeKind.GroupEnd });
        }
    }

    /// <summary>Lit tops and shaded bases: white by day, warm at dawn/dusk, grey in rain, slate in storms, dim blue-grey at night.</summary>
    (uint Top, uint Bottom) CloudColors()
    {
        var w = _s.Weather;
        if (w.Thunder) return (0x6A7180, 0x2E333D);
        if (Night) return (0x3B4456, 0x1A1F2A);
        if (w.Precip != PrecipKind.None || w.Cloud > 0.85) return (0xC9CFD7, 0x7D8794);
        if (_s.Part is DayPart.Dawn or DayPart.Dusk) return (0xFFD7BE, 0x8C7D9C);
        return (0xFFFFFF, 0xC5CFDB);
    }

    /// <summary>An overcast deck: a soft band across the top so a grey sky isn't just blobs (part of the backdrop).</summary>
    void DrawDeck(SkyFrame f)
    {
        var w = _s.Weather;
        if (w.Cloud <= 0.75) return;
        var (_, bottom) = CloudColors();
        Add(f, ShapeKind.Blob, _w / 2, Shift(0.3), 0, 0, _w * 0.95, _h * 0.55, Argb((w.Cloud - 0.75) * 2.2 * 0.6, bottom));
    }

    static void Add(SkyFrame f, ShapeKind k, double x, double y, double x2, double y2, double r1, double r2, uint argb)
    {
        if ((argb >> 24) == 0) return;
        f.Shapes.Add(new Shape { Kind = k, X = x, Y = y, X2 = x2, Y2 = y2, R1 = r1, R2 = r2, Argb = argb });
    }

    static uint Argb(double a, uint rgb) => ((uint)Math.Clamp((int)Math.Round(a * 255), 0, 255) << 24) | (rgb & 0xFFFFFF);
}

/// <summary>A forecast → the live sky's settings.</summary>
public static class WeatherSky
{
    /// <param name="f">The forecast (its current conditions and today's sunrise/sunset, local time).</param>
    /// <param name="latitude">The place's latitude (the Moon's lit side flips south of the equator).</param>
    /// <param name="utcNow">Now, for the Moon's phase.</param>
    public static SkySpec For(Forecast f, double latitude, DateTime utcNow)
    {
        var vis = WeatherCodes.Visual(f.Code, f.CloudCover, f.PrecipNow);
        var (part, height) = SkyClock.Of(f.LocalNow, f.Today?.Sunrise, f.Today?.Sunset, f.IsDay);
        double moon = double.NaN;
        bool waxing = true;
        if (part == DayPart.Night || height < 0)
        {
            try
            {
                var m = Almanac.MoonInfo.At(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
                // Rounded, so asking again a minute later gives the same sky (and doesn't restart the scene).
                moon = Math.Round(m.Illumination, 2);
                waxing = m.Waxing;
            }
            catch (Exception) { /* no moon then */ }
        }
        return new SkySpec(vis, part, height, f.WindSpeed, f.WindDirection, moon, waxing, latitude < 0);
    }
}
