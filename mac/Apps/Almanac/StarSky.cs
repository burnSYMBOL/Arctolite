using System.Globalization;
using System.IO.Compression;
using Arctolite.Core.Apps.Almanac;

namespace Arctolite.UI.Apps.Almanac;

public readonly record struct V3(double X, double Y, double Z)
{
    public static V3 At(double lon, double lat) => new(AstroMath.Cos(lat) * AstroMath.Cos(lon), AstroMath.Cos(lat) * AstroMath.Sin(lon), AstroMath.Sin(lat));
    public double Dot(V3 o) => X * o.X + Y * o.Y + Z * o.Z;
}

/// <summary>A star: brightness, colour (B−V), distance in light years (0: not known), its constellation ("Ori") and its names.</summary>
public sealed record Star(double Ra, double Dec, double Mag, double? Bv, double LightYears, string Con, string Name, string Designation) { public V3 At { get; } = V3.At(Ra, Dec); public string Label => Name.Length > 0 ? Name : Designation.Length > 0 ? Designation : "Star"; }
/// <summary>A constellation and the lines of its figure (indexes into <see cref="StarSky.Stars"/>).</summary>
public sealed record Figure(string Code, string Name, string Meaning, double Ra, double Dec, IReadOnlyList<int[]> Lines) { public V3 At { get; } = V3.At(Ra, Dec); }
/// <summary>A cluster, nebula or galaxy that can be seen without a telescope, or nearly.</summary>
public sealed record DeepSky(string Name, string Code, string Kind, double Ra, double Dec, double Mag, double LightYears, string Text) { public V3 At { get; } = V3.At(Ra, Dec); }

/// <summary>
/// The fixed sky: the 3,100 stars down to magnitude 5.6 (positions, brightness, colour, distance and names from
/// Wikidata, CC0), the 88 constellations with figures drawn for Almanac, and the best-known clusters, nebulae and galaxies.
/// All positions are for the year 2000; <see cref="Turn"/> brings them to a date and a place.
/// </summary>
public static class StarSky
{
    public const string Credit = "Stars: Wikidata (CC0, public domain). Constellation figures drawn for Almanac.";
    static readonly Lazy<(List<Star> Stars, List<Figure> Figures)> Data = new(Load);
    public static IReadOnlyList<Star> Stars => Data.Value.Stars;
    public static IReadOnlyList<Figure> Figures => Data.Value.Figures;
    public static Figure Constellation(string code) => Figures.First(f => f.Code == code);

