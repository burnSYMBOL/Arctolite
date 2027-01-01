using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>A file attached to the next question (its text is read in the background as soon as it's added).</summary>
internal sealed class Attachment
{
    public required string Path;
    public required Task<AIDocument?> Reading;
    /// <summary>A question was already asked about it: it stays part of the chat until it's taken off.</summary>
    public bool Asked;
    /// <summary>What it's called when it isn't a file (text from another app).</summary>
    public string? Title;
    public string Name => Title ?? DocName.Of(Path);
}

/// <summary>A picture attached to the next question, already scaled down (≤ 1280 px).</summary>
internal sealed class PendingImage
{
    public required string Path;
    public required byte[] Data;
    public required Bitmap Thumb;
    public string Name => System.IO.Path.GetFileName(Path);
    public AIImage ToImage() => new(Path, Data, ImagePrep.Mime(Data));
}

// The composer: the floating glass pill with its chips (focus, time, length, thinking, my files, presets, tools,
// model), attachments (files, pictures, a web page, a forced tool), the "/" tools list and the vision hint.
internal sealed partial class AIWindow
{
    readonly Grid _composerHost = new();
    Border _composer = new();
    readonly GlassTextBox _input = new("Ask anything");
    readonly WrapPanel _attachRow = new() { Margin = new Thickness(8, 8, 8, 0), Visibility = Visibility.Collapsed };
    // The option chips wrap onto a second line instead of scrolling: nothing is ever hidden off to the side.
    WrapPanel _optionsRow = new();
    bool _compactChips;
    Border _slashPanel = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _slashList = new();
    Border _hint = new() { Visibility = Visibility.Collapsed };
    GlassButton _clipButton = new(null), _webButton = new(null), _micButton = new(null), _voiceButton = new(null), _sendButton = new(null);
    readonly List<Attachment> _attachments = new();
    readonly List<PendingImage> _images = new();
    bool _web = AIApp.Settings.WebSearchByDefault;

    // Choices for the next question. Focus, time, length, thinking and "my files" stay for the chat; the page, the
    // tool and the one-off model are used once.
    SearchFocus _focus;
    TimeRange _time;
    AnswerLength? _length;
    bool? _thinking;
    bool _useLibrary;
    string? _forcedTool;
    string? _oneOffModel;
    string? _url;
    string? _suggestedUrl;
    List<IAITool> _slashItems = new();
    int _slashIndex;
    string? _slashDismissedFor;

    void BuildComposer()
    {
        _focus = DefaultSearchFocus;
        _time = DefaultTimeRange;
        var box = _input.Box;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        box.Classes.Add("plain"); // the pill around it is its frame
        box.MaxHeight = 200;
        box.MinHeight = 38;
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Padding = new Thickness(6, 8);
        box.FontSize = Skin.Fs(15);
        box.OnPreviewKeyDown(OnComposerKey);
        box.TextChanged += (_, _) => OnComposerText();
        box.PastingFromClipboard += (_, e) => { e.Handled = true; _ = PasteAnything(); }; // files and pictures too
        // The chat leaves room under its last message for the pill, however tall it grows.
        _composerHost.SizeChanged += (_, _) => UpdateChatInset();
        ModelChanged += () => Dispatcher.BeginInvoke(() => { RenderChips(); UpdateVisionHint(); });
    }

    void UpdateChatInset()
    {
        double h = _composerHost.ActualHeight;
        _jump.Margin = new Thickness(0, 0, 0, h + 12);
        _chat.Margin = new Thickness(24, 8, 24, h + 40);
        Toasts.Margin = new Thickness(0, 0, 0, h + 14); // above the pill
    }

    /// <summary>The box grows to several lines, but never so far that the chat disappears .</summary>
    void UpdateComposerHeight()
    {
        if (_emptyIcon is not null) _emptyIcon.IsVisible = ActualHeight > 580;
        _input.Box.MaxHeight = Math.Clamp(ActualHeight * 0.3, 96, 260);
    }

    /// <summary>Builds the floating pill (again after a look change, keeping the text box and its contents).</summary>
    void RestyleComposer()
    {
        _input.Box.PlaceholderForeground = P.SubText;
        _input.Box.Foreground = P.Text;
        _input.Box.CaretBrush = P.Text;
        if (_input.Parent is Panel oldParent) oldParent.Children.Remove(_input);
        if (_attachRow.Parent is Panel oldRow) oldRow.Children.Remove(_attachRow);
        if (_slashList.Parent is ScrollViewer oldList) oldList.Content = null;

        _clipButton = PillButton("", "Attach files or pictures", () => AttachMenu(_clipButton));
        _webButton = PillButton(Glyph.Globe, "Web search (⇧⌘S)", ToggleWeb);
        _micButton = PillButton(Glyph.Mic, "Speak your question", MicClicked);
        _voiceButton = PillButton("sf:waveform", "Voice chat (⇧⌘V)", VoiceChatClicked);
        WireMic(_micButton); // holding it (AIWindow.Voice.cs)
        _micButton.IsVisible = _voiceButton.IsVisible = Speech;
        _sendButton = new GlassButton("", null, accent: true, circle: true, glyphSize: 17) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        _sendButton.Click += SendClicked;

        var row = new Grid { Margin = new Thickness(6, 2, 6, 2) };
        for (int i = 0; i < 6; i++) row.ColumnDefinitions.Add(new ColumnDefinition(i == 2 ? GridLength.Star : GridLength.Auto));
        var left = new[] { _clipButton, _webButton };
        for (int i = 0; i < 2; i++) { Grid.SetColumn(left[i], i); row.Children.Add(left[i]); }
        Grid.SetColumn(_input, 2);
        row.Children.Add(_input);
        Grid.SetColumn(_micButton, 3);
        row.Children.Add(_micButton);
        Grid.SetColumn(_voiceButton, 4);
        row.Children.Add(_voiceButton);
        Grid.SetColumn(_sendButton, 5);
        row.Children.Add(_sendButton);

        // The "/" tools list, above everything else in the pill.
        var slashScroll = new ScrollViewer { Content = _slashList, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _slashPanel = new Border
        {
            Child = slashScroll, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 6, 6, 4), Padding = new Thickness(4),
            Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
        };
        AutomationProperties.SetName(_slashPanel, "Tools");

        _hint = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 8, 10, 0) };

        _optionsRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 0) };
        _compactChips = CompactFor(_composerHost.Bounds.Width);
        // Narrow window: Focus, Time and More; wide: every chip (wrapping if it must).
        _optionsRow.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool compact = CompactFor(e.NewSize.Width);
            if (compact == _compactChips) return;
            _compactChips = compact;
            Dispatcher.UIThread.Post(RenderChips, DispatcherPriority.Loaded);
        };

        var stack = new StackPanel();
        stack.Children.Add(_slashPanel);
        stack.Children.Add(_hint);
        stack.Children.Add(_attachRow);
        stack.Children.Add(_optionsRow);
        stack.Children.Add(row);
        var pill = Ui.Glass(22);
        pill.Background = P.Bar;
        pill.BorderBrush = _incognito ? P.AccentText : P.Line;
        pill.BorderThickness = new Thickness(_incognito ? 1.5 : 1);
        pill.Padding = new Thickness(4);
        pill.Child = stack;
        pill.MaxWidth = 840;
        pill.Margin = new Thickness(12, 0, 12, 12);
        _composer = pill;
        _composerHost.Children.Clear();
        _composerHost.Children.Add(pill);
        _jump.Margin = new Thickness(0, 0, 0, 120);
        UpdateWebButton();
        RenderChips();
        RenderAttachments();
        UpdateSlash();
        UpdateVisionHint();
        UpdatePlaceholder();
        UpdateSendButton();
        if (_composerHost.ActualHeight > 0) UpdateChatInset();
    }

    GlassButton PillButton(string glyph, string name, Action act)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 17) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34, Margin = new Thickness(0, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom };
        b.SetRest(Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        b.SetForeground(P.Text);
        b.ToolTip = name;
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    void ToggleWeb()
    {
        _web = !_web;
        UpdateWebButton();
        RenderChips();
        Toast(_web ? "Web search on: answers use and cite web pages" : "Web search off: answered from the model alone");
    }

    void UpdateWebButton()
    {
        _webButton.SetAccent(_web);
        if (!_web) { _webButton.SetRest(Brushes.Transparent); _webButton.SetForeground(P.Text); }
        AutomationProperties.SetItemStatus(_webButton, _web ? "On" : "Off");
        _webButton.ToolTip = (_web ? "Web search is on" : "Web search is off") + " (⇧⌘S)";
    }

    void UpdateSendButton()
    {
        bool streaming = _askCts is not null && _turns.Any(t => t.Streaming);
        bool empty = _input.Text.Trim().Length == 0 && _attachments.All(a => a.Asked) && _images.Count == 0 && _url is null;
        bool offerContinue = !streaming && empty && _continueOffer is { } c && c.CanContinue && IsLastAnswer(c);
        _sendButton.GlyphText = streaming ? "" : offerContinue ? "" : "";
        _sendButton.ToolTip = streaming ? "Stop (Esc)" : offerContinue ? "Continue the answer" : "Send (Return)";
        AutomationProperties.SetName(_sendButton, streaming ? "Stop" : offerContinue ? "Continue the answer" : "Send");
        _sendButton.Opacity = streaming || offerContinue || !empty ? 1 : 0.45;
    }

    void SendClicked()
    {
        if (_askCts is not null && _turns.Any(t => t.Streaming)) { Stop(); return; }
        bool empty = _input.Text.Trim().Length == 0 && _attachments.All(a => a.Asked) && _images.Count == 0 && _url is null;
        if (empty && _continueOffer is { } c && c.CanContinue && IsLastAnswer(c)) { Continue(c); return; }
        Send(_input.Text);
    }

    void FocusComposer()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Sheets.IsOpen) return;
            _input.Box.Focus();
            _input.Box.CaretIndex = _input.Text.Length;
        });
    }

    void SetPlaceholder(string text)
    {
        _input.Box.PlaceholderText = text;
        AutomationProperties.SetName(_input.Box, text);
    }

    /// <summary>The hint in the empty box, from what's attached or chosen.</summary>
    void UpdatePlaceholder()
    {
        string text;
        if (_forcedTool is { } key && _engine.Tools.FirstOrDefault(t => t.Key == key) is { } tool)
            text = string.IsNullOrWhiteSpace(tool.Example) ? $"Ask {tool.Name}" : $"{tool.Name}: e.g. {tool.Example}";
        else if (_url is { } url) text = "Ask about " + HostOf(url);
        else if (_images.Count > 0) text = _images.Count == 1 ? "Ask about this picture" : "Ask about these pictures";
        else if (_attachments.LastOrDefault(a => !a.Asked) is { } file) text = $"Ask about {file.Name}";
        else if (_incognito) text = "Ask privately";
        else text = "Ask anything";
        SetPlaceholder(text);
    }

    // ───────── typing ─────────

    void OnComposerText()
    {
        if (_input.Text.Length > 0) WarmModel(); // 3.18: an unloaded model loads while you type
        UpdateSendButton();
        UpdateSlash();
        var lone = ChatRules.LoneUrl(_input.Text);
        if (lone != _suggestedUrl && (lone is null || IsWebUrl(lone)))
        {
            _suggestedUrl = lone;
            RenderAttachments();
        }
        if (_input.Text.Length > 0 && _continueOffer is not null) _continueOffer = null;
    }

    void OnComposerKey(object? sender, KeyEventArgs e)
    {
        var box = _input.Box;
        var mods = e.KeyModifiers;
        bool slash = _slashPanel.Visibility == Visibility.Visible;
        switch (e.Key)
        {
            case Key.Down when slash:
                MoveSlash(1);
                e.Handled = true;
                return;
            case Key.Up when slash:
                MoveSlash(-1);
                e.Handled = true;
                return;
            case Key.Tab when slash:
                PickSlash(_slashIndex);
                e.Handled = true;
                return;
            case Key.Enter when slash && mods == KeyModifiers.None:
                PickSlash(_slashIndex);
                e.Handled = true;
                return;
            case Key.Up when mods == KeyModifiers.None && _input.Text.Length == 0 && _askCts is null:
                // Up in the empty box edits the last question.
                if (_turns.LastOrDefault(t => t.IsUser) is { } last) { EditQuestion(last); e.Handled = true; }
                return;
            case Key.Enter when !box.IsReadOnly:
                if ((mods & (KeyModifiers.Shift | KeyModifiers.Alt)) != 0) { e.Handled = true; box.SelectedText = "\n"; return; } // a new line
                e.Handled = true;
                Send(_input.Text);
                return;
        }
    }

    // ───────── option chips ─────────

    /// <summary>Below this width the composer shows Focus, Time and More only.</summary>
    static bool CompactFor(double width) => width is > 0 and < 560;

    void RenderChips()
    {
        _optionsRow.Children.Clear();
        GlassButton Add(string glyph, string text, bool on, Action act, string tip, string? name = null)
        {
            var c = ChatUi.Chip(P, glyph, text, on, name);
            c.ToolTip = tip;
            c.Click += act;
            _optionsRow.Children.Add(c);
            return c;
        }
        AddProjectChip(); AddServersChip();
        if (_web)
        {
            // One chip for where to search (a big list with what each one does), one for how recent.
            GlassButton? focus = null;
            var fname = ChatUi.FocusName(_focus);
            focus = Add(ChatUi.FocusGlyph(_focus), (_compactChips ? fname : "Focus: " + fname) + " ▾", _focus != SearchFocus.Web, () => FocusMenu(focus!), "Where to search: the web, news, papers, Reddit, YouTube, code or Wikipedia", "Search focus: " + fname);
            GlassButton? time = null;
            time = Add("sf:clock", ChatUi.TimeName(_time) + " ▾", _time != TimeRange.Any, () => TimeMenu(time!), "How recent the pages should be", "Time range: " + ChatUi.TimeName(_time));
        }
        var len = _length ?? AIApp.Settings.Length;
        if (_compactChips)
        {
            // Narrow: the rest folds into More (its button lights up when something there is changed).
            bool changed = _length is not null && _length != AIApp.Settings.Length || _thinking is not null || _useLibrary || _forcedTool is not null || _oneOffModel is not null;
            GlassButton? more = null;
            more = Add(Glyph.More, _web ? "More ▾" : "Options ▾", changed, () => ChipOptionsMenu(more!), "Answer length, thinking, my files, presets, tools and the model", "More options");
            return;
        }
        GlassButton? lenChip = null;
        lenChip = Add("sf:text.alignleft", ChatUi.LengthName(len) + " ▾", _length is not null && _length != AIApp.Settings.Length, () => LengthMenu(lenChip!), "How long the answer should be", "Answer length: " + ChatUi.LengthName(len));
        if (ThinkingAvailable)
        {
            bool think = _thinking ?? ThinkingOn;
            Add("sf:brain", "Think", think, ToggleThinking, think ? "Thinks before answering (slower, better for puzzles and maths)" : "Answers straight away", "Think first");
        }
        if (AIApp.Settings.LibraryFolders.Count > 0)
            Add(Glyph.Library, "My files", _useLibrary, ToggleLibrary, "Also search the documents in your library folders", "Search my files");
        GlassButton? presets = null;
        presets = Add("sf:wand.and.stars", "Presets ▾", false, () => PresetsMenu(presets!), "Apply a saved instruction to what you typed, or to the last answer");
        GlassButton? tools = null;
        tools = Add("sf:wrench.adjustable", "Tools", _forcedTool is not null, () => ShowToolsList(), "Pick a tool to answer with (or type /) — ⌘/");
        GlassButton? model = null;
        model = Add("sf:cpu", (_oneOffModel is { } mk ? ModelCatalog.Find(mk)?.Name ?? mk : "Model") + " ▾", _oneOffModel is not null, () => OneOffModelMenu(model!), "Answer the next question with another model — ⇧⌘M", "Answer with another model");
    }

    void ToggleThinking() { _thinking = !(_thinking ?? ThinkingOn); RenderChips(); }
    void ToggleLibrary() { _useLibrary = !_useLibrary; RenderChips(); }

    /// <summary>Where to search: every focus, with its icon and a line on what it's for.</summary>
    void FocusMenu(FrameworkElement anchor) => ShowMenu(Enum.GetValues<SearchFocus>().Select(f =>
    {
        var focus = f;
        var name = ChatUi.FocusName(f) + (f == _focus ? "  ✓" : "");
        return new MenuItemSpec(ChatUi.FocusGlyph(f), name, () => { _focus = focus; RenderChips(); }, Hint: ChatUi.FocusHint(f));
    }).ToList(), anchor, "Search focus");

    void TimeMenu(FrameworkElement anchor) => ShowMenu(Enum.GetValues<TimeRange>().Select(t =>
    {
        var tr = t;
        return new MenuItemSpec(t == _time ? Glyph.Check : "", ChatUi.TimeName(t), () => { _time = tr; RenderChips(); }, Hint: t == TimeRange.Any ? "No date limit" : null);
    }).ToList(), anchor, "Pages from");

    /// <summary>The narrow composer's More chip: the options that don't fit in the row, each with what it's set to.</summary>
    void ChipOptionsMenu(FrameworkElement anchor)
    {
        var len = _length ?? AIApp.Settings.Length;
        var items = new List<MenuItemSpec>
        {
            new("sf:text.alignleft", "Answer length", () => Dispatcher.UIThread.Post(() => LengthMenu(anchor), DispatcherPriority.Background), Hint: ChatUi.LengthName(len)),
        };
        if (ThinkingAvailable)
        {
            bool think = _thinking ?? ThinkingOn;
            items.Add(new MenuItemSpec(think ? Glyph.Check : "", "Think first", ToggleThinking, Hint: think ? "On: slower, better for puzzles and maths" : "Off: answers straight away"));
        }
        if (AIApp.Settings.LibraryFolders.Count > 0)
            items.Add(new MenuItemSpec(_useLibrary ? Glyph.Check : Glyph.Library, "Search my files", ToggleLibrary, Hint: _useLibrary ? "On" : "Off"));
        items.Add(new MenuItemSpec("sf:wand.and.stars", "Presets…", () => Dispatcher.UIThread.Post(() => PresetsMenu(anchor), DispatcherPriority.Background), Hint: "Apply a saved instruction"));
        items.Add(new MenuItemSpec("sf:wrench.adjustable", "Tools…", ShowToolsList, Hint: _forcedTool is { } k ? ToolName(k) : "Pick a tool to answer with (or type /)"));
        items.Add(new MenuItemSpec("sf:cpu", "Model…", () => Dispatcher.UIThread.Post(() => OneOffModelMenu(anchor), DispatcherPriority.Background), Hint: _oneOffModel is { } mk ? ModelCatalog.Find(mk)?.Name ?? mk : "The chosen model"));
        ShowMenu(items, anchor, "Options for the next question");
    }

    void LengthMenu(FrameworkElement anchor)
    {
        var cur = _length ?? AIApp.Settings.Length;
        ShowMenu(new[]
        {
            new MenuItemSpec(cur == AnswerLength.Short ? Glyph.Check : "", "Short", () => { _length = AnswerLength.Short; RenderChips(); }, Hint: "A few sentences"),
            new MenuItemSpec(cur == AnswerLength.Normal ? Glyph.Check : "", "Normal", () => { _length = AnswerLength.Normal; RenderChips(); }),
            new MenuItemSpec(cur == AnswerLength.Detailed ? Glyph.Check : "", "Detailed", () => { _length = AnswerLength.Detailed; RenderChips(); }, Hint: "Longer, with more detail"),
        }, anchor, "Answer length");
    }

    void PresetsMenu(FrameworkElement anchor)
    {
        var presets = Presets;
        bool typed = _input.Text.Trim().Length > 0;
        var last = _turns.LastOrDefault(t => !t.IsUser && t.Text.Length > 0 && !t.Streaming);
        var items = presets.Select(p => new MenuItemSpec(string.IsNullOrEmpty(p.Glyph) ? PromptPresets.DefaultGlyph : p.Glyph, p.Name, () => { if (p.Alone) _ = UsePrompt(p); else ApplyPreset(p); }, Enabled: p.Alone || typed || last is not null)).ToList();
        items.Add(new MenuItemSpec("-", "-", null)); items.Add(new MenuItemSpec("sf:text.book.closed", "All prompts…", () => _ = ShowPrompts(), Hint: "⇧⌘P"));
        ShowMenu(items, anchor, typed ? "Apply to what you typed" : last is not null ? "Apply to the last answer" : "Type something first");
    }

    async void ApplyPreset(PromptPreset p)
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return; }
        var typed = _input.Text;
        var last = _turns.LastOrDefault(t => !t.IsUser && t.Text.Length > 0 && !t.Streaming);
        var subject = ChatRules.PresetSubject(typed, last is null ? null : Md.Plain(CitationTidy.DropUnknown(last.Text.ToString(), last.Sources.Count)));
        if (subject is null) { Toast("Type some text first, or ask a question to apply it to its answer."); return; }
        if (await FillBlanks(p) is not { } fill) return; // "Translate into {language}": ask for the value first
        if (StillAnswering()) return;
        _input.Text = "";
        Send(PromptPresets.Compose(p, subject, fill), web: false); // the text is the subject, not something to search for
    }

    /// <summary>"Answer with…": a model for the next question only (⌘M).</summary>
    void OneOffModelMenu(FrameworkElement anchor)
    {
        var items = new List<MenuItemSpec>();
        var current = _engine.CurrentModel;
        items.Add(new MenuItemSpec(_oneOffModel is null ? Glyph.Check : "", "The chosen model" + (current is null ? "" : $" ({current.Name})"), () => { _oneOffModel = null; RenderChips(); RenderAttachments(); UpdateVisionHint(); }));
        foreach (var m in InstalledModels().Where(m => m.Key != current?.Key))
        {
            var key = m.Key;
            items.Add(new MenuItemSpec(_oneOffModel == key ? Glyph.Check : "", m.Name, () => { _oneOffModel = key; RenderChips(); RenderAttachments(); UpdateVisionHint(); }, Hint: m.Vision ? "Can see pictures" : null));
        }
        if (items.Count == 1) items.Add(new MenuItemSpec("", "No other models downloaded", null, Enabled: false));
        items.Add(new MenuItemSpec("-", "-", null));
        items.Add(new MenuItemSpec(Glyph.Download, "Get more models…", () => _ = ShowModels()));
        ShowMenu(items, anchor, "Answer the next question with");
    }

    IReadOnlyList<AIModelInfo> InstalledModels()
    {
        try { return _engine.Models.Where(m => _engine.IsModelInstalled(m.Key)).ToList(); }
        catch (Exception ex) { Log.Warn("AI models: " + ex.Message); return Array.Empty<AIModelInfo>(); }
    }

    // ───────── "/" tools list ─────────

    IReadOnlyList<IAITool> EnabledTools()
    {
        try { return _engine.Tools.Where(t => _engine.IsToolEnabled(t)).ToList(); }
        catch (Exception ex) { Log.Warn("AI tools: " + ex.Message); return Array.Empty<IAITool>(); }
    }

    /// <summary>⌘/ or the Tools chip: shows the list (by typing "/" into an empty box).</summary>
    void ShowToolsList()
    {
        if (_slashPanel.Visibility == Visibility.Visible) { HideSlash(); return; }
        if (_input.Text.Length == 0 || SlashCommands.Query(_input.Text) is null)
        {
            if (_input.Text.Trim().Length > 0) { _slashDismissedFor = null; ShowSlash(""); FocusComposer(); return; }
            _input.Text = "/";
        }
        _slashDismissedFor = null;
        UpdateSlash();
        FocusComposer();
    }

    void UpdateSlash()
    {
        var q = SlashCommands.Query(_input.Text);
        if (q is null || _slashDismissedFor == _input.Text) { if (_slashPanel.Visibility == Visibility.Visible && q is null && !_slashForced) HideSlash(); return; }
        ShowSlash(q);
    }

    IReadOnlyList<PromptPreset> _slashPrompts = [];
    bool _slashForced; // shown by ⌘/ over typed text (picking keeps the text)

    void ShowSlash(string query)
    {
        _slashForced = SlashCommands.Query(_input.Text) is null;
        _slashItems = SlashCommands.Filter(EnabledTools(), t => t.Key, t => t.Name, query, 8);
        _slashPrompts = query.Length < 2 ? [] : Presets.Concat(PromptPresets.Library).Where(p => p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(5).ToList();
        _slashIndex = 0;
        RenderSlash();
        if (_slashPanel.Visibility != Visibility.Visible)
        {
            _slashPanel.Visibility = Visibility.Visible;
            Anim.FadeIn(_slashPanel, 140);
        }
    }

    void HideSlash()
    {
        if (SlashCommands.Query(_input.Text) is not null) _slashDismissedFor = _input.Text;
        _slashForced = false;
        _slashPanel.Visibility = Visibility.Collapsed;
    }

    void MoveSlash(int delta)
    {
        int n = _slashItems.Count + _slashPrompts.Count; if (n == 0) return;
        _slashIndex = (_slashIndex + delta + n) % n;
        RenderSlash();
    }

    void RenderSlash()
    {
        _slashList.Children.Clear();
        if (_slashItems.Count + _slashPrompts.Count == 0)
        {
            var none = Ui.Text(EnabledTools().Count == 0 ? "No tools are switched on (Settings › Tools)." : "No tool matches. Keep typing to ask it as a question.", 13.5, P.SubText, wrap: true);
            none.Margin = new Thickness(12, 10, 12, 10);
            _slashList.Children.Add(none);
            return;
        }
        for (int i = 0; i < _slashItems.Count; i++)
        {
            var t = _slashItems[i];
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var icon = Ui.Icon(t.Category == "Suite" ? Glyph.Apps : "", 15, i == _slashIndex ? P.AccentText : P.SubText);
            icon.Margin = new Thickness(4, 0, 12, 0);
            g.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(Ui.Text(t.Name, 14.5, P.Text, FontWeights.SemiBold));
            var k = Ui.Text("/" + t.Key, 12.5, P.SubText);
            k.Margin = new Thickness(8, 0, 0, 0);
            top.Children.Add(k);
            text.Children.Add(top);
            var desc = string.IsNullOrWhiteSpace(t.Example) ? t.Description : t.Description + " · e.g. " + t.Example;
            var d = Ui.Text(desc, 12.5, P.SubText);
            d.MaxWidth = 700;
            text.Children.Add(d);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var row = new GlassButton(null) { MinHeight = 38, HorizontalContentAlignmentLeft = true, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 2) };
            row.Child = g;
            row.SetRest(i == _slashIndex ? Skin.AccentSoft : Brushes.Transparent);
            row.BorderThickness = new Thickness(0);
            AutomationProperties.SetName(row, $"{t.Name}: {t.Description}");
            int index = i;
            row.Click += () => PickSlash(index);
            _slashList.Children.Add(row);
            if (i == _slashIndex) row.BringIntoView();
        }
        for (int i = 0; i < _slashPrompts.Count; i++)
        {
            int index = _slashItems.Count + i; var p = _slashPrompts[i]; var row = new GlassButton(null) { MinHeight = 38, HorizontalContentAlignmentLeft = true, Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 0, 2), BorderThickness = new Thickness(0) }; var g = new StackPanel { Orientation = Orientation.Horizontal }; var icon = Ui.Icon(p.Glyph, 15, index == _slashIndex ? P.AccentText : P.SubText); icon.Margin = new Thickness(4, 0, 12, 0); g.Children.Add(icon);
            g.Children.Add(Ui.Text(p.Name, 14.5, P.Text, FontWeights.SemiBold)); var k = Ui.Text("Prompt", 12.5, P.SubText); k.Margin = new Thickness(8, 0, 0, 0); g.Children.Add(k); row.Child = g; row.SetRest(index == _slashIndex ? Skin.AccentSoft : Brushes.Transparent); AutomationProperties.SetName(row, "Prompt: " + p.Name); row.Click += () => PickSlash(index); _slashList.Children.Add(row); if (index == _slashIndex) row.BringIntoView();
        }
    }

    void PickSlash(int index)
    {
        if (index >= _slashItems.Count && index - _slashItems.Count < _slashPrompts.Count) { var p = _slashPrompts[index - _slashItems.Count]; if (SlashCommands.Query(_input.Text) is not null) _input.Text = ""; _slashForced = false; _slashPanel.Visibility = Visibility.Collapsed; _ = UsePrompt(p); return; }
        if (index < 0 || index >= _slashItems.Count) { HideSlash(); return; }
        var tool = _slashItems[index];
        _forcedTool = tool.Key;
        if (SlashCommands.Query(_input.Text) is not null) _input.Text = "";
        _slashForced = false;
        _slashPanel.Visibility = Visibility.Collapsed;
        RenderChips();
        RenderAttachments();
        UpdatePlaceholder();
        UpdateSendButton();
        FocusComposer();
    }

    // ───────── attachments ─────────

    void AttachMenu(FrameworkElement anchor)
    {
        ShowMenu(new[]
        {
            new MenuItemSpec(Glyph.Document, "Files…", () => _ = PickFiles(), Hint: "⌘O"),
            new MenuItemSpec(Glyph.Picture, "Pictures…", () => _ = PickPictures()),
            new MenuItemSpec("sf:doc.on.clipboard", "Paste a picture or files", () => _ = PasteFromClipboard()),
        }, anchor, "Attach");
    }

    static readonly string[] PictureExts = { ".jpg", ".data", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".heif" };

    async Task PickFiles() { AttachFiles(await Pick.Files(this, "Attach files", "Documents and pictures", true, [.. DocExts, .. PictureExts])); FocusComposer(); }
    async Task PickPictures() { AttachFiles(await Pick.Files(this, "Attach pictures", "Pictures", true, PictureExts)); FocusComposer(); }

    /// <summary>Files from the picker, a drop or the clipboard: pictures become picture chips, documents file chips.</summary>
    void AttachFiles(IEnumerable<string> paths)
    {
        int skipped = 0;
        foreach (var path in paths)
        {
            if (!Directory.Exists(path) && IsImage(path)) { _ = AddImageFile(path); continue; }
            if (Directory.Exists(path) || !DocExts.Contains(Path.GetExtension(path).ToLowerInvariant())) { skipped++; continue; }
            if (_attachments.FirstOrDefault(a => a.Path == path) is { } known) { if (!known.Asked) continue; _attachments.Remove(known); }
            if (_attachments.Count >= 5) { Toast("Up to 5 files per question."); break; }
            var p = path;
            var a = new Attachment { Path = p, Reading = Task.Run(() => MacEngine.Read(p)) };
            _attachments.Add(a);
            _ = WatchAttachment(a);
        }
        if (skipped > 0) Toast(skipped == 1 ? "That kind of file can't be attached." : $"{skipped} files can't be attached (PDF, Word, Excel, PowerPoint, text, code, CSV, web pages and pictures can).");
        RenderAttachments();
        UpdateSendButton();
        UpdatePlaceholder();
    }

    async Task WatchAttachment(Attachment a)
    {
        string? problem = null;
        try { if (await a.Reading is null) problem = $"There's no text in {a.Name} to read."; }
        catch (Exception ex) { problem = $"{a.Name} couldn't be read: {ex.Message}"; }
        RenderAttachments();
        if (problem is null) return;
        _attachments.Remove(a);
        RenderAttachments();
        UpdateSendButton();
        UpdatePlaceholder();
        Toast(problem);
    }

    const int MaxImages = 4;

    /// <summary>Attaches a picture file (scaled down in the background). False (with a toast) when it can't be.</summary>
    async Task<bool> AddImageFile(string path)
    {
        if (_images.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) return true;
        if (_images.Count >= MaxImages) { Toast($"Up to {MaxImages} pictures per question."); return false; }
        byte[]? data = await Task.Run(() =>
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length is 0 or > 40L * 1024 * 1024) return null;
                return ImagePrep.Shrink(path);
            }
            catch (Exception ex) { Log.Info("AI picture: " + ex.Message); return null; }
        });
        return AddPrepared(path, data);
    }

    bool AddPrepared(string path, byte[]? data)
    {
        if (data is null || ChatUi.FromBytes(data, 160) is not { } thumb) { Toast($"{Path.GetFileName(path)} couldn't be read as a picture."); return false; }
        if (_images.Count >= MaxImages) { Toast($"Up to {MaxImages} pictures per question."); return false; }
        _images.Add(new PendingImage { Path = path, Data = data, Thumb = thumb });
        RenderAttachments();
        UpdateVisionHint();
        UpdatePlaceholder();
        UpdateSendButton();
        return true;
    }

    /// <summary>A picture that isn't a file yet (clipboard, dragged from a page): kept in a temporary folder so it can be shown later.</summary>
    async Task<bool> AddImageBytes(byte[] encoded, string label)
    {
        if (_images.Count >= MaxImages) { Toast($"Up to {MaxImages} pictures per question."); return false; }
        try
        {
            var dir = ImagePrep.TempDir();
            var path = Path.Combine(dir, $"{label} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{label} {DateTime.Now:yyyy-MM-dd HH.mm.ss} ({n}).png");
            await File.WriteAllBytesAsync(path, encoded);
            return AddPrepared(path, await Task.Run(() => ImagePrep.Shrink(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("AI picture save: " + ex.Message); Toast("That picture couldn't be kept: " + ex.Message); return false; }
    }

    internal static byte[] Png(Bitmap b) { using var m = new MemoryStream(); b.Save(m); return m.ToArray(); }

    /// <summary>⌘V in the box: files and pictures are attached, text is pasted as text.</summary>
    async Task PasteAnything()
    {
        if (await PasteFromClipboard(quiet: true)) return;
        try { if (Clipboard is { } c && await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) is { Length: > 0 } t) _input.Box.SelectedText = t.Replace("\r\n", "\n"); }
        catch (Exception ex) { Log.Warn("AI paste: " + ex.Message); }
    }

    /// <summary>The clipboard's files or picture as attachments. Text beside a picture (a copied web page, a table) is text.</summary>
    async Task<bool> PasteFromClipboard(bool quiet = false)
    {
        try
        {
            if (Clipboard is not { } c) return false;
            var files = await Avalonia.Input.Platform.ClipboardExtensions.TryGetFilesAsync(c);
            var paths = files?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
            if (paths is { Count: > 0 }) { AttachFiles(paths); return true; }
            if (!quiet || string.IsNullOrEmpty(await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c)))
                if (await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(c) is { } b) return await AddImageBytes(Png(b), "Pasted picture");
            if (!quiet) Toast("There's no picture or file on the clipboard.");
        }
        catch (Exception ex) { Log.Warn("AI paste: " + ex.Message); if (!quiet) Toast("That couldn't be pasted."); }
        return false;
    }

    /// <summary>A page the next question is about ("Ask about this page", Browser's "Ask AI").</summary>
    void SetUrlChip(string? url)
    {
        _url = url;
        _suggestedUrl = null;
        RenderAttachments();
        UpdatePlaceholder();
        UpdateSendButton();
    }

    void RenderAttachments()
    {
        _attachRow.Children.Clear();
        Border Chip(UIElement icon, string text, string removeName, Action remove, string? tip = null)
        {
            var chip = new Grid();
            chip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            chip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            chip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(12, 0, 8, 0);
            chip.Children.Add(icon);
            var name = Ui.Text(text, 13.5, P.Text);
            name.MaxWidth = 220;
            Grid.SetColumn(name, 1);
            chip.Children.Add(name);
            var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 10) { Width = 28, Height = 28, MinWidth = 28, MinHeight = 28, Margin = new Thickness(2, 0, 0, 0) };
            x.SetRest(Brushes.Transparent);
            x.BorderThickness = new Thickness(0);
            x.SetForeground(P.SubText);
            AutomationProperties.SetName(x, removeName);
            x.Click += remove;
            Grid.SetColumn(x, 2);
            chip.Children.Add(x);
            var b = new Border { Child = chip, Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 6, 6), Height = 34 };
            if (tip is not null) b.ToolTip = tip;
            _attachRow.Children.Add(b);
            return b;
        }

        foreach (var img in _images)
        {
            var tile = new Grid { Width = 64, Height = 64, Margin = new Thickness(0, 6, 8, 6) };
            var pic = ChatUi.Picture(img.Thumb, 64, 64, P);
            pic.ToolTip = img.Name;
            AutomationProperties.SetName(pic, "Picture " + img.Name);
            tile.Children.Add(pic);
            var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 9) { Width = 22, Height = 22, MinWidth = 22, MinHeight = 22, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -4, 0) };
            x.SetRest(P.Bar);
            x.BorderBrush = P.Line;
            x.SetForeground(P.Text);
            AutomationProperties.SetName(x, "Remove picture " + img.Name);
            var it = img;
            x.Click += () => { _images.Remove(it); RenderAttachments(); UpdateVisionHint(); UpdatePlaceholder(); UpdateSendButton(); };
            tile.Children.Add(x);
            _attachRow.Children.Add(tile);
        }

        foreach (var a in _attachments)
        {
            bool reading = !a.Reading.IsCompleted;
            var icon = Ui.Icon(reading ? "" : Glyph.Document, 15, P.SubText);
            var att = a;
            var fileChip = Chip(icon, a.Name, "Remove " + a.Name, () => { _attachments.Remove(att); RenderAttachments(); UpdateSendButton(); UpdatePlaceholder(); }, a.Asked ? "Part of this chat: questions about it are answered from it. × takes it off." : null);
            if (a.Asked) fileChip.Opacity = 0.7;
        }

        if (_url is { } url)
            Chip(Ui.Icon("", 14, P.AccentText), "Ask about " + HostOf(url), "Don't ask about this page", () => SetUrlChip(null), url);
        else if (_suggestedUrl is { } sug)
        {
            var b = new GlassButton("", "Ask about this page", glyphSize: 13) { MinHeight = 34, Height = 34, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(22), Padding = new Thickness(12, 0, 16, 0) };
            ChatUi.SetChip(b, P, true);
            b.ToolTip = "Read " + sug + " and answer about it";
            AutomationProperties.SetName(b, "Ask about this page: " + HostOf(sug));
            b.Click += () => { _input.Text = ""; SetUrlChip(sug); FocusComposer(); };
            _attachRow.Children.Add(b);
        }

        if (_forcedTool is { } key)
        {
            var name = ToolName(key);
            Chip(Ui.Icon("", 14, P.AccentText), name, "Don't use " + name, () => { _forcedTool = null; RenderAttachments(); RenderChips(); UpdatePlaceholder(); }, "This question is answered with " + name);
        }
        if (_oneOffModel is { } mk)
        {
            var name = ModelCatalog.Find(mk)?.Name ?? mk;
            Chip(Ui.Icon("", 14, P.AccentText), "Answer with " + name, "Use the chosen model", () => { _oneOffModel = null; RenderAttachments(); RenderChips(); UpdateVisionHint(); }, "Only for the next question");
        }
        _attachRow.Visibility = _attachRow.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Pictures with a model that can't see them: which model will answer, or where to get one.</summary>
    void UpdateVisionHint()
    {
        bool pictures = _images.Count > 0;
        AIModelInfo? model = _oneOffModel is { } k ? ModelCatalog.Find(k) : _engine.CurrentModel;
        bool canSee;
        try { canSee = model is { Vision: true } && _engine.IsModelInstalled(model.Key, withVision: true); }
        catch { canSee = false; }
        if (!pictures || canSee) { _hint.Visibility = Visibility.Collapsed; _hint.Child = null; return; }
        var vision = EyesFor(model); bool ready; try { ready = ModelCatalog.VisionModel is { } v && _engine.IsModelInstalled(v.Key, withVision: true); } catch { ready = false; }
        if (ready) vision = ModelCatalog.VisionModel; ModelDownload? going = null; if (vision is not null) _modelDownloads.TryGetValue(vision.Key, out going);
        var row = new DockPanel(); var msg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; msg.Children.Add(Ui.Icon(Glyph.Info, 13, P.SubText)); string Going(DownloadProgress? p) => $"Getting the part that sees pictures… {(p is { Total: > 0 } ? $"{p.Done * 100.0 / p.Total:0} %" : "")} Until then only the text in them is read.";
        var t = Ui.Text(ready ? $"{vision!.Name} with vision will answer this" : going is not null ? Going(going.Last)
            : $"{model?.Name ?? "This model"} can't see pictures yet: only the text in them is read (by macOS)." + (vision is null ? "" : $" To look at the pictures themselves it needs its vision part ({EyesFacts(vision)})."), 13, P.SubText, wrap: true);
        t.Margin = new Thickness(8, 0, 0, 0); t.MaxWidth = 520; msg.Children.Add(t);
        if (going is not null) { going.Listener = p => t.Text = Going(p); var stop = new GlassButton(null, "Pause") { MinHeight = 36, Margin = new Thickness(8, 0, 0, 0) }; ChatUi.SetChip(stop, P, false); stop.Click += () => going.Cts.Cancel(); DockPanel.SetDock(stop, Dock.Right); row.Children.Add(stop); }
        else if (!ready && vision is not null)
        {
            bool off = AIApp.Settings.Offline; long size = vision.Projector!.Size + (SafeInstalled(vision.Key) ? 0 : vision.File.Size); var get = new GlassButton(Glyph.Download, $"Download ({Bytes(size)})", glyphSize: 13) { MinHeight = 36, Padding = new Thickness(12, 0, 14, 0), CornerRadius = new CornerRadius(20), Margin = new Thickness(8, 0, 0, 0), IsEnabled = !off };
            ChatUi.SetChip(get, P, true); get.ToolTip = off ? "Offline is on (Settings › Web search)" : $"Download the vision part of {vision.Name}"; AutomationProperties.SetName(get, "Download the part that sees pictures"); get.Click += () => GetEyes(vision); DockPanel.SetDock(get, Dock.Right); row.Children.Add(get);
        }
        row.Children.Add(msg);
        _hint.Child = row;
        AutomationProperties.SetName(_hint, t.Text);
        _hint.Visibility = Visibility.Visible;
    }

    /// <summary>What the composer is set to for the next question (the one-off choices are used up).</summary>
    AskChoice TakeChoice(string question, out string text)
    {
        text = question;
        var tool = _forcedTool;
        if (tool is null)
        {
            var known = EnabledTools().Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var (key, rest) = SlashCommands.Parse(question, k => known.Contains(k));
            if (key is not null) { tool = EnabledTools().First(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)).Key; text = rest; }
        }
        var choice = new AskChoice
        {
            Focus = _web ? _focus : SearchFocus.Web,
            Time = _web ? _time : TimeRange.Any,
            Url = _url,
            ForcedTool = tool,
            UseLibrary = _useLibrary && AIApp.Settings.LibraryFolders.Count > 0,
            Thinking = ThinkingAvailable ? _thinking : null,
            Length = _length,
            ModelKey = _oneOffModel,
            Images = _images.Count > 0 ? _images.Select(i => i.ToImage()).ToList() : null,
        };
        _forcedTool = null;
        _oneOffModel = null;
        _url = null;
        _suggestedUrl = null;
        _images.Clear();
        RenderChips();
        RenderAttachments();
        UpdateVisionHint();
        return choice;
    }

    /// <summary>A new chat starts with the default choices.</summary>
    void ResetComposerChoices()
    {
        _focus = DefaultSearchFocus;
        _time = DefaultTimeRange;
        _length = null;
        _thinking = null;
        _useLibrary = false;
        _forcedTool = null;
        _oneOffModel = null;
        _url = null;
        _suggestedUrl = null;
        _images.Clear();
        _slashForced = false;
        _slashPanel.Visibility = Visibility.Collapsed;
        RenderChips();
        RenderAttachments();
        UpdateVisionHint();
        UpdatePlaceholder();
    }
}

