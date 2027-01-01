using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.Files;

/// <summary>Everything Arctolite Files saves: what the Windows app saves, and what only the Mac has.</summary>
public sealed class MacFilesSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public FilesSettings Files { get; set; } = new() { SmartFolders = SmartFolders.Defaults() };
    /// <summary>The user's own places in the side bar.</summary>
    public List<string> Pinned { get; set; } = [];
    /// <summary>Roomy rows (for fingers) in the list and column views.</summary>
    public bool Roomy { get; set; }
    /// <summary>Songs open in Arctolite Music when it's on this Mac; <see cref="OtherPlayer"/>: kinds the user gave to another app ("Always open with").</summary>
    public bool SongsInMusic { get; set; } = true; public List<string> OtherPlayer { get; set; } = [];
    /// <summary>Servers connected to before (addresses only).</summary>
    public List<SavedServer> Servers { get; set; } = [];
    /// <summary>Tags without a colour that are shown in the side bar.</summary>
    public List<string> OtherTags { get; set; } = [];
    /// <summary>The part of the window the left pane takes when there are two.</summary>
    public double Split { get; set; } = 0.5;
    /// <summary>Sorted by something the Windows app doesn't have (null: by <see cref="FilesSettings.Sort"/>); and the groups.</summary>
    public SortBy? MoreSort { get; set; } public GroupBy Group { get; set; }
    /// <summary>Date created and Date added always have a column in the list.</summary>
    public bool CreatedColumn { get; set; } public bool AddedColumn { get; set; }
    /// <summary>Folders that keep a look of their own, by path.</summary>
    public Dictionary<string, FolderLook> Looks { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public SortBy Sort { get => MoreSort ?? (SortBy)Files.Sort; set { MoreSort = value > SortBy.Type ? value : null; if (value <= SortBy.Type) Files.Sort = (FilesSort)value; } }
}

public static class FilesApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("files");
    static readonly SharedFile<MacFilesSettings> File_ = new(Info, "settings.json", s => { if (s.Files.TagNames.Count != 7) s.Files.TagNames = FilesSavedTab.DefaultTagNames.ToList(); s.Files.SmartFolders ??= SmartFolders.Defaults(); s.Files.TileSize = Math.Clamp(s.Files.TileSize, 96, 240); s.Split = Math.Clamp(s.Split, 0.2, 0.8); s.Looks ??= []; if (s.MoreSort is { } m && !Enum.IsDefined(m)) s.MoreSort = null; if (!Enum.IsDefined(s.Group)) s.Group = GroupBy.None; foreach (var k in s.Looks.Where(x => x.Value is null || !Enum.IsDefined(x.Value.View) || !Enum.IsDefined(x.Value.Sort) || !Enum.IsDefined(x.Value.Group)).Select(x => x.Key).ToList()) s.Looks.Remove(k); });
    public static MacFilesSettings Settings => File_.Value;
    public static void Save() => File_.Save();
    /// <summary>What was done, for undo, shared by all windows.</summary>
    public static History History { get; internal set; } = new();
}
