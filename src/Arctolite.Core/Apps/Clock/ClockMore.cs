using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Clock;

/// <summary>A timer kept to be started again: its name, length and sound.</summary>
public sealed class TimerPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public double Seconds { get; set; } = 300;
    public string Sound { get; set; } = "Alarm02";
}

public sealed class IntervalStep
{
    public string Name { get; set; } = "";
    public double Seconds { get; set; }
}

/// <summary>Several steps one after the other, in rounds: work and pause, sprint and rest. It keeps a start time, so it goes on with the app closed.</summary>
public sealed class IntervalPlan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public List<IntervalStep> Steps { get; set; } = new();
    public int Rounds { get; set; } = 1;
    /// <summary>The last step of the last round takes this long instead (a long break); 0 leaves it out; null: as in every round.</summary>
    public double? LastSeconds { get; set; }
    /// <summary>What rings when all of it is over.</summary>
    public string Sound { get; set; } = "Alarm02";
    public DateTime? StartedUtc { get; set; }
    /// <summary>Paused: how far it had come.</summary>
    public double? PausedAt { get; set; }

    public bool Running => StartedUtc is not null;
    public bool Active => StartedUtc is not null || PausedAt is not null;

    /// <summary>Every step in turn, with its round (from 1) and when it ends, in seconds from the start.</summary>
    public List<(string Name, double Seconds, int Round, double End)> All()
    {
        var r = new List<(string, double, int, double)>(); double at = 0; int rounds = Math.Clamp(Rounds, 1, 99);
        for (int n = 1; n <= rounds; n++)
            for (int i = 0; i < Steps.Count; i++)
            {
                double s = n == rounds && i == Steps.Count - 1 && LastSeconds is { } last ? last : Steps[i].Seconds;
                if (s <= 0) continue;
                at += s; r.Add((Steps[i].Name, s, n, at));
            }
        return r;
    }
    public double Total => All() is { Count: > 0 } a ? a[^1].End : 0;
    public double Elapsed(DateTime utcNow) => StartedUtc is { } s ? Math.Max(0, (utcNow - s).TotalSeconds) : PausedAt ?? 0;
    /// <summary>The step it is in (its number in <see cref="All"/>) and what is left of it; -1 when it is over.</summary>
    public (int Index, double Left) Now(DateTime utcNow)
    {
        double e = Elapsed(utcNow); var all = All();
        for (int i = 0; i < all.Count; i++) if (e < all[i].End) return (i, all[i].End - e);
        return (-1, 0);
    }
    public void Start(DateTime utcNow) { if (Running) return; StartedUtc = utcNow.AddSeconds(-(PausedAt ?? 0)); PausedAt = null; }
    public void Pause(DateTime utcNow) { if (!Running) return; PausedAt = Elapsed(utcNow); StartedUtc = null; }
    public void Reset() { StartedUtc = null; PausedAt = null; }
    /// <summary>On to the next step (true), or back to the start of this one, or of the one before when it has only just begun.</summary>
    public void Skip(bool on, DateTime utcNow)
    {
        var all = All(); var (i, _) = Now(utcNow); if (i < 0) return;
        double begin = all[i].End - all[i].Seconds, to = on ? all[i].End : Elapsed(utcNow) - begin < 2 && i > 0 ? all[i - 1].End - all[i - 1].Seconds : begin;
        if (Running) StartedUtc = utcNow.AddSeconds(-to); else PausedAt = to;
    }
    /// <summary>What every pomodoro app begins with, and two for sport.</summary>
    public static List<IntervalPlan> Usual() =>
    [
        new() { Id = "pomodoro", Name = "Pomodoro", Rounds = 4, LastSeconds = 15 * 60, Steps = [new() { Name = "Focus", Seconds = 25 * 60 }, new() { Name = "Break", Seconds = 5 * 60 }] },
        new() { Id = "training", Name = "Training", Rounds = 8, LastSeconds = 0, Steps = [new() { Name = "Work", Seconds = 40 }, new() { Name = "Rest", Seconds = 20 }] },
        new() { Id = "tabata", Name = "Tabata", Rounds = 8, LastSeconds = 0, Steps = [new() { Name = "Sprint", Seconds = 20 }, new() { Name = "Rest", Seconds = 10 }] },
    ];
}

