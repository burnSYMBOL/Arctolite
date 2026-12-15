using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Colourful weather symbols drawn as vectors (sun, moon, clouds, rain, snow, storm, fog).</summary>
public static class WeatherIcon
{
    static readonly Brush Sun = Frozen(new RadialGradientBrush(Color.FromRgb(0xFF, 0xE0, 0x66), Color.FromRgb(0xFF, 0xB3, 0x00)));
    static readonly Brush Moon = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF1, 0xD0)));
    static readonly Brush Cloud = Frozen(new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xD3, 0xDB, 0xE6), 90));
    static readonly Brush DarkCloud = Frozen(new LinearGradientBrush(Color.FromRgb(0xB8, 0xC1, 0xCE), Color.FromRgb(0x7D, 0x88, 0x98), 90));
    static readonly Brush Rain = Frozen(new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7)));
    static readonly Brush Snow = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0xF7, 0xFF)));
    static readonly Brush Bolt = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x2A)));
    static readonly Brush Mist = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0xE3, 0xE8, 0xEF)));

    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    public static FrameworkElement Create(WeatherService.Sky sky, bool day, double size)
    {
        var g = new DrawingGroup();
        // Fixed 100 × 100 canvas so every symbol lines up.
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        void Celestial(double cx, double cy, double r)
        {
            if (day)
            {
                var rays = new GeometryGroup();
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    rays.Children.Add(new LineGeometry(new Point(cx + Math.Cos(a) * r * 1.35, cy + Math.Sin(a) * r * 1.35), new Point(cx + Math.Cos(a) * r * 1.75, cy + Math.Sin(a) * r * 1.75)));
                }
                g.Children.Add(new GeometryDrawing(null, new Pen(Sun, r * 0.28) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, rays));
                g.Children.Add(new GeometryDrawing(Sun, null, new EllipseGeometry(new Point(cx, cy), r, r)));
            }
            else
            {
                var moon = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(cx, cy), r * 1.15, r * 1.15), new EllipseGeometry(new Point(cx + r * 0.55, cy - r * 0.45), r, r));
                g.Children.Add(new GeometryDrawing(Moon, null, moon));
            }
        }
        void CloudAt(double dx, double dy, double s, Brush b)
        {
            var c = new GeometryGroup { FillRule = FillRule.Nonzero };
            c.Children.Add(new EllipseGeometry(new Point(dx + 30 * s, dy + 58 * s), 17 * s, 15 * s));
            c.Children.Add(new EllipseGeometry(new Point(dx + 52 * s, dy + 46 * s), 23 * s, 22 * s));
            c.Children.Add(new EllipseGeometry(new Point(dx + 73 * s, dy + 60 * s), 15 * s, 13 * s));
            c.Children.Add(new RectangleGeometry(new Rect(dx + 30 * s, dy + 55 * s, 43 * s, 18 * s), 6 * s, 6 * s));
            g.Children.Add(new GeometryDrawing(b, null, c));
        }
        void Drops(Brush b, int n, double len)
        {
            var lines = new GeometryGroup();
            for (int i = 0; i < n; i++)
            {
                double x = 36 + i * (34.0 / Math.Max(1, n - 1));
                lines.Children.Add(new LineGeometry(new Point(x, 76), new Point(x - 5, 76 + len)));
            }
            g.Children.Add(new GeometryDrawing(null, new Pen(b, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, lines));
        }
        switch (sky)
        {
            case WeatherService.Sky.Clear: Celestial(50, 50, 22); break;
            case WeatherService.Sky.PartlyCloudy: Celestial(36, 36, 16); CloudAt(6, 8, 0.95, Cloud); break;
            case WeatherService.Sky.Cloudy: CloudAt(-2, -4, 1.05, Cloud); break;
            case WeatherService.Sky.Fog:
                CloudAt(0, -12, 0.95, Cloud);
                var fog = new GeometryGroup();
                foreach (var y in new[] { 76.0, 88.0 }) fog.Children.Add(new LineGeometry(new Point(22, y), new Point(80, y)));
                g.Children.Add(new GeometryDrawing(null, new Pen(Mist, 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, fog));
                break;
            case WeatherService.Sky.Drizzle: CloudAt(0, -12, 1, Cloud); Drops(Rain, 3, 8); break;
            case WeatherService.Sky.Rain: CloudAt(0, -12, 1, DarkCloud); Drops(Rain, 4, 14); break;
            case WeatherService.Sky.Snow:
                CloudAt(0, -12, 1, Cloud);
                var flakes = new GeometryGroup();
                foreach (var (x, y) in new[] { (36.0, 80.0), (52.0, 88.0), (68.0, 80.0), (44.0, 95.0), (60.0, 95.0) }) flakes.Children.Add(new EllipseGeometry(new Point(x, y), 4, 4));
                g.Children.Add(new GeometryDrawing(Snow, null, flakes));
                break;
            case WeatherService.Sky.Storm:
                CloudAt(0, -12, 1, DarkCloud);
                var bolt = Geometry.Parse("M 54,62 L 40,84 L 50,84 L 44,100 L 64,74 L 53,74 L 60,62 Z");
                g.Children.Add(new GeometryDrawing(Bolt, null, bolt));
                break;
        }
        g.Freeze();
        return new Image { Source = new DrawingImage(g), Width = size, Height = size, Stretch = Stretch.Uniform };
    }
}
