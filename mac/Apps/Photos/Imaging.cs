using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;
using static Arctolite.Services.Mac;

namespace Arctolite.UI.Photos;

/// <summary>A picture's pixels: 32-bit BGRA (premultiplied), upright, in <see cref="Profile"/>'s colours (an ICC profile; null = sRGB).</summary>
public sealed class Pixels
{
    public required byte[] Data; public required int W, H;
    /// <summary>No see-through parts.</summary>
    public bool Opaque = true;
    public byte[]? Profile;
    public unsafe Bitmap ToBitmap() { fixed (byte* p = Data) return new Bitmap(PixelFormat.Bgra8888, Opaque ? AlphaFormat.Opaque : AlphaFormat.Premul, (nint)p, new PixelSize(W, H), new Vector(96, 96), W * 4); }
}

/// <summary>
/// Pictures through macOS' own ImageIO: every format the Mac knows (JPEG, HEIC, AVIF, camera RAW, TIFF, WebP, JPEG XL…)
/// as pixels, the right way up, and back into files with their details (EXIF, place, camera) kept. Videos' first picture
/// and length come from AVFoundation. Everything works on any thread.
/// </summary>
public static unsafe partial class Imaging
{
    internal struct Place { public double X, Y, W, H; }
    internal struct Extent { public double W, H; }
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", IO = "/System/Library/Frameworks/ImageIO.framework/ImageIO", CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", Objc = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    [LibraryImport(IO)] private static partial nint CGImageSourceCreateWithURL(nint url, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceCreateThumbnailAtIndex(nint s, nint i, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceCopyPropertiesAtIndex(nint s, nint i, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceGetCount(nint s);
    [LibraryImport(IO)] private static partial nint CGImageDestinationCreateWithData(nint data, nint type, nint count, nint options);
    [LibraryImport(IO)] private static partial void CGImageDestinationAddImage(nint d, nint image, nint p);
    [LibraryImport(IO)] private static partial byte CGImageDestinationFinalize(nint d);
    [LibraryImport(CG)] private static partial nint CGImageGetWidth(nint i);
    [LibraryImport(CG)] private static partial nint CGImageGetHeight(nint i);
    [LibraryImport(CG)] private static partial int CGImageGetAlphaInfo(nint i);
    [LibraryImport(CG)] private static partial nint CGImageGetColorSpace(nint i);
    [LibraryImport(CG)] private static partial void CGImageRelease(nint i);
    [LibraryImport(CG)] private static partial int CGColorSpaceGetModel(nint c);
    [LibraryImport(CG)] private static partial byte CGColorSpaceSupportsOutput(nint c);
    [LibraryImport(CG)] private static partial byte CGColorSpaceUsesITUR_2100TF(nint c);
    [LibraryImport(CG)] private static partial byte CGColorSpaceUsesExtendedRange(nint c);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateWithName(nint name);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateWithICCData(nint data);
    [LibraryImport(CG)] private static partial nint CGColorSpaceCopyICCData(nint c);
    [LibraryImport(CG)] private static partial void CGColorSpaceRelease(nint c);
    [LibraryImport(CG)] private static partial nint CGBitmapContextCreate(nint data, nint w, nint h, nint bits, nint stride, nint space, uint info);
    [LibraryImport(CG)] private static partial nint CGBitmapContextCreateImage(nint c);
    [LibraryImport(CG)] private static partial void CGContextDrawImage(nint c, Place r, nint image);
    [LibraryImport(CG)] private static partial void CGContextSetInterpolationQuality(nint c, int q);
    [LibraryImport(CG)] private static partial void CGContextRelease(nint c);

    static nint File_(string path) => Send(C("NSURL"), S("fileURLWithPath:"), Str(path));
    static nint Num(double v) => SendD(C("NSNumber"), S("numberWithDouble:"), v);
    static nint Num(int v) => Send(C("NSNumber"), S("numberWithInt:"), v);
    static nint Yes_ => Send(C("NSNumber"), S("numberWithBool:"), 1);
    static nint Dict(params (string K, nint V)[] kv) { var d = Send(C("NSMutableDictionary"), S("dictionary")); foreach (var (k, v) in kv) Send(d, S("setObject:forKey:"), v, Str(k)); return d; }
    static nint Get(nint d, string k) => d == 0 ? 0 : Send(d, S("objectForKey:"), Str(k));
    static int Int(nint n) => n == 0 ? 0 : (int)Send(n, S("integerValue"));
    static nint SRgb() => CGColorSpaceCreateWithName(Str("kCGColorSpaceSRGB"));
    const uint Bgra = 2 << 12 | 2, Bgrx = 2 << 12 | 6;   // little-endian ARGB: BGRA in memory

    /// <summary>What a picture is: its size upright, how many pages or frames, bits per colour. Zero size: can't be read.</summary>
    public static (int W, int H, int Pages, int Depth) Info(string path) => Pool(() =>
    {
        var s = CGImageSourceCreateWithURL(File_(path), 0); if (s == 0) return default; nint p = 0;
        try { p = CGImageSourceCopyPropertiesAtIndex(s, 0, 0); int w = Int(Get(p, "PixelWidth")), h = Int(Get(p, "PixelHeight")); if (Int(Get(p, "Orientation")) >= 5) (w, h) = (h, w); return (w, h, (int)CGImageSourceGetCount(s), Int(Get(p, "Depth"))); }
        finally { if (p != 0) CFRelease(p); CFRelease(s); }
    });

    /// <summary>The picture upright as a CGImage, at most <paramref name="px"/> on its long side (0: all of it).</summary>
    /// <param name="preview">A camera RAW's own preview will do when it is big enough (instant); otherwise it is developed.</param>
    static nint Upright(nint s, int px, bool preview)
    {
        nint At(string how, int max) => CGImageSourceCreateThumbnailAtIndex(s, 0, Dict((how, Yes_), ("kCGImageSourceCreateThumbnailWithTransform", Yes_), ("kCGImageSourceThumbnailMaxPixelSize", Num(max)), ("kCGImageSourceShouldCacheImmediately", Yes_)));
        if (px <= 0) { var p = CGImageSourceCopyPropertiesAtIndex(s, 0, 0); px = p == 0 ? 0 : Math.Max(Int(Get(p, "PixelWidth")), Int(Get(p, "PixelHeight"))); if (p != 0) CFRelease(p); if (px == 0) px = 100_000; preview = false; }
        if (preview) { var i = At("kCGImageSourceCreateThumbnailFromImageIfAbsent", px); if (i != 0 && Math.Max(CGImageGetWidth(i), CGImageGetHeight(i)) >= px * 0.7) return i; if (i != 0) CGImageRelease(i); }
        return At("kCGImageSourceCreateThumbnailFromImageAlways", px);
    }

    static bool IsOpaque(nint img) => CGImageGetAlphaInfo(img) is 0 or 5 or 6;
    static void Draw(nint img, nint to, int w, int h, nint space, bool opaque)
    {
        var ctx = CGBitmapContextCreate(to, w, h, 8, (nint)w * 4, space, opaque ? Bgrx : Bgra); if (ctx == 0) throw new IOException("This picture is too big to open.");
        CGContextSetInterpolationQuality(ctx, 3); CGContextDrawImage(ctx, new Place { W = w, H = h }, img); CGContextRelease(ctx);
        if (opaque) { uint* p = (uint*)to; for (long i = 0, n = (long)w * h; i < n; i++) p[i] |= 0xFF000000; }
    }

    static bool IsRaw(string path) => Path.GetExtension(path).ToLowerInvariant() is ".arw" or ".cr2" or ".cr3" or ".nef" or ".orf" or ".rw2" or ".dng" or ".raf" or ".pef" or ".srw" or ".nrw" or ".erf" or ".3fr" or ".kdc" or ".mrw" or ".x3f";

    /// <summary>The picture's pixels. <paramref name="ownColours"/> keeps its colour profile (for saving) instead of converting to sRGB (for showing).</summary>
    public static Pixels? Load(string path, int px = 0, bool ownColours = false) => Pool(() =>
    {
        var s = CGImageSourceCreateWithURL(File_(path), 0); if (s == 0) return null; nint img = 0, space = 0;
        try
        {
            img = Upright(s, px, IsRaw(path)); if (img == 0) return null; int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img); if ((long)w * h * 4 > Array.MaxLength) return null; bool opaque = IsOpaque(img); byte[]? icc = null;
            if (ownColours && CGImageGetColorSpace(img) is var own && own != 0 && CGColorSpaceGetModel(own) == 1 && CGColorSpaceSupportsOutput(own) != 0 && CGColorSpaceUsesITUR_2100TF(own) == 0 && CGColorSpaceUsesExtendedRange(own) == 0 && CGColorSpaceCopyICCData(own) is var data && data != 0) { icc = Bytes(data); CFRelease(data); space = CGColorSpaceCreateWithICCData(Data(icc)); }
            if (space == 0) { space = SRgb(); icc = null; }
            var b = new byte[w * h * 4]; fixed (byte* p = b) Draw(img, (nint)p, w, h, space, opaque); return new Pixels { Data = b, W = w, H = h, Opaque = opaque, Profile = icc };
        }
        finally { if (space != 0) CGColorSpaceRelease(space); if (img != 0) CGImageRelease(img); CFRelease(s); }
    });

    /// <summary>The picture ready to show. Without a detour through managed memory, so a 100-megapixel photo costs its pixels once.</summary>
    public static Bitmap? Show(string path, int px) => Pool(() =>
    {
        var s = CGImageSourceCreateWithURL(File_(path), 0); if (s == 0) return null; nint img = 0;
        try { img = Upright(s, px, IsRaw(path)); return img == 0 ? null : ToBitmap(img); }
        finally { if (img != 0) CGImageRelease(img); CFRelease(s); }
    });
    static Bitmap ToBitmap(nint img)
    {
        int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img); bool opaque = IsOpaque(img); var space = SRgb(); void* mem = NativeMemory.Alloc((nuint)w * (nuint)h, 4);
        try { if (!opaque) NativeMemory.Clear(mem, (nuint)w * (nuint)h * 4); Draw(img, (nint)mem, w, h, space, opaque); return new Bitmap(PixelFormat.Bgra8888, opaque ? AlphaFormat.Opaque : AlphaFormat.Premul, (nint)mem, new PixelSize(w, h), new Vector(96, 96), w * 4); }
        finally { NativeMemory.Free(mem); CGColorSpaceRelease(space); }
    }

    /// <summary>The type name macOS writes for a file ending; null when it can't write that kind.</summary>
    public static string? WriteType(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => "public.jpeg", ".png" => "public.png", ".bmp" or ".dib" => "com.microsoft.bmp", ".tif" or ".tiff" => "public.tiff", ".gif" => "com.compuserve.gif", ".heic" => "public.heic", _ => null,
    };

    /// <summary>
    /// The pixels as a picture file. <paramref name="detailsFrom"/>: a photo whose details (date, camera, place, captions) go
    /// along, with the orientation set to upright because the pixels are.
    /// </summary>
    public static byte[]? Encode(Pixels px, string ext, string? detailsFrom, double quality = 0.95, bool noPlace = false) => Pool(() =>
    {
        if (WriteType(ext) is not { } type) return null; nint space = 0, ctx = 0, img = 0, d = 0, src = 0, props = 0; var bytes = px.Data; bool opaque = px.Opaque;
        if (!opaque && ext.ToLowerInvariant() is not (".png" or ".tif" or ".tiff" or ".gif" or ".heic")) { bytes = OnWhite(px); opaque = true; }
        fixed (byte* p = bytes)
            try
            {
                space = px.Profile is { } icc ? CGColorSpaceCreateWithICCData(Data(icc)) : 0; if (space == 0) space = SRgb();
                ctx = CGBitmapContextCreate((nint)p, px.W, px.H, 8, (nint)px.W * 4, space, opaque ? Bgrx : Bgra); if (ctx == 0) return null; img = CGBitmapContextCreateImage(ctx); if (img == 0) return null;
                var all = Send(C("NSMutableDictionary"), S("dictionary"));
                if (detailsFrom is not null && (src = CGImageSourceCreateWithURL(File_(detailsFrom), 0)) != 0 && (props = CGImageSourceCopyPropertiesAtIndex(src, 0, 0)) != 0)
                {
                    Send(all, S("addEntriesFromDictionary:"), props);
                    foreach (var k in new[] { "PixelWidth", "PixelHeight", "ColorModel", "Depth", "ProfileName", "HasAlpha", "IsFloat", "IsIndexed", "PrimaryImage", "{MakerApple}", "{JFIF}", "{PNG}", "{GIF}", "{HEICS}", "{WebP}" }) Send(all, S("removeObjectForKey:"), Str(k)); if (noPlace) Send(all, S("removeObjectForKey:"), Str("{GPS}"));
                    void Sub(string dict, Action<nint> fix) { var o = Get(all, dict); if (o == 0) return; var m = Send(Send(o, S("mutableCopy")), S("autorelease")); fix(m); Send(all, S("setObject:forKey:"), m, Str(dict)); }
                    Sub("{TIFF}", m => { foreach (var k in new[] { "Compression", "PhotometricInterpretation", "TileWidth", "TileLength" }) Send(m, S("removeObjectForKey:"), Str(k)); Send(m, S("setObject:forKey:"), Num(1), Str("Orientation")); });
                    Sub("{Exif}", m => { Send(m, S("setObject:forKey:"), Num(px.W), Str("PixelXDimension")); Send(m, S("setObject:forKey:"), Num(px.H), Str("PixelYDimension")); });
                }
                Send(all, S("setObject:forKey:"), Num(1), Str("Orientation")); Send(all, S("setObject:forKey:"), Num(quality), Str("kCGImageDestinationLossyCompressionQuality"));
                var to = Send(C("NSMutableData"), S("data")); d = CGImageDestinationCreateWithData(to, Str(type), 1, 0); if (d == 0) return null;
                CGImageDestinationAddImage(d, img, all); return CGImageDestinationFinalize(d) == 0 ? null : Bytes(to);
            }
            finally { if (d != 0) CFRelease(d); if (props != 0) CFRelease(props); if (src != 0) CFRelease(src); if (img != 0) CGImageRelease(img); if (ctx != 0) CGContextRelease(ctx); if (space != 0) CGColorSpaceRelease(space); }
    });
    /// <summary>A smaller copy, its longer side <paramref name="px"/>; the colour profile stays.</summary>
    public static Pixels Shrink(Pixels p, int px)
    {
        double k = (double)px / Math.Max(p.W, p.H); if (k >= 1) return p; int w = Math.Max(1, (int)Math.Round(p.W * k)), h = Math.Max(1, (int)Math.Round(p.H * k)); var alpha = p.Opaque ? SkiaSharp.SKAlphaType.Opaque : SkiaSharp.SKAlphaType.Premul; var to = new byte[w * h * 4];
        fixed (byte* a = p.Data, b = to) { using var from = new SkiaSharp.SKPixmap(new SkiaSharp.SKImageInfo(p.W, p.H, SkiaSharp.SKColorType.Bgra8888, alpha), (nint)a, p.W * 4); using var dest = new SkiaSharp.SKPixmap(new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Bgra8888, alpha), (nint)b, w * 4); from.ScalePixels(dest, new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear)); }
        return new Pixels { Data = to, W = w, H = h, Opaque = p.Opaque, Profile = p.Profile };
    }
    static byte[] OnWhite(Pixels px) { var b = (byte[])px.Data.Clone(); for (int i = 0; i < b.Length; i += 4) { int add = 255 - b[i + 3]; b[i] = (byte)Math.Min(255, b[i] + add); b[i + 1] = (byte)Math.Min(255, b[i + 1] + add); b[i + 2] = (byte)Math.Min(255, b[i + 2] + add); b[i + 3] = 255; } return b; }

    // ───────── videos ─────────

    public struct CMTime { public long Value; public int Scale; public uint Flags; public long Epoch; public readonly double Seconds => (Flags & 1) != 0 && Scale > 0 && (Flags & 0x1C) == 0 ? (double)Value / Scale : 0; }
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] internal static partial CMTime SendTime(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial void SendSize(nint o, nint s, Extent v);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial void SetTime(nint o, nint s, CMTime v);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial nint CopyImageAt(nint o, nint s, CMTime at, nint actual, nint err);

    /// <summary>A video's picture at a moment, exactly there or (<paramref name="exact"/> off) near it.</summary>
    static nint Still(string path, int px, double at, bool exact)
    {
        Load("AVFoundation"); var asset = Send(C("AVURLAsset"), S("URLAssetWithURL:options:"), File_(path), 0); if (asset == 0) return 0; var g = Send(C("AVAssetImageGenerator"), S("assetImageGeneratorWithAsset:"), asset); if (g == 0) return 0; Send(g, S("setAppliesPreferredTrackTransform:"), 1); if (px > 0) SendSize(g, S("setMaximumSize:"), new Extent { W = px, H = px });
        if (exact) foreach (var s in new[] { "setRequestedTimeToleranceBefore:", "setRequestedTimeToleranceAfter:" }) SetTime(g, S(s), new CMTime { Scale = 1, Flags = 1 }); nint err = 0; return CopyImageAt(g, S("copyCGImageAtTime:actualTime:error:"), new CMTime { Value = (long)(at * 60000), Scale = 60000, Flags = 1 }, 0, (nint)(&err));
    }
    static Pixels? Raw(nint img) { if (img == 0) return null; try { int w = (int)CGImageGetWidth(img), h = (int)CGImageGetHeight(img); var b = new byte[w * h * 4]; var space = SRgb(); fixed (byte* p = b) Draw(img, (nint)p, w, h, space, true); CGColorSpaceRelease(space); return new Pixels { Data = b, W = w, H = h }; } finally { CGImageRelease(img); } }
    public static Pixels? VideoPixels(string path, int px, double at = 1, bool exact = false) => Pool(() => Raw(Still(path, px, at, exact)) ?? Raw(Still(path, px, 0, false)));

    /// <summary>A video's picture (a moment in, so not a black first frame) and its length in seconds. No picture: the Mac can't play this kind itself.</summary>
    public static (Bitmap? Picture, double Seconds) Video(string path, int px) => Pool<(Bitmap?, double)>(() =>
    {
        Load("AVFoundation"); var asset = Send(C("AVURLAsset"), S("URLAssetWithURL:options:"), File_(path), 0); if (asset == 0) return (null, 0); double len = SendTime(asset, S("duration")).Seconds;
        var g = Send(C("AVAssetImageGenerator"), S("assetImageGeneratorWithAsset:"), asset); if (g == 0) return (null, len); Send(g, S("setAppliesPreferredTrackTransform:"), 1); SendSize(g, S("setMaximumSize:"), new Extent { W = px, H = px }); nint err = 0;
        var img = CopyImageAt(g, S("copyCGImageAtTime:actualTime:error:"), new CMTime { Value = (long)(Math.Min(1, len / 4) * 600), Scale = 600, Flags = 1 }, 0, (nint)(&err)); if (img == 0) return (null, len);
        try { return (ToBitmap(img), len); } finally { CGImageRelease(img); }
    });
}

