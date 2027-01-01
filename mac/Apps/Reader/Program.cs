using Arctolite.UI.Apps.Reader;

namespace Arctolite;

static class Program
{
    internal static Window Window() => new ReaderWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, _ => SelfCheck.Run([])) is { } code) return code;
        // Only what the app is called and what its menus do: nothing here asks macOS anything (that waits for the window).
        MacApp.Settings = () => ReaderApp.Front?.ShowSettings(); MacApp.Menus = m => ReaderApp.Bar.Fill(m); MacApp.Reopened = () => ReaderApp.Front?.BringForward();
        ReaderApp.Asked = args.FirstOrDefault(a => a.Contains("#page=", StringComparison.OrdinalIgnoreCase) && !File.Exists(a));
        return MacApp.Run("reader", args, Window, ReaderApp.OpenFiles);
    }
}
