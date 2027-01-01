using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Cloud folders (OneDrive, Google Drive, Dropbox, iCloud…): each item gets a small sync badge — a cloud for
/// online-only, a tick for on this device, a solid tick for "always keep on this device", arrows while syncing. The
/// first guess comes from the file's attributes (free, already listed); the Windows cloud files API then says what's
/// still syncing, read in the background for the items on show.
/// </summary>
public sealed partial class FilePane
{
    /// <summary>The cloud folders on this PC (set by the window once they've been found).</summary>
    public static IReadOnlyList<CloudFolder> Clouds { get; set; } = Array.Empty<CloudFolder>();

    CloudFolder? _cloud;
    readonly Dictionary<string, TextBlock> _cloudBadges = new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? _cloudRun;
    static readonly SolidColorBrush Green = MakeBrush(0x30, 0xD1, 0x58);

    static SolidColorBrush MakeBrush(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    /// <summary>The cloud folder this tab is in (null outside one).</summary>
    public CloudFolder? Cloud => _cloud;

    void PrepareCloud()
    {
        _cloudRun?.Cancel();
        _cloudBadges.Clear();
        _cloud = IsHome || IsSearch || IsArchive || Clouds.Count == 0 ? null : CloudFolders.RootOf(Path, Clouds);
    }

    TextBlock? CloudBadge(FileItem item, double size)
    {
        if (_cloud is null || item.InArchive) return null;
        var t = Ui.Icon("", size, Theme.SubText);
        t.VerticalAlignment = VerticalAlignment.Center;
        PaintBadge(t, CloudFolders.StateOf(item.Attributes, true));
        _cloudBadges[item.Path] = t;
        return t;
    }

    static void PaintBadge(TextBlock t, CloudState s)
    {
        (t.Text, t.Foreground) = s switch
        {
            CloudState.OnlineOnly => ("", (Brush)Theme.SubText),
            CloudState.Available => ("", Green),
            CloudState.AlwaysAvailable => ("", Green),
            CloudState.Syncing => ("", (Brush)Theme.AccentBrush),
            CloudState.Excluded => ("", (Brush)Theme.SubText),
            _ => ("", (Brush)Theme.SubText),
        };
        t.ToolTip = CloudFolders.Label(s);
        System.Windows.Automation.AutomationProperties.SetName(t, CloudFolders.Label(s));
    }

    /// <summary>Asks the cloud files API about the items on show (in the background) and updates their badges.</summary>
    void StartCloudStatus()
    {
        if (_cloud is null || !_cloud.SupportsPin || _cloudBadges.Count == 0) return;
        var cts = _cloudRun = new CancellationTokenSource();
        var items = _shown.Take(Math.Min(_limit, 400)).Where(i => _cloudBadges.ContainsKey(i.Path)).Select(i => (i.Path, i.Attributes)).ToList();
        _ = Task.Run(() =>
        {
            var states = new List<(string path, CloudState state)>();
            foreach (var (p, attrs) in items)
            {
                if (cts.IsCancellationRequested) break;
                var info = CloudSync.PlaceholderInfo(p);
                if (info is null) continue;
                states.Add((p, CloudFolders.StateOf(attrs, true, info.Value.pin, info.Value.inSync)));
            }
            return states;
        }).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || t.Status != TaskStatus.RanToCompletion) return;
            foreach (var (p, s) in t.Result) if (_cloudBadges.TryGetValue(p, out var badge)) PaintBadge(badge, s);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
