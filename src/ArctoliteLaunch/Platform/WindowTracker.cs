using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Visibility;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>
/// 3.18: the open-windows list (task strip, dock running dots, app-switch swipe) kept up to date from window events
/// instead of a full EnumWindows scan every 2 s.
///
/// <code>
/// using var need = WindowTracker.Need();       // while something shows the list (the launcher is on screen)
/// WindowTracker.Resync();                      // then one full scan (or ResyncAsync) to start from Windows' truth
/// WindowTracker.Changed += …;                  // raised on the UI thread after the list changed
/// var list = WindowTracker.Current;            // the cached list (Z-order, as WindowService.Enumerate)
/// </code>
///
/// Events (from <see cref="WinEventHub"/>: create/destroy/show/hide/name/foreground/minimise/cloak, top-level windows
/// only) are noted on the UI thread in a few instructions, coalesced (<see cref="BurstCoalescer{T}"/>: a window
/// opening fires dozens), then only the windows involved are looked at again on a worker thread
/// (<see cref="WindowService.Describe"/>; exe paths and AppUserModelIDs of listed windows are remembered). A full EnumWindows resync runs
/// when a user asks (<see cref="Resync"/> after <see cref="Need"/>, the switcher opening), and every 60 s as a
/// safety net, only while somebody needs the list. Without window events (hooks failed) or with Settings › Advanced ›
/// Compatibility rendering on, it falls back to the 3.17 behaviour: a full scan every 2 s while needed.
/// </summary>
internal static class WindowTracker
{
    /// <summary>Raised on the UI thread after the list changed.</summary>
    public static event Action? Changed;

    /// <summary>The cached list, most recently used first (always-on-top windows first, as EnumWindows gives them).</summary>
    public static IReadOnlyList<WindowInfo> Current => Model.Snapshot();

    /// <summary>The list is being kept up to date right now (someone needs it and the events work).</summary>
    public static bool Live { get { lock (Gate) return _users > 0 && _synced; } }

    static readonly WindowListModel<WindowInfo> Model = new();
    static readonly BurstCoalescer<IntPtr> Pending = new(QuietMs, MaxDelayMs);
    static readonly WindowService.DescribeCache Cache = new();
    static readonly object Gate = new();
    static readonly object WorkGate = new(); // one flush or resync at a time
    const int QuietMs = 120, MaxDelayMs = 450;
    static readonly TimeSpan SafetyResync = TimeSpan.FromSeconds(60), FallbackPoll = TimeSpan.FromSeconds(2);

    static int _users;
    static bool _synced, _hooked, _flushQueued;
    static IDisposable? _lifecycle;
    static Timer? _flushTimer, _safetyTimer;
    static Dispatcher? _ui;

    /// <summary>Keeps the list live while the token lives (reference-counted; call on the UI thread).</summary>
    public static IDisposable Need()
    {
        _ui ??= Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        bool first;
        lock (Gate) first = ++_users == 1;
        if (first) Start();
        return new Token(Release);
    }

    static void Release()
    {
        bool last;
        lock (Gate) last = --_users == 0;
        if (last) Stop();
    }

    static bool EventsUsable => WinEventHub.Installed && !UI.Seen.Presence.Compatibility;

    static void Start()
    {
        try
        {
            WinEventHub.EnsureInstalled();
            if (EventsUsable)
            {
                if (!_hooked) { WinEventHub.Event += OnEvent; _hooked = true; }
                _lifecycle ??= WinEventHub.RequireWindowLifecycle();
            }
            _safetyTimer ??= new Timer(_ => { try { SafetyTick(); } catch (Exception ex) { Log.Warn("Window list safety: " + ex.Message); } }); // (a timer callback must never throw: it would end the process)
            var every = EventsUsable ? SafetyResync : FallbackPoll;
            _safetyTimer.Change(every, every);
            // (No resync here: the caller does one, synchronously when stale entries mustn't flash up.)
        }
        catch (Exception ex) { Log.Warn("Window list: " + ex.Message); }
    }

    static void Stop()
    {
        try
        {
            if (_hooked) { WinEventHub.Event -= OnEvent; _hooked = false; }
            _lifecycle?.Dispose();
            _lifecycle = null;
            _safetyTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            Pending.TakeAll();
            lock (Gate) _synced = false; // events stop: the cache goes stale until the next Need()
        }
        catch (Exception ex) { Log.Warn("Window list stop: " + ex.Message); }
    }

    static void SafetyTick()
    {
        lock (Gate) if (_users == 0) return;
        Resync("safety");
    }

    /// <summary>A full EnumWindows on a worker thread (the switcher opening, a safety check). Returns the fresh list.</summary>
    public static Task<List<WindowInfo>> ResyncAsync() => Task.Run(() => Resync("full"));

