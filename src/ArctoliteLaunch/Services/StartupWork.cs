using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Core.Startup;

namespace Arctolite.Services;

/// <summary>
/// 3.18 "Home first, the rest later": start-up work that isn't needed for Home's first frame waits here, then runs on
/// the UI thread one job at a time at <see cref="DispatcherPriority.ApplicationIdle"/>, staggered over the first few
/// seconds (order and timing: Core <see cref="StartupQueue{T}"/>). Jobs that do real work start it in the background
/// themselves (Task.Run, StaWorker); a job only kicks it off.
/// <para>
/// <see cref="Begin"/> is called once the launcher drew its first frame (or start-up ended without showing it: an app
/// opened directly, hidden at sign-in), with a fallback a few seconds later, so nothing waits forever. By then the
/// start-up hang watch has stood down (App._startSettled), so a slow job is logged, never punished with a safe-mode
/// restart. Jobs added after <see cref="Begin"/> still queue (in order) and run at the next idle moment.
/// </para>
/// Never deferred here (see V318-RULES.md): the alarm/clock engine and notifications hub, Edges' handles, downloads.
/// </summary>
public static class StartupWork
{
    static readonly StartupQueue<Action> Queue = new();
    static readonly Stopwatch SinceBegin = new();
    static Stopwatch? _sinceLast;
    static DispatcherTimer? _timer;
    static bool _runPending;
    static int _ran;

    /// <summary>The deferred work has started (the first frame is on screen, or start-up ended without it).</summary>
    public static bool Begun { get; private set; }

    /// <summary>Begun and every queued start-up job has run (later additions don't count).</summary>
    public static bool Settled { get; private set; }

    /// <summary>Raised once on the UI thread when <see cref="Settled"/> becomes true.</summary>
    public static event Action? SettledChanged;

    /// <summary>
    /// Queues <paramref name="run"/> for after the first frame (thread-safe). Exceptions are logged, never thrown.
    /// </summary>
    public static void Add(string name, StartupStage stage, Action run)
    {
        Queue.Add(name, stage, run);
        var ui = Application.Current?.Dispatcher;
        if (ui is null) return;
        if (ui.CheckAccess()) { if (Begun) Schedule(); }
        else ui.BeginInvoke(() => { if (Begun) Schedule(); }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Runs the queue (once; UI thread). <paramref name="why"/> goes to the log. The device class must be known by now
    /// (it stretches the delays on a Light PC); <paramref name="scale"/> overrides that stretch.
    /// </summary>
    public static void Begin(string why, double? scale = null)
    {
        if (Begun) return;
        Begun = true;
        Queue.Scale = scale ?? DeviceProfile.StartupDelayScale;
        SinceBegin.Restart();
        var pending = Queue.Pending();
        Log.Note($"Start: deferred start-up work begins ({why}): {pending.Count} jobs over ~{Queue.StageDelay(StartupStage.Idle).TotalSeconds:0.#} s");
        if (Log.VerboseEnabled) Log.Info("Start-up queue: " + string.Join(", ", pending.Select(j => $"{j.Stage}:{j.Name}")));
        Schedule();
    }

    static void Schedule()
    {
        if (_runPending) return;
        var due = Queue.NextDue(SinceBegin.Elapsed, _sinceLast?.Elapsed);
        if (due is null)
        {
            _timer?.Stop();
            if (!Settled)
            {
                Settled = true;
                Log.Note($"Start: deferred start-up work done ({_ran} jobs, {SinceBegin.Elapsed.TotalSeconds:0.0} s after the first frame)");
                try { SettledChanged?.Invoke(); } catch (Exception ex) { Log.Warn("Start-up settled: " + ex.Message); }
            }
            return;
        }
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background);
            _timer.Tick += (_, _) => { _timer.Stop(); RunNextWhenIdle(); };
        }
        _timer.Stop();
        if (due.Value <= TimeSpan.Zero) { RunNextWhenIdle(); return; }
        _timer.Interval = due.Value;
        _timer.Start();
    }

