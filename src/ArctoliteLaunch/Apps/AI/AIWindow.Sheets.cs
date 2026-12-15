using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>A download progress bar with "120 of 850 MB · 9.4 MB/s · 1 min left".</summary>
internal sealed class DownloadMeter : StackPanel
{
    readonly Border _fill;
    readonly ScaleTransform _scale = new(0, 1);
    readonly TextBlock _what, _detail;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _speed;
    long _lastBytes = -1;
    double _lastTime;

    public DownloadMeter()
    {
        var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Track };
        _fill = new Border { CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush, RenderTransform = _scale, RenderTransformOrigin = new Point(0, 0.5) };
        track.Child = _fill;
        _what = Ui.Text("", 14, Theme.Text, FontWeights.SemiBold);
        _detail = Ui.Text("", 13, Theme.SubText);
        _detail.Margin = new Thickness(0, 8, 0, 0);
        _what.Margin = new Thickness(0, 0, 0, 8);
        Children.Add(_what);
        Children.Add(track);
        Children.Add(_detail);
        AutomationProperties.SetLiveSetting(_detail, AutomationLiveSetting.Polite);
    }

    public void Report(DownloadProgress p)
    {
        double t = _clock.Elapsed.TotalSeconds;
        if (_lastBytes >= 0 && t - _lastTime >= 0.5)
        {
            double inst = Math.Max(0, p.Done - _lastBytes) / (t - _lastTime);
            _speed = _speed <= 0 ? inst : _speed * 0.7 + inst * 0.3;
            _lastBytes = p.Done;
            _lastTime = t;
        }
        else if (_lastBytes < 0) { _lastBytes = p.Done; _lastTime = t; }
        double ratio = p.Total > 0 ? Math.Clamp(p.Done / (double)p.Total, 0, 1) : 0;
        _scale.ScaleX = ratio;
        _what.Text = "Downloading " + p.What + "…";
        var text = $"{AIWindow.Bytes(p.Done)} of {AIWindow.Bytes(p.Total)}";
        if (_speed > 1024)
        {
            text += $" · {AIWindow.Bytes((long)_speed)}/s";
            double left = (p.Total - p.Done) / _speed;
            text += left < 60 ? $" · {Math.Max(1, left):0} s left" : $" · {Math.Ceiling(left / 60):0} min left";
        }
        _detail.Text = text;
        AutomationProperties.SetName(this, $"{ratio:P0} downloaded");
    }

    public void SetText(string what, string detail) { _what.Text = what; _detail.Text = detail; }
}

internal sealed partial class AIWindow
{
    bool _setupOpen;

    static TextBlock SheetText(string text, double size = 15, bool sub = true, FontWeight? weight = null)
    {
        var t = Ui.Text(text, size, sub ? Theme.SubText : Theme.Text, weight, wrap: true);
        t.Margin = new Thickness(0, 0, 0, 12);
        return t;
    }

    // ───────── first run ─────────

