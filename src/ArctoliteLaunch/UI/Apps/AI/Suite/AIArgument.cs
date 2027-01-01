namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

public enum AIArgumentKind { None, Ask, Url, File, Image, Translate, Text, Briefing, Voice, Path, Conversation }

/// <summary>
/// What Arctolite AI was opened with (Arctolite.exe --ai "&lt;arg&gt;", a toast, or another
/// Arctolite app in the same process). Formats:
/// <list type="bullet">
/// <item><c>ask:&lt;question&gt;</c> — ask right away.</item>
/// <item><c>url:&lt;address&gt;</c>, <c>file:&lt;path&gt;</c>, <c>image:&lt;path&gt;</c> — attach; optionally followed by a line
/// "---" and an instruction, which is then asked right away (otherwise the composer gets the focus).</item>
/// <item><c>translate:&lt;url&gt;</c> — translate that page (optionally "---" and the language).</item>
/// <item><c>text:&lt;text&gt;</c> — a piece of text, then a line "---", then what to do with it ("Summarise this email").</item>
/// <item><c>briefing</c> — show today's morning briefing. <c>voice</c> — open voice chat.</item>
/// <item><c>conversation/&lt;id&gt;</c> — open a saved chat (the "answer is ready" notification).</item>
/// <item>A bare existing file path — attached (as before).</item>
/// </list>
/// Text with line breaks travels between processes as <c>text:@&lt;file&gt;</c> (a hand-off file in Arctolite AI's
/// "handoff" folder, read once and deleted): command lines and the single-instance pipe carry one line only.
/// Toast activations arrive as "arctolite-ai:&lt;arg&gt;".
/// </summary>
public sealed record AIArgument(AIArgumentKind Kind, string Value, string? Instruction = null)
{
    public const string Separator = "---";
    public const string Scheme = "arctolite-ai:";

