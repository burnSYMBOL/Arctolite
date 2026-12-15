using Arctolite.Core.Models;

namespace Arctolite.Core.Layout;

/// <summary>What dropping a dragged Home tile does.</summary>
public enum DropAction { Reorder, CreateFolder, AddToFolder }

/// <summary>Where the dragged icon is hovering: nowhere special, over a tile while its folder is forming, or ready to merge.</summary>
public enum FolderHoverState { None, Forming, Armed }

/// <summary>The Home grid's geometry, enough to tell which slot a point is in and whether it's over that slot's icon.</summary>
public readonly record struct DropGrid(double OriginX, double OriginY, double PitchX, double PitchY, double TileW, double TileH, double Icon, int Cols, int Rows)
{
    /// <summary>How close (a share of the icon size, each way from its centre) the dragged icon must come to start a folder…</summary>
    public const double EnterRadius = 0.36;
    /// <summary>…and how far it may then wander (a finger or pen wobbles) before the folder stops forming.</summary>
    public const double StayRadius = 0.58;

    /// <summary>The nearest slot to a point, clamped to the grid.</summary>
    public int SlotAt(double x, double y)
    {
        int cols = Math.Max(1, Cols), rows = Math.Max(1, Rows);
        int col = (int)Math.Floor((x - OriginX + (PitchX - TileW) / 2) / Math.Max(1, PitchX));
        int row = (int)Math.Floor((y - OriginY + (PitchY - TileH) / 2) / Math.Max(1, PitchY));
        return Math.Clamp(row, 0, rows - 1) * cols + Math.Clamp(col, 0, cols - 1);
    }

    public (double X, double Y) IconCenter(int slot)
    {
        int cols = Math.Max(1, Cols);
        return (OriginX + (slot % cols) * PitchX + TileW / 2, OriginY + (slot / cols) * PitchY + 4 + Icon / 2);
    }

    /// <summary>Is the point over the slot's icon? <paramref name="sticky"/>: a folder is already forming there (a wider zone).</summary>
    public bool OverIcon(int slot, double x, double y, bool sticky = false)
    {
        var (cx, cy) = IconCenter(slot);
        double r = Icon * (sticky ? StayRadius : EnterRadius);
        return Math.Abs(x - cx) < r && Math.Abs(y - cy) < r;
    }
}

/// <summary>
/// The decisions behind dragging one Home app onto another (like iPadOS): hold the dragged icon over another app's
/// icon for <see cref="FolderDwellMs"/> and dropping makes a folder of the two; over a folder it goes in; anywhere else
/// the drag reorders. Pure logic, no UI.
/// </summary>
public static class HomeDrop
{
    public const int FolderDwellMs = 400;

    /// <summary>What dropping the dragged app (null for a dragged folder) onto <paramref name="target"/> would do.</summary>
    public static DropAction ActionFor(string? draggedTileId, string? draggedAppId, TileModel? target)
    {
        if (target is null || draggedAppId is null || target.Id == draggedTileId) return DropAction.Reorder;
        if (target.Folder is { } f)
            return f.IsSmart || f.AppIds.Contains(draggedAppId, StringComparer.OrdinalIgnoreCase) ? DropAction.Reorder : DropAction.AddToFolder;
        if (string.IsNullOrEmpty(target.AppId) || string.Equals(target.AppId, draggedAppId, StringComparison.OrdinalIgnoreCase)) return DropAction.Reorder;
        return DropAction.CreateFolder;
    }

    /// <summary>
    /// The tile the dragged icon (its centre at x, y) would merge with on a page, or null: the tile in the nearest slot
    /// when the point is over its icon and a merge is possible. <paramref name="current"/>: the tile already forming.
    /// </summary>
    public static TileModel? MergeTarget(LayoutEngine e, DropGrid g, int page, double x, double y, string? draggedTileId, string? draggedAppId, string? current = null)
    {
        int slot = g.SlotAt(x, y);
        var target = e.TileAt(page, slot);
        if (target is null || ActionFor(draggedTileId, draggedAppId, target) == DropAction.Reorder) return null;
        return g.OverIcon(slot, x, y, sticky: target.Id == current) ? target : null;
    }

    /// <summary>A new folder's name: the apps' shared category ("Productivity"), else "Folder".</summary>
    public static string FolderName(params string?[] categories)
    {
        var c = categories.Select(x => x?.Trim()).ToList();
        if (c.Count == 0 || c.Any(string.IsNullOrEmpty)) return "Folder";
        var first = c[0]!;
        if (string.Equals(first, "Other", StringComparison.OrdinalIgnoreCase)) return "Folder";
        return c.All(x => string.Equals(x, first, StringComparison.OrdinalIgnoreCase)) ? first : "Folder";
    }

    /// <summary>
    /// Drops the dragged app onto a tile: a folder of the two (named by <see cref="FolderName"/>), or into the folder.
    /// Returns the folder tile, or null when nothing was merged (the drop is then a plain reorder).
    /// </summary>
    public static TileModel? Merge(LayoutEngine e, string draggedTileId, string draggedAppId, string targetTileId, Func<string, string?> categoryOf)
    {
        var hit = e.FindTile(targetTileId);
        if (hit is null) return null;
        var target = hit.Value.Tile;
        switch (ActionFor(draggedTileId, draggedAppId, target))
        {
            case DropAction.AddToFolder:
                return e.AddToFolder(targetTileId, draggedAppId) ? e.FindTile(targetTileId)?.Tile : null;
            case DropAction.CreateFolder:
                return e.CreateFolder(targetTileId, draggedAppId, FolderName(categoryOf(target.AppId!), categoryOf(draggedAppId)));
            default:
                return null;
        }
    }
}

/// <summary>Times the hover over a merge target: <see cref="FolderHoverState.Forming"/> at once, armed after the dwell.</summary>
public sealed class FolderHover
{
    long _since;
    public string? Target { get; private set; }
    public FolderHoverState State { get; private set; }
    public int DwellMs { get; init; } = HomeDrop.FolderDwellMs;

    /// <summary>Feeds the current merge target (null: none) at a time in ms. A new target restarts the dwell.</summary>
    public FolderHoverState Update(string? target, long nowMs)
    {
        if (target is null) { Reset(); return State; }
        if (target != Target) { Target = target; _since = nowMs; State = FolderHoverState.Forming; }
        if (State == FolderHoverState.Forming && nowMs - _since >= DwellMs) State = FolderHoverState.Armed;
        return State;
    }

    public void Reset() { Target = null; State = FolderHoverState.None; }
}