    /// <summary>The first-run sheet: what's downloaded and why, the Gemma licence, and the download itself.</summary>
    async Task ShowSetup()
    {
        if (_setupOpen || _engine.IsInstalled) return;
        _setupOpen = true;
        CancellationTokenSource? cts = null;
        try
        {
            await Sheets.Show<bool?>(done =>
            {
                var s = new StackPanel();
                var icon = ChatUi.Sparkle(44, P.AccentText);
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                icon.Margin = new Thickness(0, 0, 0, 12);
                s.Children.Add(icon);
                s.Children.Add(SheetHost.Header("Set up Arctolite AI"));
                // Only what's really missing (the intro may already have downloaded the model).
                var needs = _engine.SetupNeeds();
                long size = needs.MissingBytes > 0 ? needs.MissingBytes : AIEngineFactory.DownloadSize(AIApp.Settings);
                bool custom = !string.IsNullOrWhiteSpace(AIApp.Settings.CustomModelPath);
                var intro = SheetText(custom
                    ? $"Runs entirely on your PC with your own model. llama.cpp still needs to be downloaded once (about {Bytes(size)}). Web search is optional and needs no account."
                    : needs.OnlyRuntime
                        ? $"Runs entirely on your PC. {needs.ModelName} is already downloaded; llama.cpp, the engine that runs it, needs downloading once (about {Bytes(size)}). Web search is optional and needs no account."
                        : $"Runs entirely on your PC. Downloads llama.cpp and {needs.ModelName} once (about {Bytes(size)}). Web search is optional and needs no account.");
                s.Children.Add(intro);

                var bullets = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                foreach (var (g, t) in new[] { (Glyph.Lock, "Your questions and files stay on this PC."), ("", "Needs about 1.2 GB of free memory while it answers."), (Glyph.Globe, "With web search on, only the search itself goes online.") })
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                    row.Children.Add(Ui.Icon(g, 16, P.AccentText));
                    var tt = Ui.Text(t, 14, Theme.Text, wrap: true);
                    tt.Margin = new Thickness(12, 0, 0, 0);
                    tt.MaxWidth = 460;
                    row.Children.Add(tt);
                    bullets.Children.Add(row);
                }
                s.Children.Add(bullets);

                var terms = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(13), Foreground = Theme.SubText, Margin = new Thickness(0, 0, 0, 16) };
                terms.Inlines.Add(new Run("By downloading you agree to the "));
                var link = new Hyperlink(new Run("Gemma Terms of Use")) { Foreground = P.AccentText };
                link.Click += (_, e) => { e.Handled = true; OpenLink(AIEngineFactory.GemmaTermsUrl); };
                terms.Inlines.Add(link);
                terms.Inlines.Add(new Run(" and Google's Gemma Prohibited Use Policy. llama.cpp is MIT licensed."));
                if (custom || !needs.ModelMissing) terms.Visibility = Visibility.Collapsed;
                s.Children.Add(terms);

                var meter = new DownloadMeter { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
                s.Children.Add(meter);
                var error = SheetText("", 14, sub: false);
                error.Foreground = Theme.Danger;
                error.Visibility = Visibility.Collapsed;
                s.Children.Add(error);

                var download = new GlassButton(Glyph.Download, $"Download ({Bytes(size)})", accent: true) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 54, Margin = new Thickness(0, 4, 0, 10) };
                var own = new GlassButton(Glyph.FolderOpen, "Use my own .gguf model…") { HorizontalAlignment = HorizontalAlignment.Stretch };
                var later = new GlassButton(null, "Not now");
                var cancel = new GlassButton(null, "Cancel download") { Visibility = Visibility.Collapsed };
                s.Children.Add(download);
                s.Children.Add(own);
                s.Children.Add(SheetHost.Buttons(cancel, later));

                void Busy(bool on)
                {
                    download.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                    own.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                    later.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                    cancel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                    meter.Visibility = on ? Visibility.Visible : meter.Visibility;
                }

                bool needsVc = false;
                async Task Download()
                {
                    error.Visibility = Visibility.Collapsed;
                    Busy(true);
                    meter.SetText("Starting the download…", "Resumes where it stopped if it's interrupted.");
                    var c = cts = new CancellationTokenSource();
                    try
                    {
                        await _engine.InstallAndStartAsync(new Progress<DownloadProgress>(meter.Report), c.Token);
                        if (string.IsNullOrWhiteSpace(AIApp.Settings.CustomModelPath)) { Prefs.GemmaTermsAccepted = true; AIApp.SavePrefs(); }
                        done(true);
                        Toast("Arctolite AI is ready. Ask anything.");
                        FocusComposer();
                    }
                    catch (OperationCanceledException) when (c.IsCancellationRequested)
                    {
                        Busy(false);
                        meter.SetText("Download paused", "Download again to continue where it stopped.");
                        download.Text = "Resume download";
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("AI install: " + ex);
                        Busy(false);
                        meter.Visibility = Visibility.Collapsed;
                        error.Text = ex is Arctolite.Core.Speech.SpeechDownloadException ? ex.Message : AIEngineStartException.Describe(ex);
                        error.Visibility = Visibility.Visible;
                        download.Text = AIEngineStartException.RetryLabel(ex);
                        // The engine can't run without Microsoft's Visual C++ runtime: the button installs it (then starts again).
                        needsVc = LlamaStartup.NeedsVcRuntime(ex);
                        if (needsVc)
                        {
                            error.Text = (LlamaStartup.StartFailure(ex)?.Message ?? ex.Message) + "\n\n" + VcRedist.ConsentText;
                            download.Text = "Install it";
                        }
                    }
                    finally
                    {
                        if (cts == c) cts = null;
                        c.Dispose();
                    }
                }

                async Task InstallVc()
                {
                    error.Visibility = Visibility.Collapsed;
                    Busy(true);
                    cancel.Visibility = Visibility.Collapsed; // Windows' own installer can't be stopped from here once it runs
                    meter.SetText("Downloading the Microsoft Visual C++ Runtime…", "Windows asks for your permission before it installs.");
                    var r = await VcRuntimeInstaller.InstallAsync(new Progress<string>(t => meter.SetText(t, "Windows asks for your permission before it installs.")), CancellationToken.None);
                    if (r.Succeeded) { needsVc = false; download.Text = "Try again"; Toast(r.Message); await Download(); return; }
                    Busy(false);
                    meter.Visibility = Visibility.Collapsed;
                    error.Text = r.Message;
                    error.Visibility = Visibility.Visible;
                    download.Text = "Install it";
                }

                download.Click += () => _ = needsVc ? InstallVc() : Download();
                cancel.Click += () => cts?.Cancel();
                later.Click += () => done(false);
                own.Click += async () =>
                {
                    try
                    {
                        var path = PickModel();
                        if (path is null) return;
                        var copy = AIApp.Clone(AIApp.Settings);
                        copy.CustomModelPath = path;
                        AIApp.SaveSettings(copy);
                        await _engine.ApplySettingsAsync(copy);
                        if (_engine.IsInstalled) { done(true); _ = StartEngine(); FocusComposer(); return; }
                        long rest = AIEngineFactory.DownloadSize(copy);
                        intro.Text = $"Using {Path.GetFileName(path)}. llama.cpp still needs to be downloaded once (about {Bytes(rest)}).";
                        terms.Visibility = Visibility.Collapsed;
                        download.Text = $"Download llama.cpp ({Bytes(rest)})";
                    }
                    catch (Exception ex) { error.Text = ex.Message; error.Visibility = Visibility.Visible; }
                };
                return s;
            }, 560, dismissable: false);
        }
        finally
        {
            cts?.Cancel();
            _setupOpen = false;
        }
    }

    string? PickModel()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Title = "Choose a model", Filter = "GGUF models (*.gguf)|*.gguf|All files|*.*" };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    // ───────── speech downloads ─────────

    /// <summary>Asks to download speech components (with progress); true when they're ready.</summary>
    async Task<bool> DownloadSpeech(string title, string why, IReadOnlyList<SpeechComponent> parts)
    {
        CancellationTokenSource? cts = null;
        try
        {
            var r = await Sheets.Show<bool?>(done =>
            {
                var s = new StackPanel();
                long size = parts.Where(p => !p.IsReady).Sum(p => p.Size);
                s.Children.Add(SheetHost.Header(title, why));
                s.Children.Add(SheetText($"Download size: {Bytes(size)}. Saved in your AppData folder; you can delete it in Settings."));
                var meter = new DownloadMeter { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
                s.Children.Add(meter);
                var error = SheetText("", 14, sub: false);
                error.Foreground = Theme.Danger;
                error.Visibility = Visibility.Collapsed;
                s.Children.Add(error);
                var cancel = new GlassButton(null, "Cancel");
                var go = new GlassButton(Glyph.Download, "Download", accent: true);
                s.Children.Add(SheetHost.Buttons(cancel, go));
                cancel.Click += () => { if (cts is not null) cts.Cancel(); else done(false); };
                go.Click += async () =>
                {
                    if (cts is not null) return;
                    var c = cts = new CancellationTokenSource();
                    go.Visibility = Visibility.Collapsed;
                    error.Visibility = Visibility.Collapsed;
                    meter.Visibility = Visibility.Visible;
                    meter.SetText("Starting the download…", "");
                    try
                    {
                        await SpeechAssets.EnsureAsync(parts, new Progress<DownloadProgress>(meter.Report), c.Token);
                        done(true);
                    }
                    catch (OperationCanceledException) { done(false); }
                    catch (Exception ex)
                    {
                        Log.Warn("Speech download: " + ex);
                        error.Text = ex is Arctolite.Core.Speech.SpeechDownloadException ? ex.Message : "The download didn't finish: " + ex.Message;
                        error.Visibility = Visibility.Visible;
                        go.Text = "Retry";
                        go.Visibility = Visibility.Visible;
                        meter.Visibility = Visibility.Collapsed;
                    }
                    finally
                    {
                        if (cts == c) cts = null;
                        c.Dispose();
                    }
                };
                return s;
            }, 520, dismissable: false);
            return r == true && parts.All(p => p.IsReady);
        }
        finally { cts?.Cancel(); }
    }

    // ───────── Visual C++ runtime ─────────

    bool _vcOfferOpen;

    /// <summary>
    /// The engine can't start without Microsoft's Visual C++ runtime: says so, explains what Install it does, and runs
    /// it (download from Microsoft, signature check, Windows' permission prompt). True when it's installed (start again).
    /// </summary>
    internal async Task<bool> OfferVcRuntime(string message)
    {
        if (_vcOfferOpen) return false;
        _vcOfferOpen = true;
        try
        {
            var r = await Sheets.Show<bool?>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Install the Visual C++ Runtime", "The AI engine (llama.cpp) is built with Microsoft's Visual C++ and needs its runtime."));
                s.Children.Add(SheetText(message, 14, sub: false));
                s.Children.Add(SheetText(VcRedist.ConsentText, 13));
                var meter = new DownloadMeter { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
                s.Children.Add(meter);
                var error = SheetText("", 14, sub: false);
                error.Foreground = Theme.Danger;
                error.Visibility = Visibility.Collapsed;
                s.Children.Add(error);
                var later = new GlassButton(null, "Not now");
                var page = new GlassButton(Glyph.Globe, "Microsoft's link");
                var go = new GlassButton(Glyph.Download, "Install it", accent: true);
                AutomationProperties.SetName(go, "Install the Microsoft Visual C++ Runtime");
                s.Children.Add(SheetHost.Buttons(later, page, go));
                later.Click += () => done(false);
                page.Click += () => OpenLink(VcRuntimeInstaller.Url);
                bool running = false;
                go.Click += async () =>
                {
                    if (running) return;
                    running = true;
                    go.Visibility = later.Visibility = Visibility.Collapsed;
                    error.Visibility = Visibility.Collapsed;
                    meter.Visibility = Visibility.Visible;
                    meter.SetText("Downloading the Microsoft Visual C++ Runtime…", "Windows asks for your permission before it installs.");
                    var result = await VcRuntimeInstaller.InstallAsync(new Progress<string>(t => meter.SetText(t, "Windows asks for your permission before it installs.")), CancellationToken.None);
                    running = false;
                    if (result.Succeeded) { Toast(result.Message); done(true); return; }
                    meter.Visibility = Visibility.Collapsed;
                    error.Text = result.Message;
                    error.Visibility = Visibility.Visible;
                    go.Visibility = later.Visibility = Visibility.Visible;
                };
                return s;
            }, 540, dismissable: false);
            return r == true;
        }
        finally { _vcOfferOpen = false; }
    }

    // ───────── shortcuts ─────────

    Task ShowShortcuts() => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header("Keyboard shortcuts"));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var items = new (string keys, string what)[]
        {
            ("Enter", "Send"), ("Shift+Enter", "New line (then Enter adds lines and Ctrl+Enter sends)"), ("Ctrl+Enter", "Send"), ("Esc", "Stop the answer, listening or reading aloud"),
            ("↑", "Edit the last question (in the empty box)"), ("/", "Tools: type / in the empty box"),
            ("Ctrl+N", "New chat"), ("Ctrl+Shift+N", "Private chat"), ("Ctrl+K", "Search chats"), ("Ctrl+L", "Type a question"),
            ("Ctrl+/", "Tools list"), ("Ctrl+M", "Answer the next question with another model"),
            ("Ctrl+Shift+S", "Web search on or off"), ("Ctrl+Shift+V", "Voice chat (Space interrupts, M mutes, Esc ends)"), ("Ctrl+,", "Settings"), ("F1", "These shortcuts"), ("F11", "Full screen"),
        };
        for (int i = 0; i < items.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new Border { Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Text(items[i].keys, 13.5, Theme.Text, FontWeights.SemiBold) };
            var w = Ui.Text(items[i].what, 14.5, Theme.Text, wrap: true);
            Grid.SetRow(k, i);
            Grid.SetRow(w, i);
            Grid.SetColumn(w, 1);
            grid.Children.Add(k);
            grid.Children.Add(w);
        }
        s.Children.Add(grid);
        var ok = new GlassButton(null, "Done", accent: true);
        ok.Click += () => done(true);
        s.Children.Add(SheetHost.Buttons(ok));
        return s;
    }, 520);

    // ───────── settings ─────────

    /// <summary>
    /// One edit of the settings: a sheet changes <see cref="S"/> (a copy); <see cref="CommitSettings"/> saves and
    /// applies it when the sheet closes, or earlier when something must take effect right away (using a model).
    /// </summary>
    internal sealed class SettingsSession
    {
        public SettingsSession(AISettings s) { S = s; Before = JsonSerializer.Serialize(s); }
        public AISettings S { get; }
        /// <summary>The settings as last saved (to tell whether anything changed).</summary>
        public string Before { get; set; }
        /// <summary>Closes the sheet this session belongs to.</summary>
        public Action Close { get; set; } = () => { };
        /// <summary>Runs once the sheet has closed and the settings are saved (an example question to ask, another sheet).</summary>
        public Action? AfterClose { get; set; }
    }

    SettingsSession NewSession() => new(AIApp.Clone(AIApp.Settings));

    /// <summary>A section of the settings sheet.</summary>
    sealed record SettingsPage(string Key, string Glyph, string Title, Action<StackPanel, SettingsSession> Build);

    /// <summary>The sections' keys and titles, for Arctolite's Settings search. Keep in step with <see cref="SettingsPages"/>.</summary>
    internal static readonly (string Key, string Title)[] SettingsSectionTitles =
    {
        ("models", "Models"), ("performance", "Performance & battery"), ("answers", "Answers"), ("search", "Web search"),
        ("offline", "Offline features"), ("tools", "Tools"), ("library", "Search my files"), ("speech", "Speech"),
        ("privacy", "Privacy & history"), ("look", "Look"), ("apps", "Your apps, briefing and topics"),
    };

    IReadOnlyList<SettingsPage> SettingsPages() => new SettingsPage[]
    {
        new("models", "", "Models", BuildModelsSection),
        new("performance", Glyph.Speed, "Performance & battery", BuildPerformanceSection),
        new("answers", "", "Answers", BuildAnswersSection),
        new("search", Glyph.Globe, "Web search", BuildSearchSection),
        new("offline", "\uE709", "Offline features", BuildOfflineSection),
        new("tools", "", "Tools", BuildToolsSection),
        new("library", Glyph.Library, "Search my files", BuildLibrarySection),
        new("speech", Glyph.Mic, "Speech", (body, ss) => BuildSpeechSettings(body, _ => ss.Close())),
        new("privacy", Glyph.Lock, "Privacy & history", BuildPrivacySection),
        new("look", Glyph.Personalize, "Look", BuildLookSection),
        new("apps", Glyph.Apps, "Your apps, briefing and topics", BuildAppsSection),
    };

    Task ShowSettings() => ShowSettings(null);

    /// <summary>The settings sheet: sections listed on the left (or as a list first on narrow windows).</summary>
    internal async Task ShowSettings(string? section)
    {
        if (Sheets.IsOpen) return;
        var ss = NewSession();
        var pages = SettingsPages();
        string current = pages.Any(p => p.Key == (section ?? Prefs.SettingsSection)) ? section ?? Prefs.SettingsSection : pages[0].Key;
        await Sheets.Show<bool?>(done =>
        {
            ss.Close = () => done(true);
            return BuildSettingsShell(ss, pages, current, section is not null, k => current = k, () => done(true));
        }, 980);
        Prefs.SettingsSection = current;
        AIApp.SavePrefs();
        await CommitSettings(ss);
        ss.AfterClose?.Invoke();
    }

    FrameworkElement BuildSettingsShell(SettingsSession ss, IReadOnlyList<SettingsPage> pages, string start, bool jump, Action<string> remember, Action close)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        double hostH = Sheets.ActualHeight > 0 ? Sheets.ActualHeight : ActualHeight;
        root.Height = Math.Max(240, Math.Min(860, hostH - 110));

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        root.Children.Add(header);
        var content = new Grid();
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        var ok = new GlassButton(null, "Done", accent: true);
        ok.Click += close;
        var buttons = SheetHost.Buttons(ok);
        buttons.Margin = new Thickness(0, 14, 0, 0);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        string? open = jump ? start : null; // narrow windows: null = the list of sections
        string selected = start;
        bool? wide = null;

        ScrollViewer Scroll(UIElement child)
        {
            var sv = new ScrollViewer { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
            sv.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
            return sv;
        }

        StackPanel PageBody(SettingsPage p)
        {
            var body = new StackPanel { Margin = new Thickness(0, 0, 12, 8) };
            try { p.Build(body, ss); }
            catch (Exception ex)
            {
                Log.Warn("AI settings " + p.Key + ": " + ex);
                body.Children.Add(SettingsNote("This part of the settings couldn't be shown: " + ex.Message, warn: true));
            }
            if (AIEngineFactory.IsDemo && p.Key == "models")
                body.Children.Add(SettingsNote("Running on the demo engine (nothing is downloaded or saved)."));
            AutomationProperties.SetName(body, p.Title);
            return body;
        }

        void Header(string title, bool back)
        {
            header.Children.Clear();
            if (back)
            {
                var b = new GlassButton(Glyph.ChevronLeft, null, circle: true, glyphSize: 15) { Width = 44, Height = 44, MinWidth = 44, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(b, "Back to all settings");
                b.Click += () => { open = null; Render(); };
                DockPanel.SetDock(b, Dock.Left);
                header.Children.Add(b);
            }
            header.Children.Add(SheetHost.Header(title));
        }

        void Render()
        {
            content.Children.Clear();
            content.ColumnDefinitions.Clear();
            if (wide == true)
            {
                Header("Settings", back: false);
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
                content.ColumnDefinitions.Add(new ColumnDefinition());
                var nav = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
                AutomationProperties.SetName(nav, "Settings sections");
                var page = pages.FirstOrDefault(p => p.Key == selected) ?? pages[0];
                foreach (var p in pages)
                {
                    var item = p;
                    var b = new GlassButton(p.Glyph, p.Title, glyphSize: 16) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 46, Margin = new Thickness(0, 0, 0, 6) };
                    if (p == page) b.SetAccent(true);
                    else b.SetRest(Brushes.Transparent);
                    AutomationProperties.SetName(b, p.Title + (p == page ? ", shown" : ""));
                    b.Click += () => { selected = item.Key; open = item.Key; remember(item.Key); Render(); };
                    nav.Children.Add(b);
                }
                var navScroll = Scroll(nav);
                content.Children.Add(navScroll);
                var right = Scroll(PageBody(page));
                Grid.SetColumn(right, 1);
                content.Children.Add(right);
            }
            else if (open is null)
            {
                Header("Settings", back: false);
                var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                AutomationProperties.SetName(list, "Settings sections");
                foreach (var p in pages)
                {
                    var item = p;
                    var b = new GlassButton(p.Glyph, p.Title, glyphSize: 17) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 52, Margin = new Thickness(0, 0, 0, 8) };
                    b.Click += () => { selected = item.Key; open = item.Key; remember(item.Key); Render(); };
                    list.Children.Add(b);
                }
                content.Children.Add(Scroll(list));
            }
            else
            {
                var page = pages.FirstOrDefault(p => p.Key == open) ?? pages[0];
                Header(page.Title, back: true);
                content.Children.Add(Scroll(PageBody(page)));
            }
        }

        root.SizeChanged += (_, e) =>
        {
            bool w = e.NewSize.Width >= 660;
            if (w == wide) return;
            wide = w;
            if (!w && open is null && jump) open = selected;
            Render();
        };
        return root;
    }

    /// <summary>A sheet that edits part of the settings on its own (Models, Tools, Search my files, Privacy).</summary>
    async Task EditSettingsSheet(string title, string? subtitle, Action<StackPanel, SettingsSession> build, double width = 700)
    {
        if (Sheets.IsOpen) return;
        var ss = NewSession();
        await Sheets.Show<bool?>(done =>
        {
            ss.Close = () => done(true);
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(SheetHost.Header(title, subtitle));
            var body = new StackPanel { Margin = new Thickness(0, 0, 12, 8) };
            try { build(body, ss); }
            catch (Exception ex) { Log.Warn("AI sheet " + title + ": " + ex); body.Children.Add(SettingsNote("This couldn't be shown: " + ex.Message, warn: true)); }
            var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
            scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var buttons = SheetHost.Buttons(ok);
            buttons.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);
            return root;
        }, width);
        await CommitSettings(ss);
        ss.AfterClose?.Invoke();
    }

    /// <summary>
    /// Saves and applies a session's settings when they changed, then does what the change needs: the web button's
    /// default, the model chip, deleting old chats, indexing new folders.
    /// </summary>
    internal async Task CommitSettings(SettingsSession ss)
    {
        var json = JsonSerializer.Serialize(ss.S);
        if (json == ss.Before) return;
        var old = AIApp.Settings;
        // Only what this sheet changed goes onto the settings as they are now (the engine keeps the result; the sheet may
        // go on changing ss.S), so a model chosen from the chip or a toast meanwhile isn't put back by a sheet closing.
        var s = SettingsMerge.Apply(ss.Before, ss.S, old);
        bool webDefaultChanged = s.WebSearchByDefault != old.WebSearchByDefault;
        bool modelChanged = s.ModelKey != old.ModelKey || s.CustomModelPath != old.CustomModelPath || s.Thinking != old.Thinking;
        bool autoDelete = s.AutoDeleteDays > 0 && s.AutoDeleteDays != old.AutoDeleteDays;
        bool foldersChanged = !s.LibraryFolders.SequenceEqual(old.LibraryFolders, StringComparer.OrdinalIgnoreCase);
        AIApp.SaveSettings(s);
        ss.Before = json;
        if (webDefaultChanged) { _web = s.WebSearchByDefault; UpdateWebButton(); }
        await Fire(_engine.ApplySettingsAsync(s), "settings");
        if (modelChanged) { UpdateModelChip(); ModelChanged?.Invoke(); }
        if (autoDelete) RunAutoDelete(s.AutoDeleteDays);
        if (foldersChanged && s.LibraryFolders.Count > 0) StartLibraryIndex(quiet: true);
    }

    // ───────── pieces of the settings sheets ─────────

    static readonly SolidColorBrush WarnBrush = Frozen(Color.FromRgb(0xFF, 0x9F, 0x0A));
    static readonly SolidColorBrush GoodBrush = Frozen(Color.FromRgb(0x30, 0xD1, 0x58));
    static readonly SolidColorBrush IdleBrush = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>A titled glass card in a settings page (with a note under it).</summary>
    static StackPanel SettingsSection(StackPanel body, string title, string? note = null)
    {
        var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 22, 0, 8);
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        body.Children.Add(t);
        var card = new StackPanel();
        body.Children.Add(new Border { Child = card, Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 16, 6) });
        if (note is not null)
        {
            var n = Ui.Text(note, 12.5, Theme.SubText, wrap: true);
            n.Margin = new Thickness(4, 6, 4, 0);
            body.Children.Add(n);
        }
        return card;
    }

    /// <summary>A row in a settings card: label and helper text, with its control on the right (or below).</summary>
    static DockPanel SettingsLine(StackPanel card, string label, string? detail, FrameworkElement? control, bool below = false)
    {
        var g = new DockPanel { Margin = new Thickness(0, 8, 0, 8), MinHeight = 44 };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(label, 15, Theme.Text, wrap: true));
        if (detail is not null)
        {
            var d = Ui.Text(detail, 12.5, Theme.SubText, wrap: true);
            d.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(d);
        }
        if (control is not null && !below)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            g.Children.Add(control);
        }
        if (control is not null && AutomationProperties.GetName(control) is "" or null) AutomationProperties.SetName(control, label);
        g.Children.Add(text);
        if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
        card.Children.Add(g);
        if (control is not null && below)
        {
            control.Margin = new Thickness(0, 0, 0, 10);
            card.Children.Add(control);
        }
        return g;
    }

    static ToggleSwitch SettingsToggle(bool on, Action<bool> set)
    {
        var t = new ToggleSwitch(on);
        t.Toggled += v => set(v);
        return t;
    }

    static ChoiceChips SettingsChips(string[] options, int selected, Action<int> set)
    {
        var c = new ChoiceChips(options, Math.Clamp(selected, 0, options.Length - 1));
        c.SelectionChanged += i => set(i);
        return c;
    }

    static TextBlock SettingsNote(string text, bool warn = false)
    {
        var n = Ui.Text(text, 12.5, warn ? WarnBrush : Theme.SubText, wrap: true);
        n.Margin = new Thickness(4, 8, 4, 0);
        return n;
    }

    static int Nearest(double[] values, double v) { int best = 0; for (int i = 1; i < values.Length; i++) if (Math.Abs(values[i] - v) < Math.Abs(values[best] - v)) best = i; return best; }

    static GlassButton SmallButton(string? glyph, string? text, string name, bool danger = false)
    {
        var b = new GlassButton(glyph, text, danger: danger, glyphSize: 14) { MinHeight = 44, MinWidth = 44 };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        return b;
    }

    /// <summary>A text box that saves as you type.</summary>
    static GlassTextBox SettingsBox(string placeholder, string value, Action<string> set, double width = double.NaN, bool multiline = false)
    {
        var box = new GlassTextBox(placeholder, value, 14) { Width = width };
        if (multiline)
        {
            box.Box.AcceptsReturn = true;
            box.Box.TextWrapping = TextWrapping.Wrap;
            box.Box.MinHeight = 80;
            box.Box.MaxHeight = 180;
            box.Box.VerticalContentAlignment = VerticalAlignment.Top;
            box.Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        box.Box.TextChanged += (_, _) => set(box.Text);
        AutomationProperties.SetName(box.Box, placeholder);
        return box;
    }

    // ───────── look, your apps ─────────

    void BuildLookSection(StackPanel body, SettingsSession ss)
    {
        var look = SettingsSection(body, "Look");
        var chooser = new LookChooser(AIApp.ParseLook(Prefs.Look), P.SubText);
        chooser.Chosen += l =>
        {
            Prefs.Look = l.ToString();
            SetLook(l);
        };
        SettingsLine(look, "Appearance", "Match Windows follows Windows' light or dark setting; OLED black saves power on OLED screens.", chooser, below: true);
    }

    void BuildAppsSection(StackPanel body, SettingsSession ss)
    {
        var apps = SettingsSection(body, "Your apps, briefing and topics", "Arctolite AI can read your calendar, reminders, mail, notes, feeds and weather on this PC, send you a morning briefing and watch topics on the web.");
        var open = new GlassButton(Glyph.Apps, "Open these settings…");
        open.Click += () =>
        {
            ss.AfterClose = () => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = ShowSuiteSettings());
            ss.Close();
        };
        SettingsLine(apps, "Apps, morning briefing, quick-ask bar and watched topics", null, open, below: true);
    }

    // ───────── web search ─────────

    void BuildSearchSection(StackPanel body, SettingsSession ss)
    {
        var s = ss.S;
        var web = SettingsSection(body, "Web search", "Searches go straight from this PC to the search sites; there's no account and nothing in between.");
        SettingsLine(web, "Never use the internet", "Offline: no web search, no tools that go online and no downloads. Answers come from the model, the offline features (Settings › Offline features) and your own files.", SettingsToggle(s.Offline, v => s.Offline = v));
        SettingsLine(web, "Search the web by default", "The globe in the question box turns it on or off for each question.", SettingsToggle(s.WebSearchByDefault, v => s.WebSearchByDefault = v));
        var focuses = Enum.GetValues<SearchFocus>();
        SettingsLine(web, "Search in", "Where new questions look first. You can change it for each question.", SettingsChips(focuses.Select(FocusName).ToArray(), Array.IndexOf(focuses, Prefs.DefaultFocus), i => Prefs.DefaultFocus = focuses[i]), below: true);
        var times = Enum.GetValues<TimeRange>();
        SettingsLine(web, "From", "Only pages from this time.", SettingsChips(times.Select(TimeName).ToArray(), Array.IndexOf(times, Prefs.DefaultTime), i => Prefs.DefaultTime = times[i]), below: true);
        SettingsLine(web, "Safe search", "Hides explicit results.", SettingsToggle(s.SafeSearch, v => s.SafeSearch = v));
        SettingsLine(web, "Show site icons", "Loads each cited site's icon from that site itself. Off: letters instead, and nothing extra goes online.", SettingsToggle(Prefs.ShowSiteIcons, v => { Prefs.ShowSiteIcons = v; SourceBadge.FetchIcons = v; }));
        SettingsLine(web, "Region", "Like us-en, gb-en, de-de. Empty: from Windows.", SettingsBox("Automatic (from Windows)", s.Region, v => s.Region = v.Trim(), 220));
        var pages = new[] { 3, 4, 5, 6, 8 };
        SettingsLine(web, "Pages to read", "More pages: better answers, a little slower.", SettingsChips(pages.Select(p => p.ToString()).ToArray(), Nearest(pages.Select(x => (double)x).ToArray(), s.PagesToRead), i => s.PagesToRead = pages[i]), below: true);
        var hours = new[] { 1, 6, 24, 72, 168 };
        SettingsLine(web, "Reuse searches for", "The same question again within this time is answered from saved pages.", SettingsChips(new[] { "1 h", "6 h", "1 day", "3 days", "1 week" }, Nearest(hours.Select(x => (double)x).ToArray(), s.CacheHours), i => s.CacheHours = hours[i]), below: true);
        var clear = new GlassButton(Glyph.Delete, "Clear saved searches");
        clear.Click += () => _ = ClearCaches();
        SettingsLine(web, "Saved searches and pages", null, clear);

        var sites = SettingsSection(body, "Sites", "Type a site like bbc.co.uk; several can be separated by commas.");
        SettingsLine(sites, "Prefer these sites", "Searched first and ranked higher.", SiteEditor(s.PreferredSites, "Add a site to prefer"), below: true);
        SettingsLine(sites, "Never use these sites", "Their pages are never read or cited.", SiteEditor(s.BlockedSites, "Add a site to block"), below: true);

        BuildProvidersSection(body, s);
        BuildProviderHealth(body);
    }

    static string FocusName(SearchFocus f) => f switch
    {
        SearchFocus.Web => "Everything",
        SearchFocus.YouTube => "YouTube",
        _ => f.ToString(),
    };

    static string TimeName(TimeRange t) => t switch
    {
        TimeRange.Any => "Any time",
        TimeRange.Day => "Past day",
        TimeRange.Week => "Past week",
        TimeRange.Month => "Past month",
        _ => "Past year",
    };

    /// <summary>A list of sites as removable chips, with a box to add more.</summary>
    FrameworkElement SiteEditor(List<string> list, string placeholder)
    {
        var panel = new StackPanel();
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        panel.Children.Add(chips);
        void Render()
        {
            chips.Children.Clear();
            if (list.Count == 0) { chips.Children.Add(Ui.Text("None", 13.5, Theme.SubText)); return; }
            foreach (var site in list.ToList())
            {
                var host = site;
                var b = new GlassButton(Glyph.Close, host, glyphSize: 11) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetName(b, "Remove " + host);
                b.ToolTip = "Remove " + host;
                b.Click += () => { list.Remove(host); Render(); };
                chips.Children.Add(b);
            }
        }
        var row = new DockPanel();
        var box = new GlassTextBox(placeholder, "", 14);
        AutomationProperties.SetName(box.Box, placeholder);
        var add = new GlassButton(Glyph.Add, "Add") { Margin = new Thickness(8, 0, 0, 0), MinHeight = 44 };
        void Add()
        {
            if (SiteList.Add(list, box.Text) == 0) { if (box.Text.Trim().Length > 0) Toast("That doesn't look like a site (try example.com)."); return; }
            box.Text = "";
            Render();
        }
        add.Click += Add;
        box.Box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Add(); } };
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(add);
        row.Children.Add(box);
        panel.Children.Add(row);
        Render();
        return panel;
    }

    void BuildProvidersSection(StackPanel body, AISettings s)
    {
        var prov = SettingsSection(body, "Search providers", "Tried from the top; the next one is used when one fails or finds nothing.");
        var provList = new StackPanel();
        prov.Children.Add(provList);
        void RenderProviders()
        {
            provList.Children.Clear();
            var all = s.Providers.Concat(Enum.GetValues<SearchProviderKind>().Where(k => !s.Providers.Contains(k))).ToList();
            foreach (var k in all)
            {
                var kind = k;
                bool on = s.Providers.Contains(kind);
                int at = s.Providers.IndexOf(kind);
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var toggle = SettingsToggle(on, v =>
                {
                    if (v && !s.Providers.Contains(kind)) s.Providers.Add(kind);
                    else if (!v) s.Providers.Remove(kind);
                    RenderProviders();
                });
                AutomationProperties.SetName(toggle, "Use " + ProviderName(kind));
                toggle.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(toggle, Dock.Right);
                row.Children.Add(toggle);
                var down = new GlassButton("\uE70D", null, circle: true, glyphSize: 12) { Width = 44, Height = 44, MinWidth = 44, IsEnabled = on && at < s.Providers.Count - 1, Opacity = on && at < s.Providers.Count - 1 ? 1 : 0.3, Margin = new Thickness(0, 0, 4, 0) };
                var up = new GlassButton("\uE70E", null, circle: true, glyphSize: 12) { Width = 44, Height = 44, MinWidth = 44, IsEnabled = on && at > 0, Opacity = on && at > 0 ? 1 : 0.3, Margin = new Thickness(0, 0, 4, 0) };
                AutomationProperties.SetName(up, "Move " + ProviderName(kind) + " up");
                AutomationProperties.SetName(down, "Move " + ProviderName(kind) + " down");
                up.Click += () => { int i = s.Providers.IndexOf(kind); if (i > 0) { s.Providers.RemoveAt(i); s.Providers.Insert(i - 1, kind); RenderProviders(); } };
                down.Click += () => { int i = s.Providers.IndexOf(kind); if (i >= 0 && i < s.Providers.Count - 1) { s.Providers.RemoveAt(i); s.Providers.Insert(i + 1, kind); RenderProviders(); } };
                DockPanel.SetDock(down, Dock.Right);
                DockPanel.SetDock(up, Dock.Right);
                row.Children.Add(down);
                row.Children.Add(up);
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(Ui.Text((on ? $"{at + 1}. " : "") + ProviderName(kind), 15, on ? Theme.Text : Theme.SubText));
                if (kind is SearchProviderKind.DonSeTch or SearchProviderKind.WebSearchRs)
                    name.Children.Add(Ui.Text("A command-line tool you install yourself", 12.5, Theme.SubText));
                row.Children.Add(name);
                if (provList.Children.Count > 0) provList.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                provList.Children.Add(row);
                if (kind is SearchProviderKind.DonSeTch or SearchProviderKind.WebSearchRs && on)
                    provList.Children.Add(ToolPath(kind == SearchProviderKind.DonSeTch ? s.DonSeTchPath : s.WebSearchRsPath, v => { if (kind == SearchProviderKind.DonSeTch) s.DonSeTchPath = v; else s.WebSearchRsPath = v; }));
            }
        }
        RenderProviders();
    }

    /// <summary>How each provider has been doing: a status dot, when it last worked, and whether it's resting after failing.</summary>
    void BuildProviderHealth(StackPanel body)
    {
        var card = SettingsSection(body, "Provider health", "A provider that fails is rested for a while and the next one is used.");
        var list = new StackPanel();
        card.Children.Add(list);
        void Render()
        {
            list.Children.Clear();
            IReadOnlyList<ProviderHealth> health;
            try { health = _engine.ProviderHealth; }
            catch (Exception ex) { Log.Warn("AI provider health: " + ex.Message); health = Array.Empty<ProviderHealth>(); }
            var now = DateTimeOffset.Now;
            if (health.Count == 0) list.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = Ui.Text("Nothing to show yet: ask something with web search on.", 13.5, Theme.SubText, wrap: true) });
            foreach (var h in health)
            {
                bool cooling = h.CoolingUntil is { } until && until > now;
                var (brush, state) = !h.Enabled ? (IdleBrush, "Off")
                    : cooling ? (WarnBrush, $"Resting until {h.CoolingUntil!.Value.ToLocalTime():t}")
                    : h.LastSuccess is not null ? (GoodBrush, "Working")
                    : (IdleBrush, "Not used yet");
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = brush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0) };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(ProviderName(h.Provider) + " · " + state, 15, Theme.Text, wrap: true));
                var detail = new List<string>();
                if (h.LastSuccess is { } ok) detail.Add("Last worked " + SheetFormat.Ago(ok, now));
                if (cooling && !string.IsNullOrWhiteSpace(h.LastProblem)) detail.Add(h.LastProblem!);
                else if (!cooling && h.LastSuccess is null && !string.IsNullOrWhiteSpace(h.LastProblem)) detail.Add("Last problem: " + h.LastProblem);
                if (detail.Count > 0) text.Children.Add(Ui.Text(string.Join(" · ", detail), 12.5, Theme.SubText, wrap: true));
                row.Children.Add(text);
                AutomationProperties.SetName(row, ProviderName(h.Provider) + ": " + state + (detail.Count > 0 ? ". " + string.Join(". ", detail) : ""));
                if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
                list.Children.Add(row);
            }
        }
        Render();
        var reset = new GlassButton(Glyph.Refresh, "Reset");
        reset.Click += () =>
        {
            try { _engine.ResetSearchBackoff(); } catch (Exception ex) { Log.Warn("AI reset providers: " + ex.Message); }
            Render();
            Toast("Search providers will be tried again from the top");
        };
        var resetCard = SettingsSection(body, "Reset search providers");
        SettingsLine(resetCard, "Try every provider again", "Providers that failed are skipped for a while; this tries them all again now.", reset);
    }

    async Task ClearCaches()
    {
        var store = _engine.Store;
        try { await Task.Run(store.ClearCache); Toast("Saved searches and pages cleared"); }
        catch (Exception ex) { Toast(ex.Message); }
    }

    FrameworkElement ToolPath(string value, Action<string> set)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var box = new GlassTextBox("Path to the program (empty: look on PATH)", value, 13.5);
        box.Box.TextChanged += (_, _) => set(box.Text.Trim());
        var browse = new GlassButton(Glyph.FolderOpen, null) { Margin = new Thickness(8, 0, 0, 0), Width = 48 };
        AutomationProperties.SetName(browse, "Browse for the program");
        browse.Click += () =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Title = "Choose the program", Filter = "Programs (*.exe)|*.exe|All files|*.*" };
            if (dlg.ShowDialog(this) == true) box.Text = dlg.FileName;
        };
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(box);
        return row;
    }

    static string ProviderName(SearchProviderKind k) => k switch
    {
        SearchProviderKind.DuckDuckGo => "DuckDuckGo",
        SearchProviderKind.DonSeTch => "DonSeTch",
        SearchProviderKind.WebSearchRs => "websearch-rs",
        _ => k.ToString(),
    };
}
