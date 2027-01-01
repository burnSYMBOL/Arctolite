using System.Globalization;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>The menu bar item, the shortcut for the entry bar, the Dock badge, and the turn of the day.</summary>
static class Stay
{
    static RemindersSettings S => RemindersApp.Settings; static DispatcherTimer? _midnight; static string? _keys;
    /// <summary>Why the shortcut doesn't work now; null: it does, or it's off.</summary>
    public static string? Trouble { get; private set; }
    public static KeyCombo Keys => new(S.QuickKey, S.QuickMods);
    public static string KeyLabel => QuickKeys.Label(Keys, S.QuickKeyName);

    public static void Wire(RemindersWindow w) { Linger.Wire(w, () => S.MenuBar, Update); TakeKeys(true); Update(); }
    public static void TakeKeys(bool again = false)
    {
        var want = S.QuickEntry ? KeyLabel : null; if (want == _keys && !again) return; _keys = want; Trouble = null;
        if (want is null) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, () => { if (!QuickBar.Dismiss()) Entry(); })) Trouble = $"{want} is taken by another app. Choose other keys.";
    }

    /// <summary>Brings the menu bar item and the badge in line; also called whenever something changes.</summary>
    public static void Update()
    {
        int n = RemindersApp.DueToday; Front.Badge(S.Badge && n > 0 ? n.ToString(CultureInfo.CurrentCulture) : null); Midnight();
        if (!S.MenuBar) { if (StatusItem.Shown) StatusItem.Remove(); return; }
        var now = DateTime.Now; var due = RemindersApp.Data.Items.Where(r => r.ParentId is null && ReminderLogic.InSmartList(r, SmartList.Today, now)).OrderBy(r => r.HasTime ? r.Due : r.Due!.Value.Date.AddDays(1)).ToList();
        var items = new List<BarItem> { new("New Reminder…" + (S.QuickEntry && Trouble is null ? "   " + KeyLabel : ""), Entry), new("-") };
        if (due.Count == 0) items.Add(new("Nothing due today")); foreach (var r in due.Take(8)) items.Add(new((r.HasTime ? (r.Due!.Value.Date < now.Date ? "Overdue" : TimeKit.Time(r.Due.Value)) + "  " : "") + Short(r.Title), () => { Linger.Show(); RemindersApp.Window?.Reveal(r.Id); }));
        if (due.Count > 8) items.Add(new($"{due.Count - 8} more…", () => { Linger.Show(); RemindersApp.Window?.ShowToday(); })); items.Add(new("-")); items.Add(new("Open Reminders", Linger.Show)); StatusItem.Set("checklist", n > 0 ? n.ToString(CultureInfo.CurrentCulture) : null, items);
    }
    static string Short(string t) => t.Length > 48 ? t[..46].TrimEnd() + "…" : t;

    /// <summary>One look at the start of the next day (other reminders are due then), instead of asking again and again.</summary>
    static void Midnight()
    {
        if (MacApp.Headless) return; if (_midnight is null) { _midnight = new DispatcherTimer(); _midnight.Tick += (_, _) => { _midnight.Stop(); RemindersApp.Refreshed(); }; }
        _midnight.Stop(); _midnight.Interval = DateTime.Today.AddDays(1).AddSeconds(3) - DateTime.Now; _midnight.Start();
    }

    /// <summary>The entry bar over whatever is in front.</summary>
    public static void Entry() => QuickBar.Open(S.Look, "checklist", "New reminder", t => Adding.Say(Adding.Read(t)), t =>
    {
        var r = Adding.Add(Adding.Read(t), RemindersApp.DefaultList.Id, null, null); return "Added to " + RemindersApp.List(r.ListId)?.Name + (r.Due is null ? "" : " · " + ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h));
    });
}

/// <summary>From a typed line to a reminder: the window's box and the entry bar do the same.</summary>
static class Adding
{
    public static QuickWordsResult Read(string text) => QuickWords.Parse(text, DateTime.Now, RemindersApp.Lists.Select(l => l.Name));
    /// <summary>What was understood, in words; null when it's only a title.</summary>
    public static string? Say(QuickWordsResult p)
    {
        if (!p.FoundAnything) return null; var parts = new List<string> { "“" + p.Title + "”" };
        if (p.Due is { } d) parts.Add(ReminderLogic.DueText(new Reminder { Due = d, HasTime = p.HasTime }, DateTime.Now, TimeKit.Use24h)); if (p.RRule is { } rr) parts.Add(RepeatPicker.Describe(rr, p.Due ?? DateTime.Today)); if (p.Early is { } e) parts.Add("reminds " + QuickWords.EarlyText(e));
        if (p.Base.Priority > 0) parts.Add(p.Base.Priority + " priority"); if (p.Base.Flagged) parts.Add("Flagged"); if (p.List is { } l) parts.Add("in " + l); if (p.Tags.Count > 0) parts.Add(string.Join(" ", p.Tags.Select(t => "#" + t))); return string.Join("  ·  ", parts);
    }
    public static Reminder Add(QuickWordsResult p, string listId, string? section, Action<Reminder>? more, bool save = true)
    {
        if (p.List is { } named && RemindersApp.Lists.FirstOrDefault(l => l.Name == named) is { } own) { if (own.Id != listId) section = null; listId = own.Id; }
        var r = new Reminder { Title = p.Title, ListId = listId, SectionId = section, Due = p.Due, HasTime = p.HasTime, RRule = p.RRule, Priority = p.Base.Priority, Flagged = p.Base.Flagged, Early = p.Early, Tags = p.Tags.Count > 0 ? [.. p.Tags] : null, Order = RemindersApp.NextOrder(listId) };
        more?.Invoke(r); RemindersApp.Data.Items.Add(r); if (save) RemindersApp.Save(); return r;
    }
}
