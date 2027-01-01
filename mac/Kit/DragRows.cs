namespace Arctolite.UI;

/// <summary>
/// Moving a row up or down in a stack of rows by its handle (mouse or finger): the row follows, the others make room, and
/// letting go says from where to where. For stacks where every row is in the panel (Up Next, a playlist's order).
/// </summary>
public static class DragRows
{
    /// <summary>A handle for a row (≡). <paramref name="index"/> is the row's place among the panel's rows from <paramref name="first"/> on, <paramref name="count"/> how many can move.</summary>
    public static Control Handle(Panel panel, Control row, int index, int count, Action<int, int> moved, IBrush ink, int first = 0)
    {
        var h = new Border { Width = 36, MinHeight = 36, Background = Brushes.Transparent, Cursor = Cursors.SizeNS, Child = Ui.Icon("sf:line.3.horizontal", 14, ink) }; AutomationProperties.SetName(h, "Drag to move"); h.ToolTip = "Drag to move"; Touch.SetDrags(h, true); h.Classes.Add("drags");
        Point? from = null; int to = index; var shifts = new Dictionary<Control, TranslateTransform>();
        TranslateTransform Of(Control c) { if (!shifts.TryGetValue(c, out var t)) { t = new TranslateTransform(); c.RenderTransform = t; shifts[c] = t; } return t; }
        Control? At(int i) => first + i < panel.Children.Count ? panel.Children[first + i] : null;
        void End(bool ok) { if (from is null) return; from = null; row.ZIndex = 0; row.Opacity = 1; foreach (var c in shifts.Keys) c.RenderTransform = null; shifts.Clear(); if (ok && to != index) moved(index, to); }
        h.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(h).Properties.IsLeftButtonPressed) return; from = e.GetPosition(panel); to = index; row.ZIndex = 5; row.Opacity = 0.85; e.Pointer.Capture(h); e.Handled = true; };
        h.PointerMoved += (_, e) =>
        {
            if (from is not { } f) return; double dy = e.GetPosition(panel).Y - f.Y; Of(row).Y = dy; double mid = row.Bounds.Center.Y + dy; to = index;
            for (int i = 0; i < count; i++) { if (At(i) is not { } c || c == row) continue; double m = c.Bounds.Center.Y; if (i < index && mid < m) to = Math.Min(to, i); if (i > index && mid > m) to = Math.Max(to, i); }
            for (int i = 0; i < count; i++) if (At(i) is { } c && c != row) Of(c).Y = i >= to && i < index ? row.Bounds.Height : i <= to && i > index ? -row.Bounds.Height : 0;
            e.Handled = true;
        };
        h.PointerReleased += (_, e) => { if (from is null) return; e.Handled = true; End(true); e.Pointer.Capture(null); }; h.PointerCaptureLost += (_, _) => End(false); return h;
    }
}
