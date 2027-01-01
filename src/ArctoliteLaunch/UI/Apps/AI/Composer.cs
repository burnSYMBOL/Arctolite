using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps.AI;

/// <summary>A file attached to the next question (its text is read in the background as soon as it's added).</summary>
internal sealed class Attachment
{
    public required string Path;
    public required Task<AIDocument?> Reading;
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>A picture attached to the next question, already scaled down (≤ 1280 px, JPEG).</summary>
internal sealed class PendingImage
{
    public required string Path;
    public required byte[] Jpeg;
    public required BitmapSource Thumb;
    public string Name => System.IO.Path.GetFileName(Path);
    public AIImage ToImage() => new(Path, Jpeg, "image/jpeg");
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
    double _keyboardInset;

    void BuildComposer()
    {
        _focus = DefaultSearchFocus;
        _time = DefaultTimeRange;
        var box = _input.Box;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        box.MaxHeight = 200;
        box.MinHeight = 48;
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Padding = new Thickness(6, 12, 6, 12);
        box.FontSize = Theme.Fs(16);
        box.SpellCheck.IsEnabled = true;
        box.PreviewKeyDown += OnComposerKey;
        box.TextChanged += (_, _) => OnComposerText();
        CommandManager.AddPreviewCanExecuteHandler(box, OnPasteCanExecute);
        CommandManager.AddPreviewExecutedHandler(box, OnPasteExecuted);
        // The chat leaves room under its last message for the pill, however tall it grows.
        _composerHost.SizeChanged += (_, _) => UpdateChatInset();
        ModelChanged += () => Dispatcher.BeginInvoke(() => { RenderChips(); UpdateVisionHint(); });
    }

    void UpdateChatInset()
    {
        double h = _composerHost.ActualHeight + _keyboardInset;
        _jump.Margin = new Thickness(0, 0, 0, h + 12);
        _chat.Margin = new Thickness(24, 8, 24, h + 40);
    }

    /// <summary>The touch keyboard covers this much of the window's bottom: the composer moves above it.</summary>
    void ApplyKeyboardInset(double inset)
    {
        inset = Math.Max(0, Math.Min(inset, ActualHeight * 0.7));
        if (Math.Abs(inset - _keyboardInset) < 1) return;
        _keyboardInset = inset;
        _composerHost.Margin = new Thickness(0, 0, 0, inset);
        UpdateChatInset();
        UpdateComposerHeight();
        if (_stick) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ScrollToEnd(false));
    }

    /// <summary>The box grows to several lines, but never so far that the chat disappears (portrait, touch keyboard up).</summary>
    void UpdateComposerHeight()
    {
        double room = Math.Max(0, ActualHeight - _keyboardInset);
        _input.Box.MaxHeight = Math.Clamp(room * 0.3, 96, 260);
    }

    /// <summary>Builds the floating pill (again after a look change, keeping the text box and its contents).</summary>
    void RestyleComposer()
    {
        // The text box draws its own frame; inside the pill it shouldn't.
        if (_input.Children[0] is Border frame) { frame.Background = Brushes.Transparent; frame.BorderThickness = new Thickness(0); }
        if (_input.Children[1] is TextBlock placeholder) placeholder.Foreground = P.SubText;
        _input.Box.Foreground = P.Text;
        _input.Box.CaretBrush = P.Text;
        if (_input.Parent is Panel oldParent) oldParent.Children.Remove(_input);
        if (_attachRow.Parent is Panel oldRow) oldRow.Children.Remove(_attachRow);
        if (_slashList.Parent is ScrollViewer oldList) oldList.Content = null;

        _clipButton = PillButton("", "Attach files or pictures", () => AttachMenu(_clipButton));
        _webButton = PillButton(Glyph.Globe, "Web search (Ctrl+Shift+S)", ToggleWeb);
        _micButton = PillButton(Glyph.Mic, "Speak your question", MicClicked);
        WireMicButton(_micButton); // speech hook: hold to talk
        _voiceButton = VoiceChatButton(); // speech hook: voice chat
        _sendButton = new GlassButton("", null, accent: true, circle: true, glyphSize: 17) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        _sendButton.Click += SendClicked;

        var row = new Grid { Margin = new Thickness(6, 2, 6, 2) };
        for (int i = 0; i < 6; i++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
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
        var slashScroll = new ScrollViewer { Content = _slashList, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        slashScroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _slashPanel = new Border
        {
            Child = slashScroll, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 6, 6, 4), Padding = new Thickness(4),
            Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
        };
        AutomationProperties.SetName(_slashPanel, "Tools");

        _hint = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 8, 10, 0) };

