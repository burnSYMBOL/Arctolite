using System.Globalization;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// How long was read on which day (reading.json, only on this Mac). Nothing ticks for it: each time a page moves, the
/// time since the last movement counts, a page left open while you're away only for its first minutes.
/// </summary>
public sealed class ReadingLog
{
    /// <summary>Seconds by day ("2026-12-31").</summary>
    public Dictionary<string, double> Days { get; set; } = new();
    /// <summary>Minutes a day to aim for (0: no goal), and books a year.</summary>
    public int Goal { get; set; } = 15; public int YearGoal { get; set; }
    /// <summary>The goal was reached and said so on this day.</summary>
    public string Told { get; set; } = "";

    static ReadingLog? _shared; public static ReadingLog Shared => _shared ??= AppHost.Load<ReadingLog>(ReaderApp.Info, "reading.json"); internal static void Forget() => _shared = null;
    public void Save() => AppHost.Save(ReaderApp.Info, this, "reading.json");
    internal static Func<DateTime> Clock = () => DateTime.Now;
    public static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    /// <summary>How much of a pause counts as reading: all of it up to five minutes; after a longer one, two.</summary>
    public static double Counts(double seconds) => !(seconds > 0) ? 0 : seconds <= 300 ? seconds : 120;
    /// <summary>True when today's goal has just been reached.</summary>
    public bool Add(double seconds) { if (seconds <= 0) return false; var k = Key(Clock()); double was = Days.GetValueOrDefault(k), now = was + seconds; Days[k] = now; if (Goal <= 0 || was >= Goal * 60 || now < Goal * 60 || Told == k) return false; Told = k; return true; }
    public int Minutes(DateTime day) => (int)(Days.GetValueOrDefault(Key(day)) / 60);
    /// <summary>Days in a row up to today with the goal reached (any reading at all when there's no goal); today only counts once it is.</summary>
    public int Streak { get { bool Met(DateTime d) => Days.GetValueOrDefault(Key(d)) >= Math.Max(60, Goal * 60); var d = Clock().Date; if (!Met(d)) d = d.AddDays(-1); int n = 0; while (Met(d)) { n++; d = d.AddDays(-1); } return n; } }
    public int Best { get { int best = 0, run = 0; DateTime? last = null; foreach (var k in Days.Where(p => p.Value >= Math.Max(60, Goal * 60)).Select(p => p.Key).Order(StringComparer.Ordinal)) { if (!DateTime.TryParseExact(k, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue; run = last is { } l && d == l.AddDays(1) ? run + 1 : 1; best = Math.Max(best, run); last = d; } return best; } }
    public static string Say(double seconds) { int m = (int)(seconds / 60); return m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60} min"; }
}