    static (List<Star>, List<Figure>) Load()
    {
        using var s = typeof(StarSky).Assembly.GetManifestResourceStream("Sky.sky.txt.gz")!; using var r = new StreamReader(new GZipStream(s, CompressionMode.Decompress));
        static double D(string t) => double.Parse(t, CultureInfo.InvariantCulture);
        int n = int.Parse(r.ReadLine()!, CultureInfo.InvariantCulture); var stars = new List<Star>(n); var figures = new List<Figure>(88);
        for (int i = 0; i < n; i++) { var f = r.ReadLine()!.Split('|'); stars.Add(new Star(D(f[0]), D(f[1]), D(f[2]), f[3].Length > 0 ? D(f[3]) : null, f[4].Length > 0 ? D(f[4]) : 0, f[5], f[6], f[7])); }
        while (r.ReadLine() is { } line) { var f = line.Split('|'); figures.Add(new Figure(f[0], f[1], f[2], D(f[3]), D(f[4]), f[5].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(',').Select(int.Parse).ToArray()).ToList())); }
        return (stars, figures);
    }

    public static IReadOnlyList<DeepSky> Deep { get; } =
    [
        new("Andromeda Galaxy", "M31", "Galaxy", 10.685, 41.269, 3.4, 2_500_000, "The nearest big galaxy, and the farthest thing most people can see without a telescope: a faint, long smudge on a dark night."),
        new("Triangulum Galaxy", "M33", "Galaxy", 23.462, 30.660, 5.7, 2_700_000, "Large but very faint: for binoculars under a truly dark sky."),
        new("Bode’s Galaxy", "M81", "Galaxy", 148.888, 69.065, 6.9, 12_000_000, "A bright spiral galaxy for binoculars or a small telescope."),
        new("Large Magellanic Cloud", "LMC", "Galaxy", 80.89, -69.76, 0.9, 160_000, "A small companion of our own galaxy, like a torn-off piece of the Milky Way."),
        new("Small Magellanic Cloud", "SMC", "Galaxy", 13.19, -72.83, 2.7, 200_000, "The smaller of the Milky Way’s two bright companions."),
        new("Orion Nebula", "M42", "Nebula", 83.822, -5.391, 4.0, 1_340, "A cloud where stars are being born, in the middle of Orion’s sword. Binoculars show its glow."),
        new("Lagoon Nebula", "M8", "Nebula", 270.92, -24.38, 6.0, 4_100, "A glowing cloud above the spout of the Teapot in Sagittarius."),
        new("Carina Nebula", "NGC 3372", "Nebula", 161.26, -59.87, 1.0, 8_500, "The brightest nebula in the sky, four times as large as Orion’s."),
        new("Pleiades", "M45", "Star cluster", 56.75, 24.117, 1.6, 440, "The Seven Sisters. Most people see six stars; binoculars show dozens."),
        new("Hyades", "Mel 25", "Star cluster", 66.75, 15.87, 0.5, 153, "The V of the Bull’s face, the nearest star cluster. Aldebaran only happens to stand in front of it."),
        new("Beehive Cluster", "M44", "Star cluster", 130.05, 19.667, 3.7, 580, "A misty patch in Cancer that binoculars turn into a swarm of stars."),
        new("Double Cluster", "NGC 869/884", "Star cluster", 35.0, 57.13, 3.7, 7_500, "Two clusters side by side between Perseus and Cassiopeia, beautiful in binoculars."),
        new("Coma Star Cluster", "Mel 111", "Star cluster", 185.6, 26.1, 1.8, 280, "A large, loose group of faint stars: Berenice’s hair."),
        new("M35", "M35", "Star cluster", 92.27, 24.33, 5.3, 2_800, "A rich cluster at the feet of the Twins."),
        new("Butterfly Cluster", "M6", "Star cluster", 265.08, -32.25, 4.2, 1_600, "A small butterfly of stars near the Scorpion’s sting."),
        new("Ptolemy’s Cluster", "M7", "Star cluster", 268.46, -34.79, 3.3, 980, "A bright cluster by the Scorpion’s sting, known since antiquity."),
        new("Southern Pleiades", "IC 2602", "Star cluster", 160.74, -64.40, 1.9, 550, "A bright southern cluster around Theta Carinae."),
        new("Hercules Cluster", "M13", "Globular cluster", 250.423, 36.461, 5.8, 22_000, "A ball of several hundred thousand stars: a fuzzy dot in binoculars."),
        new("M22", "M22", "Globular cluster", 279.10, -23.90, 5.1, 10_600, "One of the brightest globular clusters, beside the top of the Teapot."),
        new("Omega Centauri", "NGC 5139", "Globular cluster", 201.697, -47.480, 3.7, 17_000, "The largest globular cluster of the Milky Way, some ten million stars."),
        new("47 Tucanae", "NGC 104", "Globular cluster", 6.022, -72.081, 4.1, 14_700, "A bright globular cluster beside the Small Magellanic Cloud."),
    ];

    // ───────── turning the sky ─────────

    /// <summary>Takes a direction among the stars of 2000 (or of the date) to East, North, Up at a place and time.</summary>
    public readonly struct Turning(DateTime utc, GeoPoint at)
    {
        readonly double _sl = AstroMath.Sin(AstroMath.Gmst(utc) + at.Longitude), _cl = AstroMath.Cos(AstroMath.Gmst(utc) + at.Longitude), _sf = AstroMath.Sin(at.Latitude), _cf = AstroMath.Cos(at.Latitude);
        readonly (V3 A, V3 B, V3 C) _p = Precession(utc);
        /// <summary>From a position of the date (planets, Sun, Moon).</summary>
        public V3 OfDate(V3 q) { double up = q.X * _cl + q.Y * _sl; return new(-q.X * _sl + q.Y * _cl, q.Z * _cf - up * _sf, q.Z * _sf + up * _cf); }
        /// <summary>From a position of the year 2000 (stars).</summary>
        public V3 Of2000(V3 q) => OfDate(new(_p.A.Dot(q), _p.B.Dot(q), _p.C.Dot(q)));
    }
    public static Turning Turn(DateTime utc, GeoPoint at) => new(utc, at);

    /// <summary>The slow turn of the Earth's axis since 2000 (Meeus, chapter 21), as the rows of a matrix.</summary>
    static (V3, V3, V3) Precession(DateTime utc)
    {
        double t = (AstroMath.Jd(utc) - 2451545) / 36525, z1 = (2306.2181 * t + 0.30188 * t * t) / 3600, z2 = (2306.2181 * t + 1.09468 * t * t) / 3600, th = (2004.3109 * t - 0.42665 * t * t) / 3600;
        double a = AstroMath.Cos(z1), b = AstroMath.Sin(z1), c = AstroMath.Cos(z2), d = AstroMath.Sin(z2), e = AstroMath.Cos(th), f = AstroMath.Sin(th);
        return (new(a * e * c - b * d, -b * e * c - a * d, -f * c), new(a * e * d + b * c, -b * e * d + a * c, -f * d), new(a * f, -b * f, e));
    }
    public static (double Ra, double Dec) ToDate(double ra, double dec, DateTime utc) { var (a, b, c) = Precession(utc); var q = V3.At(ra, dec); return (AstroMath.Norm(AstroMath.Atan2(b.Dot(q), a.Dot(q))), AstroMath.Asin(c.Dot(q))); }

    public static (double Alt, double Az) AltAz(V3 h) => (AstroMath.Asin(h.Z), AstroMath.Norm(AstroMath.Atan2(h.X, h.Y)));
    public static V3 Toward(double alt, double az) => new(AstroMath.Cos(alt) * AstroMath.Sin(az), AstroMath.Cos(alt) * AstroMath.Cos(az), AstroMath.Sin(alt));

    /// <summary>The colour of a star from its B−V: blue-white, white, yellow, orange.</summary>
    public static int Tint(double? bv) => bv switch { null => 2, < -0.1 => 0, < 0.15 => 1, < 0.45 => 2, < 0.8 => 3, < 1.2 => 4, _ => 5 };
    public static string TintName(double? bv) => Tint(bv) switch { 0 => "blue", 1 => "blue-white", 2 => "white", 3 => "yellow-white", 4 => "yellow-orange", _ => "orange-red" };
}

