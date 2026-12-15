using System.Windows;
using System.Windows.Media;

namespace Arctolite.UI.Apps;

/// <summary>
/// White symbols for the newer Arctolite apps' glass icons, drawn in a 256 × 256 square like
/// <see cref="GlassAppIcon.Folder"/> (roughly 48–208 used, so they sit inside the squircle with room to spare).
/// </summary>
public static class AppSymbols
{
    static Geometry S(Geometry lines, double width = 12) => GlassAppIcon.Strokes(lines, width).GetOutlinedPathGeometry();
    static Geometry Union(params Geometry[] parts)
    {
        Geometry g = parts[0];
        for (int i = 1; i < parts.Length; i++) g = Geometry.Combine(g, parts[i], GeometryCombineMode.Union, null);
        return g;
    }
    static Geometry Minus(Geometry a, Geometry b) => Geometry.Combine(a, b, GeometryCombineMode.Exclude, null);
    static RectangleGeometry R(double x, double y, double w, double h, double r) => new(new Rect(x, y, w, h), r, r);

    /// <summary>Two beamed eighth notes.</summary>
    public static Geometry Music => Union(
        new EllipseGeometry(new Point(92, 176), 26, 20),
        new EllipseGeometry(new Point(170, 160), 26, 20),
        R(106, 72, 12, 106, 4), R(184, 56, 12, 106, 4),
        Geometry.Parse("M 106,72 L 196,54 L 196,82 L 106,100 Z"));

    /// <summary>A page with lines of text (and a folded corner).</summary>
    public static Geometry Notes => Minus(
        Geometry.Parse("M 72,48 L 156,48 L 196,88 L 196,196 Q 196,208 184,208 L 72,208 Q 60,208 60,196 L 60,60 Q 60,48 72,48 Z"),
        Union(Geometry.Parse("M 150,60 L 150,94 L 184,94 Z"),
            R(82, 112, 92, 12, 6), R(82, 140, 92, 12, 6), R(82, 168, 60, 12, 6)));

    /// <summary>An open book.</summary>
    public static Geometry Reader => Union(
        Geometry.Parse("M 124,82 Q 96,62 52,66 L 52,180 Q 96,176 124,196 Z"),
        Geometry.Parse("M 132,82 Q 160,62 204,66 L 204,180 Q 160,176 132,196 Z"));

    /// <summary>A calendar page: binding rings, a header band and a grid of days.</summary>
    public static Geometry Calendar
    {
        get
        {
            var page = R(52, 64, 152, 140, 22);
            var days = new GeometryGroup();
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                    days.Children.Add(R(70 + c * 31, 116 + r * 27, 20, 17, 5));
            return Union(Minus(page, Union(R(64, 108, 128, 84, 10))), days, R(80, 46, 14, 36, 7), R(162, 46, 14, 36, 7));
        }
    }

    /// <summary>A plus, minus, times and equals in a 2 × 2 grid.</summary>
    public static Geometry Calculator => S(new GeometryGroup
    {
        Children =
        {
            new LineGeometry(new Point(70, 92), new Point(112, 92)), new LineGeometry(new Point(91, 71), new Point(91, 113)),
            new LineGeometry(new Point(144, 92), new Point(186, 92)),
            new LineGeometry(new Point(74, 148), new Point(108, 182)), new LineGeometry(new Point(108, 148), new Point(74, 182)),
            new LineGeometry(new Point(144, 154), new Point(186, 154)), new LineGeometry(new Point(144, 176), new Point(186, 176)),
        },
    }, 14);

