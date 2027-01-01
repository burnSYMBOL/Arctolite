using System.Text;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>How a question was asked (kept on the question and its answer, so Regenerate asks the same way).</summary>
internal sealed record AskChoice
{
    public SearchFocus Focus { get; init; }
    public TimeRange Time { get; init; }
    public string? Url { get; init; }
    public string? ForcedTool { get; init; }
    public bool UseLibrary { get; init; }
    public bool? Thinking { get; init; }
    public AnswerLength? Length { get; init; }
    /// <summary>"Answer with…" for this one question (null = the chosen model).</summary>
    public string? ModelKey { get; init; }
    /// <summary>Pictures (already scaled down to JPEG).</summary>
    public IReadOnlyList<AIImage>? Images { get; init; }
    /// <summary>Asked in voice chat: the answer is written to be heard.</summary>
    public bool Spoken { get; init; }
}

/// <summary>One version of an answer (Regenerate, another model, Compare).</summary>
internal sealed record AnswerSnapshot(
    string Text, List<AISource> Sources, string Thinking, double? ThinkingSeconds, List<ToolOutput> Tools, List<ImageHit> Images,
    List<string> FollowUps, string? ModelKey, string? ModelName, string? Meta, string? Error, bool Stopped, bool CutOff, CitationReport? Citations);

/// <summary>One message in the conversation on screen (the view is rebuilt from this when the look changes).</summary>
internal sealed class ChatTurn
{
    public bool IsUser;
    /// <summary>The text (Markdown for answers), growing while it streams.</summary>
    public readonly StringBuilder Text = new();
    public List<AISource> Sources = new();
    /// <summary>File names attached to a question.</summary>
    public List<string> Attachments = new();
    /// <summary>What the engine is doing right now (null when it's writing or done).</summary>
    public string? Step;
    public bool Streaming;
    public string? Error;
    /// <summary>"2.4 s · 312 tokens" under a finished answer.</summary>
    public string? Meta;
    /// <summary>For an answer: the question it answers and how it was asked (for regenerate).</summary>
    public string Question = "";
    public bool WebSearch;
    public List<AIDocument>? Documents;
    /// <summary>Documents of earlier questions in the chat, still in play when this was asked.</summary>
    public List<AIDocument>? EarlierDocuments;
    /// <summary>Files a reopened answer was about (from its document sources), read again on regenerate.</summary>
    public List<string> DocumentPaths = new();
    public int SearchSteps;
    public FrameworkElement? View;
    /// <summary>The question is being changed where it stands.</summary>
    public bool Editing;
    /// <summary>Something it says about the person, offered to be remembered.</summary>
    public string? MemoryOffer;

    // ---- 2.2
    /// <summary>How it was asked (questions show it as chips; answers re-ask with it).</summary>
    public AskChoice Asked = new();
    /// <summary>A question's attached pictures (files on disk, for the thumbnails).</summary>
    public List<string> ImagePaths = new();
    /// <summary>The model's reasoning (folded away at the top of the answer).</summary>
    public readonly StringBuilder Thinking = new();
    public DateTime? ThinkingStarted;
    public double? ThinkingSeconds;
    public bool ThinkingOpen;
    public List<ToolOutput> Tools = new();
    public List<ImageHit> Images = new();
    public List<string> FollowUps = new();
    public string? ModelKey, ModelName;
    /// <summary>Stopped by the user before the end (Continue carries on).</summary>
    public bool Stopped;
    /// <summary>Ended because it used all the tokens it was allowed (Continue carries on).</summary>
    public bool CutOff;
    public CitationReport? Citations;
    /// <summary>Every version once there's more than one (Regenerate / another model); null while there's only one.</summary>
    public AnswerVersions<AnswerSnapshot>? Versions;
    /// <summary>Show the previous version beside this one (wide windows).</summary>
    public bool Comparing;
    /// <summary>The version shown beside the current one while comparing.</summary>
    public int CompareIndex = -1;
    /// <summary>What's in the chat list for this turn when it isn't <see cref="View"/> itself (the side-by-side comparison).</summary>
    public FrameworkElement? Host;
    /// <summary>A copy shown for comparison (not part of the conversation).</summary>
    public bool IsCopy;

    /// <summary>An instant tool answer (2+2, a UUID): the card is the whole answer.</summary>
    public bool InstantOnly
    {
        get
        {
            var instant = Tools.FirstOrDefault(t => t.Instant);
            if (instant is null) return false;
            var text = Text.ToString().Trim();
            return text.Length == 0 || text == (instant.Markdown ?? instant.Text).Trim();
        }
    }

    /// <summary>Written with nothing to check it against: no page, document or tool.</summary>
    public bool FromMemory => !IsUser && !Streaming && Text.Length > 0 && Error is null && Sources.Count == 0 && Tools.Count == 0 && Documents is not { Count: > 0 } && EarlierDocuments is not { Count: > 0 };
    /// <summary>The tool this question was for, when it needs the internet and the web was off ("Weather").</summary>
    public string? NeedsWeb;
    /// <summary>From this answer on the chat's first questions (this many) no longer fit: it doesn't know them.</summary>
    public int Forgotten;

    public bool CanContinue => !IsUser && !Streaming && !IsCopy && Text.Length > 0 && (Stopped || CutOff);

    public AnswerSnapshot Snapshot() => new(Text.ToString(), Sources.ToList(), Thinking.ToString(), ThinkingSeconds, Tools.ToList(), Images.ToList(), FollowUps.ToList(),
        ModelKey, ModelName, Meta, Error, Stopped, CutOff, Citations);

