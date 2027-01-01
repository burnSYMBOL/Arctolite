using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// A sticky note, text box, picture, shape, connector or link card on the board: its saved data plus the element
/// that shows it. Notes, text boxes and shapes show plain text; a TextBox takes its place only while you type (a board can
/// hold thousands, and an editor each would be heavy).
/// A connector's line is worked out by the board (<see cref="SetRoute"/>) from the two items it joins.
/// </summary>
public sealed class BoardItem
{
    public BoardItemData Data { get; }
    public Border Element { get; }
    /// <summary>The box being typed in, while it is.</summary>
    public TextBox? Editor { get; private set; }
    /// <summary>Notes, text boxes and shapes can be typed in.</summary>
    public bool CanEdit => _text is not null || _table is not null;
    /// <summary>Tables: the grid with its texts, and the cell being typed in or last clicked.</summary>
    readonly TableView? _table;
    public (int Row, int Col) Cell { get; set; }
    readonly TextBlock? _text;
    /// <summary>What holds the text (or its editor).</summary>
    readonly Panel? _slot;
    public BitmapSource? Bitmap { get; }
    /// <summary>The picture file's bytes (kept as they came, saved under <see cref="BoardItemData.Image"/>).</summary>
    public byte[]? ImageBytes { get; }

    /// <summary>Shapes: the outline drawn behind the text.</summary>
    readonly Avalonia.Controls.Shapes.Path? _outline;
    /// <summary>Connectors: the line, its arrowheads and its label.</summary>
    readonly Avalonia.Controls.Shapes.Path? _line, _heads;
    readonly TextBlock? _label;
    readonly Border? _labelBox;
    /// <summary>Link cards: the title and address lines.</summary>
    readonly TextBlock? _linkTitle, _linkHost;

    /// <summary>A connector's points (world coordinates); empty until the board routes it, or when an end is missing.</summary>
    public IReadOnlyList<Point> Route { get; private set; } = Array.Empty<Point>();

    /// <summary>Is the board light (shape text and link cards pick a readable colour from it)?</summary>
    public bool LightBoard { get; set; } = true;

    public bool IsConnector => Data.Kind == BoardItemKind.Connector;

