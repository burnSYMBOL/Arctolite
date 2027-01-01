using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Screen translation: you pick a part of the screen with macOS' own crosshair (as with ⇧⌘4; Space takes a window),
/// and its text is read and shown translated over it. Only ever after a click; the picture is deleted once it's read.
/// </summary>
static partial class ScreenTranslate
{
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [LibraryImport(CG)] private static partial byte CGPreflightScreenCaptureAccess();
    [LibraryImport(CG)] private static partial byte CGRequestScreenCaptureAccess();
    /// <summary>For the checks: a picture instead of the screen (null: cancelled), and whether macOS allows it.</summary>
    internal static Func<string?>? StandIn; internal static bool StandInAllowed = true;
    static bool _running;

    static bool Allowed() => StandIn is not null ? StandInAllowed : !Mac.Quiet && (CGPreflightScreenCaptureAccess() != 0 || CGRequestScreenCaptureAccess() != 0);

    /// <summary>Lets you pick a part of the screen and opens its translation. The windows of Translate step aside meanwhile.</summary>
    public static async Task Start(TranslateWindow main)
    {
        if (_running) return;
        _running = true;
        try
        {
            if (!Allowed())
            {
                if (await main.Ask("Translate may not see the screen yet", "To read a part of the screen you pick, macOS wants Arctolite Translate switched on under Privacy & Security › Screen & System Audio Recording. Afterwards quit and open Translate again. You can also take a screenshot with ⇧⌘4 and open or paste it here.", "Open System Settings", cancel: "Not now"))
                    Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture");
                return;
            }
            string? file = null;
            try
            {
                if (StandIn is { } s) file = s();
                else
                {
                    main.Hide();
                    try { await Task.Delay(250); file = await Capture(); }
                    finally { main.Show(); main.Activate(); }
                }
                if (file is null) return;
                var p = await Task.Run(() => TranslatePicture.From(file));
                main.ShowPicture(p, "Screen");
            }
            catch (Exception ex) { Log.Warn("Translate screen: " + ex.GetType().Name); main.Toast("The screen couldn't be read: " + ex.Message); }
            finally { if (StandIn is null && file is not null) try { File.Delete(file); } catch (IOException) { } }
        }
        finally { _running = false; }
    }

    static async Task<string?> Capture()
    {
        var file = Path.Combine(Path.GetTempPath(), "arctolite-translate-" + Guid.NewGuid().ToString("N")[..8] + ".png"); var i = new ProcessStartInfo("/usr/sbin/screencapture") { UseShellExecute = false };
        foreach (var a in new[] { "-i", "-x", file }) i.ArgumentList.Add(a);
        using var p = Process.Start(i) ?? throw new IOException("macOS' screen capture didn't start.");
        await p.WaitForExitAsync();
        return File.Exists(file) ? file : null; // Esc: no file
    }

    /// <summary>A picture file instead of the screen (a screenshot you already have).</summary>
    public static async Task OpenPicture(TranslateWindow main, string path)
    {
        try { main.ShowPicture(await Task.Run(() => TranslatePicture.From(path)), Path.GetFileName(path)); }
        catch (Exception ex) { Log.Warn("Translate picture: " + ex.GetType().Name); main.Toast("Couldn't open that picture: " + ex.Message); }
    }
}

/// <summary>The picked part of the screen (or a picture) with its text translated over it, and the text to copy.</summary>
sealed class ScreenTranslateWindow : AppWindow
{
    readonly TranslatePicture _source;
    readonly TranslatedPicture _view = new();
    readonly TranslateRunner _runner = new();
    readonly TextBlock _status;
    readonly GlassButton _toggle, _toButton;
    List<OcrBlock> _blocks = [];
    string[] _translations = [];
    bool _showing = true, _closed;
    int _run;
    internal string Status => _status.Text ?? ""; internal IReadOnlyList<string> Translations => _translations;

