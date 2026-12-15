using System.Text.Json;

namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// One-tap installs of AdGuard's official userscripts into Tampermonkey. Arctolite never runs these scripts itself:
/// it only makes sure Tampermonkey is there and on, then opens the script's official link so Tampermonkey shows its own
/// install page (the user confirms there). Only the URLs listed here are ever handed over this way.
/// </summary>
public static class TampermonkeyScripts
{
    /// <summary>Tampermonkey in the Chrome Web Store (also in <see cref="KnownExtensions.Suggested"/>).</summary>
    public const string TampermonkeyStoreId = "dhdgffkkebhmkfjojejmpbldmpobfkfo";

    public sealed record OfficialScript(string Name, string What, string InstallUrl);

    /// <summary>
    /// AdGuard's release-channel install links, as given in AdguardTeam/AdGuardExtra and AdguardTeam/PopupBlocker on
    /// GitHub and in each script's own @downloadURL (checked Dec 2026). The script updates itself from its @updateURL.
    /// </summary>
    public static readonly IReadOnlyList<OfficialScript> Official = new OfficialScript[]
    {
        new("AdGuard Extra", "Handles ad cases regular blocking rules can't (ad reinjection, anti-adblock)",
            "https://userscripts.adtidy.org/release/adguard-extra/1.0/adguard-extra.user.js"),
        new("AdGuard Popup Blocker", "Stops pop-up and pop-under windows",
            "https://userscripts.adtidy.org/release/popup-blocker/2.5/popupblocker.user.js"),
    };

    /// <summary>Exactly one of the official links (no look-alikes, no query strings).</summary>
    public static bool IsOfficial(string? url) => url is not null && Official.Any(s => string.Equals(s.InstallUrl, url, StringComparison.Ordinal));

    public enum Step { InstallTampermonkey, EnableTampermonkey, OpenScript }

    /// <summary>What to do before the script link can be handed to Tampermonkey.</summary>
    public static Step NextStep(bool tampermonkeyInstalled, bool tampermonkeyEnabled) =>
        !tampermonkeyInstalled ? Step.InstallTampermonkey : !tampermonkeyEnabled ? Step.EnableTampermonkey : Step.OpenScript;

    /// <summary>
    /// Tampermonkey among the installed extensions: by store id, engine id or name. Returns its index in the list, or -1.
    /// (Installed from the store without a manifest key, the engine gives it a different id from the store's.)
    /// </summary>
    public static int Find(IReadOnlyList<(string id, string name, string? storeId)> installed)
    {
        for (int i = 0; i < installed.Count; i++)
        {
            var (id, name, storeId) = installed[i];
            if (string.Equals(storeId, TampermonkeyStoreId, StringComparison.OrdinalIgnoreCase) || string.Equals(id, TampermonkeyStoreId, StringComparison.OrdinalIgnoreCase)) return i;
        }
        for (int i = 0; i < installed.Count; i++)
        {
            var n = new string((installed[i].name ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
            if (n is "tampermonkey" or "tampermonkeybeta") return i;
        }
        return -1;
    }

    /// <summary>Tampermonkey's install page (it opens ask.html in a new tab when it takes over a .user.js link).</summary>
    public static bool IsInstallPage(string? url, string engineId) =>
        url is not null && engineId.Length > 0
        && url.StartsWith($"chrome-extension://{engineId}/ask.html", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tampermonkey's dashboard, Utilities tab (it has "Import from URL"): the fallback when it doesn't take the link over.</summary>
    public static string UtilitiesPage(string engineId) => $"chrome-extension://{engineId}/options.html#nav=utils";

    /// <summary>
    /// Run (DevTools Runtime.evaluate, awaitPromise) on one of Tampermonkey's own pages: can it use chrome.userScripts?
    /// Chromium only exposes it once "Allow User Scripts" (138+) or Developer mode (older) is on.
    /// </summary>
    public const string ProbeExpression =
        "(async()=>{try{if(typeof chrome==='undefined'||!chrome.userScripts)return 'missing';await chrome.userScripts.getScripts();return 'ok'}catch(e){return 'blocked'}})()";

    public enum UserScriptsApi { Unknown, Available, Unavailable }

    /// <summary>Reads the Runtime.evaluate reply to <see cref="ProbeExpression"/>.</summary>
    public static UserScriptsApi ParseProbe(string? devToolsResultJson)
    {
        if (string.IsNullOrWhiteSpace(devToolsResultJson)) return UserScriptsApi.Unknown;
        try
        {
            using var doc = JsonDocument.Parse(devToolsResultJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || doc.RootElement.TryGetProperty("exceptionDetails", out _)) return UserScriptsApi.Unknown;
            if (!doc.RootElement.TryGetProperty("result", out var r) || r.ValueKind != JsonValueKind.Object
                || !r.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.String) return UserScriptsApi.Unknown;
            return v.GetString() switch
            {
                "ok" => UserScriptsApi.Available,
                "missing" or "blocked" => UserScriptsApi.Unavailable,
                _ => UserScriptsApi.Unknown,
            };
        }
        catch (JsonException) { return UserScriptsApi.Unknown; }
    }
}
