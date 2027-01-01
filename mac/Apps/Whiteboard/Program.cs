using Arctolite.UI.Whiteboard;

namespace Arctolite;

static class Program
{
    internal static Window Window() => WhiteboardApp.First();
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check", ..]) return SelfCheck.Run(args[1..]);
        MacApp.Settings = () => WhiteboardApp.Front?.ShowSettings();
        MacApp.Menus = WhiteboardApp.FillMenus;
        return MacApp.Run("whiteboard", args, Window, WhiteboardApp.OpenFiles);
    }
}
