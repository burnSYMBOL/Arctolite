using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>The user's own folders. With throw-away settings (ARCTOLITE_HOME) a stand-in home folder beside them, never the real one.</summary>
public static class Spots
{
    static readonly string? Test = Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } h ? h : null;
    public static string Home { get; } = Test is null ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : Made(Path.Combine(Test, "Test Home"));
    public static bool IsTest => Test is not null;
    static string Made(string p) { Directory.CreateDirectory(p); foreach (var n in new[] { "Desktop", "Documents", "Downloads", "Movies", "Music", "Pictures", "Library" }) Directory.CreateDirectory(Path.Combine(p, n)); return p; }
    public static string Of(string name) => Path.Combine(Home, name);
    public static string Cloud => Of("Library/Mobile Documents/com~apple~CloudDocs");
    /// <summary>A path the way people say it: "~/Documents".</summary>
    public static string Short(string path) => path == Home ? "~" : path.StartsWith(Home + "/", StringComparison.Ordinal) ? "~" + path[Home.Length..] : path;
    public static string Long(string typed) { typed = typed.Trim(); return typed == "~" ? Home : typed.StartsWith("~/") ? Home + typed[1..] : typed; }
}
