namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>
/// An outline beyond the four plain ones: figures in a square from 0 to 1, stretched to the item. The first figure is the
/// outline itself (what a line stops at), later ones are drawn on top of it, such as a cylinder's rim.
/// </summary>
/// <param name="Stand">The plain outline an app that doesn't know this one draws.</param>
/// <param name="Inside">Where text fits: left, top, right and bottom, from 0 to 1.</param>
public sealed record BoardForm(string Id, string Name, BoardShape Stand, (double L, double T, double R, double B) Inside, IReadOnlyList<((double X, double Y)[] Points, bool Closed)> Figures);

/// <summary>The shapes of the shape list.</summary>
public static class BoardForms
{
    public static readonly IReadOnlyList<BoardForm> All =
    [
        One("triangle", "Triangle", (.25, .45, .75, .97), (.5, 0), (1, 1), (0, 1)),
        One("right-triangle", "Right triangle", (.06, .5, .6, .96), (0, 0), (1, 1), (0, 1)),
        One("parallelogram", "Parallelogram", (.2, .04, .8, .96), (.2, 0), (1, 0), (.8, 1), (0, 1)),
        One("trapezoid", "Trapezoid", (.18, .04, .82, .96), (.18, 0), (.82, 0), (1, 1), (0, 1)),
        Regular("pentagon", "Pentagon", 5, (.15, .25, .85, .95)),
        One("hexagon", "Hexagon", (.15, .06, .85, .94), (.22, 0), (.78, 0), (1, .5), (.78, 1), (.22, 1), (0, .5)),
        One("octagon", "Octagon", (.1, .08, .9, .92), (.29, 0), (.71, 0), (1, .29), (1, .71), (.71, 1), (.29, 1), (0, .71), (0, .29)),
        Star(),
        One("arrow", "Block arrow", (.04, .27, .82, .73), (0, .25), (.62, .25), (.62, 0), (1, .5), (.62, 1), (.62, .75), (0, .75)),
        One("arrow-both", "Two-way arrow", (.18, .27, .82, .73), (0, .5), (.28, 0), (.28, .25), (.72, .25), (.72, 0), (1, .5), (.72, 1), (.72, .75), (.28, .75), (.28, 1)),
        One("chevron", "Chevron", (.26, .06, .78, .94), (0, 0), (.76, 0), (1, .5), (.76, 1), (0, 1), (.24, .5)),
        One("plus", "Cross", (.06, .34, .94, .66), (.33, 0), (.67, 0), (.67, .33), (1, .33), (1, .67), (.67, .67), (.67, 1), (.33, 1), (.33, .67), (0, .67), (0, .33), (.33, .33)),
        new("speech", "Speech bubble", BoardShape.Rounded, (.04, .04, .96, .74), [(Speech(), true)]),
        new("cloud", "Cloud", BoardShape.Ellipse, (.17, .26, .83, .8), [(Cloud(), true)]),
        new("cylinder", "Cylinder", BoardShape.Rounded, (.04, .28, .96, .9), [(Cylinder(), true), (Arc(.5, .13, .5, .13, 0, 180, 32), false)]),
        new("document", "Document", BoardShape.Rectangle, (.04, .04, .96, .8), [(Document(), true)]),
        new("heart", "Heart", BoardShape.Ellipse, (.2, .2, .8, .62), [(Heart(), true)]),
        One("tag", "Label", (.2, .05, .96, .95), (.2, 0), (1, 0), (1, 1), (.2, 1), (0, .5)),
    ];

    public static BoardForm? Find(string? id) => id is null ? null : All.FirstOrDefault(f => f.Id == id);

    static BoardForm One(string id, string name, (double, double, double, double) inside, params (double X, double Y)[] pts) => new(id, name, BoardShape.Rectangle, inside, [(pts, true)]);
    static BoardForm Regular(string id, string name, int n, (double, double, double, double) inside) => One(id, name, inside, Fill(Enumerable.Range(0, n).Select(i => (Math.Sin(i * 2 * Math.PI / n), -Math.Cos(i * 2 * Math.PI / n)))));
    static BoardForm Star() => new("star", "Star", BoardShape.Ellipse, (.28, .36, .72, .74), [(Fill(Enumerable.Range(0, 10).Select(i => { double r = i % 2 == 0 ? 1 : 0.42, a = i * Math.PI / 5; return (r * Math.Sin(a), -r * Math.Cos(a)); })), true)]);

