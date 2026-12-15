using Arctolite.Services;

namespace Arctolite.UI.Apps.AI.Suite;

/// <summary>
/// Opens Arctolite AI (or another Arctolite app) from any Arctolite app. Every app is built into Arctolite (one
/// process), so this opens it directly. Arguments are those of <see cref="AIArgument"/>.
/// </summary>
public static class SuiteLink
{
    /// <summary>Where hand-off files (long text, books turned into text) go: Arctolite AI's data folder.</summary>
    public static string HandoffDir => Path.Combine(AppHost.DataDir(AIApp.Info), "handoff");

    /// <summary>The "Ask Arctolite AI" menu items show (Arctolite AI is built in) unless "Use AI features" is off in Settings.</summary>
    public static bool Available => Arctolite.Core.Settings.AIGate.Enabled;

    /// <summary>Asks Arctolite AI: <c>ask:</c>, <c>url:</c>, <c>file:</c>, <c>image:</c>, <c>translate:</c>, <c>text:</c>… (see <see cref="AIArgument"/>).</summary>
    public static void AskAI(string arg)
    {
        if (!Available) return; // AI features are off in Settings
        try { AIApp.Open(arg); }
        catch (Exception ex) { Log.Warn("Ask Arctolite AI: " + ex.Message); }
    }

    /// <summary>Ask about a web page (optionally with an instruction such as "Summarise this page").</summary>
    public static void AskAboutUrl(string url, string? instruction = null) => AskAI(AIArgument.Make("url", url, instruction));
    public static void TranslatePage(string url, string? language = null) => AskAI(AIArgument.Make("translate", url, language));
    public static void AskAboutFile(string path, string? instruction = null)
    {
        if (Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase)) { _ = AskAboutBook(path, Path.GetFileNameWithoutExtension(path), instruction); return; }
        AskAI(AIArgument.Make(IsImage(path) ? "image" : "file", path, instruction));
    }
    public static void AskAboutImage(string path, string? instruction = null) => AskAI(AIArgument.Make("image", path, instruction));
    /// <summary>A piece of text and what to do with it ("Summarise this email", "Draft a reply to this email").</summary>
    public static void AskAboutText(string text, string instruction) => AskAI(AIArgument.Make("text", text, instruction));
    public static void Ask(string question) => AskAI("ask:" + question);

    /// <summary>
    /// "Ask Arctolite AI about this book": the book goes as it is (Arctolite AI reads PDF, ePub and text itself). An
    /// ePub that its reader can't open is turned into a plain-text copy named after the book in the hand-off folder.
    /// </summary>
    public static async Task AskAboutBook(string path, string title, string? instruction = null)
    {
        if (!Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase)
            || await Task.Run(() => { try { return !string.IsNullOrWhiteSpace(Arctolite.Core.Apps.AI.DocumentReader.Read(path)?.Text); } catch { return false; } }))
        { AskAI(AIArgument.Make(IsImage(path) ? "image" : "file", path, instruction)); return; }
        try
        {
            var txt = await Task.Run(() => EpubToText(path, title));
            AskAI(AIArgument.Make("file", txt, instruction));
        }
        catch (Exception ex) { Log.Warn("Book for Arctolite AI: " + ex.Message); }
    }

    static string EpubToText(string path, string title)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        var book = Arctolite.UI.Apps.Reader.EpubBook.Read(zip);
        var sb = new System.Text.StringBuilder();
        sb.Append(book.Title.Length > 0 ? book.Title : title).Append('\n');
        if (book.Author.Length > 0) sb.Append(book.Author).Append('\n');
        sb.Append('\n');
        foreach (var chapter in book.Spine)
        {
            if (Arctolite.UI.Apps.Reader.EpubBook.Entry(zip, chapter) is not { } e) continue;
            using var r = new StreamReader(e.Open());
            sb.Append(Arctolite.UI.Apps.Reader.BookText.FromHtml(r.ReadToEnd())).Append("\n\n");
            if (sb.Length > 3_000_000) break;
        }
        Directory.CreateDirectory(HandoffDir);
        var safe = string.Concat((title.Length > 0 ? title : Path.GetFileNameWithoutExtension(path)).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (safe.Length > 80) safe = safe[..80];
        var file = Path.Combine(HandoffDir, (safe.Length > 0 ? safe : "Book") + ".txt");
        File.WriteAllText(file, sb.ToString());
        return file;
    }

    static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".heif" };
    static readonly HashSet<string> DocExts = new(Arctolite.Core.Apps.AI.DocumentReader.AttachExtensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsImage(string path) => ImageExts.Contains(Path.GetExtension(path));
    /// <summary>Files Arctolite AI can read or look at (for "Ask Arctolite AI about this file" menus).</summary>
    public static bool CanAskAbout(string path) => IsImage(path) || DocExts.Contains(Path.GetExtension(path));

    /// <summary>Opens an Arctolite app with an argument (in this process; Files, Player, Photos and Browser through the launcher).</summary>
    public static void OpenApp(string key, string? arg)
    {
        try
        {
            if (System.Windows.Application.Current?.Windows.OfType<LauncherWindow>().FirstOrDefault() is { } launcher) launcher.OpenBuiltIn(key, arg);
            else if (ArctoliteApps.Openers.TryGetValue(key, out var open)) open(arg);
        }
        catch (Exception ex) { Log.Warn($"Open {key}: " + ex.Message); }
    }
}
