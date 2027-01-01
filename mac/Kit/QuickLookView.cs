using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI;

/// <summary>
/// macOS' own Quick Look view of a file, inside the window: PDFs and office documents to the last page, films and sound with
/// their controls. Not in the checks (<see cref="Possible"/>): the app shows something else there.
/// </summary>
public sealed partial class QuickLookView(string path) : NativeControlHost
{
    struct Box { public double X, Y, W, H; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint Init(nint o, nint s, Box r, nint style);
    public static bool Possible => !MacApp.Headless && !Mac.Quiet;
    static nint Make(string path) => Mac.Pool(() =>
    {
        Mac.Load("AppKit"); Mac.Load("Quartz"); var c = Mac.C("QLPreviewView"); if (c == 0) return 0; var v = Init(Mac.Send(c, Mac.S("alloc")), Mac.S("initWithFrame:style:"), new Box { W = 400, H = 300 }, 0); if (v == 0) return 0;
        Mac.Send(v, Mac.S("setShouldCloseWithWindow:"), 0); Mac.Send(v, Mac.S("setAutostarts:"), 0); Mac.Send(v, Mac.S("setPreviewItem:"), Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(path))); return v;
    });
    static void Drop(nint v) { if (v != 0) Mac.Pool(() => { Mac.Send(v, Mac.S("close")); Mac.Send(v, Mac.S("release")); return 0; }); }
    /// <summary>For a program's self-check, without a window: the view can be made and takes a file. UI thread only.</summary>
    public static bool Check(string path) { var v = Make(path); try { return v != 0 && Mac.Send(v, Mac.S("previewItem")) != 0; } finally { Drop(v); } }

    nint _view;
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) { _view = Make(path); return _view == 0 ? base.CreateNativeControlCore(parent) : new PlatformHandle(_view, "NSView"); }
    protected override void DestroyNativeControlCore(IPlatformHandle control) { if (_view == 0) { base.DestroyNativeControlCore(control); return; } var v = _view; _view = 0; Drop(v); }
}
