namespace Arctolite.Core.Visibility;

/// <summary>What a WinEvent says happened to a top-level window (3.18: the window list follows these instead of polling).</summary>
public enum WinChange { Created, Destroyed, Shown, Hidden, Foreground, NameChanged, MinimizeStart, MinimizeEnd, Cloaked, Uncloaked }

/// <summary>Maps raw SetWinEventHook event ids to <see cref="WinChange"/> (plain numbers, so it's testable).</summary>
public static class WinEventIds
{
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    public const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    public const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_NAMECHANGE = 0x800C;
    public const uint EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;
    public const int OBJID_WINDOW = 0, CHILDID_SELF = 0;

    /// <summary>
    /// The change a WinEvent means for the window list, or null when it isn't about a whole window (a caret, a menu
    /// item, a child object's name …) or isn't one the list cares about. Whether the window is top-level is checked
    /// by the caller (it needs Windows).
    /// </summary>
    public static WinChange? Classify(uint ev, int idObject, int idChild)
    {
        if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return null;
        return ev switch
        {
            EVENT_OBJECT_CREATE => WinChange.Created,
            EVENT_OBJECT_DESTROY => WinChange.Destroyed,
            EVENT_OBJECT_SHOW => WinChange.Shown,
            EVENT_OBJECT_HIDE => WinChange.Hidden,
            EVENT_SYSTEM_FOREGROUND => WinChange.Foreground,
            EVENT_OBJECT_NAMECHANGE => WinChange.NameChanged,
            EVENT_SYSTEM_MINIMIZESTART => WinChange.MinimizeStart,
            EVENT_SYSTEM_MINIMIZEEND => WinChange.MinimizeEnd,
            EVENT_OBJECT_CLOAKED => WinChange.Cloaked,
            EVENT_OBJECT_UNCLOAKED => WinChange.Uncloaked,
            _ => null,
        };
    }
}

/// <summary>What the model needs after an event.</summary>
public enum WindowListAction
{
    /// <summary>Nothing changed.</summary>
    None,
    /// <summary>The list changed already (a window went away or moved to the front).</summary>
    Changed,
    /// <summary>The window has to be looked at again (is it listed? its title?) — coalesce, then <see cref="WindowListModel{T}.Set"/>.</summary>
    Evaluate,
    /// <summary>Both: the order changed now, and the window should be looked at again.</summary>
    ChangedAndEvaluate,
}

/// <summary>
/// The open-windows list kept up to date from window events instead of a full EnumWindows every few seconds (3.18).
/// Order is what EnumWindows gives: always-on-top windows first, then the rest, most recently activated first.
/// A full <see cref="Reset"/> (EnumWindows) puts it back in Windows' exact order; between resyncs, activation moves a
/// window to the front of its band, and a newly listed window goes to the front too (Windows shows new windows on top).
/// Thread-safe; <see cref="Version"/> changes whenever the visible result does.
/// </summary>
public sealed class WindowListModel<T> where T : class
{
    sealed class Entry
    {
        public long Handle;
        public T Info = null!;
        public bool Topmost;
    }

    readonly object _gate = new();
    readonly List<Entry> _order = new();
    readonly Dictionary<long, Entry> _byHandle = new();
    readonly IEqualityComparer<T> _eq;

    public WindowListModel(IEqualityComparer<T>? comparer = null) => _eq = comparer ?? EqualityComparer<T>.Default;

    /// <summary>Bumped whenever the list (members, order or any entry) changed.</summary>
    public long Version { get; private set; }

    public int Count { get { lock (_gate) return _order.Count; } }

    public bool Contains(long handle) { lock (_gate) return _byHandle.ContainsKey(handle); }

    public T? Get(long handle) { lock (_gate) return _byHandle.TryGetValue(handle, out var e) ? e.Info : null; }

    /// <summary>The list in order (a copy).</summary>
    public List<T> Snapshot() { lock (_gate) return _order.Select(e => e.Info).ToList(); }

