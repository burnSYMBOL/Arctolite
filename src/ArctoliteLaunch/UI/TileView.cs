using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Arctolite.Core.Settings;

namespace Arctolite.UI;

/// <summary>Grid geometry for a page: how many slots, where each slot sits, and which slot a point falls on.</summary>
public sealed class GridMetrics
{
    public int Rows, Cols;
    public double Icon, TileW, TileH, PitchX, PitchY, OriginX, OriginY, LabelH;
    public double Width, Height;
    /// <summary>Lines a name can use on this grid, and how big its text is (shrunk a little when rows are tight).</summary>
    public int LabelLines = 1;
    public double LabelFontScale = 1;
    public int Capacity => Rows * Cols;

    /// <param name="marginLeft">Side margin on the left (negative: the grid's own <see cref="LayoutSettings.MarginHorizontal"/>).
    /// Next to a widget column it's the widgets' icon gap instead (<see cref="Arctolite.Core.Layout.HomeGridEdges"/>), and
    /// the grid always uses the whole width it's given, so it reflows whenever the widget space changes.</param>
    public static GridMetrics Compute(double w, double h, LayoutSettings l, bool portrait, double fontScale, double minTarget, double iconOverride = 0, double marginLeft = -1, double marginRight = -1)
    {
        // The maths lives in Core (tested there): automatic columns, fit-by-shrinking, centring between the margins.
        var g = Arctolite.Core.Layout.HomeGridGeometry.Compute(w, h, l, portrait, fontScale, minTarget, iconOverride, marginLeft, marginRight);
        return new GridMetrics
        {
            Width = w, Height = h, Cols = g.Cols, Rows = g.Rows, Icon = g.Icon, TileW = g.TileW, TileH = g.TileH,
            PitchX = g.TileW + g.HSpacing, PitchY = g.TileH + g.VSpacing, OriginX = g.OriginX, OriginY = g.OriginY,
            LabelH = g.LabelH, LabelLines = g.LabelLines, LabelFontScale = g.LabelFontScale,
        };
    }

    public Point SlotOrigin(int slot) => new(OriginX + (slot % Cols) * PitchX, OriginY + (slot / Cols) * PitchY);

    public Rect SlotRect(int slot) => new(SlotOrigin(slot), new Size(TileW, TileH));

    public Point IconCenter(int slot)
    {
        var o = SlotOrigin(slot);
        return new Point(o.X + TileW / 2, o.Y + 4 + Icon / 2);
    }

    /// <summary>Nearest slot to a point (clamped to the grid), and whether the point is over that slot's icon centre.</summary>
    public (int slot, bool overCenter) SlotAt(Point p)
    {
        var g = Drop;
        int slot = g.SlotAt(p.X, p.Y);
        return (slot, g.OverIcon(slot, p.X, p.Y));
    }

    /// <summary>The grid for the drag-and-drop decisions in Core (<see cref="Arctolite.Core.Layout.HomeDrop"/>).</summary>
    public Arctolite.Core.Layout.DropGrid Drop => new(OriginX, OriginY, PitchX, PitchY, TileW, TileH, Icon, Cols, Rows);

    public bool Contains(int slot, Point p) => SlotRect(slot).Contains(p);
}

