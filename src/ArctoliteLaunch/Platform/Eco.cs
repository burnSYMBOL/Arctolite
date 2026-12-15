using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Arctolite.Core.Power;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>
/// EcoQoS for background work (3.18). On Windows 11 EcoQoS lets the scheduler run a thread at a lower, more efficient
/// CPU frequency (and on hybrid CPUs on the E-cores); together with below-normal priority, work nobody waits for costs
/// less battery and never competes with the UI.
///
/// <code>
/// using (Eco.Background(EcoWork.Index)) { …synchronous work… }      // this thread only; restored on Dispose
/// await Eco.Run(() => Parse(bytes), EcoWork.Refresh);                 // dedicated low-priority threads
/// Eco.SetProcessIdle(process, idle: true);                            // a child process (llama-server) between requests
/// Eco.LowIo(fileStream, EcoWork.DiskWrite);                           // a download's file writes at low I/O priority
/// </code>
///
/// Never throttled: the main UI thread, threads that called <see cref="MarkCritical"/> (audio, input, speech), and
/// everything under Settings › Advanced › Compatibility rendering (<see cref="EcoPolicy"/>). Shared .NET thread-pool
/// threads are only throttled inside a scope and always restored afterwards. Every call fails silently (older Windows
/// just runs at normal QoS).
/// </summary>
public static class Eco
{
    static readonly Stopwatch SinceStart = Stopwatch.StartNew();
    static int _warned;

    /// <summary>Connects Core's <see cref="BackgroundQos"/> hooks (call once at start-up; cheap).</summary>
    public static void Install()
    {
        BackgroundQos.EnterHook = w => Background(w);
        BackgroundQos.ProcessIdleHook = (p, idle) => SetProcessIdle(p, idle);
    }

    // ───────── threads ─────────

    [ThreadStatic] static bool _critical;
    /// <summary>This thread's open scope count (a box, so a scope disposed on another thread can still close it).</summary>
    [ThreadStatic] static Depth? _depth;
    sealed class Depth { public int Count; }

    /// <summary>
    /// This thread must never run under EcoQoS (audio, alarms, input, speech while listening). 3.19: also opts the
    /// thread out of process-wide EcoQoS explicitly (ThreadPowerThrottling with the execution-speed bit controlled and
    /// off: thread settings override the process's), so whole-app efficiency mode (<see cref="Efficiency"/>) can't
    /// slow it. <paramref name="priority"/>: raise the thread too (a low-level hook's thread: Windows drops hooks that
    /// don't answer within LowLevelHooksTimeout, and a below-normal process class would otherwise drag it down).
    /// </summary>
    public static void MarkCritical(ThreadPriority? priority = null)
    {
        _critical = true;
        try
        {
            var s = new Win.POWER_THROTTLING_STATE { Version = Win.POWER_THROTTLING_CURRENT_VERSION, ControlMask = Win.POWER_THROTTLING_EXECUTION_SPEED, StateMask = 0 };
            Win.SetThreadInformation(Win.GetCurrentThread(), Win.ThreadPowerThrottling, ref s, (uint)Marshal.SizeOf<Win.POWER_THROTTLING_STATE>());
        }
        catch { /* older Windows */ }
        if (priority is { } p) { try { Thread.CurrentThread.Priority = p; } catch { } }
    }

    /// <summary>True when <paramref name="work"/> would be throttled right now (policy only).</summary>
    public static bool Throttles(EcoWork work)
    {
        try { return EcoPolicy.Throttle(work, PowerWatch.Facts, SinceStart.Elapsed); }
        catch { return false; }
    }

    static bool Protected()
    {
        if (_critical || _depth is { Count: > 0 }) return true;
        try { return Application.Current?.Dispatcher.Thread == Thread.CurrentThread; }
        catch { return true; }
    }

