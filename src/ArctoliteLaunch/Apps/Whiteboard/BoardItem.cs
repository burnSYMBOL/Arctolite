using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// A sticky note, text box, picture, shape, connector or link card on the board: its saved data plus the element
/// that shows it. Notes, text boxes and shapes hold a TextBox that is read-only (and ignores input) until you edit it.
/// A connector's line is worked out by the board (<see cref="SetRoute"/>) from the two items it joins.
/// </summary>
public sealed class BoardItem
{
    public BoardItemData Data { get; }
    public Border Element { get; }
    public TextBox? Editor { get; }
    public BitmapSource? Bitmap { get; }
    /// <summary>The picture file's bytes (kept as they came, saved under <see cref="BoardItemData.Image"/>).</summary>
    public byte[]? ImageBytes { get; }

    /// <summary>Shapes: the outline drawn behind the text.</summary>
    readonly System.Windows.Shapes.Path? _outline;
    /// <summary>Connectors: the line, its arrowheads and its label.</summary>
    readonly System.Windows.Shapes.Path? _line, _heads;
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
        Element = new Border { SnapsToDevicePixels = false };
        switch (data.Kind)
        {
            case BoardItemKind.Image:
                Bitmap = bitmap ?? (imageBytes is null ? null : BoardStore.Decode(imageBytes, 0));
                Element.CornerRadius = new CornerRadius(4);
                Element.Child = Bitmap is null
                    ? new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Child = Ui.Icon(Glyph.Picture, 28, Brushes.Gray) }
                    : new Image { Source = Bitmap, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(Element, BitmapScalingMode.HighQuality);
                break;
            case BoardItemKind.Sticky:
            case BoardItemKind.Text:
            case BoardItemKind.Shape:
                Editor = new TextBox
                {
                    Text = data.Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true, AcceptsTab = false, IsReadOnly = true, IsHitTestVisible = false, Focusable = true, FontFamily = Theme.UiFont,
                    FontSize = data.FontSize, Padding = new Thickness(data.Kind == BoardItemKind.Text ? 4 : 12), VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, SelectionBrush = Theme.AccentBrush, FocusVisualStyle = null,
                };
                if (data.Kind == BoardItemKind.Sticky)
                {
                    Element.Child = Editor;
                    Element.CornerRadius = new CornerRadius(6);
                    Element.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.28, RenderingBias = RenderingBias.Performance };
                    Editor.VerticalContentAlignment = VerticalAlignment.Top;
                }
                else if (data.Kind == BoardItemKind.Shape)
                {
                    _outline = new System.Windows.Shapes.Path { Stretch = Stretch.None, IsHitTestVisible = false };
                    var grid = new Grid();
                    grid.Children.Add(_outline);
                    grid.Children.Add(Editor);
                    Element.Child = grid;
                }
                else
                {
                    Element.Child = Editor;
                    Element.BorderThickness = new Thickness(1.5);
                    Element.CornerRadius = new CornerRadius(6);
                    Editor.MinHeight = data.FontSize * 1.6;
                    // A text box grows with its text: its height follows the layout.
                    Element.SizeChanged += (_, e) => { if (e.NewSize.Height > 0) Data.H = e.NewSize.Height; };
                }
                break;
            case BoardItemKind.Connector:
            {
                _line = new System.Windows.Shapes.Path { StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
                _heads = new System.Windows.Shapes.Path { StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
                _label = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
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
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    g.Children.Add(img);
                }
                else g.Children.Add(Ui.Icon(Glyph.Globe, 40, Brushes.Gray));
                var text = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
                _linkTitle = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxHeight = 60 };
                _linkHost = new TextBlock { FontFamily = Theme.UiFont, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0) };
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
        if (IsConnector) { ApplyConnector(); return; }
        Canvas.SetLeft(Element, Data.X);
        Canvas.SetTop(Element, Data.Y);
        Element.Width = Math.Max(24, Data.W);
        if (Data.Kind == BoardItemKind.Text) Element.Height = double.NaN;
        else Element.Height = Math.Max(24, Data.H);
        if (Editor is not null)
        {
            if (Editor.Text != Data.Text) Editor.Text = Data.Text;
            Editor.FontSize = Data.FontSize;
            var c = Theme.Parse(Data.Color, Colors.Black);
            switch (Data.Kind)
            {
                case BoardItemKind.Sticky:
                    Element.Background = new SolidColorBrush(c);
                    Editor.Foreground = BoardRenderer.StickyText;
                    Editor.CaretBrush = BoardRenderer.StickyText;
                    break;
                case BoardItemKind.Shape:
                {
                    var r = new Rect(0, 0, Math.Max(24, Data.W), Math.Max(24, Data.H));
                    double lw = Math.Max(0.5, Data.LineWidth);
                    var inner = r;
                    inner.Inflate(-lw / 2, -lw / 2);
                    if (inner.Width <= 0 || inner.Height <= 0) inner = r;
                    _outline!.Data = ShapeGeometry(Data.Shape, inner);
                    _outline.Fill = new SolidColorBrush(c);
                    _outline.Stroke = Data.Stroke is { } s ? new SolidColorBrush(Theme.Parse(s, Colors.Gray)) : null;
                    _outline.StrokeThickness = lw;
                    var fg = new SolidColorBrush(TextOn(c, LightBoard));
                    Editor.Foreground = fg;
                    Editor.CaretBrush = fg;
                    Editor.TextAlignment = TextAlignment.Center;
                    Editor.VerticalAlignment = Data.TextTop ? VerticalAlignment.Top : VerticalAlignment.Center;
                    // Text in a diamond or ellipse stays inside its middle.
                    double inset = Data.Shape is BoardShape.Diamond or BoardShape.Ellipse ? 0.15 : 0;
                    Editor.Margin = new Thickness(r.Width * inset, Data.TextTop ? 4 : r.Height * inset * 0.5, r.Width * inset, Data.TextTop ? 4 : r.Height * inset * 0.5);
                    Editor.FontWeight = Data.TextTop ? FontWeights.SemiBold : FontWeights.Normal;
                    break;
                }
                default:
                    if (Data.Color == "auto") c = LightBoard ? Colors.Black : Colors.White;
                    Editor.Foreground = new SolidColorBrush(c);
                    Editor.CaretBrush = Editor.Foreground;
                    break;
            }
        }
        if (Data.Kind == BoardItemKind.Link && _linkTitle is not null && _linkHost is not null)
        {
            Element.Background = new SolidColorBrush(LightBoard ? Color.FromRgb(0xF7, 0xF7, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2E));
            Element.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x8E, 0x8E, 0x93));
            var fg = new SolidColorBrush(LightBoard ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White);
            _linkTitle.Text = string.IsNullOrWhiteSpace(Data.Text) ? Data.Url ?? "" : Data.Text;
            _linkHost.Text = WebSnippet.Host(Data.Url ?? "");
            double scale = Math.Max(0.2, Data.W / 360);
            _linkTitle.FontSize = 17 * scale;
            _linkHost.FontSize = 13 * scale;
            _linkTitle.MaxHeight = 50 * scale;
            _linkTitle.Foreground = fg;
            _linkHost.Foreground = fg;
        }
    }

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
        g.Freeze();
        return g;
    }

    static Geometry Polygon(params Point[] pts)
    {
        var sg = new StreamGeometry();
        using (var ctx = sg.Open())
        {
            ctx.BeginFigure(pts[0], true, true);
            ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
        }
        return sg;
    }

    /// <summary>A connector's line and arrowheads (world coordinates, shifted by <paramref name="origin"/>).</summary>
    public static (Geometry line, Geometry heads) ConnectorGeometryFor(IReadOnlyList<Point> route, BoardItemData d, Vector origin = default)
    {
        var line = new StreamGeometry();
        var heads = new StreamGeometry();
        if (route.Count >= 2)
        {
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(route[0] - origin, false, false);
                ctx.PolyLineTo(route.Skip(1).Select(p => p - origin).ToList(), true, true);
            }
            double size = Math.Max(10, d.LineWidth * 4.5);
            using var hc = heads.Open();
            void Head(Point from, Point tip)
            {
                var (l, r) = ConnectorGeometry.Head((from.X, from.Y), (tip.X, tip.Y), size);
                hc.BeginFigure(new Point(l.X, l.Y) - origin, true, true);
                hc.LineTo(tip - origin, true, true);
                hc.LineTo(new Point(r.X, r.Y) - origin, true, true);
            }
            if (d.ArrowEnd) Head(route[^2], route[^1]);
            if (d.ArrowStart) Head(route[1], route[0]);
        }
        line.Freeze();
        heads.Freeze();
        return (line, heads);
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
        var brush = new SolidColorBrush(Theme.Parse(Data.Color, Colors.Gray));
        _line.Data = line;
        _line.Stroke = brush;
        _line.StrokeThickness = Math.Max(0.5, Data.LineWidth);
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

    public Rect Bounds => IsConnector
        ? (Route.Count >= 2 ? new Rect(Data.X, Data.Y, Math.Max(1, Data.W), Math.Max(1, Data.H)) : Rect.Empty)
        : new(Data.X, Data.Y, Math.Max(24, Data.W), Math.Max(24, Data.Kind == BoardItemKind.Text && Element.ActualHeight > 0 ? Element.ActualHeight : Data.H));

    /// <summary>Is the world point on this item (a connector: near its line)?</summary>
    public bool Hit(Point w, double tolerance)
    {
        if (!IsConnector) return Bounds.Contains(w);
        if (Route.Count < 2) return false;
        return ConnectorGeometry.Distance(Route.Select(p => (p.X, p.Y)).ToList(), w.X, w.Y) <= tolerance + Data.LineWidth / 2;
    }

    public bool IsEditing => Editor is { IsReadOnly: false };

    /// <summary>Starts typing in the note, text box or shape (caret at the end).</summary>
    public void BeginEdit()
    {
        if (Editor is null) return;
        Editor.IsReadOnly = false;
        Editor.IsHitTestVisible = true;
        if (Data.Kind == BoardItemKind.Text) Element.BorderBrush = Theme.AccentBrush;
        Editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            Editor.Focus();
            Keyboard.Focus(Editor);
            Editor.CaretIndex = Editor.Text.Length;
        });
    }

    /// <summary>Stops typing; the text is copied into the data.</summary>
    public void EndEdit()
    {
        if (Editor is null) return;
        Editor.IsReadOnly = true;
        Editor.IsHitTestVisible = false;
        Editor.Select(0, 0);
        Element.BorderBrush = null;
        Data.Text = Editor.Text;
    }
}
