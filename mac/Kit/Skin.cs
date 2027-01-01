using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;

namespace Arctolite.UI;

/// <summary>Arctolite's live colours: shared brushes recoloured in place, so a change reaches everything on screen.</summary>
public static class Skin
{
    public static bool IsDark { get; private set; } = true;
    public static readonly Color ArctoliteBlue = Color.FromRgb(0x15, 0xCE, 0xEB), DefaultAccent = Colors.Black;
    public static Color Accent { get; private set; } = DefaultAccent;
    public static bool AccentIsDark { get; private set; } = true;
    public static bool AccentNeedsOutline { get; private set; } = true;
    public static double FontScale { get; private set; } = 1;
    /// <summary>The smallest button: 36 points suits a mouse and trackpad (Windows uses 48 for fingers).</summary>
    public static double MinTarget { get; private set; } = 36;
    public static bool HighContrast => false;
    public static double GlassAmount => 1;

    static SolidColorBrush B(uint argb) => new(Color.FromUInt32(argb));
    public static readonly SolidColorBrush Text = B(0xFFFFFFFF), SubText = B(0xB0FFFFFF), GlassFill = B(0xFF2B2B30), GlassStrong = B(0xFF232327), HomeSurface = GlassFill, Surface = B(0xFF232327), GlassStroke = B(0x2AFFFFFF),
        Hover = B(0x1EFFFFFF), Pressed = B(0x34FFFFFF), AccentBrush = B(0xFF000000), AccentSoft = B(0x2AFFFFFF), AccentOutline = B(0x40FFFFFF), AccentOutlineOnDark = B(0x40FFFFFF), AccentInk = B(0xFFF2F2F7), AccentInkOnDark = B(0xFFF2F2F7),
        AccentInkOnLight = B(0xFF000000), AccentText = B(0xFFF2F2F7), AccentTextOnDark = B(0xFFF2F2F7), AccentTextOnLight = B(0xFF1C1C1E), OnAccent = B(0xFFFFFFFF), Danger = B(0xFFFF5A5F), Dim = B(0x70000000), Track = B(0x38FFFFFF), Label = B(0xFFFFFFFF), Focus = B(0xFFFFFFFF);

