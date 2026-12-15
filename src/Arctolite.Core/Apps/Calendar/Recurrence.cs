using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>How often a repeating rule repeats (RFC 5545 FREQ).</summary>
public enum Frequency { Secondly, Minutely, Hourly, Daily, Weekly, Monthly, Yearly }

/// <summary>
/// A repeat rule in the iCalendar RRULE format ("FREQ=WEEKLY;BYDAY=MO,WE;COUNT=10"), with the expansion that turns
/// it into actual dates. Times are "wall clock" times in the event's own time zone; the caller converts them.
/// Supports FREQ, INTERVAL, COUNT, UNTIL, BYDAY (with ordinals like 2MO or -1FR), BYMONTHDAY, BYMONTH, BYYEARDAY,
/// BYWEEKNO, BYHOUR, BYMINUTE, BYSETPOS and WKST.
/// </summary>
public sealed class RecurrenceRule
{
    public Frequency Freq { get; set; } = Frequency.Daily;
    public int Interval { get; set; } = 1;
    public int? Count { get; set; }
    /// <summary>The last allowed start. When <see cref="UntilIsUtc"/> it's a UTC time, otherwise a wall-clock time (or a date).</summary>
    public DateTime? Until { get; set; }
    public bool UntilIsUtc { get; set; }
    public bool UntilIsDate { get; set; }
    public List<(int Ordinal, DayOfWeek Day)> ByDay { get; } = new();
    public List<int> ByMonthDay { get; } = new();
    public List<int> ByMonth { get; } = new();
    public List<int> ByYearDay { get; } = new();
    public List<int> ByWeekNo { get; } = new();
    public List<int> ByHour { get; } = new();
    public List<int> ByMinute { get; } = new();
    public List<int> BySetPos { get; } = new();
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Monday;

    static readonly string[] DayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    public static string DayCode(DayOfWeek d) => DayCodes[(int)d];

