using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Messages;

/// <summary>Messages' colours, avatars, bubble tails and picture loading.</summary>
public static class MessagesUi
{
    static SolidColorBrush F(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    /// <summary>iOS blue for my bubbles, unread dots and the send button.</summary>
    public static SolidColorBrush Blue(AppPalette p) => p.IsLight ? F(0x00, 0x7A, 0xFF) : F(0x0A, 0x84, 0xFF);
    public static readonly SolidColorBrush Red = F(0xFF, 0x3B, 0x30);
    public static readonly SolidColorBrush Orange = F(0xFF, 0x9F, 0x0A);
    public static readonly SolidColorBrush Purple = F(0x5E, 0x5C, 0xE6);
    public static readonly SolidColorBrush Gray = F(0x8E, 0x8E, 0x93);

    // ───────── sent bubbles: iMessage blue, SMS green, or the accent ─────────

    /// <summary>A sent bubble's colours, top and bottom of its gentle gradient (the tail takes the bottom one).</summary>
    public static (Color Top, Color Bottom) SentColours(SentFill f, AppPalette p) => f switch
    {
        SentFill.Green => GreenColours(p),
        SentFill.Accent => Accented(Theme.AccentBrush.Color), // read the shared accent's colour only; the brushes are our own
        SentFill.Grey => p.IsLight ? (Color.FromRgb(0xE9, 0xE9, 0xEB), Color.FromRgb(0xE9, 0xE9, 0xEB)) : (Color.FromRgb(0x3A, 0x3A, 0x3C), Color.FromRgb(0x3A, 0x3A, 0x3C)),
        SentFill.Custom => Accented(Custom(MessagesApp.Settings.SentCustomColour, BlueColours(p).Item2)),
        _ => BlueColours(p),
    };

    static (Color, Color) BlueColours(AppPalette p) =>
        p.IsLight ? (Color.FromRgb(0x2B, 0x95, 0xFF), Color.FromRgb(0x00, 0x7A, 0xFF)) : (Color.FromRgb(0x2F, 0x98, 0xFF), Color.FromRgb(0x0A, 0x84, 0xFF));

    static (Color, Color) GreenColours(AppPalette p) =>
        p.IsLight ? (Color.FromRgb(0x4C, 0xD9, 0x64), Color.FromRgb(0x34, 0xC7, 0x59)) : (Color.FromRgb(0x3A, 0xDB, 0x63), Color.FromRgb(0x30, 0xD1, 0x58));

    static Color Custom(string? hex, Color fallback) =>
        Arctolite.Core.Tints.ColorMath.TryParseHex(hex, out var c) ? Color.FromRgb(c.R, c.G, c.B) : fallback;

    /// <summary>The send button: the sent colour, or iPhone blue when sent bubbles are grey.</summary>
    public static SolidColorBrush SendButton(SentFill f, AppPalette p) => f == SentFill.Grey ? Blue(p) : SentSolid(f, p);
    public static SolidColorBrush SendGlyph(SentFill f, AppPalette p) => f == SentFill.Grey ? F(0xFF, 0xFF, 0xFF) : SentText(f, p);

    static (Color, Color) Accented(Color c) => (Mix(c, Colors.White, 0.14), c);

    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>A sent bubble's fill: a top-to-bottom gradient of its own (never a shared brush).</summary>
    public static Brush SentBrush(SentFill f, AppPalette p)
    {
        var (top, bottom) = SentColours(f, p);
        var b = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
        b.Freeze();
        return b;
    }

    /// <summary>A sent bubble's plain colour (its tail, the send button).</summary>
    public static SolidColorBrush SentSolid(SentFill f, AppPalette p) { var c = SentColours(f, p).Bottom; return F(c.R, c.G, c.B); }

    /// <summary>Text on a sent bubble: white, black on a light accent or custom colour, the look's text on grey.</summary>
    public static SolidColorBrush SentText(SentFill f, AppPalette p)
    {
        if (f == SentFill.Grey) return ReceivedText(p); // iOS's grey side: the look's text colour
        var c = SentColours(f, p).Bottom;
        double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        return f is SentFill.Accent or SentFill.Custom && lum > 0.72 ? F(0, 0, 0) : F(0xFF, 0xFF, 0xFF);
    }

    /// <summary>The other person's bubbles: opaque, so the tail and bubble never show a seam.</summary>
    public static SolidColorBrush Received(AppPalette p) => p.Look switch
    {
        _ when p.IsLight => F(0xE9, 0xE9, 0xEB),
        AppLook.Oled => F(0x26, 0x26, 0x29),
        _ => F(0x2C, 0x2C, 0x2E),
    };

    public static SolidColorBrush ReceivedText(AppPalette p) => p.IsLight ? F(0, 0, 0) : F(0xFF, 0xFF, 0xFF);

    // ───────── received bubbles: iPhone blue (default), SMS green, grey, the accent or a custom colour ─────────

    static Rgb ToRgb(Color c) => new(c.R, c.G, c.B);

    /// <summary>
    /// The other person's bubble colour: iPhone blue, SMS green, a custom colour, iOS grey, or the live accent (read from
    /// <see cref="Theme.Accent"/>, never the shared brush) nudged away from <paramref name="sent"/> when they'd look alike.
    /// </summary>
    public static Color ReceivedColour(ReceivedBubbleColour setting, SentFill sent, AppPalette p)
    {
        if (setting == ReceivedBubbleColour.Grey || Theme.HighContrast) return Received(p).Color;
        switch (setting)
        {
            case ReceivedBubbleColour.Blue: return BlueColours(p).Item2;
            case ReceivedBubbleColour.Green: return GreenColours(p).Item2;
            case ReceivedBubbleColour.Custom: return Custom(MessagesApp.Settings.ReceivedCustomColour, BlueColours(p).Item2);
        }
        var c = BubbleStyle.ReceivedAccent(ToRgb(Theme.Accent), ToRgb(SentColours(sent, p).Bottom), p.IsLight);
        return Color.FromRgb(c.R, c.G, c.B);
    }

    /// <summary>A received bubble's fill: a fresh brush of its own.</summary>
    public static SolidColorBrush ReceivedFill(ReceivedBubbleColour setting, SentFill sent, AppPalette p)
    {
        var c = ReceivedColour(setting, sent, p);
        return F(c.R, c.G, c.B);
    }

    /// <summary>Text on a received bubble: readable on its fill (black on a light accent, else white; the grey keeps the look's text).</summary>
    public static SolidColorBrush ReceivedInk(ReceivedBubbleColour setting, SentFill sent, AppPalette p)
    {
        if (setting == ReceivedBubbleColour.Grey || Theme.HighContrast) return ReceivedText(p);
        if (setting is ReceivedBubbleColour.Blue or ReceivedBubbleColour.Green) return F(0xFF, 0xFF, 0xFF); // like iMessage / SMS
        return BubbleStyle.WhiteTextOn(ToRgb(ReceivedColour(setting, sent, p))) ? F(0xFF, 0xFF, 0xFF) : F(0, 0, 0);
    }

    /// <summary>The input field's fill.</summary>
    public static SolidColorBrush Field(AppPalette p) => p.IsLight
        ? new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF))
        : new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    // ───────── avatars ─────────

    static readonly Dictionary<string, BitmapSource?> Photos = new();

    /// <summary>A round avatar: the contact's photo, else initials on iOS's grey gradient, else a person symbol.</summary>
    public static FrameworkElement Avatar(string name, byte[]? photo, double size, string cacheKey)
    {
        var g = new Grid { Width = size, Height = size };
        BitmapSource? bmp = null;
        if (photo is not null && !Photos.TryGetValue(cacheKey, out bmp))
        {
            bmp = Decode(photo, (int)(size * 2));
            if (Photos.Count > 400) Photos.Clear();
            Photos[cacheKey] = bmp;
        }
        if (bmp is not null)
        {
            g.Children.Add(new Ellipse { Fill = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } });
        }
        else
        {
            g.Children.Add(new Ellipse
            {
                Fill = new LinearGradientBrush(Color.FromRgb(0xA5, 0xAB, 0xB8), Color.FromRgb(0x85, 0x89, 0x94), 90),
            });
            var initials = ChatLayout.Initials(name);
            UIElement mark = initials.Length > 0
                ? new TextBlock { Text = initials, FontFamily = Theme.DisplayFont, FontSize = size * 0.4, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : Ui.Icon("", size * 0.46, Brushes.White); // a person
            if (mark is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; }
            g.Children.Add(mark);
        }
        AutomationProperties.SetName(g, name);
        return g;
    }

    /// <summary>A group's avatar: two small ones overlapping.</summary>
    public static FrameworkElement GroupAvatar(IReadOnlyList<(string Name, byte[]? Photo, string Key)> people, double size)
    {
        if (people.Count < 2) return Avatar(people.FirstOrDefault().Name ?? "", people.FirstOrDefault().Photo, size, people.FirstOrDefault().Key ?? "");
        var g = new Grid { Width = size, Height = size };
        var a = Avatar(people[0].Name, people[0].Photo, size * 0.66, people[0].Key);
        var b = Avatar(people[1].Name, people[1].Photo, size * 0.66, people[1].Key);
        a.HorizontalAlignment = HorizontalAlignment.Left; a.VerticalAlignment = VerticalAlignment.Top;
        b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(a);
        g.Children.Add(b);
        return g;
    }

    public static BitmapSource? Decode(byte[] bytes, int width = 0)
    {
        try
        {
            var bi = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) bi.DecodePixelWidth = width;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception) { return null; }
    }

    // ───────── bubbles ─────────

    /// <summary>
    /// The bubble's tail, for the right side (my messages); it's mirrored for the left. It sits just outside the
    /// bubble's bottom corner and fills that corner (the bubbles are opaque, so the overlap doesn't show).
    /// </summary>
    public static System.Windows.Shapes.Path Tail(Brush fill, bool right)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M5,0 C5,9 7.5,14.5 14,18 C10,18.6 4,18.3 0,18 L0,12 C3,11 5,8 5,0 Z"),
            Fill = fill, Width = 14, Height = 18, Stretch = Stretch.None,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = right ? new Thickness(0, 0, -9, 0) : new Thickness(-9, 0, 0, 0),
            IsHitTestVisible = false,
        };
        if (!right) { path.RenderTransformOrigin = new Point(0.5, 0.5); path.RenderTransform = new ScaleTransform(-1, 1); }
        return path;
    }

    /// <summary>Rounded corners for a bubble: tighter where it joins the bubbles of its run, and at the tail (<see cref="BubbleStyle.For"/>).</summary>
    public static CornerRadius Corners(bool right, BubblePosition position, bool tail)
    {
        var c = BubbleStyle.For(right, position, tail);
        return new CornerRadius(c.TopLeft, c.TopRight, c.BottomRight, c.BottomLeft);
    }

    /// <summary>Keeps an element's corners rounded with a clip that follows its size (Border doesn't clip its child).</summary>
    public static void RoundClip(FrameworkElement e, double radius)
    {
        void Set() => e.Clip = new RectangleGeometry(new Rect(0, 0, e.ActualWidth, e.ActualHeight), radius, radius);
        e.SizeChanged += (_, _) => Set();
    }

    // ───────── link previews (only when switched on) ─────────

    static readonly HttpClient Http = MakeHttp();
    static readonly Dictionary<string, Task<LinkPreviewInfo?>> Previews = new();

    static HttpClient MakeHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) LinkPreview");
        return h;
    }

    public static Task<LinkPreviewInfo?> Preview(string url)
    {
        if (Previews.TryGetValue(url, out var t)) return t;
        return Previews[url] = Fetch(url);
    }

    static async Task<LinkPreviewInfo?> Fetch(string url)
    {
        try
        {
            var full = url.Contains("://") ? url : "https://" + url;
            if (!Uri.TryCreate(full, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
            using var resp = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType?.Contains("html") != true) return null;
            await using var s = await resp.Content.ReadAsStreamAsync();
            var buf = new byte[300_000];
            int n = 0, r;
            while (n < buf.Length && (r = await s.ReadAsync(buf.AsMemory(n))) > 0) n += r;
            return LinkPreview.Parse(System.Text.Encoding.UTF8.GetString(buf, 0, n), full);
        }
        catch (Exception ex) { Log.Info("[Messages] preview: " + ex.Message); return null; }
    }
}
