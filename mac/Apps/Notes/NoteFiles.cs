using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>A file's last change and size: enough to notice that something else wrote it.</summary>
public readonly record struct FileStamp(long Ticks, long Size)
{
    public static FileStamp Of(string path) { var i = new FileInfo(path); return i.Exists ? new(i.LastWriteTimeUtc.Ticks, i.Length) : default; }
    public bool None => Ticks == 0 && Size == 0;
}

enum SaveEnd { Ok, Changed, ReadOnly, Missing, Failed }
readonly record struct SaveResult(SaveEnd End, FileStamp Stamp = default, string Why = "");

/// <summary>
/// Writing the user's files so that nothing is ever half written or lost: the new text goes into a file beside the old
/// one, is flushed to the disk, gets everything the old file had (permissions, tags, comments, access lists, creation
/// date) and then takes its place in one step. Works on any thread; nothing here touches the window.
/// </summary>
static partial class NoteFiles
{
    [LibraryImport("libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial int copyfile(string from, string to, nint state, uint flags);
    [LibraryImport("libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial int access(string path, int mode);
    [LibraryImport("libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial nint realpath(string path, nint into);
    [LibraryImport("libSystem.B.dylib")] private static partial void free(nint p);
    [LibraryImport("libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial int chflags(string path, uint flags);
    const uint AclStatXattr = 1 | 2 | 4; // COPYFILE_ACL | COPYFILE_STAT | COPYFILE_XATTR
    /// <summary>The largest file that opens.</summary>
    public const long MaxBytes = 500L * 1024 * 1024;

    /// <summary>The path as the disk spells it (real upper and lower case, links followed), so one file is never open twice.</summary>
    public static string Real(string path)
    {
        try { path = Path.GetFullPath(path); } catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return path; }
        var p = realpath(path, 0); if (p == 0) return path; try { return Marshal.PtrToStringUTF8(p) ?? path; } finally { free(p); }
    }

    /// <summary>There, but it (or its disk) can't be written. A file "Locked" in Finder counts too.</summary>
    public static bool IsReadOnly(string path) => File.Exists(path) && (access(path, 2) != 0 || Flagged(path));
    static bool Flagged(string path) { try { return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }

    /// <summary>Text to bytes. A file whose line endings are mixed keeps them as they are.</summary>
    public static byte[] Encode(string text, string encoding, LineEnding eol, bool mixed)
    {
        if (!mixed) return TextCodec.Encode(text, encoding, eol);
        var head = TextCodec.Encode("", encoding, eol); var body = TextCodec.Get(encoding, out _).GetBytes(text); if (head.Length == 0) return body; var all = new byte[head.Length + body.Length]; head.CopyTo(all, 0); body.CopyTo(all, head.Length); return all;
    }

    /// <summary>Whether an encoding can hold all of the text (only "Western" can't hold everything).</summary>
    public static bool Fits(string text, string encoding)
    {
        if (!encoding.StartsWith("Western", StringComparison.Ordinal)) return true;
        if (!text.AsSpan().ContainsAnyExceptInRange('\0', '\u007F')) return true;
        var e = TextCodec.Get(encoding, out _); return e.GetString(e.GetBytes(text)) == text;
    }

    /// <param name="expected">What the file looked like when it was last read or saved; something else there now is never overwritten. Null: write in any case (the user said so).</param>
    /// <param name="force">Also over a read-only file (the user said so).</param>
    public static SaveResult Write(string path, byte[] bytes, FileStamp? expected, bool force = false, bool create = true)
    {
        string? beside = null;
        try
        {
            bool there = File.Exists(path); if (Directory.Exists(path)) return new(SaveEnd.Failed, Why: "There's a folder with that name.");
            if (there && expected is { } x && !x.None && FileStamp.Of(path) != x) return new(SaveEnd.Changed);
            if (!there && !create) return new(SaveEnd.Missing);
            if (there && !force && IsReadOnly(path)) return new(SaveEnd.ReadOnly);
            var real = there ? Real(path) : path; var dir = Path.GetDirectoryName(real)!; Directory.CreateDirectory(dir);
            beside = Path.Combine(dir, "." + Path.GetFileName(real)[..Math.Min(80, Path.GetFileName(real).Length)] + "." + Guid.NewGuid().ToString("N")[..8] + ".arctolite");
            try { Put(beside, bytes); }
            catch (UnauthorizedAccessException) when (there) { beside = null; return InPlace(real, bytes); } // the folder is closed to us, the file isn't
            if (there)
            {
                if (force && access(real, 2) != 0) chflags(real, 0); // "Locked" in Finder: macOS replaces it only without that
                copyfile(real, beside, 0, AclStatXattr); // (what a disk can't keep, like tags on FAT, it simply doesn't)
                File.SetLastWriteTimeUtc(beside, DateTime.UtcNow);
            }
            File.Move(beside, real, true); beside = null;
            return new(SaveEnd.Ok, FileStamp.Of(real));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return new(SaveEnd.Failed, Why: Say(e)); }
        finally { if (beside is not null) try { File.Delete(beside); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    static void Put(string path, byte[] bytes) { using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16); f.Write(bytes); f.Flush(true); }

    /// <summary>Straight into the file, with a copy kept in Notes' own folder until it's done.</summary>
    static SaveResult InPlace(string real, byte[] bytes)
    {
        var spare = Path.Combine(NotesStore.BuffersDir, "saving-" + Guid.NewGuid().ToString("N") + ".bin"); Put(spare, bytes);
        using (var f = new FileStream(real, FileMode.Open, FileAccess.Write, FileShare.Read)) { f.SetLength(0); f.Write(bytes); f.Flush(true); }
        File.Delete(spare); return new(SaveEnd.Ok, FileStamp.Of(real));
    }

    /// <summary>What went wrong, without paths and in plain words.</summary>
    public static string Say(Exception e) => e switch
    {
        UnauthorizedAccessException => "macOS doesn't allow it here. (System Settings › Privacy & Security › Files and Folders)",
        DirectoryNotFoundException => "its folder isn't there any more.", FileNotFoundException => "it isn't there any more.", PathTooLongException => "the name is too long.",
        IOException { HResult: 28 } => "the disk is full.", IOException { HResult: 30 } => "the disk is read-only.", _ => e.Message,
    };

    public sealed record Loaded(string Text, string Encoding, LineEnding Eol, bool Mixed, FileStamp Stamp, bool ReadOnly);

    /// <summary>Reads a text file. Throws with a message for people when it can't be shown as text.</summary>
    public static Loaded Read(string path)
    {
        var info = new FileInfo(path); if (info.Length > MaxBytes) throw new InvalidDataException("It's too big to open (over 500 MB).");
        var stamp = FileStamp.Of(path); var bytes = File.ReadAllBytes(path); if (TextCodec.LooksBinary(bytes)) throw new InvalidDataException("It isn't a text file.");
        var d = TextCodec.Decode(bytes); bool any = d.Text.AsSpan().IndexOfAny('\r', '\n') >= 0;
        // One kind of line ending: "\n" in the editor, its own again in the file. Mixed ones stay exactly as they are.
        return new(d.MixedEol || !any || d.Eol == LineEnding.Lf ? d.Text : TextCodec.NormalizeEol(d.Text, LineEnding.Lf), d.EncodingName, any ? d.Eol : LineEnding.Lf, d.MixedEol, stamp, IsReadOnly(path));
    }
}
