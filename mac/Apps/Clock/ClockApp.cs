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
    /// <summary>Keep the Mac (and screen) awake while a timer or the stopwatch runs and Clock is open.</summary>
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
    /// <summary>With an alarm or a timer set, closing the window leaves Clock in the menu bar.</summary>
    public bool StayOpen { get; set; } = true;
    /// <summary>The time left in the menu bar while a timer runs.</summary>
    public bool MenuCountdown { get; set; } = true;
    /// <summary>Alarms begin quietly and get louder.</summary>
    public bool Louder { get; set; }
    public List<TimerPreset> Presets { get; set; } = new();
    public List<IntervalPlan>? Intervals { get; set; }
    public SleepPlan Sleep { get; set; } = new();
    /// <summary>It was said once that closing the window doesn't stop a timer.</summary>
    public bool ToldStays { get; set; }
}

/// <summary>An alarm or timer sound and its file.</summary>
public sealed record ClockSound(string Key, string Name, string File);

/// <summary>
/// Arctolite Clock: world clock, alarms, stopwatch and timers.
///
/// Alarms and timers ring in two ways. While Clock is open (its window may be hidden, minimised or behind others) it
/// rings itself: a full-window alarm with the chosen sound looping until Stop. Everything is also handed to macOS as
/// notifications with a sound (<see cref="Notices"/>), so it rings with Clock closed: a repeating alarm once and for
/// all, a one-time alarm, a snooze and a running timer for their moment. A few seconds before Clock rings itself it
/// takes the notification back, so nothing rings twice; when Clock closes it is there again. With something set, closing
/// the window doesn't close Clock: it goes on in the menu bar (<see cref="ClockStay"/>). A sleeping Mac isn't woken
/// for either: it rings when the Mac wakes up. Nothing polls: one timer waits for whatever is due next.
/// </summary>
public static class ClockApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("clock");

    static SharedFile<ClockData> File_ = NewFile();
    static SharedFile<ClockData> NewFile() => new(Info, "clock.json", Fix);
    public static ClockData Data => File_.Value;
    public static ClockWindow? Window { get; private set; }
    public static event Action? Changed;

    static void Fix(ClockData d)
    {
        var now = DateTime.Now;
        // A one-time alarm that rang while Clock was closed is switched off now (like iOS); so are timers that ended.
        foreach (var a in d.Alarms)
            if (a.Enabled && a.Days == 0 && a.OnceFor is { } once && once <= now) { a.Enabled = false; a.OnceFor = null; }
        d.Intervals ??= IntervalPlan.Usual();
        foreach (var p in d.Intervals) if (p.Running && p.Now(DateTime.UtcNow).Index < 0) p.Reset();
        d.Sleep.Wake.Id = "wake";
        foreach (var a in d.Alarms.Append(d.Sleep.Wake)) if (a.Skip <= now) a.Skip = null;
        foreach (var t in d.Timers) if (t.EndsUtc is { } e && e <= DateTime.UtcNow) t.Reset();
        foreach (var k in d.Snoozes.Where(s => s.Value <= now).Select(s => s.Key).ToList()) d.Snoozes.Remove(k);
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
        Awake();
        ClockStay.Update();
    }

    /// <summary>Saves without telling the window (its tab).</summary>
    public static void SaveQuietly() => File_.Save();

    /// <summary>The alarms and the sleep schedule's.</summary>
    internal static IEnumerable<Alarm> Alarms => Data.Sleep.On ? Data.Alarms.Append(Data.Sleep.Wake) : Data.Alarms;
    static Alarm? Find(string id) => Alarms.FirstOrDefault(a => a.Id == id);

    public static bool Use24h => Data.Use24h ?? TimeKit.Use24h;

    // ───────── starting ─────────

    /// <summary>The buttons on Clock's notifications.</summary>
    public static readonly NoticeKind[] Kinds =
    [
        .. new[] { 5, 9, 10, 15 }.Select(m => new NoticeKind("alarm" + m, new NoticeButton("snooze", $"Snooze {m} min"), new NoticeButton("stop", "Stop"))),
        new("alarm", new NoticeButton("stop", "Stop")), new("interval", new NoticeButton("pause", "Pause")), new("timer", new NoticeButton("repeat", "Repeat"), new NoticeButton("stop", "Stop")),
    ];

    static bool _hooked;
    public static ClockWindow Open()
    {
        var w = new ClockWindow(Data.Tab);
        Window = w;
        w.Closed += (_, _) => Close(w);
        if (!_hooked)
        {
            _hooked = true;
            Mac.Woke += () => { Check(); Reschedule(); Window?.Refresh(); };
            Notices.Answered = Answer;
            Notices.ShowInFront = id => !RingsItself || id.StartsWith("bed/") || id.StartsWith("interval/"); // the rest rings in Clock itself
        }
        _last = DateTime.Now;
        _next = null;
        Reschedule();
        ClockStay.Wire(w);
        return w;
    }

    static void Close(ClockWindow w)
    {
        if (Window == w) Window = null;
        _due?.Stop();
        Ringer.Stop();
        Reschedule(); // what had been taken back for a moment is macOS' again
        Mac.StayUp(Mac.Stay.Nothing, "");
    }

    /// <summary>A click on one of Clock's notifications, or on its buttons (Clock may have been started for it).</summary>
    static void Answer(string id, string button)
    {
        var part = id.Split('/');
        var key = part.Length > 1 ? part[1] : "";
        if (part[0] == "timer")
        {
            if (button == "repeat" && Data.Timers.FirstOrDefault(t => t.Id == key) is { } t) { t.Start(DateTime.UtcNow); Save(); Reschedule(); }
            if (button == "") Window?.SelectTab(3);
        }
        else if (part[0] == "interval")
        {
            if (button == "pause" && Data.Intervals!.FirstOrDefault(p => p.Id == key) is { } p) { p.Pause(DateTime.UtcNow); Save(); Reschedule(); }
            if (button == "") Window?.SelectTab(3);
        }
        else if (part[0] == "bed" && button == "") Window?.SelectTab(1);
        else if (part[0] is "alarm" or "snooze")
        {
            if (button == "snooze" && Find(key) is { } a) Snooze(a);
            if (button == "") Window?.SelectTab(1);
        }
        if (button == "") Window?.BringForward();
    }

    // ───────── ringing while Clock is open ─────────

    static DispatcherTimer? _due;
    /// <summary>Up to when everything due has been dealt with, and the next moment waited for.</summary>
    static DateTime _last = DateTime.Now;
    static DateTime? _next;
    /// <summary>Clock takes macOS' notification back this long before it rings itself.</summary>
    static readonly TimeSpan HandOver = TimeSpan.FromSeconds(5);
    static bool RingsItself => Window is not null;
    /// <summary>For the checks: something is waited for, and for how long.</summary>
    internal static TimeSpan? Waiting => _due is { IsEnabled: true } t ? t.Interval : null;

    /// <summary>The next thing that rings after <paramref name="now"/>.</summary>
    static DateTime? NextDue(DateTime now)
    {
        var utc = now.ToUniversalTime(); var all = Alarms.Select(a => a.Next(now)).Concat(Data.Intervals!.Where(p => p.Running).Select(p => p.Now(utc) is { Index: >= 0 } s ? (DateTime?)now.AddSeconds(s.Left) : now)).Concat(Data.Snoozes.Where(s => s.Value > now).Select(s => (DateTime?)s.Value)).Concat(Data.Timers.Where(t => t.Running).Select(t => (DateTime?)t.EndsUtc!.Value.ToLocalTime()));
        return all.Where(t => t is not null).Min();
    }

    /// <summary>Waits for the next thing due (one timer, set for that moment), or for nothing at all.</summary>
    static void Wait()
    {
        _due?.Stop();
        Awake();
        _next = RingsItself ? NextDue(_last) : null; // from the last look on, not from now: what comes due in between mustn't slip through
        if (_next is not { } next) return;
        var now = DateTime.Now;
        var left = next - now;
        if (left > HandOver) left -= HandOver;
        if (_due is null) { _due = new DispatcherTimer(DispatcherPriority.Normal); _due.Tick += (_, _) => { _due!.Stop(); Check(); Wait(); }; }
        _due.Interval = left > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : left < TimeSpan.FromMilliseconds(15) ? TimeSpan.FromMilliseconds(15) : left;
        _due.Start();
    }

    /// <summary>Rings what came due since the last look, and takes back the notification of what is about to.</summary>
    internal static void Check()
    {
        if (!RingsItself) return;
        var now = DateTime.Now;
        var last = _last < now ? _last : now; // the Mac's clock may have been set back
        _last = now;
        bool changed = false;
        var soon = new List<string>();
        bool Rings(DateTime due) => ClockRingPolicy.RingInApp(true, due, last, now); // at most 30 minutes late (the Mac slept)
        foreach (var a in Alarms.ToList())
        {
            if (a.Skip <= now) { a.Skip = null; changed = true; }
            // The newest one missed; an older one that fell in a long sleep is macOS' notification only.
            if (a.Upcoming(last, now).LastOrDefault() is var t && t != default)
            {
                if (Rings(t)) Ring(a, t, AlarmIds(a));
                if (a.Days == 0) { a.Enabled = false; a.OnceFor = null; }
                changed = true;
            }
            else if (a.Next(now) is { } next && next - now <= HandOver + TimeSpan.FromSeconds(1)) soon.AddRange(AlarmIds(a));
        }
        foreach (var (id, when) in Data.Snoozes.ToList())
        {
            if (when <= now)
            {
                Data.Snoozes.Remove(id);
                changed = true;
                if (Rings(when) && Find(id) is { } a) Ring(a, when, ["snooze/" + id]);
            }
            else if (when - now <= HandOver + TimeSpan.FromSeconds(1)) soon.Add("snooze/" + id);
        }
        foreach (var t in Data.Timers.Where(t => t.Running).ToList())
        {
            var ends = t.EndsUtc!.Value.ToLocalTime();
            if (ends <= now)
            {
                t.Reset();
                changed = true;
                if (Rings(ends)) RingTimer(t);
            }
            else if (ends - now <= HandOver + TimeSpan.FromSeconds(1)) soon.Add("timer/" + t.Id);
        }
        foreach (var p in Data.Intervals!.Where(p => p.Running).ToList())
        {
            var started = p.StartedUtc!.Value.ToLocalTime();
            var all = p.All();
            if (all.FindLastIndex(s => started.AddSeconds(s.End) <= now && started.AddSeconds(s.End) > last) is var i && i >= 0)
            {
                changed = true;
                if (i < all.Count - 1) { if (Rings(started.AddSeconds(all[i].End))) Ringer.Once(Tones.Step); }
                else { p.Reset(); if (Rings(started.AddSeconds(all[i].End))) RingInterval(p); }
            }
            else if (all.Count > 0 && started.AddSeconds(all[^1].End) is var end && end - now <= HandOver + TimeSpan.FromSeconds(1)) { if (end <= now) { p.Reset(); changed = true; } else soon.Add($"interval/{p.Id}/end"); }
        }
        if (soon.Count > 0) Notices.TakeBack(soon);
        if (changed) { Save(); Reschedule(); }
    }

    static void Ring(Alarm a, DateTime at, string[] ids)
    {
        Notices.Clear(ids);
        Window?.Ring(new("alarm/" + a.Id, a.Label.Length > 0 ? a.Label : "Alarm", TimeKit.Time(at, Use24h), () => Ringer.Play(a.Sound, Data.Louder), Ringer.Stop, a.Snooze ? a.SnoozeMinutes : null, () => { Ringer.Stop(); Snooze(a); }));
    }

    static void RingTimer(CountdownTimer t)
    {
        Notices.Clear("timer/" + t.Id);
        Window?.Ring(new("timer/" + t.Id, "Timer done", t.Label.Length > 0 ? t.Label : ClockText.Countdown(t.DurationSeconds), () => Ringer.Play(t.Sound), Ringer.Stop,
            Repeat: () => { Ringer.Stop(); t.Start(DateTime.UtcNow); Save(); Reschedule(); }));
    }

    static void RingInterval(IntervalPlan p)
    {
        Notices.Clear($"interval/{p.Id}/end");
        Window?.Ring(new("interval/" + p.Id, "All rounds done", p.Name, () => Ringer.Play(p.Sound), Ringer.Stop, Repeat: () => { Ringer.Stop(); p.Start(DateTime.UtcNow); Save(); Reschedule(); }));
    }

    public static void Snooze(Alarm a)
    {
        Data.Snoozes[a.Id] = DateTime.Now.AddMinutes(Math.Max(1, a.SnoozeMinutes));
        Save();
        Reschedule();
    }

    // ───────── notifications for when Clock is closed ─────────

    /// <summary>What macOS is asked to show: a repeating alarm once for each of its days, for good.</summary>
    internal static List<Notice> Wanted(DateTime now)
    {
        var all = new List<Notice>();
        foreach (var a in Alarms)
        {
            if (a.Next(now) is not { } next) continue;
            Notice For(string id, DateTime at, NoticeRepeat r) => new(id, at, a.Label.Length > 0 ? a.Label : "Alarm", TimeKit.Time(next, Use24h)) { Repeat = r, Kind = KindOf(a), Sound = NoticeSound(a.Sound) };
            if (a.Days != 0 && a.Skip > now)
            {
                // One is left out: its weekday gets single notifications for the next weeks (macOS' own repeating can't leave one out), the others repeat as ever.
                for (int i = 0; i < 7; i++)
                {
                    var d = now.Date.AddDays(i).AddHours(a.Hour).AddMinutes(a.Minute);
                    if (d <= now) d = d.AddDays(7);
                    if (!a.RepeatsOn(d.DayOfWeek)) continue;
                    if (d != a.Skip) all.Add(For($"alarm/{a.Id}/{(int)d.DayOfWeek}", d, NoticeRepeat.Week));
                    else for (int k = 1; k <= 4; k++) all.Add(For($"alarm/{a.Id}/{(int)d.DayOfWeek}/{k}", d.AddDays(7 * k), NoticeRepeat.Once) with { Turn = k });
                }
            }
            else if (a.Days == 0) all.Add(For($"alarm/{a.Id}", next, NoticeRepeat.Once));
            else if (a.Days == 0b1111111) all.Add(For($"alarm/{a.Id}/day", next, NoticeRepeat.Day));
            else for (int i = 0; i < 7; i++) if (next.AddDays(i) is var d && a.RepeatsOn(d.DayOfWeek)) all.Add(For($"alarm/{a.Id}/{(int)d.DayOfWeek}", d, NoticeRepeat.Week));
        }
        foreach (var (id, when) in Data.Snoozes)
            if (Find(id) is { } a)
                all.Add(new("snooze/" + id, when, a.Label.Length > 0 ? a.Label : "Alarm", TimeKit.Time(when, Use24h) + " · snoozed") { Kind = KindOf(a), Sound = NoticeSound(a.Sound), Moment = true });
        foreach (var t in Data.Timers.Where(t => t.Running))
            all.Add(new("timer/" + t.Id, t.EndsUtc!.Value.ToLocalTime(), "Timer done", t.Label.Length > 0 ? t.Label : Length(t.DurationSeconds) + " timer") { Kind = "timer", Sound = NoticeSound(t.Sound), Moment = true });
        foreach (var p in Data.Intervals!.Where(p => p.Running))
        {
            var steps = p.All(); int at = p.Now(DateTime.UtcNow).Index; var started = p.StartedUtc!.Value.ToLocalTime();
            for (int i = Math.Max(0, at); at >= 0 && i < steps.Count; i++)
                if (i == steps.Count - 1) all.Add(new($"interval/{p.Id}/end", started.AddSeconds(steps[i].End), p.Name, "All rounds done") { Kind = "interval", Sound = NoticeSound(p.Sound), Moment = true });
                else all.Add(new($"interval/{p.Id}/{i}", started.AddSeconds(steps[i].End), steps[i + 1].Name.Length > 0 ? steps[i + 1].Name : "Next step", $"{Length(steps[i + 1].Seconds)} · {p.Name}, round {steps[i + 1].Round} of {p.Rounds}") { Kind = "interval", Sound = Tones.Step + ".caf", Moment = true, Turn = i - at, Silent = RingsItself });
        }
        int turn = 0;
        foreach (var bed in Data.Sleep.Bedtimes(now, 7)) all.Add(new($"bed/{bed:yyyyMMdd}", bed, "Time to get ready for bed", $"Bedtime at {TimeKit.Time(TimeSpan.FromMinutes(Data.Sleep.Bed), Use24h)}, getting up at {TimeKit.Time(new TimeSpan(Data.Sleep.Wake.Hour, Data.Sleep.Wake.Minute, 0), Use24h)}") { Turn = turn++ });
        return all;
        static string KindOf(Alarm a) => a.Snooze ? "alarm" + (a.SnoozeMinutes is 5 or 10 or 15 ? a.SnoozeMinutes : 9) : "alarm";
    }

    static string[] AlarmIds(Alarm a) => a.Skip is not null && a.Days != 0 ? [.. Notices.Placed.Keys.Where(k => k.StartsWith($"alarm/{a.Id}/"))] : a.Days == 0 ? [$"alarm/{a.Id}"] : a.Days == 0b1111111 ? [$"alarm/{a.Id}/day"] : [.. Enumerable.Range(0, 7).Where(i => (a.Days >> i & 1) != 0).Select(i => $"alarm/{a.Id}/{i}")];

    /// <summary>Hands everything to macOS again (only what changed is sent) and waits for the next thing.</summary>
    public static void Reschedule()
    {
        var now = DateTime.Now;
        Notices.Set(Wanted(now));
        ClockStay.Update();
        if (_next is not { } n || n > now) _last = now; // nothing came due meanwhile, so an alarm just set for an earlier hour isn't late
        Wait();
    }

    public static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1) return t.Minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {t.Minutes} min";
        if (t.Seconds == 0) return $"{(int)t.TotalMinutes} min";
        return t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.Seconds} s";
    }

    // ───────── sounds ─────────

    public static readonly IReadOnlyList<ClockSound> Sounds = [.. Tones.Keys.Select(k => new ClockSound(k, k.StartsWith("Alarm") ? "Alarm " + int.Parse(k[5..]) : "Ring " + int.Parse(k[4..]), Path.Combine(Storage.Resources, k + ".caf")))];

    /// <summary>The sound for a key; a file path plays while Clock is open, and Alarm 1 with it closed.</summary>
    public static ClockSound SoundFor(string key) =>
        Sounds.FirstOrDefault(s => s.Key == key) ?? (File.Exists(key) ? new ClockSound(key, Path.GetFileNameWithoutExtension(key), key) : Sounds[0]);

    static string NoticeSound(string key) => (Sounds.FirstOrDefault(s => s.Key == key) ?? Sounds[0]).Key + ".caf";

    // ───────── keep awake ─────────

    /// <summary>While something is due, macOS mustn't slow Clock's one timer down in the background; and the Mac stays awake if that's wished for.</summary>
    static void Awake()
    {
        bool runs = Data.Stopwatch.Running || Data.Timers.Any(t => t.Running) || Data.Intervals!.Any(p => p.Running);
        Mac.StayUp(!RingsItself ? Mac.Stay.Nothing : Data.KeepAwake && runs ? Mac.Stay.Awake : NextDue(DateTime.Now) is not null ? Mac.Stay.OnTime : Mac.Stay.Nothing, "Alarms and timers");
    }

    /// <summary>For the checks: forgets what's in memory, as if the app had been closed.</summary>
    internal static void Forget() { File_ = NewFile(); }
}

