using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Messages;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// A conversation in the list, like iOS: unread dot, avatar, name, time and two lines of the last message. Swipe
/// right to mark read or unread; swipe left for Pin and Hide (a long swipe hides). Press and hold (or right-click)
/// for the same actions.
/// </summary>
public sealed class ConversationRow : Grid, ISwipeTarget
{
    readonly MessagesWindow _w;
    public PhoneConversation Conversation { get; }
    readonly Border _front;
    readonly TranslateTransform _x = new();
    readonly Border _readAction, _pinAction, _hideAction;
    const double ActionWidth = 84;
    double _open;
    readonly bool _unread;
    readonly Brush _rest, _swiping;

    public ConversationRow(MessagesWindow w, PhoneConversation c, int unread, bool pinned, bool selected)
    {
        _w = w;
        Conversation = c;
        _unread = unread > 0;
        ClipToBounds = true;
        var p = w.P;
        var blue = MessagesUi.Blue(p);

        _readAction = Action(_unread ? "" : "", _unread ? "Read" : "Unread", blue, HorizontalAlignment.Left, () => { Close(); _w.ToggleRead(Conversation); });
        _pinAction = Action(Glyph.Pin, pinned ? "Unpin" : "Pin", MessagesUi.Orange, HorizontalAlignment.Right, () => { Close(); _w.TogglePin(Conversation); });
        _hideAction = Action(Glyph.Hide, "Hide", MessagesUi.Purple, HorizontalAlignment.Right, () => { Close(); _w.Hide(Conversation); });
        _pinAction.Margin = new Thickness(0, 0, ActionWidth, 0);
        Children.Add(_readAction);
        Children.Add(_pinAction);
        Children.Add(_hideAction);

        var g = new Grid { MinHeight = 76 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());

        var dot = new Ellipse { Width = 10, Height = 10, Fill = blue, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = _unread ? Visibility.Visible : Visibility.Collapsed };
        g.Children.Add(dot);

        var avatar = w.AvatarFor(c, 50);
        avatar.Margin = new Thickness(0, 0, 12, 0);
        avatar.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(avatar, 1);
        g.Children.Add(avatar);

        var texts = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 14, 10) };
        texts.ColumnDefinitions.Add(new ColumnDefinition());
        texts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        texts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        texts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = Ui.Text(c.Title, 17, p.Text, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(name);
        var timeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        timeRow.Children.Add(Ui.Text(MessageTimes.ListTime(c.LastTime.ToLocalTime(), DateTime.Now, TimeKit.Use24h), 14, p.SubText));
        timeRow.Children.Add(Ui.Icon(Glyph.ChevronRight, 11, p.SubText));
        ((FrameworkElement)timeRow.Children[1]).Margin = new Thickness(6, 1, 0, 0);
        Grid.SetColumn(timeRow, 1);
        texts.Children.Add(timeRow);
        var preview = new TextBlock
        {
            Text = (c.LastFromMe && c.IsGroup ? "You: " : "") + c.Preview, FontFamily = Theme.UiFont, FontSize = Theme.Fs(15), Foreground = p.SubText,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = Theme.Fs(15) * 2.75, Margin = new Thickness(0, 2, 0, 0),
        };
        Grid.SetRow(preview, 1);
        Grid.SetColumnSpan(preview, 2);
        texts.Children.Add(preview);
        Grid.SetColumn(texts, 2);
        g.Children.Add(texts);

        var press = TimeKit.Pressable(g, () => { if (_open != 0) Close(); else _w.ShowConversation(Conversation); }, c.Title + (_unread ? ", unread" : ""),
            selected ? (p.IsLight ? new SolidColorBrush(Color.FromArgb(0x18, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))) : null);
        press.HorizontalContentAlignmentLeft = true;
        press.CornerRadius = new CornerRadius(12);
        AutomationProperties.SetHelpText(press, c.Preview);
        TouchHold.Attach(press, () => _w.RowMenu(Conversation, press));

        // The row is solid at rest and while it's swiped, so the actions don't show through.
        _rest = p.Pane;
        _swiping = p.Solid;
        _front = new Border { Child = press, Background = _rest, RenderTransform = _x, Padding = new Thickness(4, 1, 4, 1) };
        Children.Add(_front);
        // The hairline between rows starts under the name, like iOS.
        Children.Add(new Border { Height = 1, Background = p.Line, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(88, 0, 0, 0), IsHitTestVisible = false, RenderTransform = _x });
        SetActionsVisible(0);
    }

    Border Action(string glyph, string text, Brush fill, HorizontalAlignment side, Action act)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(Ui.Icon(glyph, 18, Brushes.White));
        var t = Ui.Text(text, 12, Brushes.White, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var b = new Border { Width = ActionWidth, Background = fill, HorizontalAlignment = side, Child = s, Cursor = Cursors.Hand };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; act(); };
        AutomationProperties.SetName(b, text);
        return b;
    }

    void SetActionsVisible(double x)
    {
        _readAction.Visibility = x > 0 ? Visibility.Visible : Visibility.Collapsed;
        _pinAction.Visibility = _hideAction.Visibility = x < 0 ? Visibility.Visible : Visibility.Collapsed;
        _readAction.Width = Math.Max(ActionWidth, x);
        _hideAction.Width = x < -ActionWidth * 2 ? -x - (x < -ActualWidth * 0.5 ? 0 : ActionWidth) : ActionWidth;
        if (x < -ActualWidth * 0.5) _pinAction.Visibility = Visibility.Collapsed;
        if (_front is not null) _front.Background = x == 0 ? _rest : _swiping;
    }

    public void Move(double dx)
    {
        double x = Math.Clamp(_open + dx, -ActualWidth, ActualWidth);
        _x.X = x;
        SetActionsVisible(x);
    }

    public void End(double dx, double velocity)
    {
        double x = _open + dx;
        double w = Math.Max(1, ActualWidth);
        if (x > w * 0.4 || x > 40 && velocity > 1.2) { Animate(0); _open = 0; _w.ToggleRead(Conversation); return; }
        if (x < -w * 0.6) { Animate(-w); _w.Hide(Conversation); return; }
        if (x > 50) { _open = ActionWidth; Animate(_open); return; }
        if (x < -50 || velocity < -0.8) { _open = -ActionWidth * 2; Animate(_open); return; }
        Close();
    }

    void Close() { _open = 0; Animate(0); }

    void Animate(double to)
    {
        SetActionsVisible(to == 0 ? _x.X : to);
        Anim.To(_x, TranslateTransform.XProperty, to, 260, Anim.Spring, () => { if (to == 0) SetActionsVisible(0); });
    }
}