    // San Francisco on the Mac; Inter (built in) where it can't be had, such as the off-screen checks.
    public static FontFamily UiFont { get; } = new(".AppleSystemUIFont, fonts:Inter#Inter");
    public static FontFamily DisplayFont => UiFont;
    public static FontFamily SerifFont { get; } = new("Georgia, Times New Roman");
    public static FontFamily MonoFont { get; } = new("SF Mono, Menlo, Monaco");
    public static event Action? Changed;
    public static double Fs(double size) => size * FontScale;
    static Rgb ToRgb(Color c) => new(c.R, c.G, c.B);
    static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);
    /// <summary>macOS is set to light.</summary>
    public static bool SystemLight => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Light;

    public static Color ResolveAccent(string a) => a switch
    {
        "black" or "" => DefaultAccent, "blue" => ArctoliteBlue,
        "mac" => Application.Current?.PlatformSettings?.GetColorValues().AccentColor1 ?? ArctoliteBlue,
        _ => Parse(a, DefaultAccent),
    };

    /// <summary>Colours for menus, sheets and shared controls, in the light or dark the app shows.</summary>
    public static void Apply(bool dark)
    {
        var s = SharedSettings.Now; IsDark = dark; FontScale = Math.Clamp(s.TextScale, 0.8, 1.6); Accent = ResolveAccent(s.Accent); Anim.Enabled = s.Motion;
        static void Set(SolidColorBrush b, uint argb) => b.Color = Color.FromUInt32(argb);
        if (dark) { Set(Text, 0xFFFFFFFF); Set(SubText, 0xB0FFFFFF); Set(GlassFill, 0xFF2E2E33); Set(GlassStrong, 0xFF232327); Set(Surface, 0xFF232327); Set(GlassStroke, 0x2AFFFFFF); Set(Hover, 0x1EFFFFFF); Set(Pressed, 0x34FFFFFF); Set(Track, 0x38FFFFFF); Set(Label, 0xFFFFFFFF); Set(Focus, 0xFFFFFFFF); Set(Dim, 0x80000000); }
        else { Set(Text, 0xFF14161C); Set(SubText, 0xA814161C); Set(GlassFill, 0xFFEDEDF1); Set(GlassStrong, 0xFFF8F8FA); Set(Surface, 0xFFFAFAFC); Set(GlassStroke, 0x1C000000); Set(Hover, 0x12000000); Set(Pressed, 0x22000000); Set(Track, 0x26000000); Set(Label, 0xFF101218); Set(Focus, 0xFF101218); Set(Dim, 0x40000000); }
        var a = ToRgb(Accent); AccentIsDark = AccentContrast.IsDark(a); AccentNeedsOutline = !s.Glow && AccentContrast.NeedsOutline(a, dark);
        AccentBrush.Color = Accent; OnAccent.Color = Luma(Accent) > 0.6 ? Colors.Black : Colors.White; AccentOutline.Color = Color.FromArgb(AccentNeedsOutline ? AccentContrast.OutlineAlpha : (byte)0, 255, 255, 255); AccentOutlineOnDark.Color = Color.FromArgb(AccentIsDark ? AccentContrast.OutlineAlpha : (byte)0, 255, 255, 255);
        var (soft, sa) = AccentIsDark ? AccentContrast.Soft(a, dark) : (a, AccentContrast.SoftAlpha); AccentSoft.Color = Color.FromArgb(sa, soft.R, soft.G, soft.B);
        AccentInkOnDark.Color = ToColor(AccentContrast.Ink(a, true)); AccentInkOnLight.Color = ToColor(AccentContrast.Ink(a, false)); AccentInk.Color = dark ? AccentInkOnDark.Color : AccentInkOnLight.Color;
        AccentTextOnDark.Color = ToColor(AccentContrast.ReadableText(a, true)); AccentTextOnLight.Color = ToColor(AccentContrast.ReadableText(a, false)); AccentText.Color = dark ? AccentTextOnDark.Color : AccentTextOnLight.Color;
        AccentGlow.Configure(s, a); if (Application.Current is { } app) app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light; Changed?.Invoke();
    }
    public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
    public static Color Parse(string? hex, Color fallback) => hex is not null && Color.TryParse(hex, out var c) ? c : fallback;
    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}

/// <summary>
/// Arctolite's accent glow: the island's gradient around accent buttons, switches and sliders. Here it always stands
/// still: same look, and nothing redraws while idle.
/// </summary>
public static class AccentGlow
{
    static (double Outer, double Alpha)[] _rings = []; static IBrush? _brush; static bool _on = true; static double _edge = 0.9;
    internal static void Configure(SharedSettings s, Rgb accent)
    {
        _on = s.Glow; double o = AccentGlowLogic.Opacity(AccentGlowStrength.Subtle) * 1.15; _rings = AccentGlowLogic.SoftRings(o, 3); _edge = AccentGlowLogic.EdgeOpacity(o);
        var g = new ConicGradientBrush { Angle = 0 }; foreach (var (c, at) in AccentGlowLogic.Stops(AccentGlowLogic.Palette(s.GlowColors, accent))) g.GradientStops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), at)); _brush = g.ToImmutable();
    }
    /// <summary>Draws the glow around a shape (behind it).</summary>
    public static void Draw(DrawingContext dc, Rect r, double radius)
    {
        if (!_on || _brush is null || r.Width < 2 || r.Height < 2) return; radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        foreach (var (outer, alpha) in _rings) { if (alpha < 0.004 || outer > 15) continue; using (dc.PushOpacity(alpha)) dc.DrawRectangle(_brush, null, r.Inflate(outer), radius + outer, radius + outer); }
        using (dc.PushOpacity(_edge)) dc.DrawRectangle(_brush, null, r.Inflate(AccentGlowLogic.EdgeWidth), radius + 2, radius + 2);
    }
}

