using Arctolite.Checks;
using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Clock;

if (args.Length < 2) return Drive.Parts(args, "clock", "basics", "more");
if (args[1] == "more") return MoreChecks.Run(args);
string? tone = null;
return Drive.Run("clock", args, Arctolite.Program.Window, async d =>
{
    ClockWindow w() => (ClockWindow)d.W; ClockData D() => ClockApp.Data; void Again() { ClockApp.Forget(); Notices.TestRestart(); }
    d.Is(d.Sees("New York") && d.Sees("Tokyo"), "three cities to begin with"); d.Is(ClockApp.Waiting is null && Mac.Staying == Mac.Stay.Nothing && Notices.TestAsked == 0, "nothing set: nothing waits, nobody is asked"); await d.Pic("1-world");
    await d.Key(Key.N, RawInputModifiers.Meta); await d.Type("sydney"); await d.Pic("2-add-city"); await d.Key(Key.Enter); d.Is(d.Sees("Sydney"), "⌘N, a search and Return add a city"); await d.Click("Clock settings"); await d.Click("Analog world clocks"); await d.Pic("3-analog"); d.Is(w().Beating, "second hands move while they can be seen");
    w().Sight.Pretend(true); d.Is(!w().Beating, "nothing redraws while the window is covered"); w().Sight.Pretend(false); d.Is(w().Beating, "and it goes on when it's seen again");
    await d.Click("Edit"); await d.Pic("4-edit"); await d.Click("Remove Sydney"); d.Is(D().Cities.Count == 3 && d.Toast == "Sydney removed", "a city can be removed"); await d.Click("Done");

    // Alarms.
    await d.Key(Key.D2); d.Is(d.Sees("No alarms"), "no alarms yet"); await d.Pic("5-no-alarms"); await d.Click("Add an alarm"); await d.Pic("6-alarm"); await d.Click(d.All<GlassButton>(b => b.Bounds.Height > 90).First()); await d.Pic("7-time"); await d.Click(":45"); await d.Click("Done");
    foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Wednesday }) await d.Click("Repeat on " + System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day)); await d.Click("Sound"); await d.Pic("8-sounds"); await d.Reach("Ring 3"); d.Is(Ringer.Now?.EndsWith("Ring03.caf") == true, "a sound is previewed", Ringer.Now); await d.Reach("Done"); d.Is(!Ringer.Playing, "and stops"); await d.Reach("Save");
    d.Is(Notices.TestAsked == 1, "the first alarm asks for permission"); d.Is(D().Alarms is [{ Minute: 45, Days: 10, Sound: "Ring03" }] && Notices.Placed.Count == 2 && Notices.Placed.Values.All(n => n is { Repeat: NoticeRepeat.Week, Kind: "alarm9", Sound: "Ring03.caf" }), "macOS has it once for each of its days, for good", string.Join(" ", Notices.Placed.Values)); d.Is(ClockApp.Waiting is not null && Mac.Staying == Mac.Stay.OnTime, "one timer waits for it"); await d.Pic("9-alarms");
    // One that's due in a few seconds rings in the window.
    var soon = DateTime.Now.AddSeconds(3); var once = new Alarm { Label = "Tea", Hour = soon.Hour, Minute = soon.Minute, OnceFor = soon, Sound = "Alarm04" }; D().Alarms.Add(once); ClockApp.Save(); ClockApp.Reschedule(); d.Is(Notices.Placed.ContainsKey("alarm/" + once.Id) , "a one-time alarm is handed over too");
    await d.Until(() => w().IsRinging, 6000); double late = (DateTime.Now - soon).TotalSeconds; d.Is(w().IsRinging && late is > -0.05 and < 0.6, "it rings on time", $"{late:0.00} s"); d.Is(!Notices.Placed.ContainsKey("alarm/" + once.Id) && Ringer.Now?.EndsWith("Alarm04.caf") == true, "macOS doesn't ring as well"); await d.Pic("10-ringing"); await d.Click("Snooze 9 min"); d.Is(!w().IsRinging && !Ringer.Playing && Notices.Placed.TryGetValue("snooze/" + once.Id, out var sn) && Math.Abs((sn.At - DateTime.Now).TotalMinutes - 9) < 0.1, "Snooze: again in nine minutes"); d.Is(!once.Enabled && d.Sees("snoozed until"), "and the alarm itself is switched off");
    // Many in a row: none may slip through between two looks.
    int rang = 0; for (int i = 0; i < 12; i++) { var q = new CountdownTimer { DurationSeconds = 0.25 }; q.Start(DateTime.UtcNow); D().Timers.Add(q); ClockApp.Reschedule(); if (await d.Until(() => w().IsRinging, 1500)) rang++; await d.Key(Key.Escape); D().Timers.Remove(q); } d.Is(rang == 12, "twelve short timers all ring", rang + "");
    // The Mac slept through it.
    D().Snoozes[once.Id] = DateTime.Now.AddMilliseconds(400); await Task.Delay(600); Mac.PretendWoke(); await d.Pump(100); d.Is(w().IsRinging, "one missed in a short sleep rings when the Mac wakes"); await d.Key(Key.Escape); d.Is(!w().IsRinging && !Ringer.Playing, "Esc stops it");
    // Buttons on macOS' notification.
    Notices.Answer("alarm/" + once.Id, "snooze"); d.Is(D().Snoozes.ContainsKey(once.Id), "Snooze on the notification"); Notices.Answer("timer/none", ""); await d.Pump(100); d.Is(d.Sees("Start a timer"), "a click on a timer's notification opens Timers"); D().Snoozes.Clear();
    Notices.TestLeave(NoticeLeave.Refused); await d.Key(Key.D2); d.Is(d.Sees("Notifications are off for Clock"), "says so when notifications are refused"); await d.Pic("11-refused"); Notices.TestLeave(NoticeLeave.Allowed); await d.Pump(200);
    await d.Click(d.All<Arctolite.UI.ToggleSwitch>().Last()); d.Is(!Notices.Placed.Keys.Any(k => k.StartsWith("alarm/")), "an alarm switched off is taken back"); await d.Click(d.All<Arctolite.UI.ToggleSwitch>().Last()); await d.Click("Edit"); await d.Click("Delete alarm"); int left = D().Alarms.Count; await d.Click("Undo"); d.Is(left == 1 && D().Alarms.Count == 2, "deleted, and back with Undo"); await d.Click("Done");
    foreach (int i in Enumerable.Range(0, 70)) D().Alarms.Add(new Alarm { Id = "many" + i, Hour = i % 24, Minute = i % 60, Days = i % 2 == 0 ? 127 : 0 }); ClockApp.Save(); ClockApp.Reschedule(); d.Is(Notices.Placed.Count == Notices.Most, "never more than macOS keeps", Notices.Placed.Count + ""); await d.Pump(200); D().Alarms.RemoveAll(a => a.Id.StartsWith("many")); ClockApp.Save(); ClockApp.Reschedule();

    // Stopwatch.
    await d.Key(Key.D3); d.Is(!w().Beating, "a stopped stopwatch draws nothing"); await d.Key(Key.Space); await d.Pump(500); await d.Key(Key.L); await d.Pump(200); await d.Key(Key.L); await d.Pump(300); d.Is(w().Beating && d.Sees("Lap 2") && D().Stopwatch.LapMarks.Count == 2, "Space starts it, L laps"); await d.Pic("12-stopwatch"); var before = D().Stopwatch.Elapsed(DateTime.UtcNow);
    await d.Reopen(Again); d.Is(D().Stopwatch.Running && D().Stopwatch.Elapsed(DateTime.UtcNow) > before && d.Sees("Lap 3"), "it kept running while Clock was closed"); await d.Key(Key.Space); d.Is(!w().Beating, "stopped"); await d.Key(Key.L); d.Is(D().Stopwatch.LapMarks.Count == 0, "and reset");

    // Timers.
    await d.Key(Key.D4); await d.Pic("13-timers"); await d.Click("5 min"); d.Is(D().Timers.Count == 1 && Notices.Placed.Values.Any(n => n is { Kind: "timer", Moment: true } && Math.Abs((n.At - DateTime.Now).TotalSeconds - 300) < 2), "a preset starts a timer, macOS knows its end"); await d.Click("New timer"); await d.Click("More hours"); await d.Pic("14-custom"); await d.Click("Start"); d.Is(d.Sees("1:10:00") || d.Sees("1:09:59"), "a custom one"); await d.Pic("15-running");
    await d.Click("Pause"); d.Is(D().Timers.Count(t => t.Paused) == 1 && Notices.Placed.Keys.Count(k => k.StartsWith("timer/")) == 1, "a paused timer isn't due"); await d.Click("Resume");
    var fast = new CountdownTimer { DurationSeconds = 2, Label = "Eggs" }; fast.Start(DateTime.UtcNow); D().Timers.Add(fast); ClockApp.Save(); ClockApp.Reschedule(); await d.Until(() => w().IsRinging, 4000); d.Is(d.Sees("Eggs") && d.Sees("Timer done") && !Notices.Placed.ContainsKey("timer/" + fast.Id), "a finished timer rings in the window only"); await d.Pic("16-timer-done"); await d.Click("Repeat"); d.Is(fast.Running, "Repeat"); fast.Reset(); D().Timers.Remove(fast); ClockApp.Save();
    Linger.Ending = true; d.W.Close(); await d.Pump(100); Linger.Ending = false; d.Is(Notices.Placed.Keys.Count(k => k.StartsWith("timer/")) == 2 && ClockApp.Waiting is null && Mac.Staying == Mac.Stay.Nothing, "closed, everything is macOS'");
    await d.Reopen(Again); d.Is(D().Timers.Count(t => t.Running) == 2 && Notices.Placed.Count >= 2, "timers and alarms survive a restart");

    // Settings, looks, a small window.
    await d.Click("Clock settings"); await d.Click("Settings…"); await d.Pic("17-settings"); await d.Click("Dark"); await d.Click("Done"); await d.Pic("18-dark-timers"); d.Is(d.Small() == "", "a finger can hit everything on Timers", d.Small()); D().Look = Arctolite.UI.Apps.AppLook.Oled; w().SetLook(D().Look); await d.Key(Key.D2); d.Is(d.Small() == "", "and on Alarms", d.Small()); await d.Pic("18-oled"); await d.Key(Key.D4); d.W.Width = 700; d.W.Height = 520; await d.Pic("19-small-timers"); await d.Key(Key.D3); await d.Key(Key.Space); await d.Pump(300); await d.Pic("20-small-stopwatch"); await d.Key(Key.Space); await d.Key(Key.D2); await d.Pic("21-small-alarms"); await d.Click("Add an alarm"); await d.Pic("22-small-edit"); await d.Key(Key.Escape); await d.Key(Key.D1); await d.Pic("23-small-world");
    D().Cities.Clear(); ClockApp.Save(); await d.Pic("24-empty"); tone = null; foreach (var k in Tones.Keys) { var b = Tones.Wav(k); double s = (b.Length - 44) / 2 / 22050.0; if (s is < 24 or > 29.9) tone = k + " " + s; } d.Is(tone is null, "every sound is under macOS' 30 seconds", tone);
}, null, 980, 720);
