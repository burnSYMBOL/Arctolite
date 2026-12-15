using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>A stretch of local time a question is about ("tomorrow", "Friday afternoon", "this week").</summary>
public sealed record TimeWindow(DateTime From, DateTime To, string Label, bool Explicit)
{
    public bool Contains(DateTime t) => t >= From && t < To;
}

/// <summary>Reads the time a question about the calendar or reminders is about.</summary>
public static class SuiteTime
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Days = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thu|fri|sat|sun";
    static readonly Regex DayWord = new(@"\b(?<w>day after tomorrow|today|tonight|tomorrow|tmrw|yesterday|this weekend|next weekend|weekend|this week|next week|this month|next month|next few days|coming days)\b", O);
    static readonly Regex Weekday = new(@"\b(?:(?<mod>next|this|on|coming)\s+)?(?<day>" + Days + @")\b", O);
    static readonly Regex Part = new(@"\b(?<p>morning|afternoon|evening|tonight|lunch(?:time)?|night)\b", O);
    static readonly Regex InDays = new(@"\b(?:in|within|over) the next (?<n>\d{1,2}) days\b|\bnext (?<n2>\d{1,2}) days\b", O);
    static readonly Regex Dated = new(@"\b(?:on\s+)?(?:(?<mn>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec)\.?\s+(?<d>\d{1,2})(?:st|nd|rd|th)?|(?<d2>\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?(?<mn2>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec))\b", O);

    /// <summary>
    /// The window the question names, or <paramref name="fallbackDays"/> days from today when it names none
    /// (<see cref="TimeWindow.Explicit"/> is false then).
    /// </summary>
    public static TimeWindow Parse(string question, DateTime now, int fallbackDays = 1)
    {
        var q = question;
        DateTime? day = null;
        TimeWindow? range = null;

        if (InDays.Match(q) is { Success: true } nd)
        {
            int n = int.Parse(nd.Groups["n"].Success ? nd.Groups["n"].Value : nd.Groups["n2"].Value, CultureInfo.InvariantCulture);
            n = Math.Clamp(n, 1, 60);
            range = new TimeWindow(now.Date, now.Date.AddDays(n), $"the next {n} days", true);
        }
        else if (DayWord.Match(q) is { Success: true } w)
        {
            var word = w.Groups["w"].Value.ToLowerInvariant();
            switch (word)
            {
                case "today": day = now.Date; break;
                case "tonight": day = now.Date; break;
                case "tomorrow" or "tmrw": day = now.Date.AddDays(1); break;
                case "day after tomorrow": day = now.Date.AddDays(2); break;
                case "yesterday": day = now.Date.AddDays(-1); break;
                case "this week":
                    range = new TimeWindow(now.Date, StartOfWeek(now.Date).AddDays(7), "this week", true); break;
                case "next week":
                    { var s = StartOfWeek(now.Date).AddDays(7); range = new TimeWindow(s, s.AddDays(7), "next week", true); break; }
                case "this weekend" or "weekend":
                    { var sat = now.DayOfWeek == DayOfWeek.Sunday ? now.Date.AddDays(-1) : Next(now.Date, DayOfWeek.Saturday, false); range = new TimeWindow(sat < now.Date ? now.Date : sat, sat.AddDays(2), "this weekend", true); break; }
                case "next weekend":
                    {
                        // On a weekday "next weekend" is the one after the coming one; at the weekend it's the next one.
                        var sat = Next(now.Date, DayOfWeek.Saturday, true);
                        if (now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) sat = sat.AddDays(7);
                        range = new TimeWindow(sat, sat.AddDays(2), "next weekend", true);
                        break;
                    }
                case "this month":
                    range = new TimeWindow(now.Date, new DateTime(now.Year, now.Month, 1).AddMonths(1), "this month", true); break;
                case "next month":
                    { var s = new DateTime(now.Year, now.Month, 1).AddMonths(1); range = new TimeWindow(s, s.AddMonths(1), "next month", true); break; }
                default: // next few days, coming days
                    range = new TimeWindow(now.Date, now.Date.AddDays(4), "the next few days", true); break;
            }
        }
        else if (Weekday.Matches(q).FirstOrDefault(m => m.Groups["mod"].Success || m.Groups["day"].Value.Length > 3) is { } wd)
        {
            var dow = DayOf(wd.Groups["day"].Value);
            var mod = wd.Groups["mod"].Value.ToLowerInvariant();
            // "Friday" on a Friday is today; "next Friday" is a week on.
            day = mod == "next" && now.DayOfWeek == dow ? now.Date.AddDays(7) : Next(now.Date, dow, false);
        }
        else if (Dated.Match(q) is { Success: true } dm)
        {
            var mn = dm.Groups["mn"].Success ? dm.Groups["mn"].Value : dm.Groups["mn2"].Value;
            int d = int.Parse(dm.Groups["d"].Success ? dm.Groups["d"].Value : dm.Groups["d2"].Value, CultureInfo.InvariantCulture);
            int month = Month(mn);
            if (month > 0 && d >= 1 && d <= DateTime.DaysInMonth(now.Year, month))
            {
                var dt = new DateTime(now.Year, month, d);
                if (dt < now.Date.AddDays(-14) && d <= DateTime.DaysInMonth(now.Year + 1, month)) dt = new DateTime(now.Year + 1, month, d);
                day = dt;
            }
        }

        if (day is { } dd)
        {
            var label = Label(dd, now);
            var from = dd;
            var to = dd.AddDays(1);
            var part = Part.Match(q);
            if (part.Success || q.Contains("tonight", StringComparison.OrdinalIgnoreCase))
            {
                var p = part.Success ? part.Groups["p"].Value.ToLowerInvariant() : "tonight";
                (int a, int b, string name) = p switch
                {
                    "morning" => (6, 12, "morning"),
                    "afternoon" => (12, 17, "afternoon"),
                    "lunch" or "lunchtime" => (11, 14, "lunchtime"),
                    _ => (17, 24, "evening"),
                };
                from = dd.AddHours(a);
                to = dd.AddHours(b);
                label = p == "tonight" ? "tonight" : label + " " + name;
            }
            return new TimeWindow(from, to, label, true);
        }
        if (range is not null) return range;
        return new TimeWindow(now.Date, now.Date.AddDays(Math.Max(1, fallbackDays)), fallbackDays <= 1 ? "today" : $"the next {fallbackDays} days", false);
    }

    /// <summary>"today", "tomorrow", "Friday", "Friday 12 December".</summary>
    public static string Label(DateTime day, DateTime now)
    {
        var d = day.Date;
        if (d == now.Date) return "today";
        if (d == now.Date.AddDays(1)) return "tomorrow";
        if (d == now.Date.AddDays(-1)) return "yesterday";
        if (d > now.Date && d < now.Date.AddDays(7)) return d.ToString("dddd", CultureInfo.InvariantCulture);
        return d.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    }

    /// <summary>Monday of the week <paramref name="d"/> is in.</summary>
    public static DateTime StartOfWeek(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    static DateTime Next(DateTime from, DayOfWeek dow, bool strictlyAfter)
    {
        int diff = ((int)dow - (int)from.DayOfWeek + 7) % 7;
        if (diff == 0 && strictlyAfter) diff = 7;
        return from.AddDays(diff);
    }

    static DayOfWeek DayOf(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var d in Enum.GetValues<DayOfWeek>())
            if (d.ToString().ToLowerInvariant().StartsWith(s[..Math.Min(3, s.Length)], StringComparison.Ordinal)) return d;
        return DayOfWeek.Monday;
    }

    static int Month(string s)
    {
        var names = new[] { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        return Array.IndexOf(names, s.ToLowerInvariant()[..3]) + 1;
    }

    /// <summary>"14:30" or "2:30 PM" (the user's clock style).</summary>
    public static string Time(DateTime t, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        bool h24 = !culture.DateTimeFormat.ShortTimePattern.Contains('t');
        return t.ToString(h24 ? "HH:mm" : "h:mm tt", culture);
    }
}
