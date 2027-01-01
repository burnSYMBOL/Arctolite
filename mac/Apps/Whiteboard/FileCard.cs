namespace Arctolite.UI.Whiteboard;

/// <summary>
/// A file on the board that can't be drawn there (a document, a video, a folder): a card with its name that opens it. Saved
/// as a link card with a "file:" address; the home folder is written "~", so a board that's passed on says nothing about whose it was.
/// </summary>
public static class FileCard
{
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static bool Is(string? url) => url?.StartsWith("file:", StringComparison.Ordinal) == true;
    public static string Url(string path) => "file:" + string.Join('/', (Home.Length > 1 && path.StartsWith(Home + "/", StringComparison.Ordinal) ? "~" + path[Home.Length..] : path).TrimEnd('/').Split('/').Select(p => p == "~" ? p : Uri.EscapeDataString(p)));
    public static string? PathOf(string url) { if (!Is(url)) return null; var p = Uri.UnescapeDataString(url[5..]); if (p.StartsWith("~/", StringComparison.Ordinal)) p = Home + p[1..]; return p.StartsWith('/') && !p.Contains('\0') ? Path.GetFullPath(p) : null; }

    /// <summary>The card's second line: a link's site, or what the file is and where.</summary>
    public static string Line(string? url)
    {
        if (!Is(url)) return Core.Apps.Whiteboard.WebSnippet.Host(url ?? ""); var p = PathOf(url!) ?? ""; var kind = Path.GetExtension(p).TrimStart('.'); var folder = Path.GetFileName(Path.GetDirectoryName(p) ?? ""); return kind.Length is > 0 and < 9 ? kind.ToUpperInvariant() + " file" + (folder.Length > 0 ? " in " + folder : "") : folder.Length > 0 ? "In " + folder : "On this Mac";
    }

    static readonly HashSet<string> Runs = new(StringComparer.OrdinalIgnoreCase) { ".app", ".command", ".tool", ".sh", ".zsh", ".bash", ".csh", ".fish", ".py", ".rb", ".pl", ".php", ".js", ".jar", ".jnlp", ".pkg", ".mpkg", ".dmg", ".iso", ".terminal", ".workflow", ".action", ".shortcut", ".scpt", ".scptd", ".applescript", ".webloc", ".inetloc", ".fileloc", ".url", ".mobileconfig", ".prefpane", ".saver", ".qlgenerator", ".kext", ".plugin", ".bundle", ".safariextz", ".osax", ".service", ".ics", ".vcf" };
    /// <summary>Programs and the like are only shown in Finder: a board from someone else must not start anything.</summary>
    public static bool OnlyShow(string path)
    {
        if (Runs.Contains(Path.GetExtension(path))) return true; try { return new FileInfo(path).LinkTarget is not null || File.Exists(path) && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }
}
