using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>Touch ID, Apple Watch or the Mac's password, asked for by macOS itself (LocalAuthentication). The app never sees any of it.</summary>
internal static class MacLock
{
    const int OwnerAuthentication = 2; // Touch ID or watch, else the password
    /// <summary>For the checks: answers instead of macOS.</summary>
    internal static Func<string, bool>? Answer { get; set; }

    static nint Context() { Mac.Load("LocalAuthentication"); var c = Mac.C("LAContext"); return c == 0 ? 0 : Mac.Send(Mac.Send(c, Mac.S("alloc")), Mac.S("init")); }

    /// <summary>Whether this Mac has a password (or Touch ID) to unlock with.</summary>
    public static unsafe bool Available()
    {
        if (Answer is not null) return true;
        return Mac.Pool(() => { var c = Context(); if (c == 0) return false; nint err = 0; bool ok = (byte)Mac.Send(c, Mac.S("canEvaluatePolicy:error:"), OwnerAuthentication, (nint)(&err)) != 0; Mac.Send(c, Mac.S("release")); return ok; });
    }

    // An Objective-C block by hand: a header, the function, a descriptor.
    [StructLayout(LayoutKind.Sequential)] struct Block { public nint Isa; public int Flags, Reserved; public nint Invoke, Descriptor; }
    [StructLayout(LayoutKind.Sequential)] struct Descriptor { public nuint Reserved, Size; }
    static unsafe Block* _block; static TaskCompletionSource<bool>? _waiting; static nint _context;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Replied(nint block, byte ok, nint error) => _waiting?.TrySetResult(ok != 0);

    /// <summary>macOS' own unlock window ("Arctolite AI wants to …"). False when it was cancelled.</summary>
    public static async Task<bool> Ask(string reason)
    {
        if (Answer is { } a) return a(reason);
        if (_waiting is { Task.IsCompleted: false }) return false;
        var t = _waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Start(reason);
        bool ok = await t.Task; Mac.Send(_context, Mac.S("release")); _context = 0; return ok;
    }

    static unsafe void Start(string reason)
    {
        Mac.Pool(() =>
        {
            _context = Context();
            if (_block is null)
            {
                var d = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor)); d->Size = (nuint)sizeof(Block);
                _block = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block));
                _block->Isa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"); _block->Flags = 1 << 28; // a global block: never copied or freed
                _block->Invoke = (nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, void>)&Replied; _block->Descriptor = (nint)d;
            }
            Mac.Send(_context, Mac.S("evaluatePolicy:localizedReason:reply:"), OwnerAuthentication, Mac.Str(reason), (nint)_block); return 0;
        });
    }
}
