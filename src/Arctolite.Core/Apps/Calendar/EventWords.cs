using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>What a typed line says about an event. <see cref="Start"/> null: no day or time was named.</summary>
public sealed record EventWordsResult(string Title, DateTime? Start, DateTime? End, bool AllDay, string? RRule, string? Location, string? Calendar, int? Alert, string? Url)
{
    public bool FoundAnything => Start is not null || RRule is not null || Location is not null || Calendar is not null || Alert is not null || Url is not null;
}

/// <summary>
/// "Lunch with Sam tomorrow 1–2pm at Corner Café", "Trip 4–8 May", "Standup every weekday at 9:30 for 15 min /Work".
/// Finds how long something lasts, the place and the calendar; days, times and repeats are <see cref="QuickWords"/>' work.
/// </summary>
public static class EventWords
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Clock = @"(?:\d{1,2}(?:[:.]\d{2})?\s*(?:[ap]\.?m\.?|[ap](?![a-z]))?|noon|midday|midnight)";
    const string Month = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";
    const string Weekday = "monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tues|tue|wed|thurs|thu|fri|sat|sun";
    const string DayWord = @"(?:(?:" + Month + @")\.?\s+\d{1,2}(?:st|nd|rd|th)?|\d{1,2}(?:st|nd|rd|th)?\s+(?:of\s+)?(?:" + Month + @")\b\.?|\d{1,2}/\d{1,2}(?:/\d{2,4})?|(?:next\s+)?(?:" + Weekday + @")|today|tomorrow)";
    const string Count = @"\d+(?:[.,]\d+)?|half an?|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve";
    static readonly Regex ClocksRx = new(@"(?<=^|\s)(?<w>from\s+|between\s+|at\s+)?(?<a>" + Clock + @")\s*(?:-|–|—|\bto\b|\buntil\b|\btill?\b|\band\b)\s*(?<b>" + Clock + @")(?=[\s,.;)]|$)", O);
    static readonly Regex DaysRx = new(@"(?<=^|\s)(?:from\s+|on\s+)?(?<a>" + DayWord + @")\s*(?:-|–|—|\bto\b|\buntil\b|\btill?\b|\bthrough\b)\s*(?<b>" + DayWord + @")(?=[\s,.;)]|$)", O);
    static readonly Regex MonthSpanRx = new(@"(?<=^|\s)(?:from\s+|on\s+)?(?:(?<m1>" + Month + @")\.?\s+(?<a1>\d{1,2})\s*(?:-|–|—|\bto\b)\s*(?<b1>\d{1,2})(?!\s*(?:[:.]\d|[ap]m))|(?<a2>\d{1,2})\s*(?:-|–|—|\bto\b)\s*(?<b2>\d{1,2})\s+(?:of\s+)?(?<m2>" + Month + @"))\b", O);
    static readonly Regex LongRx = new(@"\bfor\s+(?:about\s+)?(?<n>" + Count + @")\s*(?:(?<u>hours?|hrs?|h)(?:\s*(?:and\s+)?(?<n2>\d+)\s*(?:minutes?|mins?|m))?|(?<u>minutes?|mins?|m|days?|weeks?))(?=[\s,.;)]|$)", O);
    static readonly Regex AllDayRx = new(@"\ball[\s-]day\b", O);
    static readonly Regex UrlRx = new(@"\bhttps?://[^\s<>""]+", O);
    static readonly Regex PlaceRx = new(@"(?:(?<=\s)(?:at|@)\s+|(?<=\s)@)(?<p>\S.*)$|(?<=\s)in\s+(?<p>(?:the\s+)?(?:(?:meeting|conference)\s+)?(?:room|hall|office|building|studio|lobby|garden|library)\b.*)$", O | RegexOptions.RightToLeft);

    /// <param name="calendars">Names that may be given as "/Work" or "in the Work calendar".</param>
    public static EventWordsResult Parse(string text, DateTime now, IEnumerable<string>? calendars = null, bool? dayFirst = null)
    {
        var s = " " + text.Trim() + " "; string Cut(Match m, string put = " ") => s[..m.Index] + " " + put + " " + s[(m.Index + m.Length)..];
        string? url = null; if (UrlRx.Match(s) is { Success: true } um) { url = um.Value.TrimEnd('.', ',', ')'); s = Cut(um); }
        string? calendar = null;
        foreach (var c in (calendars ?? []).Where(c => c.Trim().Length > 0).OrderByDescending(c => c.Length))
        { var e = Regex.Escape(c.Trim()); var m = Regex.Match(s, @"(?<=\s)/" + e + @"(?=\s|$)|(?<=\s)(?:in|to|on|into)\s+(?:the\s+|my\s+)?" + e + @"\s+calendar(?=\s|$)", O); if (!m.Success) continue; calendar = c; s = Cut(m); break; }
        bool allDay = false; if (AllDayRx.Match(s) is { Success: true } am) { allDay = true; s = Cut(am); }

        // From one day to another.
        DateTime? first = null, last = null;
        DateTime? Day(string t) => QuickAddParser.Parse("x " + t, now, dayFirst) is { Due: { } d } ? d.Date : null;
        if (MonthSpanRx.Match(s) is { Success: true } sm)
        {
            bool one = sm.Groups["m1"].Success; var mon = sm.Groups[one ? "m1" : "m2"].Value; int a = int.Parse(sm.Groups[one ? "a1" : "a2"].Value, CultureInfo.InvariantCulture), b = int.Parse(sm.Groups[one ? "b1" : "b2"].Value, CultureInfo.InvariantCulture);
            if (b > a && b <= 31 && Day(mon + " " + a) is { } f && f.Day == a) { first = f; last = f.AddDays(b - a); s = Cut(sm); }
        }
        if (first is null && DaysRx.Match(s) is { Success: true } dm && Day(dm.Groups["a"].Value) is { } from && Day(dm.Groups["b"].Value) is { } to)
        { if (to <= from) to = Regex.IsMatch(dm.Groups["b"].Value, "^(?:" + Weekday + ")$", O) ? to.AddDays(7) : to < from ? to.AddYears(1) : to; if (to > from && to - from <= TimeSpan.FromDays(366)) { first = from; last = to; s = Cut(dm); } }

        // How long: "1–2pm", "for 90 minutes".
        TimeSpan? length = null; int days = 0;
        if (LongRx.Match(s) is { Success: true } lm)
        {
            double n = Number(lm.Groups["n"].Value); var u = lm.Groups["u"].Value.ToLowerInvariant();
            if (u[0] == 'd' || u[0] == 'w') days = (int)Math.Clamp(Math.Round(n * (u[0] == 'w' ? 7 : 1)), 1, 366);
            else length = TimeSpan.FromMinutes(Math.Clamp(Math.Round(n * (u[0] == 'h' ? 60 : 1)) + (lm.Groups["n2"].Success ? int.Parse(lm.Groups["n2"].Value, CultureInfo.InvariantCulture) : 0), 1, 7 * 1440));
            s = Cut(lm);
        }
        else if (ClocksRx.Match(s) is { Success: true } cm && Times(cm) is var (start, end)) { length = end > start ? end - start : end - start + TimeSpan.FromDays(1); s = Cut(cm, $"at {start:hh\\:mm}"); }

        var q = QuickWords.Parse(s.Trim().Length == 0 ? "x" : s, now, null, dayFirst); var title = q.FoundAnything || q.Title != "x" ? q.Title : "";
        // A place at the end of what is left: "at Corner Café", "@ home", "in room 4".
        string? place = null;
        if (PlaceRx.Match(" " + title) is { Success: true } pm)
        {
            var p = pm.Groups["p"].Value.Trim(' ', ',', '.'); var before = (" " + title)[..pm.Index].Trim(' ', ',');
            bool named = pm.Value.TrimStart().StartsWith('@') || pm.Value.TrimStart().StartsWith("in", StringComparison.OrdinalIgnoreCase) || char.IsUpper(p.FirstOrDefault()) || Regex.IsMatch(p, @"^(?:home|work|school|the|my|our)\b", O);
            if (p.Length > 0 && before.Length > 0 && named && !Regex.IsMatch(before, @"\b(?:look|looking|laugh|shout|stare|good|aim|arrive)$", O)) { place = p; title = before; }
        }
        if (title == s.Trim() && !q.FoundAnything) title = title.Trim();
        DateTime? begins = q.Due, ends = null;
        if (first is { } f0)
        {
            if (q.HasTime && q.Due is { } t) { begins = f0 + t.TimeOfDay; ends = last!.Value + t.TimeOfDay + (length ?? TimeSpan.FromHours(1)); }
            else { begins = f0; ends = last!.Value.AddDays(1); allDay = true; }
        }
        else if (begins is { } b0)
        {
            if (allDay || !q.HasTime) { allDay = true; begins = b0.Date; ends = b0.Date.AddDays(Math.Max(1, days)); }
            else if (length is { } l) ends = b0 + l; else if (days > 0) ends = b0.AddDays(days);
        }
        else if (allDay || days > 0) { allDay = true; begins = now.Date; ends = now.Date.AddDays(Math.Max(1, days)); }
        if (begins is null && length is { } only) { var at = now.Date.AddHours(now.Hour + 1); begins = at; ends = at + only; }
        return new(title.Trim(), begins, ends, allDay, q.RRule, place, calendar, q.Early, url);
    }

    static readonly Regex OnlyLongRx = new(@"^(?<n>" + Count + @")?\s*(?<u>minutes?|mins?|m|hours?|hrs?|h|days?|d|weeks?|w)\b(?:\s+before)?$", O);
    /// <summary>"45 minutes", "3 days", "2 weeks before" in minutes; a number alone is minutes. Null: not a length of time.</summary>
    public static int? Minutes(string text)
    {
        text = text.Trim(); if (int.TryParse(text, out int alone)) return alone is > 0 and <= 525600 ? alone : null; if (OnlyLongRx.Match(text) is not { Success: true } m) return null;
        double v = (m.Groups["n"].Success ? Number(m.Groups["n"].Value) : 1) * (char.ToLowerInvariant(m.Groups["u"].Value[0]) switch { 'h' => 60, 'd' => 1440, 'w' => 10080, _ => 1 }); return v is >= 1 and <= 525600 ? (int)Math.Round(v) : null;
    }

    static double Number(string t) => t.ToLowerInvariant() switch { "half a" or "half an" => 0.5, "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10, "eleven" => 11, "twelve" => 12, var n => double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 1 };

    static (TimeSpan, TimeSpan)? Times(Match m)
    {
        var a = Read(m.Groups["a"].Value); var b = Read(m.Groups["b"].Value); if (a is not { } x || b is not { } y) return null;
        // "3–4" alone may be anything; with "from", "at", am, pm or minutes it's a time.
        if (!m.Groups["w"].Success && x.Half is null && y.Half is null && !x.Exact && !y.Exact) return null;
        double from = x.Hours, to = y.Hours;
        if (x.Half is null && y.Half is { } half && !x.Exact24) { from = From12(x.Hours, half); if (from >= From12(y.Hours, half)) from = From12(x.Hours, half == 'p' ? 'a' : 'p'); }
        else if (x.Half is { } hx) from = From12(x.Hours, hx); else if (!x.Exact24 && from is >= 1 and < 7) from += 12; // "from 2 to 4" is the afternoon
        if (y.Half is { } hy) to = From12(y.Hours, hy); else if (!y.Exact24 && to <= 12 && to <= from) to += 12;
        return from >= 24 || to > 24 ? null : (TimeSpan.FromHours(from), TimeSpan.FromHours(to >= 24 ? 0 : to));
    }
    static double From12(double h, char half) => h >= 13 ? h : h % 12 + (half == 'p' ? 12 : 0);
    static (double Hours, char? Half, bool Exact, bool Exact24)? Read(string t)
    {
        t = t.Trim().ToLowerInvariant(); if (t is "noon" or "midday") return (12, null, true, true); if (t == "midnight") return (0, null, true, true);
        var m = Regex.Match(t, @"^(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<x>[ap])?"); if (!m.Success) return null; int h = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture), min = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : 0; if (h > 24 || min > 59) return null;
        char? half = m.Groups["x"].Success ? m.Groups["x"].Value[0] : null; if (half is not null && h is 0 or > 12) return null;
        return (h + min / 60.0, half, m.Groups["m"].Success, half is null && (h > 12 || m.Groups["h"].Length == 2 && h < 10 || h == 0));
    }
}
