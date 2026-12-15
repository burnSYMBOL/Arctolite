using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arctolite.Services;

/// <summary>A place File Explorer can open: a preset (This PC, Downloads…) or any folder path.</summary>
public sealed record ExplorerLocation(string Key, string Name, string Target);

/// <summary>Where the Explorer button (and dock folder stacks) point, and how to open them.</summary>
public static class ExplorerLocations
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string? KnownFolder(string guid)
    {
        try
        {
            var id = new Guid(guid);
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        catch { return null; }
    }

    public static string? Downloads => KnownFolder("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>The quick choices offered in menus and settings.</summary>
    public static IReadOnlyList<ExplorerLocation> Presets()
    {
        var list = new List<ExplorerLocation>
        {
            new("thispc", "This PC", "shell:MyComputerFolder"),
            new("home", "Home", "shell:::{f874310e-b6b7-47dc-bc84-b9e6b38f5903}"),
            new("desktop", "Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            new("documents", "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        };
        if (Downloads is { } dl) list.Add(new("downloads", "Downloads", dl));
        list.Add(new("pictures", "Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)));
        list.Add(new("music", "Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)));
        list.Add(new("videos", "Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)));
        if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } od && Directory.Exists(od)) list.Add(new("onedrive", "OneDrive", od));
        list.Add(new("recyclebin", "Recycle Bin", "shell:RecycleBinFolder"));
        list.Add(new("network", "Network", "shell:NetworkPlacesFolder"));
        return list.Where(l => l.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || Directory.Exists(l.Target)).ToList();
    }

    /// <summary>Turns a saved key (a preset key or a folder path) into a location. Unknown or missing paths fall back to This PC.</summary>
    public static ExplorerLocation Resolve(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            var preset = Presets().FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (preset is not null) return preset;
            if (Directory.Exists(key) || key.StartsWith(@"\\", StringComparison.Ordinal))
            {
                var name = Path.GetFileName(key.TrimEnd('\\'));
                return new ExplorerLocation(key, string.IsNullOrEmpty(name) ? key : name, key);
            }
        }
        return Presets()[0];
    }

    public static bool Open(string target, out string? error)
    {
        error = null;
        try
        {
            var explorer = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, $"\"{target}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }
}
