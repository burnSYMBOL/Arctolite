using System.Text.RegularExpressions;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Notes look like notes while they're written: headings are large, bold is bold, "- [ ]" is a box to click, and a
/// picture's link shows the picture. The text in the file stays plain Markdown.
/// </summary>
sealed partial class NoteLook
{
    readonly TextArea _area; readonly Style _style; readonly Boxes _boxes; readonly Images _images; bool _on;
    /// <summary>The folder links are seen from. </summary>
    public string? Dir { get; set; }
    public IBrush Soft { get; set; } = Brushes.Gray; public IBrush Ink { get; set; } = Brushes.White; public IBrush Accent { get; set; } = Brushes.SteelBlue; public Func<double> Size { get; init; } = () => 15; public Action<string>? Open { get; init; }
    public NoteLook(TextArea area) { _area = area; _style = new(this); _boxes = new(this); _images = new(this); double wide = 0; area.TextView.SizeChanged += (_, e) => { if (_on && Math.Abs(e.NewSize.Width - wide) > 4) { wide = e.NewSize.Width; area.TextView.Redraw(); } }; }

    public bool Enabled
    {
        get => _on; set
        {
            if (_on == value) return; _on = value; var tv = _area.TextView; if (value) { tv.LineTransformers.Add(_style); tv.ElementGenerators.Add(_boxes); tv.ElementGenerators.Add(_images); } else { tv.LineTransformers.Remove(_style); tv.ElementGenerators.Remove(_boxes); tv.ElementGenerators.Remove(_images); } tv.Redraw();
        }
    }
    /// <summary>The box or picture under the pointer handles the press itself.</summary>
    public static bool Holds(object? source) => source is Visual v && v.GetSelfAndVisualAncestors().TakeWhile(x => x is not TextView).Any(x => x is Control { Tag: "note" });

    // ───────── code blocks ─────────

    ITextSourceVersion? _seen; readonly List<int> _fences = new();
    /// <summary>Whether a line is inside a ``` block (or is one of its ends): shown as it is.</summary>
    internal bool InCode(TextDocument d, int line)
    {
        if (d.TextLength > 2_000_000) return false; if (_seen is null || !_seen.BelongsToSameDocumentAs(d.Version) || _seen.CompareAge(d.Version) != 0)
        {
            _seen = d.Version; int was = _fences.Count; _fences.Clear(); foreach (var l in d.Lines) { int i = l.Offset, end = l.EndOffset; while (i < end && d.GetCharAt(i) is ' ' or '\t') i++; if (i + 2 < end && d.GetCharAt(i) is '`' or '~' && d.GetCharAt(i + 1) == d.GetCharAt(i) && d.GetCharAt(i + 2) == d.GetCharAt(i)) _fences.Add(l.LineNumber); } if (was != _fences.Count) Dispatcher.UIThread.Post(() => _area.TextView.Redraw());
        }
        int n = _fences.BinarySearch(line); if (n >= 0) return true; return (~n & 1) == 1;
    }

    // ───────── letters ─────────

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s")] internal static partial Regex Heading();
    [GeneratedRegex(@"^(\s*)([-*+])\s+\[([ xX])\]\s")] internal static partial Regex Task();
    [GeneratedRegex(@"(?<!\\)(\*\*|__)(?=\S)(.+?)(?<=\S)\1")] private static partial Regex Bold();
    [GeneratedRegex(@"(?<![\\*\w])\*(?![\s*])([^*\n]+?)(?<![\s*])\*(?![*\w])|(?<![\\_\w])_(?![\s_])([^_\n]+?)(?<![\s_])_(?![_\w])")] private static partial Regex Italic();
    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~")] private static partial Regex Strike();
    [GeneratedRegex("`[^`\n]+`")] private static partial Regex Code();
    static readonly double[] Sizes = [1.7, 1.4, 1.2, 1.08, 1, 1];

