using System.Globalization;
using System.Security;
using System.Text;
using SkiaSharp;
using static IconGen.Symbols;

namespace IconGen;

/// <summary>
/// Animated GitHub banners (SMIL + CSS keyframes, no scripts or fonts). The icon itself is the exe icon's own
/// drawing, embedded as a WebP picture; each app's symbol is drawn over it as SVG paths from the same Skia geometry,
/// so it can move (a page slides out of the folder, the globe spins …).
/// </summary>
static class Svg
{
    public record App(string Id, string Tagline, string C1, string C2, string C3, string Accent, string? Name = null)
    {
        public string Title => Name ?? "Arctolite " + Id;
    }

    public static readonly App[] Apps =
    [
        new("Launch", "Every Arctolite app in one touch-first, liquid-glass launcher.", "#1b1f3b", "#3b2a6b", "#0f4c6e", "#8ab4ff"),
        new("Home", "The Arctolite launcher on its own: a calm, touch-first home screen.", "#1d2b3a", "#2d4a5e", "#3a2f55", "#ffd27a"),
        new("Files", "A touch file manager with big targets and quick previews.", "#14324a", "#1f5f8b", "#2b2f6b", "#6ec6ff"),
        new("Player", "Plays your videos and music, made for fingers.", "#2a0f2f", "#6b1d4a", "#1d1b4b", "#ff6fa8"),
        new("Photos", "A photo library and viewer you browse like a tablet.", "#3b1d2b", "#7a3b2e", "#2b4a6b", "#ffb36b"),
        new("Browser", "A fast, touch-friendly web browser in frosted glass.", "#0f2f3b", "#13606b", "#1b2b5b", "#5ee0d0"),
        new("Music", "Your music library, albums and queue, built for touch.", "#2b0f3b", "#5b1d6b", "#6b1d3b", "#ff7ad9"),
        new("Notes", "A fast, Sublime Text-style editor for notes and code.", "#2b2a14", "#5b4a1d", "#1d2b3b", "#ffd36b"),
        new("Reader", "Read PDFs and ePubs with smooth, page-turning touch.", "#3b2614", "#6b3f1d", "#2b1d3b", "#ffb070"),
        new("Calendar", "Your days, weeks and months at a glance.", "#3b1414", "#6b1d2b", "#1d1d3b", "#ff6b6b"),
        new("Calculator", "A clean, big-button calculator for touch.", "#1d1d24", "#3b3b4a", "#24324a", "#ff9f43"),
        new("Weather", "Conditions and forecasts for the places you care about.", "#0f3b6b", "#1d6bb0", "#3b2a6b", "#ffd54a"),
        new("Camera", "Photos and video from your camera, one tap away.", "#141c24", "#2b3b4a", "#3b1d2b", "#ff5a5a"),
        new("Clock", "The time, alarms and timers, glanceable from across the room.", "#101828", "#1d2b4a", "#3b2a14", "#ffb347"),
        new("Mail", "Your inbox in a calm, touch-first mail app.", "#0f2b5b", "#1d5bb0", "#1d3b6b", "#7ab8ff"),
        new("News", "An Inoreader-style feed reader for all your sources.", "#3b200f", "#6b3a14", "#2b1d3b", "#ff8a3d"),
        new("Reminders", "Lists and reminders that keep you on track.", "#0f3b2b", "#1d6b4a", "#1d2b4a", "#5be08a"),
        new("Whiteboard", "A canvas for sketching with pen and finger.", "#1d2b3b", "#2b5b6b", "#4a2b5b", "#7ae0ff"),
        new("AI", "A private AI on your PC, with web search and citations.", "#1a1440", "#3b1d6b", "#0f3b5b", "#b08aff"),
        new("Maps", "Maps, places and directions, panned and pinched by touch.", "#0f2f3b", "#14604f", "#1b2b5b", "#4cf2a0"),
        new("Messages", "Your conversations in one calm, touch-first inbox.", "#0f2b4a", "#13607b", "#1d3b2b", "#5cf07a"),
        new("Podcasts", "Find, follow and play podcasts, made for fingers.", "#2a0f3b", "#5b1d6b", "#3b1d5b", "#e85cff"),
        new("Memos", "Record, trim and play back voice memos in a tap.", "#3b1420", "#6b1d2b", "#2b1d4a", "#ff6b6b", "Arctolite Voice Memos"),
        new("Translate", "Translate text and speech between languages.", "#141a4a", "#2b3b8b", "#1d2b5b", "#6f8cff"),
        new("Bible", "Read, search and bookmark the Bible, verse by verse.", "#101a3b", "#1d2b6b", "#3b2a14", "#ffc24d"),
        new("Almanac", "Moon phases, sunrise, sunset and the sky tonight.", "#141038", "#2b1d6b", "#1d1d3b", "#c4c0ff"),
        new("Edges", "Swipe in from the screen's edge for your panels and shortcuts.", "#0f2f3b", "#136b7b", "#1d2b5b", "#3ef8f0"),
    ];

    const string Font = "-apple-system,BlinkMacSystemFont,'Segoe UI',Inter,Roboto,Helvetica,Arial,sans-serif";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string N(double v, int dec)
    {
        var s = Math.Round(v, dec).ToString("0.###", Inv);
        return s == "-0" ? "0" : s;
    }

