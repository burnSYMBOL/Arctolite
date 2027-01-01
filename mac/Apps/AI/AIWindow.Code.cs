using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Code mode: a code block's Explain and Fix ask a follow-up about it; Run (Python only) runs it with the Python that's
/// already on this Mac, inside macOS' own sandbox (PythonSandbox), after asking every time, and shows the output and any
/// plots in a sheet. Nothing is ever downloaded for it.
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
            if (PythonSandbox.MacPython() is not { } python)
            {
                if (await Sheets.Confirm("Python isn't on this Mac yet", "Running code uses the Python you have installed, and there isn't one. The official installer is on python.org; run it, then press Run again.", "Open python.org")) Mac.OpenUrl("https://www.python.org/downloads/macos/");
                return;
            }
            if (!await Sheets.Confirm("Run this Python code?",
                    $"It runs with the Python on this Mac, in an empty temporary folder, for at most {PythonSandbox.DefaultTimeout.TotalSeconds:0} seconds. macOS keeps it from going online, from reading your files and from changing anything outside that folder. Still, only run code you've looked at.",
                    "Run")) return;
            var cts = _pythonCts = new CancellationTokenSource();
            Toast("Running…", "Stop", () => cts.Cancel());
            PythonRunResult r;
            try
            {
                var keep = Path.Combine(dataDir, "python", "output");
                r = await Task.Run(() => PythonSandbox.RunAsync(python, code, keep, ct: cts.Token, fenced: true));
            }
            catch (OperationCanceledException) { Toast("Stopped."); return; }
            finally { _pythonCts = null; cts.Dispose(); }
            Toasts.Hide();
            await ShowPythonResult(code, r);
        }
        catch (Exception ex)
        {
            Log.Warn("Run Python: " + ex);
            Toast("Couldn't run the code: " + ex.Message);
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
            var mono = Skin.MonoFont;
            var body = new StackPanel();
            if (r.Output.Length > 0) body.Children.Add(new SelectableTextBlock { SelectionBrush = RichText.Marked, Text = r.Output, FontFamily = mono, FontSize = Skin.Fs(13.5), Foreground = Skin.Text, TextWrapping = TextWrapping.Wrap });
            if (r.Errors.Length > 0) body.Children.Add(new SelectableTextBlock { SelectionBrush = RichText.Marked, Text = r.Errors, FontFamily = mono, FontSize = Skin.Fs(13), Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, r.Output.Length > 0 ? 10 : 0, 0, 0) });
            if (all.Length == 0) body.Children.Add(Ui.Text("(no output)", 14, Skin.SubText));
            foreach (var png in pictures)
                if (ChatUi.FromBytes(png, 900) is { } img)
                    body.Children.Add(new Image { Source = img, MaxHeight = 420, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) });
            s.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(220, ActualHeight * 0.55), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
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

    /// <summary>Asks now (or leaves the question in the box while an answer streams or before setup).</summary>
    void AskNow(string question, bool fresh, bool? web = null)
    {
        if (StillAnswering()) { _input.Text = question; FocusComposer(); return; }
        if (fresh) NewChat();
        if (!_engine.IsInstalled) { _input.Text = question; _ = ShowSetup(); return; }
        Send(question, web);
    }

    static string HostOf(string url) => SourceBadge.Host(url) is { Length: > 0 } h ? h : url;
}
