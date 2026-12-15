namespace Arctolite.UI.Apps;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>What's being sent: text, a file, a page and/or a picture (saved to a file before sending), from an app.</summary>
public sealed record SendItem(string? Text, string? File, string? Url, string Description, string FromApp)
{
    public bool HasText => !string.IsNullOrWhiteSpace(Text);
    public bool IsEmpty => !HasText && string.IsNullOrEmpty(File) && string.IsNullOrEmpty(Url);

    static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".heif" };
    public bool FileIsImage => File is { } f && ImageExts.Contains(System.IO.Path.GetExtension(f));
}

/// <summary>The built-in "Send to" targets (keys).</summary>
public static class SendTargets
{
    public const string NewNote = "notes.new", AppendNote = "notes.append", Reminder = "reminders.new", AskAI = "ai.ask",
        Translate = "translate", Mail = "mail.draft", Message = "messages.draft";

    /// <summary>The app each target belongs to (it isn't offered from that app itself).</summary>
    public static string AppOf(string target) => target switch
    {
        NewNote or AppendNote => "notes",
        Reminder => "reminders",
        AskAI => "ai",
        Translate => "translate",
        Mail => "mail",
        Message => "messages",
        _ => target.Split('.')[0],
    };
}

/// <summary>Which targets take an item, and what each one gets (note text, reminder title, mail, message).</summary>
public static class SendToLogic
{
    /// <summary>True when <paramref name="target"/> can take <paramref name="item"/> (and isn't the app it comes from).</summary>
    public static bool Accepts(string target, SendItem item, string fromAppKey)
    {
        if (item.IsEmpty || string.Equals(SendTargets.AppOf(target), fromAppKey, StringComparison.OrdinalIgnoreCase)) return false;
        return target switch
        {
            SendTargets.NewNote or SendTargets.AppendNote => item.HasText || item.Url is not null || item.File is not null,
            SendTargets.Translate => item.HasText || item.FileIsImage,
            SendTargets.Message => item.HasText || item.Url is not null,
            _ => true,
        };
    }

    /// <summary>A note: the text, then a link to the page or file, then where it came from.</summary>
    public static string NoteText(SendItem i)
    {
        var parts = new List<string>();
        if (i.HasText) parts.Add(i.Text!.Trim());
        if (i.Url is { } u) parts.Add($"[{Md(i.Description.Length > 0 ? i.Description : u)}]({u})");
        if (i.File is { } f) parts.Add($"[{Md(System.IO.Path.GetFileName(f))}]({new Uri(f).AbsoluteUri})");
        parts.Add($"_From {i.FromApp}, {DateTime.Now:d MMM yyyy}_");
        return string.Join("\n\n", parts);
    }

    /// <summary>The title of a note made from an item (its description, else the text's first line).</summary>
    public static string? NoteTitle(SendItem i) => i.Description.Length > 0 && !i.Description.StartsWith("this ", StringComparison.OrdinalIgnoreCase) ? Cut(i.Description.Trim('“', '”'), 80) : null;

    /// <summary>A reminder's suggested title: the first line of the text, else the description, else the file name.</summary>
    public static string ReminderTitle(SendItem i)
    {
        if (i.HasText && FirstLine(i.Text!) is { Length: > 0 } line) return Cut(line, 80);
        if (i.Description.Length > 0 && !i.Description.StartsWith("this ", StringComparison.OrdinalIgnoreCase)) return Cut(i.Description.Trim('“', '”'), 80);
        if (i.File is { } f) return "Look at " + System.IO.Path.GetFileName(f);
        if (i.Url is { } u) return "Read " + (Uri.TryCreate(u, UriKind.Absolute, out var x) ? x.Host : u);
        return "Follow up";
    }

    /// <summary>The reminder's notes: the page or file, and the rest of the text.</summary>
    public static string? ReminderNotes(SendItem i)
    {
        var parts = new List<string>();
        if (i.HasText && i.Text!.Trim().Contains('\n')) parts.Add(Cut(i.Text.Trim(), 2000));
        if (i.Url is { } u) parts.Add(u);
        if (i.File is { } f) parts.Add(f);
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    /// <summary>A new e-mail: subject from the description, the text and link in the body, the file attached.</summary>
    public static (string Subject, string Body, string? Attachment) Mail(SendItem i)
    {
        var subject = i.Description.Length > 0 && !i.Description.StartsWith("this ", StringComparison.OrdinalIgnoreCase) ? Cut(i.Description.Trim('“', '”'), 120)
            : i.HasText ? Cut(FirstLine(i.Text!), 80) : i.File is { } f ? System.IO.Path.GetFileName(f) : "";
        var body = string.Join("\n\n", new[] { i.HasText ? i.Text!.Trim() : null, i.Url }.Where(x => x is not null));
        return (subject, body, i.File);
    }

    /// <summary>A text message: the text and the link.</summary>
    public static string Message(SendItem i) => string.Join("\n", new[] { i.HasText ? Cut(i.Text!.Trim(), 2000) : null, i.Url }.Where(x => x is not null));

    /// <summary>What Translate gets: the text, or the picture's path (Translate reads the text in it).</summary>
    public static string? TranslateArgument(SendItem i) => i.HasText ? Cut(i.Text!.Trim(), 20_000) : i.FileIsImage ? i.File : null;

    static string FirstLine(string s) => s.Trim().Split('\n')[0].Trim().TrimStart('#', '-', '*', ' ');
    static string Cut(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";
    static string Md(string s) => s.Replace("[", "\\[").Replace("]", "\\]");
}
