using System.Windows;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.UI;

/// <summary>
/// 3.15: the highlight round a selected (keyboard-focused) app on Home, in folders, the dock and the App Library. Put it
/// in the icon's own Grid (it takes the icon's size; it draws outside it and never takes input) and set
/// <see cref="IsOn"/>. What it draws follows Settings › Appearance › Selected app highlight
/// (<see cref="SelectionHighlightLogic.Resolve"/>): the AI island's glow by default (the shared <see cref="GlowHalo"/>,
/// so it honours the accent glow's on/off, colours and strength), a white or accent outline, or nothing.
/// Outlines use the shared Theme brushes as plain pen brushes (never frozen, never in a style), like GlassButton's rim.
/// </summary>
internal sealed class SelectionRing : FrameworkElement
{
    GlowHalo? _halo; // made on first selection (the App Library has hundreds of these)
    bool _on;
    double _radius;

    public SelectionRing()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    /// <summary>The icon's corner radius (the glow and outline follow it).</summary>
    public double Radius
    {
        get => _radius;
        set { if (Math.Abs(_radius - value) < 0.01) return; _radius = value; if (_on) InvalidateVisual(); }
    }

    /// <summary>The outline's colour when the glow falls back to an outline (null: Theme.Focus, white).</summary>
    public Brush? FallbackBrush { get; set; }

    /// <summary>Shown while the app is selected.</summary>
    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            if (value) _halo ??= AccentGlow.Create(this, () => _on && AccentGlow.Selection == SelectionHighlight.Glow);
            InvalidateVisual();
            AccentFx.Refresh(); // a turning glow wakes the clock (and stops it again when it goes)
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_on) return;
        var shape = new Rect(RenderSize);
        if (shape.Width < 2 || shape.Height < 2) return;
        var look = SelectionHighlightLogic.Resolve(AccentGlow.Selection, (_halo?.Mode ?? AccentGlow.Mode) != GlowMode.None, Theme.HighContrast);
        switch (look)
        {
            case SelectionLook.Glow:
                _halo?.Render(dc, shape, _radius);
                break;
            case SelectionLook.WhiteOutline:
            case SelectionLook.AccentOutline:
            {
                Brush brush = look == SelectionLook.AccentOutline ? Theme.AccentBrush
                    : AccentGlow.Selection == SelectionHighlight.Glow && !Theme.HighContrast && FallbackBrush is not null ? FallbackBrush
                    : Theme.Focus;
                double t = SelectionHighlightLogic.OutlineThickness(Theme.ThickFocus);
                var (inflate, r) = SelectionHighlightLogic.OutlinePath(Math.Min(_radius, Math.Min(shape.Width, shape.Height) / 2), t);
                shape.Inflate(inflate, inflate);
                dc.DrawRoundedRectangle(null, new Pen(brush, t), shape, r, r);
                break;
            }
        }
    }
}
