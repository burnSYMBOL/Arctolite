using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI;

/// <summary>macOS' own share menu (AirDrop, Messages, Mail, Notes…) for files, text and web addresses.</summary>
public static partial class ShareMenu
{
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void SendShow(nint o, nint s, Box r, nint view, nint edge);
    struct Box { public double X, Y, W, H; }
    static nint _picker;
    /// <summary>The checks' own: gets what would be shared (files, then text, then address).</summary>
    public static Func<IReadOnlyList<string>, bool>? StandIn { get; set; }

    public static bool Files(Control at, IReadOnlyList<string> files) => Show(at, files, null, null);
    public static bool Text(Control at, string text) => Show(at, [], text, null);
    /// <param name="text">What goes with the address, such as its title.</param>
    public static bool Address(Control at, string url, string? text = null) => Show(at, [], text, url);

    /// <summary>Opens it beside a control (when that is a window: at the pointer). False when it can't: copy instead, and say so.</summary>
    public static bool Show(Control at, IReadOnlyList<string> files, string? text, string? url)
    {
        if (files.Count == 0 && string.IsNullOrEmpty(text) && string.IsNullOrEmpty(url)) return false;
        if (StandIn is { } s) return s([.. files, .. new[] { text, url }.OfType<string>()]);
        if (Mac.Quiet || TopLevel.GetTopLevel(at) is not { } top || top.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: not 0 } h) return false;
        var r = at is Window w ? new Rect(MacApp.Pointer(w), new Size(1, 1)) : new Rect(at.TranslatePoint(default, top) ?? default, at.Bounds.Size);
        return Mac.Pool(() =>
        {
            Mac.Load("AppKit"); var items = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); void Add(nint o) { if (o != 0) Mac.Send(items, Mac.S("addObject:"), o); }
            foreach (var f in files) Add(Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(f)));
            if (!string.IsNullOrEmpty(text)) Add(Mac.Str(text)); if (!string.IsNullOrEmpty(url)) Add(Mac.Send(Mac.C("NSURL"), Mac.S("URLWithString:"), Mac.Str(url)));
            if (_picker != 0) Mac.Send(_picker, Mac.S("release")); _picker = Mac.Send(Mac.Send(Mac.C("NSSharingServicePicker"), Mac.S("alloc")), Mac.S("initWithItems:"), items); if (_picker == 0) return false;
            // AppKit counts from the bottom unless the view is flipped.
            bool flipped = (byte)Mac.Send(h.NSView, Mac.S("isFlipped")) != 0; double y = flipped ? r.Y : top.Bounds.Height - r.Bottom;
            SendShow(_picker, Mac.S("showRelativeToRect:ofView:preferredEdge:"), new Box { X = r.X, Y = y, W = Math.Max(1, r.Width), H = Math.Max(1, r.Height) }, h.NSView, flipped ? 3 : 1); return true;
        });
    }
}
