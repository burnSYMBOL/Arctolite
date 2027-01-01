using System.Buffers.Binary;
using System.Text;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// Microsoft's Ink Serialized Format, which board files keep their ink in (strokes.isf), read and written as Windows'
/// own ink does, so a board goes back and forth between the two. Follows the format as WPF writes it
/// (github.com/dotnet/wpf, MIT licence; see THIRD-PARTY-NOTICES).
/// <para>A file is a size, then tagged blocks: ids of custom values, the pens used, what each stroke's points and values
/// are, a scale, and the strokes. Coordinates are whole hundredths of a millimetre; each column of numbers is packed
/// as second differences in one of eight variable-length codes, or in a fixed number of bits.</para>
/// </summary>
static class Isf
{
    public const double FromHimetric = 0.03779527559055118;
    const double ToHimetric = 26.458333333333332;
    /// <summary>Which layer a stroke is on (as text), the one value of its own the whiteboard stores with ink.</summary>
    static readonly Guid LayerId = new("6f1b2c7e-3a54-4d0f-9b8e-2c5a7d41e9a3");
    // Windows also stores these two as values of their own beside the pen's; they say nothing new.
    static readonly Guid HighlighterId = new(Convert.FromHexString("1A5E30CE080EE3458CDCE40BB4506F21")), TipId = new(Convert.FromHexString("31C7263579EE8849B93E70D92F8907ED"));
    static readonly Guid TipTransformId = new("4b63bc16-7bc4-4fd2-95da-acff4775732d");

    // Block tags.
    const int GuidTable = 1, PenTable = 2, PenBlock = 3, ShapeTable = 4, ShapeBlock = 5, Buttons = 6, PenIndex = 9, StrokeBlock = 10, ValueList = 11, PointValue = 12, ShapeIndex = 13;
    const int TransformTable = 15, Transform = 16, TransformIndex = 23, MetricTable = 24, MetricBlock = 25, MetricIndex = 26, Fraction = 27, DoubleTransforms = 31;
    // Known values: 50 and up. Custom ones: 100 and up, by their place in the id table.
    const int Known = 50, Pressure = 56, PenStyle = 67, Colour = 68, Width = 69, Height = 70, Tip = 71, Flags = 72, Transparency = 80, FitError = 81, Raster = 87, Custom = 100;
    /// <summary>The sizes of the known values that have a fixed one (0: a size is written).</summary>
    static ReadOnlySpan<byte> KnownSizes => [4, 4, 4, 4, 8, 4, 2, 2, 2, 4, 4, 4, 4, 4, 2, 2, 2, 2, 4, 4, 4, 1, 4, 4, 0, 0, 20, 12, 16, 2, 1, 4, 0, 4, 4, 4, 4, 4];
    const int FitToCurve = 1, IgnorePressure = 4, Smooth = 16;

    // ───────── writing ─────────

    public readonly record struct Item(InkShape Shape, string? Layer, IReadOnlyList<InkExtra> Extras);

