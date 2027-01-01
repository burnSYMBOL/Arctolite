using System.Runtime.InteropServices;
using Arctolite.Services;
using Arctolite.UI;
using Avalonia.Platform;

namespace Arctolite.Files;

/// <summary>
/// macOS' own Quick Look view inside the window: films and sound with their controls, PDFs and office documents to the last
/// page, 3D things. Everything stays on this Mac.
/// </summary>
public sealed unsafe partial class LiveLook(string path) : NativeControlHost
{
    struct Box { public double X, Y, W, H; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint Init(nint o, nint s, Box r, nint style);
    static readonly HashSet<string> More = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pages", ".numbers", ".key", ".rtf", ".rtfd", ".odt", ".ods", ".odp", ".usdz", ".usd", ".stl", ".obj", ".dae", ".ics", ".vcf", ".eml", ".webarchive", ".mid", ".caf", ".ttf", ".otf" };
    /// <summary>Is shown better live than as a picture.</summary>
    public static bool Fits(string ext) => Kinds.Film(ext) && ext is not (".mkv" or ".webm" or ".flv" or ".wmv" or ".avi") || Kinds.Sound(ext) && ext is not (".ogg" or ".opus" or ".wma") || More.Contains(ext);
    public static bool Possible => !MacApp.Headless && !Mac.Quiet;

    /// <summary>Makes the view for a file; 0 when macOS can't. UI thread only.</summary>
    internal static nint Make(string path) => Mac.Pool(() =>
    {
        Mac.Load("AppKit"); Mac.Load("Quartz"); var c = Mac.C("QLPreviewView"); if (c == 0) return 0; var v = Init(Mac.Send(c, Mac.S("alloc")), Mac.S("initWithFrame:style:"), new Box { W = 400, H = 300 }, 0); if (v == 0) return 0;
        Mac.Send(v, Mac.S("setShouldCloseWithWindow:"), 0); Mac.Send(v, Mac.S("setAutostarts:"), 1); Mac.Send(v, Mac.S("setPreviewItem:"), Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(path))); return v;
    });
    internal static bool Has(nint view) => view != 0 && Mac.Send(view, Mac.S("previewItem")) != 0;
    /// <summary>Stops whatever plays and lets the view go.</summary>
    internal static void Drop(nint view) { if (view != 0) Mac.Pool(() => { Mac.Send(view, Mac.S("close")); Mac.Send(view, Mac.S("release")); return 0; }); }

    nint _view;
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) { _view = Make(path); return _view == 0 ? base.CreateNativeControlCore(parent) : new PlatformHandle(_view, "NSView"); }
    protected override void DestroyNativeControlCore(IPlatformHandle control) { if (_view == 0) { base.DestroyNativeControlCore(control); return; } var v = _view; _view = 0; Drop(v); }
}