    /// <summary>SVG path data for a Skia path (conics become quads), rounded to <paramref name="dec"/> decimals.</summary>
    public static string D(SKPath path, int dec = 1)
    {
        var sb = new StringBuilder();
        using var it = path.CreateRawIterator();
        var pts = new SKPoint[4];
        SKPathVerb v;
        string P(SKPoint p) => N(p.X, dec) + "," + N(p.Y, dec);
        while ((v = it.Next(pts)) != SKPathVerb.Done)
        {
            switch (v)
            {
                case SKPathVerb.Move: sb.Append('M').Append(P(pts[0])); break;
                case SKPathVerb.Line: sb.Append('L').Append(P(pts[1])); break;
                case SKPathVerb.Quad: sb.Append('Q').Append(P(pts[1])).Append(' ').Append(P(pts[2])); break;
                case SKPathVerb.Conic:
                    var q = SKPath.ConvertConicToQuads(pts[0], pts[1], pts[2], it.ConicWeight(), 1);
                    for (int i = 1; i + 1 < q.Length; i += 2) sb.Append('Q').Append(P(q[i])).Append(' ').Append(P(q[i + 1]));
                    break;
                case SKPathVerb.Cubic: sb.Append('C').Append(P(pts[1])).Append(' ').Append(P(pts[2])).Append(' ').Append(P(pts[3])); break;
                case SKPathVerb.Close: sb.Append('Z'); break;
            }
        }
        return sb.ToString();
    }

    static string Esc(string s) => SecurityElement.Escape(s)!;
    static string Rule(SKPath p) => p.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? " fill-rule=\"evenodd\"" : "";
    static string Sym(SKPath p, string cls = "s", string extra = "") => $"<path class=\"{cls}\" d=\"{D(p)}\"{Rule(p)}{extra}/>";

    /// <summary>Flat white round-capped lines.</summary>
    static string Lines(string d, double width, string extra = "") =>
        $"<path d=\"{d}\" fill=\"none\" stroke=\"#fff\" stroke-width=\"{N(width, 1)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"{extra}/>";

    const string Spline = "calcMode=\"spline\" keySplines=\".45 0 .55 1;.45 0 .55 1\"";

    static string BaseStyle(string extra) =>
        "<style>" +
        ".s{fill:#fff}" +
        $".t{{font-family:{Font}}}" +
        ".fb{transform-box:fill-box;transform-origin:center}" +
        extra +
        "@media (prefers-reduced-motion:reduce){*{animation:none!important}}" +
        "</style>";

    /// <summary>The icon's outline and clip, the shine gradient, the shadow and the symbol's drop shadow.</summary>
    static string GlassDefs(int dec) =>
        $"<path id=\"sq\" d=\"{D(Render.Shape(10, 236), dec)}\"/>" +
        "<filter id=\"ds\" x=\"-20%\" y=\"-20%\" width=\"140%\" height=\"140%\"><feDropShadow dx=\"0\" dy=\"4\" stdDeviation=\"4\" flood-color=\"#0a1a4a\" flood-opacity=\".5\"/></filter>" +
        "<clipPath id=\"cl\"><use href=\"#sq\"/></clipPath>" +
        "<linearGradient id=\"gl\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".47\"/><stop offset=\"1\" stop-color=\"#fff\" stop-opacity=\".25\"/></linearGradient>" +
        "<linearGradient id=\"sh\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".25\"/><stop offset=\"1\" stop-color=\"#fff\" stop-opacity=\"0\"/></linearGradient>" +
        "<linearGradient id=\"shine\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\"0\"/><stop offset=\".5\" stop-color=\"#fff\" stop-opacity=\".55\"/><stop offset=\"1\" stop-color=\"#fff\" stop-opacity=\"0\"/></linearGradient>" +
        "<radialGradient id=\"shd\"><stop offset=\"0\" stop-color=\"#000\" stop-opacity=\".45\"/><stop offset=\"1\" stop-color=\"#000\" stop-opacity=\"0\"/></radialGradient>";

    /// <summary>The exe icon's own drawing (as WebP), filling the 256 box; <paramref name="px"/> is its pixel size.</summary>
    static string Picture(string app, int px, bool bare = false)
    {
        using var img = bare ? Render.Bare(app, px) : Render.Icon(app, px);
        return $"<image width=\"256\" height=\"256\" href=\"data:image/webp;base64,{Convert.ToBase64String(Render.Webp(img, 88))}\"/>";
    }

    static string Matrix(SKMatrix m) => $"matrix({N(m.ScaleX, 4)} {N(m.SkewY, 4)} {N(m.SkewX, 4)} {N(m.ScaleY, 4)} {N(m.TransX, 2)} {N(m.TransY, 2)})";

    static string Background(string c1, string c2, string c3, string accent, int w, int h) =>
        "<linearGradient id=\"bg\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\">" +
        $"<stop offset=\"0\" stop-color=\"{c1}\"><animate attributeName=\"stop-color\" values=\"{c1};{c3};{c2};{c1}\" dur=\"20s\" repeatCount=\"indefinite\"/></stop>" +
        $"<stop offset=\".55\" stop-color=\"{c2}\"><animate attributeName=\"stop-color\" values=\"{c2};{c1};{c3};{c2}\" dur=\"20s\" repeatCount=\"indefinite\"/></stop>" +
        $"<stop offset=\"1\" stop-color=\"{c3}\"><animate attributeName=\"stop-color\" values=\"{c3};{c2};{c1};{c3}\" dur=\"20s\" repeatCount=\"indefinite\"/></stop></linearGradient>" +
        $"<radialGradient id=\"ga\"><stop offset=\"0\" stop-color=\"{accent}\" stop-opacity=\".5\"/><stop offset=\"1\" stop-color=\"{accent}\" stop-opacity=\"0\"/></radialGradient>" +
        "<radialGradient id=\"gw\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".16\"/><stop offset=\"1\" stop-color=\"#fff\" stop-opacity=\"0\"/></radialGradient>" +
        "<pattern id=\"dots\" width=\"26\" height=\"26\" patternUnits=\"userSpaceOnUse\"><circle cx=\"2\" cy=\"2\" r=\"1.3\" fill=\"#fff\" fill-opacity=\".07\"/></pattern>" +
        $"<clipPath id=\"frame\"><rect width=\"{w}\" height=\"{h}\" rx=\"28\"/></clipPath>";