    public void Restore(AnswerSnapshot s)
    {
        Text.Clear().Append(s.Text);
        Sources = s.Sources.ToList();
        Thinking.Clear().Append(s.Thinking);
        ThinkingSeconds = s.ThinkingSeconds;
        ThinkingStarted = null;
        Tools = s.Tools.ToList();
        Images = s.Images.ToList();
        FollowUps = s.FollowUps.ToList();
        ModelKey = s.ModelKey;
        ModelName = s.ModelName;
        Meta = s.Meta;
        Error = s.Error;
        Stopped = s.Stopped;
        CutOff = s.CutOff;
        Citations = s.Citations;
        Step = null;
        SearchSteps = 0;
    }

    /// <summary>Empties an answer before it's written again.</summary>
    public void ClearAnswer() => Restore(new AnswerSnapshot("", new(), "", null, new(), new(), new(), null, null, null, null, false, false, null));

    /// <summary>A detached copy of a version (for the comparison's other side).</summary>
    public ChatTurn CopyOf(AnswerSnapshot s)
    {
        var t = new ChatTurn { Question = Question, WebSearch = WebSearch, Asked = Asked, IsCopy = true };
        t.Restore(s);
        return t;
    }
}

/// <summary>What the message views need from the window.</summary>
internal interface IChatHost
{
    AppPalette P { get; }
    MdStyle MarkdownStyle(ChatTurn turn);
    void OpenLink(string url);
    void Copy(string text, string? toast = null);
    void Speak(ChatTurn turn);
    bool IsSpeaking(ChatTurn turn);
    /// <summary>The sentence and word of this answer being read right now.</summary>
    SpeechProgress? ReadingNow(ChatTurn turn);
    void Regenerate(ChatTurn turn);
    bool IsLastAnswer(ChatTurn turn);
    void EditQuestion(ChatTurn turn);
    /// <summary>Changes a question where it stands; then either in its place (what followed goes) or as a chat of its own.</summary>
    void StartEdit(ChatTurn turn);
    void EndEdit(ChatTurn turn, string? text, bool asNew);
    void AnswerOffer(ChatTurn turn, bool yes);
    void SaveAsPrompt(ChatTurn turn);
    /// <summary>Takes a question and its answer out of the chat (asks first).</summary>
    void DeleteExchange(ChatTurn question);
    /// <summary>Where the size of the model's memory for a chat is set.</summary>
    void OpenContextSettings();
    /// <summary>The answer as a page beside the chat, to edit.</summary>
    void OpenPage(ChatTurn turn);
    void ShowMenu(IReadOnlyList<MenuItemSpec> items, FrameworkElement anchor);

    // ---- 2.2
    void Toast(string message, string? action = null, Action? act = null);
    bool IsLastQuestion(ChatTurn turn);
    /// <summary>"Edit" on an earlier question: a new conversation from there, the old one untouched.</summary>
    void BranchFrom(ChatTurn question);
    /// <summary>Asks a question in this chat (follow-up chips).</summary>
    void Ask(string question);
    void Continue(ChatTurn turn);
    void SwitchVersion(ChatTurn turn, int delta);
    /// <summary>The answer's "…" menu (other models, compare, notes, reminders, calendar, export).</summary>
    void ShowAnswerMenu(ChatTurn turn, FrameworkElement anchor);
    /// <summary>The web was off, and the question looks like one for it: asks again with the web on.</summary>
    void AskOnline(ChatTurn turn);
    void OpenImage(ImageHit image);
    void OpenPicture(string path);
    void SavePng(byte[] png, string name);
    void CopyPng(byte[] png);
    /// <summary>Whether pictures from the web may be loaded (not offline).</summary>
    bool LoadWebImages { get; }
    string ToolName(string key);
}

internal static class ChatUi
{
    /// <summary>The app's sparkle.</summary>
    public static Control Sparkle(double size, IBrush fill) => Ui.Icon("sf:sparkles", size * 0.82, fill);

