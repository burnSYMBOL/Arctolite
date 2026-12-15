using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Tints;

namespace Arctolite.Core.Apps.Mail;

/// <summary>
/// 3.19.1: Mail settings › Dark email backgrounds. Saved as numbers: only append.
/// </summary>
public enum MailDarkBodies
{
    /// <summary>HTML mail follows Mail's look: OLED black and Dark show it on the theme's background with light text.</summary>
    Automatic = 0,
    /// <summary>HTML mail always keeps the sender's own colours (usually a white page).</summary>
    Original = 1,
}

/// <summary>The theme colours an HTML message is recoloured to (the Mail window's palette).</summary>
public readonly record struct MailDarkPalette(Rgb Background, Rgb Surface, Rgb Text, Rgb Link);

/// <summary>
/// 3.19.1: "smart dark" for HTML e-mail in Mail's Dark and OLED black looks, in the spirit of Dark Reader's dynamic
/// mode but done once, here, on the already-cleaned HTML before it is shown. Mail's message view runs with scripts
/// off and a script-src 'none' policy (untrusted mail must never run code), so instead of a script walking the page,
/// every colour the message declares is rewritten: style attributes, &lt;style&gt; blocks (so class rules are covered
/// too), bgcolor and &lt;font color&gt;. Nothing changes after load, so nothing has to watch for late content.
/// <list type="bullet">
/// <item>Backgrounds: light ones (relative luminance ≥ <see cref="LightBackground"/>), and light-ish greys
/// (≥ <see cref="GreyBackground"/>), become the theme background; the less white they were, the more they are lifted
/// towards a card colour, so boxes, cards and table stripes keep their structure. Tints keep their hue. Dark and
/// saturated mid colours (buttons, brand bars) stay as they are.</item>
/// <item>Text: colours without enough contrast on the theme background (&lt; <see cref="MinTextContrast"/>:1) get
/// their lightness mirrored (hue kept: dark red becomes light red, link blue a light blue) and raised until readable;
/// near-black becomes the theme's text colour. Light text is left alone.</item>
/// <item>Borders follow the backgrounds, a little lighter so lines stay visible.</item>
/// <item>Pictures are never touched (url(...) values and &lt;img&gt; are left alone).</item>
/// </list>
/// Pure logic (no WPF), unit-tested; the UI is <c>MessageView</c>.
/// </summary>
public sealed partial class MailDarkMode : IHtmlRecolor
{
    /// <summary>Backgrounds at least this light (relative luminance) go dark.</summary>
    public const double LightBackground = 0.6;
    /// <summary>Greys (chroma below <see cref="GreyChroma"/>) go dark from this luminance (#959595-ish) up.</summary>
    public const double GreyBackground = 0.3;
    /// <summary>Below this chroma (max − min channel, 0–1) a colour counts as grey.</summary>
    public const double GreyChroma = 0.08;
    /// <summary>How far (HSL lightness) the least-white backgrounds are lifted above the theme background.</summary>
    public const double MaxLift = 0.16;
    /// <summary>Text with less contrast than this on the theme background is lightened.</summary>
    public const double MinTextContrast = 4.5;
    /// <summary>Extra lightness for recoloured borders so lines stay visible.</summary>
    public const double BorderLift = 0.1;

    readonly MailDarkPalette _p;
    readonly double _bgL;
    readonly double _bgH, _bgS;

    public MailDarkMode(MailDarkPalette palette)
    {
        _p = palette;
        (_bgH, _bgS, _bgL) = ToHsl(palette.Background);
    }

    public MailDarkPalette Palette => _p;

    /// <summary>
    /// Whether a message's HTML is recoloured: never in the Light look; otherwise the setting decides (Automatic: yes,
    /// Always original: no) unless this message's reading-pane toggle (<paramref name="flipped"/>) turned it the other
    /// way ("Show original colours" on a message that looks broken, or dark colours for one message while the setting
    /// keeps originals). Plain-text mail always uses the theme colours anyway.
    /// </summary>
    public static bool Applies(MailDarkBodies setting, bool lookIsLight, bool flipped) =>
        !lookIsLight && (setting == MailDarkBodies.Automatic) != flipped;

