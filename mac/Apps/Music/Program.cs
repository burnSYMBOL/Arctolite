using Arctolite.UI.Apps.Music;

namespace Arctolite;

static class Program
{
    static MusicWindow? _w;
    internal static Window Window() => _w = new MusicWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check", ..]) { if (args is [_, var folder] && Directory.Exists(folder)) return Check.Run(folder); Console.Error.WriteLine("Use: --check <a folder with songs>"); return 2; } // (never the real window)
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenuBar(m);
        return MacApp.Run("music", args, Window, files => _w?.OpenFilesFromFinder(files));
    }
}
