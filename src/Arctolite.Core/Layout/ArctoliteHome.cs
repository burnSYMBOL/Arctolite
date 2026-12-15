using Arctolite.Core.Models;

namespace Arctolite.Core.Layout;

/// <summary>One Arctolite item on Home: its tile id, app key ("player", "center"…) and the name on its tile ("Player").</summary>
public readonly record struct ArctoliteHomeApp(string Id, string Key, string Label);

/// <summary>
/// The Arctolite apps sit as loose tiles at the start of page 1 of Home, in alphabetical order of their names. The
/// first time (and once when upgrading from the folders that 3.0–3.3 made) every Arctolite tile on Home is moved there;
/// the person's other tiles shift along after them (onto page 2 when page 1 is full). After that, an Arctolite app that
/// newly appears on Home (installed, ticked in "Choose your apps", new in an update) is placed alphabetically among them,
/// once: moving it somewhere else by hand sticks. Pure layout logic, no UI.
/// </summary>
public static class ArctoliteHome
{
    /// <summary>Bumped when the arrangement changes enough to redo it once (stored in <see cref="LayoutDoc.HomeFolders"/>).</summary>
    /// <remarks>1, 2: the Media / Productivity / Internet / Reference / Utilities folders (up to 3.3). 3: no folders,
    /// alphabetical loose tiles; the old folders are dissolved by <see cref="Arrange"/>.</remarks>
    public const int Version = 3;

    /// <summary>The group tags of the folders Arctolite made up to 3.3 (<see cref="FolderModel.Group"/>): only these are dissolved.</summary>
    public static readonly IReadOnlyList<string> LegacyGroups = new[] { "media", "productivity", "internet", "reference", "utilities" };

    public static readonly StringComparer LabelOrder = StringComparer.InvariantCultureIgnoreCase;

    static bool IsLegacyFolder(TileModel t) =>
        t.Folder is { IsSmart: false, Group: { Length: > 0 } g } && LegacyGroups.Contains(g, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Lays the Arctolite items out once per layout version (when at least one is on Home), afterwards only places items
    /// that haven't been placed yet. Items not on Home are left alone (hidden apps stay hidden). True when the layout changed.
    /// </summary>
    public static bool Apply(LayoutEngine e, IEnumerable<ArctoliteHomeApp> apps)
    {
        var list = apps.Where(a => !string.IsNullOrEmpty(a.Id)).ToList();
        e.Doc.FolderedApps ??= new();
        if (e.Doc.HomeFolders < Version)
        {
            bool legacy = e.Doc.Pages.Any(p => p.Tiles.Any(IsLegacyFolder));
            if (!legacy && !list.Any(a => e.FindApp(a.Id) is not null)) return false; // nothing there yet: wait for the apps
            Arrange(e, list);
            e.Doc.HomeFolders = Version;
            return true;
        }
        return PlaceNew(e, list);
    }

    /// <summary>
    /// Dissolves the folders Arctolite made (their Arctolite apps join the block; anything else you put in one stays, loose,
    /// where the folder was), then moves every Arctolite tile on Home to the start of page 1 in alphabetical order. Folders
    /// you made are never touched, nor Arctolite apps you put in them. Pages emptied by the move go away.
    /// </summary>
    public static void Arrange(LayoutEngine e, IReadOnlyList<ArctoliteHomeApp> apps)
    {
        var doc = e.Doc;
        doc.FolderedApps ??= new();
        var ours = apps.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadTiles = doc.Pages.Where(p => p.Tiles.Count > 0).ToHashSet();

        // 1. The old Arctolite folders: their other apps stay loose in the folder's place; ours are pulled out below.
        var pulled = new List<string>();
        foreach (var page in doc.Pages)
        {
            if (!page.Tiles.Any(IsLegacyFolder)) continue;
            var ordered = page.Tiles.OrderBy(t => t.Slot).ToList();
            var rebuilt = new List<TileModel>();
            var extra = new List<TileModel>();
            foreach (var t in ordered)
            {
                if (!IsLegacyFolder(t)) { rebuilt.Add(t); continue; }
                pulled.AddRange(t.Folder!.AppIds.Where(ours.Contains));
                var loose = t.Folder.AppIds.Where(a => !ours.Contains(a)).Select(a => TileModel.ForApp(a, t.Slot)).ToList();
                if (e.AutoAlign) rebuilt.AddRange(loose);
                else if (loose.Count > 0)
                {
                    rebuilt.Add(loose[0]); // in the folder's own slot; the rest fill the free slots after it
                    foreach (var x in loose.Skip(1)) { x.Slot = int.MaxValue; extra.Add(x); }
                }
            }
            if (e.AutoAlign) for (int i = 0; i < rebuilt.Count; i++) rebuilt[i].Slot = i;
            page.Tiles = rebuilt.Concat(extra).ToList();
        }
        var pulledSet = pulled.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 2. Every loose Arctolite tile (and those pulled out of the old folders) goes into the block.
        var present = apps
            .Where(a => pulledSet.Contains(a.Id) || e.FindApp(a.Id) is { Tile.IsFolder: false })
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(a => SortName(a), LabelOrder).ThenBy(a => a.Key, StringComparer.Ordinal).ToList();
        foreach (var a in present) e.RemoveAppEverywhere(a.Id);
        doc.Pages.RemoveAll(p => p.Tiles.Count == 0 && hadTiles.Contains(p));
        InsertAtStart(e, present.Select(a => TileModel.ForApp(a.Id)).ToList());

        foreach (var a in apps)
            if (e.FindApp(a.Id) is not null && !doc.FolderedApps.Contains(a.Id, StringComparer.OrdinalIgnoreCase)) doc.FolderedApps.Add(a.Id);
    }

    /// <summary>
    /// Items on Home that haven't been placed yet go alphabetically among the Arctolite tiles at the start of page 1 (or
    /// stay put when they're in a folder you chose). Each item is handled once, so moving it later sticks.
    /// </summary>
    public static bool PlaceNew(LayoutEngine e, IReadOnlyList<ArctoliteHomeApp> apps)
    {
        var doc = e.Doc;
        doc.FolderedApps ??= new();
        var done = doc.FolderedApps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ours = apps.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps) labels.TryAdd(a.Id, SortName(a));
        bool changed = false;
        foreach (var a in apps.OrderBy(a => SortName(a), LabelOrder))
        {
            if (done.Contains(a.Id)) continue;
            var hit = e.FindApp(a.Id);
            if (hit is null) continue; // not on Home (yet)
            done.Add(a.Id);
            doc.FolderedApps.Add(a.Id);
            changed = true;
            if (hit.Value.Tile.IsFolder) continue; // in a folder you chose
            PlaceInRun(e, hit.Value.Tile, ours, labels);
        }
        if (changed) e.Normalize();
        return changed;
    }

