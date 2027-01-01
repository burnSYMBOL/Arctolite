using Arctolite.UI.Apps.Translate;

namespace Arctolite;

static class Program
{
    static TranslateWindow? _w;
    internal static Window Window() => _w = new TranslateWindow();
    internal static void Open(IReadOnlyList<string> files) { if (files.Count > 0) _w?.OpenFile(files[0]); }

    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, _ => SelfTest.Run()) is { } code) return code;
        MacApp.Settings = () => _w?.ShowSettings(); MacApp.Menus = m => _w?.Bar.Fill(m);
        return MacApp.Run("translate", args, Window, Open);
    }
}
