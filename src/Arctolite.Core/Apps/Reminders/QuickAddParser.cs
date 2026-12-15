using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Reminders;

/// <summary>What <see cref="QuickAddParser"/> understood from a typed line.</summary>
public sealed record QuickAddResult(string Title, DateTime? Due, bool HasTime, string? RRule, ReminderPriority Priority, bool Flagged)
{
    /// <summary>The parts that were recognised, for a hint under the box ("Tomorrow 17:00 · Weekly").</summary>
    public bool FoundAnything => Due is not null || RRule is not null || Priority != ReminderPriority.None || Flagged;
}

/// <summary>
/// Reads dates, times, repeats and priority out of a line typed in plain English, the way iOS Reminders does:
/// "Call mom tomorrow at 5pm every week" becomes "Call mom", due tomorrow at 17:00, repeating weekly.
/// Understands today / tonight / tomorrow / weekdays / "next week" / "in 3 days" / "dec 25" / "25/12" / "2026-12-25",
/// times like "at 5", "5:30pm", "17:00", "noon", "in the morning", repeats like "every day", "every 2 weeks",
/// "every weekday", "every monday and thursday", "monthly", and "!", "!!", "!!!" or "urgent" for priority.
/// </summary>
public static class QuickAddParser
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Days = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thu|fri|sat|sun";
    const string Months = "january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec";
    const string Num = @"\d+|a|an|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve";

    static readonly Regex RepeatRx = new(@"\b(?:every\s+(?<other>other\s+)?(?:(?<n>" + Num + @")\s+)?(?<unit>days?|weeks?|months?|years?|weekdays?|weekends?|(?:" + Days + @")(?:s)?(?:\s*(?:,|and|&)\s*(?:" + Days + @")s?)*)|(?<word>daily|weekly|monthly|yearly|annually|biweekly|fortnightly))\b", O);
    static readonly Regex PriorityRx = new(@"(?<=^|\s)(?<bang>!{1,3})(?=\s|$)|\b(?<word>urgent|high priority|medium priority|low priority)\b", O);
    static readonly Regex FlagRx = new(@"\b(?:flagged|flag it)\b", O);
    static readonly Regex InRx = new(@"\bin\s+(?<n>" + Num + @"|half an?)\s+(?<unit>minutes?|mins?|hours?|hrs?|days?|weeks?|months?)\b", O);
    static readonly Regex IsoRx = new(@"\b(?:on\s+)?(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})\b", O);
    static readonly Regex SlashRx = new(@"\b(?:on\s+)?(?<a>\d{1,2})[/.](?<b>\d{1,2})(?:[/.](?<y>\d{2,4}))?\b(?!\s*[ap]\.?m)(?!:)", O);
    static readonly Regex MonthDayRx = new(@"\b(?:on\s+)?(?:(?<mn>" + Months + @")\.?\s+(?<d>\d{1,2})(?:st|nd|rd|th)?|(?<d2>\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?(?<mn2>" + Months + @")\.?)(?:,?\s+(?<y>\d{4}))?\b", O);
    static readonly Regex WordDayRx = new(@"\b(?<w>day after tomorrow|today|tonight|tomorrow|tmrw|tmr|next week|next month|next year|this weekend|weekend)\b", O);
    static readonly Regex WeekdayRx = new(@"\b(?:(?<mod>next|this|on|coming)\s+)?(?<day>" + Days + @")\b", O);
    static readonly Regex TimeRx = new(@"(?:(?:\bat|\bby|@)\s*)?\b(?<h>\d{1,2})(?::(?<m>\d{2}))?\s*(?<ap>a\.?m\.?|p\.?m\.?)(?=\W|$)|(?:(?:\bat|\bby|@)\s*)?\b(?<h24>\d{1,2}):(?<m24>\d{2})\b|(?:\bat|\bby|@)\s*(?<hb>\d{1,2})\b(?!\s*(?:" + Months + @"|/|-|\d))", O);
    static readonly Regex PartRx = new(@"\b(?:at\s+|in\s+the\s+|this\s+)?(?<p>noon|midday|midnight|morning|afternoon|evening)\b", O);

    public static QuickAddResult Parse(string text, DateTime now, bool? dayFirst = null)
    {
        bool df = dayFirst ?? CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.TrimStart().StartsWith("d", StringComparison.OrdinalIgnoreCase);
        var s = " " + text + " ";
        string? rrule = null;
        DateTime? date = null;
        TimeSpan? time = null;
        DayOfWeek? repeatDay = null;
        var priority = ReminderPriority.None;
        bool flagged = false;

        string Cut(Match m) { var t = s[..m.Index] + new string(' ', m.Length) + s[(m.Index + m.Length)..]; return t; }

        // Repeats.
        if (RepeatRx.Match(s) is { Success: true } rm)
        {
            s = Cut(rm);
            int n = rm.Groups["n"].Success ? Number(rm.Groups["n"].Value) : 1;
            if (rm.Groups["other"].Success) n = 2;
            string Freq(string f) => "FREQ=" + f + (n > 1 ? ";INTERVAL=" + n : "");
            if (rm.Groups["word"].Success)
            {
                var w = rm.Groups["word"].Value.ToLowerInvariant();
                rrule = w switch
                {
                    "daily" => "FREQ=DAILY", "weekly" => "FREQ=WEEKLY", "monthly" => "FREQ=MONTHLY",
                    "biweekly" or "fortnightly" => "FREQ=WEEKLY;INTERVAL=2", _ => "FREQ=YEARLY",
                };
            }
            else
            {
                var unit = rm.Groups["unit"].Value.ToLowerInvariant();
                if (unit.StartsWith("day")) rrule = Freq("DAILY");
                else if (unit.StartsWith("weekday")) rrule = "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR";
                else if (unit.StartsWith("weekend")) rrule = "FREQ=WEEKLY;BYDAY=SA,SU";
                else if (unit.StartsWith("week")) rrule = Freq("WEEKLY");
                else if (unit.StartsWith("month")) rrule = Freq("MONTHLY");
                else if (unit.StartsWith("year")) rrule = Freq("YEARLY");
                else
                {
                    var days = Regex.Matches(unit, Days, O).Select(x => Day(x.Value)).Distinct().ToList();
                    if (days.Count > 0)
                    {
                        rrule = Freq("WEEKLY") + ";BYDAY=" + string.Join(',', days.Select(d => d.ToString()[..2].ToUpperInvariant()));
                        repeatDay = days[0];
                    }
                }
            }
        }

        // Priority and flag.
        if (PriorityRx.Match(s) is { Success: true } pm)
        {
            s = Cut(pm);
            if (pm.Groups["bang"].Success) priority = (ReminderPriority)pm.Groups["bang"].Value.Length;
            else priority = pm.Groups["word"].Value.ToLowerInvariant() switch { "medium priority" => ReminderPriority.Medium, "low priority" => ReminderPriority.Low, _ => ReminderPriority.High };
        }
        if (FlagRx.Match(s) is { Success: true } fm) { s = Cut(fm); flagged = true; }

        // "in 3 days", "in 2 hours".
        if (InRx.Match(s) is { Success: true } im)
        {
            s = Cut(im);
            var nText = im.Groups["n"].Value.ToLowerInvariant();
            double n = nText.StartsWith("half") ? 0.5 : Number(nText);
            var unit = im.Groups["unit"].Value.ToLowerInvariant();
            if (unit.StartsWith("min")) { var t = now.AddMinutes(n); date = t.Date; time = t.TimeOfDay; }
            else if (unit.StartsWith("h")) { var t = now.AddMinutes(n * 60); date = t.Date; time = new TimeSpan(t.Hour, t.Minute, 0); }
            else if (unit.StartsWith("day")) date = now.Date.AddDays(n);
            else if (unit.StartsWith("week")) date = now.Date.AddDays(7 * n);
            else date = now.Date.AddMonths((int)Math.Max(1, n));
        }

        // Dates.
        if (date is null && IsoRx.Match(s) is { Success: true } iso && TryDate(int.Parse(iso.Groups["y"].Value), int.Parse(iso.Groups["m"].Value), int.Parse(iso.Groups["d"].Value), out var isoDate))
        { s = Cut(iso); date = isoDate; }
        if (date is null && MonthDayRx.Match(s) is { Success: true } md)
        {
            var mn = md.Groups["mn"].Success ? md.Groups["mn"].Value : md.Groups["mn2"].Value;
            int day = int.Parse(md.Groups["d"].Success ? md.Groups["d"].Value : md.Groups["d2"].Value);
            int month = Month(mn);
            int year = md.Groups["y"].Success ? int.Parse(md.Groups["y"].Value) : now.Year;
            if (TryDate(year, month, day, out var d))
            {
                if (!md.Groups["y"].Success && d < now.Date) TryDate(year + 1, month, day, out d);
                s = Cut(md); date = d;
            }
        }
        if (date is null && SlashRx.Match(s) is { Success: true } sl)
        {
            int a = int.Parse(sl.Groups["a"].Value), b = int.Parse(sl.Groups["b"].Value);
            int day = df ? a : b, month = df ? b : a;
            if (month > 12 && day <= 12) (day, month) = (month, day);
            int year = sl.Groups["y"].Success ? int.Parse(sl.Groups["y"].Value) : now.Year;
            if (year < 100) year += 2000;
            if (TryDate(year, month, day, out var d))
            {
                if (!sl.Groups["y"].Success && d < now.Date) TryDate(year + 1, month, day, out d);
                s = Cut(sl); date = d;
            }
        }
        if (date is null && WordDayRx.Match(s) is { Success: true } wd)
        {
            s = Cut(wd);
            switch (wd.Groups["w"].Value.ToLowerInvariant())
            {
                case "today": date = now.Date; break;
                case "tonight": date = now.Date; time ??= new TimeSpan(20, 0, 0); break;
                case "tomorrow" or "tmrw" or "tmr": date = now.Date.AddDays(1); break;
                case "day after tomorrow": date = now.Date.AddDays(2); break;
                case "next week": date = NextWeekday(now.Date, DayOfWeek.Monday, strictlyAfter: true); break;
                case "next month": date = new DateTime(now.Year, now.Month, 1).AddMonths(1); break;
                case "next year": date = new DateTime(now.Year + 1, 1, 1); break;
                default: date = now.DayOfWeek == DayOfWeek.Saturday ? now.Date : NextWeekday(now.Date, DayOfWeek.Saturday, strictlyAfter: true); break;
            }
        }
        // Short names ("sat", "wed") only count after "on", "next" or "this": they're ordinary words too.
        if (date is null && WeekdayRx.Matches(s).FirstOrDefault(x => x.Groups["mod"].Success || x.Groups["day"].Value.Length > 3) is { } wk)
        {
            var dow = Day(wk.Groups["day"].Value);
            var mod = wk.Groups["mod"].Value.ToLowerInvariant();
            var d = NextWeekday(now.Date, dow, strictlyAfter: true);
            // "next friday" on a Tuesday is still this week's Friday in everyday speech; on a Friday it's a week on.
            if (mod == "this" && now.DayOfWeek == dow) d = now.Date;
            s = Cut(wk); date = d;
        }

        // Times.
        if (TimeRx.Match(s) is { Success: true } tm)
        {
            int h, m = 0;
            if (tm.Groups["h"].Success)
            {
                h = int.Parse(tm.Groups["h"].Value);
                if (tm.Groups["m"].Success) m = int.Parse(tm.Groups["m"].Value);
                bool pmTime = tm.Groups["ap"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase);
                if (h == 12) h = pmTime ? 12 : 0;
                else if (pmTime) h += 12;
            }
            else if (tm.Groups["h24"].Success) { h = int.Parse(tm.Groups["h24"].Value); m = int.Parse(tm.Groups["m24"].Value); }
            else
            {
                h = int.Parse(tm.Groups["hb"].Value);
                // "at 5" means 5 in the afternoon; "at 9" means the morning.
                if (h is >= 1 and <= 7) h += 12;
            }
            if (h is >= 0 and < 24 && m is >= 0 and < 60) { s = Cut(tm); time = new TimeSpan(h, m, 0); }
        }
        else if (PartRx.Match(s) is { Success: true } part)
        {
            s = Cut(part);
            time = part.Groups["p"].Value.ToLowerInvariant() switch
            {
                "noon" or "midday" => new TimeSpan(12, 0, 0), "midnight" => new TimeSpan(0, 0, 0),
                "morning" => new TimeSpan(9, 0, 0), "afternoon" => new TimeSpan(15, 0, 0), _ => new TimeSpan(18, 0, 0),
            };
        }

        // Fill in what's implied.
        if (date is null && repeatDay is { } rd) date = now.DayOfWeek == rd && (time is null || now.TimeOfDay < time) ? now.Date : NextWeekday(now.Date, rd, true);
        if (date is null && rrule is not null) date = now.Date;
        if (date is null && time is { } onlyTime) date = now.TimeOfDay < onlyTime ? now.Date : now.Date.AddDays(1);
        DateTime? due = date is { } dd ? dd + (time ?? TimeSpan.Zero) : null;

        var title = Regex.Replace(s, @"\s+", " ").Trim();
        // Words left dangling by what was taken out ("Pay rent on", "Meeting at").
        title = Regex.Replace(title, @"(?:\s+(?:on|at|by|in|the|every|and|,))+$", "", O).Trim();
        title = Regex.Replace(title, @"^(?:(?:on|at|by)\s+)+", "", O).Trim();
        if (title.Length == 0) title = text.Trim();
        return new QuickAddResult(title, due, time is not null && due is not null, rrule, priority, flagged);
    }

    static DateTime NextWeekday(DateTime from, DayOfWeek dow, bool strictlyAfter)
    {
        int diff = ((int)dow - (int)from.DayOfWeek + 7) % 7;
        if (diff == 0 && strictlyAfter) diff = 7;
        return from.AddDays(diff);
    }

    static bool TryDate(int y, int m, int d, out DateTime date)
    {
        date = default;
        if (y < 1 || y > 9999 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        date = new DateTime(y, m, d);
        return true;
    }

    static int Number(string s) => s.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7,
        "eight" => 8, "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12,
        var n => int.TryParse(n, out int v) ? Math.Clamp(v, 1, 999) : 1,
    };

    static DayOfWeek Day(string s)
    {
        s = s.ToLowerInvariant();
        foreach (DayOfWeek d in Enum.GetValues<DayOfWeek>())
            if (d.ToString().ToLowerInvariant().StartsWith(s[..Math.Min(3, s.Length)])) return d;
        return DayOfWeek.Monday;
    }

    static int Month(string s)
    {
        s = s.ToLowerInvariant()[..3];
        var names = new[] { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        return Array.IndexOf(names, s) + 1;
    }
}