    /// <summary>Stretches points so that they reach all four sides.</summary>
    static (double X, double Y)[] Fill(IEnumerable<(double X, double Y)> pts)
    {
        var p = pts.ToArray(); double l = p.Min(q => q.X), r = p.Max(q => q.X), t = p.Min(q => q.Y), b = p.Max(q => q.Y);
        return p.Select(q => ((q.X - l) / (r - l), (q.Y - t) / (b - t))).ToArray();
    }
    /// <summary>Part of an ellipse (degrees, clockwise on screen from the right).</summary>
    static (double X, double Y)[] Arc(double cx, double cy, double rx, double ry, double from, double to, int n) =>
        Enumerable.Range(0, n + 1).Select(i => { double a = (from + (to - from) * i / n) * Math.PI / 180; return (cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)); }).ToArray();
    static (double X, double Y)[] Speech() => [.. Arc(.9, .13, .1, .13, -90, 0, 8), .. Arc(.9, .65, .1, .13, 0, 90, 8), (.42, .78), (.2, 1), (.24, .78), .. Arc(.1, .65, .1, .13, 90, 180, 8), .. Arc(.1, .13, .1, .13, 180, 270, 8)];
    static (double X, double Y)[] Cylinder() => [.. Arc(.5, .13, .5, .13, 180, 360, 32), .. Arc(.5, .87, .5, .13, 0, 180, 32)];
    static (double X, double Y)[] Document() => [(0, 0), (1, 0), .. Enumerable.Range(0, 33).Select(i => { double x = 1 - i / 32.0; return (x, .9 - .09 * Math.Sin(x * 2 * Math.PI)); })];
    static (double X, double Y)[] Cloud()
    {
        // The outside of a ring of puffs: for each direction, the furthest one.
        (double X, double Y, double R)[] puffs = [(.2, .62, .2), (.33, .36, .21), (.58, .28, .24), (.8, .5, .2), (.72, .7, .2), (.45, .74, .22), (.5, .5, .3)];
        return Fill(Enumerable.Range(0, 180).Select(i =>
        {
            double a = i * Math.PI / 90, ux = Math.Cos(a), uy = Math.Sin(a), far = 0;
            foreach (var (x, y, r) in puffs) { double dx = x - .5, dy = y - .52, along = dx * ux + dy * uy, off = dx * dx + dy * dy - along * along; if (off <= r * r) far = Math.Max(far, along + Math.Sqrt(r * r - off)); }
            return (ux * far, uy * far);
        }));
    }
    static (double X, double Y)[] Heart() => Fill(Enumerable.Range(0, 96).Select(i => { double t = i * Math.PI / 48; return (16 * Math.Pow(Math.Sin(t), 3), -(13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t))); }));
}

/// <summary>Turned items: where they reach and where a line meets them.</summary>
public static class BoardTurn
{
    public static (double X, double Y) About((double X, double Y) p, (double X, double Y) c, double degrees)
    {
        double a = degrees * Math.PI / 180, s = Math.Sin(a), k = Math.Cos(a), x = p.X - c.X, y = p.Y - c.Y;
        return (c.X + x * k - y * s, c.Y + x * s + y * k);
    }

    /// <summary>The upright rectangle around a turned one.</summary>
    public static BoardRect Around(BoardRect r, double degrees)
    {
        if (degrees == 0 || r.IsEmpty) return r;
        double a = degrees * Math.PI / 180, s = Math.Abs(Math.Sin(a)), k = Math.Abs(Math.Cos(a)), w = r.W * k + r.H * s, h = r.W * s + r.H * k;
        return new BoardRect(r.CenterX - w / 2, r.CenterY - h / 2, w, h);
    }

    /// <summary>An angle from −180 (not included) to 180; within a hair of a whole one it is that one.</summary>
    public static double Tidy(double degrees)
    {
        degrees %= 360; if (degrees <= -180) degrees += 360; else if (degrees > 180) degrees -= 360;
        return Math.Abs(degrees - Math.Round(degrees)) < 1e-6 ? Math.Round(degrees) + 0.0 : degrees;
    }