    /// <summary>Reads "FREQ=...;..." (an "RRULE:" prefix is allowed). Null when it isn't a rule we understand.</summary>
    public static RecurrenceRule? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)) text = text[6..];
        var r = new RecurrenceRule();
        bool hasFreq = false;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq].Trim().ToUpperInvariant();
            var val = part[(eq + 1)..].Trim();
            try
            {
                switch (key)
                {
                    case "FREQ":
                        if (!Enum.TryParse<Frequency>(val, true, out var f)) return null;
                        r.Freq = f; hasFreq = true; break;
                    case "INTERVAL": r.Interval = Math.Max(1, int.Parse(val, CultureInfo.InvariantCulture)); break;
                    case "COUNT": r.Count = Math.Max(0, int.Parse(val, CultureInfo.InvariantCulture)); break;
                    case "UNTIL":
                        if (IcsDate.TryParse(val, out var u, out bool isDate, out bool isUtc))
                        { r.Until = u; r.UntilIsDate = isDate; r.UntilIsUtc = isUtc; }
                        break;
                    case "BYDAY":
                        foreach (var d in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var s = d.Trim().ToUpperInvariant();
                            if (s.Length < 2) continue;
                            int idx = Array.IndexOf(DayCodes, s[^2..]);
                            if (idx < 0) continue;
                            int ord = s.Length > 2 ? int.Parse(s[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0;
                            r.ByDay.Add((ord, (DayOfWeek)idx));
                        }
                        break;
                    case "BYMONTHDAY": Ints(val, r.ByMonthDay); break;
                    case "BYMONTH": Ints(val, r.ByMonth); break;
                    case "BYYEARDAY": Ints(val, r.ByYearDay); break;
                    case "BYWEEKNO": Ints(val, r.ByWeekNo); break;
                    case "BYHOUR": Ints(val, r.ByHour); break;
                    case "BYMINUTE": Ints(val, r.ByMinute); break;
                    case "BYSETPOS": Ints(val, r.BySetPos); break;
                    case "WKST":
                        int w = Array.IndexOf(DayCodes, val.ToUpperInvariant());
                        if (w >= 0) r.WeekStart = (DayOfWeek)w;
                        break;
                }
            }
            catch (FormatException) { }
            catch (OverflowException) { }
        }
        return hasFreq ? r : null;
    }

    static void Ints(string val, List<int> into)
    {
        foreach (var s in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)) into.Add(n);
    }

    /// <summary>Back to RRULE text (without the "RRULE:" prefix).</summary>
    public override string ToString()
    {
        var sb = new StringBuilder("FREQ=").Append(Freq.ToString().ToUpperInvariant());
        if (Interval > 1) sb.Append(";INTERVAL=").Append(Interval);
        if (ByMonth.Count > 0) sb.Append(";BYMONTH=").Append(string.Join(',', ByMonth));
        if (ByWeekNo.Count > 0) sb.Append(";BYWEEKNO=").Append(string.Join(',', ByWeekNo));
        if (ByYearDay.Count > 0) sb.Append(";BYYEARDAY=").Append(string.Join(',', ByYearDay));
        if (ByMonthDay.Count > 0) sb.Append(";BYMONTHDAY=").Append(string.Join(',', ByMonthDay));
        if (ByDay.Count > 0) sb.Append(";BYDAY=").Append(string.Join(',', ByDay.Select(d => (d.Ordinal != 0 ? d.Ordinal.ToString(CultureInfo.InvariantCulture) : "") + DayCode(d.Day))));
        if (ByHour.Count > 0) sb.Append(";BYHOUR=").Append(string.Join(',', ByHour));
        if (ByMinute.Count > 0) sb.Append(";BYMINUTE=").Append(string.Join(',', ByMinute));
        if (BySetPos.Count > 0) sb.Append(";BYSETPOS=").Append(string.Join(',', BySetPos));
        if (WeekStart != DayOfWeek.Monday) sb.Append(";WKST=").Append(DayCode(WeekStart));
        if (Count is { } c) sb.Append(";COUNT=").Append(c);
        else if (Until is { } u) sb.Append(";UNTIL=").Append(UntilIsDate ? u.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : u.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture) + (UntilIsUtc ? "Z" : ""));
        return sb.ToString();
    }

    /// <summary>
    /// The starts produced by this rule from <paramref name="start"/> (always the first one) up to and including
    /// <paramref name="windowEnd"/>, all as wall-clock times. <paramref name="untilWall"/> is <see cref="Until"/>
    /// already converted to the event's wall clock (null: use <see cref="Until"/> as is, or no end).
    /// </summary>
    public IEnumerable<DateTime> Expand(DateTime start, DateTime windowEnd, DateTime? untilWall = null, DateTime? windowStart = null)
    {
        DateTime? until = untilWall ?? (Until is { } u ? (UntilIsDate ? u.Date.AddDays(1).AddTicks(-1) : u) : null);
        int produced = 0;
        if (Count is 0) yield break;
        // The first start always counts (RFC 5545).
        yield return start;
        produced++;
        if (Count is { } c0 && produced >= c0) yield break;

        long period = 0;
        // Skip ahead when nothing is counted, so a daily event from 2009 doesn't walk through every day.
        if (Count is null && windowStart is { } ws && ws > start) period = Math.Max(0, ApproxPeriods(start, ws) - 2);

        int empty = 0;
        var buffer = new List<DateTime>();
        while (true)
        {
            var pStart = PeriodStart(start, period);
            if (pStart is null) yield break;
            if (pStart.Value > windowEnd) yield break;
            if (until is { } u0 && pStart.Value > u0) yield break;
            buffer.Clear();
            Candidates(start, pStart.Value, buffer);
            buffer.Sort();
            if (BySetPos.Count > 0 && buffer.Count > 0)
            {
                var picked = new List<DateTime>();
                foreach (int pos in BySetPos)
                {
                    int i = pos > 0 ? pos - 1 : buffer.Count + pos;
                    if (i >= 0 && i < buffer.Count) picked.Add(buffer[i]);
                }
                buffer.Clear();
                buffer.AddRange(picked.Distinct().OrderBy(x => x));
            }
            bool any = false;
            foreach (var d in buffer)
            {
                if (d <= start) continue;
                if (until is { } u1 && d > u1) yield break;
                if (d > windowEnd) yield break;
                any = true;
                yield return d;
                produced++;
                if (Count is { } c && produced >= c) yield break;
            }
            empty = any ? 0 : empty + 1;
            if (empty > 2000) yield break; // a rule that can never match (Feb 30th)
            period++;
            if (period > 200000) yield break;
        }
    }

    long ApproxPeriods(DateTime start, DateTime to)
    {
        var span = to - start;
        return Freq switch
        {
            Frequency.Yearly => (to.Year - start.Year) / Interval,
            Frequency.Monthly => ((to.Year - start.Year) * 12 + to.Month - start.Month) / Interval,
            Frequency.Weekly => (long)(span.TotalDays / 7) / Interval,
            Frequency.Daily => (long)span.TotalDays / Interval,
            Frequency.Hourly => (long)span.TotalHours / Interval,
            Frequency.Minutely => (long)span.TotalMinutes / Interval,
            _ => (long)span.TotalSeconds / Interval,
        };
    }

    DateTime? PeriodStart(DateTime start, long period)
    {
        try
        {
            long n = period * Interval;
            return Freq switch
            {
                Frequency.Yearly => new DateTime(checked(start.Year + (int)n), 1, 1),
                Frequency.Monthly => new DateTime(start.Year, start.Month, 1).AddMonths(checked((int)n)),
                Frequency.Weekly => WeekStartOf(start.Date).AddDays(n * 7),
                Frequency.Daily => start.Date.AddDays(n),
                Frequency.Hourly => start.AddHours(n),
                Frequency.Minutely => start.AddMinutes(n),
                _ => start.AddSeconds(n),
            };
        }
        catch (ArgumentOutOfRangeException) { return null; }
        catch (OverflowException) { return null; }
    }

    DateTime WeekStartOf(DateTime d) => d.AddDays(-((7 + (int)d.DayOfWeek - (int)WeekStart) % 7));

    void Candidates(DateTime start, DateTime p, List<DateTime> into)
    {
        var days = new List<DateTime>();
        switch (Freq)
        {
            case Frequency.Yearly: YearDays(start, p.Year, days); break;
            case Frequency.Monthly:
                if (ByMonth.Count > 0 && !ByMonth.Contains(p.Month)) break;
                MonthDays(start, p.Year, p.Month, days);
                break;
            case Frequency.Weekly:
                for (int i = 0; i < 7; i++)
                {
                    var d = p.AddDays(i);
                    if (ByDay.Count > 0 ? ByDay.Any(b => b.Day == d.DayOfWeek) : d.DayOfWeek == start.DayOfWeek)
                        if (ByMonth.Count == 0 || ByMonth.Contains(d.Month)) days.Add(d);
                }
                break;
            case Frequency.Daily:
                if (DayMatches(p)) days.Add(p);
                break;
            default:
                // Hourly and finer: the period itself is the candidate.
                if (DayMatches(p.Date) && (ByHour.Count == 0 || ByHour.Contains(p.Hour)) && (ByMinute.Count == 0 || ByMinute.Contains(p.Minute)))
                    into.Add(p);
                return;
        }
        foreach (var d in days) AddTimes(start, d, into);
    }

    bool DayMatches(DateTime d)
    {
        if (ByMonth.Count > 0 && !ByMonth.Contains(d.Month)) return false;
        if (ByMonthDay.Count > 0)
        {
            int dim = DateTime.DaysInMonth(d.Year, d.Month);
            if (!ByMonthDay.Any(md => (md > 0 ? md : dim + md + 1) == d.Day)) return false;
        }
        if (ByYearDay.Count > 0)
        {
            int diy = DateTime.IsLeapYear(d.Year) ? 366 : 365;
            if (!ByYearDay.Any(yd => (yd > 0 ? yd : diy + yd + 1) == d.DayOfYear)) return false;
        }
        if (ByDay.Count > 0 && !ByDay.Any(b => b.Day == d.DayOfWeek)) return false;
        return true;
    }

    void AddTimes(DateTime start, DateTime day, List<DateTime> into)
    {
        var hours = ByHour.Count > 0 ? ByHour : new List<int> { start.Hour };
        var minutes = ByMinute.Count > 0 ? ByMinute : new List<int> { start.Minute };
        foreach (int h in hours)
            foreach (int m in minutes)
                if (h is >= 0 and < 24 && m is >= 0 and < 60)
                    into.Add(day.Date.AddHours(h).AddMinutes(m).AddSeconds(start.Second));
    }

    void YearDays(DateTime start, int year, List<DateTime> days)
    {
        if (year < 1 || year > 9998) return;
        if (ByYearDay.Count > 0)
        {
            int diy = DateTime.IsLeapYear(year) ? 366 : 365;
            foreach (int yd in ByYearDay)
            {
                int n = yd > 0 ? yd : diy + yd + 1;
                if (n < 1 || n > diy) continue;
                var d = new DateTime(year, 1, 1).AddDays(n - 1);
                if ((ByMonth.Count == 0 || ByMonth.Contains(d.Month)) && (ByDay.Count == 0 || ByDay.Any(b => b.Day == d.DayOfWeek))) days.Add(d);
            }
            return;
        }
        if (ByWeekNo.Count > 0)
        {
            int weeks = ISOWeek.GetWeeksInYear(year);
            foreach (int wn in ByWeekNo)
            {
                int w = wn > 0 ? wn : weeks + wn + 1;
                if (w < 1 || w > weeks) continue;
                var monday = ISOWeek.ToDateTime(year, w, DayOfWeek.Monday);
                for (int i = 0; i < 7; i++)
                {
                    var d = monday.AddDays(i);
                    if (ByDay.Count > 0 ? ByDay.Any(b => b.Day == d.DayOfWeek) : d.DayOfWeek == start.DayOfWeek)
                        if (ByMonth.Count == 0 || ByMonth.Contains(d.Month)) days.Add(d);
                }
            }
            return;
        }
        if (ByDay.Count > 0 && ByMonth.Count == 0 && ByMonthDay.Count == 0)
        {
            // Weekdays counted through the whole year (20MO = the 20th Monday).
            AddWeekdays(new DateTime(year, 1, 1), new DateTime(year, 12, 31), days);
            return;
        }
        var months = ByMonth.Count > 0 ? ByMonth : new List<int> { start.Month };
        foreach (int m in months.Where(m => m is >= 1 and <= 12).Distinct().OrderBy(m => m))
            MonthDaysIn(start, year, m, days);
    }

    void MonthDays(DateTime start, int year, int month, List<DateTime> days) => MonthDaysIn(start, year, month, days);

    void MonthDaysIn(DateTime start, int year, int month, List<DateTime> days)
    {
        int dim = DateTime.DaysInMonth(year, month);
        if (ByMonthDay.Count > 0)
        {
            foreach (int md in ByMonthDay)
            {
                int n = md > 0 ? md : dim + md + 1;
                if (n < 1 || n > dim) continue;
                var d = new DateTime(year, month, n);
                if (ByDay.Count == 0 || ByDay.Any(b => b.Day == d.DayOfWeek)) days.Add(d);
            }
            return;
        }
        if (ByDay.Count > 0)
        {
            AddWeekdays(new DateTime(year, month, 1), new DateTime(year, month, dim), days);
            return;
        }
        if (start.Day <= dim) days.Add(new DateTime(year, month, start.Day));
    }

    void AddWeekdays(DateTime first, DateTime last, List<DateTime> days)
    {
        foreach (var (ord, dow) in ByDay)
        {
            var all = new List<DateTime>();
            int offset = ((int)dow - (int)first.DayOfWeek + 7) % 7;
            for (var d = first.AddDays(offset); d <= last; d = d.AddDays(7)) all.Add(d);
            if (ord == 0) days.AddRange(all);
            else
            {
                int i = ord > 0 ? ord - 1 : all.Count + ord;
                if (i >= 0 && i < all.Count) days.Add(all[i]);
            }
        }
        days.Sort();
        for (int i = days.Count - 1; i > 0; i--) if (days[i] == days[i - 1]) days.RemoveAt(i);
    }

    // ───────── plain English ─────────

    /// <summary>"Every 2 weeks on Monday and Wednesday", "Monthly on the last Friday", "Daily, 10 times".</summary>
    public string Describe(DateTime start)
    {
        string unit = Freq switch
        {
            Frequency.Yearly => "year", Frequency.Monthly => "month", Frequency.Weekly => "week", Frequency.Daily => "day",
            Frequency.Hourly => "hour", Frequency.Minutely => "minute", _ => "second",
        };
        string s;
        if (Interval == 1) s = Freq switch { Frequency.Yearly => "Yearly", Frequency.Monthly => "Monthly", Frequency.Weekly => "Weekly", Frequency.Daily => "Daily", _ => "Every " + unit };
        else s = $"Every {Interval} {unit}s";
        if (Freq == Frequency.Weekly && ByDay.Count > 0)
        {
            var set = ByDay.Select(b => b.Day).Distinct().OrderBy(d => ((int)d + 6) % 7).ToList();
            if (set.Count == 5 && !set.Contains(DayOfWeek.Saturday) && !set.Contains(DayOfWeek.Sunday)) s = Interval == 1 ? "Every weekday" : s + " on weekdays";
            else s += " on " + JoinAnd(set.Select(d => CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(d)).ToList());
        }
        else if (Freq is Frequency.Monthly or Frequency.Yearly && ByDay.Count > 0 && ByDay.All(b => b.Ordinal != 0))
            s += " on the " + JoinAnd(ByDay.Select(b => Ordinal(b.Ordinal) + " " + CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(b.Day)).ToList());
        else if (Freq is Frequency.Monthly or Frequency.Yearly && ByDay.Count > 0 && BySetPos.Count == 1)
            s += " on the " + Ordinal(BySetPos[0]) + " " + (ByDay.Count == 5 ? "weekday" : JoinAnd(ByDay.Select(b => CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(b.Day)).ToList()));
        else if (Freq == Frequency.Monthly && ByMonthDay.Count > 0)
            s += " on the " + JoinAnd(ByMonthDay.Select(d => d == -1 ? "last day" : Ordinal(d)).ToList());
        if (Freq == Frequency.Yearly && ByMonth.Count > 0)
            s += " in " + JoinAnd(ByMonth.Where(m => m is >= 1 and <= 12).Select(m => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)).ToList());
        if (Count is { } c) s += c == 1 ? ", once" : $", {c} times";
        else if (Until is { } u) s += ", until " + u.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return s;
    }

    static string Ordinal(int n) => n switch
    {
        -1 => "last", -2 => "second to last", 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", 5 => "fifth",
        _ => n + (n % 10 == 1 && n % 100 != 11 ? "st" : n % 10 == 2 && n % 100 != 12 ? "nd" : n % 10 == 3 && n % 100 != 13 ? "rd" : "th"),
    };

    static string JoinAnd(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "", 1 => items[0], _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };

    /// <summary>The next start strictly after <paramref name="after"/>, or null when the rule has ended.</summary>
    public DateTime? Next(DateTime start, DateTime after)
    {
        foreach (var d in Expand(start, after.AddYears(30), null, Count is null ? after : null))
            if (d > after) return d;
        return null;
    }
}