    public static GlassButton SmallAction(AppPalette p, string glyph, string name, Action act)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 36, Height = 36, MinWidth = 36, MinHeight = 36, Margin = new Thickness(0, 0, 2, 0) };
        b.SetRest(Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        b.SetForeground(p.SubText);
        b.ToolTip = name;
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    /// <summary>A small rounded chip (focus, tool, model): 40 px tall with a margin, at least 44 wide.</summary>
    public static GlassButton Chip(AppPalette p, string? glyph, string text, bool on = false, string? name = null)
    {
        var b = new GlassButton(glyph, text, glyphSize: 13) { MinHeight = 30, Height = 30, MinWidth = 32, Padding = new Thickness(12, 0, 14, 0), Margin = new Thickness(0, 2, 6, 2), CornerRadius = new CornerRadius(20) };
        SetChip(b, p, on);
        AutomationProperties.SetName(b, name ?? text);
        return b;
    }

    public static void SetChip(GlassButton b, AppPalette p, bool on)
    {
        if (on)
        {
            b.SetRest(Skin.AccentSoft);
            b.BorderBrush = p.AccentText;
        }
        else
        {
            b.SetRest(p.Card);
            b.BorderBrush = p.Line;
        }
        b.SetForeground(p.Text);
        b.BorderThickness = new Thickness(1);
        AutomationProperties.SetItemStatus(b, on ? "On" : "Off");
    }

    /// <summary>A static (not pressable) label chip, for what a question was asked with.</summary>
    public static Border Tag(AppPalette p, string glyph, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(glyph, 12, p.SubText));
        var t = Ui.Text(text, 12.5, p.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(6, 0, 0, 0);
        t.MaxWidth = 220;
        row.Children.Add(t);
        var b = new Border { Child = row, Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 5, 12, 5), Margin = new Thickness(6, 0, 0, 4) };
        AutomationProperties.SetName(b, text);
        return b;
    }

    public static string FocusName(SearchFocus f) => f switch
    {
        SearchFocus.News => "News", SearchFocus.Academic => "Academic", SearchFocus.Reddit => "Reddit", SearchFocus.YouTube => "YouTube",
        SearchFocus.Code => "Code", SearchFocus.Wikipedia => "Wikipedia", _ => "Web",
    };

    public static string FocusGlyph(SearchFocus f) => f switch
    {
        SearchFocus.News => "", SearchFocus.Academic => "", SearchFocus.Reddit => "", SearchFocus.YouTube => "",
        SearchFocus.Code => "", SearchFocus.Wikipedia => "", _ => "",
    };

    /// <summary>One line on what each search focus is for (the focus list).</summary>
    public static string FocusHint(SearchFocus f) => f switch
    {
        SearchFocus.News => "Recent news articles",
        SearchFocus.Academic => "Research papers and scholarly sources",
        SearchFocus.Reddit => "Discussions and opinions on Reddit",
        SearchFocus.YouTube => "Videos on YouTube",
        SearchFocus.Code => "Programming docs, Q&A and code",
        SearchFocus.Wikipedia => "Wikipedia articles only",
        _ => "Everything on the web",
    };

    public static string TimeName(TimeRange t) => t switch
    {
        TimeRange.Day => "Past day", TimeRange.Week => "Past week", TimeRange.Month => "Past month", TimeRange.Year => "Past year", _ => "Any time",
    };

    public static string LengthName(AnswerLength l) => l switch { AnswerLength.Short => "Short", AnswerLength.Detailed => "Detailed", _ => "Normal" };

    /// <summary>A picture file as a small bitmap (null when it can't be read).</summary>
    public static Bitmap? Thumbnail(string path, int width) => File.Exists(path) ? Ui.Decode(path, width) : null;
    public static Bitmap? FromBytes(byte[]? bytes, int width = 0) => bytes is { Length: > 0 } ? Ui.Decode(bytes, width) : null;

    /// <summary>A rounded picture tile.</summary>
    public static Border Picture(IImage? src, double w, double h, AppPalette p)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), ClipToBounds = true };
        SetPicture(b, src, p);
        return b;
    }

    public static void SetPicture(Border b, IImage? src, AppPalette p)
    {
        if (src is null) { b.Child = Ui.Icon("", 18, p.SubText); return; }
        var img = new Image { Source = src, Stretch = Stretch.UniformToFill };
        RenderOptions2.HighQuality(img);
        b.Child = img;
    }

    /// <summary>The visible "⋯" that opens the same menu as a right-click. It shows while the pointer is over <paramref name="host"/>.</summary>
    public static GlassButton MoreButton(AppPalette p, string name, Control? host, Action<Control> open)
    {
        GlassButton? b = null;
        b = SmallAction(p, Glyph.More, name, () => open(b!));
        b.Margin = new Thickness(0);
        if (host is not null)
        {
            b.Opacity = 0;
            host.PointerEntered += (_, _) => b.Opacity = 1; host.PointerExited += (_, _) => { if (!b.IsFocused) b.Opacity = 0; };
            b.GotFocus += (_, _) => b.Opacity = 1; b.LostFocus += (_, _) => { if (!host.IsPointerOver) b.Opacity = 0; };
        }
        return b;
    }
}