    public BoardItem(BoardItemData data, byte[]? imageBytes = null, BitmapSource? bitmap = null)
    {
        Data = data;
        ImageBytes = imageBytes;
        Element = new Border();
        switch (data.Kind)
        {
            case BoardItemKind.Image:
                Bitmap = bitmap ?? (imageBytes is null ? null : BoardStore.Decode(imageBytes, 0));
                Element.CornerRadius = new CornerRadius(4);
                Element.Child = Bitmap is null
                    ? new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Child = Ui.Icon(Glyph.Picture, 28, Brushes.Gray) }
                    : new PictureView(this, Bitmap);
                RenderOptions2.HighQuality(Element);
                break;
            case BoardItemKind.Shape when data.IsTable:
                _slot = new Panel { ClipToBounds = true };
                _slot.Children.Add(_table = new TableView(this));
                Element.Child = _slot;
                break;
            case BoardItemKind.Sticky:
            case BoardItemKind.Text:
            case BoardItemKind.Shape:
                _text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Skin.UiFont, IsHitTestVisible = false, Margin = new Thickness(PaddingOf(data.Kind)), TextTrimming = TextTrimming.CharacterEllipsis };
                _slot = new Panel { ClipToBounds = data.Kind != BoardItemKind.Text };
                _slot.Children.Add(_text);
                if (data.Kind == BoardItemKind.Sticky)
                {
                    Element.Child = _slot;
                    Element.CornerRadius = new CornerRadius(6);
                    Element.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 14, Color = Color.FromArgb(0x47, 0, 0, 0) });
                }
                else if (data.Kind == BoardItemKind.Shape)
                {
                    _outline = new Avalonia.Controls.Shapes.Path { Stretch = Stretch.None, IsHitTestVisible = false };
                    var grid = new Grid();
                    grid.Children.Add(_outline);
                    grid.Children.Add(_slot);
                    Element.Child = grid;
                }
                else
                {
                    Element.Child = _slot;
                    Element.BorderThickness = new Thickness(1.5);
                    Element.CornerRadius = new CornerRadius(6);
                    // A text box grows with its text: its height follows the layout.
                    Element.SizeChanged += (_, e) => { if (e.NewSize.Height > 0) Data.H = e.NewSize.Height; };
                }
                break;
            case BoardItemKind.Connector:
            {
                _line = new Avalonia.Controls.Shapes.Path { StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round, IsHitTestVisible = false };
                _heads = new Avalonia.Controls.Shapes.Path { StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false };
                _label = new TextBlock { FontFamily = Skin.UiFont, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
                _labelBox = new Border { Child = _label, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1), IsHitTestVisible = false };
                var c = new Canvas { IsHitTestVisible = false };
                c.Children.Add(_line);
                c.Children.Add(_heads);
                c.Children.Add(_labelBox);
                Element.Child = c;
                Element.IsHitTestVisible = false;
                break;
            }
            case BoardItemKind.Link:
            {
                Bitmap = bitmap ?? (imageBytes is null ? null : BoardStore.Decode(imageBytes, 0));
                Element.CornerRadius = new CornerRadius(14);
                Element.BorderThickness = new Thickness(1.5);
                Element.ClipToBounds = true;
                var g = new Grid();
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (Bitmap is not null)
                {
                    var img = new Image { Source = Bitmap, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
                    RenderOptions2.HighQuality(img);
                    g.Children.Add(img);
                }
                else g.Children.Add(FileCard.Is(data.Url) ? Ui.Icon("sf:doc", 28, Brushes.Gray) : Ui.Icon(Glyph.Globe, 40, Brushes.Gray));
                var text = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
                _linkTitle = new TextBlock { FontFamily = Skin.UiFont, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxHeight = 60 };
                _linkHost = new TextBlock { FontFamily = Skin.UiFont, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0) };
                text.Children.Add(_linkTitle);
                text.Children.Add(_linkHost);
                var footer = new Border { Child = text };
                Grid.SetRow(footer, 1);
                g.Children.Add(footer);
                Element.Child = g;
                break;
            }
        }
        ApplyCore();
    }

    /// <summary>Called after every <see cref="Apply"/> (the board re-culls the item and moves connectors with it).</summary>
    public Action<BoardItem>? OnApplied;

    /// <summary>Copies the saved data (place, size, colour, text) onto the element.</summary>
    public void Apply()
    {
        ApplyCore();
        OnApplied?.Invoke(this);
    }

    /// <summary>A readable text colour on <paramref name="fill"/> (see-through fills take the board's text colour).</summary>
    public static Color TextOn(Color fill, bool lightBoard)
    {
        if (fill.A < 0x99) return lightBoard ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White;
        double lum = (0.299 * fill.R + 0.587 * fill.G + 0.114 * fill.B) / 255;
        return lum > 0.6 ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White;
    }

    void ApplyCore()
    {
        Element.Opacity = 1 - Math.Clamp(Data.Fade, 0, 0.9);
        if (IsConnector) { ApplyConnector(); return; }
        Element.RenderTransformOrigin = RelativePoint.Center;
        Element.RenderTransform = Data.Turn == 0 ? null : new RotateTransform(Data.Turn);
        if (_table is not null) { _table.InvalidateVisual(); if (Editor is not null) PlaceCell(Editor); }
        if (Element.Child is PictureView v) v.InvalidateVisual();
        Canvas.SetLeft(Element, Data.X);
        Canvas.SetTop(Element, Data.Y);
        Element.Width = Math.Max(24, Data.W);
        if (Data.Kind == BoardItemKind.Text) Element.Height = double.NaN;
        else Element.Height = Math.Max(24, Data.H);
        if (_text is not null)
        {
            if (Editor is null) _text.Text = Data.Text;
            _text.FontSize = Math.Max(1, Data.FontSize); _text.LineHeight = BoardRenderer.LineHeight(Data.FontSize);
            if (Data.Kind == BoardItemKind.Text) _slot!.MinHeight = Data.FontSize * 1.6;
            var c = Skin.Parse(Data.Color, Colors.Black);
            switch (Data.Kind)
            {
                case BoardItemKind.Sticky:
                    Element.Background = new SolidColorBrush(c);
                    _text.Foreground = BoardRenderer.StickyText;
                    break;
                case BoardItemKind.Shape:
                {
                    var r = new Rect(0, 0, Math.Max(24, Data.W), Math.Max(24, Data.H));
                    double lw = Math.Max(0.5, Data.LineWidth);
                    var inner = r;
                    inner = inner.Inflate(-lw / 2);
                    if (inner.Width <= 0 || inner.Height <= 0) inner = r;
                    _outline!.Data = ShapeGeometry(Data, inner);
                    _outline.Fill = new SolidColorBrush(c);
                    _outline.Stroke = Data.Stroke is { } s ? new SolidColorBrush(Skin.Parse(s, Colors.Gray)) : null;
                    _outline.StrokeThickness = lw;
                    _outline.StrokeDashArray = DashOf(Data.Dash) is { } dash ? new Avalonia.Collections.AvaloniaList<double>(dash) : null; _outline.StrokeLineCap = Data.Dash is null ? PenLineCap.Flat : PenLineCap.Round;
                    _text.Foreground = new SolidColorBrush(TextOn(c, LightBoard));
                    _text.TextAlignment = TextAlignment.Center;
                    _text.VerticalAlignment = Data.TextTop ? VerticalAlignment.Top : VerticalAlignment.Center;
                    // Text in a diamond or ellipse stays inside its middle.
                    double inset = Data.Shape is BoardShape.Diamond or BoardShape.Ellipse ? 0.15 : 0;
                    _slot!.Margin = new Thickness(r.Width * inset, Data.TextTop ? 4 : r.Height * inset * 0.5, r.Width * inset, Data.TextTop ? 4 : r.Height * inset * 0.5);
                    if (BoardForms.Find(Data.Form) is { } form) _slot.Margin = new Thickness(r.Width * form.Inside.L, r.Height * form.Inside.T, r.Width * (1 - form.Inside.R), r.Height * (1 - form.Inside.B));
                    break;
                }
                default:
                    if (Data.Color == "auto") c = LightBoard ? Colors.Black : Colors.White;
                    _text.Foreground = new SolidColorBrush(c);
                    break;
            }
            var say = Words.Of(Data);
            _text.FontWeight = say.Weight; _text.FontStyle = say.Style; _text.TextDecorations = say.Lines; _text.FontFamily = say.Font; _text.TextAlignment = say.Align;
            if (Data.TextColor is { } own && Data.Kind != BoardItemKind.Text) _text.Foreground = new SolidColorBrush(Skin.Parse(own, Colors.Gray));
            if (Editor is not null) Match(Editor);
        }
        if (Data.Kind == BoardItemKind.Link && _linkTitle is not null && _linkHost is not null)
        {
            Element.Background = new SolidColorBrush(LightBoard ? Color.FromRgb(0xF7, 0xF7, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2E));
            Element.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x8E, 0x8E, 0x93));
            var fg = new SolidColorBrush(LightBoard ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White);
            _linkTitle.Text = string.IsNullOrWhiteSpace(Data.Text) ? Data.Url ?? "" : Data.Text;
            _linkHost.Text = FileCard.Line(Data.Url);
            double scale = Math.Max(0.2, Data.W / 360);
            _linkTitle.FontSize = 17 * scale;
            _linkHost.FontSize = 13 * scale;
            _linkTitle.MaxHeight = 50 * scale;
            _linkTitle.Foreground = fg;
            _linkHost.Foreground = fg;
        }
    }

    /// <summary>Dashes and gaps, in line widths; null for a plain line.</summary>
    public static double[]? DashOf(string? dash) => dash switch { "dash" => [3, 2.6], "dot" => [0.01, 2.2], _ => null };

    /// <summary>An item's outline in a rectangle: one of the shape list's, or a plain one.</summary>
    public static Geometry ShapeGeometry(BoardItemData d, Rect r) => BoardForms.Find(d.Form) is { } f
        ? Lines(f.Figures.Select(g => (g.Points.Select(p => new Point(r.X + p.X * r.Width, r.Y + p.Y * r.Height)).ToArray(), g.Closed)).ToList())
        : ShapeGeometry(d.Shape, r);

    /// <summary>A shape's outline in a rectangle.</summary>
    public static Geometry ShapeGeometry(BoardShape shape, Rect r)
    {
        double corner = Math.Min(24, Math.Min(r.Width, r.Height) / 4);
        Geometry g = shape switch
        {
            BoardShape.Ellipse => new EllipseGeometry(r),
            BoardShape.Rounded => new RectangleGeometry(r, corner, corner),
            BoardShape.Diamond => Polygon(new Point(r.X + r.Width / 2, r.Y), new Point(r.Right, r.Y + r.Height / 2), new Point(r.X + r.Width / 2, r.Bottom), new Point(r.X, r.Y + r.Height / 2)),
            _ => new RectangleGeometry(r),
        };
        return g;
    }

    /// <summary>The corners of the outlines made here, for the SVG export (a geometry doesn't tell its own).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Geometry, List<(Point[] Points, bool Closed)>> Corners = new();

    public static Geometry Lines(List<(Point[] Points, bool Closed)> figures)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
            foreach (var (pts, closed) in figures)
            {
                c.BeginFigure(pts[0], closed);
                for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i]);
                c.EndFigure(closed);
            }
        Corners.Add(g, figures);
        return g;
    }

    /// <summary>The path data of an outline made here.</summary>
    public static string SvgOf(Geometry g)
    {
        static string N(double v) => Math.Round(v, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        return Corners.TryGetValue(g, out var f) ? string.Join(" ", f.Select(x => "M" + string.Join(" L", x.Points.Select(p => N(p.X) + "," + N(p.Y))) + (x.Closed ? " Z" : ""))) : "";
    }

    static Geometry Polygon(params Point[] pts) => Lines([(pts, true)]);

    /// <summary>A connector's line and arrowheads (world coordinates, shifted by <paramref name="origin"/>).</summary>
    public static (Geometry line, Geometry heads) ConnectorGeometryFor(IReadOnlyList<Point> route, BoardItemData d, Vector origin = default)
    {
        var line = new List<(Point[], bool)>(); var heads = new List<(Point[], bool)>();
        if (route.Count >= 2)
        {
            line.Add((route.Select(p => p - origin).ToArray(), false));
            double size = Math.Max(10, d.LineWidth * 4.5);
            void Head(Point from, Point tip)
            {
                var (l, r) = ConnectorGeometry.Head((from.X, from.Y), (tip.X, tip.Y), size);
                heads.Add(([new Point(l.X, l.Y) - origin, tip - origin, new Point(r.X, r.Y) - origin], true));
            }
            if (d.ArrowEnd) Head(route[^2], route[^1]);
            if (d.ArrowStart) Head(route[1], route[0]);
        }
        return (Lines(line), Lines(heads));
    }

    /// <summary>Sets a connector's route (from the board) and redraws it.</summary>
    public void SetRoute(IReadOnlyList<Point> route)
    {
        if (!IsConnector) return;
        Route = route;
        if (route.Count >= 2)
        {
            double x0 = route.Min(p => p.X), y0 = route.Min(p => p.Y), x1 = route.Max(p => p.X), y1 = route.Max(p => p.Y);
            Data.X = x0; Data.Y = y0; Data.W = x1 - x0; Data.H = y1 - y0;
        }
        ApplyCore();
    }

    void ApplyConnector()
    {
        if (_line is null || _heads is null || _label is null || _labelBox is null) return;
        if (Route.Count < 2) { Element.Width = Element.Height = 0; return; }
        // The element sits at the route's box, padded so arrowheads and the label aren't clipped.
        double pad = Math.Max(24, Data.LineWidth * 6) + Data.FontSize * 2;
        var origin = new Vector(Data.X - pad, Data.Y - pad);
        Canvas.SetLeft(Element, origin.X);
        Canvas.SetTop(Element, origin.Y);
        Element.Width = Data.W + 2 * pad;
        Element.Height = Data.H + 2 * pad;
        var (line, heads) = ConnectorGeometryFor(Route, Data, origin);
        var brush = new SolidColorBrush(Skin.Parse(Data.Color, Colors.Gray));
        _line.Data = line;
        _line.Stroke = brush;
        _line.StrokeThickness = Math.Max(0.5, Data.LineWidth);
        _line.StrokeDashArray = DashOf(Data.Dash) is { } dash ? new Avalonia.Collections.AvaloniaList<double>(dash) : null;
        _heads.Data = heads;
        _heads.Fill = brush;
        _heads.Stroke = brush;
        _heads.StrokeThickness = Math.Max(0.5, Data.LineWidth) / 2;
        _label.Text = Data.Text ?? "";
        _labelBox.Visibility = string.IsNullOrEmpty(Data.Text) ? Visibility.Collapsed : Visibility.Visible;
        if (!string.IsNullOrEmpty(Data.Text))
        {
            _label.FontSize = Math.Max(4, Data.FontSize);
            _label.Foreground = brush;
            _labelBox.Background = new SolidColorBrush(LightBoard ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x1E));
            var (mx, my) = ConnectorGeometry.Middle(Route.Select(p => (p.X, p.Y)).ToList());
            _labelBox.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(_labelBox, mx - origin.X - _labelBox.DesiredSize.Width / 2);
            Canvas.SetTop(_labelBox, my - origin.Y - _labelBox.DesiredSize.Height / 2);
        }
    }

    /// <summary>The upright box around the item, however it's turned.</summary>
    public Rect Bounds { get { var b = Box; if (Data.Turn == 0 || IsConnector) return b; var t = BoardTurn.Around(new BoardRect(b.X, b.Y, b.Width, b.Height), Data.Turn); return new Rect(t.X, t.Y, t.W, t.H); } }

    /// <summary>The item's own box, before it's turned about its middle.</summary>
    public Rect Box => IsConnector
        ? (Route.Count >= 2 ? new Rect(Data.X, Data.Y, Math.Max(1, Data.W), Math.Max(1, Data.H)) : Rect.Empty)
        : new(Data.X, Data.Y, Math.Max(24, Data.W), Math.Max(24, Data.Kind == BoardItemKind.Text && Element.ActualHeight > 0 ? Element.ActualHeight : Data.H));

    /// <summary>A place on the board as it is for the unturned item.</summary>
    public Point Upright(Point w) { if (Data.Turn == 0) return w; var c = Box.Center; var (x, y) = BoardTurn.About((w.X, w.Y), (c.X, c.Y), -Data.Turn); return new Point(x, y); }

    /// <summary>Is the world point on this item (a connector: near its line)?</summary>
    public bool Hit(Point w, double tolerance)
    {
        if (!IsConnector) return Box.Contains(Upright(w));
        if (Route.Count < 2) return false;
        return ConnectorGeometry.Distance(Route.Select(p => (p.X, p.Y)).ToList(), w.X, w.Y) <= tolerance + Data.LineWidth / 2;
    }

    public bool IsEditing => Editor is not null;

    static double PaddingOf(BoardItemKind k) => k == BoardItemKind.Text ? 6 : 14;

    /// <summary>The editor looks exactly like the text it stands in for.</summary>
    void Match(TextBox e)
    {
        if (_text is null) { PlaceCell(e); return; }
        e.FontStyle = _text.FontStyle; e.FontFamily = _text.FontFamily;
        e.FontSize = _text!.FontSize; e.LineHeight = _text.LineHeight; e.FontWeight = _text.FontWeight; e.Foreground = _text.Foreground; e.CaretBrush = _text.Foreground;
        e.TextAlignment = _text.TextAlignment; e.VerticalAlignment = Data.Kind == BoardItemKind.Shape ? _text.VerticalAlignment : VerticalAlignment.Stretch;
    }

    /// <summary>Starts typing in the note, text box or shape (caret at the end).</summary>
    public void BeginEdit()
    {
        if (!CanEdit || Editor is not null) return;
        var e = new TextBox
        {
            Text = EditText, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, AcceptsTab = false, FontFamily = Skin.UiFont, Padding = new Thickness(PaddingOf(Data.Kind)), Margin = default,
            MinHeight = 0, MinWidth = 0, SelectionBrush = Skin.AccentBrush, Classes = { "plain" },
        };
        ScrollViewer.SetVerticalScrollBarVisibility(e, ScrollBarVisibility.Hidden); ScrollViewer.SetHorizontalScrollBarVisibility(e, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(e, "Text");
        Editor = e;
        Match(e);
        if (_text is not null) _text.IsVisible = false; else _table!.InvalidateVisual();
        e.AddHandler(InputElement.KeyDownEvent, OnEditorKey, RoutingStrategies.Tunnel);
        _slot!.Children.Add(e);
        if (Data.Kind == BoardItemKind.Text) Element.BorderBrush = Skin.AccentBrush;
        void Go() { e.Focus(); e.CaretIndex = e.Text?.Length ?? 0; }
        if (e.IsAttachedToVisualTree()) Dispatcher.UIThread.Post(Go, DispatcherPriority.Input); else e.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(Go, DispatcherPriority.Input);
    }

    /// <summary>What is typed in: the text, or a table's cell.</summary>
    string EditText
    {
        get => _table is null ? Data.Text : BoardTable.Cells(Data)[Cell.Row][Cell.Col];
        set { if (_table is null) { Data.Text = value; return; } var c = BoardTable.Cells(Data); c[Cell.Row][Cell.Col] = value; Data.Text = BoardTable.Text(c); }
    }

    /// <summary>Copies what's in the editor into the data (typing goes on).</summary>
    // (Line ends written on Windows stay as they were unless something was typed.)
    public void Commit() { if (Editor is { } e && TextOf(e) != EditText.Replace("\r\n", "\n")) EditText = TextOf(e); }

    /// <summary>Stops typing; the text is copied into the data.</summary>
    public void EndEdit()
    {
        if (Editor is not { } e) return;
        Commit();
        Editor = null;
        _slot!.Children.Remove(e);
        if (_text is not null) { _text.Text = Data.Text; _text.IsVisible = true; } else { FitRows(); Apply(); }
        Element.BorderBrush = null;
    }

    /// <summary>What's in the editor, with line ends as board files have them.</summary>
    public static string TextOf(TextBox e) => (e.Text ?? "").Replace("\r\n", "\n");

    // ───────── lists ─────────

    static void OnEditorKey(object? sender, KeyEventArgs k)
    {
        // Return goes on with a list: its next dot, number or box.
        if (sender is not TextBox e || k.Key != Key.Return || k.KeyModifiers != KeyModifiers.None || e.SelectionStart != e.SelectionEnd) return;
        if (BoardLists.Next(TextOf(e), e.CaretIndex) is not { } next) return;
        k.Handled = true; e.Text = next.Text; e.CaretIndex = next.Caret;
    }

    /// <summary>A click on a list's box ticks it. False when there is none there.</summary>
    public bool Tick(Point w)
    {
        if (_text is null || Editor is not null || BoardLists.Of(Data.Text) != BoardLists.Kind.Boxes || Element.TransformToVisual(_text) is not { } to) return false;
        var p = to.Transform(Upright(w) - Box.TopLeft); if (p.Y < 0 || p.Y > _text.TextLayout.Height || p.X < -4) return false;
        var hit = _text.TextLayout.HitTestPoint(new Point(Math.Max(0, p.X), p.Y)); int line = hit.TextPosition == 0 ? 0 : Data.Text.LastIndexOf('\n', Math.Min(hit.TextPosition, Data.Text.Length) - 1) + 1;
        // Only on the mark itself, not on its words.
        if (hit.TextPosition - line > 1 || BoardLists.Tick(Data.Text, line) is not { } now) return false;
        var box = _text.TextLayout.HitTestTextPosition(line); if (p.X > box.X + Data.FontSize * 1.3) return false;
        Data.Text = now; return true;
    }

    // ───────── tables ─────────

    /// <summary>The cell at a place on the board.</summary>
    public (int Row, int Col) CellAt(Point w)
    {
        var b = Box; var p = Upright(w) - b.TopLeft; var (x, y) = BoardTable.Lines(Data, b.Width, b.Height);
        return (Math.Clamp(Array.FindLastIndex(y, v => v <= p.Y), 0, y.Length - 2), Math.Clamp(Array.FindLastIndex(x, v => v <= p.X), 0, x.Length - 2));
    }

    void PlaceCell(TextBox e)
    {
        var b = Box; var (x, y) = BoardTable.Lines(Data, b.Width, b.Height); var (r, c) = Cell; var say = Words.Of(Data, r);
        e.HorizontalAlignment = HorizontalAlignment.Left; e.VerticalAlignment = VerticalAlignment.Top; e.Margin = new Thickness(x[c], y[r], 0, 0); e.Width = x[c + 1] - x[c]; e.MinHeight = y[r + 1] - y[r]; e.Padding = new Thickness(BoardRenderer.CellPad(Data.FontSize));
        e.FontSize = Data.FontSize; e.LineHeight = BoardRenderer.LineHeight(Data.FontSize); e.FontWeight = say.Weight; e.FontStyle = say.Style; e.FontFamily = say.Font; e.TextAlignment = say.Align;
        e.Foreground = e.CaretBrush = new SolidColorBrush(BoardRenderer.CellColor(Data, LightBoard));
    }

    /// <summary>Rows grow until every cell's text fits.</summary>
    public void FitRows()
    {
        if (!Data.IsTable) return;
        var cells = BoardTable.Cells(Data); var (x, y) = BoardTable.Lines(Data, Data.W, Data.H); double pad = BoardRenderer.CellPad(Data.FontSize);
        for (int r = 0; r < cells.Length; r++)
        {
            double need = 0; for (int c = 0; c < cells[r].Length; c++) need = Math.Max(need, BoardRenderer.TextHeight(cells[r][c], x[c + 1] - x[c] - 2 * pad, Data.FontSize, Words.Of(Data, r)) + 2 * pad);
            if (need > y[r + 1] - y[r] + 0.5) BoardTable.Resize(Data, true, r, need - (y[r + 1] - y[r]), 1);
        }
    }

    sealed class TableView(BoardItem it) : Control
    {
        public override void Render(DrawingContext dc) => BoardRenderer.PaintTable(dc, it.Data, new Rect(Bounds.Size), it.LightBoard, it.Editor is null ? null : it.Cell);
    }

    /// <summary>A picture, or the part of it that isn't cut off.</summary>
    sealed class PictureView(BoardItem it, Bitmap pic) : Control
    {
        public override void Render(DrawingContext dc)
        {
            var s = pic.Size; var from = it.Data.Crop is { Length: 4 } c ? new Rect(c[0] * s.Width, c[1] * s.Height, Math.Max(1, (1 - c[0] - c[2]) * s.Width), Math.Max(1, (1 - c[1] - c[3]) * s.Height)) : new Rect(s);
            dc.DrawImage(pic, from, new Rect(Bounds.Size));
        }
    }
}

