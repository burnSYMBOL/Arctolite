using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Services;
using Arctolite.UI;
using Avalonia.Platform;

namespace Arctolite.Files;

/// <summary>Icons, previews, Share and Open With: what macOS does for a file manager.</summary>
public static unsafe partial class Native
{
    const string Objc = "/usr/lib/libobjc.A.dylib", CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", QL = "/System/Library/Frameworks/QuickLook.framework/QuickLook", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    struct Box { public double X, Y, W, H; } struct Two { public double W, H; }
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send4(nint o, nint s, nint a, nint b, nint c, nint d);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial void SendShow(nint o, nint s, Box r, nint view, nint edge);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial void SendBox(nint o, nint s, Box r);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(CG)] private static partial void CGColorSpaceRelease(nint c);
    [LibraryImport(CG)] private static partial nint CGBitmapContextCreate(void* data, nint w, nint h, nint bits, nint stride, nint space, uint info);
    [LibraryImport(CG)] private static partial void CGContextRelease(nint c);
    [LibraryImport(CG)] private static partial void CGContextDrawImage(nint c, Box r, nint img);
    [LibraryImport(CG)] private static partial void CGContextSetRGBFillColor(nint c, double r, double g, double b, double a);
    [LibraryImport(CG)] private static partial void CGContextFillRect(nint c, Box r);
    [LibraryImport(CG)] private static partial void CGContextScaleCTM(nint c, double x, double y);
    [LibraryImport(CG)] private static partial void CGContextConcatCTM(nint c, Six m);
    [LibraryImport(CG)] private static partial void CGContextDrawPDFPage(nint c, nint page);
    [LibraryImport(CG)] private static partial nint CGImageGetWidth(nint i);
    [LibraryImport(CG)] private static partial nint CGImageGetHeight(nint i);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentCreateWithURL(nint url);
    [LibraryImport(CG)] private static partial void CGPDFDocumentRelease(nint d);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetNumberOfPages(nint d);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetPage(nint d, nint n);
    [LibraryImport(CG)] private static partial byte CGPDFDocumentIsUnlocked(nint d);
    [LibraryImport(CG)] private static partial Box CGPDFPageGetBoxRect(nint p, int box);
    [LibraryImport(CG)] private static partial int CGPDFPageGetRotationAngle(nint p);
    [LibraryImport(CG)] private static partial Six CGPDFPageGetDrawingTransform(nint p, int box, Box r, int turn, byte keep);
    struct Six { public double A, B, C, D, X, Y; }
    [LibraryImport(QL)] private static partial nint QLThumbnailImageCreate(nint alloc, nint url, Two max, nint options);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    static nint Url(string path) => Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(path));

    static Bitmap? Paint(int w, int h, Action<nint> draw)
    {
        if (w < 1 || h < 1 || (long)w * h > 60_000_000) return null; var m = NativeMemory.AllocZeroed((nuint)w * (nuint)h * 4); var space = CGColorSpaceCreateDeviceRGB(); var c = CGBitmapContextCreate(m, w, h, 8, w * 4, space, 2 | 2 << 12); CGColorSpaceRelease(space);
        try { if (c == 0) return null; draw(c); return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (nint)m, new PixelSize(w, h), new Vector(96, 96), w * 4); } finally { if (c != 0) CGContextRelease(c); NativeMemory.Free(m); }
    }

    // ───────── icons ─────────

    static readonly Lock Ws = new();
    static Bitmap? Draw(nint img, int px) => img == 0 ? null : Paint(px, px, c => { var g = Mac.Send(Mac.C("NSGraphicsContext"), Mac.S("graphicsContextWithCGContext:flipped:"), c, 0); Mac.Send(Mac.C("NSGraphicsContext"), Mac.S("saveGraphicsState")); Mac.Send(Mac.C("NSGraphicsContext"), Mac.S("setCurrentContext:"), g); SendBox(img, Mac.S("drawInRect:"), new Box { W = px, H = px }); Mac.Send(Mac.C("NSGraphicsContext"), Mac.S("restoreGraphicsState")); });
    /// <summary>The icon Finder shows for this very thing (apps, drives, folders with an icon of their own).</summary>
    public static Bitmap? IconOf(string path, int px) { lock (Ws) return Mac.Pool(() => { Mac.Load("AppKit"); return Draw(Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("iconForFile:"), Mac.Str(path)), px); }); }
    /// <summary>The icon for a kind of file, by its extension (or type name), without looking at any file.</summary>
    public static Bitmap? IconFor(string ext, int px) { lock (Ws) return Mac.Pool(() =>
    {
        Mac.Load("AppKit"); Mac.Load("UniformTypeIdentifiers"); var ut = Mac.C("UTType"); nint t = ext.StartsWith('.') ? Mac.Send(ut, Mac.S("typeWithFilenameExtension:"), Mac.Str(ext[1..])) : Mac.Send(ut, Mac.S("typeWithIdentifier:"), Mac.Str(ext)); if (t == 0) t = Mac.Send(ut, Mac.S("typeWithIdentifier:"), Mac.Str("public.data"));
        return Draw(Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("iconForContentType:"), t), px);
    }); }

    /// <summary>Quick Look's picture of a file: a PDF's first page, a film's frame, a document. Null when there is none.</summary>
    public static Bitmap? Look(string path, int px) => Mac.Pool(() =>
    {
        var img = QLThumbnailImageCreate(0, Url(path), new Two { W = px, H = px }, 0); if (img == 0) return null;
        try { int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img); return Paint(w, h, c => CGContextDrawImage(c, new Box { W = w, H = h }, img)); } finally { CFRelease(img); }
    });

    /// <summary>A PDF's pages as pictures, one after the other (null: it isn't one, or needs a password).</summary>
    public static int PdfPages(string path) => Mac.Pool(() => { var d = CGPDFDocumentCreateWithURL(Url(path)); if (d == 0) return 0; try { return CGPDFDocumentIsUnlocked(d) == 0 ? 0 : (int)CGPDFDocumentGetNumberOfPages(d); } finally { CGPDFDocumentRelease(d); } });
    public static Bitmap? PdfPage(string path, int page, int width) => Mac.Pool(() =>
    {
        var d = CGPDFDocumentCreateWithURL(Url(path)); if (d == 0) return null;
        try
        {
            var p = CGPDFDocumentGetPage(d, page); if (p == 0) return null; var b = CGPDFPageGetBoxRect(p, 1); int turn = CGPDFPageGetRotationAngle(p); double w = b.W, h = b.H; if (turn % 180 != 0) (w, h) = (h, w); if (w < 1 || h < 1) return null; double k = Math.Min(width / w, 6000 / h);
            int pw = (int)(w * k), ph = (int)(h * k); return Paint(pw, ph, c => { CGContextSetRGBFillColor(c, 1, 1, 1, 1); CGContextFillRect(c, new Box { W = pw, H = ph }); CGContextScaleCTM(c, k, k); CGContextConcatCTM(c, CGPDFPageGetDrawingTransform(p, 1, new Box { W = w, H = h }, 0, 1)); CGContextDrawPDFPage(c, p); });
        }
        finally { CGPDFDocumentRelease(d); }
    });

    // ───────── opening and sharing ─────────

    /// <summary>The apps that can open a file, the one that does by default first.</summary>
    public static List<string> AppsFor(string path) => Mac.Pool(() =>
    {
        Mac.Load("AppKit"); var ws = Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")); var u = Url(path); var l = new List<string>(); var own = Mac.Send(ws, Mac.S("URLForApplicationToOpenURL:"), u); if (own != 0) l.Add(Mac.Text(Mac.Send(own, Mac.S("path"))));
        foreach (var a in Mac.Each(Mac.Send(ws, Mac.S("URLsForApplicationsToOpenURL:"), u))) { var p = Mac.Text(Mac.Send(a, Mac.S("path"))); if (!l.Contains(p) && l.Count < 24) l.Add(p); } return l;
    });
    public static string? AppWithId(string id) => Mac.Quiet ? null : Mac.Pool(() => { Mac.Load("AppKit"); var u = Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("URLForApplicationWithBundleIdentifier:"), Mac.Str(id)); return u == 0 ? null : Mac.Text(Mac.Send(u, Mac.S("path"))); });
    static bool Run(params string[] a) { if (Mac.Quiet) { Ran = string.Join(' ', a); return true; } var i = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; foreach (var x in a) i.ArgumentList.Add(x); try { Process.Start(i)?.Dispose(); return true; } catch (System.ComponentModel.Win32Exception) { return false; } }
    /// <summary>For the checks: what would have been opened.</summary>
    internal static string Ran = "";
    public static void Open(IEnumerable<string> files) => Run(["--", .. files]);
    public static void OpenWith(string app, IEnumerable<string> files) => Run(["-a", app, "--", .. files]);
    /// <summary>Makes an app the usual one for files of this kind. macOS itself may ask first.</summary>
    public static bool Usual(string app, string file) { if (Mac.Quiet) { Ran = "usual " + Path.GetFileName(app); return true; } return Mac.Pool(() => { Mac.Load("AppKit"); Mac.Load("UniformTypeIdentifiers"); var t = Mac.Send(Mac.C("UTType"), Mac.S("typeWithFilenameExtension:"), Mac.Str(Path.GetExtension(file).TrimStart('.'))); if (t == 0) return false; Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("setDefaultApplicationAtURL:toOpenContentType:completionHandler:"), Url(app), t, 0); return true; }); }
    public static void Terminal(string folder) => Run("-a", "Terminal", "--", folder);
    public static void Reveal(string path) => Run("-R", "--", path);
    public static void TrashInFinder() => Run("--", Spots.Of(".Trash"));
    public static void FullDiskAccess() { Ran = "privacy"; if (!Mac.Quiet) Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles"); }

    static nint _picker;
    /// <summary>macOS' share menu (AirDrop, Mail, Messages…) at a place in the window.</summary>
    public static bool Share(Window w, IReadOnlyList<string> files, Rect at)
    {
        if (Mac.Quiet) { Ran = "share " + files.Count; return true; } if (w.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: var view and not 0 }) return false;
        return Mac.Pool(() =>
        {
            Mac.Load("AppKit"); var urls = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); foreach (var f in files) Mac.Send(urls, Mac.S("addObject:"), Url(f)); if (_picker != 0) Mac.Send(_picker, Mac.S("release")); _picker = Mac.Send(Mac.Send(Mac.C("NSSharingServicePicker"), Mac.S("alloc")), Mac.S("initWithItems:"), urls); if (_picker == 0) return false;
            bool flipped = (byte)Mac.Send(view, Mac.S("isFlipped")) != 0; SendShow(_picker, Mac.S("showRelativeToRect:ofView:preferredEdge:"), new Box { X = at.X, Y = flipped ? at.Y : w.Bounds.Height - at.Bottom, W = Math.Max(1, at.Width), H = Math.Max(1, at.Height) }, view, flipped ? 1 : 3); return true;
        });
    }
}

