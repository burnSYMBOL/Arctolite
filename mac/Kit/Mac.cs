using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arctolite.Services;

/// <summary>A word recognised in a picture; the place is a share of the picture from its top left corner.</summary>
public sealed record SeenWord(string Text, Rect At, bool LineEnd);

/// <summary>What macOS itself does for the apps: symbols, voices, text in pictures, more picture kinds, the Trash, notifications, Now Playing. All of it local.</summary>
public static unsafe partial class Mac
{
    const string Objc = "/usr/lib/libobjc.A.dylib", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO", CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [LibraryImport(Objc, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string n);
    [LibraryImport(Objc, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string n);
    [LibraryImport(Objc)] private static partial nint objc_autoreleasePoolPush();
    [LibraryImport(Objc)] private static partial void objc_autoreleasePoolPop(nint p);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send(nint o, nint s, nint a);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send(nint o, nint s, nint a, nint b);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send(nint o, nint s, nint a, nint b, nint c);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial void SendF(nint o, nint s, float a);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendD(nint o, nint s, double a);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendDD(nint o, nint s, double a, double b);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendDN(nint o, nint s, double a, double b, nint c);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial CGRect SendR(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial CGSize SendS(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] private static partial void SendRect(nint o, nint s, CGRect r);
    public struct CGRect { public double X, Y, W, H; }
    public struct CGSize { public double W, H; }
    public static nint C(string n) => objc_getClass(n);
    public static nint S(string n) => sel_registerName(n);
    public static nint Str(string s) { fixed (char* p = s) return Send(C("NSString"), S("stringWithCharacters:length:"), (nint)p, s.Length); }
    public static string Text(nint s) => s == 0 ? "" : Marshal.PtrToStringUTF8(Send(s, S("UTF8String"))) ?? "";
    public static nint Data(byte[] b) { fixed (byte* p = b) return Send(C("NSData"), S("dataWithBytes:length:"), (nint)p, b.Length); }
    public static byte[] Bytes(nint d) { var b = new byte[(int)Send(d, S("length"))]; if (b.Length > 0) Marshal.Copy(Send(d, S("bytes")), b, 0, b.Length); return b; }
    public static void Load(string f) => NativeLibrary.TryLoad($"/System/Library/Frameworks/{f}.framework/{f}", out _);
    public static T Pool<T>(Func<T> f) { var p = objc_autoreleasePoolPush(); try { return f(); } finally { objc_autoreleasePoolPop(p); } }
    public static IEnumerable<nint> Each(nint array) { if (array == 0) yield break; for (nint i = 0, n = Send(array, S("count")); i < n; i++) yield return Send(array, S("objectAtIndex:"), i); }
    static bool Yes(nint v) => (byte)v != 0;

    // ───────── opening things ─────────

    /// <summary>Set by the off-screen checks: nothing opens, speaks, or is moved to the Trash.</summary>
    public static bool Quiet { get; set; }
    static void Run(string exe, params string[] args) { if (Quiet) return; try { var i = new ProcessStartInfo(exe) { UseShellExecute = false }; foreach (var a in args) i.ArgumentList.Add(a); Process.Start(i)?.Dispose(); } catch (System.ComponentModel.Win32Exception e) { Log.Warn(exe + ": " + e.Message); } }
    /// <summary>Opens a web address (http, https, mailto) in the default app; anything else is refused.</summary>
    public static bool OpenUrl(string? url) { if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto" or "maps" or "x-apple.systempreferences")) return false; Run("/usr/bin/open", u.AbsoluteUri); return true; }
    public static void OpenFile(string path) => Run("/usr/bin/open", "--", path);
    /// <summary>Shows a file in Finder.</summary>
    public static void Reveal(string path) => Run("/usr/bin/open", "-R", path);
    /// <summary>Moves a file to the Trash (never deletes). False when macOS couldn't.</summary>
    public static bool Trash(string path) => !Quiet && Pool(() => { nint err = 0; return Yes(Send(Send(C("NSFileManager"), S("defaultManager")), S("trashItemAtURL:resultingItemURL:error:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), 0, (nint)(&err))); });
    /// <summary>For the off-screen checks: stands in for the Trash (gets the file, returns where it went, null when refused).</summary>
    public static Func<string, string?>? TrashStandIn { get; set; }
    /// <summary>The same, and where the file is in the Trash now, so a move can be undone.</summary>
    public static bool Trash(string path, out string? where)
    {
        if (Quiet) { where = TrashStandIn?.Invoke(path); return where is not null; }
        where = Pool(() => { nint err = 0, to = 0; return Yes(Send(Send(C("NSFileManager"), S("defaultManager")), S("trashItemAtURL:resultingItemURL:error:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), (nint)(&to), (nint)(&err))) ? to == 0 ? "" : Text(Send(to, S("path"))) : null; });
        return where is not null;
    }
    public static bool ReduceMotion => Pool(() => { Load("AppKit"); return Yes(Send(Send(C("NSWorkspace"), S("sharedWorkspace")), S("accessibilityDisplayShouldReduceMotion"))); });
    /// <summary>A small notification from the app. Only for something the user asked to be told about.</summary>
    public static void Notify(string title, string text) => Run("/usr/bin/osascript", "-e", "on run a", "-e", "display notification (item 2 of a) with title (item 1 of a)", "-e", "end run", "--", title, text);

    // ───────── symbols ─────────

    [LibraryImport(CG)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(CG)] private static partial void CGColorSpaceRelease(nint c);
    [LibraryImport(CG)] private static partial nint CGBitmapContextCreate(nint data, nint w, nint h, nint bits, nint stride, nint space, uint info);
    [LibraryImport(CG)] private static partial void CGContextRelease(nint c);
    /// <summary>One of Apple's SF Symbols as a mask (white, with the shape in its alpha), centred in a square of <paramref name="px"/> pixels. Null when there's no such symbol.</summary>
    public static byte[]? Symbol(string name, int px, double weight = 0) => Pool(() =>
    {
        Load("AppKit"); var img = Send(C("NSImage"), S("imageWithSystemSymbolName:accessibilityDescription:"), Str(name), 0); if (img == 0) return null;
        img = Send(img, S("imageWithSymbolConfiguration:"), SendDN(C("NSImageSymbolConfiguration"), S("configurationWithPointSize:weight:scale:"), px * 0.78, weight, 2)); if (img == 0) return null;
        var size = SendS(img, S("size")); double k = Math.Min(1, Math.Min(px / size.W, px / size.H)), w = size.W * k, h = size.H * k; var b = new byte[px * px * 4]; var space = CGColorSpaceCreateDeviceRGB();
        fixed (byte* p = b)
        {
            var ctx = CGBitmapContextCreate((nint)p, px, px, 8, px * 4, space, 2 | 2 << 12); var g = Send(C("NSGraphicsContext"), S("graphicsContextWithCGContext:flipped:"), ctx, 0);
            Send(C("NSGraphicsContext"), S("saveGraphicsState")); Send(C("NSGraphicsContext"), S("setCurrentContext:"), g); SendRect(img, S("drawInRect:"), new CGRect { X = (px - w) / 2, Y = (px - h) / 2, W = w, H = h }); Send(C("NSGraphicsContext"), S("restoreGraphicsState")); CGContextRelease(ctx);
        }
        CGColorSpaceRelease(space); for (int i = 0; i < b.Length; i += 4) b[i] = b[i + 1] = b[i + 2] = b[i + 3]; return b;
    });

    // ───────── text in pictures ─────────

    static nint Request() { Load("Vision"); return Send(Send(C("VNRecognizeTextRequest"), S("alloc")), S("init")); }
    public static List<string> OcrLanguages() => Pool(() => { var r = Request(); if (r == 0) return new List<string>(); var l = Each(Send(r, S("supportedRecognitionLanguagesAndReturnError:"), 0)).Select(Text).ToList(); Send(r, S("release")); return l; });
    /// <summary>Reads the text in a picture (PNG, JPEG, HEIC…), on this Mac.</summary>
    public static List<SeenWord> Ocr(byte[] picture, string language = "") => Pool(() =>
    {
        var all = new List<SeenWord>(); var r = Request(); if (r == 0) throw new IOException("This Mac can't read text in pictures."); nint h = 0;
        try
        {
            Send(r, S("setRecognitionLevel:"), 0); Send(r, S("setUsesLanguageCorrection:"), 1);
            if (language != "") Send(r, S("setRecognitionLanguages:"), Send(C("NSArray"), S("arrayWithObject:"), Str(language))); else Send(r, S("setAutomaticallyDetectsLanguage:"), 1);
            h = Send(Send(C("VNImageRequestHandler"), S("alloc")), S("initWithData:options:"), Data(picture), Send(C("NSDictionary"), S("dictionary"))); nint err = 0;
            if (!Yes(Send(h, S("performRequests:error:"), Send(C("NSArray"), S("arrayWithObject:"), r), (nint)(&err)))) throw new IOException("The text couldn't be read: " + Text(err == 0 ? 0 : Send(err, S("localizedDescription"))));
            foreach (var o in Each(Send(r, S("results"))))
            {
                var best = Each(Send(o, S("topCandidates:"), 1)).FirstOrDefault(); if (best == 0) continue; var t = Text(Send(best, S("string"))); var line = SendR(o, S("boundingBox")); int i = 0;
                while (i < t.Length)
                {
                    while (i < t.Length && t[i] == ' ') i++; int e = i; while (e < t.Length && t[e] != ' ') e++; if (e == i) break; var q = Send(best, S("boundingBoxForRange:error:"), i, e - i, 0); var b = q == 0 ? line : SendR(q, S("boundingBox"));
                    if (b.W <= 0) b = new() { X = line.X + line.W * i / t.Length, Y = line.Y, W = line.W * (e - i) / t.Length, H = line.H }; int next = e; while (next < t.Length && t[next] == ' ') next++; all.Add(new(t[i..e], new Rect(b.X, 1 - b.Y - b.H, b.W, b.H), next >= t.Length)); i = next;
                }
            }
        }
        finally { if (h != 0) Send(h, S("release")); Send(r, S("release")); }
        return all;
    });
    /// <summary>The same as plain text, line by line.</summary>
    public static string OcrText(byte[] picture) => string.Concat(Ocr(picture).Select(w => w.Text + (w.LineEnd ? "\n" : " "))).Trim();

    // ───────── pictures ─────────

    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCreateWithData(nint data, nint options);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCreateWithURL(nint url, nint options);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCreateThumbnailAtIndex(nint s, nint i, nint options);
    [LibraryImport(ImageIO)] private static partial nint CGImageDestinationCreateWithData(nint data, nint type, nint count, nint options);
    [LibraryImport(ImageIO)] private static partial void CGImageDestinationAddImageFromSource(nint d, nint s, nint i, nint p);
    [LibraryImport(ImageIO)] private static partial void CGImageDestinationAddImage(nint d, nint image, nint p);
    [LibraryImport(ImageIO)] private static partial byte CGImageDestinationFinalize(nint d);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceGetCount(nint s);
    [LibraryImport(ImageIO)] private static partial nint CGImageSourceCopyPropertiesAtIndex(nint s, nint i, nint options);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    /// <summary>Any picture macOS knows (HEIC, TIFF, AVIF, JPEG XL, camera raw) as PNG bytes.</summary>
    public static byte[]? Picture(byte[] file) => Pool(() =>
    {
        var s = CGImageSourceCreateWithData(Data(file), 0); if (s == 0) return null; nint d = 0;
        try { if (CGImageSourceGetCount(s) == 0) return null; var to = Send(C("NSMutableData"), S("data")); d = CGImageDestinationCreateWithData(to, Str("public.png"), 1, 0); if (d == 0) return null; CGImageDestinationAddImageFromSource(d, s, 0, 0); if (CGImageDestinationFinalize(d) == 0) return null; var b = Bytes(to); return b.Length == 0 ? null : b; }
        finally { if (d != 0) CFRelease(d); CFRelease(s); }
    });
    static nint Dict(params (string K, nint V)[] kv) { var d = Send(C("NSMutableDictionary"), S("dictionary")); foreach (var (k, v) in kv) Send(d, S("setObject:forKey:"), v, Str(k)); return d; }
    static nint Num(int v) => Send(C("NSNumber"), S("numberWithInt:"), v);
    static nint True_ => Send(C("NSNumber"), S("numberWithBool:"), 1);
    /// <summary>A picture file scaled to at most <paramref name="px"/> on its long side, turned upright, as PNG or JPEG bytes. Fast: macOS uses the small copy cameras store.</summary>
    public static byte[]? Thumbnail(string path, int px, bool jpeg = false) => Pool(() =>
    {
        var s = CGImageSourceCreateWithURL(Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), 0); if (s == 0) return null; nint img = 0, d = 0;
        try
        {
            img = CGImageSourceCreateThumbnailAtIndex(s, 0, Dict(("kCGImageSourceCreateThumbnailFromImageAlways", True_), ("kCGImageSourceCreateThumbnailWithTransform", True_), ("kCGImageSourceThumbnailMaxPixelSize", Num(px)))); if (img == 0) return null;
            var to = Send(C("NSMutableData"), S("data")); d = CGImageDestinationCreateWithData(to, Str(jpeg ? "public.jpeg" : "public.png"), 1, 0); if (d == 0) return null; CGImageDestinationAddImage(d, img, 0); return CGImageDestinationFinalize(d) == 0 ? null : Bytes(to);
        }
        finally { if (d != 0) CFRelease(d); if (img != 0) CFRelease(img); CFRelease(s); }
    });
    /// <summary>What a picture says about itself (size, date, camera, place), flattened: "PixelWidth", "{Exif}.DateTimeOriginal", "{GPS}.Latitude"…</summary>
    public static Dictionary<string, string> PictureFacts(string path) => Pool(() =>
    {
        var all = new Dictionary<string, string>(); var s = CGImageSourceCreateWithURL(Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), 0); if (s == 0) return all; nint p = 0;
        try
        {
            p = CGImageSourceCopyPropertiesAtIndex(s, 0, 0); if (p == 0) return all; var dict = C("NSDictionary");
            void Walk(nint d, string at) { foreach (var k in Each(Send(d, S("allKeys")))) { var v = Send(d, S("objectForKey:"), k); if (Yes(Send(v, S("isKindOfClass:"), dict))) Walk(v, at + Text(k) + "."); else all[at + Text(k)] = Text(Send(v, S("description"))); } }
            Walk(p, "");
        }
        finally { if (p != 0) CFRelease(p); CFRelease(s); }
        return all;
    });

    // ───────── speaking (main thread) ─────────

    static nint _voice;
    /// <summary>The voices installed on this Mac: id, name, language ("en-US").</summary>
    public static List<(string Id, string Name, string Language)> Voices() => Pool(() => { Load("AppKit"); var c = C("NSSpeechSynthesizer"); return Each(Send(c, S("availableVoices"))).Select(v => { var a = Send(c, S("attributesForVoice:"), v); return (Text(v), Text(Send(a, S("objectForKey:"), Str("VoiceName"))), Text(Send(a, S("objectForKey:"), Str("VoiceLocaleIdentifier"))).Replace('_', '-')); }).Where(v => v.Item2.Length > 0).OrderBy(v => v.Item3).ThenBy(v => v.Item2).ToList(); });
    /// <summary>Speaks (rate 1 is normal). An empty voice is the Mac's own choice.</summary>
    public static void Speak(string text, string voice = "", double rate = 1) { if (Quiet) return; Pool(() => { Load("AppKit"); if (_voice == 0) _voice = Send(Send(C("NSSpeechSynthesizer"), S("alloc")), S("init")); Send(_voice, S("setVoice:"), voice == "" ? 0 : Str(voice)); SendF(_voice, S("setRate:"), (float)(185 * rate)); Send(_voice, S("startSpeakingString:"), Str(text)); return 0; }); }
    public static bool Speaking => _voice != 0 && Yes(Send(_voice, S("isSpeaking")));
    public static void Hush() { if (_voice != 0) Send(_voice, S("stopSpeaking")); }
}
