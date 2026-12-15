using Arctolite.Core.Models;

namespace Arctolite.Core.Layout;

/// <summary>
/// Pure page / slot / folder logic for the home screen. It owns no UI and is fully unit-tested.
/// Two placement modes:
///  * Auto-align (default, like iPadOS): tiles on a page are packed into slots 0..n-1; inserting into a full page
///    pushes the last tile onto the start of the next page (cascading, creating pages as needed).
///  * Free placement: tiles keep any slot; dropping on an occupied slot swaps the two tiles.
/// </summary>
public sealed class LayoutEngine
{
    public LayoutDoc Doc { get; private set; }
    public int Capacity { get; private set; }
    public bool AutoAlign { get; set; }

    public LayoutEngine(LayoutDoc doc, int capacity, bool autoAlign)
    {
        Doc = doc ?? new LayoutDoc();
        Capacity = Math.Max(1, capacity);
        AutoAlign = autoAlign;
        Normalize();
    }

    public void Replace(LayoutDoc doc) { Doc = doc; Normalize(); }

    public void SetCapacity(int capacity)
    {
        capacity = Math.Max(1, capacity);
        if (capacity == Capacity) return;
        Capacity = capacity;
        Normalize(); // (the launcher packs pages itself when you change the grid settings, with Undo)
    }

    public int PageCount => Doc.Pages.Count;
    public PageModel Page(int index) => Doc.Pages[Math.Clamp(index, 0, Doc.Pages.Count - 1)];

    // ───────────────────────────── queries ─────────────────────────────

    public (int Page, TileModel Tile)? FindTile(string tileId)
    {
        for (int p = 0; p < Doc.Pages.Count; p++)
            foreach (var t in Doc.Pages[p].Tiles)
                if (t.Id == tileId) return (p, t);
        return null;
    }

    /// <summary>Finds the top-level tile that contains the app (the app tile itself or the folder holding it).</summary>
    public (int Page, TileModel Tile)? FindApp(string appId)
    {
        for (int p = 0; p < Doc.Pages.Count; p++)
            foreach (var t in Doc.Pages[p].Tiles)
                if (t.AppId == appId || (t.Folder?.AppIds.Contains(appId) ?? false)) return (p, t);
        return null;
    }

    public TileModel? TileAt(int page, int slot) =>
        page < 0 || page >= Doc.Pages.Count ? null : Doc.Pages[page].Tiles.FirstOrDefault(t => t.Slot == slot);

    public bool IsPageFull(int page) => page >= 0 && page < Doc.Pages.Count && Doc.Pages[page].Tiles.Count >= Capacity;

    // ───────────────────────────── normalisation ─────────────────────────────

    /// <summary>Repairs the document: valid slots, no empty folders, single-app folders collapsed, overflow cascaded.</summary>
    public void Normalize(bool collapseSingleAppFolders = true)
    {
        if (Doc.Pages.Count == 0) Doc.Pages.Add(new PageModel());
        var seenTiles = new HashSet<string>();
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in Doc.Pages)
        {
            page.Tiles ??= new List<TileModel>();
            var keep = new List<TileModel>();
            foreach (var t in page.Tiles.OrderBy(t => t.Slot))
            {
                if (t is null) continue;
                if (string.IsNullOrEmpty(t.Id) || !seenTiles.Add(t.Id)) t.Id = Guid.NewGuid().ToString("N");
                if (t.Folder is { IsSmart: true })
                {
                    t.AppId = null;
                    t.Folder.AppIds = new();
                    if (string.IsNullOrWhiteSpace(t.Folder.Name)) t.Folder.Name = "Smart folder";
                }
                else if (t.Folder is not null)
                {
                    t.AppId = null;
                    t.Folder.AppIds = (t.Folder.AppIds ?? new()).Where(a => !string.IsNullOrEmpty(a) && seenApps.Add(a)).ToList();
                    if (string.IsNullOrWhiteSpace(t.Folder.Name)) t.Folder.Name = "Folder";
                    if (t.Folder.AppIds.Count == 0) continue;
                    if (collapseSingleAppFolders && t.Folder.AppIds.Count == 1)
                    {
                        t.AppId = t.Folder.AppIds[0];
                        t.Folder = null;
                    }
                }
                else if (string.IsNullOrEmpty(t.AppId) || !seenApps.Add(t.AppId)) continue;
                keep.Add(t);
            }
            page.Tiles = keep;
        }