/// <summary>
/// Plays an alarm sound over and over until stopped. If a file can't play, the first alarm sound is used, and failing
/// that the Mac's own beep, again and again: it never stays silent.
/// </summary>
public static class Ringer
{
    static nint _sound;
    static DispatcherTimer? _fallback, _louder;
    static int _generation;

    public static bool Playing { get; private set; }
    /// <summary>For the checks: the file that plays (in the checks nothing is heard).</summary>
    internal static string? Now { get; private set; }

    /// <summary>A short sound that ends by itself (between the steps of an interval); what rings already goes on.</summary>
    public static void Once(string key)
    {
        if (Playing) return;
        Played = key;
        if (Mac.Quiet) return;
        var file = Path.Combine(Storage.Resources, key + ".caf");
        if (!Start(file, false)) Start(Made(file), false);
    }
    /// <summary>For the checks: the last short sound.</summary>
    internal static string? Played { get; set; }

    /// <param name="louder">Begins quietly, at its full loudness after 20 seconds.</param>
    public static void Play(string soundKey, bool louder = false)
    {
        Stop();
        Playing = true;
        Rising = louder;
        var file = ClockApp.SoundFor(soundKey).File;
        Now = file;
        if (Mac.Quiet) return;
        if (Start(file) || Start(Made(file)) || Start(ClockApp.Sounds[0].File))
        {
            if (!louder) return;
            float v = 0.1f;
            Mac.SendF(_sound, Mac.S("setVolume:"), v);
            _louder = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _louder.Tick += (_, _) => { v = Math.Min(1, v + 0.045f); if (_sound != 0) Mac.SendF(_sound, Mac.S("setVolume:"), v); if (v >= 1) _louder?.Stop(); };
            _louder.Start();
            return;
        }
        Log.Warn("Clock: the alarm sound can't play");
        static void Beep() => Mac.Pool(() => { NSBeep(); return 0; });
        Beep();
        _fallback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        _fallback.Tick += (_, _) => Beep();
        _fallback.Start();
    }
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AppKit.framework/AppKit")] static extern void NSBeep();

