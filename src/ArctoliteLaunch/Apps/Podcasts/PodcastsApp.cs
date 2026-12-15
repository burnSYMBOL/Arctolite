using System.Windows;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>Arctolite Podcasts: one window. A feed address opens that show; an .opml file is imported.</summary>
public static class PodcastsApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("podcasts");
    static PodcastsWindow? _window;

    /// <summary>Opens a window (the argument is a file, address or nothing).</summary>
    public static void Open(string? arg)
    {
        if (_window is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            if (arg is not null) w.OpenArg(arg);
            return;
        }
        _window = new PodcastsWindow(arg);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }
}