    /// <summary>The handles in order (a copy).</summary>
    public List<long> Handles() { lock (_gate) return _order.Select(e => e.Handle).ToList(); }

    /// <summary>Replaces everything with a fresh enumeration (Windows' z-order). Returns true when anything differed.</summary>
    public bool Reset(IEnumerable<(long Handle, T Info, bool Topmost)> zOrder)
    {
        lock (_gate)
        {
            var fresh = new List<Entry>();
            var seen = new HashSet<long>();
            foreach (var (h, info, top) in zOrder)
                if (seen.Add(h)) fresh.Add(new Entry { Handle = h, Info = info, Topmost = top });
            bool same = fresh.Count == _order.Count;
            for (int i = 0; same && i < fresh.Count; i++)
                same = fresh[i].Handle == _order[i].Handle && fresh[i].Topmost == _order[i].Topmost && _eq.Equals(fresh[i].Info, _order[i].Info);
            if (same) return false;
            _order.Clear();
            _byHandle.Clear();
            foreach (var e in fresh) { _order.Add(e); _byHandle[e.Handle] = e; }
            Version++;
            return true;
        }
    }

    /// <summary>
    /// The result of looking at one window again: <paramref name="info"/> null means it isn't listed (hidden, cloaked,
    /// untitled, gone …). A newly listed window goes to the front of its band. Returns true when the list changed.
    /// </summary>
    public bool Set(long handle, T? info, bool topmost = false)
    {
        lock (_gate)
        {
            if (info is null) return RemoveLocked(handle);
            if (_byHandle.TryGetValue(handle, out var e))
            {
                bool changed = false;
                if (e.Topmost != topmost)
                {
                    _order.Remove(e);
                    e.Topmost = topmost;
                    _order.Insert(FrontOfBand(topmost), e);
                    changed = true;
                }
                if (!_eq.Equals(e.Info, info)) { e.Info = info; changed = true; }
                if (changed) Version++;
                return changed;
            }
            var n = new Entry { Handle = handle, Info = info, Topmost = topmost };
            _order.Insert(FrontOfBand(topmost), n);
            _byHandle[handle] = n;
            Version++;
            return true;
        }
    }

    /// <summary>Moves a listed window to the front of its band (it was activated). True when the order changed.</summary>
    public bool Touch(long handle)
    {
        lock (_gate)
        {
            if (!_byHandle.TryGetValue(handle, out var e)) return false;
            int at = _order.IndexOf(e), front = FrontOfBand(e.Topmost);
            if (at == front) return false;
            _order.RemoveAt(at);
            _order.Insert(FrontOfBand(e.Topmost), e);
            Version++;
            return true;
        }
    }

    public bool Remove(long handle) { lock (_gate) return RemoveLocked(handle); }

    bool RemoveLocked(long handle)
    {
        if (!_byHandle.Remove(handle, out var e)) return false;
        _order.Remove(e);
        Version++;
        return true;
    }

    /// <summary>Index of the first window of that band (topmost windows come first, as in EnumWindows).</summary>
    int FrontOfBand(bool topmost)
    {
        if (topmost) return 0;
        int i = 0;
        while (i < _order.Count && _order[i].Topmost) i++;
        return i;
    }

    /// <summary>
    /// Applies what an event says it can without asking Windows (a destroyed window goes, an activated one moves to the
    /// front) and says whether the window must be looked at again.
    /// </summary>
    public WindowListAction Note(WinChange change, long handle)
    {
        switch (change)
        {
            case WinChange.Destroyed:
                return Remove(handle) ? WindowListAction.Changed : WindowListAction.None;
            case WinChange.Foreground:
                // Listed: to the front (and re-read: it may have changed while it was in the background without us
                // being told, e.g. an owner change). Not listed: it may have just become listable.
                return Touch(handle) ? WindowListAction.ChangedAndEvaluate : WindowListAction.Evaluate;
            default:
                return WindowListAction.Evaluate;
        }
    }
}
