using System.Security.Cryptography;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>What to change in a song's file (null: leave it).</summary>
public sealed record SongEdit
{
    public string? Title { get; init; } public string? Artist { get; init; } public string? Album { get; init; } public string? AlbumArtist { get; init; } public string? Genre { get; init; } public string? Lyrics { get; init; } public string? Composer { get; init; } public string? Comment { get; init; }
    public int? Number { get; init; } public int? Disc { get; init; } public int? Year { get; init; }
    /// <summary>A new cover (empty: take the cover away).</summary>
    public byte[]? Art { get; init; }
    public bool Any => Title is not null || Artist is not null || Album is not null || AlbumArtist is not null || Genre is not null || Lyrics is not null || Composer is not null || Comment is not null || Number is not null || Disc is not null || Year is not null || Art is not null;
}

/// <summary>
/// Changes a song's tags without ever risking the song: a copy beside it is changed, read again and compared (every field,
/// the length, and the sound itself), and only then takes the file's place in one step. If anything is off, the copy goes and
/// the song stays as it was. The dates stay too.
/// </summary>
static class TagEdit
{
    /// <summary>For the checks: spoils the copy before it's looked at.</summary>
    internal static Action<string>? Spoil { get; set; }

    /// <exception cref="IOException">It couldn't be done (in words for the person); the file is unchanged.</exception>
    public static void Write(string path, SongEdit e)
    {
        // A link stays a link: the file it leads to is changed.
        try { if (File.ResolveLinkTarget(path, true) is { } real) path = real.FullName; } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new IOException("the file it links to isn't there"); }
        var info = new FileInfo(path); if (!info.Exists) throw new IOException(path.StartsWith("/Volumes/") ? "it's on a drive that isn't connected" : "the file isn't there any more"); if (info.IsReadOnly) throw new IOException("the file is locked");
        var (size, changed, made) = (info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc); var copy = Path.Combine(info.DirectoryName!, ".arctolite-" + Guid.NewGuid().ToString("N")[..10] + info.Extension);
        try
        {
            if (new DriveInfo(info.DirectoryName!).AvailableFreeSpace < size + 20_000_000) throw new IOException("there isn't enough room on the disk"); var sound = Sound(path); if (!sound.Contains(':') && info.Extension.ToLowerInvariant() is not (".wma" or ".wv" or ".ape" or ".ogg" or ".oga" or ".opus")) throw new IOException("it can't be read as a song. It may be damaged"); double length; File.Copy(path, copy);
            try
            {
                using (var f = TagLib.File.Create(copy, TagLib.ReadStyle.Average)) { length = f.Properties?.Duration.TotalSeconds ?? 0; if (!f.Writeable) throw new IOException("this kind of file can't be changed"); Apply(f, e); f.Save(); }
                Spoil?.Invoke(copy);
                using (var f = TagLib.File.Create(copy, TagLib.ReadStyle.Average)) { if (Wrong(f, e) is { } what) throw new IOException("this kind of file doesn't keep " + what); if (Math.Abs((f.Properties?.Duration.TotalSeconds ?? 0) - length) > 0.3) throw new IOException("the changed copy didn't come out right"); }
            }
            catch (Exception x) when (x is not IOException and not UnauthorizedAccessException and not OutOfMemoryException) { Log.Info("Tags: " + x.GetType().Name); throw new IOException("its tags can't be changed. It may be damaged"); } // TagLib# throws all sorts of things
            if (Sound(copy) != sound) throw new IOException("the changed copy didn't sound the same"); info.Refresh(); if (!info.Exists || info.Length != size || info.LastWriteTimeUtc != changed) throw new IOException("another app changed it at the same time");
            if (copyfile(path, copy, 0, 7) != 0) throw new IOException("its Finder tags and permissions couldn't be kept"); // permissions, access lists and every extended attribute, as they are now
            using (var f = new FileStream(copy, FileMode.Open, FileAccess.ReadWrite)) { f.Flush(true); _ = fcntl(f.SafeFileHandle, 51); } // F_FULLFSYNC: really on the disk before it takes the song's place
            File.SetCreationTimeUtc(copy, made); File.SetLastWriteTimeUtc(copy, changed); File.Move(copy, path, overwrite: true);
        }
        catch (UnauthorizedAccessException) { throw new IOException("the file or its folder is locked, or macOS doesn't let the app write there"); }
        finally { try { if (File.Exists(copy)) { _ = chflags(copy, 0); var none = acl_init(0); _ = acl_set_file(copy, 0x100, none); _ = acl_free(none); File.Delete(copy); } } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern int copyfile([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string from, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string to, nint state, uint what);
    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern int chflags([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, uint flags);
    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern int fcntl(System.Runtime.InteropServices.SafeHandle file, int command);
    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern nint acl_init(int n);
    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern int acl_set_file([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, int kind, nint acl);
    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.B.dylib")] static extern int acl_free(nint acl);
    static string[] Several(string s) => s.Length == 0 ? [] : [s];
    static void Apply(TagLib.File f, SongEdit e)
    {
        if (f is TagLib.Riff.File or TagLib.Aiff.File or TagLib.Aac.File or TagLib.Mpeg.AudioFile) f.GetTag(TagLib.TagTypes.Id3v2, true); var t = f.Tag;
        if (e.Title is { } a) t.Title = a.Length == 0 ? null : a; if (e.Artist is { } b) t.Performers = Several(b); if (e.Album is { } c) t.Album = c.Length == 0 ? null : c; if (e.AlbumArtist is { } d) t.AlbumArtists = Several(d); if (e.Genre is { } g) t.Genres = Several(g);
        if (e.Number is { } n) t.Track = (uint)Math.Clamp(n, 0, 9999); if (e.Disc is { } k) t.Disc = (uint)Math.Clamp(k, 0, 999); if (e.Year is { } y) t.Year = (uint)Math.Clamp(y, 0, 9999);
        if (e.Composer is { } m) t.Composers = Several(m); if (e.Comment is { } o) Comment(f, o);
        if (e.Lyrics is { } l) { t.Lyrics = l.Length == 0 ? null : l; if (f.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3) foreach (var x in id3.GetFrames<TagLib.Id3v2.SynchronisedLyricsFrame>().ToList()) id3.RemoveFrame(x); } // (the timed ones would hide the new words)
        if (e.Art is { } art) t.Pictures = art.Length == 0 ? [] : [new TagLib.Picture(new TagLib.ByteVector(art)) { Type = TagLib.PictureType.FrontCover, MimeType = art is [0x89, (byte)'P', ..] ? "image/png" : "image/jpeg", Description = "Cover" }];
    }
    /// <summary>Changes the comment people see; the ones iTunes keeps its measurements in (the gaps between songs, the loudness) stay.</summary>
    static void Comment(TagLib.File f, string s)
    {
        if (f.GetTag(TagLib.TagTypes.Xiph) is not null || f.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag id3) { f.Tag.Comment = s.Length == 0 ? null : s; return; }
        var all = MusicLibrary.Comments(id3).ToList(); var keep = s.Length == 0 ? null : all.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Text)) ?? all.FirstOrDefault(); foreach (var c in all) if (c != keep && (s.Length == 0 || string.IsNullOrWhiteSpace(c.Text))) id3.RemoveFrame(c);
        if (s.Length > 0) { if (keep is null) id3.AddFrame(keep = new TagLib.Id3v2.CommentsFrame("", "eng")); keep.TextEncoding = TagLib.StringType.UTF16; keep.Text = s; } foreach (var k in MusicLibrary.OtherComments) if (f.GetTag(k) is { } other && (s.Length == 0 || !string.IsNullOrEmpty(other.Comment))) other.Comment = s.Length == 0 ? null : s;
    }
    static string? Wrong(TagLib.File f, SongEdit e)
    {
        var t = f.Tag; static bool Same(string? want, string? have) => want is null || want.Trim() == (have ?? "").Trim('\0', ' ', '\n', '\r'); static bool Lines(string? want, string? have) => want is null || Same(want.ReplaceLineEndings("\n").Trim(), (have ?? "").ReplaceLineEndings("\n"));
        if (!Same(e.Title, t.Title)) return "titles"; if (!Same(e.Artist, t.JoinedPerformers)) return "artists"; if (!Same(e.Album, t.Album)) return "albums"; if (!Same(e.AlbumArtist, t.JoinedAlbumArtists)) return "album artists"; if (!Same(e.Genre, t.JoinedGenres)) return "genres"; if (!Lines(e.Lyrics, t.Lyrics)) return "lyrics"; if (!Same(e.Composer, t.JoinedComposers)) return "composers"; if (!Lines(e.Comment, MusicLibrary.CommentOf(f))) return "comments";
        if (e.Number is { } n && t.Track != n) return "track numbers"; if (e.Disc is { } k && t.Disc != k) return "disc numbers"; if (e.Year is { } y && t.Year != y) return "years"; if (e.Art is { } a && (a.Length == 0 ? t.Pictures is { Length: > 0 } : t.Pictures is not { Length: > 0 } p || !p[0].Data.Data.AsSpan().SequenceEqual(a))) return "covers"; return null;
    }

    /// <summary>A number for the sound alone, whatever the tags say: pieces of it decoded by macOS; for kinds macOS can't read, the sound's own bytes.</summary>
    internal static string Sound(string path)
    {
        if (AudioOut.Fingerprint(path) is { } heard) return heard; using var s = File.OpenRead(path); long from = 0, to = s.Length;
        if (Path.GetExtension(path).Equals(".wma", StringComparison.OrdinalIgnoreCase)) // the "data object" of an ASF file
        {
            var h = new byte[24]; long at = 0; var data = new Guid("75B22636-668E-11CF-A6D9-00AA0062CE6C"); from = to; bool first = true; while (at + 24 <= s.Length) { s.Position = at; s.ReadExactly(h); long n = BitConverter.ToInt64(h, 16); if (n < 24) break; if (new Guid(h.AsSpan(0, 16)) == data) { from = at + 24; to = Math.Min(s.Length, at + n); break; } at += n; first = false; } _ = first;
        }
        else try { using var f = TagLib.File.Create(path); if (f.InvariantEndPosition > f.InvariantStartPosition && f.InvariantStartPosition >= 0) (from, to) = (f.InvariantStartPosition, f.InvariantEndPosition); } catch (Exception e) when (e is not OutOfMemoryException) { return "?"; }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var b = new byte[1 << 20]; s.Position = from; while (from < to) { int n = s.Read(b, 0, (int)Math.Min(b.Length, to - from)); if (n <= 0) break; hash.AppendData(b, 0, n); from += n; } return Convert.ToHexString(hash.GetHashAndReset());
    }
}
