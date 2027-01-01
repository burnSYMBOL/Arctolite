using System.Diagnostics;
using System.Text;
using Arctolite.UI.Photos;
using SkiaSharp;

namespace Arctolite.Checks;

/// <summary>Makes the pictures the checks look at, in the checks' own folder. The user's Pictures folder is never touched.</summary>
static class TestPictures
{
    public static readonly SKColor Red = new(230, 40, 40), Green = new(40, 200, 60), Blue = new(40, 70, 230), Yellow = new(240, 220, 40);
    public static void Run(string exe, params string[] args) { var i = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true }; foreach (var a in args) i.ArgumentList.Add(a); using var p = Process.Start(i)!; p.OutputDataReceived += (_, _) => { }; p.ErrorDataReceived += (_, _) => { }; p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.WaitForExit(); }
    public static void Date(string file, DateTime at) { File.SetLastWriteTime(file, at); File.SetCreationTime(file, at); }
    static byte[] Jpeg(SKBitmap b, int q = 92) { using var d = b.Encode(SKEncodedImageFormat.Jpeg, q); return d.ToArray(); }

    /// <summary>A small landscape: sky, sun, hills, in colours of its own.</summary>
    public static SKBitmap Scene(int w, int h, int seed)
    {
        var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque)); using var c = new SKCanvas(b); var r = new Random(seed); float hue = r.Next(360); using var sky = SKShader.CreateLinearGradient(new(0, 0), new(0, h), [SKColor.FromHsv(hue, 55, 95), SKColor.FromHsv((hue + 40) % 360, 30, 100)], SKShaderTileMode.Clamp); using var p = new SKPaint { Shader = sky, IsAntialias = true }; c.DrawRect(0, 0, w, h, p); p.Shader = null;
        p.Color = new SKColor(255, 250, 220); c.DrawCircle(w * (0.2f + 0.6f * r.NextSingle()), h * (0.2f + 0.2f * r.NextSingle()), Math.Min(w, h) * 0.09f, p);
        for (int l = 0; l < 3; l++) { using var path = new SKPath(); path.MoveTo(0, h); float at = h * (0.5f + l * 0.15f), k = r.NextSingle() * 6; for (int x = 0; x <= w; x += Math.Max(1, w / 60)) path.LineTo(x, at + h * 0.07f * MathF.Sin(k + x * 7f / w * (1 + l * 0.4f))); path.LineTo(w, h); p.Color = SKColor.FromHsv((hue + 150 + l * 25) % 360, 45, 70 - l * 18); c.DrawPath(path, p); } return b;
    }
    /// <summary>Four colours in the corners: red, green / blue, yellow.</summary>
    public static SKBitmap Corners(int w, int h) { var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque)); using var c = new SKCanvas(b); using var p = new SKPaint(); void Q(float x, float y, SKColor k) { p.Color = k; c.DrawRect(x, y, w / 2f, h / 2f, p); } Q(0, 0, Red); Q(w / 2f, 0, Green); Q(0, h / 2f, Blue); Q(w / 2f, h / 2f, Yellow); return b; }
    /// <summary>How a camera stores an upright picture under an orientation note.</summary>
    static SKBitmap Stored(SKBitmap up, int o)
    {
        int W = up.Width, H = up.Height; var b = new SKBitmap(new SKImageInfo(o >= 5 ? H : W, o >= 5 ? W : H, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { var (a, c) = o switch { 2 => (W - 1 - x, y), 3 => (W - 1 - x, H - 1 - y), 4 => (x, H - 1 - y), 5 => (y, x), 6 => (y, W - 1 - x), 7 => (H - 1 - y, W - 1 - x), 8 => (H - 1 - y, x), _ => (x, y) }; b.SetPixel(a, c, up.GetPixel(x, y)); } return b;
    }

    /// <summary>EXIF as a camera writes it (big-endian): make, model, orientation (0: leaves it out), date, exposure, lens, place.</summary>
    static byte[] Exif(int orientation, DateTime? at = null)
    {
        var d = new List<byte>(); void U16(int v) { d.Add((byte)(v >> 8)); d.Add((byte)v); } void U32(int v) { U16(v >> 16); U16(v & 0xFFFF); }
        byte[] A(string s) => Encoding.ASCII.GetBytes(s + "\0"); byte[] R(params (int N, int D)[] r) => r.SelectMany(x => new[] { x.N, x.D }).SelectMany(v => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }).ToArray();
        int Ifd(List<(int Tag, int Type, int Count, byte[]? Data, int Value)> e, int at) { int data = at + 2 + e.Count * 12 + 4; var tail = new List<byte>(); U16(e.Count); foreach (var (t, ty, n, b, v) in e.OrderBy(x => x.Tag)) { U16(t); U16(ty); U32(n); if (b is null) { if (ty == 3) { U16(v); U16(0); } else U32(v); } else if (b.Length <= 4) { d.AddRange(b); for (int i = b.Length; i < 4; i++) d.Add(0); } else { U32(data + tail.Count); tail.AddRange(b); if ((tail.Count & 1) == 1) tail.Add(0); } } U32(0); d.AddRange(tail); return at + 2 + e.Count * 12 + 4 + tail.Count; }
        d.AddRange("MM\0*"u8.ToArray()); U32(8); byte[] make = A("Fernlight"), model = A("Fernlight X100"), when = A((at ?? new DateTime(2023, 7, 14, 18, 30, 5)).ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)), lens = A("23mm f/2"); List<(int, int, int, byte[]?, int)> First(int exif, int gps) { var l = new List<(int, int, int, byte[]?, int)> { (0x10F, 2, make.Length, make, 0), (0x110, 2, model.Length, model, 0), (0x8769, 4, 1, null, exif), (0x8825, 4, 1, null, gps) }; if (orientation > 0) l.Add((0x112, 3, 1, null, orientation)); return l; }
        var ex = new List<(int, int, int, byte[]?, int)> { (0x829A, 5, 1, R((1, 250)), 0), (0x829D, 5, 1, R((28, 10)), 0), (0x8827, 3, 1, null, 400), (0x9003, 2, when.Length, when, 0), (0x920A, 5, 1, R((23, 1)), 0), (0xA434, 2, lens.Length, lens, 0) }; var gp = new List<(int, int, int, byte[]?, int)> { (1, 2, 2, A("N"), 0), (2, 5, 3, R((39, 1), (6, 1), (1116, 100)), 0), (3, 2, 2, A("W"), 0), (4, 5, 3, R((84, 1), (30, 1), (4320, 100)), 0) };
        int a = Ifd(First(0, 0), 8); d.RemoveRange(8, d.Count - 8); int g = a; Ifd(ex, a); g = d.Count - (d.Count - a) + (d.Count - 8); d.RemoveRange(8, d.Count - 8); int exAt = a, gpAt = g; Ifd(First(exAt, gpAt), 8); Ifd(ex, exAt); Ifd(gp, gpAt); return d.ToArray();
    }
    static byte[] WithSegment(byte[] jpeg, byte[] body) => [.. jpeg.AsSpan(0, 2), 0xFF, 0xE1, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body, .. jpeg.AsSpan(2)];
    public static byte[] Photo(SKBitmap b, int orientation, DateTime? taken = null) => WithSegment(Jpeg(b), [.. "Exif\0\0"u8, .. Exif(orientation, taken)]);

    public static void Make(string dir, string tmp)
    {
        Directory.CreateDirectory(tmp); string In(string album, string name) { var f = Path.Combine(dir, album); Directory.CreateDirectory(f); return Path.Combine(f, name); } var day = new DateTime(2024, 3, 2, 10, 15, 0);
        for (int i = 0; i < 40; i++) { using var b = Scene(i % 3 == 0 ? 600 : 900, i % 3 == 0 ? 900 : 600, i); var f = In(i % 2 == 0 ? "Holiday" : "Garden", $"IMG_{1000 + i}.jpg"); File.WriteAllBytes(f, Photo(b, 1, i == 0 ? null : day.AddDays(i * 9))); Date(f, day.AddDays(i * 9)); }
        var late = new DateTime(2025, 5, 1, 9, 0, 0); void Put(string file, byte[] bytes) { File.WriteAllBytes(file, bytes); Date(file, late); late = late.AddHours(1); } using var up = Corners(60, 40); for (int o = 1; o <= 8; o++) { using var s = Stored(up, o); Put(In("Turned", $"turn-{o}.jpg"), Photo(s, o, late)); }
        Put(In("Turned", "no-note.jpg"), Photo(up, 0, late)); Put(In("Turned", "no-exif.jpg"), Jpeg(up)); using (var big = Corners(600, 400)) { using var png = big.Encode(SKEncodedImageFormat.Png, 100); Put(In("Edits", "corners.png"), png.ToArray()); Put(In("Edits", "corners.jpg"), Photo(big, 1)); Put(In("Edits", "sideways.jpg"), Photo(Stored(big, 6), 6)); File.WriteAllBytes(tmp + "/c.png", png.ToArray()); }
        using (var see = new SKBitmap(300, 200)) { see.Erase(SKColors.Transparent); using var c = new SKCanvas(see); using var p = new SKPaint { Color = Red }; c.DrawCircle(150, 100, 80, p); using var d = see.Encode(SKEncodedImageFormat.Png, 100); Put(In("Edits", "see-through.png"), d.ToArray()); }
        using (var s = Scene(1600, 1200, 99)) File.WriteAllBytes(tmp + "/s.jpg", Photo(s, 1, late.AddHours(3))); void Sips(string to, string format, string from) { Run("/usr/bin/sips", "-s", "format", format, from, "--out", to); if (File.Exists(to)) { Date(to, late); late = late.AddHours(1); } }
        Sips(In("Kinds", "phone.HEIC"), "heic", tmp + "/s.jpg"); Sips(In("Kinds", "scan.tiff"), "tiff", tmp + "/s.jpg"); Sips(In("Kinds", "modern.avif"), "avif", tmp + "/s.jpg"); Sips(In("Kinds", "old.bmp"), "bmp", tmp + "/s.jpg"); Sips(In("Live", "IMG_LIVE.HEIC"), "heic", tmp + "/s.jpg");
        void Ff(string to, params string[] a) { Run("/opt/homebrew/bin/ffmpeg", ["-v", "error", "-y", .. a, to]); if (File.Exists(to)) { Date(to, late); late = late.AddHours(1); } } string src = "testsrc=size=320x240:rate=10:duration=2";
        Ff(In("Kinds", "moving.gif"), "-f", "lavfi", "-i", src); { var web = In("Kinds", "moving.webp"); Run("/usr/bin/env", "python3", "-c", "import sys; from PIL import Image as I; g=I.open(sys.argv[1]); f=[]\nfor i in range(g.n_frames): g.seek(i); f.append(g.convert('RGB'))\nf[0].save(sys.argv[2], save_all=True, append_images=f[1:], duration=100, loop=0)", In("Kinds", "moving.gif"), web); if (File.Exists(web)) Date(web, late); } Ff(In("Kinds", "clip.mp4"), "-f", "lavfi", "-i", "testsrc=size=640x360:rate=25:duration=12", "-pix_fmt", "yuv420p"); Ff(In("Kinds", "other.mkv"), "-f", "lavfi", "-i", src, "-pix_fmt", "yuv420p");
        Ff(tmp + "/m.mov", "-f", "lavfi", "-i", "testsrc=size=640x480:rate=30:duration=1.5", "-pix_fmt", "yuv420p"); File.Copy(tmp + "/m.mov", In("Live", "IMG_LIVE.MOV")); Date(In("Live", "IMG_LIVE.MOV"), late); Ff(tmp + "/m.mp4", "-f", "lavfi", "-i", "testsrc=size=640x480:rate=30:duration=1", "-pix_fmt", "yuv420p"); Ff(tmp + "/r.mp4", "-display_rotation", "-90", "-i", tmp + "/m.mp4", "-c", "copy");
        var clip = File.ReadAllBytes(tmp + "/m.mp4"); using (var s = Scene(800, 600, 7)) Put(In("Live", "pixel-motion.jpg"), [.. WithSegment(Jpeg(s), [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.ASCII.GetBytes($"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" GCamera:MicroVideo=\"1\" GCamera:MicroVideoOffset=\"{clip.Length}\"/></rdf:RDF></x:xmpmeta>")]), .. clip]);
        using (var huge = Scene(12000, 9000, 5)) Put(In("Odd", "huge 12000x9000.jpg"), Jpeg(huge, 80)); var good = File.ReadAllBytes(tmp + "/s.jpg"); Put(In("Odd", "empty.jpg"), []); Put(In("Odd", "garbage.png"), Encoding.ASCII.GetBytes("this is not a picture at all")); Put(In("Odd", "half.jpg"), good[..(good.Length / 2)]); Put(In("Odd", "Zoë's “trip” 100% #1 – 東京 🌄.jpg"), Photo(up, 1, late)); Put(In("Odd", new string('x', 200) + ".jpg"), Photo(up, 1, late));
        using (var pano = Scene(4000, 500, 3)) Put(In("Odd", "panorama.jpg"), Jpeg(pano)); Put(In("Screenshots", "Screenshot 2025-05-02 at 10.00.00.png"), File.ReadAllBytes(tmp + "/c.png"));
        // Never to be seen: inside Apple Photos' library, hidden, not a picture.
        Put(In("Photos Library.photoslibrary/originals/A", "A1B2.jpg"), Photo(up, 1)); Put(In("Photos Library.photoslibrary/resources", "x.jpg"), Photo(up, 1)); Put(In("Garden", ".hidden.jpg"), Photo(up, 1)); Put(In("Garden", "notes.txt"), [65]);
    }
    /// <summary>Thousands of small files.</summary>
    public static void Many(string dir, int n)
    {
        var kinds = Enumerable.Range(0, 24).Select(i => { using var b = Scene(480, 360, 500 + i); return Jpeg(b, 80); }).ToArray(); for (int f = 0; f < 20; f++) Directory.CreateDirectory(Path.Combine(dir, "Year " + (2000 + f))); var t = new DateTime(2000, 1, 5);
        Parallel.For(0, n, i => { var p = Path.Combine(dir, "Year " + (2000 + i * 20 / n), $"P{i:00000}.jpg"); File.WriteAllBytes(p, kinds[i % 24]); Date(p, t.AddHours(i * 17.5)); });
    }
}
