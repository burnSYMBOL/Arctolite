using System.Diagnostics;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.AI.Tools;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Almanac;
using Avalonia.Input;

// Two parts side by side, each with its own data: pages (the almanac itself, places, reminders, calendar files) and map (the star map).
string[] parts = ["pages", "map"];
if (args.Length < 2)
{
    var root = Path.GetFullPath(args.FirstOrDefault() ?? "/tmp/arctolite-shots/almanac");
    var all = parts.Select(p => { var i = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { Environment.GetCommandLineArgs()[0], Path.Combine(root, p), p }) i.ArgumentList.Add(a); var r = Process.Start(i)!; return (p, r, o: r.StandardOutput.ReadToEndAsync(), e: r.StandardError.ReadToEndAsync()); }).ToList();
    int bad = 0; foreach (var (p, r, o, e) in all) { r.WaitForExit(); foreach (var l in ((await o) + (await e)).Split('\n')) if (l.Length > 0) Console.WriteLine(l.StartsWith("ok") || l.StartsWith("FAIL ") ? l + "  [" + p + "]" : l); bad |= r.ExitCode; }
    return bad;
}
if (args[1] == "map") return MapChecks.Run(args);
return Drive.Run("almanac", args, Arctolite.Program.Window, async d =>
{
    var w = (AlmanacWindow)d.W; d.Is(d.Sees("Where are you?"), "asks for a place at first"); await d.Pic("0-place");
    AlmanacApp.SetPlace("Cincinnati", 39.1031, -84.512); w.Reload(); await d.Pump(2500); d.Is(d.Sees("illuminated"), "today shows the Moon"); d.Is(d.Sees("Sunrise"), "and the Sun"); d.Is(d.Sees("Comes up in the") && d.Sees("Goes down in the"), "and where it rises and sets"); await d.Pic("1-today", 1500);
    await d.Click("Calendar"); d.Is(d.Sees("This month"), "calendar"); await d.Pic("2-calendar", 1200); await d.Key(Key.Right); d.Is(d.Sees("Today"), "right arrow goes to another month");
    await d.Click("Eclipses"); await d.Until(() => d.Sees("greatest at"), 15000); d.Is(d.Sees("Total"), "eclipses are listed"); await d.Pic("3-eclipses"); await d.Click("Visible here"); await d.Pump(3000); d.Is(!d.Sees("Not visible from"), "the filter hides eclipses you can't see");
    await d.Click("Sky"); await d.Until(() => d.Sees("METEOR SHOWERS"), 15000); d.Is(d.Sees("Full moons") || d.Sees("FULL MOONS"), "sky"); await d.Pic("4-sky");
    await d.Click("Almanac settings"); await d.Pic("5-menu"); d.Is(d.Named("Settings…") is not null, "menu has settings"); await d.Click("Settings…"); await d.Pic("6-settings"); d.Is(d.Sees("created by burnSYMBOL.com"), "credit"); await d.Click("Light"); await d.Click("Done"); await d.Click("Today", settle: 1500); await d.Pic("7-light", 1500); d.Is(w.P.IsLight, "light look");
    // Saving fails: the window says so, once, not only the log.
    string? said = null; AppWindow.Failed = m => said = m; AppHost.ForgetTold(); var app = new ArctoliteAppInfo("NoRoom", "NoRoom", "", ""); var no = AppHost.DataDir(app); Directory.CreateDirectory(no); File.SetUnixFileMode(no, UnixFileMode.UserRead | UnixFileMode.UserExecute);
    try { AppHost.Save(app, 1); await d.Pump(200); d.Is(said?.Contains("couldn't be saved") == true || d.Sees("couldn't be saved"), "a failed save is told", said); said = null; AppHost.Save(app, 2); await d.Pump(200); d.Is(said is null, "not again and again"); } finally { File.SetUnixFileMode(no, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }

    await Pages.Run(d);
});