/// <summary>One icon on the grid: app or folder, with label, edit badge, press/hover/wiggle animations and UI Automation.</summary>
public sealed class TileView : Grid
{
    public readonly ScaleTransform ScaleT = new(1, 1);
    public readonly RotateTransform RotateT = new(0);
    public readonly TranslateTransform MoveT = new();
    readonly Grid _iconHost = new();
    readonly GlassPanel _plate = new() { SampleBackdrop = false };
    readonly Image _image = new() { Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
    readonly System.Windows.Shapes.Rectangle _tint = new();
    readonly UniformGrid _mini = new() { Rows = 3, Columns = 3 };
    readonly TextBlock _label;
    readonly Border _badge;
    /// <summary>A red count in the icon's top-right corner (e.g. Arctolite Apps' waiting updates).</summary>
    readonly Border _count;
    /// <summary>The selection highlight (3.15: the island's glow by default; see <see cref="SelectionRing"/>), made on first focus.</summary>
    SelectionRing? _focusRing;
    Brush? _focusFallback;
    double _focusRadius;
    readonly Border _dropGlow;
    bool _hovered, _editing;
    double _icon;

    public string TileId { get; set; } = "";
    public string? AppId { get; set; }
    public bool IsFolder { get; private set; }
    public bool IsSmartFolder { get; private set; }
    public int Page { get; set; }
    public int Slot { get; set; }
    public Point Position { get; private set; }

    /// <summary>Invoked by keyboard (Enter/Space) or UI Automation.</summary>
    public event Action<TileView>? Activated;
    public event Action<TileView>? ContextRequested;
    public event Action<TileView>? BadgeTapped;

    public TileView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        RenderTransformOrigin = new Point(0.5, 0.42);
        RenderTransform = new TransformGroup { Children = { ScaleT, RotateT, MoveT } };
        Background = Brushes.Transparent;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;

        _plate.Child = null;
        _iconHost.Children.Add(_plate);
        _iconHost.Children.Add(_mini);
        _iconHost.Children.Add(_image);
        _iconHost.Children.Add(_tint);
        _iconHost.VerticalAlignment = VerticalAlignment.Top;
        _iconHost.HorizontalAlignment = HorizontalAlignment.Center;
        _iconHost.Margin = new Thickness(0, 4, 0, 0);
        _iconHost.RenderTransform = _liftT;

        _dropGlow = new Border { BorderBrush = Theme.AccentBrush, BorderThickness = new Thickness(3), Background = Theme.AccentSoft, Visibility = Visibility.Collapsed, IsHitTestVisible = false, Margin = new Thickness(-8) };
        _iconHost.Children.Insert(0, _dropGlow);

        _label = new TextBlock
        {
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = Theme.Label, Margin = new Thickness(0, 0, 0, 2), IsHitTestVisible = false,
        };
        _label.Effect = null;

        _badge = new GlassPanel
        {
            SampleBackdrop = false,
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Theme.GlassStrong, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
            Child = Ui.Icon(Glyph.Minus, 13), Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(_badge, "Remove");
        _badge.MouseLeftButtonUp += (_, e) => { e.Handled = true; BadgeTapped?.Invoke(this); };
        _badge.TouchUp += (_, e) => { e.Handled = true; BadgeTapped?.Invoke(this); };
        _badge.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _badge.TouchDown += (_, e) => e.Handled = true;

        _count = new Border
        {
            MinWidth = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 0, 6, 0), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,
            Child = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12, FontFamily = Theme.UiFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };

        Children.Add(_iconHost);
        Children.Add(_label);
        Children.Add(_badge);
        Children.Add(_count);
    }

    /// <summary>The number shown on an app's icon (0 = none); set once by the launcher.</summary>
    public static Func<string, int>? CountLookup { get; set; }

    void UpdateCount(GridMetrics m)
    {
        int n = !IsFolder && AppId is not null ? CountLookup?.Invoke(AppId) ?? 0 : 0;
        _count.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (n <= 0) return;
        ((TextBlock)_count.Child).Text = n > 99 ? "99+" : n.ToString();
        _count.Margin = new Thickness(0, -4, (m.TileW - m.Icon) / 2 - 8, 0);
        AutomationProperties.SetHelpText(this, n == 1 ? "1 update" : $"{n} updates");
    }

    /// <summary>
    /// Says whether an app's custom icon is shown exactly as drawn ("Keep as is (no shape)"): no plate, frost or
    /// rounded clip around it, whatever the icon style. Set once by the launcher.
    /// </summary>
    public static Func<string, bool>? AsIsLookup { get; set; }
    GridMetrics? _lastM;
    LayoutSettings? _lastL;
    bool _lastShowLabel = true, _configuredAsIs, _configuredOwn;

