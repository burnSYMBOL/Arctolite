using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Visibility;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>
/// 3.18: knows whether processes with given names run, without calling Process.GetProcessesByName (a snapshot of every
/// process on the PC) every few seconds.
/// <list type="bullet">
/// <item>Exits: each known process's handle is waited on by the thread pool (Process.Exited with EnableRaisingEvents,
/// i.e. RegisterWaitForSingleObject), so an exit is known at once.</item>
/// <item>Starts: a top-level window being shown (the shared <see cref="WinEventHub"/>, no extra hook) from a process
/// not seen before is checked by name (one OpenProcess + QueryFullProcessImageName).</item>
/// <item>Safety: one full rescan at start; then, only while <see cref="IdleRescan"/> is on and nothing runs (a start
/// in the background shows no window), every <c>idleCadence</c> as before; while something runs and its exit is
/// signalled, every 10 minutes (<see cref="ProcessWatchLogic.RescanInterval"/>).</item>
/// </list>
/// All work runs on worker threads; <see cref="Changed"/> is raised there when the set of processes changed.
/// No WMI (__InstanceCreationEvent would poll inside WMI).
/// </summary>
internal sealed class ProcessWatch : IDisposable
{
    readonly string[] _names;
    readonly TimeSpan _idleCadence;
    readonly object _gate = new();
    readonly Dictionary<int, Process> _procs = new();
    readonly HashSet<int> _otherPids = new();
    readonly Timer _rescan;
    readonly WinEventHub.Handler _onEvent;
    bool _exitSignalled = true, _idleRescan, _disposed;

    /// <summary>Raised (on a worker thread) when a watched process started or ended.</summary>
    public event Action? Changed;

    /// <summary>The first scan finished (before that, <see cref="Running"/> is only a guess: false).</summary>
    public bool Known { get; private set; }

    public bool Running { get { lock (_gate) return _procs.Count > 0; } }

    public IReadOnlyCollection<int> Pids { get { lock (_gate) return _procs.Keys.ToArray(); } }

    public ProcessWatch(IEnumerable<string> names, TimeSpan idleCadence)
    {
        _names = names.ToArray();
        _idleCadence = idleCadence;
        _rescan = new Timer(_ => SafeRescan()); // (a timer callback must never throw: it would end the process)
        _onEvent = OnWinEvent;
        try { WinEventHub.EnsureInstalled(); WinEventHub.Event += _onEvent; }
        catch (Exception ex) { Log.Warn("Process watch: " + ex.Message); }
        ThreadPool.QueueUserWorkItem(_ => SafeRescan());
    }

    /// <summary>Rescan regularly while nothing runs (somebody shows "not running" and wants to notice a start soon).</summary>
    public bool IdleRescan
    {
        get => _idleRescan;
        set { if (_idleRescan == value) return; _idleRescan = value; ScheduleRescan(); }
    }

    void SafeRescan()
    {
        try { Rescan(); } catch (Exception ex) { Log.Warn("Process watch rescan: " + ex.Message); }
    }

    /// <summary>A full GetProcessesByName pass (worker thread). Also usable on demand ("check now").</summary>
    public void Rescan()
    {
        if (_disposed) return;
        var found = new Dictionary<int, Process>();
        foreach (var name in _names)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                    if (!found.TryAdd(p.Id, p)) p.Dispose();
            }
            catch (Exception) { }
        }
        bool changed;
        lock (_gate)
        {
            if (_disposed) { foreach (var p in found.Values) p.Dispose(); return; }
            changed = !Known;
            foreach (var pid in _procs.Keys.Where(k => !found.ContainsKey(k)).ToList())
            {
                Untrack(pid);
                changed = true;
            }
            foreach (var (pid, p) in found)
            {
                if (_procs.ContainsKey(pid)) { p.Dispose(); continue; }
                Track(p);
                changed = true;
            }
            Known = true;
            _otherPids.Clear(); // pids get reused: look at new windows' processes again
        }
        ScheduleRescan();
        if (changed) Raise();
    }

    void Track(Process p)
    {
        try
        {
            p.EnableRaisingEvents = true;
            p.Exited += OnExited;
        }
        catch (Exception)
        {
            _exitSignalled = false; // (access denied): the rescan keeps its old cadence instead
        }
        _procs[p.Id] = p;
    }

    void Untrack(int pid)
    {
        if (!_procs.Remove(pid, out var p)) return;
        try { p.Exited -= OnExited; } catch { }
        p.Dispose();
    }

    void OnExited(object? sender, EventArgs e)
    {
        if (sender is not Process p) return;
        bool changed;
        lock (_gate)
        {
            int pid;
            try { pid = p.Id; } catch { pid = _procs.FirstOrDefault(kv => ReferenceEquals(kv.Value, p)).Key; }
            changed = _procs.ContainsKey(pid);
            Untrack(pid);
        }
        ScheduleRescan();
        if (changed) Raise();
    }

    void ScheduleRescan()
    {
        try
        {
            if (_disposed) return;
            bool running = Running;
            if (!running && !_idleRescan) { _rescan.Change(Timeout.Infinite, Timeout.Infinite); return; }
            var next = ProcessWatchLogic.RescanInterval(running, _exitSignalled, _idleCadence);
            _rescan.Change(next, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException) { }
    }

    // UI thread, from the shared hook: only note the process, check it on a worker thread.
    void OnWinEvent(uint ev, IntPtr hwnd, int idObject, int idChild)
    {
        if (ev != WinEventIds.EVENT_OBJECT_SHOW || idObject != 0 || idChild != 0 || _disposed) return;
        if (!WinEventHub.IsTopLevel(hwnd)) return;
        int pid = WinEventHub.ProcessOf(hwnd);
        if (pid == 0 || pid == Environment.ProcessId) return;
        lock (_gate)
        {
            if (_procs.ContainsKey(pid) || _otherPids.Contains(pid)) return;
            if (_otherPids.Count > 2048) _otherPids.Clear();
            _otherPids.Add(pid); // (also marks "being checked")
        }
        ThreadPool.QueueUserWorkItem(_ => CheckPid(pid));
    }

    void CheckPid(int pid)
    {
        try
        {
            if (!ProcessWatchLogic.Matches(ImagePath(pid), _names)) return;
            var p = Process.GetProcessById(pid);
            lock (_gate)
            {
                if (_disposed || _procs.ContainsKey(pid)) { p.Dispose(); return; }
                _otherPids.Remove(pid);
                Track(p);
            }
            ScheduleRescan();
            Raise();
        }
        catch (Exception) { /* gone already */ }
    }

    void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Warn("Process watch listener: " + ex.Message); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var pid in _procs.Keys.ToList()) Untrack(pid);
        }
        try { WinEventHub.Event -= _onEvent; } catch { }
        _rescan.Dispose();
    }

    static string? ImagePath(int pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
