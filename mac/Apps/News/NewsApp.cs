using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>Arctolite News: an Inoreader-style reader for RSS, Atom and JSON feeds.</summary>
public static class NewsApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("news");

    /// <summary>"5m", "3h", "Yesterday", "Mon", "4 Dec".</summary>
    internal static string Ago(DateTimeOffset when)
    {
        var d = DateTimeOffset.Now - when;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h";
        var local = when.LocalDateTime;
        if (local.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        if (d.TotalDays < 7) return local.ToString("ddd");
        return local.Year == DateTime.Now.Year ? local.ToString("d MMM") : local.ToString("d MMM yyyy");
    }
}

/// <summary>Arctolite News's settings.</summary>
public sealed class NewsSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>Compact list instead of magazine cards.</summary>
    public bool Compact { get; set; }
    /// <summary>The open story beside the list, when the window is wide enough.</summary>
    public bool Beside { get; set; }
    /// <summary>Card size when not a list: 1 Small, 2 Medium, 3 Large, 4 Extra large (0: not chosen, Medium). See CardSizes.</summary>
    public int CardSize { get; set; }
    /// <summary>Stories you scroll past are marked read.</summary>
    public bool MarkReadOnScroll { get; set; }
    /// <summary>Opening a story marks it read.</summary>
    public bool MarkReadOnOpen { get; set; } = true;
    /// <summary>Clicking a story opens its page in your browser instead of the reader here.</summary>
    public bool OpenInBrowser { get; set; }
    /// <summary>Check for new stories when News opens.</summary>
    public bool RefreshAtStart { get; set; } = true;
    /// <summary>The interval before 1.2, when "never" was simply how News came: kept only when one was chosen.</summary>
    public int RefreshMinutes { get; set; }
    /// <summary>Refresh every N minutes while the window can be seen (0: only when you ask; null: not chosen, every half hour).</summary>
    public int? CheckEvery { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int Every => CheckEvery ?? (RefreshMinutes > 0 ? RefreshMinutes : 30);
    /// <summary>Keep refreshing every N minutes when the window is hidden or minimised too.</summary>
    public bool RefreshHidden { get; set; }
    /// <summary>A notification when a refresh found new stories while you were in another app.</summary>
    public bool Notify { get; set; }
    /// <summary>Reader text size (points).</summary>
    public double FontSize { get; set; } = 18;
    /// <summary>Reader font: 0 the system's, 1 serif, 2 monospaced.</summary>
    public int Font { get; set; }
    /// <summary>The colours stories are read in: 0 the window's, 1 white, 2 paper, 3 grey, 4 black.</summary>
    public int Page { get; set; }
    /// <summary>Space between lines: 0 tight, 1 normal, 2 wide.</summary>
    public int Lines { get; set; } = 1;
    /// <summary>How wide the text runs: 0 narrow, 1 normal, 2 wide.</summary>
    public int Width { get; set; } = 1;
    /// <summary>How many stories are unread, on News' icon in the Dock.</summary>
    public bool DockCount { get; set; }
    /// <summary>Feeds that never send notifications.</summary>
    public List<string> Quiet { get; set; } = new();
    /// <summary>How fast episodes play, and where you stopped in each (story, seconds).</summary>
    public double SoundSpeed { get; set; } = 1;
    public Dictionary<string, double> HeardTo { get; set; } = new();
    /// <summary>The folder that keeps your Macs the same (null: no sync).</summary>
    public string? SyncFolder { get; set; }
    /// <summary>Oldest first in lists.</summary>
    public bool OldestFirst { get; set; }
    /// <summary>Hide stories you've read in feed and folder lists.</summary>
    public bool UnreadOnly { get; set; }
    public List<NewsRule> Rules { get; set; } = new();
    /// <summary>Folders that are folded shut in the sidebar.</summary>
    public List<string> Collapsed { get; set; } = new();
    /// <summary>Folders you made that don't have feeds yet (so they don't vanish).</summary>
    public List<string> Folders { get; set; } = new();
}
