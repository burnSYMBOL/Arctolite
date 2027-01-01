using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>The kinds of <see cref="ToolAction"/> the suite understands.</summary>
public static class SuiteActionKinds
{
    public const string ReminderAdd = "reminders.add";
    public const string CalendarAdd = "calendar.add";
    public const string NoteAdd = "notes.add";
}

/// <summary>A reminder to add (<see cref="SuiteActionKinds.ReminderAdd"/>). <see cref="Due"/> is local time.</summary>
public sealed record ReminderPayload(string Title, DateTime? Due = null, bool HasTime = false, string? RRule = null,
    ReminderPriority Priority = ReminderPriority.None, bool Flagged = false, string? Notes = null, string? List = null);

/// <summary>An event to add (<see cref="SuiteActionKinds.CalendarAdd"/>). Local wall-clock times; all-day events end the day after.</summary>
public sealed record EventPayload(string Title, DateTime Start, DateTime End, bool AllDay, string? Location = null, string? Notes = null,
    string? Calendar = null, string? RRule = null);

/// <summary>A quick note to save in Arctolite Notes (<see cref="SuiteActionKinds.NoteAdd"/>), Markdown.</summary>
public sealed record NotePayload(string Text, string? Title = null);

/// <summary>
/// Turns requests like "remind me to call mum at 6", "add lunch with Sam Friday 1pm to my calendar" or "note to self:
/// buy stamps" into a <see cref="ToolAction"/> the user confirms; builds actions from an answer ("Save answer to
/// Notes"); and describes any of them for the confirm card. Nothing here changes any data — see SuiteActions.
/// </summary>
public static class SuiteRequests
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    const string Lead = @"^\s*(?:(?:hey|ok|okay)\s+)?(?:(?:please|can\s+you|could\s+you|would\s+you|will\s+you)\s+)?";

    static readonly Regex ReminderRx = new(Lead + @"(?:remind\s+me|set\s+(?:a|me\s+a)\s+reminder|add\s+(?:a\s+)?reminder|create\s+(?:a\s+)?reminder|new\s+reminder|make\s+(?:a\s+)?reminder)\b\s*(?:to|that|about|for|of|:|-)?\s*(?<rest>.+?)\s*[.!?]*\s*$", O);
    static readonly Regex ListRx = new(Lead + @"(?:add|put)\s+(?<item>.+?)\s+(?:to|on)\s+(?:my\s+|the\s+)?(?<list>[\p{L}\p{N}' -]{1,40}?)\s+list\s*[.!]*\s*$", O);
    static readonly Regex ToRemindersRx = new(Lead + @"(?:add|put)\s+(?<item>.+?)\s+(?:to|on|in)\s+(?:my\s+)?(?:reminders|to-?dos?|to\s+do\s+list|todo\s+list|tasks)\s*[.!]*\s*$", O);

    static readonly Regex CalendarToRx = new(Lead + @"(?:add|put|schedule|create|book|make|pencil\s+in|set\s+up|block(?:\s+out)?)\s+(?:an?\s+|the\s+)?(?<rest>.+?)\s+(?:to|in|on|into)\s+(?:my\s+|the\s+|our\s+)?(?:calendar|diary|schedule|agenda)\b(?<tail>.*?)\s*[.!]*\s*$", O);
    static readonly Regex CalendarEventRx = new(Lead + @"(?:schedule|book|create|add|set\s+up|make|arrange)\s+(?:an?\s+|the\s+|new\s+)?(?<noun>event|meeting|appointment|call|calendar\s+event)\b\s*(?<conn>called|named|titled|for|with|about|:)?\s*(?<rest>.*?)\s*[.!]*\s*$", O);

    static readonly Regex NoteRx = new(Lead + @"(?:make|take|create|add|save|jot\s+down)\s+(?:a\s+|an\s+)?(?:new\s+|quick\s+)?note\b(?:\s+to\s+(?:self|myself))?\s*(?:that|saying|of|:|-)?\s*(?<rest>.+?)\s*$", O | RegexOptions.Singleline);
    static readonly Regex NoteSelfRx = new(@"^\s*note\s+to\s+(?:self|myself)\s*[:,-]?\s*(?<rest>.+?)\s*$", O | RegexOptions.Singleline);
    static readonly Regex ToNotesRx = new(Lead + @"(?:add|save|put|write|jot\s+down)\s+(?<rest>.+?)\s+(?:to|in|into)\s+(?:my\s+|a\s+)?notes?\s*[.!]*\s*$", O | RegexOptions.Singleline);

    static readonly Regex DurationRx = new(@"\bfor\s+(?<n>\d+(?:[.,]\d+)?|an?|one|two|three|four|five|six|half\s+an?)\s+(?<u>hours?|hrs?|h|minutes?|mins?|m)\b", O);
    static readonly Regex SpanRx = new(@"\b(?:from\s+)?(?<a>\d{1,2})(?::(?<am>\d{2}))?\s*(?<ap>am|pm|a\.m\.|p\.m\.)?\s*(?:-|–|to|until|till)\s*(?<b>\d{1,2})(?::(?<bm>\d{2}))?\s*(?<bp>am|pm|a\.m\.|p\.m\.)?\b", O);
    // Case-sensitive: a place is capitalised ("at Café Rouge", "in Room 4"); "at 5" and "in the morning" aren't places.
    static readonly Regex LocationRx = new(@"\s(?:at|in)\s+(?<loc>(?:the\s+)?\p{Lu}[\p{L}\p{N}'’&.-]*(?:\s+(?:of\s+|de\s+|on\s+)?\p{Lu}?[\p{L}\p{N}'’&.-]+)*)\s*$", RegexOptions.CultureInvariant);
    static readonly HashSet<string> NotPlaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday", "January", "February", "March", "April", "May",
        "June", "July", "August", "September", "October", "November", "December", "Noon", "Midnight", "Midday", "Christmas", "Easter",
    };

    /// <summary>True when the text asks to add a reminder, event or note (to a list of any name, too).</summary>
    public static bool LooksLikeAction(string text) =>
        Parse(text, DateTime.Now) is not null || AppRequests.Parse(text, DateTime.Now) is not null || ListRx.IsMatch(text) && !Regex.IsMatch(text, @"\b(?:reading|shopping\s+cart|wish)\s+list\b", O);

    static readonly Regex TimeHint = new(@"\b\d{1,2}(?::\d{2})?\s*(?:am|pm|a\.m\.|p\.m\.)|\b\d{1,2}:\d{2}\b|\bat\s+\d{1,2}\b|\b(?:noon|midday|midnight|morning|afternoon|evening|tonight|next\s+week|in\s+\d+\s+(?:days?|weeks?))\b", O);
    static readonly Regex Vague = new(@"^(?:this|that|it|these|those|the\s+(?:answer|above|last\s+answer))$", O);

    /// <summary>
    /// The action a request asks for, or null when it isn't one. <paramref name="reminderLists"/> are the names of
    /// the user's reminder lists ("add milk to my shopping list" only counts when there is a Shopping list).
    /// </summary>
    public static ToolAction? Parse(string text, DateTime now, IReadOnlyCollection<string>? reminderLists = null)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > 2000) return null;

        // Notes: "about X" asks for writing ("make a note about photosynthesis"), and "this"/"it" means an answer
        // (the chat's own "Save to Notes" button does that), so neither is taken as the note's text.
        if (NoteSelfRx.Match(text) is { Success: true } ns) return Note(new NotePayload(Clean(ns.Groups["rest"].Value)));
        if (NoteRx.Match(text) is { Success: true } nm && Clean(nm.Groups["rest"].Value) is { Length: > 0 } nt && !nt.StartsWith("about ", StringComparison.OrdinalIgnoreCase) && !Vague.IsMatch(nt))
            return Note(new NotePayload(nt));
        if (ToNotesRx.Match(text) is { Success: true } tn && Clean(tn.Groups["rest"].Value) is { Length: > 0 } tt && !Vague.IsMatch(tt)) return Note(new NotePayload(tt));

        if (ReminderRx.Match(text) is { Success: true } rm) return Reminder(ParseReminder(rm.Groups["rest"].Value, now));
        if (ToRemindersRx.Match(text) is { Success: true } tr) return Reminder(ParseReminder(tr.Groups["item"].Value, now));

        if (CalendarToRx.Match(text) is { Success: true } cm)
            return Event(ParseEvent(cm.Groups["rest"].Value + " " + cm.Groups["tail"].Value, now));
        if (CalendarEventRx.Match(text) is { Success: true } ce)
        {
            var noun = ce.Groups["noun"].Value.ToLowerInvariant().Replace("calendar ", "");
            var conn = ce.Groups["conn"].Value.ToLowerInvariant();
            var rest = ce.Groups["rest"].Value;
            // "Create a meeting agenda for…" is a writing request; an event needs a day or a time.
            if (rest.Trim().Length == 0 || !DateHint.IsMatch(rest) && !TimeHint.IsMatch(rest)) return null;
            var spec = conn is "with" or "about" ? Cap(noun) + " " + conn + " " + rest
                : conn is "for" && noun != "event" ? Cap(noun) + " for " + rest
                : rest;
            return Event(ParseEvent(spec, now, noun == "event" ? null : Cap(noun)));
        }

        if (ListRx.Match(text) is { Success: true } lm && reminderLists is not null)
        {
            var list = lm.Groups["list"].Value.Trim();
            var found = reminderLists.FirstOrDefault(l => string.Equals(l, list, StringComparison.CurrentCultureIgnoreCase));
            if (found is not null) return Reminder(ParseReminder(lm.Groups["item"].Value, now) with { List = found });
        }
        return null;
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    static string Clean(string s) => s.Trim().Trim('"', '“', '”').Trim();

    /// <summary>Reads a reminder the way Arctolite Reminders' quick add does ("call mum at 6" → "Call mum", today 18:00).</summary>
    public static ReminderPayload ParseReminder(string text, DateTime now)
    {
        var r = QuickAddParser.Parse(text.Trim().TrimEnd('.', '!', '?'), now);
        var title = Cap(Regex.Replace(r.Title, @"^(?:to|that|about)\s+", "", O).Trim());
        if (title.Length == 0) title = Cap(text.Trim());
        // A time that's already passed today means tomorrow ("at 6" said at 19:00).
        var due = r.Due;
        if (due is { } d && r.HasTime && d < now && d.Date == now.Date && !Regex.IsMatch(text, @"\btoday\b", O)) due = d.AddDays(1);
        return new ReminderPayload(title, due, r.HasTime && due is not null, r.RRule, r.Priority, r.Flagged);
    }

    /// <summary>Reads an event ("lunch with Sam Friday 1pm for 90 minutes at Café Rouge").</summary>
    public static EventPayload ParseEvent(string text, DateTime now, string? defaultTitle = null)
    {
        var s = " " + text.Trim().TrimEnd('.', '!', '?') + " ";
        TimeSpan? length = null;
        TimeSpan? endTime = null;
        if (DurationRx.Match(s) is { Success: true } dm)
        {
            var n = dm.Groups["n"].Value.ToLowerInvariant().Replace(',', '.');
            double v = n.StartsWith("half") ? 0.5 : n switch { "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, _ => double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 1 };
            var u = dm.Groups["u"].Value.ToLowerInvariant();
            length = u.StartsWith('h') ? TimeSpan.FromMinutes(Math.Round(v * 60)) : TimeSpan.FromMinutes(Math.Round(v));
            s = s.Remove(dm.Index, dm.Length).Insert(dm.Index, " ");
        }
        if (SpanRx.Match(s) is { Success: true } sm && (sm.Groups["ap"].Success || sm.Groups["bp"].Success || sm.Groups["am"].Success || sm.Value.Contains("from", StringComparison.OrdinalIgnoreCase)))
        {
            int a = int.Parse(sm.Groups["a"].Value, CultureInfo.InvariantCulture), b = int.Parse(sm.Groups["b"].Value, CultureInfo.InvariantCulture);
            int am = sm.Groups["am"].Success ? int.Parse(sm.Groups["am"].Value, CultureInfo.InvariantCulture) : 0;
            int bm = sm.Groups["bm"].Success ? int.Parse(sm.Groups["bm"].Value, CultureInfo.InvariantCulture) : 0;
            bool aPm = sm.Groups["ap"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase), bPm = sm.Groups["bp"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase);
            bool aAm = sm.Groups["ap"].Value.StartsWith("a", StringComparison.OrdinalIgnoreCase), bAm = sm.Groups["bp"].Value.StartsWith("a", StringComparison.OrdinalIgnoreCase);
            // "2-4pm": the afternoon for both; "11-1pm": 11 in the morning to 1 in the afternoon.
            int ah = To24(a, aPm || (!aAm && bPm && a <= b && b != 12), aAm);
            int bh = To24(b, bPm || (!bAm && aPm), bAm);
            if (!sm.Groups["ap"].Success && !sm.Groups["bp"].Success && ah is >= 1 and <= 7) { ah += 12; if (bh < ah) bh += 12; }
            if (bh * 60 + bm <= ah * 60 + am && bh < 12) bh += 12;
            if (ah < 24 && bh < 24)
            {
                endTime = new TimeSpan(bh, bm, 0);
                s = s.Remove(sm.Index, sm.Length).Insert(sm.Index, $" at {ah}:{am:00} ");
            }
        }
        string? location = null;
        var trimmed = s.TrimEnd();
        if (LocationRx.Match(trimmed) is { Success: true } lm && !NotPlaces.Contains(lm.Groups["loc"].Value.Split(' ')[0].Replace("the ", "")))
        {
            location = lm.Groups["loc"].Value.Trim();
            s = trimmed[..lm.Index] + " ";
        }

        var r = QuickAddParser.Parse(s.Trim(), now);
        var title = Cap(r.Title.Trim());
        if (title.Length == 0) title = defaultTitle ?? "Event";
        DateTime start, end;
        bool allDay;
        if (r.Due is { } due && r.HasTime)
        {
            if (due < now && due.Date == now.Date && !Regex.IsMatch(text, @"\btoday\b", O) && r.RRule is null) due = due.AddDays(1);
            allDay = false;
            start = due;
            end = endTime is { } et ? due.Date + et : due + (length ?? TimeSpan.FromHours(1));
            if (end <= start) end = start + (length ?? TimeSpan.FromHours(1));
        }
        else
        {
            allDay = true;
            start = (r.Due ?? now).Date;
            int days = length is { TotalDays: >= 1 } l ? (int)Math.Ceiling(l.TotalDays) : 1;
            end = start.AddDays(days);
        }
        return new EventPayload(title, start, end, allDay, location, null, null, r.RRule);
    }

    static int To24(int h, bool pm, bool am)
    {
        if (h == 12) return pm || !am ? 12 : 0;
        return pm ? h + 12 : h;
    }

    // ───────── payloads ─────────

    public static ToolAction Reminder(ReminderPayload p) => new(SuiteActionKinds.ReminderAdd, "Add to Reminders", JsonSerializer.Serialize(p, Json));
    public static ToolAction Event(EventPayload p) => new(SuiteActionKinds.CalendarAdd, "Add to Calendar", JsonSerializer.Serialize(p, Json));
    public static ToolAction Note(NotePayload p) => new(SuiteActionKinds.NoteAdd, "Save to Notes", JsonSerializer.Serialize(p, Json));

    public static T? Payload<T>(ToolAction a) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(a.Json, Json); }
        catch (JsonException) { return null; }
    }

    // ───────── words for the confirm card ─────────

    /// <summary>One or two lines saying exactly what Confirm will do.</summary>
    public static string Describe(ToolAction a, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        switch (a.Kind)
        {
            case SuiteActionKinds.ReminderAdd when Payload<ReminderPayload>(a) is { } r:
                {
                    var sb = new StringBuilder($"Add the reminder “{r.Title}”");
                    if (r.Due is { } d) sb.Append(' ').Append(When(d, r.HasTime, now, culture));
                    if (RepeatText(r.RRule) is { } rep) sb.Append(", ").Append(rep);
                    if (r.Priority != ReminderPriority.None) sb.Append(", ").Append(r.Priority.ToString().ToLowerInvariant()).Append(" priority");
                    if (r.Flagged) sb.Append(", flagged");
                    sb.Append(" to ").Append(r.List is { Length: > 0 } l ? $"your {l} list" : "Arctolite Reminders").Append('.');
                    return sb.ToString();
                }
            case SuiteActionKinds.CalendarAdd when Payload<EventPayload>(a) is { } e:
                {
                    var sb = new StringBuilder($"Add “{e.Title}” to your calendar ");
                    if (e.AllDay)
                    {
                        int days = Math.Max(1, (int)Math.Round((e.End - e.Start).TotalDays));
                        sb.Append(DayText(e.Start, now, culture)).Append(days > 1 ? $" for {days} days" : ", all day");
                    }
                    else
                    {
                        sb.Append(DayText(e.Start, now, culture)).Append(", ").Append(SuiteTime.Time(e.Start, culture)).Append('–')
                          .Append(e.End.Date == e.Start.Date ? SuiteTime.Time(e.End, culture) : DayText(e.End, now, culture) + " " + SuiteTime.Time(e.End, culture));
                    }
                    if (RepeatText(e.RRule) is { } rep) sb.Append(", ").Append(rep);
                    if (e.Location is { Length: > 0 } loc) sb.Append(" at ").Append(loc);
                    if (e.Calendar is { Length: > 0 } cal) sb.Append(" (").Append(cal).Append(')');
                    return sb.Append('.').ToString();
                }
            case SuiteActionKinds.NoteAdd when Payload<NotePayload>(a) is { } n:
                {
                    var preview = Plain(n.Text).Replace('\n', ' ').Trim();
                    if (preview.Length > 90) preview = preview[..90].TrimEnd() + "…";
                    var title = n.Title is { Length: > 0 } t ? $"“{t}”" : $"“{preview}”";
                    return $"Save a new note {title} in Arctolite Notes.";
                }
        }
        return AppRequests.Describe(a) ?? a.Label;
    }

    static string DayText(DateTime d, DateTime now, CultureInfo c)
    {
        if (d.Date == now.Date) return "today";
        if (d.Date == now.Date.AddDays(1)) return "tomorrow";
        if (d.Date > now.Date && d.Date < now.Date.AddDays(7)) return "on " + d.ToString("dddd", c);
        return "on " + d.ToString(d.Year == now.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", c);
    }

    static string When(DateTime d, bool hasTime, DateTime now, CultureInfo c) =>
        "for " + (DayText(d, now, c) is var day && day.StartsWith("on ", StringComparison.Ordinal) ? day[3..] : day) + (hasTime ? " at " + SuiteTime.Time(d, c) : "");

    /// <summary>"repeats weekly", "repeats every 2 weeks on Mon, Thu" (null when it doesn't repeat).</summary>
    public static string? RepeatText(string? rrule)
    {
        if (string.IsNullOrEmpty(rrule)) return null;
        var parts = rrule.Split(';').Select(p => p.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0].ToUpperInvariant(), p => p[1].ToUpperInvariant());
        parts.TryGetValue("FREQ", out var f);
        int n = parts.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var x) ? x : 1;
        string unit = f switch { "DAILY" => "day", "WEEKLY" => "week", "MONTHLY" => "month", "YEARLY" => "year", _ => "" };
        if (unit.Length == 0) return "repeats";
        var text = n == 1 ? "repeats " + (f == "DAILY" ? "daily" : f!.ToLowerInvariant()) : $"repeats every {n} {unit}s";
        if (parts.TryGetValue("BYDAY", out var byDay))
            text += byDay == "MO,TU,WE,TH,FR" ? " on weekdays" : " on " + string.Join(", ", byDay.Split(',').Select(d => d switch { "MO" => "Mon", "TU" => "Tue", "WE" => "Wed", "TH" => "Thu", "FR" => "Fri", "SA" => "Sat", "SU" => "Sun", _ => d }));
        return text;
    }

    /// <summary>The card shown for a request that was understood (an instant answer: no model needed).</summary>
    public static ToolOutput Card(ToolAction a, DateTime now)
    {
        if (a.Kind is not (SuiteActionKinds.ReminderAdd or SuiteActionKinds.CalendarAdd or SuiteActionKinds.NoteAdd)) return AppRequests.Card(a);
        var what = Describe(a, now);
        var (key, title) = a.Kind switch
        {
            SuiteActionKinds.ReminderAdd => ("quickadd", "New reminder"),
            SuiteActionKinds.CalendarAdd => ("quickadd", "New event"),
            _ => ("quickadd", "New note"),
        };
        var md = $"**{title}**\n\n{what}\n\nNothing is saved until you tap **{a.Label}**.";
        return new ToolOutput(key, title, what, md, Instant: true) { Action = a };
    }

    // ───────── actions from an answer ─────────

    /// <summary>"Save answer to Notes": the question as the heading, the answer, and its sources as links.</summary>
    public static ToolAction NoteFromAnswer(string question, string answerMarkdown, IReadOnlyList<AISource>? sources = null)
    {
        var q = question.Trim();
        var title = q.Length > 80 ? q[..80].TrimEnd() + "…" : q;
        var sb = new StringBuilder();
        if (title.Length > 0) sb.Append("# ").Append(title.Replace('\n', ' ')).Append("\n\n");
        sb.Append(answerMarkdown.Trim());
        if (sources is { Count: > 0 })
        {
            sb.Append("\n\n## Sources\n");
            foreach (var s in sources) sb.Append("- [").Append(s.Number).Append("] [").Append(s.Title.Replace("]", ")")).Append("](").Append(s.Url).Append(")\n");
        }
        sb.Append("\n\n_Saved from Arctolite AI_\n");
        return Note(new NotePayload(sb.ToString(), title.Length > 0 ? title : null));
    }

    /// <summary>
    /// "Make a reminder from this answer": titled after the question (or the answer's first sentence), with the answer
    /// as notes and the first date the answer mentions as its due date (none when it mentions none).
    /// </summary>
    public static ToolAction ReminderFromAnswer(string question, string answerMarkdown, DateTime now)
    {
        var plain = Plain(answerMarkdown);
        var (due, hasTime) = FirstDate(plain, now);
        var title = TitleFrom(question, plain);
        var notes = plain.Length > 2000 ? plain[..2000] + "…" : plain;
        return Reminder(new ReminderPayload(title, due, hasTime && due is not null, Notes: notes));
    }

    /// <summary>
    /// "Add to calendar" from an answer: the first date (and time) the answer mentions, an hour long (all day without a
    /// time); today, all day, when it names no date — the confirm card shows which.
    /// </summary>
    public static ToolAction EventFromAnswer(string question, string answerMarkdown, DateTime now)
    {
        var plain = Plain(answerMarkdown);
        var (due, hasTime) = FirstDate(plain, now);
        var title = TitleFrom(question, plain);
        var notes = plain.Length > 2000 ? plain[..2000] + "…" : plain;
        var p = due is { } d && hasTime
            ? new EventPayload(title, d, d.AddHours(1), false, Notes: notes)
            : new EventPayload(title, (due ?? now).Date, (due ?? now).Date.AddDays(1), true, Notes: notes);
        return Event(p);
    }

    static readonly Regex DateHint = new(@"\b(?:today|tonight|tomorrow|monday|tuesday|wednesday|thursday|friday|saturday|sunday|jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?|\d{4}-\d{1,2}-\d{1,2}|\d{1,2}[/.]\d{1,2}(?:[/.]\d{2,4})?)\b", O);

    /// <summary>The first date a text mentions (sentence by sentence, using Reminders' quick-add reader).</summary>
    public static (DateTime? Due, bool HasTime) FirstDate(string text, DateTime now)
    {
        foreach (var sentence in Regex.Split(text, @"(?<=[.!?])\s+|\n+").Take(40))
        {
            if (!DateHint.IsMatch(sentence)) continue;
            var r = QuickAddParser.Parse(sentence, now);
            if (r.Due is { } d) return (d, r.HasTime);
        }
        return (null, false);
    }

    static string TitleFrom(string question, string plain)
    {
        var q = question.Trim().TrimEnd('?', '.', '!');
        if (q.Length is > 0 and <= 100) return Cap(q);
        var first = Regex.Split(plain, @"(?<=[.!?])\s+").FirstOrDefault()?.Trim() ?? "Reminder";
        return first.Length > 100 ? first[..100].TrimEnd() + "…" : first;
    }

    /// <summary>Markdown to plain text (no citations, emphasis, headings or link addresses).</summary>
    public static string Plain(string md)
    {
        var s = Regex.Replace(md, @"\[(\d{1,3})\](?!\()", "");             // [2] citations
        s = Regex.Replace(s, @"!\[[^\]]*\]\([^)]*\)", "");                  // images
        s = Regex.Replace(s, @"\[([^\]]+)\]\(([^)]+)\)", "$1");              // links
        s = Regex.Replace(s, @"^\s{0,3}#{1,6}\s*", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"(\*\*|__|\*|_|`{1,3}|~~)", "");
        s = Regex.Replace(s, @"^\s*[-*+]\s+", "• ", RegexOptions.Multiline);
        s = Regex.Replace(s, @"[ \t]+", " ");
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }
}