    sealed class Style(NoteLook me) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length is 0 or > 5000) return; var d = CurrentContext.Document; if (me.InCode(d, line.LineNumber)) return; var s = d.GetText(line); int o = line.Offset;
            void Face(int from, int len, FontWeight? w = null, FontStyle? st = null, TextDecorationCollection? deco = null, IBrush? ink = null, FontFamily? family = null) => ChangeLinePart(o + from, o + from + len, e => { var p = e.TextRunProperties; if (w is not null || st is not null || family is not null) { var t = p.Typeface; p.SetTypeface(new Typeface(family ?? t.FontFamily, st ?? t.Style, w ?? t.Weight)); } if (deco is not null) p.SetTextDecorations(deco); if (ink is not null) p.SetForegroundBrush(ink); });
            if (Heading().Match(s) is { Success: true } h) { double size = me.Size() * Sizes[h.Groups[1].Length - 1]; ChangeLinePart(o, line.EndOffset, e => { e.TextRunProperties.SetFontRenderingEmSize(size); var t = e.TextRunProperties.Typeface; e.TextRunProperties.SetTypeface(new Typeface(t.FontFamily, t.Style, FontWeight.Bold)); e.TextRunProperties.SetForegroundBrush(me.Ink); }); Face(0, h.Length, ink: me.Soft); }
            if (s.IndexOfAny(['*', '_', '~', '`']) >= 0)
            {
                var code = Code().Matches(s); bool Free(Match m) => !code.Any(c => c.Index < m.Index + m.Length && m.Index < c.Index + c.Length); foreach (Match m in code) Face(m.Index, m.Length, family: Skin.MonoFont);
                foreach (Match m in Bold().Matches(s)) if (Free(m)) { Face(m.Index, m.Length, w: FontWeight.Bold); Face(m.Index, 2, ink: me.Soft); Face(m.Index + m.Length - 2, 2, ink: me.Soft); } foreach (Match m in Italic().Matches(s)) if (Free(m)) { Face(m.Index, m.Length, st: FontStyle.Italic); Face(m.Index, 1, ink: me.Soft); Face(m.Index + m.Length - 1, 1, ink: me.Soft); } foreach (Match m in Strike().Matches(s)) if (Free(m)) Face(m.Index, m.Length, deco: TextDecorations.Strikethrough);
            }
            if (s.Contains("[[")) foreach (var l in NoteLinks.Of(s)) { Face(l.Start, l.Length, ink: Skin.AccentInk); Face(l.Start + 2, l.Length - 4, deco: TextDecorations.Underline); Face(l.Start, 2, ink: me.Soft); Face(l.Start + l.Length - 2, 2, ink: me.Soft); }
            if (Task().Match(s) is { Success: true } k && k.Groups[3].Value != " " && line.Length > k.Length) Face(k.Length, line.Length - k.Length, deco: TextDecorations.Strikethrough, ink: me.Soft);
        }
    }

    // ───────── boxes ─────────

    sealed class Boxes(NoteLook me) : VisualLineElementGenerator
    {
        (int Line, int At) _next = (-1, -1);
        public override int GetFirstInterestedOffset(int start)
        {
            var d = CurrentContext.Document; var line = d.GetLineByOffset(start); int end = CurrentContext.VisualLine.LastDocumentLine.EndOffset; for (; line is not null && line.Offset <= end; line = line.NextLine) { if (line.Length is > 5 and < 20_000 && Task().Match(d.GetText(line.Offset, Math.Min(line.Length, 200))) is { Success: true } m && !me.InCode(d, line.LineNumber)) { int at = line.Offset + m.Groups[3].Index - 1; if (at >= start) { _next = (line.LineNumber, at); return at; } } } return -1;
        }
        public override VisualLineElement? ConstructElement(int offset)
        {
            if (_next.At != offset) return null; var d = CurrentContext.Document; bool done = d.GetCharAt(offset + 1) != ' '; double size = Math.Round(me.Size() * 1.2); var tick = Ui.Icon(done ? "sf:checkmark" : "", size * 0.6, Brushes.White); var box = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3), BorderThickness = new Thickness(done ? 0 : 1.6), BorderBrush = me.Soft, Background = done ? me.Accent : Brushes.Transparent, Child = tick, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            // A finger's worth of room around the box, without pushing the lines apart.
            var hit = new Border { Tag = "note", Child = box, Background = Brushes.Transparent, Width = Math.Max(size + 6, 28), Height = size + 2, Cursor = Cursors.Hand }; AutomationProperties.SetName(hit, done ? "Done: click to undo" : "Not done: click when done"); var line = d.CreateAnchor(offset + 1); hit.PointerPressed += (_, e) => { if (e.GetCurrentPoint(hit).Properties.IsLeftButtonPressed) e.Handled = true; };
            hit.PointerReleased += (_, e) => { if (e.InitialPressMouseButton != MouseButton.Left || line.IsDeleted || me._area.IsReadOnly()) return; e.Handled = true; Flip(d, line.Offset); }; return new InlineObjectElement(3, hit);
        }
    }
    /// <summary>Ticks or unticks the box whose middle character is there.</summary>
    internal static void Flip(TextDocument d, int at) { if (at > 0 && at < d.TextLength - 1 && d.GetCharAt(at - 1) == '[' && d.GetCharAt(at + 1) == ']') d.Replace(at, 1, d.GetCharAt(at) == ' ' ? "x" : " "); }

    // ───────── pictures ─────────

    sealed class Images(NoteLook me) : VisualLineElementGenerator
    {
        NoteLink? _next; int _at = -1;
        public override int GetFirstInterestedOffset(int start)
        {
            if (me.Dir is null) return -1; var d = CurrentContext.Document; int end = CurrentContext.VisualLine.LastDocumentLine.EndOffset; if (end - start is <= 4 or > 20_000) return -1; var s = d.GetText(start, end - start); int i = s.IndexOf("![", StringComparison.Ordinal); if (i < 0 || me.InCode(d, d.GetLineByOffset(start).LineNumber)) return -1;
            foreach (var l in NotePictures.Links(s)) if (l.Picture && NotePictures.Resolve(me.Dir, l.Target) is not null) { _next = l; _at = start + l.Start; return _at; } return -1;
        }
        public override VisualLineElement? ConstructElement(int offset)
        {
            if (_at != offset || _next is not { } l || NotePictures.Resolve(me.Dir, l.Target) is not { } file) return null; var tv = me._area.TextView; var d = CurrentContext.Document; double most = Math.Max(120, tv.Bounds.Width > 0 ? tv.Bounds.Width - 24 : 500); var at = d.CreateAnchor(offset);
            var b = NotePictures.Get(file, () => { if (!at.IsDeleted && tv.Document == d) tv.Redraw(d.GetLineByOffset(at.Offset)); }); Control c; if (b is not null) { double k = Math.Min(1, Math.Min(Math.Min(most, 640) / b.Size.Width, 420 / b.Size.Height)); c = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Width = b.Size.Width * k, Height = b.Size.Height * k, Child = new Image { Source = b, Stretch = Stretch.Fill } }; } else { bool bad = NotePictures.Failed(file); var t = Ui.Text(bad ? l.Name.Length > 0 ? l.Name : "Picture" : "", 13, me.Soft); t.HorizontalAlignment = HorizontalAlignment.Center; c = new Border { CornerRadius = new CornerRadius(8), Width = 160, Height = 90, BorderBrush = me.Soft, BorderThickness = new Thickness(1), Child = t }; }
            var hold = new Border { Tag = "note", Child = c, Background = Brushes.Transparent, Padding = new Thickness(0, 3), Cursor = Cursors.Hand }; AutomationProperties.SetName(hold, "Picture " + l.Name); hold.ToolTip = "Double-click to open"; hold.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(hold).Properties.IsLeftButtonPressed || at.IsDeleted) return; e.Handled = true; if (e.ClickCount == 2) { me.Open?.Invoke(file); return; } me._area.Focus(); me._area.Caret.Offset = at.Offset + l.Length; me._area.Selection = Selection.Create(me._area, at.Offset, at.Offset + l.Length); }; return new InlineObjectElement(l.Length, hold);
        }
    }
    /// <summary>The box or picture that ends (or begins) at the cursor: Backspace and Delete take it whole.</summary>
    public (int From, int To)? Whole(TextDocument d, int at, bool back)
    {
        if (!_on) return null; var line = d.GetLineByOffset(at); var s = d.GetText(line); int c = at - line.Offset; if (me_Code(d, line.LineNumber)) return null; foreach (var l in NotePictures.Links(s)) if (l.Picture && (back ? c == l.Start + l.Length : c == l.Start) && NotePictures.Resolve(Dir, l.Target) is not null) return (line.Offset + l.Start, line.Offset + l.Start + l.Length);
        // Behind a box: the whole "- [ ] " goes, and it's an ordinary line again.
        if (back && Task().Match(s) is { Success: true } m && c >= m.Groups[2].Index + 1 && c <= m.Length) return (line.Offset + m.Groups[2].Index, line.Offset + m.Length); return null;
    }
    bool me_Code(TextDocument d, int line) => InCode(d, line);
}
static class NoteAreas { public static bool IsReadOnly(this TextArea a) => a.ReadOnlySectionProvider is { } r && !r.CanInsert(0); }
