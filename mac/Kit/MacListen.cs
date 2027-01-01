using System.Runtime.InteropServices;

namespace Arctolite.Services;

/// <summary>Being told things by macOS (its notification centres and completion blocks), so nothing has to ask over and over; and holding off App Nap or sleep.</summary>
public static unsafe partial class Mac
{
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint Send(nint o, nint s, nint a, nint b, nint c, nint d);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial nint SendDb(nint o, nint s, double a, nint b);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")] public static partial double SendGetD(nint o, nint s);
    [StructLayout(LayoutKind.Sequential)] struct BlockData { public nint Isa; public int Flags, Reserved; public nint Invoke, About; public long Tag; }
    static nint _blockIsa, _blockAbout;
    /// <summary>A block for macOS to call: <paramref name="function"/> gets the block itself first, then its arguments. Never freed: make one and keep it, or few.</summary>
    public static nint Block(nint function, long tag = 0)
    {
        if (_blockIsa == 0) { var p = (nint*)NativeMemory.AllocZeroed(16); p[1] = sizeof(BlockData); _blockAbout = (nint)p; _blockIsa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"); }
        var b = (BlockData*)NativeMemory.AllocZeroed((nuint)sizeof(BlockData)); b->Isa = _blockIsa; b->Flags = 1 << 28; b->Invoke = function; b->About = _blockAbout; b->Tag = tag; return (nint)b;
    }
    public static long BlockTag(nint block) => ((BlockData*)block)->Tag;

    static readonly List<Action> Heard = []; static readonly Lock HeardGate = new();
    [UnmanagedCallersOnly] static void OnHeard(nint block, nint note) { try { Action a; lock (HeardGate) a = Heard[(int)BlockTag(block)]; a(); } catch (Exception e) { Log.Warn("Heard: " + e.Message); } }
    /// <summary>Runs <paramref name="act"/> (on whatever thread macOS uses) whenever a notification is posted. For things that last as long as the app or a window.</summary>
    public static nint Listen(string name, nint about, Action act, nint center = 0) => Pool(() =>
    {
        int n; lock (HeardGate) { n = Heard.Count; Heard.Add(act); } if (center == 0) center = Send(C("NSNotificationCenter"), S("defaultCenter"));
        return Send(Send(center, S("addObserverForName:object:queue:usingBlock:"), Str(name), about, 0, Block((nint)(delegate* unmanaged<nint, nint, void>)&OnHeard, n)), S("retain"));
    });
    public static void Unlisten(nint token) { if (token != 0) Pool(() => { Send(Send(C("NSNotificationCenter"), S("defaultCenter")), S("removeObserver:"), token); Send(token, S("release")); return 0; }); }

    static Action? _woke;
    /// <summary>The Mac woke up, its clock was set or its time zone changed (on the UI thread): whatever waits for a time has to look again.</summary>
    public static event Action? Woke
    {
        add { if (_woke is null && !Quiet) { Load("AppKit"); void Tell() => Dispatcher.UIThread.Post(() => _woke?.Invoke()); Listen("NSWorkspaceDidWakeNotification", 0, Tell, Send(Send(C("NSWorkspace"), S("sharedWorkspace")), S("notificationCenter"))); Listen("NSSystemClockDidChangeNotification", 0, Tell); Listen("NSSystemTimeZoneDidChangeNotification", 0, () => { TimeZoneInfo.ClearCachedData(); Tell(); }); } _woke += value; }
        remove => _woke -= value;
    }
    /// <summary>For the checks: as if the Mac had just woken up.</summary>
    internal static void PretendWoke() => _woke?.Invoke();

    public enum Stay { Nothing, OnTime, Awake }
    static nint _activity; public static Stay Staying { get; private set; }
    /// <summary>OnTime: macOS doesn't slow the app's timers down while it's in the background. Awake: the Mac and its screen don't go to sleep by themselves either.</summary>
    public static void StayUp(Stay what, string why)
    {
        if (what == Staying) return; Staying = what; if (Quiet) return;
        Pool(() =>
        {
            var info = Send(C("NSProcessInfo"), S("processInfo")); if (_activity != 0) { Send(info, S("endActivity:"), _activity); Send(_activity, S("release")); _activity = 0; } if (what == Stay.Nothing) return 0;
            const long OnTime = 0x00EFFFFF | 0xFF00000000, Awake = 1L << 20 | 1L << 40; _activity = Send(Send(info, S("beginActivityWithOptions:reason:"), (nint)(what == Stay.Awake ? OnTime | Awake : OnTime), Str(why)), S("retain")); return 0;
        });
    }
}
