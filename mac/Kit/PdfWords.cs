using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite;

/// <summary>A page's text, and where each of its characters is (fractions of the page as it's looked at, 0,0 top left; empty boxes for characters that aren't drawn). One box per character.</summary>
public sealed record PdfPageText(string Text, Rect[] Boxes) { public static readonly PdfPageText None = new("", []); }
/// <summary>A link on a page: to an address, or to a page of this document (from 0; <see cref="Top"/>: how far down it, 0 – 1).</summary>
public sealed record PdfLink(Rect Box, string? Url, int Page, double Top);
/// <summary>A line of the document's own table of contents (<see cref="Page"/> -1: a heading that goes nowhere).</summary>
public sealed record PdfHeading(string Title, int Depth, int Page, double Top);

/// <summary>
/// What's on a PDF's pages, read by macOS itself (PDFKit): words and where they are, links, the table of contents; pages
/// drawn a piece at a time, with their notes and filled-in form fields; and printing the document. Nothing here ever
/// writes to the file. Safe from any thread, one call at a time; reading a page's words never waits for drawing one.
/// </summary>
public sealed unsafe partial class Pdf
{
    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static partial Mac.CGRect SendGetRect(nint o, nint s);
    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static partial Mac.CGRect SendGetRect(nint o, nint s, nint a);
    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static partial Mac.CGSize SendGetPoint(nint o, nint s);

    readonly Lock _words = new(); nint _kit; string? _password; bool _kitTried, _closed; readonly Dictionary<int, bool> _notes = new();