    /// <summary>An item's outline as points on the board.</summary>
    public static (double X, double Y)[] Outline(BoardItemData d, BoardRect box)
    {
        IEnumerable<(double X, double Y)> unit = d.Kind != BoardItemKind.Shape || d.IsTable ? Square : BoardForms.Find(d.Form) is { } f ? f.Figures[0].Points : d.Shape switch
        {
            BoardShape.Ellipse => Enumerable.Range(0, 64).Select(i => (.5 + .5 * Math.Cos(i * Math.PI / 32), .5 + .5 * Math.Sin(i * Math.PI / 32))),
            BoardShape.Diamond => [(.5, 0), (1, .5), (.5, 1), (0, .5)],
            _ => Square,
        };
        return unit.Select(p => About((box.X + p.X * box.W, box.Y + p.Y * box.H), (box.CenterX, box.CenterY), d.Turn)).ToArray();
    }
    static readonly (double X, double Y)[] Square = [(0, 0), (1, 0), (1, 1), (0, 1)];

    /// <summary>Moves a line's end from the box around an item to the item's own outline, along the way to its middle.</summary>
    public static (double X, double Y) Meet((double X, double Y) end, BoardItemData d, BoardRect box)
    {
        if (d.Turn == 0 && d.Form is null) return end;
        var o = Outline(d, box); double cx = box.CenterX, cy = box.CenterY, dx = end.X - cx, dy = end.Y - cy, best = -1;
        for (int i = 0; i < o.Length; i++)
        {
            // Where middle → end crosses this side (t along the way, u along the side).
            var (p, q) = (o[i], o[(i + 1) % o.Length]); double ex = q.X - p.X, ey = q.Y - p.Y, det = dx * -ey + dy * ex;
            if (Math.Abs(det) < 1e-12) continue;
            double t = ((p.X - cx) * -ey + (p.Y - cy) * ex) / det, u = (dx * (p.Y - cy) - dy * (p.X - cx)) / det;
            if (t > 0 && u >= -1e-9 && u <= 1 + 1e-9) best = Math.Max(best, t);
        }
        return best < 0 ? end : (cx + dx * Math.Min(best, 1.001), cy + dy * Math.Min(best, 1.001));
    }
}

/// <summary>A line shown while something is moved: it lines up with others here, or (<paramref name="Gap"/>) is as far away as they are from each other.</summary>
public readonly record struct SnapLine(bool Upright, double At, double From, double To, bool Gap = false);

/// <summary>Lining up: what a moved box snaps to, and Align and Distribute.</summary>
public static class BoardSnap
{
    /// <summary>How far to shift <paramref name="box"/> so that an edge or its middle lines up with another box (or the gaps come out equal), and the lines that say so.</summary>
    public static (double X, double Y, List<SnapLine> Lines) Near(BoardRect box, IReadOnlyList<BoardRect> others, double reach)
    {
        var lines = new List<SnapLine>();
        if (box.IsEmpty || others.Count == 0) return (0, 0, lines);
        double x = Best(box, others, reach, true), y = Best(box, others, reach, false);
        var at = new BoardRect(box.X + (double.IsNaN(x) ? 0 : x), box.Y + (double.IsNaN(y) ? 0 : y), box.W, box.H);
        if (!double.IsNaN(x)) Lines(at, others, true, lines);
        if (!double.IsNaN(y)) Lines(at, others, false, lines);
        return (double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y, lines);
    }

    /// <summary>The place nearest to <paramref name="at"/> that an edge being pulled should go to, and the line; null when nothing is near.</summary>
    public static (double At, SnapLine Line)? Edge(double at, bool upright, BoardRect box, IReadOnlyList<BoardRect> others, double reach)
    {
        (double, SnapLine)? found = null; double best = reach;
        foreach (var o in others) foreach (var v in Stops(o, upright)) if (Math.Abs(v - at) < best) { best = Math.Abs(v - at); found = (v, Joined(v, upright, box, o)); }
        return found;
    }

    static double[] Stops(BoardRect r, bool x) => x ? [r.X, r.CenterX, r.Right] : [r.Y, r.CenterY, r.Bottom];
    static SnapLine Joined(double at, bool x, BoardRect a, BoardRect b) => x ? new(true, at, Math.Min(a.Y, b.Y), Math.Max(a.Bottom, b.Bottom)) : new(false, at, Math.Min(a.X, b.X), Math.Max(a.Right, b.Right));

