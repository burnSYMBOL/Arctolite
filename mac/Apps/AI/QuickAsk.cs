using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Quick questions from anywhere: the shortcut, the bar it opens and, if wanted, the menu bar item that keeps both while
/// the window is closed. Waiting costs nothing: macOS watches for the key, and the model is only loaded for a question.
/// </summary>
internal static class QuickAsk
{
    static QuickAskBar? _bar; static TrayIcon? _item; static readonly DispatcherTimer Rest = new() { Interval = TimeSpan.FromMinutes(5) }; static bool _wired;
    internal static QuickAskBar? Bar => _bar;
    /// <summary>Why the shortcut doesn't work now (null: it does, or it's off).</summary>
    internal static string? Trouble { get; private set; }
    internal static bool InMenuBar => _item is not null || MacApp.Headless && AIApp.Prefs.StayInMenuBar;
    internal static KeyCombo Keys => new(AIApp.Prefs.QuickKey, AIApp.Prefs.QuickMods);
    internal static string KeyLabel => QuickKeys.Label(Keys, AIApp.Prefs.QuickKeyName);

    /// <summary>Brings the shortcut and the menu bar item in line with the settings.</summary>
    internal static void Apply()
    {
        if (!_wired) { _wired = true; Rest.Tick += (_, _) => { Rest.Stop(); LetGo(); }; }
        var p = AIApp.Prefs; Trouble = null;
        if (!p.QuickAsk) QuickKeys.Release();
        else if (!QuickKeys.Take(Keys, Toggle)) Trouble = $"{KeyLabel} is taken by another app, so the quick-ask bar can't open with it. Choose other keys here.";
        if (_item is not null || p.StayInMenuBar) MenuItem(p.StayInMenuBar);
    }

    static void MenuItem(bool on)
    {
        if (MacApp.Headless || Application.Current is not { } app) return;
        _item?.Dispose(); _item = null; if (!on) { TrayIcon.SetIcons(app, new TrayIcons()); return; }
        var m = new NativeMenu();
        void Add(string text, Action act) { var i = new NativeMenuItem(text); i.Click += (_, _) => act(); m.Items.Add(i); }
        Add("Ask a Question" + (AIApp.Prefs.QuickAsk && Trouble is null ? "   " + KeyLabel : ""), Show); Add("Open Arctolite AI", AIApp.ShowWindow); m.Items.Add(new NativeMenuItemSeparator()); Add("Quit Arctolite AI", () => (app.ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown());
        using var picture = new MemoryStream(); Symbols.Picture("sparkles", 44)?.Save(picture); if (picture.Length == 0) return; picture.Position = 0;
        _item = new TrayIcon { Icon = new WindowIcon(picture), ToolTipText = "Arctolite AI", Menu = m }; MacOSProperties.SetIsTemplateIcon(_item, true);
        TrayIcon.SetIcons(app, new TrayIcons { _item });
    }

    internal static void Toggle() { if (_bar is { IsVisible: true }) _bar.HideBar(); else Show(); }

    internal static void Show()
    {
        if (AIApp.Window is not { } w) return;
        // Locked: the window comes and asks first; the bar opens after that.
        if (w.IsLocked) { AIApp.ShowWindow(); w.WhenOpen(Show); return; }
        Rest.Stop();
        if (_bar is { Busy: false } old && old.OutOfDate) { old.Discard(); _bar = null; }
        (_bar ??= new QuickAskBar()).ShowBar();
    }

    /// <summary>With no window and no bar on screen, the model goes after a few minutes, whatever the settings say about keeping it.</summary>
    internal static void BarHidden() { if (AIApp.Window is { IsVisible: false }) { Rest.Stop(); Rest.Start(); } }
    static void LetGo()
    {
        if (AIApp.Window is not { IsVisible: false } || _bar is { IsVisible: true } or { Busy: true } || AIApp.Settings.LocalApi) return;
        _ = AIApp.Engine.StopAsync();
    }
    /// <summary>For the checks: as if the minutes had passed.</summary>
    internal static void RestNow() { if (Rest.IsEnabled) { Rest.Stop(); LetGo(); } }

    /// <summary>The window was locked: what the bar showed goes too.</summary>
    internal static void Forget() { _bar?.Discard(); _bar = null; }
    internal static void ShutDown() { QuickKeys.Release(); Rest.Stop(); Forget(); if (_item is not null) MenuItem(false); }
}

/// <summary>
/// The quick-ask bar: a small floating bar near the top of the screen where you type a question and the answer appears
/// under it. It uses the window's engine; each time it's opened anew a chat begins, kept with the others in the folder
/// "Quick questions". Like the window it only searches the web when told to.
/// </summary>
internal sealed class QuickAskBar : Window
{
    protected override Type StyleKeyOverride => typeof(Window);
    internal const string FolderName = "Quick questions";
    readonly AppPalette P = AppPalette.For(AIApp.Prefs.Look);
    readonly GlassTextBox _box = new("Ask Arctolite AI");
    readonly GlassButton _web, _copy, _speak, _send; readonly MarkdownView _answer; readonly TextBlock _status; readonly ScrollViewer _scroll;
    readonly StackPanel _area = new() { IsVisible = false, Margin = new Thickness(8, 2, 8, 4) };
    readonly WrapPanel _chips = new() { IsVisible = false, Margin = new Thickness(44, 0, 8, 6) };
    readonly DispatcherTimer _render = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    readonly StringBuilder _text = new(); List<AISource> _sources = []; bool _webOn = AIApp.Settings.WebSearchByDefault, _dirty, _closing, _speakWired;
    CancellationTokenSource? _cts; long _conversation; DateTime _left; IDisposable? _hold; int _before;
    AIDocument? _clip; AIImage? _picture; readonly List<AIDocument> _earlier = [];
    internal long Conversation => _conversation; internal bool Busy => _cts is not null; internal string Answer => _text.ToString();
    /// <summary>The look was changed since it was made.</summary>
    internal bool OutOfDate => P.Look != AppPalette.For(AIApp.Prefs.Look).Look;

