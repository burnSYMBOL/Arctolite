using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>Reads dates the way people type them: "today", "next friday", "christmas", "July 4, 1776", "2026-03-01", "3/1/2026".</summary>
public static partial class DateWords
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"(\d{1,2})(?:st|nd|rd|th)\b", RegexOptions.IgnoreCase)] private static partial Regex Ordinal();
    [GeneratedRegex(@"^(?:(?<rel>next|this|last|coming)\s+)?(?<wd>monday|tuesday|wednesday|thursday|friday|saturday|sunday)$", RegexOptions.IgnoreCase)] private static partial Regex Weekday();

    static readonly (string Name, int Month, int Day)[] Fixed =
    {
        ("christmas eve", 12, 24), ("christmas day", 12, 25), ("christmas", 12, 25), ("xmas", 12, 25), ("boxing day", 12, 26), ("new year's eve", 12, 31), ("new years eve", 12, 31),
        ("new year's day", 1, 1), ("new years day", 1, 1), ("new year's", 1, 1), ("new years", 1, 1), ("new year", 1, 1), ("halloween", 10, 31),
        ("valentine's day", 2, 14), ("valentines day", 2, 14), ("valentine's", 2, 14), ("st patrick's day", 3, 17), ("st. patrick's day", 3, 17),
        ("independence day", 7, 4), ("the 4th of july", 7, 4), ("4th of july", 7, 4), ("fourth of july", 7, 4), ("april fools day", 4, 1), ("april fools' day", 4, 1),
        ("bastille day", 7, 14), ("canada day", 7, 1), ("guy fawkes night", 11, 5),
    };

    static readonly string[] Formats =
    {
        "yyyy-MM-dd", "yyyy-M-d", "yyyy/M/d", "MMMM d yyyy", "MMMM d, yyyy", "MMM d yyyy", "MMM d, yyyy", "d MMMM yyyy", "d MMM yyyy", "MMMM d", "MMM d", "d MMMM", "d MMM",
        "MMMM yyyy", "dddd, MMMM d, yyyy", "dddd MMMM d yyyy", "dddd d MMMM yyyy", "MMMM dd yyyy", "dd MMMM yyyy", "yyyy",
    };

    /// <summary>A date, or null. Dates without a year are the next one on or after <paramref name="today"/> when <paramref name="future"/>.</summary>
    public static DateTime? Parse(string text, DateTime today, string culture = "en-US", bool future = true)
    {
        var s = text.Trim().Trim('?', '.', ',', '!').Trim().Replace('’', '\'').ToLowerInvariant();
        s = Regex.Replace(s, @"^(?:on|the|of)\s+", "");
        s = Regex.Replace(s, @"\s+(?:this|next)\s+year$", m => "");
        today = today.Date;
        switch (s)
        {
            case "today": case "now": case "right now": case "this day": return today;
            case "tomorrow": return today.AddDays(1);
            case "yesterday": return today.AddDays(-1);
            case "the day after tomorrow": case "day after tomorrow": return today.AddDays(2);
            case "the day before yesterday": case "day before yesterday": return today.AddDays(-2);
            case "next week": return today.AddDays(7);
            case "next month": return today.AddMonths(1);
            case "next year": return today.AddYears(1);
            case "end of the year": case "the end of the year": case "end of year": return new DateTime(today.Year, 12, 31);
            case "end of the month": case "end of month": return new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
            case "thanksgiving": { var d = Thanksgiving(today.Year); return d >= today || !future ? d : Thanksgiving(today.Year + 1); }
            case "easter": { var d = Easter(today.Year); return d >= today || !future ? d : Easter(today.Year + 1); }
        }
        // "christmas 2030", "christmas".
        foreach (var (name, mo, dd) in Fixed)
        {
            if (s == name || s.StartsWith(name + " ") && int.TryParse(s[(name.Length + 1)..], out _))
            {
                int year = s.Length > name.Length && int.TryParse(s[(name.Length + 1)..], out var y) ? y : today.Year;
                if (year is < 1 or > 9999) return null; // "christmas 0": no such date
                var d = new DateTime(year, mo, dd);
                if (s.Length == name.Length && future && d < today) d = d.AddYears(1);
                return d;
            }
        }
        var wd = Weekday().Match(s);
        if (wd.Success)
        {
            var target = Enum.Parse<DayOfWeek>(wd.Groups["wd"].Value, true);
            int diff = ((int)target - (int)today.DayOfWeek + 7) % 7;
            var rel = wd.Groups["rel"].Value;
            if (rel == "last") return today.AddDays(diff == 0 ? -7 : diff - 7);
            if (rel == "next" && diff == 0) diff = 7;
            return today.AddDays(diff);
        }
        s = Ordinal().Replace(s, "$1").Replace(" of ", " ");
        s = Regex.Replace(s, @"\s+", " ");
        var ci = CultureInfo.GetCultureInfo(string.IsNullOrEmpty(culture) ? "en-US" : culture);
        if (DateTime.TryParseExact(s, Formats, Inv, DateTimeStyles.AllowWhiteSpaces, out var exact))
        {
            bool hasYear = Regex.IsMatch(s, @"\d{4}");
            if (s.Length == 4) return null; // a bare year isn't a day
            if (!hasYear) { exact = new DateTime(today.Year, exact.Month, exact.Day); if (future && exact < today) exact = exact.AddYears(1); }
            return exact;
        }
        // Numeric dates in the user's order (3/1/2026 is March 1 in the US, 3 January elsewhere).
        if (Regex.IsMatch(s, @"^\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}$") && DateTime.TryParse(s, ci, DateTimeStyles.AllowWhiteSpaces, out var local)) return local.Date;
        return null;
    }

    public static DateTime Easter(int y)
    {
        int a = y % 19, b = y / 100, c = y % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(y, month, day);
    }

    static DateTime Thanksgiving(int y)
    {
        var d = new DateTime(y, 11, 1);
        while (d.DayOfWeek != DayOfWeek.Thursday) d = d.AddDays(1);
        return d.AddDays(21);
    }

    public static string Long(DateTime d) => d.ToString("dddd, d MMMM yyyy", Inv);
}

