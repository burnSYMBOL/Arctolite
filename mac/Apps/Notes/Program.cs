using Arctolite.UI.Apps.Notes;

namespace Arctolite;

static class Program
{
    internal static Window Window() { var w = NotesApp.Start(); w.Opened += (_, _) => NotesApp.ShowRest(); return w; }
    /// <summary>Files and folders opened from Finder or dropped on the Dock icon.</summary>
    internal static void Opened(IReadOnlyList<string> files) => NotesApp.OpenFiles(files);

    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, SelfTest.Run) is { } code) return code;
        MacApp.Settings = () => { if (NotesApp.LastActive is { } w) w.Go(w.ShowSettings()); };
        MacApp.Menus = NotesWindow.FillMenuBar;
        return MacApp.Run("notes", args, Window, Opened);
    }
}