/// <summary>A question: a glass bubble on the right, with its pictures, files and how it was asked above it.</summary>
internal sealed class UserBubble : StackPanel
{
    public UserBubble(ChatTurn turn, IChatHost host)
    {
        HorizontalAlignment = HorizontalAlignment.Right;
        Margin = new Thickness(60, 18, 0, 6);
        var p = host.P;
        if (turn.ImagePaths.Count > 0)
        {
            var pics = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var path in turn.ImagePaths)
            {
                var tile = ChatUi.Picture(ChatUi.Thumbnail(path, 192), 96, 96, p);
                tile.Margin = new Thickness(6, 0, 0, 6);
                tile.Cursor = Cursors.Hand;
                tile.ToolTip = Path.GetFileName(path);
                AutomationProperties.SetName(tile, "Attached picture " + Path.GetFileName(path));
                var pth = path;
                tile.OnClick(() => { host.OpenPicture(pth); });
                pics.Children.Add(tile);
            }
            Children.Add(pics);
        }
        if (turn.Attachments.Count > 0)
        {
            var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var a in turn.Attachments)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Ui.Icon(Glyph.Document, 14, p.SubText));
                var t = Ui.Text(a, 13, p.Text);
                t.MaxWidth = 220;
                t.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(t);
                chips.Children.Add(new Border { Child = row, Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 7, 12, 7), Margin = new Thickness(6, 0, 0, 4) });
            }
            Children.Add(chips);
        }
        var tags = AskTags(turn, host);
        if (tags.Children.Count > 0) Children.Add(tags);
        if (turn.Editing) { Children.Add(Editor(turn, host)); return; }
        var text = new SelectableTextBlock
        {
            Text = turn.Text.ToString(), SelectionBrush = RichText.Marked, TextWrapping = TextWrapping.Wrap, FontFamily = Skin.UiFont, FontSize = Skin.Fs(15.5), Foreground = p.Text,
            LineHeight = Skin.Fs(15.5) * 1.45,
        };
        var bubble = new Border
        {
            Child = text, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(16, 11, 16, 11), CornerRadius = new CornerRadius(22, 22, 6, 22),
            Background = p.IsLight && Skin.AccentIsDark ? new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE6)) : Skin.AccentSoft,
        };
        AutomationProperties.SetName(bubble, "You: " + turn.Text);
        void Menu(FrameworkElement anchor)
        {
            var items = new List<MenuItemSpec> { new(Glyph.Copy, "Copy", () => host.Copy(turn.Text.ToString(), "Copied")) };
            items.Add(new MenuItemSpec(Glyph.Edit, "Edit and ask again", () => host.StartEdit(turn), Hint: host.IsLastQuestion(turn) ? null : "What came after it goes"));
            if (!host.IsLastQuestion(turn)) items.Add(new MenuItemSpec("", "Edit as a new branch", () => host.BranchFrom(turn), Hint: "This chat stays as it is"));
            items.Add(new MenuItemSpec("sf:text.badge.plus", "Save as a prompt…", () => host.SaveAsPrompt(turn)));
            items.Add(new MenuItemSpec(Glyph.Delete, "Delete with its answer…", () => host.DeleteExchange(turn)));
            host.ShowMenu(items, anchor);
        }
        // "⋯" left of the bubble (Copy, Edit): the same menu as right-click or press-and-hold on the bubble.
        var line = new DockPanel { HorizontalAlignment = HorizontalAlignment.Right, LastChildFill = true, Background = Brushes.Transparent };
        var more = ChatUi.MoreButton(p, "Question actions", line, Menu);
        more.VerticalAlignment = VerticalAlignment.Bottom;
        more.Margin = new Thickness(0, 0, 4, 0);
        DockPanel.SetDock(more, Dock.Left);
        line.Children.Add(more);
        line.Children.Add(bubble);
        Children.Add(line);
        bubble.OnRightClick(() => Menu(bubble));
        if (turn.MemoryOffer is { } note)
        {
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) }; var q = Ui.Text($"Remember “{note}”?", 13, p.SubText, wrap: true); q.MaxWidth = 420; q.VerticalAlignment = VerticalAlignment.Center; q.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(q);
            foreach (var yes in new[] { true, false }) { var b = ChatUi.Chip(p, yes ? "sf:brain.head.profile" : null, yes ? "Remember" : "No", false, yes ? "Remember this" : "Don't remember this"); b.MinHeight = 36; bool a = yes; b.Click += () => host.AnswerOffer(turn, a); row.Children.Add(b); }
            Children.Add(row);
        }
    }

    static Control Editor(ChatTurn turn, IChatHost host)
    {
        var p = host.P; var s = new StackPanel { Width = 600 }; var box = new GlassTextBox("Your question", turn.Text.ToString(), 15); box.Box.AcceptsReturn = true; box.Box.TextWrapping = TextWrapping.Wrap; box.Box.MaxHeight = 280; box.Box.MinHeight = 60; box.Box.Foreground = p.Text; box.Box.CaretBrush = p.Text; AutomationProperties.SetName(box.Box, "Change the question"); s.Children.Add(box); bool last = host.IsLastQuestion(turn);
        var note = Ui.Text(last ? "Send replaces the question and its answer." : "Send replaces this question and everything after it. “As a new chat” keeps this one as it is.", 12.5, p.SubText, wrap: true); note.Margin = new Thickness(4, 8, 4, 0); s.Children.Add(note);
        var no = new GlassButton(null, "Cancel"); var branch = new GlassButton("sf:arrow.triangle.branch", "As a new chat"); var go = new GlassButton(null, "Send", accent: true); AutomationProperties.SetName(go, "Send the changed question"); foreach (var b in new[] { no, branch }) { b.SetRest(p.Card); b.BorderBrush = p.Line; b.SetForeground(p.Text); }
        no.Click += () => host.EndEdit(turn, null, false); branch.Click += () => host.EndEdit(turn, box.Text, true); go.Click += () => { if (box.Text.Trim().Length > 0) host.EndEdit(turn, box.Text, false); };
        box.Box.OnPreviewKeyDown((_, e) => { if (e.Key == Key.Escape) { e.Handled = true; host.EndEdit(turn, null, false); } else if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Meta && e.Key == Key.Enter) { e.Handled = true; if (box.Text.Trim().Length > 0) host.EndEdit(turn, box.Text, false); } });
        var row = SheetHost.Buttons(no, branch, go); row.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(row); box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; }; s.SizeChanged += (_, _) => { }; return new Border { Child = s, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Right };
    }

    /// <summary>The focus, time, tool, page, files and model it was asked with (only what differs from a plain question).</summary>
    static WrapPanel AskTags(ChatTurn turn, IChatHost host)
    {
        var p = host.P;
        var a = turn.Asked;
        var w = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 4) };
        if (turn.WebSearch && a.Focus != SearchFocus.Web) w.Children.Add(ChatUi.Tag(p, ChatUi.FocusGlyph(a.Focus), ChatUi.FocusName(a.Focus)));
        if (turn.WebSearch && a.Time != TimeRange.Any) w.Children.Add(ChatUi.Tag(p, "", ChatUi.TimeName(a.Time)));
        if (a.ForcedTool is { } tool) w.Children.Add(ChatUi.Tag(p, "", host.ToolName(tool)));
        if (a.Url is { } url) w.Children.Add(ChatUi.Tag(p, "", SourceBadge.Host(url) is { Length: > 0 } h ? h : url));
        if (a.UseLibrary) w.Children.Add(ChatUi.Tag(p, Glyph.Library, "My files"));
        if (a.ModelKey is { } mk) w.Children.Add(ChatUi.Tag(p, "", ModelCatalog.Find(mk)?.Name ?? mk));
        if (a.Length is { } len && len != AnswerLength.Normal && !a.Spoken) w.Children.Add(ChatUi.Tag(p, "", ChatUi.LengthName(len)));
        return w;
    }
}

