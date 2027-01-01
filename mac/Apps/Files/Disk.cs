using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Services;

namespace Arctolite.Files;

public enum Kind { Missing, File, Folder, Link, Other }

/// <summary>One look at something on disk (links are looked at, never followed).</summary>
public readonly record struct Seen(Kind Kind, int Dev, ulong Ino, uint Mode, uint Uid, long Size, long Blocks, uint Flags, long ModifiedNs, long CreatedNs)
{
    public bool Exists => Kind != Kind.Missing;
    /// <summary>Locked in Finder (or by the system): macOS lets nobody change, move or delete it.</summary>
    public bool Locked => (Flags & 0x00060006) != 0;
    /// <summary>Hidden with a flag (names with a leading dot are hidden too).</summary>
    public bool Hidden => (Flags & 0x8000) != 0;
    /// <summary>Only in iCloud (or another cloud) at the moment: a placeholder without its contents.</summary>
    public bool InCloud => (Flags & 0x40000000) != 0;
    public DateTime Modified => At(ModifiedNs); public DateTime Created => At(CreatedNs);
    static DateTime At(long ns) => ns == 0 ? default : DateTime.UnixEpoch.AddTicks(ns / 100).ToLocalTime();
    /// <summary>The same thing on the same drive, whatever its path says.</summary>
    public bool Is(Seen o) => Exists && o.Exists && Dev == o.Dev && Ino == o.Ino;
    /// <summary>The same thing, not written to in between.</summary>
    public bool Unchanged(Seen o) => Is(o) && Kind == o.Kind && Size == o.Size && ModifiedNs == o.ModifiedNs;
}

/// <summary>macOS said no; <see cref="Exception.Message"/> says why in plain words.</summary>
public sealed class DiskError(int errno, string message) : IOException(message)
{
    public int Errno { get; } = errno;
    public const int NoEntry = 2, NotPermitted = 1, Denied = 13, Exists = 17, CrossDrive = 18, NoSpace = 28, ReadOnly = 30, NotSupported = 45, NotEmpty = 66, Cancelled = 89, Quota = 69;
    public static DiskError Now(string name) => For(Marshal.GetLastPInvokeError(), name);
    public static DiskError For(int e, string name) => new(e, e switch
    {
        NoEntry => $"“{name}” isn't there any more.",
        NotPermitted => $"macOS doesn't allow that for “{name}”. It may be locked, or protected by Privacy & Security.",
        Denied => $"You don't have permission for “{name}”.",
        Exists => $"Something called “{name}” is already there.",
        NoSpace or Quota => $"There isn't enough space for “{name}”.",
        ReadOnly => "That drive can only be read, not changed.",
        NotEmpty => $"“{name}” isn't empty.",
        16 => $"“{name}” is being used by another app.",
        5 => $"The drive had a problem with “{name}”.",
        6 or 57 or 60 or 19 => $"The drive with “{name}” isn't connected any more.",
        27 => $"“{name}” is too big for that drive's format.",
        63 => $"The name “{name}” is too long.",
        92 => $"That drive can't have the name “{name}”.",
        22 => $"That drive can't take “{name}”.",
        11 => $"“{name}” is only in iCloud and couldn't be downloaded.",
        _ => $"“{name}” didn't work ({Marshal.GetPInvokeErrorMessage(e)}).",
    });
}

/// <summary>The few macOS file calls Files is built on. Every one of them leaves links alone (none follows one at the end of a path).</summary>
public static unsafe partial class Disk
{
    const string C = "libSystem.dylib";
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int lstat(string p, byte* b);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int stat(string p, byte* b);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int renamex_np(string a, string b, uint flags);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int rename(string a, string b);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int unlink(string p);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int rmdir(string p);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int mkdir(string p, ushort mode);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int lchflags(string p, uint flags);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int chmod(string p, ushort mode);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int access(string p, int mode);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial nint realpath(string p, byte* resolved);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial nint opendir(string p);
    [LibraryImport(C)] private static partial int closedir(nint d);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int statfs(string p, byte* b);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int sync_volume_np(string p, int flags);
    [LibraryImport(C)] private static partial void sync();
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int copyfile(string a, string b, nint state, uint flags);
    [LibraryImport(C)] private static partial nint copyfile_state_alloc();
    [LibraryImport(C)] private static partial int copyfile_state_free(nint s);
    [LibraryImport(C)] private static partial int copyfile_state_set(nint s, uint what, void* v);
    [LibraryImport(C)] private static partial int copyfile_state_get(nint s, uint what, void* v);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial nint acl_get_link_np(string p, int type);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int acl_set_link_np(string p, int type, nint acl);
    [LibraryImport(C)] private static partial nint acl_init(int n);
    [LibraryImport(C)] private static partial int acl_free(nint a);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial nint getxattr(string p, string name, void* v, nint size, uint pos, int options);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int setxattr(string p, string name, void* v, nint size, uint pos, int options);
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int removexattr(string p, string name, int options);
    [LibraryImport(C)] private static partial int setiopolicy_np(int type, int scope, int policy);

