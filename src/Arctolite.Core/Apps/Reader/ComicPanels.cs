using System.Globalization;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>A panel of a comic page, as fractions of the page (0 – 1): left, top, width, height.</summary>
public readonly record struct PanelRect(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public double Area => W * H;
    public static readonly PanelRect Page = new(0, 0, 1, 1);

    public PanelRect Union(PanelRect o)
    {
        double x = Math.Min(X, o.X), y = Math.Min(Y, o.Y);
        return new PanelRect(x, y, Math.Max(Right, o.Right) - x, Math.Max(Bottom, o.Bottom) - y);
    }
}

/// <summary>
/// Finds the panels of a comic page for the guided ("panel by panel") view, on a small copy of the page:
/// <list type="number">
/// <item>the gutter colour is guessed from the page's border (the most common colour there, which may be white, black
/// or any colour), with a second common border colour, white and black as fall-backs for full-bleed art;</item>
/// <item>recursive XY-cut: a region is cut along rows, else columns, that are (nearly) all gutter and wide enough to
/// be a gutter; each piece is trimmed to its content and cut again;</item>
/// <item>specks (page numbers, stray marks) are dropped and slivers merged into their nearest neighbour;</item>
/// <item>the cut tree gives the reading order: tiers top to bottom, panels left to right (right to left for manga).</item>
/// </list>
/// A strict pass runs first; when it finds nothing, a forgiving pass (noisy scans, JPEG speckle in the gutters,
/// textured paper) tries again. A result must cover a fair part of the page to count. Fewer than two panels means "no
/// panels found" (a splash page, slanted gutters): the guided view then uses <see cref="Tiles"/> instead.
/// </summary>
public static class ComicPanels
{
    /// <summary>The longer side of the copy panels are found on (bigger is slower and no better).</summary>
    public const int AnalysisSize = 360;

    /// <summary>How strict a pass is: colour tolerance (0 – 255), ink allowed in a gutter line (1 / n of it), despeckling.</summary>
    readonly record struct Profile(int Tolerance, int AllowedDiv, bool Despeckle);

    static readonly Profile[] Profiles = { new(42, 200, false), new(64, 60, true) };

    /// <summary>The panels of a page in reading order; empty when it doesn't have at least two.</summary>
    /// <param name="gray">Width × height bytes, row by row (0 black … 255 white).</param>
    public static List<PanelRect> Detect(byte[] gray, int width, int height, bool rightToLeft)
    {
        if (width < 16 || height < 16 || gray.Length < width * height) return new();
        var candidates = GrayCandidates(gray, width, height);
        foreach (var profile in Profiles)
            foreach (int bg in candidates)
            {
                var isBg = new bool[width * height];
                for (int i = 0; i < width * height; i++) isBg[i] = Math.Abs(gray[i] - bg) <= profile.Tolerance;
                if (Run(isBg, width, height, rightToLeft, profile) is { } found) return found;
            }
        return new();
    }

    /// <summary>
    /// The panels of a colour page (4 bytes a pixel: blue, green, red, unused, as Bgr32 / Bgra32), so a coloured gutter
    /// is told apart from art of the same brightness.
    /// </summary>
    public static List<PanelRect> DetectColor(byte[] bgra, int width, int height, bool rightToLeft)
    {
        if (width < 16 || height < 16 || bgra.Length < width * height * 4) return new();
        var candidates = ColorCandidates(bgra, width, height);
        foreach (var profile in Profiles)
            foreach (var (b, g, r) in candidates)
            {
                var isBg = new bool[width * height];
                for (int i = 0, o = 0; i < width * height; i++, o += 4)
                    isBg[i] = Math.Max(Math.Abs(bgra[o] - b), Math.Max(Math.Abs(bgra[o + 1] - g), Math.Abs(bgra[o + 2] - r))) <= profile.Tolerance;
                if (Run(isBg, width, height, rightToLeft, profile) is { } found) return found;
            }
        return new();
    }

