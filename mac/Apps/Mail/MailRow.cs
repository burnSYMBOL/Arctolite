using Arctolite.Core.Apps.Mail;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Mail;

/// <summary>A conversation in the list. Swiped sideways it shows what letting go will do.</summary>
sealed class MailRow : PaintedBorder, ISwipeTarget
{
    const double Far = 84; readonly MailWindow _w; readonly Border _back = new() { CornerRadius = new CornerRadius(12), IsVisible = false }, _front = new() { CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 9, 12, 10) }; readonly TranslateTransform _move = new(); bool _on; SwipeAction _what; KeyModifiers _mods;
    public MailThread Thread { get; private set; }
    /// <summary>The same message, read anew: the row stays (a click or swipe that has begun goes on).</summary>
    public void Renew(MailThread t) { Thread = t; Fill(); }
    public MailRow(MailWindow w, MailThread t) { _w = w; Thread = t; Margin = new Thickness(8, 2); MinHeight = 44; Background = Brushes.Transparent; Cursor = Cursors.Hand; _front.RenderTransform = _move; ClipToBounds = false; var both = new Grid(); both.Children.Add(_back); both.Children.Add(_front); Child = both; this.OnClick(() => w.RowClicked(Thread, _mods)); AddHandler(PointerPressedEvent, (_, e) => _mods = e.KeyModifiers, RoutingStrategies.Tunnel); DoubleTapped += (_, _) => { if (!w.Picking && _mods == KeyModifiers.None) w.Go(w.OpenOwn(Thread)); }; PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; w.RowMenu(Thread); } }; PointerEntered += (_, _) => { if (!_on && !_w.IsPicked(Thread)) _front.Background = w.P.Card; }; PointerExited += (_, _) => Paint(); Fill(); }
    public bool On { get => _on; set { if (_on == value) return; _on = value; Paint(); InvalidateVisual(); } }
    void Paint() => _front.Background = _on || _w.Picking && _w.IsPicked(Thread) ? MailUi.Fill(_w.P) : _w.P.Background;
    public override void Render(DrawingContext dc) { base.Render(dc); if (_on && _move.X == 0) MailUi.Mark(dc, new Rect(Bounds.Size), _w.P); }

    public void Fill()
    {
        var p = _w.P; var t = Thread; var h = t.Latest; bool sent = _w.IsOutgoing(h), unread = t.AnyUnread; var g = new Grid { ColumnDefinitions = new(_w.Picking ? "30,*" : "16,*") }; bool picked = _w.Picking && _w.IsPicked(t); var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), IsVisible = unread, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 5, 0) }; if (_w.Picking) { var c = Ui.Icon(picked ? "sf:checkmark.circle.fill" : "sf:circle", 19, picked ? p.AccentInk : p.SubText); c.VerticalAlignment = VerticalAlignment.Center; c.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(c); } else g.Children.Add(dot);
        var s = new StackPanel { Spacing = 2 }; Grid.SetColumn(s, 1); g.Children.Add(s); var top = new DockPanel(); void Right(Control c) { DockPanel.SetDock(c, Dock.Right); top.Children.Add(c); } Right(_w.Text(MailUi.When(h.Date), 12, sub: true)); void Mark(string glyph, IBrush ink) { var i = Ui.Icon(glyph, 12, ink); i.Margin = new Thickness(0, 0, 6, 0); Right(i); }
        if (_w.IsBack(t)) Mark("sf:clock.fill", p.AccentInk); if (MailWindow.IsImportant(h)) Mark("sf:star.fill", new SolidColorBrush(Color.FromRgb(0xE0, 0xA8, 0x00))); if (t.AnyFlagged) Mark("sf:flag.fill", new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A))); if (t.AnyAttachments) Mark("sf:paperclip", p.SubText); if (h.Answered) Mark("sf:arrowshape.turn.up.left.fill", p.SubText); if (t.Messages.Count > 1) { var n = _w.Text(t.Messages.Count.ToString(), 11, weight: FontWeight.SemiBold); Right(new Border { Background = p.CardHover, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1), Margin = new Thickness(4, 0, 6, 0), Child = n }); }
        var who = sent ? "To " + (h.To.Length > 0 ? h.To : "…") : t.Messages.Count > 1 ? string.Join(", ", t.Messages.Select(m => m.Sender).Reverse().Distinct().Take(3)) : h.Sender; top.Children.Add(_w.Text(who.Length > 0 ? who : "Unknown sender", 14.5, weight: unread ? FontWeight.Bold : FontWeight.SemiBold)); s.Children.Add(top); s.Children.Add(_w.Text(h.Subject.Length > 0 ? h.Subject : "(no subject)", 13.5, weight: unread ? FontWeight.SemiBold : null));
        if (_w.PutOff(t) is { } until) s.Children.Add(_w.Text("Comes back " + Later.Say(until), 12, sub: true, weight: FontWeight.SemiBold)); int lines = Math.Clamp(MailBase.Set.PreviewLines, 0, 3); if (lines > 0 && h.Preview.Length > 0) { var x = _w.Text(h.Preview, 12.5, sub: true, wrap: true); x.MaxLines = lines; x.TextTrimming = TextTrimming.CharacterEllipsis; s.Children.Add(x); } if (_w.ShowsAccounts && _w.AccountOf(h) is { } a) { var l = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 1, 0, 0) }; l.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = new SolidColorBrush(MailUi.ToColor(a.Color, Colors.SteelBlue)), VerticalAlignment = VerticalAlignment.Center }); l.Children.Add(_w.Text(a.Name.Length > 0 ? a.Name : a.Email, 11, sub: true)); s.Children.Add(l); }
        _front.Child = g; Paint(); AutomationProperties.SetName(this, $"{(picked ? "Chosen, " : "")}{(unread ? "Unread, " : "")}{who}, {h.Subject}, {MailUi.When(h.Date)}");
    }

    // ───────── swiping ─────────

    void ISwipeTarget.Move(double dx)
    {
        var what = dx > 0 ? MailBase.Set.SwipeRight : MailBase.Set.SwipeLeft; if (what == SwipeAction.None) { _move.X = 0; _back.IsVisible = false; return; } double x = Math.Abs(dx) > Far ? Math.Sign(dx) * (Far + (Math.Abs(dx) - Far) * 0.35) : dx; _move.X = x; bool far = Math.Abs(dx) >= Far;
        if (what != _what || !_back.IsVisible) { _what = what; var (glyph, text, color) = Look(what); _back.Background = new SolidColorBrush(color); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = dx > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(18, 0) }; s.Children.Add(Ui.Icon(glyph, 18, Brushes.White)); var t = Ui.Text(text, 11.5, Brushes.White, FontWeight.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(t); _back.Child = s; _back.IsVisible = true; } _back.Opacity = far ? 1 : 0.55;
    }
    void ISwipeTarget.End(double dx, double velocity) { var what = _what; bool go = _back.IsVisible && (Math.Abs(dx) >= Far || Math.Abs(dx) > 40 && Math.Abs(velocity) > 0.9 && Math.Sign(velocity) == Math.Sign(dx)); Anim.To(_move, TranslateTransform.XProperty, 0, 200, Anim.EaseOut, () => { _move.X = 0; _back.IsVisible = false; InvalidateVisual(); }); if (go && !_w.Carrying) _w.Swiped(what, Thread); }
    (string, string, Color) Look(SwipeAction a) => a switch { SwipeAction.ToggleRead => ("sf:envelope.badge", Thread.AnyUnread ? "Read" : "Unread", Color.FromRgb(0x0A, 0x84, 0xFF)), SwipeAction.ToggleFlag => ("sf:flag", Thread.AnyFlagged ? "Unflag" : "Flag", Color.FromRgb(0xC9, 0x74, 0x00)), SwipeAction.Archive => ("sf:archivebox", "Archive", Color.FromRgb(0x5E, 0x5C, 0xE6)), _ => ("sf:trash", "Trash", Color.FromRgb(0xE0, 0x2D, 0x25)) };
}
