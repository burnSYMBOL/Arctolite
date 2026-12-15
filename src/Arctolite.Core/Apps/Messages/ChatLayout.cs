using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Messages;

/// <summary>Where a bubble sits in a run of messages from the same person (its corners and tail follow).</summary>
public enum BubblePosition { Single, First, Middle, Last }

/// <summary>Something in a chat: a centred time heading or a message bubble.</summary>
public abstract record ChatItem;

/// <summary>"Today 9:41 AM" between messages.</summary>
public sealed record TimeHeading(DateTime Time) : ChatItem;

/// <summary>
/// A message bubble.
/// </summary>
/// <param name="Tail">Draw the tail (the last bubble of a run).</param>
/// <param name="ShowSender">A group chat: write the sender's name above the run.</param>
/// <param name="GapAbove">A little extra space above (a new run).</param>
/// <param name="Status">The line under it: "Sent", "Delivered", "Read 9:41 AM" (the read receipt when known), "Not Delivered", "Sending…" (null: none).</param>
public sealed record Bubble(PhoneMessage Message, BubblePosition Position, bool Tail, bool ShowSender, bool GapAbove, string? Status) : ChatItem;

/// <summary>How Apple Messages lays out a conversation: runs of bubbles, time headings, and a status under the last sent message.</summary>
public static class ChatLayout
{
    /// <summary>A heading appears when this much time passed since the message before.</summary>
    public static readonly TimeSpan HeadingGap = TimeSpan.FromMinutes(60);
    /// <summary>Messages from the same person further apart than this start a new run.</summary>
    public static readonly TimeSpan RunGap = TimeSpan.FromMinutes(10);

    public static List<ChatItem> Build(IReadOnlyList<PhoneMessage> messages, bool group)
    {
        var items = new List<ChatItem>();
        var list = messages.Where(m => m.Direction != MessageDirection.Draft).OrderBy(m => m.Time).ThenBy(m => m.Id).ToList();
        // The status sits under the newest message I sent (or under each failed one).
        var lastMine = list.LastOrDefault(m => m.FromMe);
        for (int i = 0; i < list.Count; i++)
        {
            var m = list[i];
            var prev = i > 0 ? list[i - 1] : null;
            var next = i + 1 < list.Count ? list[i + 1] : null;
            bool heading = prev is null || m.Time - prev.Time >= HeadingGap;
            if (heading) items.Add(new TimeHeading(m.Time));
            bool joinsPrev = !heading && prev is not null && SameRun(prev, m);
            bool joinsNext = next is not null && next.Time - m.Time < HeadingGap && SameRun(m, next);
            var pos = (joinsPrev, joinsNext) switch
            {
                (false, false) => BubblePosition.Single,
                (false, true) => BubblePosition.First,
                (true, true) => BubblePosition.Middle,
                _ => BubblePosition.Last,
            };
            string? status = m.Direction switch
            {
                MessageDirection.Failed => "Not Delivered",
                MessageDirection.Sending => "Sending…",
                MessageDirection.Sent when ReferenceEquals(m, lastMine) => m.Receipt ?? "Sent",
                _ => null,
            };
            items.Add(new Bubble(m, pos, Tail: !joinsNext, ShowSender: group && !m.FromMe && !joinsPrev, GapAbove: !heading && !joinsPrev && prev is not null, status));
        }
        return items;
    }

    /// <summary>Two messages in a row are one run: same side, same person, close in time.</summary>
    static bool SameRun(PhoneMessage a, PhoneMessage b) =>
        a.FromMe == b.FromMe && (a.FromMe || PhoneNumbers.Same(a.Address, b.Address) || a.Address == b.Address) && b.Time - a.Time < RunGap;

    // ───────── text ─────────