// ==================================================================================================== dates

/// <summary>Date maths: days between, add/subtract, day of the week, age, countdowns, week numbers, leap years.</summary>
public sealed partial class DateTool : AITool
{
    public override string Key => "date";
    public override string Name => "Date calculator";
    public override string Category => "Time";
    public override string Description => "Days between dates, dates before/after, day of the week, age, countdowns, week numbers and leap years.";
    public override string Example => "how many days until christmas";
    public override string? AsQuestion(string input) => input.Length == 0 ? "what's today's date" : "days between today and " + input;
    public override string Busy => "Counting days…";

    const string Unit = @"(?<u>days?|weeks?|months?|years?|business\s+days?|working\s+days?|weekdays?)";
    [GeneratedRegex(@"^(?:how\s+many\s+)?(?:" + Unit + @"\s+)?(?:are\s+there\s+)?(?:between|from)\s+(?<a>.+?)\s+(?:and|to|until|till)\s+(?<b>.+)$")] private static partial Regex Between();
    [GeneratedRegex(@"^(?:how\s+(?:many\s+" + Unit + @"|long)\s+(?:is\s+it\s+|are\s+there\s+|left\s+|remain\s+|remaining\s+)?(?:until|till|til|to|before)|countdown\s+to|time\s+(?:left\s+)?until|days?\s+(?:left\s+)?until|days?\s+till)\s+(?<a>.+)$")] private static partial Regex Until();
    [GeneratedRegex(@"^(?:how\s+(?:many\s+" + Unit + @"|long)\s+(?:has\s+it\s+been\s+|ago\s+was\s+|have\s+passed\s+)?since|how\s+long\s+ago\s+was|days?\s+since)\s+(?<a>.+)$")] private static partial Regex Since();
    [GeneratedRegex(@"^what\s+day\s+(?:of\s+the\s+week\s+)?(?:is|was|will|does|did)\s+(?<a>.+?)(?:\s+(?:be|fall\s+on|land\s+on|on))?(?:\s+(?:this|next)\s+year)?$|^(?:which|what)\s+(?:weekday|day\s+of\s+the\s+week)\s+(?:is|was)\s+(?<a>.+)$|^day\s+of\s+(?:the\s+)?week\s+(?:for|of)\s+(?<a>.+)$")] private static partial Regex DayOf();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+(?:the\s+date\s+|the\s+day\s+)?|what\s+date\s+(?:is|was|will\s+it\s+be)\s+|date\s+)?(?<n>\d{1,5}|a|an|one|two|three|four|five|six|seven|eight|nine|ten)\s+" + Unit + @"\s+(?<dir>from|after|before|ago|from\s+now|later)(?:\s+(?<a>.+?))?(?:\s+(?:be|is|was))?$")] private static partial Regex Offset();
    [GeneratedRegex(@"^(?:add|plus)\s+(?<n>\d{1,5}|a|an|one|two|three|four|five|six|seven|eight|nine|ten)\s+" + Unit + @"\s+to\s+(?<a>.+)$|^(?:subtract|minus|take)\s+(?<n>\d{1,5})\s+" + Unit + @"\s+(?:from|off)\s+(?<a>.+)$|^(?<a>.+?)\s+(?<sign>plus|\+|minus|-)\s+(?<n>\d{1,5})\s+" + Unit + "$")] private static partial Regex AddTo();
    [GeneratedRegex(@"how\s+old\s+(?:is|am|are|would|will)\b.*?\bborn\s+(?:on|in)\s+(?<a>.+?)(?:\s+be)?$|^age\s+(?:of\s+(?:someone|a\s+person|somebody)\s+)?(?:born\s+)?(?:on|in)\s+(?<a>.+)$|^(?:if\s+)?i\s+was\s+born\s+(?:on|in)\s+(?<a>.+?)\s*,?\s+how\s+old\s+am\s+i$|^how\s+old\s+is\s+someone\s+born\s+(?:on|in)\s+(?<a>.+)$")] private static partial Regex Age();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+)?(?:today'?s\s+date|the\s+date(?:\s+today)?|the\s+date\s+today|today)$|^what\s+(?:day|date)\s+is\s+(?:it\s+)?today$|^what\s+day\s+is\s+it(?:\s+today)?$")] private static partial Regex Today();
    [GeneratedRegex(@"^(?:what\s+)?week\s+(?:number\s+)?(?:is\s+it|of\s+the\s+year|number)(?:\s+(?:today|now))?$|^what\s+week\s+(?:number\s+)?(?:is\s+it|are\s+we\s+in)(?:\s+(?:today|now))?$|^(?:what\s+)?day\s+of\s+the\s+year\s+(?:is\s+it|is\s+today)?$")] private static partial Regex WeekNo();
    [GeneratedRegex(@"^is\s+(?<y>\d{4})\s+a\s+leap\s+year$|^was\s+(?<y>\d{4})\s+a\s+leap\s+year$|^(?:next|when\s+is\s+the\s+next)\s+leap\s+year$")] private static partial Regex Leap();

    static string Norm(string q) => Regex.Replace(ToolText.Norm(q), @"\s+", " ");

    public override double Match(string question)
    {
        try { return Score(question); }
        catch (ArgumentOutOfRangeException) { return 0; } // a date beyond the calendar's range
    }

    static double Score(string question)
    {
        var s = Norm(question);
        if (s.Length > 160) return 0;
        var today = DateTime.Today;
        if (Today().IsMatch(s) || WeekNo().IsMatch(s) || Leap().IsMatch(s)) return 0.92;
        if (Between().Match(s) is { Success: true } b && DateWords.Parse(b.Groups["a"].Value, today) is not null && DateWords.Parse(b.Groups["b"].Value, today) is not null) return 0.95;
        if (Until().Match(s) is { Success: true } u && DateWords.Parse(u.Groups["a"].Value, today) is not null) return 0.93;
        if (Since().Match(s) is { Success: true } si && DateWords.Parse(si.Groups["a"].Value, today, future: false) is not null) return 0.93;
        if (DayOf().Match(s) is { Success: true } d && DateWords.Parse(d.Groups["a"].Value, today) is not null) return 0.93;
        if (Offset().Match(s) is { Success: true } o && (o.Groups["a"].Value.Length == 0 || DateWords.Parse(o.Groups["a"].Value, today) is not null)) return 0.93;
        if (AddTo().Match(s) is { Success: true } a && DateWords.Parse(a.Groups["a"].Value, today) is not null) return 0.93;
        if (Age().Match(s) is { Success: true } g && DateWords.Parse(g.Groups["a"].Value, today, future: false) is not null) return 0.93;
        return 0;
    }

    static int Word(string n) => n switch
    {
        "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10,
        _ => int.Parse(n, CultureInfo.InvariantCulture),
    };

    static DateTime Add(DateTime d, int n, string unit)
    {
        unit = unit.ToLowerInvariant();
        if (unit.StartsWith("business") || unit.StartsWith("working") || unit.StartsWith("weekday"))
        {
            int step = Math.Sign(n);
            for (int left = Math.Abs(n); left > 0;)
            {
                d = d.AddDays(step);
                if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) left--;
            }
            return d;
        }
        return unit[0] switch { 'w' => d.AddDays(7 * n), 'm' => d.AddMonths(n), 'y' => d.AddYears(n), _ => d.AddDays(n) };
    }

    static int BusinessDays(DateTime a, DateTime b)
    {
        if (b < a) (a, b) = (b, a);
        int full = (b - a).Days, weeks = full / 7, count = weeks * 5;
        for (var d = a.AddDays(weeks * 7); d < b; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) count++;
        return count;
    }

    /// <summary>"2 years, 3 months and 4 days".</summary>
    public static string Span(DateTime a, DateTime b)
    {
        if (b < a) (a, b) = (b, a);
        int y = b.Year - a.Year, m = b.Month - a.Month, d = b.Day - a.Day;
        if (d < 0) { m--; d += DateTime.DaysInMonth(b.AddMonths(-1).Year, b.AddMonths(-1).Month); }
        if (m < 0) { y--; m += 12; }
        var parts = new List<string>();
        if (y > 0) parts.Add(ToolText.Plural(y, "year"));
        if (m > 0) parts.Add(ToolText.Plural(m, "month"));
        if (d > 0 || parts.Count == 0) parts.Add(ToolText.Plural(d, "day"));
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
    }

    static string L(DateTime d) => DateWords.Long(d);

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        try { return Task.FromResult(Run(Norm(question), ctx.Now.DateTime.Date, ctx.Culture)); }
        catch (ArgumentOutOfRangeException) { return Task.FromResult<ToolOutput?>(Instant("Date calculator", "That date is out of range.")); }
    }

    ToolOutput? Run(string s, DateTime today, string culture)
    {
        DateTime? P(string x, bool future = true) => DateWords.Parse(x, today, culture, future);
        Match m;
        if (Today().IsMatch(s))
            return Instant("Today", $"Today is {L(today)}.", $"Today is\n\n**{L(today)}**\n\nDay {today.DayOfYear} of {today.Year} · week {ISOWeek.GetWeekOfYear(today)}");
        if ((m = WeekNo().Match(s)).Success)
            return Instant("Week number", $"Today ({L(today)}) is in ISO week {ISOWeek.GetWeekOfYear(today)} and is day {today.DayOfYear} of {today.Year}.",
                $"Week **{ISOWeek.GetWeekOfYear(today)}** (ISO) · day **{today.DayOfYear}** of {today.Year}\n\n{L(today)}");
        if ((m = Leap().Match(s)).Success)
        {
            if (m.Groups["y"].Success)
            {
                int y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
                bool leap = DateTime.IsLeapYear(y);
                return Instant("Leap year", $"{y} is {(leap ? "" : "not ")}a leap year.", $"{y} is {(leap ? "" : "**not** ")}a leap year" + (leap ? " (366 days)" : " (365 days)"));
            }
            int ny = today.Year + 1;
            while (!DateTime.IsLeapYear(ny)) ny++;
            return Instant("Leap year", $"The next leap year is {ny}.", $"The next leap year is **{ny}**.");
        }
        if ((m = Between().Match(s)).Success && P(m.Groups["a"].Value, false) is { } a && P(m.Groups["b"].Value, false) is { } b)
            return Difference(a, b, m.Groups["u"].Value);
        if ((m = Until().Match(s)).Success && P(m.Groups["a"].Value) is { } until)
        {
            var o = Difference(today, until, m.Groups["u"].Value);
            return until < today ? Instant("Countdown", $"{L(until)} was {(today - until).Days} days ago.") : o with { Title = "Countdown" };
        }
        if ((m = Since().Match(s)).Success && P(m.Groups["a"].Value, false) is { } since)
            return Difference(since, today, m.Groups["u"].Value) with { Title = "Days since" };
        if ((m = DayOf().Match(s)).Success && P(m.Groups["a"].Value) is { } day)
        {
            var when = day < today ? "was" : day == today ? "is" : "will be";
            return Instant("Day of the week", $"{day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} {when} a {day.DayOfWeek}.", $"{day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} {when} a\n\n**{day.DayOfWeek}**");
        }
        if ((m = Offset().Match(s)).Success)
        {
            var from = m.Groups["a"].Value.Length > 0 ? P(m.Groups["a"].Value, false) : today;
            if (from is null) return null;
            int n = Word(m.Groups["n"].Value);
            var dir = m.Groups["dir"].Value;
            if (dir is "before" or "ago") n = -n;
            var r = Add(from.Value, n, m.Groups["u"].Value);
            var phrase = $"{Math.Abs(n)} {m.Groups["u"].Value} {(n < 0 ? (dir == "ago" ? "ago" : "before") : "after")} {(from == today ? "today" : L(from.Value))}";
            return Instant("Date", $"{phrase}: {L(r)}", $"{char.ToUpperInvariant(phrase[0])}{phrase[1..]}:\n\n**{L(r)}**");
        }
        if ((m = AddTo().Match(s)).Success && P(m.Groups["a"].Value, false) is { } baseDate)
        {
            int n = Word(m.Groups["n"].Value);
            if (s.StartsWith("subtract") || s.StartsWith("minus") || s.StartsWith("take") || m.Groups["sign"].Value is "minus" or "-") n = -n;
            var r = Add(baseDate, n, m.Groups["u"].Value);
            return Instant("Date", $"{L(baseDate)} {(n < 0 ? "−" : "+")} {Math.Abs(n)} {m.Groups["u"].Value} = {L(r)}", $"{L(baseDate)} {(n < 0 ? "−" : "+")} {Math.Abs(n)} {m.Groups["u"].Value} =\n\n**{L(r)}**");
        }
        if ((m = Age().Match(s)).Success && P(m.Groups["a"].Value, false) is { } born)
        {
            if (born > today) return Instant("Age", "That birth date is in the future.");
            int age = today.Year - born.Year - (today < born.AddYears(today.Year - born.Year) ? 1 : 0);
            var next = born.AddYears(age + 1);
            return Instant("Age", $"Born {L(born)}: {age} years old today ({Span(born, today)}). Next birthday {L(next)}, in {(next - today).Days} days.",
                $"**{age} years old**\n\n{Span(born, today)} since {L(born)} · next birthday in {(next - today).Days} days ({next.ToString("dddd", CultureInfo.InvariantCulture)})");
        }
        return null;
    }

    ToolOutput Difference(DateTime a, DateTime b, string unit)
    {
        int days = (b - a).Days;
        int abs = Math.Abs(days);
        var rows = new List<(string, string)>
        {
            ("From", L(a)), ("To", L(b)), ("Days", abs.ToString("#,0", CultureInfo.InvariantCulture)), ("Weeks", (abs / 7.0).ToString("#,0.#", CultureInfo.InvariantCulture)),
            ("Business days (Mon–Fri)", BusinessDays(a, b).ToString("#,0", CultureInfo.InvariantCulture)), ("Calendar", Span(a, b)),
        };
        var u = unit.ToLowerInvariant();
        string head = u.StartsWith("week") && !u.StartsWith("weekday") ? $"{abs / 7.0:#,0.#} weeks" : u.StartsWith("month") ? Span(a, b) : u.StartsWith("year") ? $"{abs / 365.2425:#,0.##} years" :
            u.StartsWith("business") || u.StartsWith("working") || u.StartsWith("weekday") ? ToolText.Plural(BusinessDays(a, b), "business day") : ToolText.Plural(abs, "day");
        return Instant("Days between", $"{head} between {L(a)} and {L(b)}.\n" + ToolText.Lines(rows), $"**{head}**\n\n" + ToolText.Table(rows, "", ""));
    }
}