    static string BackgroundLayers(int w, int h) =>
        $"<rect width=\"{w}\" height=\"{h}\" fill=\"url(#bg)\"/>" +
        $"<rect width=\"{w}\" height=\"{h}\" fill=\"url(#dots)\"/>" +
        $"<circle cx=\"{w - 220}\" cy=\"70\" r=\"300\" fill=\"url(#ga)\"><animateTransform attributeName=\"transform\" type=\"translate\" values=\"0 0;-120 60;0 0\" dur=\"18s\" repeatCount=\"indefinite\" {Spline}/></circle>" +
        $"<circle cx=\"200\" cy=\"{h - 20}\" r=\"280\" fill=\"url(#gw)\"><animateTransform attributeName=\"transform\" type=\"translate\" values=\"0 0;110 -50;0 0\" dur=\"22s\" repeatCount=\"indefinite\" {Spline}/></circle>";

    // ---------------- per-app symbol animations (coordinates in the icon's 256 box) ----------------

    static (string css, string defs, string body) Animated(App a)
    {
        var sb = new StringBuilder();
        string css = "", defs = "";
        switch (a.Id)
        {
            case "Launch":
            case "Home":
                // Stars twinkle in the aurora sky and a spark of light runs along the arc across the A.
                css = ".tw{animation:tw 3s ease-in-out infinite}@keyframes tw{0%,100%{opacity:.15}50%{opacity:1}}";
                (float x, float y)[] stars = [(48, 58), (92, 34), (204, 48), (226, 96), (36, 120), (176, 26)];
                for (int t = 0; t < stars.Length; t++)
                    sb.Append($"<circle class=\"tw\" cx=\"{N(stars[t].x, 0)}\" cy=\"{N(stars[t].y, 0)}\" r=\"1.8\" fill=\"#fff\" style=\"animation-delay:{N(t * 0.5, 1)}s\"/>");
                defs = "<radialGradient id=\"spark\"><stop offset=\"0\" stop-color=\"#fff\"/><stop offset=\".35\" stop-color=\"#bff\" stop-opacity=\".8\"/><stop offset=\"1\" stop-color=\"#6ff\" stop-opacity=\"0\"/></radialGradient>" +
                       "<radialGradient id=\"warm\"><stop offset=\"0\" stop-color=\"#ffd27a\" stop-opacity=\".9\"/><stop offset=\"1\" stop-color=\"#ffd27a\" stop-opacity=\"0\"/></radialGradient>";
                sb.Append("<g clip-path=\"url(#cl)\"><circle r=\"12\" fill=\"url(#spark)\"><animateMotion path=\"M 24,200 Q 128,98 240,172\" dur=\"3.2s\" repeatCount=\"indefinite\" keyPoints=\"0;1;1\" keyTimes=\"0;.7;1\" calcMode=\"linear\"/>" +
                          "<animate attributeName=\"opacity\" values=\"0;1;1;0;0\" keyTimes=\"0;.1;.6;.7;1\" dur=\"3.2s\" repeatCount=\"indefinite\"/></circle></g>");
                if (a.Id == "Home")
                    // The house's windows glow warmer and dimmer, like a fire inside.
                    sb.Append("<circle cx=\"128\" cy=\"180\" r=\"22\" fill=\"url(#warm)\"><animate attributeName=\"opacity\" values=\".2;.85;.2\" dur=\"3.6s\" repeatCount=\"indefinite\" " + Spline + "/></circle>");
                break;

            case "Files":
                // A page slides up out of the folder and back.
                css = ".pg{animation:rise 4s ease-in-out infinite}@keyframes rise{0%,15%,100%{transform:translateY(0)}45%,72%{transform:translateY(-40px)}}";
                sb.Append("<g class=\"pg\"><rect class=\"s\" x=\"74\" y=\"106\" width=\"108\" height=\"76\" rx=\"10\"/>" +
                          "<path d=\"M90,124H150M90,141H166\" stroke=\"#1e1e22\" stroke-opacity=\".4\" stroke-width=\"8\" stroke-linecap=\"round\"/></g>");
                sb.Append(Sym(Folder()));
                break;

            case "Player":
                // The play triangle beats and sends out a ripple.
                css = ".pl{animation:beat 1.8s ease-in-out infinite}@keyframes beat{0%,100%{transform:scale(1)}45%{transform:scale(1.09)}}" +
                      ".rp{animation:rip 1.8s ease-out infinite}@keyframes rip{0%{transform:scale(.75);opacity:.7}100%{transform:scale(1.55);opacity:0}}";
                sb.Append("<g clip-path=\"url(#cl)\"><circle class=\"fb rp\" cx=\"142\" cy=\"128\" r=\"66\" fill=\"none\" stroke=\"#fff\" stroke-width=\"5\"/></g>");
                sb.Append(Sym(Play(), "s fb pl"));
                break;

            case "Photos":
                // The sun rises and glows over the hills.
                css = ".sun{animation:sun 5s ease-in-out infinite}@keyframes sun{0%,100%{transform:translateY(12px)}50%{transform:translateY(-4px)}}" +
                      ".halo{animation:halo 2.5s ease-in-out infinite}@keyframes halo{0%,100%{transform:scale(1);opacity:.15}50%{transform:scale(1.35);opacity:.55}}";
                sb.Append("<g class=\"sun\"><circle class=\"fb halo\" cx=\"170\" cy=\"92\" r=\"30\" fill=\"none\" stroke=\"#fff\" stroke-width=\"4\"/>" + Sym(PictureSun()) + "</g>");
                sb.Append(Sym(PictureHills()));
                break;

            case "Browser":
                // The globe spins: its meridians sweep in and out.
                defs = "<g id=\"glb\"><circle cx=\"128\" cy=\"128\" r=\"74\"/>" +
                       $"<ellipse cx=\"128\" cy=\"128\" rx=\"32\" ry=\"74\"><animate attributeName=\"rx\" values=\"32;70;32;4;32\" dur=\"4s\" repeatCount=\"indefinite\"/></ellipse>" +
                       $"<ellipse cx=\"128\" cy=\"128\" rx=\"4\" ry=\"74\" opacity=\".0\"><animate attributeName=\"rx\" values=\"4;32;70;32;4\" dur=\"4s\" repeatCount=\"indefinite\"/><animate attributeName=\"opacity\" values=\"0;1;1;1;0\" dur=\"4s\" repeatCount=\"indefinite\"/></ellipse>" +
                       "<path d=\"M56,128H200M72,92H184M72,164H184\"/></g>";
                sb.Append("<g opacity=\".6\"><use href=\"#glb\" fill=\"none\" stroke=\"#1e1e22\" stroke-width=\"20\" stroke-linecap=\"round\"/></g>" +
                          "<use href=\"#glb\" fill=\"none\" stroke=\"#fff\" stroke-width=\"11\" stroke-linecap=\"round\"/>");
                break;

            case "Music":
                // The notes bounce to the beat while little notes float away.
                css = ".bob{animation:bob 1.2s ease-in-out infinite}@keyframes bob{0%,100%{transform:translateY(0) rotate(0)}30%{transform:translateY(-7px) rotate(-4deg)}65%{transform:translateY(-2px) rotate(3deg)}}" +
                      ".fl{opacity:0;animation:fl 3.2s ease-out infinite}@keyframes fl{0%{transform:translate(0,10px) rotate(0);opacity:0}20%{opacity:1}100%{transform:translate(18px,-60px) rotate(18deg);opacity:0}}";
                var small = Union(Oval(0, 0, 9, 7), R(4, -32, 5, 32, 2.5f), P("M4,-32 Q24,-28 20,-10 Q17,-20 9,-21 Z"));
                var s1 = new SKPath(small); s1.Transform(SKMatrix.CreateTranslation(212, 118));
                var s2 = new SKPath(small); s2.Transform(SKMatrix.CreateTranslation(52, 112));
                sb.Append(Sym(s1, "s fb fl") + Sym(s2, "s fb fl", " style=\"animation-delay:1.6s\""));
                sb.Append("<g class=\"fb bob\">" + Sym(Music()) + "</g>");
                break;

            case "Notes":
                // Lines of text get typed onto the page, with a blinking caret.
                css = ".ln{fill:none;stroke:#2f2f37;stroke-opacity:.75;stroke-width:12px;stroke-linecap:round}" +
                      ".l1{stroke-dasharray:80 300;animation:l1 6s linear infinite}@keyframes l1{0%{stroke-dashoffset:80}14%,86%{stroke-dashoffset:0;opacity:1}94%,100%{stroke-dashoffset:0;opacity:0}}" +
                      ".l2{stroke-dasharray:80 300;animation:l2 6s linear infinite}@keyframes l2{0%,16%{stroke-dashoffset:80}30%,86%{stroke-dashoffset:0;opacity:1}94%,100%{stroke-dashoffset:0;opacity:0}}" +
                      ".l3{stroke-dasharray:48 300;animation:l3 6s linear infinite}@keyframes l3{0%,32%{stroke-dashoffset:48}42%,86%{stroke-dashoffset:0;opacity:1}94%,100%{stroke-dashoffset:0;opacity:0}}" +
                      ".cr{animation:cr 1s steps(1) infinite}@keyframes cr{0%{opacity:1}50%{opacity:0}}";
                sb.Append(Sym(NotesPage()));
                sb.Append("<path class=\"ln l1\" d=\"M88,118H168\"/><path class=\"ln l2\" d=\"M88,146H168\"/><path class=\"ln l3\" d=\"M88,174H136\"/>");
                sb.Append($"<rect class=\"cr\" x=\"150\" y=\"162\" width=\"5\" height=\"24\" rx=\"2\" fill=\"{a.Accent}\"/>");
                break;

            case "Reader":
                // A page turns from right to left, over and over.
                sb.Append(Sym(Reader()));
                sb.Append("<g transform=\"translate(128 0)\"><g>" +
                          "<animateTransform attributeName=\"transform\" type=\"scale\" values=\"1 1;1 1;-1 1;-1 1\" keyTimes=\"0;.4;.75;1\" dur=\"4s\" repeatCount=\"indefinite\" calcMode=\"spline\" keySplines=\"0 0 1 1;.6 0 .4 1;0 0 1 1\"/>" +
                          "<g transform=\"translate(-128 0)\">" + Sym(ReaderRight(), "s", " fill=\"#eef2fa\"") +
                          "<path d=\"M146,96Q168,86 190,86M146,118Q168,108 190,108M146,140Q168,130 190,130\" fill=\"none\" stroke=\"#1e1e22\" stroke-opacity=\".3\" stroke-width=\"5\" stroke-linecap=\"round\"/>" +
                          "</g></g></g>");
                break;

            case "Calendar":
                // Today's highlight hops from day to day.
                sb.Append(Sym(Calendar()));
                (int r, int c)[] hops = [(0, 1), (0, 2), (1, 0), (1, 3), (2, 1), (2, 2)];
                string xs = string.Join(";", hops.Select(h => N(CalendarDay(h.r, h.c).x, 0)));
                string ys = string.Join(";", hops.Select(h => N(CalendarDay(h.r, h.c).y, 0)));
                var (x0, y0) = CalendarDay(0, 1);
                sb.Append($"<rect x=\"{x0}\" y=\"{y0}\" width=\"20\" height=\"17\" rx=\"5\" fill=\"{a.Accent}\">" +
                          $"<animate attributeName=\"x\" values=\"{xs}\" dur=\"6s\" calcMode=\"discrete\" repeatCount=\"indefinite\"/>" +
                          $"<animate attributeName=\"y\" values=\"{ys}\" dur=\"6s\" calcMode=\"discrete\" repeatCount=\"indefinite\"/></rect>");
                break;

            case "Calculator":
                // Each sign gets "pressed" in turn.
                css = ".k{animation:press 2.4s ease-in-out infinite}@keyframes press{0%,30%,100%{transform:scale(1)}12%{transform:scale(.8)}}";
                string[] signs = ["M70,92H112M91,71V113", "M144,92H186", "M74,148L108,182M108,148L74,182", "M144,154H186M144,176H186"];
                for (int k = 0; k < signs.Length; k++)
                    sb.Append($"<g class=\"fb k\" style=\"animation-delay:{N(k * 0.6, 1)}s\">{Lines(signs[k], 14)}</g>");
                break;

            case "Weather":
                // The sun's rays turn behind a drifting cloud.
                string drift = $"<animateTransform attributeName=\"transform\" type=\"translate\" values=\"0 0;-9 0;0 0\" dur=\"8s\" repeatCount=\"indefinite\" {Spline}/>";
                defs = "<mask id=\"halo\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"256\" height=\"256\"><rect width=\"256\" height=\"256\" fill=\"#fff\"/>" +
                       $"<g>{drift}<path d=\"{D(WeatherHalo())}\"{Rule(WeatherHalo())} fill=\"#000\"/></g></mask>";
                sb.Append("<g mask=\"url(#halo)\"><g><animateTransform attributeName=\"transform\" type=\"rotate\" from=\"0 150 96\" to=\"45 150 96\" dur=\"4s\" repeatCount=\"indefinite\"/>" + Sym(WeatherSun()) + "</g></g>");
                sb.Append($"<g>{drift}{Sym(WeatherCloud())}</g>");
                break;

            case "Camera":
                // The lens focuses, then the flash fires.
                css = ".lens{animation:focus 4s ease-in-out infinite}@keyframes focus{0%,100%{transform:scale(1)}35%{transform:scale(.86)}70%{transform:scale(1.05)}}" +
                      ".iris{animation:iris 4s ease-in-out infinite}@keyframes iris{0%,100%{transform:scale(.6)}35%{transform:scale(1.3)}70%{transform:scale(.8)}}" +
                      ".fx{opacity:0;animation:fx 4s linear infinite}@keyframes fx{0%,84%,100%{opacity:0}87%{opacity:.8}}";
                sb.Append(Sym(CameraBody()));
                sb.Append("<g class=\"fb lens\">" + Sym(CameraLens()) + $"<circle class=\"fb iris\" cx=\"128\" cy=\"144\" r=\"10\" fill=\"{a.Accent}\"/></g>");
                sb.Append("<rect class=\"fx\" width=\"256\" height=\"256\" fill=\"#fff\" clip-path=\"url(#cl)\"/>");
                break;

            case "Clock":
                // The hands turn: the minute hand sweeps, the hour hand creeps.
                sb.Append(Sym(Minus(Circle(128, 128, 80), Circle(128, 128, 66))));
                sb.Append("<g><animateTransform attributeName=\"transform\" type=\"rotate\" from=\"0 128 128\" to=\"360 128 128\" dur=\"60s\" repeatCount=\"indefinite\"/>" + Lines("M128,128L162,146", 13) + "</g>");
                sb.Append("<g><animateTransform attributeName=\"transform\" type=\"rotate\" from=\"0 128 128\" to=\"360 128 128\" dur=\"5s\" repeatCount=\"indefinite\"/>" + Lines("M128,128V82", 13) + "</g>");
                sb.Append(Sym(Circle(128, 128, 10)));
                break;

            case "Mail":
                // A letter slides up out of the envelope.
                css = ".lt{animation:lt 4s ease-in-out infinite}@keyframes lt{0%,18%,100%{transform:translateY(0)}45%,74%{transform:translateY(-58px)}}";
                sb.Append("<g class=\"lt\"><rect class=\"s\" x=\"66\" y=\"96\" width=\"124\" height=\"84\" rx=\"8\"/>" +
                          "<path d=\"M84,114H150M84,130H172\" stroke=\"#1e1e22\" stroke-opacity=\".4\" stroke-width=\"7\" stroke-linecap=\"round\"/></g>");
                sb.Append(Sym(Mail()));
                break;

            case "News":
                // The feed broadcasts: dot, then each arc lights up.
                css = ".nw{animation:nw 2.4s ease-in-out infinite;opacity:.4}@keyframes nw{0%,100%{opacity:.4}20%,45%{opacity:1}}";
                sb.Append(Sym(NewsDot(), "s nw"));
                sb.Append(Sym(NewsArc1(), "s nw", " style=\"animation-delay:.3s\""));
                sb.Append(Sym(NewsArc2(), "s nw", " style=\"animation-delay:.6s\""));
                break;

            case "Reminders":
                // The items get ticked off one by one.
                var cssb = new StringBuilder(".tk{fill:none;stroke:#2f2f37;stroke-width:6px;stroke-linecap:round;stroke-linejoin:round;stroke-dasharray:28 60}");
                for (int r = 0; r < 3; r++)
                {
                    int st = 8 + r * 20;
                    cssb.Append($".c{r}{{animation:c{r} 6s ease-out infinite}}@keyframes c{r}{{0%,{st}%{{transform:scale(0);opacity:0}}{st + 5}%,86%{{transform:scale(1);opacity:1}}92%,100%{{transform:scale(0);opacity:0}}}}");
                    cssb.Append($".t{r}{{animation:t{r} 6s ease-out infinite}}@keyframes t{r}{{0%,{st + 3}%{{stroke-dashoffset:28;opacity:1}}{st + 10}%,86%{{stroke-dashoffset:0;opacity:1}}92%,100%{{stroke-dashoffset:0;opacity:0}}}}");
                    cssb.Append($".b{r}{{animation:b{r} 6s ease-out infinite}}@keyframes b{r}{{0%,{st + 5}%{{opacity:1}}{st + 10}%,86%{{opacity:.55}}94%,100%{{opacity:1}}}}");
                    float y = ReminderY(r);
                    sb.Append(Sym(ReminderRing(r)));
                    sb.Append($"<circle class=\"s fb c{r}\" cx=\"76\" cy=\"{N(y, 0)}\" r=\"17\"/>");
                    sb.Append($"<path class=\"tk t{r}\" d=\"{ReminderTick(y).Replace(" ", "")}\"/>");
                    sb.Append(Sym(ReminderBar(r), $"s b{r}"));
                }
                css = cssb.ToString();
                break;

            case "AI":
                // The big sparkle breathes and turns a little; the small one twinkles out of step.
                sb.Append($"<g>{Sym(P(AIBig))}<animateTransform attributeName=\"transform\" type=\"rotate\" values=\"0 112 120;8 112 120;0 112 120\" dur=\"4s\" repeatCount=\"indefinite\"/></g>");
                sb.Append($"<g>{Sym(P(AISmall))}<animate attributeName=\"opacity\" values=\"1;.25;1\" dur=\"2s\" repeatCount=\"indefinite\"/></g>");
                break;
            case "Maps":
                // The pin drops onto the map and bounces, a ripple spreading where it lands.
                css = ".pin{animation:drop 3s ease-in-out infinite}@keyframes drop{0%,100%{transform:translateY(0)}20%{transform:translateY(-22px)}35%{transform:translateY(0)}45%{transform:translateY(-6px)}55%{transform:translateY(0)}}" +
                      ".rg{animation:rg 3s ease-out infinite}@keyframes rg{0%,30%{transform:scale(.2);opacity:0}36%{opacity:.9}80%,100%{transform:scale(1.4);opacity:0}}";
                defs = "<mask id=\"mh\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"256\" height=\"256\"><rect width=\"256\" height=\"256\" fill=\"#fff\"/>" +
                       $"<path d=\"{D(MapsPinHalo())}\" fill=\"#000\"/></mask>";
                sb.Append($"<g mask=\"url(#mh)\">{Sym(MapsSheetCut())}</g>");
                sb.Append("<ellipse class=\"fb rg\" cx=\"128\" cy=\"186\" rx=\"36\" ry=\"10\" fill=\"none\" stroke=\"#fff\" stroke-width=\"4\"/>");
                sb.Append($"<g class=\"pin\">{Sym(MapsPin())}</g>");
                break;

            case "Messages":
                // The reply bubble pops in after the first, then both fade and it starts again.
                css = ".mb{animation:mb 4s ease-out infinite}@keyframes mb{0%,10%{transform:scale(.4);opacity:0}20%,88%{transform:scale(1);opacity:1}96%,100%{transform:scale(1);opacity:0}}" +
                      ".mf{animation:mf 4s ease-out infinite}@keyframes mf{0%,32%{transform:scale(.4);opacity:0}42%,88%{transform:scale(1);opacity:1}96%,100%{transform:scale(1);opacity:0}}";
                defs = "<mask id=\"mh\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"256\" height=\"256\"><rect width=\"256\" height=\"256\" fill=\"#fff\"/>" +
                       $"<path class=\"fb mf\" d=\"{D(MessagesHalo())}\" fill=\"#000\"/></mask>";
                sb.Append($"<g mask=\"url(#mh)\">{Sym(MessagesBack(), "s fb mb")}</g>");
                sb.Append(Sym(MessagesFront(), "s fb mf"));
                break;

            case "Podcasts":
                // On air: the arcs light up outward from the microphone.
                css = ".nw{animation:nw 2.4s ease-in-out infinite;opacity:.35}@keyframes nw{0%,100%{opacity:.35}20%,45%{opacity:1}}";
                sb.Append(Sym(Union(MicHead(), MicStand())));
                sb.Append(Sym(PodcastArcs(12), "s nw"));
                sb.Append(Sym(PodcastArcsOuter(12), "s nw", " style=\"animation-delay:.35s\""));
                break;

            case "Memos":
                // The waveform dances as if recording.
                css = ".wv{animation:wv 1.1s ease-in-out infinite}@keyframes wv{0%,100%{transform:scaleY(1)}50%{transform:scaleY(.45)}}";
                for (int i = 0; i < MemosHeights.Length; i++)
                    sb.Append(Sym(MemosBar(MemosHeights, MemosW, i), "s fb wv", $" style=\"animation-delay:-{N(i * 0.37 % 1.1, 2)}s\""));
                break;

            case "Translate":
                // The two cards rock towards each other, as if handing the word across.
                css = ".tb{animation:tb 3s ease-in-out infinite}@keyframes tb{0%,100%{transform:translate(0,0)}50%{transform:translate(-5px,-5px)}}" +
                      ".tf{animation:tf 3s ease-in-out infinite}@keyframes tf{0%,100%{transform:translate(0,0)}50%{transform:translate(5px,5px)}}";
                sb.Append($"<g class=\"tb\">{Sym(Minus(Minus(TranslateBackCard(), R(100, 96, 132, 132, 36)), TranslateWen()))}</g>");
                sb.Append($"<g class=\"tf\">{Sym(Minus(TranslateFrontCard(), TranslateA()))}</g>");
                break;

            case "Bible":
                // A warm light glows behind the cross on the cover.
                sb.Append(Sym(Bible()));
                sb.Append($"<path d=\"{D(BibleCross())}\" fill=\"{a.Accent}\" fill-opacity=\".55\"><animate attributeName=\"fill-opacity\" values=\".15;.75;.15\" dur=\"3.6s\" repeatCount=\"indefinite\" {Spline}/></path>");
                break;

            case "Almanac":
                // The moon rocks gently and the stars twinkle out of step.
                sb.Append($"<g>{Sym(AlmanacMoon())}<animateTransform attributeName=\"transform\" type=\"rotate\" values=\"-6 116 132;6 116 132;-6 116 132\" dur=\"6s\" repeatCount=\"indefinite\" {Spline}/></g>");
                sb.Append($"<g>{Sym(AlmanacStar())}<animate attributeName=\"opacity\" values=\"1;.3;1\" dur=\"2.2s\" repeatCount=\"indefinite\"/></g>");
                sb.Append($"<g>{Sym(AlmanacStarSmall())}<animate attributeName=\"opacity\" values=\".3;1;.3\" dur=\"1.6s\" repeatCount=\"indefinite\"/></g>");
                break;

            case "Edges":
                // The arrow swipes in from the edge panel, which glows as it's pulled.
                css = ".sw{animation:sw 2.4s ease-in-out infinite}@keyframes sw{0%,15%{transform:translateX(22px);opacity:0}35%{opacity:1}70%{transform:translateX(0);opacity:1}90%,100%{transform:translateX(-8px);opacity:0}}";
                sb.Append(Sym(EdgesScreen()));
                sb.Append($"<g>{Sym(EdgesPanel())}<animate attributeName=\"opacity\" values=\".55;1;.55\" dur=\"2.4s\" repeatCount=\"indefinite\"/></g>");
                sb.Append($"<g class=\"sw\">{Sym(EdgesArrow())}</g>");
                break;
            case "Whiteboard":
                // The pen draws its loop, then the board wipes clean.
                float len;
                using (var m = new SKPathMeasure(P(WhiteboardLoop))) len = m.Length;
                string L = N(Math.Ceiling(len), 0);
                string dash = $" stroke-dasharray=\"{L} 400\" stroke-dashoffset=\"{L}\"";
                string anim = $"<animate attributeName=\"stroke-dashoffset\" values=\"{L};0;0\" keyTimes=\"0;.5;1\" dur=\"6s\" repeatCount=\"indefinite\"/>";
                string d = WhiteboardLoop;
                sb.Append("<g><animate attributeName=\"opacity\" values=\"1;1;0;0\" keyTimes=\"0;.82;.94;1\" dur=\"6s\" repeatCount=\"indefinite\"/>" +
                          $"<g opacity=\".6\"><path d=\"{d}\" fill=\"none\" stroke=\"#1e1e22\" stroke-width=\"21\" stroke-linecap=\"round\"{dash}>{anim}</path></g>" +
                          $"<path d=\"{d}\" fill=\"none\" stroke=\"#fff\" stroke-width=\"12\" stroke-linecap=\"round\"{dash}>{anim}</path></g>");
                // The pen's tip (148,162) follows the stroke: the motion path is the loop moved by -(148,162).
                var motion = P(WhiteboardLoop); motion.Transform(SKMatrix.CreateTranslation(-148, -162));
                sb.Append($"<g>{Sym(WhiteboardPen())}<animateMotion path=\"{D(motion)}\" keyPoints=\"0;1;1\" keyTimes=\"0;.5;1\" calcMode=\"linear\" dur=\"6s\" repeatCount=\"indefinite\"/></g>");
                break;
        }
        return (css, defs, sb.ToString());
    }

