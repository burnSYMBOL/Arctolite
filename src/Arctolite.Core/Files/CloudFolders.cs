using System.Text.Json;

namespace Arctolite.Core.Files;

public enum CloudProvider { OneDrive, OneDriveWork, GoogleDrive, Dropbox, ICloud, Box, Other }

/// <summary>A synced cloud folder on this PC.</summary>
/// <param name="SupportsPin">
/// It's a Windows cloud-files sync root, so "Always keep on this device" / "Free up space" work (pin state).
/// </param>
public sealed record CloudFolder(string Name, string Path, CloudProvider Provider, bool SupportsPin);

/// <summary>A file's sync state, as Arctolite Files shows it.</summary>
public enum CloudState
{
    /// <summary>Not a cloud file (or not known).</summary>
    None,
    /// <summary>Only in the cloud: opening it downloads it.</summary>
    OnlineOnly,
    /// <summary>On this PC (it may be freed up when space runs low).</summary>
    Available,
    /// <summary>"Always keep on this device".</summary>
    AlwaysAvailable,
    /// <summary>Waiting to upload or download, or on its way.</summary>
    Syncing,
    /// <summary>Not synced (excluded by the provider).</summary>
    Excluded,
}

/// <summary>
/// Finding cloud folders (OneDrive, Google Drive, Dropbox, iCloud, Box…) and reading their files' sync state. The
/// Windows-only parts (registry, the cloud files API) live in the app; the decisions are here so they can be tested.
/// </summary>
public static class CloudFolders
{
    // File attributes of cloud-files placeholders (winnt.h).
    public const FileAttributes Offline = (FileAttributes)0x1000;
    public const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    public const FileAttributes Pinned = (FileAttributes)0x80000;
    public const FileAttributes Unpinned = (FileAttributes)0x100000;
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>
    /// The state from a file's attributes and (when read) the cloud files API's placeholder info:
    /// <paramref name="pinState"/> CF_PIN_STATE (0 unspecified, 1 pinned, 2 unpinned, 3 excluded, 4 inherit) and
    /// <paramref name="inSync"/> CF_IN_SYNC_STATE (0 not in sync, 1 in sync). Outside a cloud folder: None.
    /// </summary>
    public static CloudState StateOf(FileAttributes attrs, bool inCloudFolder, int? pinState = null, int? inSync = null)
    {
        if (!inCloudFolder) return CloudState.None;
        if (pinState == 3) return CloudState.Excluded;
        if (inSync == 0) return CloudState.Syncing;
        bool online = (attrs & (RecallOnDataAccess | RecallOnOpen | Offline)) != 0;
        bool pinned = (attrs & Pinned) != 0 || pinState == 1;
        if (pinned && !online) return CloudState.AlwaysAvailable;
        if (online) return pinned ? CloudState.Syncing /* pinned but not downloaded yet */ : CloudState.OnlineOnly;
        return CloudState.Available;
    }

    /// <summary>The attributes to set for "Always keep on this device" (true) or "Free up space" (false).</summary>
    public static FileAttributes WithPin(FileAttributes attrs, bool keep) =>
        keep ? (attrs & ~Unpinned) | Pinned : (attrs & ~Pinned) | Unpinned;

    public static string Label(CloudState s) => s switch
    {
        CloudState.OnlineOnly => "Online-only",
        CloudState.Available => "Available on this device",
        CloudState.AlwaysAvailable => "Always available on this device",
        CloudState.Syncing => "Syncing",
        CloudState.Excluded => "Not synced",
        _ => "",
    };

    /// <summary>The provider of a Windows sync root from its id ("OneDrive!S-1-5-21…!Personal|…", "GoogleDriveFS!…", "Dropbox!…").</summary>
    public static (CloudProvider provider, string name) FromSyncRootId(string id)
    {
        var head = id.Split('!')[0];
        var rest = id.Length > head.Length ? id[(head.Length + 1)..] : "";
        if (head.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
            return rest.Contains("!Business", StringComparison.OrdinalIgnoreCase) ? (CloudProvider.OneDriveWork, "OneDrive (work or school)") : (CloudProvider.OneDrive, "OneDrive");
        if (head.StartsWith("GoogleDrive", StringComparison.OrdinalIgnoreCase)) return (CloudProvider.GoogleDrive, "Google Drive");
        if (head.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase)) return (CloudProvider.Dropbox, "Dropbox");
        if (head.StartsWith("iCloud", StringComparison.OrdinalIgnoreCase)) return (CloudProvider.ICloud, "iCloud Drive");
        if (head.StartsWith("Box", StringComparison.OrdinalIgnoreCase)) return (CloudProvider.Box, "Box");
        return (CloudProvider.Other, head.Length > 0 ? head : "Cloud");
    }

    /// <summary>Dropbox's info.json: { "personal": { "path": … }, "business": { "path": … } }.</summary>
    public static List<CloudFolder> ParseDropboxInfo(string? json)
    {
        var list = new List<CloudFolder>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return list;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object || !p.Value.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String) continue;
                var name = p.Name == "business" ? "Dropbox (work)" : "Dropbox";
                if (path.GetString() is { Length: > 0 } s) list.Add(new CloudFolder(name, s, CloudProvider.Dropbox, false));
            }
        }
        catch (JsonException) { }
        return list;
    }

    /// <summary>
    /// One entry per folder (the same OneDrive can turn up from the registry, the environment and the sync roots):
    /// the first name wins, pin support if any source says so. Same-named entries get their folder name added.
    /// </summary>
    public static List<CloudFolder> Merge(IEnumerable<CloudFolder> found)
    {
        var byPath = new Dictionary<string, CloudFolder>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var f in found)
        {
            if (string.IsNullOrWhiteSpace(f.Path)) continue;
            var key = f.Path.TrimEnd('\\', '/');
            if (byPath.TryGetValue(key, out var have)) { if (f.SupportsPin && !have.SupportsPin) byPath[key] = have with { SupportsPin = true }; continue; }
            byPath[key] = f with { Path = key };
            order.Add(key);
        }
        var list = order.Select(k => byPath[k]).ToList();
        foreach (var group in list.GroupBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).ToList())
            foreach (var f in group)
            {
                int i = list.IndexOf(f);
                var leaf = f.Path.TrimEnd('\\', '/').Split('\\', '/')[^1];
                list[i] = f with { Name = $"{f.Name} · {(leaf.Length > 0 ? leaf : f.Path)}" };
            }
        return list;
    }

    /// <summary>The cloud folder a path is in (the deepest one), or null.</summary>
    public static CloudFolder? RootOf(string path, IReadOnlyList<CloudFolder> folders)
    {
        CloudFolder? best = null;
        foreach (var f in folders)
        {
            var root = f.Path.TrimEnd('\\', '/');
            bool inside = string.Equals(path.TrimEnd('\\', '/'), root, StringComparison.OrdinalIgnoreCase)
                || path.Length > root.Length && path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && path[root.Length] is '\\' or '/';
            if (inside && (best is null || root.Length > best.Path.Length)) best = f;
        }
        return best;
    }
}
