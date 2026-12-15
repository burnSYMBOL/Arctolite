using SkiaSharp;

namespace IconGen;

/// <summary>
/// The glass icon geometry, ported 1:1 from the app's WPF code (same coordinates in a 256 × 256 box):
/// IconStyler.BuildSquircle, GlassAppIcon.Folder/Play/Picture/Globe and UI/Apps/AppSymbols.
/// <paramref name="b"/> ("bold") widens stroke-built parts for the small icon sizes; 1 = the in-app look.
/// </summary>
static class Symbols
{
    public const float Size = 256;

    /// <summary>IconStyler.BuildSquircle: a superellipse (n = 5) of 180 points filling the square.</summary>
    public static SKPath Squircle(float size = Size, double n = 5)
    {
        var p = new SKPath();
        double a = size / 2;
        const int steps = 180;
        for (int i = 0; i < steps; i++)
        {
            double t = i * 2 * Math.PI / steps;
            double c = Math.Cos(t), s = Math.Sin(t);
            var pt = new SKPoint((float)(a + Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / n) * a), (float)(a + Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / n) * a));
            if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
        }
        p.Close();
        return p;
    }

    // ---- helpers mirroring AppSymbols ----
    public static SKPath P(string d) => SKPath.ParseSvgPathData(d);
    public static SKPath Oval(float cx, float cy, float rx, float ry) { var p = new SKPath(); p.AddOval(new SKRect(cx - rx, cy - ry, cx + rx, cy + ry)); return p; }
    public static SKPath Circle(float cx, float cy, float r) => Oval(cx, cy, r, r);
    public static SKPath R(float x, float y, float w, float h, float r) { var p = new SKPath(); p.AddRoundRect(new SKRect(x, y, x + w, y + h), r, r); return p; }
    public static SKPath L(float x1, float y1, float x2, float y2) { var p = new SKPath(); p.MoveTo(x1, y1); p.LineTo(x2, y2); return p; }
    public static SKPath Group(params SKPath[] parts) { var g = new SKPath(); foreach (var p in parts) g.AddPath(p); return g; }

    /// <summary>GlassAppIcon.Strokes + GetOutlinedPathGeometry: lines drawn with a round pen, turned into one shape.</summary>
    public static SKPath S(SKPath lines, float width)
    {
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, IsAntialias = true };
        var dst = new SKPath();
        paint.GetFillPath(lines, dst, 6f);
        return dst.Simplify() ?? dst;
    }
    public static SKPath Union(params SKPath[] parts)
    {
        var g = parts[0];
        for (int i = 1; i < parts.Length; i++) g = g.Op(parts[i], SKPathOp.Union) ?? g;
        return g;
    }
    public static SKPath Minus(SKPath a, SKPath b) => a.Op(b, SKPathOp.Difference) ?? a;

    public static readonly string[] Apps = ["Launch", "Home", "Files", "Player", "Photos", "Browser", "Music", "Notes", "Reader", "Calendar", "Calculator", "Weather", "Camera", "Clock", "Mail", "News", "Reminders", "Whiteboard", "AI", "Maps", "Messages", "Podcasts", "Memos", "Translate", "Bible", "Almanac", "Edges"];

    public static SKPath For(string app, float b = 1) => app switch
    {
        "Launch" => Launch(),
        "Home" => Home(b),
        "Files" => Folder(),
        "Player" => Play(),
        "Photos" => Picture(),
        "Browser" => Globe(b),
        "Music" => Music(),
        "Notes" => Notes(),
        "Reader" => Reader(),
        "Calendar" => Calendar(),
        "Calculator" => Calculator(b),
        "Weather" => Weather(b),
        "Camera" => Camera(),
        "Clock" => Clock(b),
        "Mail" => Mail(b),
        "News" => News(b),
        "Reminders" => Reminders(b),
        "Whiteboard" => Whiteboard(b),
        "AI" => AI(),
        "Maps" => Maps(b),
        "Messages" => Messages(b),
        "Podcasts" => Podcasts(b),
        "Memos" => Memos(),
        "Translate" => Translate(b),
        "Bible" => Bible(b),
        "Almanac" => Almanac(),
        "Edges" => Edges(b),
        _ => throw new ArgumentException(app),
    };

    /// <summary>
    /// Simpler drawings for 16–32 px, where the full symbol's fine detail (a calendar's 12 days, the sun's rays,
    /// a globe's latitude lines) would blur into mush. Apps not listed use their normal symbol.
    /// </summary>
    public static SKPath SmallFor(string app, float b, int px) => app switch
    {
        "Calendar" => Union(Minus(R(52, 64, 152, 140, 22), R(68, 112, 120, 78, 8)), R(80, 46, 16, 36, 8), R(160, 46, 16, 36, 8),
            px <= 20 ? R(88, 128, 34, 26, 5) : Group(R(84, 126, 36, 24, 5), R(136, 126, 36, 24, 5), R(84, 160, 36, 20, 5))),
        "Weather" => Union(Minus(Circle(152, 100, 46), WeatherHalo()), WeatherCloud()),
        "Browser" => S(Group(Circle(128, 128, 74), Oval(128, 128, 30, 74), L(56, 128, 200, 128)), 13 * b),
        "Reminders" => SmallReminders(b),
        // The divide sign's dots set further from its bar, so it doesn't blur into a plus.
        "Calculator" => Union(S(Group(CalculatorSigns()[0], CalculatorSigns()[1], CalculatorSigns()[2], L(144, 165, 186, 165)), 14 * b), Circle(165, 137, 8 * b), Circle(165, 193, 8 * b)),
        "Whiteboard" => Union(S(P(WhiteboardLoop), 20 * b), WhiteboardPen()),
        "Notes" when px <= 20 => Minus(NotesPage(), Group(R(82, 116, 92, 18, 9), R(82, 152, 64, 18, 9))),
        // The newer apps: one bold shape each, the detail that blurs at taskbar size left out.
        "Maps" => MapsPin(),
        "Messages" => MessagesFront(),
        "Podcasts" => Union(MicHead(), S(Group(P(MicCradle), L(128, 168, 128, 196)), 16 * b), PodcastArcs(14 * b)),
        "Memos" => MemosBars(px <= 20 ? MemosSmallHeights : MemosSmallHeights24, px <= 20 ? 26 : 22),
        "Translate" => TranslateSmall(b),
        "Bible" => Minus(BibleCover(), BibleCross(1.25f)),
        // Edges: no frame at taskbar size, just the edge panel and a big arrow swiping in from it.
        "Edges" => Union(R(176, 40, 44, 176, 22), S(Group(L(146, 128, 60, 128), P("M 104,84 L 60,128 L 104,172")), 26 * b)),
        "Almanac" when px <= 24 => Union(AlmanacMoon(), Star(184, 126, 34, 15)),
        _ => For(app, b),
    };

    static SKPath SmallReminders(float b)
    {
        var g = new SKPath();
        for (int i = 0; i < 2; i++)
        {
            float y = 96 + i * 66;
            g.AddPath(i == 0 ? Minus(Circle(76, y, 24), S(P(FormattableString.Invariant($"M 64,{y} L 73,{y + 9} L 89,{y - 8}")), 8 * b)) : Minus(Circle(76, y, 24), Circle(76, y, 13)));
            g.AddPath(R(114, y - 11, 96 - i * 22, 22, 11));
        }
        return g;
    }

    // ---- the launchers ----

    /// <summary>Arctolite Launch: the 3 × 3 glass dots of assets/make_icon.py (every app in one).</summary>
    public static SKPath Launch()
    {
        var g = new SKPath();
        foreach (var (x, y) in LaunchDots()) g.AddPath(R(x - 18, y - 18, 36, 36, 11));
        return g;
    }
    public static IEnumerable<(float x, float y)> LaunchDots()
    {
        for (int gy = 0; gy < 3; gy++) for (int gx = 0; gx < 3; gx++) yield return (76 + gx * 52, 76 + gy * 52);
    }

    /// <summary>Arctolite Home: a house whose windows are the launcher's dots, 2 × 2.</summary>
    public static SKPath Home(float b = 1) => Minus(HouseBody(b), HomeWindows());
    public static SKPath HouseBody(float b = 1) => Union(S(P("M 50,124 L 128,56 L 206,124"), 20 * b), R(70, 108, 116, 100, 16), R(164, 58, 22, 50, 6));
    public static SKPath HomeWindows() => Group(HomeWindowRects().Select(r => R(r.x, r.y, 30, 30, 8)).ToArray());
    public static IEnumerable<(float x, float y)> HomeWindowRects() => [(94, 126), (132, 126), (94, 164), (132, 164)];

    // ---- GlassAppIcon ----
    public static SKPath Folder() => P("M 62,84 L 108,84 Q 116,84 121,90 L 131,102 L 194,102 Q 208,102 208,116 L 208,176 Q 208,190 194,190 L 62,190 Q 48,190 48,176 L 48,98 Q 48,84 62,84 Z");
    public static SKPath Play() => P("M 104,76 Q 96,72 96,82 L 96,174 Q 96,184 104,180 L 186,134 Q 194,128 186,122 Z");
    public static SKPath PictureSun() => Circle(170, 92, 22);
    public static SKPath PictureHills() => P("M 48,190 L 106,118 L 146,166 L 170,140 L 208,190 Z");
    public static SKPath Picture() => Union(PictureSun(), PictureHills());
    public static SKPath GlobeLines() => Group(Circle(128, 128, 74), Oval(128, 128, 32, 74), L(56, 128, 200, 128), L(72, 92, 184, 92), L(72, 164, 184, 164));
    public static SKPath Globe(float b = 1) => S(GlobeLines(), 11 * b);

    // ---- AppSymbols ----
    public static SKPath Music() => Union(Oval(92, 176, 26, 20), Oval(170, 160, 26, 20), R(106, 72, 12, 106, 4), R(184, 56, 12, 106, 4), P("M 106,72 L 196,54 L 196,82 L 106,100 Z"));

    public static SKPath NotesPage() => Minus(P("M 72,48 L 156,48 L 196,88 L 196,196 Q 196,208 184,208 L 72,208 Q 60,208 60,196 L 60,60 Q 60,48 72,48 Z"), P("M 150,60 L 150,94 L 184,94 Z"));
    public static SKPath NotesLines() => Group(R(82, 112, 92, 12, 6), R(82, 140, 92, 12, 6), R(82, 168, 60, 12, 6));
    public static SKPath Notes() => Minus(NotesPage(), NotesLines());

    public static SKPath ReaderLeft() => P("M 124,82 Q 96,62 52,66 L 52,180 Q 96,176 124,196 Z");
    public static SKPath ReaderRight() => P("M 132,82 Q 160,62 204,66 L 204,180 Q 160,176 132,196 Z");
    public static SKPath Reader() => Union(ReaderLeft(), ReaderRight());

    public static (float x, float y) CalendarDay(int r, int c) => (70 + c * 31, 116 + r * 27);
    public static SKPath Calendar()
    {
        var page = R(52, 64, 152, 140, 22);
        var days = new SKPath();
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 4; c++) { var (x, y) = CalendarDay(r, c); days.AddPath(R(x, y, 20, 17, 5)); }
        return Union(Minus(page, R(64, 108, 128, 84, 10)), days, R(80, 46, 14, 36, 7), R(162, 46, 14, 36, 7));
    }

    /// <summary>The calculator's four signs as separate line sets (plus, minus, times, divide — the dots are very short round-capped strokes).</summary>
    public static SKPath[] CalculatorSigns() =>
    [
        Group(L(70, 92, 112, 92), L(91, 71, 91, 113)),
        L(144, 92, 186, 92),
        Group(L(74, 148, 108, 182), L(108, 148, 74, 182)),
        Group(L(144, 165, 186, 165), L(165, 146, 165.5f, 146), L(165, 184, 165.5f, 184)),
    ];
    public static SKPath Calculator(float b = 1) => S(Group(CalculatorSigns()), 14 * b);

    public static SKPath WeatherSun(float b = 1)
    {
        var rays = new SKPath();
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            rays.AddPath(L((float)(150 + Math.Cos(a) * 52), (float)(96 + Math.Sin(a) * 52), (float)(150 + Math.Cos(a) * 66), (float)(96 + Math.Sin(a) * 66)));
        }
        return Union(Circle(150, 96, 38), S(rays, 11 * b));
    }
    public static SKPath WeatherCloud() => Union(Oval(112, 150, 40, 38), Oval(78, 166, 28, 26), Oval(152, 164, 32, 30), R(50, 150, 134, 42, 21));
    public static SKPath WeatherHalo() => Union(WeatherCloud(), Oval(112, 150, 50, 48), Oval(152, 164, 42, 40), R(42, 142, 150, 58, 29));
    public static SKPath Weather(float b = 1) => Union(Minus(WeatherSun(b), WeatherHalo()), WeatherCloud());

    public static SKPath CameraBody() => Minus(Union(R(44, 86, 168, 116, 24), P("M 96,92 L 108,64 Q 112,58 120,58 L 148,58 Q 156,58 160,64 L 172,92 Z")), Circle(128, 144, 40));
    public static SKPath CameraLens() => Circle(128, 144, 26);
    public static SKPath Camera() => Union(CameraBody(), CameraLens());

    public static SKPath ClockRing() => Union(Minus(Circle(128, 128, 80), Circle(128, 128, 66)), Circle(128, 128, 10));
    public static SKPath Clock(float b = 1) => Union(ClockRing(), S(Group(L(128, 128, 128, 82), L(128, 128, 162, 146)), 13 * b));

    public static SKPath Mail(float b = 1) => Minus(R(44, 70, 168, 120, 20), S(P("M 56,86 L 128,140 L 200,86"), 12 * b));

    public static SKPath NewsDot() => Circle(80, 176, 18);
    public static SKPath NewsArc1(float b = 1) => S(P("M 66,124 A 66,66 0 0 1 132,190"), 20 * b);
    public static SKPath NewsArc2(float b = 1) => S(P("M 66,72 A 118,118 0 0 1 184,190"), 20 * b);
    public static SKPath News(float b = 1) => Union(NewsDot(), NewsArc1(b), NewsArc2(b));

    public static float ReminderY(int i) => 78 + i * 50;
    public static string ReminderTick(float y) => FormattableString.Invariant($"M 68,{y} L 74,{y + 7} L 85,{y - 6}");
    public static SKPath ReminderRing(int i) => Minus(Circle(76, ReminderY(i), 17), Circle(76, ReminderY(i), 10));
    public static SKPath ReminderBar(int i) => R(108, ReminderY(i) - 7, 98 - i * 18, 14, 7);
    public static SKPath Reminders(float b = 1)
    {
        var g = new SKPath();
        for (int i = 0; i < 3; i++)
        {
            float y = ReminderY(i);
            g.AddPath(i == 0 ? Minus(Circle(76, y, 17), S(P(ReminderTick(y)), 6 * b)) : ReminderRing(i));
            g.AddPath(ReminderBar(i));
        }
        return g;
    }

    public const string WhiteboardLoop = "M 48,182 C 74,140 98,186 120,170 C 140,156 118,128 140,124";
    public static SKPath WhiteboardPen() => P("M 150,136 L 196,62 Q 202,52 212,58 L 216,60 Q 226,66 220,76 L 174,150 L 148,162 Z");
    public static SKPath Whiteboard(float b = 1) => Union(S(P(WhiteboardLoop), 12 * b), WhiteboardPen());

    // ---- Arctolite AI: a big four-pointed sparkle and a small one (same as AppSymbols.AI) ----
    public const string AIBig = "M 112,44 C 120,96 136,112 188,120 C 136,128 120,144 112,196 C 104,144 88,128 36,120 C 88,112 104,96 112,44 Z";
    public const string AISmall = "M 184,148 C 188,170 194,176 216,180 C 194,184 188,190 184,212 C 180,190 174,184 152,180 C 174,176 180,170 184,148 Z";
    public static SKPath AI() => Union(P(AIBig), P(AISmall));

    // ---- the newer apps (Maps … Edges); AppSymbols.cs in the app mirrors these shapes ----

    /// <summary>A teardrop map pin: a circle of radius <paramref name="r"/> at (cx, cy) whose sides run to a point at (cx, tipY).</summary>
    public static SKPath Pin(float cx, float cy, float r, float tipY)
    {
        float d = tipY - cy;
        double t = Math.Acos(r / d);                      // angle of the tangent points from straight down
        float tx = (float)(Math.Sin(t) * r), ty = (float)(Math.Cos(t) * r);
        var p = new SKPath();
        p.MoveTo(cx, tipY);
        p.LineTo(cx - tx, cy + ty);
        p.ArcTo(new SKRect(cx - r, cy - r, cx + r, cy + r), 90 + (float)(t * 180 / Math.PI), 360 - 2 * (float)(t * 180 / Math.PI), false);
        p.Close();
        return p;
    }
    /// <summary>A regular five-pointed star (outer radius r, inner radius ri), point up.</summary>
    public static SKPath Star(float cx, float cy, float r, float ri)
    {
        var p = new SKPath();
        for (int i = 0; i < 10; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / 5;
            float rr = i % 2 == 0 ? r : ri;
            var pt = new SKPoint(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
        }
        p.Close();
        return p;
    }

    // Arctolite Maps: a folded paper map (three panels) with a big pin standing on it.
    public const string MapsSheet = "M 36,150 L 92,130 L 164,152 L 220,132 L 220,198 L 164,218 L 92,196 L 36,216 Z";
    public static SKPath MapsPin() => Minus(Pin(128, 82, 50, 184), Circle(128, 82, 19));
    public static SKPath MapsPinHalo() => Pin(128, 82, 62, 202);
    public static SKPath MapsSheetCut(float b = 1) => Minus(P(MapsSheet), S(Group(L(92, 130, 92, 196), L(164, 152, 164, 218)), 8 * b));
    public static SKPath Maps(float b = 1) => Union(Minus(MapsSheetCut(b), MapsPinHalo()), MapsPin());

    // Arctolite Messages: two speech bubbles, the front one (tail bottom-right) overlapping the back one (tail bottom-left).
    public static SKPath MessagesBack() => Union(R(36, 44, 128, 90, 45), P("M 58,118 Q 56,146 38,158 Q 72,156 90,128 Z"));
    public static SKPath MessagesFront() => Union(R(84, 100, 136, 96, 48), P("M 196,180 Q 200,208 218,220 Q 182,218 164,192 Z"));
    public static SKPath MessagesHalo() => Union(R(72, 88, 160, 120, 60), P("M 184,180 Q 190,214 222,232 L 232,212 Q 214,200 212,170 Z"));
    public static SKPath Messages(float b = 1) => Union(Minus(MessagesBack(), MessagesHalo()), MessagesFront());

    // Arctolite Podcasts: a microphone in its cradle, broadcasting (two arcs either side).
    public static SKPath MicHead() => R(104, 44, 48, 92, 24);
    public const string MicCradle = "M 88,112 A 40,40 0 0 0 168,112";
    public static SKPath PodcastArcs(float w) => S(Group(
        P("M 64,62 A 74,74 0 0 0 64,162"), P("M 192,62 A 74,74 0 0 1 192,162")), w);
    public static SKPath PodcastArcsOuter(float w) => S(Group(
        P("M 40,40 A 106,106 0 0 0 40,184"), P("M 216,40 A 106,106 0 0 1 216,184")), w);
    public static SKPath MicStand(float b = 1) => S(Group(P(MicCradle), L(128, 152, 128, 196), L(104, 200, 152, 200)), 12 * b);
    public static SKPath Podcasts(float b = 1) => Union(MicHead(), MicStand(b), PodcastArcs(12 * b), PodcastArcsOuter(12 * b));

    // Arctolite Voice Memos: a recording's waveform, round-ended bars.
    public static readonly float[] MemosHeights = [36, 76, 128, 92, 156, 108, 64, 120, 44];
    public static readonly float[] MemosSmallHeights = [60, 140, 100, 156, 70];
    public static readonly float[] MemosSmallHeights24 = [50, 116, 156, 96, 132, 60];
    public static SKPath MemosBar(float[] heights, float w, int i)
    {
        float gap = w * 0.62f, step = w + gap;
        float x = 128 - (heights.Length * step - gap) / 2 + i * step;
        return R(x, 128 - heights[i] / 2, w, heights[i], w / 2);
    }
    public static SKPath MemosBars(float[] heights, float w) => Group(Enumerable.Range(0, heights.Length).Select(i => MemosBar(heights, w, i)).ToArray());
    public const float MemosW = 16;
    public static SKPath Memos() => MemosBars(MemosHeights, MemosW);

    // Arctolite Translate: two cards, 文 behind and A in front.
    public static SKPath TranslateBackCard() => R(36, 36, 124, 124, 28);
    public static SKPath TranslateFrontCard() => R(112, 108, 108, 108, 26);
    public static SKPath TranslateWen(float b = 1) => S(Group(L(78, 54, 78, 62), L(52, 70, 104, 70), P("M 92,74 Q 84,104 54,118"), P("M 64,74 Q 72,104 102,118")), 10 * b);
    public static SKPath TranslateA(float b = 1) => S(Group(P("M 140,194 L 166,128 L 192,194"), L(150, 172, 182, 172)), 11 * b);
    public static SKPath Translate(float b = 1) => Union(
        Minus(Minus(TranslateBackCard(), R(100, 96, 132, 132, 36)), TranslateWen(b)),
        Minus(TranslateFrontCard(), TranslateA(b)));
    static SKPath TranslateSmall(float b) => Union(
        Minus(TranslateBackCard(), R(96, 92, 140, 140, 38)),
        Minus(TranslateFrontCard(), S(Group(P("M 142,196 L 166,132 L 190,196"), L(152, 174, 180, 174)), 14 * b)));

    // Arctolite Bible: a closed book with a cross on its cover and its page edges showing at the foot, a ribbon marker.
    public static SKPath BibleCover() => Union(
        Minus(R(56, 40, 144, 176, 18), R(78, 182, 140, 16, 8)),
        R(70, 190, 130, 10, 5));
    public static SKPath BibleCross(float k = 1) => Group(R(128 - 9 * k, 70, 18 * k, 92, 9 * k), R(128 - 34, 96 - 9 * k, 68, 18 * k, 9 * k));
    public static SKPath BibleRibbon() => P("M 166,196 L 166,226 L 176,216 L 186,226 L 186,196 Z");
    public static SKPath Bible(float b = 1) => Union(Minus(BibleCover(), BibleCross()), BibleRibbon());

    // Arctolite Almanac: a crescent moon with a star in its arms and a small one beside it.
    public static SKPath AlmanacMoon() => Minus(Circle(116, 132, 82), Circle(156, 100, 70));
    public static SKPath AlmanacStar() => Star(180, 128, 31, 13);
    public static SKPath AlmanacStarSmall() => Star(208, 70, 14, 6);
    public static SKPath Almanac() => Union(AlmanacMoon(), AlmanacStar(), AlmanacStarSmall());

    // Arctolite Edges: a screen whose right-edge panel is swiped in (the panel inside the frame, an arrow leading in from it).
    public static SKPath EdgesScreen(float b = 1) => Minus(R(32, 52, 192, 152, 26), R(32 + 13 * b, 52 + 13 * b, 192 - 26 * b, 152 - 26 * b, Math.Max(4, 26 - 13 * b)));
    public static SKPath EdgesPanel(float b = 1) => R(166, 74, 36, 108, 10);
    public static SKPath EdgesArrow(float b = 1) => S(Group(L(144, 128, 70, 128), P("M 98,100 L 70,128 L 98,156")), 15 * b);
    public static SKPath Edges(float b = 1) => Union(EdgesScreen(b), EdgesPanel(b), EdgesArrow(b));
}