    /// <summary>A sun peeking out from behind a cloud.</summary>
    public static Geometry Weather
    {
        get
        {
            var sun = new EllipseGeometry(new Point(150, 96), 38, 38);
            var rays = new GeometryGroup();
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                rays.Children.Add(new LineGeometry(new Point(150 + Math.Cos(a) * 52, 96 + Math.Sin(a) * 52), new Point(150 + Math.Cos(a) * 66, 96 + Math.Sin(a) * 66)));
            }
            var cloud = Union(new EllipseGeometry(new Point(112, 150), 40, 38), new EllipseGeometry(new Point(78, 166), 28, 26),
                new EllipseGeometry(new Point(152, 164), 32, 30), R(50, 150, 134, 42, 21));
            var halo = Union(cloud, new EllipseGeometry(new Point(112, 150), 50, 48), new EllipseGeometry(new Point(152, 164), 42, 40), R(42, 142, 150, 58, 29));
            return Union(Minus(Union(sun, S(rays, 11)), halo), cloud);
        }
    }

    /// <summary>A camera body with a lens.</summary>
    public static Geometry Camera => Minus(
        Union(R(44, 86, 168, 116, 24), Geometry.Parse("M 96,92 L 108,64 Q 112,58 120,58 L 148,58 Q 156,58 160,64 L 172,92 Z")),
        Minus(new EllipseGeometry(new Point(128, 144), 40, 40), new EllipseGeometry(new Point(128, 144), 26, 26)));

    /// <summary>A clock face with hands at ten past ten.</summary>
    public static Geometry Clock => Union(
        Minus(new EllipseGeometry(new Point(128, 128), 80, 80), new EllipseGeometry(new Point(128, 128), 66, 66)),
        S(new GeometryGroup { Children = { new LineGeometry(new Point(128, 128), new Point(128, 82)), new LineGeometry(new Point(128, 128), new Point(162, 146)) } }, 13),
        new EllipseGeometry(new Point(128, 128), 10, 10));

    /// <summary>An envelope.</summary>
    public static Geometry Mail => Minus(R(44, 70, 168, 120, 20),
        S(Geometry.Parse("M 56,86 L 128,140 L 200,86"), 12));

    /// <summary>A feed symbol: a dot and two arcs.</summary>
    public static Geometry News => Union(
        new EllipseGeometry(new Point(80, 176), 18, 18),
        S(Geometry.Parse("M 66,124 A 66,66 0 0 1 132,190"), 20),
        S(Geometry.Parse("M 66,72 A 118,118 0 0 1 184,190"), 20));

    /// <summary>A checklist: ticked circles and lines.</summary>
    public static Geometry Reminders
    {
        get
        {
            var g = new GeometryGroup();
            for (int i = 0; i < 3; i++)
            {
                double y = 78 + i * 50;
                g.Children.Add(Minus(new EllipseGeometry(new Point(76, y), 17, 17), i == 0 ? S(Geometry.Parse($"M 68,{y} L 74,{y + 7} L 85,{y - 6}"), 6) : new EllipseGeometry(new Point(76, y), 10, 10)));
                g.Children.Add(R(108, y - 7, 98 - i * 18, 14, 7));
            }
            return g;
        }
    }

    /// <summary>A pen drawing a loop.</summary>
    public static Geometry Whiteboard => Union(
        S(Geometry.Parse("M 48,182 C 74,140 98,186 120,170 C 140,156 118,128 140,124"), 12),
        Geometry.Parse("M 150,136 L 196,62 Q 202,52 212,58 L 216,60 Q 226,66 220,76 L 174,150 L 148,162 Z"));

    /// <summary>A big four-pointed sparkle with a small one beside it.</summary>
    public static Geometry AI => Union(
        Geometry.Parse("M 112,44 C 120,96 136,112 188,120 C 136,128 120,144 112,196 C 104,144 88,128 36,120 C 88,112 104,96 112,44 Z"),
        Geometry.Parse("M 184,148 C 188,170 194,176 216,180 C 194,184 188,190 184,212 C 180,190 174,184 152,180 C 174,176 180,170 184,148 Z"));

    /// <summary>Arctolite Maps: a folded paper map (three panels) with a big pin standing on it.</summary>
    public static Geometry Maps
    {
        get
        {
            var pin = Minus(Geometry.Parse("M 128,184 L 84.42,106.51 A 50,50 0 1 1 171.58,106.51 Z"), new EllipseGeometry(new Point(128, 82), 19, 19));
            var halo = Geometry.Parse("M 128,202 L 74.92,114.03 A 62,62 0 1 1 181.08,114.03 Z");
            var sheet = Minus(Geometry.Parse("M 36,150 L 92,130 L 164,152 L 220,132 L 220,198 L 164,218 L 92,196 L 36,216 Z"),
                S(new GeometryGroup { Children = { new LineGeometry(new Point(92, 130), new Point(92, 196)), new LineGeometry(new Point(164, 152), new Point(164, 218)) } }, 8));
            return Union(Minus(sheet, halo), pin);
        }
    }

    /// <summary>Arctolite Messages: two speech bubbles, the front one overlapping the back one.</summary>
    public static Geometry Messages
    {
        get
        {
            var back = Union(R(36, 44, 128, 90, 45), Geometry.Parse("M 58,118 Q 56,146 38,158 Q 72,156 90,128 Z"));
            var front = Union(R(84, 100, 136, 96, 48), Geometry.Parse("M 196,180 Q 200,208 218,220 Q 182,218 164,192 Z"));
            var halo = Union(R(72, 88, 160, 120, 60), Geometry.Parse("M 184,180 Q 190,214 222,232 L 232,212 Q 214,200 212,170 Z"));
            return Union(Minus(back, halo), front);
        }
    }

    /// <summary>Arctolite Podcasts: a microphone in its cradle with broadcast arcs either side.</summary>
    public static Geometry Podcasts => Union(
        R(104, 44, 48, 92, 24),
        S(new GeometryGroup { Children = { Geometry.Parse("M 88,112 A 40,40 0 0 0 168,112"), new LineGeometry(new Point(128, 152), new Point(128, 196)), new LineGeometry(new Point(104, 200), new Point(152, 200)) } }, 12),
        S(new GeometryGroup { Children = { Geometry.Parse("M 64,62 A 74,74 0 0 0 64,162"), Geometry.Parse("M 192,62 A 74,74 0 0 1 192,162"),
            Geometry.Parse("M 40,40 A 106,106 0 0 0 40,184"), Geometry.Parse("M 216,40 A 106,106 0 0 1 216,184") } }, 12));

    /// <summary>Arctolite Voice Memos: a recording's waveform, round-ended bars.</summary>
    public static Geometry Memos => new GeometryGroup
    {
        FillRule = FillRule.Nonzero,
        // The IconGen drawing is wider than the other symbols (it's fitted to the tile there); shrunk to match here.
        Transform = new ScaleTransform(0.82, 0.82, 128, 128),
        Children = { R(16.32, 110, 16, 36, 8), R(42.24, 90, 16, 76, 8), R(68.16, 64, 16, 128, 8), R(94.08, 82, 16, 92, 8), R(120, 50, 16, 156, 8), R(145.92, 74, 16, 108, 8), R(171.84, 96, 16, 64, 8), R(197.76, 68, 16, 120, 8), R(223.68, 106, 16, 44, 8) },
    };

    /// <summary>Arctolite Translate: two cards, 文 behind and A in front.</summary>
    public static Geometry Translate
    {
        get
        {
            var wen = S(new GeometryGroup { Children = { new LineGeometry(new Point(78, 54), new Point(78, 62)), new LineGeometry(new Point(52, 70), new Point(104, 70)),
                Geometry.Parse("M 92,74 Q 84,104 54,118"), Geometry.Parse("M 64,74 Q 72,104 102,118") } }, 10);
            var a = S(new GeometryGroup { Children = { Geometry.Parse("M 140,194 L 166,128 L 192,194"), new LineGeometry(new Point(150, 172), new Point(182, 172)) } }, 11);
            return Union(Minus(Minus(R(36, 36, 124, 124, 28), R(100, 96, 132, 132, 36)), wen), Minus(R(112, 108, 108, 108, 26), a));
        }
    }

    /// <summary>Arctolite Bible: a closed book with a cross on its cover, its page edges and a ribbon marker.</summary>
    public static Geometry Bible => Union(
        Minus(Union(Minus(R(56, 40, 144, 176, 18), R(78, 182, 140, 16, 8)), R(70, 190, 130, 10, 5)),
            Union(R(119, 70, 18, 92, 9), R(94, 87, 68, 18, 9))),
        Geometry.Parse("M 166,196 L 166,226 L 176,216 L 186,226 L 186,196 Z"));

    /// <summary>Arctolite Almanac: a crescent moon with a star in its arms and a small one beside it.</summary>
    public static Geometry Almanac => Union(
        Minus(new EllipseGeometry(new Point(116, 132), 82, 82), new EllipseGeometry(new Point(156, 100), 70, 70)),
        Geometry.Parse("M 180,97 L 187.64,117.48 L 209.48,118.42 L 192.36,132.02 L 198.22,153.08 L 180,141 L 161.78,153.08 L 167.64,132.02 L 150.52,118.42 L 172.36,117.48 Z"),
        Geometry.Parse("M 208,56 L 211.53,65.15 L 221.31,65.67 L 213.71,71.85 L 216.23,81.33 L 208,76 L 199.77,81.33 L 202.29,71.85 L 194.69,65.67 L 204.47,65.15 Z"));

    /// <summary>Arctolite Edges: a screen whose right-edge panel is swiped in, an arrow leading in from it.</summary>
    public static Geometry Edges => Union(
        Minus(R(32, 52, 192, 152, 26), R(45, 65, 166, 126, 13)),
        R(166, 74, 36, 108, 10),
        S(new GeometryGroup { Children = { new LineGeometry(new Point(144, 128), new Point(70, 128)), Geometry.Parse("M 98,100 L 70,128 L 98,156") } }, 15));
}
