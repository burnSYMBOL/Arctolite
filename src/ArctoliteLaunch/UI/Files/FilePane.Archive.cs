using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Archives as folders: a zip, 7z, RAR or tar opens like a folder (read-only). The pane's <see cref="Path"/> is then
/// the archive's path plus the folder inside it ("D:\a.zip\photos\2024"); items inside get such paths too.
/// Files opened (or previewed) from an archive are extracted to a temporary folder first.
/// </summary>
public sealed partial class FilePane
{
    string? _archive;
    string _inner = "";

    /// <summary>Showing the inside of an archive (read-only: copy out with Extract).</summary>
    public bool IsArchive => _archive is not null;
    public string? ArchiveFile => _archive;
    /// <summary>The folder inside the archive being shown, with '/' ("" = the top).</summary>
    public string ArchiveFolder => _inner;

    static readonly object ListingLock = new();
    static readonly List<(string path, DateTime stamp, ArchiveListing listing)> Listings = new();

    /// <summary>The archive's contents (read once and kept for the last few archives, until the file changes).</summary>
    public static ArchiveListing Listing(string archive)
    {
        var stamp = File.GetLastWriteTimeUtc(archive);
        lock (ListingLock)
        {
            var hit = Listings.FindIndex(l => string.Equals(l.path, archive, StringComparison.OrdinalIgnoreCase) && l.stamp == stamp);
            if (hit >= 0) return Listings[hit].listing;
        }
        var listing = ArchiveFiles.List(archive);
        lock (ListingLock)
        {
            Listings.RemoveAll(l => string.Equals(l.path, archive, StringComparison.OrdinalIgnoreCase));
            Listings.Add((archive, stamp, listing));
            if (Listings.Count > 4) Listings.RemoveAt(0);
        }
        return listing;
    }

    /// <summary>"D:\a.zip\photos" → (D:\a.zip, "photos") when D:\a.zip is an archive file; null otherwise.</summary>
    static (string archive, string inner)? SplitArchivePath(string path)
    {
        for (var p = path; !string.IsNullOrEmpty(p); p = System.IO.Path.GetDirectoryName(p))
        {
            if (ArchiveFiles.IsArchive(p) && File.Exists(p))
                return (p, path[p.Length..].Trim('\\', '/').Replace('\\', '/'));
            if (Directory.Exists(p)) return null; // a real folder: nothing above it can be an archive we're inside
        }
        return null;
    }

    /// <summary>The path an entry inside the open archive is shown with.</summary>
    string VirtualPath(string entry) => _archive + "\\" + entry.Replace('/', '\\');

    /// <summary>The entry path ("photos/a.jpg") of an item shown inside the archive.</summary>
    public string EntryOf(string virtualPath) =>
        _archive is not null && virtualPath.StartsWith(_archive, StringComparison.OrdinalIgnoreCase) ? virtualPath[_archive.Length..].Trim('\\').Replace('\\', '/') : "";

    List<FileItem> ListArchive(string archive, string inner)
    {
        var listing = Listing(archive);
        if (!listing.IsFolder(inner)) throw new DirectoryNotFoundException("That folder isn't in this archive.");
        return listing.Children(inner).Select(e => new FileItem
        {
            Path = archive + "\\" + e.Path.Replace('/', '\\'), Name = e.Name, IsFolder = e.IsFolder, Size = e.Size, Modified = e.Modified ?? File.GetLastWriteTime(archive),
            Detail = e.Encrypted ? "Password protected" : "", InArchive = true,
        }).ToList();
    }

    /// <summary>
    /// A real file for an item: itself, or for something inside an archive a copy extracted to a temporary folder
    /// (kept for the session, so opening it twice doesn't extract twice). Null when it can't be extracted.
    /// </summary>
    public async Task<string?> MaterializeAsync(FileItem item)
    {
        if (!IsArchive || item.IsFolder) return item.Path;
        var archive = _archive!;
        var entry = EntryOf(item.Path);
        try
        {
            return await Task.Run(() =>
            {
                var stamp = File.GetLastWriteTimeUtc(archive).Ticks;
                var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(archive.ToLowerInvariant() + "|" + stamp)))[..16];
                var dest = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Arctolite Files", key);
                var parent = entry.Contains('/') ? entry[..entry.LastIndexOf('/')] : "";
                var target = System.IO.Path.Combine(dest, System.IO.Path.GetFileName(entry));
                if (File.Exists(target)) return target;
                var top = ArchiveFiles.Extract(archive, dest, new[] { entry }, parent, null, CancellationToken.None, out _);
                return top.Count > 0 ? System.IO.Path.Combine(dest, top[0]) : null;
            });
        }
        catch (Exception ex) { Log.Info("Extract to open: " + ex.Message); return null; }
    }

    /// <summary>Opens a file from inside the archive (extracted to a temporary folder first).</summary>
    async void OpenFromArchive(FileItem item)
    {
        _toast("Opening " + item.Name + "…");
        var real = await MaterializeAsync(item);
        if (real is null) { _toast("Couldn't take that file out of the archive."); return; }
        Open(new FileItem { Path = real, Name = item.Name, Size = item.Size, Modified = item.Modified });
    }

    // ───────── icons for things inside archives (no real file to ask about) ─────────

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    /// <summary>The icon Windows uses for a type of file (by its name only), or for a folder.</summary>
    static BitmapSource? TypeIcon(string name, bool folder)
    {
        const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0, SHGFI_USEFILEATTRIBUTES = 0x10, FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
        var info = new SHFILEINFO();
        if (SHGetFileInfo(folder ? "folder" : name, folder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            return null;
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally { DestroyIcon(info.hIcon); }
    }
}
