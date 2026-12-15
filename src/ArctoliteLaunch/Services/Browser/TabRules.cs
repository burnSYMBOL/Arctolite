using Arctolite.Core.Settings;

namespace Arctolite.Services.Browser;

/// <summary>When Arctolite Browser puts a tab to sleep or closes it on its own (Edge's sleeping tabs, Safari's "close tabs").</summary>
public static class TabRules
{
    public enum Rest { Awake, Suspend, Discard }

    /// <summary>
    /// What a background tab should be after <paramref name="idle"/> unused: frozen (still in memory, wakes instantly)
    /// after the chosen minutes, and unloaded (only its address, title and picture kept; reloads when opened) after three
    /// times as long. Playing tabs and private tabs (unloading would lose them) are never unloaded.
    /// </summary>
    public static Rest SleepState(TimeSpan idle, int sleepMinutes, bool playing, bool isPrivate, bool loading)
    {
        if (sleepMinutes <= 0 || playing || loading) return Rest.Awake;
        if (!isPrivate && idle >= TimeSpan.FromMinutes(sleepMinutes * 3.0)) return Rest.Discard;
        if (idle >= TimeSpan.FromMinutes(sleepMinutes)) return Rest.Suspend;
        return Rest.Awake;
    }

    /// <summary>How long an unused tab stays open, or null for "never closes".</summary>
    public static TimeSpan? KeepFor(CloseOldTabs setting) => setting switch
    {
        CloseOldTabs.AfterOneDay => TimeSpan.FromDays(1),
        CloseOldTabs.AfterOneWeek => TimeSpan.FromDays(7),
        CloseOldTabs.AfterOneMonth => TimeSpan.FromDays(30),
        _ => null,
    };

    /// <summary>A tab closes on its own when it's older than the setting allows (pinned tabs and the one showing never do).</summary>
    public static bool ShouldClose(DateTime lastUsed, DateTime now, CloseOldTabs setting, bool pinned, bool current) =>
        !pinned && !current && KeepFor(setting) is { } keep && now - lastUsed > keep;
}