        _optionsRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 0) };
        _compactChips = ComposerChipLayout.Compact(_composerHost.ActualWidth);
        // Narrow window: Focus, Time and More; wide: every chip (wrapping if it must).
        _optionsRow.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool compact = ComposerChipLayout.Compact(e.NewSize.Width);
            if (compact == _compactChips) return;
            _compactChips = compact;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RenderChips);
        };

        var stack = new StackPanel();
        stack.Children.Add(_slashPanel);
        stack.Children.Add(_hint);
        stack.Children.Add(_attachRow);
        stack.Children.Add(_optionsRow);
        stack.Children.Add(row);
        var pill = Ui.Glass(28);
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
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 17) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(0, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom };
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
        _webButton.ToolTip = (_web ? "Web search is on" : "Web search is off") + " (Ctrl+Shift+S)";
    }

    bool MultiLine => _input.Text.Contains('\n');

    void UpdateSendButton()
    {
        bool streaming = _askCts is not null && _turns.Any(t => t.Streaming);
        bool empty = _input.Text.Trim().Length == 0 && _attachments.Count == 0 && _images.Count == 0 && _url is null;
        bool offerContinue = !streaming && empty && _continueOffer is { } c && c.CanContinue && IsLastAnswer(c);
        _sendButton.GlyphText = streaming ? "" : offerContinue ? "" : "";
        _sendButton.ToolTip = streaming ? "Stop (Esc)" : offerContinue ? "Continue the answer" : MultiLine ? "Send (Ctrl+Enter)" : "Send (Enter)";
        AutomationProperties.SetName(_sendButton, streaming ? "Stop" : offerContinue ? "Continue the answer" : "Send");
        _sendButton.Opacity = streaming || offerContinue || !empty ? 1 : 0.45;
    }

    void SendClicked()
    {
        if (_askCts is not null && _turns.Any(t => t.Streaming)) { Stop(); return; }
        bool empty = _input.Text.Trim().Length == 0 && _attachments.Count == 0 && _images.Count == 0 && _url is null;
        if (empty && _continueOffer is { } c && c.CanContinue && IsLastAnswer(c)) { Continue(c); return; }
        Send(_input.Text);
    }

    void FocusComposer()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Sheets.IsOpen) return;
            _input.Box.Focus();
            Keyboard.Focus(_input.Box);
            _input.Box.CaretIndex = _input.Box.Text.Length;
        });
    }

    void SetPlaceholder(string text)
    {
        if (_input.Children[1] is TextBlock t) t.Text = text;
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
        else if (_attachments.Count > 0) text = $"Ask about {_attachments[0].Name}";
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

    void OnComposerKey(object sender, KeyEventArgs e)
    {
        var box = _input.Box;
        var mods = Keyboard.Modifiers;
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
            case Key.Enter when slash && mods == ModifierKeys.None:
                PickSlash(_slashIndex);
                e.Handled = true;
                return;
            case Key.Up when mods == ModifierKeys.None && box.Text.Length == 0 && _askCts is null:
                // Up in the empty box edits the last question.
                if (_turns.LastOrDefault(t => t.IsUser) is { } last) { EditQuestion(last); e.Handled = true; }
                return;
            case Key.Enter when !box.IsReadOnly:
                if (mods == ModifierKeys.Control) { e.Handled = true; Send(_input.Text); return; }
                if ((mods & ModifierKeys.Shift) != 0) return; // a new line
                if (MultiLine) return; // multi-line mode: Enter adds a line, Ctrl+Enter sends
                e.Handled = true;
                Send(_input.Text);
                return;
        }
    }

    // ───────── option chips ─────────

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
        if (_web)
        {
            // One chip for where to search (a big list with what each one does), one for how recent.
            GlassButton? focus = null;
            var fname = ChatUi.FocusName(_focus);
            focus = Add(ChatUi.FocusGlyph(_focus), (_compactChips ? fname : "Focus: " + fname) + " ▾", _focus != SearchFocus.Web, () => FocusMenu(focus!), "Where to search: the web, news, papers, Reddit, YouTube, code or Wikipedia", "Search focus: " + fname);
            GlassButton? time = null;
            time = Add("", ChatUi.TimeName(_time) + " ▾", _time != TimeRange.Any, () => TimeMenu(time!), "How recent the pages should be", "Time range: " + ChatUi.TimeName(_time));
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
        lenChip = Add("", ChatUi.LengthName(len) + " ▾", _length is not null && _length != AIApp.Settings.Length, () => LengthMenu(lenChip!), "How long the answer should be", "Answer length: " + ChatUi.LengthName(len));
        if (ThinkingAvailable)
        {
            bool think = _thinking ?? ThinkingOn;
            Add("", "Think", think, ToggleThinking, think ? "Thinks before answering (slower, better for puzzles and maths)" : "Answers straight away", "Think first");
        }
        if (AIApp.Settings.LibraryFolders.Count > 0)
            Add(Glyph.Library, "My files", _useLibrary, ToggleLibrary, "Also search the documents in your library folders", "Search my files");
        GlassButton? presets = null;
        presets = Add("", "Presets ▾", false, () => PresetsMenu(presets!), "Apply a saved instruction to what you typed, or to the last answer");
        GlassButton? tools = null;
        tools = Add("", "Tools", _forcedTool is not null, () => ShowToolsList(), "Pick a tool to answer with (or type /) — Ctrl+/");
        GlassButton? model = null;
        model = Add("", (_oneOffModel is { } mk ? ModelCatalog.Find(mk)?.Name ?? mk : "Model") + " ▾", _oneOffModel is not null, () => OneOffModelMenu(model!), "Answer the next question with another model — Ctrl+M", "Answer with another model");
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
            new("", "Answer length", () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => LengthMenu(anchor)), Hint: ChatUi.LengthName(len)),
        };
        if (ThinkingAvailable)
        {
            bool think = _thinking ?? ThinkingOn;
            items.Add(new MenuItemSpec(think ? Glyph.Check : "", "Think first", ToggleThinking, Hint: think ? "On: slower, better for puzzles and maths" : "Off: answers straight away"));
        }
        if (AIApp.Settings.LibraryFolders.Count > 0)
            items.Add(new MenuItemSpec(_useLibrary ? Glyph.Check : Glyph.Library, "Search my files", ToggleLibrary, Hint: _useLibrary ? "On" : "Off"));
        items.Add(new MenuItemSpec("", "Presets…", () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => PresetsMenu(anchor)), Hint: "Apply a saved instruction"));
        items.Add(new MenuItemSpec("", "Tools…", ShowToolsList, Hint: _forcedTool is { } k ? ToolName(k) : "Pick a tool to answer with (or type /)"));
        items.Add(new MenuItemSpec("", "Model…", () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => OneOffModelMenu(anchor)), Hint: _oneOffModel is { } mk ? ModelCatalog.Find(mk)?.Name ?? mk : "The chosen model"));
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
        if (presets.Count == 0) { Toast("No presets yet: add them in Settings."); return; }
        bool typed = _input.Text.Trim().Length > 0;
        var last = _turns.LastOrDefault(t => !t.IsUser && t.Text.Length > 0 && !t.Streaming);
        var items = presets.Select(p => new MenuItemSpec(string.IsNullOrEmpty(p.Glyph) ? PromptPresets.DefaultGlyph : p.Glyph, p.Name, () => ApplyPreset(p), Enabled: typed || last is not null)).ToList();
        ShowMenu(items, anchor, typed ? "Apply to what you typed" : last is not null ? "Apply to the last answer" : "Type something first");
    }

    async void ApplyPreset(PromptPreset p)
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return; }
        var typed = _input.Text;
        var last = _turns.LastOrDefault(t => !t.IsUser && t.Text.Length > 0 && !t.Streaming);
        var subject = ChatRules.PresetSubject(typed, last is null ? null : Md.Plain(CitationTidy.DropUnknown(last.Text.ToString(), last.Sources.Count)));
        if (subject is null) { Toast("Type some text first, or ask a question to apply it to its answer."); return; }
        string? argument = null;
        if (PromptPresets.Argument(p) is { } what)
        {
            // "Translate into {language}": ask for the value first.
            argument = await Sheets.Prompt(p.Name, char.ToUpperInvariant(what[0]) + what[1..], "", "Apply");
            if (string.IsNullOrWhiteSpace(argument)) return;
        }
        if (StillAnswering()) return;
        _input.Text = "";
        Send(PromptPresets.Compose(p, subject, argument), web: false); // the text is the subject, not something to search for
    }

    /// <summary>"Answer with…": a model for the next question only (Ctrl+M).</summary>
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

    /// <summary>Ctrl+/ or the Tools chip: shows the list (by typing "/" into an empty box).</summary>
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

    bool _slashForced; // shown by Ctrl+/ over typed text (picking keeps the text)

    void ShowSlash(string query)
    {
        _slashForced = SlashCommands.Query(_input.Text) is null;
        _slashItems = SlashCommands.Filter(EnabledTools(), t => t.Key, t => t.Name, query, 8);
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
        if (_slashItems.Count == 0) return;
        _slashIndex = (_slashIndex + delta + _slashItems.Count) % _slashItems.Count;
        RenderSlash();
    }

    void RenderSlash()
    {
        _slashList.Children.Clear();
        if (_slashItems.Count == 0)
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
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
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
            var row = new GlassButton(null) { MinHeight = 52, HorizontalContentAlignmentLeft = true, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 2) };
            row.Child = g;
            row.SetRest(i == _slashIndex ? Theme.AccentSoft : Brushes.Transparent);
            row.BorderThickness = new Thickness(0);
            AutomationProperties.SetName(row, $"{t.Name}: {t.Description}");
            int index = i;
            row.Click += () => PickSlash(index);
            _slashList.Children.Add(row);
            if (i == _slashIndex) row.BringIntoView();
        }
    }

    void PickSlash(int index)
    {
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
        bool clip = false;
        try { clip = Clipboard.ContainsImage() || Clipboard.ContainsFileDropList(); } catch { }
        ShowMenu(new[]
        {
            new MenuItemSpec(Glyph.Document, "Files…", () => PickFiles(), Hint: "PDF, Word, Excel, text, CSV"),
            new MenuItemSpec(Glyph.Picture, "Pictures…", () => PickPictures()),
            new MenuItemSpec("", "Take a photo", () => TakePhoto()),
            new MenuItemSpec(Glyph.Monitor, "Screenshot", () => TakeScreenshot(), Hint: "Snip part of the screen"),
            new MenuItemSpec("", "Paste", () => PasteFromClipboard(), Enabled: clip, Hint: "Ctrl+V"),
        }, anchor, "Attach");
    }

    /// <summary>"*.pdf;*.docx;…" for every document type Arctolite AI reads.</summary>
    static string DocFilter => string.Join(";", DocExts.Select(e => "*" + e));

    void PickFiles()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Attach files",
            Multiselect = true,
            Filter = "Documents and pictures|" + DocFilter + ";*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.heic|Documents and code (PDF, Word, Excel, PowerPoint, ePub, email, text, source code, web pages…)|" + DocFilter + "|All files|*.*",
        };
        if (dlg.ShowDialog(this) == true) AttachFiles(dlg.FileNames);
        FocusComposer();
    }

    void PickPictures()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Attach pictures",
            Multiselect = true,
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.heic;*.heif|All files|*.*",
        };
        if (dlg.ShowDialog(this) == true) AttachFiles(dlg.FileNames);
        FocusComposer();
    }

    /// <summary>Files from the picker, a drop or the clipboard: pictures become picture chips, documents file chips.</summary>
    void AttachFiles(IEnumerable<string> paths)
    {
        int skipped = 0;
        foreach (var path in paths)
        {
            if (!Directory.Exists(path) && SuiteLink.IsImage(path)) { _ = AddImageFile(path); continue; }
            if (Directory.Exists(path) || !DocExts.Contains(Path.GetExtension(path).ToLowerInvariant())) { skipped++; continue; }
            if (_attachments.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            if (_attachments.Count >= 5) { Toast("Up to 5 files per question."); break; }
            var p = path;
            var a = new Attachment { Path = p, Reading = Task.Run(() => AIEngineFactory.Read(p)) };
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
        try { if (await a.Reading is null) problem = $"{a.Name} can't be read" + (AIEngineFactory.ReadDocument is null ? " yet (only .txt and .md for now)." : "."); }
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
        byte[]? jpeg = await Task.Run(() =>
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length is 0 or > 40L * 1024 * 1024) return null;
                return ImagePrep.ToJpeg(File.ReadAllBytes(path));
            }
            catch (Exception ex) { Log.Info("AI picture: " + ex.Message); return null; }
        });
        return AddPrepared(path, jpeg);
    }

    bool AddPrepared(string path, byte[]? jpeg)
    {
        if (jpeg is null || ChatUi.FromBytes(jpeg, 160) is not { } thumb) { Toast($"{Path.GetFileName(path)} couldn't be read as a picture."); return false; }
        if (_images.Count >= MaxImages) { Toast($"Up to {MaxImages} pictures per question."); return false; }
        _images.Add(new PendingImage { Path = path, Jpeg = jpeg, Thumb = thumb });
        RenderAttachments();
        UpdateVisionHint();
        UpdatePlaceholder();
        UpdateSendButton();
        return true;
    }

    /// <summary>A picture that isn't a file yet (clipboard, screenshot): saved as a JPEG in a temporary folder so it can be shown later.</summary>
    async Task<bool> AddImageBytes(byte[] encoded, string label)
    {
        if (_images.Count >= MaxImages) { Toast($"Up to {MaxImages} pictures per question."); return false; }
        var jpeg = await Task.Run(() => { try { return ImagePrep.ToJpeg(encoded); } catch (Exception ex) { Log.Info("AI picture: " + ex.Message); return null; } });
        if (jpeg is null) { Toast("That picture couldn't be read."); return false; }
        string path;
        try
        {
            var dir = ImagePrep.TempDir();
            path = Path.Combine(dir, $"{label} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.jpg");
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{label} {DateTime.Now:yyyy-MM-dd HH.mm.ss} ({n}).jpg");
            await File.WriteAllBytesAsync(path, jpeg);
        }
        catch (Exception ex) { Log.Warn("AI picture save: " + ex.Message); Toast("That picture couldn't be kept: " + ex.Message); return false; }
        return AddPrepared(path, jpeg);
    }

    void OnPasteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        try
        {
            if (!Clipboard.ContainsText() && (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList())) { e.CanExecute = true; e.Handled = true; }
        }
        catch { }
    }

    void OnPasteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        try
        {
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is { Count: > 0 } files)
            {
                e.Handled = true;
                AttachFiles(files.Cast<string>().ToList());
                return;
            }
            if (!Clipboard.ContainsText() && Clipboard.ContainsImage())
            {
                e.Handled = true;
                PasteFromClipboard();
            }
        }
        catch (Exception ex) { Log.Warn("AI paste: " + ex.Message); }
    }

    /// <summary>The clipboard's picture (or files) as attachments.</summary>
    void PasteFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is { Count: > 0 } files) { AttachFiles(files.Cast<string>().ToList()); return; }
            if (ClipboardPicture() is { } bytes) { _ = AddImageBytes(bytes, "Pasted picture"); return; }
            Toast("There's no picture on the clipboard.");
        }
        catch (Exception ex) { Log.Warn("AI paste: " + ex.Message); Toast("The clipboard is busy; try again."); }
    }

    /// <summary>The clipboard's picture, encoded (PNG data when an app put it there: that keeps transparency right).</summary>
    static byte[]? ClipboardPicture()
    {
        if (Clipboard.GetData("PNG") is MemoryStream png && png.Length > 0) return png.ToArray();
        if (Clipboard.GetImage() is not { } img) return null;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    readonly List<DispatcherTimer> _watchers = new();

    /// <summary>Opens a camera app and attaches the next photo saved in the Camera Roll (within 3 minutes).</summary>
    void TakePhoto()
    {
        string dir;
        try { dir = Arctolite.UI.Apps.Camera.CameraEngine.CameraRoll(); }
        catch (Exception ex) { Toast("The camera folder isn't available: " + ex.Message); return; }
        var since = DateTime.Now.AddSeconds(-2);
        try
        {
            if (SuiteLink.Available) SuiteLink.OpenApp("camera", null);
            else Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("AI camera: " + ex.Message); Toast("The Camera app couldn't be opened."); return; }
        Toast("Take a photo: it's attached here as soon as it's saved.");
        var started = DateTime.Now;
        string? candidate = null;
        long candidateSize = -1;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += async (_, _) =>
        {
            if (DateTime.Now - started > TimeSpan.FromMinutes(3)) { StopWatcher(t); return; }
            try
            {
                var newest = new DirectoryInfo(dir).EnumerateFiles().Where(f => SuiteLink.IsImage(f.FullName) && f.LastWriteTime > since).OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
                if (newest is null) return;
                // Wait until the file stops growing (the camera may still be writing it).
                if (newest.FullName != candidate || newest.Length != candidateSize) { candidate = newest.FullName; candidateSize = newest.Length; return; }
                StopWatcher(t);
                if (await AddImageFile(newest.FullName)) { Activate(); FocusComposer(); Toast("Photo attached"); }
            }
            catch (Exception ex) { Log.Info("AI camera watch: " + ex.Message); }
        };
        _watchers.Add(t);
        t.Start();
    }

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    /// <summary>Windows' snipping overlay; the snip it puts on the clipboard is attached.</summary>
    void TakeScreenshot()
    {
        uint seq = GetClipboardSequenceNumber();
        try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("AI screenclip: " + ex.Message); Toast("Windows' snipping tool couldn't be opened."); return; }
        var started = DateTime.Now;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        t.Tick += async (_, _) =>
        {
            if (DateTime.Now - started > TimeSpan.FromSeconds(90)) { StopWatcher(t); return; }
            if (GetClipboardSequenceNumber() == seq) return;
            seq = GetClipboardSequenceNumber();
            try
            {
                if (!Clipboard.ContainsImage()) return;
                StopWatcher(t);
                if (ClipboardPicture() is { } bytes && await AddImageBytes(bytes, "Screenshot")) { Activate(); FocusComposer(); }
            }
            catch (Exception ex) { Log.Info("AI screenshot: " + ex.Message); }
        };
        _watchers.Add(t);
        t.Start();
    }

    void StopWatcher(DispatcherTimer t)
    {
        t.Stop();
        _watchers.Remove(t);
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
            chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(12, 0, 8, 0);
            chip.Children.Add(icon);
            var name = Ui.Text(text, 13.5, P.Text);
            name.MaxWidth = 220;
            Grid.SetColumn(name, 1);
            chip.Children.Add(name);
            var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 10) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(2, 0, 0, 0) };
            x.SetRest(Brushes.Transparent);
            x.BorderThickness = new Thickness(0);
            x.SetForeground(P.SubText);
            AutomationProperties.SetName(x, removeName);
            x.Click += remove;
            Grid.SetColumn(x, 2);
            chip.Children.Add(x);
            var b = new Border { Child = chip, Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 6, 6), Height = 44, ToolTip = tip };
            _attachRow.Children.Add(b);
            return b;
        }

        foreach (var img in _images)
        {
            var tile = new Grid { Width = 64, Height = 64, Margin = new Thickness(0, 0, 8, 6) };
            var pic = ChatUi.Picture(img.Thumb, 64, 64, P);
            pic.ToolTip = img.Name;
            AutomationProperties.SetName(pic, "Picture " + img.Name);
            tile.Children.Add(pic);
            var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 9) { Width = 28, Height = 28, MinWidth = 28, MinHeight = 28, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, -6, 0) };
            x.SetRest(P.Bar);
            x.BorderBrush = P.Line;
            x.SetForeground(P.Text);
            AutomationProperties.SetName(x, "Remove picture " + img.Name);
            var it = img;
            x.Click += () => { _images.Remove(it); RenderAttachments(); UpdateVisionHint(); UpdatePlaceholder(); UpdateSendButton(); };
            // The visible × is small; the whole corner (44 px) takes the tap.
            var hit = new Border { Width = 44, Height = 44, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -14, -14, 0), Child = x };
            tile.Children.Add(hit);
            _attachRow.Children.Add(tile);
        }

        foreach (var a in _attachments)
        {
            bool reading = !a.Reading.IsCompleted;
            var icon = Ui.Icon(reading ? "" : Glyph.Document, 15, P.SubText);
            if (reading && !Anim.Reduced)
            {
                var spin = new RotateTransform();
                icon.RenderTransformOrigin = new Point(0.5, 0.5);
                icon.RenderTransform = spin;
                spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1))) { RepeatBehavior = RepeatBehavior.Forever });
            }
            var att = a;
            Chip(icon, a.Name, "Remove " + a.Name, () => { _attachments.Remove(att); RenderAttachments(); UpdateSendButton(); UpdatePlaceholder(); });
        }

        if (_url is { } url)
            Chip(Ui.Icon("", 14, P.AccentText), "Ask about " + HostOf(url), "Don't ask about this page", () => SetUrlChip(null), url);
        else if (_suggestedUrl is { } sug)
        {
            var b = new GlassButton("", "Ask about this page", glyphSize: 13) { MinHeight = 44, Height = 44, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(22), Padding = new Thickness(12, 0, 16, 0) };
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
        bool pictures = _images.Count > 0 || _suiteImages is { Count: > 0 };
        AIModelInfo? model = _oneOffModel is { } k ? ModelCatalog.Find(k) : _engine.CurrentModel;
        bool canSee;
        try { canSee = model is { Vision: true } && _engine.IsModelInstalled(model.Key, withVision: true); }
        catch { canSee = false; }
        if (!pictures || canSee) { _hint.Visibility = Visibility.Collapsed; _hint.Child = null; return; }
        var vision = ModelCatalog.VisionModel;
        bool ready;
        try { ready = vision is not null && _engine.IsModelInstalled(vision.Key, withVision: true); }
        catch { ready = false; }
        var row = new DockPanel();
        if (!ready)
        {
            var get = new GlassButton(Glyph.Download, "Models…", glyphSize: 13) { MinHeight = 40, Height = 40, Padding = new Thickness(12, 0, 14, 0), CornerRadius = new CornerRadius(20), Margin = new Thickness(8, 0, 0, 0) };
            ChatUi.SetChip(get, P, true);
            get.ToolTip = $"Download {vision?.Name ?? "a model that can see pictures"} with its vision part";
            get.Click += () => _ = ShowModels();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get);
        }
        var msg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        msg.Children.Add(Ui.Icon(Glyph.Info, 13, P.SubText));
        var t = Ui.Text(ready ? $"{vision!.Name} with vision will answer this"
            : ImageOcr.Available ? $"{model?.Name ?? "This model"} can't see pictures: the text in them will be read instead (Windows text recognition). For the pictures themselves, get {vision?.Name ?? "a vision model"} with vision."
            : $"{model?.Name ?? "This model"} can't see pictures: {vision?.Name ?? "a vision model"} with vision is needed", 13, P.SubText, wrap: true);
        t.Margin = new Thickness(8, 0, 0, 0);
        t.MaxWidth = 560;
        msg.Children.Add(t);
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

