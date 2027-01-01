using System.Globalization;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>
/// One reminder in a list: a round tick box in the list's colour, the title (with !, !! or !!! for priority), its
/// date, repeat, notes and subtasks, and a flag. Swipe right to complete, left for Flag and Delete (a long swipe
/// does it straight away); right-click or the ⋯ button for more; drag the handle to reorder.
/// </summary>
public sealed class ReminderRow : Grid, ISwipeTarget
{
    readonly RemindersWindow _w;
    readonly Reminder _r;
    readonly Border _front;
    readonly TranslateTransform _x = new();
    readonly Border _leftAction, _flagAction, _deleteAction;
    const double ActionWidth = 84;
    double _open;

    public ReminderRow(RemindersWindow w, Reminder r, Brush color, bool reorder, int indent)
    {
        _w = w;
        _r = r;
        Reorderable = reorder && indent == 0 && !r.Completed;
        ClipToBounds = true;
        Margin = new Thickness(indent * 40, 0, 0, 0);
        var p = w.P;

        // Behind: the swipe actions.
        _leftAction = Action(r.Completed ? "" : Glyph.Check, r.Completed ? "Not done" : "Done", TimeKit.Green, HorizontalAlignment.Left, () => { Close(); _w.ToggleDone(_r); });
        _flagAction = Action("", r.Flagged ? "Unflag" : "Flag", TimeKit.Orange, HorizontalAlignment.Right, () => { Close(); _w.ToggleFlag(_r); });
        _deleteAction = Action(Glyph.Delete, "Delete", TimeKit.Red, HorizontalAlignment.Right, () => { Close(); _w.Delete(_r); });
        _flagAction.Margin = new Thickness(0, 0, ActionWidth, 0);
        Children.Add(_leftAction);
        Children.Add(_flagAction);
        Children.Add(_deleteAction);

        // In front: the reminder.
        var g = new Grid { MinHeight = 60 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ring = new Ellipse { Width = 24, Height = 24, StrokeThickness = 2, Stroke = r.Completed ? color : p.SubText, Fill = Brushes.Transparent };
        var dot = new Ellipse { Width = 14, Height = 14, Fill = color, Visibility = r.Completed ? Visibility.Visible : Visibility.Collapsed };
        var box = new Grid();
        box.Children.Add(ring);
        box.Children.Add(dot);
        if (w.Selecting)
        {
            // Square while choosing several, so it isn't taken for ticking off.
            bool on = w.IsChosen(r);
            box.Children.Clear();
            box.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2), BorderBrush = on ? p.AccentInk : p.SubText, Background = on ? p.Accent : Brushes.Transparent, Child = on ? Ui.Icon(Glyph.Check, 13, p.OnAccent) : null });
        }
        var check = TimeKit.Pressable(box, () => { if (_w.Selecting) { _w.Pick_(_r, false); return; } dot.Visibility = Visibility.Visible; ring.Stroke = color; _w.ToggleDone(_r); }, w.Selecting ? "Select" : r.Completed ? "Mark as not completed" : "Mark as completed");
        check.Width = 48; check.Height = 48; check.MinWidth = 48; check.CornerRadius = new CornerRadius(24);
        check.VerticalAlignment = VerticalAlignment.Top;
        check.Margin = new Thickness(0, 6, 0, 0);
        g.Children.Add(check);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 8, 10) };
        var title = new TextBlock { FontFamily = Skin.UiFont, FontSize = Skin.Fs(17), Foreground = r.Completed ? p.SubText : p.Text, TextWrapping = TextWrapping.Wrap };
        if (r.Priority > 0) title.Inlines!.Add(new Run(new string('!', (int)r.Priority) + " ") { Foreground = color, FontWeight = FontWeights.Bold });
        title.Inlines!.Add(new Run(r.Title.Length > 0 ? r.Title : "New Reminder"));
        texts.Children.Add(title);
        var details = new WrapPanel();
        var now = DateTime.Now;
        if (r.Due is not null)
        {
            var due = Ui.Text(ReminderLogic.DueText(r, now, TimeKit.Use24h), 14, r.IsOverdue(now) ? TimeKit.Red : p.SubText);
            details.Children.Add(due);
        }
        if (!string.IsNullOrEmpty(r.RRule))
        {
            var rep = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(r.Due is null ? 0 : 8, 0, 0, 0) };
            rep.Children.Add(Ui.Icon("", 12, p.SubText));
            rep.Children.Add(Ui.Text(" " + RepeatPicker.Describe(r.RRule, r.Due ?? now) + (r.FromDone == true ? ", from when it's done" : ""), 14, p.SubText));
            details.Children.Add(rep);
        }
        void Bit(string text, Brush? color2 = null) => details.Children.Add(Ui.Text((details.Children.Count > 0 ? "  ·  " : "") + text, 14, color2 ?? p.SubText));
        if (r.Early is > 0 and { } early && r.Due is not null) Bit(QuickWords.EarlyText(early));
        var subs = RemindersApp.Data.Items.Where(x => x.ParentId == r.Id).ToList();
        if (subs.Count > 0)
            Bit($"{subs.Count(x => x.Completed)} of {subs.Count} subtasks");
        if (r.Tags is { Count: > 0 } tags) Bit(string.Join(" ", tags.Select(t => "#" + t)), p.AccentText);
        if (w.ShowsList(r) is { } from) Bit(from);
        if (details.Children.Count > 0) texts.Children.Add(details);
        if (!string.IsNullOrWhiteSpace(r.Notes))
        {
            var n = Ui.Text(r.Notes!.Split('\n')[0], 14, p.SubText);
            n.MaxWidth = 700;
            n.HorizontalAlignment = HorizontalAlignment.Left;
            texts.Children.Add(n);
        }
        if (!string.IsNullOrWhiteSpace(r.Url))
        {
            var link = Ui.Text(r.Url!, 14, p.AccentInk);
            link.Cursor = Cursors.Hand;
            link.HorizontalAlignment = HorizontalAlignment.Left;
            // Down, not up: the row's button would take the mouse on down and get the up itself.
            link.AddHandler(PointerPressedEvent, (_, e) => { if (!e.GetCurrentPoint(link).Properties.IsLeftButtonPressed) return; e.Handled = true; OpenUrl(r.Url!); }, RoutingStrategies.Tunnel);
            texts.Children.Add(link);
        }
        if (r.Pictures is { Count: > 0 } pics)
        {
            var strip = new WrapPanel();
            foreach (var n in pics.Take(4)) strip.Children.Add(Pictures.Thumb(n, 52));
            texts.Children.Add(strip);
        }
        var open = TimeKit.Pressable(texts, () =>
        {
            if (_open != 0) Close();
            else if (_w.Selecting || (Keyboard.Modifiers & (KeyModifiers.Meta | KeyModifiers.Shift)) != 0) _w.Pick_(_r, Keyboard.Modifiers.HasFlag(KeyModifiers.Shift));
            else _ = _w.EditReminder(_r);
        }, r.Title);
        open.HorizontalContentAlignmentLeft = true;
        open.OnRightClick(() => _w.RowMenu(_r, open));
        Grid.SetColumn(open, 1);
        g.Children.Add(open);
        _g = g; _open2 = open;
        // Chosen with ↑ and ↓ (the window handles the keys).
        FocusAdorner = null; AutomationProperties.SetName(this, r.Title);
        Focusable = false; // (only while it's chosen with the keys: a click doesn't choose it)
        GotFocus += (_, e) => { if (e.Source == this) _front!.Background = p.CardHover; };
        LostFocus += (_, e) => { if (e.Source != this) return; Focusable = false; _front!.Background = w.Selecting && w.IsChosen(r) ? p.CardHover : p.Pane; };

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (r.Flagged) { var f = Ui.Icon("", 16, TimeKit.Orange); f.Margin = new Thickness(0, 0, 6, 0); right.Children.Add(f); }
        GlassButton more = null!;
        more = w.IconButton(Glyph.More, "More", () => _w.RowMenu(_r, more), 44);
        more.SetForeground(p.SubText);
        right.Children.Add(more);
        if (indent == 0 && (reorder || w.Draggable))
        {
            // Everywhere a reminder can be taken to a list in the side bar; where the order is one's own, up and down as well.
            var grip = new Border { Width = 44, Height = 48, Background = Brushes.Transparent, Cursor = Reorderable ? Cursors.SizeNS : Cursors.Hand, Child = Ui.Icon("", 16, p.SubText) };
            AutomationProperties.SetName(grip, Reorderable ? "Drag to reorder" : "Drag to another list"); grip.ToolTip = Reorderable ? w.Draggable ? "Drag up or down, or onto a list" : "Drag up or down" : "Drag onto a list";
            WireGrip(grip);
            right.Children.Add(grip);
        }
        Grid.SetColumn(right, 2);
        g.Children.Add(right);

        _front = new Border { Child = g, Background = w.Selecting && w.IsChosen(r) ? p.CardHover : p.Pane, RenderTransform = _x, BorderBrush = p.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        Children.Add(_front);
        SetActionsVisible(0);
    }

    readonly Grid _g; readonly GlassButton _open2;
    public Reminder What => _r;
    public void Choose() { Focusable = true; Focus(); }
    /// <summary>The title becomes a field where it stands: Return or a click elsewhere keeps it, Esc leaves it as it was.</summary>
    internal TextBox EditTitle(Action<string?> done)
    {
        var box = new GlassTextBox("Title", _r.Title, 17) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 8, 6) }; bool over = false;
        void End(string? t) { if (over) return; over = true; _g.Children.Remove(box); _open2.IsVisible = true; done(t); }
        box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; End(box.Text.Trim()); } else if (e.Key == Key.Escape) { e.Handled = true; End(null); } };
        box.Box.LostFocus += (_, _) => End(box.Text.Trim());
        AutomationProperties.SetName(box.Box, "Title"); _open2.IsVisible = false; Grid.SetColumn(box, 1); _g.Children.Add(box); box.Box.Focus(); box.Box.SelectAll(); return box.Box;
    }

    Border Action(string glyph, string text, Brush fill, HorizontalAlignment side, Action act)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(Ui.Icon(glyph, 18, Brushes.White));
        var t = Ui.Text(text, 12, Brushes.White, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var b = new Border { Width = ActionWidth, Background = fill, HorizontalAlignment = side, Child = s, Cursor = Cursors.Hand };
        b.OnClick(act);
        AutomationProperties.SetName(b, text);
        return b;
    }

    void SetActionsVisible(double x)
    {
        _leftAction.Visibility = x > 0 ? Visibility.Visible : Visibility.Collapsed;
        _flagAction.Visibility = _deleteAction.Visibility = x < 0 ? Visibility.Visible : Visibility.Collapsed;
        // A long swipe stretches the edge action across the row.
        _leftAction.Width = Math.Max(ActionWidth, x);
        _deleteAction.Width = x < -ActionWidth * 2 ? -x - (x < -Bounds.Width * 0.5 ? 0 : ActionWidth) : ActionWidth;
        _flagAction.Visibility = x < -Bounds.Width * 0.5 ? Visibility.Collapsed : _flagAction.Visibility;
    }

    // ───────── swipe ─────────

    public void Move(double dx)
    {
        double x = Math.Clamp(_open + dx, -Bounds.Width, Bounds.Width);
        _x.X = x;
        SetActionsVisible(x);
    }

    public void End(double dx, double velocity)
    {
        double x = _open + dx;
        double w = Math.Max(1, Bounds.Width);
        if (x > w * 0.45 || x > 40 && velocity > 1.2) { Animate(0); _w.ToggleDone(_r); return; }
        if (x < -w * 0.6) { Animate(-w); _w.Delete(_r); return; }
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

    // ───────── drag to reorder ─────────

    void WireGrip(Border grip)
    {
        double startY = 0;
        bool dragging = false;
        void Begin(double y)
        {
            startY = y;
            dragging = true;
            ZIndex = 10;
            _front.Effect = new DropShadowEffect { BlurRadius = 18, OffsetX = 0, OffsetY = 4, Opacity = 0.35 };
        }
        void Drag(double y, Point at) { if (!dragging) return; RenderTransform = Reorderable ? new TranslateTransform(0, y - startY) : null; _w.Dragged(_r, at); }
        void Finish(double y, Point at)
        {
            if (!dragging) return;
            dragging = false;
            _front.Effect = null;
            RenderTransform = null;
            ZIndex = 0;
            _w.DragEnded();
            if (!_w.DropOnList(_r, at) && Reorderable) _w.Reorder(_r, StepsTo(y - startY));
        }
        double Y(PointerEventArgs e) => e.GetPosition(Parent as Visual).Y;
        grip.Classes.Add("drags");
        grip.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return; e.Handled = true; e.Pointer.Capture(grip); Begin(Y(e)); };
        grip.PointerMoved += (_, e) => Drag(Y(e), e.GetPosition(_w));
        grip.PointerReleased += (_, e) => { var y = Y(e); if (dragging) e.Handled = true; Finish(y, e.GetPosition(_w)); e.Pointer.Capture(null); };
        grip.PointerCaptureLost += (_, _) => { if (!dragging) return; dragging = false; _front.Effect = null; RenderTransform = null; ZIndex = 0; _w.DragEnded(); };
    }

    /// <summary>How many places to move: counted among the open top-level reminders shown, to the one nearest the drop.</summary>
    int StepsTo(double dy)
    {
        // Called after the drag transform is cleared, so positions are the rows' resting places.
        if (Parent is not Panel panel) return 0;
        var rows = panel.Children.OfType<ReminderRow>().Where(x => x.Reorderable).ToList();
        int me = rows.IndexOf(this);
        if (me < 0) return 0;
        double drop = Bounds.Y + dy + Bounds.Height / 2;
        int best = me;
        double bestDist = double.MaxValue;
        for (int i = 0; i < rows.Count; i++)
        {
            double c = rows[i].Bounds.Y + rows[i].Bounds.Height / 2;
            double dist = Math.Abs(c - drop);
            if (dist < bestDist) { bestDist = dist; best = i; }
        }
        return best - me;
    }

    /// <summary>An open top-level reminder in a list (the ones the handle can move).</summary>
    public bool Reorderable { get; }

    static void OpenUrl(string url)
    {
        url = url.Trim();
        if (!url.Contains("://") && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto") Mac.OpenUrl(u.AbsoluteUri);
    }
}
