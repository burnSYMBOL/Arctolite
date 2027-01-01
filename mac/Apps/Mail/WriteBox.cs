using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI.Apps.Notes;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// The box a message is written in: Notes' editor (macOS' text keys, accents and input methods, spell check) with bold,
/// italic, underline, links, quotes and lists on top. How each letter looks is kept beside the text, one entry per letter,
/// and is part of undo.
/// </summary>
sealed class WriteBox : Border
{
    readonly TextEditor _ed = new() { WordWrap = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14, 12) };
    readonly TextArea _area; readonly MultiCaret _multi; readonly EditorCaret _caret; readonly SpellingUnderliner _spell; readonly AppWindow _w;
    /// <summary>Per letter: the ink in the low eight bits, then the colour (4), the size (3), and the number of its link above.</summary>
    const int LinkAt = 15; const uint Looked = (1u << LinkAt) - 1; readonly List<uint> _ink = new(); readonly List<string> _links = [""]; uint? _next; bool _loading; bool _rich;
    public event Action? Changed, StyleChanged;
    internal TextEditor Editor => _ed;
    TextDocument Doc => _ed.Document;

    public WriteBox(AppWindow w, bool rich)
    {
        _w = w; _rich = rich; EditorLook.Ensure(); CornerRadius = new CornerRadius(14); ClipToBounds = true; Child = _ed; _ed.FontFamily = Skin.UiFont; _ed.FontSize = Skin.Fs(15); _area = _ed.TextArea; _area.Template = EditorLook.Template; AutomationProperties.SetName(_area, "Message");
        var o = _ed.Options; o.EnableHyperlinks = o.EnableEmailHyperlinks = o.EnableRectangularSelection = o.CutCopyWholeLine = false; o.EnableTextDragDrop = o.InheritWordWrapIndentation = true; _area.SelectionCornerRadius = 2; _area.SelectionBorder = null; _area.IndentationStrategy = null!;
        _multi = new(_area); _caret = new(_area, _multi) { Face = () => new Typeface(_ed.FontFamily), Size = () => _ed.FontSize }; var tv = _area.TextView; _spell = new(tv, () => _area.IsFocused ? _ed.CaretOffset : -1); tv.BackgroundRenderers.Add(_spell); tv.BackgroundRenderers.Add(new QuoteBars(this)); tv.LineTransformers.Add(new Painter(this)); tv.ElementGenerators.Add(new Pictures(this)); _spell.Enabled = true;
        _ed.Document = new TextDocument(); Hook(); _area.Caret.PositionChanged += (_, _) => { if (!_typing) _next = null; StyleChanged?.Invoke(); }; _area.SelectionChanged += (_, _) => StyleChanged?.Invoke(); _area.TextEntering += (_, _) => _typing = true; _area.TextEntered += (_, _) => _typing = false;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel); _area.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel); _area.AddHandler(PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; EditMenu(); } }, RoutingStrategies.Tunnel);
        w.Activated += (_, _) => _caret.Wake(); w.Deactivated += (_, _) => _caret.Still(); w.LookChanged += Recolor; Recolor();
    }
    bool _typing;
    void Recolor()
    {
        var p = _w.P; Background = p.Card; _ed.Background = p.Card; _ed.Foreground = p.Text; _caret.Fill = p.Text; _caret.Ink = p.Text; _caret.Page = p.Card; _area.SelectionBrush = new SolidColorBrush(p.IsLight ? Color.FromArgb(0x55, 0x3A, 0x8E, 0xF5) : Color.FromArgb(0x77, 0x3A, 0x8E, 0xF5)); _area.SelectionForeground = null; _area.TextView.Redraw();
    }

    // ───────── the text and its looks ─────────

    /// <summary>What's written, with its looks (without them in a plain-text message).</summary>
    public RichText Value
    {
        get { var t = Doc.Text; if (!_rich) return RichText.Plain(t); var runs = new List<RichRun>(); for (int i = 0; i < _ink.Count;) { int j = i + 1; while (j < _ink.Count && _ink[j] == _ink[i]) j++; runs.Add(new(j - i, (Ink)(byte)_ink[i], _ink[i] >> LinkAt is var l and > 0 ? _links[(int)l] : null, (byte)(_ink[i] >> 8 & 15), (byte)(_ink[i] >> 12 & 7))); i = j; } return new(t, runs); }
        set
        {
            _loading = true; _ink.Clear(); _links.RemoveRange(1, _links.Count - 1); var text = value.Text.Replace("\r\n", "\n").Replace('\r', '\n'); if (text.Length != value.Text.Length) value = RichText.Plain(text);
            Doc.Text = text; _ink.Clear(); if (_rich) foreach (var r in value.Runs) _ink.AddRange(Enumerable.Repeat(Code(r.Ink, r.Link, r.Color, r.Size), r.Length)); while (_ink.Count < text.Length) _ink.Add(0); if (_ink.Count > text.Length) _ink.RemoveRange(text.Length, _ink.Count - text.Length);
            Doc.UndoStack.ClearAll(); _loading = false; _ed.CaretOffset = 0; _area.TextView.Redraw();
        }
    }
    public string PlainText => Doc.Text;
    uint Code(Ink ink, string? link, byte color = 0, byte size = 0) { int l = 0; uint look = (uint)ink | (uint)(color & 15) << 8 | (uint)(size & 7) << 12; if (link is { Length: > 0 }) { l = _links.IndexOf(link); if (l < 0) { if (_links.Count >= 4000) return look; l = _links.Count; _links.Add(link); } } return look | (uint)l << LinkAt; }

    void Hook()
    {
        Doc.Changing += (_, e) =>
        {
            if (_loading || !Doc.UndoStack.AcceptChanges || e.RemovalLength == 0) return; // while undoing, the looks come from the entries below
            int at = e.Offset; var old = _ink.GetRange(at, Math.Min(e.RemovalLength, _ink.Count - at)); Doc.UndoStack.Push(new Looks(this, at, old, null));
        };
        Doc.Changed += (_, e) =>
        {
            if (_loading) return; uint like = _next ?? (e.Offset > 0 && Doc.GetCharAt(e.Offset - 1) != '\n' && e.Offset <= _ink.Count ? _ink[e.Offset - 1] : e.Offset + e.RemovalLength < _ink.Count ? _ink[e.Offset + e.RemovalLength] & (uint)Ink.Quote : 0u); if (_next is null) like &= Looked; // (typing after a link isn't a link)
            if (e.RemovalLength > 0) _ink.RemoveRange(e.Offset, Math.Min(e.RemovalLength, _ink.Count - e.Offset)); if (e.InsertionLength > 0) { _ink.InsertRange(e.Offset, Enumerable.Repeat(like, e.InsertionLength)); if (Doc.UndoStack.AcceptChanges) Doc.UndoStack.Push(new Looks(this, e.Offset, null, _ink.GetRange(e.Offset, e.InsertionLength))); }
        };
        Doc.TextChanged += (_, _) => { if (!_loading) Changed?.Invoke(); };
    }
    /// <summary>One step of undo: how these letters looked before, and after.</summary>
    sealed class Looks(WriteBox b, int at, List<uint>? before, List<uint>? after) : IUndoableOperation
    {
        void Set(List<uint>? v) { if (v is null) return; for (int i = 0; i < v.Count && at + i < b._ink.Count; i++) b._ink[at + i] = v[i]; b._area.TextView.Redraw(at, v.Count); b.Changed?.Invoke(); }
        public void Undo() => Set(before); public void Redo() => Set(after);
    }

    (int From, int To) Chosen() { if (_area.Selection.IsEmpty || _area.Selection.SurroundingSegment is not { } g) return (_ed.CaretOffset, _ed.CaretOffset); return (g.Offset, g.EndOffset); }
    void Paint(int from, int to, Func<uint, uint> how)
    {
        if (to > _ink.Count) to = _ink.Count; if (to <= from) return; var old = _ink.GetRange(from, to - from); var now = old.Select(how).ToList(); if (old.SequenceEqual(now)) return; for (int i = 0; i < now.Count; i++) _ink[from + i] = now[i]; Doc.UndoStack.Push(new Looks(this, from, old, now)); _area.TextView.Redraw(); Changed?.Invoke();
    }
    uint At(int a) => _next ?? (a > 0 && a <= _ink.Count && Doc.GetCharAt(a - 1) != '\n' ? _ink[a - 1] : a < _ink.Count ? _ink[a] : 0u);
    /// <summary>What's on at the cursor, or everywhere in the selection.</summary>
    public Ink Now { get { var (a, b) = Chosen(); if (a == b) return (Ink)(byte)At(a); uint all = 255; for (int i = a; i < b && i < _ink.Count; i++) if (Doc.GetCharAt(i) != '\n') all &= _ink[i]; return (Ink)(byte)all; } }
    public void Toggle(Ink what)
    {
        if (!_rich) return; var (a, b) = Chosen(); bool on = Now.HasFlag(what); if (a == b) { uint now = At(a) & Looked; _next = on ? now & ~(uint)what : now | (uint)what; } else Paint(a, b, c => on ? c & ~(uint)what : c | (uint)what); StyleChanged?.Invoke(); _area.Focus();
    }
    /// <summary>The colour and size at the cursor or the start of the selection.</summary>
    public (byte Color, byte Size) Style { get { var (a, b) = Chosen(); var c = a == b ? At(a) : a < _ink.Count ? _ink[a] : 0; return ((byte)(c >> 8 & 15), (byte)(c >> 12 & 7)); } }
    public void SetColor(byte color) => Look(15u << 8, (uint)color << 8); public void SetSize(byte size) => Look(7u << 12, (uint)size << 12);
    void Look(uint mask, uint put) { if (!_rich) return; var (a, b) = Chosen(); if (a == b) _next = At(a) & Looked & ~mask | put; else Paint(a, b, c => c & ~mask | put); StyleChanged?.Invoke(); _area.Focus(); }
    /// <summary>Puts text with its looks (or a picture) at the cursor, in place of what's selected.</summary>
    public void Insert(RichText t)
    {
        var (a, b) = Chosen(); _area.ClearSelection(); if (!_rich) { Doc.Replace(a, b - a, t.Text.Replace(RichText.Picture.ToString(), "")); _ed.CaretOffset = a + t.Text.Length; return; }
        using (Doc.RunUpdate()) { Doc.Replace(a, b - a, t.Text); int at = a; foreach (var r in t.Runs) { var code = Code(r.Ink, r.Link, r.Color, r.Size); Paint(at, at + r.Length, _ => code); at += r.Length; } } _ed.CaretOffset = a + t.Text.Length; _next = null; _area.Caret.BringCaretToView(); _area.Focus();
    }
    /// <summary>The picture a name in the text stands for.</summary>
    public Func<string, IImage?>? PictureOf { get; set; }
    /// <summary>A picture on the clipboard: false when the box should paste text instead.</summary>
    public Func<Avalonia.Input.Platform.IClipboard, Task<bool>>? PastePicture { get; set; }
    /// <summary>Plain letters again; quoted lines stop being quotes, list marks go.</summary>
    public void Clear()
    {
        if (!_rich) return; var (a, b) = Chosen(); if (a == b) { var l = Doc.GetLineByOffset(a); a = l.Offset; b = l.EndOffset; } using (Doc.RunUpdate()) { Paint(a, Math.Min(_ink.Count, b + 1), _ => 0); foreach (var l in Rows(a, b)) if (Mark(l) is var n and > 0) Doc.Remove(l.Offset, n); } _next = null; StyleChanged?.Invoke(); _area.Focus();
    }
    public (string Text, string? Link) LinkHere() { var (a, b) = Chosen(); return (a == b ? "" : Doc.GetText(a, b - a), a < _ink.Count && _ink[a] >> LinkAt is var l and > 0 && _links[(int)l] is { } u && !u.StartsWith("pic:", StringComparison.Ordinal) ? u : null); }
    public void SetLink(string url)
    {
        var (a, b) = Chosen(); using (Doc.RunUpdate()) { if (a == b) { Doc.Insert(a, url); b = a + url.Length; } Paint(a, b, c => c & Looked | Code(Ink.None, url)); } _area.ClearSelection(); _ed.CaretOffset = b; _next = null; _area.Focus();
    }

    // ───────── lists ─────────

    List<DocumentLine> Rows(int a, int b) { var l = new List<DocumentLine>(); for (var x = Doc.GetLineByOffset(a); x is not null && (x.Offset < b || x.Offset <= a); x = x.NextLine) l.Add(x); return l; }
    int Mark(DocumentLine l) { var t = Doc.GetText(l.Offset, Math.Min(8, l.Length)); return t.StartsWith("• ", StringComparison.Ordinal) ? 2 : RichText.Number().Match(t).Length; }
    public void List(bool numbers)
    {
        var (a, b) = Chosen(); var rows = Rows(a, b); bool Has(DocumentLine l) => Mark(l) is var n and > 0 && (Doc.GetCharAt(l.Offset) == '•') != numbers; bool off = rows.All(Has); int i = 1;
        using (Doc.RunUpdate()) foreach (var l in rows) { int n = Mark(l); if (off) { Doc.Remove(l.Offset, n); continue; } if (rows.Count > 1 && l.Length == 0) continue; Doc.Replace(l.Offset, n, numbers ? $"{i++}. " : "• "); }
        _area.Focus(); StyleChanged?.Invoke();
    }
    /// <summary>Return in a list goes on with it; on an empty entry it ends it.</summary>
    bool ListReturn()
    {
        if (!_rich || !_area.Selection.IsEmpty) return false; int c = _ed.CaretOffset; var l = Doc.GetLineByOffset(c); int n = Mark(l); if (n == 0 || c < l.Offset + n) return false; if (l.Length == n) { Doc.Remove(l.Offset, n); return true; }
        var m = RichText.Number().Match(Doc.GetText(l)); var next = m.Success ? $"{int.Parse(m.Groups[1].Value) + 1}. " : "• "; Doc.Insert(c, "\n" + next); _ed.CaretOffset = c + 1 + next.Length; _area.Caret.BringCaretToView(); return true;
    }

    // ───────── keys, as in any Mac text field ─────────

    void OnKey(object? s, KeyEventArgs e)
    {
        if (e.Handled || _caret.Composing || !_area.IsFocused) return; var k = e.Key; var m = e.KeyModifiers; bool shift = m.HasFlag(KeyModifiers.Shift), alt = m.HasFlag(KeyModifiers.Alt); void Run(Action a) { e.Handled = true; a(); }
        switch (m & ~KeyModifiers.Shift)
        {
            case KeyModifiers.Meta:
                switch (k)
                {
                    case Key.B when !shift: Run(() => Toggle(Ink.Bold)); return; case Key.I when !shift: Run(() => Toggle(Ink.Italic)); return; case Key.U when !shift: Run(() => Toggle(Ink.Underline)); return; case Key.Z: Run(() => { if (shift) Doc.UndoStack.Redo(); else Doc.UndoStack.Undo(); }); return;
                    case Key.A when !shift: Run(_ed.SelectAll); return; case Key.C when !shift: Run(() => Copy(false)); return; case Key.X when !shift: Run(() => Copy(true)); return; case Key.V: Run(() => _ = Paste()); return;
                    case Key.Left: Run(() => Move(To.LineStart, shift)); return; case Key.Right: Run(() => Move(To.LineEnd, shift)); return; case Key.Up: Run(() => Put(0, shift)); return; case Key.Down: Run(() => Put(Doc.TextLength, shift)); return; case Key.Back: Run(() => Delete(To.ParagraphStart)); return; case Key.Delete: Run(() => Delete(To.ParagraphEnd)); return;
                }
                return;
            case KeyModifiers.Control:
                switch (k) { case Key.A: Run(() => Move(To.ParagraphStart, shift)); return; case Key.E: Run(() => Move(To.ParagraphEnd, shift)); return; case Key.B: Run(() => Move(To.Left, shift)); return; case Key.F: Run(() => Move(To.Right, shift)); return; case Key.P: Run(() => Move(To.Up, shift)); return; case Key.N: Run(() => Move(To.Down, shift)); return; case Key.H: Run(() => Delete(To.Left)); return; case Key.D: Run(() => Delete(To.Right)); return; case Key.K: Run(() => Delete(To.ParagraphEnd)); return; } return;
            case KeyModifiers.Alt or KeyModifiers.None:
                switch (k)
                {
                    case Key.Left: Run(() => Move(alt ? To.WordLeft : To.Left, shift)); return; case Key.Right: Run(() => Move(alt ? To.WordRight : To.Right, shift)); return; case Key.Up: Run(() => Move(alt ? To.ParagraphStart : To.Up, shift)); return; case Key.Down: Run(() => Move(alt ? To.ParagraphEnd : To.Down, shift)); return;
                    case Key.Home: Run(() => Move(To.LineStart, shift)); return; case Key.End: Run(() => Move(To.LineEnd, shift)); return; case Key.Back: Run(() => Delete(alt ? To.WordLeft : To.Left)); return; case Key.Delete: Run(() => Delete(alt ? To.WordRight : To.Right)); return; case Key.Enter when !alt && !shift: if (ListReturn()) e.Handled = true; return;
                    case Key.Tab when shift: Run(() => TabBack?.Invoke()); return;
                }
                return;
        }
    }
    public event Action? TabBack;
    void Move(To to, bool select)
    {
        var c = to switch { To.Up => select ? EditingCommands.SelectUpByLine : EditingCommands.MoveUpByLine, To.Down => select ? EditingCommands.SelectDownByLine : EditingCommands.MoveDownByLine, To.LineStart => select ? EditingCommands.SelectToLineStart : EditingCommands.MoveToLineStart, To.LineEnd => select ? EditingCommands.SelectToLineEnd : EditingCommands.MoveToLineEnd, _ => null };
        if (c is not null) { if (!select && !_area.Selection.IsEmpty && to is To.Up or To.Down) { var (x, y) = Chosen(); _area.ClearSelection(); _ed.CaretOffset = to == To.Up ? x : y; } int was = _ed.CaretOffset; c.Execute(null, _area); if (_ed.CaretOffset == was && to is To.Up or To.Down) Put(to == To.Up ? 0 : Doc.TextLength, select); return; }
        if (!select && !_area.Selection.IsEmpty && to is To.Left or To.Right) { var (x, y) = Chosen(); Put(to == To.Left ? x : y, false); return; } Put(_multi.Target(_ed.CaretOffset, to), select);
    }
    void Put(int at, bool select) { int now = _ed.CaretOffset, from = now; if (select && !_area.Selection.IsEmpty) { var (x, y) = Chosen(); from = now == x ? y : x; } _area.Caret.Offset = at; _area.Caret.DesiredXPos = double.NaN; _area.Selection = Selection.Create(_area, select ? from : at, at); _area.Caret.BringCaretToView(); }
    void Delete(To to)
    {
        if (!_area.Selection.IsEmpty) { _area.Selection.ReplaceSelectionWithText(""); return; } int c = _ed.CaretOffset, t = _multi.Target(c, to); if (t == c && to == To.ParagraphEnd) t = _multi.Target(c, To.Right); if (t == c && to == To.ParagraphStart) t = _multi.Target(c, To.Left); if (t == c) return;
        if (to == To.Left) { var l = Doc.GetLineByOffset(c); if (_rich && Mark(l) is var n and > 0 && c == l.Offset + n) t = l.Offset; } Doc.Remove(Math.Min(c, t), Math.Abs(c - t)); _area.Caret.BringCaretToView();
    }
    void Copy(bool cut) { var (a, b) = Chosen(); if (a == b) return; if (TopLevel.GetTopLevel(this)?.Clipboard is { } c) _ = Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, Doc.GetText(a, b - a)); if (cut) _area.Selection.ReplaceSelectionWithText(""); }
    async Task Paste()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } c) return; if (_rich && PastePicture is { } pic && await pic(c)) return; string? t; try { t = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c); } catch (Exception e) when (e is InvalidOperationException or TimeoutException) { return; } if (string.IsNullOrEmpty(t)) return;
        t = t.Replace("\r\n", "\n").Replace('\r', '\n'); var (a, b) = Chosen(); _area.ClearSelection(); Doc.Replace(a, b - a, t); _ed.CaretOffset = a + t.Length; _area.Caret.BringCaretToView();
    }

    void OnPressed(object? s, PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(_area.TextView); _caret.Wake(); if (!p.Properties.IsRightButtonPressed && !(p.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.Control)) return; e.Handled = true; _area.Focus();
        if (_area.TextView.GetPositionFloor(p.Position + _area.TextView.ScrollOffset) is { } v && Doc.GetOffset(v.Location) is var o && (_area.Selection.IsEmpty || !_area.Selection.Contains(o))) { _area.ClearSelection(); _ed.CaretOffset = o; } if (!p.Properties.IsRightButtonPressed) EditMenu();
    }
    void EditMenu()
    {
        var m = new List<MenuItemSpec>(); bool sel = !_area.Selection.IsEmpty;
        if (!sel && _spell.ErrorAt(Doc, _ed.CaretOffset) is { } err)
        {
            var word = Doc.GetText(err.Start, err.Length); foreach (var g in MacSpelling.Suggest(word)) m.Add(new("sf:textformat.abc", g, () => { if (err.Start + err.Length <= Doc.TextLength && Doc.GetText(err.Start, err.Length) == word) Doc.Replace(err.Start, err.Length, g); })); if (m.Count == 0) m.Add(new("", "No suggestions", null, false));
            m.Add(new("sf:text.badge.plus", "Learn spelling", () => { MacSpelling.Learn(word); _spell.Clear(); })); m.Add(new("sf:eye.slash", "Ignore spelling", () => { MacSpelling.Ignore(word); _spell.Clear(); })); m.Add(new("-", "-", null));
        }
        m.AddRange([new("sf:scissors", "Cut", () => Copy(true), sel, Hint: "⌘X"), new(Glyph.Copy, "Copy", () => Copy(false), sel, Hint: "⌘C"), new("sf:doc.on.clipboard", "Paste", () => _ = Paste(), Hint: "⌘V"), new("sf:selection.pin.in.out", "Select all", _ed.SelectAll, Hint: "⌘A")]); _w.ShowMenu(m, null);
    }
    public void FocusStart() { _area.Focus(); _ed.CaretOffset = 0; _ed.ScrollToY(0); }

    /// <summary>Bold, italic, underlined, links and quotes on screen.</summary>
    sealed class Painter(WriteBox b) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (!b._rich) return; var p = b._w.P; int end = Math.Min(line.EndOffset, b._ink.Count);
            for (int i = line.Offset; i < end;)
            {
                int j = i + 1; uint c = b._ink[i]; while (j < end && b._ink[j] == c) j++; if (c != 0) { var ink = (Ink)(byte)c; bool link = c >> LinkAt > 0; int color = (int)(c >> 8 & 15), size = (int)(c >> 12 & 7); ChangeLinePart(i, j, e =>
                {
                    var r = e.TextRunProperties; if (ink.HasFlag(Ink.Bold) || ink.HasFlag(Ink.Italic)) r.SetTypeface(new Typeface(r.Typeface.FontFamily, ink.HasFlag(Ink.Italic) ? FontStyle.Italic : FontStyle.Normal, ink.HasFlag(Ink.Bold) ? FontWeight.Bold : FontWeight.Normal));
                    if (link) r.SetForegroundBrush(p.AccentInk is { } a && !SharedSettings.Now.Accent.Equals("black", StringComparison.Ordinal) ? a : new SolidColorBrush(p.IsLight ? Color.FromRgb(0x0A, 0x63, 0xC9) : Color.FromRgb(0x7C, 0xC4, 0xFF))); else if (ink.HasFlag(Ink.Quote)) r.SetForegroundBrush(p.SubText); if (color > 0 && color < RichText.Colors.Length && !link) { var k = Color.Parse(RichText.Colors[color].Hex); r.SetForegroundBrush(new SolidColorBrush(p.IsLight ? k : Color.FromRgb((byte)(k.R + (255 - k.R) * 0.45), (byte)(k.G + (255 - k.G) * 0.45), (byte)(k.B + (255 - k.B) * 0.45)))); }
                    if (size > 0 && size < RichText.Sizes.Length) r.SetFontRenderingEmSize(b._ed.FontSize * RichText.Sizes[size].Times); if (ink.HasFlag(Ink.Mark)) { r.SetBackgroundBrush(new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xA3))); r.SetForegroundBrush(Brushes.Black); }
                    if (link || ink.HasFlag(Ink.Underline)) r.SetTextDecorations(TextDecorations.Underline); else if (ink.HasFlag(Ink.Strike)) r.SetTextDecorations(TextDecorations.Strikethrough);
                }); } i = j;
            }
        }
    }
    /// <summary>Pictures between the letters.</summary>
    sealed class Pictures(WriteBox b) : VisualLineElementGenerator
    {
        public override int GetFirstInterestedOffset(int start) { if (!b._rich) return -1; int end = CurrentContext.VisualLine.LastDocumentLine.EndOffset; if (end <= start) return -1; int i = b.Doc.IndexOf(RichText.Picture, start, end - start); return i; }
        public override VisualLineElement? ConstructElement(int at)
        {
            if (at >= b._ink.Count || b._ink[at] >> LinkAt is not (var l and > 0) || !b._links[(int)l].StartsWith("pic:", StringComparison.Ordinal) || b.PictureOf?.Invoke(b._links[(int)l][4..]) is not { } p) return null;
            double most = Math.Max(120, Math.Min(480, b._area.TextView.Bounds.Width - 30)), k = Math.Min(1, Math.Min(most / Math.Max(1, p.Size.Width), 360 / Math.Max(1, p.Size.Height))); var i = new Image { Source = p, Width = Math.Max(8, p.Size.Width * k), Height = Math.Max(8, p.Size.Height * k), Margin = new Thickness(0, 4) }; AutomationProperties.SetName(i, "Picture"); return new InlineObjectElement(1, i);
        }
    }
    /// <summary>The line at the left of quotes.</summary>
    sealed class QuoteBars(WriteBox b) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;
        public void Draw(TextView view, DrawingContext dc) { if (!b._rich || !view.VisualLinesValid) return; foreach (var v in view.VisualLines) { int o = v.FirstDocumentLine.Offset; if (o < b._ink.Count && (b._ink[o] & (uint)Ink.Quote) != 0) dc.FillRectangle(b._w.P.Line, new Rect(-9, v.VisualTop - view.ScrollOffset.Y, 3, v.Height)); } }
    }
}
