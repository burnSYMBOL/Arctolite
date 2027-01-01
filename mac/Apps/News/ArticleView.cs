using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.News;
using Avalonia.Media.TextFormatting;

namespace Arctolite.UI.Apps.News;

/// <summary>What stands above a story's text.</summary>
public sealed record ArticleHead(string Meta, string Title, string? Link, string? Image, string? Enclosure, string? EnclosureLabel, string? Note);

/// <summary>What's under the pointer in a story.</summary>
public sealed record ArticleHit(string? Link, string? Picture);

/// <summary>
/// Shows a cleaned story (see <see cref="ArticleHtml"/>) with Arctolite's own text and pictures instead of a browser
/// engine: nothing in a story can run, load frames or styles, or go anywhere by itself. Text is selectable from any
/// place to any other, links and videos are handed to <see cref="LinkClicked"/>, and pictures load as they come near.
/// </summary>
public sealed class ArticleView : Grid
{
    /// <summary>The widest a line of text gets.</summary>
    const double PageWidth = 760;
    static readonly double[] Widths = [560, PageWidth, 980], LineSpace = [0.88, 1, 1.18];

    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brushes.Transparent };
    readonly Border _where = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 8, 0, 0), Padding = new Thickness(12, 5), IsHitTestVisible = false };
    readonly List<ArticleText> _texts = new();
    readonly List<ArticlePicture> _waiting = new();
    CancellationTokenSource _loads = new();
    int _show;

    /// <summary>A link or a video was clicked.</summary>
    public event Action<string>? LinkClicked;
    /// <summary>A right click, and what it was on.</summary>
    public event Action<ArticleHit>? MenuWanted;

    public ArticleView()
    {
        ClipToBounds = true; Focusable = true;
        Children.Add(_scroll); Children.Add(_where);
        _scroll.ScrollChanged += (_, _) => LoadNear();
        SizeChanged += (_, _) => LoadNear();
        AddHandler(PointerPressedEvent, Down, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, Move, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, Up, RoutingStrategies.Tunnel);
        PointerExited += (_, _) => Hover(null);
    }

    public double ScrollOffset { get => _scroll.Offset.Y; set => _scroll.Offset = new Vector(0, Math.Max(0, value)); }
    public void PageBy(double pages) => _scroll.ScrollToVerticalOffset(_scroll.Offset.Y + pages * (_scroll.Viewport.Height - 60));
    public void LineBy(double points) => _scroll.ScrollToVerticalOffset(_scroll.Offset.Y + points);
    public void ToEnd(bool top) => _scroll.ScrollToVerticalOffset(top ? 0 : _scroll.Extent.Height);

    /// <summary>The whole story as text, for reading aloud.</summary>
    public string PlainText => string.Join("\n", _texts.Where(t => !t.Quiet).Select(t => t.Plain));
    internal IReadOnlyList<ArticleText> Texts => _texts;
    internal IEnumerable<ArticlePicture> Pictures => _scroll.GetVisualDescendants().OfType<ArticlePicture>();

    public void Clear() { _show++; _loads.Cancel(); _texts.Clear(); _waiting.Clear(); _scroll.Content = null; _from = _to = null; Hover(null); }

    /// <summary>Lays a story out. The HTML must have been cleaned.</summary>
    public async Task Show(ArticleHead head, string html, AppPalette p, double size, int font, bool keepPlace = false, int lines = 1, int width = 1)
    {
        int mine = ++_show;
        var tree = await Task.Run(() => HtmlDom.Parse(html));
        if (mine != _show) return;
        double at = _scroll.Offset.Y;
        _loads.Cancel(); _loads = new CancellationTokenSource(); _texts.Clear(); _waiting.Clear(); _from = _to = null;
        _where.Background = p.Card;
        var page = new StackPanel { MaxWidth = Widths[Math.Clamp(width, 0, 2)], Margin = new Thickness(28, 14, 28, 80) };
        new Builder(this, p, size, font, head, LineSpace[Math.Clamp(lines, 0, 2)]).Page(page, tree);
        _scroll.Content = page;
        if (!keepPlace) _scroll.Offset = default;
        Dispatcher.UIThread.Post(() => { if (keepPlace) _scroll.ScrollToVerticalOffset(at); LoadNear(); }, DispatcherPriority.Background);
    }

    // ───────── pictures ─────────

    /// <summary>Loads the pictures on screen and a little below it.</summary>
    void LoadNear()
    {
        if (_waiting.Count == 0 || _scroll.Bounds.Height <= 0) return;
        foreach (var pic in _waiting.ToList())
            if (pic.TranslatePoint(default, _scroll) is { } at && at.Y < _scroll.Bounds.Height * 2 && at.Y + pic.Bounds.Height > -_scroll.Bounds.Height) { _waiting.Remove(pic); _ = LoadPicture(pic); }
    }

    async Task LoadPicture(ArticlePicture pic)
    {
        var ct = _loads.Token;
        var bmp = await RemoteImages.Load(pic.Address!, 1600, ct);
        if (ct.IsCancellationRequested) return;
        pic.Loaded(bmp);
        Dispatcher.UIThread.Post(LoadNear, DispatcherPriority.Background); // the page got longer or shorter
    }

    // ───────── selecting, links ─────────

    (int Text, int Char)? _from, _to; bool _dragging, _moved; string? _pressed;
    static readonly SolidColorBrush SelectionBrush = new(Color.FromArgb(0x66, 0x3A, 0x8E, 0xF5));

    ((int Text, int Char) At, bool On)? Place(PointerEventArgs e)
    {
        if (_texts.Count == 0) return null;
        int best = -1; double far = double.MaxValue; Point local = default; bool on = false;
        for (int i = 0; i < _texts.Count; i++)
        {
            var t = _texts[i]; var q = e.GetPosition(t); double w = t.Bounds.Width, h = t.Bounds.Height;
            double dx = q.X < 0 ? -q.X : q.X > w ? q.X - w : 0, dy = q.Y < 0 ? -q.Y : q.Y > h ? q.Y - h : 0, d = dy * 20 + dx;
            if (d < far) { far = d; best = i; local = q; on = d == 0; if (on) break; }
        }
        var hit = _texts[best];
        if (local.Y < 0) return ((best, 0), false);
        if (local.Y > hit.Bounds.Height) return ((best, hit.Plain.Length), false);
        return ((best, hit.CharAt(local)), on);
    }

    ArticleHit HitAt(PointerEventArgs e)
    {
        if ((_scroll.InputHitTest(e.GetPosition(_scroll)) as Visual)?.FindAncestorOfType<ArticlePicture>(true) is { } pic) return new(pic.Link, pic.Address);
        return Place(e) is { On: true } p ? new(_texts[p.At.Text].LinkAt(e.GetPosition(_texts[p.At.Text])), null) : new(null, null);
    }

    void Down(object? s, PointerPressedEventArgs e)
    {
        if (OnScrollBar(e)) return;
        Focus();
        var b = e.GetCurrentPoint(this).Properties;
        if (b.IsRightButtonPressed) { e.Handled = true; MenuWanted?.Invoke(HitAt(e)); return; }
        if (!b.IsLeftButtonPressed || Place(e) is not { } p) return;
        e.Handled = true; _pressed = HitAt(e).Link; _moved = false; _dragging = true; e.Pointer.Capture(this);
        var text = _texts[p.At.Text].Plain;
        if (e.ClickCount == 2)
        {
            int a = p.At.Char, z = a; while (a > 0 && char.IsLetterOrDigit(text[a - 1])) a--; while (z < text.Length && char.IsLetterOrDigit(text[z])) z++;
            Select((p.At.Text, a), (p.At.Text, z)); _dragging = false;
        }
        else if (e.ClickCount > 2) { Select((p.At.Text, 0), (p.At.Text, text.Length)); _dragging = false; }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _from is { } f) { Select(f, p.At); _pressed = null; }
        else Select(p.At, null);
    }

    void Move(object? s, PointerEventArgs e)
    {
        if (OnScrollBar(e)) { Hover(null); return; }
        if (!_dragging)
        {
            var hit = HitAt(e); Hover(hit.Link);
            Cursor = hit.Link is not null ? Cursors.Hand : hit.Picture is null && Place(e) is { On: true } ? Cursors.IBeam : Cursors.Arrow;
            return;
        }
        if (Place(e) is not { } p || p.At == _from) return;
        _moved = true; Select(_from, p.At);
        double y = e.GetPosition(this).Y; if (y < 0) LineBy(-24); else if (y > Bounds.Height) LineBy(24);
    }

    void Up(object? s, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false; e.Handled = true; e.Pointer.Capture(null);
        if (!_moved && _pressed is { } url && HitAt(e).Link == url) LinkClicked?.Invoke(url);
        _pressed = null;
    }

    static bool OnScrollBar(PointerEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<ScrollBar>(true) is not null;

    /// <summary>Shows where a link goes, at the bottom left, as browsers do.</summary>
    void Hover(string? url)
    {
        if (url is null) { _where.IsVisible = false; return; }
        if (_where.Tag as string != url) { _where.Tag = url; _where.Child = Ui.Text(url.Length > 120 ? url[..120] + "…" : url, 12, Skin.SubText); }
        _where.IsVisible = true;
    }

    void Select((int, int)? from, (int, int)? to)
    {
        _from = from; _to = to;
        var (a, z) = Range();
        for (int i = 0; i < _texts.Count; i++)
            _texts[i].Select(a is null || i < a.Value.Text || i > z!.Value.Text ? (0, 0) : (i == a.Value.Text ? a.Value.Char : 0, i == z!.Value.Text ? z.Value.Char : _texts[i].Plain.Length), SelectionBrush);
    }

    ((int Text, int Char)? A, (int Text, int Char)? Z) Range() => _from is not { } a || _to is not { } b ? (null, null) : a.CompareTo(b) <= 0 ? (a, b) : (b, a);

    /// <summary>Every place some words stand in the story (not in the line above its title).</summary>
    internal List<(int Text, int Char)> Find(string words)
    {
        var all = new List<(int, int)>(); if (words.Length == 0) return all;
        for (int i = 1; i < _texts.Count; i++) for (int at = 0; (at = _texts[i].Plain.IndexOf(words, at, StringComparison.CurrentCultureIgnoreCase)) >= 0; at += words.Length) all.Add((i, at));
        return all;
    }
    /// <summary>Selects a found place and brings it into view.</summary>
    internal void GoTo((int Text, int Char) at, int length)
    {
        Select(at, (at.Text, at.Char + length)); var t = _texts[at.Text]; if (t.TranslatePoint(default, _scroll) is not { } p) return;
        double y = p.Y + (t.TextLayout.HitTestTextPosition(at.Char).Y), h = _scroll.Viewport.Height; if (y < 60 || y > h - 80) _scroll.ScrollToVerticalOffset(_scroll.Offset.Y + y - h / 3);
    }
    /// <summary>The end of the story can be seen.</summary>
    internal bool AtEnd => _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - 90;

    public void SelectAll() { if (_texts.Count > 0) Select((0, 0), (_texts.Count - 1, _texts[^1].Plain.Length)); }

    /// <summary>The selected text, paragraphs apart ("": nothing selected).</summary>
    public string SelectedText
    {
        get
        {
            var (a, z) = Range(); if (a is null) return ""; var s = new StringBuilder();
            for (int i = a.Value.Text; i <= z!.Value.Text; i++)
            {
                var t = _texts[i]; int from = i == a.Value.Text ? a.Value.Char : 0, to = i == z.Value.Text ? z.Value.Char : t.Plain.Length;
                if (i > a.Value.Text) s.Append(t.SameLine ? "\t" : t.Tight ? "\n" : "\n\n");
                s.Append(t.Plain, Math.Min(from, t.Plain.Length), Math.Max(0, Math.Min(to, t.Plain.Length) - from));
            }
            return s.ToString();
        }
    }

    // ───────── from HTML to controls ─────────

    /// <summary>Walks the HTML once and makes a column of texts, pictures, lists, quotes and tables.</summary>
    sealed class Builder(ArticleView view, AppPalette p, double size, int font, ArticleHead head, double space)
    {
        /// <summary>How the text being read looks (Scale 0: as big as the text around it).</summary>
        readonly record struct Look(bool Bold = false, bool Italic = false, bool Under = false, bool Strike = false, bool Mono = false, bool Mark = false, int Shift = 0, double Scale = 0, string? Link = null);

        readonly FontFamily _font = font switch { 1 => Skin.SerifFont, 2 => Skin.MonoFont, _ => Skin.UiFont };
        readonly SolidColorBrush _link = new(p.IsLight ? Color.FromRgb(0x0A, 0x62, 0xC9) : Color.FromRgb(0x6C, 0xB6, 0xFF)), _mark = new(p.IsLight ? Color.FromArgb(0x90, 0xFF, 0xE0, 0x66) : Color.FromArgb(0x70, 0xB8, 0x90, 0x10)), _code = new(Color.FromArgb(0x2E, 0x80, 0x80, 0x88));

        // The paragraph being gathered: pieces of text with their look.
        readonly List<(string Text, Look L)> _line = new(); bool _space, _pre;
        Panel _to = null!; int _depth; double _scale = 1; bool _heading, _dim, _tight, _sameLine; bool? _rtl;
        bool _hadTitle; int _pictures;

        public void Page(StackPanel page, HtmlNode story)
        {
            _to = page;
            Add(Paragraph([(head.Meta, default)], 0.85, sub: true), 0);
            Add(Paragraph([(head.Title, new Look(Link: head.Link))], 1.75, heading: true, plainLinks: true), 6).Quiet = false;
            // The feed's picture on top when the story itself has none.
            if (head.Image is not null && !story.Elements("img").Any(i => !ArticleHtml.IsTracker(i) && ArticleHtml.Source(i, 1200) is not null)) Put(new ArticlePicture(head.Image, null, "", false, 0, 0, p), 14, wait: true);
            if (head.Enclosure is not null) Add(Paragraph([(head.EnclosureLabel!, new Look(Bold: true, Link: head.Enclosure))], 1), 12);
            if (head.Note is not null) Add(Paragraph([(head.Note, default)], 0.85, sub: true), 10);
            _to.Children.Add(new Border { Height = 8 });
            Walk(story, default); Flush();
            // A picture or two and no words: say so rather than show an empty page.
            if (view._texts.Count <= 2 && _pictures == 0) Add(Paragraph([("This story has no text of its own. Reader view (R) gets the full page.", default)], 1, sub: true), 6);
        }

        T Add<T>(T c, double above) where T : Control { c.Margin = new Thickness(0, _to.Children.Count == 0 ? 0 : above, 0, 0); _to.Children.Add(c); return c; }

        void Put(ArticlePicture pic, double above, bool wait) { Add(pic, above); _pictures++; if (wait && pic.Address is not null) view._waiting.Add(pic); }

        // ── text ──

        void Text(string s, Look l)
        {
            if (_pre) { _line.Add((s.Replace("\r\n", "\n").Replace("\t", "    "), l)); return; }
            var b = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                if (c is ' ' or '\n' or '\r' or '\t' or '\f') { _space = true; continue; }
                if (_space)
                {
                    _space = false;
                    if (b.Length > 0) b.Append(' ');
                    else if (_line.Count > 0 && !_line[^1].Text.EndsWith('\n')) { if (l is { Link: null, Mono: false, Mark: false, Under: false, Strike: false }) b.Append(' '); else _line[^1] = (_line[^1].Text + " ", _line[^1].L); } // a link's line or a mark starts at its first letter
                }
                if (c is '\u00AD' or '\uFEFF' || char.IsControl(c)) continue; // soft hyphens and leftovers
                b.Append(c);
            }
            if (b.Length > 0) _line.Add((b.ToString(), l));
        }

        /// <summary>Ends the paragraph being gathered.</summary>
        void Flush(double above = -1)
        {
            _space = false;
            if (_line.Count == 0) return;
            var parts = _line.ToList(); _line.Clear();
            while (parts.Count > 0 && parts[^1].Text.TrimEnd() is var t && t.Length < parts[^1].Text.Length) { if (t.Length == 0) parts.RemoveAt(parts.Count - 1); else { parts[^1] = (t, parts[^1].L); break; } }
            while (parts.Count > 0 && parts[0].Text.TrimStart('\n') is var u && u.Length < parts[0].Text.Length) { if (u.Length == 0) parts.RemoveAt(0); else { parts[0] = (u, parts[0].L); break; } }
            if (parts.Count == 0 || parts.All(x => x.Text.All(c => char.IsWhiteSpace(c) || c == '\u200B'))) return;
            // The page's own heading again (sometimes worded a little differently): it's already on top.
            if (_heading && !_hadTitle && _scale > 1.3) { _hadTitle = true; if (head.Note is not null && _scale > 1.4 && view._texts.Count <= 5 || string.Equals(HtmlText.Collapse(string.Concat(parts.Select(x => x.Text))), head.Title.Trim(), StringComparison.CurrentCultureIgnoreCase)) return; }
            var c2 = Paragraph(parts, _scale, _dim, _heading, mono: _pre); c2.Tight = _tight; c2.SameLine = _sameLine; _sameLine = false;
            Add(c2, above >= 0 ? above : _heading ? size * 1.1 : _tight ? size * 0.3 : size * 0.85);
        }

        ArticleText Paragraph(IReadOnlyList<(string Text, Look L)> parts, double scale, bool sub = false, bool heading = false, bool mono = false, bool plainLinks = false)
        {
            double fs = Math.Round(size * scale * (mono ? 0.88 : 1), 1); var plain = string.Concat(parts.Select(x => x.Text));
            var t = new ArticleText(plain)
            {
                FontFamily = mono ? Skin.MonoFont : _font, FontSize = fs, Foreground = sub ? p.SubText : p.Text, TextWrapping = TextWrapping.Wrap, FontWeight = heading ? FontWeight.Bold : FontWeight.Normal,
                LineHeight = Math.Round(fs * (heading ? 1.25 : (mono ? 1.45 : 1.55) * space)), HorizontalAlignment = HorizontalAlignment.Stretch, Quiet = mono,
            };
            bool rtl = _rtl ?? IsRtl(plain);
            if (rtl && !mono) t.FlowDirection = FlowDirection.RightToLeft;
            t.TextAlignment = TextAlignment.Start;
            int at = 0;
            foreach (var (text, l) in parts)
            {
                var r = new Run(text); if (l.Bold) r.FontWeight = FontWeight.Bold; if (l.Italic) r.FontStyle = FontStyle.Italic;
                if (l.Mono && !mono) { r.FontFamily = Skin.MonoFont; r.FontSize = fs * 0.9; r.Background = _code; }
                if (l.Mark) r.Background = _mark;
                if (l.Scale > 0) r.FontSize = fs * l.Scale;
                if (l.Shift != 0) { r.FontSize = fs * 0.72; r.BaselineAlignment = l.Shift > 0 ? BaselineAlignment.Superscript : BaselineAlignment.Subscript; }
                if (l.Under || l.Strike) r.TextDecorations = l.Strike ? TextDecorations.Strikethrough : TextDecorations.Underline;
                if (l.Link is not null) { t.Links.Add((at, text.Length, l.Link)); if (!plainLinks) { r.Foreground = _link; if (!l.Strike) r.TextDecorations = TextDecorations.Underline; } }
                t.Inlines!.Add(r); at += text.Length;
            }
            view._texts.Add(t);
            return t;
        }

        /// <summary>Hebrew, Arabic and the like: decided by the first letter that has a direction.</summary>
        static bool IsRtl(string s)
        {
            foreach (var c in s.AsSpan(0, Math.Min(s.Length, 200)))
            {
                if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC') return true;
                if (char.IsLetter(c)) return false;
            }
            return false;
        }

        // ── elements ──

        void Walk(HtmlNode n, Look l) { foreach (var c in n.Children) Node(c, l); }

        void Node(HtmlNode n, Look l)
        {
            if (n.IsText) { Text(n.Text, l); return; }
            var rtl = _rtl; if (n.Attr("dir")?.ToLowerInvariant() is { } dir) _rtl = dir switch { "rtl" => true, "ltr" => false, _ => null };
            switch (n.Tag)
            {
                case "br": if (_line.Count > 0) { _line.Add(("\n", l)); _space = false; } break;
                case "wbr" or "source" or "col" or "colgroup": break;
                case "hr": Flush(); Add(new Border { Height = 1, Background = p.Line }, size * 1.2); Gap(size * 0.4); break;
                case "b" or "strong": Walk(n, l with { Bold = true }); break;
                case "i" or "em" or "cite" or "dfn" or "var": Walk(n, l with { Italic = true }); break;
                case "u" or "ins": Walk(n, l with { Under = true }); break;
                case "s" or "strike" or "del": Walk(n, l with { Strike = true }); break;
                case "code" or "kbd" or "samp" or "tt": Walk(n, l with { Mono = true }); break;
                case "mark": Walk(n, l with { Mark = true }); break;
                case "small": Walk(n, l with { Scale = 0.85 }); break;
                case "big": Walk(n, l with { Scale = 1.15 }); break;
                case "sup": Walk(n, l with { Shift = 1 }); break;
                case "sub": Walk(n, l with { Shift = -1 }); break;
                case "q": Text("“", l); Walk(n, l); Text("”", l); break;
                case "a": Walk(n, n.Attr("href") is { Length: > 1 } h && !h.StartsWith('#') && !h.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) ? l with { Link = h } : l); break;
                case "img": Picture(n, l); break;
                case "audio": if ((n.Attr("src") ?? n.Elements("source").Select(x => x.Attr("src")).FirstOrDefault(x => x is not null)) is { } a) { Flush(); Text("▶ Listen", l with { Link = a, Bold = true }); Flush(); } break;
                case "video": break; // Prepare has turned it into a picture
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6": Heading(n, l, n.Tag[1] - '0'); break;
                case "blockquote": Quote(n, l); break;
                case "ul" or "ol": List(n, l); break;
                case "dl": Block(n, l); break;
                case "dt": Block(n, l with { Bold = true }); break;
                case "dd": Flush(); Indent(n, l, new Thickness(size * 1.3, 0, 0, 0), size * 0.2); break;
                case "pre": Pre(n, l); break;
                case "table": Table(n, l); break;
                case "figcaption" or "caption": Caption(n, l); break;
                case "summary": Block(n, l with { Bold = true }); break;
                default: if (HtmlDom.IsBlock(n.Tag) || n.Tag is "figure") Block(n, l); else Walk(n, l); break;
            }
            _rtl = rtl;
        }

        void Gap(double h) => _to.Children.Add(new Border { Height = h });
        void Block(HtmlNode n, Look l) { Flush(); Walk(n, l); Flush(); }

        void Heading(HtmlNode n, Look l, int level)
        {
            Flush(); var (s, h) = (_scale, _heading); _scale = level switch { 1 => 1.5, 2 => 1.35, 3 => 1.18, _ => 1.02 }; _heading = true; Walk(n, l with { Bold = false }); Flush(); (_scale, _heading) = (s, h);
        }

        void Caption(HtmlNode n, Look l) { Flush(); var (s, d) = (_scale, _dim); _scale = 0.84; _dim = true; Walk(n, l); Flush(size * 0.4); (_scale, _dim) = (s, d); }

        /// <summary>Puts what's in an element into a column of its own, inside <paramref name="wrap"/>.</summary>
        void Inside(HtmlNode n, Look l, StackPanel column) { var to = _to; _to = column; _depth++; Walk(n, l); Flush(); _depth--; _to = to; }

        void Indent(HtmlNode n, Look l, Thickness pad, double above) { if (_depth > 12) { Block(n, l); return; } var c = new StackPanel { Margin = pad }; var holder = new Border { Child = c }; Add(holder, above); Inside(n, l, c); if (c.Children.Count == 0) _to.Children.Remove(holder); }

        void Quote(HtmlNode n, Look l)
        {
            Flush(); if (_depth > 12) { Walk(n, l); Flush(); return; }
            var d = _dim; _dim = true; var c = new StackPanel(); var bar = new Border { Child = c, BorderBrush = p.SubText, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(16, 2, 0, 2) };
            Add(bar, size * 0.95); Inside(n, l, c); if (c.Children.Count == 0) _to.Children.Remove(bar); _dim = d;
        }

        void List(HtmlNode n, Look l)
        {
            Flush(); bool ordered = n.Tag == "ol", tight = _tight; int i = int.TryParse(n.Attr("start"), out var st) ? st : 1, step = 1;
            var items = n.Children.Where(c => !c.IsText || !string.IsNullOrWhiteSpace(c.Text)).ToList();
            if (ordered && n.Attrs.ContainsKey("reversed")) { step = -1; if (n.Attr("start") is null) i = items.Count(c => c.Tag == "li"); }
            if (_depth > 12) { foreach (var c in items) { Flush(); if (c.Tag != "li") { Node(c, l); continue; } Text("• ", l); Walk(c, l); } Flush(); return; }
            var list = new StackPanel(); Add(list, tight ? size * 0.3 : size * 0.7); var to = _to; _to = list; int level = _lists++;
            foreach (var c in items)
            {
                if (c.Tag != "li") { Node(c, l); Flush(); continue; }
                if (int.TryParse(c.Attr("value"), out var v)) i = v;
                var mark = Ui.Text(ordered ? Number(i, n.Attr("type")) + "." : level switch { 0 => "•", 1 => "◦", _ => "▪" }, 14, _dim ? p.SubText : p.Text); mark.FontFamily = _font; mark.FontSize = size * _scale; mark.LineHeight = Math.Round(size * _scale * 1.55); mark.VerticalAlignment = VerticalAlignment.Top; mark.HorizontalAlignment = HorizontalAlignment.Right; mark.Margin = new Thickness(0, 0, size * 0.55, 0);
                bool rtl = _rtl ?? IsRtl(c.InnerText()); var row = new Grid { FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = size * 1.7 }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.Children.Add(mark);
                var body = new StackPanel(); Grid.SetColumn(body, 1); row.Children.Add(body); _tight = true; int had = view._texts.Count; Inside(c, l, body);
                if (body.Children.Count > 0) { Add(row, size * 0.35); if (view._texts.Count > had) { view._texts[had].Tight = true; } }
                i += step;
            }
            _lists--; _to = to; _tight = tight; if (list.Children.Count == 0) _to.Children.Remove(list);
        }
        int _lists;

        static string Number(int i, string? type)
        {
            if (type is "a" or "A" && i > 0) { var s = ""; for (int n = i; n > 0; n = (n - 1) / 26) s = (char)(type[0] + (n - 1) % 26) + s; return s; }
            if (type is "i" or "I" && i is > 0 and < 4000) { var s = ""; foreach (var (v, r) in new[] { (1000, "m"), (900, "cm"), (500, "d"), (400, "cd"), (100, "c"), (90, "xc"), (50, "l"), (40, "xl"), (10, "x"), (9, "ix"), (5, "v"), (4, "iv"), (1, "i") }) while (i >= v) { s += r; i -= v; } return type == "I" ? s.ToUpperInvariant() : s; }
            return i.ToString(CultureInfo.CurrentCulture);
        }

        void Pre(HtmlNode n, Look l)
        {
            Flush(); var c = new StackPanel(); var box = new Border { Child = c, Background = p.Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12) }; Add(box, size * 0.95);
            var (to, dim, tight) = (_to, _dim, _tight); _to = c; _pre = true; _dim = _tight = false; Walk(n, l with { Mono = false }); Flush(); _pre = false; (_to, _dim, _tight) = (to, dim, tight); if (c.Children.Count == 0) _to.Children.Remove(box);
        }

        void Picture(HtmlNode n, Look l)
        {
            bool video = n.Attr("class")?.Contains(ArticleHtml.VideoClass) == true; var alt = HtmlText.Collapse(n.Attr("alt") ?? "");
            // Emoji drawn as pictures: the character itself.
            if (!video && alt.Length is > 0 and <= 8 && (n.Attr("class")?.Contains("emoji") == true || n.Attr("class")?.Contains("smiley") == true)) { Text(alt, l); return; }
            var src = ArticleHtml.Source(n, 1200); if (!video && (src is null || ArticleHtml.IsTracker(n))) return;
            if (src is not null && !(src.StartsWith("http", StringComparison.OrdinalIgnoreCase) || src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))) { if (!video) return; src = null; }
            static double D(string? s) => double.TryParse(s?.Replace("px", "").Trim(), CultureInfo.InvariantCulture, out var v) && v is > 0 and < 20000 ? v : 0;
            Flush(); Put(new ArticlePicture(src, l.Link, alt, video, D(n.Attr("width")), D(n.Attr("height")), p), size * 0.95, wait: true);
        }

        void Table(HtmlNode n, Look l)
        {
            Flush(); var rows = new List<HtmlNode>();
            void Rows(HtmlNode at) { foreach (var c in at.Children) if (c.Tag == "tr") rows.Add(c); else if (c.Tag is "thead" or "tbody" or "tfoot") Rows(c); else if (c.Tag == "caption") Caption(c, l); }
            Rows(n); static bool Cell(HtmlNode c) => c.Tag is "td" or "th"; int most = rows.Count == 0 ? 0 : rows.Max(r => r.Children.Count(Cell));
            // Tables that only arrange a page (one column, or tables in tables) are read as plain text.
            if (most <= 1 || _depth > 6 || n.Elements("table").Any()) { foreach (var r in rows) foreach (var c in r.Children.Where(Cell)) Block(c, l); return; }
            var g = new Grid(); var taken = new HashSet<(int, int)>(); var weight = new Dictionary<int, (double Share, double Least)>(); int cols = 0, row = 0;
            var (scale, tight) = (_scale, _tight); _scale *= 0.9; _tight = true;
            foreach (var r in rows.Take(400))
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); int col = 0; bool first = true;
                foreach (var c in r.Children.Where(Cell))
                {
                    while (taken.Contains((row, col))) col++;
                    if (col > 40) break;
                    int cs = Math.Clamp(int.TryParse(c.Attr("colspan"), out var x) ? x : 1, 1, 40), rs = Math.Clamp(int.TryParse(c.Attr("rowspan"), out var y) ? y : 1, 1, 200);
                    for (int a = 0; a < rs; a++) for (int b = 0; b < cs; b++) taken.Add((row + a, col + b));
                    bool th = c.Tag == "th"; var body = new StackPanel { Margin = new Thickness(10, 7) }; int had = view._texts.Count; Inside(c, th ? l with { Bold = true } : l, body); if (!first && view._texts.Count > had) view._texts[had].SameLine = true; first = false;
                    var box = new Border { Child = body, BorderBrush = p.Line, BorderThickness = new Thickness(0, 0, 1, 1), Background = th ? p.Card : null }; Grid.SetRow(box, row); Grid.SetColumn(box, col); if (cs > 1) Grid.SetColumnSpan(box, cs); if (rs > 1) Grid.SetRowSpan(box, rs); g.Children.Add(box);
                    if (cs == 1)
                    {
                        // Wide enough for its longest word, and more for the columns that say more.
                        var words = c.InnerText(); var (share, least1) = weight.GetValueOrDefault(col);
                        weight[col] = (Math.Max(share, Math.Clamp(words.Length, 6, 60)), Math.Max(least1, Math.Min(260, words.Split(' ').Max(x => x.Length) * size * 0.62 + 24)));
                    }
                    col += cs; cols = Math.Max(cols, col);
                }
                row++;
            }
            while (g.RowDefinitions.Count < taken.Max(t => t.Item1) + 1) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < cols; i++) { var (share, min) = weight.GetValueOrDefault(i, (10, 40)); g.ColumnDefinitions.Add(new ColumnDefinition(share, GridUnitType.Star) { MinWidth = min }); }
            (_scale, _tight) = (scale, tight);
            var edge = new Border { Child = g, BorderBrush = p.Line, BorderThickness = new Thickness(1, 1, 0, 0) };
            // Too many columns for the page: the table scrolls sideways by itself.
            var side = new ScrollViewer { Content = edge, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; double least = g.ColumnDefinitions.Sum(c => c.MinWidth);
            side.SizeChanged += (_, e) => { double w = Math.Max(least, e.NewSize.Width); if (Math.Abs(w - (double.IsNaN(edge.Width) ? 0 : edge.Width)) > 0.5) edge.Width = w; };
            Add(side, size * 0.95);
        }
    }
}

