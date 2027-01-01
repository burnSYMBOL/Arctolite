using System.Diagnostics;
using Arctolite.Services;
using Arctolite.UI;
using Avalonia.Headless;

namespace Arctolite.Checks;

/// <summary>
/// Drives one app's window off-screen. Settings go to a temporary folder, nothing opens, speaks or is trashed.
/// <code>static int Main(string[] a) => Drive.Run("almanac", a, Program.Window, async d => { await d.Pic("1-today"); d.Is(…); });</code>
/// </summary>
public sealed class Drive
{
    public Window W { get; private set; } = null!; public string Dir { get; private set; } = ""; int _bad, _all; readonly Stopwatch _t = Stopwatch.StartNew();
    public UI.Apps.AppWindow App => (UI.Apps.AppWindow)W;
    /// <param name="before">Runs after the temporary folder is set and before the window is made (write settings or test files here).</param>
    /// <summary>Runs an app's parts as programs of their own, two at a time: each starts with fresh data, whatever the others left behind.</summary>
    public static int Parts(string[] args, string name, params string[] parts)
    {
        var root = Path.GetFullPath(args.FirstOrDefault() ?? "/tmp/arctolite-shots/" + name); int bad = 0;
        Parallel.ForEach(parts, new ParallelOptions { MaxDegreeOfParallelism = 2 }, p =>
        {
            var i = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { Environment.GetCommandLineArgs()[0], Path.Combine(root, p), p }) i.ArgumentList.Add(a);
            using var r = Process.Start(i)!; var o = r.StandardOutput.ReadToEndAsync(); var e = r.StandardError.ReadToEndAsync(); bool hung = !r.WaitForExit(240_000); if (hung) r.Kill(true); r.WaitForExit();
            lock (parts) { if (hung) Console.WriteLine($"FAIL it hung  [{p}]"); foreach (var l in (o.Result + e.Result).Split('\n')) if (l.Length > 0) Console.WriteLine(l.StartsWith("ok") || l.StartsWith("FAIL ") ? $"{l}  [{p}]" : l); if (hung || r.ExitCode != 0) bad = 1; }
        });
        return bad;
    }
    public static int Run(string key, string[] args, Func<Window> window, Func<Drive, Task> checks, Action<Drive>? before = null, double width = 1180, double height = 800)
    {
        var d = new Drive { Dir = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "arctolite-shots", key)) }; if (Directory.Exists(d.Dir)) Directory.Delete(d.Dir, true); Directory.CreateDirectory(d.Dir);
        Storage.AppsRoot = Path.Combine(d.Dir, "home"); Directory.CreateDirectory(Storage.AppsRoot); MacApp.Headless = true; Mac.Quiet = true; MacApp.Setup(key, window); before?.Invoke(d); int code = 1;
        AppBuilder.Configure<ArctoliteApplication>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
        var done = new CancellationTokenSource(); Dispatcher.UIThread.UnhandledException += (_, e) => { Console.WriteLine("FAIL error on screen: " + e.Exception); d._bad++; e.Handled = true; };
        Dispatcher.UIThread.Post(async () => { try { d.W = MacApp.Make(); d.W.Width = width; d.W.Height = height; d.W.Show(); await d.Pump(300); MacApp.Up(); await checks(d); code = d._bad == 0 ? 0 : 1; } catch (Exception e) { Console.WriteLine("FAIL " + e); } finally { Console.WriteLine($"{(code == 0 ? "PASSED" : "FAILED")}: {d._all - d._bad} of {d._all} checks, {d._t.Elapsed.TotalSeconds:0.0} s, pictures in {d.Dir}"); done.Cancel(); } });
        Dispatcher.UIThread.MainLoop(done.Token); Environment.Exit(code); return code;
    }
    /// <summary>Closes the window and opens a new one, as if the app had been started again (<paramref name="between"/>: forget what's in memory).</summary>
    public async Task Reopen(Action? between = null) { double w = W.Width, h = W.Height; Linger.Ending = true; W.Close(); await Pump(150); Linger.Ending = false; between?.Invoke(); W = MacApp.Make(); W.Width = w; W.Height = h; W.Show(); await Pump(300); MacApp.Up(); }
    /// <summary>The same steps in another window.</summary>
    public async Task In(Window w, Func<Task> f) { var was = W; W = w; try { await f(); } finally { W = was; } }
    public void Is(bool ok, string what, string? why = null) { _all++; if (!ok) _bad++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(why is null ? "" : " (" + why + ")")}"); }
    /// <summary>Lets the window work for a while.</summary>
    public async Task Pump(int ms = 120) { for (int t = 0; t <= ms; t += 20) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); WebPane.Pump(); await Task.Delay(20); } }
    public async Task<bool> Until(Func<bool> ready, int ms = 5000) { var s = Stopwatch.StartNew(); while (!ready() && s.ElapsedMilliseconds < ms) await Pump(40); return ready(); }
    /// <summary>Takes a picture (after letting things settle) and returns its path.</summary>
    public async Task<string> Pic(string name, int settle = 350) { await Pump(settle); var p = Path.Combine(Dir, name + ".png"); using var f = W.CaptureRenderedFrame(); f?.Save(p); return p; }
    public IEnumerable<T> All<T>(Func<T, bool>? f = null) where T : Control => W.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible && (f is null || f(c)));
    /// <summary>Every text on screen, one per line.</summary>
    public string Texts => string.Join('\n', All<TextBlock>(t => t is not IconBlock).Select(t => t.Text ?? t.Inlines?.Text ?? "").Where(s => s.Length > 0));
    public bool Sees(string text) => Texts.Contains(text, StringComparison.OrdinalIgnoreCase);
    /// <summary>The control a person would call this: its accessible name, else a text on it.</summary>
    public Control? Named(string name) => All<Control>(c => AutomationProperties.GetName(c) == name).LastOrDefault() ?? All<TextBlock>(t => t.Text == name).LastOrDefault();
    /// <summary>The same click, after scrolling to it.</summary>
    public async Task<bool> Reach(string name, MouseButton b = MouseButton.Left) { if (Named(name) is { } c) { c.BringIntoView(); await Pump(80); } return await Click(name, b); }
    /// <summary>A real click in the middle of a control (or on a named one). Checks that it is there.</summary>
    public async Task<bool> Click(string name, MouseButton b = MouseButton.Left, int settle = 200) { if (Named(name) is not { } c) { Is(false, $"there is \"{name}\" to click"); return false; } await Click(c, b, settle); return true; }
    public Task Click(Control c, MouseButton b = MouseButton.Left, int settle = 200) => ClickAt(c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), W) ?? default, b, settle);
    public async Task ClickAt(Point p, MouseButton b = MouseButton.Left, int settle = 200, int times = 1) { W.MouseMove(p); for (int i = 0; i < times; i++) { W.MouseDown(p, b); W.MouseUp(p, b); } await Pump(settle); }
    public async Task Drag(Point a, Point b, int steps = 8) { W.MouseMove(a); W.MouseDown(a, MouseButton.Left); for (int i = 1; i <= steps; i++) { W.MouseMove(a + (b - a) * i / steps); await Pump(15); } W.MouseUp(b, MouseButton.Left); await Pump(150); }
    /// <summary>Buttons a finger couldn't hit well: smaller than 36 points (room around them counts if it's part of the button).</summary>
    public string Small(double least = 36) => string.Join(", ", All<GlassButton>(b => b.Bounds.Height < least || b.Bounds.Width < least).Select(b => $"{AutomationProperties.GetName(b)} {b.Bounds.Width:0}×{b.Bounds.Height:0}").Distinct());
    public async Task Key(Key k, RawInputModifiers m = RawInputModifiers.None) { W.KeyPress(k, m, PhysicalKey.None, null); W.KeyRelease(k, m, PhysicalKey.None, null); await Pump(150); }
    public async Task Type(string text) { W.KeyTextInput(text); await Pump(120); }
    public async Task Scroll(Control c, double by) { W.MouseWheel(c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), W) ?? default, new Vector(0, by)); await Pump(200); }
    public string? Toast => App.ToastLayer.Last;
}
