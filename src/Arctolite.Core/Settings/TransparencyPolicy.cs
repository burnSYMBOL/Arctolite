namespace Arctolite.Core.Settings;

/// <summary>How a see-through window (the AI island, Edges' overlays, banners…) is drawn.</summary>
public enum TransparencyPath
{
    /// <summary>
    /// 3.17: an ordinary window whose transparent client area DWM composites on the GPU (DwmExtendFrameIntoClientArea,
    /// transparent composition background). No per-frame read-back, but the whole window rectangle takes input.
    /// </summary>
    Composited,
    /// <summary>
    /// The 3.16.3 path: WPF's AllowsTransparency (a per-pixel layered window, UpdateLayeredWindow). Every frame is
    /// read back from the GPU; fully transparent pixels let clicks through.
    /// </summary>
    Layered,
}

/// <summary>What the process and the window know when a see-through window is created (plain values, testable).</summary>
public sealed record TransparencyConditions
{
    /// <summary>Settings › Advanced › Compatibility rendering (forces the 3.16.3 path).</summary>
    public bool Compatibility { get; init; }
    /// <summary>Safe start (the last start never reached the screen, or --safe): take no new rendering paths.</summary>
    public bool SafeMode { get; init; }
    /// <summary>DwmIsCompositionEnabled (always true on Windows 8 and later; false/unknown on anything odd).</summary>
    public bool DwmComposition { get; init; } = true;
    /// <summary>WPF's RenderCapability.Tier &gt;&gt; 16 (2 = full hardware acceleration).</summary>
    public int RenderTier { get; init; } = 2;
    /// <summary>WPF is told to render in software (RenderOptions.ProcessRenderMode).</summary>
    public bool SoftwareRendering { get; init; }
    /// <summary>A Remote Desktop session (DWM's glass and the GPU behave differently there).</summary>
    public bool RemoteSession { get; init; }
    /// <summary>The start-up probe (a hidden window extending its frame) failed, or an earlier window failed to extend.</summary>
    public bool ProbeFailed { get; init; }
    /// <summary>
    /// The window needs WS_EX_TRANSPARENT click-through (permanently or toggled). That only works with WS_EX_LAYERED,
    /// and WPF with a non-per-pixel layered window isn't proven here, so such windows keep the 3.16.3 path.
    /// </summary>
    public bool NeedsClickThrough { get; init; }
}

/// <summary>
/// 3.17 performance: picks the composited path for see-through windows when it is safe, and the 3.16.3 layered path
/// otherwise. AllowsTransparency can't change once a window has a handle, so this is decided before it's created.
/// </summary>
public static class TransparencyPolicy
{
    public static TransparencyPath Decide(TransparencyConditions c) => Reason(c) is null ? TransparencyPath.Composited : TransparencyPath.Layered;

    /// <summary>Why the layered (3.16.3) path is used, or null for the composited one. In words for the log.</summary>
    public static string? Reason(TransparencyConditions c) =>
        c.NeedsClickThrough ? "needs click-through (WS_EX_TRANSPARENT)"
        : c.Compatibility ? "Compatibility rendering is on"
        : c.SafeMode ? "safe start"
        : !c.DwmComposition ? "DWM composition is off"
        : c.SoftwareRendering ? "software rendering"
        : c.RenderTier < 2 ? $"graphics tier {c.RenderTier}"
        : c.RemoteSession ? "remote session"
        : c.ProbeFailed ? "the DWM probe failed"
        : null;

    /// <summary>
    /// The AI island's window height (DIPs) on the composited path: just the pill and its glow room, plus the card and
    /// its shadow when the card shows, never more than the 3.16.3 fixed height. Transparent space below would otherwise
    /// swallow clicks meant for the app underneath.
    /// </summary>
    public static double IslandHeight(bool cardVisible, double cardHeight, double glowRoom, double pillOpenHeight, double cardGap, double shadowRoom, double maxHeight)
    {
        double h = glowRoom + pillOpenHeight + glowRoom;
        if (cardVisible && double.IsFinite(cardHeight) && cardHeight > 0)
            h = glowRoom + pillOpenHeight + cardGap + cardHeight + Math.Max(glowRoom, shadowRoom);
        return Math.Ceiling(Math.Min(h, maxHeight));
    }
}
