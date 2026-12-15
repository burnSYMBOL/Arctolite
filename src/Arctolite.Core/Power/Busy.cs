namespace Arctolite.Core.Power;

/// <summary>
/// 3.19: "something is going on that must not be slowed down" — a download, an AI request, a mail sync, a recording, an
/// alarm ringing, audio playing. Whole-app efficiency mode (EcoQoS for the whole process while nobody looks at
/// Arctolite) never starts while anything is registered here, and entering wakes it at once.
/// <code>
/// using (Busy.Enter("AI request")) { … }            // a scope
/// Busy.Set(this, "music playing", player.IsPlaying);  // an on/off state owned by an object (idempotent)
/// </code>
/// Thread-safe. <see cref="Entered"/> is raised synchronously on the thread that entered (after the registry was
/// updated), so a listener can leave efficiency mode before the work begins. Forgetting to leave keeps efficiency mode
/// off (the safe direction), never the other way.
/// </summary>
public static class Busy
{
    public static BusyRegistry Default { get; } = new();

    public static IDisposable Enter(string reason) => Default.Enter(reason);
    public static void Set(object owner, string reason, bool busy) => Default.Set(owner, reason, busy);
    public static bool Any => Default.Any;
    public static int Count => Default.Count;
    public static IReadOnlyList<string> Reasons => Default.Reasons;

    /// <summary>Something started (its reason), on the thread that started it.</summary>
    public static event Action<string>? Entered { add => Default.Entered += value; remove => Default.Entered -= value; }
    /// <summary>The last thing ended (nothing is busy any more), on the thread that ended it.</summary>
    public static event Action? Idle { add => Default.Idle += value; remove => Default.Idle -= value; }
}

/// <summary>The registry behind <see cref="Busy"/> (an instance, so tests get their own).</summary>
public sealed class BusyRegistry
{
    readonly object _gate = new();
    readonly Dictionary<long, string> _scopes = new();
    readonly Dictionary<object, string> _holds = new(ReferenceEqualityComparer.Instance);
    long _next;

    public event Action<string>? Entered;
    public event Action? Idle;

    public int Count { get { lock (_gate) return _scopes.Count + _holds.Count; } }
    public bool Any => Count > 0;

    public IReadOnlyList<string> Reasons
    {
        get { lock (_gate) return _scopes.Values.Concat(_holds.Values).ToList(); }
    }

    public IDisposable Enter(string reason)
    {
        long id;
        lock (_gate) { id = ++_next; _scopes[id] = reason; }
        RaiseEntered(reason);
        return new Scope(this, id);
    }

    /// <summary>Turns <paramref name="owner"/>'s busy state on or off (repeating the same state does nothing).</summary>
    public void Set(object owner, string reason, bool busy)
    {
        ArgumentNullException.ThrowIfNull(owner);
        bool entered = false, idle = false;
        lock (_gate)
        {
            if (busy)
            {
                entered = !_holds.ContainsKey(owner);
                _holds[owner] = reason;
            }
            else if (_holds.Remove(owner)) idle = _scopes.Count + _holds.Count == 0;
        }
        if (entered) RaiseEntered(reason);
        if (idle) RaiseIdle();
    }

    void Leave(long id)
    {
        bool idle;
        lock (_gate) idle = _scopes.Remove(id) && _scopes.Count + _holds.Count == 0;
        if (idle) RaiseIdle();
    }

    void RaiseEntered(string reason) { try { Entered?.Invoke(reason); } catch { } }
    void RaiseIdle() { try { Idle?.Invoke(); } catch { } }

    sealed class Scope(BusyRegistry owner, long id) : IDisposable
    {
        int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) owner.Leave(id); }
    }
}
