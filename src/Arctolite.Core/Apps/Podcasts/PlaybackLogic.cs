using System.Globalization;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>Where to resume, when an episode counts as played, skip sizes and speeds.</summary>
public static class Playback
{
    public const double SkipBack = 15, SkipForward = 30;
    /// <summary>Within this many seconds of the end, an episode counts as played.</summary>
    public const double EndSlack = 45;
    /// <summary>The speeds offered (0.5× to 3×).</summary>
    public static readonly IReadOnlyList<double> Speeds = new[] { 0.5, 0.75, 0.8, 0.9, 1.0, 1.1, 1.2, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 };
    public const double MinSpeed = 0.5, MaxSpeed = 3.0;

    /// <summary>Finished: past the last <see cref="EndSlack"/> seconds (or 98%) of a known length.</summary>
    public static bool IsFinished(double position, double duration) =>
        duration > 0 && (position >= duration - Math.Min(EndSlack, duration * 0.1) || position >= duration * 0.98);

    /// <summary>
    /// Where to start playing: the saved place, backed up a few seconds so you hear the end of the last sentence, or
    /// the beginning when it was finished, played or hardly started.
    /// </summary>
    public static double ResumeAt(double saved, double duration, bool played, double rewind = 3)
    {
        if (played || saved < 10) return 0;
        if (duration > 0 && IsFinished(saved, duration)) return 0;
        var at = Math.Max(0, saved - rewind);
        return duration > 0 ? Math.Min(at, duration) : at;
    }

    /// <summary>A skip that stays inside the episode.</summary>
    public static double Skip(double position, double by, double duration)
    {
        var t = Math.Max(0, position + by);
        return duration > 0 ? Math.Min(t, Math.Max(0, duration - 0.5)) : t;
    }

    public static double ClampSpeed(double s) => double.IsFinite(s) ? Math.Round(Math.Clamp(s, MinSpeed, MaxSpeed), 2) : 1.0;

    /// <summary>The next speed up (wrapping to the slowest), for the speed button's tap.</summary>
    public static double NextSpeed(double current)
    {
        foreach (var s in Speeds) if (s > current + 0.001) return s;
        return Speeds[0];
    }

    /// <summary>"1×", "1.5×", "0.75×".</summary>
    public static string SpeedLabel(double s) => ClampSpeed(s).ToString("0.##", CultureInfo.InvariantCulture) + "×";

    /// <summary>Time left at a speed (what you'll actually spend listening).</summary>
    public static double Remaining(double position, double duration, double speed) =>
        duration <= 0 ? 0 : Math.Max(0, duration - position) / ClampSpeed(speed);

    /// <summary>"1:02:03" or "4:05".</summary>
    public static string Clock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>"1 hr 2 min", "45 min", "30 sec" (lists).</summary>
    public static string Length(double seconds)
    {
        if (seconds <= 0) return "";
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        if (t.TotalHours >= 1) return t.Minutes > 0 ? $"{(int)t.TotalHours} hr {t.Minutes} min" : $"{(int)t.TotalHours} hr";
        if (t.TotalMinutes >= 1) return $"{(int)Math.Round(t.TotalMinutes)} min";
        return $"{t.Seconds} sec";
    }

    /// <summary>"35 min left" for a started episode, else its length.</summary>
    public static string LengthOrLeft(double position, double duration)
    {
        if (position > 5 && duration > position) return Length(duration - position) + " left";
        return Length(duration);
    }
}

/// <summary>The sleep timer: off, a number of minutes, or the end of the episode.</summary>
public sealed class SleepTimer
{
    /// <summary>Minutes offered (0 is "end of episode").</summary>
    public static readonly IReadOnlyList<int> Choices = new[] { 5, 10, 15, 30, 45, 60, 0 };

    public DateTimeOffset? Until { get; private set; }
    public bool EndOfEpisode { get; private set; }
    public bool IsOn => Until is not null || EndOfEpisode;

    public void Start(int minutes, DateTimeOffset now)
    {
        if (minutes <= 0) { EndOfEpisode = true; Until = null; }
        else { EndOfEpisode = false; Until = now.AddMinutes(minutes); }
    }

    public void Cancel() { Until = null; EndOfEpisode = false; }

    /// <summary>True when playback should stop now (and the timer switches off).</summary>
    public bool Due(DateTimeOffset now, bool episodeEnded)
    {
        if (EndOfEpisode && episodeEnded) { Cancel(); return true; }
        if (Until is { } u && now >= u) { Cancel(); return true; }
        return false;
    }

    public TimeSpan? Left(DateTimeOffset now) => Until is { } u ? (u > now ? u - now : TimeSpan.Zero) : null;

    /// <summary>"Sleep in 14:59", "Sleep at end of episode" or "".</summary>
    public string Label(DateTimeOffset now) =>
        EndOfEpisode ? "Stops at end of episode" : Left(now) is { } l ? $"Stops in {(int)l.TotalMinutes}:{l.Seconds:00}" : "";

    /// <summary>Volume while the last ten seconds run out (a gentle fade), else 1.</summary>
    public double FadeFactor(DateTimeOffset now)
    {
        if (Left(now) is not { } l || l.TotalSeconds > 10) return 1;
        return Math.Clamp(l.TotalSeconds / 10, 0, 1);
    }
}

/// <summary>
/// Up Next: the episodes to play after the current one, in order (ids only). "Play next" puts an episode at the
/// front, "Add to Up Next" at the end; an episode is never in it twice, and the one playing is never in it.
/// </summary>
public sealed class UpNextQueue
{
    readonly List<string> _ids;

    public UpNextQueue(IEnumerable<string>? ids = null) => _ids = ids?.Distinct().ToList() ?? new();

    public IReadOnlyList<string> Items => _ids;
    public int Count => _ids.Count;
    public bool Contains(string id) => _ids.Contains(id);

    public void PlayNext(string id) { _ids.Remove(id); _ids.Insert(0, id); }

    public void Add(string id) { if (!_ids.Contains(id)) _ids.Add(id); }

    public bool Remove(string id) => _ids.Remove(id);

    public void Clear() => _ids.Clear();

    public void Move(int from, int to)
    {
        if (from < 0 || from >= _ids.Count || to < 0 || to >= _ids.Count || from == to) return;
        var id = _ids[from];
        _ids.RemoveAt(from);
        _ids.Insert(to, id);
    }

    /// <summary>Takes the next episode off the front, skipping ids <paramref name="exists"/> says are gone.</summary>
    public string? Next(Func<string, bool>? exists = null)
    {
        while (_ids.Count > 0)
        {
            var id = _ids[0];
            _ids.RemoveAt(0);
            if (exists is null || exists(id)) return id;
        }
        return null;
    }

    /// <summary>Starting an episode takes it out of Up Next (it's playing now).</summary>
    public void Started(string id) => _ids.Remove(id);

    /// <summary>Drops ids that no longer exist (unsubscribed shows, trimmed episodes).</summary>
    public void Prune(Func<string, bool> exists) => _ids.RemoveAll(id => !exists(id));
}
