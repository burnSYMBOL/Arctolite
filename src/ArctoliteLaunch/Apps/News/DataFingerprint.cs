using System.Windows;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// A quick summary (newest write time and file count) of an app's data files. The built-in app and its own exe share
/// the same files: when the summary changed since this process last loaded or saved, the other one wrote newer data,
/// so it's read again instead of being overwritten with a stale copy.
/// </summary>
public static class DataFingerprint
{
    /// <summary>The fingerprint of the given files (relative to the app's data folder; a trailing "*" takes a whole folder's .json files, "**" includes subfolders).</summary>
    public static (long newest, int count) Of(ArctoliteAppInfo app, params string[] entries)
    {
        long newest = 0;
        int count = 0;
        var root = AppHost.DataDir(app);
        foreach (var entry in entries)
        {
            try
            {
                IEnumerable<string> files;
                if (entry.EndsWith("**", StringComparison.Ordinal))
                {
                    var dir = Path.Combine(root, entry[..^2]);
                    files = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories) : Enumerable.Empty<string>();
                }
                else if (entry.EndsWith('*'))
                {
                    var dir = Path.Combine(root, entry[..^1]);
                    files = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.json") : Enumerable.Empty<string>();
                }
                else files = new[] { Path.Combine(root, entry) }.Where(File.Exists);
                foreach (var f in files)
                {
                    count++;
                    newest = Math.Max(newest, File.GetLastWriteTimeUtc(f).Ticks);
                }
            }
            catch { }
        }
        return (newest, count);
    }

    /// <summary>True when no window of this app is open in this process (only then is it safe to swap the data for the file's).</summary>
    public static bool NoWindowsOpen(ArctoliteAppInfo app) =>
        Application.Current?.Windows.OfType<AppWindow>().All(w => w.App.Key != app.Key) ?? true;
}
