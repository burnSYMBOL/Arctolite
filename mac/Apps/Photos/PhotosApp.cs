using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Photos;

/// <summary>Everything Arctolite Photos saves (settings.json in its data folder).</summary>
public sealed class PhotosPrefs : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>Folders in the library besides Pictures.</summary>
    public List<string> Folders { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    /// <summary>Photos per row in the library (pinch to change).</summary>
    public int Columns { get; set; } = 5;
    /// <summary>Seconds per photo in a slideshow.</summary>
    public int SlideSeconds { get; set; } = 4;
    /// <summary>Comparing two photos: zooming or moving one does the same to the other.</summary>
    public bool CompareLinked { get; set; } = true;
    /// <summary>How the viewer (and slideshows) size a photo: fit, fill the screen, fit width or height, or 100%.</summary>
    public PhotoViewMode ViewMode { get; set; } = PhotoViewMode.Fit;
    /// <summary>Slideshow: photos melt into each other, in any order, with a sound file as music.</summary>
    public bool SlideFade { get; set; } = true; public bool SlideShuffle { get; set; } public string? SlideMusic { get; set; }
    /// <summary>The library's order: 0 by date (newest at the bottom), 1 newest at the top, 2 by name, 3 biggest file at the bottom, 4 most stars at the bottom.</summary>
    public int Sort { get; set; }
    /// <summary>Which photos the library shows: 0 all, 1 photos, 2 videos, 3 Live Photos, 4 edited, 5 not in an album of yours, 6 with stars, 7 three stars and more, 8 five stars.</summary>
    public int Filter { get; set; }
    /// <summary>The viewer shows small pictures of the photos around the open one.</summary>
    public bool Strip { get; set; } = true;
    /// <summary>Looks at the pictures (on this Mac) so they can be found by what is in them. Off until asked for.</summary>
    public bool LookInside { get; set; }
    /// <summary>The question about it was answered.</summary>
    public bool LookAsked { get; set; }
    /// <summary>Export: the last choices.</summary>
    public string ExportKind { get; set; } = ".jpg"; public int ExportSize { get; set; } public double ExportQuality { get; set; } = 90; public bool ExportNoPlace { get; set; }
    /// <summary>Importing: a folder for each month.</summary>
    public bool ImportMonths { get; set; } = true;
    /// <summary>Also show the originals inside Apple Photos' library. Only ever read: no Trash, no edits, no renaming in there.</summary>
    public bool ApplePhotos { get; set; }
}

public static class PhotosApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("photos");
    static readonly SharedFile<PhotosPrefs> File_ = new(Info, "settings.json", s => { s.Folders ??= new(); s.Favorites ??= new(); s.Columns = Math.Clamp(s.Columns, 2, 14); s.SlideSeconds = Math.Clamp(s.SlideSeconds, 2, 60); s.Sort = Math.Clamp(s.Sort, 0, 4); s.Filter = Math.Clamp(s.Filter, 0, 8); s.ExportKind ??= ".jpg"; s.ExportQuality = Math.Clamp(s.ExportQuality, 30, 100); });
    public static PhotosPrefs Settings => File_.Value;
    public static void Save() => File_.Save();

    /// <summary>The Pictures folder (the off-screen checks use a folder of their own).</summary>
    public static string Pictures { get; set; } = Storage.UserFolder("Pictures");
    public static string AppleLibrary => Path.Combine(Pictures, "Photos Library.photoslibrary");

    /// <summary>Another Arctolite app is on this Mac.</summary>
    public static bool Has(string key) => ArctoliteApps.Installed(key);

    /// <summary>Videos open in Arctolite Player when it's there, else in the Mac's usual player.</summary>
    public static void PlayVideo(string path) { if (Has("player")) ArctoliteApps.Open("player", path); else Mac.OpenFile(path); }
}
