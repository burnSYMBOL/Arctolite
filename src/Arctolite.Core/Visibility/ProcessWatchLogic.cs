namespace Arctolite.Core.Visibility;

/// <summary>
/// Decisions for the event-driven process watcher (3.18: no periodic GetProcesses while the processes are known to run).
/// </summary>
public static class ProcessWatchLogic
{
    /// <summary>Whether an image path ("C:\…\PhoneExperienceHost.exe") is one of <paramref name="names"/> (no ".exe", any case).</summary>
    public static bool Matches(string? imagePath, IReadOnlyCollection<string> names)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || names.Count == 0) return false;
        var file = imagePath.Replace('/', '\\');
        int slash = file.LastIndexOf('\\');
        if (slash >= 0) file = file[(slash + 1)..];
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        foreach (var n in names) if (string.Equals(file, n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// How long until the next safety rescan. While a watched process runs and its exit is signalled by its handle,
    /// a rare check suffices; while none runs (a start in the background shows no window) keep the old cadence;
    /// when exits can't be signalled (access denied) keep the old cadence too.
    /// </summary>
    public static TimeSpan RescanInterval(bool running, bool exitSignalled, TimeSpan idleCadence)
        => running && exitSignalled ? TimeSpan.FromMinutes(10) : idleCadence;
}