    /// <summary>A full EnumWindows on the calling thread; updates the cache when it's being kept.</summary>
    public static List<WindowInfo> Resync(string why = "full")
    {
        lock (WorkGate)
        {
            List<(WindowInfo Info, bool Topmost)> fresh;
            // Whatever was queued so far is covered by this scan (events arriving during it stay queued).
            Pending.TakeAll();
            try
            {
                // A full scan reads everything afresh, as WindowService.Enumerate does.
                Cache.Aumid.Clear();
                Cache.Exe.Clear();
                fresh = WindowService.EnumerateWithBand(Cache);
            }
            catch (Exception ex) { Log.Warn("Window list resync: " + ex.Message); return Model.Snapshot(); }
            bool keep;
            lock (Gate) { keep = _users > 0; if (keep) _synced = true; }
            // Not needed by anyone: still refresh the cache (cheap), but nobody listens.
            if (Model.Reset(fresh.Select(x => ((long)x.Info.Handle, x.Info, x.Topmost))))
            {
                if (why == "safety" && EventsUsable) Log.Info("Window list: safety resync corrected the cached list");
                RaiseChanged();
            }
            return fresh.Select(x => x.Info).ToList();
        }
    }

    /// <summary>
    /// Snapshot for on-demand users (app-switch swipe, snap assist): the live cache when it's kept, else a fresh scan.
    /// </summary>
    public static List<WindowInfo> CurrentOrScan() => Live ? Model.Snapshot() : WindowService.Enumerate();

    // ───────── events (UI thread: note and defer) ─────────

    static void OnEvent(uint ev, IntPtr hwnd, int idObject, int idChild)
    {
        if (hwnd == IntPtr.Zero || WinEventIds.Classify(ev, idObject, idChild) is not { } change) return;
        // Destroyed windows can't be asked whether they're top-level; the model just drops them if listed.
        if (change != WinChange.Destroyed && !WinEventHub.IsTopLevel(hwnd)) return;
        var action = Model.Note(change, (long)hwnd);
        if (action is WindowListAction.Changed or WindowListAction.ChangedAndEvaluate) RaiseChanged();
        if (action is WindowListAction.Evaluate or WindowListAction.ChangedAndEvaluate) Queue(hwnd);
    }

    static void Queue(IntPtr hwnd)
    {
        long due = Pending.Add(hwnd, Environment.TickCount64);
        _flushTimer ??= new Timer(_ => { try { Flush(); } catch (Exception ex) { Log.Warn("Window list flush: " + ex.Message); } });
        long wait = Math.Max(0, due - Environment.TickCount64);
        _flushTimer.Change(wait, Timeout.Infinite);
    }

    /// <summary>Looks again at the windows events were about (worker thread).</summary>
    static void Flush()
    {
        var now = Environment.TickCount64;
        if (!Pending.IsDue(now))
        {
            if (Pending.DueAt is { } due) _flushTimer?.Change(Math.Max(1, due - now), Timeout.Infinite);
            return;
        }
        var batch = Pending.TakeIfDue(now);
        if (batch.Count == 0) return;
        bool changed = false;
        lock (WorkGate)
        {
            // Keep exe paths only for processes that still have a listed window (a pid can't be reused while its
            // process lives), and AppUserModelIDs only for listed windows.
            var listed = Model.Snapshot();
            var livePids = listed.Select(w => w.ProcessId).ToHashSet();
            var liveHandles = listed.Select(w => w.Handle).ToHashSet();
            foreach (var pid in Cache.Exe.Keys.Where(k => !livePids.Contains(k)).ToList()) Cache.Exe.Remove(pid);
            foreach (var h in Cache.Aumid.Keys.Where(k => !liveHandles.Contains(k)).ToList()) Cache.Aumid.Remove(h);
            foreach (var h in batch)
            {
                try
                {
                    // A window that had no AppUserModelID yet may have been given one since.
                    if (Cache.Aumid.TryGetValue(h, out var a) && a is null) Cache.Aumid.Remove(h);
                    var d = WindowService.Describe(h, Cache);
                    changed |= Model.Set((long)h, d?.Info, d?.Topmost ?? false);
                }
                catch (Exception ex) { Log.Warn("Window list update: " + ex.Message); }
            }
        }
        if (changed) RaiseChanged();
        // More arrived meanwhile: they have their own timer set by Queue.
    }

    static void RaiseChanged()
    {
        var d = _ui;
        if (d is null || d.HasShutdownStarted) return;
        lock (Gate)
        {
            if (_flushQueued) return; // one UI update per burst
            _flushQueued = true;
        }
        d.BeginInvoke(() =>
        {
            lock (Gate) _flushQueued = false;
            try { Changed?.Invoke(); } catch (Exception ex) { Log.Warn("Window list listener: " + ex.Message); }
        }, DispatcherPriority.Background);
    }

    sealed class Token : IDisposable
    {
        Action? _release;
        public Token(Action release) => _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