    /// <summary>One pass on a gutter mask: the panels, or null when it found no believable layout.</summary>
    static List<PanelRect>? Run(bool[] isBg, int width, int height, bool rightToLeft, Profile profile)
    {
        if (profile.Despeckle) isBg = Despeckle(isBg, width, height);
        // Cumulative "ink" counts make every row/column sum over a range O(1).
        var ink = new int[(width + 1) * (height + 1)];
        for (int y = 0; y < height; y++)
        {
            int run = 0;
            for (int x = 0; x < width; x++)
            {
                if (!isBg[y * width + x]) run++;
                ink[(y + 1) * (width + 1) + x + 1] = ink[y * (width + 1) + x + 1] + run;
            }
        }
        var g = new Grid(ink, width, height, profile.AllowedDiv);
        var leaves = new List<Box>();
        Cut(g, Trim(g, new Box(0, 0, width, height)), 0, rightToLeft, leaves);
        var panels = Clean(leaves, width, height);
        if (panels.Count < 2 || panels.Count > 24) return null;
        // The panels must cover a fair part of the page (not a few balloons found in a dark scene).
        double covered = panels.Sum(b => (double)b.Area) / ((double)width * height);
        if (covered < 0.25) return null;
        // A little room around each panel (its border and a bit of gutter), within the page.
        double px = 4.0 / width, py = 4.0 / height;
        return panels.Select(b =>
        {
            double x = Math.Max(0, b.X / (double)width - px), y = Math.Max(0, b.Y / (double)height - py);
            double r = Math.Min(1, (b.X + b.W) / (double)width + px), btm = Math.Min(1, (b.Y + b.H) / (double)height + py);
            return new PanelRect(x, y, r - x, btm - y);
        }).ToList();
    }

