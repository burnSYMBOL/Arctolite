using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The Arctolite apps' icons: a see-through frosted squircle (no colour) with a dark outer rim and a bright inner rim, and a
/// white symbol outlined in dark gray, so they read on light, dark and colourful backgrounds alike.
/// </summary>
public static class GlassAppIcon
{
    public const int Size = 256;

    /// <param name="symbol">The symbol's outline, in a 256 × 256 square.</param>
    public static BitmapSource Make(Geometry symbol)
    {
        var shape = IconStyler.BuildSquircle(Size);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var glass = new LinearGradientBrush(Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 90);
            dc.DrawGeometry(glass, null, shape);
            dc.PushClip(shape);
            // A soft sheen on the top half.
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 90), null, new Rect(0, 0, Size, Size * 0.45));
            // Dark outer rim (seen on light backgrounds) and a bright inner rim (seen on dark ones).
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x8C, 0x29, 0x29, 0x2E)), 10), shape);
            var inner = shape.Clone();
            inner.Transform = new ScaleTransform(0.94, 0.94, Size / 2.0, Size / 2.0);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)), 3), inner);
            dc.Pop();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0x1E, 0x1E, 0x22)), 9) { LineJoin = PenLineJoin.Round }, symbol);
            dc.DrawGeometry(Brushes.White, null, symbol);
        }
        var bmp = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Lines drawn with a round pen, turned into a shape (for symbols made of strokes, like the globe).</summary>
    public static Geometry Strokes(Geometry lines, double width) => lines.GetWidenedPathGeometry(new Pen(Brushes.White, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });

    public static Geometry Folder => Geometry.Parse("M 62,84 L 108,84 Q 116,84 121,90 L 131,102 L 194,102 Q 208,102 208,116 L 208,176 Q 208,190 194,190 L 62,190 Q 48,190 48,176 L 48,98 Q 48,84 62,84 Z");
    public static Geometry Play => Geometry.Parse("M 104,76 Q 96,72 96,82 L 96,174 Q 96,184 104,180 L 186,134 Q 194,128 186,122 Z");
    public static Geometry Picture => new GeometryGroup { FillRule = FillRule.Nonzero, Children = { new EllipseGeometry(new Point(170, 92), 22, 22), Geometry.Parse("M 48,190 L 106,118 L 146,166 L 170,140 L 208,190 Z") } };
    public static Geometry Globe => Strokes(new GeometryGroup
    {
        Children =
        {
            new EllipseGeometry(new Point(128, 128), 74, 74), new EllipseGeometry(new Point(128, 128), 32, 74),
            new LineGeometry(new Point(56, 128), new Point(200, 128)), new LineGeometry(new Point(72, 92), new Point(184, 92)), new LineGeometry(new Point(72, 164), new Point(184, 164)),
        },
    }, 11).GetOutlinedPathGeometry();
}