// ==================================================================================================== time zones

/// <summary>World clock: "what time is it in Tokyo", "3pm EST in London", "time difference between Paris and LA".</summary>
public sealed partial class TimeZoneTool : AITool
{
    public override string Key => "time";
    public override string Name => "World clock";
    public override string Category => "Time";
    public override string Description => "The time anywhere, converting a time between zones, and the difference between two places.";
    public override string Example => "what time is it in Tokyo";
    public override string? AsQuestion(string input) => input.Length == 0 ? "what time is it" : "what time is it in " + input;
    public override string Busy => "Checking the time…";

    const string Place = @"(?<p>[\p{L}][\p{L}\p{M} .'’/+\-0-9]{1,40}?)";
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+the\s+(?:current\s+|local\s+)?time\s+(?:right\s+now\s+|now\s+)?(?:in|at)\s+|what\s+time\s+is\s+it\s+(?:right\s+now\s+|now\s+|currently\s+)?(?:in|at)\s+|(?:current\s+|local\s+)?time\s+(?:now\s+)?in\s+|what\s+time\s+(?:is\s+it\s+)?in\s+)" + Place + @"(?:\s+(?:right\s+now|now|currently|at\s+the\s+moment))?$", RegexOptions.IgnoreCase)] private static partial Regex Now();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+the\s+time|what\s+time\s+is\s+it)(?:\s+(?:now|right\s+now|here))?$", RegexOptions.IgnoreCase)] private static partial Regex Local();
    [GeneratedRegex(@"^(?:convert\s+|what(?:'s|\s+is)\s+|when\s+it'?s\s+|if\s+it'?s\s+)?(?<t>\d{1,2}(?::\d{2})?\s*(?:am|pm|a\.m\.|p\.m\.)?|noon|midnight)\s+(?:in\s+)?(?<a>[\p{L}][\p{L}\p{M} .'’/+\-0-9]{1,40}?)(?:\s+time)?\s*(?:,\s*)?(?:to|in|into|=|what\s+time\s+is\s+it\s+in|what\s+time\s+in)\s+(?<b>[\p{L}][\p{L}\p{M} .'’/+\-0-9]{1,40}?)(?:\s+time)?$", RegexOptions.IgnoreCase)] private static partial Regex Convert();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+the\s+)?time\s+difference\s+between\s+(?<a>.+?)\s+and\s+(?<b>.+)$|^how\s+many\s+hours\s+(?:ahead|behind)\s+is\s+(?<a>.+?)\s+(?:of|from|than)\s+(?<b>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Diff();

    static string Clean(string q) => Regex.Replace(q.Trim().TrimEnd('?', '.', '!').Trim(), @"\s+", " ");

    public override double Match(string question)
    {
        var s = Clean(question);
        if (s.Length > 140) return 0;
        if (Local().IsMatch(s)) return 0.9;
        if (Now().Match(s) is { Success: true } n) return Known(n.Groups["p"].Value) ? 0.95 : 0.8;
        if (Convert().Match(s) is { Success: true } c && Known(c.Groups["a"].Value) && Known(c.Groups["b"].Value)) return 0.95;
        if (Diff().Match(s) is { Success: true } d) return Known(d.Groups["a"].Value) && Known(d.Groups["b"].Value) ? 0.95 : 0.75;
        return 0;
    }

    static bool Known(string place) => Places.ZoneFor(place, out _) is not null || Places.ZoneFor(Regex.Replace(place, @"\s+time$", ""), out _) is not null;

    async Task<(TimeZoneInfo Zone, string Label)?> Resolve(string place, ToolContext ctx, CancellationToken ct)
    {
        place = Regex.Replace(place.Trim(), @"\s+time$", "", RegexOptions.IgnoreCase);
        if (Places.ZoneFor(place, out var label) is { } z) return (z, label);
        if (ctx.Settings.Offline) return null;
        var g = await Places.GeocodeAsync(place, ctx, ct).ConfigureAwait(false);
        if (g?.TimeZone is { } tz && Calendar.TimeZoneMap.Find(tz) is { } gz) return (gz, g.Label);
        return null;
    }

    static string Clock(DateTime t) => t.ToString("h:mm tt", CultureInfo.InvariantCulture) + " (" + t.ToString("HH:mm", CultureInfo.InvariantCulture) + ")";
    static string Offset(TimeSpan o) => "UTC" + (o < TimeSpan.Zero ? "−" : "+") + o.Duration().ToString(o.Minutes == 0 ? "%h" : @"h\:mm", CultureInfo.InvariantCulture);
    static string ZoneName(TimeZoneInfo z, DateTime utc) => z.IsDaylightSavingTime(utc) ? z.DaylightName : z.StandardName;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = Clean(question);
        var utc = ctx.Now.UtcDateTime;
        Match m;
        if (Local().IsMatch(s))
        {
            var local = ctx.Now.DateTime;
            return Instant("Time", $"It's {Clock(local)} on {DateWords.Long(local)} ({Offset(ctx.Now.Offset)}).", $"**{local.ToString("h:mm tt", CultureInfo.InvariantCulture)}**\n\n{DateWords.Long(local)} · {Offset(ctx.Now.Offset)}");
        }
        if ((m = Now().Match(s)).Success)
        {
            if (await Resolve(m.Groups["p"].Value, ctx, ct).ConfigureAwait(false) is not { } r) return null;
            var t = TimeZoneInfo.ConvertTimeFromUtc(utc, r.Zone);
            var off = r.Zone.GetUtcOffset(utc);
            var vsLocal = off - ctx.Now.Offset;
            var rel = vsLocal == TimeSpan.Zero ? "same time as here" : $"{Hours(vsLocal.Duration())} {(vsLocal > TimeSpan.Zero ? "ahead of" : "behind")} you";
            return Instant("Time in " + r.Label, $"It's {Clock(t)} on {DateWords.Long(t)} in {r.Label} ({Offset(off)}, {ZoneName(r.Zone, utc)}); {rel}.",
                $"{r.Label}\n\n**{t.ToString("h:mm tt", CultureInfo.InvariantCulture)}**\n\n{DateWords.Long(t)} · {Offset(off)} · {rel}");
        }
        if ((m = Convert().Match(s)).Success)
        {
            if (await Resolve(m.Groups["a"].Value, ctx, ct).ConfigureAwait(false) is not { } a || await Resolve(m.Groups["b"].Value, ctx, ct).ConfigureAwait(false) is not { } b) return null;
            if (ParseClock(m.Groups["t"].Value) is not { } clock) return null;
            var aToday = TimeZoneInfo.ConvertTimeFromUtc(utc, a.Zone).Date;
            var wall = DateTime.SpecifyKind(aToday + clock, DateTimeKind.Unspecified);
            var bt = Calendar.TimeZoneMap.Convert(wall, a.Zone, b.Zone);
            var day = (bt.Date - wall.Date).Days switch { 1 => " (next day)", -1 => " (previous day)", _ => "" };
            return Instant("Time conversion", $"{Clock(wall)} in {a.Label} is {Clock(bt)}{day} in {b.Label}.",
                $"{wall.ToString("h:mm tt", CultureInfo.InvariantCulture)} in {a.Label} =\n\n**{bt.ToString("h:mm tt", CultureInfo.InvariantCulture)}{day}** in {b.Label}");
        }
        if ((m = Diff().Match(s)).Success)
        {
            if (await Resolve(m.Groups["a"].Value, ctx, ct).ConfigureAwait(false) is not { } a || await Resolve(m.Groups["b"].Value, ctx, ct).ConfigureAwait(false) is not { } b) return null;
            var d = a.Zone.GetUtcOffset(utc) - b.Zone.GetUtcOffset(utc);
            var txt = d == TimeSpan.Zero ? $"{a.Label} and {b.Label} are on the same time." : $"{a.Label} is {Hours(d.Duration())} {(d > TimeSpan.Zero ? "ahead of" : "behind")} {b.Label}.";
            var ta = TimeZoneInfo.ConvertTimeFromUtc(utc, a.Zone); var tb = TimeZoneInfo.ConvertTimeFromUtc(utc, b.Zone);
            return Instant("Time difference", txt + $" Now: {Clock(ta)} in {a.Label}, {Clock(tb)} in {b.Label}.", $"**{txt}**\n\nNow: {ta.ToString("h:mm tt", CultureInfo.InvariantCulture)} in {a.Label} · {tb.ToString("h:mm tt", CultureInfo.InvariantCulture)} in {b.Label}");
        }
        return null;
    }

    static string Hours(TimeSpan t) => t.Minutes == 0 ? ToolText.Plural((long)t.TotalHours, "hour") : $"{(int)t.TotalHours} h {t.Minutes} min";

    public static TimeSpan? ParseClock(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(".", "").Replace(" ", "");
        if (s == "noon") return TimeSpan.FromHours(12);
        if (s == "midnight") return TimeSpan.Zero;
        var m = Regex.Match(s, @"^(\d{1,2})(?::(\d{2}))?(am|pm)?$");
        if (!m.Success) return null;
        int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups[3].Value == "pm" && h < 12) h += 12;
        if (m.Groups[3].Value == "am" && h == 12) h = 0;
        if (h > 23 || min > 59) return null;
        return new TimeSpan(h, min, 0);
    }
}