    /// <summary>Lone ink pixels in the gutter (noise, JPEG speckle, paper grain) become gutter: ink needs 3 inked neighbours.</summary>
    static bool[] Despeckle(bool[] isBg, int w, int h)
    {
        var o = (bool[])isBg.Clone();
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                if (isBg[i]) continue;
                int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if ((dx != 0 || dy != 0) && !isBg[i + dy * w + dx]) n++;
                if (n < 3) o[i] = true;
            }
        return o;
    }

    readonly record struct Box(int X, int Y, int W, int H)
    {
        public int Area => W * H;
    }

    sealed class Grid(int[] ink, int width, int height, int allowedDiv)
    {
        public int Width => width;
        public int Height => height;
        /// <summary>Non-background pixels in [x0, x1) × [y0, y1).</summary>
        public int Ink(int x0, int y0, int x1, int y1)
        {
            int w = width + 1;
            return ink[y1 * w + x1] - ink[y0 * w + x1] - ink[y1 * w + x0] + ink[y0 * w + x0];
        }

        /// <summary>A row (or column) counts as gutter with at most this much ink across the region: speckles and stray dots pass.</summary>
        public int Allowed(int length) => Math.Max(1, length / allowedDiv);
    }

    /// <summary>Every pixel of a frame two pixels deep around the page.</summary>
    static IEnumerable<int> Border(int w, int h)
    {
        for (int d = 0; d < 2; d++)
        {
            for (int x = 0; x < w; x++) { yield return d * w + x; yield return (h - 1 - d) * w + x; }
            for (int y = 0; y < h; y++) { yield return y * w + d; yield return y * w + w - 1 - d; }
        }
    }

    /// <summary>Gutter shades to try: the commonest border shade, a second common one, then white and black.</summary>
    static List<int> GrayCandidates(byte[] gray, int w, int h)
    {
        var hist = new int[32];
        var sum = new long[32];
        int total = 0;
        foreach (int i in Border(w, h)) { int v = gray[i]; hist[v >> 3]++; sum[v >> 3] += v; total++; }
        var order = Enumerable.Range(0, 32).OrderByDescending(i => hist[i]).ToList();
        var list = new List<int> { (int)(sum[order[0]] / Math.Max(1, hist[order[0]])) };
        void Add(int v) { if (list.All(c => Math.Abs(c - v) > 48)) list.Add(v); }
        foreach (int b in order.Skip(1).Take(3))
            if (hist[b] >= total * 0.15) Add((int)(sum[b] / hist[b]));
        Add(250);
        Add(8);
        return list;
    }

    /// <summary>Gutter colours to try (blue, green, red): the commonest border colour, a second common one, then white and black.</summary>
    static List<(int B, int G, int R)> ColorCandidates(byte[] px, int w, int h)
    {
        // 3 bits a channel: 512 bins.
        var hist = new int[512];
        var sb = new long[512]; var sg = new long[512]; var sr = new long[512];
        int total = 0;
        foreach (int i in Border(w, h))
        {
            int o = i * 4;
            int bin = (px[o] >> 5) << 6 | (px[o + 1] >> 5) << 3 | px[o + 2] >> 5;
            hist[bin]++; sb[bin] += px[o]; sg[bin] += px[o + 1]; sr[bin] += px[o + 2];
            total++;
        }
        (int, int, int) Mean(int bin) => ((int)(sb[bin] / hist[bin]), (int)(sg[bin] / hist[bin]), (int)(sr[bin] / hist[bin]));
        var order = Enumerable.Range(0, 512).Where(i => hist[i] > 0).OrderByDescending(i => hist[i]).ToList();
        var list = new List<(int B, int G, int R)>();
        void Add((int B, int G, int R) c)
        {
            if (list.All(o => Math.Max(Math.Abs(o.B - c.B), Math.Max(Math.Abs(o.G - c.G), Math.Abs(o.R - c.R))) > 48)) list.Add(c);
        }
        if (order.Count > 0) Add(Mean(order[0]));
        foreach (int b in order.Skip(1).Take(3))
            if (hist[b] >= total * 0.15) Add(Mean(b));
        Add((250, 250, 250));
        Add((8, 8, 8));
        return list;
    }

    /// <summary>The region shrunk to its content (rows and columns at its edges that are gutter go).</summary>
    static Box Trim(Grid g, Box b)
    {
        int x0 = b.X, y0 = b.Y, x1 = b.X + b.W, y1 = b.Y + b.H;
        while (y0 < y1 && g.Ink(x0, y0, x1, y0 + 1) <= g.Allowed(x1 - x0)) y0++;
        while (y1 > y0 && g.Ink(x0, y1 - 1, x1, y1) <= g.Allowed(x1 - x0)) y1--;
        while (x0 < x1 && g.Ink(x0, y0, x0 + 1, y1) <= g.Allowed(y1 - y0)) x0++;
        while (x1 > x0 && g.Ink(x1 - 1, y0, x1, y1) <= g.Allowed(y1 - y0)) x1--;
        return new Box(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>The gutters (runs of empty rows, or columns) strictly inside a region, as (start, end) pairs.</summary>
    static List<(int Start, int End)> Gutters(Grid g, Box b, bool rows)
    {
        var list = new List<(int, int)>();
        int length = rows ? b.H : b.W, across = rows ? b.W : b.H;
        int minGap = Math.Max(2, (int)Math.Round((rows ? g.Height : g.Width) * 0.008));
        int allowed = g.Allowed(across);
        int start = -1;
        for (int i = 0; i <= length; i++)
        {
            bool empty = i < length && (rows ? g.Ink(b.X, b.Y + i, b.X + b.W, b.Y + i + 1) : g.Ink(b.X + i, b.Y, b.X + i + 1, b.Y + b.H)) <= allowed;
            if (empty) { if (start < 0) start = i; continue; }
            if (start > 0 && i < length && i - start >= minGap) list.Add((start, i)); // not touching the region's edges
            start = -1;
        }
        return list;
    }

    static void Cut(Grid g, Box b, int depth, bool rtl, List<Box> leaves)
    {
        if (b.W < 4 || b.H < 4) return;
        if (depth < 10)
        {
            // Tiers first (rows), then panels within a tier (columns).
            foreach (bool rows in new[] { true, false })
            {
                var gaps = Gutters(g, b, rows);
                if (gaps.Count == 0) continue;
                var pieces = new List<Box>();
                int from = 0;
                foreach (var (s, e) in gaps.Append(((rows ? b.H : b.W), 0)))
                {
                    var piece = rows ? new Box(b.X, b.Y + from, b.W, s - from) : new Box(b.X + from, b.Y, s - from, b.H);
                    piece = Trim(g, piece);
                    if (piece.W > 0 && piece.H > 0) pieces.Add(piece);
                    from = e;
                }
                if (!rows && rtl) pieces.Reverse();
                if (pieces.Count < 2) continue;
                foreach (var p in pieces) Cut(g, p, depth + 1, rtl, leaves);
                return;
            }
        }
        leaves.Add(b);
    }

    /// <summary>
    /// When no panels are found: the page split into reading-order tiles (a grid of up to 3 × 3, 2 – 6 tiles) whose
    /// shape best matches the view, overlapping a little, so the camera still has somewhere to go. Rows top to bottom,
    /// tiles in a row in the reading direction.
    /// </summary>
    public static List<PanelRect> Tiles(double pageW, double pageH, double viewW, double viewH, bool rightToLeft)
    {
        double pageAspect = Math.Max(0.05, pageW) / Math.Max(0.05, pageH);
        double viewAspect = Math.Max(1, viewW) / Math.Max(1, viewH);
        int bestR = 2, bestC = 1;
        double best = double.MaxValue;
        for (int r = 1; r <= 3; r++)
            for (int c = 1; c <= 3; c++)
            {
                int n = r * c;
                if (n < 2 || n > 6) continue;
                double tileAspect = pageAspect * r / c;
                double score = Math.Abs(Math.Log(tileAspect / viewAspect)) + 0.15 * n;
                if (score < best - 1e-9) { best = score; bestR = r; bestC = c; }
            }
        const double overlap = 0.04;
        var list = new List<PanelRect>(bestR * bestC);
        for (int r = 0; r < bestR; r++)
            for (int k = 0; k < bestC; k++)
            {
                int c = rightToLeft ? bestC - 1 - k : k;
                double x0 = Math.Max(0, c / (double)bestC - overlap / 2), x1 = Math.Min(1, (c + 1) / (double)bestC + overlap / 2);
                double y0 = Math.Max(0, r / (double)bestR - overlap / 2), y1 = Math.Min(1, (r + 1) / (double)bestR + overlap / 2);
                list.Add(new PanelRect(x0, y0, x1 - x0, y1 - y0));
            }
        return list;
    }

    /// <summary>Drops specks and merges slivers into the nearest panel (keeping the reading order of the rest).</summary>
    static List<Box> Clean(List<Box> leaves, int w, int h)
    {
        double page = (double)w * h;
        var list = leaves.Where(b => b.Area >= page * 0.004 && b.W >= w * 0.04 && b.H >= h * 0.025).ToList();
        while (list.Count > 1)
        {
            int small = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Area < page * 0.03 || list[i].W < w * 0.08 || list[i].H < h * 0.05) { small = i; break; }
            if (small < 0) break;
            var s = list[small];
            int near = -1;
            double best = double.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                if (i == small) continue;
                var o = list[i];
                double dx = Math.Max(0, Math.Max(o.X - (s.X + s.W), s.X - (o.X + o.W)));
                double dy = Math.Max(0, Math.Max(o.Y - (s.Y + s.H), s.Y - (o.Y + o.H)));
                double d = dx * dx + dy * dy;
                if (d < best) { best = d; near = i; }
            }
            var n = list[near];
            int x0 = Math.Min(s.X, n.X), y0 = Math.Min(s.Y, n.Y);
            list[near] = new Box(x0, y0, Math.Max(s.X + s.W, n.X + n.W) - x0, Math.Max(s.Y + s.H, n.Y + n.H) - y0);
            list.RemoveAt(small);
        }
        return list;
    }

    // ───────── cache ─────────

    /// <summary>One line per page for the cache file: "3|0.0100,0.0200,0.4800,0.3000;…" (an empty list for "whole page").</summary>
    public static string Serialize(int page, IReadOnlyList<PanelRect> panels) =>
        page.ToString(CultureInfo.InvariantCulture) + "|" + string.Join(";", panels.Select(p => string.Join(",", new[] { p.X, p.Y, p.W, p.H }.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)))));

    public static bool TryParse(string line, out int page, out List<PanelRect> panels)
    {
        page = -1;
        panels = new();
        var bar = line.IndexOf('|');
        if (bar <= 0 || !int.TryParse(line[..bar], NumberStyles.Integer, CultureInfo.InvariantCulture, out page)) return false;
        foreach (var part in line[(bar + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = part.Split(',');
            if (v.Length != 4) return false;
            var d = new double[4];
            for (int i = 0; i < 4; i++) if (!double.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d[i])) return false;
            panels.Add(new PanelRect(d[0], d[1], d[2], d[3]));
        }
        return true;
    }
}

