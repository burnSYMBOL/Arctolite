using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI.Apps.Translate;

static partial class MacParts
{
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void SendShow(nint o, nint s, Box r, nint view, nint edge);
    struct Box { public double X, Y, W, H; }
    static nint _picker;
    /// <summary>Opens macOS' own share menu under a control; false when it can't (the caller copies instead).</summary>
    public static bool Share(Control at, string text)
    {
        if (Mac.Quiet || TopLevel.GetTopLevel(at) is not { } top || top.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: not 0 } h) return false; var p = at.TranslatePoint(default, top) ?? default;
        return Mac.Pool(() =>
        {
            Mac.Load("AppKit"); var items = Mac.Send(Mac.C("NSArray"), Mac.S("arrayWithObject:"), Mac.Str(text));
            if (_picker != 0) Mac.Send(_picker, Mac.S("release")); _picker = Mac.Send(Mac.Send(Mac.C("NSSharingServicePicker"), Mac.S("alloc")), Mac.S("initWithItems:"), items); if (_picker == 0) return false;
            // AppKit counts from the bottom unless the view is flipped.
            bool flipped = (byte)Mac.Send(h.NSView, Mac.S("isFlipped")) != 0; double y = flipped ? p.Y : top.Bounds.Height - p.Y - at.Bounds.Height; SendShow(_picker, Mac.S("showRelativeToRect:ofView:preferredEdge:"), new Box { X = p.X, Y = y, W = at.Bounds.Width, H = at.Bounds.Height }, h.NSView, flipped ? 1 : 3); return true;
        });
    }
}