/// <summary>What the Mac's own window can do beyond Avalonia: is it on screen at all, the share menu, the wallpaper.</summary>
public static unsafe partial class MacWindow
{
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void ShowAt(nint o, nint s, Imaging.Place r, nint view, nint edge);
    static nint Handle(Window w) => w.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } h ? h.Handle : 0;
    /// <summary>False when the window is minimised, hidden or fully covered: then slideshows and animations stop.</summary>
    public static bool Seen(Window? w) => w is not null && w.IsVisible && w.WindowState != WindowState.Minimized && (Handle(w) is not (var h and not 0) || (Send(h, S("occlusionState")) & 2) != 0);
    /// <summary>macOS' share menu for files, beside a place in the window.</summary>
    public static void Share(Window w, IReadOnlyList<string> files, Rect at)
    {
        if (Quiet || Handle(w) is not (var h and not 0)) return;
        Pool(() =>
        {
            Load("AppKit"); var urls = Send(C("NSMutableArray"), S("array")); foreach (var f in files) Send(urls, S("addObject:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(f)));
            var view = Send(h, S("contentView")); double y = (byte)Send(view, S("isFlipped")) != 0 ? at.Y : w.Bounds.Height - at.Bottom; var p = Send(Send(C("NSSharingServicePicker"), S("alloc")), S("initWithItems:"), urls);
            ShowAt(p, S("showRelativeToRect:ofView:preferredEdge:"), new Imaging.Place { X = at.X, Y = y, W = Math.Max(1, at.Width), H = Math.Max(1, at.Height) }, view, 3); Send(p, S("autorelease")); return 0;
        });
    }
    /// <summary>Sets the desktop picture on every screen.</summary>
    public static bool Wallpaper(string path)
    {
        if (Quiet) return false;
        return Pool(() => { Load("AppKit"); var ws = Send(C("NSWorkspace"), S("sharedWorkspace")); bool ok = true; foreach (var screen in Each(Send(C("NSScreen"), S("screens"))).ToList()) { nint err = 0; ok &= (byte)Set(ws, S("setDesktopImageURL:forScreen:options:error:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), screen, Send(C("NSDictionary"), S("dictionary")), (nint)(&err)) != 0; } return ok; });
    }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint Set(nint o, nint s, nint a, nint b, nint c, nint d);
}

/// <summary>Files kept in iCloud: whether one is only a placeholder, and fetching it when the user asks. Nothing else ever downloads one.</summary>
public static unsafe partial class Cloud
{
    [LibraryImport("libSystem.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial int lstat(string path, byte* buf);
    [LibraryImport("libSystem.dylib")] private static partial int setiopolicy_np(int type, int scope, int policy);
    const int Materialize = 3, Process = 0, Thread = 1, Off = 1, On = 2;
    /// <summary>From now on reading a placeholder fails at once instead of downloading it.</summary>
    public static void NeverFetch() { if (setiopolicy_np(Materialize, Process, Off) != 0) Log.Note("iCloud placeholders can't be told apart on this macOS"); }

    public readonly record struct Facts(long Size, DateTime Modified, DateTime Created, bool Placeholder, bool Hidden, bool Folder, bool Link, ulong File = 0);
    /// <summary>For the checks: says which files count as placeholders.</summary>
    internal static Func<string, bool>? Pretend;
    /// <summary>One look at a file: size, dates, and the flags .NET doesn't tell. Null when it isn't there.</summary>
    public static Facts? Look(string path)
    {
        var b = stackalloc byte[256]; if (lstat(path, b) != 0) return null; uint mode = *(ushort*)(b + 4), flags = *(uint*)(b + 116);
        static DateTime T(byte* p) => DateTime.UnixEpoch.AddSeconds(*(long*)p).AddTicks(*(long*)(p + 8) / 100).ToLocalTime();
        return new Facts(*(long*)(b + 96), T(b + 48), T(b + 80), (flags & 0x40000000) != 0 || Pretend?.Invoke(path) == true, (flags & 0x8000) != 0, (mode & 0xF000) == 0x4000, (mode & 0xF000) == 0xA000, *(ulong*)(b + 8));
    }
    /// <summary>Downloads one file from iCloud (waits; not on the UI thread).</summary>
    public static bool Fetch(string path)
    {
        setiopolicy_np(Materialize, Thread, On);
        try { using var f = File.OpenRead(path); var b = new byte[1 << 16]; while (f.Read(b) > 0) { } return Look(path) is { Placeholder: false }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("iCloud: " + e.Message); return false; }
        finally { setiopolicy_np(Materialize, Thread, 0); }
    }
}
