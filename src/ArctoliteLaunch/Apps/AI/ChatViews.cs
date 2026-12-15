using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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
    /// <summary>Files a reopened answer was about (from its document sources), read again on regenerate.</summary>
    public List<string> DocumentPaths = new();
    public int SearchSteps;
    public FrameworkElement? View;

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
    /// <summary>
    /// The sentence of this answer being read aloud (and the word, when the voice reports it), or null. Its
    /// Sentence.Start/Length point into the answer's raw Markdown, for highlighting in place.
    /// </summary>
    SpeechProgress? ReadingNow(ChatTurn turn);
    void Regenerate(ChatTurn turn);
    bool IsLastAnswer(ChatTurn turn);
    void EditQuestion(ChatTurn turn);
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
    /// <summary>A suite action: describe, confirm, do, then a toast with "Show".</summary>
    void RunAction(ToolAction action);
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
    /// <summary>The app's sparkle as a small vector icon.</summary>
    public static FrameworkElement Sparkle(double size, Brush fill)
    {
        var c = new Canvas { Width = 256, Height = 256 };
        c.Children.Add(new System.Windows.Shapes.Path { Data = Apps.AppSymbols.AI, Fill = fill });
        return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
    }

    /// <summary>
    /// A sideways-scrolling area inside the vertical chat: the mouse wheel scrolls the chat (Shift+wheel and touchpad
    /// sideways swipes scroll the area), touch pans it sideways and an up/down drag on it scrolls the chat.
    /// </summary>
    public static void ForwardWheel(ScrollViewer inner) => HorizontalScroll.Enable(inner);

    public static GlassButton SmallAction(AppPalette p, string glyph, string name, Action act)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(0, 0, 2, 0) };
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
        var b = new GlassButton(glyph, text, glyphSize: 13) { MinHeight = 40, Height = 40, MinWidth = 44, Padding = new Thickness(12, 0, 14, 0), Margin = new Thickness(0, 2, 6, 2), CornerRadius = new CornerRadius(20) };
        SetChip(b, p, on);
        AutomationProperties.SetName(b, name ?? text);
        return b;
    }

    public static void SetChip(GlassButton b, AppPalette p, bool on)
    {
        if (on)
        {
            b.SetRest(Theme.AccentSoft);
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

    /// <summary>A picture file as a small frozen bitmap (null when it can't be read).</summary>
    public static BitmapSource? Thumbnail(string path, int decodeWidth)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = decodeWidth;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    public static BitmapSource? FromBytes(byte[]? bytes, int decodeWidth = 0)
    {
        if (bytes is not { Length: > 0 }) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(bytes);
            if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    /// <summary>A rounded picture tile.</summary>
    public static Border Picture(ImageSource? src, double w, double h, AppPalette p)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), ClipToBounds = true };
        SetPicture(b, src, p);
        return b;
    }

    public static void SetPicture(Border b, ImageSource? src, AppPalette p)
    {
        if (src is null) { b.Child = Ui.Icon("", 18, p.SubText); return; }
        var img = new Image { Source = src, Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        double w = double.IsNaN(b.Width) ? 100 : b.Width, h = double.IsNaN(b.Height) ? 100 : b.Height;
        img.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, w - 2), Math.Max(1, h - 2)), 11, 11);
        b.Child = img;
    }

    /// <summary>Press-and-hold (finger or pen) and right-click open a menu; moving the finger (scrolling) cancels it.</summary>
    public static void HoldMenu(FrameworkElement el, Action open) => TouchHold.Attach(el, open);

    /// <summary>
    /// The visible "⋯" (44 × 44) that opens the same menu as right-click / press-and-hold. With a mouse it shows while
    /// the pointer is over <paramref name="host"/>; after touch or pen it's always there.
    /// </summary>
    public static GlassButton MoreButton(AppPalette p, string name, FrameworkElement? host, Action<FrameworkElement> open)
    {
        GlassButton? b = null;
        b = SmallAction(p, Glyph.More, name, () => open(b!));
        b.Margin = new Thickness(0);
        if (host is not null) InputMode.RevealOnHover(host, b);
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
                tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.OpenPicture(pth); };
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
        var text = new TextBlock
        {
            Text = turn.Text.ToString(), TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(15.5), Foreground = p.Text,
            LineHeight = Theme.Fs(15.5) * 1.45, LineStackingStrategy = LineStackingStrategy.MaxHeight,
        };
        var bubble = new Border
        {
            Child = text, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(16, 11, 16, 11), CornerRadius = new CornerRadius(22, 22, 6, 22),
            Background = Theme.AccentSoft, // live: moves with the accent animation
            BorderBrush = Theme.AccentSoft, BorderThickness = new Thickness(1),
        };
        AutomationProperties.SetName(bubble, "You: " + turn.Text);
        void Menu(FrameworkElement anchor)
        {
            var items = new List<MenuItemSpec> { new(Glyph.Copy, "Copy", () => host.Copy(turn.Text.ToString(), "Copied")) };
            if (host.IsLastQuestion(turn)) items.Add(new MenuItemSpec(Glyph.Edit, "Edit and ask again", () => host.EditQuestion(turn)));
            else items.Add(new MenuItemSpec("", "Edit as a new branch", () => host.BranchFrom(turn), Hint: "This chat stays as it is"));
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
        ChatUi.HoldMenu(bubble, () => Menu(bubble));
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
        if (a.Length is { } len && len != AnswerLength.Normal) w.Children.Add(ChatUi.Tag(p, "", ChatUi.LengthName(len)));
        return w;
    }
}

