using Avalonia.Input.TextInput;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// All the cursors, and text that an input method is still composing (Japanese, Chinese, dead keys, dictation). In place of
/// the editor's own cursor, whose timer never stops: this one blinks for a few seconds after a key or click and then
/// stands still, so a quiet window draws nothing.
/// </summary>
sealed class EditorCaret : Control
{
    readonly TextArea _area; readonly MultiCaret _multi; readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(530) };
    bool _on = true; int _left; string _composing = ""; int _composingAt;
    public Brush Fill { get; set; } = Brushes.White; public Brush Page { get; set; } = Brushes.Black; public Brush Ink { get; set; } = Brushes.White;
    public Func<Typeface> Face { get; set; } = () => Typeface.Default; public Func<double> Size { get; set; } = () => 15;
    /// <summary>The input method has unfinished text: keys are its business.</summary>
    public bool Composing => _composing.Length > 0;
    internal bool Blinking => _blink.IsEnabled;

    public EditorCaret(TextArea area, MultiCaret multi)
    {
        _area = area; _multi = multi; IsHitTestVisible = false; Focusable = false; _area.Caret.CaretBrush = Brushes.Transparent;
        _area.TextView.InsertLayer(this, KnownLayer.Caret, LayerInsertionPosition.Above); var client = new Client(this);
        _area.AddHandler(InputElement.TextInputMethodClientRequestedEvent, (_, e) => e.Client = client);
        _blink.Tick += (_, _) => { if (--_left <= 0) { _blink.Stop(); _on = true; } else _on = !_on; InvalidateVisual(); };
        _area.Caret.PositionChanged += (_, _) => { Wake(); client.Moved(); }; _multi.Changed += Wake; _area.SelectionChanged += (_, _) => InvalidateVisual();
        _area.TextView.VisualLinesChanged += (_, _) => InvalidateVisual(); _area.TextView.ScrollOffsetChanged += (_, _) => InvalidateVisual();
        _area.GotFocus += (_, _) => { Dispatcher.UIThread.Post(_area.Caret.Hide, DispatcherPriority.Background); Wake(); }; _area.LostFocus += (_, _) => { Compose("", 0); Still(); };
    }
    /// <summary>Blinks for a while (a key, a click, the window came to the front).</summary>
    public void Wake() { _on = true; _left = 15; if (_area.IsFocused && TopLevel.GetTopLevel(this) is Window { IsActive: true } && !MacApp.Headless) { _blink.Stop(); _blink.Start(); } InvalidateVisual(); }
    /// <summary>Stands still (the window went behind others).</summary>
    public void Still() { _blink.Stop(); _on = true; InvalidateVisual(); }

    void Compose(string text, int at) { if (_composing == text && _composingAt == at) return; _composing = text; _composingAt = Math.Clamp(at, 0, text.Length); Wake(); }

    Rect Spot(int offset)
    {
        var v = _area.TextView; var p = new AvaloniaEdit.TextViewPosition(v.Document.GetLocation(offset)); var top = v.GetVisualPosition(p, VisualYPosition.LineTop) - v.ScrollOffset; var bottom = v.GetVisualPosition(p, VisualYPosition.LineBottom) - v.ScrollOffset;
        return new Rect(Math.Round(top.X), top.Y, 2, Math.Max(1, bottom.Y - top.Y));
    }
    internal Rect Main() { if (!_area.TextView.VisualLinesValid) return default; var r = _area.Caret.CalculateCaretRectangle(); return r.Height <= 0 ? default : new Rect(r.X - _area.TextView.ScrollOffset.X, r.Y - _area.TextView.ScrollOffset.Y, 2, r.Height); }

    public override void Render(DrawingContext dc)
    {
        var v = _area.TextView; if (v.Document is null || !v.VisualLinesValid || v.VisualLines.Count == 0) return; bool focus = _area.IsFocused; var main = Main();
        if (_composing.Length > 0)
        {
            using var l = new TextLayout(_composing, Face(), Size(), Ink); dc.DrawRectangle(Page, null, new Rect(main.X, main.Y, l.WidthIncludingTrailingWhitespace + 2, main.Height)); l.Draw(dc, new Point(main.X, main.Y + (main.Height - l.Height) / 2));
            dc.DrawRectangle(Ink, null, new Rect(main.X, main.Bottom - 2, l.WidthIncludingTrailingWhitespace, 1.2)); dc.DrawRectangle(Fill, null, new Rect(main.X + l.HitTestTextPosition(_composingAt).X, main.Y, 2, main.Height)); return;
        }
        if (!_on || (!focus && !_multi.Active)) return;
        int first = v.VisualLines[0].FirstDocumentLine.Offset, last = v.VisualLines[^1].LastDocumentLine.EndOffset; if (focus && _area.Caret.Offset >= first && _area.Caret.Offset <= last && main.Height > 0) dc.DrawRectangle(Fill, null, main);
        foreach (var o in _multi.Carets) if (o >= first && o <= last && o <= v.Document.TextLength) dc.DrawRectangle(Fill, null, Spot(o));
    }

    /// <summary>What macOS' input methods, the accents that come with a held key, and the emoji viewer talk to.</summary>
    sealed class Client(EditorCaret c) : TextInputMethodClient
    {
        TextArea A => c._area;
        public void Moved() { RaiseCursorRectangleChanged(); RaiseSurroundingTextChanged(); RaiseSelectionChanged(); }
        public override Visual TextViewVisual => c;
        public override Rect CursorRectangle => c.Main();
        public override bool SupportsPreedit => true;
        public override bool SupportsSurroundingText => true;
        public override void SetPreeditText(string? text) => c.Compose(text ?? "", text?.Length ?? 0);
        public override void SetPreeditText(string? text, int? at) => c.Compose(text ?? "", at ?? text?.Length ?? 0);
        // The line the cursor is on, at most a thousand characters of it.
        (int From, int To) Part() { if (A.Document is not { } d) return default; int at = A.Caret.Offset; var l = d.GetLineByOffset(at); return (Math.Max(l.Offset, at - 500), Math.Min(l.EndOffset, at + 500)); }
        public override string SurroundingText { get { var (a, b) = Part(); return b > a ? A.Document.GetText(a, b - a) : ""; } }
        public override TextSelection Selection
        {
            get { var (a, b) = Part(); int at = A.Caret.Offset, from = at; if (!A.Selection.IsEmpty && A.Selection.SurroundingSegment is { } g) from = at == g.Offset ? g.EndOffset : g.Offset; return new(Math.Clamp(from, a, b) - a, Math.Clamp(at, a, b) - a); }
            set { var (a, b) = Part(); int s = Math.Clamp(a + value.Start, a, b), e = Math.Clamp(a + value.End, a, b); A.Caret.Offset = e; A.Selection = AvaloniaEdit.Editing.Selection.Create(A, s, e); }
        }
    }
}