    /// <summary>
    /// A message of only 1–3 emoji (no letters): shown big without a bubble, like iOS. Counts what a person sees as
    /// one emoji (flags, skin tones and ZWJ families are one each).
    /// </summary>
    public static bool IsBigEmoji(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int count = 0;
        var e = StringInfo.GetTextElementEnumerator(text.Trim());
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            if (string.IsNullOrWhiteSpace(el)) continue;
            if (!IsEmojiElement(el)) return false;
            if (++count > 3) return false;
        }
        return count > 0;
    }

    static bool IsEmojiElement(string el)
    {
        int cp = char.ConvertToUtf32(el, 0);
        if (cp >= 0x1F000) return true;                       // most emoji, flags (regional indicators 1F1E6+)
        if (cp is >= 0x2600 and <= 0x27BF) return true;       // ☀ ✂ ❤ and friends
        if (cp is >= 0x2B00 and <= 0x2BFF) return true;       // ⭐ ⬆
        if (cp is >= 0x2190 and <= 0x21FF && el.Contains('️')) return true;
        if (cp is 0x00A9 or 0x00AE or 0x203C or 0x2049 or 0x2122 or 0x2139 or 0x3030 or 0x303D) return el.Contains('️');
        if ((cp is >= '0' and <= '9' or '#' or '*') && el.Contains('⃣')) return true; // keycaps
        return false;
    }

    static readonly Regex UrlRx = new(@"\b((?:https?://|www\.)[^\s<>""]+[^\s<>"".,;:!?)\]}'])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Text split into plain runs and links (Link true): links become tappable. Nothing is fetched.</summary>
    public static List<(string Text, bool Link)> SplitLinks(string? text)
    {
        var parts = new List<(string, bool)>();
        if (string.IsNullOrEmpty(text)) return parts;
        int at = 0;
        foreach (Match m in UrlRx.Matches(text))
        {
            if (m.Index > at) parts.Add((text[at..m.Index], false));
            parts.Add((m.Value, true));
            at = m.Index + m.Length;
        }
        if (at < text.Length) parts.Add((text[at..], false));
        return parts;
    }

    /// <summary>The first link in a message (for the optional preview).</summary>
    public static string? FirstLink(string? text) => SplitLinks(text).FirstOrDefault(p => p.Link).Text;

    /// <summary>The line under a conversation's name: the text, or "Photo", "2 Photos", "Video", "Attachment".</summary>
    public static string PreviewText(PhoneMessage m)
    {
        var body = (m.Body ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (body.Length > 0) return body;
        if (!string.IsNullOrWhiteSpace(m.Subject)) return m.Subject!.Trim();
        int images = m.Attachments.Count(a => a.IsImage);
        if (images == 1) return "Photo";
        if (images > 1) return $"{images} Photos";
        if (m.Attachments.Any(a => a.IsVideo)) return "Video";
        if (m.Attachments.Any(a => a.IsAudio)) return "Audio Message";
        if (m.Attachments.Any(a => a.IsContactCard)) return "Contact Card";
        return m.Attachments.Count > 0 ? "Attachment" : "";
    }

    /// <summary>"AS" for "Anna Smith", "A" for "Anna", "" for a number (the avatar shows a person symbol instead).</summary>
    public static string Initials(string? name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || !char.IsLetter(name.FirstOrDefault(c => !char.IsPunctuation(c) && !char.IsWhiteSpace(c)))) return "";
        var words = name.Split(new[] { ' ', '-', '.', '_' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).ToList();
        if (words.Count == 0) return "";
        var sb = new StringBuilder();
        sb.Append(char.ToUpper(words[0][0], CultureInfo.CurrentCulture));
        if (words.Count > 1) sb.Append(char.ToUpper(words[^1][0], CultureInfo.CurrentCulture));
        return sb.ToString();
    }

    /// <summary>"Anna", "Anna & Ben", "Anna, Ben & Chris", "Anna, Ben & 3 more".</summary>
    public static string JoinNames(IReadOnlyList<string> names)
    {
        var n = names.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        return n.Count switch
        {
            0 => "",
            1 => n[0],
            2 => n[0] + " & " + n[1],
            3 => n[0] + ", " + n[1] + " & " + n[2],
            _ => n[0] + ", " + n[1] + " & " + (n.Count - 2) + " more",
        };
    }

    /// <summary>
    /// What a compose box's text becomes when it's compared with what reached the phone: line endings and spaces
    /// at the ends don't count.
    /// </summary>
    public static string NormalizeBody(string? s) =>
        Regex.Replace((s ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), @"[ \t]+\n", "\n").Trim();
}
