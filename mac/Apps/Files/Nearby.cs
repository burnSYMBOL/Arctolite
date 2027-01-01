using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>A server that says on the local network that it's there. Its name is somebody else's text: only shown.</summary>
public sealed record NearServer(string Name, string Type, string Domain)
{
    public string Kind => Type switch { "_smb._tcp" => "Windows or Mac share", "_afpovertcp._tcp" => "Apple share (AFP)", "_nfs._tcp" => "NFS", "_webdavs._tcp" => "WebDAV, encrypted", "_webdav._tcp" => "WebDAV, not encrypted", _ => "FTP, only to read" };
    internal int Order => Array.IndexOf(Nearby.Types, Type);
}

/// <summary>
/// Servers nearby, by Bonjour: macOS says which ones come and go. Nothing is asked by itself: it runs from <see cref="Look"/>
/// until what that gives is disposed (while the window to connect is open), and in between only waits for macOS.
/// </summary>
public static unsafe partial class Nearby
{
    internal static readonly string[] Types = ["_smb._tcp", "_afpovertcp._tcp", "_nfs._tcp", "_webdavs._tcp", "_webdav._tcp", "_ftp._tcp"];
    /// <summary>macOS' answers when the person (or the app's own list of kinds) doesn't allow the local network.</summary>
    const int PolicyDenied = -65570, NoAuth = -65555; const string Sys = "/usr/lib/libSystem.dylib";
    [LibraryImport(Sys)] private static partial int DNSServiceBrowse(nint* r, uint flags, uint face, byte* type, byte* domain, delegate* unmanaged<nint, uint, uint, int, byte*, byte*, byte*, nint, void> f, nint ctx);
    [LibraryImport(Sys)] private static partial int DNSServiceResolve(nint* r, uint flags, uint face, byte* name, byte* type, byte* domain, delegate* unmanaged<nint, uint, uint, int, byte*, byte*, ushort, ushort, byte*, nint, void> f, nint ctx);
    [LibraryImport(Sys)] private static partial int DNSServiceSetDispatchQueue(nint r, nint queue);
    [LibraryImport(Sys)] private static partial void DNSServiceRefDeallocate(nint r);
    [LibraryImport(Sys)] private static partial nint dispatch_queue_create(byte* name, nint attr);
    [LibraryImport(Sys)] private static partial void dispatch_sync_f(nint queue, nint ctx, delegate* unmanaged<nint, void> f);

    /// <summary>For the checks: instead of the network (says what came and went, or that it isn't allowed; gives what stops it), and where a server is.</summary>
    internal static Func<Action<NearServer, bool>, Action<bool>, IDisposable>? StandIn; internal static Func<NearServer, string?>? WhereStandIn;
    /// <summary>For the checks: only what this Mac says to itself, nothing on the network (-1); else every way there is (0).</summary>
    internal static uint Face;
    /// <summary>How many looks are running (none, unless the window to connect is open).</summary>
    internal static int Running => _looks.Count;

    static readonly ConcurrentDictionary<nint, Looking> _looks = new(); static readonly ConcurrentDictionary<nint, TaskCompletionSource<string?>> _asks = new(); static readonly ConcurrentDictionary<nint, NearServer> _askedFor = new(); static long _next; static readonly Lazy<nint> Queue = new(() => { fixed (byte* n = "arctolite.nearby\0"u8) return dispatch_queue_create(n, 0); });

    /// <summary>Starts looking. <paramref name="seen"/>: one came (true) or went; <paramref name="trouble"/>: it can't (true: it isn't allowed). Both come on another thread.</summary>
    public static IDisposable Look(Action<NearServer, bool> seen, Action<bool> trouble)
    {
        if (StandIn is not null) return StandIn(seen, trouble); var l = new Looking(seen, trouble); if (!Mac.Quiet) l.Start(); return l;
    }
    internal static Looking LookReally(Action<NearServer, bool> seen, Action<bool> trouble) { var l = new Looking(seen, trouble); l.Start(); return l; }

    internal sealed class Looking(Action<NearServer, bool> seen, Action<bool> trouble) : IDisposable
    {
        readonly nint _id = (nint)Interlocked.Increment(ref _next); readonly List<nint> _refs = []; readonly Dictionary<NearServer, HashSet<uint>> _on = []; bool _told, _off;
        internal void Start()
        {
            _looks[_id] = this; foreach (var t in Types) { nint r; int e; fixed (byte* p = Z(t)) e = DNSServiceBrowse(&r, 0, Face, p, null, &Came, _id); if (e == 0) { _refs.Add(r); if (DNSServiceSetDispatchQueue(r, Queue.Value) is not 0 and var no) Fail(no); } else Fail(e); }
        }
        internal void Fail(int e) { lock (_on) { if (_told || _off) return; _told = true; } trouble(e is PolicyDenied or NoAuth); }
        /// <summary>The same server often comes once for each way to it (cable, Wi-Fi): it's there until the last has gone.</summary>
        internal void Tell(NearServer s, uint face, bool there)
        {
            lock (_on) { if (_off) return; if (there) { if (!_on.TryGetValue(s, out var f)) { if (_on.Count >= 200) return; _on[s] = f = []; } f.Add(face); if (f.Count > 1) return; } else { if (!_on.TryGetValue(s, out var f)) return; f.Remove(face); if (f.Count > 0) return; _on.Remove(s); } } seen(s, there);
        }
        public void Dispose() { lock (_on) { if (_off) return; _off = true; } _looks.TryRemove(_id, out _); foreach (var r in _refs) End(r); _refs.Clear(); }
    }
    /// <summary>Ended where its answers arrive, so none can come in the middle of it.</summary>
    static void End(nint r) => dispatch_sync_f(Queue.Value, r, &End_);
    [UnmanagedCallersOnly] static void End_(nint r) => DNSServiceRefDeallocate(r);
    static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0"); static string T(byte* p) => Marshal.PtrToStringUTF8((nint)p) ?? "";