// ==================================================================================================== sun and moon (computed)

/// <summary>Sun and moon positions computed locally (NOAA's sunrise equation; Meeus' lunar phases).</summary>
public static class Astro
{
    const double Rad = Math.PI / 180;
    static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    static DateTime FromJd(double jd) => J2000.AddDays(jd - 2451545.0);
    static double Sin(double d) => Math.Sin(d * Rad);
    static double Cos(double d) => Math.Cos(d * Rad);

    /// <summary>Sunrise, solar noon and sunset (UTC) for a date at a place. Null rise/set = polar day or night (<paramref name="up"/> says which).</summary>
    public static (DateTime? Rise, DateTime Noon, DateTime? Set, bool Up) Sun(DateOnly date, double lat, double lon, double altitude = -0.833)
    {
        double n = (date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(12) - J2000).TotalDays;
        double jStar = n - lon / 360;
        double M = (357.5291 + 0.98560028 * jStar) % 360;
        double C = 1.9148 * Sin(M) + 0.02 * Sin(2 * M) + 0.0003 * Sin(3 * M);
        double lambda = (M + C + 180 + 102.9372) % 360;
        double transit = 2451545.0 + jStar + 0.0053 * Sin(M) - 0.0069 * Sin(2 * lambda);
        double sinDec = Sin(lambda) * Sin(23.4397);
        double cosDec = Math.Cos(Math.Asin(sinDec));
        double cosW = (Sin(altitude) - Sin(lat) * sinDec) / (Cos(lat) * cosDec);
        var noon = FromJd(transit);
        if (cosW < -1) return (null, noon, null, true);
        if (cosW > 1) return (null, noon, null, false);
        double w = Math.Acos(cosW) / Rad;
        return (FromJd(transit - w / 360), noon, FromJd(transit + w / 360), true);
    }

