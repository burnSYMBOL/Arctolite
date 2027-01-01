using Arctolite.UI.Apps.Memos;

namespace Arctolite;

static class Program
{
    static MemosWindow? _w;
    internal static Window Window() => _w = new MemosWindow(null);
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--check")) return SelfCheck.Run();
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenuBar(m);
        return MacApp.Run("memos", args, Window, files => { foreach (var f in files) _w?.Import(f); });
    }
}