/// <summary>"Searching Google…" with a soft shimmer running across the words.</summary>
internal sealed class StepIndicator : StackPanel
{
    readonly TextBlock _text;
    readonly LinearGradientBrush _shine;
    readonly TranslateTransform _move = new(-1, 0);
    readonly FrameworkElement _icon;

    public StepIndicator(AppPalette p)
    {
        Orientation = Orientation.Horizontal;
        Margin = new Thickness(0, 4, 0, 8);
        _icon = ChatUi.Sparkle(18, p.AccentText);
        Children.Add(_icon);
        var sub = p.SubText.Color;
        var hi = p.Text.Color;
        _shine = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), RelativeTransform = _move,
            GradientStops = { new GradientStop(sub, 0), new GradientStop(sub, 0.35), new GradientStop(hi, 0.5), new GradientStop(sub, 0.65), new GradientStop(sub, 1) },
        };
        _text = Ui.Text("", 15, _shine, FontWeights.Medium);
        _text.Margin = new Thickness(10, 0, 0, 0);
        Children.Add(_text);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        // 3.17: the shimmer runs only while it can be seen (and never after it unloads).
        Seen.PresenceWatch.Attach(this, seen => { if (seen) Start(); else StopAnim(); });
    }

    public string Text
    {
        get => _text.Text;
        set { if (_text.Text != value) { _text.Text = value; Ui.Announce(_text, value); } }
    }

    void Start()
    {
        if (Anim.Reduced || !Anim.Enabled) return;
        var a = new DoubleAnimation(-1, 1, new Duration(TimeSpan.FromSeconds(1.6))) { RepeatBehavior = RepeatBehavior.Forever };
        _move.BeginAnimation(TranslateTransform.XProperty, a);
        var pulse = new DoubleAnimation(1, 0.45, new Duration(TimeSpan.FromSeconds(0.8))) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut };
        _icon.BeginAnimation(OpacityProperty, pulse);
    }

    void StopAnim()
    {
        _move.BeginAnimation(TranslateTransform.XProperty, null);
        _icon.BeginAnimation(OpacityProperty, null);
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

    public AnswerView(ChatTurn turn, IChatHost host)
    {
        _turn = turn;
        _host = host;
        _copy = turn.IsCopy;
        Margin = new Thickness(0, 14, 0, 10);
        _step = new StepIndicator(host.P) { Visibility = Visibility.Collapsed };
        _thinking = new ThinkingSection(turn, host.P);
        _md = new MarkdownView(host.MarkdownStyle(turn));
        Children.Add(_sources);
        Children.Add(_tools);
        Children.Add(_images);
        Children.Add(_step);
        Children.Add(_thinking);
        Children.Add(_md);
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
        // The sentence being read aloud, with its word picked out (also while the answer is still being written).
        var now = _host.ReadingNow(_turn);
        if (now is not null && _reading is null)
        {
            _reading = new SpokenCaption(_host.P, 14) { Margin = new Thickness(0, 8, 0, 0) };
            Children.Insert(Children.IndexOf(_md) + 1, _reading);
        }
        _reading?.Show(now);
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
        var scroll = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        ChatUi.ForwardWheel(scroll);
        stack.Children.Add(scroll);
        _sources.Child = stack;
        _sources.Margin = new Thickness(0, 0, 0, 12);
        _sources.Visibility = Visibility.Visible;
    }

    FrameworkElement SourceCard(AISource s)
    {
        var p = _host.P;
        var g = new Grid { Width = 210 };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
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
        title.MaxHeight = Theme.Fs(13.5) * 2.7;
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
        ChatUi.HoldMenu(card, () => Menu(card));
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
            var retry = new GlassButton(Glyph.Refresh, "Try again") { MinHeight = 44 };
            retry.SetForeground(p.Text);
            retry.Click += () => _host.Regenerate(_turn);
            DockPanel.SetDock(retry, Dock.Right);
            row.Children.Add(retry);
        }
        var msg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        msg.Children.Add(Ui.Icon("", 16, Theme.Danger));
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

    /// <summary>"2 sentences have no source": a quiet note, with the sentences and why it matters in its tooltip (a tap shows it too).</summary>
    void BuildCiteNote()
    {
        var c = _turn.Citations;
        _citeNote.MouseLeftButtonUp -= OnCiteTap;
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
        _citeNote.ToolTip = new ToolTip { Content = new TextBlock { Text = tip.ToString(), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };
        ToolTipService.SetShowDuration(_citeNote, 30000);
        ToolTipService.SetInitialShowDelay(_citeNote, 200);
        _citeNote.Background = Brushes.Transparent;
        _citeNote.Padding = new Thickness(0, 6, 0, 6);
        _citeNote.MinHeight = 32;
        _citeNote.Margin = new Thickness(0, 6, 0, 0);
        _citeNote.Cursor = Cursors.Help;
        AutomationProperties.SetName(_citeNote, string.Join(". ", parts));
        AutomationProperties.SetHelpText(_citeNote, tip.ToString());
        _citeNote.MouseLeftButtonUp += OnCiteTap;
        _citeNote.Visibility = Visibility.Visible;
    }

    void OnCiteTap(object sender, MouseButtonEventArgs e)
    {
        if (_citeNote.ToolTip is ToolTip tt) { tt.PlacementTarget = _citeNote; tt.IsOpen = !tt.IsOpen; }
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
            var b = new GlassButton("", q, glyphSize: 13) { MinHeight = 44, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 16, 6) };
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
        if (_turn.InstantOnly)
        {
            // An instant answer is just its card: Copy and the timing.
            AddMeta(p);
            return;
        }
        _speak = ChatUi.SmallAction(p, "", "Read aloud", () => _host.Speak(_turn));
        _actions.Children.Add(_speak);
        if (!_copy && _host.IsLastAnswer(_turn))
        {
            _actions.Children.Add(ChatUi.SmallAction(p, Glyph.Refresh, "Regenerate", () => _host.Regenerate(_turn)));
            if (_turn.CanContinue)
            {
                var cont = new GlassButton("", "Continue", glyphSize: 13) { MinHeight = 40, Height = 40, Margin = new Thickness(2, 2, 6, 2), Padding = new Thickness(12, 0, 14, 0), CornerRadius = new CornerRadius(20) };
                cont.SetRest(Theme.AccentSoft);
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
        if (_turn.Meta is { Length: > 0 } meta) parts.Add(meta);
        if (parts.Count == 0) return;
        var m = Ui.Text(string.Join(" · ", parts), 12.5, p.SubText);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.Height = 44;
        m.Padding = new Thickness(0, 13, 0, 0);
        _actions.Children.Add(m);
    }
}
