using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

/// <summary>Everything Arctolite Clock saves (clock.json in its data folder).</summary>
public sealed class ClockData : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>Null: follow the region's clock format.</summary>
    public bool? Use24h { get; set; }
    public bool Analog { get; set; }
    /// <summary>Keep the PC (and screen) awake while a timer or the stopwatch runs and Clock is open.</summary>
    public bool KeepAwake { get; set; }
    public int Tab { get; set; }
    public bool FirstRunDone { get; set; }
    public List<string> Cities { get; set; } = new();
    public List<Alarm> Alarms { get; set; } = new();
    public List<CountdownTimer> Timers { get; set; } = new();
    public StopwatchState Stopwatch { get; set; } = new();
    /// <summary>Snoozed alarms: when each rings again.</summary>
    public Dictionary<string, DateTime> Snoozes { get; set; } = new();
    /// <summary>The last timer lengths used (seconds), shown as quick picks.</summary>
    public List<double> Recent { get; set; } = new();
}

/// <summary>An alarm or timer sound: Windows' looping notification sound (used when Clock is closed) and its file.</summary>
public sealed record ClockSound(string Key, string Name, string ToastSound, string File);

/// <summary>
/// Arctolite Clock: world clock, alarms, stopwatch and timers.
///
/// Alarms and timers ring in two ways. While Arctolite runs (with or without a Clock window), Clock's resident
/// engine rings itself: a full-window alarm with the chosen sound looping until Stop (a Clock window opens for it
/// when none is), whatever the notification settings or Do not disturb say. Every alarm for the next four weeks and
/// every running timer is also handed to Windows as a scheduled toast with scenario="alarm" and a looping sound, so
/// it rings when Arctolite isn't running (Snooze and Dismiss are Windows' own buttons). Just before the app rings,
/// the toast is withdrawn so it doesn't ring twice (<see cref="ClockRingPolicy"/>); when Arctolite exits it is
/// scheduled again. Windows can't wake a sleeping PC for a toast: it rings as soon as the PC wakes.
/// </summary>
public static class ClockApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("clock");
    const string AlarmGroup = "alarms", TimerGroup = "timers";

    static readonly SharedFile<ClockData> File_ = new(Info, "clock.json", Fix);
    public static ClockData Data => File_.Value;
    static readonly List<ClockWindow> Windows = new();
    public static event Action? Changed;

    static void Fix(ClockData d)
    {
        var now = DateTime.Now;
        // A one-time alarm that rang while Clock was closed is switched off now (like iOS).
        foreach (var a in d.Alarms)
            if (a.Enabled && a.Days == 0 && a.OnceFor is { } once && once <= now) { a.Enabled = false; a.OnceFor = null; }
        foreach (var k in d.Snoozes.Where(s => s.Value < now.AddMinutes(-30)).Select(s => s.Key).ToList()) d.Snoozes.Remove(k);
        if (!d.FirstRunDone)
        {
            d.FirstRunDone = true;
            d.Cities.AddRange(new[] { "New York, United States", "London, United Kingdom", "Tokyo, Japan" }.Where(id => Cities.Find(id) is not null));
        }
    }

    public static void Save()
    {
        File_.Save();
        Changed?.Invoke();
        SyncLive();
    }

    /// <summary>Running timers and the stopwatch as Live Activities (the pill, Notification Center, Home).</summary>
    static void SyncLive() => Arctolite.UI.Notifications.AppAlerts.SyncClock(Data, LiveAction);

    /// <summary>A button on a timer's or the stopwatch's Live Activity.</summary>
    static void LiveAction(string what, string id)
    {
        var utc = DateTime.UtcNow;
        var t = Data.Timers.FirstOrDefault(x => x.Id == id);
        switch (what)
        {
            case "timer.pause": t?.Pause(utc); break;
            case "timer.resume": t?.Start(utc); break;
            case "timer.stop": t?.Reset(); break;
            case "stopwatch.pause": Data.Stopwatch.Stop(utc); break;
            case "stopwatch.resume": Data.Stopwatch.Start(utc); break;
            case "stopwatch.stop": Data.Stopwatch.Reset(); break;
            default: return;
        }
        Save();
        if (what.StartsWith("timer.", StringComparison.Ordinal)) RescheduleTimers();
        foreach (var w in Windows.ToList()) w.Tick(DateTime.Now);
    }

    /// <summary>Saves without telling the windows (for things only one window cares about, like its tab).</summary>
    public static void SaveQuietly() => File_.Save();

    /// <summary>
    /// Reads clock.json again when another process (an older separate copy of the app) changed it, so this one
    /// never schedules or saves an old copy. True (and the windows redraw) when it did.
    /// </summary>
    public static bool Reload()
    {
        if (!File_.Refresh()) return false;
        Changed?.Invoke();
        return true;
    }

    public static bool Use24h => Data.Use24h ?? TimeKit.Use24h;

    // ───────── opening ─────────

    /// <summary>Opens a window. <paramref name="arg"/> may be an activation address from a notification ("arctolite-clock:alarm/ID").</summary>
    public static void Open(string? arg)
    {
        Reload();
        int? tab = null;
        if (arg is not null && arg.StartsWith(AppNotifier.Scheme(Info) + ":", StringComparison.OrdinalIgnoreCase))
        {
            var what = arg[(arg.IndexOf(':') + 1)..].Trim('/');
            tab = what.StartsWith("timer", StringComparison.OrdinalIgnoreCase) ? 3 : what.StartsWith("stopwatch", StringComparison.OrdinalIgnoreCase) ? 2 : what.StartsWith("world", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            // From a notification: bring back a window that's already open instead of adding one.
            if (Windows.LastOrDefault() is { } open)
            {
                open.SelectTab(tab.Value);
                open.BringForward();
                return;
            }
        }
        NewWindow(tab ?? Data.Tab);
        StartEngine();
        RescheduleAll();
    }

    static ClockWindow NewWindow(int tab)
    {
        var w = new ClockWindow(tab);
        Windows.Add(w);
        w.Closed += (_, _) =>
        {
            Windows.Remove(w);
            if (w.IsRinging) Ringer.Stop();
            if (Windows.Count == 0) KeepAwake(false);
        };
        w.Show();
        w.Activate();
        return w;
    }

    // ───────── the engine: rings alarms and timers while Arctolite runs ─────────

    static DispatcherTimer? _engine;
    static DateTime _lastCheck;
    static readonly HashSet<string> Withdrawn = new();
    static bool _exitHooked, _exiting;

    /// <summary>The resident engine runs (Arctolite rings alarms and timers itself).</summary>
    static bool AppRings => _engine is not null;

    /// <summary>
    /// Starts the resident engine (once, on the UI thread). It runs for as long as Arctolite does — not only while a
    /// Clock window is open — so a timer started from Home, the AI or a Live Activity rings audibly even though
    /// Windows mutes toasts over full-screen apps like Arctolite Home.
    /// </summary>
    static void StartEngine()
    {
        if (_engine is not null || _exiting) return;
        var ui = Application.Current?.Dispatcher;
        if (ui is null) return;
        if (!ui.CheckAccess()) { ui.BeginInvoke(() => { StartEngine(); RescheduleAll(); }); return; }
        _lastCheck = DateTime.Now;
        _engine = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
        _engine.Tick += (_, _) => { try { Tick(); } catch (Exception ex) { Log.Warn("Clock engine: " + ex.Message); } };
        _engine.Start();
        if (!_exitHooked && Application.Current is { } app)
        {
            _exitHooked = true;
            // Arctolite is quitting: Windows rings from now on, including what the app had taken back.
            app.Exit += (_, _) => { try { _exiting = true; StopEngine(); RescheduleAll(); } catch { } };
        }
    }

    static void StopEngine()
    {
        _engine?.Stop();
        _engine = null;
        Ringer.Stop();
        KeepAwake(false);
    }

    static int _ticks;
    static readonly TimeSpan RingSoon = TimeSpan.FromSeconds(5);

    static void Tick()
    {
        // Every few seconds (while a window is open): did an older separate Clock copy change the alarms meanwhile?
        if (++_ticks % 10 == 0 && Windows.Count > 0 && Reload()) RescheduleAll();
        var now = DateTime.Now;
        var utc = DateTime.UtcNow;
        bool changed = false, ringSoon = false;
        var before = _lastCheck; // a timer that ended while the PC slept still rings when it wakes
        if (now < _lastCheck.AddMinutes(-2) || now > _lastCheck.AddMinutes(10))
        {
            // The clock changed or the PC slept. Alarms whose toast the app had taken back (it was about to ring
            // itself) ring now if they're less than 30 minutes late; the rest is handed to Windows again.
            foreach (var a in Data.Alarms.ToList())
                foreach (var t in a.Upcoming(_lastCheck, now))
                {
                    if (now - t < ClockRingPolicy.MaxLate && Withdrawn.Contains(AppNotifier.TagFor(a.Id, t, AlarmXml(a, t))))
                    {
                        Ring(a, t);
                        if (a.Days == 0) { a.Enabled = false; a.OnceFor = null; changed = true; }
                    }
                    break;
                }
            _lastCheck = now;
            RescheduleAll();
        }
        foreach (var a in Data.Alarms.ToList())
        {
            foreach (var t in a.Upcoming(_lastCheck, now))
            {
                Ring(a, t);
                if (a.Days == 0) { a.Enabled = false; a.OnceFor = null; changed = true; }
                break;
            }
            // Take the toast back just before it would ring: the app rings instead.
            if (a.Next(now) is { } next)
            {
                if (next - now < RingSoon) ringSoon = true;
                if (!ClockRingPolicy.KeepWindowsToast(AppRings, next - now)) Withdraw(AlarmGroup, AppNotifier.TagFor(a.Id, next, AlarmXml(a, next)));
            }
        }
        foreach (var (id, when) in Data.Snoozes.ToList())
        {
            if (when <= now)
            {
                Data.Snoozes.Remove(id);
                changed = true;
                // A snooze that ran out while Clock was closed already rang through Windows.
                if (when > _lastCheck && Data.Alarms.FirstOrDefault(x => x.Id == id) is { } a) Ring(a, when);
            }
            else
            {
                if (when - now < RingSoon) ringSoon = true;
                if (!ClockRingPolicy.KeepWindowsToast(AppRings, when - now) && Data.Alarms.FirstOrDefault(x => x.Id == id) is { } sa) Withdraw(AlarmGroup, AppNotifier.TagFor(id + "s", when, AlarmXml(sa, when)));
            }
        }
        foreach (var t in Data.Timers.Where(t => t.Running).ToList())
        {
            var ends = t.EndsUtc!.Value;
            if (ends <= utc)
            {
                t.Reset();
                changed = true;
                // One that ended while Arctolite wasn't running already rang through Windows.
                if (ClockRingPolicy.RingInApp(AppRings, ends.ToLocalTime(), before, now)) RingTimer(t);
            }
            else
            {
                if (ends - utc < RingSoon) ringSoon = true;
                if (!ClockRingPolicy.KeepWindowsToast(AppRings, ends - utc)) Withdraw(TimerGroup, AppNotifier.TagFor(t.Id, ends.ToLocalTime(), TimerXml(t)));
            }
        }
        // 3.19: an alarm, snooze or timer is about to ring: leave whole-app efficiency mode a few seconds early, so the
        // ringing tick and the sound run at normal priority (not below normal under EcoQoS on a busy PC).
        if (ringSoon) Platform.Efficiency.Wake("alarm due");
        _lastCheck = now;
        if (changed) Save();
        KeepAwake(Data.KeepAwake && Windows.Count > 0 && (Data.Stopwatch.Running || Data.Timers.Any(x => x.Running)));
        foreach (var w in Windows.ToList()) w.Tick(now);
        if (_ticks % 4 == 0) SyncLive();
    }

    static void Withdraw(string group, string tag)
    {
        if (!Withdrawn.Add(tag)) return;
        AppNotifier.Unschedule(Info, group, (t, _) => t == tag);
    }

    static ClockWindow? Front => Windows.FirstOrDefault(w => w.IsActive) ?? Windows.LastOrDefault();

    /// <summary>The window to ring in: the open one, else a new Clock window (the sound starts first either way).</summary>
    static ClockWindow? RingWindow(int tab)
    {
        if (Front is { } w) return w;
        try { return NewWindow(tab); }
        catch (Exception ex) { Log.Warn("Clock ring window: " + ex.Message); return null; }
    }

    static void Ring(Alarm a, DateTime at)
    {
        // The sound never depends on a window, the hub or Do not disturb.
        Ringer.Play(a.Sound);
        if (RingWindow(1) is not { } w) return;
        w.ShowRinging(a.Label.Length > 0 ? a.Label : "Alarm", TimeKit.Time(at, Use24h), a.Snooze ? a.SnoozeMinutes : null,
            snooze: () => { Ringer.Stop(); Snooze(a); },
            stop: () => Ringer.Stop());
    }

    static void RingTimer(CountdownTimer t)
    {
        Ringer.Play(t.Sound);
        if (RingWindow(3) is not { } w) return;
        w.ShowRinging("Timer done", t.Label.Length > 0 ? t.Label : ClockText.Countdown(t.DurationSeconds), null,
            snooze: null, stop: () => Ringer.Stop(),
            repeat: () => { Ringer.Stop(); t.Start(DateTime.UtcNow); Save(); RescheduleTimers(); });
    }

    public static void Snooze(Alarm a)
    {
        var when = DateTime.Now.AddMinutes(Math.Max(1, a.SnoozeMinutes));
        Data.Snoozes[a.Id] = when;
        Save();
        RescheduleAlarms();
    }

    // ───────── notifications for when Clock is closed ─────────

    /// <summary>Hands every coming alarm and running timer to Windows again. Safe to call any time (Arctolite Launch could call it at start-up).</summary>
    public static void RescheduleAll()
    {
        StartEngine();
        Reload();
        RescheduleAlarms();
        RescheduleTimers();
    }

    public static void RescheduleAlarms()
    {
        Withdrawn.Clear();
        var now = DateTime.Now;
        // One-time alarms that have rung are switched off.
        bool expired = false;
        foreach (var a in Data.Alarms)
            if (a.Enabled && a.Days == 0 && a.OnceFor is { } once && once <= now) { a.Enabled = false; a.OnceFor = null; expired = true; }
        if (expired) SaveQuietly();
        var wanted = new List<(string, DateTime, string)>();
        void Want(string key, DateTime when, string xml)
        {
            // While Arctolite runs it rings by itself: the toast of the next minute stays out.
            if (!ClockRingPolicy.KeepWindowsToast(AppRings, when - now)) { Withdrawn.Add(AppNotifier.TagFor(key, when, xml)); return; }
            wanted.Add((key, when, xml));
        }
        foreach (var a in Data.Alarms)
            foreach (var t in a.Upcoming(now, now.AddDays(28)).Take(40))
                Want(a.Id, t, AlarmXml(a, t));
        foreach (var (id, when) in Data.Snoozes)
            if (Data.Alarms.FirstOrDefault(x => x.Id == id) is { } a)
                Want(id + "s", when, AlarmXml(a, when));
        AppNotifier.Sync(Info, AlarmGroup, wanted);
    }

    public static void RescheduleTimers()
    {
        var utc = DateTime.UtcNow;
        var wanted = new List<(string, DateTime, string)>();
        foreach (var t in Data.Timers.Where(t => t.Running))
        {
            var end = t.EndsUtc!.Value.ToLocalTime();
            var xml = TimerXml(t);
            if (!ClockRingPolicy.KeepWindowsToast(AppRings, t.EndsUtc!.Value - utc)) { Withdrawn.Add(AppNotifier.TagFor(t.Id, end, xml)); continue; }
            wanted.Add((t.Id, end, xml));
        }
        AppNotifier.Sync(Info, TimerGroup, wanted);
        SyncLive();
    }

    static string AlarmXml(Alarm a, DateTime t)
    {
        var sound = SoundFor(a.Sound);
        string actions = a.Snooze ? AppNotifier.SnoozeInput(Math.Clamp(a.SnoozeMinutes, 1, 60), 5, 10, 15, 30) + AppNotifier.SnoozeButton + AppNotifier.DismissButton : AppNotifier.DismissButton;
        return $"<toast scenario=\"alarm\" activationType=\"protocol\" launch=\"{AppNotifier.Scheme(Info)}:alarm/{a.Id}\">" +
            "<visual><binding template=\"ToastGeneric\">" +
            $"<text>{AppNotifier.X(a.Label.Length > 0 ? a.Label : "Alarm")}</text><text>{AppNotifier.X(TimeKit.Time(t, Use24h))}</text>" +
            "</binding></visual>" +
            $"<audio src=\"{sound.ToastSound}\" loop=\"true\"/>" +
            $"<actions>{actions}</actions></toast>";
    }

    static string TimerXml(CountdownTimer t)
    {
        var sound = SoundFor(t.Sound);
        return $"<toast scenario=\"alarm\" activationType=\"protocol\" launch=\"{AppNotifier.Scheme(Info)}:timer/{t.Id}\">" +
            "<visual><binding template=\"ToastGeneric\">" +
            $"<text>Timer done</text><text>{AppNotifier.X(t.Label.Length > 0 ? t.Label : ClockText.Countdown(t.DurationSeconds) + " timer")}</text>" +
            "</binding></visual>" +
            $"<audio src=\"{sound.ToastSound}\" loop=\"true\"/>" +
            $"<actions>{AppNotifier.DismissButton}</actions></toast>";
    }

    // ───────── sounds ─────────

    public static readonly IReadOnlyList<ClockSound> Sounds = BuildSounds();

    static List<ClockSound> BuildSounds()
    {
        var media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        var list = new List<ClockSound>();
        for (int i = 1; i <= 10; i++)
            list.Add(new($"Alarm{i:00}", $"Alarm {i}", "ms-winsoundevent:Notification.Looping.Alarm" + (i == 1 ? "" : i.ToString()), Path.Combine(media, $"Alarm{i:00}.wav")));
        for (int i = 1; i <= 10; i++)
            list.Add(new($"Ring{i:00}", $"Ring {i}", "ms-winsoundevent:Notification.Looping.Call" + (i == 1 ? "" : i.ToString()), Path.Combine(media, $"Ring{i:00}.wav")));
        return list;
    }

    /// <summary>The sound for a key; a file path plays in the app, with Windows' first alarm sound when Clock is closed.</summary>
    public static ClockSound SoundFor(string key) =>
        Sounds.FirstOrDefault(s => s.Key == key) ?? (File.Exists(key) ? new ClockSound(key, Path.GetFileNameWithoutExtension(key), Sounds[0].ToastSound, key) : Sounds[0]);

    // ───────── keep awake ─────────

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x1, EsDisplayRequired = 0x2;
    static bool _awake;

    static void KeepAwake(bool on)
    {
        if (on == _awake) return;
        _awake = on;
        try { SetThreadExecutionState(on ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous); } catch { }
    }
}

