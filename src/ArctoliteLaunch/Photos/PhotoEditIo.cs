using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The file side of Arctolite Photos' editor: loads and saves the sidecar recipe, turns WIC bitmaps into BGRA pixels for
/// <see cref="PhotoEdit"/> and back, and bakes a recipe into a file ("Save as copy", or "Save" which replaces the photo
/// after keeping the original in Arctolite's data folder). Everything here runs off the UI thread; bitmaps it returns
/// are frozen.
/// </summary>
public static class PhotoEditIo
{
    static string FallbackDir => Path.Combine(Storage.DataDir, "PhotoEdits");
    static string OriginalsDir => Path.Combine(Storage.DataDir, "PhotoOriginals");

    public static EditRecipe? LoadRecipe(string photo) => EditSidecar.Load(photo, FallbackDir);
    public static bool HasRecipe(string photo) => EditSidecar.Exists(photo, FallbackDir);
    public static void SaveRecipe(string photo, EditRecipe recipe) => EditSidecar.Save(photo, recipe, FallbackDir);
    public static void DeleteRecipe(string photo) => EditSidecar.Delete(photo, FallbackDir);

    /// <summary>A sidecar is never shown in the library (it's hidden, and not a picture), but a copy or rename leaves it behind: moving it with the photo.</summary>
    public static bool IsSidecar(string path) => path.EndsWith(EditSidecar.Suffix, StringComparison.OrdinalIgnoreCase);

    // ───────── pixels ─────────

    public static (byte[] px, int w, int h) ToBgra(BitmapSource src)
    {
        BitmapSource b = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight;
        var px = new byte[w * h * 4];
        b.CopyPixels(px, w * 4, 0);
        return (px, w, h);
    }

