using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Maps;

public enum OpenState { Unknown, Open, Closed }

/// <summary>
/// OpenStreetMap's opening_hours tag (https://wiki.openstreetmap.org/wiki/Key:opening_hours), the common part of it:
/// "24/7"; rules separated by ";" (a later rule replaces earlier ones on the days it names) and "," (adds to them);
/// "||" fallback rules; weekdays and ranges (Mo-Fr, Sa,Su, Fr-Mo), PH and SH; months and dates (Jan-Mar, Dec 24-26);
/// several times a day (08:00-12:00,13:00-17:00); past midnight (22:00-02:00, 24:00); open end (18:00+);
/// "off"/"closed", "open", "unknown" and "quoted comments". Anything else (week numbers, sunrise, Mo[1]…) makes
/// <see cref="Parse"/> return null: the state is then unknown rather than guessed. No WPF.
/// </summary>
public sealed class OpeningHours
{
    enum Mode { Open, Off, Unknown }

    sealed record Rule(
        bool Additional, bool Fallback,
        (int From, int To)[]? Months, // month*32+day, inclusive; null = every month
        bool[]? Days, bool Holiday, bool SchoolHoliday, // Days null and no PH/SH = every day
        (int Start, int End)[] Times, Mode Mode);

    readonly List<Rule> _rules;
    public string Source { get; }
    public bool AlwaysOpen { get; }

    OpeningHours(string source, List<Rule> rules, bool always) { Source = source; _rules = rules; AlwaysOpen = always; }