    /// <summary>Outside the app bundle the sounds aren't there as files: they're made then.</summary>
    static string Made(string file)
    {
        var key = Path.GetFileNameWithoutExtension(file);
        if (!Tones.Keys.Contains(key) && key != Tones.Step) return "";
        var at = Path.Combine(AppHost.DataDir(ClockApp.Info), "Sounds", key + ".wav");
        if (!File.Exists(at)) Storage.Put(at, Tones.Wav(key));
        return at;
    }

    internal static bool Rising { get; private set; }

    static bool Start(string file, bool loop = true) => File.Exists(file) && Mac.Pool(() =>
    {
        Mac.Load("AppKit");
        var s = Mac.Send(Mac.Send(Mac.C("NSSound"), Mac.S("alloc")), Mac.S("initWithContentsOfFile:byReference:"), Mac.Str(file), 1);
        if (s == 0) return false;
        Mac.Send(s, Mac.S("setLoops:"), loop ? 1 : 0);
        if (_sound != 0) { Mac.Send(_sound, Mac.S("stop")); Mac.Send(_sound, Mac.S("release")); }
        if ((byte)Mac.Send(s, Mac.S("play")) == 0) { Mac.Send(s, Mac.S("release")); return false; }
        _sound = s;
        return true;
    });

    public static void Stop()
    {
        _generation++;
        Playing = false;
        Now = null;
        if (_sound != 0) { var s = _sound; _sound = 0; Mac.Pool(() => { Mac.Send(s, Mac.S("stop")); Mac.Send(s, Mac.S("release")); return 0; }); }
        _fallback?.Stop();
        _fallback = null;
        _louder?.Stop();
        _louder = null;
        Rising = false;
    }

    /// <summary>A short preview while choosing a sound (or "Test sound").</summary>
    public static void Preview(string soundKey, double seconds = 4)
    {
        Play(soundKey);
        int mine = _generation;
        DispatcherTimer.RunOnce(() => { if (mine == _generation) Stop(); }, TimeSpan.FromSeconds(seconds));
    }
}
