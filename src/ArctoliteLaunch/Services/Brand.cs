namespace Arctolite.Services;

/// <summary>
/// The app's name and ids. Arctolite 3.0 is one exe, Arctolite.exe, with every Arctolite app built in (it was called
/// Arctolite Launch, ArctoliteLaunch.exe, up to 2.5). The id stays "ArctoliteLaunch": the data folder
/// (%LOCALAPPDATA%\ArctoliteLaunch), install folder, single-instance lock, taskbar identity and registry entries all
/// keep it, so settings, pins and notifications carry over.
/// </summary>
public static class Brand
{
    /// <summary>The name people see: window titles, tray, notifications, shortcuts, Apps &amp; features.</summary>
    public const string Name = "Arctolite";
    /// <summary>The id of the data and install folders, the single-instance lock, the AppUserModelID and registry entries.</summary>
    public const string Id = "ArctoliteLaunch";
    /// <summary>The exe's name (without .exe).</summary>
    public const string ExeName = Arctolite.Core.Install.ExeNames.Current;
    /// <summary>The exe's name up to 2.5 (ArctoliteLaunch.exe), replaced when 3.0 is opened.</summary>
    public const string OldExeName = Arctolite.Core.Install.ExeNames.OldLauncher;
    /// <summary>The name before that (LaunchGlass): its old data, install folder and registry entries.</summary>
    public const string LegacyId = "LaunchGlass";
    /// <summary>Always false since 3.0 (Arctolite Home is gone); kept so older code paths read clearly.</summary>
    public const bool IsHome = false;
    /// <summary>The Arctolite apps (Files, Player, Photos, Browser and the rest) are always built in since 3.0.</summary>
    public const bool HasCompanions = true;
}
