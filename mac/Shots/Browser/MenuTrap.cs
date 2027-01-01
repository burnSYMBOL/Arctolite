using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite.Checks;

/// <summary>A right click in a page whose menu is caught before macOS would show it: what stands in it, and doing one of its entries.</summary>
static unsafe class MenuTrap
{
    [DllImport("/usr/lib/libobjc.A.dylib")] static extern nint class_getInstanceMethod(nint c, nint sel); [DllImport("/usr/lib/libobjc.A.dylib")] static extern nint class_getClassMethod(nint c, nint sel); [DllImport("/usr/lib/libobjc.A.dylib")] static extern nint method_setImplementation(nint m, nint imp);
    static bool _set; static nint _menu; public static List<string> Titles { get; } = [];
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Class(nint self, nint sel, nint menu, nint e, nint view) => Take(menu);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static byte Instance(nint self, nint sel, nint item, double x, double y, nint view) { Take(self); return 0; }
    static void Take(nint menu) { _menu = Mac.Send(menu, Mac.S("retain")); Titles.Clear(); Each(menu, (i, t) => { Titles.Add(t); return false; }); }
    static bool Each(nint menu, Func<nint, string, bool> f) { var l = Mac.Send(menu, Mac.S("itemArray")); long n = Mac.Send(l, Mac.S("count")); for (long k = 0; k < n; k++) { var i = Mac.Send(l, Mac.S("objectAtIndex:"), (nint)k); if (f(i, Mac.Text(Mac.Send(i, Mac.S("title"))))) return true; var s = Mac.Send(i, Mac.S("submenu")); if (s != 0 && Each(s, f)) return true; } return false; }
    public static void Set()
    {
        if (_set) return; _set = true; Mac.Load("AppKit"); var c = Mac.C("NSMenu"); foreach (var s in new[] { "popUpContextMenu:withEvent:forView:" }) { var m = class_getClassMethod(c, Mac.S(s)); if (m != 0) method_setImplementation(m, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, void>)&Class); }
        var p = class_getInstanceMethod(c, Mac.S("popUpMenuPositioningItem:atLocation:inView:")); if (p != 0) method_setImplementation(p, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, double, double, nint, byte>)&Instance);
    }
    public static bool Choose(string title) => _menu != 0 && Each(_menu, (i, t) => { if (t != title) return false; Mac.Send(Mac.Send(i, Mac.S("target")), Mac.Send(i, Mac.S("action")), i); return true; });
}