    public enum Phase { New = 0, FirstQuarter = 1, Full = 2, LastQuarter = 3 }

    /// <summary>The time (UTC) of lunation <paramref name="k"/>'s phase (Meeus, Astronomical Algorithms ch. 49; within a few minutes).</summary>
    public static DateTime PhaseTime(int k, Phase phase)
    {
        double kk = k + (int)phase * 0.25;
        double T = kk / 1236.85, T2 = T * T, T3 = T2 * T;
        double jde = 2451550.09766 + 29.530588861 * kk + 0.00015437 * T2 - 0.00000015 * T3;
        double E = 1 - 0.002516 * T - 0.0000074 * T2;
        double M = 2.5534 + 29.1053567 * kk - 0.0000014 * T2;
        double Mp = 201.5643 + 385.81693528 * kk + 0.0107582 * T2 + 0.00001238 * T3;
        double F = 160.7108 + 390.67050284 * kk - 0.0016118 * T2 - 0.00000227 * T3;
        double Om = 124.7746 - 1.56375588 * kk + 0.0020672 * T2;
        double c;
        if (phase == Phase.New)
            c = -0.4072 * Sin(Mp) + 0.17241 * E * Sin(M) + 0.01608 * Sin(2 * Mp) + 0.01039 * Sin(2 * F) + 0.00739 * E * Sin(Mp - M) - 0.00514 * E * Sin(Mp + M)
                + 0.00208 * E * E * Sin(2 * M) - 0.00111 * Sin(Mp - 2 * F) - 0.00057 * Sin(Mp + 2 * F) + 0.00056 * E * Sin(2 * Mp + M) - 0.00042 * Sin(3 * Mp)
                + 0.00042 * E * Sin(M + 2 * F) + 0.00038 * E * Sin(M - 2 * F) - 0.00024 * E * Sin(2 * Mp - M) - 0.00017 * Sin(Om);
        else if (phase == Phase.Full)
            c = -0.40614 * Sin(Mp) + 0.17302 * E * Sin(M) + 0.01614 * Sin(2 * Mp) + 0.01043 * Sin(2 * F) + 0.00734 * E * Sin(Mp - M) - 0.00515 * E * Sin(Mp + M)
                + 0.00209 * E * E * Sin(2 * M) - 0.00111 * Sin(Mp - 2 * F) - 0.00057 * Sin(Mp + 2 * F) + 0.00056 * E * Sin(2 * Mp + M) - 0.00042 * Sin(3 * Mp)
                + 0.00042 * E * Sin(M + 2 * F) + 0.00038 * E * Sin(M - 2 * F) - 0.00024 * E * Sin(2 * Mp - M) - 0.00017 * Sin(Om);
        else
        {
            c = -0.62801 * Sin(Mp) + 0.17172 * E * Sin(M) - 0.01183 * E * Sin(Mp + M) + 0.00862 * Sin(2 * Mp) + 0.00804 * Sin(2 * F) + 0.00454 * E * Sin(Mp - M)
                + 0.00204 * E * E * Sin(2 * M) - 0.0018 * Sin(Mp - 2 * F) - 0.0007 * Sin(Mp + 2 * F) - 0.0004 * Sin(3 * Mp) - 0.00034 * E * Sin(2 * Mp - M)
                + 0.00032 * E * Sin(M + 2 * F) + 0.00032 * E * Sin(M - 2 * F) - 0.00028 * E * E * Sin(Mp + 2 * M) + 0.00027 * E * Sin(2 * Mp + M) - 0.00017 * Sin(Om);
            double W = 0.00306 - 0.00038 * E * Cos(M) + 0.00026 * Cos(Mp) - 0.00002 * Cos(Mp - M) + 0.00002 * Cos(Mp + M) + 0.00002 * Cos(2 * F);
            c += phase == Phase.FirstQuarter ? W : -W;
        }
        return FromJd(jde + c - 69.0 / 86400); // TT → UT (ΔT ≈ 69 s)
    }

