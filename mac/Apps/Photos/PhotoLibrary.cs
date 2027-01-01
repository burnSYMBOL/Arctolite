using System.Globalization;
using System.IO.Enumeration;
using Arctolite.Core.Apps.Photos;
using Arctolite.UI.Photos;

namespace Arctolite.Services;

/// <summary>One picture or video in the library.</summary>
public sealed class PhotoItem
{
    public required string Path { get; init; }
    public DateTime Date { get; init; }
    public bool IsVideo { get; init; }
    /// <summary>A Live Photo's video (the iPhone's .MOV next to the picture), when it has one.</summary>
    public string? Motion { get; init; }
    public long Bytes { get; init; }
    /// <summary>When the file last changed: a thumbnail made before that is made again.</summary>
    public long Stamp { get; init; }
    /// <summary>Only a placeholder on this Mac; the picture itself is in iCloud.</summary>
    public bool InCloud { get; init; }
    /// <summary>Inside Apple Photos' library: only ever looked at.</summary>
    public bool ReadOnly => PhotoLibrary.IsInPackage(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string Name => System.IO.Path.GetFileName(Path);
    /// <summary>macOS' number of the file and when it was made (UTC ticks): the same after a rename (<see cref="PhotoMarks"/>).</summary>
    public ulong File { get; init; } public long Born { get; init; }
    public PhotoItem With(string? motion) => new() { Path = Path, Date = Date, IsVideo = IsVideo, Motion = motion, File = File, Born = Born, Bytes = Bytes, Stamp = Stamp, InCloud = InCloud };
    /// <summary>The same with the date it was really taken.</summary>
    public PhotoItem On(DateTime date) => Date == date ? this : new() { Path = Path, Date = date, IsVideo = IsVideo, Motion = Motion, File = File, Born = Born, Bytes = Bytes, Stamp = Stamp, InCloud = InCloud };
}

/// <summary>
/// Arctolite Photos' library: finds pictures and videos (Pictures and your own folders), reads photo details, and does
/// the IrfanView-style chores: rotate, flip, save as, set as wallpaper, rename, move, Trash. Nothing here needs the UI thread.
/// </summary>
public static class PhotoLibrary
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".hif", ".avif",
        ".dds", ".jxl", ".arw", ".cr2", ".cr3", ".nef", ".orf", ".rw2", ".dng", ".raf", ".pef", ".srw", ".nrw", ".erf", ".3fr", ".kdc", ".mrw", ".x3f",
    };
    static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".wmv", ".webm", ".3gp", ".mts", ".m2ts" };
    /// <summary>Folders that are really one document of another app: never looked into.</summary>
    static readonly HashSet<string> Packages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".photoslibrary", ".photolibrary", ".migratedphotolibrary", ".aplibrary", ".app", ".bundle", ".framework", ".lrdata", ".lrlibrary", ".cocatalog", ".cosessiondb", ".imovielibrary", ".fcpbundle", ".tvlibrary", ".musiclibrary", ".theater", ".key", ".pages", ".numbers", ".rtfd", ".xcodeproj", ".xcassets", ".logicx", ".band",
    };

    public static IEnumerable<string> ImageExtensions => Images;
    public static IEnumerable<string> VideoExtensions => Videos;
    public static bool IsImage(string path) => Images.Contains(Path.GetExtension(path));
    public static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path));
    public static bool CanMove(string path) => Path.GetExtension(path).ToLowerInvariant() is ".gif" or ".webp";
    public static bool IsPackage(string folder) => Packages.Contains(Path.GetExtension(folder)) || Path.GetFileName(folder) == "Photo Booth Library";
    /// <summary>The file belongs to Apple Photos (or another app's library): it is shown, never changed.</summary>
    public static bool IsInPackage(string path) => path.Contains(".photoslibrary/", StringComparison.OrdinalIgnoreCase) || path.Contains(".photolibrary/", StringComparison.OrdinalIgnoreCase) || path.Contains(".aplibrary/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pictures plus your own folders, and the originals in Apple Photos' library when that is on.</summary>
    public static List<string> Roots(PhotosPrefs s)
    {
        var all = new List<string> { PhotosApp.Pictures }; all.AddRange(s.Folders);
        if (s.ApplePhotos) all.Add(AppleLists.Fetched); if (s.ApplePhotos) foreach (var lib in s.Folders.Where(f => f.EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase)).Append(PhotosApp.AppleLibrary)) all.Add(Path.Combine(lib, "originals"));
        all.RemoveAll(f => f.TrimEnd('/').EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase));
        return all.Select(f => f.Length > 1 ? f.TrimEnd('/') : f).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What a scan found, the folders macOS wouldn't let it read, and the photos with an edit kept beside them (also when the photo itself is gone).</summary>
    public sealed record Found(List<PhotoItem> Items, List<string> Refused, List<string> Edited);

    /// <summary>Everything in the folders (oldest first, like the iPhone's library).</summary>
    public static Found Scan(IEnumerable<string> roots, CancellationToken ct, int max = 200_000)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var list = new List<PhotoItem>(); var refused = new List<string>(); var edited = new List<string>(); var todo = new Stack<string>(roots.Reverse());
        while (todo.Count > 0 && list.Count < max && !ct.IsCancellationRequested)
        {
            var dir = todo.Pop(); if (!seen.Add(dir)) continue;
            try
            {
                foreach (var (path, folder) in new FileSystemEnumerable<(string, bool)>(dir, (ref FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory), new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                    { ShouldIncludePredicate = (ref FileSystemEntry e) => e.FileName[0] != '.' && (e.IsDirectory || Wanted(e.FileName) || e.FileName.EndsWith(EditSidecar.Suffix)) })
                {
                    if (ct.IsCancellationRequested) break;
                    if (folder) { if (!IsPackage(path) && Cloud.Look(path) is { Hidden: false, Link: false }) todo.Push(path); continue; }
                    if (path.EndsWith(EditSidecar.Suffix, StringComparison.Ordinal)) { edited.Add(path[..^EditSidecar.Suffix.Length]); continue; }
                    if (Item(path) is { } item) list.Add(item);
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { if (e is not DirectoryNotFoundException) refused.Add(dir); Log.Info("Photo scan: " + e.GetType().Name); }
        }
        list = PairLive(list); list.Sort((a, b) => a.Date.CompareTo(b.Date) is var c and not 0 ? c : string.CompareOrdinal(a.Path, b.Path)); return new(list, refused, edited);
    }
    /// <summary>
    /// Everything in the library as it is shown: Apple Photos' own dates, albums and edited versions where they are known,
    /// and every picture under the day it was taken. Files nobody has read yet keep their file's date until then.
    /// </summary>
    public static Found Library(PhotosPrefs s, IEnumerable<string> roots, CancellationToken ct, IReadOnlyDictionary<string, long>? byHand = null)
    {
        var f = Scan(roots, ct); if (ct.IsCancellationRequested) return f; var items = f.Items; if (s.ApplePhotos) { AppleLists.Read(); items = AppleLists.Join(Rendered(items, PhotosApp.AppleLibrary), PhotosApp.AppleLibrary); } else AppleLists.Forget(); return new(PhotoIndex.Dated(items, byHand), f.Refused, f.Edited);
    }
    /// <summary>A photo edited in Apple Photos is shown as edited: the finished picture lies beside the original in "resources/renders".</summary>
    static List<PhotoItem> Rendered(List<PhotoItem> items, string library)
    {
        var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < items.Count; i++) if (items[i].ReadOnly && !items[i].IsVideo && AppleLists.IdOf(items[i].Path) is { } id) at[id] = i; if (at.Count == 0) return items;
        try { foreach (var f in Directory.EnumerateFiles(Path.Combine(library, "resources", "renders"), "*_1_201_a.*", SearchOption.AllDirectories)) if (IsImage(f) && AppleLists.IdOf(f) is { } id && at.TryGetValue(id, out var i) && Item(f) is { } now) items[i] = now.On(items[i].Date).With(items[i].Motion); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Photo renders: " + e.GetType().Name); }
        return items;
    }
    static bool Wanted(ReadOnlySpan<char> name) { var e = Path.GetExtension(name); return e.Length > 0 && (Images.GetAlternateLookup<ReadOnlySpan<char>>().Contains(e) || Videos.GetAlternateLookup<ReadOnlySpan<char>>().Contains(e)); }

    /// <summary>
    /// One file as a library item; null when it is hidden, a folder or gone. Its date is the file's (the earlier of created
    /// and modified) until <see cref="PhotoIndex"/> has read when the picture was taken.
    /// </summary>
    public static PhotoItem? Item(string path)
    {
        if (Cloud.Look(path) is not { } f || f.Hidden || f.Folder) return null; if (f.Link) { if (!File.Exists(path)) return null; var i = new FileInfo(path); f = f with { Size = i.Length }; }
        return new PhotoItem { Path = path, Date = f.Created < f.Modified && f.Created.Year > 1971 ? f.Created : f.Modified, IsVideo = IsVideo(path), Bytes = f.Size, Stamp = f.Modified.Ticks, InCloud = f.Placeholder, File = f.File, Born = f.Created.ToUniversalTime().Ticks };
    }

    /// <summary>
    /// iPhone Live Photos come as a picture plus a short .MOV with the same name: the picture gets the video as its
    /// motion, and the video isn't listed on its own (like the Photos app on the iPhone).
    /// </summary>
    public static List<PhotoItem> PairLive(List<PhotoItem> list)
    {
        static string Stem(string p) => Path.Combine(Path.GetDirectoryName(p) ?? "", Path.GetFileNameWithoutExtension(p));
        var videos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in list) if (v.IsVideo && Path.GetExtension(v.Path).ToLowerInvariant() is ".mov" or ".mp4") videos.TryAdd(Stem(v.Path), v.Path);
        if (videos.Count == 0) return list;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var result = new List<PhotoItem>(list.Count);
        foreach (var p in list)
        {
            // Apple Photos keeps a Live Photo's video as "<the picture's name>_3.mov".
            if (!p.IsVideo && MotionPhoto.CanHaveMotion(p.Path) && (videos.TryGetValue(Stem(p.Path), out var motion) || p.ReadOnly && videos.TryGetValue(Stem(p.Path) + "_3", out motion))) { used.Add(motion); result.Add(p.With(motion)); }
            else result.Add(p);
        }
        if (used.Count > 0) result.RemoveAll(p => p.IsVideo && used.Contains(p.Path));
        return result;
    }

    /// <summary>The pictures and videos in one folder (for opening a single file: the arrows go to its neighbours).</summary>
    public static List<PhotoItem> Folder(string folder)
    {
        try { return PairLive(Directory.EnumerateFiles(folder).Where(f => Path.GetFileName(f)[0] != '.' && (IsImage(f) || IsVideo(f))).Select(Item).OfType<PhotoItem>().OrderBy(p => p.Name, new NaturalOrder()).ToList()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Folder: " + e.GetType().Name); return new(); }
    }

    /// <summary>"IMG 2" before "IMG 10", as Finder sorts.</summary>
    public sealed class NaturalOrder : IComparer<string>
    {
        public int Compare(string? a, string? b)
        {
            a ??= ""; b ??= ""; int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
                {
                    int x = i, y = j; while (i < a.Length && char.IsAsciiDigit(a[i])) i++; while (j < b.Length && char.IsAsciiDigit(b[j])) j++; var m = a.AsSpan(x, i - x).TrimStart('0'); var n = b.AsSpan(y, j - y).TrimStart('0');
                    int c = m.Length != n.Length ? m.Length.CompareTo(n.Length) : m.SequenceCompareTo(n); if (c != 0) return c;
                }
                else { int c = string.Compare(a, i++, b, j++, 1, StringComparison.CurrentCultureIgnoreCase); if (c != 0) return c; }
            }
            return (a.Length - i).CompareTo(b.Length - j) is var r and not 0 ? r : string.CompareOrdinal(a, b);
        }
    }

    // ───────── details ─────────

    public sealed record Details(string Name, string Folder, long Bytes, int Width, int Height, DateTime? Taken, string? Camera, string? Lens, string? Exposure, double? Lat, double? Lon, double Seconds);

    public static Details ReadDetails(string path)
    {
        var fi = new FileInfo(path); long bytes = fi.Exists ? fi.Length : 0;
        if (IsVideo(path)) { var m = Ph.Video(path); return new(fi.Name, fi.DirectoryName ?? "", bytes, m?.W ?? 0, m?.H ?? 0, m?.Taken, null, null, null, m?.Lat, m?.Lon, m?.Seconds ?? 0); }
        var f = Mac.PictureFacts(path); string? Q(string k) => f.TryGetValue(k, out var v) && v.Trim() is { Length: > 0 } t ? t : null;
        double? N(string k) => Q(k) is { } t && double.TryParse(t.Trim('(', ')', '\n', ' ', '"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        int w = (int)(N("PixelWidth") ?? 0), h = (int)(N("PixelHeight") ?? 0); if (N("Orientation") >= 5) (w, h) = (h, w);
        DateTime? taken = DateTime.TryParseExact(Q("{Exif}.DateTimeOriginal") ?? Q("{Exif}.DateTimeDigitized") ?? Q("{TIFF}.DateTime") ?? "", "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
        string make = Q("{TIFF}.Make") ?? "", model = Q("{TIFF}.Model") ?? ""; var camera = (model.StartsWith(make, StringComparison.OrdinalIgnoreCase) || make.Length == 0 ? model : $"{make} {model}").Trim();
        var parts = new List<string>();
        if (N("{Exif}.FNumber") is { } fn) parts.Add($"ƒ/{fn:0.#}");
        if (N("{Exif}.ExposureTime") is { } et and > 0) parts.Add(et >= 1 ? $"{et:0.#} s" : $"1/{Math.Round(1 / et)} s");
        if (N("{Exif}.ISOSpeedRatings") is { } iso) parts.Add($"ISO {iso:0}");
        if (N("{Exif}.FocalLength") is { } fl) parts.Add($"{fl:0} mm");
        double? lat = N("{GPS}.Latitude"), lon = N("{GPS}.Longitude"); if (Q("{GPS}.LatitudeRef") == "S") lat = -lat; if (Q("{GPS}.LongitudeRef") == "W") lon = -lon;
        return new(fi.Name, fi.DirectoryName ?? "", bytes, w, h, taken, camera.Length > 0 ? camera : null, Q("{Exif}.LensModel"), parts.Count > 0 ? string.Join("  ·  ", parts) : null, lat, lat is null ? null : lon, 0);
    }

    public static string Size(long bytes) { string[] u = ["bytes", "KB", "MB", "GB", "TB"]; double v = bytes; int i = 0; while (v >= 1000 && i < u.Length - 1) { v /= 1000; i++; } return i == 0 ? $"{bytes} bytes" : $"{v:0.#} {u[i]}"; }   // thousands, as Finder counts
    public static string Length(double seconds) { var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds))); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }

    public static string UniqueName(string folder, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name), n = name;
        for (int i = 2; File.Exists(Path.Combine(folder, n)) || Directory.Exists(Path.Combine(folder, n)); i++) n = $"{stem} ({i}){ext}";
        return n;
    }

    // ───────── turning ─────────

    /// <summary>
    /// Turns or flips the photo, never losing anything:
    ///  • JPEG: only the orientation note in the file changes, two bytes: no re-compression, every detail kept.
    ///  • Single-image PNG, BMP and TIFF (8 bits a colour): saved again in the same format.
    ///  • Other still pictures (HEIC, RAW, WebP, 16-bit…): kept as an edit beside the photo; the file isn't changed.
    ///  • Animations and files with several pages are left alone.
    /// </summary>
    public static bool Rotate(string path, int quarterTurns, bool flip, out string? problem)
    {
        problem = null; if (IsInPackage(path)) { problem = "This photo belongs to Apple Photos, so it's only shown here. Save a copy to change it."; return false; }
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".jpe" or ".jfif" && JpegOrientation.Read(path) is { } now && !PhotoEditIo.HasRecipe(path)) { JpegOrientation.Write(path, Turned(now, quarterTurns, flip)); return true; }
            var (w, _, pages, depth) = Imaging.Info(path); if (w == 0) { problem = "This picture can't be read."; return false; } if (pages > 1 && ext is ".gif" or ".webp" or ".tif" or ".tiff" or ".png") { problem = "This file has more than one page or frame, so it's left as it is."; return false; }
            if (ext is not (".png" or ".bmp" or ".dib" or ".tif" or ".tiff") || depth > 8 || PhotoEditIo.HasRecipe(path))
            {
                var r = PhotoEditIo.LoadRecipe(path) ?? EditRecipe.None; if (flip) r = r.FlipHorizontalOnScreen(); PhotoEditIo.SaveRecipe(path, r.RotateOnScreen(quarterTurns)); return true;
            }
            if (Imaging.Load(path, 0, ownColours: true) is not { } px) { problem = "This picture can't be read."; return false; }
            var turn = EditRecipe.None; if (flip) turn = turn.FlipHorizontalOnScreen(); turn = turn.RotateOnScreen(quarterTurns);
            var (o, ow, oh) = PhotoEdit.Geometry(px.Data, px.W, px.H, turn); if (Imaging.Encode(new Pixels { Data = o, W = ow, H = oh, Opaque = px.Opaque, Profile = px.Profile }, ext, path) is not { } file) { problem = "Couldn't rotate it."; return false; }
            PhotoEditIo.Replace(path, file); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Warn("Rotate: " + e.GetType().Name); problem = e is UnauthorizedAccessException ? "This file can't be changed: it's locked, or macOS doesn't allow it here." : "Couldn't rotate it: " + e.Message; return false; }
    }

    /// <summary>The orientation note (1–8) after a flip and clockwise quarter turns of what is shown now.</summary>
    public static int Turned(int orientation, int quarterTurns, bool flip)
    {
        // As (mirrored left-right first, then clockwise turns): 1 2 3 4 5 6 7 8.
        (bool F, int T)[] how = [(false, 0), (true, 0), (false, 2), (true, 2), (true, 3), (false, 1), (true, 1), (false, 3)];
        var (f, t) = how[Math.Clamp(orientation, 1, 8) - 1]; if (flip) { f = !f; t = -t; } t = ((t + quarterTurns) % 4 + 4) % 4; return Array.IndexOf(how, (f, t)) + 1;
    }

    // ───────── copies, wallpaper ─────────

    public static readonly (string name, string ext)[] SaveFormats = [("JPEG", ".jpg"), ("PNG", ".png"), ("HEIC", ".heic"), ("BMP", ".bmp"), ("TIFF", ".tif"), ("GIF", ".gif")];
    /// <summary>Where copies of a photo go: beside it, or to Pictures when its own folder is only read.</summary>
    public static string CopyFolder(string path) => IsInPackage(path) ? PhotosApp.Pictures : Path.GetDirectoryName(path)!;

    /// <summary>Saves a copy in another format, next to the original (with a kept edit in it). Returns the new file.</summary>
    public static string? SaveAs(string path, string ext)
    {
        try
        {
            if (Imaging.Load(path, 0, ownColours: true) is not { } img) return null; if (PhotoEditIo.LoadRecipe(path) is { IsIdentity: false } r) img = PhotoEditIo.Apply(img, r); if (Imaging.Encode(img, ext, path) is not { } file) return null;
            var folder = CopyFolder(path); var dest = Path.Combine(folder, UniqueName(folder, Path.GetFileNameWithoutExtension(path) + ext)); using (var f = new FileStream(dest, FileMode.CreateNew)) f.Write(file); return dest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Save as: " + e.GetType().Name); return null; }
    }

    public static bool SetWallpaper(string path)
    {
        try
        {
            var target = path; bool edited = PhotoEditIo.HasRecipe(path);
            // The desktop wants a plain picture: others, and photos with a kept edit, become a JPEG first.
            if (edited || Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".heic"))
            {
                if (Imaging.Load(path, 0, ownColours: true) is not { } img) return false; if (PhotoEditIo.LoadRecipe(path) is { } r) img = PhotoEditIo.Apply(img, r); if (Imaging.Encode(img, ".jpg", null) is not { } file) return false;
                target = Path.Combine(AppHost.DataDir(PhotosApp.Info), $"Wallpaper {DateTime.Now.Ticks}.jpg"); foreach (var old in Directory.GetFiles(AppHost.DataDir(PhotosApp.Info), "Wallpaper *.jpg")) File.Delete(old); File.WriteAllBytes(target, file);
            }
            return MacWindow.Wallpaper(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Wallpaper: " + e.GetType().Name); return false; }
    }

    // ───────── Trash, rename, move ─────────

    /// <summary>A photo in the Trash and everything needed to bring it back.</summary>
    public sealed record Gone(string Path, string Where, EditRecipe? Edit);

    /// <summary>Moves photos (and a Live Photo's video) to the Trash. Returns what went; what macOS refused is missing.</summary>
    public static List<Gone> Trash(IEnumerable<PhotoItem> items)
    {
        var gone = new List<Gone>();
        foreach (var i in items)
        {
            if (i.ReadOnly || !Mac.Trash(i.Path, out var where)) continue; var edit = PhotoEditIo.LoadRecipe(i.Path); if (edit is not null) PhotoEditIo.DeleteRecipe(i.Path); gone.Add(new(i.Path, where!, edit));
            if (i.Motion is { } m && File.Exists(m) && Mac.Trash(m, out var w)) gone.Add(new(m, w!, null));
        }
        return gone;
    }
    /// <summary>Puts photos back from the Trash; false when one couldn't.</summary>
    public static bool PutBack(IEnumerable<Gone> gone)
    {
        bool all = true;
        foreach (var g in gone)
            try { if (g.Where.Length == 0 || File.Exists(g.Path)) { all = false; continue; } File.Move(g.Where, g.Path); if (g.Edit is { } e) PhotoEditIo.SaveRecipe(g.Path, e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("Put back: " + e.GetType().Name); all = false; }
        return all;
    }

    /// <summary>
    /// Gives a photo another name or folder; its Live Photo video, kept edit and kept original go along. Never replaces a file:
    /// <paramref name="problem"/> says why it didn't happen.
    /// </summary>
    public static string? Move(PhotoItem item, string dest, out string? problem)
    {
        problem = null; if (item.ReadOnly) { problem = "This photo belongs to Apple Photos, so it stays as it is."; return null; }
        try
        {
            bool caseOnly = string.Equals(item.Path, dest, StringComparison.OrdinalIgnoreCase); if (item.Path == dest) return dest; if (!caseOnly && (File.Exists(dest) || Directory.Exists(dest))) { problem = $"There's already a file called “{Path.GetFileName(dest)}” there."; return null; }
            var edit = PhotoEditIo.LoadRecipe(item.Path); File.Move(item.Path, dest); if (edit is not null) { PhotoEditIo.DeleteRecipe(item.Path); PhotoEditIo.SaveRecipe(dest, edit); } PhotoEditIo.MoveOriginal(item.Path, dest);
            if (item.Motion is { } m && File.Exists(m)) { var to = Path.Combine(Path.GetDirectoryName(dest)!, Path.GetFileNameWithoutExtension(dest) + Path.GetExtension(m)); if (!File.Exists(to)) File.Move(m, to); }
            PhotoIndex.Moved(item.Path, dest); return dest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Log.Warn("Move: " + e.GetType().Name); problem = e is UnauthorizedAccessException ? "macOS doesn't allow changing files in that folder." : "Couldn't do that: " + e.Message; return null; }
    }
}

/// <summary>A JPEG's orientation note, read and changed in place: the picture itself isn't touched, nor is anything else in the file.</summary>
public static class JpegOrientation
{
    /// <summary>1–8; 1 when the file has no note; null when it isn't a JPEG.</summary>
    public static int? Read(string path) { using var f = File.OpenRead(path); return Find(f, out var at, out _, out _) ? at.Count > 0 ? at[0].Value : 1 : null; }

    public static void Write(string path, int orientation)
    {
        bool exif; long start; List<(long At, bool Big, bool Text, int Value)> at;
        using (var f = File.OpenRead(path)) if (!Find(f, out at, out exif, out start)) throw new IOException("This isn't a JPEG.");
        if (at.Any(a => !a.Text))
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            foreach (var a in at) { f.Position = a.At; if (a.Text) f.WriteByte((byte)('0' + orientation)); else f.Write(a.Big ? [0, (byte)orientation] : [(byte)orientation, 0]); }
            return;
        }
        // No note yet. Without EXIF a small block with just the note goes in at the front; with EXIF (but no note) the note joins its first list.
        var old = File.ReadAllBytes(path); byte[] file;
        if (!exif) { byte[] seg = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0]; int cut = AfterJfif(old); file = [.. old.AsSpan(0, cut), .. seg, .. old.AsSpan(cut)]; }
        else file = AddToExif(old, (int)start, orientation) ?? throw new IOException("its details have no room for the change.");
        UI.Photos.PhotoEditIo.Replace(path, file);
    }

    static int AfterJfif(byte[] b) => b.Length > 6 && b[2] == 0xFF && b[3] == 0xE0 ? 4 + (b[4] << 8 | b[5]) : 2;

    /// <summary>EXIF without a note: its first list is written again at the end of the block, one entry longer (places in the block don't move).</summary>
    static byte[]? AddToExif(byte[] b, int seg, int orientation)
    {
        int len = b[seg + 2] << 8 | b[seg + 3], tiff = seg + 10, end = seg + 2 + len; bool big = b[tiff] == 'M';
        int U16(int at) => big ? b[at] << 8 | b[at + 1] : b[at + 1] << 8 | b[at]; int U32(int at) => big ? U16(at) << 16 | U16(at + 2) : U16(at + 2) << 16 | U16(at);
        byte[] P16(int v) => big ? [(byte)(v >> 8), (byte)v] : [(byte)v, (byte)(v >> 8)]; byte[] P32(int v) => big ? [.. P16(v >> 16), .. P16(v & 0xFFFF)] : [.. P16(v & 0xFFFF), .. P16(v >> 16)];
        int ifd = tiff + U32(tiff + 4); if (ifd < tiff || ifd + 2 > end) return null; int n = U16(ifd); if (ifd + 2 + n * 12 + 4 > end) return null; int grow = 2 + (n + 1) * 12 + 4, pad = (end - tiff) & 1; if (len + grow + pad > 65533) return null;
        var list = new List<byte>(P16(n + 1)); bool done = false; void Note() { list.AddRange([.. P16(0x112), .. P16(3), .. P32(1), .. P16(orientation), 0, 0]); done = true; }
        for (int i = 0; i < n; i++) { int e = ifd + 2 + i * 12; if (!done && U16(e) > 0x112) Note(); list.AddRange(b.AsSpan(e, 12).ToArray()); } if (!done) Note(); list.AddRange(b.AsSpan(ifd + 2 + n * 12, 4).ToArray());
        byte[] file = [.. b.AsSpan(0, end), .. new byte[pad], .. list, .. b.AsSpan(end)]; P32(end - tiff + pad).CopyTo(file, tiff + 4); int nl = len + pad + list.Count; file[seg + 2] = (byte)(nl >> 8); file[seg + 3] = (byte)nl; return file;
    }

    /// <summary>Where the notes are: EXIF's number (first) and, when there is one, the digit in the XMP text.</summary>
    static bool Find(Stream f, out List<(long At, bool Big, bool Text, int Value)> notes, out bool exif, out long exifAt)
    {
        notes = new(); exif = false; exifAt = 0; var h = new byte[4]; if (f.ReadAtLeast(h.AsSpan(0, 2), 2, false) < 2 || h[0] != 0xFF || h[1] != 0xD8) return false; long at = 2;
        while (true)
        {
            f.Position = at; if (f.ReadAtLeast(h, 4, false) < 4 || h[0] != 0xFF) break; if (h[1] == 0xFF) { at++; continue; } if (h[1] is 0xDA or 0xD9) break; int len = h[2] << 8 | h[3]; if (len < 2) break;
            if (h[1] == 0xE1 && len > 16)
            {
                var b = new byte[len - 2]; if (f.ReadAtLeast(b, b.Length, false) < b.Length) break;
                if (!exif && b.AsSpan().StartsWith("Exif\0\0"u8))
                {
                    exif = true; exifAt = at; bool big = b[6] == 'M'; int U16(int i) => i + 2 > b.Length ? 0 : big ? b[i] << 8 | b[i + 1] : b[i + 1] << 8 | b[i]; int U32(int i) => big ? U16(i) << 16 | U16(i + 2) : U16(i + 2) << 16 | U16(i);
                    int ifd = 6 + U32(10), n = ifd < 6 || ifd + 2 > b.Length ? 0 : U16(ifd); for (int i = 0; i < n; i++) { int e = ifd + 2 + i * 12; if (e + 12 > b.Length) break; if (U16(e) == 0x112) { notes.Insert(0, (at + 4 + e + 8, big, false, U16(e + 8) is >= 1 and <= 8 and var v ? v : 1)); break; } }
                }
                else if (b.AsSpan().StartsWith("http://ns.adobe.com/xap"u8)) foreach (var tag in new[] { "tiff:Orientation=\"", "tiff:Orientation>" }) { int i = b.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(tag)); if (i >= 0 && i + tag.Length < b.Length && b[i + tag.Length] is >= (byte)'1' and <= (byte)'8') notes.Add((at + 4 + i + tag.Length, false, true, b[i + tag.Length] - '0')); }
            }
            at += 2 + len;
        }
        return true;
    }
}
