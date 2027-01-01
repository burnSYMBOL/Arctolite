using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite;

/// <summary>
/// A PDF's pages as pictures, drawn by macOS itself (CoreGraphics). The file is read as it's needed, never as a whole,
/// and one page is in memory at a time. Safe from any thread; opening and drawing take time, so do them off the UI
/// thread (<see cref="OpenAsync"/>, <see cref="RenderAsync"/>). Notes and form fields laid over a page aren't drawn by
/// <see cref="Render"/>; <see cref="Tile"/> draws them. What's on a page (words, links, contents) is in PdfWords.cs.
/// </summary>
public sealed unsafe partial class Pdf : IDisposable
{
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [LibraryImport(CF)] private static partial nint CFURLCreateFromFileSystemRepresentation(nint a, byte[] path, nint length, byte folder);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentCreateWithURL(nint url);
    [LibraryImport(CG)] private static partial void CGPDFDocumentRelease(nint d);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetNumberOfPages(nint d);
    [LibraryImport(CG)] private static partial byte CGPDFDocumentIsUnlocked(nint d);
    [LibraryImport(CG)] private static partial byte CGPDFDocumentUnlockWithPassword(nint d, byte[] password);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetPage(nint d, nint number);
    [LibraryImport(CG)] private static partial Mac.CGRect CGPDFPageGetBoxRect(nint page, int box);
    [LibraryImport(CG)] private static partial int CGPDFPageGetRotationAngle(nint page);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(CG)] private static partial void CGColorSpaceRelease(nint c);
    [LibraryImport(CG)] private static partial nint CGBitmapContextCreate(nint data, nint w, nint h, nint bits, nint stride, nint space, uint info);
    [LibraryImport(CG)] private static partial void CGContextRelease(nint c);
    [LibraryImport(CG)] private static partial void CGContextTranslateCTM(nint c, double x, double y);
    [LibraryImport(CG)] private static partial void CGContextScaleCTM(nint c, double x, double y);
    [LibraryImport(CG)] private static partial void CGContextRotateCTM(nint c, double angle);
    [LibraryImport(CG)] private static partial void CGContextClipToRect(nint c, Mac.CGRect r);
    [LibraryImport(CG)] private static partial void CGContextSetInterpolationQuality(nint c, int q);
    [LibraryImport(CG)] private static partial void CGContextDrawPDFPage(nint c, nint page);

    /// <summary>The most pixels one page is drawn with (64 MB); larger requests are drawn smaller.</summary>
    public const int MaxPixels = 16_000_000;

    nint _doc; readonly Lock _one = new(); readonly string _path;
    Pdf(nint doc, string path) { _doc = doc; _path = path; }

    /// <summary>Opens a PDF; null when the file isn't there, isn't one or is broken. One with a password opens <see cref="Locked"/>.</summary>
    public static Pdf? Open(string path)
    {
        var p = System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path)); var url = CFURLCreateFromFileSystemRepresentation(0, p, p.Length, 0); if (url == 0) return null;
        try { if (!File.Exists(path)) return null; var d = CGPDFDocumentCreateWithURL(url); return d == 0 ? null : new Pdf(d, path); } finally { CFRelease(url); }
    }
    public static Task<Pdf?> OpenAsync(string path) => Task.Run(() => Open(path));

    /// <summary>It needs a password before anything can be read.</summary>
    public bool Locked { get { lock (_one) return _doc != 0 && CGPDFDocumentIsUnlocked(_doc) == 0; } }
    public bool Unlock(string password) { lock (_one) { bool ok = _doc != 0 && CGPDFDocumentUnlockWithPassword(_doc, System.Text.Encoding.UTF8.GetBytes(password + "\0")) != 0; if (ok) _password = password; return ok; } }
    /// <summary>The number of pages (0 while locked).</summary>
    public int Count { get { lock (_one) return _doc == 0 || CGPDFDocumentIsUnlocked(_doc) == 0 ? 0 : (int)Math.Clamp(CGPDFDocumentGetNumberOfPages(_doc), 0, 1_000_000); } }

    Func<int, int>? _turned;
    /// <summary>Pages turned by hand, as quarter turns to the right on top of the page's own; sizes, words, links and pictures follow. The file isn't changed.</summary>
    public void Turn(Func<int, int> quarters) { lock (_words) lock (_one) { _turned = quarters; TurnKit(); } }

    (nint Page, Mac.CGRect Box, int Turn) Page(int index)
    {
        if (_doc == 0 || index < 0) return default; var page = CGPDFDocumentGetPage(_doc, index + 1); if (page == 0) return default;
        var b = CGPDFPageGetBoxRect(page, 1); if (!(b.W > 0 && b.H > 0 && double.IsFinite(b.W + b.H + b.X + b.Y))) return default;
        return (page, b, (((CGPDFPageGetRotationAngle(page) / 90 + (_turned?.Invoke(index) ?? 0)) % 4) + 4) % 4);
    }

    /// <summary>A page's size in points (1/72 inch) as it's looked at, turned pages turned; 0 × 0 when it can't be read. Pages count from 0.</summary>
    public Size SizeOf(int index) { lock (_one) { var (p, b, t) = Page(index); return p == 0 ? default : t % 2 == 0 ? new(b.W, b.H) : new(b.H, b.W); } }

    /// <summary>Draws a page on white, <paramref name="scale"/> pixels to the point; null when it can't be read.</summary>
    public Bitmap? Render(int index, double scale)
    {
        lock (_one)
        {
            var (page, b, turn) = Page(index); if (page == 0 || !(scale > 0)) return null;
            double pw = turn % 2 == 0 ? b.W : b.H, ph = turn % 2 == 0 ? b.H : b.W; scale = Math.Min(scale, Math.Min(Math.Sqrt(MaxPixels / (pw * ph)), 16000 / Math.Max(pw, ph)));
            int w = Math.Max(1, (int)Math.Round(pw * scale)), h = Math.Max(1, (int)Math.Round(ph * scale)); var data = NativeMemory.Alloc((nuint)w * (nuint)h * 4); nint space = 0, c = 0;
            try
            {
                NativeMemory.Fill(data, (nuint)w * (nuint)h * 4, 255);
                space = CGColorSpaceCreateDeviceRGB(); c = CGBitmapContextCreate((nint)data, w, h, 8, w * 4, space, 6 | 2 << 12); if (c == 0) return null;
                CGContextSetInterpolationQuality(c, 3); CGContextScaleCTM(c, w / pw, h / ph);
                // Turned clockwise by quarter turns; CoreGraphics counts from the bottom left.
                if (turn == 1) { CGContextTranslateCTM(c, 0, ph); CGContextRotateCTM(c, -Math.PI / 2); } else if (turn == 2) { CGContextTranslateCTM(c, pw, ph); CGContextRotateCTM(c, Math.PI); } else if (turn == 3) { CGContextTranslateCTM(c, pw, 0); CGContextRotateCTM(c, Math.PI / 2); }
                CGContextTranslateCTM(c, -b.X, -b.Y); CGContextClipToRect(c, b); Mac.Pool(() => { CGContextDrawPDFPage(c, page); return 0; });
                return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)data, new PixelSize(w, h), new Vector(96, 96), w * 4);
            }
            catch (Exception e) { Log.Warn("PDF page: " + e.GetType().Name); return null; }
            finally { if (c != 0) CGContextRelease(c); if (space != 0) CGColorSpaceRelease(space); NativeMemory.Free(data); }
        }
    }
    public Task<Bitmap?> RenderAsync(int index, double scale) => Task.Run(() => Render(index, scale));

    public void Dispose() { lock (_one) { if (_doc != 0) CGPDFDocumentRelease(_doc); _doc = 0; } CloseWords(); GC.SuppressFinalize(this); }
    ~Pdf() { if (_doc != 0) CGPDFDocumentRelease(_doc); if (_kit != 0) Mac.Send(_kit, Mac.S("release")); }

    /// <summary>
    /// macOS' own print sheet on a window, for a PDF (what an app prints is made as one first). False when it can't be
    /// shown, as in the off-screen checks.
    /// </summary>
    public static bool Print(byte[] pdf, string title, Window on)
    {
        if (Mac.Quiet || MacApp.Headless || on.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSWindow: not 0 } h) return false;
        return Mac.Pool(() =>
        {
            Mac.Load("PDFKit"); nint data; fixed (byte* p = pdf) data = Mac.Send(Mac.C("NSData"), Mac.S("dataWithBytes:length:"), (nint)p, pdf.Length);
            return Print(Mac.Send(Mac.Send(Mac.C("PDFDocument"), Mac.S("alloc")), Mac.S("initWithData:"), data), title, h.NSWindow);
        });
    }
    static bool Print(nint doc, string title, nint window)
    {
        if (doc == 0) return false;
        var info = Mac.Send(Mac.C("NSPrintInfo"), Mac.S("sharedPrintInfo"));
        // Scaled to fit the paper (1), turned when the page is wide.
        var op = Mac.Send(doc, Mac.S("printOperationForPrintInfo:scalingMode:autoRotate:"), info, 1, 1); if (op == 0) { Mac.Send(doc, Mac.S("release")); return false; }
        Mac.Send(op, Mac.S("setJobTitle:"), Mac.Str(title)); SendModal(op, Mac.S("runOperationModalForWindow:delegate:didRunSelector:contextInfo:"), window, 0, 0, 0); Mac.Send(doc, Mac.S("release")); return true;
    }
    [LibraryImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static partial void SendModal(nint o, nint s, nint window, nint target, nint did, nint context);
}