    /// <summary>The next time (UTC) of a phase at or after <paramref name="utc"/>.</summary>
    public static DateTime Next(Phase phase, DateTime utc)
    {
        int k = (int)Math.Floor((utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays / 29.530588861) - 1;
        for (int i = 0; i < 4; i++)
        {
            var t = PhaseTime(k + i, phase);
            if (t >= utc) return t;
        }
        return PhaseTime(k + 4, phase);
    }

    /// <summary>The moon's age in days, the lit fraction (0–1) and the phase name at a time.</summary>
    public static (double Age, double Illumination, string Name, string Emoji) Moon(DateTime utc)
    {
        // The last new moon on or before now (the first after "30 days ago" is at most one cycle back).
        var k0 = Next(Phase.New, utc.AddDays(-30));
        while (Next(Phase.New, k0.AddHours(1)) is var n && n <= utc) k0 = n;
        var nextNew = Next(Phase.New, k0.AddHours(1));
        double age = (utc - k0).TotalDays;
        double cycle = (nextNew - k0).TotalDays;
        double f = age / cycle;
        double illum = (1 - Math.Cos(2 * Math.PI * f)) / 2;
        string name = f switch
        {
            < 0.0339 => "New moon", < 0.216 => "Waxing crescent", < 0.284 => "First quarter", < 0.466 => "Waxing gibbous", < 0.534 => "Full moon",
            < 0.716 => "Waning gibbous", < 0.784 => "Last quarter", < 0.966 => "Waning crescent", _ => "New moon",
        };
        string emoji = name switch
        {
            "New moon" => "🌑", "Waxing crescent" => "🌒", "First quarter" => "🌓", "Waxing gibbous" => "🌔", "Full moon" => "🌕", "Waning gibbous" => "🌖", "Last quarter" => "🌗", _ => "🌘",
        };
        return (age, illum, name, emoji);
    }
}

public sealed partial class MoonTool : AITool
{
    public override string Key => "moon";
    public override string Name => "Moon phase";
    public override string Category => "Science";
    public override string Description => "Today's moon phase and illumination, and when the next full, new and quarter moons are (computed offline).";
    public override string Example => "when is the next full moon";
    public override string? AsQuestion(string input) => input.Length == 0 ? "moon phase" : "moon phase on " + input;
    public override string Busy => "Looking at the moon…";

