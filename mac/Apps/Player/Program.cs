using Arctolite.UI.Player;

namespace Arctolite;

static class Program
{
    static PlayerWindow? _w;
    internal static Window Window() => _w = new PlayerWindow(PlayerApp.Settings);
    /// <summary>Files from Finder, the Dock or the command line.</summary>
    internal static void Open(IReadOnlyList<string> files) => _w?.OpenFromOutside(files);
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check", ..]) return SelfCheck.Run(args[1..]);
        MacApp.Settings = () => _ = _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenus(m);
        int code = MacApp.Run("player", args, Window, Open);
        PlayerWindow.WaitForCleanup(TimeSpan.FromSeconds(3));
        return code;
    }
}