    public static byte[] Write(IReadOnlyList<Item> strokes)
    {
        var body = new ByteWriter();
        if (strokes.Count > 0)
        {
            var ids = new List<Guid>();
            int TagOf(InkExtra e) { if (e.Tag is > 0 and < Custom) return e.Tag; int i = ids.IndexOf(e.Id); if (i < 0) { i = ids.Count; ids.Add(e.Id); } return Custom + i; }
            var pens = new List<byte[]>(); var penAt = new Dictionary<DrawingAttributes, int>(); var shapes = new List<byte[]>(); var shapeAt = new Dictionary<string, int>();
            var uses = new (int Pen, int Shape)[strokes.Count];
            for (int i = 0; i < strokes.Count; i++)
            {
                var s = strokes[i];
                if (!penAt.TryGetValue(s.Shape.Look, out int pen)) { penAt[s.Shape.Look] = pen = pens.Count; pens.Add(WritePen(s.Shape.Look, TagOf)); }
                var d = new ByteWriter();
                if (HasPressure(s.Shape)) d.Var(Pressure);
                if (s.Layer is not null || s.Extras.Count > 0) d.Var(ValueList);
                if (s.Layer is not null) d.Var(TagOf(new InkExtra(0, LayerId, [])));
                foreach (var e in s.Extras) d.Var(TagOf(e));
                var bytes = d.ToArray(); var key = Convert.ToHexString(bytes);
                if (!shapeAt.TryGetValue(key, out int at)) { shapeAt[key] = at = shapes.Count; shapes.Add(bytes); }
                uses[i] = (pen, at);
            }
            if (ids.Count > 0) { body.Var(GuidTable); body.Var(ids.Count * 16); foreach (var g in ids) body.Bytes(g.ToByteArray()); }
            Table(PenBlock, PenTable, pens);
            if (shapes.Count > 1 || shapes[0].Length > 0) Table(ShapeBlock, ShapeTable, shapes);
            // The scale: none (once as a float, once as a double, as Windows writes it).
            body.Bytes([Transform + 1, 0, 0, 0x80, 0x3F, DoubleTransforms, 9, Transform + 1, 0, 0, 0, 0, 0, 0, 0xF0, 0x3F]);
            int penNow = 0, shapeNow = 0;
            for (int i = 0; i < strokes.Count; i++)
            {
                if (uses[i].Pen != penNow) { body.Var(PenIndex); body.Var(penNow = uses[i].Pen); }
                if (uses[i].Shape != shapeNow) { body.Var(ShapeIndex); body.Var(shapeNow = uses[i].Shape); }
                var b = strokes[i].Shape.Encoded ??= WriteStroke(strokes[i]);
                body.Var(StrokeBlock); body.Var(b.Length); body.Bytes(b);
            }
        }
        var all = new ByteWriter();
        all.Var(0); all.Var(body.Length); all.Bytes(body.Span);
        return all.ToArray();

        void Table(int one, int many, List<byte[]> blocks)
        {
            var t = new ByteWriter();
            foreach (var b in blocks) { t.Var(b.Length); t.Bytes(b); }
            if (blocks.Count == 1) body.Var(one); else { body.Var(many); body.Var(t.Length); }
            body.Bytes(t.Span);
        }
    }

    static bool HasPressure(InkShape s) { foreach (var p in s.Points) if (p.Pressure != 0.5f) return true; return false; }

    static byte[] WriteStroke(Item s)
    {
        var pts = s.Shape.Points;
        var w = new ByteWriter();
        var col = new int[pts.Length];
        w.Var(pts.Length);
        for (int i = 0; i < col.Length; i++) col[i] = Whole(pts[i].X * ToHimetric);
        Pack(col, w);
        for (int i = 0; i < col.Length; i++) col[i] = Whole(pts[i].Y * ToHimetric);
        Pack(col, w);
        if (HasPressure(s.Shape)) { for (int i = 0; i < col.Length; i++) col[i] = Math.Clamp((int)MathF.Round(pts[i].Pressure * 1023), 0, 1023); Pack(col, w); }
        if (s.Layer is { } layer) { var text = Encoding.Unicode.GetBytes(layer); var v = new byte[text.Length + 2]; v[0] = 8; text.CopyTo(v, 2); Value(w, Custom, v); }
        foreach (var e in s.Extras) Value(w, e.Tag is > 0 and < Custom ? e.Tag : Custom, e.Data);
        return w.ToArray();
        static int Whole(double v) => (int)Math.Clamp(Math.Round(v), -int.MaxValue, int.MaxValue);
    }

    /// <summary>A stored value: bare when its size is known, else its size and a byte that says "not packed".</summary>
    static void Value(ByteWriter w, int tag, byte[] data)
    {
        if (tag >= Known && tag - Known < KnownSizes.Length && KnownSizes[tag - Known] == data.Length && data.Length > 0) { w.Bytes(data); return; }
        w.Var(data.Length); w.Byte(0); w.Bytes(data);
    }

