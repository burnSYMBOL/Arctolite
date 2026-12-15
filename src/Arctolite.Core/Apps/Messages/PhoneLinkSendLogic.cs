using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;

namespace Arctolite.Core.Apps.Messages;

/// <summary>Who a message goes to: the conversation's title, its numbers and the contact names Phone Link may show.</summary>
public sealed record SendTarget(string Title, IReadOnlyList<string> Addresses, IReadOnlyList<string> Names, long ThreadId = 0);

/// <summary>
/// The names and automation ids PhoneLinkSender looks for in Phone Link's window. Phone Link is a WinUI app whose
/// layout changes between updates and whose labels are translated, so each control has several candidates, and the
/// whole set can be overridden in Messages' settings file ("Automation") without a new build.
/// </summary>
public sealed class PhoneLinkUiNames
{
    /// <summary>The Messages page in Phone Link's navigation (tab, list item or button).</summary>
    public List<string> MessagesTab { get; set; } = new() { "Messages", "MessagesTab", "MessagesNavItem", "Nachrichten", "Mensajes", "Messaggi", "Mensagens", "Berichten" };
    /// <summary>The button that starts a new conversation.</summary>
    public List<string> NewMessage { get; set; } = new() { "New message", "NewMessageButton", "New conversation", "Compose", "Start a new conversation", "New text", "NewConversationButton", "ComposeButton", "Neue Nachricht", "Nuevo mensaje", "Nouveau message" };
    /// <summary>The "To" box of a new message.</summary>
    public List<string> Recipient { get; set; } = new() { "To", "To:", "RecipientTextBox", "RecipientsBox", "Enter a name or number", "Search contacts", "Type a name or number", "Search for a contact", "ContactSearchBox", "RecipientPicker", "An", "Para", "À" };
    /// <summary>The message box.</summary>
    public List<string> MessageBox { get; set; } = new() { "Enter a message", "Type a message", "Message", "MessageTextBox", "ComposeTextBox", "SendMessageTextBox", "Send a message", "Text message", "iMessage", "Write a message", "Type an iMessage", "MessageInputBox", "Nachricht eingeben", "Escribe un mensaje", "Saisissez un message" };
    /// <summary>The send button.</summary>
    public List<string> SendButton { get; set; } = new() { "Send", "Send message", "SendButton", "SendMessageButton", "Send iMessage", "Send text", "Senden", "Enviar", "Envoyer", "Invia" };
    /// <summary>The list of conversations.</summary>
    public List<string> ConversationList { get; set; } = new() { "Conversations", "ConversationList", "ConversationsList", "Conversation list", "Messages list", "ConversationListView", "Unterhaltungen", "Conversaciones" };
    /// <summary>The open conversation's list of bubbles (read for iPhones).</summary>
    public List<string> MessageList { get; set; } = new() { "Message list", "MessageList", "MessagesList", "Messages", "Conversation", "ConversationView", "MessageListView", "Chat" };

    /// <summary>
    /// These names with every built-in default added (saved settings replace the lists wholesale, so names added in
    /// later versions — the iPhone compose screen's — would otherwise be missing for anyone who saved before).
    /// </summary>
    public PhoneLinkUiNames WithDefaults()
    {
        var d = new PhoneLinkUiNames();
        static List<string> U(List<string>? mine, List<string> defaults) =>
            (mine ?? new()).Concat(defaults).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new PhoneLinkUiNames
        {
            MessagesTab = U(MessagesTab, d.MessagesTab), NewMessage = U(NewMessage, d.NewMessage), Recipient = U(Recipient, d.Recipient),
            MessageBox = U(MessageBox, d.MessageBox), SendButton = U(SendButton, d.SendButton), ConversationList = U(ConversationList, d.ConversationList),
            MessageList = U(MessageList, d.MessageList),
        };
    }
}

/// <summary>The decisions in sending through Phone Link that don't need Phone Link itself (so they're tested).</summary>
public static class PhoneLinkSendLogic
{
    /// <summary>The least score that counts as "this is the conversation".</summary>
    public const int MinScore = 70;