    static double Best(BoardRect box, IReadOnlyList<BoardRect> others, double reach, bool x)
    {
        double best = double.NaN; void Try(double by) { if (Math.Abs(by) <= reach && (double.IsNaN(best) || Math.Abs(by) < Math.Abs(best) - 1e-9)) best = by; }
        var mine = Stops(box, x);
        foreach (var o in others) foreach (var v in Stops(o, x)) foreach (var m in mine) Try(v - m);
        foreach (var (at, _, _) in Gaps(box, others, x)) Try(at - (x ? box.X : box.Y));
        return best;
    }

    /// <summary>Places where the box would be as far from its neighbours as they are from each other: its start there and the two gaps.</summary>
    static IEnumerable<(double Start, (double From, double To) One, (double From, double To) Two)> Gaps(BoardRect box, IReadOnlyList<BoardRect> others, bool x)
    {
        double A(BoardRect r) => x ? r.X : r.Y; double B(BoardRect r) => x ? r.Right : r.Bottom; double size = x ? box.W : box.H;
        var row = others.Where(o => x ? o.Y < box.Bottom && o.Bottom > box.Y : o.X < box.Right && o.Right > box.X).OrderBy(A).ToList();
        for (int i = 0; i + 1 < row.Count && i < 40; i++)
        {
            double a = B(row[i]), b = A(row[i + 1]), gap = b - a; if (gap <= 0) continue;
            if (gap > size) { double g = (gap - size) / 2; yield return (a + g, (a, a + g), (b - g, b)); }
            double after = B(row[i + 1]), before = A(row[i]);
            yield return (after + gap, (a, b), (after, after + gap));
            yield return (before - gap - size, (before - gap, before), (a, b));
        }
    }

    static void Lines(BoardRect at, IReadOnlyList<BoardRect> others, bool x, List<SnapLine> lines)
    {
        int had = lines.Count; const double same = 1e-6;
        foreach (var m in Stops(at, x))
        {
            SnapLine? line = null;
            foreach (var o in others) foreach (var v in Stops(o, x)) if (Math.Abs(v - m) < same) { var j = Joined(v, x, at, o); line = line is { } l ? l with { From = Math.Min(l.From, j.From), To = Math.Max(l.To, j.To) } : j; }
            if (line is { } f) lines.Add(f);
        }
        if (lines.Count > had) return;
        double mid = x ? at.CenterY : at.CenterX;
        foreach (var (start, one, two) in Gaps(at, others, x)) if (Math.Abs(start - (x ? at.X : at.Y)) < same) { lines.Add(new(!x, mid, one.From, one.To, true)); lines.Add(new(!x, mid, two.From, two.To, true)); return; }
    }

    public enum How { Left, Middle, Right, Top, Centre, Bottom, SpreadAcross, SpreadDown }

    /// <summary>How far each box moves to be lined up (against all of them together) or evenly spaced.</summary>
    public static (double X, double Y)[] Arrange(IReadOnlyList<BoardRect> boxes, How how)
    {
        var by = new (double X, double Y)[boxes.Count]; if (boxes.Count < 2) return by;
        var all = boxes.Aggregate(BoardRect.Empty, (a, b) => a.Union(b));
        if (how is How.SpreadAcross or How.SpreadDown)
        {
            bool x = how == How.SpreadAcross; if (boxes.Count < 3) return by;
            var order = Enumerable.Range(0, boxes.Count).OrderBy(i => x ? boxes[i].CenterX : boxes[i].CenterY).ToList();
            double gap = ((x ? all.W : all.H) - boxes.Sum(b => x ? b.W : b.H)) / (boxes.Count - 1), at = x ? all.X : all.Y;
            foreach (var i in order) { var b = boxes[i]; by[i] = x ? (at - b.X, 0) : (0, at - b.Y); at += (x ? b.W : b.H) + gap; }
            return by;
        }
        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            by[i] = how switch { How.Left => (all.X - b.X, 0), How.Middle => (all.CenterX - b.CenterX, 0), How.Right => (all.Right - b.Right, 0), How.Top => (0, all.Y - b.Y), How.Centre => (0, all.CenterY - b.CenterY), _ => (0, all.Bottom - b.Bottom) };
        }
        return by;
    }
}

/// <summary>
/// A table's text: a line for each row, a tab between cells, and a soft line break (U+2028) inside a cell, so that any
/// app that shows the item as a plain box still shows every word.
/// </summary>
public static class BoardTable
{
    public const char Soft = '\u2028';
    public const int MostRows = 100, MostCols = 30;

