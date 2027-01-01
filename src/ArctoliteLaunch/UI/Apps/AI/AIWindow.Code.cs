using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Code mode: a code block's Explain and Fix ask a follow-up about it; Run (Python only) runs it with the official
/// Python embeddable package (PythonSandbox), after asking every time, and shows the output and any plots in a sheet.
/// </summary>
internal sealed partial class AIWindow
{
    CancellationTokenSource? _pythonCts;

    void OnCodeAction(string language, string code, CodeAction what)
    {
        switch (what)
        {
            case CodeAction.Explain: AskNow(CodePrompts.Explain(language, code), fresh: false, web: false); break;
            case CodeAction.Fix: AskNow(CodePrompts.Fix(language, code, null), fresh: false, web: false); break;
            case CodeAction.Run: _ = RunPython(code); break;
        }
    }

    async Task RunPython(string code)
    {
        if (Sheets.IsOpen || _pythonCts is not null) return;
        try
        {
            var dataDir = AppHost.DataDir(AIApp.Info);
            if (!PythonSandbox.IsInstalled(dataDir) && !await SetUpPython(dataDir)) return;
            if (!await Sheets.Confirm("Run this Python code?",
                    $"It runs on this PC as a separate program, in an empty temporary folder, for at most {PythonSandbox.DefaultTimeout.TotalSeconds:0} seconds, with network access blocked. " +
                    "This is a best-effort sandbox, not a security boundary: like any program you run, the code could still read or change your files. Only run code you've read and trust.",
                    "Run")) return;
            var cts = _pythonCts = new CancellationTokenSource();
            Toast("Running…", "Stop", () => cts.Cancel());
            PythonRunResult r;
            try
            {
                var keep = Path.Combine(dataDir, "python", "output");
                r = await Task.Run(() => PythonSandbox.RunAsync(PythonSandbox.PythonExe(dataDir), code, keep, ct: cts.Token));
            }
            catch (OperationCanceledException) { Toast("Stopped."); return; }
            finally { _pythonCts = null; cts.Dispose(); }
            await ShowPythonResult(code, r);
        }
        catch (Exception ex)
        {
            Log.Warn("Run Python: " + ex);
            Toast("Couldn't run the code: " + ex.Message);
        }
    }

    /// <summary>Asks to download Python (pinned, verified) and does. False when the user said no or it failed.</summary>
    async Task<bool> SetUpPython(string dataDir)
    {
        if (PythonSandbox.Package is not { } pkg) { Toast("Running code needs Windows on an x64 or ARM64 PC."); return false; }
        if (AIApp.Settings.Offline) { Toast("Arctolite AI is offline: Python can't be downloaded. Turn off Offline in Privacy first."); return false; }
        if (!await Sheets.Confirm("Set up Python to run code?",
                $"Arctolite AI will download the official Python {PythonSandbox.Version} embeddable package from python.org ({pkg.Size / 1e6:F1} MB, checked against its pinned SHA-256) into its own folder. " +
                "It doesn't change anything else on this PC and can be removed by deleting that folder. Code is only ever run after you confirm.",
                "Download")) return false;
        Toast($"Downloading Python {PythonSandbox.Version}…");
        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
            await PythonSandbox.InstallAsync(http, dataDir, null, CancellationToken.None);
            Toast("Python is ready.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Python setup: " + ex);
            Toast("Python couldn't be set up: " + ex.Message);
            return false;
        }
    }

    async Task ShowPythonResult(string code, PythonRunResult r)
    {
        var pictures = await Task.Run(() => r.Images.Select(p => { try { return File.ReadAllBytes(p); } catch { return null; } }).OfType<byte[]>().ToList());
        var subtitle = r.TimedOut ? $"Stopped after {PythonSandbox.DefaultTimeout.TotalSeconds:0} seconds (the time limit)."
            : r.ExitCode != 0 ? $"Ended with an error (exit code {r.ExitCode}) after {r.Took.TotalSeconds:0.0} s."
            : $"Finished in {r.Took.TotalSeconds:0.0} s.";
        var all = (r.Output + (r.Errors.Length > 0 ? (r.Output.Length > 0 ? "\n" : "") + r.Errors : "")).Trim();
        var fix = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Python output", subtitle));
            var mono = new FontFamily("Cascadia Mono, Cascadia Code, Consolas, Courier New");
            var body = new StackPanel();
            if (r.Output.Length > 0) body.Children.Add(new TextBlock { Text = r.Output, FontFamily = mono, FontSize = Theme.Fs(13.5), Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap });
            if (r.Errors.Length > 0) body.Children.Add(new TextBlock { Text = r.Errors, FontFamily = mono, FontSize = Theme.Fs(13), Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, r.Output.Length > 0 ? 10 : 0, 0, 0) });
            if (all.Length == 0) body.Children.Add(Ui.Text("(no output)", 14, Theme.SubText));
            foreach (var png in pictures)
                if (ChatUi.FromBytes(png, 900) is { } img)
                    body.Children.Add(new Image { Source = img, MaxHeight = 420, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) });
            s.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(220, ActualHeight * 0.55), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.Both, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            var copy = new GlassButton(Glyph.Copy, "Copy output");
            copy.Click += () => Copy(all, "Copied");
            var close = new GlassButton(null, "Done", accent: r.Ok);
            close.Click += () => done(false);
            if (!r.Ok && r.Errors.Length > 0)
            {
                var ask = new GlassButton(Glyph.Repair, "Fix with AI", accent: true);
                ask.Click += () => done(true);
                s.Children.Add(SheetHost.Buttons(copy, close, ask));
            }
            else s.Children.Add(SheetHost.Buttons(copy, close));
            return s;
        }, 720);
        if (fix == true) AskNow(CodePrompts.Fix("python", code, r.Errors), fresh: false, web: false);
    }
}