    static readonly string[] DayNames = { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" };
    static readonly string[] MonthNames = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    const string Day = "(?:Mo|Tu|We|Th|Fr|Sa|Su)";
    const string Mon = "(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)";
    static readonly Regex MonthSel = new($@"^(?<sel>{Mon}(?:\s*\d{{1,2}})?(?:\s*-\s*(?:{Mon})?\s*\d{{0,2}})?(?:\s*,\s*{Mon}(?:\s*\d{{1,2}})?(?:\s*-\s*(?:{Mon})?\s*\d{{0,2}})?)*)(?:\s*:)?\s+", RegexOptions.CultureInvariant);
    static readonly Regex DaySel = new($@"^(?<sel>(?:{Day}(?:\s*-\s*{Day})?|PH|SH)(?:\s*,\s*(?:{Day}(?:\s*-\s*{Day})?|PH|SH))*)(?:\s*:)?(?=\s|$)", RegexOptions.CultureInvariant);
    static readonly Regex TimeSpan_ = new(@"^(\d{1,2}):(\d{2})\s*-\s*(\d{1,2}):(\d{2})$|^(\d{1,2}):(\d{2})\+$", RegexOptions.CultureInvariant);
    static readonly Regex Comment = new("\"[^\"]*\"", RegexOptions.CultureInvariant);

    /// <summary>The rules, or null when the text uses syntax this parser doesn't know.</summary>
    public static OpeningHours? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1000) return null;
        var src = text.Trim();
        var clean = Comment.Replace(src, " ").Replace('\u2013', '-').Replace('\u2014', '-').Trim();
        if (clean is "24/7" or "Mo-Su 00:00-24:00" or "00:00-24:00") return new OpeningHours(src, new() { new(false, false, null, null, false, false, new[] { (0, 1440) }, Mode.Open) }, true);
        var rules = new List<Rule>();
        var fallbackParts = clean.Split("||");
        for (int f = 0; f < fallbackParts.Length; f++)
        {
            foreach (var normal in fallbackParts[f].Split(';'))
            {
                var parts = SplitAdditional(normal);
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].Trim().Length == 0) continue;
                    var r = ParseRule(parts[i].Trim(), additional: i > 0, fallback: f > 0 && i == 0);
                    if (r is null) return null;
                    rules.Add(r);
                }
            }
        }
        if (rules.Count == 0) return null;
        bool always = rules.Count == 1 && rules[0] is { Months: null, Days: null, Holiday: false, Mode: Mode.Open } r0 && r0.Times is [(0, 1440)];
        return new OpeningHours(src, rules, always);
    }

    /// <summary>Splits "Mo-Fr 08:00-12:00, Sa 09:00-12:00" into additional rules; commas inside a selector or between times stay.</summary>
    static List<string> SplitAdditional(string rule)
    {
        var pieces = rule.Split(',');
        var parts = new List<string>();
        var cur = "";
        foreach (var piece in pieces)
        {
            var t = piece.Trim();
            bool curHasTimes = Regex.IsMatch(cur, @"\d:\d\d|\boff\b|\bclosed\b|\bopen\b|\bunknown\b");
            bool startsSelector = Regex.IsMatch(t, $@"^(?:{Day}|PH|SH|{Mon})\b");
            if (cur.Length > 0 && curHasTimes && startsSelector) { parts.Add(cur); cur = t; }
            else cur = cur.Length == 0 ? t : cur + "," + t;
        }
        if (cur.Length > 0) parts.Add(cur);
        return parts;
    }

    static Rule? ParseRule(string text, bool additional, bool fallback)
    {
        (int, int)[]? months = null;
        bool[]? days = null;
        bool ph = false, sh = false;
        var rest = text;

        if (MonthSel.Match(rest) is { Success: true } mm)
        {
            months = ParseMonths(mm.Groups["sel"].Value);
            if (months is null) return null;
            rest = rest[mm.Length..].TrimStart();
        }
        if (DaySel.Match(rest) is { Success: true } dm)
        {
            days = new bool[7];
            bool anyDay = false;
            foreach (var item in dm.Groups["sel"].Value.Split(','))
            {
                var it = item.Trim();
                if (it == "PH") { ph = true; continue; }
                if (it == "SH") { sh = true; continue; }
                var ab = it.Split('-');
                int a = Array.IndexOf(DayNames, ab[0].Trim()), b = ab.Length > 1 ? Array.IndexOf(DayNames, ab[1].Trim()) : a;
                if (a < 0 || b < 0) return null;
                for (int d = a; ; d = (d + 1) % 7) { days[d] = true; anyDay = true; if (d == b) break; }
            }
            if (!anyDay) days = null; // only PH/SH
            rest = rest[dm.Length..].TrimStart();
        }

        Mode mode = Mode.Open;
        var times = new List<(int, int)>();
        var lower = rest.Trim().ToLowerInvariant();
        if (lower is "off" or "closed") mode = Mode.Off;
        else if (lower == "unknown") mode = Mode.Unknown;
        else if (lower is "" or "open") times.Add((0, 1440));
        else
        {
            var body = lower;
            if (body.EndsWith(" open", StringComparison.Ordinal)) body = body[..^5];
            foreach (var span in body.Split(','))
            {
                var m = TimeSpan_.Match(span.Trim());
                if (!m.Success) return null;
                if (m.Groups[5].Success)
                {
                    int s = Minutes(m.Groups[5].Value, m.Groups[6].Value);
                    if (s < 0) return null;
                    times.Add((s, 1440));
                    continue;
                }
                int start = Minutes(m.Groups[1].Value, m.Groups[2].Value), end = Minutes(m.Groups[3].Value, m.Groups[4].Value);
                if (start < 0 || end < 0 || start >= 1440) return null;
                if (end <= start) end += 1440; // past midnight
                if (end > 2880) return null;
                times.Add((start, end));
            }
        }
        // A rule naming only PH/SH (no weekdays) applies only on those days.
        return new Rule(additional, fallback, months, days, ph, sh, times.ToArray(), mode);
    }

    static int Minutes(string h, string m)
    {
        int hh = int.Parse(h, CultureInfo.InvariantCulture), mi = int.Parse(m, CultureInfo.InvariantCulture);
        if (mi > 59 || hh > 48) return -1;
        return hh * 60 + mi;
    }

    static (int, int)[]? ParseMonths(string sel)
    {
        var list = new List<(int, int)>();
        foreach (var part in sel.Split(','))
        {
            var m = Regex.Match(part.Trim(), $@"^(?<m1>{Mon})\s*(?<d1>\d{{1,2}})?(?:\s*-\s*(?<m2>{Mon})?\s*(?<d2>\d{{1,2}})?)?$");
            if (!m.Success) return null;
            int m1 = Array.IndexOf(MonthNames, m.Groups["m1"].Value) + 1;
            int d1 = m.Groups["d1"].Success ? int.Parse(m.Groups["d1"].Value, CultureInfo.InvariantCulture) : 1;
            bool range = part.Contains('-');
            int m2 = m.Groups["m2"].Success ? Array.IndexOf(MonthNames, m.Groups["m2"].Value) + 1 : m1;
            int d2 = m.Groups["d2"].Success ? int.Parse(m.Groups["d2"].Value, CultureInfo.InvariantCulture)
                : range && m.Groups["m2"].Success ? 31 : m.Groups["d1"].Success && !range ? d1 : 31;
            if (d1 is < 1 or > 31 || d2 is < 1 or > 31) return null;
            list.Add((m1 * 32 + d1, m2 * 32 + d2));
        }
        return list.ToArray();
    }

    bool Matches(Rule r, DateOnly date, Func<DateOnly, bool>? holiday)
    {
        if (r.Months is { } months)
        {
            int key = date.Month * 32 + date.Day;
            if (!months.Any(m => m.From <= m.To ? key >= m.From && key <= m.To : key >= m.From || key <= m.To)) return false;
        }
        bool isHoliday = holiday?.Invoke(date) == true;
        if (r.Holiday && isHoliday) return true;
        if (r.Days is null) return !(r.Holiday || r.SchoolHoliday); // "PH off" alone: only on holidays
        int dow = ((int)date.DayOfWeek + 6) % 7; // Monday = 0
        return r.Days[dow];
    }

    /// <summary>The day's opening spans (minutes from that midnight; may run past 1440), or null when unknown.</summary>
    List<(int Start, int End)>? Spans(DateOnly date, Func<DateOnly, bool>? holiday)
    {
        var spans = new List<(int, int)>();
        bool unknown = false, matchedAny = false;
        foreach (var r in _rules)
        {
            if (r.Fallback && matchedAny) continue;
            if (!Matches(r, date, holiday)) continue;
            matchedAny = true;
            if (!r.Additional) { spans.Clear(); unknown = false; }
            if (r.Mode == Mode.Unknown) { unknown = true; continue; }
            if (r.Mode == Mode.Off) { if (r.Additional) spans.Clear(); continue; }
            spans.AddRange(r.Times);
        }
        return unknown && spans.Count == 0 ? null : spans;
    }

    /// <summary>Open or closed at a local time.</summary>
    public OpenState State(DateTime local, Func<DateOnly, bool>? holiday = null)
    {
        if (AlwaysOpen) return OpenState.Open;
        var d = DateOnly.FromDateTime(local);
        int m = local.Hour * 60 + local.Minute;
        var today = Spans(d, holiday);
        var yesterday = Spans(d.AddDays(-1), holiday);
        if (today is null) return OpenState.Unknown;
        if (today.Any(s => m >= s.Start && m < s.End)) return OpenState.Open;
        if (yesterday is not null && yesterday.Any(s => s.End > 1440 && m + 1440 >= s.Start && m + 1440 < s.End)) return OpenState.Open;
        return OpenState.Closed;
    }

    /// <summary>When the state next changes (within 8 days), or null.</summary>
    public DateTime? NextChange(DateTime local, Func<DateOnly, bool>? holiday = null)
    {
        if (AlwaysOpen) return null;
        var now = State(local, holiday);
        if (now == OpenState.Unknown) return null;
        // Every span edge in the coming days, in order; the first one where the state differs.
        var edges = new SortedSet<DateTime>();
        var start = DateOnly.FromDateTime(local).AddDays(-1);
        for (int i = 0; i < 9; i++)
        {
            var d = start.AddDays(i);
            var spans = Spans(d, holiday);
            if (spans is null) continue;
            var midnight = d.ToDateTime(TimeOnly.MinValue);
            foreach (var (s, e) in spans) { edges.Add(midnight.AddMinutes(s)); edges.Add(midnight.AddMinutes(e)); }
            edges.Add(midnight);
        }
        var floor = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
        foreach (var t in edges)
        {
            if (t <= floor) continue;
            if (State(t, holiday) != now) return t;
        }
        return null;
    }

    /// <summary>"Open 24 hours", "Open · closes 18:00", "Closed · opens Mon 08:00", "Closed today"…</summary>
    public string Describe(DateTime local, Func<DateOnly, bool>? holiday = null, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (AlwaysOpen) return "Open 24 hours";
        var state = State(local, holiday);
        if (state == OpenState.Unknown) return "Hours unknown";
        var next = NextChange(local, holiday);
        string When(DateTime t) => t.Date == local.Date ? t.ToString("t", culture)
            : t.Date == local.Date.AddDays(1) ? (state == OpenState.Open ? t.ToString("t", culture) : "tomorrow " + t.ToString("t", culture))
            : t.ToString("ddd", culture) + " " + t.ToString("t", culture);
        return state == OpenState.Open
            ? next is { } c ? "Open · closes " + When(c) : "Open"
            : next is { } o ? "Closed · opens " + When(o) : "Closed";
    }
}
