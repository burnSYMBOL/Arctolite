using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.News;

namespace Arctolite.UI.Apps.AI.Suite;

/// <summary>
/// The quick-ask bar: a small floating glass bar at the top centre of the screen (Ctrl+Alt+A by default) where you
/// type a question and the answer streams right in it. It uses the same engine as the Arctolite AI window and keeps
/// its questions in one stored chat, "Quick questions" (so follow-ups have context and "Open in Arctolite AI" shows the
/// whole thing). Web search is on unless switched off in the bar. Ctrl+Alt+V opens it with the clipboard's text or
/// picture attached.
/// </summary>
internal sealed class QuickAskBar : Window
{
    static QuickAskBar? _bar;
    const string ConversationTitle = "Quick questions";

    /// <summary>True while the bar is shown or still answering (the engine must stay loaded).</summary>
    public static bool InUse => _bar is { } b && (b.IsVisible || b._cts is not null);

    /// <summary>
    /// Arctolite AI's lock (Windows Hello/PIN) is on, here or as saved by the other process: the bar and Spotlight
    /// mustn't show answers or open the stored chat without it. Read from disk at most every few seconds.
    /// </summary>
    public static bool AILocked
    {
        get
        {
            if (AIApp.Prefs.LockEnabled) return true;
            if (DateTime.UtcNow - _lockReadAt > TimeSpan.FromSeconds(5))
            {
                _lockOnDisk = SuiteData.ReadJson<AIWindowPrefs>(Path.Combine(SuiteData.Default.AIDir, "window.json"))?.LockEnabled == true;
                _lockReadAt = DateTime.UtcNow;
            }
            return _lockOnDisk;
        }
    }
    static bool _lockOnDisk;
    static DateTime _lockReadAt = DateTime.MinValue;

