namespace Arctolite.Services;

/// <summary>
/// "--self-test" or "--check" on a packaged app. Whatever else stands beside it, the program ends with a check or with a line on
/// how to use it: it never goes on to open a window, and never works on the user's own data. First line of Main.
/// </summary>
public static class CheckFlag
{
    /// <summary>Null when it isn't a check (start as usual), else the exit code. The throw-away folder comes after the flag or from ARCTOLITE_HOME.</summary>
    public static int? Run(string[] args, Func<string, int> check)
    {
        static bool Flag(string a) => a.StartsWith("--self", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--check", StringComparison.OrdinalIgnoreCase); if (!args.Any(Flag)) return null;
        int Say(string s) { Console.WriteLine(s); return 2; } const string usage = "Usage: --self-test /whole/path/of/an/empty/folder (or ARCTOLITE_HOME set to one). Nothing was started."; var rest = args.Where(a => !Flag(a)).ToList(); if (rest.Count > 1 || rest.Any(a => a.StartsWith('-'))) return Say(usage);
        var given = rest.FirstOrDefault() ?? Environment.GetEnvironmentVariable("ARCTOLITE_HOME"); if (string.IsNullOrWhiteSpace(given) || !Path.IsPathRooted(given) || File.Exists(given)) return Say(usage); var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(given)); var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var real in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Path.Combine(home, "Library") }) if (real.Length > 0 && (folder + "/").StartsWith(real + "/", StringComparison.OrdinalIgnoreCase)) return Say("That folder holds real data. " + usage);
        if (folder == "/" || folder.Equals(home, StringComparison.OrdinalIgnoreCase)) return Say("That folder holds real data. " + usage); if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) return Say("That folder isn't empty. " + usage); Directory.CreateDirectory(folder); Environment.SetEnvironmentVariable("ARCTOLITE_HOME", folder); Arctolite.Services.Storage.AppsRoot = folder; try { return check(folder); } catch (Exception e) { Console.WriteLine(e); Console.WriteLine("Self-test FAILED"); return 1; } // (an answer, not a crash report)
    }
}
