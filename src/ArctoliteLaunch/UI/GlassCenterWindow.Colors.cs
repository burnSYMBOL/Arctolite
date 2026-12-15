using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Persistence;
using Arctolite.Core.Tints;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Arctolite Center's colours (center-colors.json). Read by Center on every build; changed from Settings.</summary>
internal static class CenterColorsStore
{
    static readonly JsonStore<CenterColors> Store = new(Path.Combine(Storage.DataDir, "center-colors.json"));
    static CenterColors? _current;
    static readonly object Gate = new();

    /// <summary>Raised (on the caller's thread) after <see cref="Update"/>.</summary>
    public static event Action? Changed;

    /// <summary>A copy of the colours (a small file, read once).</summary>
    public static CenterColors Current
    {
        get
        {
            lock (Gate)
            {
                if (_current is null)
                {
                    try { _current = File.Exists(Store.Path) ? CenterColorsRules.Sanitize(Store.Load().Value) : new CenterColors(); }
                    catch (Exception ex) { Log.Warn("Center colours: " + ex.Message); _current = new CenterColors(); }
                }
                return _current.Clone();
            }
        }
    }

    static int _saves;

    /// <summary>Replaces the colours (sanitized) and saves them in the background (a slider being dragged saves once, when it rests).</summary>
    public static void Update(CenterColors colors)
    {
        int mine;
        lock (Gate) { _current = CenterColorsRules.Sanitize(colors.Clone()); mine = ++_saves; }
        Task.Run(async () =>
        {
            await Task.Delay(400);
            try
            {
                lock (Gate)
                {
                    if (mine != _saves || _current is null) return;
                    Store.Save(_current.Clone());
                }
            }
            catch (Exception ex) { Log.Warn("Center colours save: " + ex.Message); }
        });
        Changed?.Invoke();
    }
}

/// <summary>
/// The brushes one build of Arctolite Center (or the Settings preview) paints with, from <see cref="CenterColors"/>.
/// Every brush is its own — never a shared Theme brush recoloured, frozen or styled. With the look followed (the
/// default) nothing is repainted at all, so Center looks exactly as before.
/// <para>
/// Painting is a pass over the built tree (<see cref="PaintTree"/>): text in the look's Text/SubText colour, glass
/// buttons, the media card and sliders are switched to the custom colours. That way every tile and sheet follows
/// without each builder knowing about colours.
/// </para>
/// </summary>
internal sealed class CenterPaint
{
    public CenterColors Colors { get; }
    readonly bool _preview;
    public bool CustomPanel => Colors.Panel == CenterPanelFill.Custom;
    public bool CustomTiles => Colors.Tiles == CenterColorSource.Custom;
    public bool Active => !Colors.FollowsLook;

    public Brush Panel { get; }
    readonly Brush? _panelText, _panelSub;
    readonly SolidColorBrush _tileOff, _tileOn, _iconOff, _textOff, _subOff, _iconOn, _textOn, _track;
    public double PanelRadius => Colors.CornerRadius;
    /// <summary>The custom resting tile colour (null: the look's).</summary>
    public Brush? TileOffBrush => CustomTiles ? _tileOff : null;
    public double TileRadius => CenterColorsRules.TileRadius(Colors.CornerRadius);

    static SolidColorBrush B(Argb c) => new(Color.FromArgb(c.A, c.R, c.G, c.B));
    static SolidColorBrush B(string hex, Argb fallback) => B(CenterColorsRules.Parse(hex, fallback));

    public CenterPaint(CenterColors colors, bool preview = false)
    {
        Colors = CenterColorsRules.Sanitize(colors.Clone());
        _preview = preview;
        var white = new Argb(255, 255, 255, 255);
        if (CustomPanel)
        {
            var fill = CenterColorsRules.PanelFill(Colors);
            Panel = B(fill);
            _panelText = B(CenterColorsRules.PanelText(fill));
            _panelSub = B(CenterColorsRules.PanelText(fill, sub: true));
        }
        else Panel = Theme.Surface; // assigned as a plain value only
        _tileOff = B(Colors.TileOff, white);
        _tileOn = B(Colors.TileOn, white);
        _iconOff = B(Colors.IconOff, white);
        _textOff = B(Colors.TextOff, white);
        var t = CenterColorsRules.Parse(Colors.TextOff, white);
        _subOff = B(t with { A = (byte)(t.A * 0.72) });
        _iconOn = B(Colors.IconOn, white);
        _textOn = B(Colors.TextOn, white);
        _track = B(Colors.TrackColor, white);
    }

