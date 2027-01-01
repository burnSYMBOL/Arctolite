using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Player;

/// <summary>What Arctolite Player saves (settings.json in its data folder: the same settings as on Windows, with where you stopped in each video).</summary>
public static class PlayerApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("player");
    static readonly SharedFile<PlayerSettings> File_ = new(Info, "settings.json", p => SettingsSanitizer.Sanitize(new AppSettings { Player = p }));
    public static PlayerSettings Settings => File_.Value;
    public static void Save() => File_.Save();
    public static string DataDir => AppHost.DataDir(Info);
}