    /// <summary>PDFKit's own view of the file (opened when it's first needed; call holding the lock, in a pool).</summary>
    nint Kit()
    {
        if (_kitTried || _closed) return _kit; _kitTried = true; Mac.Load("PDFKit");
        _kit = OpenKit(); _own.Clear(); TurnKit(); return _kit;
    }
    readonly Dictionary<int, int> _own = new();
    /// <summary>PDFKit turns the pages too (from each page's own turn, so it can be done again).</summary>
    void TurnKit() { if (_kit == 0 || _turned is not { } t) return; Mac.Pool(() => { int n = (int)Mac.Send(_kit, Mac.S("pageCount")); for (int i = 0; i < n; i++) { int q = t(i); if (q == 0 && !_own.ContainsKey(i)) continue; var p = Mac.Send(_kit, Mac.S("pageAtIndex:"), i); if (p == 0) continue; if (!_own.TryGetValue(i, out int own)) _own[i] = own = (int)Mac.Send(p, Mac.S("rotation")); Mac.Send(p, Mac.S("setRotation:"), (own + q * 90) % 360); } return 0; }); }
    nint OpenKit()
    {
        var d = Mac.Send(Mac.Send(Mac.C("PDFDocument"), Mac.S("alloc")), Mac.S("initWithURL:"), Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(Path.GetFullPath(_path))));
        if (d != 0 && _password is { } p) Mac.Send(d, Mac.S("unlockWithPassword:"), Mac.Str(p)); return d;
    }
    void CloseWords() { lock (_words) { _closed = true; if (_kit != 0) Mac.Send(_kit, Mac.S("release")); _kit = 0; } }
    T Read<T>(T none, Func<nint, T> f) { lock (_words) { if (_closed) return none; return Mac.Pool(() => { var k = Kit(); if (k == 0) return none; try { return f(k); } catch (Exception e) { Log.Warn("PDF: " + e.GetType().Name); return none; } }); } }
    T ReadPage<T>(int index, T none, Func<nint, nint, T> f) => index < 0 ? none : Read(none, k => index < Mac.Send(k, Mac.S("pageCount")) && Mac.Send(k, Mac.S("pageAtIndex:"), index) is var p && p != 0 ? f(k, p) : none);

    string? Fact(string key) => Read<string?>(null, k => Mac.Send(k, Mac.S("documentAttributes")) is var d && d != 0 && Mac.Send(d, Mac.S("objectForKey:"), Mac.Str(key)) is var v && v != 0 && (byte)Mac.Send(v, Mac.S("isKindOfClass:"), Mac.C("NSString")) != 0 ? Mac.Text(v).Trim() is { Length: > 0 } t ? t : null : null);
    /// <summary>What the document calls itself and who wrote it (null when it doesn't say).</summary>
    public string? Title => Fact("Title");
    public string? Author => Fact("Author");
    /// <summary>What its owner allows (a password can forbid printing and copying).</summary>
    public bool AllowsPrinting => Read(false, k => (byte)Mac.Send(k, Mac.S("allowsPrinting")) != 0);
    public bool AllowsCopying => Read(false, k => (byte)Mac.Send(k, Mac.S("allowsCopying")) != 0);

    /// <summary>Points on a page (before it's turned, from the bottom left) to fractions of the page as it's looked at.</summary>
    static Rect Seen(Mac.CGRect r, Mac.CGRect box, int turn)
    {
        Point At(double x, double y) { double u = (x - box.X) / box.W, v = 1 - (y - box.Y) / box.H; return turn switch { 1 => new(1 - v, u), 2 => new(1 - u, 1 - v), 3 => new(v, 1 - u), _ => new(u, v) }; }
        Point a = At(r.X, r.Y), b = At(r.X + r.W, r.Y + r.H); return new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
    }
    static (Mac.CGRect Box, int Turn) Shape(nint page) => (SendGetRect(page, Mac.S("boundsForBox:"), 1), (((int)Mac.Send(page, Mac.S("rotation")) / 90 % 4) + 4) % 4);
    static bool Fine(Mac.CGRect r) => double.IsFinite(r.X + r.Y + r.W + r.H) && r.W > 0 && r.H > 0;

    /// <summary>A page's words. Line ends are spaces, so a phrase over two lines is found. <paramref name="boxes"/> false: only the text (much quicker, for searching).</summary>
    public PdfPageText TextOf(int index, bool boxes = true) => ReadPage(index, PdfPageText.None, (_, p) =>
    {
        var s = Mac.Send(p, Mac.S("string")); if (s == 0) return PdfPageText.None; int n = (int)Math.Min(Mac.Send(s, Mac.S("length")), 2_000_000); if (n == 0) return PdfPageText.None;
        var chars = new char[n]; fixed (char* c = chars) GetCharacters(s, Mac.S("getCharacters:range:"), (nint)c, 0, n);
        if (!boxes) { for (int i = 0; i < n; i++) if (char.IsWhiteSpace(chars[i]) || char.IsControl(chars[i])) chars[i] = ' '; return new PdfPageText(new string(chars), []); }
        var (box, turn) = Shape(p); if (!Fine(box)) return PdfPageText.None; var at = new Rect[n]; var ask = Mac.S("characterBoundsAtIndex:"); int have = (int)Math.Min(n, Mac.Send(p, Mac.S("numberOfCharacters")));
        // PDFKit gives a letter's place by a number that leaves out the line ends it put into the text itself, so it falls
        // behind by one with most lines. At the start of each line the letter is asked for the slow, sure way to see by how much.
        var pick = Mac.S("selectionForRange:"); var on = Mac.S("boundsForPage:"); Mac.CGRect Sure(int i) => Mac.Send(p, pick, i, 1) is var sel && sel != 0 ? SendGetRect(sel, on, p) : default; Mac.CGRect Quick(int i) => i >= 0 && i < have ? SendGetRect(p, ask, i) : default;
        int behind = 0; bool look = true, slow = false;
        for (int i = 0; i < n; i++)
        {
            if (char.IsWhiteSpace(chars[i]) || char.IsControl(chars[i])) { if (chars[i] is '\n' or '\r') look = true; chars[i] = ' '; continue; }
            if (look)
            {
                look = false; slow = false; var t = Sure(i); if (Fine(t)) { bool Is(int k) => Quick(i - k) is var q && Fine(q) && Math.Abs(q.X - t.X) < 1.5 && Math.Abs(q.Y + q.H / 2 - t.Y - t.H / 2) < Math.Max(q.H, t.H) * 0.7; int found = -1; for (int k = behind; found < 0 && k <= behind + 3; k++) if (Is(k)) found = k; for (int k = behind - 1; found < 0 && k >= Math.Max(0, behind - 3); k--) if (Is(k)) found = k; if (found < 0) slow = true; else behind = found; }
            }
            if ((slow ? Sure(i) : Quick(i - behind)) is var r && Fine(r)) at[i] = Seen(r, box, turn);
        }
        return new PdfPageText(new string(chars), at);
    });
    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static partial void GetCharacters(nint o, nint s, nint into, nint from, nint count);

    static bool Is(nint o, string cls) => o != 0 && Mac.C(cls) is var c && c != 0 && (byte)Mac.Send(o, Mac.S("isKindOfClass:"), c) != 0;
    (int Page, double Top) Target(nint kit, nint dest)
    {
        if (dest == 0) return (-1, 0); var page = Mac.Send(dest, Mac.S("page")); if (page == 0) return (-1, 0); var i = Mac.Send(kit, Mac.S("indexForPage:"), page); if (i < 0 || i >= Mac.Send(kit, Mac.S("pageCount"))) return (-1, 0);
        var at = SendGetPoint(dest, Mac.S("point")); var (box, turn) = Shape(page); if (!Fine(box) || !(Math.Abs(at.W) < 1e6 && Math.Abs(at.H) < 1e6)) return ((int)i, 0); // (a huge number is PDFKit's "not said")
        return ((int)i, Math.Clamp(Seen(new Mac.CGRect { X = at.W, Y = at.H }, box, turn).Top, 0, 1));
    }
    /// <summary>Where a link or a heading goes: its own destination, or what its action says.</summary>
    (string? Url, int Page, double Top) Goes(nint kit, nint o)
    {
        var (page, top) = Target(kit, Mac.Send(o, Mac.S("destination"))); if (page >= 0) return (null, page, top);
        var a = Mac.Send(o, Mac.S("action")); if (Is(a, "PDFActionGoTo")) { (page, top) = Target(kit, Mac.Send(a, Mac.S("destination"))); return (null, page, top); }
        return Is(a, "PDFActionURL") && Mac.Send(a, Mac.S("URL")) is var u && u != 0 ? (Mac.Text(Mac.Send(u, Mac.S("absoluteString"))), -1, 0) : (null, -1, 0);
    }

    /// <summary>The links on a page.</summary>
    public List<PdfLink> LinksOf(int index) => ReadPage(index, new List<PdfLink>(), (k, p) =>
    {
        var list = new List<PdfLink>(); var (box, turn) = Shape(p); if (!Fine(box)) return list;
        foreach (var a in Mac.Each(Mac.Send(p, Mac.S("annotations"))))
        {
            if (list.Count >= 2000) break; if (Mac.Text(Mac.Send(a, Mac.S("type"))) != "Link") continue; var (url, page, top) = Goes(k, a); if (url is null && page < 0) continue;
            if (SendGetRect(a, Mac.S("bounds")) is var r && Fine(r)) list.Add(new PdfLink(Seen(r, box, turn), url, page, top));
        }
        return list;
    });

    /// <summary>The document's own table of contents, in order (empty when it has none).</summary>
    public List<PdfHeading> Outline() => Read(new List<PdfHeading>(), k =>
    {
        var list = new List<PdfHeading>(); var root = Mac.Send(k, Mac.S("outlineRoot"));
        void Walk(nint o, int depth)
        {
            if (o == 0 || depth > 12) return;
            for (nint i = 0, n = Mac.Send(o, Mac.S("numberOfChildren")); i < n && list.Count < 20_000; i++)
            {
                var c = Mac.Send(o, Mac.S("childAtIndex:"), i); if (c == 0) continue; var title = Mac.Text(Mac.Send(c, Mac.S("label"))).Trim(); var (_, page, top) = Goes(k, c);
                if (title.Length > 0) list.Add(new PdfHeading(title.Length > 400 ? title[..400] : title, depth, page, top)); Walk(c, depth + 1);
            }
        }
        Walk(root, 0); return list;
    });

    /// <summary>Notes, stamps, drawings or form fields are laid over the page (links don't count).</summary>
    bool HasNotes(int index) { lock (_words) { if (_notes.TryGetValue(index, out var known)) return known; return _notes[index] = ReadPage(index, false, (_, p) => Mac.Each(Mac.Send(p, Mac.S("annotations"))).Any(a => Mac.Text(Mac.Send(a, Mac.S("type"))) is not ("Link" or "Popup"))); } }

    /// <summary>
    /// Draws one piece of a page: <paramref name="part"/> in pixels of the page drawn <paramref name="scale"/> pixels to the
    /// point (so a page can be looked at from very near without a picture of all of it), notes and form fields too.
    /// <paramref name="map"/>: 256 bytes every colour value goes through (dark pages). Null when it can't be drawn.
    /// </summary>
    public Bitmap? Tile(int index, double scale, PixelRect part, byte[]? map = null)
    {
        int w = part.Width, h = part.Height; if (w <= 0 || h <= 0 || (long)w * h > MaxPixels || !(scale > 0) || !double.IsFinite(scale)) return null;
        bool notes = HasNotes(index); if (notes) lock (_words) return Paint(null);
        lock (_one) return Paint(Page(index));
        Bitmap? Paint((nint Page, Mac.CGRect Box, int Turn)? own)
        {
            if (own is { Page: 0 }) return null; nuint bytes = (nuint)w * (nuint)h * 4; var data = (byte*)NativeMemory.Alloc(bytes); nint space = 0, c = 0;
            try
            {
                NativeMemory.Fill(data, bytes, 255); space = CGColorSpaceCreateDeviceRGB(); c = CGBitmapContextCreate((nint)data, w, h, 8, w * 4, space, 6 | 2 << 12); if (c == 0) return null; CGContextSetInterpolationQuality(c, 3);
                // The piece's bottom left becomes the origin (CoreGraphics counts upwards), then points.
                bool drawn = Mac.Pool(() =>
                {
                    if (own is { } o)
                    {
                        var b = o.Box; double pw = o.Turn % 2 == 0 ? b.W : b.H, ph = o.Turn % 2 == 0 ? b.H : b.W; CGContextTranslateCTM(c, -part.X, part.Y + h - ph * scale); CGContextScaleCTM(c, scale, scale);
                        if (o.Turn == 1) { CGContextTranslateCTM(c, 0, ph); CGContextRotateCTM(c, -Math.PI / 2); } else if (o.Turn == 2) { CGContextTranslateCTM(c, pw, ph); CGContextRotateCTM(c, Math.PI); } else if (o.Turn == 3) { CGContextTranslateCTM(c, pw, 0); CGContextRotateCTM(c, Math.PI / 2); }
                        CGContextTranslateCTM(c, -b.X, -b.Y); CGContextClipToRect(c, b); CGContextDrawPDFPage(c, o.Page); return true;
                    }
                    var k = _closed ? 0 : Kit(); if (k == 0) return false; var page = Mac.Send(k, Mac.S("pageAtIndex:"), index); if (page == 0) return false; var (box, turn) = Shape(page); double tall = turn % 2 == 0 ? box.H : box.W;
                    CGContextTranslateCTM(c, -part.X, part.Y + h - tall * scale); CGContextScaleCTM(c, scale, scale); Mac.Send(page, Mac.S("drawWithBox:toContext:"), 1, c); return true;
                });
                if (!drawn) return null;
                if (map is { Length: 256 }) fixed (byte* m = map) for (nuint i = 0; i < bytes; i += 4) { data[i] = m[data[i]]; data[i + 1] = m[data[i + 1]]; data[i + 2] = m[data[i + 2]]; }
                return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)data, new PixelSize(w, h), new Vector(96, 96), w * 4);
            }
            catch (Exception e) { Log.Warn("PDF page: " + e.GetType().Name); return null; }
            finally { if (c != 0) CGContextRelease(c); if (space != 0) CGColorSpaceRelease(space); NativeMemory.Free(data); }
        }
    }

    /// <summary>macOS' own print sheet for this document, on a window. False when it can't be shown (as in the off-screen checks).</summary>
    public bool Print(string title, Window on)
    {
        if (Mac.Quiet || MacApp.Headless || on.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSWindow: not 0 } h) return false;
        return Mac.Pool(() => { Mac.Load("PDFKit"); return Print(Filled(OpenKit()), title, h.NSWindow); });
    }
}