    /// <summary>Reads an argument. <paramref name="handoffDir"/> is where hand-off files may come from (others are ignored).</summary>
    public static AIArgument Parse(string? arg, string? handoffDir = null)
    {
        if (string.IsNullOrWhiteSpace(arg)) return new AIArgument(AIArgumentKind.None, "");
        var a = arg.Trim();
        if (a.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return ParseLink(a[Scheme.Length..]);
        if (a.Equals("briefing", StringComparison.OrdinalIgnoreCase)) return new AIArgument(AIArgumentKind.Briefing, "");
        if (a.Equals("voice", StringComparison.OrdinalIgnoreCase)) return new AIArgument(AIArgumentKind.Voice, "");
        if (ConversationId(a) is { } own) return new AIArgument(AIArgumentKind.Conversation, own.ToString(System.Globalization.CultureInfo.InvariantCulture));

        int colon = a.IndexOf(':');
        var prefix = colon > 1 ? a[..colon].ToLowerInvariant() : "";
        var body = colon > 1 ? a[(colon + 1)..] : "";
        // "@<file>": a hand-off file (only from Arctolite AI's own folder).
        if (body.StartsWith('@') && prefix is "text" or "ask" or "url" or "file" or "image" or "translate")
        {
            var read = ReadHandoff(body[1..].Trim().Trim('"'), handoffDir);
            if (read is null) return new AIArgument(AIArgumentKind.None, "");
            body = read;
        }
        var (value, instruction) = Split(body);
        switch (prefix)
        {
            case "ask": return new AIArgument(AIArgumentKind.Ask, (instruction is null ? value : value + "\n\n" + instruction).Trim());
            case "url": return new AIArgument(AIArgumentKind.Url, value.Trim(), instruction);
            case "translate": return new AIArgument(AIArgumentKind.Translate, value.Trim(), instruction);
            case "file": return new AIArgument(AIArgumentKind.File, value.Trim().Trim('"'), instruction);
            case "image": return new AIArgument(AIArgumentKind.Image, value.Trim().Trim('"'), instruction);
            case "text": return new AIArgument(AIArgumentKind.Text, value.Trim('\r', '\n'), instruction);
        }
        // A plain path (drag onto the exe, "Open with").
        return new AIArgument(AIArgumentKind.Path, a.Trim('"'));
    }

    /// <summary>
    /// An "arctolite-ai:" address. Any web page can open one, so it can only show the briefing, start voice chat, or
    /// put a question in the box for the user to send (<see cref="FromLink"/>): never ask by itself, attach or read a
    /// file (no "file:", "image:", "text:@…" or bare paths) or open a web page.
    /// </summary>
    static AIArgument ParseLink(string rest)
    {
        string a;
        try { a = Uri.UnescapeDataString(rest); } catch (Exception) { return new AIArgument(AIArgumentKind.None, ""); }
        a = a.Trim().TrimStart('/');
        var word = a.TrimEnd('/');
        if (word.Equals("briefing", StringComparison.OrdinalIgnoreCase)) return new AIArgument(AIArgumentKind.Briefing, "");
        if (word.Equals("voice", StringComparison.OrdinalIgnoreCase)) return new AIArgument(AIArgumentKind.Voice, "");
        // Opening a saved chat only shows it (behind the lock when there is one): safe from any link.
        if (ConversationId(word) is { } id) return new AIArgument(AIArgumentKind.Conversation, id.ToString(System.Globalization.CultureInfo.InvariantCulture)) { FromLink = true };
        if (a.StartsWith("ask:", StringComparison.OrdinalIgnoreCase) && !a[4..].TrimStart().StartsWith('@'))
        {
            var q = a[4..].Replace("\r\n", "\n").Trim();
            if (q.Length > 2000) q = q[..2000];
            return new AIArgument(AIArgumentKind.Ask, q) { FromLink = true };
        }
        return new AIArgument(AIArgumentKind.None, "");
    }

    /// <summary>"conversation/42" → 42 (null otherwise).</summary>
    static long? ConversationId(string s)
    {
        const string P = "conversation/";
        if (!s.StartsWith(P, StringComparison.OrdinalIgnoreCase)) return null;
        return long.TryParse(s[P.Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }

    /// <summary>The address a notification opens a saved chat with.</summary>
    public static string ConversationLink(long id) => Scheme + "conversation/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// It came from an "arctolite-ai:" address (a toast, or any web page): the question is put in the box, not asked.
    /// </summary>
    public bool FromLink { get; init; }

    /// <summary>
    /// A command line started by an "arctolite-…:" address ("Launch.exe --ai "%1"" in the registry): only the
    /// address and the switch right before it count, so an address that breaks out of its quotes can't add switches
    /// such as --uninstall or --exit. Other command lines come back as they are.
    /// </summary>
    public static string[] LinkCommandLine(string[] args)
    {
        int at = Array.FindIndex(args, x => x.StartsWith("arctolite-", StringComparison.OrdinalIgnoreCase) && x.IndexOf(':') > "arctolite-".Length);
        if (at < 0) return args;
        return at > 0 && args[at - 1].StartsWith("--", StringComparison.Ordinal) && !args[at - 1].Equals("--uninstall", StringComparison.OrdinalIgnoreCase)
            ? new[] { args[at - 1], args[at] }
            : new[] { args[at] };
    }

    /// <summary>Splits "value\n---\ninstruction" at the LAST separator line (the value itself may contain "---").</summary>
    public static (string Value, string? Instruction) Split(string body)
    {
        var norm = body.Replace("\r\n", "\n");
        int at = norm.LastIndexOf("\n" + Separator + "\n", StringComparison.Ordinal);
        int len = Separator.Length + 2;
        if (at < 0 && norm.EndsWith("\n" + Separator, StringComparison.Ordinal)) { at = norm.Length - Separator.Length - 1; len = Separator.Length + 1; }
        if (at < 0) return (norm, null);
        var instruction = norm[(at + len)..].Trim();
        return (norm[..at], instruction.Length > 0 ? instruction : null);
    }

    /// <summary>The argument in its one-piece form (value, then "---" and the instruction when there is one).</summary>
    public static string Make(string prefix, string value, string? instruction = null) =>
        prefix + ":" + value + (string.IsNullOrWhiteSpace(instruction) ? "" : "\n" + Separator + "\n" + instruction.Trim());

    /// <summary>True when it must travel as a hand-off file (line breaks, or too long for a command line).</summary>
    public static bool NeedsHandoff(string arg) => arg.Contains('\n') || arg.Contains('\r') || arg.Length > 7000;

    static string? ReadHandoff(string path, string? handoffDir)
    {
        if (handoffDir is null) return null;
        try
        {
            var full = System.IO.Path.GetFullPath(path);
            var dir = System.IO.Path.GetFullPath(handoffDir).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar;
            if (!full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
            var text = File.ReadAllText(full);
            try { File.Delete(full); } catch (Exception) { }
            return text;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Writes a hand-off file and returns the short argument that points at it (prefix:@path).</summary>
    public static string WriteHandoff(string prefix, string body, string handoffDir)
    {
        Directory.CreateDirectory(handoffDir);
        // Old hand-offs nobody picked up (the app didn't start) go after a day.
        try { foreach (var f in Directory.GetFiles(handoffDir, "*.txt")) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f); } catch (Exception) { }
        var path = System.IO.Path.Combine(handoffDir, Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, body);
        return prefix + ":@" + path;
    }

    /// <summary>The prompt for a <c>text:</c> argument: the instruction, then the text it's about.</summary>
    public string TextPrompt()
    {
        var instruction = string.IsNullOrWhiteSpace(Instruction) ? "Summarise this." : Instruction!.Trim();
        return instruction + "\n\n\"\"\"\n" + Value.Trim() + "\n\"\"\"";
    }

    /// <summary>The question for a <c>translate:</c> argument.</summary>
    public string TranslatePrompt(string defaultLanguage = "English") =>
        $"Translate the main text of this page into {(string.IsNullOrWhiteSpace(Instruction) ? defaultLanguage : Instruction!.Trim())}, keeping its headings and lists.";
}