    public static BitmapSource FromBgra(byte[] px, int w, int h, double dpiX = 96, double dpiY = 96)
    {
        var b = BitmapSource.Create(w, h, dpiX > 1 ? dpiX : 96, dpiY > 1 ? dpiY : 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    /// <summary>A bitmap at most <paramref name="maxPx"/> on its longer side (for the editor's quick preview).</summary>
    public static BitmapSource Shrink(BitmapSource src, int maxPx)
    {
        int longest = Math.Max(src.PixelWidth, src.PixelHeight);
        if (longest <= maxPx) return src;
        double k = (double)maxPx / longest;
        var t = new TransformedBitmap(src, new ScaleTransform(k, k));
        // Make it a plain bitmap, so later reads don't scale again.
        var (px, w, h) = ToBgra(t);
        return FromBgra(px, w, h);
    }

    /// <summary>The recipe applied to a (screen-sized) frozen bitmap.</summary>
    public static BitmapSource Apply(BitmapSource src, EditRecipe recipe, CancellationToken ct = default)
    {
        if (recipe.IsIdentity) return src;
        var (px, w, h) = ToBgra(src);
        var (o, ow, oh) = PhotoEdit.Render(px, w, h, recipe, ct);
        return FromBgra(o, ow, oh);
    }

    // ───────── saving ─────────

    static readonly string[] Writable = { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".tif", ".tiff", ".jxr", ".wdp", ".hdp" };

    /// <summary>"Save" can only replace a picture in a format Windows can write without losing frames (not GIF, HEIC, RAW, WebP…).</summary>
    public static bool CanReplace(string photo) => Writable.Contains(Path.GetExtension(photo).ToLowerInvariant());

    static BitmapEncoder Encoder(string ext) => ext switch
    {
        ".png" => new PngBitmapEncoder(),
        ".bmp" or ".dib" => new BmpBitmapEncoder(),
        ".tif" or ".tiff" => new TiffBitmapEncoder(),
        ".jxr" or ".wdp" or ".hdp" => new WmpBitmapEncoder(),
        _ => new JpegBitmapEncoder { QualityLevel = 95 },
    };

    static bool IsJpeg(string ext) => ext is ".jpg" or ".jpeg" or ".jpe" or ".jfif";

    /// <summary>
    /// Bakes the recipe into a new file: a copy next to the photo ("name (edited).jpg"), or — <paramref name="replace"/> —
    /// the photo itself, after its original is kept (once) for "Revert to original". The photo's details (EXIF: date,
    /// camera, place) are kept, with the orientation reset to upright because the pixels now are. Returns the file written.
    /// </summary>
    public static string? Bake(string photo, EditRecipe recipe, bool replace, out string? problem, CancellationToken ct = default)
    {
        problem = null;
        try
        {
            var ext = Path.GetExtension(photo).ToLowerInvariant();
            if (replace && !CanReplace(photo)) { problem = "This kind of file can't be saved over. Use Save as copy."; return null; }
            string outExt = CanReplace(photo) ? ext : ".jpg";
            if (PhotoLibrary.Load(photo, 0) is not { } full) { problem = "The picture couldn't be read."; return null; }
            var (px, w, h) = ToBgra(full);
            var (o, ow, oh) = PhotoEdit.Render(px, w, h, recipe, ct);
            ct.ThrowIfCancellationRequested();
            BitmapSource result = FromBgra(o, ow, oh, full.DpiX, full.DpiY);
            if (IsJpeg(outExt) || outExt is ".bmp" or ".dib") { result = new FormatConvertedBitmap(result, PixelFormats.Bgr24, null, 0); result.Freeze(); }

            var (meta, colours) = ReadDetails(photo);
            var folder = Path.GetDirectoryName(photo)!;
            string dest = replace ? photo : Path.Combine(folder, FileOps.UniqueName(folder, Path.GetFileNameWithoutExtension(photo) + " (edited)" + outExt));
            string tmp = replace ? photo + ".arctolitephotos.tmp" : dest;
            Write(tmp, outExt, result, meta, colours);

            if (replace)
            {
                var keep = OriginalPath(photo);
                if (!File.Exists(keep)) { Directory.CreateDirectory(OriginalsDir); File.Copy(photo, keep); }
                File.Replace(tmp, photo, null, ignoreMetadataErrors: true);
                // The recipe is in the pixels now.
                DeleteRecipe(photo);
            }
            else
            {
                // Sorts next to the original in the library (which goes by the file's date).
                try
                {
                    File.SetCreationTime(dest, File.GetCreationTime(photo));
                    File.SetLastWriteTime(dest, File.GetLastWriteTime(photo));
                }
                catch { }
            }
            return dest;
        }
        catch (OperationCanceledException) { problem = "Cancelled."; return null; }
        catch (Exception ex) { Log.Warn("Photo edit save: " + ex.Message); problem = "Couldn't save: " + ex.Message; return null; }
    }

    /// <summary>
    /// The photo with the recipe applied, as JPEG bytes ("Export my data" puts these in its zip): the photo's details
    /// kept with the orientation upright, like <see cref="Bake"/>. Null when the picture can't be read. Any thread.
    /// </summary>
    public static byte[]? RenderJpeg(string photo, EditRecipe recipe, CancellationToken ct = default)
    {
        if (PhotoLibrary.Load(photo, 0) is not { } full) return null;
        var (px, w, h) = ToBgra(full);
        var (o, ow, oh) = PhotoEdit.Render(px, w, h, recipe, ct);
        ct.ThrowIfCancellationRequested();
        BitmapSource result = new FormatConvertedBitmap(FromBgra(o, ow, oh, full.DpiX, full.DpiY), PixelFormats.Bgr24, null, 0);
        result.Freeze();
        var (meta, colours) = ReadDetails(photo);
        // Details from another format (PNG, HEIC) may not fit a JPEG: then without them, then without the colour profile.
        Exception? last = null;
        foreach (var (m, c) in new (BitmapMetadata?, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>?)[] { (meta, colours), (null, colours), (null, null) })
        {
            try
            {
                var enc = new JpegBitmapEncoder { QualityLevel = 92 };
                enc.Frames.Add(BitmapFrame.Create(result, null, m, c));
                using var ms = new MemoryStream();
                enc.Save(ms);
                return ms.ToArray();
            }
            catch (Exception ex) { last = ex; }
        }
        throw last ?? new IOException("Couldn't make the picture.");
    }

    /// <summary>The photo's details and colour profile (to carry over), with the orientation set to upright.</summary>
    static (BitmapMetadata? meta, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? colours) ReadDetails(string photo)
    {
        try
        {
            using var fs = File.OpenRead(photo);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
            var frame = dec.Frames[0];
            var meta = frame.Metadata?.Clone() as BitmapMetadata;
            if (meta is not null)
            {
                try { if (meta.ContainsQuery("System.Photo.Orientation") || meta.Format is "jpg" or "tiff") meta.SetQuery("System.Photo.Orientation", (ushort)1); }
                catch { meta = null; } // can't set it: drop the details rather than turn the picture twice
            }
            System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? colours = null;
            try { colours = frame.ColorContexts; } catch { }
            return (meta, colours);
        }
        catch { return (null, null); }
    }

    static void Write(string file, string ext, BitmapSource img, BitmapMetadata? meta, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? colours)
    {
        // Details from another format (HEIC into JPEG) may not fit: then without them, then without the colour profile.
        var attempts = new (BitmapMetadata? m, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? c)[] { (meta, colours), (null, colours), (null, null) };
        Exception? last = null;
        foreach (var (m, c) in attempts)
        {
            try
            {
                var enc = Encoder(ext);
                enc.Frames.Add(BitmapFrame.Create(img, null, m, c));
                using (var fs = File.Create(file)) enc.Save(fs);
                return;
            }
            catch (Exception ex) { last = ex; try { File.Delete(file); } catch { } }
        }
        throw last ?? new IOException("Couldn't write the picture.");
    }

    // ───────── originals kept by "Save" ─────────

    static string OriginalPath(string photo)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(photo.ToLowerInvariant())))[..24];
        return Path.Combine(OriginalsDir, hash + Path.GetExtension(photo));
    }

    public static bool HasOriginal(string photo) => File.Exists(OriginalPath(photo));

    /// <summary>Puts the original back over an edited-and-saved photo.</summary>
    public static bool RevertToOriginal(string photo)
    {
        try
        {
            var keep = OriginalPath(photo);
            if (!File.Exists(keep)) return false;
            var tmp = photo + ".arctolitephotos.tmp";
            File.Copy(keep, tmp, true);
            File.Replace(tmp, photo, null, ignoreMetadataErrors: true);
            File.Delete(keep);
            DeleteRecipe(photo);
            return true;
        }
        catch (Exception ex) { Log.Warn("Revert photo: " + ex.Message); return false; }
    }
}