/// <summary>Scaling pictures down to what the model needs (≤ 1280 px, JPEG quality 85), upright and on white.</summary>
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

    /// <summary>Any picture Windows can decode → JPEG bytes (any thread).</summary>
    public static byte[]? ToJpeg(byte[] data)
    {
        var dec = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        if (dec.Frames.Count == 0) return null;
        BitmapSource frame = dec.Frames[0];
        int orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation") && md.GetQuery("System.Photo.Orientation") is ushort o) orientation = o;
        }
        catch { }
        var (w, h, scaled) = ImageFit.Size(frame.PixelWidth, frame.PixelHeight);
        BitmapSource src = frame;
        if (scaled) src = new TransformedBitmap(src, new ScaleTransform(w / (double)frame.PixelWidth, h / (double)frame.PixelHeight));
        var (deg, mirror) = ImageFit.Orientation(orientation);
        if (mirror || deg != 0)
        {
            var tg = new TransformGroup();
            if (mirror) tg.Children.Add(new ScaleTransform(-1, 1));
            if (deg != 0) tg.Children.Add(new RotateTransform(deg));
            src = new TransformedBitmap(src, tg);
        }
        src = OnWhite(src);
        var enc = new JpegBitmapEncoder { QualityLevel = ImageFit.JpegQuality };
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Transparent parts on white (JPEG has no transparency). A picture whose alpha is all zero (some clipboard copies) is taken as opaque.</summary>
    static BitmapSource OnWhite(BitmapSource src)
    {
        var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bgra.CopyPixels(px, stride, 0);
        bool anyOpaque = false, anyTransparent = false;
        for (int i = 3; i < px.Length; i += 4)
        {
            if (px[i] != 0) anyOpaque = true;
            if (px[i] != 255) anyTransparent = true;
            if (anyOpaque && anyTransparent) break;
        }
        var rgb = new byte[w * 3 * h];
        for (int i = 0, j = 0; i < px.Length; i += 4, j += 3)
        {
            int a = anyOpaque ? px[i + 3] : 255;
            if (!anyTransparent || a == 255) { rgb[j] = px[i]; rgb[j + 1] = px[i + 1]; rgb[j + 2] = px[i + 2]; continue; }
            rgb[j] = (byte)((px[i] * a + 255 * (255 - a)) / 255);
            rgb[j + 1] = (byte)((px[i + 1] * a + 255 * (255 - a)) / 255);
            rgb[j + 2] = (byte)((px[i + 2] * a + 255 * (255 - a)) / 255);
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, rgb, w * 3);
        result.Freeze();
        return result;
    }
}
