using Arctolite.UI.Photos;

namespace Arctolite;

static class Program
{
    static PhotosWindow? _w;
    internal static Window Window() => _w = new PhotosWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--check")) return SelfCheck.Run();
        // Files that are only in iCloud stay there: nothing here downloads one just by looking at it.
        Cloud.NeverFetch();
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenuBar(m);
        return MacApp.Run("photos", args, Window, files => _w?.OpenFiles(files));
    }
}