    /// <summary>
    /// 3.18 review: runs the queued job <paramref name="name"/> right now (UI thread) if it hasn't run yet — for when the
    /// user reaches what it prepares before its turn (search or the App Library before the app scan, the Edges window
    /// before Edges' extras). Does nothing once it ran. Never throws.
    /// </summary>
    public static void RunNow(string name)
    {
        try
        {
            if (Application.Current?.Dispatcher is { } ui && !ui.CheckAccess()) { ui.BeginInvoke(() => RunNow(name)); return; }
            if (!Queue.TryTakeNamed(name, out var job)) return;
            Log.Info($"Start-up job {name}: run early (needed now)");
            try { job.Payload(); }
            catch (Exception ex) { Log.Warn($"Start-up job {job.Name}: " + ex.Message); }
            _ran++;
        }
        catch (Exception ex) { Log.Warn("Start-up job early: " + ex.Message); }
    }

    /// <summary>The next job waits for the UI thread to be idle (input, layout and rendering go first).</summary>
    static void RunNextWhenIdle()
    {
        if (_runPending) return;
        _runPending = true;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _runPending = false;
            if (Queue.TryTake(SinceBegin.Elapsed, _sinceLast?.Elapsed, out var job))
            {
                var sw = Stopwatch.StartNew();
                try { job.Payload(); }
                catch (Exception ex) { Log.Warn($"Start-up job {job.Name}: " + ex.Message); }
                _ran++;
                if (sw.ElapsedMilliseconds >= 100) Log.Note($"Start: {job.Name} took {sw.ElapsedMilliseconds} ms on the UI thread");
                else if (Log.VerboseEnabled) Log.Info($"Start-up job {job.Name}: {sw.Elapsed.TotalMilliseconds:0.0} ms at {SinceBegin.Elapsed.TotalSeconds:0.00} s");
                (_sinceLast ??= new Stopwatch()).Restart();
            }
            Schedule();
        }, DispatcherPriority.ApplicationIdle);
    }

    // ───────── which assemblies load during start-up (a debug aid for checking lazy loading on Windows) ─────────

    static readonly ConcurrentQueue<(double At, string Name)> Loads = new();
    static readonly Stopwatch SinceProcess = Stopwatch.StartNew();
    static int _loadCount;
    const int MaxLoads = 400;

    /// <summary>
    /// The libraries that must not load before they're used (3.18): an app that needs one loads it when it opens.
    /// </summary>
    public static readonly string[] HeavyAssemblies =
    {
        "Magick.NET", "LibVLCSharp", "SkiaSharp", "sherpa-onnx", "UglyToad.PdfPig", "ICSharpCode.AvalonEdit",
        "MailKit", "MimeKit", "zxing", "TagLibSharp", "Microsoft.Web.WebView2",
    };

    /// <summary>
    /// Records every assembly loaded in the first minute (name and time only, capped; cheap — nothing is written from
    /// the event). <see cref="ReportAssemblyLoads"/> logs it: a heavy library among them is a NOTE (always in the log),
    /// the full list only with Detailed logging.
    /// </summary>
    public static void WatchAssemblyLoads()
    {
        try { AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad; } catch { }
    }

    static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs e)
    {
        try
        {
            if (Interlocked.Increment(ref _loadCount) > MaxLoads || SinceProcess.Elapsed.TotalSeconds > 60)
            {
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                return;
            }
            Loads.Enqueue((SinceProcess.Elapsed.TotalSeconds, e.LoadedAssembly.GetName().Name ?? "?"));
        }
        catch { }
    }

    /// <summary>Writes what <see cref="WatchAssemblyLoads"/> saw (once; call a little after start-up).</summary>
    public static void ReportAssemblyLoads()
    {
        try
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            var all = Loads.ToArray();
            var heavy = all.Where(l => HeavyAssemblies.Any(h => l.Name.StartsWith(h, StringComparison.OrdinalIgnoreCase))).ToList();
            if (heavy.Count > 0)
                Log.Note("Start-up loaded heavy libraries early: " + string.Join(", ", heavy.Select(l => $"{l.Name} at {l.At:0.0} s")));
            if (Log.VerboseEnabled)
                Log.Info($"Assemblies loaded in the first minute ({all.Length}{(_loadCount > MaxLoads ? "+, capped" : "")}): "
                         + string.Join(", ", all.Select(l => $"{l.Name}@{l.At:0.0}")));
        }
        catch (Exception ex) { Log.Warn("Assembly load report: " + ex.Message); }
    }
}
