namespace Arctolite.Core.Visibility;

/// <summary>
/// Collects a burst of events (a window opening fires dozens: create, show, name change, foreground …) into one batch.
/// A batch is due <c>quietMs</c> after the last item, but never later than <c>maxDelayMs</c> after the first one, so a
/// steady stream (a title that ticks every 100 ms) still gets handled regularly. Each item appears once per batch, in
/// the order it first arrived. Pure logic (times are passed in) so it's unit-testable; thread-safe.
/// </summary>
public sealed class BurstCoalescer<T> where T : notnull
{
    readonly object _gate = new();
    readonly List<T> _items = new();
    readonly HashSet<T> _set = new();
    readonly long _quiet, _maxDelay;
    long _firstAt, _lastAt;

    public BurstCoalescer(int quietMs, int maxDelayMs)
    {
        _quiet = Math.Max(0, quietMs);
        _maxDelay = Math.Max(_quiet, maxDelayMs);
    }

    public int Pending { get { lock (_gate) return _items.Count; } }

    /// <summary>Adds an item at time <paramref name="now"/> (ms). Returns when the batch is now due.</summary>
    public long Add(T item, long now)
    {
        lock (_gate)
        {
            if (_items.Count == 0) _firstAt = now;
            _lastAt = now;
            if (_set.Add(item)) _items.Add(item);
            return DueLocked();
        }
    }

    /// <summary>When the pending batch is due (ms), or null when nothing is pending.</summary>
    public long? DueAt { get { lock (_gate) return _items.Count == 0 ? null : DueLocked(); } }

    long DueLocked() => Math.Min(_lastAt + _quiet, _firstAt + _maxDelay);

    public bool IsDue(long now) { lock (_gate) return _items.Count > 0 && now >= DueLocked(); }

    /// <summary>Takes the batch if it's due (empty otherwise).</summary>
    public List<T> TakeIfDue(long now)
    {
        lock (_gate)
        {
            if (_items.Count == 0 || now < DueLocked()) return new List<T>();
            return TakeLocked();
        }
    }

    /// <summary>Takes whatever is pending, due or not.</summary>
    public List<T> TakeAll() { lock (_gate) return TakeLocked(); }

    List<T> TakeLocked()
    {
        var batch = new List<T>(_items);
        _items.Clear();
        _set.Clear();
        return batch;
    }
}