    public QuickAskBar()
    {
        Title = "Ask Arctolite AI"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; CanResize = false; ShowInTaskbar = false; Topmost = true; ShowActivated = true;
        SizeToContent = SizeToContent.Height; Width = 720; FontFamily = Skin.UiFont; RequestedThemeVariant = P.IsLight ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark; WindowStartupLocation = WindowStartupLocation.Manual;
        var card = new Border { CornerRadius = new CornerRadius(20), Background = P.Bar, BorderBrush = P.IsLight ? new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Padding = new Thickness(8, 6), Margin = new Thickness(30, 16, 30, 44), BoxShadow = Ui.Shadow(30, 10, 0x70) };
        var stack = new StackPanel(); card.Child = stack; Content = card;

        var row = new Grid { MinHeight = 46, ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto") };
        var spark = ChatUi.Sparkle(20, P.AccentText); spark.Margin = new Thickness(10, 0, 8, 0); spark.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(spark);
        _box.Box.Classes.Add("plain"); _box.Box.FontSize = Skin.Fs(18); _box.Box.Foreground = P.Text; _box.Box.CaretBrush = P.Text; _box.Box.PlaceholderForeground = P.SubText; _box.Box.AcceptsReturn = false; _box.Box.TextWrapping = TextWrapping.Wrap; _box.Box.MaxHeight = 130; _box.Box.Padding = new Thickness(4, 8); Grid.SetColumn(_box, 1); row.Children.Add(_box);
        void Put(GlassButton b, int column) { Grid.SetColumn(b, column); b.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(b); }
        Put(Small("sf:doc.on.clipboard", "Ask about what's on the clipboard", () => _ = TakeClipboard()), 2);
        _web = Small(Glyph.Globe, "Web search", () => { _webOn = !_webOn; ShowWeb(); }); Put(_web, 3);
        _send = new GlassButton("sf:arrow.up", null, accent: true, circle: true, glyphSize: 15) { Width = 32, Height = 32, MinWidth = 32, MinHeight = 32, Margin = new Thickness(6, 0, 4, 0) }; _send.Click += () => { if (_cts is { } c) c.Cancel(); else _ = Ask(); }; Put(_send, 4);
        stack.Children.Add(row); stack.Children.Add(_chips);

        _status = Ui.Text("", 13, P.SubText, wrap: true); _status.Margin = new Thickness(6, 0, 6, 6); AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _answer = new MarkdownView(new MdStyle { P = P, Size = 15, Source = n => _sources.FirstOrDefault(s => s.Number == n), OpenLink = url => { if (AIWindow.IsWebUrl(url)) { HideBar(back: false); Mac.OpenUrl(url); } }, Copy = t => _ = CopyText(t) });
        _scroll = new ScrollViewer { Content = _answer, MaxHeight = 400, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(6, 0, 10, 0) };
        _area.Children.Add(new Border { Height = 1, Background = P.Line, Margin = new Thickness(0, 2, 0, 10) }); _area.Children.Add(_status); _area.Children.Add(_scroll);
        var buttons = new WrapPanel { Margin = new Thickness(2, 8, 0, 4) }; GlassButton Wide(string glyph, string text, Action act) { var b = new GlassButton(glyph, text, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 0), MinHeight = 32 }; b.SetRest(P.Card); b.BorderBrush = P.Line; b.BorderThickness = new Thickness(1); b.SetForeground(P.Text); b.Click += act; buttons.Children.Add(b); return b; }
        var open = Wide("sf:macwindow", "Continue in Arctolite AI", Continue); open.ToolTip = "⌘Return"; _copy = Wide(Glyph.Copy, "Copy", () => _ = CopyText(Md.Plain(_text.ToString()))); _speak = Wide("sf:speaker.wave.2", "Read aloud", () => _ = Speak());
        _area.Children.Add(buttons); stack.Children.Add(_area); ShowWeb(); ShowSend();

        this.OnPreviewKeyDown((_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; if (Speaking) SpeechIO.Speaker.Stop(); else if (_cts is { } c) c.Cancel(); else HideBar(); }
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && _box.Box.IsFocused) { e.Handled = true; _ = Ask(); }
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; Continue(); }
            else if (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; HideBar(); }
        });
        Deactivated += (_, _) => { if (IsVisible && !MacApp.Headless) HideBar(back: false); };
        _render.Tick += (_, _) => { if (IsVisible) Flush(); };
        Closing += (_, e) => { if (!_closing && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)) { e.Cancel = true; HideBar(); } };
        Closed += (_, _) => { _render.Stop(); _cts?.Cancel(); _hold?.Dispose(); _hold = null; if (_speakWired) SpeechIO.Speaker.SpeakingChanged -= OnSpeaking; };
    }

    GlassButton Small(string glyph, string name, Action act) { var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34 }; b.SetRest(Brushes.Transparent); b.SetForeground(P.SubText); b.ToolTip = name; AutomationProperties.SetName(b, name); b.Click += act; return b; }
    void ShowWeb() { _web.SetAccent(_webOn); if (!_webOn) { _web.SetRest(Brushes.Transparent); _web.SetForeground(P.SubText); } _web.ToolTip = _webOn ? "Web search is on" : "Web search is off: answered on this Mac"; AutomationProperties.SetItemStatus(_web, _webOn ? "On" : "Off"); }
    void ShowSend() { _send.GlyphText = _cts is null ? "sf:arrow.up" : "sf:stop.fill"; AutomationProperties.SetName(_send, _cts is null ? "Ask" : "Stop"); _send.ToolTip = _cts is null ? "Ask (Return)" : "Stop (Esc)"; }

    // ───────── showing and hiding ─────────

    internal void ShowBar()
    {
        // After a while the last question is over: an empty bar, and a new chat.
        if (_cts is null && _left != default && DateTime.UtcNow - _left > TimeSpan.FromMinutes(10)) Clear();
        _before = Front.App();
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } s) { var a = s.WorkingArea; Position = new PixelPoint(a.X + (int)(a.Width - Width * s.Scaling) / 2, a.Y + (int)(a.Height * 0.12)); }
        if (!IsVisible) { Show(); Front.Float(this); }
        Activate(); Flush(); _box.Box.Focus(); _box.Box.SelectAll();
    }

    /// <param name="back">The app you were in gets the keyboard again (not when you clicked elsewhere yourself).</param>
    internal void HideBar(bool back = true)
    {
        if (!IsVisible) return;
        if (Speaking) SpeechIO.Speaker.Stop();
        _left = DateTime.UtcNow; Hide(); if (_cts is null) { _hold?.Dispose(); _hold = null; }
        if (back) Front.Back(_before);
        QuickAsk.BarHidden();
    }

    internal void Discard() { _closing = true; _cts?.Cancel(); if (Speaking) SpeechIO.Speaker.Stop(); Close(); }

    void Clear()
    {
        _text.Clear(); _sources = []; _conversation = 0; _clip = null; _picture = null; _earlier.Clear(); _box.Text = ""; _answer.Invalidate(); _answer.SetText(""); _area.IsVisible = false; ShowChips(); _box.Box.PlaceholderText = "Ask Arctolite AI";
    }

    // ───────── the clipboard ─────────

    /// <summary>The clipboard's text or picture as what the next question is about. Only on a click: the bar never looks by itself.</summary>
    async Task TakeClipboard()
    {
        _clip = null; _picture = null;
        try
        {
            if (Clipboard is { } c)
            {
                if (await c.TryGetTextAsync() is { } t && t.Trim().Length > 0) _clip = new AIDocument(DocName.Scheme + "Text from the clipboard, " + DateTime.Now.ToString("HH:mm:ss"), "Text from the clipboard", t.Length > AskAI.MaxText ? t[..AskAI.MaxText] : t);
                else if (await c.TryGetBitmapAsync() is { } b) { using var whole = b; double k = Math.Min(1, 1280.0 / Math.Max(b.PixelSize.Width, b.PixelSize.Height)); using var fit = k < 1 ? b.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(b.PixelSize.Width * k)), Math.Max(1, (int)(b.PixelSize.Height * k)))) : null; _picture = new AIImage("Clipboard picture.png", AIWindow.Png(fit ?? b), "image/png"); }
            }
        }
        catch (Exception e) { Log.Info("Clipboard: " + e.Message); }
        ShowChips();
        if (_clip is null && _picture is null) SetStatus("There's no text or picture on the clipboard.");
        else _box.Box.PlaceholderText = _picture is not null ? "Ask about this picture (Return: what does it say?)" : "Ask about this text (Return: explain it)";
        _box.Box.Focus();
    }

    void ShowChips()
    {
        _chips.Children.Clear(); _chips.IsVisible = _clip is not null || _picture is not null; if (!_chips.IsVisible) return;
        var c = new StackPanel { Orientation = Orientation.Horizontal }; var i = Ui.Icon(_picture is not null ? Glyph.Picture : "sf:text.alignleft", 13, P.SubText); i.Margin = new Thickness(12, 0, 8, 0); c.Children.Add(i); c.Children.Add(Ui.Text(_picture is not null ? "Picture from the clipboard" : $"Clipboard text · {AIText.CountWords(_clip!.Text):N0} words", 13, P.Text));
        var x = Small(Glyph.Close, "Remove", () => { _clip = null; _picture = null; ShowChips(); _box.Box.PlaceholderText = "Ask Arctolite AI"; }); x.Width = x.Height = x.MinWidth = x.MinHeight = 28; c.Children.Add(x);
        _chips.Children.Add(new Border { Child = c, Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Height = 32 });
    }

    // ───────── asking ─────────

    void SetStatus(string? text) { _status.Text = text ?? ""; _status.IsVisible = !string.IsNullOrEmpty(text); _area.IsVisible = true; }

    async Task Ask()
    {
        if (_cts is not null) return;
        var question = _box.Text.Trim(); if (question.Length == 0) question = _picture is not null ? "What does this picture say?" : _clip is not null ? "Explain this text." : ""; if (question.Length == 0) return;
        var engine = AIApp.Engine; if (!AIApp.Prefs.QuickUsed) { AIApp.Prefs.QuickUsed = true; AIApp.SavePrefs(); } _text.Clear(); _sources = []; _answer.Invalidate(); _answer.SetText(""); if (Speaking) SpeechIO.Speaker.Stop();
        if (!engine.IsInstalled) { SetStatus("Arctolite AI needs its one-time setup first. Click “Continue in Arctolite AI”."); return; }
        var cts = _cts = new CancellationTokenSource(); var ct = cts.Token; _hold ??= engine.HoldLoaded("quick-ask bar"); ShowSend(); _box.Text = ""; _box.Box.PlaceholderText = "Ask a follow-up";
        var docs = _clip is { } text ? new List<AIDocument> { text } : []; var picture = _picture; _clip = null; _picture = null; ShowChips(); SetStatus(_webOn ? "Searching the web…" : "Thinking…"); _render.Start();
        try
        {
            if (engine.Status.State is not (AIState.Ready or AIState.Busy)) { SetStatus("Loading the model…"); await engine.StartAsync(ct); }
            IReadOnlyList<AIImage>? images = null;
            if (picture is not null) { if (AIWindow.CanSeePictures(engine, null)) images = [picture]; else { SetStatus("Reading the text in the picture…"); docs.AddRange(await ImageOcr.AsDocumentsAsync([picture], ct)); } }
            var options = new AskOptions(_webOn, docs.Count > 0 ? docs : null) { Length = AnswerLength.Short, OfflineToolsOnly = !_webOn, Instructions = AIMemory.Now.On ? MemoryBook.Prompt(AIMemory.Now.Notes) : null, Images = images, EarlierDocuments = _earlier.Count > 0 ? _earlier.ToList() : null };
            _earlier.AddRange(docs);
            await foreach (var ev in engine.AskAsync(_conversation, question, options, ct).WithCancellation(ct))
                switch (ev)
                {
                    case AIConversationStarted c: _conversation = c.ConversationId; File_(engine, c.ConversationId); break;
                    case AIStep s: SetStatus(s.Stage == "search" && !s.Text.EndsWith('…') ? $"Searching {s.Text}…" : MacEngine.Say(s.Text)); break;
                    case AISourcesFound f: _sources = f.Sources.ToList(); _answer.Invalidate(); _dirty = true; break;
                    case AIToolResult { Output: { Instant: true } t }: _text.Clear().Append(t.Markdown ?? t.Text); _dirty = true; break;
                    case AIToken t: if (_status.IsVisible) SetStatus(null); _text.Append(t.Text); _dirty = true; break;
                    case AIFailed f: SetStatus(MacEngine.Say(f.Message)); break;
                    case AIDone: if (_text.Length > 0) SetStatus(null); goto done; // questions it might suggest aren't shown here
                }
            done:;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { SetStatus(_text.Length > 0 ? "Stopped" : "Stopped before answering."); }
        catch (Exception e) { Log.Warn("Quick ask: " + e.Message); SetStatus("That didn't work: " + MacEngine.Say(e.Message.Split('\n')[0])); }
        finally
        {
            if (_cts == cts) _cts = null; cts.Dispose(); _render.Stop(); _dirty = true; Flush(); ShowSend(); if (!IsVisible) { _hold?.Dispose(); _hold = null; QuickAsk.BarHidden(); }
            AIApp.Window?.HistoryChanged();
        }
    }

    static void File_(IAIEngine engine, long id) { var store = engine.Store; _ = Task.Run(() => { try { store.SetFolder(id, FolderName); } catch (Exception e) { Log.Info("Quick questions: " + e.Message); } }); }

    void Flush()
    {
        if (!_dirty) return; _dirty = false; bool end = _scroll.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height - 30;
        _answer.SetText(CitationTidy.DropUnknown(_text.ToString(), _sources.Count)); _area.IsVisible = true; if (end && _cts is not null) Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    void Continue()
    {
        var id = _conversation; var typed = _box.Text; HideBar(back: false); AIApp.ShowWindow(); if (AIApp.Window is not { } w) return;
        if (id != 0) { _cts?.Cancel(); w.WhenOpen(() => _ = w.OpenChat(id)); Clear(); } else w.WhenOpen(() => w.TakeDraft(typed));
    }

    async Task CopyText(string text) { if (text.Trim().Length == 0) return; try { await Ui.Copy(this, text); _copy.Text = "Copied"; DispatcherTimer.RunOnce(() => _copy.Text = "Copy", TimeSpan.FromSeconds(1.5)); } catch (Exception e) { Log.Warn("Copy: " + e.Message); SetStatus("Couldn't copy it."); } }

    // ───────── reading aloud ─────────

    bool Speaking => SpeechIO.Speaks && SpeechIO.Speaker.IsSpeaking && ReferenceEquals(SpeechIO.Speaker.Owner, this);
    void OnSpeaking(bool _) { _speak.GlyphText = Speaking ? "sf:stop.fill" : "sf:speaker.wave.2"; _speak.Text = Speaking ? "Stop" : "Read aloud"; }
    async Task Speak()
    {
        if (Speaking) { SpeechIO.Speaker.Stop(); return; } if (_text.Length == 0) return;
        try { await SpeechIO.System.ReadVoicesAsync(); if (!_speakWired) { _speakWired = true; SpeechIO.Speaker.SpeakingChanged += OnSpeaking; } SpeechIO.Speaker.SpeakAll(_text.ToString(), this); }
        catch (Exception e) { Log.Warn("Quick ask speech: " + e.Message); SetStatus("That couldn't be read aloud."); }
    }
}