/// <summary>
/// Plays an alarm sound over and over until stopped (the app's own ringing). WAV files (all of Windows' alarm and
/// ring sounds) play through <see cref="System.Media.SoundPlayer"/>, which needs no Windows Media Player
/// components; other files through WPF's MediaPlayer. If a file can't play, Windows' first alarm sound is used,
/// and failing that a repeating system beep — it never stays silent.
/// </summary>
public static class Ringer
{
    static MediaPlayer? _player;
    static System.Media.SoundPlayer? _wav;
    static DispatcherTimer? _fallback;
    static int _generation;

    public static bool Playing => _player is not null || _wav is not null || _fallback is not null;

    static readonly object BusyKey = new();

    public static void Play(string soundKey)
    {
        Stop();
        // 3.19: busy while ringing (ends efficiency mode synchronously, before the sound starts).
        Arctolite.Core.Power.Busy.Set(BusyKey, "alarm ringing", true);
        int gen = ++_generation;
        var file = ClockApp.SoundFor(soundKey).File;
        if (file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) { PlayWav(file, gen); return; }
        try
        {
            if (!File.Exists(file)) throw new FileNotFoundException(file);
            var p = new MediaPlayer { Volume = 1 };
            p.MediaEnded += (_, _) => { if (ReferenceEquals(_player, p)) { p.Position = TimeSpan.Zero; p.Play(); } };
            p.MediaFailed += (_, e) =>
            {
                if (!ReferenceEquals(_player, p)) return;
                Log.Warn("Clock sound: " + e.ErrorException?.Message);
                _player = null;
                PlayWav(ClockApp.Sounds[0].File, gen);
            };
            p.Open(new Uri(file));
            p.Play();
            _player = p;
        }
        catch (Exception ex) { Log.Warn("Clock sound: " + ex.Message); PlayWav(ClockApp.Sounds[0].File, gen); }
    }

