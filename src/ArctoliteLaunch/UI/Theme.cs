using System.Windows;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Live theme. Brushes are shared, mutable instances: changing the theme updates every element that uses them
/// without rebuilding the UI.
/// </summary>
public static class Theme
{
    public static bool IsDark { get; private set; } = true;
    /// <summary>The look chosen in Settings › General › Appearance (Auto matches Windows' light/dark setting).</summary>
    public static ThemeMode Mode { get; private set; } = ThemeMode.Auto;
    /// <summary>Pure black surfaces (the OLED black look, or the OLED black wallpaper).</summary>
    public static bool IsOled { get; private set; }
    /// <summary>The flat look: solid surfaces instead of glass.</summary>
    public static bool Flat { get; private set; }
    /// <summary>How much glass Home's surfaces show (0 – 1): the tint slider below 30% fades tint, blur, sheen and rim to nothing.</summary>
    public static double GlassAmount { get; private set; } = 1;
    public static bool HighContrast { get; private set; }
    /// <summary>Arctolite's own light blue (#15CEEB): the default accent before 3.11, still offered as "Arctolite blue".</summary>
    public static readonly Color ArctoliteBlue = Color.FromRgb(0x15, 0xCE, 0xEB);
    /// <summary>Every app's default accent since 3.11: pure black (#000000).</summary>
    public static readonly Color DefaultAccent = Colors.Black;
    /// <summary>
    /// THE accent colour every Arctolite app uses (Arctolite Launch's Settings › Appearance › Accent color: black by
    /// default, Arctolite blue, Windows' accent, or your own; standalone apps read the launcher's choice from accent.json).
    /// Use this, or <see cref="AccentBrush"/> (live: it changes in place), instead of an app colour of your own.
    /// </summary>
    public static Color Accent { get; private set; } = DefaultAccent;
    /// <summary>
    /// The chosen accent is dark (black by default): accent buttons are painted plain, without the glass sheen and rim
    /// that would turn it grey (see <see cref="AccentContrast"/>).
    /// </summary>
    public static bool AccentIsDark { get; private set; } = true;
    /// <summary>A dark accent on a dark/OLED background: accent buttons and switches get <see cref="AccentOutline"/> around them.</summary>
    public static bool AccentNeedsOutline { get; private set; } = true;
    public static double FontScale { get; private set; } = 1;
    public static double MinTarget { get; private set; } = 48;
    public static bool ThickFocus { get; private set; } = true;

