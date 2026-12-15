using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Speech;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Voices;

/// <summary>
/// The first time anything is read aloud in a language (Arctolite AI's read-aloud and voice chat, the quick-ask bar,
/// Bible, Translate) and no natural voice for it is on this PC: a friendly question offering the recommended voice,
/// with a sample to play first and its size — Download, Use Windows voice, or Not now. "Use Windows voice" and
/// "Not now" are remembered per language (shared by every app), so it's asked once. Shown on the app's sheet host,
/// or in a small window of its own when there's none (the quick-ask bar).
/// </summary>
internal static class VoiceFirstUse
{
    static bool _open;

    /// <summary>Asks when it should, and returns once it's answered (after the download, if that was chosen).</summary>
    public static async Task AskAsync(SheetHost? sheets, string language)
    {
        if (_open || !VoiceLibrary.ShouldAskFirstUse(language) || VoiceCatalog.Suggest(language) is not { } voice) return;
        _open = true;
        try
        {
            if (sheets is not null) await sheets.Show<bool>(done => Build(voice, language, done), 600, dismissable: false);
            else await InOwnWindow(voice, language);
        }
        catch (Exception ex) { Log.Warn("Voice prompt: " + ex.Message); }
        finally { _open = false; VoiceSample.Stop(); }
    }

    static async Task InOwnWindow(NaturalVoice voice, string language)
    {
        var host = new SheetHost();
        var w = new Window
        {
            Title = "Natural voice", Width = 720, Height = 600, WindowStyle = WindowStyle.None,
            Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = host,
        };
        // The sheet's dim covers the whole window, so it takes input everywhere either way.
        CompositedWindow.Setup(w, "Natural voice prompt");
        var shown = new TaskCompletionSource();
        w.Loaded += (_, _) => shown.TrySetResult();
        w.Show();
        await shown.Task;
        try { await host.Show<bool>(done => Build(voice, language, done), 600, dismissable: false); }
        finally { w.Close(); }
    }

    static FrameworkElement Build(NaturalVoice v, string language, Action<bool> done)
    {
        var s = new StackPanel();
        var name = VoiceLibrary.LanguageName(language);
        s.Children.Add(SheetHost.Header("Read aloud with a natural voice?",
            $"Natural voices sound like a person reading and run on this PC: nothing you read leaves it. {v.Name} is recommended for {name}."));

        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
        var play = new GlassButton(Glyph.Play, "Play sample") { MinHeight = 52, Margin = new Thickness(12, 0, 0, 0) };
        AutomationProperties.SetName(play, "Play a sample of " + v.Name);
        DockPanel.SetDock(play, Dock.Right);
        row.Children.Add(play);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Ui.Text(v.Name + " · Recommended", 17, Theme.Text, FontWeights.SemiBold));
        words.Children.Add(Ui.Text($"{v.Describe()} · {VoiceLibrary.Size(VoiceLibrary.DownloadSize(v.Key))} download, once", 13.5, Theme.SubText, wrap: true));
        words.Children.Add(Ui.Text(v.License, 12, Theme.SubText, wrap: true));
        row.Children.Add(words);
        s.Children.Add(row);

        void SyncPlay() { bool on = VoiceSample.Playing == v.Key; play.GlyphText = on ? "\uE71A" : Glyph.Play; play.Text = on ? "Stop" : "Play sample"; }
        play.Click += () => { if (VoiceSample.Playing == v.Key) VoiceSample.Stop(); else VoiceSample.Play(v); SyncPlay(); };
        Action sampleChanged = () => play.Dispatcher.BeginInvoke(SyncPlay);
        VoiceSample.Changed += sampleChanged;
        play.Unloaded += (_, _) => VoiceSample.Changed -= sampleChanged;

        var status = Ui.Text("", 13.5, Theme.SubText, wrap: true);
        status.Visibility = Visibility.Collapsed;
        s.Children.Add(status);
        var more = Ui.Text(KokoroCatalog.ForLanguage(language).Any() && SpeechAssets.KokoroSupported
            ? "Even more natural \"HD\" voices (Kokoro) are in each app's voice settings."
            : "More voices, with samples, are in each app's voice settings.", 12.5, Theme.SubText, wrap: true);
        more.Margin = new Thickness(0, 4, 0, 0);
        s.Children.Add(more);

        var later = new GlassButton(null, "Not now") { MinHeight = 52 };
        var windows = new GlassButton(null, "Use Windows voice") { MinHeight = 52 };
        var get = new GlassButton(Glyph.Download, "Download", accent: true) { MinHeight = 52 };
        bool downloading = false;
        later.Click += () =>
        {
            if (downloading) { VoiceLibrary.Cancel(v.Key); return; }
            VoiceLibrary.FirstUseAnswered(language);
            done(false);
        };
        windows.Click += () => { if (downloading) return; VoiceLibrary.FirstUseAnswered(language); done(false); };
        get.Click += async () =>
        {
            if (downloading) return;
            downloading = true;
            VoiceSample.Stop();
            get.IsEnabled = windows.IsEnabled = false;
            later.Text = "Cancel";
            status.Visibility = Visibility.Visible;
            status.Text = "Downloading…";
            void Progress() { if (VoiceLibrary.Downloading(v.Key) is { } d) status.Text = $"Downloading {v.Name}… {d.Fraction:P0}"; }
            VoiceLibrary.Changed += Progress;
            try
            {
                if (await VoiceLibrary.DownloadAsync(v.Key)) { done(true); return; }
                status.Text = "Download cancelled.";
            }
            catch (Exception ex) { status.Text = "The download didn't finish: " + ex.Message; }
            finally { VoiceLibrary.Changed -= Progress; }
            downloading = false;
            get.IsEnabled = windows.IsEnabled = true;
            later.Text = "Not now";
        };
        windows.Visibility = WindowsVoices.All.Any(w => VoiceCatalog.Languages.Same(w.Language, language)) ? Visibility.Visible : Visibility.Collapsed;
        s.Children.Add(SheetHost.Buttons(later, windows, get));
        return s;
    }
}
