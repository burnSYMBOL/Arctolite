namespace Arctolite.Core.Startup;

/// <summary>
/// When a piece of start-up work may run, counted from the launcher's first drawn frame. Saved nowhere: numbers may
/// change freely.
/// </summary>
public enum StartupStage
{
    /// <summary>Right after the first frame (once the UI thread is idle): things Home shows or the user may need at once.</summary>
    FirstFrame = 0,
    /// <summary>About a second later: background features (Edges' extras, Messages, AI hotkeys, the app library scan).</summary>
    Soon = 1,
    /// <summary>About two seconds later: refreshes that can wait (drawn icons, Arctolite Apps, mirrors).</summary>
    Later = 2,
    /// <summary>About three seconds later: checks nobody waits for (updates, default-app status).</summary>
    Idle = 3,
}

/// <summary>
/// 3.18 "Home first, the rest later": the ordered, staggered queue of start-up work that used to run in one burst
/// while (or right after) the launcher first drew. Pure scheduling (no WPF, unit-tested); the launcher's runner
/// (Services/StartupWork.cs) asks <see cref="NextDue"/> when to wake and <see cref="TryTake"/> what to run, one job at
/// a time at idle priority, so input and animation stay smooth between jobs.
/// <para>
/// Rules: jobs run strictly in (stage, order added) order — a later stage never overtakes an earlier one, even when
/// added first; a stage starts no sooner than its delay after the first frame; consecutive jobs are at least
/// <see cref="Gap"/> apart. A weak PC (<see cref="Settings.DeviceProfile"/>) stretches the delays and the gap.
/// </para>
/// </summary>
public sealed class StartupQueue<T>
{
    /// <summary>One queued job.</summary>
    public sealed record Job(string Name, StartupStage Stage, long Order, T Payload);

    readonly List<Job> _jobs = new();
    readonly object _gate = new();
    long _next;

    double _scale = 1;

    /// <param name="scale">Stretches the stage delays and the gap (1 = standard; Light PCs use more).</param>
    public StartupQueue(double scale = 1) => Scale = scale;

    /// <summary>Stretches the stage delays and the gap (1 = standard; 0.25–4; anything else counts as 1).</summary>
    public double Scale
    {
        get => _scale;
        set => _scale = double.IsFinite(value) && value > 0 ? Math.Clamp(value, 0.25, 4) : 1;
    }

    /// <summary>The smallest time between two jobs.</summary>
    public TimeSpan Gap => TimeSpan.FromMilliseconds(150 * Scale);

    /// <summary>How long after the first frame a stage may start.</summary>
    public TimeSpan StageDelay(StartupStage stage) => TimeSpan.FromMilliseconds(BaseDelayMs(stage) * Scale);

    static double BaseDelayMs(StartupStage stage) => stage switch
    {
        StartupStage.FirstFrame => 0,
        StartupStage.Soon => 1000,
        StartupStage.Later => 2000,
        _ => 3000,
    };

    public int Count { get { lock (_gate) return _jobs.Count; } }

    /// <summary>Queues a job (thread-safe). Unknown stage numbers count as <see cref="StartupStage.Idle"/>.</summary>
    public void Add(string name, StartupStage stage, T payload)
    {
        if (!Enum.IsDefined(stage)) stage = StartupStage.Idle;
        lock (_gate) _jobs.Add(new Job(name ?? "", stage, _next++, payload));
    }

    Job? Head()
    {
        Job? best = null;
        foreach (var j in _jobs)
            if (best is null || j.Stage < best.Stage || (j.Stage == best.Stage && j.Order < best.Order)) best = j;
        return best;
    }

    /// <summary>
    /// How long from now until the next job may run (zero: now), or null when the queue is empty.
    /// <paramref name="sinceFirstFrame"/>: time since the first frame; <paramref name="sinceLastJob"/>: time since the
    /// last job ran (null: none yet).
    /// </summary>
    public TimeSpan? NextDue(TimeSpan sinceFirstFrame, TimeSpan? sinceLastJob)
    {
        lock (_gate)
        {
            var head = Head();
            if (head is null) return null;
            var wait = StageDelay(head.Stage) - sinceFirstFrame;
            if (sinceLastJob is { } last) { var g = Gap - last; if (g > wait) wait = g; }
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
    }

    /// <summary>Takes the next job if it is due (see <see cref="NextDue"/>); false when none is due yet.</summary>
    public bool TryTake(TimeSpan sinceFirstFrame, TimeSpan? sinceLastJob, out Job job)
    {
        lock (_gate)
        {
            job = null!;
            if (NextDue(sinceFirstFrame, sinceLastJob) is not { } due || due > TimeSpan.Zero) return false;
            var head = Head()!;
            _jobs.Remove(head);
            job = head;
            return true;
        }
    }

    /// <summary>
    /// 3.18 review: takes the queued job named <paramref name="name"/> now, whatever its stage or delay (the user got to
    /// something that needs it before its turn: search before the app scan, the Edges window before its extras). False
    /// when it isn't queued (already ran, or never added).
    /// </summary>
    public bool TryTakeNamed(string name, out Job job)
    {
        lock (_gate)
        {
            job = null!;
            Job? found = null;
            foreach (var j in _jobs)
                if (string.Equals(j.Name, name, StringComparison.Ordinal) && (found is null || j.Order < found.Order)) found = j;
            if (found is null) return false;
            _jobs.Remove(found);
            job = found;
            return true;
        }
    }

    /// <summary>Everything still queued, in the order it will run (for the log and tests).</summary>
    public IReadOnlyList<Job> Pending()
    {
        lock (_gate) return _jobs.OrderBy(j => j.Stage).ThenBy(j => j.Order).ToList();
    }

    /// <summary>Removes and returns everything still queued, in order (shutting down, or running it all at once).</summary>
    public IReadOnlyList<Job> Drain()
    {
        lock (_gate)
        {
            var all = _jobs.OrderBy(j => j.Stage).ThenBy(j => j.Order).ToList();
            _jobs.Clear();
            return all;
        }
    }
}
