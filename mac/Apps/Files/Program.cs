using Arctolite.Files;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

static class Program
{
    internal static Window Window() => new FilesWindow();
    [STAThread]
    static int Main(string[] args)
    {
        // Files that are only in iCloud stay there: nothing here downloads one just by looking at it (copying and opening do).
        Disk.NeverFetch(); if (args is ["--check", ..]) return SelfCheck.Run();
        MacApp.Settings = () => FilesWindow.Front?.ShowSettings(); MacApp.Menus = m => FilesWindow.Newest?.FillMenuBar(m); MacApp.Reopened = () => FilesWindow.Front?.Activate(); return MacApp.Run("files", args, Window, l => FilesWindow.Front?.OpenPaths(l));
    }
}
