using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Arctolite.Core.Install;

namespace Arctolite.Services;

/// <summary>Where Arctolite keeps its files. Portable mode keeps everything next to the exe.</summary>
public static class Storage
{
    public static string ExePath { get; } = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, $"{Brand.ExeName}.exe");
    public static string ExeDir { get; } = Path.GetDirectoryName(ExePath)!;

    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// Why this copy is portable (<see cref="PortableMode.Detect"/>): a "portable.txt" (or the older "ArctoliteLaunch.portable")
    /// marker beside the exe, an ArctoliteLaunchData folder already there, or "portable" in the exe's name. The installed
    /// copy is never portable.
    /// </summary>
    public static PortableTrigger PortableReason { get; } =
        PortableMode.Detect(ExeDir, Path.GetFileName(ExePath), File.Exists, Directory.Exists, FullInstallDir());

    /// <summary>Portable: everything stays beside the exe; never installs itself or registers with Windows.</summary>
    public static bool IsPortable { get; } = PortableReason != PortableTrigger.None;

    public static string DataDir { get; } = PortableMode.DataDir(IsPortable, ExeDir, LocalAppData);

    /// <summary>
    /// The built-in apps' data root (each app in its own subfolder): %LOCALAPPDATA%\Arctolite, or ArctoliteLaunchData\Apps
    /// beside a portable exe (<see cref="PortableMode.AppsRoot"/>).
    /// </summary>
    public static string AppsRoot { get; } = PortableMode.AppsRoot(IsPortable, DataDir, LocalAppData, File.Exists, Directory.Exists);

    static string? FullInstallDir()
    {
        try { return Path.GetFullPath(Path.Combine(LocalAppData, "Programs", Brand.Id)); } catch { return null; }
    }

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LayoutFile => Path.Combine(DataDir, "layout.json");
    public static string UserDataFile => Path.Combine(DataDir, "userdata.json");
    public static string LibraryFile => Path.Combine(DataDir, "library.json");
    public static string IconCacheDir => Path.Combine(DataDir, "IconCache");
    public static string CustomIconDir => Path.Combine(DataDir, "CustomIcons");
    public static string BackupDir => Path.Combine(DataDir, "Backups");
    public static string LogDir => Path.Combine(DataDir, "Logs");
    public static string WallpaperCacheDir => Path.Combine(DataDir, "WallpaperCache");

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", $"{Brand.Id}");
    /// <summary>%LOCALAPPDATA%\Programs\ArctoliteLaunch\Arctolite.exe (the folder keeps the old id).</summary>
    public static string InstalledExe => Path.Combine(InstallDir, $"{Brand.ExeName}.exe");
    /// <summary>The installed exe up to 2.5 (ArctoliteLaunch.exe in the same folder), replaced by Arctolite.exe.</summary>
    public static string OldInstalledExe => Path.Combine(InstallDir, $"{Brand.OldExeName}.exe");
    public static bool IsInstalledCopy => string.Equals(Path.GetFullPath(ExeDir).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The product version ("3.7.0") stamped from Directory.Build.props: this assembly's own informational version
    /// (Arctolite.exe; GetEntryAssembly can be null or another host), else its assembly version — never a stale "1.0".
    /// </summary>
    public static string Version { get; } = Arctolite.Core.Install.ProductVersion.Clean(
        typeof(Storage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        typeof(Storage).Assembly.GetName().Version);

    /// <summary>The version for people: "3.7" (or "3.7.1").</summary>
    public static string DisplayVersion => Arctolite.Core.Install.ProductVersion.Display(Version);

    /// <summary>The day this exe was built (stamped by the project; else the exe's own file date), null if unknown.</summary>
    public static DateTime? BuildDate { get; } = ReadBuildDate();

    static DateTime? ReadBuildDate()
    {
        var stamped = typeof(Storage).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildDate")?.Value;
        if (Arctolite.Core.Install.ProductVersion.BuildDate(stamped) is { } d) return d;
        try { return File.Exists(ExePath) ? File.GetLastWriteTimeUtc(ExePath).Date : null; } catch { return null; }
    }

    public static void EnsureDirectories()
    {
        foreach (var d in new[] { DataDir, IconCacheDir, CustomIconDir, BackupDir, LogDir, WallpaperCacheDir, AppsRoot })
            Directory.CreateDirectory(d);
    }
}

/// <summary>Small local log file. Nothing is ever sent anywhere.</summary>
public static class Log
{
    static readonly object Gate = new();
    public static bool ErrorsEnabled { get; set; } = true;
    public static bool VerboseEnabled { get; set; }
    static string FilePath => Path.Combine(Storage.LogDir, "arctolite.log");

    public static void Info(string message) { if (VerboseEnabled) Write("INFO", message); }
    /// <summary>Always written (when error logging is on): lifecycle events that help explain "it disappeared".</summary>
    public static void Note(string message) { if (ErrorsEnabled) Write("NOTE", message); }
    public static void Warn(string message) { if (VerboseEnabled) Write("WARN", message); }
    public static void Error(string message, Exception? ex = null) { if (ErrorsEnabled) Write("ERROR", ex is null ? message : $"{message}: {ex}"); }

    static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Storage.LogDir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 2_000_000)
                {
                    File.Copy(FilePath, FilePath + ".1", true);
                    File.Delete(FilePath);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch { /* logging must never throw */ }
    }
}

/// <summary>
/// A single background STA thread for shell COM work (app enumeration, icon extraction, .lnk parsing).
/// Shell objects expect an STA apartment; doing this work off the UI thread keeps the launcher smooth.
/// </summary>
public sealed class StaWorker : IDisposable
{
    readonly BlockingCollection<Action> _queue = new();
    readonly Thread _thread;
    readonly Arctolite.Core.Power.EcoWork? _eco;

    /// <param name="eco">3.18: run each job under EcoQoS when the policy allows it (app/icon scans, thumbnails).</param>
    public StaWorker(string name, Arctolite.Core.Power.EcoWork? eco = null)
    {
        _eco = eco;
        _thread = new Thread(Run) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    void Run()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try
            {
                if (_eco is { } kind) { using (Platform.Eco.Background(kind)) work(); }
                else work();
            }
            catch (Exception ex) { Log.Error("Background work failed", ex); }
        }
    }

    public Task<T> Run<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_queue.IsAddingCompleted) { tcs.SetCanceled(); return tcs.Task; }
        _queue.Add(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public Task Run(Action action) => Run(() => { action(); return true; });

    public void Dispose() => _queue.CompleteAdding();
}

/// <summary>Coalesces bursts of calls into one call after a quiet period (UI thread).</summary>
public sealed class Debouncer
{
    readonly System.Windows.Threading.DispatcherTimer _timer;
    Action? _action;

    public Debouncer(TimeSpan delay)
    {
        _timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = delay };
        _timer.Tick += (_, _) => { _timer.Stop(); var a = _action; _action = null; a?.Invoke(); };
    }

    public void Run(Action action) { _action = action; _timer.Stop(); _timer.Start(); }
    public void Flush() { if (_action is null) return; _timer.Stop(); var a = _action; _action = null; a(); }
}
