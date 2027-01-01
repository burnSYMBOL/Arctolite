using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Calendar;

namespace Arctolite.Services;

/// <summary>
/// What Calendar and Reminders share of EventKit, macOS' way to the calendars and reminders this Mac keeps: permission,
/// dates, colours and repeat rules. Nothing here is called before the person switched it on, and never in the checks,
/// which give their own stand-in for the whole of it.
/// </summary>
public static partial class AppleTime
{
    public enum Kind { Events = 0, Reminders = 1 }
    static nint _store; static readonly nint[] _asked = new nint[2]; static readonly TaskCompletionSource<bool>?[] _answer = new TaskCompletionSource<bool>?[2];

    public static nint Store() { if (_store != 0) return _store; Mac.Load("EventKit"); return _store = Mac.Send(Mac.Send(Mac.C("EKEventStore"), Mac.S("alloc")), Mac.S("init")); }
    /// <summary>EventKit's word for it: 0 not asked yet, 1 restricted, 2 refused, 3 allowed, 4 may only add.</summary>
    public static long Status(Kind k) { Mac.Load("EventKit"); return Mac.Send(Mac.C("EKEventStore"), Mac.S("authorizationStatusForEntityType:"), (nint)k); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnAsked(nint block, byte granted, nint error) => _answer[(int)Mac.BlockTag(block)]?.TrySetResult(granted != 0);

    /// <summary>Whether the app may read and change them; macOS asks the person only when <paramref name="mayAsk"/>.</summary>
    public static async Task<bool> Allowed(Kind k, bool mayAsk)
    {
        if (Mac.Quiet) return false; long s = Status(k); if (s == 3) return true; if (s is 1 or 2 || !mayAsk) return false;
        var t = _answer[(int)k] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mac.Pool(() => { Request(k); return 0; }); if (!await t.Task) return false;
        Mac.Pool(() => Mac.Send(Store(), Mac.S("reset"))); return true;
    }
    static unsafe void Request(Kind k)
    {
        int n = (int)k; if (_asked[n] == 0) _asked[n] = Mac.Block((nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, void>)&OnAsked, n);
        if (OperatingSystem.IsMacOSVersionAtLeast(14)) Mac.Send(Store(), Mac.S(k == Kind.Events ? "requestFullAccessToEventsWithCompletion:" : "requestFullAccessToRemindersWithCompletion:"), _asked[n]);
        else Mac.Send(Store(), Mac.S("requestAccessToEntityType:completion:"), n, _asked[n]);
    }
    static nint _token; static Action? _changed;
    /// <summary>Something in them changed (also by this app), on the UI thread.</summary>
    public static event Action? Changed { add { _changed += value; if (_token == 0 && !Mac.Quiet) _token = Mac.Listen("EKEventStoreChangedNotification", Store(), () => Dispatcher.UIThread.Post(() => _changed?.Invoke())); } remove => _changed -= value; }

    static readonly DateTime Reference = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static nint Date(DateTime local) => Mac.SendD(Mac.C("NSDate"), Mac.S("dateWithTimeIntervalSinceReferenceDate:"), ((local.Kind == DateTimeKind.Utc ? local : local.ToUniversalTime()) - Reference).TotalSeconds);
    public static DateTime Local(nint date) => Reference.AddSeconds(Math.Round(Mac.SendGetD(date, Mac.S("timeIntervalSinceReferenceDate")))).ToLocalTime();
    public static string? Text(nint o, string what) => o != 0 && Mac.Send(o, Mac.S(what)) is var s and not 0 && Mac.Text(s) is { } t && !string.IsNullOrWhiteSpace(t) ? t : null;
    public static string? Url(nint o) => o != 0 && Mac.Send(o, Mac.S("URL")) is var u and not 0 ? Text(u, "absoluteString") : null;
    public static void SetText(nint o, string setter, string? text) => Mac.Send(o, Mac.S(setter), string.IsNullOrEmpty(text) ? 0 : Mac.Str(text));
    public static void SetUrl(nint o, string? url) => Mac.Send(o, Mac.S("setURL:"), string.IsNullOrWhiteSpace(url) ? 0 : Mac.Send(Mac.C("NSURL"), Mac.S("URLWithString:"), Mac.Str(url.Trim())));
    public static bool Yes(nint o, string what) => (byte)Mac.Send(o, Mac.S(what)) != 0;
    public static string Error(nint err) => err == 0 ? "macOS didn't say why." : Text(err, "localizedDescription") ?? "macOS didn't say why.";
    static nint Num(long n) => Mac.Send(Mac.C("NSNumber"), Mac.S("numberWithLongLong:"), (nint)n);
    static nint Array(IEnumerable<nint> all) { var a = Mac.Send(Mac.C("NSMutableArray"), Mac.S("array")); foreach (var o in all) Mac.Send(a, Mac.S("addObject:"), o); return a; }

    public static string ColorOf(nint calendar)
    {
        Mac.Load("AppKit"); var c = Mac.Send(calendar, Mac.S("color")); if (c != 0) c = Mac.Send(c, Mac.S("colorUsingColorSpace:"), Mac.Send(Mac.C("NSColorSpace"), Mac.S("sRGBColorSpace"))); if (c == 0) return "#5856D6";
        int Part(string name) => (int)Math.Round(Math.Clamp(Mac.SendGetD(c, Mac.S(name)), 0, 1) * 255); return $"#{Part("redComponent"):X2}{Part("greenComponent"):X2}{Part("blueComponent"):X2}";
    }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint SendRgb(nint o, nint s, double r, double g, double b, double a);
    public static nint ColorFrom(string hex) { Mac.Load("AppKit"); var c = Color.TryParse(hex, out var v) ? v : Colors.DodgerBlue; return SendRgb(Mac.C("NSColor"), Mac.S("colorWithSRGBRed:green:blue:alpha:"), c.R / 255.0, c.G / 255.0, c.B / 255.0, 1); }

    // ───────── repeats ─────────

    /// <summary>Whether EventKit can keep this rule as it is (it knows no hours, minutes or seconds). Null or empty: no repeat, fine.</summary>
    public static bool Fits(string? rule) => string.IsNullOrEmpty(rule) || RecurrenceRule.Parse(rule) is { } r && r.Freq >= Frequency.Daily && r.ByHour.Count == 0 && r.ByMinute.Count == 0
        && !(r.Freq == Frequency.Daily && (r.ByDay.Count > 0 || r.ByMonthDay.Count > 0)) && !(r.Freq == Frequency.Weekly && r.ByMonthDay.Count > 0) && (r.ByMonth.Count == 0 && r.ByWeekNo.Count == 0 && r.ByYearDay.Count == 0 || r.Freq == Frequency.Yearly);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial nint SendRule(nint o, nint s, nint freq, nint interval, nint days, nint monthDays, nint months, nint weeks, nint yearDays, nint positions, nint end);
    /// <summary>An EKRecurrenceRule for "FREQ=…"; 0 when there is none or it doesn't fit.</summary>
    public static nint RuleFrom(string? rule)
    {
        if (string.IsNullOrEmpty(rule) || !Fits(rule) || RecurrenceRule.Parse(rule) is not { } r) return 0; bool nth = r.Freq is Frequency.Monthly or Frequency.Yearly;
        nint Nums(List<int> l) => l.Count == 0 ? 0 : Array(l.Select(n => Num(n)));
        var days = r.ByDay.Count == 0 ? 0 : Array(r.ByDay.Select(d => Mac.Send(Mac.C("EKRecurrenceDayOfWeek"), Mac.S("dayOfWeek:weekNumber:"), (int)d.Day + 1, nth ? d.Ordinal : 0)));
        nint end = r.Count is > 0 and { } n ? Mac.Send(Mac.C("EKRecurrenceEnd"), Mac.S("recurrenceEndWithOccurrenceCount:"), n) : r.Until is { } u ? Mac.Send(Mac.C("EKRecurrenceEnd"), Mac.S("recurrenceEndWithEndDate:"), Date(r.UntilIsUtc ? DateTime.SpecifyKind(u, DateTimeKind.Utc) : DateTime.SpecifyKind(r.UntilIsDate ? u.Date.AddDays(1).AddSeconds(-1) : u, DateTimeKind.Local))) : 0;
        return Mac.Send(SendRule(Mac.Send(Mac.C("EKRecurrenceRule"), Mac.S("alloc")), Mac.S("initRecurrenceWithFrequency:interval:daysOfTheWeek:daysOfTheMonth:monthsOfTheYear:weeksOfTheYear:daysOfTheYear:setPositions:end:"),
            (int)r.Freq - (int)Frequency.Daily, Math.Max(1, r.Interval), days, r.Freq == Frequency.Monthly ? Nums(r.ByMonthDay) : 0, r.Freq == Frequency.Yearly ? Nums(r.ByMonth) : 0, r.Freq == Frequency.Yearly ? Nums(r.ByWeekNo) : 0, r.Freq == Frequency.Yearly ? Nums(r.ByYearDay) : 0, days != 0 || r.ByMonthDay.Count > 0 ? Nums(r.BySetPos) : 0, end), Mac.S("autorelease"));
    }
    /// <summary>The first repeat rule of an event or reminder as "FREQ=…"; null when it doesn't repeat.</summary>
    public static string? RuleOf(nint item)
    {
        if (!Yes(item, "hasRecurrenceRules")) return null; var e = Mac.Each(Mac.Send(item, Mac.S("recurrenceRules"))).FirstOrDefault(); return e == 0 ? null : RuleText(e);
    }
    static string RuleText(nint e)
    {
        var r = new RecurrenceRule { Freq = Frequency.Daily + (int)Mac.Send(e, Mac.S("frequency")), Interval = Math.Max(1, (int)Mac.Send(e, Mac.S("interval"))) };
        void Nums(string what, List<int> into) { foreach (var n in Mac.Each(Mac.Send(e, Mac.S(what)))) into.Add((int)Mac.Send(n, Mac.S("integerValue"))); }
        foreach (var d in Mac.Each(Mac.Send(e, Mac.S("daysOfTheWeek")))) r.ByDay.Add(((int)Mac.Send(d, Mac.S("weekNumber")), (DayOfWeek)(((int)Mac.Send(d, Mac.S("dayOfTheWeek")) + 6) % 7)));
        Nums("daysOfTheMonth", r.ByMonthDay); Nums("monthsOfTheYear", r.ByMonth); Nums("weeksOfTheYear", r.ByWeekNo); Nums("daysOfTheYear", r.ByYearDay); Nums("setPositions", r.BySetPos);
        if (Mac.Send(e, Mac.S("recurrenceEnd")) is var end and not 0) { if ((int)Mac.Send(end, Mac.S("occurrenceCount")) is > 0 and var n) r.Count = n; else if (Mac.Send(end, Mac.S("endDate")) is var u and not 0) { r.Until = Local(u).Date; r.UntilIsDate = true; } }
        return r.ToString();
    }
    public static void SetRule(nint item, string? rule) => Mac.Send(item, Mac.S("setRecurrenceRules:"), RuleFrom(rule) is var r and not 0 ? Array([r]) : 0);

    /// <summary>For an app's self-test: the names used exist in this macOS, and rules and dates survive the way there and back. Opens nothing and asks for nothing.</summary>
    public static bool Check(params (string Class, string Method)[] more) => Mac.Pool(() =>
    {
        Mac.Load("EventKit"); bool ok = true; bool Has(string cls, string sel) { bool y = (byte)Mac.Send(Mac.C(cls), Mac.S(sel.StartsWith('+') ? "respondsToSelector:" : "instancesRespondToSelector:"), Mac.S(sel.TrimStart('+'))) != 0; if (!y) { ok = false; Console.WriteLine($"missing {cls} {sel}"); } return y; }
        if (OperatingSystem.IsMacOSVersionAtLeast(14)) { Has("EKEventStore", "requestFullAccessToEventsWithCompletion:"); Has("EKEventStore", "requestFullAccessToRemindersWithCompletion:"); }
        foreach (var (c, m) in new[] { ("EKEventStore", "+authorizationStatusForEntityType:"), ("EKEventStore", "requestAccessToEntityType:completion:"), ("EKEventStore", "calendarsForEntityType:"), ("EKEventStore", "reset"), ("EKCalendar", "calendarIdentifier"), ("EKCalendar", "color"), ("EKCalendar", "allowsContentModifications") }.Concat(more)) Has(c, m);
        foreach (var t in new[] { "FREQ=DAILY;INTERVAL=2", "FREQ=WEEKLY;BYDAY=MO,TH", "FREQ=MONTHLY;BYDAY=3FR", "FREQ=MONTHLY;BYDAY=-1MO", "FREQ=MONTHLY;BYMONTHDAY=15", "FREQ=YEARLY;INTERVAL=1;COUNT=4", "FREQ=WEEKLY;UNTIL=20270301" })
        { var made = RuleFrom(t); var back = made == 0 ? null : RuleText(made); if (back != RecurrenceRule.Parse(t)!.ToString()) { ok = false; Console.WriteLine($"repeat {t} came back as {back}"); } }
        var when = new DateTime(2026, 7, 1, 9, 30, 0, DateTimeKind.Local); return ok & Local(Date(when)) == when;
    });
}