/// <summary>Scaling pictures down to what the model needs (≤ 1280 px) and upright, whatever kind macOS can read.</summary>
internal static class ImagePrep
{
    static string TempPath => Path.Combine(Path.GetTempPath(), "ArctoliteAI", "pictures");

    public static string TempDir()
    {
        var dir = TempPath;
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Deletes these pictures if they're our own temporary copies (pasted, snipped); other files are left alone.</summary>
    public static void DeleteTemp(IEnumerable<string> paths)
    {
        var root = Path.GetFullPath(TempPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var mine = paths.Where(p => !string.IsNullOrEmpty(p)).Select(p => { try { return Path.GetFullPath(p); } catch { return ""; } })
            .Where(p => p.StartsWith(root, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (mine.Count == 0) return;
        _ = Task.Run(() => { foreach (var p in mine) { try { File.Delete(p); } catch { } } });
    }

    /// <summary>Deletes pasted pictures and screenshots older than two days (they're copied into the history when saved).</summary>
    public static void CleanTemp()
    {
        try
        {
            var dir = TempPath;
            if (!Directory.Exists(dir)) return;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
                if (DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(2)) { try { f.Delete(); } catch { } }
        }
        catch { }
    }

    /// <summary>The picture for the model: a photo as JPEG, anything that may be see-through as PNG. Null when it isn't a picture. Any thread.</summary>
    public static byte[]? Shrink(string path) => Mac.Thumbnail(path, ImageFit.MaxSide, jpeg: Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".heic" or ".heif");
    public static string Mime(byte[] d) => d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8 ? "image/jpeg" : "image/png";
}