    static byte[] WritePen(DrawingAttributes a, Func<InkExtra, int> tagOf)
    {
        var w = new ByteWriter();
        w.Var(Flags); w.Var(Smooth | (a.FitToCurve ? FitToCurve : 0) | (a.IgnorePressure ? IgnorePressure : 0));
        var c = a.Color;
        if (c.R != 0 || c.G != 0 || c.B != 0) { w.Var(Colour); w.Var(c.R | c.G << 8 | c.B << 16); }
        if (c.A != 255) { w.Var(Transparency); w.Var(255 - c.A); }
        if (a.IsHighlighter) { w.Var(Raster); w.Bytes([9, 0, 0, 0]); }
        Size(Width, a.Width); Size(Height, a.Height);
        if (a.StylusTip == StylusTip.Rectangle) { w.Var(Tip); w.Var(1); Value(TipId, [3, 0, 0, 0, 0, 0]); }
        if (a.IsHighlighter) Value(HighlighterId, [11, 0, 0xFF, 0xFF]);
        foreach (var e in a.Extras) { int t = tagOf(e); w.Var(t); Isf.Value(w, t, e.Data); }
        return w.ToArray();

        void Value(Guid id, byte[] data) { w.Var(tagOf(new InkExtra(0, id, data))); Isf.Value(w, Custom, data); }
        void Size(int tag, double v)
        {
            v = Math.Clamp(v * ToHimetric, 0, int.MaxValue / 2);
            double whole = Math.Round(v); var part = (short)Math.Round((v - whole) * 1000);
            w.Var(tag); w.Var((int)whole);
            if (part != 0) { w.Var(Fraction); w.Var(2); w.Byte(0); w.Byte((byte)part); w.Byte((byte)(part >> 8)); }
        }
    }

    // ───────── reading ─────────