    static string Wrap(string tagline, int max)
    {
        if (tagline.Length <= max) return tagline;
        int cut = tagline.LastIndexOf(' ', max);
        return tagline[..cut] + "\n" + tagline[(cut + 1)..];
    }

    public static string Hero(App a)
    {
        const int W = 1200, H = 400;
        var (css, defs, body) = Animated(a);
        string name = a.Title;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {W} {H}\" width=\"{W}\" height=\"{H}\" role=\"img\" aria-label=\"{Esc(name)}: {Esc(a.Tagline)}\">");
        sb.Append($"<title>{Esc(name)}</title>");
        sb.Append(BaseStyle(css));
        sb.Append("<defs>" + Background(a.C1, a.C2, a.C3, a.Accent, W, H) + GlassDefs(1) + defs + "</defs>");
        sb.Append("<g clip-path=\"url(#frame)\">" + BackgroundLayers(W, H));
        // The icon, floating, with a soft shadow below.
        sb.Append("<g transform=\"translate(112 64) scale(1.06)\">");
        sb.Append("<ellipse cx=\"128\" cy=\"272\" rx=\"100\" ry=\"12\" fill=\"url(#shd)\"><animate attributeName=\"rx\" values=\"100;88;100\" dur=\"6s\" repeatCount=\"indefinite\" " + Spline + "/></ellipse>");
        sb.Append($"<g><animateTransform attributeName=\"transform\" type=\"translate\" values=\"0 0;0 -8;0 0\" dur=\"6s\" repeatCount=\"indefinite\" {Spline}/>");
        _ = body; // 5.0: the icons are whole objects, shown as drawn (no animated symbol over a bare tile)
        sb.Append(Picture(a.Id, 512));
        sb.Append("</g></g>");
        // Text.
        const int tx = 478;
        sb.Append($"<text class=\"t\" x=\"{tx}\" y=\"128\" font-size=\"16\" font-weight=\"600\" letter-spacing=\"4\" fill=\"{a.Accent}\">ARCTOLITE SUITE</text>");
        sb.Append($"<text class=\"t\" x=\"{tx - 3}\" y=\"194\" font-size=\"60\" font-weight=\"700\" fill=\"#fff\">{Esc(name)}</text>");
        var lines = Wrap(a.Tagline, 48).Split('\n');
        for (int i = 0; i < lines.Length; i++)
            sb.Append($"<text class=\"t\" x=\"{tx}\" y=\"{238 + i * 30}\" font-size=\"23\" fill=\"#fff\" fill-opacity=\".8\">{Esc(lines[i])}</text>");
        float cy = 238 + lines.Length * 30 + 4;
        float cx = tx;
        foreach (var chip in new[] { "Windows 11", "Touch-first", "x64 + ARM64" })
        {
            float cw = chip.Length * 8.6f + 30;
            sb.Append($"<rect x=\"{N(cx, 1)}\" y=\"{N(cy, 1)}\" width=\"{N(cw, 1)}\" height=\"32\" rx=\"16\" fill=\"#fff\" fill-opacity=\".12\" stroke=\"#fff\" stroke-opacity=\".28\"/>");
            sb.Append($"<text class=\"t\" x=\"{N(cx + cw / 2, 1)}\" y=\"{N(cy + 21, 1)}\" font-size=\"15\" font-weight=\"600\" fill=\"#fff\" text-anchor=\"middle\">{Esc(chip)}</text>");
            cx += cw + 10;
        }
        sb.Append("</g>");
        sb.Append($"<rect width=\"{W}\" height=\"{H}\" rx=\"28\" fill=\"none\" stroke=\"#fff\" stroke-opacity=\".12\" stroke-width=\"2\"/>");
        sb.Append("</svg>\n");
        return sb.ToString();
    }

    /// <summary>All 27 icons floating in a 9 × 3 grid.</summary>
    public static string Suite()
    {
        const int W = 1200, H = 740;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {W} {H}\" width=\"{W}\" height=\"{H}\" role=\"img\" aria-label=\"Arctolite: touch-first, liquid-glass apps for Windows 11\">");
        sb.Append("<title>Arctolite</title>");
        sb.Append(BaseStyle(""));
        sb.Append("<defs>" + Background("#141a33", "#2a1f5c", "#0f4c6e", "#8ab4ff", W, H) + GlassDefs(0) +
                  "<radialGradient id=\"gp\"><stop offset=\"0\" stop-color=\"#ff7ad9\" stop-opacity=\".35\"/><stop offset=\"1\" stop-color=\"#ff7ad9\" stop-opacity=\"0\"/></radialGradient>" +
                  "</defs>");
        sb.Append("<g clip-path=\"url(#frame)\">" + BackgroundLayers(W, H));
        sb.Append($"<circle cx=\"600\" cy=\"330\" r=\"320\" fill=\"url(#gp)\"><animate attributeName=\"r\" values=\"320;380;320\" dur=\"12s\" repeatCount=\"indefinite\" {Spline}/></circle>");
        sb.Append("<text class=\"t\" x=\"600\" y=\"96\" font-size=\"60\" font-weight=\"700\" fill=\"#fff\" text-anchor=\"middle\">Arctolite</text>");
        sb.Append($"<text class=\"t\" x=\"600\" y=\"138\" font-size=\"22\" fill=\"#fff\" fill-opacity=\".8\" text-anchor=\"middle\">{Symbols.Apps.Length} touch-first, liquid-glass apps for Windows 11</text>");
        const float icon = 92, step = 114, scale = icon / 256;
        const int perRow = 9;
        for (int i = 0; i < Symbols.Apps.Length; i++)
        {
            string app = Symbols.Apps[i];
            int col = i % perRow, row = i / perRow;
            int inRow = Math.Min(perRow, Symbols.Apps.Length - row * perRow);
            float x0 = (W - ((inRow - 1) * step + icon)) / 2;
            float x = x0 + col * step, y = 186 + row * 178;
            sb.Append($"<g transform=\"translate({N(x, 1)} {N(y, 1)}) scale({N(scale, 4)})\"><g>");
            sb.Append($"<animateTransform attributeName=\"transform\" type=\"translate\" values=\"0 0;0 -16;0 0\" dur=\"5s\" begin=\"-{N(i * 0.53 % 5, 2)}s\" repeatCount=\"indefinite\" {Spline}/>");
            sb.Append(Picture(app, 184) + "</g></g>");
            sb.Append($"<text class=\"t\" x=\"{N(x + icon / 2, 1)}\" y=\"{N(y + icon + 30, 1)}\" font-size=\"15\" font-weight=\"600\" fill=\"#fff\" fill-opacity=\".88\" text-anchor=\"middle\">{app}</text>");
        }
        sb.Append("</g>");
        sb.Append($"<rect width=\"{W}\" height=\"{H}\" rx=\"28\" fill=\"none\" stroke=\"#fff\" stroke-opacity=\".12\" stroke-width=\"2\"/>");
        sb.Append("</svg>\n");
        return sb.ToString();
    }
}
