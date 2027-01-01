using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Clock;

namespace Arctolite;

static class Program
{
    internal static Window Window() => ClockApp.Open();
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--make-sounds", var folder]) return Tones.Make(folder);
        if (args is ["--self-test"]) return SelfTest.Run();
        MacApp.Settings = () => ClockApp.Window?.ShowSettings(); MacApp.Menus = m => ClockApp.Window?.Bar.Fill(m); MacApp.Reopened = () => ClockApp.Window?.BringForward();
        Notices.Start(ClockApp.Kinds); int code = MacApp.Run("clock", args, Window); Notices.Finish(); return code;
    }
}

/// <summary>The packaged (trimmed) program without a window: settings survive, macOS' notification classes are there, the sounds can be loaded (none is played). Needs ARCTOLITE_HOME.</summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 }) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        ClockApp.Data.Alarms.Add(new Alarm { Hour = 6, Days = 62, Sound = "Ring03" }); ClockApp.Data.Timers.Add(new CountdownTimer { DurationSeconds = 60 }); ClockApp.Data.Snoozes["x"] = DateTime.Now.AddHours(1); ClockApp.Data.Stopwatch.LapMarks.Add(1.5); ClockApp.Data.Presets.Add(new() { Name = "Tea" }); ClockApp.Data.Sleep.Bed = 1320; ClockApp.SaveQuietly();
        var d = AppHost.Load<ClockData>(ClockApp.Info, "clock.json"); bool files = d.Alarms is [{ Hour: 6, Days: 62, Sound: "Ring03" }] && d.Timers.Count == 1 && d.Snoozes.Count == 1 && d.Stopwatch.LapMarks is [1.5] && d.Cities.Count == 3 && d.Intervals is [{ Steps: [{ Seconds: 1500 }, _] }, ..] && d.Presets is [{ Name: "Tea" }] && d.Sleep is { Bed: 1320, Wake.Hour: 7 };
        int sounds = Mac.Pool(() => { Mac.Load("AppKit"); int n = 0; foreach (var s in ClockApp.Sounds) { var o = Mac.Send(Mac.Send(Mac.C("NSSound"), Mac.S("alloc")), Mac.S("initWithContentsOfFile:byReference:"), Mac.Str(s.File), 1); if (o == 0) continue; double len = Mac.SendGetD(o, Mac.S("duration")); if (len is > 20 and < 30) n++; else Console.WriteLine($"{s.Name}: {len} s"); Mac.Send(o, Mac.S("release")); } return n; });
        bool step = File.Exists(Path.Combine(Storage.Resources, "Step.caf")); bool notices = Notices.Check(), zones = Cities.All.All(c => c.TimeZone() is not null); Console.WriteLine($"step sound {step}, files {files}, sounds {sounds} of 20, notifications {notices}, time zones {zones}"); return step && files && sounds == 20 && notices && zones ? 0 : 1;
    }
}
