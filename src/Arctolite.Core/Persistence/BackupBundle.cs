using System.Text.Json;
using Arctolite.Core.Discovery;
using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Persistence;

/// <summary>A single-file export of everything the user configured.</summary>
public sealed class BackupBundle
{
    public const string FormatName = "ArctoliteBackup";

    public string Format { get; set; } = FormatName;
    public int FormatVersion { get; set; } = 1;
    public string AppVersion { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public AppSettings Settings { get; set; } = new();
    public LayoutStore Layout { get; set; } = new();
    public UserData UserData { get; set; } = new();

    public static string Export(AppSettings settings, LayoutStore layout, UserData data, string appVersion) =>
        Json.Serialize(new BackupBundle { AppVersion = appVersion, Settings = settings, Layout = layout, UserData = data });

    /// <summary>Parses and validates an imported backup. Invalid custom shortcuts are dropped, values are clamped.</summary>
    public static bool TryImport(string json, out BackupBundle? bundle, out string message)
    {
        bundle = null;
        message = "";
        if (json.Length > 20_000_000) { message = "That file is too large to be an Arctolite Launch backup."; return false; }
        try
        {
            bundle = Json.Deserialize<BackupBundle>(json);
        }
        catch (JsonException ex)
        {
            message = "That file is not a valid Arctolite Launch backup (" + ex.Message + ")";
            return false;
        }
        if (bundle is null || bundle.Format is not (FormatName or "LaunchGlassBackup")) { message = "That file is not an Arctolite Launch backup."; bundle = null; return false; }
        if (bundle.FormatVersion > 1) { message = "This backup was made by a newer version of Arctolite Launch."; bundle = null; return false; }

        bundle.Settings = SettingsSanitizer.Sanitize(bundle.Settings);
        bundle.UserData ??= new UserData();
        bundle.UserData.Apps = new Dictionary<string, AppOverride>(
            (bundle.UserData.Apps ?? new()).Where(kv => !string.IsNullOrEmpty(kv.Key) && kv.Value is not null),
            StringComparer.OrdinalIgnoreCase);
        int dropped = 0;
        var valid = new List<AppEntry>();
        foreach (var e in bundle.UserData.CustomEntries ?? new())
        {
            if (e is null) { dropped++; continue; }
            e.IsCustom = true;
            if (!e.Id.StartsWith("custom:", StringComparison.Ordinal)) e.Id = "custom:" + Guid.NewGuid().ToString("N");
            if (ShortcutValidator.TryValidate(e, out _)) valid.Add(e); else dropped++;
        }
        bundle.UserData.CustomEntries = valid;
        bundle.UserData.PortableFolders = (bundle.UserData.PortableFolders ?? new()).Where(p => !string.IsNullOrWhiteSpace(p) && !p.Any(char.IsControl)).ToList();
        bundle.UserData.RecentSearches = (bundle.UserData.RecentSearches ?? new()).Take(20).ToList();
        bundle.Layout ??= new LayoutStore();
        bundle.Layout.Landscape ??= new LayoutDoc();
        foreach (var o in bundle.UserData.Apps.Values)
        {
            o.Tags ??= new(); o.Aliases ??= new();
            if (o.CustomIconPath is { } ip && ip.Any(char.IsControl)) o.CustomIconPath = null;
        }
        // Normalising through the engine repairs duplicate or out-of-range tiles.
        int capacity = bundle.Settings.Layout.LandscapeRows * bundle.Settings.Layout.LandscapeColumns;
        bundle.Layout.Landscape = new LayoutEngine(bundle.Layout.Landscape, capacity, bundle.Settings.Layout.AutoAlign).Doc;
        if (bundle.Layout.Portrait is not null)
            bundle.Layout.Portrait = new LayoutEngine(bundle.Layout.Portrait, bundle.Settings.Layout.PortraitRows * bundle.Settings.Layout.PortraitColumns, bundle.Settings.Layout.AutoAlign).Doc;

        message = dropped > 0 ? $"Backup restored. {dropped} invalid shortcut(s) were skipped." : "Backup restored.";
        return true;
    }
}
