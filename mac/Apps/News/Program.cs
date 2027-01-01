using Arctolite.UI.Apps.News;

namespace Arctolite;

static class Program
{
    static NewsWindow? _w;
    internal static Window Window() => _w = new NewsWindow();
    /// <summary>Subscription lists and saved feeds opened from Finder.</summary>
    internal static void Opened(IReadOnlyList<string> files) => _w?.OpenFiles(files);

    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, SelfTest.Run) is { } code) return code;
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Links = a => _w?.OpenLink(a);
        MacApp.Menus = m => _w?.FillMenuBar(m);
        return MacApp.Run("news", args, Window, Opened);
    }
}
