using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

/// <summary>The board's thumbnail as it was last drawn: drawing it takes longer than saving, so not every save does.</summary>
public sealed class ThumbHolder { public volatile byte[]? Png; }

/// <summary>Everything needed to write a board file, prepared on the UI thread so it can be written on any thread.</summary>
/// <param name="NewThumb">Draws a new thumbnail (any thread); null keeps the last one.</param>
sealed record BoardSnapshot(string Path, string Json, IReadOnlyList<Isf.Item> Ink, IReadOnlyDictionary<string, byte[]> Images, ThumbHolder Thumb, Func<byte[]?>? NewThumb);

/// <summary>A board in the gallery: where it is, its name, when it changed and its thumbnail.</summary>
public sealed record BoardListing(string Path, string Name, DateTime Modified, BitmapSource? Thumb, string Words = "");

/// <summary>A board read from disk: its document, ink, picture files and those pictures ready to show.</summary>
/// <param name="ReadOnly">Why the file must not be written over (part of it couldn't be read, or a newer Arctolite made it); null when it may.</param>
/// <param name="Restored">The file was damaged and this is the last good copy.</param>
/// <param name="Unsaved">Changes were found that hadn't reached the file yet.</param>
public sealed record LoadedBoard(BoardDoc Doc, StrokeCollection Strokes, Dictionary<string, byte[]> Images, Dictionary<string, Bitmap> Pictures, byte[]? Thumb, string? ReadOnly, bool Restored, bool Unsaved);

/// <summary>
/// Board files. An .arcboard is a zip: board.json (name, background, notes, text boxes, pictures, view),
/// strokes.isf (the ink, in Microsoft's Ink Serialized Format, see <see cref="Isf"/>), images/* and thumb.png for the
/// gallery: the same files as on Windows. New boards live in the app's data folder; one opened from elsewhere is saved
/// where it is.
/// <para>A board is never lost: a save writes beside the file and then takes its place, the copy from before a session's
/// first save (and one at most ten minutes old) is kept in Boards/.backup, and a file that can't be read whole is never
/// written over.</para>
/// </summary>
static class BoardStore
{
    public const string Extension = ".arcboard";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static readonly object WriteLock = new();

