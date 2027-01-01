using Arctolite.Services;
using Arctolite.UI.Apps.Weather;

namespace Arctolite;

static class Program
{
    static WeatherWindow? _w;
    // (Notifications are listened for once the app runs, never before: an answer could come on another thread.)
    internal static Window Window() { Notices.Answered = (_, _) => _w?.ShowHome(); Notices.Start(); return _w = new WeatherWindow(); }
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, _ => SelfTest.Run()) is { } code) return code;
        MacApp.Settings = () => _w?.ShowSettings(); MacApp.Menus = m => _w?.Bar.Fill(m);
        return MacApp.Run("weather", args, Window);
    }
}