/// <summary>An icon: a TextBlock holding a Windows glyph (or "sf:name"), drawn as that symbol in the text's colour.</summary>
public sealed class IconBlock : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    static IconBlock() { AffectsRender<IconBlock>(TextProperty, ForegroundProperty, FontSizeProperty); AffectsMeasure<IconBlock>(FontSizeProperty, TextProperty); }
    bool Symbol => Symbols.NameOf(Text) is not null;
    protected override Size MeasureOverride(Size a) => Symbol ? new Size(FontSize * 1.22 + Padding.Left + Padding.Right, FontSize * 1.22 + Padding.Top + Padding.Bottom) : base.MeasureOverride(a);
    protected override Size ArrangeOverride(Size f) => Symbol ? f : base.ArrangeOverride(f);
    protected override void RenderTextLayout(DrawingContext dc, Point origin)
    {
        if (Symbols.NameOf(Text) is not { } name) { base.RenderTextLayout(dc, origin); return; }
        double size = FontSize * 1.22, scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 2; int px = Math.Clamp((int)Math.Ceiling(size * Math.Max(2, scale)), 8, 1024);
        if (Symbols.Picture(name, px) is not { } pic) return; var r = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
        using (dc.PushOpacityMask(new ImageBrush(pic) { Stretch = Stretch.Fill }, r)) dc.FillRectangle(Foreground ?? Skin.Text, r);
    }
}

public static class Ui
{
    public static TextBlock Icon(string glyph, double size = 18, IBrush? fg = null) => new IconBlock { Text = glyph, FontSize = size, Foreground = fg ?? Skin.Text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    public static TextBlock Text(string text, double size = 15, IBrush? fg = null, FontWeight? weight = null, bool wrap = false) => new()
    {
        Text = text, FontFamily = Skin.UiFont, FontSize = Skin.Fs(size), Foreground = fg ?? Skin.Text, FontWeight = weight ?? FontWeight.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };
    /// <summary>A raised panel (menus, sheets): solid, with a hairline and a soft shadow.</summary>
    public static Border Glass(double radius = 24, bool strong = true, bool shadow = true) => new()
    {
        Background = strong ? Skin.Surface : Skin.GlassFill, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), BoxShadow = shadow ? Shadow() : default,
    };
    public static BoxShadows Shadow(double blur = 40, double y = 12, byte alpha = 0) => new(new BoxShadow { Blur = blur, OffsetY = y, Color = Color.FromArgb(alpha > 0 ? alpha : Skin.IsDark ? (byte)0x90 : (byte)0x38, 0, 0, 0) });
    public static void Announce(Control e, string text) => AutomationProperties.SetName(e, text);
    public static void AccentFill(Border b, Apps.AppPalette p, double thickness = 1) { b.Background = Skin.AccentBrush; b.BorderBrush = p.AccentOutline; b.BorderThickness = new Thickness(thickness); }
    /// <summary>A thumbnail or picture file as a bitmap at most <paramref name="px"/> wide (0: whole); null when it can't be read. Any picture macOS knows. Call off the UI thread.</summary>
    public static Bitmap? Decode(string path, int px = 0)
    {
        try { var b = Mac.Thumbnail(path, px > 0 ? px : 8192); if (b is null) return null; using var m = new MemoryStream(b); return new Bitmap(m); } catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or NotSupportedException) { Log.Info("Picture: " + e.Message); return null; }
    }
    public static Bitmap? Decode(byte[] data, int px = 0)
    {
        try { using var m = new MemoryStream(data); return px > 0 ? Bitmap.DecodeToWidth(m, px) : new Bitmap(m); }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or NotSupportedException) { if (Mac.Picture(data) is not { } png) return null; try { using var m = new MemoryStream(png); return px > 0 ? Bitmap.DecodeToWidth(m, px) : new Bitmap(m); } catch (Exception) { return null; } }
    }
    public static async Task Copy(Visual at, string text) { if (TopLevel.GetTopLevel(at)?.Clipboard is { } c) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, text); }
}
