using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Messages;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Messages;

/// <summary>A message on its way through Phone Link (shown at the bottom until it turns up in Phone Link's store).</summary>
public sealed class PendingSend
{
    public enum Stage { Sending, Confirming, Unconfirmed, Failed }
    public string Text { get; init; } = "";
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public Stage State { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// One conversation, like Apple Messages: a header with the person, iMessage-blue / SMS-green bubbles (mine, or the accent colour) on the right and accent-coloured (or grey)
/// ones on the left with tails at the end of each run, centred time headings, pictures inline, and the compose
/// bar with emoji and a round send button. Tap a bubble for its exact time; press and hold for Copy and more.
/// </summary>
public sealed class ChatView : Grid
{
    const int Page = 300;
    const string TextTag = "text";
    readonly MessagesWindow _w;
    AppPalette P => _w.P;
    static MessagesSettings S => MessagesApp.Settings;

    public string DeviceId { get; }
    public PhoneConversation Conversation { get; private set; }
    public long ThreadId => Conversation.ThreadId;
    public readonly List<PendingSend> Pending = new();

    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
    readonly StackPanel _items = new() { Margin = new Thickness(16, 8, 20, 12) };
    readonly StackPanel _pendingHost = new() { Margin = new Thickness(16, 0, 20, 8) };
    readonly TextBox _box;
    readonly TextBlock _placeholder;
    readonly GlassButton _send;
    readonly Border _emojiPanel = new() { Visibility = Visibility.Collapsed };
    readonly List<FrameworkElement> _sized = new();
    int _shown = Page;
    double _maxBubble = 420;
    MessageService _threadService;
    PhoneLinkData? _data;

    public ChatView(MessagesWindow w, PhoneConversation c, string deviceId, bool narrow, Action back)
    {
        _w = w;
        Conversation = c;
        DeviceId = deviceId;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Children.Add(Header(narrow, back));

        var content = new StackPanel();
        content.Children.Add(_items);
        content.Children.Add(_pendingHost);
        _scroll.Content = content;
        Grid.SetRow(_scroll, 1);
        Children.Add(_scroll);
        _scroll.SizeChanged += (_, _) =>
        {
            _maxBubble = Math.Max(200, Math.Min(560, (_scroll.ActualWidth - 60) * 0.75));
            foreach (var e in _sized) e.MaxWidth = _maxBubble;
        };

        Grid.SetRow(_emojiPanel, 2);
        Children.Add(_emojiPanel);

        // ───────── compose bar ─────────
        var bar = new Grid { Margin = new Thickness(10, 6, 14, 12) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        var emoji = w.IconButton("", "Emoji", ToggleEmoji, 48);
        emoji.Focusable = false;
        emoji.VerticalAlignment = VerticalAlignment.Bottom;
        emoji.Margin = new Thickness(0, 0, 6, 2);
        emoji.SetForeground(P.SubText);
        bar.Children.Add(emoji);

        var field = new Grid();
        field.ColumnDefinitions.Add(new ColumnDefinition());
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fieldBg = new Border { CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), BorderBrush = P.Line, Background = MessagesUi.Field(P), MinHeight = 52 };
        Grid.SetColumnSpan(fieldBg, 2);
        field.Children.Add(fieldBg);
        _box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = P.Text, CaretBrush = P.Text, SelectionBrush = MessagesUi.Blue(P),
            FontFamily = Theme.UiFont, FontSize = Theme.Fs(17), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, AcceptsTab = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 190, MinHeight = 50, Padding = new Thickness(16, 13, 6, 12),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        SpellCheck.SetIsEnabled(_box, true);
        // The touch keyboard's text suggestions and emoji key, as in a chat app.
        _box.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Default) } };
        AutomationProperties.SetName(_box, "Text Message");
        _placeholder = Ui.Text("Text Message", 17, P.SubText);
        _placeholder.Margin = new Thickness(19, 0, 0, 0);
        _placeholder.VerticalAlignment = VerticalAlignment.Center;
        _placeholder.IsHitTestVisible = false;
        field.Children.Add(_placeholder);
        field.Children.Add(_box);
        _send = new GlassButton("", null, circle: true, glyphSize: 20) { Width = 44, Height = 44, MinWidth = 44, Margin = new Thickness(4, 4, 4, 4), VerticalAlignment = VerticalAlignment.Bottom, BorderThickness = new Thickness(0) };
        _send.Focusable = false;
        AutomationProperties.SetName(_send, "Send");
        _send.ToolTip = "Send";
        _send.Click += () => _ = Send();
        Grid.SetColumn(_send, 1);
        field.Children.Add(_send);
        Grid.SetColumn(field, 1);
        bar.Children.Add(field);
        Grid.SetRow(bar, 3);
        Children.Add(bar);

