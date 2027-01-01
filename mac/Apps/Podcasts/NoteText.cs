namespace Arctolite.UI.Apps.Podcasts;

/// <summary>A paragraph of show notes: plain, bold and italic text with links that can be clicked. Nothing in it loads or opens by itself.</summary>
sealed class NoteText : TextBlock
{
    /// <param name="Tip">Where the link goes (shown while the pointer is on it).</param>
    public sealed record Part(string Text, bool Bold = false, bool Italic = false, string? Tip = null, Action? Click = null);
    protected override Type StyleKeyOverride => typeof(TextBlock);
    readonly List<(int At, int Length, Part Part)> _links = new(); Part? _over, _down;

    public NoteText(IReadOnlyList<Part> parts, IBrush? bullet = null)
    {
        TextWrapping = TextWrapping.Wrap; FontFamily = Skin.UiFont; Inlines = new InlineCollection(); int at = 0;
        if (bullet is not null) { Inlines.Add(new Run("•  ") { Foreground = bullet }); at = 3; }
        foreach (var p in parts)
        {
            var r = new Run(p.Text); if (p.Bold) r.FontWeight = FontWeight.SemiBold; if (p.Italic) r.FontStyle = FontStyle.Italic;
            if (p.Click is not null) { r.TextDecorations = Avalonia.Media.TextDecorations.Underline; _links.Add((at, p.Text.Length, p)); }
            Inlines.Add(r); at += p.Text.Length;
        }
        if (_links.Count > 0) { Background = Brushes.Transparent; AutomationProperties.SetName(this, string.Concat(parts.Select(p => p.Text))); }
    }
    Part? Hit(PointerEventArgs e)
    {
        if (_links.Count == 0) return null; var h = TextLayout.HitTestPoint(e.GetPosition(this)); if (!h.IsInside) return null; int i = h.TextPosition;
        foreach (var (at, n, p) in _links) if (i >= at && i < at + n) return p; return null;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); var p = Hit(e); if (p == _over) return; _over = p; Cursor = p is null ? Cursors.Arrow : Cursors.Hand; this.ToolTip = p?.Tip; }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); _down = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? Hit(e) : null; }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (_down is { } d && Hit(e) == d) { e.Handled = true; d.Click!(); } _down = null; }
    /// <summary>The middle of a link (the checks).</summary>
    internal Point? PlaceOf(string link) { foreach (var (at, n, p) in _links) if (p.Text == link) return TextLayout.HitTestTextPosition(at + n / 2).Center; return null; }
}