    static string SortName(ArctoliteHomeApp a) => string.IsNullOrWhiteSpace(a.Label) ? a.Key : a.Label.Trim();

    /// <summary>Takes a tile off Home, for when its app is hidden: it's placed alphabetically again when it comes back.</summary>
    public static void Forget(LayoutDoc doc, string appId) => doc.FolderedApps?.RemoveAll(a => string.Equals(a, appId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The run of loose Arctolite tiles at the start of page 1, in order.</summary>
    public static List<TileModel> Run(LayoutEngine e, ISet<string> ours)
    {
        var run = new List<TileModel>();
        if (e.Doc.Pages.Count == 0) return run;
        foreach (var t in e.Doc.Pages[0].Tiles.OrderBy(t => t.Slot))
        {
            if (t.AppId is null || !ours.Contains(t.AppId)) break;
            run.Add(t);
        }
        return run;
    }

    /// <summary>Moves a tile to its alphabetical place in the Arctolite run at the start of page 1; tiles after it shift along.</summary>
    static void PlaceInRun(LayoutEngine e, TileModel tile, ISet<string> ours, IReadOnlyDictionary<string, string> labels)
    {
        if (e.Doc.Pages.Count == 0) e.Doc.Pages.Add(new PageModel());
        foreach (var p in e.Doc.Pages) p.Tiles.Remove(tile);
        var first = e.Doc.Pages[0];
        if (e.AutoAlign) { var o = first.Tiles.OrderBy(t => t.Slot).ToList(); for (int i = 0; i < o.Count; i++) o[i].Slot = i; first.Tiles = o; }
        var run = Run(e, ours);
        string name = labels.TryGetValue(tile.AppId!, out var n) ? n : tile.AppId!;
        int slot = run.Count == 0 ? 0 : run[^1].Slot + 1;
        foreach (var t in run)
        {
            string tn = labels.TryGetValue(t.AppId!, out var x) ? x : t.AppId!;
            if (LabelOrder.Compare(name, tn) < 0) { slot = t.Slot; break; }
        }
        foreach (var t in first.Tiles) if (t.Slot >= slot) t.Slot++;
        tile.Slot = slot;
        first.Tiles.Add(tile);
        first.Tiles = first.Tiles.OrderBy(t => t.Slot).ToList();
    }

    /// <summary>Puts tiles at the start of page 1; what was there moves along (onto the next pages when it's full).</summary>
    static void InsertAtStart(LayoutEngine e, List<TileModel> block)
    {
        if (e.Doc.Pages.Count == 0) e.Doc.Pages.Add(new PageModel());
        var first = e.Doc.Pages[0];
        foreach (var t in first.Tiles) t.Slot = t.Slot == int.MaxValue ? t.Slot : t.Slot + block.Count;
        for (int i = 0; i < block.Count; i++) block[i].Slot = i;
        first.Tiles.InsertRange(0, block);
        e.Normalize();
    }
}