/// <summary>"Searching Google…" with a sparkle that breathes while it's on screen.</summary>
internal sealed class StepIndicator : StackPanel
{
    readonly TextBlock _text;
    readonly Control _icon;
    bool _on;

    public StepIndicator(AppPalette p)
    {
        Orientation = Orientation.Horizontal;
        Margin = new Thickness(0, 4, 0, 8);
        _icon = ChatUi.Sparkle(18, p.AccentText);
        Children.Add(_icon);
        _text = Ui.Text("", 15, p.SubText, FontWeights.Medium);
        _text.Margin = new Thickness(10, 0, 0, 0);
        Children.Add(_text);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        AttachedToVisualTree += (_, _) => { _on = true; Breathe(true); };
        DetachedFromVisualTree += (_, _) => _on = false;
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible && _on) Breathe(true); };
    }
    /// <summary>One breath leads to the next only while it can be seen.</summary>
    void Breathe(bool down)
    {
        if (!_on || !IsEffectivelyVisible || Anim.Reduced || !Anim.Enabled || TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized }) { _icon.Opacity = 1; return; }
        Anim.To(_icon, OpacityProperty, down ? 0.4 : 1, 800, Anim.EaseInOut, () => Breathe(!down));
    }

    public string Text
    {
        get => _text.Text ?? "";
        set { if (_text.Text != value) { _text.Text = value; Ui.Announce(_text, value); } }
    }
}