    public static readonly SolidColorBrush Text = new(Colors.White);
    public static readonly SolidColorBrush SubText = new(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush GlassFill = new(Color.FromArgb(0x55, 0x20, 0x24, 0x30));
    public static readonly SolidColorBrush GlassStrong = new(Color.FromArgb(0xC8, 0x1C, 0x20, 0x2A));
    /// <summary>Home's own surfaces (widgets, search bar, dock, window bar, top bar buttons): the glass colours, or in the
    /// flat look as see-through as you choose (menus and Settings keep <see cref="GlassStrong"/>, always readable).</summary>
    public static readonly SolidColorBrush HomeSurface = new(Color.FromArgb(0x55, 0x20, 0x24, 0x30));
    public static readonly SolidColorBrush HomeSurfaceStrong = new(Color.FromArgb(0xC8, 0x1C, 0x20, 0x2A));
    /// <summary>
    /// Menus, sheets and toasts inside app windows: an opaque surface in the launcher's light or dark (their text is
    /// <see cref="Text"/>), so they read over any content.
    /// </summary>
    public static readonly SolidColorBrush Surface = new(Color.FromRgb(0x23, 0x23, 0x27));
    public static readonly SolidColorBrush GlassStroke = new(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Hover = new(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Pressed = new(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
    /// <summary>The shared accent as a brush (updated in place when the accent changes). See <see cref="Accent"/>.</summary>
    public static readonly SolidColorBrush AccentBrush = new(Colors.Black);
    public static readonly SolidColorBrush AccentSoft = new(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
    /// <summary>
    /// The thin outline around accent fills when the accent is too dark to see on the background (black on dark or
    /// OLED black): white at 25%; transparent otherwise. Shared and recoloured in place like the other Theme brushes.
    /// </summary>
    public static readonly SolidColorBrush AccentOutline = new(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    /// <summary>The same outline for a dark app look (<see cref="Apps.AppPalette.AccentOutline"/>), whatever Home's look is.</summary>
    public static readonly SolidColorBrush AccentOutlineOnDark = new(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    /// <summary>
    /// Accent-coloured text, glyphs, links and thin lines ("ink") on Home's look: the accent when it stands out there,
    /// otherwise near-white (dark looks) or near-black (light look), see <see cref="AccentContrast.Ink"/>. Live: updated
    /// in place with the accent (and each frame of the accent animation). Fills keep <see cref="AccentBrush"/>.
    /// </summary>
    public static readonly SolidColorBrush AccentInk = new(Color.FromRgb(0xF2, 0xF2, 0xF7));
    /// <summary>Accent ink on a dark surface (dark and OLED app looks): <see cref="Apps.AppPalette.AccentInk"/>.</summary>
    public static readonly SolidColorBrush AccentInkOnDark = new(Color.FromRgb(0xF2, 0xF2, 0xF7));
    /// <summary>Accent ink on a light surface (the light app look, white keys and cards).</summary>
    public static readonly SolidColorBrush AccentInkOnLight = new(Colors.Black);
    /// <summary>
    /// 3.20.1: a readable accent for text, links, icons and labels on Home's look — at least 3:1 against the background
    /// (<see cref="AccentContrast.ReadableText"/>): the accent when it's readable, otherwise the same hue lightened (dark
    /// looks) or darkened (light look); black/grey accents become the theme's text colour. Shared and live like
    /// <see cref="AccentInk"/> (updated in place by Apply and each accent-animation frame): never freeze it or put it in
    /// resources/styles.
    /// </summary>
    public static readonly SolidColorBrush AccentText = new(Color.FromRgb(0xF2, 0xF2, 0xF7));
    /// <summary>Readable accent text on a dark surface (dark and OLED app looks): <see cref="Apps.AppPalette.AccentText"/>.</summary>
    public static readonly SolidColorBrush AccentTextOnDark = new(Color.FromRgb(0xF2, 0xF2, 0xF7));
    /// <summary>Readable accent text on a light surface (the light app look).</summary>
    public static readonly SolidColorBrush AccentTextOnLight = new(Color.FromRgb(0x1C, 0x1C, 0x1E));
    public static readonly SolidColorBrush OnAccent = new(Colors.White);
    public static readonly SolidColorBrush Danger = new(Color.FromRgb(0xFF, 0x5A, 0x5F));
    public static readonly SolidColorBrush Dim = new(Color.FromArgb(0x66, 0, 0, 0));
    public static readonly SolidColorBrush Track = new(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush Label = new(Colors.White);
    public static readonly SolidColorBrush FolderFill = new(Color.FromArgb(0x8C, 0x2A, 0x2F, 0x3A));
    public static readonly SolidColorBrush Focus = new(Colors.White);
    public static readonly SolidColorBrush BaseTint = new(Colors.Black);

    /// <summary>
    /// iOS look: San Francisco if it's installed (SF Pro), otherwise Inter, which is built into Arctolite Launch
    /// (SIL Open Font License, see Fonts/Inter-LICENSE.txt) and looks very close. Segoe UI only if all else fails.
    /// </summary>
    public const string AppleText = "SF Pro Text, SF Pro, ./Fonts/#Inter, Segoe UI Variable Text, Segoe UI";
    public const string AppleDisplay = "SF Pro Display, SF Pro, ./Fonts/#Inter Display, ./Fonts/#Inter, Segoe UI Variable Display, Segoe UI";
    /// <summary>Where the built-in fonts live (works from the Arctolite Files exe too).</summary>
    static readonly Uri FontBase = new($"pack://application:,,,/{typeof(Theme).Assembly.GetName().Name};component/");
    public static FontFamily Apple(string chain) => new(FontBase, chain);
    /// <summary>The label-font setting value that means "the iOS font".</summary>
    public const string SystemLabelFont = "iOS (San Francisco)";

    public static FontFamily UiFont { get; } = Apple(AppleText);
    public static FontFamily DisplayFont { get; } = Apple(AppleDisplay);
    /// <summary>White to soft silver, top to bottom, for app names and the clock (follows a custom label colour).</summary>
    /// <remarks>One brush, updated in place, so a light/dark switch reaches every label at once.</remarks>
    public static readonly LinearGradientBrush LabelGradient = new(new GradientStopCollection { new(Colors.White, 0), new(Colors.White, 0.35), new(Color.FromRgb(0xBD, 0xC2, 0xCC), 1) }, 90);

    static void SetGradient(Color c)
    {
        var low = Color.FromArgb(c.A, (byte)(c.R * 0.74), (byte)(c.G * 0.76), (byte)(c.B * 0.8));
        if (LabelGradient.IsFrozen || LabelGradient.GradientStops.IsFrozen) { Arctolite.Services.Log.Note("Theme: the label gradient is frozen; it keeps its colour"); return; }
        LabelGradient.GradientStops[0].Color = c;
        LabelGradient.GradientStops[1].Color = c;
        LabelGradient.GradientStops[2].Color = low;
    }
    public static FontFamily IconFont { get; } = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static FontFamily LabelFont { get; private set; } = Apple(AppleText);
    public static double LabelSize { get; private set; } = 14;

    public static event Action? Changed;

    public static double Fs(double size) => size * FontScale;

    /// <summary>The settings <see cref="Apply"/> last used (so a changed shared accent can be re-applied).</summary>
    public static AppSettings? Last { get; private set; }

    /// <summary>The accent for the saved choice: black, Arctolite blue, Windows' accent (black if it can't be read), or the custom colour.</summary>
    public static Color ResolveAccent(GeneralSettings g) => g.AccentMode switch
    {
        AccentMode.Custom => Parse(g.AccentColor, DefaultAccent),
        AccentMode.System => SystemStatus.SystemAccent() ?? DefaultAccent,
        AccentMode.Arctolite => ArctoliteBlue,
        _ => DefaultAccent,
    };

    static Rgb ToRgb(Color c) => new(c.R, c.G, c.B);

    public static void Apply(AppSettings s)
    {
        Last = s;
        var g = s.General;
        Mode = g.Theme is ThemeMode.Light or ThemeMode.Dark or ThemeMode.Oled ? g.Theme : ThemeMode.Auto;
        IsOled = false;
        IsDark = Mode switch { ThemeMode.Light => false, ThemeMode.Dark or ThemeMode.Oled => true, _ => !Arctolite.UI.Apps.Looks.WindowsLight };
        // Invert text: dark text on light glass (for a very light wallpaper), or the other way round.
        if (s.Layout.InvertText) IsDark = !IsDark;
        HighContrast = s.Accessibility.HighContrast switch
        {
            HighContrastMode.On => true,
            HighContrastMode.Off => false,
            _ => SystemParameters.HighContrast,
        };
        Accent = ResolveAccent(g);
        FontScale = s.Accessibility.TextScale;
        MinTarget = s.Accessibility.MinTouchTarget;
        ThickFocus = s.Accessibility.ThickFocus;
        LabelFont = s.Layout.LabelFont == SystemLabelFont ? UiFont : new FontFamily(s.Layout.LabelFont + ", Segoe UI");
        LabelSize = s.Layout.LabelSize * FontScale;
        double glass = s.Layout.GlassOpacity;
        bool liquid = s.Layout.LiquidGlass;
        // Thinner tint only where a blurred backdrop sits under the glass (not over video, Mica/Acrylic or moving gradients).
        bool clearer = liquid && s.Wallpaper.Mode is not (WallpaperMode.Video or WallpaperMode.SystemMica or WallpaperMode.SystemAcrylic or WallpaperMode.DynamicGradient);
        Flat = s.Layout.FlatSurfaces;
        GlassBackdrop.Enabled = liquid && !Flat; // flat: no backdrop, rims or sheen anywhere

        if (HighContrast)
        {
            Set(Text, SystemColors.WindowTextColor);
            Set(SubText, SystemColors.WindowTextColor);
            Set(GlassFill, SystemColors.WindowColor);
            Set(GlassStrong, SystemColors.WindowColor);
            Set(Surface, SystemColors.WindowColor);
            Set(GlassStroke, SystemColors.WindowTextColor);
            Set(Hover, SystemColors.HighlightColor, 0x60);
            Set(Pressed, SystemColors.HighlightColor);
            Set(AccentBrush, SystemColors.HighlightColor);
            Set(AccentSoft, SystemColors.HighlightColor, 0x80);
            Set(OnAccent, SystemColors.HighlightTextColor);
            Set(Label, SystemColors.WindowTextColor);
            Set(Track, SystemColors.GrayTextColor);
            Set(Focus, SystemColors.HighlightColor);
            Set(Dim, SystemColors.WindowColor, 0xE0);
            Set(FolderFill, SystemColors.WindowColor);
            Set(BaseTint, SystemColors.WindowColor);
        }
        else if (IsDark)
        {
            Set(Text, Colors.White);
            Set(SubText, Colors.White, 0xB0);
            // Neutral (no blue cast).
            Set(GlassFill, Color.FromRgb(0x1F, 0x1F, 0x22), (byte)(0x30 + glass * 0x90));
            Set(GlassStrong, Color.FromRgb(0x1B, 0x1B, 0x1E), clearer ? (byte)(0x70 + glass * 0x60) : (byte)0xD8);
            Set(Surface, Color.FromRgb(0x23, 0x23, 0x27));
            Set(GlassStroke, Colors.White, 0x2A);
            Set(Hover, Colors.White, 0x1E);
            Set(Pressed, Colors.White, 0x34);
            Set(Label, s.Layout.LabelColorMode == LabelColorMode.Custom ? Parse(s.Layout.LabelColor, Colors.White) : Colors.White);
            Set(Track, Colors.White, 0x38);
            Set(Focus, Colors.White);
            Set(Dim, Colors.Black, 0x70);
            Set(BaseTint, Colors.Black);
            IsOled = s.Wallpaper.Mode == WallpaperMode.OledBlack || Mode == ThemeMode.Oled;
            if (IsOled)
            {
                // Pure black: the glass is black too (only its rim and sheen show), so OLED pixels stay off.
                Set(GlassFill, Colors.Black, (byte)(0x90 + glass * 0x60));
                Set(GlassStrong, Color.FromRgb(0x0A, 0x0A, 0x0C), 0xF0);
                Set(Surface, Color.FromRgb(0x12, 0x12, 0x14));
                Set(BaseTint, Colors.Black);
            }
        }
        else
        {
            Set(Text, Color.FromRgb(0x14, 0x16, 0x1C));
            Set(SubText, Color.FromRgb(0x14, 0x16, 0x1C), 0xA8);
            Set(GlassFill, Colors.White, (byte)(0x40 + glass * 0x90));
            Set(GlassStrong, Color.FromRgb(0xF6, 0xF7, 0xFA), clearer ? (byte)(0x88 + glass * 0x50) : (byte)0xE8);
            Set(Surface, Color.FromRgb(0xF8, 0xF8, 0xFA));
            Set(GlassStroke, Colors.Black, 0x1C);
            Set(Hover, Colors.Black, 0x12);
            Set(Pressed, Colors.Black, 0x22);
            Set(Label, s.Layout.LabelColorMode == LabelColorMode.Custom ? Parse(s.Layout.LabelColor, Colors.White) : Color.FromRgb(0x10, 0x12, 0x18));
            Set(Track, Colors.Black, 0x26);
            Set(Focus, Color.FromRgb(0x10, 0x12, 0x18));
            Set(Dim, Colors.White, 0x60);
            Set(BaseTint, Color.FromRgb(0xF2, 0xF3, 0xF7));
        }
        if (Flat && !HighContrast)
        {
            // Solid surfaces with a hint of the accent colour (like Material You's tonal surfaces); no outlines.
            static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
            bool oled = IsDark && IsOled;
            var fill = IsDark ? (oled ? Color.FromRgb(0x14, 0x14, 0x16) : Color.FromRgb(0x2B, 0x2B, 0x30)) : Color.FromRgb(0xF4, 0xF4, 0xF7);
            var strong = IsDark ? (oled ? Color.FromRgb(0x0E, 0x0E, 0x10) : Color.FromRgb(0x23, 0x23, 0x27)) : Colors.White;
            Set(GlassFill, Mix(fill, Accent, 0.07));
            Set(GlassStrong, Mix(strong, Accent, 0.05));
            Set(GlassStroke, Colors.Transparent, 0);
        }
        {
            GlassAmount = HighContrast ? 1 : Math.Clamp(s.Layout.GlassOpacity / 0.3, 0, 1);
            double op = HighContrast ? 1 : Flat ? s.Layout.FlatOpacity : GlassAmount;
            Set(HomeSurface, GlassFill.Color, (byte)Math.Round(GlassFill.Color.A * op));
            Set(HomeSurfaceStrong, GlassStrong.Color, (byte)Math.Round(GlassStrong.Color.A * op));
        }
        AccentIsDark = !HighContrast && AccentContrast.IsDark(ToRgb(Accent));
        // With the accent glow on, the island-style glow is what makes a black control stand out on a dark look —
        // no white outline then (the user didn't want any white). Without the glow the outline keeps it visible.
        AccentNeedsOutline = !HighContrast && !s.General.AccentGlow && AccentContrast.NeedsOutline(ToRgb(Accent), IsDark);
        Set(AccentOutline, Colors.White, AccentNeedsOutline ? AccentContrast.OutlineAlpha : (byte)0);
        Set(AccentOutlineOnDark, Colors.White, !HighContrast && AccentIsDark ? AccentContrast.OutlineAlpha : (byte)0);
        if (HighContrast)
        {
            Set(AccentInk, SystemColors.HighlightColor);
            Set(AccentInkOnDark, SystemColors.HighlightColor);
            Set(AccentInkOnLight, SystemColors.HighlightColor);
            Set(AccentText, SystemColors.HotTrackColor);
            Set(AccentTextOnDark, SystemColors.HotTrackColor);
            Set(AccentTextOnLight, SystemColors.HotTrackColor);
        }
        else SetInk(Accent);
        if (!HighContrast)
        {
            Set(AccentBrush, Accent);
            SetSoft(Accent);
            Set(OnAccent, Luma(Accent) > 0.6 ? Colors.Black : Colors.White);
            var fc = Parse(s.Layout.FolderColor, Color.FromRgb(0x2A, 0x2F, 0x3A));
            Set(FolderFill, fc, (byte)(s.Layout.FolderOpacity * 255));
        }
        SetGradient(Label.Color);
        LiquidBrushes.Apply(IsDark, Flat && !HighContrast);
        try { ScrollBars.Refresh(); } catch { }
        // 3.17: Settings › Advanced › Compatibility rendering, before the accent clock decides (it reads it via GlowWatch).
        try { Seen.Presence.Compatibility = s.Advanced.CompatibilityRendering; } catch (Exception ex) { Log.Warn("Presence: " + ex.Message); }
        // 3.19: Settings › Performance › Efficiency mode in the background (off under Compatibility rendering).
        try { Platform.Efficiency.Configure(s.Performance.EfficiencyMode, s.Advanced.CompatibilityRendering); } catch (Exception ex) { Log.Warn("Efficiency mode: " + ex.Message); }
        // The accent animation (if one is chosen) takes over the accent brushes from here, frame by frame.
        AccentFx.Configure(s);
        Changed?.Invoke();
    }

    /// <summary>
    /// One frame of the accent animation: the shared accent brushes take <paramref name="c"/> (set in place, never
    /// animated with a WPF animation) and the text on them is white or black for the whole animation.
    /// </summary>
    static bool _frozenLogged;

    internal static void SetLiveAccent(Color c, bool whiteText)
    {
        if (HighContrast) return;
        // Each brush on its own: one frozen brush (a bug elsewhere) must not stop the others from moving.
        if (AccentBrush.IsFrozen || AccentSoft.IsFrozen || OnAccent.IsFrozen)
        {
            if (!_frozenLogged) { _frozenLogged = true; Arctolite.Services.Log.Note("Accent animation: a shared accent brush is frozen (something froze it); it can't move"); }
        }
        if (!AccentBrush.IsFrozen && AccentBrush.Color != c) AccentBrush.Color = c;
        if (!AccentSoft.IsFrozen) { var soft = SoftColor(c); if (AccentSoft.Color != soft) AccentSoft.Color = soft; }
        var on = whiteText ? Colors.White : Colors.Black;
        if (!OnAccent.IsFrozen && OnAccent.Color != on) OnAccent.Color = on;
        SetInk(c);
    }

    /// <summary>The plain accent again (the animation paused or stopped).</summary>
    internal static void RestoreAccent()
    {
        if (HighContrast) return;
        Set(AccentBrush, Accent);
        SetSoft(Accent);
        Set(OnAccent, Luma(Accent) > 0.6 ? Colors.Black : Colors.White);
        SetInk(Accent);
    }

    /// <summary>The accent ink and readable accent text brushes for accent colour <paramref name="c"/> (plain property sets, cheap enough per frame).</summary>
    static void SetInk(Color c)
    {
        var rgb = ToRgb(c);
        static void Put(SolidColorBrush b, Rgb v)
        {
            var col = Color.FromRgb(v.R, v.G, v.B);
            if (!b.IsFrozen && b.Color != col) b.Color = col;
        }
        var dark = AccentContrast.Ink(rgb, darkBackground: true);
        var light = AccentContrast.Ink(rgb, darkBackground: false);
        Put(AccentInkOnDark, dark);
        Put(AccentInkOnLight, light);
        Put(AccentInk, IsDark ? dark : light);
        var textDark = AccentContrast.ReadableText(rgb, darkBackground: true);
        var textLight = AccentContrast.ReadableText(rgb, darkBackground: false);
        Put(AccentTextOnDark, textDark);
        Put(AccentTextOnLight, textLight);
        Put(AccentText, IsDark ? textDark : textLight);
    }

    /// <summary>The soft accent for <paramref name="c"/>: a tint of it, or a light wash for a dark accent on a dark background.</summary>
    static Color SoftColor(Color c)
    {
        // Decided from the chosen accent (not each animation frame), so the wash never flickers between the two.
        var (rgb, a) = AccentNeedsOutline ? AccentContrast.Soft(ToRgb(Accent), IsDark) : (ToRgb(c), AccentContrast.SoftAlpha);
        return Color.FromArgb(a, rgb.R, rgb.G, rgb.B);
    }

    static void SetSoft(Color c)
    {
        if (AccentSoft.IsFrozen) { Arctolite.Services.Log.Note("Theme: the soft accent brush is frozen; it keeps its colour"); return; }
        AccentSoft.Color = SoftColor(c);
    }

    static void Set(SolidColorBrush b, Color c, byte alpha = 0xFF)
    {
        // A shared brush that something froze can't change colour: keep it (and say so) rather than fail to start.
        if (b.IsFrozen) { Arctolite.Services.Log.Note($"Theme: a shared brush ({b.Color}) is frozen; it keeps its colour"); return; }
        b.Color = Color.FromArgb(alpha == 0xFF ? c.A : alpha, c.R, c.G, c.B);
    }

    public static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static Color Parse(string? hex, Color fallback)
    {
        try { return hex is null ? fallback : (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}

/// <summary>Segoe Fluent Icons / MDL2 code points.</summary>
public static class Glyph
{
    public const string Search = "", Settings = "", Power = "", Close = "", Add = "", Undo = "", Redo = "",
        Delete = "", Edit = "", Folder = "", FolderOpen = "", Lock = "", Sleep = "", Restart = "", SignOut = "",
        Hibernate = "", Wifi = "", Ethernet = "", Bluetooth = "", Volume = "", Mute = "", Brightness = "",
        Keyboard = "", Mic = "", Star = "", StarFill = "", Admin = "", Rename = "", Picture = "",
        Info = "", Copy = "", Sort = "", Check = "", Back = "", Forward = "", ChevronRight = "", ChevronLeft = "",
        Home = "", Globe = "", Document = "", Code = "", Game = "", Network = "", Personalize = "",
        Monitor = "", Speed = "", Accessibility = "", Download = "", Upload = "", Repair = "", Apps = "",
        Page = "", Hide = "", View = "", Open = "", Touch = "", Play = "", Animation = "", Remote = "",
        Minus = "", Library = "", History = "", Battery = "", Charging = "", More = "", Layout = "", Pin = "",
        Shield = "", Refresh = "", Grid = "",
        TaskView = "\uE7C4", Center = "\uE91C", NewWindow = "\uE78B", Smart = "\uE945", Dock = "\uE8A9";

    public static string BatteryLevel(int percent, bool charging)
    {
        int step = Math.Clamp((int)Math.Round(percent / 10.0), 0, 10);
        return ((char)((charging ? 0xEBAB : 0xEBA0) + step)).ToString();
    }
}