        _box.TextChanged += (_, _) => UpdateSend();
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.Control || S.EnterSends && mods == ModifierKeys.None)
            {
                e.Handled = true;
                _ = Send();
            }
        };
        UpdateSend();
    }

    // ───────── header ─────────

    FrameworkElement Header(bool narrow, Action back)
    {
        var c = Conversation;
        var g = new Grid { Margin = new Thickness(8, 0, 12, 6), MinHeight = 64 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (narrow)
        {
            var b = _w.IconButton(Glyph.Back, "Back to conversations", back, 48);
            b.SetForeground(MessagesUi.Blue(P));
            g.Children.Add(b);
        }
        var who = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(narrow ? 4 : 10, 0, 0, 0) };
        var avatar = _w.AvatarFor(c, 40);
        avatar.Margin = new Thickness(0, 0, 12, 0);
        who.Children.Add(avatar);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(c.Title, 18, P.Text, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(title);
        var sub = c.IsGroup ? $"{c.Addresses.Count} people" : c.Addresses.Count == 1 && PhoneNumbers.Display(c.Addresses[0]) != c.Title ? PhoneNumbers.Display(c.Addresses[0]) : c.ThreadId == 0 ? "New message" : "Text Message";
        names.Children.Add(Ui.Text(sub, 13, P.SubText));
        who.Children.Add(names);
        Grid.SetColumn(who, 1);
        g.Children.Add(who);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        GlassButton more = null!;
        more = _w.IconButton(Glyph.More, "Conversation options", () => _w.ChatMenu(this, more), 46);
        actions.Children.Add(more);
        Grid.SetColumn(actions, 2);
        g.Children.Add(actions);
        var line = new Border { BorderBrush = P.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = g };
        return line;
    }

    // ───────── messages ─────────

    /// <summary>Shows the conversation as it is in <paramref name="data"/> (keeps the place unless it was at the bottom).</summary>
    public void Update(PhoneLinkData? data, PhoneConversation? fresh)
    {
        if (fresh is not null) Conversation = fresh;
        _data = data;
        bool atBottom = _scroll.ScrollableHeight - _scroll.VerticalOffset < 40 || _items.Children.Count == 0;
        double fromBottom = _scroll.ScrollableHeight - _scroll.VerticalOffset;
        _items.Children.Clear();
        _sized.Clear();
        var all = data is null || ThreadId == 0 ? Array.Empty<PhoneMessage>() : data.Thread(ThreadId);
        _threadService = BubbleStyle.ThreadService(all);
        // Pending messages that have reached the store are just messages now.
        if (data is not null)
        {
            var target = _w.TargetFor(Conversation);
            Pending.RemoveAll(p => p.State != PendingSend.Stage.Failed && p.State != PendingSend.Stage.Sending
                && PhoneLinkSendLogic.FindSent(data.Messages, p.Text, p.StartedUtc, target) is not null);
        }
        var list = all.Count > _shown ? all.Skip(all.Count - _shown).ToList() : all.ToList();
        if (all.Count > list.Count)
        {
            var more = new GlassButton(null, "Show earlier messages") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10) };
            more.Click += () => { _shown += Page; Update(_data, null); _scroll.ScrollToTop(); };
            _items.Children.Add(more);
        }
        if (all.Count == 0 && Pending.Count == 0)
        {
            var hint = Ui.Text(ThreadId == 0 ? "Write the first message below." : "No messages on this PC yet.", 15, P.SubText);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 40, 0, 0);
            _items.Children.Add(hint);
        }
        var now = DateTime.Now;
        foreach (var item in ChatLayout.Build(list, Conversation.IsGroup))
        {
            if (item is TimeHeading h)
            {
                var t = new TextBlock { FontFamily = Theme.UiFont, FontSize = Theme.Fs(12), Foreground = P.SubText, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 8) };
                var text = MessageTimes.Heading(h.Time.ToLocalTime(), now, TimeKit.Use24h);
                // iOS: the day in bold, the time plain ("Today 9:41 AM", "Sat, Nov 28 at 9:41 AM").
                int split = text.Contains(" at ") ? text.IndexOf(" at ", StringComparison.Ordinal) : text.IndexOf(' ');
                var day = split > 0 ? text[..split] : text;
                t.Inlines.Add(new Run(day) { FontWeight = FontWeights.SemiBold });
                t.Inlines.Add(new Run(text[day.Length..]));
                _items.Children.Add(t);
            }
            else if (item is Bubble b) _items.Children.Add(BubbleView(b));
        }
        RenderPending();
        _scroll.UpdateLayout();
        if (atBottom) _scroll.ScrollToEnd();
        else _scroll.ScrollToVerticalOffset(Math.Max(0, _scroll.ScrollableHeight - fromBottom));
    }

    FrameworkElement BubbleView(Bubble b)
    {
        var m = b.Message;
        bool right = m.FromMe;
        var col = new StackPanel { HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        double top = b.GapAbove ? 10 : b.Position is BubblePosition.Middle or BubblePosition.Last ? 2 : 4;
        col.Margin = new Thickness(right ? 60 : 0, top, right ? 0 : 60, 0);
        if (b.ShowSender)
        {
            var who = Ui.Text(_data?.Contacts.NameFor(m.Address) ?? PhoneNumbers.Display(m.Address), 12, P.SubText);
            who.Margin = new Thickness(Conversation.IsGroup ? 50 : 14, 2, 0, 2);
            col.Children.Add(who);
        }

        var stack = new StackPanel { HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        foreach (var a in m.Attachments) stack.Children.Add(a.IsImage ? ImageView(m, a, right) : FileView(m, a, right));
        if (!string.IsNullOrWhiteSpace(m.Subject)) stack.Children.Add(TextBubble(m, "​" + m.Subject, right, false, bold: true));
        var timeLine = Ui.Text((m.FromMe ? DirectionWord(m.Direction) + " · " : "") + MessageTimes.Exact(m.Time.ToLocalTime(), TimeKit.Use24h), 11, P.SubText);
        timeLine.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        timeLine.Margin = new Thickness(right ? 0 : 14, 2, right ? 4 : 0, 2);
        timeLine.Visibility = Visibility.Collapsed;
        void ToggleTime() => timeLine.Visibility = timeLine.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (m.Body.Trim().Length > 0)
        {
            FrameworkElement text = ChatLayout.IsBigEmoji(m.Body) ? BigEmoji(m.Body, right) : TextBubble(m, m.Body, right, b.Tail, b.Position);
            stack.Children.Add(text);
            if (S.LinkPreviews && ChatLayout.FirstLink(m.Body) is { } link) stack.Children.Add(PreviewCard(link, right));
        }
        else if (m.Attachments.Count == 0 && string.IsNullOrWhiteSpace(m.Subject))
            stack.Children.Add(TextBubble(m, "(empty message)", right, b.Tail, b.Position, italic: true));
        foreach (var el in stack.Children.OfType<FrameworkElement>())
        {
            // A tap on a text bubble shows its time (pictures and files open instead); press and hold for the menu.
            if (el.Tag as string == TextTag)
                el.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not Hyperlink && !(e.OriginalSource is FrameworkElement { Parent: Hyperlink })) ToggleTime(); };
            TouchHold.Attach(el, () => _w.BubbleMenu(this, m, el, ToggleTime));
        }

        FrameworkElement row = stack;
        if (Conversation.IsGroup && !right)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (b.Tail)
            {
                var c = _data?.Contacts.Find(m.Address);
                var av = MessagesUi.Avatar(c?.Name ?? m.Address, c?.Photo, 28, "c" + PhoneNumbers.Key(m.Address));
                av.VerticalAlignment = VerticalAlignment.Bottom;
                g.Children.Add(av);
            }
            Grid.SetColumn(stack, 1);
            g.Children.Add(stack);
            row = g;
        }
        if (m.Direction == MessageDirection.Failed)
        {
            var g = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            g.Children.Add(row);
            var bang = FailedMark(() => _w.FailedMenu(this, m.Body));
            g.Children.Add(bang);
            row = g;
        }
        col.Children.Add(row);
        if (b.Status is { } status)
        {
            var s = Ui.Text(status, 11, m.Direction == MessageDirection.Failed ? MessagesUi.Red : P.SubText, FontWeights.SemiBold);
            s.HorizontalAlignment = HorizontalAlignment.Right;
            s.Margin = new Thickness(0, 3, 4, 2);
            col.Children.Add(s);
        }
        col.Children.Add(timeLine);
        return col;
    }

    static string DirectionWord(MessageDirection d) => d switch
    {
        MessageDirection.Failed => "Not Delivered",
        MessageDirection.Sending => "Sending",
        _ => "Sent",
    };

    /// <summary>What sent bubbles are filled with here: the message's service, else the conversation's, else the phone's kind, or the accent (setting).</summary>
    SentFill FillFor(PhoneMessage? m) =>
        BubbleStyle.Fill(m?.Service ?? MessageService.Unknown, _threadService, MessagesStore.Device?.Kind ?? PhoneKind.Unknown, S.SentBubbles);

    /// <summary>The other person's bubbles (iPhone blue by default; the accent is kept apart from this conversation's sent colour); fresh brushes each time.</summary>
    SolidColorBrush ReceivedFill() => MessagesUi.ReceivedFill(S.ReceivedBubbles, FillFor(null), P);
    SolidColorBrush ReceivedInk() => MessagesUi.ReceivedInk(S.ReceivedBubbles, FillFor(null), P);

    Border TextBubble(PhoneMessage? m, string text, bool right, bool tail, BubblePosition pos = BubblePosition.Single, bool italic = false, bool bold = false, Brush? fillOverride = null)
    {
        var kind = FillFor(m);
        var fill = fillOverride ?? (right ? MessagesUi.SentBrush(kind, P) : ReceivedFill());
        var tailFill = fillOverride ?? (right ? MessagesUi.SentSolid(kind, P) : fill);
        Brush fg = right ? MessagesUi.SentText(kind, P) : ReceivedInk();
        var tb = new TextBlock { FontFamily = Theme.UiFont, FontSize = Theme.Fs(17), Foreground = fg, TextWrapping = TextWrapping.Wrap, LineHeight = Theme.Fs(17) * 1.28 };
        if (italic) tb.FontStyle = FontStyles.Italic;
        if (bold) tb.FontWeight = FontWeights.SemiBold;
        foreach (var (part, link) in ChatLayout.SplitLinks(text))
        {
            if (!link) { tb.Inlines.Add(new Run(part)); continue; }
            var h = new Hyperlink(new Run(part)) { Foreground = right || S.ReceivedBubbles != ReceivedBubbleColour.Grey ? fg : MessagesUi.Blue(P), Cursor = Cursors.Hand };
            h.Click += (_, _) => AppNotifier.OpenLink(part);
            tb.Inlines.Add(h);
        }
        var inner = new Border { Background = fill, CornerRadius = MessagesUi.Corners(right, pos, tail), Padding = new Thickness(14, 8, 14, 9), Child = tb, MaxWidth = _maxBubble };
        _sized.Add(inner);
        var g = new Grid { HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        g.Children.Add(inner);
        if (tail) g.Children.Add(MessagesUi.Tail(tailFill, right));
        if (m is not null) AutomationProperties.SetName(g, (m.FromMe ? "You: " : (_data?.Contacts.NameFor(m.Address) ?? "") + ": ") + text);
        return new Border { Child = g, Background = Brushes.Transparent, Margin = new Thickness(right ? 0 : 6, 0, right ? 6 : 0, 0), Tag = TextTag };
    }

    FrameworkElement BigEmoji(string text, bool right)
    {
        var t = new TextBlock { Text = text.Trim(), FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 52, Margin = new Thickness(6, 2, 6, 2), HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        return new Border { Child = t, Background = Brushes.Transparent, Tag = TextTag };
    }

    FrameworkElement FailedMark(Action act)
    {
        var mark = new Grid { Width = 26, Height = 26 };
        mark.Children.Add(new Ellipse { Fill = MessagesUi.Red });
        var t = Ui.Text("!", 16, Brushes.White, FontWeights.Bold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        mark.Children.Add(t);
        var b = TimeKit.Pressable(mark, act, "Not delivered: options");
        b.Width = b.Height = 44;
        b.CornerRadius = new CornerRadius(22);
        b.VerticalAlignment = VerticalAlignment.Bottom;
        return b;
    }

    // ───────── pictures and files ─────────

    FrameworkElement ImageView(PhoneMessage m, MessageAttachment a, bool right)
    {
        var frame = new Border { Width = 240, Height = 180, CornerRadius = new CornerRadius(18), Background = MessagesUi.Received(P), Margin = new Thickness(right ? 0 : 6, 2, right ? 6 : 0, 2), HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Cursor = Cursors.Hand };
        AutomationProperties.SetName(frame, "Photo" + (a.Name is { Length: > 0 } n ? ": " + n : ""));
        var icon = Ui.Icon(Glyph.Picture, 28, P.SubText);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        frame.Child = icon;
        if (!a.HasData || _data is null)
        {
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14) };
            s.Children.Add(Ui.Icon(Glyph.Picture, 26, P.SubText));
            var t = Ui.Text("This photo isn't on this PC. Open it in Phone Link.", 13, P.SubText, wrap: true);
            t.TextAlignment = TextAlignment.Center;
            t.Margin = new Thickness(0, 8, 0, 0);
            s.Children.Add(t);
            frame.Child = s;
            frame.MouseLeftButtonUp += (_, _) => MessagesApp.OpenPhoneLink();
            return frame;
        }
        var data = _data;
        _ = Load();
        async Task Load()
        {
            var bytes = await Task.Run(() => data.ReadAttachment(a));
            var bmp = bytes is null ? null : await Task.Run(() => MessagesUi.Decode(bytes, 480));
            if (bmp is null) { frame.Child = Ui.Text("  Couldn't show this picture", 13, P.SubText); return; }
            double w = Math.Min(260, bmp.PixelWidth), h = w * bmp.PixelHeight / Math.Max(1, bmp.PixelWidth);
            if (h > 340) { h = 340; w = h * bmp.PixelWidth / Math.Max(1, bmp.PixelHeight); }
            frame.Width = Math.Max(80, w);
            frame.Height = Math.Max(60, h);
            var img = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            MessagesUi.RoundClip(img, 18);
            frame.Child = img;
            frame.Background = Brushes.Transparent;
            frame.MouseLeftButtonUp += (_, e) => { e.Handled = true; _w.ShowPicture(data, a, bytes!); };
            Anim.FadeIn(img, 160);
        }
        return frame;
    }

    FrameworkElement FileView(PhoneMessage m, MessageAttachment a, bool right)
    {
        var kind = FillFor(m);
        Brush ink = right ? MessagesUi.SentText(kind, P) : ReceivedInk();
        var glyph = a.IsVideo ? Glyph.Play : a.IsAudio ? Glyph.Volume : a.IsContactCard ? "" : Glyph.Document;
        var what = a.IsVideo ? "Video" : a.IsAudio ? "Audio Message" : a.IsContactCard ? "Contact Card" : "Attachment";
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        s.Children.Add(Ui.Icon(glyph, 18, ink));
        var t = Ui.Text("  " + (a.Name is { Length: > 0 } n ? n : what), 15, ink);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.MaxWidth = 220;
        s.Children.Add(t);
        var b = new Border { Background = right ? MessagesUi.SentBrush(kind, P) : ReceivedFill(), CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 12, 14, 12), Child = s, Margin = new Thickness(right ? 0 : 6, 2, right ? 6 : 0, 2), HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Cursor = Cursors.Hand, MinHeight = 44 };
        AutomationProperties.SetName(b, what);
        b.ToolTip = a.HasData ? "Save " + what.ToLowerInvariant() : "Open it in Phone Link";
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (a.HasData && _data is { } d) _w.SaveAttachment(d, a); else MessagesApp.OpenPhoneLink(); };
        return b;
    }

    FrameworkElement PreviewCard(string url, bool right)
    {
        var card = new Border { Background = MessagesUi.Received(P), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(right ? 0 : 6, 3, right ? 6 : 0, 1), HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, MaxWidth = _maxBubble, Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
        _sized.Add(card);
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; AppNotifier.OpenLink(url); };
        _ = Fill();
        async Task Fill()
        {
            var info = await MessagesUi.Preview(url);
            if (info is null) return;
            var s = new StackPanel();
            var t = Ui.Text(info.Title, 14, MessagesUi.ReceivedText(P), FontWeights.SemiBold, wrap: true);
            s.Children.Add(t);
            s.Children.Add(Ui.Text(info.Site, 12, P.SubText));
            card.Child = s;
            card.Visibility = Visibility.Visible;
        }
        return card;
    }

    // ───────── sending ─────────

    /// <summary>Redraws the messages still on their way (below the conversation).</summary>
    public void RenderPending()
    {
        _pendingHost.Children.Clear();
        foreach (var p in Pending)
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(60, 6, 0, 0) };
            Brush? fill = p.State == PendingSend.Stage.Failed ? MessagesUi.Gray : null; // else the conversation's sent colour
            var bubble = TextBubble(null, p.Text, true, true, fillOverride: fill);
            bubble.Opacity = p.State is PendingSend.Stage.Sending or PendingSend.Stage.Confirming ? 0.7 : 1;
            FrameworkElement row = bubble;
            if (p.State is PendingSend.Stage.Failed or PendingSend.Stage.Unconfirmed)
            {
                var g = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                g.Children.Add(bubble);
                var pending = p;
                g.Children.Add(FailedMark(() => _w.PendingMenu(this, pending)));
                row = g;
            }
            col.Children.Add(row);
            var status = p.State switch
            {
                PendingSend.Stage.Sending => "Sending through Phone Link…",
                PendingSend.Stage.Confirming => "Waiting for the phone…",
                PendingSend.Stage.Unconfirmed => "Not confirmed yet: check Phone Link",
                _ => "Couldn't send through Phone Link",
            };
            var s = Ui.Text(status, 11, p.State == PendingSend.Stage.Failed ? MessagesUi.Red : P.SubText, FontWeights.SemiBold);
            s.HorizontalAlignment = HorizontalAlignment.Right;
            s.Margin = new Thickness(0, 3, 4, 2);
            col.Children.Add(s);
            _pendingHost.Children.Add(col);
        }
    }

    public void ScrollToEnd() { _scroll.UpdateLayout(); _scroll.ScrollToEnd(); }

    void UpdateSend()
    {
        bool any = _box.Text.Trim().Length > 0;
        _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _send.SetRest(any ? MessagesUi.SendButton(FillFor(null), P) : (P.IsLight ? new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)) : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))));
        _send.SetForeground(any ? MessagesUi.SendGlyph(FillFor(null), P) : Brushes.White);
        _send.IsEnabled = any;
        _send.Opacity = any ? 1 : 0.8;
    }

    async Task Send()
    {
        var text = _box.Text.Trim();
        if (text.Length == 0) return;
        if (!await _w.ConfirmSendingWorks()) return;
        _box.Clear();
        var p = new PendingSend { Text = text };
        Pending.Add(p);
        RenderPending();
        ScrollToEnd();
        await _w.SendPending(this, p);
    }

    public void FocusBox() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => _box.Focus());

    /// <summary>The compose box's text (to keep a draft when the window redraws).</summary>
    public string Draft { get => _box.Text; set { _box.Text = value; _box.CaretIndex = value.Length; } }

    public void Retry(PendingSend p)
    {
        Pending.Remove(p);
        var again = new PendingSend { Text = p.Text };
        Pending.Add(again);
        RenderPending();
        ScrollToEnd();
        _ = _w.SendPending(this, again);
    }

    // ───────── emoji ─────────

    static readonly (string Name, string Glyph, string List)[] EmojiSets =
    {
        ("Smileys", "😀", "😀 😃 😄 😁 😆 😅 😂 🤣 😊 😇 🙂 🙃 😉 😌 😍 🥰 😘 😗 😙 😚 😋 😛 😝 😜 🤪 🤨 🧐 🤓 😎 🥳 😏 😒 😞 😔 😟 😕 🙁 😣 😖 😫 😩 🥺 😢 😭 😤 😠 😡 🤯 😳 🥵 🥶 😱 😨 😰 😥 😓 🤗 🤔 🤭 🤫 🤥 😶 😐 😑 😬 🙄 😯 😦 😧 😮 😲 🥱 😴 🤤 😪 😵 🤐 🥴 🤢 🤮 🤧 😷 🤒 🤕 🤑 🤠 😈 👻 💀 🤡 💩 🤖"),
        ("Gestures", "👍", "👍 👎 👌 🤌 🤏 ✌️ 🤞 🤟 🤘 🤙 👈 👉 👆 👇 ☝️ ✋ 🤚 🖐️ 🖖 👋 👏 🙌 👐 🤲 🙏 🤝 💪 ✍️ 💅 🤳 👀 👁️ 🫶 🫡 🤷 🤦 🙋 🙆 🙅 💁 🙇"),
        ("Hearts", "❤️", "❤️ 🧡 💛 💚 💙 💜 🖤 🤍 🤎 💔 ❣️ 💕 💞 💓 💗 💖 💘 💝 💟 ♥️ 😻 💋 💯 ✨ ⭐ 🌟 🔥 💥 🎉 🎊 🎈 🎁 🏆 🥇"),
        ("Things", "☕", "☕ 🍕 🍔 🍟 🌮 🍣 🍩 🍪 🎂 🍰 🍿 🍺 🍷 🥂 🍾 ⚽ 🏀 🏈 🎮 🎧 🎵 📷 📱 💻 ⏰ 📅 📍 🏠 🚗 ✈️ 🚀 🌍 ☀️ 🌙 ⛅ 🌧️ ❄️ 🌈 🐶 🐱 🐻 🐼 🦊 🌸 🌻 🍀"),
        ("Symbols", "✅", "✅ ❌ ❓ ❗ ‼️ ⚠️ 🚫 💤 🆗 🆒 🔔 🔕 ➕ ➖ ✔️ 🔴 🟢 🔵 ⬆️ ⬇️ ➡️ ⬅️ 🔁 ⏩ 💬 💭 📌 🔗"),
    };
    static readonly List<string> Recent = new();

    void ToggleEmoji()
    {
        if (_emojiPanel.Visibility == Visibility.Visible) { _emojiPanel.Visibility = Visibility.Collapsed; FocusBox(); return; }
        ShowEmojiSet(Recent.Count > 0 ? -1 : 0);
        _emojiPanel.Visibility = Visibility.Visible;
    }

    void ShowEmojiSet(int index)
    {
        var root = new Grid { Margin = new Thickness(12, 4, 12, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220) });
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        if (Recent.Count > 0) tabs.Children.Add(Tab(Glyph.History, "Recent", -1));
        for (int i = 0; i < EmojiSets.Length; i++) tabs.Children.Add(Tab(EmojiSets[i].Glyph, EmojiSets[i].Name, i, emoji: true));
        var winPanel = _w.IconButton("", "Windows emoji panel (Win + .)", () => { _box.Focus(); OpenWindowsEmojiPanel(); }, 44);
        winPanel.Focusable = false;
        tabs.Children.Add(winPanel);
        root.Children.Add(new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly });

        var wrap = new WrapPanel();
        var list = index < 0 ? Recent : EmojiSets[index].List.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var e in list)
        {
            var t = new TextBlock { Text = e, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = TimeKit.Pressable(t, () => Insert(e), e);
            b.Width = b.Height = 48;
            b.Focusable = false;
            wrap.Children.Add(b);
        }
        var sv = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        Grid.SetRow(sv, 1);
        root.Children.Add(sv);
        _emojiPanel.Child = new Border { Child = root, BorderBrush = P.Line, BorderThickness = new Thickness(0, 1, 0, 0), Background = P.Background };

        FrameworkElement Tab(string glyph, string name, int i, bool emoji = false)
        {
            UIElement content = emoji
                ? new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : Ui.Icon(glyph, 18, P.SubText);
            var b = TimeKit.Pressable(content, () => ShowEmojiSet(i), name,
                i == index ? (P.IsLight ? new SolidColorBrush(Color.FromArgb(0x18, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF))) : null);
            b.Width = b.Height = 44;
            b.Focusable = false;
            b.ToolTip = name;
            return b;
        }
    }

    void Insert(string e)
    {
        int at = _box.SelectionStart;
        _box.SelectedText = e;
        _box.SelectionLength = 0;
        _box.CaretIndex = at + e.Length;
        Recent.Remove(e);
        Recent.Insert(0, e);
        if (Recent.Count > 32) Recent.RemoveAt(Recent.Count - 1);
    }

    /// <summary>Windows' own emoji panel (Win + .), which has every emoji and search.</summary>
    static void OpenWindowsEmojiPanel()
    {
        const byte VK_LWIN = 0x5B, VK_PERIOD = 0xBE;
        const uint UP = 0x0002;
        keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
        keybd_event(VK_PERIOD, 0, 0, UIntPtr.Zero);
        keybd_event(VK_PERIOD, 0, UP, UIntPtr.Zero);
        keybd_event(VK_LWIN, 0, UP, UIntPtr.Zero);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