    /// <summary>Unknown saved numbers go back to Automatic.</summary>
    public static MailDarkBodies Sanitize(MailDarkBodies v) => Enum.IsDefined(v) ? v : MailDarkBodies.Automatic;

    // ───────── colour decisions ─────────

    /// <summary>A background colour on the dark page.</summary>
    public Rgb Background(Rgb c)
    {
        double y = AccentContrast.RelativeLuminance(c);
        bool grey = Chroma(c) < GreyChroma;
        if (!(y >= LightBackground || (grey && y >= GreyBackground))) return c;
        if (grey && y >= 0.97) return _p.Background;
        // 0 for white … 1 for the darkest colour that still goes dark; the square root spreads the near-whites apart.
        double t = Math.Sqrt(Math.Clamp((1 - y) / (1 - GreyBackground), 0, 1));
        var (h, s, _) = ToHsl(c);
        double l = Math.Min(1, _bgL + t * MaxLift);
        return grey ? FromHsl(_bgH, _bgS, l) : FromHsl(h, Math.Min(s, 0.5), Math.Max(l, _bgL + 0.04));
    }

    /// <summary>A text colour on the dark page.</summary>
    public Rgb Text(Rgb c)
    {
        if (AccentContrast.ContrastRatio(c, _p.Background) >= MinTextContrast) return c;
        var (h, s, l) = ToHsl(c);
        if (Chroma(c) < GreyChroma && l < 0.25) return _p.Text;
        double nl = Math.Max(1 - l, 0.55);
        s = Math.Min(s, 0.85);
        var r = FromHsl(h, s, nl);
        while (AccentContrast.ContrastRatio(r, _p.Background) < MinTextContrast && nl < 0.95)
        {
            nl = Math.Min(0.95, nl + 0.05);
            r = FromHsl(h, s, nl);
        }
        return r;
    }

    /// <summary>A border colour: light lines follow the backgrounds, a little lighter so they still show.</summary>
    public Rgb Border(Rgb c)
    {
        var b = Background(c);
        if (b == c) return c;
        var (h, s, l) = ToHsl(b);
        return FromHsl(h, s, Math.Min(1, l + BorderLift));
    }

    /// <summary>The link colour: the accent when it reads on the background, otherwise a lightened accent.</summary>
    public Rgb Link(Rgb accent) => Text(accent);

    // ───────── HTML / CSS ─────────

    enum Role { Background, Text, Border }