    /// <summary>The cells, always as many as the table has.</summary>
    public static string[][] Cells(BoardItemData d)
    {
        var rows = (d.Text ?? "").Replace("\r\n", "\n").Split('\n'); int c = d.Cols?.Length ?? 1, r = d.Rows?.Length ?? 1;
        return Enumerable.Range(0, r).Select(i => { var p = i < rows.Length ? rows[i].Split('\t') : []; return Enumerable.Range(0, c).Select(k => k < p.Length ? p[k].Replace(Soft, '\n') : "").ToArray(); }).ToArray();
    }
    public static string Text(IEnumerable<IEnumerable<string>> cells) => string.Join('\n', cells.Select(r => string.Join('\t', r.Select(c => c.Replace("\r\n", "\n").Replace('\t', ' ').Replace('\n', Soft)))));

    /// <summary>Where the columns and rows begin and end, in the item's own box from (0, 0).</summary>
    public static (double[] X, double[] Y) Lines(BoardItemData d, double w, double h) => (Sums(d.Cols!, w), Sums(d.Rows!, h));
    static double[] Sums(double[] parts, double size)
    {
        double all = parts.Sum(p => Math.Max(1e-6, p)), at = 0; var r = new double[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++) { at += Math.Max(1e-6, parts[i]) * size / all; r[i + 1] = at; }
        r[^1] = size; return r;
    }

    /// <summary>A table of its own size with these cells (as many columns as the longest row).</summary>
    public static BoardItemData Make(IReadOnlyList<string[]> cells, double cellW, double cellH, double font)
    {
        int cols = Math.Clamp(cells.Max(r => r.Length), 1, MostCols), rows = Math.Clamp(cells.Count, 1, MostRows);
        return new BoardItemData
        {
            Kind = BoardItemKind.Shape, Shape = BoardShape.Rectangle, W = cols * cellW, H = rows * cellH, FontSize = font, TextTop = true, HeadRow = rows > 1, Color = "#00FFFFFF", Stroke = "#FF8E8E93",
            Cols = Enumerable.Repeat(1.0, cols).ToArray(), Rows = Enumerable.Repeat(1.0, rows).ToArray(), Text = Text(cells.Take(rows).Select(r => Enumerable.Range(0, cols).Select(i => i < r.Length ? r[i] : ""))),
        };
    }

    /// <summary>Text from a spreadsheet: rows of cells, or null when it isn't a table.</summary>
    public static List<string[]>? FromText(string text)
    {
        var rows = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToList();
        return rows.Count <= MostRows && rows.All(r => r.Length is > 1 and <= MostCols) ? rows : null;
    }

    /// <summary>Adds (<paramref name="add"/>) or removes a row or column; the others keep their size. False when it can't.</summary>
    public static bool Change(BoardItemData d, bool row, int at, bool add)
    {
        if (!d.IsTable) return false;
        var cells = Cells(d).Select(r => r.ToList()).ToList(); var parts = (row ? d.Rows! : d.Cols!).ToList(); double size = row ? d.H : d.W, sum = parts.Sum();
        if (add ? parts.Count >= (row ? MostRows : MostCols) : parts.Count <= 1) return false;
        at = Math.Clamp(at, 0, add ? parts.Count : parts.Count - 1); double part;
        if (add)
        {
            part = parts[Math.Min(Math.Max(0, at - 1), parts.Count - 1)]; parts.Insert(at, part);
            if (row) cells.Insert(at, Enumerable.Repeat("", d.Cols!.Length).ToList()); else foreach (var r in cells) r.Insert(at, "");
            size *= (sum + part) / sum;
        }
        else
        {
            part = parts[at]; parts.RemoveAt(at); if (row) cells.RemoveAt(at); else foreach (var r in cells) r.RemoveAt(at);
            size *= (sum - part) / sum;
        }
        if (row) { d.Rows = parts.ToArray(); d.H = size; } else { d.Cols = parts.ToArray(); d.W = size; }
        d.Text = Text(cells); return true;
    }

    /// <summary>Makes a column or row (its number) wider or narrower by <paramref name="by"/>; the others keep their size.</summary>
    public static void Resize(BoardItemData d, bool row, int i, double by, double least)
    {
        var parts = (double[])(row ? d.Rows! : d.Cols!).Clone(); double size = row ? d.H : d.W, unit = size / parts.Sum(), now = parts[i] * unit, to = Math.Max(least, now + by);
        parts[i] = to / unit; if (row) { d.Rows = parts; d.H = size + to - now; } else { d.Cols = parts; d.W = size + to - now; }
    }
}

