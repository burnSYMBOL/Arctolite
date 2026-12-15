using System.Text.Json.Nodes;

namespace Arctolite.Core.Persistence;

/// <summary>
/// Upgrades persisted JSON from older app versions before it is deserialised.
/// Each document carries a "Version" number; steps run in order from the stored version to the current one.
/// Files written by a newer Arctolite Launch are loaded best-effort (unknown fields are ignored) and never downgraded on disk
/// until the user changes something.
/// </summary>
public static class Migrations
{
    public delegate void Step(JsonObject doc);

    /// <summary>Settings migration steps, index = from-version. Version 1 is the first release, so there are none yet.</summary>
    static readonly Dictionary<int, Step> SettingsSteps = new();
    static readonly Dictionary<int, Step> LayoutSteps = new();
    static readonly Dictionary<int, Step> UserDataSteps = new();

    public static JsonNode MigrateSettings(JsonNode node) => Run(node, SettingsSteps, Settings.AppSettings.CurrentVersion);
    public static JsonNode MigrateLayout(JsonNode node) => Run(node, LayoutSteps, 1);
    public static JsonNode MigrateUserData(JsonNode node) => Run(node, UserDataSteps, 1);

    static JsonNode Run(JsonNode node, Dictionary<int, Step> steps, int current)
    {
        if (node is not JsonObject obj) return node;
        int version = 1;
        foreach (var key in new[] { "Version", "version" })
            if (obj.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<int>(out var n)) { version = n; break; }
        while (version < current)
        {
            if (steps.TryGetValue(version, out var step)) step(obj);
            version++;
        }
        if (version <= current) obj["Version"] = current;
        return obj;
    }
}
