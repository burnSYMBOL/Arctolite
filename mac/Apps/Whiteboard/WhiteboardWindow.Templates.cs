using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.UI.Whiteboard;

/// <summary>Templates (new board or insert), the Insert menu, and the selection bar's shape / connector actions.</summary>
public sealed partial class WhiteboardWindow
{
    const string ConnectGlyph = "sf:arrow.right", BranchGlyph = "sf:arrow.triangle.branch", ShapesGlyph = "sf:square.on.circle", TemplateGlyph = "sf:rectangle.3.group";

    // ───────── templates ─────────

    /// <summary>The template picker; <paramref name="insert"/>: add it to the open board instead of starting a new one.</summary>
    async Task ChooseTemplate(bool insert)
    {
        var picked = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(insert ? "Insert a template" : "New board", insert ? "It goes next to what's already on the board." : "Start blank, on paper, or from a layout."));
            var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var t in BoardTemplates.All)
            {
                if (insert && t.Kind == BoardTemplate.Blank) continue;
                wrap.Children.Add(TemplateCard(t, () => done(t.Kind.ToString())));
            }
            s.Children.Add(wrap);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }, 720);
        if (picked is null || !Enum.TryParse<BoardTemplate>(picked, out var kind)) return;
        if (insert) _canvas.InsertTemplate(kind);
        else NewBoard(template: kind);
    }

    FrameworkElement TemplateCard(TemplateInfo t, Action pick)
    {
        var stack = new StackPanel();
        var preview = new Border { Width = 196, Height = 124, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(_canvas.BoardColor), BorderBrush = P.Line, BorderThickness = new Thickness(1), ClipToBounds = true };
        try { preview.Child = TemplatePreview(t.Kind); } catch (Exception ex) { Arctolite.Services.Log.Warn("Whiteboard template preview: " + ex.Message); }
        stack.Children.Add(preview);
        var name = Text(t.Name, 15, weight: FontWeights.SemiBold);
        name.Margin = new Thickness(4, 8, 0, 0);
        stack.Children.Add(name);
        var desc = Text(t.Description, 12, sub: true, wrap: true);
        desc.Margin = new Thickness(4, 2, 0, 0);
        desc.MaxWidth = 196;
        stack.Children.Add(desc);
        var card = new Border { Child = stack, Padding = new Thickness(8), Margin = new Thickness(4), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true };
        AutomationProperties.SetName(card, t.Name + " template");
        card.PointerEntered += (_, _) => card.Background = P.CardHover;
        card.PointerExited += (_, _) => card.Background = Brushes.Transparent;
        card.OnClick(() => { pick(); });
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; pick(); } };
        return card;
    }

    /// <summary>A small picture of a template: its real items drawn by the board renderer, or the paper pattern.</summary>
    UIElement TemplatePreview(BoardTemplate t)
    {
        var content = BoardCanvas.Template(t);
        var ink = P.IsLight ? Color.FromArgb(0x55, 0, 0, 0) : Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF);
        if (content.Items.Count == 0)
        {
            var bg = content.Background ?? BoardBackground.Plain;
            if (bg == BoardBackground.Plain) return new Border();
            return new Paper(bg, ink);
        }
        var items = content.Items.Select(d => new BoardItem(d) { LightBoard = P.IsLight }).ToList();
        var byId = items.Where(i => !i.IsConnector).ToDictionary(i => i.Data.Id);
        foreach (var c in items.Where(i => i.IsConnector))
        {
            if (!byId.TryGetValue(c.Data.From ?? "", out var a) || !byId.TryGetValue(c.Data.To ?? "", out var b)) continue;
            static BoardRect R(BoardItemData d) => new(d.X, d.Y, d.W, d.H);
            var pts = ConnectorGeometry.Route(R(a.Data), a.Data.Shape, R(b.Data), b.Data.Shape, c.Data.Route);
            c.SetRoute(pts.Select(p => new Point(p.X, p.Y)).ToList());
        }
        var bounds = BoardTemplates.Bounds(content.Items).Inflate(40, 40);
        var area = new Rect(bounds.X, bounds.Y, bounds.W, bounds.H);
        double scale = Math.Min(2 * 196 / area.Width, 2 * 124 / area.Height);
        // Draw on transparent, so connectors under items look as they will.
        var ordered = items.Where(i => i.IsConnector).Concat(items.Where(i => !i.IsConnector));
        var bmp = BoardRenderer.Render(area, scale, Colors.Transparent, BoardRenderer.Plain(ordered), new StrokeCollection(), false, Array.Empty<BoardLayerData>(), P.IsLight);
        return bmp is null ? new Border() : new Image { Source = bmp, Stretch = Stretch.Uniform, Margin = new Thickness(6) };
    }

    /// <summary>Dots, a grid or lines, small.</summary>
    sealed class Paper(BoardBackground bg, Color ink) : Control
    {
        public override void Render(DrawingContext dc)
        {
            const double tile = 16;
            var brush = new SolidColorBrush(ink); var pen = new Pen(brush, 1);
            if (bg == BoardBackground.Dots) { for (double y = tile / 2; y < Bounds.Height; y += tile) for (double x = tile / 2; x < Bounds.Width; x += tile) dc.DrawEllipse(brush, null, new Point(x, y), 1.3, 1.3); return; }
            for (double y = 0.5; y < Bounds.Height; y += tile) dc.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
            if (bg == BoardBackground.Grid) for (double x = 0.5; x < Bounds.Width; x += tile) dc.DrawLine(pen, new Point(x, 0), new Point(x, Bounds.Height));
        }
    }

    // ───────── insert menu ─────────

    void ShowInsertMenu(FrameworkElement? anchor)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(Glyph.Picture, "Picture…", () => _ = InsertPicture(), Hint: "Or drop / paste one"),
            new(Glyph.Document, "PDF pages…", () => _ = InsertPdf(), Hint: "Or drop a PDF"),
            new(Glyph.Globe, "Web link…", () => _ = InsertWebSnippet(), Hint: "Or paste an address"),
            new("", "Sticky note", () => { _canvas.Tool = BoardTool.Sticky; Toast("Click where the note goes"); }, Hint: "N"),
            new("", "Text", () => { _canvas.Tool = BoardTool.Text; Toast("Click where the text goes"); }, Hint: "T"),
            new(ShapesGlyph, "Shape, line or arrow…", () => _ = ChooseShape(), Hint: "S"),
            new(TableGlyph, "Table…", () => _ = InsertTable(), Hint: "Or paste cells"),
            new(BoxGlyph, "My things…", () => _ = MyThings(), Hint: "What you kept"),
            new(TemplateGlyph, "Template…", () => _ = ChooseTemplate(insert: true), Hint: "Planner, Kanban, mind map…"),
        }, anchor, "Insert");
    }

    /// <summary>Every shape in a sheet: the one that's clicked lands in the middle of the view.</summary>
    async Task ChooseShape()
    {
        var id = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Shapes", "Click one to put it on the board. To draw one in a size of your own, use the shape tool.")); s.Children.Add(ShapeList(x => done(x), "", free: false));
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no)); return s;
        }, 460);
        if (id is not null) _canvas.InsertForm(id);
    }

    // ───────── selection bar: shapes and connectors ─────────

    GlassButton? _connectButton, _branchButton, _lineButton;

    void AddSelectionExtras(Func<string, string, Action, bool, GlassButton> add)
    {
        _connectButton = add(ConnectGlyph, "Connect", () => _canvas.ConnectSelection(), false);
        _connectButton.ToolTip = "Join the two selected things with an arrow";
        _branchButton = add(BranchGlyph, "Branch", _canvas.AddBranch, false);
        _branchButton.ToolTip = "Add a connected idea (mind maps)";
        GlassButton? line = null;
        line = add("sf:line.diagonal", "Line", () => ConnectorMenu(line), false);
        _lineButton = line;
        _lineButton.ToolTip = "Connector style, arrows and label";
    }

    /// <summary>Shows the contextual buttons that fit the selection.</summary>
    void UpdateSelectionExtras()
    {
        int nodes = _canvas.SelectedItems.Count(i => !i.IsConnector);
        int conns = _canvas.SelectedConnectors.Count;
        bool onlyItems = _canvas.SelectedStrokes.Count == 0;
        if (_connectButton is not null) _connectButton.Visibility = onlyItems && nodes == 2 && conns == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_branchButton is not null)
            _branchButton.Visibility = onlyItems && nodes == 1 && conns == 0 && _canvas.SelectedItems.First(i => !i.IsConnector).Data.Kind is BoardItemKind.Shape or BoardItemKind.Sticky or BoardItemKind.Text
                ? Visibility.Visible : Visibility.Collapsed;
        if (_lineButton is not null) _lineButton.Visibility = conns > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ConnectorMenu(FrameworkElement? anchor)
    {
        var conns = _canvas.SelectedConnectors;
        if (conns.Count == 0) return;
        var first = conns[0].Data;
        MenuItemSpec RouteItem(ConnectorRoute r, string name) => new(first.Route == r ? Glyph.Check : "", name, () => _canvas.ChangeConnectors(d => d.Route = r));
        ShowMenu(new List<MenuItemSpec>
        {
            RouteItem(ConnectorRoute.Straight, "Straight"),
            RouteItem(ConnectorRoute.Elbow, "Elbow (right angles)"),
            RouteItem(ConnectorRoute.Curved, "Curved"),
            new(first.ArrowEnd ? Glyph.Check : "", "Arrow at the end", () => { bool on = !first.ArrowEnd; _canvas.ChangeConnectors(d => d.ArrowEnd = on); }),
            new(first.ArrowStart ? Glyph.Check : "", "Arrow at the start", () => { bool on = !first.ArrowStart; _canvas.ChangeConnectors(d => d.ArrowStart = on); }),
            new("", "Thicker", () => _canvas.ChangeConnectors(d => d.LineWidth = Math.Min(d.LineWidth * 1.5, 200))),
            new("", "Thinner", () => _canvas.ChangeConnectors(d => d.LineWidth = Math.Max(d.LineWidth / 1.5, 0.3))),
            new(Glyph.Rename, string.IsNullOrEmpty(first.Text) ? "Add a label…" : "Edit the label…", () => _ = LabelConnectors(first.Text)),
        }, anchor, "Connector");
    }

    async Task LabelConnectors(string current)
    {
        var text = await Sheets.Prompt("Connector label", "Label (e.g. Yes / No)", current ?? "", "Done");
        if (text is null) return;
        _canvas.ChangeConnectors(d => d.Text = text.Trim());
    }
}