    /// <summary>A control matches when its name or automation id equals a candidate (ignoring case and a trailing colon).</summary>
    public static bool MatchesControl(string? name, string? automationId, IEnumerable<string> candidates)
    {
        static string N(string? s) => (s ?? "").Trim().TrimEnd(':', '…', '.').Trim();
        var n = N(name);
        var id = N(automationId);
        foreach (var c in candidates)
        {
            var cc = N(c);
            if (cc.Length == 0) continue;
            if (n.Equals(cc, StringComparison.OrdinalIgnoreCase) || id.Equals(cc, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Which item of Phone Link's conversation list is the target (index), or -1 when none is a confident match or
    /// two different items match equally well (sending to the wrong person is worse than not sending).
    /// </summary>
    public static int PickConversation(IReadOnlyList<string> itemNames, SendTarget target)
    {
        int best = -1, bestScore = 0;
        bool tie = false;
        for (int i = 0; i < itemNames.Count; i++)
        {
            int s = Score(itemNames[i], target);
            if (s > bestScore) { best = i; bestScore = s; tie = false; }
            else if (s == bestScore && s > 0) tie = true;
        }
        return bestScore >= MinScore && !tie ? best : -1;
    }

    /// <summary>
    /// How well a list item's text (Phone Link puts name, last message and time in it, separated by commas or new
    /// lines) matches the target: 100 the first part is the contact's name, 95 a part is the number, 90 another part
    /// is the name, 75 a group whose names all appear, else 0.
    /// </summary>
    public static int Score(string? itemName, SendTarget target)
    {
        if (string.IsNullOrWhiteSpace(itemName)) return 0;
        var parts = itemName.Split(new[] { ',', '\n', '\r', '·', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return 0;
        var names = target.Names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
        if (target.Addresses.Count <= 1)
        {
            if (names.Any(n => parts[0].Equals(n, StringComparison.CurrentCultureIgnoreCase))) return 100;
            if (target.Addresses.Count == 1 && parts.Any(p => PhoneNumbers.Digits(p).Length >= 3 && PhoneNumbers.Same(p, target.Addresses[0]))) return 95;
            if (names.Any(n => parts.Any(p => p.Equals(n, StringComparison.CurrentCultureIgnoreCase)))) return 90;
            return 0;
        }
        // A group: Phone Link names it by its people ("Anna, Ben and 2 others"); every name (or number) must be in the item.
        var text = itemName;
        int found = 0;
        for (int i = 0; i < target.Addresses.Count; i++)
        {
            var name = i < names.Count ? names[i] : "";
            bool hit = name.Length > 0 && Regex.IsMatch(text, @"(^|[\s,&])" + Regex.Escape(name) + @"($|[\s,&])", RegexOptions.IgnoreCase)
                       || parts.Any(p => PhoneNumbers.Same(p, target.Addresses[i]));
            if (hit) found++;
        }
        return found == target.Addresses.Count ? 75 : 0;
    }

    /// <summary>What to type into a new message's "To" box: the first number (Phone Link offers the contact for it).</summary>
    public static string RecipientText(SendTarget target) => target.Addresses.FirstOrDefault() ?? target.Title;

    /// <summary>
    /// The text in the pieces it's typed in when a box takes no programmatic value: runs of text, with each line break
    /// (\r\n, \n or \r) as its own "\n" piece (typed as Shift+Enter, since Enter sends in Phone Link).
    /// </summary>
    public static List<string> TypingChunks(string text)
    {
        var parts = new List<string>();
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) parts.Add("\n");
            if (lines[i].Length > 0) parts.Add(lines[i]);
        }
        return parts;
    }

    /// <summary>The message box really holds the text (some boxes ignore a programmatic value).</summary>
    public static bool BoxHolds(string? value, string wanted) => ChatLayout.NormalizeBody(value) == ChatLayout.NormalizeBody(wanted);

    /// <summary>
    /// The sent message as it arrived in Phone Link's store: from me, the same text, to the target, no older than
    /// when sending started (less two minutes, as the phone's clock may differ from the PC's). Null: not there yet.
    /// </summary>
    public static PhoneMessage? FindSent(IEnumerable<PhoneMessage> messages, string body, DateTime startedUtc, SendTarget target, bool approximateTimes = false)
    {
        var want = ChatLayout.NormalizeBody(body);
        if (approximateTimes)
        {
            // Read off Phone Link's window (an iPhone): times are only to the minute or missing, so the newest message
            // from me in the conversation must be this text instead.
            var mine = messages.Where(m => m.FromMe && m.Direction != MessageDirection.Draft)
                .Where(m => (target.ThreadId != 0 && m.ThreadId == target.ThreadId) || target.Addresses.Any(a => PhoneNumbers.Same(a, m.Address)))
                .OrderBy(m => m.Time).LastOrDefault();
            return mine is not null && ChatLayout.NormalizeBody(mine.Body) == want ? mine : null;
        }
        var since = startedUtc - TimeSpan.FromMinutes(2);
        return messages
            .Where(m => m.FromMe && m.Direction != MessageDirection.Draft && m.Time >= since && ChatLayout.NormalizeBody(m.Body) == want)
            .Where(m => (target.ThreadId != 0 && m.ThreadId == target.ThreadId) || target.Addresses.Any(a => PhoneNumbers.Same(a, m.Address)))
            .OrderByDescending(m => m.Time).FirstOrDefault();
    }
}

/// <summary>A link preview's text: the page's title and site. Only fetched when the user turned previews on.</summary>
public sealed record LinkPreviewInfo(string Title, string Site, string? Description);

public static class LinkPreview
{
    /// <summary>Reads og:title / og:site_name / og:description (or &lt;title&gt; and the host) from a page.</summary>
    public static LinkPreviewInfo? Parse(string html, string url)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var doc = new HtmlParser().ParseDocument(html);
        string? Meta(params string[] keys)
        {
            foreach (var k in keys)
            {
                var el = doc.QuerySelector($"meta[property='{k}'], meta[name='{k}']");
                var v = el?.GetAttribute("content");
                if (!string.IsNullOrWhiteSpace(v)) return WebUtility.HtmlDecode(v.Trim());
            }
            return null;
        }
        var title = Meta("og:title", "twitter:title") ?? doc.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return null;
        string host = Uri.TryCreate(url.Contains("://") ? url : "https://" + url, UriKind.Absolute, out var u) ? u.Host : url;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        var site = Meta("og:site_name") ?? host;
        var desc = Meta("og:description", "description", "twitter:description");
        return new LinkPreviewInfo(Collapse(title, 140), Collapse(site, 60), desc is null ? null : Collapse(desc, 200));
    }

    static string Collapse(string s, int max)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > max ? s[..(max - 1)].TrimEnd() + "…" : s;
    }
}
