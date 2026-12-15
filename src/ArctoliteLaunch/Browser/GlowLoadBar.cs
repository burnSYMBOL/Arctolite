using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Tints;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Browser's page-loading bar. With the accent glow on (Settings › Appearance › Accent glow) it's filled
/// with the AI island's turning gradient and glows like the island (<see cref="AccentGlow"/>); with it off it's a plain
/// bar in its <see cref="Border.Background"/> (the bar's readable accent ink, so a black accent still shows).
/// </summary>
internal sealed class GlowLoadBar : Border
{
    readonly GlowHalo _halo;

    public GlowLoadBar()
    {
        IsHitTestVisible = false;
        _halo = AccentGlow.Create(this, () => true);
    }

    bool Glowing => _halo.Mode != GlowMode.None;

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        double r = Math.Min(CornerRadius.TopLeft, size.Height / 2);
        _halo.Render(dc, size, r);
        if (!Glowing || size.Width < 1 || size.Height < 1) { base.OnRender(dc); return; }
        // The bar itself in the island's colours (its own brush, turned by the accent clock): no background under it.
        dc.DrawRoundedRectangle(_halo.Edge, null, new Rect(size), r, r);
    }
}
