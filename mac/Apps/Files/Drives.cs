using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>A drive in the side bar.</summary>
public sealed record Volume(string Name, string Path, long Free, long Total, bool CanEject, bool Network);

public static unsafe class Drives
{
    /// <summary>For the checks: instead of what is connected to this Mac.</summary>
    internal static Func<List<Volume>>? StandIn;
    /// <summary>What Finder would show: the Mac's own drive, sticks, disk images, network drives that are already connected. Not on the UI thread (a network drive can take its time).</summary>
    public static List<Volume> All()
    {
        if (StandIn is not null) return StandIn(); var l = new List<Volume>(); var own = "Macintosh HD"; IEnumerable<string> all; try { all = Disk.In("/Volumes").ToList(); } catch (IOException) { all = []; }
        foreach (var p in all) { if (Disk.Peek(p).Kind == Kind.Link) { if (Disk.Real(p) == "/") own = Disk.Name(p); continue; } if (Disk.DriveOf(p) is not { } d || d.Root != p || d.Hidden || Disk.Name(p).StartsWith('.')) continue; l.Add(new(Names.Shown(Disk.Name(p)), p, d.Free, d.Total, true, !d.Local)); }
        l.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); l.Insert(0, new(own, "/", Disk.Room(Spots.Home), Disk.DriveOf("/")?.Total ?? 0, false, false)); return l;
    }
    /// <summary>Ejects a drive; null when it's gone, else why not.</summary>
    public static string? Eject(string path)
    {
        if (Mac.Quiet) return StandIn is null ? "Not in a check." : null;
        return Mac.Pool(() => { Mac.Load("AppKit"); nint err = 0; var u = Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:isDirectory:"), Mac.Str(path), 1); if ((byte)Mac.Send(Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")), Mac.S("unmountAndEjectDeviceAtURL:error:"), u, (nint)(&err)) != 0) return null; return $"“{Names.Shown(Disk.Name(path))}” couldn't be ejected. An app may still be using it."; });
    }
}

/// <summary>
/// Notices when something comes, goes or gets another name in the folders on screen. macOS wakes one sleeping thread for
/// it: nothing is looked at again and again.
/// </summary>
public sealed unsafe partial class Watcher : IDisposable
{
    [LibraryImport("libSystem.dylib", SetLastError = true)] private static partial int kqueue();
    [LibraryImport("libSystem.dylib", SetLastError = true)] private static partial int kevent(int q, Ev* change, int n, Ev* got, int m, nint timeout);
    [LibraryImport("libSystem.dylib", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int OpenFd(string p, int flags);
    [LibraryImport("libSystem.dylib", EntryPoint = "close")] private static partial int CloseFd(int fd);
    [StructLayout(LayoutKind.Sequential)] struct Ev { public nint Ident; public short Filter; public ushort Flags; public uint What; public nint Data, User; }
    const int ForEventsOnly = 0x8000 | 0x1000000; readonly int _q; readonly Dictionary<string, int> _at = []; readonly Lock _gate = new(); readonly Action<string> _changed; bool _done;
    /// <param name="changed">Gets the folder, on a thread of its own.</param>
    public Watcher(Action<string> changed)
    {
        _changed = changed; _q = kqueue(); if (_q < 0) return; var e = new Ev { Ident = 1, Filter = -10, Flags = 0x21 }; kevent(_q, &e, 1, null, 0, 0); // (a bell to stop it)
        new Thread(Wait) { IsBackground = true, Name = "Folders", Priority = ThreadPriority.BelowNormal }.Start();
    }
    void Wait() { while (true) { Ev e; int n = kevent(_q, null, 0, &e, 1, 0); if (_done) { CloseFd(_q); return; } if (n < 0) { if (Marshal.GetLastPInvokeError() == 4) continue; return; } if (n == 0 || e.Filter != -4) continue; string? p; int fd = (int)e.Ident; lock (_gate) p = _at.FirstOrDefault(x => x.Value == fd).Key; if (p is not null) _changed(p); } }
    /// <summary>Watches exactly these folders from now on.</summary>
    public void Set(IEnumerable<string> folders)
    {
        if (_q < 0) return; var want = folders.ToHashSet(StringComparer.Ordinal);
        lock (_gate)
        {
            if (_done) return; foreach (var gone in _at.Keys.Where(k => !want.Contains(k)).ToList()) { CloseFd(_at[gone]); _at.Remove(gone); }
            foreach (var p in want) Add(p);
        }
        void Add(string p)
        {
            if (_at.ContainsKey(p)) return; int fd = OpenFd(p, ForEventsOnly); if (fd < 0) return; var e = new Ev { Ident = fd, Filter = -4, Flags = 0x21, What = 0x2 | 0x1 | 0x20 | 0x40 | 0x10 }; if (kevent(_q, &e, 1, null, 0, 0) < 0) { CloseFd(fd); return; } _at[p] = fd;
        }
    }
    public void Dispose() { lock (_gate) { if (_done) return; _done = true; foreach (var f in _at.Values) CloseFd(f); _at.Clear(); } if (_q >= 0) { var e = new Ev { Ident = 1, Filter = -10, What = 0x01000000 }; kevent(_q, &e, 1, null, 0, 0); } }
}