    public ScreenTranslateWindow(TranslateWindow main, TranslatePicture picture, string what) : base(TranslateApp.Info, TranslateApp.Settings.Look,
        Math.Clamp(picture.Shown.PixelSize.Width / main.RenderScaling + 60, 700, 1300), Math.Clamp(picture.Shown.PixelSize.Height / main.RenderScaling + 150, 420, 900), place: "")
    {
        _source = picture;
        Title = "Translate · " + what;
        SetSubtitle(what);
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _view.SetPicture(picture.Shown, picture.Shown.PixelSize.Width, picture.Shown.PixelSize.Height);
        _view.Margin = new Thickness(16, 0, 16, 0);
        AutomationProperties.SetName(_view, "The picture with its translation");
        Body.Children.Add(_view);

        _status = Text("Reading the text…", 14, sub: true, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(10, 0, 12, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _toggle = new GlassButton(Glyph.View, "Original") { Height = 40, Margin = new Thickness(4) };
        _toggle.Click += () =>
        {
            _showing = !_showing;
            _view.ShowTranslations = _showing;
            if (_showing) _view.SetBoxes(_blocks, _translations); else _view.ClearBoxes();
            _toggle.Text = _showing ? "Original" : "Translation";
        };
        _toButton = new GlassButton(Glyph.Globe, "") { Height = 40, Margin = new Thickness(4) };
        _toButton.Click += async () => { if (await TranslateRunner.PickTarget(Sheets)) { UpdateTo(); await Run(); } };
        var text = new GlassButton(Glyph.Document, "Text", accent: true) { Height = 40, Margin = new Thickness(4) };
        text.Click += () => { if (_blocks.Count == 0) Toast("No text read yet"); else _ = TranslateTextSheet.Show(Sheets, string.Join("\n\n", _blocks.Select(b => b.Text)), string.Join("\n\n", _translations), t => { main.Activate(); main.TranslateText(t); }); };
        var again = new GlassButton("sf:rectangle.dashed", "New region") { Height = 40, Margin = new Thickness(4) };
        again.Click += () => { Close(); _ = ScreenTranslate.Start(main); };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { again, _toButton, _toggle, text }) right.Children.Add(b);
        var bar = new DockPanel { Margin = new Thickness(10, 8, 10, 10) };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(_status);
        Grid.SetRow(bar, 1);
        Body.Children.Add(bar);
        UpdateTo();
        Opened += async (_, _) => await Run();
        Closed += (_, _) => { _closed = true; _runner.Dispose(); _view.SetPicture(null, 1, 1); picture.Shown.Dispose(); };
    }

    void UpdateTo() => _toButton.Text = "To " + TranslateLanguages.Name(TranslateApp.Settings.To);

    async Task Run()
    {
        int run = ++_run;
        _status.Text = "Reading the text…";
        try
        {
            var (lines, noSpaces) = await TranslateOcr.ReadAsync(_source, TranslateApp.Settings.From);
            if (_closed || run != _run) return;
            _translations = [];
            _blocks = OcrLayout.Group(lines, noSpaces);
            _view.ClearBoxes();
            if (_blocks.Count == 0) { _status.Text = "No text found there."; return; }
            _status.Text = "Translating…";
            var (result, src, to) = await _runner.TranslateAsync(_blocks.Select(b => b.Text).ToList(), null, CancellationToken.None);
            if (_closed || run != _run) return;
            _translations = result;
            if (_showing) _view.SetBoxes(_blocks, _translations);
            _status.Text = src == to ? "This is already " + TranslateLanguages.Name(to) + "." : $"{TranslateLanguages.Name(src)} → {TranslateLanguages.Name(to)} · {_blocks.Count} block{(_blocks.Count == 1 ? "" : "s")} of text";
        }
        catch (Exception) when (_closed) { }
        catch (TranslateEngineException ex) { _status.Text = ex.Message; }
        catch (Exception ex)
        {
            Log.Warn("Translate screen: " + ex.GetType().Name);
            _status.Text = "Couldn't translate that: " + ex.Message;
        }
    }
}
