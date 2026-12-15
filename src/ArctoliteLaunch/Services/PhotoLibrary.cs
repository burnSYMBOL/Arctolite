using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>One picture or video in the library.</summary>
public sealed class PhotoItem
{
    public required string Path { get; init; }
    public DateTime Date { get; init; }
    public bool IsVideo { get; init; }
    /// <summary>A Live Photo's video (the iPhone's .MOV next to the picture), when it has one.</summary>
    public string? Motion { get; init; }
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>
/// Arctolite Photos' library: finds pictures and videos (Pictures, OneDrive Pictures, your own folders), loads
/// thumbnails (from Windows' thumbnail cache, so even big libraries are quick), decodes full pictures the right
/// way up, reads photo details, and does the IrfanView-style chores: rotate, flip, save as, set as wallpaper.
/// </summary>
public static class PhotoLibrary
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".hif", ".avif", ".jxr", ".wdp", ".hdp",
        ".dds", ".jxl", ".arw", ".cr2", ".cr3", ".nef", ".orf", ".rw2", ".dng", ".raf", ".pef", ".srw", ".nrw", ".erf", ".3fr", ".kdc", ".mrw", ".x3f",
    };
    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".wmv", ".webm", ".3gp", ".mts", ".m2ts" };

    public static IEnumerable<string> ImageExtensions => Images;
    public static bool IsImage(string path) => Images.Contains(System.IO.Path.GetExtension(path));
    public static bool IsVideo(string path) => Videos.Contains(System.IO.Path.GetExtension(path));
    public static bool IsAnimatedGif(string path) => System.IO.Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);
    public static bool IsWebP(string path) => System.IO.Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase);
    public static string SaveFilter => "Pictures|" + string.Join(";", Images.Select(e => "*" + e)) + "|All files|*.*";

    /// <summary>Pictures, OneDrive's Pictures, plus your own folders.</summary>
    public static List<string> Roots(IEnumerable<string> extra)
    {
        var list = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } od) list.Add(System.IO.Path.Combine(od, "Pictures"));
        list.AddRange(extra);
        return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Everything in the folders (oldest first, like the iPhone's library). Cloud-only files are skipped.</summary>
    public static List<PhotoItem> Scan(IEnumerable<string> roots, CancellationToken ct, int max = 60000)
    {
        const FileAttributes cloudOnly = FileAttributes.Offline | (FileAttributes)0x00400000 | (FileAttributes)0x00040000;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<PhotoItem>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var root in roots)
        {
            try
            {
                foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", opts))
                {
                    if (ct.IsCancellationRequested || list.Count >= max) break;
                    bool img = Images.Contains(f.Extension), vid = !img && Videos.Contains(f.Extension);
                    if (!img && !vid) continue;
                    if ((f.Attributes & cloudOnly) != 0 || !seen.Add(f.FullName)) continue;
                    // The date the picture was taken isn't read for every file (too slow for big libraries): the
                    // earlier of created / modified is close for camera and phone imports.
                    var d = f.CreationTime < f.LastWriteTime ? f.CreationTime : f.LastWriteTime;
                    list.Add(new PhotoItem { Path = f.FullName, Date = d, IsVideo = vid });
                }
            }
            catch (Exception ex) { Log.Info("Photo scan: " + ex.Message); }
        }
        list = PairLive(list);
        list.Sort((a, b) => a.Date.CompareTo(b.Date));
        return list;
    }

    /// <summary>
    /// iPhone Live Photos come as a picture plus a short .MOV with the same name: the picture gets the video as its
    /// motion, and the video isn't listed on its own (like the Photos app on the iPhone).
    /// </summary>
    public static List<PhotoItem> PairLive(List<PhotoItem> list)
    {
        static string Stem(string p) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p) ?? "", System.IO.Path.GetFileNameWithoutExtension(p));
        var videos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in list)
            if (v.IsVideo && System.IO.Path.GetExtension(v.Path).ToLowerInvariant() is ".mov" or ".mp4") videos.TryAdd(Stem(v.Path), v.Path);
        if (videos.Count == 0) return list;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PhotoItem>(list.Count);
        foreach (var p in list)
        {
            if (!p.IsVideo && MotionPhoto.CanHaveMotion(p.Path) && videos.TryGetValue(Stem(p.Path), out var motion))
            {
                used.Add(motion);
                result.Add(new PhotoItem { Path = p.Path, Date = p.Date, IsVideo = false, Motion = motion });
            }
            else result.Add(p);
        }
        if (used.Count > 0) result.RemoveAll(p => p.IsVideo && used.Contains(p.Path));
        return result;
    }

    /// <summary>The pictures and videos in one folder (for opening a single file: swipe to its neighbours).</summary>
    public static List<PhotoItem> Folder(string folder)
    {
        try
        {
            return PairLive(new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => Images.Contains(f.Extension) || Videos.Contains(f.Extension))
                .Select(f => new PhotoItem { Path = f.FullName, Date = f.CreationTime < f.LastWriteTime ? f.CreationTime : f.LastWriteTime, IsVideo = Videos.Contains(f.Extension) })
                .OrderBy(p => p.Path, new NaturalOrder()).ToList());
        }
        catch { return new(); }
    }

    sealed class NaturalOrder : IComparer<string>
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
    }

    // ───────── thumbnails ─────────

    static readonly StaWorker Thumbs = new("Arctolite Photos thumbnails", Arctolite.Core.Power.EcoWork.Thumbnail);

    /// <summary>
    /// A square-ish thumbnail from Windows' thumbnail cache (on a background thread). HEIC, AVIF, JPEG XL and RAW
    /// files that Windows has no codec for are decoded by the app itself. Null if there's none.
    /// </summary>
    public static async Task<BitmapSource?> ThumbnailAsync(string path, int px, Func<bool> stillWanted)
    {
        if (!PhotoDecoders.NeedsCodec(path)) return await Thumbs.Run(() => stillWanted() ? Shell.GetImage(path, px, iconOnly: false) : null).ConfigureAwait(false);
        var shell = await Thumbs.Run(() => stillWanted() ? PhotoDecoders.ShellThumbnailOnly(path, px) : null).ConfigureAwait(false);
        if (shell is not null) return shell;
        return await Task.Run(() => stillWanted() ? PhotoDecoders.Decode(path, px, preferPreview: true) : null).ConfigureAwait(false);
    }

    // ───────── full pictures ─────────

    /// <summary>
    /// Decodes a picture the right way up, at most <paramref name="maxPx"/> on its longer side (0 = full size).
    /// Formats Windows can't decode directly fall back to a large Windows thumbnail.
    /// </summary>
    public static BitmapSource? Load(string path, int maxPx)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            // IgnoreImageCache: a picture that was just rotated must be read again, not shown from WPF's cache.
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
            if (maxPx > 0)
            {
                var (w, h) = Size(path);
                if (w > 0 && h > 0 && Math.Max(w, h) > maxPx) { if (w >= h) bi.DecodePixelWidth = maxPx; else bi.DecodePixelHeight = maxPx; }
            }
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return Upright(bi, Orientation(path));
        }
        catch (Exception ex)
        {
            // Windows can't read it (no codec for HEIC, AVIF, JPEG XL, RAW, WebP…): the app's own decoders, then Windows' thumbnail.
            Log.Info("Picture decode (" + System.IO.Path.GetExtension(path) + "): " + ex.Message);
            if (IsWebP(path) && WebPFrames.First(path) is { } webp) return webp; // no WebP extension in Windows
            if (PhotoDecoders.Decode(path, maxPx, preferPreview: maxPx > 0) is { } decoded) return decoded; // RAW: the camera's preview on screen, developed when zoomed
            try { return Shell.GetImage(path, Math.Max(512, maxPx > 0 ? maxPx : 2048), iconOnly: false); } catch { return null; }
        }
    }

    /// <summary>Turns a picture upright for its EXIF orientation (1–8).</summary>
    public static BitmapSource UprightPublic(BitmapSource img, int orientation) => Upright(img, orientation);

    public static (int w, int h) Size(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch { return (0, 0); }
    }

    /// <summary>EXIF orientation (1 = upright).</summary>
    public static int Orientation(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation") && md.GetQuery("System.Photo.Orientation") is ushort o) return o;
        }
        catch { }
        return 1;
    }

    static BitmapSource Upright(BitmapSource img, int orientation)
    {
        Transform? t = orientation switch
        {
            2 => new ScaleTransform(-1, 1), 3 => new RotateTransform(180), 4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90), 7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270), _ => null,
        };
        if (t is null) return img;
        var tb = new TransformedBitmap(img, t);
        tb.Freeze();
        return tb;
    }

    /// <summary>Animated GIF frames (fully composed) and their delays; null for a still picture.</summary>
    public static (List<BitmapSource> frames, List<int> delays)? GifFrames(string path, int maxFrames = 600)
    {
        try
        {
            var dec = new GifBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (dec.Frames.Count < 2) return null;
            int W = dec.Frames[0].PixelWidth, H = dec.Frames[0].PixelHeight;
            if (dec.Metadata is BitmapMetadata gm)
            {
                if (gm.GetQuery("/logscrdesc/Width") is ushort lw) W = lw;
                if (gm.GetQuery("/logscrdesc/Height") is ushort lh) H = lh;
            }
            var frames = new List<BitmapSource>();
            var delays = new List<int>();
            long budget = 400L * 1024 * 1024, perFrame = (long)W * H * 4; // composed frames are kept in memory: up to ~400 MB
            RenderTargetBitmap? canvas = null;
            foreach (var f in dec.Frames.Take(maxFrames))
            {
                if ((frames.Count + 1) * perFrame > budget) break; // a very long or huge GIF plays its first part
                int x = 0, y = 0, delay = 100, disposal = 0;
                if (f.Metadata is BitmapMetadata m)
                {
                    if (m.GetQuery("/imgdesc/Left") is ushort l) x = l;
                    if (m.GetQuery("/imgdesc/Top") is ushort tp) y = tp;
                    if (m.GetQuery("/grctlext/Delay") is ushort d) delay = d <= 1 ? 100 : Math.Max(20, d * 10); // 0 or 1 means "default" to browsers
                    if (m.GetQuery("/grctlext/Disposal") is byte dp) disposal = dp;
                }
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    if (canvas is not null) dc.DrawImage(canvas, new Rect(0, 0, W, H));
                    dc.DrawImage(f, new Rect(x, y, f.PixelWidth, f.PixelHeight));
                }
                var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                frames.Add(rtb);
                delays.Add(delay);
                // Disposal 2 ("restore to background"): the next frame starts from the canvas without this one.
                if (disposal == 2)
                {
                    // Everything drawn so far, except where this frame was (that spot goes back to transparent).
                    var clear = new DrawingVisual();
                    using (var dc = clear.RenderOpen())
                    {
                        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, W, H)), new RectangleGeometry(new Rect(x, y, f.PixelWidth, f.PixelHeight))));
                        if (canvas is not null) dc.DrawImage(canvas, new Rect(0, 0, W, H));
                        dc.Pop();
                    }
                    var next = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                    next.Render(clear);
                    next.Freeze();
                    canvas = next;
                }
                else if (disposal != 3) canvas = rtb;
            }
            return frames.Count > 1 ? (frames, delays) : null;
        }
        catch { return null; }
    }

    // ───────── details ─────────

    public sealed record Details(string Name, string Folder, long Bytes, int Width, int Height, DateTime? Taken, string? Camera, string? Lens, string? Exposure, double? Lat, double? Lon);

    public static Details ReadDetails(string path)
    {
        var fi = new FileInfo(path);
        int w = 0, h = 0;
        DateTime? taken = null;
        string? camera = null, exposure = null, lens = null;
        double? lat = null, lon = null;
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            w = frame.PixelWidth; h = frame.PixelHeight;
            if (frame.Metadata is BitmapMetadata md)
            {
                if (DateTime.TryParse(md.DateTaken, CultureInfo.CurrentCulture, DateTimeStyles.None, out var d)) taken = d;
                var make = md.CameraManufacturer?.Trim() ?? "";
                var model = md.CameraModel?.Trim() ?? "";
                camera = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) || make.Length == 0 ? model : $"{make} {model}";
                if (string.IsNullOrWhiteSpace(camera)) camera = null;
                object? Q(string q) { try { return md.ContainsQuery(q) ? md.GetQuery(q) : null; } catch { return null; } }
                var parts = new List<string>();
                if (Q("System.Photo.FNumber") is double fn) parts.Add($"ƒ/{fn:0.#}");
                if (Q("System.Photo.ExposureTime") is double et) parts.Add(et >= 1 ? $"{et:0.#} s" : $"1/{Math.Round(1 / et)} s");
                if (Q("System.Photo.ISOSpeed") is ushort iso) parts.Add($"ISO {iso}");
                if (Q("System.Photo.FocalLength") is double fl) parts.Add($"{fl:0} mm");
                exposure = parts.Count > 0 ? string.Join("  ·  ", parts) : null;
                lens = Q("System.Photo.LensModel") as string;
                lat = Gps(Q("System.GPS.Latitude"), Q("System.GPS.LatitudeRef") as string);
                lon = Gps(Q("System.GPS.Longitude"), Q("System.GPS.LongitudeRef") as string);
            }
        }
        catch { }
        if ((w == 0 || h == 0) && IsImage(path)) { var s = Size(path); w = s.w; h = s.h; }
        if ((w == 0 || h == 0) && PhotoDecoders.NeedsCodec(path) && PhotoDecoders.Info(path) is { } info)
        {
            // No Windows codec for this format: the size, camera and date come from the app's own decoder.
            w = info.w; h = info.h;
            camera ??= info.camera;
            taken ??= info.taken;
        }
        return new Details(fi.Name, fi.DirectoryName ?? "", fi.Exists ? fi.Length : 0, w, h, taken, camera, lens, exposure, lat, lon);
    }

    static double? Gps(object? value, string? reference)
    {
        if (value is not double[] { Length: 3 } dms) return null;
        double v = dms[0] + dms[1] / 60 + dms[2] / 3600;
        return reference is "S" or "W" ? -v : v;
    }

    // ───────── chores ─────────

    /// <summary>Rotates (or flips) the file itself. JPEGs only get their "orientation" changed (no quality loss); other formats are re-saved.</summary>
    /// <summary>Why the last rotate didn't happen (shown to you).</summary>
    public static string? LastRotateProblem { get; private set; }

    /// <summary>
    /// Rotates or flips the file itself, never losing anything:
    ///  • JPEG (and other photos with an orientation note): only the note changes — no re-compression, all details kept.
    ///  • Single-image PNG, BMP, TIFF and JPEG XR: re-saved in the same format.
    ///  • Anything else (camera RAW, HEIC, WebP, animated GIF, multi-page TIFF, icons…) is left alone rather than damaged.
    /// </summary>
    public static bool Rotate(string path, int quarterTurns, bool flipHorizontal = false)
    {
        LastRotateProblem = null;
        try
        {
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".jpe" or ".jfif") return TrySetOrientation(path, quarterTurns, flipHorizontal);
            if (ext is not (".png" or ".bmp" or ".dib" or ".tif" or ".tiff" or ".jxr" or ".wdp" or ".hdp"))
            {
                LastRotateProblem = "Turning this kind of file would damage it, so it's left as it is. Save a copy as JPEG or PNG first (⋯ › Save a copy as).";
                return false;
            }
            BitmapSource src;
            BitmapMetadata? meta;
            using (var fs = File.OpenRead(path))
            {
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
                if (dec.Frames.Count > 1) { LastRotateProblem = "This file has more than one page or frame, so it's left as it is."; return false; }
                src = dec.Frames[0];
                meta = dec.Frames[0].Metadata?.Clone() as BitmapMetadata;
            }
            src = Upright(src, Orientation(path));
            var group = new TransformGroup();
            if (flipHorizontal) group.Children.Add(new ScaleTransform(-1, 1));
            if (quarterTurns % 4 != 0) group.Children.Add(new RotateTransform(((quarterTurns % 4) + 4) % 4 * 90));
            var result = new TransformedBitmap(src, group);
            var enc = EncoderFor(ext)!;
            try { meta?.SetQuery("System.Photo.Orientation", (ushort)1); } catch { meta = null; }
            enc.Frames.Add(BitmapFrame.Create(result, null, meta, null));
            var tmp = path + ".arctolitephotos.tmp";
            try { using var outFs = File.Create(tmp); enc.Save(outFs); }
            catch
            {
                // Details the format can't carry: save without them rather than not at all.
                enc = EncoderFor(ext)!;
                enc.Frames.Add(BitmapFrame.Create(result));
                using var outFs = File.Create(tmp);
                enc.Save(outFs);
            }
            File.Replace(tmp, path, null);
            return true;
        }
        catch (Exception ex) { Log.Warn("Rotate: " + ex.Message); LastRotateProblem = "Couldn't rotate it: " + ex.Message; return false; }
    }

    /// <summary>How an orientation value shows the stored picture (the same transforms as <see cref="Upright"/>).</summary>
    static Matrix OrientationMatrix(int o) => (o switch
    {
        2 => (Transform)new ScaleTransform(-1, 1), 3 => new RotateTransform(180), 4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
        6 => new RotateTransform(90), 7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
        8 => new RotateTransform(270), _ => Transform.Identity,
    }).Value;

    static bool Same(Matrix a, Matrix b) =>
        Math.Abs(a.M11 - b.M11) < 0.01 && Math.Abs(a.M12 - b.M12) < 0.01 && Math.Abs(a.M21 - b.M21) < 0.01 && Math.Abs(a.M22 - b.M22) < 0.01;

    /// <summary>Rotating or flipping a JPEG only changes its orientation note (lossless, every detail kept).</summary>
    static bool TrySetOrientation(string path, int quarterTurns, bool flip)
    {
        var op = new TransformGroup();
        if (flip) op.Children.Add(new ScaleTransform(-1, 1));
        if (quarterTurns % 4 != 0) op.Children.Add(new RotateTransform(((quarterTurns % 4) + 4) % 4 * 90));
        var wanted = OrientationMatrix(Orientation(path)) * op.Value; // what's shown now, then the change
        int next = Enumerable.Range(1, 8).FirstOrDefault(o => Same(OrientationMatrix(o), wanted));
        if (next == 0) { LastRotateProblem = "Couldn't work out the new orientation."; return false; }
        try
        {
            using var fs = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
            var dec = new JpegBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.None);
            var writer = dec.Frames[0].CreateInPlaceBitmapMetadataWriter();
            writer.SetQuery("System.Photo.Orientation", (ushort)next);
            if (writer.TrySave()) return true;
        }
        catch { }
        // No room for the note in place: re-save with every detail (date, place, camera) kept. This one step
        // re-compresses the picture at high quality.
        try
        {
            BitmapFrame frame;
            BitmapMetadata? meta;
            using (var fs = File.OpenRead(path))
            {
                var dec = new JpegBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
                frame = dec.Frames[0];
                meta = frame.Metadata?.Clone() as BitmapMetadata;
            }
            meta ??= new BitmapMetadata("jpg");
            meta.SetQuery("System.Photo.Orientation", (ushort)next);
            var enc = new JpegBitmapEncoder { QualityLevel = 97 };
            enc.Frames.Add(BitmapFrame.Create(frame, frame.Thumbnail, meta, frame.ColorContexts));
            var tmp = path + ".arctolitephotos.tmp";
            using (var outFs = File.Create(tmp)) enc.Save(outFs);
            File.Replace(tmp, path, null);
            return true;
        }
        catch (Exception ex) { Log.Warn("Orientation: " + ex.Message); LastRotateProblem = "Couldn't rotate it: " + ex.Message; return false; }
    }

    static BitmapEncoder? EncoderFor(string ext) => ext switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => new JpegBitmapEncoder { QualityLevel = 95 },
        ".png" => new PngBitmapEncoder(),
        ".bmp" or ".dib" => new BmpBitmapEncoder(),
        ".tif" or ".tiff" => new TiffBitmapEncoder(),
        ".gif" => new GifBitmapEncoder(),
        ".jxr" or ".wdp" or ".hdp" => new WmpBitmapEncoder(),
        _ => null,
    };

    public static readonly (string name, string ext)[] SaveFormats = { ("JPEG", ".jpg"), ("PNG", ".png"), ("BMP", ".bmp"), ("TIFF", ".tif"), ("GIF", ".gif"), ("JPEG XR", ".jxr") };

    /// <summary>Saves a copy in another format, next to the original. Returns the new file.</summary>
    public static string? SaveAs(string path, string ext)
    {
        try
        {
            var img = Load(path, 0);
            if (img is null) return null;
            var enc = EncoderFor(ext)!;
            BitmapSource toSave = ext is ".jpg" or ".bmp" ? new FormatConvertedBitmap(img, PixelFormats.Bgr24, null, 0) : img;
            enc.Frames.Add(BitmapFrame.Create(toSave));
            var folder = System.IO.Path.GetDirectoryName(path)!;
            var name = FileOps.UniqueName(folder, System.IO.Path.GetFileNameWithoutExtension(path) + ext);
            var dest = System.IO.Path.Combine(folder, name);
            using (var fs = File.Create(dest)) enc.Save(fs);
            return dest;
        }
        catch (Exception ex) { Log.Warn("Save as: " + ex.Message); return null; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, string value, int flags);

    public static bool SetWallpaper(string path)
    {
        try
        {
            var target = path;
            // Windows' wallpaper wants a format it knows: other formats are copied as a JPEG first.
            if (!System.IO.Path.GetExtension(path).ToLowerInvariant().Is(".jpg", ".jpeg", ".png", ".bmp"))
            {
                var img = Load(path, 0);
                if (img is null) return false;
                target = System.IO.Path.Combine(Storage.DataDir, "ArctolitePhotos-wallpaper.jpg");
                Directory.CreateDirectory(Storage.DataDir);
                var enc = new JpegBitmapEncoder { QualityLevel = 95 };
                enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(img, PixelFormats.Bgr24, null, 0)));
                using var fs = File.Create(target);
                enc.Save(fs);
            }
            return SystemParametersInfo(0x0014 /* SPI_SETDESKWALLPAPER */, 0, target, 0x01 | 0x02);
        }
        catch (Exception ex) { Log.Warn("Wallpaper: " + ex.Message); return false; }
    }

    static bool Is(this string s, params string[] options) => options.Contains(s);
}