    /// <summary>Loads the WAV off the UI thread, then loops it (unless stopped meanwhile).</summary>
    static void PlayWav(string file, int gen)
    {
        var ui = Application.Current?.Dispatcher;
        Task.Run(() =>
        {
            string path = File.Exists(file) ? file : ClockApp.Sounds[0].File;
            if (!File.Exists(path)) return null;
            var sp = new System.Media.SoundPlayer(path);
            sp.Load();
            return sp;
        }).ContinueWith(t =>
        {
            void Go()
            {
                if (gen != _generation) { t.Result?.Dispose(); return; }
                if (t.IsFaulted || t.Result is null)
                {
                    Log.Warn("Clock sound: " + (t.Exception?.GetBaseException().Message ?? "no sound file"));
                    Fallback();
                    return;
                }
                try { t.Result.PlayLooping(); _wav = t.Result; }
                catch (Exception ex) { Log.Warn("Clock sound: " + ex.Message); t.Result.Dispose(); Fallback(); }
            }
            if (ui is null) return;
            if (ui.CheckAccess()) Go(); else ui.BeginInvoke(Go);
        });
    }

    static void Fallback()
    {
        _fallback?.Stop();
        _fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        _fallback.Tick += (_, _) => Task.Run(() => { try { Console.Beep(880, 300); } catch { System.Media.SystemSounds.Exclamation.Play(); } });
        _fallback.Start();
    }

    public static void Stop()
    {
        _generation++;
        var p = _player;
        _player = null;
        if (p is not null) { try { p.Stop(); p.Close(); } catch { } }
        var w = _wav;
        _wav = null;
        if (w is not null) { try { w.Stop(); w.Dispose(); } catch { } }
        _fallback?.Stop();
        _fallback = null;
        Arctolite.Core.Power.Busy.Set(BusyKey, "alarm ringing", false);
    }

    /// <summary>A short preview while choosing a sound (or "Test sound").</summary>
    public static void Preview(string soundKey, double seconds = 4)
    {
        Play(soundKey);
        int mine = _generation;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); if (mine == _generation) Stop(); };
        t.Start();
    }
}