    [GeneratedRegex(@"\b(?:moon\s+phase|phase\s+of\s+the\s+moon|lunar\s+phase|(?:next|upcoming)\s+(?:full|new|half|quarter)\s+moon|(?:full|new)\s+moon\s+(?:tonight|today|this\s+(?:week|month)|in\s+\w+|on\b|date)|when\s+is\s+(?:the\s+)?(?:next\s+)?(?:full|new)\s+moon|is\s+(?:there\s+)?(?:it\s+)?a\s+full\s+moon|what\s+(?:phase|moon)\s+is\s+(?:it|the\s+moon)|how\s+full\s+is\s+the\s+moon|moon\s+(?:today|tonight)|full\s+moons?\s+in\s+\d{4}|tonight'?s\s+moon)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    public override double Match(string question) => question.Length < 160 && Words().IsMatch(question) ? 0.93 : 0;

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var utc = ctx.Now.UtcDateTime;
        var off = ctx.Now.Offset;
        // "moon phase on July 4" → that day.
        var on = Regex.Match(question, @"\b(?:on|for)\s+(.+?)\s*\??$", RegexOptions.IgnoreCase);
        if (on.Success && DateWords.Parse(on.Groups[1].Value, ctx.Now.DateTime, ctx.Culture, future: false) is { } day && day.Date != ctx.Now.Date)
            utc = DateTime.SpecifyKind(day.Date.AddHours(21) - off, DateTimeKind.Utc);
        var (age, illum, name, emoji) = Astro.Moon(utc);
        // Phases weeks away can fall on the other side of a daylight-saving change: convert each with this PC's zone
        // (when it is the zone "now" is in), not with today's offset.
        var zone = TimeZoneInfo.Local.GetUtcOffset(ctx.Now.UtcDateTime) == off ? TimeZoneInfo.Local : null;
        string L(DateTime t) => (zone is not null ? TimeZoneInfo.ConvertTimeFromUtc(t, zone) : t + off).ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        var rows = new (string Label, Astro.Phase Phase)[] { ("Next new moon", Astro.Phase.New), ("Next first quarter", Astro.Phase.FirstQuarter), ("Next full moon", Astro.Phase.Full), ("Next last quarter", Astro.Phase.LastQuarter) }
            .Select(p => (p.Label, Time: Astro.Next(p.Phase, utc))).OrderBy(p => p.Time).Select(p => (p.Label, L(p.Time))).ToList();
        var when = (utc + off).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var text = $"Moon on {when}: {name}, {illum * 100:0}% lit, {age:0.#} days old.\n" + ToolText.Lines(rows) + $"\n(times in UTC{(off < TimeSpan.Zero ? "−" : "+")}{off.Duration():hh\\:mm})";
        var md = $"{emoji} **{name}** — {illum * 100:0}% lit · {age:0.#} days old\n\n" + ToolText.Table(rows, when, "") + $"\n\nTimes are your local time (UTC{(off < TimeSpan.Zero ? "−" : "+")}{off.Duration():hh\\:mm}).";
        return Task.FromResult<ToolOutput?>(Instant("Moon phase", text, md));
    }
}

public sealed partial class SunTool : WebTool, IContextMatch
{
    public override string Key => "sun";
    public override string Name => "Sunrise & sunset";
    public override string Category => "Science";
    public override string Description => "Sunrise, sunset, solar noon, twilight and day length for a place (computed on this PC; places come from the built-in list, the offline places pack or an online lookup).";
    /// <summary>Works offline: the times are computed here and places come from the gazetteer when there's no internet.</summary>
    public override bool UsesInternet => false;

