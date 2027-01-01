using Arctolite.UI.Apps.Maps;

namespace Arctolite;

static class Program
{
    static MapsWindow? _w;
    internal static Window Window() => _w = new MapsWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, SelfTest.Run) is { } code) return code;
        // (Only names of things to do later: whatever may answer on another thread starts with the window, never here.)
        MacApp.Settings = () => _w?.ShowSettings(); MacApp.Menus = m => MapsWindow.FillMenuBar(m, () => _w); MacApp.Links = a => _w?.FromOutside(a); MacApp.Reopened = () => _w?.BringForward();
        return MacApp.Run("maps", args, Window, f => _ = _w?.OfferImport(f[0]));
    }
}
