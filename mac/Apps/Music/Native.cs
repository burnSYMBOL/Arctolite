using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>What the Kit's <see cref="Mac"/> doesn't have yet of Objective-C: more kinds of messages, blocks (callbacks) and notifications.</summary>
static unsafe partial class Native
{
    const string Objc = "/usr/lib/libobjc.A.dylib";
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial double GetD(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial float GetF(nint o, nint s);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendDU(nint o, nint s, double a, uint b);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendPU(nint o, nint s, nint a, uint b);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendPUP(nint o, nint s, nint a, uint b, nint c);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendUP(nint o, nint s, uint a, nint b, nint c);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send4(nint o, nint s, nint a, nint b, nint c, nint d);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Offline(nint o, nint s, nint mode, nint format, uint frames, nint error);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial void Segment(nint o, nint s, nint file, long from, uint frames, nint at, nint kind, nint block);
    [LibraryImport("/usr/lib/libSystem.B.dylib", StringMarshalling = StringMarshalling.Utf8)] public static partial int setenv(string name, string value, int overwrite);
    public static bool Yes(nint v) => (byte)v != 0;
    public static nint New(string cls) => Mac.Send(Mac.Send(Mac.C(cls), Mac.S("alloc")), Mac.S("init"));
    public static void Release(nint o) { if (o != 0) Mac.Send(o, Mac.S("release")); }
    public static string Why(nint error) => error == 0 ? "unknown reason" : Mac.Text(Mac.Send(error, Mac.S("localizedDescription")));

    // A block is a small struct Objective-C calls through; ours are "global" ones (never copied or freed by the runtime) with a number of our own at the end.
    [StructLayout(LayoutKind.Sequential)] struct Block { public nint Isa; public int Flags, Reserved; public nint Invoke, About; public long Tag; }
    static readonly nint Global = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"), About = MakeAbout();
    static nint MakeAbout() { var p = (nint*)NativeMemory.AllocZeroed(16); p[1] = sizeof(Block); return (nint)p; }
    /// <summary>A block calling <paramref name="function"/> (an unmanaged one whose first argument is the block). It is never freed: 40 bytes, one per song played.</summary>
    public static nint MakeBlock(nint function, long tag = 0) { var b = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block)); b->Isa = Global; b->Flags = 1 << 28; b->Invoke = function; b->About = About; b->Tag = tag; return (nint)b; }
    public static long TagOf(nint block) => ((Block*)block)->Tag;

    static readonly List<Action> Heard = new();
    /// <summary>Runs <paramref name="act"/> (on any thread) whenever macOS posts a notification about <paramref name="about"/>. The returned token stops it.</summary>
    public static nint Listen(string name, nint about, Action act) => Mac.Pool(() =>
    {
        int n; lock (Heard) { n = Heard.Count; Heard.Add(act); }
        return Mac.Send(Send4(Mac.Send(Mac.C("NSNotificationCenter"), Mac.S("defaultCenter")), Mac.S("addObserverForName:object:queue:usingBlock:"), Mac.Str(name), about, 0, MakeBlock((nint)(delegate* unmanaged<nint, nint, void>)&OnHeard, n)), Mac.S("retain"));
    });
    public static void Unlisten(nint token) { if (token != 0) Mac.Pool(() => { Mac.Send(Mac.Send(Mac.C("NSNotificationCenter"), Mac.S("defaultCenter")), Mac.S("removeObserver:"), token); Release(token); return 0; }); }
    [UnmanagedCallersOnly] static void OnHeard(nint block, nint note) { Action a; lock (Heard) a = Heard[(int)TagOf(block)]; try { a(); } catch (Exception e) { Log.Error("Notification", e); } }
}
