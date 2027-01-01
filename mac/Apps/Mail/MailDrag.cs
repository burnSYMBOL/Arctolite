using Arctolite.Core.Apps.Mail;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// Dragging messages onto a mailbox. Sideways inside the list a drag is still a swipe; up, down or out of the list it carries
/// the message (or all chosen ones). Where the mailboxes are put away they come out at the window's left edge.
/// </summary>
public sealed partial class MailWindow
{
    sealed record BoxAt(string Account, string Folder, FolderRole Role, string Name);
    IReadOnlyList<MailThread>? _carried; MailRow? _from; Point _fromAt; Border? _tag; BoxRow? _over; IPointer? _hand; bool _drawn, _calledOff;
    /// <summary>A swipe that became a drag does nothing when it ends.</summary>
    internal bool Carrying => _carried is not null;

    void DragRows()
    {
        _scroll.AddHandler(PointerPressedEvent, (_, e) => { _from = null; _calledOff = false; if (e.GetCurrentPoint(_scroll).Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.None && !Sheets.IsOpen && e.Source is Visual v && v.GetSelfAndVisualAncestors().OfType<MailRow>().FirstOrDefault() is { } r) { _from = r; _fromAt = e.GetPosition(Root); } }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_carried is null) { if (_from is not { } r) return; var p = e.GetPosition(Root); var d = p - _fromAt; double left = _scroll.TranslatePoint(default, Root)?.X ?? 0; if (!(Math.Abs(d.Y) > 14 && Math.Abs(d.Y) > Math.Abs(d.X) || d.X < -14 && p.X < left + 10)) return; Take(r, e.Pointer); }
            e.Handled = true; Carry(e.GetPosition(Root));
        }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, (_, e) => { _from = null; if (_calledOff) { _calledOff = false; e.Handled = true; return; } if (_carried is null) return; e.Handled = true; var to = _over?.Tag as BoxAt; var ts = _carried; PutDown(); if (to is not null) { Drawer(false); Go(Move(ts, _ => to.Folder, "Moved to " + to.Name)); } }, RoutingStrategies.Tunnel, true);
        AddHandler(PointerCaptureLostEvent, (_, e) => { if (_carried is not null && e.Pointer.Captured != _grid) PutDown(); }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true); AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape && _carried is not null) { e.Handled = true; PutDown(); _calledOff = true; } }, RoutingStrategies.Tunnel); Deactivated += (_, _) => PutDown();
    }
    void Take(MailRow r, IPointer hand)
    {
        _from = null; _carried = _picking && IsPicked(r.Thread) ? Picked : [r.Thread]; int n = _carried.Sum(t => t.Messages.Count); var t = Text(n > 1 ? $"{n} messages" : r.Thread.Latest.Subject is { Length: > 0 } s ? MailSafe.Line(s, 60) : "1 message", 14, weight: FontWeight.SemiBold); t.MaxWidth = 260; t.TextTrimming = TextTrimming.CharacterEllipsis; var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; row.Children.Add(Ui.Icon(n > 1 ? "sf:envelope.badge.person.crop" : "sf:envelope", 15, P.Text)); row.Children.Add(t);
        _tag = new Border { Background = P.Card, BorderBrush = P.AccentInk, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, ZIndex = 500, Child = row, BoxShadow = BoxShadows.Parse("0 6 18 0 #50000000") }; AutomationProperties.SetName(_tag, "Dragged messages"); Grid.SetRowSpan(_tag, 20); Grid.SetColumnSpan(_tag, 20); Root.Children.Add(_tag); _hand = hand; hand.Capture(_grid);
    }
    void Carry(Point p)
    {
        if (_tag is null) return; _tag.Margin = new Thickness(Math.Max(0, p.X + 12), Math.Max(0, p.Y + 10), 0, 0); if (_drawerButton.IsVisible && !_drawer.IsVisible && p.X < 28) { Drawer(true); _drawn = true; }
        if (_side.Child is ScrollViewer sv && _side.IsEffectivelyVisible && sv.TranslatePoint(default, Root) is { } o && p.X >= o.X && p.X < o.X + sv.Bounds.Width) { if (p.Y > o.Y + sv.Bounds.Height - 36) sv.Offset += new Vector(0, 14); else if (p.Y < o.Y + 36) sv.Offset -= new Vector(0, 14); }
        var b = Root.InputHitTest(p) is Visual v ? v.GetSelfAndVisualAncestors().OfType<BoxRow>().FirstOrDefault() : null; if (b is not null && !Takes(b.Tag as BoxAt)) b = null; if (b == _over) return; Unlit(); _over = b; if (b is not null) { b.BorderBrush = P.AccentInk; b.BorderThickness = new Thickness(2); b.Padding = new Thickness(8, 0); }
    }
    /// <summary>Another mailbox of the same account (servers can't move between accounts).</summary>
    bool Takes(BoxAt? b) => b is not null && b.Role is not (FolderRole.Flagged or FolderRole.All) && _carried is { } c && c.All(t => t.Latest.AccountId == b.Account) && c.Any(t => t.Latest.Folder != b.Folder);
    void Unlit() { if (_over is { } b) { b.BorderThickness = default; b.Padding = new Thickness(10, 0); } _over = null; }
    void PutDown() { _from = null; if (_carried is null) return; Unlit(); if (_tag is { } t) Root.Children.Remove(t); _tag = null; var h = _hand; _hand = null; Dispatcher.UIThread.Post(() => _carried = null); h?.Capture(null); if (_drawn) { _drawn = false; Drawer(false); } }
}
