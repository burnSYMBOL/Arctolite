using System.Security.Cryptography;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using SkiaSharp;

namespace Arctolite.UI.Photos;

/// <summary>
/// The library's small pictures. Made once by macOS (or taken from the disk cache in the app's data folder), a few at a
/// time, newest request first, and only while somebody still wants them. In memory the latest ones up to a fixed size.
/// Used from the UI thread; the work happens beside it, on threads that only exist while there is something to do.
/// </summary>
public static class Thumbs
{
    /// <summary>One small picture in memory. Whoever shows it holds it (Take / Release), so it is never thrown away on screen.</summary>
    public sealed class Small { public required string Path; public Bitmap? Picture; public double Seconds; public int Px; public long Stamp; public bool Cloud; internal int Held; internal LinkedListNode<Small>? Node; internal long Cost => Picture is { } p ? 4L * p.PixelSize.Width * p.PixelSize.Height : 0; }
    sealed class Job { public required PhotoItem Item; public int Px; public required Func<bool> Wanted; public required Action<Small?> Done; }

    const long MemoryMax = 160L << 20, DiskMax = 1L << 30;
    static readonly Dictionary<string, Small> Mem = new(StringComparer.Ordinal); static readonly LinkedList<Small> Order = new(); static long _bytes;
    static readonly List<Job> Jobs = new(); static int _working; static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 5);
    static string Dir => Path.Combine(AppHost.DataDir(PhotosApp.Info), "Thumbnails");
    /// <summary>Counters for the checks.</summary>
    internal static int Made, FromDisk; internal static long InMemory => _bytes; internal static int Kept => Mem.Count;

    /// <summary>What is in memory for the photo right now, sharp or not. Give it back with <see cref="Release"/>.</summary>
    public static Small? Take(PhotoItem item) { if (!Mem.TryGetValue(item.Path, out var s) || s.Stamp != item.Stamp || s.Cloud != item.InCloud) return null; s.Held++; Order.Remove(s.Node!); Order.AddLast(s.Node!); return s; }
    public static void Release(Small? s) { if (s is null) return; s.Held--; if (s.Held <= 0 && s.Node is null) { s.Picture?.Dispose(); s.Picture = null; } }

    /// <summary>Steps of size, so a pinch doesn't make everything again.</summary>
    public static int Step(double px) => px <= 200 ? 200 : px <= 400 ? 400 : 720;

    /// <summary>Gets the photo's small picture (at least a <see cref="Step"/> big). <paramref name="done"/> comes on the UI thread; it must Release what it gets. Null: there is none.</summary>
    public static void Get(PhotoItem item, int px, Func<bool> wanted, Action<Small?> done)
    {
        px = Step(px); if (Take(item) is { } s) { if (s.Px >= px) { done(s); return; } Release(s); }
        lock (Jobs) { Jobs.Add(new Job { Item = item, Px = px, Wanted = wanted, Done = done }); if (_working >= Workers) return; _working++; } _ = Task.Run(Work);
    }

    static void Work()
    {
        while (true)
        {
            Job j; lock (Jobs) { if (Jobs.Count == 0) { _working--; return; } j = Jobs[^1]; Jobs.RemoveAt(Jobs.Count - 1); }
            if (!j.Wanted()) continue; Bitmap? pic = null; double len = 0;
            try { (pic, len) = Make(j.Item, j.Px); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or OutOfMemoryException) { Log.Info("Thumbnail: " + e.GetType().Name); }
            Dispatcher.UIThread.Post(() => j.Done(Keep(j.Item, j.Px, pic, len)), DispatcherPriority.Background);
        }
    }

    static Small Keep(PhotoItem i, int px, Bitmap? pic, double len)
    {
        if (Mem.TryGetValue(i.Path, out var had)) { if (had.Stamp == i.Stamp && had.Cloud == i.InCloud && had.Px >= px) { pic?.Dispose(); had.Held++; return had; } Drop(had); }
        var s = new Small { Path = i.Path, Picture = pic, Seconds = len, Px = px, Stamp = i.Stamp, Cloud = i.InCloud, Held = 1 }; Mem[i.Path] = s; s.Node = Order.AddLast(s); _bytes += s.Cost;
        for (var n = Order.First; n is not null && (_bytes > MemoryMax || Mem.Count > 20_000);) { var next = n.Next; if (n.Value.Held <= 0) Drop(n.Value); n = next; }
        return s;
    }
    static void Drop(Small s) { if (s.Node is null) return; _bytes -= s.Cost; Order.Remove(s.Node); s.Node = null; if (Mem.GetValueOrDefault(s.Path) == s) Mem.Remove(s.Path); if (s.Held <= 0) { s.Picture?.Dispose(); s.Picture = null; } }
    /// <summary>A picture changed (turned, edited): its small one is made again.</summary>
    public static void Forget(string path) { if (Mem.TryGetValue(path, out var s)) Drop(s); }

    // ───────── on disk: "AT1", the length in seconds, then a JPEG (PNG when see-through) ─────────

    static string FileFor(PhotoItem i, int px) { var h = Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{i.Path}|{i.Bytes}|{i.Stamp}|{(i.IsVideo ? 0 : PhotoEditIo.RecipeStamp(i.Path))}|{px}"))); return Path.Combine(Dir, h[..2], h[2..32]); }

    static (Bitmap? Picture, double Seconds) Make(PhotoItem i, int px)
    {
        var file = FileFor(i, px);
        try { if (File.Exists(file)) { var b = File.ReadAllBytes(file); if (b.Length >= 7 && b.AsSpan().StartsWith("AT1"u8)) { double len = BitConverter.ToSingle(b, 3); if (b.Length == 7) return (null, len); using var m = new MemoryStream(b, 7, b.Length - 7); var p = new Bitmap(m); Interlocked.Increment(ref FromDisk); return (p, len); } } }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { }
        // Only in iCloud: Apple Photos keeps a small picture of its own of those; it is asked for that, never for the photo.
        if (i.InCloud) { if (AppleLists.Small(i.Path, px) is not { } b) return (null, 0); using var m = new MemoryStream(b); return (new Bitmap(m), 0); }
        Interlocked.Increment(ref Made); Bitmap? pic; double seconds = 0; byte[] small = [];
        if (i.IsVideo) { (pic, seconds) = Imaging.Video(i.Path, px); if (pic is not null) small = Pack(pic, true); }
        else
        {
            var p = Imaging.Load(i.Path, px); if (p is not null && PhotoEditIo.LoadRecipe(i.Path) is { IsIdentity: false } r) p = PhotoEditIo.Apply(p, r); pic = p?.ToBitmap();
            if (p is not null) unsafe { fixed (byte* at = p.Data) small = Pack((nint)at, p.W, p.H, p.Opaque); }
        }
        // A picture that can't be read may only be half copied: it isn't remembered on disk, so it gets another chance.
        if (small.Length > 0) try { Storage.Put(file, [.. "AT1"u8, .. BitConverter.GetBytes((float)seconds), .. small]); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Thumbnail cache: " + e.GetType().Name); }
        return (pic, seconds);
    }
    static byte[] Pack(nint px, int w, int h, bool opaque) { using var p = new SKPixmap(new SKImageInfo(w, h, SKColorType.Bgra8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul), px, w * 4); using var d = p.Encode(opaque ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 84); return d?.ToArray() ?? []; }
    static unsafe byte[] Pack(Bitmap b, bool opaque) { int w = b.PixelSize.Width, h = b.PixelSize.Height; var buf = new byte[w * h * 4]; fixed (byte* p = buf) { b.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, buf.Length, w * 4); return Pack((nint)p, w, h, opaque); } }

    /// <summary>Keeps the cache on disk under its limit: the longest unused go first. Once, after the library was read.</summary>
    public static void Tidy() => Task.Run(() =>
    {
        try { if (!Directory.Exists(Dir)) return; var all = new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).ToList(); long sum = all.Sum(f => f.Length); if (sum <= DiskMax) return; foreach (var f in all.OrderBy(f => f.LastAccessTimeUtc)) { if (sum < DiskMax * 3 / 4) break; sum -= f.Length; f.Delete(); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Thumbnail cache: " + e.GetType().Name); }
    });
}

/// <summary>
/// An animated GIF or WebP, one composed frame at a time: only the frame on screen (and the next) are in memory, however
/// long it is. Null from <see cref="Open"/> when the picture doesn't move.
/// </summary>
public sealed class MovingPicture : IDisposable
{
    readonly SKCodec _codec; readonly SKBitmap _canvas; readonly SKCodecFrameInfo[] _info; readonly SKImageInfo _size; int _at = -1; bool _gone;
    MovingPicture(SKCodec c, SKImageInfo size) { _codec = c; _info = c.FrameInfo; _size = size; _canvas = new SKBitmap(size); }
    public int Count => _info.Length;
    public static MovingPicture? Open(string path)
    {
        if (!PhotoLibrary.CanMove(path)) return null;
        try { var c = SKCodec.Create(path); if (c is null) return null; if (c.FrameCount < 2 || c.Info.Width <= 0) { c.Dispose(); return null; } return new(c, new SKImageInfo(c.Info.Width, c.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul)); }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { Log.Info("Animation: " + e.GetType().Name); return null; }
    }
    /// <summary>The next frame (round and round) and how long it stays, in milliseconds. Any thread, one at a time.</summary>
    public (Bitmap Picture, int Ms)? Next()
    {
        lock (_canvas)
        {
            if (_gone) return null; int i = (_at + 1) % Count, over = _info[i].RequiredFrame; if (over != _at || over < 0) { _canvas.Erase(SKColors.Transparent); over = -1; }
            if (_codec.GetPixels(_size, _canvas.GetPixels(), new SKCodecOptions(i, over)) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) { if (i == 0) return null; _at = -1; return Count > 1 && i > 1 ? Next() : null; }
            _at = i; int d = _info[i].Duration; return (new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul, _canvas.GetPixels(), new PixelSize(_size.Width, _size.Height), new Vector(96, 96), _canvas.RowBytes), d <= 10 ? 100 : Math.Max(20, d));   // 0 or 10 ms means "default" to browsers
        }
    }
    public void Dispose() { lock (_canvas) { if (_gone) return; _gone = true; _codec.Dispose(); _canvas.Dispose(); } }
}
