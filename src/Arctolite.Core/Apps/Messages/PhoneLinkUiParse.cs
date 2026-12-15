using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Messages;

/// <summary>A conversation as Phone Link's window lists it (read through UI Automation).</summary>
/// <param name="Title">The contact's name or number, as Phone Link shows it.</param>
/// <param name="Preview">The last message's text (may be cut short).</param>
/// <param name="Time">The list's time (local), when it could be read.</param>
public sealed record UiConversation(string Title, string Preview, DateTime? Time, bool Unread);

/// <summary>A message bubble in Phone Link's open conversation.</summary>
/// <param name="FromMe">Null when the text didn't say (the caller decides from where the bubble sits).</param>
/// <param name="Service">iMessage or SMS when the text said ("iMessage", "Text Message").</param>
/// <param name="Receipt">"Delivered", "Read", "Read 9:41 AM" when the text said.</param>
/// <param name="Sender">Who sent it, when the text named someone other than me ("Message from Shannon Charles").</param>
public sealed record UiMessage(string Body, bool? FromMe, DateTime? Time, bool Failed = false, MessageService Service = MessageService.Unknown, string? Receipt = null, string? Sender = null);

/// <summary>
/// Makes sense of the text Phone Link's window exposes to UI Automation. Phone Link (a WinUI app) names each list
/// item with its pieces joined — "Anna Smith, Are we still on?, 10:42 AM, Unread" or one piece per line — and the
/// order and words differ between versions and languages, so this is deliberately forgiving: a time anywhere,
/// status words anywhere, the first piece is the name. Used for iPhones, whose messages Phone Link doesn't keep in a
/// readable database. Everything here is pure, so it's tested with made-up item texts.
/// </summary>
public static class PhoneLinkUiParse
{
    static readonly string[] UnreadWords = { "unread", "unread message", "unread messages", "new message", "new", "ungelesen", "no leído", "non lu", "non letto" };
    static readonly string[] SentWords = { "sent", "delivered", "read", "seen", "sending", "gesendet", "zugestellt", "enviado", "entregado", "envoyé", "distribué", "inviato" };
    static readonly string[] FailedWords = { "not sent", "failed", "failed to send", "couldn't send", "message failed", "nicht gesendet", "no enviado", "non envoyé" };
    static readonly Regex FromMePrefix = new(@"^(you|me|you said|sent by you|message from you|du|tú|vous|io)\s*[:,]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex SaidPrefix = new(@"^(?<who>[^:,]{1,60}?)\s+said\s*[:,]?\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex SentAt = new(@"^(sent|received|delivered|read)\s+(at\s+|on\s+)?(?<t>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly string[] IMessageWords = { "imessage", "sent as imessage", "sent with imessage" };
    static readonly string[] SmsWords = { "sms", "mms", "rcs", "sms/mms", "text message", "sent as text message", "sent as sms", "textnachricht", "mensaje de texto", "message texte" };
    static readonly string[] ReceiptWords = { "delivered", "read", "seen", "zugestellt", "gelesen", "entregado", "leído", "distribué", "lu" };
    static readonly Regex ReceiptAt = new(@"^(?<w>read|seen|gelesen|leído|lu)\s+(at\s+|on\s+|um\s+|a las\s+|à\s+)?(?<t>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex UnreadCount = new(@"^\d{1,3}\s+(unread|new)(\s+messages?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The pieces of an item's text: by lines when it has several, else by ", " (a message's own commas are glued back later).</summary>
    public static List<string> Pieces(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length > 1) return lines.ToList();
        return text.Split(new[] { ", ", " · ", " | " }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    /// <summary>
    /// A time as Phone Link shows it, to local time: "10:42 AM", "22:05", "Yesterday", "Mon"/"Monday", "12/3/2026",
    /// "Dec 3", "3 Dec 2026". Null when the piece isn't a time. Day-only values come back at noon of that day (a
    /// day-only value is a day, not a moment; noon keeps it on the right day in any time zone).
    /// </summary>
    public static DateTime? ParseTime(string? piece, DateTime nowLocal, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(piece)) return null;
        culture ??= CultureInfo.CurrentCulture;
        var s = piece.Trim().TrimEnd('.');
        if (s.Length > 40) return null;
        var lower = s.ToLowerInvariant();
        if (lower is "now" or "just now") return nowLocal;
        if (lower is "yesterday" or "gestern" or "ayer" or "hier" or "ieri") return nowLocal.Date.AddDays(-1).AddHours(12);
        if (lower is "today" or "heute" or "hoy" or "aujourd'hui" or "oggi") return nowLocal.Date.AddHours(12);
        // "Yesterday 9:41 AM" / "Yesterday at 9:41 AM"
        var yest = Regex.Match(s, @"^(yesterday|today)\s+(at\s+)?(?<c>.+)$", RegexOptions.IgnoreCase);
        if (yest.Success && ParseClock(yest.Groups["c"].Value, culture) is { } yc)
            return (yest.Groups[1].Value.Equals("yesterday", StringComparison.OrdinalIgnoreCase) ? nowLocal.Date.AddDays(-1) : nowLocal.Date) + yc;
        if (ParseClock(s, culture) is { } clock)
        {
            var t = nowLocal.Date + clock;
            return t > nowLocal.AddMinutes(5) ? t.AddDays(-1) : t; // a clock time "later than now" is from yesterday
        }
        // Weekday names: the most recent such day (within the last week).
        foreach (var c in new[] { culture, CultureInfo.InvariantCulture })
            for (int d = 0; d < 7; d++)
            {
                var day = (DayOfWeek)d;
                if (lower == c.DateTimeFormat.GetDayName(day).ToLowerInvariant() || lower == c.DateTimeFormat.GetAbbreviatedDayName(day).ToLowerInvariant().TrimEnd('.'))
                {
                    int back = ((int)nowLocal.DayOfWeek - d + 7) % 7;
                    if (back == 0) back = 7;
                    return nowLocal.Date.AddDays(-back).AddHours(12);
                }
            }
        // Dates, with or without the year (a date "in the future" without a year is last year's).
        if (!Regex.IsMatch(s, @"\d")) return null;
        foreach (var c in new[] { culture, CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("en-US") })
        {
            if (DateTime.TryParse(s, c, DateTimeStyles.AllowWhiteSpaces, out var dt))
            {
                bool hasYear = Regex.IsMatch(s, @"\b\d{4}\b|\d{1,2}[/.-]\d{1,2}[/.-]\d{2}");
                if (!hasYear) // no year given: this year's, unless that's in the future
                {
                    dt = new DateTime(nowLocal.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second);
                    if (dt > nowLocal.AddDays(1)) dt = dt.AddYears(-1);
                }
                if (dt.TimeOfDay == TimeSpan.Zero) dt = dt.Date.AddHours(12);
                return dt;
            }
        }
        foreach (var f in new[] { "MMM d", "d MMM", "MMMM d", "d MMMM", "MMM d, yyyy", "d MMM yyyy" })
            foreach (var c in new[] { culture, CultureInfo.GetCultureInfo("en-US") })
                if (DateTime.TryParseExact(s, f, c, DateTimeStyles.AllowWhiteSpaces, out var dt))
                {
                    if (!f.Contains('y')) { dt = new DateTime(nowLocal.Year, dt.Month, dt.Day); if (dt > nowLocal.AddDays(1)) dt = dt.AddYears(-1); }
                    return dt.Date.AddHours(12);
                }
        return null;
    }

    /// <summary>"10:42 AM", "10:42", "22:05", "10:42 a.m." → time of day.</summary>
    public static TimeSpan? ParseClock(string s, CultureInfo culture)
    {
        s = s.Trim().Replace("a.m.", "AM", StringComparison.OrdinalIgnoreCase).Replace("p.m.", "PM", StringComparison.OrdinalIgnoreCase).Replace(' ', ' ').Replace(' ', ' ');
        if (!Regex.IsMatch(s, @"^\d{1,2}[:.]\d{2}(\s*[ap]\.?m\.?)?$", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(s, @"^\d{1,2}[:.]\d{2}\s*\S{1,4}$")) return null;
        foreach (var f in new[] { "h:mm tt", "h:mmtt", "hh:mm tt", "H:mm", "HH:mm", "H.mm", "HH.mm" })
        {
            if (DateTime.TryParseExact(s, f, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var t)) return t.TimeOfDay;
            if (DateTime.TryParseExact(s, f, culture, DateTimeStyles.AllowWhiteSpaces, out t)) return t.TimeOfDay;
        }
        return null;
    }

    static bool IsWord(string piece, string[] words) => words.Any(w => piece.Equals(w, StringComparison.OrdinalIgnoreCase));

    static bool IsUnreadPiece(string p) => IsWord(p, UnreadWords) || UnreadCount.IsMatch(p);

    /// <summary>A conversation list item's text → its parts. Null when it's empty or only a heading.</summary>
    public static UiConversation? ParseConversation(string? itemText, DateTime nowLocal, CultureInfo? culture = null)
    {
        var parts = Pieces(StripIcons(itemText));
        if (parts.Count == 0) return null;
        var title = parts[0];
        bool unread = false;
        DateTime? time = null;
        var rest = new List<string>();
        for (int i = 1; i < parts.Count; i++)
        {
            var p = parts[i];
            if (IsUnreadPiece(p)) { unread = true; continue; }
            if (IsWord(p, SentWords) || IsWord(p, FailedWords)) continue;
            // The time is usually the last piece; a time in the middle is more likely part of the message.
            if (time is null && (i == parts.Count - 1 || i >= parts.Count - 2 && IsUnreadPiece(parts[^1])) && ParseTime(p, nowLocal, culture) is { } t) { time = t; continue; }
            rest.Add(p);
        }
        // "Unread message from Anna" style titles.
        var m = Regex.Match(title, @"^(unread\s+)?(message|conversation)\s+(from|with)\s+(?<n>.+)$", RegexOptions.IgnoreCase);
        if (m.Success) { title = m.Groups["n"].Value.Trim(); unread |= m.Groups[1].Success; }
        if (title.StartsWith("Unread ", StringComparison.OrdinalIgnoreCase)) { title = title[7..].Trim(); unread = true; }
        if (title.Length == 0) return null;
        var preview = string.Join(", ", rest);
        if (FromMePrefix.Match(preview) is { Success: true } me) preview = "You: " + preview[me.Length..];
        return new UiConversation(title, preview, time, unread);
    }

    /// <summary>
    /// A message bubble's text → its parts. Phone Link names bubbles like "Anna Smith, Hello, 10:42 AM" or "You,
    /// Hello, Sent, 10:43 AM" or "Message from Anna: Hello. Received at 10:42 AM"; the iPhone flavour's accessible
    /// name piles metadata round the body ("Message from Shannon Charles, Hey!, Dec 7, 2026 3:45PM. 12/7/2026 at
    /// 3:45PM., SC. Shannon Charles, 3:45PM."). The metadata is peeled off the ends one segment at a time — only
    /// segments after a ',' / '.' / ';' / '…' that are wholly a date/time, the sender's name or initials, or a status
    /// word — so times inside the message itself ("meet at 3:45 PM?") stay. <paramref name="conversationTitle"/> helps
    /// tell the sender's name from the text.
    /// </summary>
    /// <summary>
    /// Removes icon-font glyphs Phone Link puts in its message elements (e.g. the "info" icon after each bubble, a
    /// Private Use Area character that shows as a white box in any other font), object-replacement and replacement
    /// characters. Emoji (including ZWJ sequences) are kept.
    /// </summary>
    public static string StripIcons(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                int cp = char.ConvertToUtf32(c, text[i + 1]);
                bool pua = cp >= 0xF0000; // supplementary private use planes
                if (!pua) { sb.Append(c).Append(text[i + 1]); }
                i++;
                continue;
            }
            if (c >= '\uE000' && c <= '\uF8FF') continue; // Private Use Area (Segoe icon fonts)
            if (c is '\uFFFC' or '\uFFFD') continue;       // object replacement / replacement character
            sb.Append(c);
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"[ \t]{2,}", " ").Trim();
    }

    public static UiMessage? ParseMessage(string? itemText, string conversationTitle, DateTime nowLocal, CultureInfo? culture = null)
    {
        itemText = StripIcons(itemText);
        if (string.IsNullOrWhiteSpace(itemText)) return null;
        var text = itemText.Trim();
        conversationTitle ??= "";
        bool? fromMe = null;
        bool failed = false;
        DateTime? time = null;
        var service = MessageService.Unknown;
        string? receipt = null;
        string? sender = null;
        bool metaPrefix = false;

        // "Message from Anna: …", "You said: …", "Anna said …".
        if (FromMePrefix.Match(text) is { Success: true } me) { fromMe = true; text = text[me.Length..]; metaPrefix = true; }
        else if (MeSaidPrefix.Match(text) is { Success: true } ms) { fromMe = true; text = text[ms.Length..]; metaPrefix = true; }
        else if (MessageFrom(text, conversationTitle) is { } mf) { sender = mf.Who; fromMe = IsMe(mf.Who); text = mf.After; metaPrefix = true; }
        else if (SaidPrefix.Match(text) is { Success: true } said && said.Groups["who"].Value.Split(' ').Length <= 4) { sender = said.Groups["who"].Value.Trim(); fromMe = IsMe(sender); text = text[said.Length..]; }
        else if (BareSentPrefix.Match(text) is { Success: true } bs) { fromMe = !bs.Groups[1].Value.Equals("received", StringComparison.OrdinalIgnoreCase); text = text[bs.Length..]; metaPrefix = true; }
        if (sender is not null && IsMe(sender)) sender = null;

        // A status word ("Delivered", "Read 9:41 AM", "iMessage", "Not sent", "Received at 10:42 AM"): applied when it is one.
        bool Status(string piece)
        {
            if (IsWord(piece, FailedWords)) { failed = true; fromMe = true; return true; }
            if (service == MessageService.Unknown && IsWord(piece, IMessageWords)) { service = MessageService.IMessage; return true; }
            if (service == MessageService.Unknown && IsWord(piece, SmsWords)) { service = MessageService.Sms; return true; }
            if (IsWord(piece, SentWords))
            {
                if (receipt is null && IsWord(piece, ReceiptWords)) receipt = Cap(piece);
                fromMe ??= true; return true;
            }
            if (receipt is null && ReceiptAt.Match(piece) is { Success: true } ra && ParseTime(ra.Groups["t"].Value, nowLocal, culture) is not null)
            {
                receipt = Cap(ra.Groups["w"].Value) + " " + ra.Groups["t"].Value.Trim();
                fromMe ??= true; return true;
            }
            if (time is null && SentAt.Match(piece) is { Success: true } sa && ParseTime(sa.Groups["t"].Value, nowLocal, culture) is { } st)
            {
                time = st;
                if (sa.Groups[1].Value.Equals("received", StringComparison.OrdinalIgnoreCase)) fromMe ??= false; else fromMe ??= true;
                return true;
            }
            return false;
        }

        // Date/time stamps: the most complete one wins (a date with a time over a time over a bare date).
        DateTime? stamp = null, stampDate = null;
        int stampRank = 0;
        bool Meta(string seg)
        {
            if (ParseStamp(seg, nowLocal, culture, out bool hasDate, out bool hasClock) is { } st)
            {
                int rank = (hasClock ? 2 : 0) + (hasDate ? 1 : 0);
                if (hasDate && !hasClock) stampDate ??= st;
                if (rank > stampRank) { stamp = st; stampRank = rank; }
                return true;
            }
            if (IsNameOrInitials(seg, sender, conversationTitle)) return true;
            return Status(seg);
        }

        // Peel metadata off the end (and, after a "Message from …" prefix, off the start), never the whole text.
        while (PeelEnd(ref text, Meta)) { }
        if (metaPrefix) while (PeelStart(ref text, Meta)) { }
        text = text.Trim().Trim(',', ';', ':', '…').Trim();
        if (stamp is { } best)
            time ??= stampRank == 2 && stampDate is { } d ? d.Date + best.TimeOfDay : best;

        var parts = Pieces(text);
        if (parts.Count == 0) return null;
        // A leading name piece.
        if (fromMe is null && parts.Count > 1)
        {
            if (IsMe(parts[0])) { fromMe = true; parts.RemoveAt(0); }
            else if (SameName(parts[0], conversationTitle)) { fromMe = false; parts.RemoveAt(0); }
        }
        // Trailing status words and the time (from the end, so a message's own words stay).
        while (parts.Count > 1)
        {
            var last = parts[^1];
            if (Status(last)) { parts.RemoveAt(parts.Count - 1); continue; }
            if (time is null && ParseTime(last, nowLocal, culture) is { } t) { time = t; parts.RemoveAt(parts.Count - 1); continue; }
            break;
        }
        // "Hello. Received at 10:42 AM" in one piece.
        var tail = Regex.Match(parts[^1], @"^(?<body>.*?)[.\s]+(?<verb>sent|received|delivered)\s+(at\s+)?(?<t>[\d:.]+\s*([ap]\.?m\.?)?)$", RegexOptions.IgnoreCase);
        if (time is null && tail.Success && ParseTime(tail.Groups["t"].Value, nowLocal, culture) is { } tt)
        {
            time = tt;
            fromMe ??= !tail.Groups["verb"].Value.Equals("received", StringComparison.OrdinalIgnoreCase);
            parts[^1] = tail.Groups["body"].Value;
        }
        var body = string.Join(", ", parts).Trim();
        if (body.Length == 0) return null;
        return new UiMessage(body, fromMe, time, failed, service, receipt, sender);
    }

    // ───────── accessible-name metadata ─────────

    const string SegSeps = ",.;…\r\n";
    static bool IsSep(char c) => SegSeps.IndexOf(c) >= 0;
    static bool IsGap(char c) => char.IsWhiteSpace(c) || IsSep(c);

    static readonly Regex MeSaidPrefix = new(@"^(you said|you sent|sent by you|message from you|message from me|your message)\b\s*[:,.…]?\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex BareSentPrefix = new(@"^(sent|received)\s*[:,.…]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex MessageFromStart = new(@"^(?<w>message from|received from|from)\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex WhoUntilSep = new(@"^(?<who>[^:,.;…\r\n]{1,60}?)\s*[:,.;…\r\n]", RegexOptions.Compiled);

    const string Weekday = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thur|thu|fri|sat|sun";
    const string Month = "january|february|march|april|may|june|july|august|september|october|november|december|sept|jan|feb|mar|apr|jun|jul|aug|sep|oct|nov|dec";
    static readonly Regex StampRx = new(
        @"^(?:(?:" + Weekday + @")\.?,?\s+)?" +
        @"(?:(?<date>(?:" + Month + @")\.?\s+\d{1,2}(?:st|nd|rd|th)?(?:,?\s+\d{4})?|\d{1,2}\s+(?:" + Month + @")\.?(?:,?\s+\d{4})?|\d{1,2}/\d{1,2}/\d{2,4}|\d{4}-\d{1,2}-\d{1,2})" +
        @"|(?<day>today|yesterday|" + Weekday + @"))?" +
        @"(?:,?\s*(?:at\s+)?(?<clock>\d{1,2}[:.]\d{2}(?:\s*[ap]\.?\s?m\.?)?))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// A whole date/time stamp as Phone Link's accessible names write them: "Dec 7, 2026 3:45PM", "12/7/2026 at 3:45
    /// PM", "3:45 PM", "Today", "Yesterday 9:41 AM", "Monday". Null when <paramref name="seg"/> is anything more.
    /// </summary>
    public static DateTime? ParseStamp(string seg, DateTime nowLocal, CultureInfo? culture, out bool hasDate, out bool hasClock)
    {
        hasDate = hasClock = false;
        seg = seg.Trim().TrimEnd('.').Trim();
        if (seg.Length == 0 || seg.Length > 48) return null;
        var m = StampRx.Match(seg);
        if (!m.Success) return null;
        var date = m.Groups["date"].Success ? m.Groups["date"].Value : m.Groups["day"].Success ? m.Groups["day"].Value : null;
        var clockText = m.Groups["clock"].Success ? m.Groups["clock"].Value : null;
        if (date is null && clockText is null) return null;
        culture ??= CultureInfo.CurrentCulture;
        DateTime? day = date is null ? null : ParseTime(date, nowLocal, culture);
        TimeSpan? clock = clockText is null ? null : ParseClock(clockText, culture);
        if (date is not null && day is null || clockText is not null && clock is null) return null;
        hasDate = day is not null;
        hasClock = clock is not null;
        if (day is { } d && clock is { } c) return d.Date + c;
        if (day is { } dOnly) return dOnly;
        return ParseTime(clockText, nowLocal, culture);
    }

    /// <summary>"SC" for "Shannon Charles": the first letters of up to three words.</summary>
    public static string Initials(string? name) =>
        string.Concat((name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).Take(3).Select(w => char.ToUpperInvariant(w[0])));

    /// <summary>The sender's (or the conversation's) name or initials, as a piece of their own.</summary>
    static bool IsNameOrInitials(string seg, string? sender, string title)
    {
        seg = seg.Trim();
        if (seg.Length == 0) return false;
        foreach (var n in new[] { sender, title })
        {
            if (string.IsNullOrWhiteSpace(n)) continue;
            if (SameName(seg, n)) return true;
            var ini = Initials(n);
            if (ini.Length >= 1 && seg.Length <= 3 && seg == ini && Regex.IsMatch(seg, "^[A-Z]{1,3}$")) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a piece of text (a Text element inside a bubble) is metadata rather than the message: a date/time, the
    /// sender's name or initials, a status word, or the bubble's whole accessible name ("Message from …").
    /// </summary>
    public static bool IsMetadataPiece(string? piece, string? sender, string conversationTitle, DateTime nowLocal, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(piece)) return true;
        var s = piece.Trim();
        if (ParseStamp(s, nowLocal, culture, out _, out _) is not null) return true;
        if (IsNameOrInitials(s, sender, conversationTitle ?? "")) return true;
        if (IsMe(s)) return true;
        if (IsWord(s, FailedWords) || IsWord(s, IMessageWords) || IsWord(s, SmsWords) || IsWord(s, SentWords)) return true;
        if (ReceiptAt.IsMatch(s) || SentAt.IsMatch(s) && ParseTime(SentAt.Match(s).Groups["t"].Value, nowLocal, culture) is not null) return true;
        if (MessageFromStart.Match(s) is { Success: true, Groups: var g } && g["w"].Value.Length > 4 || MeSaidPrefix.IsMatch(s)) return true;
        return false;
    }

    /// <summary>"Message from &lt;name&gt;[,:.…] rest" → (name, rest). The conversation's title is tried first (names can hold dots).</summary>
    static (string Who, string After)? MessageFrom(string text, string title)
    {
        var m = MessageFromStart.Match(text);
        if (!m.Success) return null;
        var after = text[m.Length..];
        bool bareFrom = m.Groups["w"].Value.Equals("from", StringComparison.OrdinalIgnoreCase);
        string? who = null;
        int used = 0;
        var t = title.Trim();
        if (t.Length > 0 && after.StartsWith(t, StringComparison.CurrentCultureIgnoreCase) && (after.Length == t.Length || IsGap(after[t.Length]) || after[t.Length] == ':'))
        { who = after[..t.Length]; used = t.Length; }
        else if (!bareFrom && WhoUntilSep.Match(after) is { Success: true } w)
        { who = w.Groups["who"].Value; used = w.Groups["who"].Length; }
        if (who is null) return null;
        var rest = after[used..].TrimStart(' ', ':', ',', '.', ';', '…', '\r', '\n', '\t');
        return (who.Trim(), rest);
    }

    /// <summary>Removes the last segment (after a ',' / '.' / ';' / '…' / line break) when <paramref name="isMeta"/> says so; longest segment first.</summary>
    static bool PeelEnd(ref string text, Func<string, bool> isMeta)
    {
        for (int i = Math.Max(1, text.Length - 80); i < text.Length; i++)
        {
            if (IsGap(text[i]) || !IsGap(text[i - 1])) continue;
            int j = i;
            while (j > 0 && IsGap(text[j - 1])) j--;
            if (j == 0) continue; // nothing before it: that's the message
            bool sep = false;
            for (int k = j; k < i; k++) if (IsSep(text[k])) { sep = true; break; }
            if (!sep) continue;
            var seg = text[i..].TrimEnd().TrimEnd(SegSeps.ToCharArray()).Trim();
            if (seg.Length == 0 || !isMeta(seg)) continue;
            text = text[..j];
            return true;
        }
        return false;
    }

    /// <summary>The mirror of <see cref="PeelEnd"/>: the first segment, when it's metadata and something follows.</summary>
    static bool PeelStart(ref string text, Func<string, bool> isMeta)
    {
        int stop = Math.Min(text.Length - 1, 80);
        for (int i = stop; i > 0; i--)
        {
            if (IsGap(text[i - 1]) || !IsGap(text[i])) continue;
            int j = i;
            while (j < text.Length && IsGap(text[j])) j++;
            if (j >= text.Length) continue;
            bool sep = false;
            for (int k = i; k < j; k++) if (IsSep(text[k])) { sep = true; break; }
            if (!sep) continue;
            var seg = text[..i].Trim();
            if (seg.Length == 0 || !isMeta(seg)) continue;
            text = text[j..];
            return true;
        }
        return false;
    }

    static string Cap(string w) => w.Length == 0 ? w : char.ToUpper(w[0], CultureInfo.CurrentCulture) + w[1..].ToLower(CultureInfo.CurrentCulture);

    static bool IsMe(string who) => who.Trim().ToLowerInvariant() is "you" or "me" or "myself" or "du" or "tú" or "vous" or "io" or "ich" or "moi" or "yo";

    static bool SameName(string a, string b) =>
        a.Trim().Equals(b.Trim(), StringComparison.CurrentCultureIgnoreCase)
        || PhoneNumbers.Digits(a).Length >= 5 && PhoneNumbers.Same(a, b);

    /// <summary>A stable thread id for a conversation known only by its title (positive, never 0, same across runs).</summary>
    public static long ThreadIdFor(string title)
    {
        var key = PhoneNumbers.Key(title); // "(555) 123-4567" and "+1 555 123 4567" are the same conversation
        ulong h = 14695981039346656037;
        foreach (var ch in key) { h ^= ch; h *= 1099511628211; }
        long id = (long)(h & 0x3FFF_FFFF_FFFF_FFFF);
        return id == 0 ? 1 : id;
    }

    /// <summary>
    /// Builds the app's data from what was read off Phone Link's window: the conversation list, plus the bubbles of
    /// any conversations that were opened (keyed by thread id). Conversations whose bubbles weren't read get their
    /// list preview as their one message, so the list still shows something. Times are local in, UTC out.
    /// </summary>
    public static PhoneLinkData Build(IReadOnlyList<UiConversation> list, IReadOnlyDictionary<long, IReadOnlyList<UiMessage>> threads, DateTime nowLocal)
    {
        var messages = new List<PhoneMessage>();
        var byThread = new Dictionary<long, List<PhoneMessage>>();
        var conversations = new List<PhoneConversation>();
        var seen = new HashSet<long>();
        foreach (var c in list)
        {
            long tid = ThreadIdFor(c.Title);
            if (!seen.Add(tid)) continue;
            var address = c.Title;
            var thread = new List<PhoneMessage>();
            var listTime = (c.Time ?? DateTime.MinValue);
            if (threads.TryGetValue(tid, out var bubbles) && bubbles.Count > 0)
            {
                // Bubbles without a time take the one before (Phone Link shows a time on some bubbles only); the
                // ones before any time take the list's time less a minute per step, so the order holds.
                var times = new DateTime[bubbles.Count];
                DateTime? last = null;
                for (int i = 0; i < bubbles.Count; i++) { if (bubbles[i].Time is { } t) last = t; times[i] = last ?? DateTime.MinValue; }
                var anchor = times.FirstOrDefault(t => t > DateTime.MinValue);
                if (anchor == default) anchor = listTime > DateTime.MinValue ? listTime : nowLocal;
                for (int i = 0; i < bubbles.Count; i++)
                    if (times[i] == DateTime.MinValue) times[i] = anchor.AddSeconds(-(bubbles.Count - i));
                for (int i = 0; i < bubbles.Count; i++)
                {
                    var b = bubbles[i];
                    bool me = b.FromMe == true;
                    thread.Add(new PhoneMessage
                    {
                        Id = StableId(tid, b.Body, i), ThreadId = tid, Address = address, Body = b.Body,
                        Time = ToUtc(times[i]).AddTicks(i), // keep the order when times are equal
                        Direction = b.Failed ? MessageDirection.Failed : me ? MessageDirection.Sent : MessageDirection.Received,
                        Read = !(c.Unread && i == bubbles.Count - 1 && !me),
                        Service = b.Service, Receipt = me ? b.Receipt : null,
                    });
                }
            }
            else if (c.Preview.Length > 0)
            {
                bool me = c.Preview.StartsWith("You: ", StringComparison.Ordinal);
                thread.Add(new PhoneMessage
                {
                    Id = StableId(tid, c.Preview, -1), ThreadId = tid, Address = address, Body = me ? c.Preview[5..] : c.Preview,
                    Time = listTime > DateTime.MinValue ? ToUtc(listTime) : DateTime.MinValue,
                    Direction = me ? MessageDirection.Sent : MessageDirection.Received, Read = !c.Unread,
                });
            }
            messages.AddRange(thread);
            byThread[tid] = thread;
            var lastMsg = thread.LastOrDefault();
            var conv = new PhoneConversation
            {
                ThreadId = tid, Title = c.Title, AvatarName = c.Title,
                Preview = lastMsg is null ? c.Preview : ChatLayout.PreviewText(lastMsg),
                LastTime = lastMsg?.Time ?? (listTime > DateTime.MinValue ? ToUtc(listTime) : DateTime.MinValue),
                LastFromMe = lastMsg?.FromMe ?? false,
                UnreadOnPhone = c.Unread ? 1 : 0,
                MessageCount = thread.Count,
            };
            conv.Addresses.Add(address);
            conversations.Add(conv);
        }
        // Phone Link's own order is newest first already; keep it for conversations without a time.
        var ordered = conversations.Select((c, i) => (c, i)).OrderByDescending(x => x.c.LastTime == DateTime.MinValue ? DateTime.MinValue : x.c.LastTime).ThenBy(x => x.i).Select(x => x.c).ToList();
        if (conversations.Any(c => c.LastTime == DateTime.MinValue)) ordered = conversations; // can't compare: Phone Link's order
        return new PhoneLinkData { Schema = new PhoneLinkSchema(), Messages = messages, ByThread = byThread, Conversations = ordered, Contacts = new ContactBook() };
    }

    /// <summary>The same bubble gets the same id on every read (ids name bubbles in the app's views and notifications).</summary>
    static long StableId(long thread, string body, int index)
    {
        ulong h = 14695981039346656037 ^ (ulong)thread;
        foreach (var ch in body + "|" + index.ToString(CultureInfo.InvariantCulture)) { h ^= ch; h *= 1099511628211; }
        long id = (long)(h & 0x3FFF_FFFF_FFFF_FFFF);
        return id == 0 ? 1 : id;
    }

    static DateTime ToUtc(DateTime local) =>
        local == DateTime.MinValue ? DateTime.MinValue : DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
}
