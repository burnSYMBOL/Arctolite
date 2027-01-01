using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>The notepad's text box: numbers, names, headings and remarks in their own colours, and it knows where each line is.</summary>
sealed class NoteEditor : TextBox
{
    protected override Type StyleKeyOverride => typeof(NoteEditor); // (so the usual text box's frame doesn't come along)
    Shower? _shower;
    /// <summary>The names the sheet knows, coloured where they're used.</summary>
    public IReadOnlyCollection<string> Names { get; private set; } = []; Regex? _names;
    /// <summary>The colours: numbers, names, signs and words like "in", remarks.</summary>
    public (IBrush Number, IBrush Name, IBrush Sign, IBrush Remark) Inks { get; set; } = (Brushes.Orange, Brushes.Teal, Brushes.Gray, Brushes.Gray);
    /// <summary>Raised when the lines may be at other places.</summary>
    public event Action? Moved;

    public NoteEditor()
    {
        AcceptsReturn = true; TextWrapping = TextWrapping.Wrap; Background = Brushes.Transparent; Cursor = Cursors.IBeam; ClipToBounds = false;
        Template = new FuncControlTemplate<NoteEditor>((box, names) =>
        {
            var p = new Shower(this) { Name = "PART_TextPresenter" }; foreach (var (to, from, mode) in new (AvaloniaProperty, AvaloniaProperty, BindingMode)[] { (TextPresenter.TextProperty, TextProperty, BindingMode.TwoWay), (TextPresenter.CaretIndexProperty, CaretIndexProperty, BindingMode.TwoWay), (TextPresenter.SelectionStartProperty, SelectionStartProperty, BindingMode.TwoWay), (TextPresenter.SelectionEndProperty, SelectionEndProperty, BindingMode.TwoWay), (TextPresenter.TextWrappingProperty, TextWrappingProperty, BindingMode.OneWay), (TextPresenter.LineHeightProperty, LineHeightProperty, BindingMode.OneWay), (TextPresenter.SelectionBrushProperty, SelectionBrushProperty, BindingMode.OneWay), (TextPresenter.CaretBrushProperty, CaretBrushProperty, BindingMode.OneWay), (TextPresenter.CaretBlinkIntervalProperty, CaretBlinkIntervalProperty, BindingMode.OneWay) }) if (mode == BindingMode.TwoWay) p[!!to] = this[!!from]; else p[!to] = this[!from];
            names.Register("PART_TextPresenter", p); return new Border { Background = Brushes.Transparent, Padding = Padding, Child = p };
        });
    }
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e) { base.OnApplyTemplate(e); _shower = e.NameScope.Find<Shower>("PART_TextPresenter"); }
    public void SetNames(IEnumerable<string> names) { var l = names.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length).ToArray(); if (l.SequenceEqual(Names)) return; Names = l; _names = l.Length == 0 ? null : new Regex(@"(?<![\p{L}\p{N}_])(" + string.Join('|', l.Select(Regex.Escape)) + @")(?![\p{L}\p{N}_])", RegexOptions.IgnoreCase); _shower?.Again(); }
    public void Recolour() => _shower?.Again();
    /// <summary>The top of each line (as separated by Return) and its height, from the editor's own top.</summary>
    public List<(double Y, double Height)> Lines()
    {
        var l = new List<(double, double)>(); if (_shower is not { } s) return l; var text = Text ?? ""; double y = 0, top = 0, h = 0; bool open = false; var at = s.TranslatePoint(default, this)?.Y ?? 0;
        foreach (var t in s.TextLayout.TextLines) { if (!open) { top = y; h = 0; open = true; } h += t.Height; y += t.Height; int end = t.FirstTextSourceIndex + t.Length; if (t.NewLineLength > 0 || end >= text.Length && t == s.TextLayout.TextLines[^1]) { l.Add((top + at, h)); open = false; } }
        return l;
    }
    /// <summary>The line the cursor is in, from 0.</summary>
    public int LineAt(int index) { var t = Text ?? ""; int n = 0; for (int i = 0; i < Math.Min(index, t.Length); i++) if (t[i] == '\n') n++; return n; }

    static readonly Regex Parts = new(@"(?<remark>//.*$|""[^""\n]*"")|(?<head>^\s*\#.*$)|(?<label>^[^\d:=\n]*\p{L}[^:=\n]*:(?=\s|$))|(?<word>(?<![\p{L}\p{N}_])(in|to|as|of|on|off|per|plus|minus|times|sum|total|subtotal|average|avg|count|median|prev|previous|line\s?\d+|today|tomorrow|yesterday|now|until|since|between|rounded)(?![\p{L}\p{N}_]))|(?<number>(?<![\p{L}_])\d[\d.,:]*(?<![.,:])%?|[$€£¥₹%])|(?<sign>[+\-−×*/÷^=()])", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    sealed class Shower(NoteEditor box) : TextPresenter
    {
        double _room = double.PositiveInfinity;
        public void Again() { InvalidateTextLayout(); InvalidateMeasure(); InvalidateVisual(); }
        protected override Size MeasureOverride(Size a) { _room = a.Width; var s = base.MeasureOverride(a); return s; }
        protected override Size ArrangeOverride(Size f) { _room = f.Width; var s = base.ArrangeOverride(f); Dispatcher.UIThread.Post(() => box.Moved?.Invoke(), DispatcherPriority.Loaded); return s; }
        protected override TextLayout CreateTextLayout()
        {
            var text = Text ?? ""; if (!string.IsNullOrEmpty(PreeditText) || text.Length == 0) return base.CreateTextLayout(); // (a letter being composed: the usual way)
            var face = new Typeface(FontFamily, FontStyle, FontWeight); var bold = new Typeface(FontFamily, FontStyle, FontWeight.Bold); double size = FontSize; var spans = new List<ValueSpan<TextRunProperties>>();
            void Put(int at, int n, IBrush ink, bool heavy = false) { if (n > 0) spans.Add(new(at, n, new GenericTextRunProperties(heavy ? bold : face, size, null, ink, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture))); }
            var names = new List<(int At, int End)>(); if (box._names is { } r) foreach (Match m in r.Matches(text)) names.Add((m.Index, m.Index + m.Length)); int n = 0;
            foreach (Match m in Parts.Matches(text))
            {
                bool whole = m.Groups["remark"].Success || m.Groups["head"].Success; while (n < names.Count && names[n].At < m.Index) { if (names[n].End <= m.Index) Put(names[n].At, names[n].End - names[n].At, box.Inks.Name); n++; }
                if (n < names.Count && names[n].At < m.Index + m.Length) { if (whole) while (n < names.Count && names[n].At < m.Index + m.Length) n++; else { Put(names[n].At, names[n].End - names[n].At, box.Inks.Name); n++; continue; } }
                if (spans.Count > 0 && spans[^1].Start + spans[^1].Length > m.Index) continue;
                if (m.Groups["head"].Success) Put(m.Index, m.Length, Foreground ?? Brushes.White, true); else if (whole || m.Groups["label"].Success) Put(m.Index, m.Length, box.Inks.Remark); else if (m.Groups["number"].Success) Put(m.Index, m.Length, box.Inks.Number); else Put(m.Index, m.Length, box.Inks.Sign);
            }
            for (; n < names.Count; n++) if (spans.Count == 0 || spans[^1].Start + spans[^1].Length <= names[n].At) Put(names[n].At, names[n].End - names[n].At, box.Inks.Name);
            return new TextLayout(text, face, size, Foreground, TextAlignment, TextWrapping, null, null, FlowDirection, double.IsNaN(_room) || _room <= 0 ? double.PositiveInfinity : _room, double.PositiveInfinity, LineHeight, LetterSpacing, 0, null, spans);
        }
    }
}
