using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The file side of Arctolite Photos' editor: loads and saves the sidecar recipe, and bakes a recipe into a file ("Save as
/// copy", or "Save" which replaces the photo after keeping the original in Arctolite's data folder). Everything here runs
/// off the UI thread.
/// </summary>
public static partial class PhotoEditIo
{
    static string FallbackDir => Path.Combine(AppHost.DataDir(PhotosApp.Info), "PhotoEdits");
    static string OriginalsDir => Path.Combine(AppHost.DataDir(PhotosApp.Info), "PhotoOriginals");

    public static EditRecipe? LoadRecipe(string photo) => EditSidecar.Load(photo, FallbackDir);
    public static bool HasRecipe(string photo) => EditSidecar.Exists(photo, FallbackDir);
    /// <summary>Changes whenever the kept edit does (0: none); part of a thumbnail's name.</summary>
    public static long RecipeStamp(string photo) { foreach (var p in new[] { EditSidecar.BesidePath(photo), EditSidecar.FallbackPath(photo, FallbackDir) }) if (File.Exists(p)) return File.GetLastWriteTimeUtc(p).Ticks; return 0; }
    public static void SaveRecipe(string photo, EditRecipe recipe)
    {
        if (!PhotoLibrary.IsInPackage(photo)) { EditSidecar.Save(photo, recipe, FallbackDir); PhotoMarks.Touched(photo); return; }
        // Nothing is ever written inside Apple Photos' library: the edit stays in Arctolite's own folder.
        var at = EditSidecar.FallbackPath(photo, FallbackDir); if (recipe.IsIdentity) File.Delete(at); else Storage.Put(at, System.Text.Encoding.UTF8.GetBytes(recipe.ToJson()));
    }
    public static void DeleteRecipe(string photo) { if (PhotoLibrary.IsInPackage(photo)) File.Delete(EditSidecar.FallbackPath(photo, FallbackDir)); else { EditSidecar.Delete(photo, FallbackDir); PhotoMarks.Touched(photo); } }

    /// <summary>The recipe applied to pixels.</summary>
    public static Pixels Apply(Pixels src, EditRecipe recipe, CancellationToken ct = default)
    {
        if (recipe.IsIdentity) return src; var (o, w, h) = PhotoEdit.Render(src.Data, src.W, src.H, recipe, ct); return Markup.Draw(new Pixels { Data = o, W = w, H = h, Opaque = src.Opaque, Profile = src.Profile }, recipe, src.W, src.H);
    }

    // ───────── saving ─────────