    public static CenterPaint Load() => new(CenterColorsStore.Current);

    // ───────── the tree pass ─────────

    /// <summary>Repaints everything under <paramref name="root"/> that still uses the look's colours.</summary>
    public void PaintTree(object? root) { if (Active) Walk(root, inTile: false); }

    void Walk(object? o, bool inTile)
    {
        switch (o)
        {
            case null: return;
            case GlassSlider s: PaintSlider(s); return;
            case GlassButton b:
                if (CustomTiles && !b.IsAccent && (ReferenceEquals(b.Background, Theme.GlassFill) || ReferenceEquals(b.Background, Theme.Hover))) b.SetRest(_tileOff);
                Round(b);
                Walk(b.Child, inTile: true);
                return;
            case Border br:
                // The media card's resting fill.
                if (CustomTiles && ReferenceEquals(br.Background, Theme.Hover)) br.Background = _tileOff;
                Round(br);
                Walk(br.Child, inTile);
                return;
            case FitText f: PaintText(f.Block, inTile); return;
            case TextBlock tb: PaintText(tb, inTile); return;
            case Panel p:
                foreach (var c in p.Children) Walk(c, inTile);
                return;
            case Decorator d: Walk(d.Child, inTile); return;
            case ContentControl cc: Walk(cc.Content, inTile); return;
        }
    }

    void Round(Border b)
    {
        if (Math.Abs(Colors.CornerRadius - CenterColorsRules.DefaultRadius) < 0.01) return;
        if (Math.Abs(b.CornerRadius.TopLeft - 16) < 0.01 && Math.Abs(b.CornerRadius.BottomRight - 16) < 0.01) b.CornerRadius = new CornerRadius(TileRadius);
    }

    void PaintText(TextBlock t, bool inTile)
    {
        bool icon = ReferenceEquals(t.FontFamily, Theme.IconFont);
        if (ReferenceEquals(t.Foreground, Theme.Text))
        {
            if (inTile) { if (CustomTiles) t.Foreground = icon ? _iconOff : _textOff; }
            else if (_panelText is not null) t.Foreground = _panelText;
        }
        else if (ReferenceEquals(t.Foreground, Theme.SubText))
        {
            if (inTile) { if (CustomTiles) t.Foreground = _subOff; }
            else if (_panelSub is not null) t.Foreground = _panelSub;
        }
    }

    /// <summary>An on/off tile's colours (true: on). False when the look's own accent should be used.</summary>
    public bool PaintTile(GlassButton b, bool on, TextBlock? icon, FitText? label, FitText? state)
    {
        if (!CustomTiles) return false;
        if (on) b.SetAccent(true, _tileOn); // its own colour: no accent glow, no hover tint
        else { b.SetAccent(false); b.SetRest(_tileOff); }
        if (icon is not null) icon.Foreground = on ? _iconOn : _iconOff;
        if (label is not null) label.Foreground = on ? _textOn : _textOff;
        if (state is not null) state.Foreground = on ? _textOn : _subOff;
        return true;
    }

    /// <summary>A slider's track and fill.</summary>
    public void PaintSlider(GlassSlider s)
    {
        // GlassSlider's first child is its track (a Border).
        if (Colors.Track == CenterColorSource.Custom && s.Children.Count > 0 && s.Children[0] is Border track) track.Background = _track;
        switch (Colors.Slider)
        {
            case CenterSliderFill.Custom:
                s.SetFill(B(Colors.SliderColor, new Argb(255, 10, 132, 255)));
                break;
            case CenterSliderFill.Gradient:
            {
                var a = CenterColorsRules.Parse(Colors.SliderColor, default);
                var z = CenterColorsRules.Parse(Colors.SliderColor2, default);
                s.SetFill(new LinearGradientBrush(Color.FromArgb(a.A, a.R, a.G, a.B), Color.FromArgb(z.A, z.R, z.G, z.B), 0));
                break;
            }
            case CenterSliderFill.Animated:
            {
                var anim = Colors.SliderAnimation;
                var pal = CenterColorsRules.SliderColors(Colors, AccentFx.Base);
                s.SetFill(AccentFx.Linear(s, FxMode.Fixed, () => (anim, pal), preview: _preview));
                break;
            }
        }
    }