/// <summary>The camera of the guided view: where to look for a panel, and the easing that moves it there.</summary>
public static class GuidedCamera
{
    /// <summary>The most a panel is enlarged (a tiny panel stays readable, not pixelated).</summary>
    public const double MaxZoom = 5;

    /// <summary>
    /// The zoom (1 = the page as laid out) and offset that centre <paramref name="panel"/> (in layout units of a page
    /// <paramref name="pageW"/> × <paramref name="pageH"/> placed at <paramref name="pageX"/>, <paramref name="pageY"/>)
    /// in a <paramref name="viewW"/> × <paramref name="viewH"/> view, with <paramref name="margin"/> around it.
    /// </summary>
    public static (double Zoom, double OffsetX, double OffsetY) Frame(PanelRect panel, double pageX, double pageY, double pageW, double pageH, double viewW, double viewH, double margin = 16)
    {
        double rx = pageX + panel.X * pageW, ry = pageY + panel.Y * pageH, rw = Math.Max(1, panel.W * pageW), rh = Math.Max(1, panel.H * pageH);
        double z = Math.Min(Math.Max(1, viewW - 2 * margin) / rw, Math.Max(1, viewH - 2 * margin) / rh);
        z = Math.Clamp(z, 0.1, MaxZoom);
        return (z, viewW / 2 - (rx + rw / 2) * z, viewH / 2 - (ry + rh / 2) * z);
    }