    /// <summary>Locked: the bar goes (with whatever it showed) and Arctolite AI opens, which asks to unlock.</summary>
    static bool SendToLock()
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled) { HideForGate(); return true; } // AI features are off in Settings: nothing opens
        if (!AILocked) return false;
        if (_bar is { } b) { b._cts?.Cancel(); b.Clear(); if (b.IsVisible) b.HideBar(); }
        AIApp.Open(null);
        return true;
    }

    /// <summary>"Use AI features" was switched off: the bar stops answering, forgets what it showed and goes.</summary>
    public static void HideForGate()
    {
        if (_bar is not { } b) return;
        b._cts?.Cancel();
        b.Clear();
        if (b.IsVisible) b.HideBar();
    }

    /// <summary>Forgets what the bar showed (the answer, the clipboard, the chat it continues).</summary>
    void Clear()
    {
        _text.Clear();
        _sources = new();
        _clipText = null;
        _clipImage = null;
        _ctxUrl = null;
        _ctxFile = null;
        _ctxImage = null;
        _ctxLabel = null;
        _suggest = null;
        _conversation = 0;
        _lastQuestion = "";
        _box.Text = "";
        _actionArea.Children.Clear();
        _answer.SetText("");
        _answerArea.Visibility = Visibility.Collapsed;
        RenderChips();
        SetPlaceholder("Ask Arctolite AI");
    }

    public static void Toggle()
    {
        if (SendToLock()) return;
        var b = _bar ??= new QuickAskBar();
        if (b.IsVisible && b.IsActive) b.HideBar();
        else
        {
            // The app that was in front (Browser, Photos, Notes…): offered as a chip, never included without a tap.
            b._suggest = b._ctxLabel is null && b._clipText is null && b._clipImage is null ? Arctolite.UI.Apps.AppContexts.LastActive() : null;
            b.RenderChips();
            b.ShowBar();
        }
    }

    /// <summary>
    /// "Ask AI" in an app's top bar: the bar opens with what the app shows (selected text or the note/e-mail's text, the
    /// page, the file or the picture) as a chip. Nothing is asked until the user sends a question.
    /// </summary>
    public static void AskAbout(Arctolite.UI.Apps.IAppContext? context, string appName)
    {
        if (SendToLock()) return;
        var b = _bar ??= new QuickAskBar();
        b.ShowBar();
        if (context is not null && Arctolite.UI.Apps.AppContextInfo.HasContent(context)) b.TakeContext(context, appName);
        else
        {
            b.Clear();
            b.SetPlaceholder("Ask Arctolite AI about " + appName.Replace("Arctolite ", ""));
        }
    }

    void TakeContext(Arctolite.UI.Apps.IAppContext c, string appName)
    {
        _clipText = null;
        _clipImage = null;
        _ctxUrl = null;
        _ctxFile = null;
        _ctxImage = null;
        _suggest = null;
        string what;
        if (!string.IsNullOrWhiteSpace(c.SelectedText))
        {
            _clipText = c.SelectedText!.Length > 30_000 ? c.SelectedText[..30_000] : c.SelectedText;
            what = "Ask about this text (Enter: explain it)";
        }
        else if (c.CurrentUrl is { } u && u.Scheme is "http" or "https")
        {
            _ctxUrl = u.AbsoluteUri;
            what = "Ask about this page (Enter: summarise it)";
        }
        else if (c.CurrentFile is { } f && SuiteLink.IsImage(f))
        {
            _ctxImage = Task.Run(() => { try { return ImagePrep.ToJpeg(File.ReadAllBytes(f)) is { } j ? new AIImage(f, j, "image/jpeg") : null; } catch { return null; } });
            what = "Ask about this picture (Enter: describe it)";
        }
        else if (c.CurrentFile is { } doc && Arctolite.Core.Apps.AI.DocumentReader.CanAttach(doc))
        {
            _ctxFile = doc;
            what = "Ask about this file (Enter: summarise it)";
        }
        else if (c.CurrentImage is { } bmp && EncodeJpeg(bmp) is { } jpg)
        {
            _clipImage = new AIImage("picture.jpg", jpg, "image/jpeg");
            what = "Ask about this picture (Enter: describe it)";
        }
        else { SetPlaceholder("Ask Arctolite AI"); RenderChips(); return; }
        _ctxLabel = appName.Replace("Arctolite ", "") + (c.Description.Length > 0 ? " · " + c.Description : "");
        // The app's own content is the subject: answered from it, not the web (the globe turns it back on).
        if (_ctxUrl is null && _webOn) { _webOn = false; UpdateWeb(); }
        SetPlaceholder(what);
        RenderChips();
    }

    /// <summary>A picture from an app (not a file), scaled to at most 1600 px, as JPEG. UI thread (the bitmap may not be frozen).</summary>
    static byte[]? EncodeJpeg(BitmapSource bmp)
    {
        try
        {
            BitmapSource src = bmp;
            double k = Math.Min(1.0, 1600.0 / Math.Max(1, Math.Max(bmp.PixelWidth, bmp.PixelHeight)));
            if (k < 1) src = new TransformedBitmap(bmp, new ScaleTransform(k, k));
            var enc = new JpegBitmapEncoder { QualityLevel = 88 };
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        catch (Exception ex) { Log.Info("Ask AI picture: " + ex.Message); return null; }
    }

    /// <summary>Opens the bar with the clipboard's text or picture attached.</summary>
    public static void AskAboutClipboard()
    {
        if (SendToLock()) return;
        var b = _bar ??= new QuickAskBar();
        b.ShowBar();
        b.TakeClipboard();
    }

    /// <summary>ArctoliteAI.exe is closing: the bar mustn't keep the process alive.</summary>
    public static void CloseForExit()
    {
        if (_bar is { } b) { b._cts?.Cancel(); b._closing = true; b.Close(); }
        _bar = null;
    }

    readonly AppPalette P = AppPalette.For(AIApp.ParseLook(AIApp.Prefs.Look));
    readonly GlassTextBox _box = new("Ask Arctolite AI");
    readonly GlassButton _web, _open, _copy, _speak, _askBtn, _sumBtn;
    readonly MarkdownView _answer;
    readonly TextBlock _status;
    readonly ScrollViewer _scroll;
    readonly StackPanel _answerArea = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 6, 2) };
    readonly WrapPanel _chips = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(54, 0, 12, 6) };
    readonly StackPanel _actionArea = new() { Margin = new Thickness(0, 6, 0, 0) };
    readonly DispatcherTimer _render = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer _release = new() { Interval = TimeSpan.FromMinutes(10) };
    ISpeaker? _speaker;
    readonly StringBuilder _text = new();
    List<AISource> _sources = new();
    bool _webOn = SuiteSettings.Load(SuiteData.Default).QuickAskWebSearch;
    bool _dirty, _closing;
    CancellationTokenSource? _cts;
    string _lastQuestion = "";
    long _conversation;
    string? _clipText;
    AIImage? _clipImage;
    /// <summary>From an app's "Ask AI": a page, a file, a picture file being prepared, and the chip's label.</summary>
    string? _ctxUrl, _ctxFile, _ctxLabel;
    Task<AIImage?>? _ctxImage;
    /// <summary>The app that was in front when the bar opened (offered as a chip).</summary>
    (Arctolite.UI.Apps.IAppContext Context, string App)? _suggest;

    QuickAskBar()
    {
        Title = "Ask Arctolite AI";
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        CompositedWindow.Setup(this, "Quick Ask bar");
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        SizeToContent = SizeToContent.Height;
        Width = 760;
        FontFamily = Theme.UiFont;

        var glass = new Border
        {
            CornerRadius = new CornerRadius(28),
            Background = new SolidColorBrush(P.IsLight ? Color.FromArgb(0xF2, 0xF7, 0xF7, 0xFA) : Color.FromArgb(0xF0, 0x1E, 0x1E, 0x22)),
            BorderBrush = P.IsLight ? new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 10),
            Margin = new Thickness(24, 14, 24, 34),
            Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 8, Opacity = 0.45, Color = Colors.Black, Direction = 270 },
        };
        var stack = new StackPanel();

        var row = new Grid { MinHeight = 56 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var spark = Ui.Icon(Glyph.Smart, 22, P.AccentText);
        spark.Margin = new Thickness(12, 0, 10, 0);
        spark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(spark);
        _box.Box.FontSize = 19;
        _box.Box.Foreground = P.Text;
        _box.Box.CaretBrush = P.Text;
        if (_box.Children[0] is Border frame) { frame.Background = Brushes.Transparent; frame.BorderThickness = new Thickness(0); }
        if (_box.Children[1] is TextBlock placeholder) { placeholder.Foreground = P.SubText; placeholder.FontSize = 19; }
        _box.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_box, 1);
        row.Children.Add(_box);
        // One place for both: Summarise what the app shows (or describe a picture), or Ask the typed question.
        _sumBtn = TextButton("\uE8FD", "Summarise", () => _ = Ask(summarise: true));
        _sumBtn.Margin = new Thickness(6, 0, 0, 0);
        _sumBtn.VerticalAlignment = VerticalAlignment.Center;
        _sumBtn.ToolTip = "Summarise what's attached";
        Grid.SetColumn(_sumBtn, 2);
        row.Children.Add(_sumBtn);
        _askBtn = new GlassButton(null, "Ask", accent: true) { MinHeight = 40, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _askBtn.ToolTip = "Ask (Enter)";
        _askBtn.Click += () => _ = Ask();
        Grid.SetColumn(_askBtn, 3);
        row.Children.Add(_askBtn);
        _web = SmallButton(Glyph.Globe, "Search the web", ToggleWeb);
        Grid.SetColumn(_web, 4);
        row.Children.Add(_web);
        var close = SmallButton(Glyph.Close, "Close (Esc)", HideBar);
        Grid.SetColumn(close, 5);
        row.Children.Add(close);
        stack.Children.Add(row);
        stack.Children.Add(_chips);

        _status = Ui.Text("", 13, P.SubText);
        _status.Margin = new Thickness(6, 0, 6, 6);
        _answer = new MarkdownView(new MdStyle
        {
            P = P, Size = 15.5,
            Source = n => _sources.FirstOrDefault(s => s.Number == n),
            OpenLink = url => { HideBar(); WebLinks.Open(url); },
            Copy = t => CopyText(t),
        });
        _scroll = new ScrollViewer { Content = _answer, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(6, 0, 6, 0) };
        _answerArea.Children.Add(new Border { Height = 1, Background = P.Line, Margin = new Thickness(0, 4, 0, 10) });
        _answerArea.Children.Add(_status);
        _answerArea.Children.Add(_scroll);
        _answerArea.Children.Add(_actionArea);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        _open = TextButton(Glyph.NewWindow, "Open in Arctolite AI", OpenInApp);
        _copy = TextButton(Glyph.Copy, "Copy", () => CopyText(Md.Plain(_text.ToString())));
        _speak = TextButton(Glyph.Volume, "Speak", () => _ = Speak());
        buttons.Children.Add(_open);
        buttons.Children.Add(_copy);
        buttons.Children.Add(_speak);
        _answerArea.Children.Add(buttons);
        stack.Children.Add(_answerArea);
        glass.Child = stack;
        Content = glass;
        UpdateWeb();

        _box.Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; _ = Ask(); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; if (_cts is not null) _cts.Cancel(); else HideBar(); }
        };
        Deactivated += (_, _) => { if (!_closing && IsVisible) HideBar(); };
        var seen = Seen.Presence.For(this); // 3.17: no layout while nobody can see the bar; catches up when seen
        _render.Tick += (_, _) => { if (seen.IsSeen) Flush(); };
        seen.Changed += (_, _) => { if (seen.IsSeen) Flush(); };
        _release.Tick += (_, _) => { _release.Stop(); if (!IsVisible && _cts is null) AIApp.ReleaseEngineIfUnused(); };
        Closing += (s, e) => { if (!_closing) { e.Cancel = true; HideBar(); } };
    }

    GlassButton SmallButton(string glyph, string tip, Action click)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 42, Height = 42, MinWidth = 42, MinHeight = 42, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.SetRest(Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        b.SetForeground(P.SubText);
        b.ToolTip = tip;
        AutomationProperties.SetName(b, tip);
        b.Click += click;
        return b;
    }

    GlassButton TextButton(string glyph, string text, Action click)
    {
        var b = new GlassButton(glyph, text, glyphSize: 14) { Margin = new Thickness(0, 0, 8, 0), MinHeight = 40 };
        b.SetRest(P.Card);
        b.BorderBrush = P.Line;
        b.SetForeground(P.Text);
        b.Click += click;
        return b;
    }

    void ToggleWeb()
    {
        _webOn = !_webOn;
        UpdateWeb();
    }

    void UpdateWeb()
    {
        _web.SetAccent(_webOn);
        if (!_webOn) { _web.SetRest(Brushes.Transparent); _web.SetForeground(P.SubText); }
        _web.ToolTip = _webOn ? "Web search is on" : "Web search is off";
        AutomationProperties.SetItemStatus(_web, _webOn ? "On" : "Off");
    }

    void ShowBar()
    {
        _release.Stop();
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(24, area.Height * 0.08);
        if (!IsVisible) Show();
        Activate();
        _box.Box.Focus();
        Keyboard.Focus(_box.Box);
        _box.Box.SelectAll();
    }

    void HideBar()
    {
        _speaker?.Stop();
        Hide();
        _release.Stop();
        _release.Start();
    }

    void TakeClipboard()
    {
        _clipText = null;
        _clipImage = null;
        try
        {
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bmp)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                _clipImage = new AIImage("clipboard.png", ms.ToArray(), "image/png");
            }
            else if (Clipboard.ContainsText()) _clipText = Clipboard.GetText();
        }
        catch (Exception ex) { Log.Info("Clipboard: " + ex.Message); }
        if (_clipText is { } t && t.Length > 30_000) _clipText = t[..30_000];
        RenderChips();
        if (_clipText is null && _clipImage is null) SetStatus("There's no text or picture on the clipboard.");
        else
        {
            // Text from the clipboard is the subject: answered from it, not the web (the globe turns it back on).
            if (_clipText is not null && _webOn) { _webOn = false; UpdateWeb(); }
            SetPlaceholder(_clipImage is not null ? "Ask about this picture (Enter: describe it)" : "Ask about this text (Enter: explain it)");
        }
    }

    void SetPlaceholder(string text) { if (_box.Children[1] is TextBlock t) t.Text = text; }

    void RenderChips()
    {
        RenderChipRow();
        // Summarise needs something to summarise: what's attached, or the app on offer (one tap takes it).
        bool hasContent = _clipImage is not null || _clipText is not null || _ctxUrl is not null || _ctxFile is not null || _ctxImage is not null;
        bool picture = _clipImage is not null || _ctxImage is not null;
        _sumBtn.Visibility = hasContent || _suggest is not null ? Visibility.Visible : Visibility.Collapsed;
        _sumBtn.Text = picture ? "Describe" : "Summarise";
        _sumBtn.ToolTip = picture ? "Describe the picture" : "Summarise what's attached";
    }

    void RenderChipRow()
    {
        _chips.Children.Clear();
        bool any = _clipImage is not null || _clipText is not null || _ctxUrl is not null || _ctxFile is not null || _ctxImage is not null;
        string? label = _ctxLabel is { } l && any ? l
            : _clipImage is not null ? "Picture from the clipboard" : _clipText is { } t ? $"Clipboard text · {AIText.CountWords(t)} words" : null;
        if (label is null && _suggest is { } sg)
        {
            // Offer the app that was in front; one tap includes it.
            var offer = TextButton(Glyph.Add, "About " + sg.App.Replace("Arctolite ", "") + (sg.Context.Description.Length > 0 ? " · " + sg.Context.Description : ""), () => TakeContext(sg.Context, sg.App));
            offer.MinHeight = 36;
            _chips.Children.Add(offer);
            _chips.Visibility = Visibility.Visible;
            return;
        }
        if (label is null) { _chips.Visibility = Visibility.Collapsed; return; }
        var chip = new DockPanel();
        var x = SmallButton(Glyph.Close, "Remove", () => { _clipText = null; _clipImage = null; _ctxUrl = null; _ctxFile = null; _ctxImage = null; _ctxLabel = null; SetPlaceholder("Ask Arctolite AI"); RenderChips(); });
        x.Width = x.Height = x.MinWidth = x.MinHeight = 32;
        DockPanel.SetDock(x, Dock.Right);
        chip.Children.Add(x);
        var name = Ui.Text(label, 13.5, P.Text);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(12, 0, 4, 0);
        chip.Children.Add(name);
        _chips.Children.Add(new Border { Child = chip, Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Height = 36 });
        _chips.Visibility = Visibility.Visible;
    }

    void SetStatus(string? text)
    {
        _status.Text = text ?? "";
        _status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        _answerArea.Visibility = Visibility.Visible;
    }

    async Task Ask(bool summarise = false)
    {
        if (_cts is not null) return;
        if (SendToLock()) return;
        // Summarise with nothing attached yet: the app on offer is the subject.
        if (summarise && _clipText is null && _clipImage is null && _ctxUrl is null && _ctxFile is null && _ctxImage is null && _suggest is { } sg)
            TakeContext(sg.Context, sg.App);
        var typed = summarise ? "" : _box.Text.Trim();
        if (typed.Length == 0 && _clipText is null && _clipImage is null && _ctxUrl is null && _ctxFile is null && _ctxImage is null) return;
        string question = typed;
        IReadOnlyList<AIImage>? images = null;
        string? url = _ctxUrl;
        string? file = _ctxFile;
        if (_ctxImage is { } pending)
        {
            SetStatus("Reading the picture…");
            _clipImage = await pending;
            if (_clipImage is null) { SetStatus("That picture couldn't be read."); _ctxImage = null; return; }
        }
        _ctxUrl = null;
        _ctxFile = null;
        _ctxImage = null;
        _ctxLabel = null;
        if (url is not null && question.Length == 0) question = "Summarise this page.";
        if (file is not null && question.Length == 0) question = "Summarise this.";
        if (_clipImage is not null) { images = new[] { _clipImage }; if (question.Length == 0) question = "Describe this picture."; }
        else if (_clipText is not null) question = (question.Length == 0 ? summarise ? "Summarise this." : "Explain this." : question) + "\n\n\"\"\"\n" + _clipText + "\n\"\"\"";
        _lastQuestion = typed.Length > 0 ? typed : question;
        _clipText = null;
        _clipImage = null;
        RenderChips();
        SetPlaceholder("Ask a follow-up");
        _box.Text = "";

        var engine = AIApp.Engine;
        _text.Clear();
        _sources = new();
        _answer.Invalidate();
        _actionArea.Children.Clear();
        if (!engine.IsInstalled)
        {
            SetStatus("Arctolite AI needs its one-time setup first. Tap “Open in Arctolite AI”.");
            return;
        }
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        SetStatus(_webOn ? "Searching the web…" : "Thinking…");
        _render.Start();
        // Conversations made while this question runs: ours, but maybe also one the Arctolite AI window started at the
        // same moment (the engine's event is for every caller), so ours is picked by its question below.
        var created = new System.Collections.Concurrent.ConcurrentQueue<long>();
        void OnCreated(long id) => created.Enqueue(id);
        engine.ConversationCreated += OnCreated;
        try
        {
            if (engine.Status.State is not (AIState.Ready or AIState.Busy)) { SetStatus("Loading the model…"); await engine.StartAsync(ct); }
            _conversation = await Task.Run(() => QuickConversation(engine), ct);
            IReadOnlyList<AIDocument>? docs = null;
            if (file is not null)
            {
                SetStatus("Reading " + Path.GetFileName(file) + "…");
                docs = await Task.Run(() => DocumentReader.Read(file), ct) is { } d ? new[] { d } : null;
                if (docs is null) { SetStatus(Path.GetFileName(file) + " couldn't be read."); return; }
            }
            var options = new AskOptions(_webOn && url is null, docs) { Images = images, Length = AnswerLength.Short, Url = url };
            await foreach (var ev in engine.AskAsync(_conversation, question, options, ct).WithCancellation(ct))
            {
                switch (ev)
                {
                    case AIStep step: SetStatus(step.Stage == "search" ? $"Searching {step.Text}…" : step.Text); break;
                    case AISourcesFound found: _sources = found.Sources.ToList(); _answer.Invalidate(); _dirty = true; break;
                    case AIToolResult tool:
                        if (tool.Output.Action is { } action) ShowAction(action);
                        if (tool.Output.Instant && tool.Output.Markdown is { } md) { _text.Clear(); _text.Append(md); _dirty = true; }
                        break;
                    case AIToken token: if (_status.Visibility == Visibility.Visible) SetStatus(null); _text.Append(token.Text); _dirty = true; break;
                    case AIFailed failed: SetStatus(failed.Message); break;
                    case AIDone: SetStatus(null); break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { SetStatus(_text.Length > 0 ? "Stopped" : "Stopped before answering."); }
        catch (Exception ex) { Log.Warn("Quick ask: " + ex.Message); SetStatus("That didn't work: " + ex.Message); }
        finally
        {
            engine.ConversationCreated -= OnCreated;
            if (_cts == cts) _cts = null;
            cts.Dispose();
            _render.Stop();
            Flush();
            if (!created.IsEmpty)
            {
                var ids = created.ToArray();
                _ = Task.Run(() =>
                {
                    if (OwnConversation(engine, ids, question) is not { } id) return;
                    Dispatcher.BeginInvoke(() => _conversation = id);
                    RememberConversation(engine, id);
                });
            }
            if (!IsVisible) { _release.Stop(); _release.Start(); }
        }
    }

    /// <summary>
    /// The "Quick questions" chat, made here when there's none yet (so the engine doesn't announce a new conversation
    /// the Arctolite AI window could take for its own). 0 with a store that can't make one: the question makes it.
    /// </summary>
    static long QuickConversation(IAIEngine engine)
    {
        long id = QuickId();
        try
        {
            if (engine.Store is AIStore store)
            {
                if (id > 0 && store.ConversationExists(id)) return id;
                id = store.CreateConversation(ConversationTitle);
                SuiteFile.Write(Path.Combine(SuiteData.Default.AIDir, "quick.json"), new QuickChat { Id = id });
                return id;
            }
            return id > 0 && engine.Store.Conversations(10_000).Any(c => c.Id == id) ? id : 0;
        }
        catch (Exception ex) { Log.Info("Quick questions chat: " + ex.Message); return 0; }
    }

    /// <summary>Of the conversations made while a question ran, the one whose first question is that question.</summary>
    static long? OwnConversation(IAIEngine engine, long[] ids, string question)
    {
        foreach (var id in ids)
        {
            try
            {
                var first = engine.Store.Messages(id).FirstOrDefault(m => m.Role == "user");
                if (first is not null && first.Text.Trim() == question.Trim()) return id;
            }
            catch (Exception) { }
        }
        return null;
    }

    static long QuickId() => SuiteData.ReadJson<QuickChat>(Path.Combine(SuiteData.Default.AIDir, "quick.json"))?.Id ?? 0;

    sealed class QuickChat { public long Id { get; set; } }

    static void RememberConversation(IAIEngine engine, long id)
    {
        try
        {
            SuiteFile.Write(Path.Combine(SuiteData.Default.AIDir, "quick.json"), new QuickChat { Id = id });
            engine.Store.Rename(id, ConversationTitle);
        }
        catch (Exception ex) { Log.Info("Quick questions chat: " + ex.Message); }
    }

    void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        _answer.SetText(_text.ToString());
        _answerArea.Visibility = Visibility.Visible;
        _scroll.ScrollToEnd();
    }

    /// <summary>A suite action (add a reminder…): a button, then a confirm line; nothing is saved before Confirm.</summary>
    void ShowAction(ToolAction action)
    {
        _actionArea.Children.Clear();
        if (!SuiteActions.CanExecute(action)) return;
        var b = TextButton(Glyph.Add, action.Label, async () =>
        {
            _actionArea.Children.Clear();
            var text = Ui.Text(await SuiteActions.DescribeAsync(action), 14, P.Text, wrap: true);
            text.Margin = new Thickness(0, 0, 0, 8);
            _actionArea.Children.Add(text);
            var row = new WrapPanel();
            var confirm = new GlassButton(Glyph.Check, "Confirm", accent: true) { Margin = new Thickness(0, 0, 8, 0) };
            var cancel = TextButton(Glyph.Close, "Cancel", () => _actionArea.Children.Clear());
            confirm.Click += async () =>
            {
                _actionArea.Children.Clear();
                var r = await SuiteActions.ExecuteAsync(action);
                var done = Ui.Text(r.Message, 14, r.Ok ? P.Text : Brushes.IndianRed, wrap: true);
                _actionArea.Children.Add(done);
                if (r.Ok && r.App is not null)
                {
                    var show = TextButton(Glyph.Open, "Show", () => { HideBar(); SuiteActions.Show(r); });
                    show.Margin = new Thickness(0, 8, 0, 0);
                    _actionArea.Children.Add(show);
                }
            };
            row.Children.Add(confirm);
            row.Children.Add(cancel);
            _actionArea.Children.Add(row);
        });
        _actionArea.Children.Add(b);
        _answerArea.Visibility = Visibility.Visible;
    }

    void OpenInApp()
    {
        HideBar();
        if (SendToLock()) return;
        if (_conversation > 0) AIApp.OpenConversation(_conversation);
        else AIApp.Open(_lastQuestion.Length > 0 ? "ask:" + _lastQuestion : null);
    }

    void CopyText(string text)
    {
        if (text.Trim().Length == 0) return;
        try { Clipboard.SetText(text); SetStatus("Copied"); }
        catch { SetStatus("The clipboard is busy. Try again."); }
    }

    /// <summary>Reads the answer aloud with the voice chosen in Arctolite AI's settings (Windows voice or Piper).</summary>
    async Task Speak()
    {
        if (_speaker?.IsSpeaking == true) { _speaker.Stop(); return; }
        var prefs = AIApp.Prefs;
        var (kind, voice) = AIVoice.Effective(prefs); // the chosen voice, or (Automatic) the one shared by every app
        if (!prefs.VoiceChosen && kind == Arctolite.Core.Speech.VoiceKind.Windows)
        {
            // The first reading with no natural voice on this PC: offer one (3.7).
            await Arctolite.UI.Voices.VoiceFirstUse.AskAsync(null, System.Globalization.CultureInfo.CurrentUICulture.Name);
            AIVoice.Forget();
            (kind, voice) = AIVoice.Effective(prefs);
        }
        if (kind == Arctolite.Core.Speech.VoiceKind.Piper && (!SpeechAssets.Piper.IsReady || !SpeechAssets.Voice(voice).IsReady)
            || kind == Arctolite.Core.Speech.VoiceKind.Kokoro && !SpeechAssets.KokoroReady)
        {
            SetStatus("Download the natural voice in Arctolite AI's settings first.");
            return;
        }
        try
        {
            bool match = kind switch
            {
                Arctolite.Core.Speech.VoiceKind.Piper => _speaker is PiperSpeaker,
                Arctolite.Core.Speech.VoiceKind.Kokoro => _speaker is Arctolite.UI.Voices.KokoroSpeaker,
                _ => _speaker is WindowsSpeaker,
            };
            if (_speaker is null || !match)
            {
                _speaker?.Dispose();
                _speaker = kind switch
                {
                    Arctolite.Core.Speech.VoiceKind.Piper => new PiperSpeaker(),
                    Arctolite.Core.Speech.VoiceKind.Kokoro => new Arctolite.UI.Voices.KokoroSpeaker(),
                    _ => new WindowsSpeaker(),
                };
                _speaker.Failed += m => SetStatus("Reading aloud didn't work.");
            }
            if (_speaker is WindowsSpeaker w) w.Configure(prefs.WindowsVoice, prefs.SpeechSpeed, prefs.SpeechPitch);
            else if (_speaker is PiperSpeaker p) p.Configure(voice, prefs.SpeechSpeed);
            else if (_speaker is Arctolite.UI.Voices.KokoroSpeaker k) k.Configure(voice, prefs.SpeechSpeed);
            _speaker.SpeakAll(_text.ToString(), this);
        }
        catch (Exception ex) { Log.Warn("Quick ask speech: " + ex.Message); SetStatus("Reading aloud didn't work."); }
        return;
    }
}