    // ───────── the window ─────────

    /// <summary>Frosted and see-through: Windows 11's acrylic behind the panel; otherwise no system backdrop.</summary>
    public void ApplyBackdrop(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        // 3 = DWMSBT_TRANSIENTWINDOW (acrylic), 1 = none, 0 = auto (what Center used before 3.12). Older Windows ignores it.
        int type = CenterColorsRules.WantsBlur(Colors) ? 3 : CustomPanel ? 1 : 0;
        try { Native.DwmSetWindowAttribute(h, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int)); } catch { }
    }

    // ───────── the Settings preview ─────────

    /// <summary>A small Arctolite Center (time, four tiles — two on — and the brightness and volume sliders) in these colours.</summary>
    public FrameworkElement Preview()
    {
        var card = new Border
        {
            Background = Panel, CornerRadius = new CornerRadius(PanelRadius), Padding = new Thickness(14, 12, 14, 12), MaxWidth = 420,
            BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left,
        };
        var body = new StackPanel();
        var time = Ui.Text(DateTime.Now.ToString("t", System.Globalization.CultureInfo.CurrentCulture) + "  ·  Preview", 18, Theme.Text, FontWeights.SemiBold);
        body.Children.Add(time);
        var sub = Ui.Text("Battery 82%", 11, Theme.SubText);
        sub.Margin = new Thickness(0, 0, 0, 8);
        body.Children.Add(sub);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        var tiles = new List<(GlassButton b, bool on, TextBlock icon, FitText label, FitText state)>();
        foreach (var (glyph, name, on) in new[] { (Glyph.Wifi, "Wi-Fi", true), (Glyph.Bluetooth, "Bluetooth", true), ("", "Airplane", false), (Glyph.Mute, "Mute", false) })
        {
            var b = new GlassButton(null, null) { Height = 56, MinHeight = 0, Margin = new Thickness(4), Padding = new Thickness(12, 4, 10, 4), CornerRadius = new CornerRadius(16), IsHitTestVisible = false };
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var icon = Ui.Icon(glyph, 18);
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var l = new FitText(name, Theme.Fs(13), Theme.Fs(9)) { FontFamily = Theme.UiFont, Foreground = Theme.Text, FontWeight = FontWeights.SemiBold };
            var st = new FitText(on ? "On" : "Off", Theme.Fs(11), Theme.Fs(9)) { FontFamily = Theme.UiFont, Foreground = Theme.SubText };
            text.Children.Add(l);
            text.Children.Add(st);
            row.Children.Add(text);
            b.Child = row;
            grid.Children.Add(b);
            tiles.Add((b, on, icon, l, st));
        }
        body.Children.Add(grid);
        foreach (var (glyph, value) in new[] { (Glyph.Brightness, 70.0), (Glyph.Volume, 45.0) })
        {
            var row = new DockPanel { Margin = new Thickness(4, 6, 4, 0) };
            var ib = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(0, 0, 8, 0), IsHitTestVisible = false };
            DockPanel.SetDock(ib, Dock.Left);
            row.Children.Add(ib);
            row.Children.Add(new GlassSlider(0, 100, value, 1) { Height = 44 });
            body.Children.Add(row);
        }
        card.Child = body;
        PaintTree(body);
        foreach (var (b, on, icon, l, st) in tiles)
            if (!PaintTile(b, on, icon, l, st) && on)
            {
                b.SetAccent(true);
                icon.Foreground = Theme.OnAccent;
                l.Foreground = Theme.OnAccent;
                st.Foreground = Theme.OnAccent;
            }
        return card;
    }
}

public sealed partial class GlassCenterWindow
{
    /// <summary>This build's colours (Settings › Control Center › Colours).</summary>
    CenterPaint _paint = CenterPaint.Load();

    /// <summary>Reads the colours again and paints the panel itself (background, corners, backdrop).</summary>
    void LoadColors()
    {
        _paint = CenterPaint.Load();
        _card.Background = _paint.Panel;
        _card.CornerRadius = new CornerRadius(_paint.PanelRadius);
        _paint.ApplyBackdrop(this);
    }
}