    /// <summary>Applies size and style settings.</summary>
    public void Configure(GridMetrics m, LayoutSettings l, bool showLabel = true)
    {
        _lastM = m; _lastL = l; _lastShowLabel = showLabel;
        _configuredOwn = !IsFolder && AppIcons.ShowsOwn(AppId);
        // Arctolite's own icons are transparent objects (5.0): shown as is, like a custom icon kept as drawn.
        bool asIs = !IsFolder && AppId is not null && (AsIsLookup?.Invoke(AppId) == true || _configuredOwn);
        _configuredAsIs = AppId is not null && !IsFolder && AsIsLookup?.Invoke(AppId) == true;
        _hoverStyle = l.TileHoverEffect;
        _glowMotion = l.HoverGlow;
        _glowAnim = l.HoverGlowAnimation;
        if (_hoverGlow is not null && (_hoverStyle != TileHover.Glow || _glowKey != (_glowMotion, _glowAnim)))
        {
            Anim.Set(_hoverGlow, OpacityProperty, 0);
            _hoverGlow.Visibility = Visibility.Collapsed;
        }
        _icon = m.Icon;
        if (_hoverGlow is not null) _hoverGlow.Margin = new Thickness(-_icon * 0.3);
        Width = m.TileW;
        Height = m.TileH;
        _iconHost.Width = _iconHost.Height = m.Icon;
        double r = l.IconStyle == IconStyle.Native && !IsFolder ? 0 : Math.Min(m.Icon / 2, l.IconCornerRadius * m.Icon / 96);
        var plateR = Math.Min(m.Icon / 2, l.IconCornerRadius * m.Icon / 96);
        _focusRadius = plateR;
        if (_focusRing is not null) _focusRing.Radius = plateR;
        _dropGlow.CornerRadius = new CornerRadius(plateR + 8);
        _badge.Margin = new Thickness((m.TileW - m.Icon) / 2 - 10, -6, 0, 0);
        UpdateCount(m);

        if (IsFolder)
        {
            _plate.Visibility = Visibility.Visible;
            _plate.Background = Theme.FolderFill;
            _plate.BorderBrush = Theme.GlassStroke;
            _plate.BorderThickness = new Thickness(1);
            _plate.CornerRadius = new CornerRadius(plateR);
            _plate.Clip = l.IconStyle == IconStyle.Squircle ? Squircle(m.Icon) : null;
            _plate.SampleBackdrop = false;
            _plate.SampleWhenSettled = false;
            _plate.BackdropOnly = false;
            _plate.SurfaceOpacity = null; // folders keep their plate (an app tile can become a folder in place)
            _mini.Margin = new Thickness(m.Icon * 0.12);
            _image.Visibility = Visibility.Collapsed;
            _tint.Visibility = Visibility.Collapsed;
            _mini.Visibility = Visibility.Visible;
        }
        else
        {
            _mini.Visibility = Visibility.Collapsed;
            bool plate = l.IconStyle == IconStyle.Plate && !asIs;
            // Squircle glass: frosted wallpaper behind the see-through coloured icon, cut to the same squircle.
            bool frosted = !asIs && !AppIcons.ShowsOwn(AppId) && !Theme.Flat && l.IconStyle == IconStyle.Squircle && l.IconGlass > 0.05; // Glass at 0: no glass at all; Arctolite's own flat tiles: none
            _plate.Visibility = plate || frosted ? Visibility.Visible : Visibility.Collapsed;
            _plate.SampleBackdrop = frosted;
            _plate.SampleWhenSettled = false; // frost is redrawn as the icon slides (no catch-up flash once it stops)
            _plate.SurfaceOpacity = plate ? l.PlateGlass : null;
            _plate.BackdropOnly = frosted;
            _plate.Background = frosted ? null : Theme.GlassFill;
            _plate.BorderBrush = frosted ? null : Theme.GlassStroke;
            _plate.BorderThickness = new Thickness(frosted ? 0 : 1);
            _plate.CornerRadius = new CornerRadius(frosted ? 0 : plateR); // square frost, cut by the squircle clip
            _plate.Clip = frosted ? Squircle(m.Icon) : null;
            // Native, plate and rounded: the icon at the size chosen in Settings › Icons › Symbol size.
            double inner = asIs ? m.Icon : (plate ? m.Icon * 0.70 : m.Icon) * (l.IconStyle == IconStyle.Squircle ? 1 : l.NativeSymbolScale);
            _plate.InvalidateVisual();
            _image.Width = _image.Height = inner;
            _tint.Width = _tint.Height = inner;
            _image.Clip = l.IconStyle == IconStyle.RoundedClip && !asIs ? new RectangleGeometry(new Rect(0, 0, inner, inner), r * inner / m.Icon, r * inner / m.Icon) : null;
            _tint.Clip = _image.Clip;
            ApplyColorMode(l.IconColor);
        }
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        _label.Visibility = showLabel && l.ShowLabels ? Visibility.Visible : Visibility.Collapsed;
        _label.FontFamily = Theme.LabelFont;
        _label.FontSize = Theme.LabelSize * m.LabelFontScale;
        _label.Foreground = l.LabelGradient && !Theme.HighContrast ? Theme.LabelGradient : Theme.Label;
        _label.TextWrapping = l.WrapLabels && m.LabelLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        // Names may use the gap between icons too, so fewer of them need a second or third line.
        double spare = Math.Max(0, (m.PitchX - m.TileW) / 2 - 2);
        _label.Margin = new Thickness(-spare, 0, -spare, 2);
        _label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _label.LineHeight = Theme.LabelSize * m.LabelFontScale * 1.22;
        _label.VerticalAlignment = VerticalAlignment.Bottom;
        _label.Height = m.LabelH;
        RenderTransformOrigin = new Point(0.5, (4 + m.Icon / 2) / Math.Max(1, m.TileH));
    }

