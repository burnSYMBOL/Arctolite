using Arctolite.Services;
using Arctolite.UI.Apps.Podcasts;

namespace Arctolite;

static class Program
{
    static PodcastsWindow? _w;
    internal static Window Window() => _w = new PodcastsWindow(null);
    internal static void Answer(string id, string button) => _w?.NoticeAnswered(id, button);
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check", ..]) return SelfCheck.Run(args[1..]);
        Notices.Answered = Answer;
        Notices.Start(new NoticeKind("episode", new NoticeButton("play", "Play", true), new NoticeButton("queue", "Add to Up Next", true)));
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenuBar(m);
        int end = MacApp.Run("podcasts", args, Window, files => { foreach (var f in files) _w?.OpenArg(f); });
        Notices.Finish(); return end;
    }
}