/// <summary>When to go to bed and when to get up; the getting up is an alarm like any other.</summary>
public sealed class SleepPlan
{
    public bool On { get; set; }
    /// <summary>Bedtime, in minutes after midnight.</summary>
    public int Bed { get; set; } = 23 * 60;
    /// <summary>Told so many minutes before bedtime; null: not at all.</summary>
    public int? Remind { get; set; } = 30;
    public Alarm Wake { get; set; } = new() { Id = "wake", Hour = 7, Days = 0b1111111, Label = "Wake up", Sound = "Ring03" };
    /// <summary>Between bedtime and getting up.</summary>
    public TimeSpan Length => TimeSpan.FromMinutes(((Wake.Hour * 60 + Wake.Minute - Bed) % 1440 + 1440) % 1440);
    /// <summary>The next moments to be told about bedtime: one for each night before a day it wakes on.</summary>
    public IEnumerable<DateTime> Bedtimes(DateTime now, int most)
    {
        if (!On || Remind is not { } before) yield break;
        bool early = Bed < Wake.Hour * 60 + Wake.Minute; // bedtime after midnight: the same day as getting up
        int found = 0;
        for (int i = 0; i < 9 && found < most; i++)
        {
            var wake = now.Date.AddDays(i); if (!Wake.RepeatsOn(wake.DayOfWeek)) continue;
            var at = (early ? wake : wake.AddDays(-1)).AddMinutes(Bed - before); if (at > now) { found++; yield return at; }
        }
    }
}

public static class ClockWords
{
    static readonly Regex Part = new(@"(\d+(?:[.,]\d+)?|an?|half an?|one|two|three|five|ten|fifteen|twenty|thirty)\s*(hours?|hrs?|h|minutes?|mins?|min|m|seconds?|secs?|sec|s)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>"1h 20m", "90 s", "1:30:00", "12:30" (minutes and seconds), "25" (minutes), "half an hour tea": the length in seconds and what else was said; null: no length in it.</summary>
    public static (double Seconds, string Name)? Duration(string text)
    {
        text = text.Trim(); if (text.Length == 0) return null; double total = 0; string rest = text;
        if (Regex.Match(text, @"(?<![\d:])(\d{1,3}):(\d{2})(?::(\d{2}))?(?![\d:])") is { Success: true } c)
        {
            int a = int.Parse(c.Groups[1].Value), b = int.Parse(c.Groups[2].Value); total = c.Groups[3].Success ? a * 3600 + b * 60 + int.Parse(c.Groups[3].Value) : a * 60 + b; rest = text.Remove(c.Index, c.Length);
        }
        else if (Part.Matches(text) is { Count: > 0 } all)
        {
            foreach (Match m in all) total += Number(m.Groups[1].Value) * char.ToLowerInvariant(m.Groups[2].Value[0]) switch { 'h' => 3600, 'm' => 60, _ => 1 };
            rest = Part.Replace(text, " ");
        }
        else if (Regex.Match(text, @"^(\d{1,4}(?:[.,]\d+)?)(?=\s|$)|(?<=\s)(\d{1,4}(?:[.,]\d+)?)$") is { Success: true } n) { total = Number(n.Value) * 60; rest = text.Remove(n.Index, n.Length); }
        if (total is < 1 or > 99 * 3600 + 3599) return null;
        rest = Regex.Replace(rest, @"\b(?:timer|for|and|in)\b", " ", RegexOptions.IgnoreCase); rest = Regex.Replace(rest, @"\s+", " ").Trim(' ', ',', ':', '-', '–', '·');
        return (Math.Round(total), rest);
        static double Number(string s) => s.ToLowerInvariant() switch { "a" or "an" or "one" => 1, "half a" or "half an" => 0.5, "two" => 2, "three" => 3, "five" => 5, "ten" => 10, "fifteen" => 15, "twenty" => 20, "thirty" => 30, var d => double.TryParse(d.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0 };
    }

    /// <summary>The laps as a table for a spreadsheet: number, the lap, the total.</summary>
    public static string LapsCsv(StopwatchState s, DateTime utcNow)
    {
        var b = new StringBuilder("Lap,Lap time,Total,Lap seconds,Total seconds\r\n"); int n = 0; double was = 0; string S(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        foreach (var (total, len) in Laps(s, utcNow)) { b.Append(++n).Append(',').Append(StopwatchState.Format(len)).Append(',').Append(StopwatchState.Format(total)).Append(',').Append(S(len)).Append(',').Append(S(total)).Append("\r\n"); was = total; }
        return b.ToString();
    }
    /// <summary>The same to read or send.</summary>
    public static string LapsText(StopwatchState s, DateTime utcNow)
    {
        var all = Laps(s, utcNow); var b = new StringBuilder("Total " + StopwatchState.Format(s.Elapsed(utcNow)) + "\n"); if (all.Count > 1) for (int i = 0; i < all.Count; i++) b.Append("Lap ").Append(i + 1).Append("  ").Append(StopwatchState.Format(all[i].Length)).Append("  (").Append(StopwatchState.Format(all[i].Total)).Append(")\n"); return b.ToString().TrimEnd();
    }
    /// <summary>Every lap with the one going on: where it ended, how long it took.</summary>
    static List<(double Total, double Length)> Laps(StopwatchState s, DateTime utcNow)
    {
        var r = new List<(double, double)>(); double was = 0; foreach (var m in s.LapMarks) { r.Add((m, m - was)); was = m; } double e = s.Elapsed(utcNow); if (e - was > 0.004 || r.Count == 0) r.Add((e, e - was)); return r;
    }
}
