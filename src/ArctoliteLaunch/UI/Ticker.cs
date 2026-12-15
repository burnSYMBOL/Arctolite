using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Arctolite.Core.Power;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A periodic UI timer that shares wake-ups with every other one on its thread (3.18). Drop-in for a periodic
/// <see cref="DispatcherTimer"/> (<c>Interval</c>, <c>Start</c>, <c>Stop</c>, <c>IsEnabled</c>, <c>Tick</c>), but:
/// <list type="bullet">
/// <item>its period is rounded up to a shared bucket (1/2/5/10/15/30 s, 1/2/5/10/15/30 min …; <see cref="Snap"/> off
/// keeps it exact) and it fires on that period's wall-clock boundary, so a 1 s clock ticks right after each second and
/// everything with a 5 s period fires on :00, :05, :10 … together;</item>
/// <item>each kind has a coalescing tolerance (clocks none, background refreshes up to 30 s), and one
/// DispatcherTimer per thread wakes once for every timer that's due (<see cref="TickSchedule"/>, Core, tested);</item>
/// <item>on battery, <see cref="TickKind.Refresh"/> timers (and <see cref="TickKind.Status"/> ones whose
/// <see cref="Visible"/> says nobody sees them) run ×2 slower, ×4 on battery saver. Clocks and critical timers never
/// stretch.</item>
/// </list>
/// Settings › Advanced › Compatibility rendering turns all of that off (each timer fires "interval after start", the
/// 3.17 timing). Not for animation frames or short one-shots: keep DispatcherTimer for those.
/// </summary>
public sealed class Ticker
{
    readonly Dispatcher _dispatcher;
    TimeSpan _interval = TimeSpan.FromSeconds(1);
    internal TickSchedule.Entry? Entry;

    public Ticker(TickKind kind = TickKind.Status, Dispatcher? dispatcher = null)
    {
        Kind = kind;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public TickKind Kind { get; }

    /// <summary>Round the period up to a shared bucket (default). Off: align to multiples of the exact interval.</summary>
    public bool Snap { get; init; } = true;

    /// <summary>For <see cref="TickKind.Status"/>: whether anybody can see what it updates (null: always visible).</summary>
    public Func<bool>? Visible { get; set; }

    public object? Tag { get; set; }

    public TimeSpan Interval
    {
        get => _interval;
        set
        {
            if (value <= TimeSpan.Zero) value = TimeSpan.FromMilliseconds(1);
            if (value == _interval) return;
            _interval = value;
            if (IsEnabled) { Stop(); Start(); }
        }
    }

    public bool IsEnabled => Entry is not null;

    public event EventHandler? Tick;

    public void Start()
    {
        if (Entry is not null) return;
        TickerHub.For(_dispatcher).Add(this);
    }

    public void Stop()
    {
        if (Entry is null) return;
        TickerHub.For(_dispatcher).Remove(this);
    }

    internal void Raise() => Tick?.Invoke(this, EventArgs.Empty);

    internal int Stretch(PowerFacts facts)
    {
        bool visible = true;
        if (Kind == TickKind.Status && Visible is { } v) { try { visible = v(); } catch { } }
        return TickerPolicy.Stretch(Kind, facts, visible);
    }

    /// <summary>
    /// The <see cref="Seen.PresenceTimers.Pause"/> behaviour for a ticker: stops while <paramref name="owner"/> can't be
    /// seen and starts again (after <paramref name="resumed"/>, so it catches up at once) when it can, if it was running.
    /// </summary>
    public Seen.PresenceWatch PauseWhileUnseen(System.Windows.FrameworkElement owner, Action? resumed = null, Func<bool>? stillWanted = null)
    {
        bool paused = false;
        Seen.PresenceWatch? watch = null;
        watch = Seen.PresenceWatch.Attach(owner, seen =>
        {
            if (!seen) { if (IsEnabled) { paused = true; Stop(); } }
            else if (paused)
            {
                paused = false;
                if (stillWanted?.Invoke() == false) return;
                try { resumed?.Invoke(); } catch (Exception ex) { Log.Warn("Ticker resume: " + ex.Message); }
                Start();
            }
        });
        Tick += (_, _) => { if (watch is { IsSeen: false } && IsEnabled) { paused = true; Stop(); } };
        if (!watch.IsSeen && IsEnabled && owner.IsLoaded) { paused = true; Stop(); }
        return watch;
    }

    /// <summary>How many tickers are scheduled on this thread (diagnostics).</summary>
    public static int ActiveCount(Dispatcher? d = null) => TickerHub.For(d ?? Dispatcher.CurrentDispatcher).Count;
}

/// <summary>One per UI thread: the shared schedule and the single DispatcherTimer that serves it.</summary>
sealed class TickerHub
{
    static readonly ConditionalWeakTable<Dispatcher, TickerHub> Hubs = new();
    /// <summary>Wake a little after the boundary so DateTime.Now has surely passed it (the tick-count clock is coarse).</summary>
    static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(15);

    readonly Dispatcher _dispatcher;
    readonly TickSchedule _schedule = new();
    readonly DispatcherTimer _wake;
    PowerFacts _facts = PowerFacts.Default;
    bool _powerHooked;

    public static TickerHub For(Dispatcher d) => Hubs.GetValue(d, x => new TickerHub(x));

    TickerHub(Dispatcher d)
    {
        _dispatcher = d;
        _wake = new DispatcherTimer(DispatcherPriority.Background, d); // the priority a plain DispatcherTimer has
        _wake.Tick += (_, _) => OnWake();
    }

    public int Count => _schedule.Entries.Count;

    PowerFacts ReadFacts()
    {
        try { return PowerWatch.Facts; } catch { return PowerFacts.Default; }
    }

    public void Add(Ticker t)
    {
        HookPower();
        _facts = ReadFacts();
        t.Entry = _schedule.Add(t.Interval, t.Kind, DateTime.Now, t.Stretch(_facts), t.Snap, plain: _facts.Compatibility, tag: t);
        Rearm();
    }

    public void Remove(Ticker t)
    {
        if (t.Entry is { } e) _schedule.Remove(e);
        t.Entry = null;
        Rearm();
    }

    void HookPower()
    {
        if (_powerHooked) return;
        _powerHooked = true;
        // A power change re-stretches at once (otherwise it's noticed at the next wake-up).
        try { PowerWatch.Changed += () => _dispatcher.BeginInvoke(() => { Restretch(); Rearm(); }, DispatcherPriority.Background); }
        catch (Exception ex) { Log.Info("Ticker power hook: " + ex.Message); }
    }

    void Restretch()
    {
        _facts = ReadFacts();
        var now = DateTime.Now;
        foreach (var e in _schedule.Entries)
            if (e.Tag is Ticker t) _schedule.SetStretch(e, t.Stretch(_facts), now, _facts.Compatibility);
    }

    void OnWake()
    {
        _wake.Stop();
        try
        {
            Restretch();
            foreach (var e in _schedule.TakeDue(DateTime.Now))
            {
                if (e.Tag is not Ticker t || !ReferenceEquals(t.Entry, e)) continue;
                try { t.Raise(); }
                catch (Exception ex) { Log.Warn("Ticker tick: " + ex.Message); }
            }
        }
        finally { Rearm(); }
    }

    void Rearm()
    {
        var next = _schedule.NextWake();
        if (next is not { } at) { _wake.Stop(); return; }
        var delay = at - DateTime.Now + Slack;
        if (delay < TimeSpan.FromMilliseconds(1)) delay = TimeSpan.FromMilliseconds(1);
        _wake.Stop();
        _wake.Interval = delay;
        _wake.Start();
    }
}