/// <summary>A paragraph that knows its links and can show a selection made by <see cref="ArticleView"/>.</summary>
public sealed class ArticleText(string plain) : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    public string Plain { get; } = plain;
    /// <summary>In a list or table (copied with one line break), in the same table row as the text before, not read aloud (code).</summary>
    public bool Tight, SameLine, Quiet;
    public List<(int At, int Length, string Url)> Links { get; } = new();
    (int From, int To) _sel; IBrush? _brush;

    public int CharAt(Point p) { var h = TextLayout.HitTestPoint(p).CharacterHit; return Math.Clamp(h.FirstCharacterIndex + h.TrailingLength, 0, Plain.Length); }
    public string? LinkAt(Point p)
    {
        if (Links.Count == 0) return null;
        var h = TextLayout.HitTestPoint(p); if (!h.IsInside) return null; int i = h.CharacterHit.FirstCharacterIndex;
        foreach (var (at, n, url) in Links) if (i >= at && i < at + n) return url;
        return null;
    }
    public void Select((int, int) range, IBrush brush) { if (_sel == range) return; _sel = range; _brush = brush; InvalidateVisual(); }
    internal (int From, int To) Selection => _sel;

    protected override void RenderTextLayout(DrawingContext dc, Point origin)
    {
        if (_sel.To > _sel.From) foreach (var r in TextLayout.HitTestTextRange(_sel.From, _sel.To - _sel.From)) dc.FillRectangle(_brush!, r.Translate(origin));
        base.RenderTextLayout(dc, origin);
    }
}