public enum SkyKind { Star, Planet, Sun, Moon, Figure, Deep }

/// <summary>Something on the map that can be pointed at.</summary>
public sealed record SkyThing(SkyKind Kind, string Name, object? Of = null)
{
    /// <summary>Where it is among the stars of the date.</summary>
    public (double Ra, double Dec) Where(DateTime utc, GeoPoint at) => Kind switch
    {
        SkyKind.Planet => Planets.Position((Planet)Of!, utc) is var p ? (p.Ra, p.Dec) : default, SkyKind.Sun => Ephemeris.Sun(utc) is var s ? (s.Ra, s.Dec) : default, SkyKind.Moon => Ephemeris.MoonTopocentric(utc, at.Latitude, at.Longitude),
        SkyKind.Star => StarSky.ToDate(((Star)Of!).Ra, ((Star)Of!).Dec, utc), SkyKind.Figure => StarSky.ToDate(((Figure)Of!).Ra, ((Figure)Of!).Dec, utc), _ => StarSky.ToDate(((DeepSky)Of!).Ra, ((DeepSky)Of!).Dec, utc),
    };
    public double Altitude(DateTime utc, GeoPoint at) { var (r, d) = Where(utc, at); return AstroMath.Horizontal(r, d, utc, at.Latitude, at.Longitude).Alt; }

    /// <summary>The next rise and set within a day; both null when it stays up or down.</summary>
    public (DateTime? Rise, DateTime? Set, bool Up) RiseSet(DateTime utc, GeoPoint at)
    {
        double edge = Kind switch { SkyKind.Sun => -0.833, SkyKind.Moon => -0.583, _ => -0.567 }; var me = this; var l = Search.Crossings(t => me.Altitude(t, at) - edge, utc, utc.AddHours(24.2), TimeSpan.FromMinutes(20));
        DateTime? rise = null, set = null; foreach (var c in l) { if (c.Rising) rise ??= c.Utc; else set ??= c.Utc; } return (rise, set, Altitude(utc, at) > edge);
    }

    static readonly Lazy<List<SkyThing>> Everything = new(() => [new(SkyKind.Moon, "Moon"), new(SkyKind.Sun, "Sun"), .. Enum.GetValues<Planet>().Select(p => new SkyThing(SkyKind.Planet, p.ToString(), p)), .. StarSky.Figures.Select(f => new SkyThing(SkyKind.Figure, f.Name, f)), .. StarSky.Deep.Select(d => new SkyThing(SkyKind.Deep, d.Name, d)), .. StarSky.Stars.Where(s => s.Name.Length > 0 || s.Designation.Length > 0).Select(s => new SkyThing(SkyKind.Star, s.Label, s))]);
    public static IReadOnlyList<SkyThing> All => Everything.Value;
    /// <summary>What a name means: an exact one first (constellations before stars), then what starts with it, the brighter first.</summary>
    public static List<SkyThing> Find(string text, int max = 12)
    {
        text = text.Trim(); if (text.Length < 2) return []; bool Starts(string s) => CultureInfo.InvariantCulture.CompareInfo.IsPrefix(s, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace); bool Has(string s) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(s, " " + text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        static IEnumerable<string> Names(SkyThing t) => t.Of switch { Star s => [s.Name, s.Designation], Figure f => [f.Name, f.Meaning.StartsWith("the ", StringComparison.Ordinal) ? f.Meaning[4..] : f.Meaning], DeepSky d => [d.Name, d.Code, d.Kind], _ => [t.Name] };
        return All.Select((t, i) => (t, i, score: Names(t).Min(n => n.Length == 0 ? 9 : n.Length == text.Length && Starts(n) ? 0 : Starts(n) ? 1 : Has(n) ? 2 : 9))).Where(x => x.score < 9).OrderBy(x => x.score).ThenBy(x => x.i).Take(max).Select(x => x.t).ToList();
    }
    public static SkyThing? Named(string name) => All.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