    static readonly Dictionary<int, Geometry> Squircles = new();

    /// <summary>The icon squircle at a size (shared, frozen).</summary>
    static Geometry Squircle(double size)
    {
        int key = (int)Math.Round(size);
        if (!Squircles.TryGetValue(key, out var g)) Squircles[key] = g = Services.IconStyler.BuildSquircle(key);
        return g;
    }

    IconColorMode _colorMode;
    ImageSource? _source;

    void ApplyColorMode(IconColorMode mode)
    {
        _colorMode = mode;
        if (_source is null) return;
        switch (mode)
        {
            case IconColorMode.Original:
                _image.Source = _source;
                _image.OpacityMask = null;
                _image.Visibility = Visibility.Visible;
                _tint.Visibility = Visibility.Collapsed;
                break;
            case IconColorMode.Grayscale:
                if (_source is BitmapSource bs)
                {
                    var gray = new FormatConvertedBitmap(bs, PixelFormats.Gray8, null, 0);
                    gray.Freeze();
                    _image.Source = gray;
                    _image.OpacityMask = new ImageBrush(_source);
                }
                _image.Visibility = Visibility.Visible;
                _tint.Visibility = Visibility.Collapsed;
                break;
            case IconColorMode.Tinted:
                _image.Visibility = Visibility.Collapsed;
                _tint.Visibility = Visibility.Visible;
                _tint.Fill = Theme.Label;
                _tint.OpacityMask = new ImageBrush(_source) { Stretch = Stretch.Uniform };
                break;
        }
    }

    Border? _origin;

