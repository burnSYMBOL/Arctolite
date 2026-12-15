using System.Windows;
using System.Windows.Media;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// 3.16.2: the open message's highlight in the list (Mail settings › Selected email highlight): the AI island's accent
/// glow by default (the shared <see cref="GlowHalo"/>, so it honours Settings › Appearance › Accent glow, its colours,
/// strength, Reduce motion and animations off), an accent or white outline, or nothing. One element for the whole list
/// that follows the selection (never one glow per row): it lies over the rows, takes no input and draws only round the
/// selected row's card (<see cref="Target"/>). No effects; the glow is drawn rings, like every accent glow.
/// </summary>
internal sealed class MailSelectionHighlight : FrameworkElement
{
    /// <summary>The selected row's card corner radius (the row rounds itself to it while selected).</summary>
    public const double Radius = 12;

    readonly GlowHalo _halo;
    FrameworkElement? _target;

    static MailSettings Cfg => MailStore.Shared.Settings;

    public MailSelectionHighlight()
    {
        IsHitTestVisible = false;
        Focusable = false;
        _halo = AccentGlow.Create(this, () => _target is { IsVisible: true } && Cfg.SelectedHighlight == SelectionHighlight.Glow);
        ApplySettings();
    }

    /// <summary>The selected row's card (null: nothing selected).</summary>
    public FrameworkElement? Target
    {
        get => _target;
        set
        {
            if (ReferenceEquals(_target, value)) return;
            if (_target is not null) _target.SizeChanged -= OnTargetMoved;
            _target = value;
            if (value is not null) value.SizeChanged += OnTargetMoved;
            InvalidateVisual();
            AccentFx.Refresh(); // a turning glow wakes the shared clock (and lets it sleep when it goes)
        }
    }

    void OnTargetMoved(object? sender, SizeChangedEventArgs e) => InvalidateVisual();

    /// <summary>The setting or the colour changed: new colours for the glow, redraw.</summary>
    public void ApplySettings()
    {
        AccentGlow.SetPalette(_halo, MailHighlightLogic.CustomColor(Cfg) is { } c ? MailHighlightLogic.GlowPalette(c) : null);
        InvalidateVisual();
        AccentFx.Refresh();
    }

    /// <summary>The selected row's soft fill: the shared accent tint, or the custom colour's own brush.</summary>
    public static Brush Fill() =>
        MailHighlightLogic.CustomColor(Cfg) is { } c ? new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B)) : Theme.AccentSoft;

    protected override void OnRender(DrawingContext dc)
    {
        if (_target is not { IsVisible: true } t || t.ActualWidth < 2 || t.ActualHeight < 2) return;
        Rect shape;
        try { shape = t.TransformToVisual(this).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight)); }
        catch (InvalidOperationException) { return; } // the row left the list (archived, list redrawn)
        var look = MailHighlightLogic.Resolve(Cfg.SelectedHighlight, _halo.Mode != GlowMode.None, Theme.HighContrast);
        switch (look)
        {
            case SelectionLook.Glow:
                _halo.Render(dc, shape, Radius);
                break;
            case SelectionLook.WhiteOutline:
            case SelectionLook.AccentOutline:
            {
                Brush brush = Theme.HighContrast || look == SelectionLook.WhiteOutline ? Theme.Focus
                    : MailHighlightLogic.CustomColor(Cfg) is { } c ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B))
                    : Theme.AccentBrush; // a plain pen brush, never frozen (like SelectionRing)
                double w = SelectionHighlightLogic.OutlineThickness(Theme.ThickFocus);
                shape.Inflate(-w / 2, -w / 2);
                if (shape.Width > 0 && shape.Height > 0)
                    dc.DrawRoundedRectangle(null, new Pen(brush, w), shape, Radius - w / 2, Radius - w / 2);
                break;
            }
        }
    }
}

/// <summary>3.16.2: Mail's look helpers: the modern scroll bar in the window's own colours (OLED black included).</summary>
internal static class MailLook
{
    public static ScrollbarSurface Surface(AppPalette p) => p.IsLight ? ScrollbarSurface.Light : p.Look == AppLook.Oled ? ScrollbarSurface.Oled : ScrollbarSurface.Dark;

    /// <summary>Every scroll bar in <paramref name="w"/> (lists, sheets, compose, settings) gets the modern thin bar, now and on look changes.</summary>
    public static void UseModernScrollBars(AppWindow w)
    {
        void Apply()
        {
            var t = ScrollbarColors.Thumb(Surface(w.P));
            ScrollBars.Apply(w, Color.FromRgb(t.R, t.G, t.B));
        }
        Apply();
        w.LookChanged += Apply;
    }

    /// <summary>The same bar as CSS for a message's page; <paramref name="paper"/> pages get the window's colour under the bar.</summary>
    public static string ScrollbarCss(AppPalette p, bool paper)
    {
        var c = p.Solid.Color;
        return ScrollbarColors.Css(Surface(p), paper ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null);
    }
}