    public static string Dir
    {
        get
        {
            var d = Path.Combine(AppHost.DataDir(WhiteboardApp.Info), "Boards");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    /// <summary>A fresh file name in the boards folder (names are kept inside the file, so renaming never moves it).</summary>
    public static string NewPath() => Path.Combine(Dir, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6] + Extension);

    public static string ToJson(BoardDoc doc) => JsonSerializer.Serialize(doc, Json);

    /// <summary>Where a board's last good copy (.arcboard) and its newest changes (.new) are kept.</summary>
    static string Keep(string path, string ext)
    {
        var d = Path.Combine(Dir, ".backup");
        Directory.CreateDirectory(d);
        var name = Path.GetFileNameWithoutExtension(path);
        // Boards from elsewhere may share a name.
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Dir, StringComparison.OrdinalIgnoreCase)) name += "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path))))[..10];
        return Path.Combine(d, name + ext);
    }

    /// <summary>Every board in the boards folder, newest first, with thumbnails. Runs off the UI thread.</summary>
    public static Task<List<BoardListing>> ListAsync() => Task.Run(() =>
    {
        var list = new List<BoardListing>();
        string[] files;
        try { files = Directory.GetFiles(Dir, "*" + Extension); } catch { return list; }
        foreach (var f in files)
        {
            BoardListing? One(string from) => Listing(from, f);
            // A damaged board is listed from its last good copy, which is also what opening it shows.
            list.Add(One(f) ?? (File.Exists(Keep(f, Extension)) ? One(Keep(f, Extension)) : null) ?? new BoardListing(f, "Damaged board", File.GetLastWriteTime(f), null));
        }
        return list.OrderByDescending(b => b.Modified).ToList();
    });

    /// <summary>A board's name, words and thumbnail; null when it can't be read. Any thread.</summary>
    public static BoardListing? Listing(string from, string? path = null)
    {
        var f = path ?? from;
        try
        {
            using var zip = ZipFile.OpenRead(from);
            var doc = ReadDoc(zip) ?? new BoardDoc { Name = Path.GetFileNameWithoutExtension(f) };
            Bitmap? thumb = null;
            if (zip.GetEntry("thumb.png") is { } t) try { thumb = Decode(ReadAll(t), 0); } catch (InvalidDataException) { }
            return new BoardListing(f, doc.Name, doc.Modified, thumb, string.Join('\n', (doc.Items ?? []).Where(i => i is { Text.Length: > 0 } or { Url: not null }).Select(i => i.Text + " " + i.Url)));
        }
        catch (Exception ex) { Log.Warn("Whiteboard list: " + ex.GetType().Name); return null; }
    }

    static BoardDoc? ReadDoc(ZipArchive zip)
    {
        if (zip.GetEntry("board.json") is not { } e) return null;
        using var s = e.Open();
        return JsonSerializer.Deserialize<BoardDoc>(s, Json);
    }

    static byte[] ReadAll(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var ms = new MemoryStream((int)Math.Min(e.Length, int.MaxValue / 2));
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Reads a board, its pictures decoded (any thread). Throws when neither it nor a copy of it can be read.</summary>
    public static LoadedBoard Load(string path)
    {
        // A save still being written is let through first.
        lock (WriteLock)
        {
            try { return LoadFrom(path, path); }
            catch (Exception ex) when (ex is not FileNotFoundException && File.Exists(Keep(path, Extension)))
            {
                Log.Warn("Whiteboard: a board couldn't be read (" + ex.GetType().Name + "); its last good copy is opened");
                // The damaged file is put aside, never thrown away.
                return LoadFrom(Keep(path, Extension), path) with { Restored = true };
            }
        }
    }

    static LoadedBoard LoadFrom(string file, string path)
    {
        using var zip = ZipFile.OpenRead(file);
        var doc = ReadDoc(zip) ?? new BoardDoc { Name = Path.GetFileNameWithoutExtension(path) };
        string? keep = null;
        var isf = zip.GetEntry("strokes.isf") is { } e0 ? ReadAll(e0) : [];
        bool unsaved = false;
        // Changes that were written quickly beside a large board, newer than the board itself.
        var quick = Keep(path, ".new");
        if (File.Exists(quick) && File.Exists(path) && File.GetLastWriteTimeUtc(quick) >= File.GetLastWriteTimeUtc(path))
            try
            {
                using var q = ZipFile.OpenRead(quick);
                if (ReadDoc(q) is { } newer && q.GetEntry("strokes.isf") is { } qs) { var ink = ReadAll(qs); doc = newer; isf = ink; unsaved = true; }
            }
            catch (Exception ex) { Log.Warn("Whiteboard quick copy: " + ex.GetType().Name); }
        // Older boards (version 1, no layers) are brought up to date here; they're written in the new version on save.
        if (BoardFormat.IsNewer(BoardFormat.Upgrade(doc))) keep = "This board was made with a newer Arctolite. Your changes go into a copy; the original stays as it is.";
        var strokes = new StrokeCollection();
        if (isf.Length > 0)
        {
            var (list, whole) = Isf.Read(isf);
            strokes = new StrokeCollection(list);
            if (!whole) keep = "Some of this board's ink couldn't be read. Your changes go into a copy; the original stays as it is.";
        }
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[]? thumb = null;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.Equals("thumb.png", StringComparison.OrdinalIgnoreCase)) { thumb = ReadAll(e); continue; }
            if (!e.FullName.StartsWith("images/", StringComparison.OrdinalIgnoreCase) || e.Length == 0) continue;
            images[e.FullName] = ReadAll(e);
        }
        var used = doc.Items.Where(i => i.Image is not null).Select(i => i.Image!).Distinct(StringComparer.OrdinalIgnoreCase).Where(images.ContainsKey).ToList();
        var pictures = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(used, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n => { if (Decode(images[n], MaxShown) is { } b) lock (pictures) pictures[n] = b; });
        return new LoadedBoard(doc, strokes, images, pictures, thumb, keep, false, unsaved);
    }

    static readonly Dictionary<string, DateTime> _kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Writes a board safely (beside it, then in its place). Any thread; writes never overlap. Null when it's done, else what went wrong.</summary>
    /// <param name="quick">Only the ink and the document, beside the board: for boards with many large pictures, between full saves.</param>
    public static string? Write(BoardSnapshot snap, bool quick = false)
    {
        lock (WriteLock)
        {
            var target = quick ? Keep(snap.Path, ".new") : snap.Path;
            var tmp = target + ".tmp"; bool aside = false;
            try
            {
                var isf = Isf.Write(snap.Ink);
                if (!quick && snap.NewThumb is { } make) try { snap.Thumb.Png = make() ?? snap.Thumb.Png; } catch (Exception ex) { Log.Warn("Whiteboard thumbnail: " + ex.GetType().Name); }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                FileStream file;
                try { file = File.Create(tmp); }
                catch (UnauthorizedAccessException) when (!quick && File.Exists(target))
                {
                    // A folder that takes no new files: the whole board is written as its safe copy first, then into the file itself.
                    aside = true; tmp = Keep(snap.Path, Extension) + ".tmp"; file = File.Create(tmp);
                }
                using (var fs = file)
                {
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        void Put(string name, byte[] data, CompressionLevel level)
                        {
                            var e = zip.CreateEntry(name, level);
                            using var s = e.Open();
                            s.Write(data, 0, data.Length);
                        }
                        Put("board.json", Encoding.UTF8.GetBytes(snap.Json), CompressionLevel.Fastest);
                        Put("strokes.isf", isf, CompressionLevel.Fastest);
                        if (!quick)
                        {
                            foreach (var (name, data) in snap.Images) Put(name, data, CompressionLevel.NoCompression);
                            if (snap.Thumb.Png is { Length: > 0 } thumb) Put("thumb.png", thumb, CompressionLevel.NoCompression);
                        }
                    }
                    fs.Flush(true);
                }
                if (aside)
                {
                    var safe = Keep(snap.Path, Extension);
                    File.Move(tmp, safe, true);
                    File.Copy(safe, target, true);
                    return null;
                }
                if (!quick) KeepLast(snap.Path);
                File.Move(tmp, target, true);
                if (!quick) File.Delete(Keep(snap.Path, ".new"));
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("Whiteboard save: " + ex.GetType().Name);
                try { File.Delete(tmp); } catch { }
                return Why(ex);
            }
        }
    }

    /// <summary>What went wrong with a file, in words (never its path).</summary>
    public static string Why(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "macOS doesn't allow writing there",
        DirectoryNotFoundException => "the folder isn't there any more",
        IOException e when (e.HResult & 0xFFFF) == 28 => "the disk is full",
        IOException => "the disk couldn't be written",
        _ => "something went wrong",
    };

    /// <summary>The board as it is on disk becomes its last good copy, before the first save of a session and then every ten minutes.</summary>
    static void KeepLast(string path)
    {
        if (!File.Exists(path) || _kept.TryGetValue(path, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10)) return;
        try
        {
            using (var z = ZipFile.OpenRead(path)) if (z.GetEntry("board.json") is null) return;
            // (On a Mac's own disk this is a clone: it takes no time and no room.)
            File.Copy(path, Keep(path, Extension) + ".tmp", true);
            File.Move(Keep(path, Extension) + ".tmp", Keep(path, Extension), true);
            _kept[path] = DateTime.UtcNow;
        }
        catch (InvalidDataException) { } // what's there is damaged: the older copy is worth more
        catch (Exception ex) { Log.Warn("Whiteboard copy: " + ex.GetType().Name); }
    }

    /// <summary>A damaged board that was opened from its copy: the file itself is set aside under another name before it's saved over.</summary>
    public static void SetAside(string path)
    {
        try { lock (WriteLock) if (File.Exists(path)) File.Move(path, Path.Combine(Path.GetDirectoryName(Keep(path, ""))!, Path.GetFileNameWithoutExtension(path) + "-damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + Extension)); }
        catch (Exception ex) { Log.Warn("Whiteboard set aside: " + ex.GetType().Name); }
    }

    /// <summary>The copies of a board that went to the Trash go too.</summary>
    public static void Forget(string path) { foreach (var x in new[] { Extension, ".new" }) try { var k = Keep(path, x); if (File.Exists(k)) Mac.Trash(k); } catch { } }

    /// <summary>Changes the name stored in a closed board's file.</summary>
    public static void Rename(string path, string name)
    {
        lock (WriteLock)
        {
            var tmp = path + ".tmp";
            File.Copy(path, tmp, true);
            try
            {
                using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Update))
                {
                    var doc = ReadDoc(zip) ?? new BoardDoc();
                    doc.Name = name;
                    zip.GetEntry("board.json")?.Delete();
                    using var s = zip.CreateEntry("board.json").Open();
                    s.Write(Encoding.UTF8.GetBytes(ToJson(doc)));
                }
                File.Move(tmp, path, true);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }

    /// <summary>Copies a board under a new name; returns the copy's path.</summary>
    public static string Duplicate(string path, string name)
    {
        var copy = NewPath();
        lock (WriteLock) File.Copy(path, copy);
        Rename(copy, name);
        return copy;
    }

    /// <summary>Pictures are shown at most this wide (their file is kept whole).</summary>
    public const int MaxShown = 4096;

    /// <summary>A picture's size as its file says; 0 × 0 when it isn't one.</summary>
    public static PixelSize SizeOf(byte[] bytes) { var i = SKBitmap.DecodeBounds(bytes); return new PixelSize(i.Width, i.Height); }

    /// <summary>Decodes a picture (any thread), at most <paramref name="maxWidth"/> wide. 0 = full size.</summary>
    public static BitmapSource? Decode(byte[] bytes, int maxWidth)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            return maxWidth > 0 && SizeOf(bytes).Width > maxWidth ? Bitmap.DecodeToWidth(ms, maxWidth) : new Bitmap(ms);
        }
        catch (Exception ex) { Log.Warn("Whiteboard picture: " + ex.GetType().Name); return null; }
    }

    public static byte[] EncodePng(BitmapSource bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms);
        return ms.ToArray();
    }
}
