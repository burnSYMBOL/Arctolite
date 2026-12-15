using System.Diagnostics;
using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Startup;

namespace Arctolite.Services;

/// <summary>
/// 3.18 "return memory when idle": once Arctolite has been in the background for two minutes (every window minimised,
/// hidden or behind other apps), one compacting garbage collection gives freed memory back to Windows — at most once
/// per background period (the decision: Core <see cref="IdleTrimTracker"/>).
/// <para>
/// Event-driven (Application.Activated / Deactivated) with a single one-shot timer: no polling. Skipped (and tried
/// again a minute later, still once per period) while something is running that a short pause could disturb: a Live
/// Activity (timer, recording, download), an active Arctolite window, a screen recording, a ringing alarm, any audio
/// stream of ours (playback, voice chat, dictation), or user input in the last 30 s anywhere on the PC (the blocking
/// collection also pauses the low-level mouse hook); and with Settings › Advanced › Compatibility rendering on.
/// </para>
/// <para>
/// Deliberately no SetProcessWorkingSetSize / EmptyWorkingSet: forcing the working set out makes the next restore
/// fault every page back in (a visible stutter when Home comes back). The compacting GC releases what is truly free and
/// leaves Windows to trim the rest under memory pressure, as it does anyway.
/// </para>
/// </summary>
public static class IdleMemory
{
    static readonly IdleTrimTracker Tracker = new();
    static DispatcherTimer? _timer;
    static Func<bool>? _disabled;
    static bool _started, _running;

    /// <summary>Hooks the app's activation (UI thread, once). <paramref name="disabled"/>: checked before each trim.</summary>
    public static void Start(Application app, Func<bool> disabled)
    {
        if (_started) return;
        _started = true;
        _disabled = disabled;
        app.Activated += (_, _) => { Tracker.Foreground(); _timer?.Stop(); };
        app.Deactivated += (_, _) => { Tracker.Background(DateTime.UtcNow); Arm(); };
    }

    /// <summary>Start-up is over: trims may happen from now on (and started in the background: the period begins now).</summary>
    public static void StartupDone(Application app)
    {
        Tracker.StartupDone = true;
        bool anyActive = false;
        try { foreach (Window w in app.Windows) if (w.IsActive) { anyActive = true; break; } } catch { }
        if (!anyActive) { Tracker.Background(DateTime.UtcNow); Arm(); }
    }

    static void Arm(TimeSpan? after = null)
    {
        var due = after ?? Tracker.DueIn(DateTime.UtcNow);
        if (due is null) return;
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background);
            _timer.Tick += (_, _) => { _timer.Stop(); Check(); };
        }
        _timer.Stop();
        _timer.Interval = due.Value > TimeSpan.FromSeconds(1) ? due.Value : TimeSpan.FromSeconds(1);
        _timer.Start();
    }

    static bool Busy()
    {
        try { if (_disabled?.Invoke() == true) return true; } catch { }
        try { if (UI.Notifications.NotificationHub.Live.Count > 0) return true; } catch { }
        // 3.18 review: never while an Arctolite window is in use, a screen recording runs or an alarm rings.
        try { if (Application.Current is { } app) foreach (Window w in app.Windows) if (w.IsActive) return true; } catch { }
        try { if (UI.Apps.Edges.Recording.ScreenRecorder.IsRecording) return true; } catch { }
        try { if (UI.Apps.Clock.Ringer.Playing) return true; } catch { }
        return _running || _checking;
    }

    /// <summary>Time since the last mouse, touch, pen or keyboard input anywhere on the PC (null: unknown).</summary>
    static TimeSpan? SinceInput()
    {
        try
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref lii)) return null;
            uint ms = unchecked((uint)Environment.TickCount - lii.dwTime);
            return TimeSpan.FromMilliseconds(ms);
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    static bool _checking;

    static async void Check()
    {
        try
        {
            var now = DateTime.UtcNow;
            if (Tracker.DueIn(now) is null) return; // back in the foreground, or already trimmed
            var quiet = SinceInput();
            if (!Tracker.ShouldTrim(now, Busy(), quiet))
            {
                if (Tracker.StartupDone) Arm(TimeSpan.FromMinutes(1)); // busy: look again in a minute (still once per period)
                return;
            }
            // 3.18 review: a blocking collection pauses managed audio callbacks too — never while Arctolite plays or
            // records sound (Music, Player, Podcasts, voice chat, dictation, Voice Memos). Asked off the UI thread.
            _checking = true;
            bool? audio;
            try { audio = await Platform.AudioSessions.OwnStreamActiveAsync(); }
            catch { audio = null; }
            finally { _checking = false; }
            now = DateTime.UtcNow;
            if (audio != false || !Tracker.ShouldTrim(now, Busy(), SinceInput()))
            {
                if (Tracker.DueIn(now) is not null) Arm(TimeSpan.FromMinutes(1));
                return;
            }
            Tracker.MarkTrimmed();
            _running = true;
            _ = Task.Run(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    long before = GC.GetTotalMemory(false), wsBefore = Environment.WorkingSet;
                    // Compacting (which is always a blocking collection), large objects included this once.
                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    Log.Info($"Idle memory trim: managed {before / 1048576.0:0} → {GC.GetTotalMemory(false) / 1048576.0:0} MB, working set {wsBefore / 1048576.0:0} → {Environment.WorkingSet / 1048576.0:0} MB in {sw.ElapsedMilliseconds} ms");
                }
                catch (Exception ex) { Log.Warn("Idle memory trim: " + ex.Message); }
                finally { _running = false; }
            });
        }
        catch (Exception ex) { Log.Warn("Idle memory check: " + ex.Message); }
    }
}