    static readonly string[] Writable = [".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".tif", ".tiff"];
    /// <summary>"Save" can only replace a picture in a format that can be written without losing frames or extras (not GIF, HEIC, RAW, WebP…).</summary>
    public static bool CanReplace(string photo) => Writable.Contains(Path.GetExtension(photo).ToLowerInvariant()) && !PhotoLibrary.IsInPackage(photo);

    [LibraryImport("libSystem.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial int copyfile(string from, string to, nint state, uint flags);
    /// <summary>Puts new contents in a photo's place in one step; its Finder tags, permissions and creation date stay.</summary>
    public static void Replace(string photo, byte[] file)
    {
        var made = File.GetCreationTime(photo); var tmp = Path.Combine(Path.GetDirectoryName(photo)!, "." + Path.GetFileName(photo) + ".arctolite"); if (File.GetAttributes(photo).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException();
        try { using (var f = new FileStream(tmp, FileMode.Create)) { f.Write(file); f.Flush(true); } copyfile(photo, tmp, 0, 7 /* permissions, dates, Finder tags */); File.SetCreationTime(tmp, made); File.SetLastWriteTime(tmp, DateTime.Now); File.Move(tmp, photo, true); }
        catch { File.Delete(tmp); throw; }
    }

    /// <summary>
    /// Bakes the recipe into a new file: a copy next to the photo ("name (edited).jpg"), or — <paramref name="replace"/> —
    /// the photo itself, after its original is kept (once) for "Revert to original". The photo's details (EXIF: date,
    /// camera, place) are kept, with the orientation reset to upright because the pixels now are. Returns the file written.
    /// </summary>
    public static string? Bake(string photo, EditRecipe recipe, bool replace, out string? problem, CancellationToken ct = default, string? into = null)
    {
        problem = null;
        try
        {
            if (replace && !CanReplace(photo)) { problem = "This kind of file can't be saved over. Use Save as copy."; return null; }
            if (replace && Imaging.Info(photo).Pages > 1) { problem = "This file has more than one page, so it can't be saved over. Use Save as copy."; return null; }
            var ext = Path.GetExtension(photo).ToLowerInvariant(); if (!Writable.Contains(ext)) ext = ".jpg";
            if (Imaging.Load(photo, 0, ownColours: true) is not { } full) { problem = "The picture couldn't be read."; return null; }
            var done = Apply(full, recipe, ct); ct.ThrowIfCancellationRequested(); if (Imaging.Encode(done, ext, photo) is not { } file) { problem = "The picture couldn't be written."; return null; }
            if (replace)
            {
                var keep = OriginalPath(photo); if (!File.Exists(keep)) { Directory.CreateDirectory(OriginalsDir); File.Copy(photo, keep); }
                Replace(photo, file); DeleteRecipe(photo); return photo;   // the recipe is in the pixels now
            }
            var folder = into ?? PhotoLibrary.CopyFolder(photo); var dest = Path.Combine(folder, PhotoLibrary.UniqueName(folder, Path.GetFileNameWithoutExtension(photo) + (into is null ? " (edited)" : "") + ext)); using (var f = new FileStream(dest, FileMode.CreateNew)) f.Write(file);
            // Sorts next to the original in the library (which goes by the file's date).
            try { File.SetLastWriteTime(dest, File.GetLastWriteTime(photo)); File.SetCreationTime(dest, File.GetCreationTime(photo)); } catch (IOException) { }
            return dest;
        }
        catch (OperationCanceledException) { problem = "Cancelled."; return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException) { Log.Warn("Photo edit save: " + e.GetType().Name); problem = e is UnauthorizedAccessException ? "Couldn't save: macOS doesn't allow changing files in that folder." : "Couldn't save: " + e.Message; return null; }
    }

    // ───────── what leaves the app: the picture as it is shown here ─────────

    static string OutDir => Path.Combine(Path.GetTempPath(), "Arctolite Photos");
    /// <summary>
    /// The files to share, copy or drag for these photos: the photo itself, or, when it has a kept edit, a finished copy in
    /// a temporary folder. The original is never changed. A photo whose copy can't be made is left out (<paramref name="problem"/> says why).
    /// </summary>
    public static List<string> Finished(IEnumerable<PhotoItem> items, out string? problem)
    {
        problem = null; var l = new List<string>(); string? dir = null;
        foreach (var i in items)
        {
            if (i.IsVideo || i.InCloud || LoadRecipe(i.Path) is not { IsIdentity: false } r) { if (!i.InCloud) l.Add(i.Path); continue; }
            // The same edit of the same photo is only made once.
            var made = Path.Combine(OutDir, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{i.Path}|{i.Stamp}|{r.ToJson()}")))[..20]); if (Directory.Exists(made) && Directory.GetFiles(made) is [var had]) { Directory.SetLastWriteTimeUtc(made, DateTime.UtcNow); l.Add(had); continue; }
            dir = made; Directory.CreateDirectory(dir); if (Bake(i.Path, r, false, out var why, default, dir) is { } f) l.Add(f); else { problem = why; try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
        return l;
    }
    /// <summary>Clears finished copies nobody can still be waiting for (older than a day), at the start.</summary>
    public static void Tidy() { try { if (Directory.Exists(OutDir)) foreach (var d in Directory.GetDirectories(OutDir)) if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromDays(1)) Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Finished copies: " + e.GetType().Name); } }

    // ───────── originals kept by "Save" ─────────

    static string OriginalPath(string photo) => Path.Combine(OriginalsDir, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(photo.ToLowerInvariant())))[..24] + Path.GetExtension(photo));
    public static bool HasOriginal(string photo) => File.Exists(OriginalPath(photo));
    internal static void MoveOriginal(string from, string to) { if (File.Exists(OriginalPath(from)) && !File.Exists(OriginalPath(to))) File.Move(OriginalPath(from), OriginalPath(to)); }

    /// <summary>Puts the original back over an edited-and-saved photo.</summary>
    public static bool RevertToOriginal(string photo)
    {
        try { var keep = OriginalPath(photo); if (!File.Exists(keep)) return false; Replace(photo, File.ReadAllBytes(keep)); File.Delete(keep); DeleteRecipe(photo); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Revert photo: " + e.GetType().Name); return false; }
    }
}
