using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Arctolite.Services;

/// <summary>
/// Small secrets (passwords, tokens, keys) in the Mac's login Keychain, one item per name, under the app's own service name.
/// Never in a file, never in the log. The checks give a stand-in; without one nothing is read or written while
/// <see cref="Mac.Quiet"/> is on. It can wait for the user (macOS may ask after an update): not on the UI thread.
/// </summary>
public static partial class Keychain
{
    const string Sec = "/System/Library/Frameworks/Security.framework/Security";
    [LibraryImport(Sec)] private static partial int SecItemCopyMatching(nint q, out nint r);
    [LibraryImport(Sec)] private static partial int SecItemAdd(nint q, nint r);
    [LibraryImport(Sec)] private static partial int SecItemUpdate(nint q, nint change);
    [LibraryImport(Sec)] private static partial int SecItemDelete(nint q);
    const int NotFound = -25300;

    /// <summary>For the off-screen checks: a dictionary instead of the Keychain ("service/name" to bytes).</summary>
    public static IDictionary<string, byte[]>? StandIn { get; set; }
    /// <summary>The Keychain didn't answer as hoped (macOS' number); 0 when all was well.</summary>
    public static int LastError { get; private set; }

    static nint K(string name) => NativeLibrary.TryLoad(Sec, out var l) && NativeLibrary.TryGetExport(l, name, out var p) ? Marshal.ReadIntPtr(p) : 0;
    /// <summary>The names this uses are there in this macOS (for a self-test; touches no item).</summary>
    public static bool Ready => new[] { "kSecClass", "kSecClassGenericPassword", "kSecAttrService", "kSecAttrAccount", "kSecAttrLabel", "kSecValueData", "kSecReturnData" }.All(n => K(n) != 0);

    static nint New() => Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionary"));
    static void Put(nint d, string key, nint v) => Mac.Send(d, Mac.S("setObject:forKey:"), v, K(key));
    static nint Query(string service, string name) { var d = New(); Put(d, "kSecClass", K("kSecClassGenericPassword")); Put(d, "kSecAttrService", Mac.Str(service)); Put(d, "kSecAttrAccount", Mac.Str(name)); return d; }

    /// <summary>The secret, or null when there's none (or macOS said no: see <see cref="LastError"/>).</summary>
    public static byte[]? Get(string service, string name)
    {
        LastError = 0; if (StandIn is { } s) lock (s) return s.TryGetValue(service + "/" + name, out var b) ? (byte[])b.Clone() : null; if (Mac.Quiet) return null;
        return Mac.Pool(() =>
        {
            var q = Query(service, name); Put(q, "kSecReturnData", Mac.Send(Mac.C("NSNumber"), Mac.S("numberWithBool:"), 1)); int e = SecItemCopyMatching(q, out var r);
            if (e != 0 || r == 0) { if (e != NotFound) { LastError = e; Log.Warn("The Keychain said " + e + " (reading)"); } return null; }
            var b = Mac.Bytes(r); Mac.Send(r, Mac.S("release")); return b;
        });
    }

    /// <summary>Keeps (or replaces) a secret. False when macOS refused.</summary>
    public static bool Set(string service, string name, byte[] secret, string? label = null)
    {
        LastError = 0; if (StandIn is { } s) { lock (s) s[service + "/" + name] = (byte[])secret.Clone(); return true; } if (Mac.Quiet) return false;
        return Mac.Pool(() =>
        {
            var change = New(); Put(change, "kSecValueData", Mac.Data(secret)); int e = SecItemUpdate(Query(service, name), change);
            if (e == NotFound) { var q = Query(service, name); Put(q, "kSecValueData", Mac.Data(secret)); if (label is not null) Put(q, "kSecAttrLabel", Mac.Str(label)); e = SecItemAdd(q, 0); }
            if (e != 0) { LastError = e; Log.Warn("The Keychain said " + e + " (keeping)"); } return e == 0;
        });
    }

    public static bool Delete(string service, string name)
    {
        LastError = 0; if (StandIn is { } s) { lock (s) s.Remove(service + "/" + name); return true; } if (Mac.Quiet) return false;
        return Mac.Pool(() => { int e = SecItemDelete(Query(service, name)); if (e != 0 && e != NotFound) { LastError = e; Log.Warn("The Keychain said " + e + " (removing)"); } return e is 0 or NotFound; });
    }
}

/// <summary>Touch ID, Apple Watch or the Mac's password, asked for by macOS itself (LocalAuthentication). The app never sees any of it.</summary>
public static class OwnerCheck
{
    const int OwnerAuthentication = 2; // Touch ID or watch, else the password
    /// <summary>For the checks: answers instead of macOS.</summary>
    public static Func<string, bool>? Answer { get; set; }

    static nint Context() { Mac.Load("LocalAuthentication"); var c = Mac.C("LAContext"); return c == 0 ? 0 : Mac.Send(Mac.Send(c, Mac.S("alloc")), Mac.S("init")); }

    /// <summary>Whether this Mac has a password (or Touch ID) to unlock with.</summary>
    public static unsafe bool Available()
    {
        if (Answer is not null) return true; if (Mac.Quiet) return false;
        return Mac.Pool(() => { var c = Context(); if (c == 0) return false; nint err = 0; bool ok = (byte)Mac.Send(c, Mac.S("canEvaluatePolicy:error:"), OwnerAuthentication, (nint)(&err)) != 0; Mac.Send(c, Mac.S("release")); return ok; });
    }

    // An Objective-C block by hand: a header, the function, a descriptor.
    [StructLayout(LayoutKind.Sequential)] struct Block { public nint Isa; public int Flags, Reserved; public nint Invoke, Descriptor; }
    [StructLayout(LayoutKind.Sequential)] struct Descriptor { public nuint Reserved, Size; }
    static unsafe Block* _block; static TaskCompletionSource<bool>? _waiting; static nint _context;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Replied(nint block, byte ok, nint error) => _waiting?.TrySetResult(ok != 0);

    /// <summary>macOS' own window ("Arctolite Notes is trying to …"). False when it was cancelled.</summary>
    public static async Task<bool> Ask(string reason)
    {
        if (Answer is { } a) return a(reason); if (Mac.Quiet || _waiting is { Task.IsCompleted: false }) return false;
        var t = _waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); Start(reason); bool ok = await t.Task; Mac.Send(_context, Mac.S("release")); _context = 0; return ok;
    }

    static unsafe void Start(string reason) => Mac.Pool(() =>
    {
        _context = Context();
        if (_block is null)
        {
            var d = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor)); d->Size = (nuint)sizeof(Block); _block = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block));
            _block->Isa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"); _block->Flags = 1 << 28; // a global block: never copied or freed
            _block->Invoke = (nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, void>)&Replied; _block->Descriptor = (nint)d;
        }
        Mac.Send(_context, Mac.S("evaluatePolicy:localizedReason:reply:"), OwnerAuthentication, Mac.Str(reason), (nint)_block); return 0;
    });
}
