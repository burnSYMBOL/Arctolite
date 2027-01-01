using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Core.Files;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite.Files;

/// <summary>Small things done to files without opening an app: turning and converting pictures, making PDFs. macOS' own tools do the work; a new file is whole before it gets its name, and what is replaced goes to the Trash.</summary>
public static unsafe partial class QuickActions
{
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", IO = "/System/Library/Frameworks/ImageIO.framework/ImageIO", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [StructLayout(LayoutKind.Sequential)] struct Box { public double X, Y, W, H; }
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    [LibraryImport(IO)] private static partial nint CGImageSourceCreateWithURL(nint url, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceCreateThumbnailAtIndex(nint s, nint i, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceCopyPropertiesAtIndex(nint s, nint i, nint options);
    [LibraryImport(IO)] private static partial nint CGImageSourceGetCount(nint s);
    [LibraryImport(IO)] private static partial nint CGImageSourceGetType(nint s);
    [LibraryImport(IO)] private static partial nint CGImageDestinationCreateWithURL(nint url, nint type, nint count, nint options);
    [LibraryImport(IO)] private static partial void CGImageDestinationAddImage(nint d, nint image, nint properties);
    [LibraryImport(IO)] private static partial byte CGImageDestinationFinalize(nint d);
    [LibraryImport(IO)] private static partial byte CGImageDestinationCopyImageSource(nint d, nint source, nint options, nint* error);
    [LibraryImport(CG)] private static partial nint CGImageGetWidth(nint i);
    [LibraryImport(CG)] private static partial nint CGImageGetHeight(nint i);
    [LibraryImport(CG)] private static partial void CGImageRelease(nint i);
    [LibraryImport(CG)] private static partial nint CGPDFContextCreateWithURL(nint url, Box* box, nint info);
    [LibraryImport(CG)] private static partial void CGPDFContextBeginPage(nint c, nint info);
    [LibraryImport(CG)] private static partial void CGPDFContextEndPage(nint c);
    [LibraryImport(CG)] private static partial void CGPDFContextClose(nint c);
    [LibraryImport(CG)] private static partial void CGContextRelease(nint c);
    [LibraryImport(CG)] private static partial void CGContextDrawImage(nint c, Box r, nint img);
    [LibraryImport(CG)] private static partial void CGContextDrawPDFPage(nint c, nint page);
    [LibraryImport(CG)] private static partial void CGContextTranslateCTM(nint c, double x, double y);
    [LibraryImport(CG)] private static partial void CGContextRotateCTM(nint c, double a);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentCreateWithURL(nint url);
    [LibraryImport(CG)] private static partial void CGPDFDocumentRelease(nint d);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetNumberOfPages(nint d);
    [LibraryImport(CG)] private static partial nint CGPDFDocumentGetPage(nint d, nint n);
    [LibraryImport(CG)] private static partial byte CGPDFDocumentIsUnlocked(nint d);
    [LibraryImport(CG)] private static partial Box CGPDFPageGetBoxRect(nint p, int box);
    [LibraryImport(CG)] private static partial int CGPDFPageGetRotationAngle(nint p);

    static nint Url(string p) => Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(p)); static nint Num(double v) => Mac.SendD(Mac.C("NSNumber"), Mac.S("numberWithDouble:"), v); static nint Yes => Mac.Send(Mac.C("NSNumber"), Mac.S("numberWithBool:"), 1);
    static nint Dict(params (string Key, nint Value)[] l) { var d = Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionary")); foreach (var (k, v) in l) Mac.Send(d, Mac.S("setObject:forKey:"), v, Mac.Str(k)); return d; }

    public sealed record Format(string Name, string Ext, string Type, string About);
    public static readonly Format[] Formats = [new("JPEG", ".jpg", "public.jpeg", "small, opens everywhere"), new("HEIC", ".heic", "public.heic", "smaller still, for Apple's devices"), new("PNG", ".png", "public.png", "exact, for drawings and screenshots"), new("TIFF", ".tiff", "public.tiff", "exact and large, for printing")];
    /// <summary>Can be turned here: one picture in a kind macOS can write.</summary>
    public static bool Turns(string ext) => ext is ".jpg" or ".jpeg" or ".png" or ".heic" or ".heif" or ".tif" or ".tiff" or ".bmp";
    public static bool ToPdf(string ext) => Kinds.Picture(ext) || ext is ".pdf" or ".txt" or ".md" or ".markdown" or ".csv" or ".log";

    /// <summary>A new file beside others: made under an unfinished name, given its real one when it's whole.</summary>
    static Step Fresh(string folder, string name, Action<string> make) { if (Guard.WhyClosed(folder) is { } no) throw new IOException(no); var id = Guid.NewGuid().ToString("N")[..12]; var part = $"{folder}/{Transfer.PartName}{id}-1{Path.GetExtension(name)}"; using (Unfinished.Note(folder, id)) try { make(part); if (Disk.Peek(part) is not { Kind: Kind.File, Size: > 0 }) throw new IOException($"“{name}” couldn't be made."); while (true) { var to = folder.TrimEnd('/') + "/" + Transfer.Free(folder, name, false, false); try { Disk.Place(part, to); return new("", to, Disk.Look(to).Ino); } catch (DiskError e) when (e.Errno == DiskError.Exists) { } } } finally { Disk.Wipe(part); } }
    /// <summary>The changed file takes the old one's place; the old one goes to the Trash.</summary>
    static Step Instead(string path, Action<string> make)
    {
        if (Guard.WhyFixed(path) is { } no) throw new IOException(no); var folder = Disk.Parent(path); var id = Guid.NewGuid().ToString("N")[..12]; var part = $"{folder}/{Transfer.PartName}{id}-1{Path.GetExtension(path)}"; var was = Disk.Look(path);
        using (Unfinished.Note(folder, id)) try
        {
            make(part); if (Disk.Peek(part) is not { Kind: Kind.File, Size: > 0 }) throw new IOException($"“{Disk.Name(path)}” couldn't be changed."); foreach (var a in new[] { "com.apple.metadata:_kMDItemUserTags", "com.apple.FinderInfo" }) if (Disk.Attribute(path, a) is { } v) Disk.SetAttribute(part, a, v); try { File.SetCreationTimeUtc(part, was.Created.ToUniversalTime()); } catch (IOException) { }
            if (Bin.Put(path) is not { } old) throw new IOException($"The old “{Disk.Name(path)}” couldn't be put in the Trash, so it stays as it is."); try { Disk.Place(part, path); } catch { if (old.Length > 0) Disk.Place(old, path); throw; } if (old.Length > 0) TrashCan.Note([new(path, old, was.Ino)]); return new(path, path, Disk.Look(path).Ino, old);
        }
        finally { Disk.Wipe(part); }
    }

    /// <summary>Turns a picture by a quarter. Photos keep every pixel as it was (only the note which way is up changes), others are written anew without loss.</summary>
    public static Step Turn(string path, bool left) => Instead(path, to =>
    {
        var ext = Path.GetExtension(path).ToLowerInvariant(); if (ext is not (".jpg" or ".jpeg" or ".heic" or ".heif")) { Sips("-r", left ? "270" : "90", path, "--out", to); return; }
        Mac.Pool(() =>
        {
            var s = CGImageSourceCreateWithURL(Url(path), 0); if (s == 0) throw new IOException($"“{Disk.Name(path)}” can't be read as a picture."); nint d = 0, p = 0;
            try
            {
                p = CGImageSourceCopyPropertiesAtIndex(s, 0, 0); var o = p == 0 ? 0 : Mac.Send(p, Mac.S("objectForKey:"), Mac.Str("Orientation")); int now = o == 0 ? 1 : (int)Mac.Send(o, Mac.S("integerValue")); int[] right = [6, 7, 8, 5, 2, 3, 4, 1], leftOf = [8, 5, 6, 7, 4, 1, 2, 3]; int next = (left ? leftOf : right)[Math.Clamp(now, 1, 8) - 1];
                d = CGImageDestinationCreateWithURL(Url(to), CGImageSourceGetType(s), 1, 0); nint err = 0; if (d == 0 || CGImageDestinationCopyImageSource(d, s, Dict(("kCGImageDestinationOrientation", Num(next))), &err) == 0) throw new IOException($"“{Disk.Name(path)}” couldn't be turned."); return 0;
            }
            finally { if (d != 0) CFRelease(d); if (p != 0) CFRelease(p); CFRelease(s); }
        });
    });
    static void Sips(params string[] a) { var i = new ProcessStartInfo("/usr/bin/sips") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true }; foreach (var x in a) i.ArgumentList.Add(x); using var p = Process.Start(i) ?? throw new IOException("macOS couldn't start its picture tool."); var o = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEnd(); p.WaitForExit(); o.Wait(); if (p.ExitCode != 0) throw new IOException("macOS couldn't write this kind of picture."); }

    /// <summary>A copy in another format, beside the original.</summary>
    /// <param name="longest">The longer side at most this many pixels; 0: as it is.</param>
    /// <param name="keep">Keeps what the camera noted (date, camera, place). Otherwise only the picture.</param>
    public static Step Convert(string path, Format to, int longest, bool keep, double quality = 0.88) => Fresh(Disk.Parent(path), Path.GetFileNameWithoutExtension(path) + to.Ext, part => Mac.Pool(() =>
    {
        var s = CGImageSourceCreateWithURL(Url(path), 0); if (s == 0 || CGImageSourceGetCount(s) == 0) { if (s != 0) CFRelease(s); throw new IOException($"“{Disk.Name(path)}” can't be read as a picture."); } nint img = 0, d = 0, p = 0;
        try
        {
            img = Picture(s, longest); if (img == 0) throw new IOException($"“{Disk.Name(path)}” can't be read as a picture."); p = keep ? CGImageSourceCopyPropertiesAtIndex(s, 0, 0) : 0; var props = p == 0 ? Dict() : Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionaryWithDictionary:"), p);
            foreach (var k in new[] { "PixelWidth", "PixelHeight", "ProfileName" }) Mac.Send(props, Mac.S("removeObjectForKey:"), Mac.Str(k)); Mac.Send(props, Mac.S("setObject:forKey:"), Num(1), Mac.Str("Orientation")); Mac.Send(props, Mac.S("setObject:forKey:"), Num(quality), Mac.Str("kCGImageDestinationLossyCompressionQuality")); if (Mac.Send(props, Mac.S("objectForKey:"), Mac.Str("{TIFF}")) is not 0 and var tiff) { var t = Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionaryWithDictionary:"), tiff); Mac.Send(t, Mac.S("removeObjectForKey:"), Mac.Str("Orientation")); Mac.Send(props, Mac.S("setObject:forKey:"), t, Mac.Str("{TIFF}")); }
            d = CGImageDestinationCreateWithURL(Url(part), Mac.Str(to.Type), 1, 0); if (d == 0) throw new IOException($"macOS can't write {to.Name} pictures."); CGImageDestinationAddImage(d, img, props); if (CGImageDestinationFinalize(d) == 0) throw new IOException($"“{Disk.Name(path)}” couldn't be written as {to.Name}."); return 0;
        }
        finally { if (d != 0) CFRelease(d); if (p != 0) CFRelease(p); if (img != 0) CGImageRelease(img); CFRelease(s); }
    }));
    /// <summary>The picture the right way up, no larger than asked.</summary>
    static nint Picture(nint source, int longest)
    {
        int most = 30000; var p = CGImageSourceCopyPropertiesAtIndex(source, 0, 0); if (p != 0) { int V(string k) => Mac.Send(p, Mac.S("objectForKey:"), Mac.Str(k)) is not 0 and var n ? (int)Mac.Send(n, Mac.S("integerValue")) : 0; most = Math.Max(1, Math.Max(V("PixelWidth"), V("PixelHeight"))); CFRelease(p); } if (longest > 0) most = Math.Min(most, longest);
        return CGImageSourceCreateThumbnailAtIndex(source, 0, Dict(("kCGImageSourceCreateThumbnailFromImageAlways", Yes), ("kCGImageSourceCreateThumbnailWithTransform", Yes), ("kCGImageSourceThumbnailMaxPixelSize", Num(most))));
    }

    /// <summary>One PDF of pictures, PDFs and plain texts, in the order given.</summary>
    public static Step Pdf(IReadOnlyList<string> items, string folder, string name, IProgress<Going>? tell = null, CancellationToken stop = default) => Fresh(folder, name + ".pdf", part => Mac.Pool(() =>
    {
        var box = new Box { W = 595, H = 842 }; var c = CGPDFContextCreateWithURL(Url(part), &box, Dict(("kCGPDFContextCreator", Mac.Str("Arctolite Files")))); if (c == 0) throw new IOException("The PDF couldn't be made.");
        try { for (int i = 0; i < items.Count; i++) { stop.ThrowIfCancellationRequested(); tell?.Report(new(Disk.Name(items[i]), 0, 0, i, items.Count)); Mac.Pool(() => { Add(c, items[i]); return 0; }); } } finally { CGPDFContextClose(c); CGContextRelease(c); } return 0;
    }));
    static void Begin(nint c, double w, double h) { var b = new Box { W = w, H = h }; CGPDFContextBeginPage(c, Dict(("MediaBox", Mac.Data(new ReadOnlySpan<byte>(&b, sizeof(Box)).ToArray())))); }
    static void Add(nint c, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant(); var n = Disk.Name(path);
        if (ext == ".pdf") { Pages(c, path, n); return; }
        if (Kinds.Picture(ext))
        {
            var s = CGImageSourceCreateWithURL(Url(path), 0); var img = s == 0 ? 0 : Picture(s, 6000); if (s != 0) CFRelease(s); if (img == 0) throw new IOException($"“{n}” can't be read as a picture."); double w = CGImageGetWidth(img), h = CGImageGetHeight(img), k = w > h ? Math.Min(842 / w, 842 / h) : Math.Min(842 / h, 842 / w); w *= k; h *= k; Begin(c, w, h); CGContextDrawImage(c, new Box { W = w, H = h }, img); CGPDFContextEndPage(c); CGImageRelease(img); return;
        }
        var tmp = Path.Combine(Path.GetTempPath(), "arctolite-" + Guid.NewGuid().ToString("N") + ".pdf"); try { File.WriteAllBytes(tmp, TextPdf.Make(n, File.ReadAllLines(path).Select(l => new TextPdf.Line(l)))); Pages(c, tmp, n); } finally { File.Delete(tmp); }
    }
    static void Pages(nint c, string path, string name)
    {
        var d = CGPDFDocumentCreateWithURL(Url(path)); if (d == 0) throw new IOException($"“{name}” can't be read as a PDF.");
        try
        {
            if (CGPDFDocumentIsUnlocked(d) == 0) throw new IOException($"“{name}” has a password, so it can't be put into another PDF.");
            for (nint i = 1, n = CGPDFDocumentGetNumberOfPages(d); i <= n; i++) { var p = CGPDFDocumentGetPage(d, i); if (p == 0) continue; var b = CGPDFPageGetBoxRect(p, 1); int turn = (CGPDFPageGetRotationAngle(p) % 360 + 360) % 360; double w = turn % 180 == 0 ? b.W : b.H, h = turn % 180 == 0 ? b.H : b.W; Begin(c, w, h); if (turn == 90) { CGContextTranslateCTM(c, 0, h); CGContextRotateCTM(c, -Math.PI / 2); } else if (turn == 180) { CGContextTranslateCTM(c, w, h); CGContextRotateCTM(c, Math.PI); } else if (turn == 270) { CGContextTranslateCTM(c, w, 0); CGContextRotateCTM(c, Math.PI / 2); } CGContextTranslateCTM(c, -b.X, -b.Y); CGContextDrawPDFPage(c, p); CGPDFContextEndPage(c); }
        }
        finally { CGPDFDocumentRelease(d); }
    }

    /// <summary>An empty text file.</summary>
    public static Step NewText(string folder, string name) { if (Guard.WhyClosed(folder) is { } no) throw new IOException(no); var to = folder.TrimEnd('/') + "/" + Transfer.Free(folder, Names.Typed(name), false, false); using (new FileStream(to, FileMode.CreateNew)) { } return new("", to, Disk.Look(to).Ino); }
    /// <summary>A link that leads to something.</summary>
    public static Step Link(string path, string folder) { if (Guard.WhyClosed(folder) is { } no) throw new IOException(no); var n = Disk.Name(path); var e = Path.GetExtension(n); var to = folder.TrimEnd('/') + "/" + Transfer.Free(folder, Disk.Parent(path) == folder ? n[..^e.Length] + " link" + e : n, false, false); File.CreateSymbolicLink(to, path); return new("", to, Disk.Look(to).Ino); }

    // ───────── locked up with a password ─────────

    /// <summary>A zip with a password (AES-256), beside the things in it.</summary>
    public static Step LockedZip_(IReadOnlyList<string> items, string folder, string password, IProgress<Going>? tell, CancellationToken stop)
    {
        var list = Transfer.Outermost(items); if (list.Count == 0) throw new IOException("There's nothing to compress."); var all = new List<LockedZip.Item>(); long total = 0, done = 0, told = 0; var now = "";
        void Take(string p, string at) { stop.ThrowIfCancellationRequested(); var s = Disk.Look(p); if (Disk.Name(p) == ".DS_Store") return; if (s.Kind == Kind.Folder) { all.Add(new(at, true, s.Modified, null, s.Mode)); foreach (var c in Disk.In(p)) Take(c, at + "/" + Names.Shown(Disk.Name(c)).Replace('/', ':')); } else if (s.Kind == Kind.File) { total += s.Size; all.Add(new(at, false, s.Modified, () => { now = Disk.Name(p); return File.OpenRead(p); }, s.Mode)); } else if (s.Kind == Kind.Link) { var to = System.Text.Encoding.UTF8.GetBytes(new FileInfo(p).LinkTarget ?? ""); all.Add(new(at, false, s.Modified, () => new MemoryStream(to), 0x1ED, true)); } } foreach (var i in list) Take(i, Disk.Name(i));
        return Fresh(folder, (list.Count == 1 ? Disk.Name(list[0]) : "Archive") + ".zip", part => { using var f = new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite); LockedZip.Write(f, all, password, n => { done += n; if (Environment.TickCount64 - told > 80) { told = Environment.TickCount64; tell?.Report(new(now, done, total, 0, 0)); } }, stop); });
    }
    /// <summary>A disk image with a password (AES-256): every Mac opens it with a double click, and even the names are locked.</summary>
    public static Step LockedImage(IReadOnlyList<string> items, string folder, string password, CancellationToken stop)
    {
        var list = Transfer.Outermost(items); if (list.Count == 0) throw new IOException("There's nothing to compress."); var id = Guid.NewGuid().ToString("N")[..12]; var stage = $"{folder}/{Transfer.PartName}{id}-2"; var name = list.Count == 1 ? Path.GetFileNameWithoutExtension(Disk.Name(list[0])) : "Archive"; if (name.Length == 0) name = "Archive"; if (Guard.WhyClosed(folder) is { } no) throw new IOException(no);
        using (Unfinished.Note(folder, id)) try
        {
            Disk.MakeFolder(stage, true); foreach (var i in list) { stop.ThrowIfCancellationRequested(); var o = Transfer.Stage(i, stage, stop); if (o.Cancelled) throw new OperationCanceledException(stop); if (!o.Good) throw new IOException(o.Problems[0]); }
            return Fresh(folder, name + ".dmg", part =>
            {
                var i = new ProcessStartInfo("/usr/bin/hdiutil") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true }; foreach (var a in new[] { "create", "-quiet", "-encryption", "AES-256", "-stdinpass", "-format", "UDZO", "-fs", "HFS+", "-volname", name, "-srcfolder", stage, part }) i.ArgumentList.Add(a);
                using var p = Process.Start(i) ?? throw new IOException("macOS couldn't start its disk image tool."); p.StandardInput.Write(password); p.StandardInput.Close(); using var _ = stop.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } }); var err = p.StandardError.ReadToEndAsync(); p.StandardOutput.ReadToEnd(); p.WaitForExit(); stop.ThrowIfCancellationRequested(); if (p.ExitCode != 0) { Log.Info("hdiutil: " + p.ExitCode); throw new IOException(err.Result.Contains("space", StringComparison.OrdinalIgnoreCase) ? "There isn't enough space on the drive." : "The disk image couldn't be made."); }
            });
        }
        finally { Disk.Wipe(stage); }
    }
}