/// <summary>
/// An answer, in the order things arrive: sources, tool cards and pictures, the step indicator, the folded-away
/// thinking, the Markdown text, a citation note, follow-up questions, then actions with the model and timing.
/// </summary>
internal sealed class AnswerView : StackPanel
{
    readonly ChatTurn _turn;
    readonly IChatHost _host;
    readonly bool _copy;
    readonly Border _sources = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _tools = new() { Visibility = Visibility.Collapsed };
    readonly Border _images = new() { Visibility = Visibility.Collapsed };
    readonly StepIndicator _step;
    readonly ThinkingSection _thinking;
    readonly MarkdownView _md;
    readonly Border _lostNote = new() { Visibility = Visibility.Collapsed };
    readonly Border _webNote = new() { Visibility = Visibility.Collapsed };
    readonly Border _citeNote = new() { Visibility = Visibility.Collapsed };
    readonly Border _error = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _followUps = new() { Visibility = Visibility.Collapsed };
    readonly WrapPanel _actions = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(-10, 6, 0, 0) };
    int _sourceCount = -1, _toolCount = -1, _imageCount = -1;
    string? _followKey;
    string? _shownError;
    CitationReport? _shownCites;
    bool _actionsBuilt;
    GlassButton? _speak;
    SpokenCaption? _reading;
    Border? _readingBox;

    public AnswerView(ChatTurn turn, IChatHost host)
    {
        _turn = turn;
        _host = host;
        _copy = turn.IsCopy;
        Margin = new Thickness(0, 14, 0, 10);
        _step = new StepIndicator(host.P) { Visibility = Visibility.Collapsed };
        _thinking = new ThinkingSection(turn, host.P);
        _md = new MarkdownView(host.MarkdownStyle(turn));
        Children.Add(_lostNote);
        Children.Add(_sources);
        Children.Add(_tools);
        Children.Add(_images);
        Children.Add(_step);
        Children.Add(_thinking);
        Children.Add(_md);
        Children.Add(_webNote);
        Children.Add(_citeNote);
        Children.Add(_error);
        Children.Add(_followUps);
        Children.Add(_actions);
        AutomationProperties.SetName(this, "Answer");
        Update();
    }

    public ChatTurn Turn => _turn;

    /// <summary>Brings the view up to date with the turn (cheap: only what changed is redrawn).</summary>
    public void Update()
    {
        if (_turn.Sources.Count != _sourceCount)
        {
            bool first = _sourceCount <= 0 && _turn.Sources.Count > 0;
            _sourceCount = _turn.Sources.Count;
            BuildSources();
            _md.Invalidate(); // citations can now become chips
            if (first && _turn.Streaming) Anim.FadeIn(_sources, 220);
        }
        if (_turn.Tools.Count != _toolCount)
        {
            bool grew = _turn.Tools.Count > Math.Max(0, _toolCount);
            _toolCount = _turn.Tools.Count;
            BuildTools();
            if (grew && _turn.Streaming) Anim.FadeIn(_tools, 220);
        }
        if (_turn.Images.Count != _imageCount)
        {
            bool first = _imageCount <= 0 && _turn.Images.Count > 0;
            _imageCount = _turn.Images.Count;
            BuildImages();
            if (first && _turn.Streaming) Anim.FadeIn(_images, 220);
        }
        bool stepOn = _turn.Streaming && _turn.Step is not null;
        _step.Visibility = stepOn ? Visibility.Visible : Visibility.Collapsed;
        if (stepOn) _step.Text = _turn.Step!;
        _thinking.Update();
        _md.SetText(_turn.InstantOnly ? "" : CitationTidy.DropUnknown(_turn.Text.ToString(), _turn.Sources.Count));
        if (_turn.Error != _shownError) { _shownError = _turn.Error; BuildError(); }
        if (!ReferenceEquals(_turn.Citations, _shownCites) || _turn.Streaming && _citeNote.Visibility == Visibility.Visible) { _shownCites = _turn.Citations; BuildCiteNote(); }
        if (!_copy && _turn.Forgotten > 0 != (_lostNote.Child is not null)) BuildLostNote();
        bool offer = !_turn.Streaming && !_copy && _turn.NeedsWeb is not null && _host.IsLastAnswer(_turn);
        if (offer != (_webNote.Visibility == Visibility.Visible)) BuildWebNote(offer);
        bool showFollow = !_turn.Streaming && !_copy && _turn.FollowUps.Count > 0 && _host.IsLastAnswer(_turn);
        var followKey = showFollow ? string.Join("\n", _turn.FollowUps) : "";
        if (followKey != _followKey)
        {
            _followKey = followKey;
            BuildFollowUps(showFollow);
        }
        bool done = !_turn.Streaming;
        if (done && !_actionsBuilt) BuildActions();
        _actions.Visibility = done && (_turn.Text.Length > 0 || _turn.Tools.Count > 0 || _turn.Error is null) ? Visibility.Visible : Visibility.Collapsed;
        RefreshSpeak();
    }

    public void RefreshSpeak()
    {
        var now = _copy ? null : _host.ReadingNow(_turn);
        if (now is not null && _reading is null)
        {
            _reading = new SpokenCaption(_host.P, 14);
            _readingBox = new Border { Child = _reading, BorderBrush = _host.P.AccentText, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(12, 1, 0, 1), Margin = new Thickness(0, 10, 0, 0) };
            Children.Insert(Children.IndexOf(_md) + 1, _readingBox);
        }
        _reading?.Show(now); if (_readingBox is not null) _readingBox.IsVisible = now is not null;
        if (_speak is null) return;
        bool on = _host.IsSpeaking(_turn);
        _speak.GlyphText = on ? "" : "";
        _speak.ToolTip = on ? "Stop reading" : "Read aloud";
        AutomationProperties.SetName(_speak, on ? "Stop reading" : "Read aloud");
    }

    public void RefreshActions()
    {
        _actionsBuilt = false;
        if (!_turn.Streaming) BuildActions();
        Update();
    }

    void BuildSources()
    {
        if (_turn.Sources.Count == 0) { _sources.Visibility = Visibility.Collapsed; _sources.Child = null; return; }
        var p = _host.P;
        var stack = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Ui.Icon(Glyph.Globe, 14, p.SubText));
        var ht = Ui.Text($"Sources · {_turn.Sources.Count}", 13.5, p.SubText, FontWeights.SemiBold);
        ht.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(ht);
        stack.Children.Add(head);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var s in _turn.Sources) row.Children.Add(SourceCard(s));
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        stack.Children.Add(scroll);
        _sources.Child = stack;
        _sources.Margin = new Thickness(0, 0, 0, 12);
        _sources.Visibility = Visibility.Visible;
    }

    FrameworkElement SourceCard(AISource s)
    {
        var p = _host.P;
        var g = new Grid { Width = 210 };
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(SourceBadge.Make(s, 18));
        bool web = AIWindow.IsWebUrl(s.Url);
        var doc = web ? null : PageLink.Parse(s.Url);
        int? page = doc?.Page;
        var siteName = !string.IsNullOrWhiteSpace(s.Site) ? s.Site : web ? SourceBadge.Host(s.Url) : Path.GetFileName(doc?.Path ?? s.Url);
        var site = Ui.Text(siteName, 12.5, p.SubText, FontWeights.SemiBold);
        site.Margin = new Thickness(8, 0, 0, 0);
        site.MaxWidth = page is null ? 150 : 110;
        top.Children.Add(site);
        var num = Ui.Text(page is int pg ? $"p. {pg} · {s.Number}" : s.Number.ToString(), 11.5, p.SubText, FontWeights.SemiBold);
        num.Margin = new Thickness(6, 0, 0, 0);
        top.Children.Add(num);
        g.Children.Add(top);
        var title = Ui.Text(AIText.StripPageMarkers(s.Title), 13.5, p.Text, FontWeights.Medium, wrap: true);
        title.MaxHeight = Skin.Fs(13.5) * 2.7;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 6, 0, 0);
        title.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(title, 1);
        g.Children.Add(title);
        var card = new GlassButton(null) { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 10, 12, 10), Height = 84, HorizontalContentAlignmentLeft = true };
        card.Child = g;
        card.SetRest(p.Card);
        card.BorderBrush = p.Line;
        card.ToolTip = page is int tp ? $"{doc?.Path}, page {tp}" : s.Url;
        AutomationProperties.SetName(card, $"Source {s.Number}: {s.Title}, {siteName}" + (page is int ap ? $", page {ap}" : ""));
        card.Click += () => _host.OpenLink(s.Url);
        void Menu(FrameworkElement anchor) => _host.ShowMenu(new[]
        {
            web
                ? new MenuItemSpec(Glyph.Globe, "Open", () => _host.OpenLink(s.Url), Hint: SourceBadge.Host(s.Url))
                : new MenuItemSpec(Glyph.Document, page is int op ? $"Open at page {op}" : "Open", () => _host.OpenLink(s.Url), Hint: Path.GetFileName(doc?.Path ?? s.Url)),
            new MenuItemSpec(Glyph.Copy, web ? "Copy link" : "Copy file path", () => _host.Copy(web ? s.Url : doc?.Path ?? s.Url, "Copied")),
        }, anchor);
        // Right-click, press-and-hold, or the "⋯" in the card's corner.
        card.OnRightClick(() => Menu(card));
        var more = ChatUi.MoreButton(p, "Source actions", card, Menu);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.VerticalAlignment = VerticalAlignment.Top;
        more.Margin = new Thickness(0, -12, -10, 0);
        Grid.SetRowSpan(more, 2);
        g.Children.Add(more);
        top.Margin = new Thickness(0, 0, 30, 0);
        return card;
    }

    void BuildTools()
    {
        _tools.Children.Clear();
        foreach (var o in _turn.Tools) _tools.Children.Add(new ToolCard(o, _host, _host.MarkdownStyle(_turn), _turn.IsCopy));
        _tools.Visibility = _turn.Tools.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tools.Margin = new Thickness(0, 0, 0, _turn.Tools.Count > 0 ? 10 : 0);
    }

    void BuildImages()
    {
        if (_turn.Images.Count == 0) { _images.Visibility = Visibility.Collapsed; _images.Child = null; return; }
        _images.Child = new ImageStrip(_turn.Images, _host);
        _images.Margin = new Thickness(0, 0, 0, 12);
        _images.Visibility = Visibility.Visible;
    }

    void BuildError()
    {
        if (_turn.Error is null) { _error.Visibility = Visibility.Collapsed; _error.Child = null; return; }
        var p = _host.P;
        var row = new DockPanel();
        if (!_copy)
        {
            var retry = new GlassButton(Glyph.Refresh, "Try again") { MinHeight = 32 };
            retry.SetForeground(p.Text);
            retry.Click += () => _host.Regenerate(_turn);
            DockPanel.SetDock(retry, Dock.Right);
            row.Children.Add(retry);
        }
        var msg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        msg.Children.Add(Ui.Icon("", 16, Skin.Danger));
        var t = Ui.Text(_turn.Error, 14.5, p.Text, wrap: true);
        t.Margin = new Thickness(10, 0, 12, 0);
        t.MaxWidth = 560;
        msg.Children.Add(t);
        row.Children.Add(msg);
        _error.Child = row;
        _error.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0x5A, 0x5F));
        _error.CornerRadius = new CornerRadius(16);
        _error.Padding = new Thickness(14, 8, 8, 8);
        _error.Margin = new Thickness(0, _turn.Text.Length > 0 ? 12 : 0, 0, 0);
        _error.Visibility = Visibility.Visible;
        AutomationProperties.SetName(_error, _turn.Error);
    }

    /// <summary>"2 sentences have no source": a quiet note, with the sentences and why it matters in its tooltip (a click shows it too).</summary>
    void BuildCiteNote()
    {
        var c = _turn.Citations;
        if (c is null || c.Ok || _turn.Streaming) { _citeNote.Visibility = Visibility.Collapsed; _citeNote.Child = null; return; }
        var p = _host.P;
        var parts = new List<string>();
        if (c.UncitedSentences.Count > 0) parts.Add(c.UncitedSentences.Count == 1 ? "1 sentence has no source" : $"{c.UncitedSentences.Count} sentences have no source");
        if (c.UnknownNumbers.Count > 0) parts.Add(c.UnknownNumbers.Count == 1 ? $"citation [{c.UnknownNumbers[0]}] isn't one of the sources" : $"citations {string.Join(", ", c.UnknownNumbers.Select(n => $"[{n}]"))} aren't sources");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Glyph.Info, 13, p.SubText));
        var t = Ui.Text(string.Join(" · ", parts), 12.5, p.SubText, wrap: true);
        t.Margin = new Thickness(8, 0, 0, 0);
        t.MaxWidth = 620;
        row.Children.Add(t);
        var tip = new StringBuilder("Arctolite AI checks that each statement cites one of the sources. Sentences without a citation may come from the model's own memory, which can be wrong, so check them before relying on them.");
        foreach (var s in c.UncitedSentences.Take(4)) tip.Append("\n\n• ").Append(s.Length > 160 ? s[..157] + "…" : s);
        if (c.UncitedSentences.Count > 4) tip.Append($"\n\n…and {c.UncitedSentences.Count - 4} more.");
        if (c.UnknownNumbers.Count > 0) tip.Append("\n\nCitation numbers that don't match any source are hidden from the answer.");
        _citeNote.Child = row;
        _citeNote.ToolTip = new TextBlock { Text = tip.ToString(), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
        ToolTip.SetShowDelay(_citeNote, 200);
        _citeNote.Background = Brushes.Transparent;
        _citeNote.Padding = new Thickness(0, 6, 0, 6);
        _citeNote.MinHeight = 32;
        _citeNote.Margin = new Thickness(0, 6, 0, 0);
        
        AutomationProperties.SetName(_citeNote, string.Join(". ", parts));
        AutomationProperties.SetHelpText(_citeNote, tip.ToString());
        _citeNote.Visibility = Visibility.Visible;
    }

    /// <summary>The chat is longer than what the model can look at: said where it starts to matter.</summary>
    void BuildLostNote()
    {
        int n = _turn.Forgotten; if (n <= 0) { _lostNote.Child = null; _lostNote.Visibility = Visibility.Collapsed; return; } var p = _host.P; var row = new DockPanel(); var b = new GlassButton(null, "Memory settings") { MinHeight = 36, Padding = new Thickness(12, 0), Margin = new Thickness(10, 0, 0, 0) }; b.SetForeground(p.Text); b.Click += () => _host.OpenContextSettings(); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
        var t = Ui.Text($"This chat has grown too long for the model. From here on it no longer knows {(n == 1 ? "the first question and its answer" : $"the first {n} questions and their answers")}. They stay here for you.", 13, p.SubText, wrap: true); t.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(t);
        _lostNote.Child = row; _lostNote.Background = p.Card; _lostNote.CornerRadius = new CornerRadius(12); _lostNote.Padding = new Thickness(14, 7, 7, 7); _lostNote.Margin = new Thickness(0, 0, 0, 12); _lostNote.Visibility = Visibility.Visible;
    }

    /// <summary>"Weather needs the internet": the web was off, so it wasn't used. One click asks again with it.</summary>
    void BuildWebNote(bool show)
    {
        _webNote.Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (!show) { _webNote.Child = null; return; }
        var p = _host.P; var row = new DockPanel();
        var b = new GlassButton(Glyph.Globe, "Ask with the web", glyphSize: 13) { MinHeight = 30, Height = 30, Padding = new Thickness(12, 0, 14, 0), Margin = new Thickness(10, 0, 0, 0) }; b.SetForeground(p.Text); b.Click += () => _host.AskOnline(_turn);
        DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
        row.Children.Add(Ui.Text($"{_turn.NeedsWeb} needs the internet, and web search is off.", 13, p.SubText, wrap: true));
        _webNote.Child = row; _webNote.Background = p.Card; _webNote.CornerRadius = new CornerRadius(12); _webNote.Padding = new Thickness(14, 7, 7, 7); _webNote.Margin = new Thickness(0, 10, 0, 0);
    }

    void BuildFollowUps(bool show)
    {
        _followUps.Children.Clear();
        if (!show) { _followUps.Visibility = Visibility.Collapsed; return; }
        var p = _host.P;
        var head = Ui.Text("Related", 13.5, p.SubText, FontWeights.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 6);
        _followUps.Children.Add(head);
        foreach (var q in _turn.FollowUps.Take(3))
        {
            var b = new GlassButton("", q, glyphSize: 13) { MinHeight = 36, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 16, 6) };
            b.SetRest(p.Card);
            b.BorderBrush = p.Line;
            b.SetForeground(p.Text);
            AutomationProperties.SetName(b, "Ask: " + q);
            var question = q;
            b.Click += () => _host.Ask(question);
            _followUps.Children.Add(b);
        }
        _followUps.Margin = new Thickness(0, 14, 0, 0);
        _followUps.Visibility = Visibility.Visible;
        Anim.FadeIn(_followUps, 240);
    }

    void BuildActions()
    {
        _actionsBuilt = true;
        _actions.Children.Clear();
        _speak = null;
        var p = _host.P;
        string CopyText()
        {
            if (_turn.InstantOnly && _turn.Tools.FirstOrDefault(t => t.Instant) is { } i) return Md.Plain(i.Markdown ?? i.Text);
            return Md.Plain(CitationTidy.DropUnknown(_turn.Text.ToString(), _turn.Sources.Count), keepCitations: true);
        }
        _actions.Children.Add(ChatUi.SmallAction(p, Glyph.Copy, "Copy", () => _host.Copy(CopyText(), "Copied")));
        if (_turn.Text.Length > 1200 && !_turn.InstantOnly && !_turn.IsCopy) _actions.Children.Add(ChatUi.SmallAction(p, "sf:doc.richtext", "Open as a page", () => _host.OpenPage(_turn)));
        if (_turn.InstantOnly)
        {
            // An instant answer is just its card: Copy and the timing.
            AddMeta(p);
            return;
        }
        if (AIWindow.Speech) _speak = ChatUi.SmallAction(p, "", "Read aloud", () => _host.Speak(_turn));
        if (_speak is not null) _actions.Children.Add(_speak);
        if (!_copy && _host.IsLastAnswer(_turn))
        {
            _actions.Children.Add(ChatUi.SmallAction(p, Glyph.Refresh, "Regenerate", () => _host.Regenerate(_turn)));
            if (_turn.CanContinue)
            {
                var cont = new GlassButton("", "Continue", glyphSize: 13) { MinHeight = 30, Height = 30, Margin = new Thickness(2, 2, 6, 2), Padding = new Thickness(12, 0, 14, 0), CornerRadius = new CornerRadius(20) };
                cont.SetRest(Skin.AccentSoft);
                cont.BorderBrush = p.AccentText;
                cont.SetForeground(p.Text);
                cont.ToolTip = _turn.Stopped ? "Carry on where it was stopped" : "It ran out of room: carry on";
                AutomationProperties.SetName(cont, "Continue the answer");
                cont.Click += () => _host.Continue(_turn);
                _actions.Children.Add(cont);
            }
        }
        if (!_copy && _turn.Versions is { Count: > 1 } v && !(_turn.Comparing && _turn.Host is not null))
        {
            var prev = ChatUi.SmallAction(p, Glyph.ChevronLeft, "Previous version", () => _host.SwitchVersion(_turn, -1));
            prev.Opacity = v.CanPrev ? 1 : 0.35;
            prev.IsEnabled = v.CanPrev;
            var label = Ui.Text(v.Label, 13, p.SubText, FontWeights.SemiBold);
            label.Margin = new Thickness(2, 0, 2, 0);
            AutomationProperties.SetName(label, $"Version {v.Index + 1} of {v.Count}");
            var next = ChatUi.SmallAction(p, Glyph.ChevronRight, "Next version", () => _host.SwitchVersion(_turn, 1));
            next.Opacity = v.CanNext ? 1 : 0.35;
            next.IsEnabled = v.CanNext;
            _actions.Children.Add(prev);
            _actions.Children.Add(label);
            _actions.Children.Add(next);
        }
        if (!_copy)
        {
            GlassButton? more = null;
            more = ChatUi.SmallAction(p, Glyph.More, "More actions", () => _host.ShowAnswerMenu(_turn, more!));
            _actions.Children.Add(more);
        }
        AddMeta(p);
        RefreshSpeak();
    }

    void AddMeta(AppPalette p)
    {
        var parts = new List<string>();
        if (_turn.ModelName is { Length: > 0 } model) parts.Add(model);
        if (_turn.FromMemory) parts.Add("from memory");
        if (_turn.Meta is { Length: > 0 } meta) parts.Add(meta);
        if (parts.Count == 0) return;
        var m = Ui.Text(string.Join(" · ", parts), 12.5, p.SubText);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.Height = 44;
        m.Padding = new Thickness(0, 13, 0, 0);
        _actions.Children.Add(m);
    }
}
