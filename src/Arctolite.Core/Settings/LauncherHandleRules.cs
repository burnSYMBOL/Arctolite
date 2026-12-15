using Arctolite.Core.Apps.Edges;

namespace Arctolite.Core.Settings;

/// <summary>
/// Where the launcher's own edge handle may go. The top edge isn't offered any more: Arctolite Center lives there. A
/// saved Top moves to the left edge, or the right when an Arctolite Edges handle already covers the left edge's middle
/// (where the launcher's handle sits), or off when both sides are taken.
/// </summary>
public static class LauncherHandleRules
{
    /// <summary>The choices offered in the intro, setup and Settings, in order.</summary>
    public static readonly IReadOnlyList<EdgeHandle> Offered = new[] { EdgeHandle.Off, EdgeHandle.Left, EdgeHandle.Right };

    /// <summary>The names of <see cref="Offered"/> (short, for chips).</summary>
    public static readonly IReadOnlyList<string> Names = new[] { "Off", "Left", "Right" };

    /// <summary>The index of <paramref name="h"/> in <see cref="Offered"/> (a saved Top shows as Left until it's moved).</summary>
    public static int IndexOf(EdgeHandle h) => h switch { EdgeHandle.Left or EdgeHandle.Top => 1, EdgeHandle.Right => 2, _ => 0 };

    /// <summary>Moves a saved Top off the top edge; any other value stays.</summary>
    public static EdgeHandle MoveOffTop(EdgeHandle saved, bool leftTaken, bool rightTaken) =>
        saved != EdgeHandle.Top ? saved : !leftTaken ? EdgeHandle.Left : !rightTaken ? EdgeHandle.Right : EdgeHandle.Off;

    /// <summary>True when an enabled Arctolite Edges handle on <paramref name="side"/> covers the middle of that edge.</summary>
    public static bool EdgesHandleCoversMiddle(EdgesConfig? edges, EdgeSide side)
    {
        if (edges is null || !edges.Enabled) return false;
        foreach (var h in edges.Handles)
        {
            if (!h.Enabled || h.Side != side) continue;
            double half = Math.Max(0, h.Length) / 2;
            if (h.Position - half <= 55 && h.Position + half >= 45) return true;
        }
        return false;
    }

    /// <summary><see cref="MoveOffTop(EdgeHandle, bool, bool)"/> with the sides Arctolite Edges already uses.</summary>
    public static EdgeHandle MoveOffTop(EdgeHandle saved, EdgesConfig? edges) =>
        MoveOffTop(saved, EdgesHandleCoversMiddle(edges, EdgeSide.Left), EdgesHandleCoversMiddle(edges, EdgeSide.Right));
}