        if (AutoAlign) CascadeAutoAlign();
        else CascadeFree();
    }

    void CascadeAutoAlign()
    {
        var carry = new List<TileModel>();
        for (int p = 0; p < Doc.Pages.Count || carry.Count > 0; p++)
        {
            if (p == Doc.Pages.Count) Doc.Pages.Add(new PageModel());
            var page = Doc.Pages[p];
            var list = carry.Concat(page.Tiles.OrderBy(t => t.Slot)).ToList();
            carry = list.Count > Capacity ? list.Skip(Capacity).ToList() : new List<TileModel>();
            page.Tiles = list.Take(Capacity).ToList();
            for (int i = 0; i < page.Tiles.Count; i++) page.Tiles[i].Slot = i;
        }
    }

    void CascadeFree()
    {
        var overflow = new List<TileModel>();
        for (int p = 0; p < Doc.Pages.Count || overflow.Count > 0; p++)
        {
            if (p == Doc.Pages.Count) Doc.Pages.Add(new PageModel());
            var page = Doc.Pages[p];
            var used = new HashSet<int>();
            var placed = new List<TileModel>();
            foreach (var t in page.Tiles.OrderBy(t => t.Slot))
            {
                if (t.Slot >= 0 && t.Slot < Capacity && used.Add(t.Slot)) placed.Add(t);
                else overflow.Add(t);
            }
            // Fill free slots on this page with whatever is waiting.
            for (int s = 0; s < Capacity && overflow.Count > 0; s++)
            {
                if (used.Contains(s)) continue;
                var t = overflow[0];
                overflow.RemoveAt(0);
                t.Slot = s; used.Add(s); placed.Add(t);
            }
            page.Tiles = placed.OrderBy(t => t.Slot).ToList();
        }
    }

    public void RemoveEmptyPages()
    {
        Doc.Pages.RemoveAll(p => p.Tiles.Count == 0);
        if (Doc.Pages.Count == 0) Doc.Pages.Add(new PageModel());
    }

    // ───────────────────────────── app set synchronisation ─────────────────────────────

    /// <summary>
    /// Removes apps that are no longer visible (uninstalled / hidden / removed from home) and appends newly
    /// visible apps at the end. Returns true when anything changed.
    /// </summary>
    public bool Sync(IEnumerable<string> visibleApps) { var list = visibleApps.ToList(); return Sync(list, list); }

    /// <summary>
    /// Removes tiles whose app is not in <paramref name="keepApps"/> and appends any of <paramref name="addApps"/>
    /// that are not placed yet. Returns true when anything changed.
    /// </summary>
    public bool Sync(IEnumerable<string> keepApps, IEnumerable<string> addApps)
    {
        var visible = new HashSet<string>(keepApps, StringComparer.OrdinalIgnoreCase);
        var visibleApps = addApps.Where(visible.Contains);
        bool changed = false;
        foreach (var page in Doc.Pages)
        {
            foreach (var t in page.Tiles)
                if (t.Folder is not null)
                    changed |= t.Folder.AppIds.RemoveAll(a => !visible.Contains(a)) > 0;
            changed |= page.Tiles.RemoveAll(t => t.Folder is null && !visible.Contains(t.AppId!)) > 0;
        }

        var present = new HashSet<string>(Doc.AllAppIds(), StringComparer.OrdinalIgnoreCase);
        foreach (var id in visibleApps)
        {
            if (present.Contains(id)) continue;
            Append(TileModel.ForApp(id));
            present.Add(id);
            changed = true;
        }
        if (changed) Normalize();
        return changed;
    }

    /// <summary>Adds a tile at the first free position on the last page (or a new page).</summary>
    public void Append(TileModel tile)
    {
        if (Doc.Pages.Count == 0) Doc.Pages.Add(new PageModel());
        var last = Doc.Pages[^1];
        int slot = AutoAlign ? last.Tiles.Count : FirstFreeSlotAfterLast(last);
        if (slot >= Capacity)
        {
            last = new PageModel();
            Doc.Pages.Add(last);
            slot = 0;
        }
        tile.Slot = slot;
        last.Tiles.Add(tile);
    }

    int FirstFreeSlotAfterLast(PageModel page)
    {
        int max = page.Tiles.Count == 0 ? -1 : page.Tiles.Max(t => t.Slot);
        return max + 1;
    }

    // ───────────────────────────── moving tiles ─────────────────────────────

    public TileModel? RemoveTile(string tileId)
    {
        var hit = FindTile(tileId);
        if (hit is null) return null;
        Doc.Pages[hit.Value.Page].Tiles.Remove(hit.Value.Tile);
        if (AutoAlign) Reslot(Doc.Pages[hit.Value.Page]);
        return hit.Value.Tile;
    }

    static void Reslot(PageModel page)
    {
        page.Tiles = page.Tiles.OrderBy(t => t.Slot).ToList();
        for (int i = 0; i < page.Tiles.Count; i++) page.Tiles[i].Slot = i;
    }

    /// <summary>Ensures a page exists at <paramref name="index"/> (appending empty pages at the end if needed).</summary>
    public void EnsurePage(int index)
    {
        while (Doc.Pages.Count <= index) Doc.Pages.Add(new PageModel());
    }

    /// <summary>Moves an existing top-level tile to (page, slot). Returns true if the layout changed.</summary>
    public bool MoveTile(string tileId, int toPage, int toSlot)
    {
        var hit = FindTile(tileId);
        if (hit is null) return false;
        toSlot = Math.Clamp(toSlot, 0, Capacity - 1);
        EnsurePage(toPage);
        var (fromPage, tile) = hit.Value;
        if (fromPage == toPage && tile.Slot == toSlot) return false;

        if (AutoAlign)
        {
            var src = Doc.Pages[fromPage];
            src.Tiles.Remove(tile);
            Reslot(src);
            var dst = Doc.Pages[toPage];
            int index = Math.Min(toSlot, dst.Tiles.Count);
            dst.Tiles.Insert(index, tile);
            for (int i = 0; i < dst.Tiles.Count; i++) dst.Tiles[i].Slot = i;
            CascadeAutoAlign();
            return true;
        }

        var occupant = TileAt(toPage, toSlot);
        if (occupant is not null && occupant != tile)
        {
            // Swap positions.
            Doc.Pages[toPage].Tiles.Remove(occupant);
            Doc.Pages[fromPage].Tiles.Remove(tile);
            occupant.Slot = tile.Slot;
            Doc.Pages[fromPage].Tiles.Add(occupant);
            tile.Slot = toSlot;
            Doc.Pages[toPage].Tiles.Add(tile);
        }
        else
        {
            Doc.Pages[fromPage].Tiles.Remove(tile);
            tile.Slot = toSlot;
            Doc.Pages[toPage].Tiles.Add(tile);
        }
        foreach (var p in Doc.Pages) p.Tiles = p.Tiles.OrderBy(t => t.Slot).ToList();
        return true;
    }

    /// <summary>Inserts a new top-level tile at (page, slot), pushing/overflowing as needed.</summary>
    public void InsertTile(TileModel tile, int page, int slot)
    {
        EnsurePage(page);
        slot = Math.Clamp(slot, 0, Capacity - 1);
        var dst = Doc.Pages[page];
        if (AutoAlign)
        {
            dst.Tiles.Insert(Math.Min(slot, dst.Tiles.Count), tile);
            for (int i = 0; i < dst.Tiles.Count; i++) dst.Tiles[i].Slot = i;
            CascadeAutoAlign();
            return;
        }
        if (TileAt(page, slot) is null) { tile.Slot = slot; dst.Tiles.Add(tile); }
        else { tile.Slot = int.MaxValue; dst.Tiles.Add(tile); CascadeFree(); }
        dst.Tiles = dst.Tiles.OrderBy(t => t.Slot).ToList();
    }

    // ───────────────────────────── folders ─────────────────────────────

    /// <summary>Turns the target app tile into a folder containing its app plus <paramref name="appId"/>.</summary>
    public TileModel? CreateFolder(string targetTileId, string appId, string name)
    {
        var hit = FindTile(targetTileId);
        if (hit is null || hit.Value.Tile.IsFolder || hit.Value.Tile.AppId == appId) return null;
        RemoveAppEverywhere(appId, exceptTileId: targetTileId);
        var t = hit.Value.Tile;
        t.Folder = new FolderModel { Name = string.IsNullOrWhiteSpace(name) ? "Folder" : name.Trim(), AppIds = new() { t.AppId!, appId } };
        t.AppId = null;
        Normalize(collapseSingleAppFolders: false);
        return t;
    }

    public bool AddToFolder(string folderTileId, string appId, int index = -1)
    {
        var hit = FindTile(folderTileId);
        if (hit is null || !hit.Value.Tile.IsFolder || hit.Value.Tile.Folder!.IsSmart) return false;
        var folder = hit.Value.Tile.Folder!;
        if (folder.AppIds.Contains(appId)) return false;
        RemoveAppEverywhere(appId, exceptTileId: folderTileId);
        if (index < 0 || index > folder.AppIds.Count) folder.AppIds.Add(appId);
        else folder.AppIds.Insert(index, appId);
        Normalize(collapseSingleAppFolders: false);
        return true;
    }

    /// <summary>Takes an app out of a folder. The folder survives with one app until the next full Normalize.</summary>
    public bool RemoveFromFolder(string folderTileId, string appId)
    {
        var hit = FindTile(folderTileId);
        if (hit is null || !hit.Value.Tile.IsFolder || hit.Value.Tile.Folder!.IsSmart) return false;
        return hit.Value.Tile.Folder!.AppIds.Remove(appId);
    }

    public bool MoveWithinFolder(string folderTileId, string appId, int newIndex)
    {
        var hit = FindTile(folderTileId);
        if (hit is null || !hit.Value.Tile.IsFolder || hit.Value.Tile.Folder!.IsSmart) return false;
        var ids = hit.Value.Tile.Folder!.AppIds;
        int old = ids.IndexOf(appId);
        if (old < 0) return false;
        newIndex = Math.Clamp(newIndex, 0, ids.Count - 1);
        if (old == newIndex) return false;
        ids.RemoveAt(old);
        ids.Insert(newIndex, appId);
        return true;
    }

    public void RenameFolder(string folderTileId, string name)
    {
        var hit = FindTile(folderTileId);
        if (hit?.Tile.Folder is { } f) f.Name = string.IsNullOrWhiteSpace(name) ? "Folder" : name.Trim();
    }

    /// <summary>Removes an app from wherever it is (top-level tile or folder) except the given tile.</summary>
    public void RemoveAppEverywhere(string appId, string? exceptTileId = null)
    {
        foreach (var page in Doc.Pages)
        {
            page.Tiles.RemoveAll(t => t.Id != exceptTileId && t.AppId == appId);
            foreach (var t in page.Tiles)
                if (t.Id != exceptTileId) t.Folder?.AppIds.Remove(appId);
            if (AutoAlign) Reslot(page);
        }
    }

    /// <summary>Puts an app (back) on the home screen at a position, or at the end.</summary>
    public TileModel PlaceApp(string appId, int page = -1, int slot = -1)
    {
        RemoveAppEverywhere(appId);
        var tile = TileModel.ForApp(appId);
        if (page < 0) Append(tile);
        else InsertTile(tile, page, slot < 0 ? Capacity - 1 : slot);
        return tile;
    }

    // ───────────────────────────── pages ─────────────────────────────

    public int AddPage(int index = -1)
    {
        var page = new PageModel();
        if (index < 0 || index >= Doc.Pages.Count) { Doc.Pages.Add(page); return Doc.Pages.Count - 1; }
        Doc.Pages.Insert(index, page);
        return index;
    }

    /// <summary>Deletes a page. Its tiles are not lost: they move to the end of the layout.</summary>
    public void DeletePage(int index)
    {
        if (index < 0 || index >= Doc.Pages.Count) return;
        var tiles = Doc.Pages[index].Tiles.ToList();
        Doc.Pages.RemoveAt(index);
        if (Doc.Pages.Count == 0) Doc.Pages.Add(new PageModel());
        foreach (var t in tiles) Append(t);
        Normalize();
    }

    public void MovePage(int from, int to)
    {
        if (from < 0 || from >= Doc.Pages.Count) return;
        to = Math.Clamp(to, 0, Doc.Pages.Count - 1);
        if (from == to) return;
        var p = Doc.Pages[from];
        Doc.Pages.RemoveAt(from);
        Doc.Pages.Insert(to, p);
    }

    /// <summary>Fills every gap: all icons in their current order, page after page (empty pages removed).</summary>
    public void Pack() => ApplyOrder(AllTilesInOrder().ToList());

    /// <summary>Re-paginates the given tiles in order (used by sorting).</summary>
    public void ApplyOrder(IEnumerable<TileModel> ordered)
    {
        var list = ordered.ToList();
        Doc.Pages.Clear();
        for (int i = 0; i < list.Count; i += Capacity)
        {
            var page = new PageModel { Tiles = list.Skip(i).Take(Capacity).ToList() };
            for (int s = 0; s < page.Tiles.Count; s++) page.Tiles[s].Slot = s;
            Doc.Pages.Add(page);
        }
        if (Doc.Pages.Count == 0) Doc.Pages.Add(new PageModel());
        Normalize();
    }

    public IEnumerable<TileModel> AllTilesInOrder() =>
        Doc.Pages.SelectMany(p => p.Tiles.OrderBy(t => t.Slot));
}