    /// <summary>With no place named and no home place, this PC's time zone stands in (so "sunrise tomorrow?" still answers offline).</summary>
    double IContextMatch.Match(string question, AISettings settings, IReadOnlyList<AIDocument>? documents)
    {
        var score = Match(question);
        if (score > 0 && string.IsNullOrWhiteSpace(settings.HomePlace) && Places.PlaceIn(question) is null && Gazetteer.ForTimeZone(TimeZoneInfo.Local) is null)
            return Math.Min(score, 0.45);
        return score;
    }
    public override string Example => "sunset in Lisbon tomorrow";
    public override string? AsQuestion(string input) => Places.ForcedPlace(input) is { } p ? "sunrise and sunset in " + input : "sunrise and sunset " + input;
    public override string Busy => "Working out sunrise and sunset…";

    [GeneratedRegex(@"\b(?:sunrise|sunset|sun\s*rise|sun\s*set|dawn|dusk|golden\s+hour|daylight\s+hours|day\s+length|length\s+of\s+(?:the\s+)?day|hours\s+of\s+daylight|solar\s+noon|when\s+does\s+the\s+sun\s+(?:rise|set|come\s+up|go\s+down)|what\s+time\s+(?:is|does)\s+(?:the\s+)?sun(?:rise|set|\s+rise|\s+set)|how\s+long\s+is\s+the\s+day)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    public override double Match(string question) => question.Length < 160 && Words().IsMatch(question) ? 0.93 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var placeName = Places.PlaceIn(question);
        var place = await Places.PlaceOrHomeAsync(placeName, ctx, ct).ConfigureAwait(false);
        if (place is null && placeName is null && string.IsNullOrWhiteSpace(ctx.Settings.HomePlace)) place = Gazetteer.ForTimeZone(TimeZoneInfo.Local);
        if (place is null) return null;
        var zone = place.TimeZone is { } tzId ? Calendar.TimeZoneMap.Find(tzId) : null;
        zone ??= TimeZoneInfo.Local;
        var nowThere = TimeZoneInfo.ConvertTimeFromUtc(ctx.Now.UtcDateTime, zone);
        var day = nowThere.Date;
        if (Regex.IsMatch(question, @"\btomorrow\b", RegexOptions.IgnoreCase)) day = day.AddDays(1);
        else if (Regex.Match(question, @"\bon\s+(.+?)\s*\??$", RegexOptions.IgnoreCase) is { Success: true } on && DateWords.Parse(on.Groups[1].Value, day, ctx.Culture) is { } d) day = d;
        var date = DateOnly.FromDateTime(day);
        var sun = Astro.Sun(date, place.Latitude, place.Longitude);
        var civil = Astro.Sun(date, place.Latitude, place.Longitude, -6);
        var golden = Astro.Sun(date, place.Latitude, place.Longitude, 6);
        string T(DateTime? utc) => utc is { } u ? TimeZoneInfo.ConvertTimeFromUtc(u, zone).ToString("HH:mm", CultureInfo.InvariantCulture) : "—";
        var rows = new List<(string, string)>
        {
            ("Dawn (civil twilight)", T(civil.Rise)), ("Sunrise", T(sun.Rise)), ("Solar noon", T(sun.Noon)), ("Sunset", T(sun.Set)), ("Dusk (civil twilight)", T(civil.Set)),
            ("Golden hour (evening)", golden.Set is { } gs && sun.Set is { } ss ? T(gs) + "–" + T(ss) : "—"),
        };
        string length = sun.Rise is { } r && sun.Set is { } st ? $"{(int)(st - r).TotalHours} h {(st - r).Minutes} min" : sun.Up ? "24 h (the sun doesn't set)" : "0 h (the sun doesn't rise)";
        rows.Add(("Day length", length));
        var zoneLabel = zone.Id;
        var text = $"Sun in {place.Label} on {date.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture)} (local time, {zoneLabel}):\n" + ToolText.Lines(rows);
        var md = $"☀️ **{place.Label}** · {date.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}\n\nSunrise **{T(sun.Rise)}** · Sunset **{T(sun.Set)}** · {length}\n\n" + ToolText.Table(rows, "", "Local time") + "\n\nComputed from the sun's position; within about a minute."
            + (place.LookupCredit.Length > 0 ? "\n\n" + place.LookupCredit : "");
        return Instant("Sunrise & sunset", text, md, $"https://www.openstreetmap.org/?mlat={place.Latitude.ToString(CultureInfo.InvariantCulture)}&mlon={place.Longitude.ToString(CultureInfo.InvariantCulture)}#map=10/{place.Latitude.ToString(CultureInfo.InvariantCulture)}/{place.Longitude.ToString(CultureInfo.InvariantCulture)}");
    }
}
