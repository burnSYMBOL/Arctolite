using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Speech;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Voices;

/// <summary>
/// The voice chooser shared by Arctolite AI, Bible and Translate: for one language, "Automatic", the natural voices
/// (sample from Hugging Face before downloading, download with progress and cancel, try it, delete) and the Windows
/// voices, plus the reading speed. The choice is saved per language in the app's own settings.
/// </summary>
internal static class VoicePicker
{
    /// <param name="chosen">The app's choices, language key ("es") → voice id; edited in place.</param>
    /// <param name="rate">The app's reading speed (1 = normal).</param>
    /// <param name="save">Saves the app's settings (called after every change).</param>
    /// <param name="naturalOnly">Only natural voices (Arctolite AI's "Natural voices" engine).</param>
    public static async Task ShowAsync(SheetHost sheets, string language, IDictionary<string, string> chosen, double rate,
        Action<double> setRate, Action save, Action<string>? toast = null, bool naturalOnly = false)
    {
        var player = new VoicePlayer();
        string lang = string.IsNullOrEmpty(language) ? "en" : language;
        Action? rebuild = null;
        void OnChanged() => rebuild?.Invoke();
        VoiceLibrary.Changed += OnChanged;
        VoiceSample.Changed += OnChanged;
        try
        {
            await sheets.Show<bool>(done =>
            {
                var s = new StackPanel();
                var header = new ContentControl();
                s.Children.Add(header);
                var langButton = new GlassButton(Glyph.Globe, "") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                AutomationProperties.SetHelpText(langButton, "Choose voices for another language");
                s.Children.Add(langButton);
                var list = new StackPanel();
                var progressLabels = new Dictionary<string, TextBlock>();
                TextBlock? hdProgress = null;
                string state = "";

                string State() => string.Join(",", VoiceCatalog.ForLanguage(lang).Select(v => v.Key + (VoiceLibrary.Downloading(v.Key) is null ? "" : "~") + (VoiceLibrary.IsDownloaded(v.Key) ? "+" : "")))
                    + "|hd" + (VoiceLibrary.Downloading(VoiceLibrary.KokoroKey) is null ? "" : "~") + (SpeechAssets.KokoroReady ? "+" : "")
                    + "|" + VoiceSample.Playing + "|" + (chosen.TryGetValue(VoiceLibrary.LanguageKey(lang), out var c) ? c : "");

                void Build()
                {
                    state = State();
                    progressLabels.Clear();
                    hdProgress = null;
                    list.Children.Clear();
                    header.Content = SheetHost.Header("Voice for " + VoiceLibrary.LanguageName(lang),
                        "Natural voices sound like a person reading and run on this PC: each is a one-time download (play a sample first). Windows voices need no download.");
                    langButton.Text = "Language: " + VoiceLibrary.LanguageName(lang);
                    var key = VoiceLibrary.LanguageKey(lang);
                    chosen.TryGetValue(key, out var current);
                    var inUse = VoiceLibrary.Resolve(lang, chosen.ToDictionary(k => k.Key, k => k.Value));

                    if (!naturalOnly)
                        list.Children.Add(Row(string.IsNullOrEmpty(current), "Automatic",
                            inUse is null ? "No voice for this language yet: download a natural voice below." : "Uses " + inUse.Name + (inUse.Kind switch { VoiceKind.Piper => " (natural, shared with your other apps)", VoiceKind.Kokoro => " (natural HD, shared with your other apps)", _ => " (Windows)" }),
                            null, () => { chosen.Remove(key); save(); Build(); }, Array.Empty<GlassButton>()));

                    var natural = VoiceCatalog.ForLanguage(lang).ToList();
                    Section(list, natural.Count > 0 ? "NATURAL VOICES" : "NATURAL VOICES · none for this language yet");
                    foreach (var v in natural) list.Children.Add(NaturalRow(v, current == VoiceOption.PiperId(v.Key)));

                    var hd = KokoroCatalog.ForLanguage(lang).ToList();
                    if (hd.Count > 0)
                    {
                        if (SpeechAssets.KokoroSupported)
                        {
                            Section(list, "NATURAL HD VOICES (KOKORO)");
                            list.Children.Add(HdHeader());
                            foreach (var k in hd) list.Children.Add(HdRow(k, current == k.Id));
                        }
                        else
                        {
                            Section(list, "NATURAL HD VOICES (KOKORO)");
                            list.Children.Add(Ui.Text("The HD voices need an x64 or ARM64 PC.", 12.5, Theme.SubText, wrap: true));
                        }
                    }

                    if (naturalOnly) return;
                    var windows = WindowsVoices.All.Where(w => VoiceCatalog.Languages.Same(w.Language, lang)).ToList();
                    Section(list, "WINDOWS VOICES");
                    foreach (var w in windows)
                    {
                        var opt = new VoiceOption(VoiceKind.Windows, VoiceOption.WindowsId(w.Id), w.Name, w.Language, true, VoiceChooser.IsNaturalWindowsVoice(w.Name));
                        var play = SmallButton(Glyph.Play, "Try " + w.Name, () => player.Say(opt, VoiceCatalog.SampleText(w.Language, w.Name), rate));
                        list.Children.Add(Row(current == opt.Id, w.Name, $"{w.Language} · {w.Gender} · installed in Windows", null,
                            () => { chosen[key] = opt.Id; save(); Build(); }, new[] { play }));
                    }
                    var note = Ui.Text((windows.Count == 0 ? "No Windows voice speaks this language. " : "")
                        + "Add Windows voices in Settings › Time & language › Speech. Windows 11's \"Natural\" voices only work in Narrator: Windows doesn't let apps use them, so they can't be listed here.",
                        12.5, Theme.SubText, wrap: true);
                    note.Margin = new Thickness(0, 4, 0, 6);
                    list.Children.Add(note);
                }

                FrameworkElement NaturalRow(NaturalVoice v, bool selected)
                {
                    bool have = VoiceLibrary.IsDownloaded(v.Key);
                    var running = VoiceLibrary.Downloading(v.Key);
                    var buttons = new List<GlassButton>();
                    bool sampling = VoiceSample.Playing == v.Key;
                    var opt = new VoiceOption(VoiceKind.Piper, VoiceOption.PiperId(v.Key), v.Name, v.Tag, have, true);
                    buttons.Add(SmallButton(sampling ? "" : Glyph.Play, sampling ? "Stop the sample" : (have ? "Try " : "Play a sample of ") + v.Name, () =>
                    {
                        if (sampling) { VoiceSample.Stop(); return; }
                        player.Stop();
                        if (have) player.Say(opt, VoiceCatalog.SampleText(v.Tag, v.Name), rate);
                        else VoiceSample.Play(v);
                    }));
                    string status;
                    if (running is not null)
                    {
                        status = $"Downloading… {running.Fraction:P0}";
                        buttons.Add(SmallButton(Glyph.Close, "Cancel the download", () => VoiceLibrary.Cancel(v.Key), "Cancel"));
                    }
                    else if (have)
                    {
                        status = "Downloaded";
                        if (!selected)
                            buttons.Add(SmallButton(Glyph.Delete, "Delete " + v.Name, async () =>
                            {
                                if (!await sheets.Confirm("Delete " + v.Name + "?", $"Frees {VoiceLibrary.Size(v.Size)}. You can download it again any time.", "Delete", danger: true)) return;
                                await player.StopAsync();
                                if (!VoiceLibrary.Delete(v.Key)) toast?.Invoke("Couldn't delete the voice: it's in use. Try again after reading aloud stops.");
                            }));
                    }
                    else
                    {
                        status = VoiceLibrary.Size(VoiceLibrary.DownloadSize(v.Key)) + " download";
                        buttons.Add(SmallButton(Glyph.Download, "Download " + v.Name, () => _ = Download(v), "Get"));
                    }
                    bool recommended = VoiceCatalog.IsRecommended(v);
                    var row = Row(selected, v.Name + (recommended ? " · Recommended" : ""), v.Describe(), status + " · " + v.License, () =>
                    {
                        if (have) { chosen[VoiceLibrary.LanguageKey(lang)] = opt.Id; VoiceLibrary.Remember(opt.Id); save(); Build(); }
                        else if (running is null) _ = Download(v);
                    }, buttons.ToArray(), out var statusLine);
                    if (running is not null && statusLine is not null) progressLabels[v.Key] = statusLine;
                    AutomationProperties.SetName(row, $"{v.Name}{(recommended ? ", recommended" : "")}, {v.Describe()}. {status}. {v.License}." + (selected ? " Selected." : ""));
                    return row;
                }

                // One download (engine + model) holds every HD voice: its status, progress and delete are shown once.
                FrameworkElement HdHeader()
                {
                    var running = VoiceLibrary.Downloading(VoiceLibrary.KokoroKey);
                    string text;
                    var buttons = new List<GlassButton>();
                    if (running is not null)
                    {
                        text = $"Downloading the HD voices… {running.Fraction:P0}";
                        buttons.Add(SmallButton(Glyph.Close, "Cancel the download", () => VoiceLibrary.Cancel(VoiceLibrary.KokoroKey), "Cancel"));
                    }
                    else if (SpeechAssets.KokoroReady)
                    {
                        text = "Downloaded: every HD voice below is ready. Kokoro-82M (Apache 2.0) through sherpa-onnx; grades are Kokoro's own (A is best).";
                        buttons.Add(SmallButton(Glyph.Delete, "Delete the HD voices", async () =>
                        {
                            if (!await sheets.Confirm("Delete the HD voices?", $"Frees about {VoiceLibrary.Size(KokoroCatalog.ModelSize)}. You can download them again any time.", "Delete", danger: true)) return;
                            await player.StopAsync();
                            if (!await VoiceLibrary.DeleteKokoroAsync()) toast?.Invoke("Couldn't delete the HD voices: try again after reading aloud stops.");
                        }));
                    }
                    else
                    {
                        text = $"Even more human-sounding, and heavier: one {VoiceLibrary.Size(SpeechAssets.KokoroDownloadSize)} download for all {KokoroCatalog.All.Count} voices. Kokoro-82M (Apache 2.0) through sherpa-onnx; grades are Kokoro's own (A is best). Heart has a sample; the others can be heard once downloaded.";
                        buttons.Add(SmallButton(Glyph.Download, "Download the HD voices", () => _ = DownloadHd(hdDefault()), "Get"));
                    }
                    var line = Ui.Text(text, 12.5, Theme.SubText, wrap: true);
                    var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                    var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    foreach (var b in buttons) right.Children.Add(b);
                    DockPanel.SetDock(right, Dock.Right);
                    d.Children.Add(right);
                    d.Children.Add(line);
                    if (running is not null) hdProgress = line;
                    return d;
                }

                KokoroVoice hdDefault() => KokoroCatalog.Default(lang) ?? KokoroCatalog.All[0];

                FrameworkElement HdRow(KokoroVoice k, bool selected)
                {
                    bool have = SpeechAssets.KokoroReady;
                    var buttons = new List<GlassButton>();
                    var opt = new VoiceOption(VoiceKind.Kokoro, k.Id, k.Name, k.Tag, have, true);
                    bool sampling = VoiceSample.Playing == k.Id;
                    var sample = KokoroCatalog.SampleUrl(k);
                    if (have || sample is not null)
                        buttons.Add(SmallButton(sampling ? "\uE71A" : Glyph.Play, sampling ? "Stop the sample" : (have ? "Try " : "Play a sample of ") + k.Name, () =>
                        {
                            if (sampling) { VoiceSample.Stop(); return; }
                            player.Stop();
                            if (have) player.Say(opt, KokoroCatalog.SampleText(k), rate);
                            else VoiceSample.Play(k.Id, sample!);
                        }));
                    bool recommended = KokoroCatalog.IsRecommended(k);
                    var row = Row(selected, k.Name + (recommended ? " · Recommended" : ""), k.Describe(),
                        have ? "Downloaded" : sample is null ? "Download to hear" : "Sample available", () =>
                        {
                            if (have) { chosen[VoiceLibrary.LanguageKey(lang)] = k.Id; VoiceLibrary.Remember(k.Id); save(); Build(); }
                            else if (VoiceLibrary.Downloading(VoiceLibrary.KokoroKey) is null) _ = DownloadHd(k);
                        }, buttons.ToArray());
                    AutomationProperties.SetName(row, $"{k.Name}{(recommended ? ", recommended" : "")}, {k.Describe()}." + (have ? " Downloaded." : " Not downloaded.") + (selected ? " Selected." : ""));
                    return row;
                }

                async Task DownloadHd(KokoroVoice k)
                {
                    try
                    {
                        if (await VoiceLibrary.DownloadKokoroAsync(k.Key))
                        {
                            chosen[VoiceLibrary.LanguageKey(lang)] = k.Id;
                            save();
                            toast?.Invoke("The HD voices are ready.");
                            Build();
                        }
                    }
                    catch (Exception ex) { toast?.Invoke("Couldn't download the HD voices: " + ex.Message); }
                }

                async Task Download(NaturalVoice v)
                {
                    try
                    {
                        if (await VoiceLibrary.DownloadAsync(v.Key))
                        {
                            chosen[VoiceLibrary.LanguageKey(lang)] = VoiceOption.PiperId(v.Key);
                            VoiceLibrary.Remember(VoiceOption.PiperId(v.Key));
                            save();
                            toast?.Invoke(v.Name + " is ready.");
                            Build();
                        }
                    }
                    catch (Exception ex) { toast?.Invoke("Couldn't download " + v.Name + ": " + ex.Message); }
                }

                rebuild = () =>
                {
                    if (State() != state) { Build(); return; }
                    foreach (var (k, label) in progressLabels)
                        if (VoiceLibrary.Downloading(k) is { } d && VoiceCatalog.Find(k) is { } v) label.Text = $"Downloading… {d.Fraction:P0} · {v.License}";
                    if (hdProgress is not null && VoiceLibrary.Downloading(VoiceLibrary.KokoroKey) is { } hdl) hdProgress.Text = $"Downloading the HD voices… {hdl.Fraction:P0}";
                };

                langButton.Click += async () =>
                {
                    var langs = VoiceCatalog.LanguageCodes
                        .Concat(naturalOnly ? Enumerable.Empty<string>() : WindowsVoices.All.Select(w => VoiceLibrary.LanguageKey(w.Language)))
                        .Select(VoiceLibrary.LanguageKey).Distinct()
                        .OrderBy(VoiceLibrary.LanguageName, StringComparer.CurrentCultureIgnoreCase).ToList();
                    int i = await sheets.Pick("Language", langs.Select(l => (VoiceLibrary.LanguageKey(lang) == l ? Glyph.Check : "", VoiceLibrary.LanguageName(l))).ToList());
                    if (i < 0) return;
                    lang = langs[i];
                    Build();
                };

                Build();
                s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });

                var speedLabel = Ui.Text($"{rate:0.0}×", 13.5, Theme.SubText);
                var speed = new GlassSlider(0.5, 2.0, rate, 0.1) { Width = 240 };
                AutomationProperties.SetName(speed, "Reading speed");
                speed.ValueChanged += v => speedLabel.Text = $"{v:0.0}×";
                speed.Committed += v => { rate = Math.Round(v, 1); setRate(rate); save(); };
                var speedRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
                var speedText = Ui.Text("Speed", 15, Theme.Text, FontWeights.SemiBold);
                speedText.Margin = new Thickness(0, 0, 14, 0);
                speedRow.Children.Add(speedText);
                speedRow.Children.Add(speed);
                speedLabel.Margin = new Thickness(12, 0, 0, 0);
                speedRow.Children.Add(speedLabel);
                s.Children.Add(speedRow);

                var ok = new GlassButton(null, "Done", accent: true);
                ok.Click += () => done(true);
                s.Children.Add(SheetHost.Buttons(ok));
                return s;
            }, 680);
        }
        finally
        {
            VoiceLibrary.Changed -= OnChanged;
            VoiceSample.Changed -= OnChanged;
            rebuild = null;
            VoiceSample.Stop();
            player.Dispose();
        }
    }

    static void Section(StackPanel list, string text)
    {
        var h = Ui.Text(text, 13, Theme.SubText, FontWeights.SemiBold);
        h.Margin = new Thickness(0, 14, 0, 6);
        list.Children.Add(h);
    }

    static GlassButton SmallButton(string glyph, string name, Action click, string? text = null)
    {
        var b = new GlassButton(glyph, text) { Margin = new Thickness(6, 0, 0, 0), MinWidth = 48, Height = 44, MinHeight = 44 };
        AutomationProperties.SetName(b, name);
        b.Click += click;
        return b;
    }

    static GlassButton Row(bool selected, string title, string line1, string? line2, Action click, GlassButton[] buttons) =>
        Row(selected, title, line1, line2, click, buttons, out _);

    /// <summary>A selectable row: a check when selected, the title and up to two lines, and buttons on the right.</summary>
    static GlassButton Row(bool selected, string title, string line1, string? line2, Action click, GlassButton[] buttons, out TextBlock? secondLine)
    {
        var g = new DockPanel { LastChildFill = true };
        var check = Ui.Icon(selected ? Glyph.Check : "", 16, Theme.AccentInk);
        check.Width = 24;
        DockPanel.SetDock(check, Dock.Left);
        g.Children.Add(check);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons) right.Children.Add(b);
        DockPanel.SetDock(right, Dock.Right);
        g.Children.Add(right);
        var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(title, 15, Theme.Text, FontWeights.SemiBold));
        text.Children.Add(Ui.Text(line1, 12.5, Theme.SubText, wrap: true));
        secondLine = null;
        if (line2 is not null)
        {
            secondLine = Ui.Text(line2, 12, Theme.SubText, wrap: true);
            secondLine.Opacity = 0.85;
            text.Children.Add(secondLine);
        }
        g.Children.Add(text);
        var row = new GlassButton(null) { HorizontalContentAlignmentLeft = true, Padding = new Thickness(8, 8, 8, 8), MinHeight = 60, Margin = new Thickness(0, 0, 0, 6) };
        row.Child = g;
        row.SetRest(selected ? Theme.AccentSoft : Brushes.Transparent);
        AutomationProperties.SetName(row, title + ". " + line1 + (selected ? ". Selected." : ""));
        row.Click += click;
        return row;
    }
}