    /// <summary>
    /// A small "Arctolite" tag on the icon's lower edge (null: none). Search uses it when an Arctolite app and another
    /// app share a name ("Photos" and Windows' Photos); Home tiles never show it.
    /// </summary>
    public void SetOriginTag(string? text)
    {
        if (text is null) { if (_origin is not null) _origin.Visibility = Visibility.Collapsed; return; }
        if (_origin is null)
        {
            _origin = new Border
            {
                CornerRadius = new CornerRadius(6), Background = Theme.GlassStrong, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
                Padding = new Thickness(5, 0, 5, 1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, -6), IsHitTestVisible = false,
                Child = new TextBlock { FontSize = 9.5, FontFamily = Theme.UiFont, Foreground = Theme.SubText, FontWeight = FontWeights.SemiBold },
            };
            _iconHost.Children.Add(_origin);
        }
        ((TextBlock)_origin.Child).Text = text;
        _origin.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(this, text + " app");
    }

    public void SetApp(string tileId, string appId, string name, ImageSource icon)
    {
        TileId = tileId;
        AppId = appId;
        IsFolder = false;
        _label.Text = name;
        _source = icon;
        ApplyColorMode(_colorMode);
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetHelpText(this, "App");
        RestyleIfAsIsChanged();
    }

    public void SetIcon(ImageSource icon)
    {
        _source = icon;
        ApplyColorMode(_colorMode);
        RestyleIfAsIsChanged();
    }

    /// <summary>A new app in this tile, or its icon set to (or from) "Keep as is": redo the plate and clip.</summary>
    void RestyleIfAsIsChanged()
    {
        if (_lastM is null || _lastL is null || IsFolder) return;
        bool asIs = AppId is not null && AsIsLookup?.Invoke(AppId) == true;
        if (asIs != _configuredAsIs || AppIcons.ShowsOwn(AppId) != _configuredOwn) Configure(_lastM, _lastL, _lastShowLabel);
    }

    public ImageSource? IconSource => _source;

    TextBlock? _smartMark;

    public void SetFolder(string tileId, string name, IReadOnlyList<ImageSource> previews, int count, bool smart = false)
    {
        TileId = tileId;
        AppId = null;
        IsFolder = true;
        if (smart && _smartMark is null)
        {
            _smartMark = Ui.Icon(Glyph.Smart, 11, Theme.Text);
            _smartMark.HorizontalAlignment = HorizontalAlignment.Right;
            _smartMark.VerticalAlignment = VerticalAlignment.Bottom;
            _smartMark.Margin = new Thickness(0, 0, 5, 4);
            _smartMark.Opacity = 0.85;
            _smartMark.IsHitTestVisible = false;
            _iconHost.Children.Add(_smartMark);
        }
        if (_smartMark is not null) _smartMark.Visibility = smart ? Visibility.Visible : Visibility.Collapsed;
        IsSmartFolder = smart;
        _label.Text = name;
        _mini.Children.Clear();
        foreach (var p in previews.Take(9))
            _mini.Children.Add(new Image { Source = p, Stretch = Stretch.Uniform, Margin = new Thickness(Math.Max(1, _icon * 0.025)) });
        AutomationProperties.SetName(this, $"{name} {(smart ? "smart folder" : "folder")}, {count} apps");
        AutomationProperties.SetHelpText(this, "Folder");
    }

    public string Label => _label.Text;

    /// <summary>Moves the tile to a position (within its parent canvas), with spring motion when animated.</summary>
    public void MoveTo(Point p, bool animate, double delayMs = 0)
    {
        Position = p;
        if (!animate || !Anim.Active)
        {
            Anim.Set(MoveT, TranslateTransform.XProperty, p.X);
            Anim.Set(MoveT, TranslateTransform.YProperty, p.Y);
            return;
        }
        Anim.To(MoveT, TranslateTransform.XProperty, p.X, 380, Anim.Spring, null, null, delayMs);
        Anim.To(MoveT, TranslateTransform.YProperty, p.Y, 380, Anim.Spring, null, null, delayMs);
    }

