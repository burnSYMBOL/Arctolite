namespace Arctolite.Core.Apps.Messages;

/// <summary>How a message travelled: iMessage (blue on an iPhone) or a plain text (SMS/MMS/RCS: green).</summary>
public enum MessageService { Unknown, IMessage, Sms }

/// <summary>The "Sent bubbles" setting (names are saved: only append).</summary>
public enum SentBubbleColour
{
    /// <summary>Like an iPhone's own side: iMessage blue, SMS green (the default before 3.15).</summary>
    Automatic,
    /// <summary>Arctolite's accent colour for every sent bubble.</summary>
    Accent,
    /// <summary>iOS's other-side grey (#3A3A3C dark, #E9E9EB light): the default since 3.15, so it stands apart from the blue received bubbles.</summary>
    Grey,
    /// <summary>iPhone blue (#0A84FF dark, #007AFF light).</summary>
    Blue,
    /// <summary>SMS green.</summary>
    Green,
    /// <summary>A colour of your own (MessagesSettings.SentCustomColour).</summary>
    Custom,
}

/// <summary>The "Received bubbles" setting: the other people's bubbles (names are saved: only append).</summary>
public enum ReceivedBubbleColour
{
    /// <summary>Arctolite's accent colour (nudged when it would look like the sent bubbles). The default in 3.8 – 3.14.</summary>
    Accent,
    /// <summary>iOS grey.</summary>
    Grey,
    /// <summary>iPhone blue with white text: the default since 3.15.</summary>
    Blue,
    /// <summary>SMS green with white text.</summary>
    Green,
    /// <summary>A colour of your own (MessagesSettings.ReceivedCustomColour).</summary>
    Custom,
}

/// <summary>
/// The bubble colour defaults (3.15: received iPhone blue, sent grey, like the two sides of an iPhone chat swapped so
/// the other person is blue) and the one-time move from 3.8's default (received in the accent, sent automatic).
/// </summary>
public static class BubbleDefaults
{
    public const SentBubbleColour Sent = SentBubbleColour.Grey;
    public const ReceivedBubbleColour Received = ReceivedBubbleColour.Blue;

    /// <summary>
    /// 3.8 – 3.14's default (received = accent) becomes iPhone blue; then an Automatic sent side (blue too, most of
    /// the time) becomes grey so the two sides stay apart. A received choice of grey was never a default, so it stays,
    /// and so does its sent side. A sent choice of Accent stays.
    /// </summary>
    public static (SentBubbleColour Sent, ReceivedBubbleColour Received) Migrate(SentBubbleColour sent, ReceivedBubbleColour received)
    {
        if (received != ReceivedBubbleColour.Accent) return (sent, received);
        return (sent == SentBubbleColour.Automatic ? Sent : sent, Received);
    }

    /// <summary>The settings menu's name for a choice.</summary>
    public static string Label(SentBubbleColour c) => c switch
    {
        SentBubbleColour.Automatic => "iMessage blue / SMS green",
        SentBubbleColour.Accent => "Accent colour",
        SentBubbleColour.Blue => "iPhone blue",
        SentBubbleColour.Green => "SMS green",
        SentBubbleColour.Custom => "Custom",
        _ => "Grey",
    };

    public static string Label(ReceivedBubbleColour c) => c switch
    {
        ReceivedBubbleColour.Accent => "Accent colour",
        ReceivedBubbleColour.Grey => "Grey",
        ReceivedBubbleColour.Green => "SMS green",
        ReceivedBubbleColour.Custom => "Custom",
        _ => "iPhone blue",
    };
}

/// <summary>An sRGB colour as plain bytes (Core has no WPF Color).</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>What a sent bubble is filled with.</summary>
public enum SentFill { Blue, Green, Accent, Grey, Custom }

/// <summary>Rounded corners as four radii (top-left, top-right, bottom-right, bottom-left), like WPF's CornerRadius.</summary>
public readonly record struct Corners(double TopLeft, double TopRight, double BottomRight, double BottomLeft);

/// <summary>
/// Apple Messages' bubble rules, pure so they're tested: which colour a sent bubble gets and how a bubble's corners
/// follow its place in a run (the corners facing the neighbouring bubbles of the same run are tighter).
/// </summary>
public static class BubbleStyle
{
    public const double Radius = 18;
    /// <summary>The corners next to another bubble of the same run.</summary>
    public const double Joined = 6;
    /// <summary>The corner the tail comes out of.</summary>
    public const double TailCorner = 5;

