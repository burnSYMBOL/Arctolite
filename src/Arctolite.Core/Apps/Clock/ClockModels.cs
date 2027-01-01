using System.Globalization;

namespace Arctolite.Core.Apps.Clock;

/// <summary>An alarm: a time of day, the weekdays it repeats on (none = once), a label and a sound.</summary>
public sealed class Alarm
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public int Hour { get; set; } = 7;
    public int Minute { get; set; }
    /// <summary>Repeat days as bits: 1 &lt;&lt; (int)DayOfWeek. 0 = rings once.</summary>
    public int Days { get; set; }
    public string Label { get; set; } = "Alarm";
    /// <summary>A sound key ("Alarm01", "Ring03") or a file path (played only while the app is open).</summary>
    public string Sound { get; set; } = "Alarm01";
    public bool Snooze { get; set; } = true;
    public int SnoozeMinutes { get; set; } = 9;
    public bool Enabled { get; set; } = true;
    /// <summary>A one-time alarm that has already rung is switched off; this remembers the day it was set for.</summary>
    public DateTime? OnceFor { get; set; }
    /// <summary>A repeating alarm stays silent this once.</summary>
    public DateTime? Skip { get; set; }

    public bool RepeatsOn(DayOfWeek d) => (Days & (1 << (int)d)) != 0;

    /// <summary>The next time it rings after <paramref name="now"/> (null when switched off).</summary>
    public DateTime? Next(DateTime now)
    {
        if (!Enabled) return null;
        if (Days == 0 && OnceFor is { } once) return once > now ? once : null;
        var today = now.Date.AddHours(Hour).AddMinutes(Minute);
        if (Days == 0) return today > now ? today : today.AddDays(1);
        for (int i = 0; i < 15; i++)
        {
            var t = today.AddDays(i);
            if (t > now && RepeatsOn(t.DayOfWeek) && t != Skip) return t;
        }
        return null;
    }

    /// <summary>Every ring between now and <paramref name="until"/> (for scheduling notifications ahead).</summary>
    public IEnumerable<DateTime> Upcoming(DateTime now, DateTime until)
    {
        if (!Enabled) yield break;
        if (Days == 0) { if (Next(now) is { } once && once <= until) yield return once; yield break; }
        for (var t = now.Date.AddHours(Hour).AddMinutes(Minute); t <= until; t = t.AddDays(1))
            if (t > now && RepeatsOn(t.DayOfWeek) && t != Skip) yield return t;
    }

    /// <summary>"Never", "Every day", "Weekdays", "Weekends", "Mon Wed Fri".</summary>
    public static string DaysText(int days)
    {
        const int weekdays = 0b0111110, weekend = 0b1000001;
        if (days == 0) return "Never";
        if (days == 0b1111111) return "Every day";
        if (days == weekdays) return "Weekdays";
        if (days == weekend) return "Weekends";
        var names = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
        return string.Join(" ", Enumerable.Range(0, 7).Select(i => (i + 1) % 7).Where(i => (days & (1 << i)) != 0).Select(i => names[i]));
    }
}

/// <summary>A countdown timer. Running timers keep an end time, so they carry on while the app is closed.</summary>
public sealed class CountdownTimer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Label { get; set; } = "";
    public double DurationSeconds { get; set; } = 300;
    /// <summary>Running: when it finishes (UTC).</summary>
    public DateTime? EndsUtc { get; set; }
    /// <summary>Paused: what was left.</summary>
    public double? PausedRemaining { get; set; }
    public string Sound { get; set; } = "Alarm02";

    public bool Running => EndsUtc is not null;
    public bool Paused => EndsUtc is null && PausedRemaining is not null;

    public double Remaining(DateTime utcNow) =>
        EndsUtc is { } e ? Math.Max(0, (e - utcNow).TotalSeconds) : PausedRemaining ?? DurationSeconds;

    public void Start(DateTime utcNow) { EndsUtc = utcNow.AddSeconds(PausedRemaining ?? DurationSeconds); PausedRemaining = null; }
    public void Pause(DateTime utcNow) { if (EndsUtc is null) return; PausedRemaining = Remaining(utcNow); EndsUtc = null; }
    public void Reset() { EndsUtc = null; PausedRemaining = null; }
}

/// <summary>The stopwatch: it keeps a start time, so it keeps running while the app is closed.</summary>
public sealed class StopwatchState
{
    public DateTime? StartedUtc { get; set; }
    public double AccumulatedSeconds { get; set; }
    /// <summary>Total elapsed time at each lap press.</summary>
    public List<double> LapMarks { get; set; } = new();

    public bool Running => StartedUtc is not null;
    public double Elapsed(DateTime utcNow) => AccumulatedSeconds + (StartedUtc is { } s ? Math.Max(0, (utcNow - s).TotalSeconds) : 0);
    public void Start(DateTime utcNow) { if (StartedUtc is null) StartedUtc = utcNow; }
    public void Stop(DateTime utcNow) { AccumulatedSeconds = Elapsed(utcNow); StartedUtc = null; }
    public void Reset() { StartedUtc = null; AccumulatedSeconds = 0; LapMarks.Clear(); }
    public void Lap(DateTime utcNow) { if (Running) LapMarks.Add(Elapsed(utcNow)); }

    /// <summary>Each finished lap's own length.</summary>
    public List<double> LapLengths()
    {
        var r = new List<double>();
        double prev = 0;
        foreach (var m in LapMarks) { r.Add(m - prev); prev = m; }
        return r;
    }

    /// <summary>Indexes of the fastest and slowest finished laps (only once there are two or more).</summary>
    public static (int best, int worst) BestWorst(IReadOnlyList<double> laps)
    {
        if (laps.Count < 2) return (-1, -1);
        int best = 0, worst = 0;
        for (int i = 1; i < laps.Count; i++)
        {
            if (laps[i] < laps[best]) best = i;
            if (laps[i] > laps[worst]) worst = i;
        }
        return best == worst ? (-1, -1) : (best, worst);
    }

    /// <summary>"01:02.34" or "1:01:02.34".</summary>
    public static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        int cs = t.Milliseconds / 10;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{cs:00}" : $"{t.Minutes:00}:{t.Seconds:00}.{cs:00}";
    }
}

public static class ClockText
{
    /// <summary>"Today, +3 h", "Tomorrow, +5 h 30 min", "Yesterday, −8 h" for a city compared with here.</summary>
    public static string Offset(TimeZoneInfo city, DateTime utcNow, TimeZoneInfo? here = null)
    {
        here ??= TimeZoneInfo.Local;
        var cityNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, city);
        var hereNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, here);
        var diff = city.GetUtcOffset(utcNow) - here.GetUtcOffset(utcNow);
        string day = cityNow.Date == hereNow.Date ? "Today" : cityNow.Date > hereNow.Date ? "Tomorrow" : "Yesterday";
        if (diff == TimeSpan.Zero) return day + ", same time";
        string sign = diff > TimeSpan.Zero ? "+" : "−";
        var a = diff.Duration();
        string amount = a.Minutes == 0 ? $"{(int)a.TotalHours} h" : (int)a.TotalHours == 0 ? $"{a.Minutes} min" : $"{(int)a.TotalHours} h {a.Minutes} min";
        return $"{day}, {sign}{amount}";
    }

    /// <summary>Daytime roughly 6:00–18:59 (for the sun / moon badge).</summary>
    public static bool IsDay(DateTime cityTime) => cityTime.Hour is >= 6 and < 19;

    /// <summary>"4:05" / "1:02:03" for a timer.</summary>
    public static string Countdown(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, seconds)));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }
}