/// <summary>How an item's words look: worked out in one place for the screen, pictures, PDF and SVG.</summary>
readonly record struct Words(FontFamily Font, FontWeight Weight, FontStyle Style, TextDecorationCollection? Lines, TextAlignment Align)
{
    public static readonly (string? Id, string Name)[] Fonts = [(null, "Plain"), ("serif", "Serif"), ("round", "Rounded"), ("hand", "Handwritten"), ("mono", "Typewriter")];
    static readonly Dictionary<string, FontFamily> Families = new() { ["serif"] = new("Georgia"), ["round"] = new("Arial Rounded MT Bold"), ["hand"] = new("Noteworthy"), ["mono"] = new("Menlo") };
    static readonly TextDecorationCollection Both = [.. TextDecorations.Underline, .. TextDecorations.Strikethrough];
    public static FontFamily Family(string? font) => font is not null && Families.TryGetValue(font, out var f) ? f : Skin.UiFont;

    /// <param name="row">A table's row (its first may be a heading).</param>
    public static Words Of(BoardItemData d, int row = -1)
    {
        bool head = d.IsTable ? d.HeadRow && row == 0 : d.TextTop && d.Kind == BoardItemKind.Shape;
        var align = d.Align switch { "left" => TextAlignment.Left, "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => d.Kind == BoardItemKind.Shape && !d.IsTable ? TextAlignment.Center : TextAlignment.Left };
        return new(Family(d.Font), d.Bold ? FontWeight.Bold : head ? FontWeight.SemiBold : FontWeight.Normal, d.Italic ? FontStyle.Italic : FontStyle.Normal, d.Underline && d.Strike ? Both : d.Underline ? TextDecorations.Underline : d.Strike ? TextDecorations.Strikethrough : null, align);
    }
}