    public void Press(bool down)
    {
        double rest = !_hovered ? 1 : _hoverStyle == TileHover.Grow ? 1.08 : _hoverStyle == TileHover.Lift ? 1.03 : 1;
        Anim.Scale(ScaleT, down ? 0.9 : rest, down ? 110 : 320, down ? Anim.EaseOut : Anim.Spring);
    }

    public void Pop() => Anim.Scale(ScaleT, 1.08, 260, Anim.Spring);

    TileHover _hoverStyle = TileHover.Grow;
    readonly TranslateTransform _liftT = new();

    GlowMotion _glowMotion = GlowMotion.Solid;
    AccentAnimation _glowAnim = AccentAnimation.Off;
    (GlowMotion, AccentAnimation)? _glowKey;
    Border? _hoverGlow;
    RadialGradientBrush? _hoverGlowBrush;

    /// <summary>
    /// The Glow hover: a soft round glow in the accent colour behind the icon (its own radial brush, coloured by
    /// <see cref="AccentFx"/>: the live accent when Solid, or moving when Animated). Made on first hover.
    /// </summary>
    void EnsureGlow()
    {
        if (_hoverGlow is not null && _glowKey == (_glowMotion, _glowAnim)) return;
        if (_hoverGlow is not null) _iconHost.Children.Remove(_hoverGlow);
        _glowKey = (_glowMotion, _glowAnim);
        var glow = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed, Opacity = 0, Margin = new Thickness(-_icon * 0.3) };
        var stops = new[] { (0.0, (byte)0xB0), (0.45, (byte)0x78), (0.75, (byte)0x28), (1.0, (byte)0x00) };
        var anim = _glowAnim;
        _hoverGlowBrush = _glowMotion == GlowMotion.Solid
            ? AccentFx.Radial(glow, FxMode.Solid, stops)
            : AccentFx.Radial(glow, FxMode.Fixed, stops, () => AccentFx.GlowSpec(anim));
        glow.Background = _hoverGlowBrush;
        _hoverGlow = glow;
        _iconHost.Children.Insert(0, glow);
    }

    /// <summary>Hover looks off (edit mode starting under the pointer) or back on.</summary>
    void ClearHoverLook()
    {
        if (_hoverGlow is not null) { Anim.Set(_hoverGlow, OpacityProperty, 0); _hoverGlow.Visibility = Visibility.Collapsed; }
        _dropGlow.Visibility = Visibility.Collapsed;
        _dropGlow.BorderThickness = new Thickness(3);
        Anim.Set(_liftT, TranslateTransform.YProperty, 0);
    }

    public void SetHover(bool on)
    {
        _hovered = on;
        if (_editing) return;
        switch (_hoverStyle)
        {
            case TileHover.Grow: Anim.Scale(ScaleT, on ? 1.08 : 1, 220, Anim.EaseOut); break;
            case TileHover.Lift:
                Anim.Scale(ScaleT, on ? 1.03 : 1, 220, Anim.EaseOut);
                Anim.To(_liftT, TranslateTransform.YProperty, on ? -_icon * 0.08 : 0, 220, Anim.EaseOut); // the icon rises; the tile (and its hover area) stays put
                break;
            case TileHover.Glow:
                // A soft accent glow behind the icon, fading in and out.
                EnsureGlow();
                var glow = _hoverGlow!;
                if (on)
                {
                    glow.Visibility = Visibility.Visible;
                    if (_hoverGlowBrush is not null) AccentFx.Repaint(_hoverGlowBrush);
                    Anim.Fade(glow, 1, 180);
                }
                else Anim.Fade(glow, 0, 240, () => { if (!_hovered || _editing) glow.Visibility = Visibility.Collapsed; });
                break;
        }
    }

    public void SetDropTarget(bool on) => SetFolderForming(on ? 2 : 0);

    /// <summary>
    /// The "folder forming" look while an app is dragged over this one: 1 = forming (a soft ring, the icon grows a
    /// little), 2 = ready (full ring, bigger: dropping now makes or fills the folder), 0 = off.
    /// </summary>
    public void SetFolderForming(int level)
    {
        _dropGlow.BorderThickness = new Thickness(level >= 2 ? 3 : 2);
        _dropGlow.Visibility = level > 0 ? Visibility.Visible : Visibility.Collapsed;
        _dropGlow.Opacity = level >= 2 ? 1 : 0.55;
        Anim.Scale(ScaleT, level >= 2 ? 1.16 : level == 1 ? 1.07 : 1, 240, Anim.Spring);
    }

    public void SetEditing(bool on, bool wiggle, bool showBadge)
    {
        bool was = _editing;
        _editing = on;
        if (on && !was) ClearHoverLook();
        else if (!on && was && _hovered) Dispatcher.BeginInvoke(() => SetHover(_hovered));
        _badge.Visibility = on && showBadge ? Visibility.Visible : Visibility.Collapsed;
        if (on && wiggle && Anim.Active && !Anim.Reduced)
        {
            double amp = Anim.Amount(1.6);
            var a = new DoubleAnimation(-amp, amp, TimeSpan.FromMilliseconds(130 + Random.Shared.Next(40)))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = Anim.EaseInOut,
                BeginTime = TimeSpan.FromMilliseconds(Random.Shared.Next(120)),
            };
            RotateT.BeginAnimation(RotateTransform.AngleProperty, a);
        }
        else
        {
            RotateT.BeginAnimation(RotateTransform.AngleProperty, null);
            RotateT.Angle = 0;
        }
        if (!on) Anim.Scale(ScaleT, 1, 200);
    }

    /// <summary>A visual copy for dragging.</summary>
    public TileView CloneForDrag(GridMetrics m, LayoutSettings l)
    {
        var c = new TileView();
        if (IsFolder)
        {
            c.IsFolder = true;
            c.Configure(m, l);
            c.SetFolder(TileId, Label, _mini.Children.OfType<Image>().Select(i => i.Source).Where(s => s is not null).ToList()!, 0);
        }
        else
        {
            c.Configure(m, l);
            if (_source is not null) c.SetApp(TileId, AppId ?? "", Label, _source);
        }
        c.IsHitTestVisible = false;
        c.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 12, Direction = 270, Opacity = 0.45, RenderingBias = RenderingBias.Performance };
        return c;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (!Ui.FromTouch(e) && e.StylusDevice is null) SetHover(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hovered) SetHover(false);
    }

    /// <summary>
    /// The outline colour when the selection glow falls back to an outline (accent glow off): Theme.Focus (white) by
    /// default; apps inside a folder use the accent. Assigned as a plain property value (never via a Style), so
    /// Theme.Apply's in-place recolour keeps working. The highlight itself follows Settings › Appearance › Selected app
    /// highlight.
    /// </summary>
    public void SetFocusBrush(Brush brush)
    {
        _focusFallback = brush;
        if (_focusRing is not null) _focusRing.FallbackBrush = brush;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (_focusRing is null)
        {
            // Behind the icon (the glow and outline sit outside it anyway), so the label and badges stay on top.
            _focusRing = new SelectionRing { Radius = _focusRadius, FallbackBrush = _focusFallback };
            _iconHost.Children.Insert(0, _focusRing);
        }
        _focusRing.IsOn = true;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (_focusRing is not null) _focusRing.IsOn = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Activated?.Invoke(this); return; }
        if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) { e.Handled = true; ContextRequested?.Invoke(this); return; }
        base.OnKeyDown(e);
    }

    public void Invoke() => Activated?.Invoke(this);

    protected override AutomationPeer OnCreateAutomationPeer() => new TilePeer(this);

    sealed class TilePeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public TilePeer(TileView owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override string GetClassNameCore() => "ArctoliteTile";
        protected override bool IsControlElementCore() => true;
        protected override bool IsKeyboardFocusableCore() => true;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() => ((TileView)Owner).Invoke();
    }
}