    /// <summary>
    /// The service of a whole conversation from its messages: the newest one that says. Unknown when none says.
    /// </summary>
    public static MessageService ThreadService(IEnumerable<PhoneMessage> messages)
    {
        var known = messages.Where(m => m.Service != MessageService.Unknown).OrderBy(m => m.Time).LastOrDefault();
        return known?.Service ?? MessageService.Unknown;
    }

    /// <summary>
    /// A sent bubble's fill: the fixed choice (grey, blue, green, accent, custom), or, for Automatic, what the message says (iMessage blue, SMS green), else what its conversation
    /// says, else the phone: an iPhone's threads are iMessage (blue) unless marked SMS; an Android phone's are texts (green).
    /// </summary>
    public static SentFill Fill(MessageService message, MessageService thread, PhoneKind phone, SentBubbleColour setting)
    {
        switch (setting)
        {
            case SentBubbleColour.Accent: return SentFill.Accent;
            case SentBubbleColour.Grey: return SentFill.Grey;
            case SentBubbleColour.Blue: return SentFill.Blue;
            case SentBubbleColour.Green: return SentFill.Green;
            case SentBubbleColour.Custom: return SentFill.Custom;
        }
        var s = message != MessageService.Unknown ? message : thread;
        return s switch
        {
            MessageService.IMessage => SentFill.Blue,
            MessageService.Sms => SentFill.Green,
            _ => phone == PhoneKind.Android ? SentFill.Green : SentFill.Blue,
        };
    }

    /// <summary>
    /// A bubble's corners. <paramref name="right"/>: a sent bubble (on the right). The side the bubbles line up on gets
    /// tighter corners where the bubble touches the one above (Middle, Last) or below (First, Middle); the last of a
    /// run has the tail in its bottom corner on that side.
    /// </summary>
    public static Corners For(bool right, BubblePosition position, bool tail)
    {
        bool joinedAbove = position is BubblePosition.Middle or BubblePosition.Last;
        bool joinedBelow = position is BubblePosition.First or BubblePosition.Middle;
        double top = joinedAbove ? Joined : Radius;
        double bottom = tail ? TailCorner : joinedBelow ? Joined : Radius;
        return right ? new Corners(Radius, top, bottom, Radius) : new Corners(top, Radius, Radius, bottom);
    }

    /// <summary>How far apart two colours have to be (weighted RGB distance, 0..~765) to tell the two sides apart.</summary>
    public const double MinSideDistance = 90;

    /// <summary>A perceptually weighted RGB distance ("redmean"): 0 for the same colour, about 765 for black vs white.</summary>
    public static double Distance(Rgb a, Rgb b)
    {
        double rm = (a.R + b.R) / 2.0, dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt((2 + rm / 256) * dr * dr + 4 * dg * dg + (2 + (255 - rm) / 256) * db * db);
    }

    /// <summary>Relative luma (0 dark .. 1 light), the same weights as the app's accent text.</summary>
    public static double Luma(Rgb c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>Text on a coloured bubble: black on a light colour, else white (like Theme.OnAccent).</summary>
    public static bool WhiteTextOn(Rgb c) => Luma(c) <= 0.6;

    /// <summary>
    /// A received bubble's fill in the accent setting: the accent, unless it's close to the sent bubbles' colour
    /// (an accent near iMessage blue, or "Accent" for sent bubbles too). Then its hue turns a little and it gets
    /// lighter (dark looks) or deeper (light looks) until the two sides are clearly different.
    /// </summary>
    public static Rgb ReceivedAccent(Rgb accent, Rgb sent, bool lightLook)
    {
        if (Distance(accent, sent) >= MinSideDistance) return accent;
        var (h, s, l) = ToHsl(accent);
        for (int step = 1; step <= 8; step++)
        {
            double hue = (h + 0.045 * step) % 1.0; // up to ~130 degrees round the wheel
            double light = lightLook ? Math.Max(0.22, l - 0.04 * step) : Math.Min(0.82, l + 0.04 * step);
            var c = FromHsl(hue, Math.Max(s, 0.35), light);
            if (Distance(c, sent) >= MinSideDistance) return c;
        }
        // A grey-ish accent right on the sent colour (unlikely): a plain deep or light grey always differs.
        return lightLook ? new Rgb(0x55, 0x55, 0x5A) : new Rgb(0xC8, 0xC8, 0xCD);
    }

    static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-9) return (0, 0, l);
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    static Rgb FromHsl(double h, double s, double l)
    {
        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return new Rgb(B(Hue(p, q, h + 1.0 / 3)), B(Hue(p, q, h)), B(Hue(p, q, h - 1.0 / 3)));
    }
}