    [GeneratedRegex(@"(?<![\w-])(background-color|background-image|background|color|border-(?:top|right|bottom|left)-color|border-(?:top|right|bottom|left)|border-color|border|outline-color|outline|text-decoration-color|column-rule-color|column-rule)(\s*:\s*)([^;{}]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Declaration();

    /// <summary>
    /// Parts of a value that are never recoloured: url(...) (also quoted, with ")" inside, or unclosed: then to the end)
    /// and quoted strings (image-set("white.png"), font names, content). Linear: no nested quantifiers.
    /// </summary>
    [GeneratedRegex(@"url\((?:\s*(?:""[^""]*""?|'[^']*'?))?[^)]*\)?|""[^""]*""?|'[^']*'?", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})(?![0-9a-zA-Z_-])|(?:rgb|hsl)a?\([^)]*\)|(?<![\w#.-])[a-zA-Z]+(?![\w-])", RegexOptions.IgnoreCase)]
    private static partial Regex ColorToken();

    /// <summary>Rewrites every colour in a style sheet or style attribute. url(...) values (pictures) are kept.</summary>
    public string Css(string css)
    {
        if (string.IsNullOrEmpty(css)) return css;
        return Declaration().Replace(css, m =>
        {
            var prop = m.Groups[1].Value.ToLowerInvariant();
            var role = prop.StartsWith("background", StringComparison.Ordinal) ? Role.Background : prop == "color" || prop == "text-decoration-color" ? Role.Text : Role.Border;
            return m.Groups[1].Value + m.Groups[2].Value + Value(m.Groups[3].Value, role);
        });
    }

    string Value(string value, Role role)
    {
        // Keep url(...) and quoted strings untouched (pictures, file names): split around them.
        var sb = new StringBuilder(value.Length);
        int at = 0;
        foreach (Match u in Url().Matches(value))
        {
            sb.Append(Tokens(value[at..u.Index], role)).Append(u.Value);
            at = u.Index + u.Length;
        }
        sb.Append(Tokens(value[at..], role));
        return sb.ToString();
    }

    string Tokens(string text, Role role) => ColorToken().Replace(text, m =>
    {
        if (!TryParse(m.Value, out var c, out var alpha)) return m.Value;
        var mapped = role switch { Role.Background => Background(c), Role.Text => Text(c), _ => Border(c) };
        if (mapped == c) return m.Value;
        return alpha >= 1 ? ColorMath.ToHex(mapped)
            : string.Create(CultureInfo.InvariantCulture, $"rgba({mapped.R},{mapped.G},{mapped.B},{alpha:0.###})");
    });

    /// <summary>Old layout attributes: bgcolor (backgrounds), color on &lt;font&gt; (text), bordercolor. Others unchanged.</summary>
    public string Attribute(string tag, string name, string value)
    {
        Role? role = name switch
        {
            "bgcolor" => Role.Background,
            "color" => Role.Text,
            "bordercolor" => Role.Border,
            _ => null,
        };
        if (role is null) return value;
        if (!TryParse(value, out var c, out _) && !TryLegacyHex(value, out c)) return value;
        var mapped = role switch { Role.Background => Background(c), Role.Text => Text(c), _ => Border(c) };
        return mapped == c ? value : ColorMath.ToHex(mapped);
    }

    /// <summary>The page's base: dark colour scheme, theme background and text, readable links.</summary>
    public string BaseCss(Rgb accent)
    {
        var link = ColorMath.ToHex(Link(accent));
        return $":root{{color-scheme:dark}}html,body{{background:{ColorMath.ToHex(_p.Background)} !important;color:{ColorMath.ToHex(_p.Text)}}}a{{color:{link}}}";
    }

    // ───────── colour parsing ─────────

    /// <summary>Parses a CSS colour: #rgb, #rgba, #rrggbb, #rrggbbaa, rgb()/rgba(), hsl()/hsla() and colour names.</summary>
    public static bool TryParse(string text, out Rgb c, out double alpha)
    {
        c = default;
        alpha = 1;
        var t = text.Trim();
        if (t.Length == 0) return false;
        if (t[0] == '#')
        {
            var h = t[1..];
            if (!h.All(Uri.IsHexDigit)) return false;
            switch (h.Length)
            {
                case 3: case 4:
                    c = new Rgb(Dup(h[0]), Dup(h[1]), Dup(h[2]));
                    if (h.Length == 4) alpha = Dup(h[3]) / 255.0;
                    return true;
                case 6: case 8:
                    c = new Rgb(Hex2(h, 0), Hex2(h, 2), Hex2(h, 4));
                    if (h.Length == 8) alpha = Hex2(h, 6) / 255.0;
                    return true;
                default: return false;
            }
        }
        int open = t.IndexOf('(');
        if (open > 0 && t.EndsWith(')'))
        {
            var fn = t[..open].Trim().ToLowerInvariant();
            var parts = t[(open + 1)..^1].Replace('/', ' ').Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;
            if (parts.Length >= 4 && !TryNum(parts[3], 1, out alpha)) return false;
            alpha = Math.Clamp(alpha, 0, 1);
            if (fn is "rgb" or "rgba")
            {
                if (!TryNum(parts[0], 255, out var r) || !TryNum(parts[1], 255, out var g) || !TryNum(parts[2], 255, out var b)) return false;
                c = new Rgb(B(r), B(g), B(b));
                return true;
            }
            if (fn is "hsl" or "hsla")
            {
                var hs = parts[0].Replace("deg", "", StringComparison.OrdinalIgnoreCase);
                if (!double.TryParse(hs, NumberStyles.Float, CultureInfo.InvariantCulture, out var hue) || !TryNum(parts[1], 1, out var s) || !TryNum(parts[2], 1, out var l)) return false;
                c = FromHsl(((hue % 360) + 360) % 360, Math.Clamp(s, 0, 1), Math.Clamp(l, 0, 1));
                return true;
            }
            return false;
        }
        return Named.TryGetValue(t, out c);
    }

    /// <summary>Legacy attribute colours without "#" ("ffffff", "FFF").</summary>
    static bool TryLegacyHex(string v, out Rgb c)
    {
        c = default;
        v = v.Trim();
        return (v.Length is 3 or 6) && v.All(Uri.IsHexDigit) && TryParse("#" + v, out c, out _);
    }

    /// <summary>A number, or a percentage of <paramref name="scale"/> ("50%" of 255 = 127.5).</summary>
    static bool TryNum(string s, double scale, out double v)
    {
        bool pct = s.EndsWith('%');
        if (!double.TryParse(pct ? s[..^1] : s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
        if (pct) v = v / 100 * scale;
        return true;
    }

    static byte B(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
    static byte Dup(char h) { int n = Convert.ToInt32(h.ToString(), 16); return (byte)(n * 17); }
    static byte Hex2(string h, int i) => Convert.ToByte(h.Substring(i, 2), 16);

    static double Chroma(Rgb c) => (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))) / 255.0;

    /// <summary>HSL (hue in degrees, saturation and lightness 0–1).</summary>
    public static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = d / (1 - Math.Abs(2 * l - 1));
        double h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, Math.Clamp(s, 0, 1), l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return new Rgb(B((r + m) * 255), B((g + m) * 255), B((b + m) * 255));
    }

    /// <summary>CSS colour names (the full CSS Color 4 list).</summary>
    static readonly Dictionary<string, Rgb> Named = BuildNamed();

    static Dictionary<string, Rgb> BuildNamed()
    {
        const string list =
            "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 " +
            "blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 " +
            "chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff darkblue 00008b " +
            "darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgrey a9a9a9 darkgreen 006400 darkkhaki bdb76b darkmagenta 8b008b " +
            "darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f " +
            "darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 " +
            "deepskyblue 00bfff dimgray 696969 dimgrey 696969 dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 " +
            "fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 goldenrod daa520 gray 808080 grey 808080 green 008000 " +
            "greenyellow adff2f honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa " +
            "lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff " +
            "lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgrey d3d3d3 lightgreen 90ee90 lightpink ffb6c1 lightsalmon ffa07a " +
            "lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightslategrey 778899 lightsteelblue b0c4de lightyellow ffffe0 " +
            "lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd " +
            "mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a " +
            "mediumturquoise 48d1cc mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 " +
            "navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 " +
            "palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 " +
            "peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f " +
            "royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d " +
            "silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa springgreen 00ff7f " +
            "steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 turquoise 40e0d0 violet ee82ee wheat f5deb3 " +
            "white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32 window ffffff windowtext 000000 canvas ffffff canvastext 000000";
        var parts = list.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var d = new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < parts.Length; i += 2) d[parts[i]] = new Rgb(Hex2(parts[i + 1], 0), Hex2(parts[i + 1], 2), Hex2(parts[i + 1], 4));
        return d;
    }
}
