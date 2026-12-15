namespace Arctolite.Core.Power;

/// <summary>What the whole-app efficiency mode needs to know right now.</summary>
/// <param name="Enabled">Settings › Performance › "Efficiency mode in the background" on, and Compatibility rendering off.</param>
/// <param name="AnySeen">At least one Arctolite window can be seen (shown, not minimised, cloaked or fully covered).</param>
/// <param name="Busy">Something is playing, recording, downloading, syncing or ringing (<see cref="Busy"/>).</param>
public readonly record struct EfficiencyFacts(bool Enabled, bool AnySeen, bool Busy)
{
    public bool Eligible => Enabled && !AnySeen && !Busy;
}

public enum EfficiencyState
{
    /// <summary>Normal: something is seen or busy (or the mode is off).</summary>
    Normal,
    /// <summary>Nothing seen or busy: waiting out the quiet period.</summary>
    Waiting,
    /// <summary>The quiet period is over: asking Windows whether any audio stream of ours is active.</summary>
    CheckingAudio,
    /// <summary>The whole process runs under EcoQoS, below-normal priority and low memory priority.</summary>
    Efficient,
}

/// <summary>What the host should do after a step of <see cref="EfficiencyMachine"/>.</summary>
/// <param name="Exit">Leave efficiency mode now (restore QoS, priority and memory priority).</param>
/// <param name="Enter">Enter efficiency mode now.</param>
/// <param name="CheckAudio">Ask (off the UI thread) whether an audio stream of ours is active, then call <see cref="EfficiencyMachine.AudioChecked"/>.</param>
/// <param name="Arm">Call <see cref="EfficiencyMachine.Due"/> after this long (a one-shot timer); null: stop the timer.</param>
public readonly record struct EfficiencyStep(bool Exit = false, bool Enter = false, bool CheckAudio = false, TimeSpan? Arm = null)
{
    public static readonly EfficiencyStep None = new();
}

/// <summary>
/// 3.19 whole-app efficiency mode, like Edge's: once no Arctolite window can be seen and nothing is playing, recording,
/// downloading, syncing or ringing for <see cref="QuietPeriod"/>, the process goes under EcoQoS; any window becoming
/// seen, a wake event (Edges touch, hotkey, alarm, notification) or busy work leaves it at once. Pure and unit-tested;
/// the host (Platform.Efficiency) feeds it facts and times and does what each <see cref="EfficiencyStep"/> says.
/// Not thread-safe: the host serialises calls.
/// </summary>
public sealed class EfficiencyMachine
{
    /// <summary>How long everything must stay unseen and idle before efficiency mode starts.</summary>
    public static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(10);
    /// <summary>When the audio check finds a stream of ours active (or can't tell), when to look again.</summary>
    public static readonly TimeSpan AudioRetry = TimeSpan.FromSeconds(30);

    public EfficiencyState State { get; private set; } = EfficiencyState.Normal;
    /// <summary>When the waiting period ends (Waiting only).</summary>
    public DateTime? DueAt { get; private set; }
    public int Entries { get; private set; }
    public int Exits { get; private set; }

    /// <summary>The facts changed (or might have): re-decide.</summary>
    public EfficiencyStep Update(EfficiencyFacts f, DateTime now)
    {
        if (!f.Eligible)
        {
            bool exit = State == EfficiencyState.Efficient;
            if (exit) Exits++;
            State = EfficiencyState.Normal;
            DueAt = null;
            return new EfficiencyStep(Exit: exit);
        }
        switch (State)
        {
            case EfficiencyState.Normal:
                State = EfficiencyState.Waiting;
                DueAt = now + QuietPeriod;
                return new EfficiencyStep(Arm: QuietPeriod);
            case EfficiencyState.Waiting:
                return new EfficiencyStep(Arm: Remaining(now));
            default:
                return EfficiencyStep.None; // checking audio, or already efficient
        }
    }

    /// <summary>
    /// A wake event (an Edges touch, a hotkey, an alarm or timer firing, a notification arriving): leave efficiency mode
    /// now, and if nothing else changed start the quiet period again from now.
    /// </summary>
    public EfficiencyStep Wake(EfficiencyFacts f, DateTime now)
    {
        bool exit = State == EfficiencyState.Efficient;
        if (exit) Exits++;
        State = EfficiencyState.Normal;
        DueAt = null;
        var next = Update(f, now);
        return next with { Exit = exit || next.Exit };
    }

    /// <summary>The one-shot timer fired.</summary>
    public EfficiencyStep Due(EfficiencyFacts f, DateTime now)
    {
        if (!f.Eligible) return Update(f, now);
        if (State != EfficiencyState.Waiting) return Update(f, now);
        var left = Remaining(now);
        if (left > TimeSpan.FromMilliseconds(50)) return new EfficiencyStep(Arm: left); // a timer that fired a hair early
        State = EfficiencyState.CheckingAudio;
        DueAt = null;
        return new EfficiencyStep(CheckAudio: true);
    }

    /// <summary>
    /// The answer to <see cref="EfficiencyStep.CheckAudio"/>: true (a stream of ours is active), false (none), null
    /// (couldn't tell: treated as active, the safe side). Enters efficiency mode only if nothing changed meanwhile.
    /// </summary>
    public EfficiencyStep AudioChecked(bool? active, EfficiencyFacts f, DateTime now)
    {
        if (State != EfficiencyState.CheckingAudio) return EfficiencyStep.None; // a wake or a change came first
        if (!f.Eligible) return Update(f, now);
        if (active != false)
        {
            State = EfficiencyState.Waiting;
            DueAt = now + AudioRetry;
            return new EfficiencyStep(Arm: AudioRetry);
        }
        State = EfficiencyState.Efficient;
        Entries++;
        return new EfficiencyStep(Enter: true);
    }

    TimeSpan Remaining(DateTime now)
    {
        var left = (DueAt ?? now) - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Transitions are logged by count, not one line each: the first few, then every 50th.</summary>
    public static bool ShouldLog(int count) => count <= 3 || count % 50 == 0;
}