    // ───────── looking ─────────

    static Seen Read(byte* b)
    {
        uint mode = *(ushort*)(b + 4);
        var kind = (mode & 0xF000) switch { 0x8000 => Kind.File, 0x4000 => Kind.Folder, 0xA000 => Kind.Link, _ => Kind.Other };
        return new(kind, *(int*)b, *(ulong*)(b + 8), mode & 0xFFF, *(uint*)(b + 16), *(long*)(b + 96), *(long*)(b + 104), *(uint*)(b + 116), *(long*)(b + 48) * 1_000_000_000 + *(long*)(b + 56), *(long*)(b + 80) * 1_000_000_000 + *(long*)(b + 88));
    }
    /// <summary>What is at a path (<see cref="Kind.Missing"/> only when it really isn't there; anything unclear is an error).</summary>
    public static Seen Look(string path)
    {
        var b = stackalloc byte[256]; if (lstat(path, b) == 0) return Read(b);
        int e = Marshal.GetLastPInvokeError(); return e is DiskError.NoEntry or 20 ? default : throw DiskError.For(e, Name(path));
    }
    /// <summary>The same without errors: default when it can't be told.</summary>
    public static Seen Peek(string path) { var b = stackalloc byte[256]; return lstat(path, b) == 0 ? Read(b) : default; }
    /// <summary>What a link leads to (itself for anything else); default when that isn't there.</summary>
    public static Seen Through(string path) { var b = stackalloc byte[256]; return stat(path, b) == 0 ? Read(b) : default; }
    public static bool There(string path) => Look(path).Exists;
    public static bool IsFolder(string path) => Through(path).Kind == Kind.Folder;
    /// <summary>The path with every link in it followed; null when it isn't there.</summary>
    public static string? Real(string path) { var b = stackalloc byte[4096]; return realpath(path, b) == 0 ? null : Marshal.PtrToStringUTF8((nint)b); }
    /// <summary>Why a folder can't be listed: 0 when it can (EPERM is macOS' privacy, EACCES the folder's own permissions).</summary>
    public static int WhyNotListed(string path) { var d = opendir(path); if (d == 0) return Marshal.GetLastPInvokeError(); closedir(d); return 0; }
    [LibraryImport(C, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int getattrlist(string p, uint* list, byte* buf, nint size, uint options);
    /// <summary>When something was put into its folder; default when the drive doesn't note that.</summary>
    public static DateTime Added(string path) { uint* l = stackalloc uint[6]; new Span<uint>(l, 6).Clear(); l[0] = 5; l[1] = 0x10000000; byte* b = stackalloc byte[64]; if (getattrlist(path, l, b, 64, 1) != 0 || *(uint*)b < 20) return default; long s = *(long*)(b + 4), n = *(long*)(b + 12); return s <= 0 ? default : DateTime.UnixEpoch.AddTicks(s * 10_000_000 + n / 100).ToLocalTime(); }
    [LibraryImport(C)] private static partial uint getuid();
    /// <summary>Belongs to the person using the Mac.</summary>
    public static bool Own(Seen s) => s.Uid == getuid();
    /// <summary>Who may do what with it (never asked for links: macOS would change what they lead to).</summary>
    public static void SetMode(string path, uint mode) { if (Look(path).Kind is not (Kind.File or Kind.Folder)) throw new IOException($"“{Name(path)}” has no permissions of its own."); if (chmod(path, (ushort)(mode & 0xFFF)) != 0) throw DiskError.Now(Name(path)); }
    public static bool MayChange(string path) => access(path, 2) == 0;

    public static string Name(string path) => Path.GetFileName(path.Length > 1 ? path.TrimEnd('/') : path) is { Length: > 0 } n ? n : path;
    public static string Parent(string path) => Path.GetDirectoryName(path) ?? "/";
    static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false };
    /// <summary>What is directly in a folder, hidden things too; an error when it can't be read.</summary>
    public static IEnumerable<string> In(string folder)
    {
        int e = WhyNotListed(folder); if (e != 0) throw DiskError.For(e, Name(folder));
        return Directory.EnumerateFileSystemEntries(folder, "*", Everything);
    }

    // ───────── changing ─────────

    /// <summary>
    /// Gives something a new path, but only if nothing is there: never overwrites. Drives without that ability (exFAT, some
    /// network shares) get an empty file of our own put there first, which then is what is replaced.
    /// </summary>
    public static void Place(string from, string to)
    {
        if (renamex_np(from, to, 4) == 0) return; int e = Marshal.GetLastPInvokeError();
        if (e is not (DiskError.NotSupported or 102 or 22)) throw DiskError.For(e, Name(e == DiskError.Exists ? to : from));
        PlaceWithout(from, to);
    }
    internal static void PlaceWithout(string from, string to)
    {
        var s = Look(from); if (!s.Exists) throw DiskError.For(DiskError.NoEntry, Name(from)); if (Look(to) is { Exists: true } there) { if (there.Is(s) && Names.SpellingOnly(Name(from), Name(to))) { if (rename(from, to) != 0) throw DiskError.Now(Name(from)); return; } throw DiskError.For(DiskError.Exists, Name(to)); }
        if (s.Kind == Kind.Folder) { if (rename(from, to) != 0) throw DiskError.Now(Name(from)); return; } // a folder never replaces a file or a folder with something in it
        try { File.OpenHandle(to, FileMode.CreateNew, FileAccess.Write).Dispose(); }
        catch (IOException) when (There(to)) { throw DiskError.For(DiskError.Exists, Name(to)); }
        catch (UnauthorizedAccessException) { throw DiskError.For(DiskError.Denied, Name(to)); }
        var ours = Look(to); if (rename(from, to) == 0) return; e_ = Marshal.GetLastPInvokeError(); var now = Peek(to); if (now.Is(ours) && now.Size == 0) unlink(to); throw DiskError.For(e_, Name(from));
    }
    [ThreadStatic] static int e_;
    public static void MakeFolder(string path, bool priv = false) { if (mkdir(path, (ushort)(priv ? 0x1C0 : 0x1FF)) != 0) throw DiskError.Now(Name(path)); }
    /// <summary>Removes one file or link for good. Only for our own unfinished copies and for originals whose copy on another drive was checked.</summary>
    internal static void RemoveFile(string path) { if (unlink(path) != 0) throw DiskError.Now(Name(path)); }
    internal static bool RemoveEmpty(string folder) => rmdir(folder) == 0;
    public static void SetFlags(string path, uint flags) { if (lchflags(path, flags) != 0) throw DiskError.Now(Name(path)); }
    public static void SetLocked(string path, bool on) { var s = Look(path); SetFlags(path, on ? s.Flags | 2 : s.Flags & ~2u); }
    /// <summary>For the checks: called before waiting.</summary>
    internal static Action<string>? Settling;
    /// <summary>Waits until everything written to the drive is really on it.</summary>
    public static void Settle(string path) { Settling?.Invoke(path); if (sync_volume_np(path, 3) != 0) sync(); }

    /// <summary>Takes away one of our own unfinished copies (its name says so). Never follows a link.</summary>
    internal static void Wipe(string part)
    {
        if (!part.Split('/').Any(n => n.StartsWith(Transfer.PartName, StringComparison.Ordinal))) throw new InvalidOperationException("Not an unfinished copy"); Wipe_(part);
        static void Wipe_(string p)
        {
            var s = Peek(p); if (!s.Exists) return; if (s.Locked) lchflags(p, s.Flags & ~0x00060006u);
            if (s.Kind == Kind.Folder) { chmod(p, 0x1C0); DropAcl(p); try { foreach (var c in In(p).ToList()) Wipe_(c); } catch (IOException) { } rmdir(p); } else if (unlink(p) != 0) { DropAcl(p); unlink(p); }
        }
        static void DropAcl(string p) { var none = acl_init(1); if (none == 0) return; acl_set_link_np(p, 0x100, none); acl_free(none); }
    }

    // ───────── copying one thing ─────────

    const uint Acl = 1, Stat = 2, Xattr = 4, Data = 8, Excl = 1 << 17, NoFollow = 3 << 18, Clone = 1 << 24, Sparse = 1 << 27;
    sealed class Watch { public required CancellationToken Stop; public Action<long>? Moved; public long Last; public int Error; }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    static int OnCopy(int what, int stage, nint state, byte* src, byte* dst, nint ctx)
    {
        var w = (Watch)GCHandle.FromIntPtr(ctx).Target!; if (w.Stop.IsCancellationRequested) return 2; if (stage == 3) { w.Error = Marshal.GetLastSystemError(); return 2; } // an error: "go on" would try the same again, for ever, on a full drive
        if (what == 4 && stage == 4) { long done = 0; copyfile_state_get(state, 8, &done); if (done > w.Last) { w.Moved?.Invoke(done - w.Last); w.Last = done; } }
        return 0;
    }
    /// <summary>
    /// Copies a file with everything that belongs to it: dates, permissions, tags and other attributes, its resource fork,
    /// holes in sparse files. On one APFS drive it's a clone: instant and without taking space. Fails when something is there.
    /// </summary>
    public static void CopyFile(string from, string to, CancellationToken stop, Action<long>? moved = null)
    {
        var w = new Watch { Stop = stop, Moved = moved }; var h = GCHandle.Alloc(w); var st = copyfile_state_alloc(); setiopolicy_np(3, 1, 2); // this thread may download from iCloud
        try
        {
            copyfile_state_set(st, 6, (delegate* unmanaged[Cdecl]<int, int, nint, byte*, byte*, nint, int>)&OnCopy); copyfile_state_set(st, 7, (void*)GCHandle.ToIntPtr(h));
            if (copyfile(from, to, st, Stat | Xattr | Data | Excl | NoFollow | Clone | Sparse) != 0) { int e = w.Error != 0 ? w.Error : Marshal.GetLastPInvokeError(); stop.ThrowIfCancellationRequested(); throw DiskError.For(e, Name(from)); }
        }
        finally { copyfile_state_free(st); h.Free(); setiopolicy_np(3, 1, 0); }
    }
    /// <summary>Copies the link itself, not what it leads to.</summary>
    public static void CopyLink(string from, string to) { if (copyfile(from, to, 0, Stat | Xattr | Data | Excl | NoFollow) != 0) throw DiskError.Now(Name(from)); }
    /// <summary>Gives a new folder the old one's dates, permissions, tags and icon.</summary>
    public static void CopyFolderFacts(string from, string to) { if (copyfile(from, to, 0, Stat | Xattr | NoFollow) != 0) throw DiskError.Now(Name(from)); }
    public static bool HasAcl(string path) { var a = acl_get_link_np(path, 0x100); if (a == 0) return false; acl_free(a); return true; }
    public static bool CopyAcl(string from, string to) => copyfile(from, to, 0, Acl | NoFollow) == 0;

    // ───────── attributes ─────────

    public static byte[]? Attribute(string path, string name)
    {
        nint n = getxattr(path, name, null, 0, 0, 1); if (n < 0) return null; var b = new byte[n]; fixed (byte* p = b) n = getxattr(path, name, p, n, 0, 1); return n < 0 ? null : n == b.Length ? b : b[..(int)n];
    }
    public static long AttributeSize(string path, string name) => Math.Max(0, getxattr(path, name, null, 0, 0, 1));
    public static void SetAttribute(string path, string name, byte[]? value)
    {
        if (value is null) { if (removexattr(path, name, 1) != 0 && Marshal.GetLastPInvokeError() != 93) throw DiskError.Now(Name(path)); return; }
        fixed (byte* p = value) if (setxattr(path, name, p, value.Length, 0, 1) != 0) throw DiskError.Now(Name(path));
    }

    // ───────── drives ─────────

    public readonly record struct Drive(long Free, long Total, string Format, string Root, bool ReadOnly, bool Local, bool Hidden);
    public static Drive? DriveOf(string path)
    {
        var b = stackalloc byte[2200]; if (statfs(path, b) != 0) return null; uint f = *(uint*)(b + 64); long size = *(uint*)b;
        return new((long)*(ulong*)(b + 24) * size, (long)*(ulong*)(b + 8) * size, Marshal.PtrToStringUTF8((nint)(b + 72)) ?? "", Marshal.PtrToStringUTF8((nint)(b + 88)) ?? "", (f & 1) != 0, (f & 0x1000) != 0, (f & 0x100000) != 0);
    }
    /// <summary>Space that can be used, with what macOS would clear away for it.</summary>
    public static long Room(string folder)
    {
        long plain = DriveOf(folder)?.Free ?? long.MaxValue;
        long more = Mac.Pool(() => { nint v = 0, err = 0; var u = Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(folder)); return (byte)Mac.Send(u, Mac.S("getResourceValue:forKey:error:"), (nint)(&v), Mac.Str("NSURLVolumeAvailableCapacityForImportantUsageKey"), (nint)(&err)) != 0 && v != 0 ? (long)Mac.Send(v, Mac.S("longLongValue")) : 0; });
        return Math.Max(plain, more);
    }
    /// <summary>Nothing here downloads a file from iCloud just by looking at it (copying one does).</summary>
    public static void NeverFetch() => setiopolicy_np(3, 0, 1);
}