    /// <summary>
    /// Runs the current thread below normal priority and under EcoQoS until disposed. Synchronous work only: don't
    /// await inside (the continuation would run elsewhere). Nested scopes and protected threads get a no-op.
    /// </summary>
    public static IDisposable Background(EcoWork work = EcoWork.Background, ThreadPriority priority = ThreadPriority.BelowNormal)
    {
        if (Protected() || !Throttles(work)) return Nothing.Instance;
        var t = Thread.CurrentThread;
        ThreadPriority old;
        try { old = t.Priority; } catch { return Nothing.Instance; }
        uint id = Win.GetCurrentThreadId();
        try { if (priority < old) t.Priority = priority; } catch { }
        SetCurrentThreadEco(true);
        var depth = _depth ??= new Depth();
        Interlocked.Increment(ref depth.Count);
        return new Scope(t, id, old, depth);
    }

    sealed class Scope(Thread thread, uint nativeId, ThreadPriority old, Depth depth) : IDisposable
    {
        int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1) return;
            bool same = Thread.CurrentThread == thread;
            Interlocked.Decrement(ref depth.Count);
            try { thread.Priority = old; } catch { }
            if (same) SetCurrentThreadEco(false);
            else
            {
                // Disposed on another thread (an await slipped in): undo through a handle to the original thread.
                var h = Win.OpenThread(Win.THREAD_SET_INFORMATION | Win.THREAD_QUERY_LIMITED_INFORMATION, false, nativeId);
                if (h != IntPtr.Zero) { try { SetThreadEco(h, false); } finally { Win.CloseHandle(h); } }
                if (Interlocked.Exchange(ref _warned, 1) == 0) Log.Note("Eco: a background scope ended on another thread (awaited inside); restored by handle");
            }
        }
    }

    sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }

    /// <summary>On: EcoQoS (execution speed throttled). Off: back to the system's default (not forced either way).</summary>
    static void SetCurrentThreadEco(bool on) => SetThreadEco(Win.GetCurrentThread(), on);

    static void SetThreadEco(IntPtr thread, bool on)
    {
        try
        {
            var s = new Win.POWER_THROTTLING_STATE
            {
                Version = Win.POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = on ? Win.POWER_THROTTLING_EXECUTION_SPEED : 0,
                StateMask = on ? Win.POWER_THROTTLING_EXECUTION_SPEED : 0,
            };
            Win.SetThreadInformation(thread, Win.ThreadPowerThrottling, ref s, (uint)Marshal.SizeOf<Win.POWER_THROTTLING_STATE>());
        }
        catch { /* Windows 10 before 1709, or not Windows */ }
    }

    // ───────── a dedicated low-priority scheduler for long background jobs ─────────

    static readonly Lazy<EcoScheduler> Shared = new(() => new EcoScheduler(Math.Clamp(Environment.ProcessorCount / 4, 1, 2)));

    /// <summary>Two (at most) below-normal, EcoQoS threads: long background jobs that would otherwise hold pool threads.</summary>
    public static TaskScheduler Scheduler => Shared.Value;

    /// <summary>Runs <paramref name="work"/> on the eco threads (or the normal pool when the policy says not to throttle it).</summary>
    public static Task<T> Run<T>(Func<T> work, EcoWork kind = EcoWork.Background, CancellationToken ct = default) =>
        Throttles(kind)
            ? Task.Factory.StartNew(work, ct, TaskCreationOptions.DenyChildAttach, Scheduler)
            : Task.Run(work, ct);

    public static Task Run(Action work, EcoWork kind = EcoWork.Background, CancellationToken ct = default) =>
        Run(() => { work(); return true; }, kind, ct);

    sealed class EcoScheduler : TaskScheduler
    {
        readonly BlockingCollection<Task> _queue = new();
        readonly int _threads;

        public EcoScheduler(int threads)
        {
            _threads = threads;
            for (int i = 0; i < threads; i++)
            {
                var t = new Thread(Loop) { IsBackground = true, Name = $"Arctolite eco {i + 1}", Priority = ThreadPriority.BelowNormal };
                t.Start();
            }
        }

        void Loop()
        {
            SetCurrentThreadEco(true);
            foreach (var task in _queue.GetConsumingEnumerable())
            {
                try { TryExecuteTask(task); } catch (Exception ex) { Log.Warn("Eco job: " + ex.Message); }
            }
        }

        public override int MaximumConcurrencyLevel => _threads;
        protected override void QueueTask(Task task) => _queue.Add(task);
        protected override bool TryExecuteTaskInline(Task task, bool previouslyQueued) => false;
        protected override IEnumerable<Task> GetScheduledTasks() => _queue.ToArray();
    }

    // ───────── child processes ─────────

    /// <summary>
    /// A child process between requests (idle: EcoQoS, timer resolution requests ignored, below-normal priority) or
    /// serving one (EcoQoS explicitly off, so Windows doesn't throttle it either; priority stays below normal so the
    /// UI stays responsive, as in 3.17). Under Compatibility rendering it is always "serving".
    /// </summary>
    public static void SetProcessIdle(Process p, bool idle)
    {
        try
        {
            if (p.HasExited) return;
            bool eco = idle && Throttles(EcoWork.Background);
            uint control = Win.PROCESS_POWER_THROTTLING_EXECUTION_SPEED | Win.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
            var s = new Win.POWER_THROTTLING_STATE { Version = Win.POWER_THROTTLING_CURRENT_VERSION, ControlMask = control, StateMask = eco ? control : 0 };
            uint size = (uint)Marshal.SizeOf<Win.POWER_THROTTLING_STATE>();
            if (!Win.SetProcessInformation(p.Handle, Win.ProcessPowerThrottling, ref s, size))
            {
                // Windows 10: no IGNORE_TIMER_RESOLUTION.
                s.ControlMask = Win.PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                s.StateMask = eco ? s.ControlMask : 0;
                Win.SetProcessInformation(p.Handle, Win.ProcessPowerThrottling, ref s, size);
            }
            try { if (p.PriorityClass != ProcessPriorityClass.BelowNormal) p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }
        catch (Exception ex) { Log.Info("Eco process: " + ex.Message); }
    }

    // ───────── disk I/O ─────────

    /// <summary>Lowers a file's I/O priority (a download's writes) when the policy says so. Network reads are untouched.</summary>
    public static void LowIo(FileStream fs, EcoWork kind = EcoWork.DiskWrite)
    {
        try
        {
            if (!Throttles(kind)) return;
            var hint = new Win.FILE_IO_PRIORITY_HINT_INFO { PriorityHint = Win.IoPriorityHintLow };
            Win.SetFileInformationByHandle(fs.SafeFileHandle, Win.FileIoPriorityHintInfo, ref hint, (uint)Marshal.SizeOf<Win.FILE_IO_PRIORITY_HINT_INFO>());
        }
        catch { }
    }

    static class Win
    {
        public const uint POWER_THROTTLING_CURRENT_VERSION = 1;
        public const uint POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        public const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;
        public const int ThreadPowerThrottling = 3;   // THREAD_INFORMATION_CLASS
        public const int ProcessPowerThrottling = 4;  // PROCESS_INFORMATION_CLASS
        public const int FileIoPriorityHintInfo = 12; // FILE_INFO_BY_HANDLE_CLASS
        public const int IoPriorityHintLow = 1;
        public const uint THREAD_SET_INFORMATION = 0x0020;
        public const uint THREAD_QUERY_LIMITED_INFORMATION = 0x0800;

        [StructLayout(LayoutKind.Sequential)]
        public struct POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }

        [StructLayout(LayoutKind.Sequential)]
        public struct FILE_IO_PRIORITY_HINT_INFO { public int PriorityHint; }

        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenThread(uint access, bool inherit, uint threadId);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetThreadInformation(IntPtr thread, int infoClass, ref POWER_THROTTLING_STATE info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessInformation(IntPtr process, int infoClass, ref POWER_THROTTLING_STATE info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, int infoClass, ref FILE_IO_PRIORITY_HINT_INFO info, uint size);
    }
}
