using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Arctolite.UI;

/// <summary>
/// The accent glow (the AI island's, <see cref="AccentGlow"/>) round chosen things: Arctolite Files' selected tiles, rows,
/// sidebar entries and tabs (and the Browser's or Music's own highlights). It respects the global Accent glow switch (and
/// animations / high contrast) through <see cref="AccentGlow"/>, plus Files' own "Glow on selection" option
/// (<see cref="Files"/>, on by default).
/// </summary>
internal static class SelectionGlow
{
    static bool _files = true;

    /// <summary>Arctolite Files' "Glow on selection" (Options menu; FilesSettings.SelectionGlow).</summary>
    public static bool Files
    {
        get => _files;
        set
        {
            if (_files == value) return;
            _files = value;
            Changed?.Invoke();
            AccentFx.Refresh();
        }
    }

    /// <summary>Raised when <see cref="Files"/> changes (glowing elements redraw).</summary>
    public static event Action? Changed;

    /// <summary>Puts a glowing element above its neighbours (so their backgrounds never cover its glow) and redraws it.</summary>
    internal static void Lift(UIElement e, bool on)
    {
        Panel.SetZIndex(e, on ? 1 : 0);
        e.InvalidateVisual();
        AccentFx.Refresh();
    }
}

/// <summary>A <see cref="Border"/> with the accent glow round it while <see cref="Glowing"/> (and the glow is on).</summary>
internal class GlowBorder : Border
{
    readonly GlowHalo _halo;
    readonly Func<bool> _allowed;
    bool _glowing;

    /// <param name="allowed">The area's own switch (default: Files' "Glow on selection").</param>
    public GlowBorder(Func<bool>? allowed = null)
    {
        _allowed = allowed ?? (() => SelectionGlow.Files);
        _halo = AccentGlow.Create(this, () => _glowing && _allowed());
        // Weak enough: the handler only touches this element, and the Files switch rarely changes.
        Loaded += (_, _) => SelectionGlow.Changed += Redraw;
        Unloaded += (_, _) => SelectionGlow.Changed -= Redraw;
    }

    void Redraw() => InvalidateVisual();

    /// <summary>Selected / current: the glow goes round it.</summary>
    public bool Glowing
    {
        get => _glowing;
        set { if (_glowing == value) return; _glowing = value; SelectionGlow.Lift(this, value); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        _halo.Render(dc, RenderSize, CornerRadius.TopLeft);
        base.OnRender(dc);
    }

    /// <summary>The glow drawn outside isn't part of it: only the element itself takes clicks and taps.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);
}

/// <summary>A <see cref="GlassButton"/> (a side bar entry) with the accent glow round it while <see cref="Glowing"/>.</summary>
internal sealed class GlowGlassButton : GlassButton
{
    readonly GlowHalo _halo;
    bool _glowing;

    public GlowGlassButton(string? glyph, string? text = null, double glyphSize = 18) : base(glyph, text, glyphSize: glyphSize)
    {
        _halo = AccentGlow.Create(this, () => _glowing && SelectionGlow.Files);
        Loaded += (_, _) => SelectionGlow.Changed += Redraw;
        Unloaded += (_, _) => SelectionGlow.Changed -= Redraw;
    }

    void Redraw() => InvalidateVisual();

    public bool Glowing
    {
        get => _glowing;
        set { if (_glowing == value) return; _glowing = value; SelectionGlow.Lift(this, value); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        _halo.Render(dc, RenderSize, CornerRadius.TopLeft);
        base.OnRender(dc);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);
}