    [UnmanagedCallersOnly]
    static void Came(nint r, uint flags, uint face, int error, byte* name, byte* type, byte* domain, nint ctx)
    {
        try { if (!_looks.TryGetValue(ctx, out var l)) return; if (error != 0) { l.Fail(error); return; } if (Read(T(name), T(type), T(domain)) is { } s) l.Tell(s, face, (flags & 2) != 0); } catch (Exception e) { Log.Note("Nearby: " + e.GetType().Name); } // (nothing may fly out into macOS)
    }
    internal static NearServer? Read(string name, string type, string domain) { type = type.TrimEnd('.'); return name.Length == 0 || !Types.Contains(type) ? null : new(name, type, domain); }
    /// <summary>A name as it's shown: one line, not endless, nothing invisible in it.</summary>
    internal static string Shown(string name) { var t = new string(name.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)).ToArray()).Trim(); return t.Length > 36 ? t[..35].TrimEnd() + "…" : t; }

    static nint Begin(NearServer s, nint id) { nint r; fixed (byte* n = Z(s.Name), t = Z(s.Type), d = Z(s.Domain)) if (DNSServiceResolve(&r, 0, Face, n, t, d, &Found, id) != 0) return 0; if (DNSServiceSetDispatchQueue(r, Queue.Value) == 0) return r; DNSServiceRefDeallocate(r); return 0; }
    [UnmanagedCallersOnly]
    static void Found(nint r, uint flags, uint face, int error, byte* full, byte* host, ushort port, ushort length, byte* txt, nint ctx)
    {
        try { if (_asks.TryGetValue(ctx, out var got) && _askedFor.TryGetValue(ctx, out var s)) got.TrySetResult(error != 0 ? null : Address(s.Type, T(host), (ushort)System.Net.IPAddress.NetworkToHostOrder((short)port), new ReadOnlySpan<byte>(txt, length))); } catch (Exception e) { Log.Note("Nearby: " + e.GetType().Name); }
    }
    /// <summary>"nas.local.", port 445 → "smb://nas.local". A folder the server names (WebDAV, NFS) goes along, a name or password never.</summary>
    internal static string? Address(string type, string host, ushort port, ReadOnlySpan<byte> txt)
    {
        host = host.TrimEnd('.'); if (host.Length == 0 || host.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_')) || port == 0) return null; string path = ""; for (int i = 0; i < txt.Length;) { int n = txt[i++]; if (n > txt.Length - i) break; var t = Encoding.UTF8.GetString(txt.Slice(i, n)); i += n; if (t.StartsWith("path=", StringComparison.OrdinalIgnoreCase)) path = t[5..]; }
        var (scheme, usual) = type switch { "_smb._tcp" => ("smb", 445), "_afpovertcp._tcp" => ("afp", 548), "_nfs._tcp" => ("nfs", 2049), "_webdavs._tcp" => ("https", 443), "_webdav._tcp" => ("http", 80), _ => ("ftp", 21) };
        if (path.Any(c => char.IsControl(c) || c is '?' or '#' or '\\')) path = ""; path = path.Trim('/'); return ServerAddress.Read($"{scheme}://{host}{(port == usual ? "" : ":" + port)}{(path.Length > 0 && scheme is not ("smb" or "afp" or "ftp") ? "/" + path : "")}").Url;
    }
    /// <summary>macOS has what is needed.</summary>
    internal static bool Works => NativeLibrary.TryLoad(Sys, out var h) && NativeLibrary.TryGetExport(h, "DNSServiceBrowse", out _) && NativeLibrary.TryGetExport(h, "DNSServiceResolve", out _);
}

public static partial class Nearby
{
    /// <summary>The address of one of them, asked when it was chosen. Null: it doesn't say (any more).</summary>
    public static async Task<string?> Where(NearServer s)
    {
        if (WhereStandIn is not null) return WhereStandIn(s); if (Mac.Quiet) return null; return await Ask(s).ConfigureAwait(false);
    }
    static async Task<string?> Ask(NearServer s)
    {
        var got = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously); var id = (nint)Interlocked.Increment(ref _next); _asks[id] = got; _askedFor[id] = s; nint r = Begin(s, id);
        try { return r == 0 ? null : await got.Task.WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false); } catch (TimeoutException) { return null; } finally { _asks.TryRemove(id, out _); _askedFor.TryRemove(id, out _); if (r != 0) End(r); }
    }
}
