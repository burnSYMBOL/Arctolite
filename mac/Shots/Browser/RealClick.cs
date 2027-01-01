using System.Runtime.InteropServices;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite.Checks;

/// <summary>A click WebKit takes for a person's (<c>isTrusted</c>): the page's view gets macOS' own mouse events in a window that is never shown.</summary>
static class RealClick
{
    [StructLayout(LayoutKind.Sequential)] struct R { public double X, Y, W, H; }
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern nint Window(nint o, nint sel, R r, nuint style, nuint backing, byte defer);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern nint Event(nint cls, nint sel, nuint type, double x, double y, nuint mods, double time, nint window, nint context, nint number, nint clicks, float pressure);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern nint KeyEvent(nint cls, nint sel, nuint type, double x, double y, nuint mods, double time, nint window, nint context, nint chars, nint plain, byte repeat, ushort code);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern R Frame(nint o, nint sel);
    static readonly Dictionary<nint, nint> Windows = new();
    static nint For(nint view)
    {
        if (Windows.TryGetValue(view, out var w)) return w; Mac.Load("AppKit"); Mac.Send(Mac.C("NSApplication"), Mac.S("sharedApplication")); var f = Frame(view, Mac.S("frame")); w = Window(Mac.Send(Mac.C("NSWindow"), Mac.S("alloc")), Mac.S("initWithContentRect:styleMask:backing:defer:"), new R { W = f.W, H = f.H }, 0, 2, 1);
        Mac.Send(Mac.Send(w, Mac.S("contentView")), Mac.S("addSubview:"), view); Mac.Send(w, Mac.S("makeFirstResponder:"), view); return Windows[view] = w;
    }
    /// <summary>At a point of the page (CSS pixels, from the top left).</summary>
    public static void At(WebPane p, double x, double y)
    {
        var v = p.Handle; var w = For(v); var h = Frame(v, Mac.S("frame")).H; double t = Environment.TickCount64 / 1000.0; foreach (var (type, sel) in new[] { (1u, "mouseDown:"), (2u, "mouseUp:") }) { var e = Event(Mac.C("NSEvent"), Mac.S("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), type, x, h - y, 0, t, Mac.Send(w, Mac.S("windowNumber")), 0, 1, 1, type == 1 ? 1 : 0); Mac.Send(v, Mac.S(sel), e); }
    }
    /// <summary>A right click (see <see cref="MenuTrap"/>).</summary>
    public static void Right(WebPane p, double x, double y) { MenuTrap.Set(); var v = p.Handle; var w = For(v); var h = Frame(v, Mac.S("frame")).H; foreach (var (type, sel) in new[] { (3u, "rightMouseDown:"), (4u, "rightMouseUp:") }) Mac.Send(v, Mac.S(sel), Event(Mac.C("NSEvent"), Mac.S("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"), type, x, h - y, 0, Environment.TickCount64 / 1000.0, Mac.Send(w, Mac.S("windowNumber")), 0, 1, 1, type == 3 ? 1 : 0)); }
    public static void Key(WebPane p, string chars, ushort code)
    {
        var v = p.Handle; var w = For(v); foreach (var (type, sel) in new[] { (10u, "keyDown:"), (11u, "keyUp:") }) Mac.Send(v, Mac.S(sel), KeyEvent(Mac.C("NSEvent"), Mac.S("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"), type, 0, 0, 0, Environment.TickCount64 / 1000.0, Mac.Send(w, Mac.S("windowNumber")), 0, Mac.Str(chars), Mac.Str(chars), 0, code));
    }
}