    /// <summary>Slow in, slow out (cubic): film-like camera moves.</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    /// <summary>How long a move takes: longer for a longer trip (250 – 650 ms).</summary>
    public static double DurationMs(double fromZoom, double toZoom, double distance, double viewDiagonal)
    {
        double trip = distance / Math.Max(1, viewDiagonal) + Math.Abs(Math.Log(Math.Max(0.01, toZoom) / Math.Max(0.01, fromZoom)));
        return Math.Clamp(260 + trip * 260, 250, 650);
    }

    // ───── cinematic moves ─────

    /// <summary>A camera move's base length (Reader › Aa › Camera): gentle 900, normal 750, quick 600 ms.</summary>
    public const double DefaultMoveMs = 750, MinMoveMs = 600, MaxMoveMs = 900;

    public static double ClampMoveMs(double ms) => double.IsFinite(ms) && ms > 0 ? Math.Clamp(ms, MinMoveMs, MaxMoveMs) : DefaultMoveMs;

    /// <summary>Slow in, slow out (sine): the camera eases off the mark and settles without a jolt.</summary>
    public static double EaseSine(double t) => -(Math.Cos(Math.PI * Math.Clamp(t, 0, 1)) - 1) / 2;

    /// <summary>
    /// How many screens the camera travels between two shots: the distance between their centres (layout units) seen at
    /// the closer of the two zooms, over the view's diagonal, plus how much the zoom changes.
    /// </summary>
    public static double Screens(double z0, double z1, double centreDistance, double viewDiagonal) =>
        centreDistance * Math.Max(Math.Max(0.01, z0), Math.Max(0.01, z1)) / Math.Max(1, viewDiagonal);

    /// <summary>A cinematic move's length: the base time, a little shorter for a nudge and longer for a long trip.</summary>
    public static double CinematicMs(double baseMs, double screens, double fromZoom, double toZoom)
    {
        double zoomTrip = Math.Abs(Math.Log(Math.Max(0.01, toZoom) / Math.Max(0.01, fromZoom)));
        double k = Math.Clamp(0.8 + 0.3 * (screens + zoomTrip), 0.8, 1.35);
        return ClampMoveMs(baseMs) * k;
    }

    /// <summary>
    /// The "dolly": how far the camera pulls back halfway through a move between distant panels (0 = straight across,
    /// up to 0.4 = 40 % wider), so you see where you're going.
    /// </summary>
    public static double DollyPull(double screens) => Math.Clamp((screens - 0.6) * 0.25, 0, 0.4);

