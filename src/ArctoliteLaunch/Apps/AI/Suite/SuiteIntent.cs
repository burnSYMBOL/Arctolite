using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>
/// Decides whether a question is clearly about one of the user's own apps ("my calendar", "my inbox", "my notes").
/// Only clear intent counts: "what's a calendar" or "news about Mars" score 0, so ordinary questions never read the
/// user's data. Scores follow <see cref="Arctolite.Core.Apps.AI.IAITool.Match"/>: ≥ 0.5 runs the tool.
/// </summary>
public static class SuiteIntent
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    static readonly Regex CalendarMine = new(@"\b(?:my|our)\s+(?:calendars?|schedule|agenda|diary|events?|meetings?|appointments?|day|week|plans)\b", O);
    static readonly Regex CalendarWhatsOn = new(@"\b(?:what'?s|what\s+is|what\s+do\s+i\s+have|anything|is\s+there\s+anything)\s+(?:on|happening|planned|scheduled)\b(?=.*\b(?:today|tonight|tomorrow|this|next|on|week|weekend|monday|tuesday|wednesday|thursday|friday|saturday|sunday|morning|afternoon|evening|calendar)\b)", O);
    static readonly Regex CalendarFree = new(@"\b(?:am\s+i|are\s+we)\s+(?:free|busy|available|booked)\b|\bdo\s+i\s+have\s+(?:any(?:thing)?\s+)?(?:meetings?|events?|appointments?|plans|calls?)\b|\bwhen\s+is\s+my\s+next\s+(?:meeting|event|appointment|call)\b|\bmy\s+next\s+(?:meeting|event|appointment)\b", O);

    static readonly Regex RemindersMine = new(@"\bmy\s+(?:reminders?|to-?dos?|to\s+do\s+list|tasks?|todo\s+list)\b", O);
    static readonly Regex RemindersDue = new(@"\b(?:what'?s|what\s+is|anything|is\s+anything|what\s+have\s+i\s+got|what\s+do\s+i\s+have)\s+(?:(?:still|left|else)\s+)?(?:overdue|due)\b(?!\s+(?:date|process|diligence|to\b))|\b(?:overdue|due\s+(?:today|tomorrow|this\s+week))\s+(?:reminders?|tasks?|to-?dos?)\b", O);

    static readonly Regex MailMine = new(@"\bmy\s+(?:unread\s+|new\s+|latest\s+|recent\s+)?(?:e-?mails?|mail|inbox|messages)\b|\b(?:unread|new)\s+(?:e-?mails?|mail)\b|\bin\s+my\s+inbox\b|\bany\s+(?:new\s+)?(?:e-?mails?|mail)\b", O);

    static readonly Regex NotesMine = new(@"\bmy\s+notes?\b|\bnotes?\s+(?:i\s+(?:wrote|made|took|saved))\b|\b(?:find|search|show|open|where'?s|where\s+is)\s+(?:the\s+|a\s+|my\s+)?note\b", O);
    static readonly Regex NotesQueryRx = new(@"\b(?:notes?|wrote|saved)\b\s*(?:about|on|called|named|titled|for|mentioning|with|regarding|re:?)\s+(?<q>.+)$|\b(?:in|from|search)\s+my\s+notes?\s+(?:for\s+)?(?<q2>.+)$|\b(?<q3>.+?)\s+in\s+my\s+notes\b", O);

    static readonly Regex NewsMine = new(@"\bmy\s+(?:news\s*)?feeds?\b|\bmy\s+news\b|\bmy\s+(?:rss|subscriptions)\b|\bin\s+my\s+(?:feeds?|news)\b|\bfeeds?\s+i\s+follow\b|\bsites\s+i\s+follow\b", O);
    static readonly Regex NewsTopicRx = new(@"\b(?:about|on|regarding|mentioning)\s+(?<t>[^?.!]+)", O);

    static readonly Regex WeatherWord = new(@"\b(?:weather|forecast|temperature|rain(?:ing|y)?|snow(?:ing)?|sunny|umbrella|cold|hot|warm)\b", O);
    static readonly Regex WeatherHere = new(@"\b(?:here|outside|at\s+home|my\s+(?:place|city|town|location|area)|where\s+i\s+(?:am|live)|local)\b", O);
    static readonly Regex WeatherElsewhere = new(@"\b(?:in|for|at|near)\s+(?!(?:the\s+)?(?:morning|afternoon|evening|night|weekend|week|day|days|hours?|moment)\b|the\s+next\b|today\b|tonight\b|tomorrow\b|(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b|home\b|my\b|here\b|this\b|next\b|now\b|a\s+(?:bit|while|walk|run)\b|\d)\p{L}[\p{L}'\-.]+", O);
    static readonly Regex WeatherAsk = new(@"\b(?:what'?s|what\s+is|how'?s|how\s+is|will\s+it|is\s+it|do\s+i\s+need|should\s+i)\b", O);

    static readonly Regex MusicRx = new(@"\b(?:what'?s|what\s+is)\s+(?:playing|this\s+song|the\s+song|on\s+(?:now|in\s+music))\b|\bnow\s+playing\b|\bwhat\s+song\s+is\s+(?:this|playing)\b|\bcurrent\s+(?:song|track)\b|\bwho\s+(?:sings|is\s+singing)\s+this\b", O);

    public static double Calendar(string q)
    {
        if (SuiteRequests.LooksLikeAction(q)) return 0;
        if (CalendarFree.IsMatch(q) || CalendarMine.IsMatch(q) && !RemindersMine.IsMatch(q)) return 0.95;
        if (CalendarWhatsOn.IsMatch(q)) return 0.85;
        return 0;
    }

    public static double Reminders(string q)
    {
        if (SuiteRequests.LooksLikeAction(q)) return 0;
        if (RemindersMine.IsMatch(q)) return 0.95;
        if (RemindersDue.IsMatch(q)) return 0.85;
        return 0;
    }

    public static double Mail(string q) => MailMine.IsMatch(q) && !SuiteRequests.LooksLikeAction(q) ? 0.95 : 0;

    public static double Notes(string q)
    {
        if (SuiteRequests.LooksLikeAction(q)) return 0;
        return NotesMine.IsMatch(q) ? 0.95 : 0;
    }

    public static double News(string q) => NewsMine.IsMatch(q) ? 0.95 : 0;

    /// <summary>The weather at the user's own place: "here", "outside", "at home", or a weather question naming no place.</summary>
    public static double Weather(string q)
    {
        if (!WeatherWord.IsMatch(q)) return 0;
        if (WeatherHere.IsMatch(q)) return 0.9;
        if (WeatherElsewhere.IsMatch(q)) return 0;
        return WeatherAsk.IsMatch(q) || q.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3 ? 0.6 : 0;
    }

    public static double Music(string q) => MusicRx.IsMatch(q) ? 0.9 : 0;

    /// <summary>What to look for in the notes ("find my note about the boiler" → "the boiler"); the whole question when nothing's named.</summary>
    public static string NotesQuery(string q)
    {
        var m = NotesQueryRx.Match(q.Trim().TrimEnd('?', '.', '!'));
        if (m.Success)
        {
            var g = m.Groups["q"].Success ? m.Groups["q"] : m.Groups["q2"].Success ? m.Groups["q2"] : m.Groups["q3"];
            var s = Regex.Replace(g.Value, @"^(?:find|search|show|where'?s|where\s+is|what\s+did\s+i\s+write\s+about)\s+", "", O).Trim();
            if (s.Length > 0) return s;
        }
        return Regex.Replace(q, @"\b(?:find|search|show|open|my|notes?|in|for|about|the|a|where'?s|where\s+is|what|did|i|write|wrote)\b", " ", O).Trim();
    }

    /// <summary>A topic to narrow the feeds to ("what's new in my feeds about AI" → "AI"), or null.</summary>
    public static string? NewsTopic(string q)
    {
        var m = NewsTopicRx.Match(q);
        if (!m.Success) return null;
        var t = m.Groups["t"].Value.Trim();
        return t.Length > 1 ? t : null;
    }

    /// <summary>"Am I free…?", "Am I busy…?": answer with free time, not just a list.</summary>
    public static bool AsksFree(string q) => Regex.IsMatch(q, @"\b(?:free|busy|available|booked)\b", O);

    /// <summary>"When is my next meeting?"</summary>
    public static bool AsksNext(string q) => Regex.IsMatch(q, @"\bnext\s+(?:meeting|event|appointment|call)\b", O);

    public static bool AsksOverdue(string q) => Regex.IsMatch(q, @"\boverdue\b|\blate\b|\bmissed\b", O);

    public static bool AsksUnreadOnly(string q) => Regex.IsMatch(q, @"\b(?:unread|new)\b", O);
}
