namespace Arctolite.Core.Models;

/// <summary>A home-screen tile: either a single app or a folder of apps.</summary>
public sealed class TileModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Position within the page grid (row-major). In auto-align mode slots are always 0..n-1.</summary>
    public int Slot { get; set; }
    public string? AppId { get; set; }
    public FolderModel? Folder { get; set; }

    public bool IsFolder => Folder is not null;

    public static TileModel ForApp(string appId, int slot = 0) => new() { AppId = appId, Slot = slot };

    public TileModel DeepClone() => new()
    {
        Id = Id,
        Slot = Slot,
        AppId = AppId,
        Folder = Folder is null ? null : new FolderModel { Name = Folder.Name, Smart = Folder.Smart, Group = Folder.Group, AppIds = new List<string>(Folder.AppIds) },
    };

    public static TileModel ForSmartFolder(string kind, string name, int slot = 0) => new() { Slot = slot, Folder = new FolderModel { Name = name, Smart = kind } };
}

public sealed class FolderModel
{
    public string Name { get; set; } = "Folder";
    public List<string> AppIds { get; set; } = new();
    /// <summary>
    /// Smart folder kind (null for a normal folder). Smart folders fill themselves (recently added, most used, a
    /// category…): their contents are computed when shown and never stored, and apps can't be dropped into them.
    /// </summary>
    public string? Smart { get; set; }
    public bool IsSmart => !string.IsNullOrEmpty(Smart);
    /// <summary>
    /// The Arctolite app group ("media", "productivity"…) of a folder Arctolite made up to 3.3. Kept only so the 3.4
    /// migration (<see cref="Arctolite.Core.Layout.ArctoliteHome"/>) can tell those folders from yours and dissolve them.
    /// Null for every other folder (folders you make never get one).
    /// </summary>
    public string? Group { get; set; }
}

public sealed class PageModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public List<TileModel> Tiles { get; set; } = new();

    public PageModel DeepClone() => new() { Id = Id, Tiles = Tiles.Select(t => t.DeepClone()).ToList() };
}

public sealed class LayoutDoc
{
    public List<PageModel> Pages { get; set; } = new();

    /// <summary>The version of the Arctolite apps' arrangement on page 1 this layout has had (see <see cref="Arctolite.Core.Layout.ArctoliteHome"/>).</summary>
    public int HomeFolders { get; set; }
    /// <summary>Arctolite tiles (app ids) already placed on page 1 once: moving one elsewhere afterwards sticks.</summary>
    public List<string> FolderedApps { get; set; } = new();

    public LayoutDoc DeepClone() => new() { Pages = Pages.Select(p => p.DeepClone()).ToList(), HomeFolders = HomeFolders, FolderedApps = new List<string>(FolderedApps ?? new()) };

    public IEnumerable<string> AllAppIds() =>
        Pages.SelectMany(p => p.Tiles).SelectMany(t => t.IsFolder ? t.Folder!.AppIds : (IEnumerable<string>)new[] { t.AppId! });
}

/// <summary>Persisted layout file. Portrait is only used when the "separate portrait layout" option is on.</summary>
public sealed class LayoutStore
{
    public int Version { get; set; } = 1;
    /// <summary>Apps in the dock (shared by both orientations). An app can be in the dock and on a page.</summary>
    public List<string> Dock { get; set; } = new();
    /// <summary>The dock has been filled with starter apps once (so emptying it on purpose sticks).</summary>
    public bool DockSeeded { get; set; }
    /// <summary>3.8: the discovered apps the starter fill put in the dock (not ones you added), so they can follow your Home choice.</summary>
    public List<string> DockAutoAdded { get; set; } = new();
    /// <summary>3.8: a dock filled before this list existed was cleaned once for "only apps I add" (see <see cref="Arctolite.Core.Layout.DockSeeding"/>).</summary>
    public bool DockAdmissionMigrated { get; set; }
    /// <summary>A Downloads stack was offered once (removing it sticks).</summary>
    public bool DockStacksSeeded { get; set; }
    /// <summary>The Arctolite Browser shortcut was put on Home and in the dock once (removing it sticks).</summary>
    public bool BrowserSeeded { get; set; }
    /// <summary>The Arctolite apps already put on Home once (by key: "music", "notes"…): removing one keeps it removed.</summary>
    public List<string> SeededApps { get; set; } = new();
    /// <summary>Arctolite apps the person has chosen for or against in "Choose your apps" (by key). An app missing here
    /// (new in an update) is offered once instead of being added silently.</summary>
    public List<string> OfferedApps { get; set; } = new();
    /// <summary>Arctolite apps unticked in "Choose your apps": no Home tile, search entry or dock spot (still built in).</summary>
    public List<string> HiddenApps { get; set; } = new();
    public LayoutDoc Landscape { get; set; } = new();
    public LayoutDoc? Portrait { get; set; }

    /// <summary>The Home page that was showing when the launcher was last put away (it comes back there).</summary>
    public int ResumePage { get; set; }
    /// <summary>3.10: <see cref="ResumePage"/> uses the strip with the App Library last (remapped once from 3.8–3.9's
    /// library-after-page-1 order by <see cref="Arctolite.Core.Layout.LibraryPagePosition.RemapLegacyResume"/>).</summary>
    public bool ResumeLibraryLast { get; set; }
    /// <summary>The folder (tile id) that was open, or an app was opened from, when the launcher was put away; null when none.</summary>
    public string? ResumeFolder { get; set; }
    /// <summary>The page inside <see cref="ResumeFolder"/>.</summary>
    public int ResumeFolderPage { get; set; }
}

/// <summary>Where a tile lives: a top-level page slot, or a position inside a folder.</summary>
public readonly record struct TileLocation(int Page, string TileId);
