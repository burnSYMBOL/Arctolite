using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>The shape list, the look of what's selected (words, outlines, fill), tables, cutting pictures, and lining things up.</summary>
public sealed partial class WhiteboardWindow
{
    const string StyleGlyph = "sf:paintbrush", CropGlyph = "sf:crop", TableGlyph = "sf:tablecells", AlignGlyph = "sf:align.horizontal.left", GroupGlyph = "sf:square.on.square.dashed";

    // ───────── the shape list ─────────

    static readonly (string Id, string Name)[] Basic = [("line", "Line"), ("pointer", "Arrow"), ("box", "Box"), ("rounded", "Rounded box"), ("ellipse", "Ellipse"), ("diamond", "Diamond")];

    /// <summary>Every shape as a small picture. A click picks it for the next drag on the board.</summary>
    Control ShapeList(Action<string?> pick, string? current, bool free)
    {
        var wrap = new WrapPanel();
        void Add(string? id, string name, Control icon)
        {
            var b = new GlassButton(null, null, circle: false) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46, Margin = new Thickness(2), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12) };
            b.SetIcon(icon); bool on = id == current; b.SetAccent(on); if (!on) b.SetRest(Brushes.Transparent);
            if (icon is Shape s) { s.Stroke = on ? Skin.OnAccent : P.Text; }
            b.ToolTip = name; AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.Click += () => pick(id); wrap.Children.Add(b);
        }
        if (free) Add(null, "Draw by hand", Line(Geometry.Parse("M2,18 C6,2 10,2 11,11 C12,20 17,20 20,4")));
        foreach (var (id, name) in Basic) Add(id, name, Line(id switch
        {
            "line" => Geometry.Parse("M3,19 L19,3"), "pointer" => Geometry.Parse("M3,19 L19,3 M10,3 L19,3 L19,12"),
            _ => BoardItem.ShapeGeometry(id switch { "rounded" => BoardShape.Rounded, "ellipse" => BoardShape.Ellipse, "diamond" => BoardShape.Diamond, _ => BoardShape.Rectangle }, new Rect(1, 3.5, 20, 15)),
        }));
        foreach (var f in BoardForms.All) Add(f.Id, f.Name, Line(BoardItem.ShapeGeometry(new BoardItemData { Form = f.Id }, new Rect(1.5, 2.5, 19, 17))));
        return wrap;
        static Shape Line(Geometry g) => new Avalonia.Controls.Shapes.Path { Data = g, StrokeThickness = 1.6, Width = 22, Height = 22, Stretch = Stretch.None, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
    }

    void PickShape(string? id)
    {
        _s.ShapeToPlace = id; WhiteboardApp.SaveSettings(); if (_canvas.Tool != BoardTool.Shape) _canvas.Tool = BoardTool.Shape;
        _options.Visibility = Visibility.Collapsed; Toast(id is null ? "Draw a rough shape: it becomes a clean one" : "Drag on the board to draw it, or click for a usual size");
    }

    // ───────── the look card ─────────

    /// <summary>A row of the look card: a word, then its controls.</summary>
    Panel Row(StackPanel card, string label)
    {
        var g = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; var t = Text(label, 13, sub: true, FontWeights.SemiBold); t.Width = 92; t.Margin = new Thickness(4, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); g.Children.Add(t);
        var w = new WrapPanel { VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(w); card.Children.Add(g); return w;
    }

    GlassButton Choice(Panel row, string? glyph, string? text, string name, bool on, Action act)
    {
        var b = new GlassButton(glyph, text, glyphSize: 15) { MinHeight = 38, MinWidth = 42, Margin = new Thickness(2), BorderThickness = new Thickness(0) }; b.Padding = new Thickness(text is null ? 0 : 12, 0, text is null ? 0 : 12, 0);
        b.SetAccent(on); if (!on) { b.SetRest(Brushes.Transparent); b.SetForeground(P.Text); } b.ToolTip = name; AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "On" : "");
        b.Click += () => { act(); if (_options.Visibility == Visibility.Visible) BuildOptions(); }; row.Children.Add(b); return b;
    }

    /// <summary>What the options card shows for a selection, below its colours.</summary>
    void BuildLook(StackPanel card)
    {
        var texts = _canvas.SelectedTexts; var shapes = _canvas.SelectedShapes; var lines = _canvas.SelectedConnectors; var all = _canvas.SelectedItems;
        if (texts.Count > 0)
        {
            var d = texts[0].Data; var r = Row(card, "Text"); double zoom = _canvas.Zoom;
            Choice(r, "sf:textformat.size.smaller", null, "Smaller text", false, () => _canvas.Style(x => x.FontSize = Math.Max(1, x.FontSize / 1.15)));
            var size = Text($"{Math.Round(d.FontSize * zoom)}", 14); size.MinWidth = 26; size.TextAlignment = TextAlignment.Center; size.VerticalAlignment = VerticalAlignment.Center; size.ToolTip = "Size on screen"; r.Children.Add(size);
            Choice(r, "sf:textformat.size.larger", null, "Larger text", false, () => _canvas.Style(x => x.FontSize = Math.Min(2000, x.FontSize * 1.15)));
            Choice(r, "sf:bold", null, "Bold (⌘B)", texts.All(t => t.Data.Bold), () => _canvas.Style(x => x.Bold = !x.Bold, x => x.Bold));
            Choice(r, "sf:italic", null, "Italic (⌘I)", texts.All(t => t.Data.Italic), () => _canvas.Style(x => x.Italic = !x.Italic, x => x.Italic));
            Choice(r, "sf:underline", null, "Underline (⌘U)", texts.All(t => t.Data.Underline), () => _canvas.Style(x => x.Underline = !x.Underline, x => x.Underline));
            Choice(r, "sf:strikethrough", null, "Crossed out", texts.All(t => t.Data.Strike), () => _canvas.Style(x => x.Strike = !x.Strike, x => x.Strike));
            r = Row(card, ""); var align = Words.Of(d).Align;
            foreach (var (a, id, glyph, name) in new[] { (TextAlignment.Left, "left", "sf:text.alignleft", "Left"), (TextAlignment.Center, "center", "sf:text.aligncenter", "In the middle"), (TextAlignment.Right, "right", "sf:text.alignright", "Right") }) Choice(r, glyph, null, name, align == a, () => _canvas.Style(x => x.Align = id));
            var plain = texts.Where(t => !t.Data.IsTable).ToList();
            if (plain.Count > 0)
            {
                var list = BoardLists.Of(plain[0].Data.Text);
                foreach (var (k, glyph, name) in new[] { (BoardLists.Kind.Dots, "sf:list.bullet", "List with dots"), (BoardLists.Kind.Numbers, "sf:list.number", "Numbered list"), (BoardLists.Kind.Boxes, "sf:checklist", "Checklist (click a box to tick it)") })
                    Choice(r, glyph, null, name, list == k, () => _canvas.StyleItems(plain, x => x.Text = BoardLists.Set(x.Text, list == k ? BoardLists.Kind.None : k)));
            }
            GlassButton? font = null; font = Choice(r, null, Words.Fonts.First(f => f.Id == d.Font || f.Id is null && d.Font is null).Name + " ▾", "Font", false, () => { });
            font.Click += () => ShowMenu(Words.Fonts.Select(f => new MenuItemSpec(f.Id == d.Font ? Glyph.Check : "", f.Name, () => _canvas.Style(x => x.Font = f.Id))).ToList(), font, "Font");
            if (texts.Any(t => t.Data.Kind != BoardItemKind.Text))
            {
                GlassButton? ink = null; ink = Choice(r, "sf:paintpalette", null, "Colour of the words", d.TextColor is not null, () => { });
                ink.Click += () => ShowMenu(new[] { (null, "Automatic"), ("#FF1C1C1E", "Black"), ("#FFFFFFFF", "White"), ("#FFFF3B30", "Red"), ("#FFFF9500", "Orange"), ("#FF30B350", "Green"), ("#FF007AFF", "Blue"), ("#FFAF52DE", "Purple") }.Select(c => new MenuItemSpec(c.Item1 == d.TextColor ? Glyph.Check : "", c.Item2, () => _canvas.Style(x => { if (x.Kind != BoardItemKind.Text) x.TextColor = c.Item1; }))).ToList(), ink, "Words");
            }
        }
        if (shapes.Count > 0)
        {
            var c = Skin.Parse(shapes[0].Data.Color, Colors.Transparent); var r = Row(card, "Fill"); int now = c.A == 0 ? 0 : c.A == 255 ? 2 : 1;
            foreach (var (i, name, alpha) in new[] { (0, "None", (byte)0), (1, "Light", (byte)0x30), (2, "Solid", (byte)255) }) Choice(r, null, name, "Fill: " + name.ToLowerInvariant(), now == i, () => _canvas.StyleItems(shapes, x => { var f = Skin.Parse(x.Stroke ?? x.Color, Colors.Gray); x.Color = Skin.ToHex(Color.FromArgb(alpha, f.R, f.G, f.B)); }));
            Choice(r, null, "No outline", "No outline", shapes.All(s => s.Data.Stroke is null), () => { bool off = shapes.All(s => s.Data.Stroke is null); _canvas.StyleItems(shapes, x => { if (off) { var f = Skin.Parse(x.Color, Colors.Gray); x.Stroke = Skin.ToHex(f.A == 255 ? Color.FromRgb((byte)(f.R * .7), (byte)(f.G * .7), (byte)(f.B * .7)) : Color.FromRgb(f.R, f.G, f.B)); } else { if (Skin.Parse(x.Color, Colors.Gray).A == 0) { var f = Skin.Parse(x.Stroke, Colors.Gray); x.Color = Skin.ToHex(Color.FromArgb(0x30, f.R, f.G, f.B)); } x.Stroke = null; } }); });
        }
        var outlined = shapes.Concat(lines).ToList();
        if (outlined.Count > 0)
        {
            var d = outlined[0].Data; var r = Row(card, "Line");
            foreach (var (id, name) in new[] { (null, "Plain"), ("dash", "Dashes"), ("dot", "Dots") }) Choice(r, null, name, "Line: " + name.ToLowerInvariant(), d.Dash == id, () => _canvas.StyleItems(outlined, x => x.Dash = id));
            Choice(r, Glyph.Minus, null, "Thinner line", false, () => _canvas.StyleItems(outlined, x => x.LineWidth = Math.Max(0.3, x.LineWidth / 1.4)));
            var w = Text($"{Math.Max(0.5, Math.Round(d.LineWidth * _canvas.Zoom * 2) / 2):0.#}", 14); w.MinWidth = 26; w.TextAlignment = TextAlignment.Center; w.VerticalAlignment = VerticalAlignment.Center; r.Children.Add(w);
            Choice(r, Glyph.Add, null, "Thicker line", false, () => _canvas.StyleItems(outlined, x => x.LineWidth = Math.Min(200, x.LineWidth * 1.4)));
        }
        if (all.Count > 0)
        {
            var r = Row(card, "See-through"); var was = all.Select(i => i.Data.Fade).ToList(); var items = all.ToList(); var slider = new GlassSlider(0, 90, Math.Round(was[0] * 100), 5) { MinWidth = 220 }; AutomationProperties.SetName(slider, "See-through");
            // It shows while it's dragged, and is one step to undo.
            slider.ValueChanged += v => { foreach (var i in items) { i.Data.Fade = v / 100; i.Apply(); } };
            slider.Committed += v => { for (int k = 0; k < items.Count; k++) items[k].Data.Fade = was[k]; if (was.Any(x => Math.Abs(x - v / 100) > 0.001)) _canvas.StyleItems(items, x => x.Fade = v / 100); else foreach (var i in items) i.Apply(); was = items.Select(i => i.Data.Fade).ToList(); };
            r.Children.Add(slider);
        }
        var look = Row(card, "Look"); Choice(look, "sf:eyedropper", "Copy look", "Copy this look (⌥⌘C)", false, _canvas.CopyStyle); var paste = Choice(look, "sf:paintbrush.fill", "Paste look", "Give this the copied look (⌥⌘V)", false, _canvas.PasteStyle); paste.IsEnabled = BoardCanvas.HasStyle;
    }

    // ───────── lining up, turning, groups ─────────

    void ArrangeMenu(FrameworkElement? anchor)
    {
        bool many = _canvas.CanAlign, three = _canvas.CanSpread; var m = new List<MenuItemSpec>();
        void A(string glyph, string text, BoardSnap.How how, bool can) => m.Add(new(glyph, text, () => _canvas.Align(how), can));
        A("sf:align.horizontal.left", "Left edges", BoardSnap.How.Left, many); A("sf:align.horizontal.center", "Middles, side to side", BoardSnap.How.Middle, many); A("sf:align.horizontal.right", "Right edges", BoardSnap.How.Right, many);
        A("sf:align.vertical.top", "Top edges", BoardSnap.How.Top, many); A("sf:align.vertical.center", "Middles, up and down", BoardSnap.How.Centre, many); A("sf:align.vertical.bottom", "Bottom edges", BoardSnap.How.Bottom, many);
        A("sf:distribute.horizontal.center", "Same gaps across", BoardSnap.How.SpreadAcross, three); A("sf:distribute.vertical.center", "Same gaps down", BoardSnap.How.SpreadDown, three);
        ShowMenu(m, anchor, "Line up");
    }

    // ───────── tables ─────────

    void TableMenu(FrameworkElement? anchor)
    {
        if (_canvas.SelectedTable is not { } t) return; var (r, c) = t.Cell; bool head = t.Data.HeadRow;
        ShowMenu(new List<MenuItemSpec>
        {
            new("sf:text.cursor", "Type in the table", () => _canvas.TypeIn(t), Hint: "Or double-click a cell"),
            new("sf:arrow.up", "Add a row above", () => _canvas.ChangeTable(true, true, true)), new("sf:arrow.down", "Add a row below", () => _canvas.ChangeTable(true, true), Hint: "Tab in the last cell"),
            new("sf:arrow.left", "Add a column before", () => _canvas.ChangeTable(false, true, true)), new("sf:arrow.right", "Add a column after", () => _canvas.ChangeTable(false, true)),
            new(head ? Glyph.Check : "", "First row is a heading", () => _canvas.StyleItems([t], d => d.HeadRow = !head)),
            new(Glyph.Delete, $"Remove row {r + 1}", () => _canvas.ChangeTable(true, false), t.Data.Rows!.Length > 1, Danger: true), new(Glyph.Delete, $"Remove column {c + 1}", () => _canvas.ChangeTable(false, false), t.Data.Cols!.Length > 1, Danger: true),
        }, anchor, "Table");
    }

    async Task InsertTable()
    {
        int rows = 3, cols = 3;
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Table", "Rows and columns can be added later. You can also paste cells from a spreadsheet straight onto the board."));
            void Count(string label, int now, int most, Action<int> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 8, 0, 0), MinHeight = 40 }; var t = Ui.Text(label, 15, Skin.Text); t.Width = 110; t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); g.Children.Add(t); var n = Ui.Text(now.ToString(), 15, Skin.Text); n.Width = 34; n.TextAlignment = TextAlignment.Right; n.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(n, Dock.Right); g.Children.Add(n);
                var sl = new GlassSlider(1, most, now, 1); AutomationProperties.SetName(sl, label); sl.ValueChanged += v => { set((int)v); n.Text = $"{v:0}"; }; g.Children.Add(sl); s.Children.Add(g);
            }
            Count("Columns", cols, 12, v => cols = v); Count("Rows", rows, 20, v => rows = v);
            var no = new GlassButton(null, "Cancel"); var ok = new GlassButton(null, "Add table", accent: true); no.Click += () => done(null); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, ok)); return s;
        }, 460);
        if (go == true) _canvas.InsertTable(Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat("", cols).ToArray()).ToList());
    }

    // ───────── cutting a picture ─────────

    async Task CropSheet()
    {
        if (_canvas.SelectedPicture is not { Bitmap: { } pic } it) return;
        var view = new CropView(pic, it.Data.Crop);
        var r = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Crop", "Drag the corners and sides. Nothing is thrown away: the rest of the picture can be brought back here.")); s.Children.Add(view);
            var all = new GlassButton(null, "Whole picture"); var no = new GlassButton(null, "Cancel"); var ok = new GlassButton(null, "Crop", accent: true); all.Click += () => done("all"); no.Click += () => done(null); ok.Click += () => done("ok"); s.Children.Add(SheetHost.Buttons(all, no, ok)); return s;
        }, 620);
        if (r is not null) _canvas.CropPicture(it, r == "all" ? null : view.Crop);
    }

    /// <summary>A picture with a frame to pull: what's outside is cut off.</summary>
    sealed class CropView : Control
    {
        readonly Bitmap _pic; double _l, _t, _r = 1, _b = 1; int _hx, _hy; bool _on; Point _from; (double, double, double, double) _was;
        public double[] Crop => [_l, _t, 1 - _r, 1 - _b];
        public CropView(Bitmap pic, double[]? crop)
        {
            _pic = pic; if (crop is { Length: 4 }) (_l, _t, _r, _b) = (crop[0], crop[1], 1 - crop[2], 1 - crop[3]); Height = 340; Margin = new Thickness(0, 10, 0, 4); Touch.SetDrags(this, true); Focusable = true; AutomationProperties.SetName(this, "Part to keep");
        }
        protected override Size MeasureOverride(Size s) => new(double.IsFinite(s.Width) ? s.Width : 560, 340);
        Rect Area { get { var b = new Rect(Bounds.Size).Deflate(14); double k = Math.Min(b.Width / _pic.Size.Width, b.Height / _pic.Size.Height); return b.CenterRect(new Rect(_pic.Size * k)); } }
        Rect Kept { get { var a = Area; return new Rect(a.X + _l * a.Width, a.Y + _t * a.Height, (_r - _l) * a.Width, (_b - _t) * a.Height); } }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var p = e.GetPosition(this); var k = Kept; static int Side(double v, double a, double b) => Math.Abs(v - a) < 20 && Math.Abs(v - a) <= Math.Abs(v - b) ? -1 : Math.Abs(v - b) < 20 ? 1 : 0;
            if (!k.Inflate(20).Contains(p)) return; _hx = Side(p.X, k.X, k.Right); _hy = Side(p.Y, k.Y, k.Bottom); _on = true; _from = p; _was = (_l, _t, _r, _b); e.Pointer.Capture(this); e.Handled = true;
        }
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (!_on) return; var a = Area; var d = e.GetPosition(this) - _from; double x = d.X / a.Width, y = d.Y / a.Height, lx = Math.Min(0.5, 24 / a.Width), ly = Math.Min(0.5, 24 / a.Height); (_l, _t, _r, _b) = _was;
            if (_hx == 0 && _hy == 0) { x = Math.Clamp(x, -_l, 1 - _r); y = Math.Clamp(y, -_t, 1 - _b); _l += x; _r += x; _t += y; _b += y; }
            if (_hx < 0) _l = Math.Clamp(_l + x, 0, _r - lx); if (_hx > 0) _r = Math.Clamp(_r + x, _l + lx, 1); if (_hy < 0) _t = Math.Clamp(_t + y, 0, _b - ly); if (_hy > 0) _b = Math.Clamp(_b + y, _t + ly, 1); InvalidateVisual();
        }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { _on = false; e.Pointer.Capture(null); }
        public override void Render(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); var a = Area; var k = Kept; dc.DrawImage(_pic, a); var dim = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0));
            foreach (var r in new[] { new Rect(a.X, a.Y, a.Width, k.Y - a.Y), new Rect(a.X, k.Bottom, a.Width, a.Bottom - k.Bottom), new Rect(a.X, k.Y, k.X - a.X, k.Height), new Rect(k.Right, k.Y, a.Right - k.Right, k.Height) }) if (r is { Width: > 0, Height: > 0 }) dc.DrawRectangle(dim, null, r);
            dc.DrawRectangle(null, new Pen(Brushes.White, 2), k); foreach (var x in new[] { k.X, k.Center.X, k.Right }) foreach (var y in new[] { k.Y, k.Center.Y, k.Bottom }) if (x != k.Center.X || y != k.Center.Y) dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), 1), new Point(x, y), 7, 7);
        }
    }

    // ───────── sharing ─────────

    string? _shared;
    /// <summary>Hands the board (or the selection) to macOS' share menu as a file made for it.</summary>
    async Task Share(bool pdf, Control at)
    {
        _canvas.EndEdit(); var (area, items, strokes) = ExportArea(_canvas.HasSelection ? 2 : 0); if (area.IsEmpty) { Toast("This board is empty"); return; }
        try
        {
            var plain = BoardRenderer.Plain(items); byte[] file;
            if (pdf) file = await BoardRenderer.Pdf(ExportPaging.Make(new BoardRect(area.X, area.Y, area.Width, area.Height), 1), _canvas.Doc.Name, plain, strokes.ToList(), _canvas.Doc.Layers);
            else { using var bmp = BoardRenderer.Render(area, 2, _canvas.BoardColor, plain, strokes.ToList(), false, _canvas.Doc.Layers); if (bmp is null) return; file = await Task.Run(() => BoardStore.EncodePng(bmp)); }
            ForgetShared(); _shared = Directory.CreateTempSubdirectory("arctolite-board-").FullName; var path = Path.Combine(_shared, SafeName(_canvas.Doc.Name) + (pdf ? ".pdf" : ".png")); await Task.Run(() => File.WriteAllBytes(path, file));
            if (!ShareMenu.Files(at, [path])) Toast("Sharing isn't available right now");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Log.Warn("Whiteboard share: " + ex.GetType().Name); Toast("Couldn't share: " + BoardStore.Why(ex)); }
    }
    /// <summary>The file made for the last share goes with the next one, or with the window.</summary>
    void ForgetShared() { if (_shared is { } d) { _shared = null; try { Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } }
}
