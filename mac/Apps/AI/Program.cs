using Arctolite.UI.Apps.AI;

namespace Arctolite;

static class Program
{
    internal static Window Window() => AIApp.MakeWindow();
    [STAThread]
    static int Main(string[] args)
    {
        MacSpeech.More = NaturalVoices.Here; MacSpeech.Maker = NaturalVoices.Speak;
        if (args is ["--self-test", var folder, ..]) return SelfTest.Run(folder, args.ElementAtOrDefault(2));
        MacApp.Settings = () => AIApp.Window?.OpenSettings();
        MacApp.Menus = m => AIApp.Window?.FillMenuBar(m);
        MacApp.Links = a => AIApp.Window?.TakeLink(a);
        MacApp.Reopened = AIApp.ShowWindow;
        int code = MacApp.Run("ai", args, Window, files => AIApp.Window?.OpenFiles(files)); NaturalVoices.Close(); return code;
    }
}
