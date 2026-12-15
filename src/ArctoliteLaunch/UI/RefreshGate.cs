using System.Windows;
using Arctolite.Core.Power;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A window's periodic network refresh with the 3.18 rules (<see cref="RefreshPolicy"/>): on AC and an unmetered
/// connection the timer fetches every interval exactly as in 3.17. On battery the shared <see cref="Ticker"/> runs ×2
/// slower (×4 on saver), a metered connection waits ×4 as long between fetches, and a window nobody can see doesn't
/// fetch on its timer at all: it catches up when it's activated or seen again and its data is stale. Essential fetches
/// (alerts) ignore all of that.
/// </summary>
public sealed class RefreshGate
{
    readonly Window _window;
    readonly RefreshKind _kind;
    readonly Func<TimeSpan?> _interval;
    readonly Func<DateTimeOffset> _lastFetched;
    readonly Action _fetch;
    readonly Ticker _ticker;
    Seen.Presence? _presence;

    /// <param name="interval">The base interval (null or ≤ 0: off).</param>
    /// <param name="lastFetched">When data was last fetched (UTC).</param>
    /// <param name="fetch">Starts a quiet (not user-asked) refresh.</param>
    public RefreshGate(Window window, RefreshKind kind, Func<TimeSpan?> interval, Func<DateTimeOffset> lastFetched, Action fetch)
    {
        _window = window;
        _kind = kind;
        _interval = interval;
        _lastFetched = lastFetched;
        _fetch = fetch;
        _ticker = new Ticker(kind == RefreshKind.Essential ? TickKind.Critical : TickKind.Refresh, window.Dispatcher);
        _ticker.Tick += (_, _) => OnTick();
        window.Activated += (_, _) => CatchUp();
        window.Closed += (_, _) => _ticker.Stop();
        try
        {
            _presence = Seen.Presence.For(window);
            _presence.Changed += (_, _) => { if (_presence.IsSeen) CatchUp(); };
        }
        catch (Exception ex) { Log.Info("Refresh gate presence: " + ex.Message); }
    }

    /// <summary>(Re)starts the timer with the current interval (call after the interval setting changes).</summary>
    public void Restart()
    {
        _ticker.Stop();
        if (_interval() is not { } i || i <= TimeSpan.Zero) return;
        _ticker.Interval = i;
        _ticker.Start();
    }

    public void Stop() => _ticker.Stop();

    /// <summary>Somebody can see the window (shown, not minimised, not covered or on another desktop).</summary>
    public bool Visible
    {
        get
        {
            if (!_window.IsVisible || _window.WindowState == WindowState.Minimized) return false;
            try { return _presence?.IsSeen ?? true; } catch { return true; }
        }
    }

    void OnTick()
    {
        if (_interval() is not { } i || i <= TimeSpan.Zero) return;
        var facts = PowerWatch.Facts;
        if (!RefreshPolicy.TimerMayFetch(_kind, facts, Visible)) return;
        // Constrained: skip a round when the last fetch (an on-open catch-up, say) is recent for the stretched interval.
        if (!facts.Unconstrained && !facts.Compatibility && !RefreshPolicy.Due(_lastFetched(), i, facts, DateTimeOffset.UtcNow, _kind)) return;
        try { _fetch(); } catch (Exception ex) { Log.Warn("Refresh: " + ex.Message); }
    }

    /// <summary>Activated or seen again: fetch now when the data is stale (the 3.17 "refresh on activate" rule, stretched on saver/metered).</summary>
    public void CatchUp()
    {
        if (_interval() is not { } i || i <= TimeSpan.Zero) return;
        if (!RefreshPolicy.StaleOnOpen(_lastFetched(), i, PowerWatch.Facts, DateTimeOffset.UtcNow, _kind)) return;
        try { _fetch(); } catch (Exception ex) { Log.Warn("Refresh: " + ex.Message); }
    }
}
