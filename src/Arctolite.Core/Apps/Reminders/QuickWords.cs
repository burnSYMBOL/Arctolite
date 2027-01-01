using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Calendar;

namespace Arctolite.Core.Apps.Reminders;

/// <summary>A typed line with everything <see cref="QuickAddParser"/> finds, and tags, a list, an early reminder.</summary>
public sealed record QuickWordsResult(QuickAddResult Base, IReadOnlyList<string> Tags, string? List, int? Early)
{
    public string Title => Base.Title;
    public DateTime? Due => Base.Due;
    public bool HasTime => Base.HasTime;
    public string? RRule => Base.RRule;
    public bool FoundAnything => Base.FoundAnything || Tags.Count > 0 || List is not null || Early is not null;
}

/// <summary>
/// More of what people type: "#home", "/Shopping" or "in the Shopping list", "10 minutes before", "every first Monday
/// of the month", "every month on the 15th", "every 3 hours", "every evening", "until 5 May", "for 10 times". What is
/// left goes to <see cref="QuickAddParser"/>.
/// </summary>
public static class QuickWords
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Days = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thu|fri|sat|sun";
    const string Num = @"\d+|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve";
    static readonly Regex TagRx = new(@"(?<=^|\s)#(?<t>[\p{L}\p{N}_-]*\p{L}[\p{L}\p{N}_-]*)", O);
    static readonly Regex EarlyRx = new(@"(?:,?\s*(?:and\s+)?(?:remind me|alert me|alert|with a reminder)\s+)?\b(?<n>" + Num + @")\s+(?<u>minutes?|mins?|hours?|hrs?|days?|weeks?)\s+(?:before(?:hand)?|earlier|early|in advance)\b", O);
    static readonly Regex NthRx = new(@"\b(?:every|each|on the)\s+(?<o>first|1st|second|2nd|third|3rd|fourth|4th|last)\s+(?<d>" + Days + @")(?<m>\s+(?:of|in)\s+(?:the|each|every)\s+month)?\b", O);
    static readonly Regex MonthDayRx = new(@"\b(?:(?:every|each)\s+month\s+on\s+(?:the\s+)?(?<a>\d{1,2})(?:st|nd|rd|th)?|(?:on\s+)?the\s+(?<b>\d{1,2})(?:st|nd|rd|th)?\s+of\s+(?:every|each)\s+month|every\s+(?<c>\d{1,2})(?:st|nd|rd|th)(?:\s+of\s+the\s+month)?|(?:every|each|the)\s+(?<last>last\s+day\s+of\s+(?:the|every|each)\s+month))\b", O);
    static readonly Regex HoursRx = new(@"\bevery\s+(?:(?<other>other)\s+)?(?:(?<n>" + Num + @")\s+)?hours?\b|\b(?<w>hourly)\b", O);
    static readonly Regex PartRx = new(@"\b(?:every|each)\s+(?<p>morning|afternoon|evening|night)\b", O);
    static readonly Regex UntilRx = new(@"\buntil\s+(?<d>.+)$", O);
    static readonly Regex TimesRx = new(@"\b(?:for\s+)?(?<n>\d{1,3})\s+times\b", O);

    public static QuickWordsResult Parse(string text, DateTime now, IEnumerable<string>? lists = null, bool? dayFirst = null)
    {
        var s = " " + text + " "; string Cut(Match m) => s[..m.Index] + " " + s[(m.Index + m.Length)..];
        var tags = new List<string>(); foreach (Match m in TagRx.Matches(s)) if (!tags.Contains(m.Groups["t"].Value, StringComparer.CurrentCultureIgnoreCase)) tags.Add(m.Groups["t"].Value); if (tags.Count > 0) s = TagRx.Replace(s, " ");
        string? list = null;
        foreach (var l in (lists ?? []).Where(l => l.Trim().Length > 0).OrderByDescending(l => l.Length))
        {
            var e = Regex.Escape(l.Trim()); var m = Regex.Match(s, @"(?<=\s)/" + e + @"(?=\s|$)|(?<=\s)(?:in|to|on|into)\s+(?:the\s+|my\s+)?" + e + @"\s+list(?=\s|$)", O); if (!m.Success) continue; list = l; s = Cut(m); break;
        }
        int? early = null; if (EarlyRx.Match(s) is { Success: true } em) { early = Math.Min(60 * 24 * 60, Number(em.Groups["n"].Value) * (em.Groups["u"].Value.ToLowerInvariant()[0] switch { 'm' => 1, 'h' => 60, 'd' => 1440, _ => 10080 })); s = Cut(em); }

        string? rule = null; TimeSpan? time = null; bool hourly = false;
        if (NthRx.Match(s) is { Success: true } nm && (nm.Groups["m"].Success || nm.Value.TrimStart().StartsWith("e", StringComparison.OrdinalIgnoreCase) && !nm.Groups["o"].Value.Equals("second", StringComparison.OrdinalIgnoreCase)))
        { int o = nm.Groups["o"].Value.ToLowerInvariant() switch { "first" or "1st" => 1, "second" or "2nd" => 2, "third" or "3rd" => 3, "fourth" or "4th" => 4, _ => -1 }; rule = $"FREQ=MONTHLY;BYDAY={o}{nm.Groups["d"].Value[..2].ToUpperInvariant()}"; s = Cut(nm); }
        else if (MonthDayRx.Match(s) is { Success: true } mm)
        { int d = mm.Groups["last"].Success ? -1 : int.Parse(mm.Groups["a"].Success ? mm.Groups["a"].Value : mm.Groups["b"].Success ? mm.Groups["b"].Value : mm.Groups["c"].Value); if (d is -1 or >= 1 and <= 31) { rule = "FREQ=MONTHLY;BYMONTHDAY=" + d; s = Cut(mm); } }
        else if (HoursRx.Match(s) is { Success: true } hm) { int n = hm.Groups["other"].Success ? 2 : hm.Groups["n"].Success ? Number(hm.Groups["n"].Value) : 1; rule = "FREQ=HOURLY" + (n > 1 ? ";INTERVAL=" + n : ""); s = Cut(hm); hourly = true; time = now.TimeOfDay.Add(TimeSpan.FromHours(n)); }
        else if (PartRx.Match(s) is { Success: true } pm) { rule = "FREQ=DAILY"; time = pm.Groups["p"].Value.ToLowerInvariant() switch { "morning" => new(9, 0, 0), "afternoon" => new(15, 0, 0), "evening" => new(18, 0, 0), _ => new(21, 0, 0) }; s = Cut(pm); }

        string end = ""; bool repeats = rule is not null || Regex.IsMatch(s, @"\b(every|each|daily|weekly|monthly|yearly|annually|biweekly|fortnightly)\b", O);
        if (repeats && UntilRx.Match(s) is { Success: true } um && QuickAddParser.Parse(um.Groups["d"].Value, now, dayFirst) is { Due: { } u }) { end = ";UNTIL=" + u.ToString("yyyyMMdd"); s = Cut(um); }
        else if (repeats && TimesRx.Match(s) is { Success: true } tm && int.Parse(tm.Groups["n"].Value) is > 0 and var n) { end = ";COUNT=" + n; s = Cut(tm); }

        var p = QuickAddParser.Parse(s.Trim().Length == 0 ? text : s, now, dayFirst); rule ??= p.RRule; if (rule is not null) rule += end;
        var due = p.Due; bool hasTime = p.HasTime;
        if (rule is not null && p.RRule is null && end != "" && due is null) due = now.Date;
        if (hourly) { if (!hasTime) { var at = now + (time!.Value - now.TimeOfDay); due = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0); hasTime = true; } }
        else if (rule is not null && rule.StartsWith("FREQ=MONTHLY;BY") && p.RRule is null)
        {
            var clock = p.HasTime ? p.Due!.Value.TimeOfDay : TimeSpan.Zero; var from = p.Due is { } pd && pd.Date > now.Date.AddDays(1) ? pd.Date : now.Date; // a day named besides the repeat: from then on
            var r = RecurrenceRule.Parse(rule.Split(";COUNT")[0].Split(";UNTIL")[0])!; if (p.HasTime && from == now.Date && clock <= now.TimeOfDay) from = from.AddDays(1); due = r.Next(from.AddDays(-1), from.AddTicks(-1)) is { } first ? first.Date + clock : due;
        }
        else if (time is { } t && !hasTime) { var day = due?.Date ?? now.Date; if (day == now.Date && now.TimeOfDay >= t && due is null) day = day.AddDays(1); due = day + t; hasTime = true; }
        if (early is not null && (due is null || !hasTime)) { if (due is null) early = null; }
        var title = p.Title; if (title == s.Trim() || title.Length == 0) title = p.Title; if (s.Trim().Length == 0) title = "";
        return new(p with { Due = due, HasTime = hasTime, RRule = rule, Title = title.Length > 0 ? title : text.Trim() }, tags, list, early);
    }
    static int Number(string s) => s.ToLowerInvariant() switch { "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12, var n => int.TryParse(n, out int v) ? Math.Clamp(v, 1, 999) : 1 };

    /// <summary>"10 minutes before", "1 day before".</summary>
    public static string EarlyText(int minutes) => minutes <= 0 ? "None" : (minutes % 10080 == 0 ? Plural(minutes / 10080, "week") : minutes % 1440 == 0 ? Plural(minutes / 1440, "day") : minutes % 60 == 0 ? Plural(minutes / 60, "hour") : Plural(minutes, "minute")) + " before";
    static string Plural(int n, string w) => n == 1 ? "1 " + w : $"{n} {w}s";
}
