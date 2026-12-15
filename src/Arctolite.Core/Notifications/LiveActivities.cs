namespace Arctolite.Core.Notifications;

/// <summary>What a Live Activity's value shows.</summary>
public enum LiveKind
{
    /// <summary>Just a title and subtitle (now playing, AI answering).</summary>
    Plain = 0,
    /// <summary>A 0–1 progress bar and percentage (downloads, extraction).</summary>
    Progress = 1,
    /// <summary>Time left until <see cref="LiveActivity.EndsUtc"/> (timers).</summary>
    Countdown = 2,
    /// <summary>Time since <see cref="LiveActivity.StartedUtc"/> (stopwatch, recordings).</summary>
    Elapsed = 3,
}

/// <summary>A button on a Live Activity ("Pause", "Stop"). The app handles it through its callback.</summary>
public sealed record LiveAction(string Id, string Label, string Glyph = "");

/// <summary>
/// One ongoing thing shown live — a timer counting down, a recording, a download — in the notification column, as a
/// compact pill at the top of the screen and on Home. In memory only: it ends with what it shows (or with Arctolite).
/// </summary>
public sealed class LiveActivity
{
    public string Id { get; set; } = "";
    public string App { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public LiveKind Kind { get; set; }
    /// <summary>0–1 for <see cref="LiveKind.Progress"/>; null: indeterminate.</summary>
    public double? Progress { get; set; }
    public DateTime? EndsUtc { get; set; }
    public DateTime? StartedUtc { get; set; }
    /// <summary>Paused: the value stays at <see cref="FrozenValue"/> (time left or elapsed when it was paused).</summary>
    public bool Paused { get; set; }
    public TimeSpan FrozenValue { get; set; }
    public List<LiveAction> Actions { get; set; } = new();
    /// <summary>What tapping the activity opens (an Arctolite address), or empty.</summary>
    public string Link { get; set; } = "";
    /// <summary>Tinted red (recording).</summary>
    public bool Alert { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public LiveActivity Clone()
    {
        var c = (LiveActivity)MemberwiseClone();
        c.Actions = Actions.ToList();
        return c;
    }
}

/// <summary>
/// The Live Activities running now (pure, unit-tested): start replaces one with the same id, update changes it in
/// place, end removes it. <see cref="Primary"/> picks what the compact pill shows. Thread-safe.
/// </summary>
public sealed class LiveActivityBoard
{
    public const int MaxActivities = 8;
    readonly List<LiveActivity> _items = new();
    readonly object _gate = new();

    /// <summary>Raised after any change (on the thread that made it).</summary>
    public event Action? Changed;

    /// <summary>Snapshots, oldest first (the order they started in, like iOS).</summary>
    public IReadOnlyList<LiveActivity> Items { get { lock (_gate) return _items.Select(x => x.Clone()).ToList(); } }
    public int Count { get { lock (_gate) return _items.Count; } }

    public void Start(LiveActivity a)
    {
        if (string.IsNullOrEmpty(a.Id)) throw new ArgumentException("A Live Activity needs an id.", nameof(a));
        lock (_gate)
        {
            int at = _items.FindIndex(x => x.Id == a.Id);
            a.UpdatedUtc = DateTime.UtcNow;
            if (at >= 0) { a.CreatedUtc = _items[at].CreatedUtc; _items[at] = a.Clone(); }
            else
            {
                _items.Add(a.Clone());
                // Too many: the oldest plain one goes first (a timer or download matters more).
                while (_items.Count > MaxActivities)
                {
                    int drop = _items.FindIndex(x => x.Kind == LiveKind.Plain);
                    _items.RemoveAt(drop >= 0 && drop < _items.Count - 1 ? drop : 0);
                }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Changes a running activity. False when there's none with that id (it ended).</summary>
    public bool Update(string id, Action<LiveActivity> change)
    {
        lock (_gate)
        {
            var a = _items.FirstOrDefault(x => x.Id == id);
            if (a is null) return false;
            change(a);
            if (a.Progress is { } p) a.Progress = Math.Clamp(p, 0, 1);
            a.UpdatedUtc = DateTime.UtcNow;
        }
        Changed?.Invoke();
        return true;
    }

    public bool End(string id)
    {
        bool removed;
        lock (_gate) removed = _items.RemoveAll(x => x.Id == id) > 0;
        if (removed) Changed?.Invoke();
        return removed;
    }

    /// <summary>Ends every activity of an app (it closed).</summary>
    public int EndApp(string app)
    {
        int n;
        lock (_gate) n = _items.RemoveAll(x => string.Equals(x.App, app, StringComparison.OrdinalIgnoreCase));
        if (n > 0) Changed?.Invoke();
        return n;
    }

    public LiveActivity? Get(string id) { lock (_gate) return _items.FirstOrDefault(x => x.Id == id)?.Clone(); }

    /// <summary>
    /// What the compact pill shows: something alerting (recording) first, then the countdown ending soonest, then the
    /// most recently updated.
    /// </summary>
    public LiveActivity? Primary(DateTime nowUtc)
    {
        lock (_gate)
        {
            if (_items.Count == 0) return null;
            return _items.OrderByDescending(x => x.Alert)
                .ThenBy(x => x.Kind == LiveKind.Countdown && !x.Paused && x.EndsUtc is { } e ? (e - nowUtc).Ticks : long.MaxValue)
                .ThenByDescending(x => x.UpdatedUtc).First().Clone();
        }
    }

    /// <summary>The time or percentage an activity shows now ("4:59", "1:02:03", "45%"; "" for plain or unknown).</summary>
    public static string ValueText(LiveActivity a, DateTime nowUtc)
    {
        switch (a.Kind)
        {
            case LiveKind.Countdown:
                if (a.Paused) return Clock(a.FrozenValue, up: true);
                return a.EndsUtc is { } end ? Clock(end - nowUtc, up: true) : "";
            case LiveKind.Elapsed:
                if (a.Paused) return Clock(a.FrozenValue);
                return a.StartedUtc is { } start ? Clock(nowUtc - start) : "";
            case LiveKind.Progress:
                return a.Progress is { } p ? $"{Math.Round(Math.Clamp(p, 0, 1) * 100):0}%" : "";
            default:
                return "";
        }
    }

    /// <summary>
    /// "0:05", "4:59", "1:02:03" (never negative: a finished countdown shows 0:00). <paramref name="up"/>: round up, the
    /// way a countdown reads (4.2 s left shows 0:05); elapsed time rounds down.
    /// </summary>
    public static string Clock(TimeSpan t, bool up = false)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        long secs = up ? (long)Math.Ceiling(t.TotalSeconds - 0.0001) : (long)Math.Floor(t.TotalSeconds);
        long h = secs / 3600, m = secs / 60 % 60, s = secs % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    /// <summary>True when an activity needs redrawing every second (a running clock).</summary>
    public static bool Ticks(LiveActivity a) => !a.Paused && a.Kind is LiveKind.Countdown or LiveKind.Elapsed;
}
