using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Tutorial;

/// <summary>
/// What Home looked like before the interactive tutorial started: the settings (widgets and their looks included), the
/// home screen layout (pages, folders, dock) and the user data (icon choices, names). The tutorial's demos change the
/// real Home (a folder is made, a widget's colour changes…) and everything is put back from this when the tour ends,
/// however it ends. It's also written to a file while the tour runs, so a crash or a close mid-tour is put right on
/// the next start (see <see cref="TutorialRestore"/>).
/// </summary>
public sealed class TutorialSnapshot
{
    /// <summary>The file in the data folder while a tour is running (deleted once everything is put back).</summary>
    public const string FileName = "tutorial-in-progress.json";

    public int Version { get; set; } = 1;
    public DateTime TakenUtc { get; set; }
    /// <summary>The three parts as their own JSON (exactly as they're saved), so a later format change can't mix them up.</summary>
    public string Settings { get; set; } = "";
    public string Layout { get; set; } = "";
    public string User { get; set; } = "";

    public static TutorialSnapshot Take(AppSettings settings, LayoutStore layout, UserData user, DateTime nowUtc) => new()
    {
        TakenUtc = nowUtc,
        Settings = Json.Serialize(settings),
        Layout = Json.Serialize(layout),
        User = Json.Serialize(user),
    };

    public string ToJson() => Json.Serialize(this);

    /// <summary>A saved snapshot, or null when there's none or it's damaged (then nothing is restored).</summary>
    public static TutorialSnapshot? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var s = Json.Deserialize<TutorialSnapshot>(json);
            if (s is null || s.Version < 1 || string.IsNullOrWhiteSpace(s.Settings) || string.IsNullOrWhiteSpace(s.Layout) || string.IsNullOrWhiteSpace(s.User)) return null;
            // Every part must read back, or none is used.
            if (Json.Deserialize<AppSettings>(s.Settings) is null || Json.Deserialize<LayoutStore>(s.Layout) is null || Json.Deserialize<UserData>(s.User) is null) return null;
            return s;
        }
        catch { return null; }
    }
}

/// <summary>What to put back: a part is null when it's the same as before the tour (nothing to do there).</summary>
public sealed record TutorialRestorePlan(AppSettings? Settings, LayoutStore? Layout, UserData? User, IReadOnlyList<string> IconsChanged)
{
    public bool Any => Settings is not null || Layout is not null || User is not null;
    public static readonly TutorialRestorePlan Nothing = new(null, null, null, Array.Empty<string>());
}

/// <summary>
/// Putting Home back after the tutorial. Everything the tour (or the user, trying things during it) changed goes back,
/// except what isn't a customisation: one-time flags (the tour was offered, setup is done, the intro was seen), what
/// was typed in a sticky note, launch counts and recent searches. Those keep their current values.
/// </summary>
public static class TutorialRestore
{
    /// <summary>
    /// Whether a snapshot found at start-up belongs to the run that just ended. A different version having run since
    /// (an older copy that doesn't know the file, or a newer one after a downgrade) means it's stale: restoring it would
    /// roll back everything done in between, so it's set aside instead.
    /// </summary>
    public static bool IsFromLastRun(TutorialSnapshot snap, AppSettings current)
    {
        try
        {
            var before = Json.Deserialize<AppSettings>(snap.Settings);
            return before is not null && string.Equals(before.General.LastRunVersion, current.General.LastRunVersion, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    public static TutorialRestorePlan Plan(TutorialSnapshot snap, AppSettings settings, LayoutStore layout, UserData user)
    {
        AppSettings? s = null;
        LayoutStore? l = null;
        UserData? u = null;
        var icons = new List<string>();
        try
        {
            var before = Json.Deserialize<AppSettings>(snap.Settings);
            if (before is not null)
            {
                KeepSettings(before, settings);
                if (Json.Serialize(before) != Json.Serialize(settings)) s = before;
            }
        }
        catch { }
        try
        {
            var before = Json.Deserialize<LayoutStore>(snap.Layout);
            if (before is not null)
            {
                before.Landscape ??= new LayoutDoc();
                before.Dock ??= new();
                // Where you were (the page showing) isn't something the tour should put back.
                before.ResumePage = layout.ResumePage;
                before.ResumeLibraryLast = layout.ResumeLibraryLast;
                before.ResumeFolder = layout.ResumeFolder;
                before.ResumeFolderPage = layout.ResumeFolderPage;
                if (Json.Serialize(before) != Json.Serialize(layout)) l = before;
            }
        }
        catch { }
        try
        {
            var before = Json.Deserialize<UserData>(snap.User);
            if (before is not null)
            {
                before.Apps = new Dictionary<string, AppOverride>(before.Apps ?? new(), StringComparer.OrdinalIgnoreCase);
                before.CustomEntries ??= new(); before.PortableFolders ??= new();
                KeepUser(before, user);
                if (Json.Serialize(before) != Json.Serialize(user))
                {
                    u = before;
                    foreach (var id in before.Apps.Keys.Union(user.Apps.Keys, StringComparer.OrdinalIgnoreCase))
                    {
                        var a = before.Find(id);
                        var b = user.Find(id);
                        if (a?.CustomIconPath != b?.CustomIconPath || (a?.CustomIconAsIs ?? false) != (b?.CustomIconAsIs ?? false)) icons.Add(id);
                    }
                }
            }
        }
        catch { }
        return s is null && l is null && u is null ? TutorialRestorePlan.Nothing : new TutorialRestorePlan(s, l, u, icons);
    }

    /// <summary>One-time flags stay set and note text stays as typed (they aren't things the tour changed).</summary>
    static void KeepSettings(AppSettings before, AppSettings now)
    {
        var b = before.General;
        var n = now.General;
        b.FirstRunDone |= n.FirstRunDone;
        b.TutorialOffered |= n.TutorialOffered;
        b.IntroSeen |= n.IntroSeen;
        b.IntroOffered |= n.IntroOffered;
        b.PinPromptDone |= n.PinPromptDone;
        b.LastRunVersion = n.LastRunVersion;
        var nowItems = now.Widgets.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        foreach (var item in before.Widgets.Items)
            if (nowItems.TryGetValue(item.Id, out var cur) && cur.Kind == item.Kind) item.Text = cur.Text;
    }

    /// <summary>Launch counts, first/last seen and recent searches are history, not customisation: kept as they are now.</summary>
    static void KeepUser(UserData before, UserData now)
    {
        foreach (var (id, cur) in now.Apps)
        {
            var o = before.Find(id);
            if (o is null)
            {
                if (cur.LaunchCount == 0 && cur.LastLaunched is null && cur.FirstSeen is null) continue;
                o = before.Get(id);
            }
            o.LaunchCount = cur.LaunchCount;
            o.LastLaunched = cur.LastLaunched;
            o.FirstSeen = cur.FirstSeen;
        }
        before.RecentSearches = new List<string>(now.RecentSearches ?? new());
    }
}