/// <summary>
/// Icons at once, thumbnails when they are ready, only for what is on screen: a row that scrolled away before its turn is
/// dropped. A few hundred are kept.
/// </summary>
public static class Pictures
{
    static readonly ConcurrentDictionary<string, Bitmap?> Icons = new(); static readonly Dictionary<string, Bitmap> Thumbs = new(); static readonly LinkedList<string> Order = new(); static readonly SemaphoreSlim Icon1 = new(1), Three = new(3); static readonly HashSet<string> None = [];
    static bool OwnIcon(Entry e) => e.IsPackage || e.To.Kind == Kind.Folder && Disk.Attribute(e.Path, "com.apple.FinderInfo") is { Length: 32 } f && (f[8] & 4) != 0;
    public static async Task<Bitmap?> Icon(Entry e, int px)
    {
        string kind = e.IsFolder ? "public.folder" : e.Ext.Length > 1 ? e.Ext : "public.data", key = kind + "|" + px; if (e.To.Kind != Kind.Folder && Icons.TryGetValue(key, out var hit)) return hit;
        await Icon1.WaitAsync(); try { return await Task.Run(() => { if (OwnIcon(e)) { var own = e.Path + "|" + e.To.ModifiedNs + "|" + px; return Icons.TryGetValue(own, out var i) ? i : Icons[own] = Native.IconOf(e.Path, px); } return Icons.TryGetValue(key, out var k) ? k : Icons[key] = Native.IconFor(kind, px); }); } finally { Icon1.Release(); }
    }
    static bool Worth(Entry e) => e.To.Kind == Kind.File && !e.To.InCloud && e.To.Size > 0 && (Kinds.Picture(e.Ext) || Kinds.Film(e.Ext) || Kinds.Text(e.Ext) || e.Ext is ".pdf" or ".pages" or ".numbers" or ".key" or ".docx" or ".xlsx" or ".pptx" or ".rtf" or ".mp3" or ".m4a" or ".flac" or ".svg" or ".ttf" or ".otf" or ".stl" or ".usdz" or ".epub");
    /// <summary>A hairline around pages, which would be white on white.</summary>
    static Bitmap Edge(Bitmap b) { var r = new RenderTargetBitmap(b.PixelSize); using (var c = r.CreateDrawingContext()) { var all = new Rect(0, 0, b.PixelSize.Width, b.PixelSize.Height); double w = Math.Max(1, b.PixelSize.Width / 110.0); c.DrawImage(b, all); c.DrawRectangle(new Pen(new SolidColorBrush(Color.FromArgb(0x38, 0x60, 0x60, 0x68)), w), all.Deflate(w / 2)); } b.Dispose(); return r; }
    static string Key(Entry e, int px) => $"{e.Path}|{e.To.ModifiedNs}|{e.To.Size}|{px}";
    public static Bitmap? Ready(Entry e, int px) => Thumbs.GetValueOrDefault(Key(e, px));
    /// <summary>A small picture of what's in a file (UI thread; null: its icon will do). <paramref name="wanted"/>: still on screen?</summary>
    public static async Task<Bitmap?> Thumb(Entry e, int px, Func<bool> wanted)
    {
        var key = Key(e, px); if (Thumbs.TryGetValue(key, out var hit)) return hit; if (!Worth(e) || None.Contains(key)) return null; await Three.WaitAsync();
        try
        {
            if (Thumbs.TryGetValue(key, out hit)) return hit; if (!wanted()) return null; var b = await Task.Run(() => { try { return Kinds.Picture(e.Ext) && Mac.Thumbnail(e.Path, px) is { } png ? Ui.Decode(png, px) : Native.Look(e.Path, px); } catch (Exception x) when (x is IOException or ArgumentException or InvalidOperationException) { return null; } });
            if (b is null) { None.Add(key); return null; } if (!Kinds.Picture(e.Ext) && !Kinds.Film(e.Ext) && px <= 512) b = Edge(b); if (Thumbs.TryAdd(key, b)) Order.AddLast(key); while (Order.Count > 600) { Thumbs.Remove(Order.First!.Value); Order.RemoveFirst(); } return b;
        }
        finally { Three.Release(); }
    }
}
