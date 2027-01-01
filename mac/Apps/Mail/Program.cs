using Arctolite.UI;
using Arctolite.UI.Apps.Mail;
using Arctolite.UI.Apps.Notes;

namespace Arctolite;

static class Program
{
    internal static Window Window() => new MailWindow();
    /// <summary>.eml files opened from Finder or dropped on the Dock icon.</summary>
    internal static void Opened(IReadOnlyList<string> files) => MailApp.OpenFiles(files);

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--self-test", ..]) return SelfTest.Run(args.Length > 1 ? args[1] : Directory.CreateTempSubdirectory("arctolite-mail").FullName); // (never a window, whatever follows)
        // Nothing here asks macOS or the network for anything: accounts, watching and the hooks start once the window is open.
        MacApp.Settings = () => { if (MailApp.Main is { } w) { if (Linger.Hidden) Linger.Show(); w.Front(null); w.Go(w.ShowSettings()); } }; MacApp.Links = MailApp.OpenLink; MacApp.Reopened = () => { if (!Linger.Hidden) MailApp.Main?.Front(null); }; MacApp.Menus = MailWindow.FillMenuBar; Arctolite.Services.Notices.Start();
        var code = MacApp.Run("mail", args, Window, Opened); Outbox.Finish(); Drafts.Finish(); MailStore.Shared.Steps.Finish(); return code;
    }
}