    /// <summary>
    /// Reads ink. Whole is false when part of it couldn't be read: the strokes that could are there, and the file must
    /// not be written over with them.
    /// </summary>
    public static (List<Stroke> Strokes, bool Whole) Read(byte[] data)
    {
        var strokes = new List<Stroke>(); bool whole = true;
        var ids = new List<Guid>(); var pens = new List<DrawingAttributes>(); var shapes = new List<List<int>>(); var metrics = new List<(int Min, int Max)>();
        var transforms = new List<Matrix>();
        int pen = 0, shape = 0, metric = 0, transform = 0;
        Guid IdOf(int tag) => tag >= Custom && tag - Custom < ids.Count ? ids[tag - Custom] : Guid.Empty;
        try
        {
            var r = new ByteReader(data);
            if (r.Var() != 0) return (strokes, false);
            int size = r.Var();
            if (size > r.Left) { whole = false; size = r.Left; }
            r = r.Part(size);
            while (r.Left > 0)
            {
                int tag = r.Var();
                switch (tag)
                {
                    case 0: for (int i = 0; i < 4; i++) r.Signed(); break;
                    case PenIndex: pen = r.Var(); break;
                    case ShapeIndex: shape = r.Var(); break;
                    case MetricIndex: metric = r.Var(); break;
                    case TransformIndex: transform = r.Var(); break;
                    case >= Transform and <= Transform + 5: transforms.Clear(); transforms.Add(ReadTransform(tag, ref r, false)); break;
                    case >= Known and < Known + 38: Skip(tag, ref r); break;
                    case >= Custom: Skip(tag, ref r); break;
                    default:
                        var b = r.Part(r.Var());
                        switch (tag)
                        {
                            case GuidTable: while (b.Left >= 16) ids.Add(new Guid(b.Bytes(16))); break;
                            case PenBlock: pens.Add(ReadPen(b, IdOf)); break;
                            case PenTable: while (b.Left > 0) pens.Add(ReadPen(b.Part(b.Var()), IdOf)); break;
                            case ShapeBlock: shapes.Add(ReadShape(b)); break;
                            case ShapeTable: while (b.Left > 0) shapes.Add(ReadShape(b.Part(b.Var()))); break;
                            case TransformTable: transforms.Clear(); while (b.Left > 0) transforms.Add(ReadTransform(b.Var(), ref b, false)); break;
                            case DoubleTransforms: for (int i = 0; b.Left > 0; i++) { var m = ReadTransform(b.Var(), ref b, true); if (i < transforms.Count) transforms[i] = m; else transforms.Add(m); } break;
                            case MetricBlock: metrics.Clear(); metrics.Add(ReadMetric(b)); break;
                            case MetricTable: metrics.Clear(); while (b.Left > 0) metrics.Add(ReadMetric(b.Part(b.Var()))); break;
                            case StrokeBlock:
                                try
                                {
                                    var m = (transform < transforms.Count ? transforms[transform] : Matrix.Identity) * Matrix.CreateScale(FromHimetric, FromHimetric);
                                    if (ReadStroke(b, shape < shapes.Count ? shapes[shape] : [], pen < pens.Count ? pens[pen] : new DrawingAttributes(), m, metric < metrics.Count ? metrics[metric] : (0, 1023), IdOf) is { } s) strokes.Add(s);
                                }
                                catch (Exception ex) when (ex is not OutOfMemoryException) { whole = false; }
                                break;
                        }
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { whole = false; }
        return (strokes, whole);
    }

    static void Skip(int tag, ref ByteReader r) => ReadValue(tag, ref r);

    /// <summary>A stored value, unpacked.</summary>
    static byte[] ReadValue(int tag, ref ByteReader r)
    {
        if (tag >= Known && tag - Known < KnownSizes.Length && KnownSizes[tag - Known] is > 0 and var fix) return r.Bytes(fix).ToArray();
        return UnpackValue(r.Bytes(r.Var() + 1));
    }

    static List<int> ReadShape(ByteReader b) { var l = new List<int>(); while (b.Left > 0) l.Add(b.Var()); return l; }

    static (int Min, int Max) ReadMetric(ByteReader b)
    {
        var found = (Min: 0, Max: 1023);
        while (b.Left > 0) { int tag = b.Var(); var e = b.Part(b.Var()); if (tag == Pressure && e.Left > 1) { int lo = e.Signed(), hi = e.Signed(); if (hi > lo) found = (lo, hi); } }
        return found;
    }

    static Matrix ReadTransform(int tag, ref ByteReader r, bool doubles)
    {
        if (tag == Transform + 3) { double a = r.Var() / 100.0 * Math.PI / 180; return new Matrix(Math.Cos(a), Math.Sin(a), -Math.Sin(a), Math.Cos(a), 0, 0); }
        int n = tag switch { Transform + 1 => 1, Transform + 2 or Transform + 4 => 2, Transform + 5 => 4, _ => 6 };
        Span<double> v = stackalloc double[6];
        for (int i = 0; i < n; i++) v[i] = doubles ? BinaryPrimitives.ReadDoubleLittleEndian(r.Bytes(8)) : BinaryPrimitives.ReadSingleLittleEndian(r.Bytes(4));
        return tag switch
        {
            Transform + 1 => new Matrix(v[0], 0, 0, v[0], 0, 0), Transform + 2 => new Matrix(v[0], 0, 0, v[1], 0, 0), Transform + 4 => new Matrix(1, 0, 0, 1, v[0], v[1]),
            Transform + 5 => new Matrix(v[0], 0, 0, v[1], v[2], v[3]), _ => new Matrix(v[0], v[1], v[2], v[3], v[4], v[5]),
        };
    }

    static DrawingAttributes ReadPen(ByteReader b, Func<int, Guid> idOf)
    {
        double w = 25, h = 25; bool hasW = false, hasH = false, rect = false, highlighter = false; int flags = 0, rgb = 0, clear = 0;
        var extras = new List<InkExtra>();
        while (b.Left > 0)
        {
            int tag = b.Var();
            switch (tag)
            {
                case Tip: rect = b.Var() == 1; break;
                case PenStyle or FitError: b.Var(); break;
                case Flags: flags = b.Var(); break;
                case Colour: rgb = b.Var(); break;
                case Transparency: clear = b.Var(); break;
                case Raster: highlighter = b.Bytes(4)[0] == 9; break;
                case Width or Height:
                    double v = b.Var();
                    if (b.Left > 0) { var ahead = b; if (ahead.Var() == Fraction) { var part = UnpackValue(ahead.Bytes(ahead.Var() + 1)); if (part.Length >= 2) v += BinaryPrimitives.ReadInt16LittleEndian(part) / 1000.0; b = ahead; } }
                    if (tag == Width) { w = v; hasW = true; } else { h = v; hasH = true; }
                    break;
                default:
                    var data = ReadValue(tag, ref b); var id = idOf(tag);
                    if (id != HighlighterId && id != TipId && (tag < Custom || id != Guid.Empty)) extras.Add(new InkExtra(tag < Custom ? tag : 0, id, data));
                    break;
            }
        }
        if (!rect && hasW && !hasH) h = w;
        static double Size(double v) => v == 0 ? DrawingAttributes.DefaultSize : Math.Clamp(v * FromHimetric, DrawingAttributes.MinSize, DrawingAttributes.MaxSize);
        return new DrawingAttributes
        {
            Color = Color.FromArgb((byte)(clear > 0 ? Math.Clamp(255 - clear, 0, 255) : 255), (byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16)), Width = Size(w), Height = Size(h),
            FitToCurve = (flags & FitToCurve) != 0, IgnorePressure = (flags & IgnorePressure) != 0, IsHighlighter = highlighter, StylusTip = rect ? StylusTip.Rectangle : StylusTip.Ellipse,
            Extras = extras.Count == 0 ? Array.Empty<InkExtra>() : extras,
        };
    }

    static Stroke? ReadStroke(ByteReader b, List<int> shape, DrawingAttributes pen, Matrix m, (int Min, int Max) metric, Func<int, Guid> idOf)
    {
        int n = b.Var();
        if (n == 0) return null;
        // A point takes at least three bits; anything claiming more is damaged (and would ask for all the memory).
        if (n > b.Left * 8L) throw new InvalidDataException();
        int[] x = new int[n], y = new int[n]; int[]? p = null;
        Unpack(ref b, x); Unpack(ref b, y);
        int at = 0, buttons = 0;
        for (; at < shape.Count && shape[at] != ValueList; at++)
        {
            if (shape[at] == Buttons) { buttons = at + 1 < shape.Count ? shape[at + 1] : 0; at += buttons + 1; continue; }
            var col = new int[n];
            Unpack(ref b, col);
            if (shape[at] == Pressure) p = col;
        }
        if (buttons > 0) b.Bytes((int)((buttons * (long)n + 7) / 8));
        string? layer = null; var extras = new List<InkExtra>();
        void Take(int tag, byte[] v)
        {
            var id = idOf(tag);
            if (id == LayerId) { if (v.Length >= 2 && v[0] == 8 && v[1] == 0) layer = Encoding.Unicode.GetString(v, 2, v.Length - 2); }
            else if (tag < Custom || id != Guid.Empty) extras.Add(new InkExtra(tag < Custom ? tag : 0, id, v));
        }
        for (at++; at < shape.Count && b.Left > 0; at++) Take(shape[at], ReadValue(shape[at], ref b));
        while (b.Left > 0) { int tag = b.Var(); if (tag == PointValue) break; Take(tag, ReadValue(tag, ref b)); }
        var pts = new InkPoint[n];
        double span = metric.Max - metric.Min;
        for (int i = 0; i < n; i++)
            pts[i] = new InkPoint(x[i] * m.M11 + y[i] * m.M21 + m.M31, x[i] * m.M12 + y[i] * m.M22 + m.M32, p is null ? 0.5f : (float)Math.Clamp((p[i] - metric.Min) / span, 0, 1));
        return new Stroke(new InkShape(pts, pen), layer) { Extras = extras.Count == 0 ? Array.Empty<InkExtra>() : extras };
    }

    // ───────── columns of numbers ─────────

    /// <summary>The eight codes: how many bits a number takes after a prefix of 0, 1, 2 … ones.</summary>
    static readonly byte[][] Codes =
    [
        [0, 1, 2, 4, 6, 8, 12, 16, 24, 32], [0, 1, 1, 2, 4, 8, 12, 16, 24, 32], [0, 1, 1, 1, 2, 4, 8, 14, 22, 32], [0, 2, 2, 3, 5, 8, 12, 16, 24, 32],
        [0, 3, 4, 5, 8, 12, 16, 24, 32], [0, 4, 6, 8, 12, 16, 24, 32], [0, 6, 8, 12, 16, 24, 32], [0, 7, 8, 12, 16, 24, 32],
    ];
    /// <summary>The smallest number each prefix stands for.</summary>
    static readonly long[][] Firsts = Codes.Select(c => { var m = new long[c.Length]; long at = 1; for (int i = 1; i < c.Length; i++) { m[i] = at; at += 1L << (c[i] - 1); } return m; }).ToArray();
    static ReadOnlySpan<double> Spread => [1, 1, 1, 4, 9, 16, 36, 49];

    static void Pack(int[] v, ByteWriter w)
    {
        int start = w.Length;
        if (v.Length >= 3)
        {
            // The code that suits how much the second differences spread.
            double sum = 0;
            for (int i = 2; i < v.Length; i++) { double d = (long)v[i] + v[i - 2] - 2L * v[i - 1]; sum += d * d; }
            sum *= 0.205625 / (v.Length - 1.0);
            int k = 6;
            while (k > 1 && !(sum > Spread[k])) k--;
            byte[] bits = Codes[k + 1]; var first = Firsts[k + 1];
            w.Byte((byte)(0x80 | (k + 1)));
            var o = new BitWriter(w);
            long d1 = 0, d2 = 0; bool fits = true;
            foreach (int x in v)
            {
                long d = x + d2 - 2 * d1, a = Math.Abs(d);
                d2 = d1; d1 = x;
                if (a > int.MaxValue) { fits = false; break; }
                if (a == 0) { o.Write(0, 1); continue; }
                int n = 1;
                while (n < bits.Length - 1 && a >= first[n + 1]) n++;
                o.Write((1UL << (n + 1)) - 2, n + 1);
                o.Write((ulong)((a - first[n]) << 1 | (d < 0 ? 1L : 0)), bits[n]);
            }
            if (fits && w.Length - start - 1 >> 2 <= v.Length) return;
            w.Cut(start);
        }
        // Few or wild numbers: each in as many bits as the largest needs.
        int most = 0;
        foreach (int x in v) most = Math.Max(most, x == int.MinValue ? int.MaxValue : Math.Abs(x));
        int size = 33 - System.Numerics.BitOperations.LeadingZeroCount((uint)most);
        w.Byte((byte)(size & 31));
        var plain = new BitWriter(w);
        foreach (int x in v) plain.Write((uint)x & (size == 32 ? uint.MaxValue : (1u << size) - 1), size);
    }

    static void Unpack(ref ByteReader r, int[] to)
    {
        int algo = r.Byte();
        long d1 = 0, d2 = 0;
        int Next(long d) { long x = d - d2 + 2 * d1; d2 = d1; d1 = x; return (int)x; }
        if ((algo & 0xC0) == 0x80)
        {
            int k = algo & 31;
            if (k >= Codes.Length) throw new InvalidDataException();
            byte[] bits = Codes[k]; var first = Firsts[k];
            var b = new BitReader(r.Rest);
            static long Number(ref BitReader b, byte[] bits, long[] first, out bool wide)
            {
                int n = 0;
                wide = false;
                while (b.Read(1) == 1) if (++n > bits.Length) throw new InvalidDataException();
                if (n == 0) return 0;
                if (n == bits.Length) { wide = true; return 0; }
                long v = (long)b.Read(bits[n]), a = (v >> 1) + first[n];
                return (v & 1) != 0 ? -a : a;
            }
            for (int i = 0; i < to.Length; i++)
            {
                long d = Number(ref b, bits, first, out bool wide);
                if (wide) { long high = Number(ref b, bits, first, out _), low = Number(ref b, bits, first, out _); d = high >> 1 << 32 | (low & uint.MaxValue); if ((high & 1) != 0) d = -d; }
                to[i] = Next(d);
            }
            r.Bytes(b.Used);
            return;
        }
        if ((algo & 0xC0) != 0) throw new InvalidDataException();
        int size = (algo & 31) == 0 ? 32 : algo & 31, at = 0; bool diff = (algo & 32) != 0;
        // (Windows counts the bits of every number, the two written ahead as well.)
        if (diff) { for (; at < Math.Min(2, to.Length); at++) to[at] = Next(r.Signed()); }
        var f = new BitReader(r.Rest);
        for (; at < to.Length; at++) { int v = (int)((uint)f.Read(size) << (32 - size)) >> (32 - size); to[at] = diff ? Next(v) : v; }
        r.Bytes(Math.Min(r.Left, (int)((to.Length * (long)size + 7) >> 3)));
    }

    /// <summary>A packed value: in fixed-width pieces, or as repeats of what came before.</summary>
    static byte[] UnpackValue(ReadOnlySpan<byte> d)
    {
        if (d.Length < 2) return [];
        int algo = d[0]; d = d[1..];
        if ((algo & 0x80) != 0) return Repeats(d);
        int item = (algo & 0x40) != 0 ? 4 : (algo & 0x20) != 0 ? 2 : 1, i = item == 4 ? algo & 63 : algo & 31, bits, pad = 0;
        ReadOnlySpan<byte> starts = [0, 1, 9, 13, 16, 18, 20, 22, 24];
        if (i == 0) bits = 8;
        else if (i < 24) { bits = 1; while (i >= starts[bits + 1]) bits++; pad = i - starts[bits]; }
        else bits = i - 16;
        if (bits is < 1 or > 32) throw new InvalidDataException();
        int n = Math.Max(0, d.Length * 8 / bits - pad);
        var o = new byte[n * item]; var b = new BitReader(d);
        for (int k = 0; k < n; k++)
        {
            uint v = (uint)b.Read(bits);
            if (item == 4) { v = (uint)((int)(v << (32 - bits)) >> (32 - bits)); BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(k * 4), v); }
            else if (item == 2) BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(k * 2), (ushort)v);
            else o[k] = (byte)v;
        }
        return o;
    }

    static byte[] Repeats(ReadOnlySpan<byte> d)
    {
        const int Ring = 4069, Mask = 4068, Longest = 16;
        var o = new List<byte>(); var ring = new byte[Ring]; int at = Ring - Longest, flags = 0, i = 0;
        void Put(byte b) { o.Add(b); ring[at] = b; at = (at + 1) & Mask; }
        while (i < d.Length)
        {
            byte b = d[i++];
            flags >>= 1;
            if ((flags & 256) == 0) { flags = b | 0xFF00; if (i >= d.Length) break; b = d[i++]; }
            if ((flags & 1) != 0) { Put(b); continue; }
            if (i >= d.Length) break;
            int c = d[i++], from = (c & 0xF0) << 4 | b, count = (c & 15) + 2;
            for (int k = 0; k <= count; k++) Put(ring[(from + k) & Mask]);
        }
        return o.ToArray();
    }

    // ───────── bytes and bits ─────────

    sealed class ByteWriter
    {
        byte[] _b = new byte[64];
        public int Length { get; private set; }
        public ReadOnlySpan<byte> Span => _b.AsSpan(0, Length);
        public void Byte(byte v) { if (Length == _b.Length) Array.Resize(ref _b, Length * 2); _b[Length++] = v; }
        public void Bytes(ReadOnlySpan<byte> v) { if (Length + v.Length > _b.Length) Array.Resize(ref _b, Math.Max(_b.Length * 2, Length + v.Length)); v.CopyTo(_b.AsSpan(Length)); Length += v.Length; }
        public void Var(int v) { uint u = (uint)v; while (u >= 0x80) { Byte((byte)(u | 0x80)); u >>= 7; } Byte((byte)u); }
        public void Cut(int length) => Length = length;
        /// <summary>Adds bits to the last byte (its lowest <paramref name="free"/> are free).</summary>
        public void Or(byte v) => _b[Length - 1] |= v;
        public byte[] ToArray() => Span.ToArray();
    }

    struct BitWriter(ByteWriter w)
    {
        int _free;
        public void Write(ulong v, int n)
        {
            while (n > 0)
            {
                if (_free == 0) { w.Byte(0); _free = 8; }
                int k = Math.Min(n, _free);
                w.Or((byte)((v >> (n - k) & ((1UL << k) - 1)) << (_free - k)));
                n -= k; _free -= k;
            }
        }
    }

    ref struct ByteReader(ReadOnlySpan<byte> d)
    {
        ReadOnlySpan<byte> _d = d;
        public readonly int Left => _d.Length;
        public readonly ReadOnlySpan<byte> Rest => _d;
        public byte Byte() => Bytes(1)[0];
        public ReadOnlySpan<byte> Bytes(int n) { if (n < 0 || n > _d.Length) throw new InvalidDataException(); var b = _d[..n]; _d = _d[n..]; return b; }
        public ByteReader Part(int n) => new(Bytes(n));
        public int Var() { uint v = 0; for (int s = 0; ; s += 7) { byte b = Byte(); if (s > 28) throw new InvalidDataException(); v |= (uint)(b & 0x7F) << s; if (b < 0x80) return v <= int.MaxValue ? (int)v : throw new InvalidDataException(); } }
        public int Signed() { uint v = 0; for (int s = 0; ; s += 7) { byte b = Byte(); if (s > 28) throw new InvalidDataException(); v |= (uint)(b & 0x7F) << s; if (b < 0x80) break; } int a = (int)(v >> 1); return (v & 1) != 0 ? -a : a; }
    }

    ref struct BitReader(ReadOnlySpan<byte> d)
    {
        readonly ReadOnlySpan<byte> _d = d;
        int _bit;
        public readonly int Used => (_bit + 7) >> 3;
        public ulong Read(int n)
        {
            ulong v = 0;
            while (n > 0)
            {
                int i = _bit >> 3, left = 8 - (_bit & 7), k = Math.Min(n, left);
                if (i >= _d.Length) throw new InvalidDataException();
                v = v << k | (uint)(_d[i] >> (left - k) & ((1 << k) - 1));
                n -= k; _bit += k;
            }
            return v;
        }
    }
}