    /// <summary>
    /// The zoom part-way through a move (<paramref name="e"/> eased 0 – 1): even in log space (zooming in and out feel the
    /// same), pulled back by <paramref name="pull"/> in the middle, never wider than <paramref name="minZoom"/> (the whole page).
    /// </summary>
    public static double DollyZoom(double z0, double z1, double pull, double e, double minZoom = 1)
    {
        z0 = Math.Max(0.01, z0); z1 = Math.Max(0.01, z1);
        e = Math.Clamp(e, 0, 1);
        double z = Math.Exp(Math.Log(z0) + (Math.Log(z1) - Math.Log(z0)) * e) * (1 - Math.Clamp(pull, 0, 0.9) * Math.Sin(Math.PI * e));
        return Math.Max(z, Math.Min(minZoom, Math.Min(z0, z1)));
    }

    /// <summary>How long the slow "Ken Burns" drift on a big panel lasts.</summary>
    public const double DriftMs = 9000;

    /// <summary>A panel big enough for the drift: a fifth of the page or more (a splash, a wide establishing shot).</summary>
    public static bool WantsDrift(PanelRect panel) => panel.W * panel.H >= 0.2;

    /// <summary>
    /// The drift at <paramref name="t"/> (0 – 1): a zoom factor (up to 4.5 % closer) and a shift of the centre in layout
    /// units (a little along the reading direction and up), on the panel's <paramref name="panelW"/> × <paramref name="panelH"/>.
    /// </summary>
    public static (double Zoom, double Dx, double Dy) Drift(double t, double panelW, double panelH, bool rtl)
    {
        double e = EaseSine(t);
        return (1 + 0.045 * e, (rtl ? -1 : 1) * 0.015 * panelW * e, -0.01 * panelH * e);
    }

    /// <summary>What "next" does in the guided view: the next panel of the page, or (past the last) the next page.</summary>
    public static (int Panel, int PageStep) Step(int panel, int panelCount, int direction)
    {
        int count = Math.Max(1, panelCount);
        int next = panel + direction;
        if (next >= count) return (0, 1);
        if (next < 0) return (-1, -1); // -1: the previous page's last panel
        return (next, 0);
    }

    // ───── motion policy and the Aa diagnostic ─────

    /// <summary>
    /// How the camera moves: only Arctolite's own switches decide. Animations off: cuts. Reduce motion on: quick fades.
    /// Otherwise it glides, whatever Windows' "Animation effects" or the battery say (battery saver only lowers the
    /// frame rate, see <see cref="FrameIntervalMs"/>).
    /// </summary>
    public static GuidedMotion MotionFor(bool animationsOn, bool reduceMotion) =>
        !animationsOn ? GuidedMotion.Cut : reduceMotion ? GuidedMotion.Fade : GuidedMotion.Glide;

    /// <summary>The least time between camera frames: about 30 a second on battery saver, else every frame.</summary>
    public static double FrameIntervalMs(bool lowPower) => lowPower ? 1000.0 / 30 : 0;

    /// <summary>The slow drift on big panels runs with gliding moves and the drift switch on (battery saver too).</summary>
    public static bool DriftAllowed(GuidedMotion motion, bool driftOn) => driftOn && motion == GuidedMotion.Glide;

    /// <summary>One line for Reader › Aa: is the guided view on, what it found on this page, and whether the camera moves (and if not, why).</summary>
    public static string Describe(bool guided, bool finding, int frames, bool tiled, GuidedMotion motion, bool lowPower)
    {
        if (!guided) return "Guided view is off: whole pages. Turn it on with the Guided view button at the top, or press G.";
        if (finding) return "Guided view: finding the panels on this page…";
        string what = tiled
            ? $"Guided view: no panel borders found on this page, so it's shown in {frames} parts"
            : $"Guided view: {frames} panels on this page";
        return what + motion switch
        {
            GuidedMotion.Cut => " · camera paused because animations are off in Arctolite's Settings › Animations (moves are instant cuts)",
            GuidedMotion.Fade => " · camera paused because Reduce motion is on in Arctolite's Settings › Animations (panels change with a quick fade)",
            _ => lowPower ? " · camera running (battery saver: fewer frames a second)" : " · camera running",
        };
    }
}

/// <summary>How the guided view's camera gets from shot to shot.</summary>
public enum GuidedMotion { Glide, Fade, Cut }