/// <summary>A picture in a story: keeps its place while it loads, never bigger than it is, and wears a play button when it stands for a video.</summary>
public sealed class ArticlePicture : Control
{
    static readonly SolidColorBrush VideoFill = new(Color.FromRgb(0x2C, 0x2C, 0x32));
    readonly bool _video; readonly double _w, _h; readonly AppPalette _p; Bitmap? _pic; bool _done;
    public string? Address { get; }
    public string? Link { get; }
    public bool Ready => _done;
    public bool Video => _video;
    public Bitmap? Picture => _pic;

    public ArticlePicture(string? address, string? link, string alt, bool video, double w, double h, AppPalette p)
    {
        Address = address; Link = link; _video = video; _w = w; _h = h; _p = p; _done = address is null; HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetName(this, alt.Length > 0 ? alt : video ? "Play the video" : "Picture"); if (alt.Length > 0 && !video) this.ToolTip = alt; if (link is not null) Cursor = Cursors.Hand;
    }

    public new void Loaded(Bitmap? pic)
    {
        _done = true; _pic = pic;
        if (!_video && (pic is null || pic.PixelSize.Width <= 3 || pic.PixelSize.Height <= 3)) { IsVisible = false; return; }
        InvalidateMeasure(); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size a)
    {
        double max = double.IsInfinity(a.Width) ? 760 : a.Width, w, h;
        if (_video) return new Size(max, Math.Round(max * 9 / 16));
        if (_pic is { } b)
        {
            // A picture shown smaller than it is on its page (a sharp one for good screens) keeps the page's width.
            w = _w > 0 && _w < b.PixelSize.Width ? Math.Max(_w, Math.Min(b.PixelSize.Width, 320)) : b.PixelSize.Width; w = Math.Min(w, max); h = w * b.PixelSize.Height / b.PixelSize.Width;
            if (h > 1400) { w *= 1400 / h; h = 1400; }
        }
        else if (_w > 0 && _h > 0) { w = Math.Min(_w, max); h = w * _h / _w; }
        else { w = max; h = 180; }
        return new Size(Math.Round(w), Math.Round(h));
    }

    public override void Render(DrawingContext dc)
    {
        var r = new Rect(Bounds.Size); if (r.Width < 1 || r.Height < 1) return;
        using (dc.PushClip(new RoundedRect(r, 8)))
        {
            if (_pic is null) dc.FillRectangle(_video ? VideoFill : _p.Card, r);
            else
            {
                var size = _pic.PixelSize; double k = _video ? Math.Max(r.Width / size.Width, r.Height / size.Height) : r.Width / size.Width;
                var from = new Rect((size.Width - r.Width / k) / 2, _video ? (size.Height - r.Height / k) / 2 : 0, r.Width / k, _video ? r.Height / k : size.Height);
                using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality })) dc.DrawImage(_pic, from, r);
            }
        }
        if (!_video) return;
        var c = r.Center; dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)), new Pen(new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), 1.5), c, 34, 34);
        var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(c.X - 9, c.Y - 15), true); x.LineTo(new Point(c.X + 17, c.Y)); x.LineTo(new Point(c.X - 9, c.Y + 15)); x.EndFigure(true); } dc.DrawGeometry(Brushes.White, null, g);
    }
}