/// <summary>Lists in plain text: the marks are part of the text, so every app shows them.</summary>
public static class BoardLists
{
    public enum Kind { None, Dots, Numbers, Boxes }
    public const string Dot = "• ", Open = "☐ ", Done = "☑ ";

    static int Mark(string l, out Kind kind)
    {
        int i = 0; while (i < l.Length && l[i] == ' ') i++;
        string t = l[i..]; kind = Kind.None;
        if (t.StartsWith(Dot, StringComparison.Ordinal)) { kind = Kind.Dots; return i + 2; }
        if (t.StartsWith(Open, StringComparison.Ordinal) || t.StartsWith(Done, StringComparison.Ordinal)) { kind = Kind.Boxes; return i + 2; }
        int n = 0; while (n < t.Length && char.IsAsciiDigit(t[n])) n++;
        if (n is > 0 and < 5 && n + 1 < t.Length && t[n] == '.' && t[n + 1] == ' ') { kind = Kind.Numbers; return i + n + 2; }
        return 0;
    }

    /// <summary>What kind of list the text is (all its lines that aren't empty).</summary>
    public static Kind Of(string text)
    {
        Kind? k = null; foreach (var l in text.Split('\n')) { if (l.Trim().Length == 0) continue; Mark(l, out var m); if (k is null) k = m; else if (k != m) return Kind.None; }
        return k ?? Kind.None;
    }

    /// <summary>The text as a list of this kind (None takes the marks away). An empty text gets its first mark.</summary>
    public static string Set(string text, Kind kind)
    {
        int n = 0; var lines = text.Replace("\r\n", "\n").Split('\n');
        return string.Join('\n', lines.Select(l =>
        {
            int at = Mark(l, out var was); string rest = l[at..];
            if (rest.Trim().Length == 0 && lines.Length > 1 && at == 0) return l;
            return kind switch { Kind.Dots => Dot + rest, Kind.Numbers => $"{++n}. {rest}", Kind.Boxes => was == Kind.Boxes ? l : Open + rest, _ => rest };
        }));
    }

    /// <summary>Return was pressed at <paramref name="caret"/>: the text and caret with the list going on (an empty entry ends it), or null when it's no list.</summary>
    public static (string Text, int Caret)? Next(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length); int from = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1, to = text.IndexOf('\n', caret); if (to < 0) to = text.Length;
        string line = text[from..to]; int mark = Mark(line, out var kind); if (kind == Kind.None || caret - from < mark) return null;
        if (line[mark..].Trim().Length == 0) return (text[..from] + text[to..], from);
        string next = "\n" + (kind switch { Kind.Dots => Dot, Kind.Boxes => Open, _ => int.Parse(line[..(mark - 2)].Trim(), System.Globalization.CultureInfo.InvariantCulture) + 1 + ". " });
        var t = text[..caret] + next + text[caret..].TrimStart(' '); int at = caret + next.Length;
        // The numbers below go up by one.
        if (kind == Kind.Numbers)
        {
            int end = t.IndexOf('\n', at); if (end >= 0)
            {
                var below = t[(end + 1)..].Split('\n'); int n = int.Parse(next[1..^2], System.Globalization.CultureInfo.InvariantCulture);
                for (int i = 0; i < below.Length; i++) { int m = Mark(below[i], out var k); if (k != Kind.Numbers) break; below[i] = $"{++n}. {below[i][m..]}"; }
                t = t[..(end + 1)] + string.Join('\n', below);
            }
        }
        return (t, at);
    }

    /// <summary>Ticks or unticks the box of the line that holds character <paramref name="at"/>; null when it has none.</summary>
    public static string? Tick(string text, int at)
    {
        if (at < 0 || at > text.Length) return null; int from = at == 0 ? 0 : text.LastIndexOf('\n', Math.Min(at, text.Length) - 1) + 1;
        foreach (var (a, b) in new[] { (Open, Done), (Done, Open) }) if (string.CompareOrdinal(text, from, a, 0, a.Length) == 0) return text[..from] + b + text[(from + a.Length)..];
        return null;
    }
}
