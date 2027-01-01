using Arctolite.Core.Apps.Calendar;

namespace Arctolite.Core.Apps.Reminders;

/// <summary>A list of reminders with a colour and an icon.</summary>
public sealed class ReminderList
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Reminders";
    public string Color { get; set; } = "#007AFF";
    /// <summary>A Segoe Fluent Icons glyph.</summary>
    public string Icon { get; set; } = "";
    public int Order { get; set; }

    // The Mac app's additions (Windows keeps them in the file and otherwise leaves them alone).
    /// <summary>A heading the list stands under in the sidebar; null: none.</summary>
    public string? Group { get; set; }
    public List<ReminderSection>? Sections { get; set; }
    /// <summary>A smart list: what it shows is chosen by rules, it holds nothing itself.</summary>
    public SmartRules? Rules { get; set; }
    public ReminderSort Sort { get; set; }
}

/// <summary>A heading inside a list.</summary>
public sealed class ReminderSection { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } = ""; }
public enum ReminderSort { Manual, Due, Created, Priority, Title }
public enum DueRule { Any, None, Set, Overdue, Today, Tomorrow, NextDays }

/// <summary>What a smart list shows. Everything set has to be true, or with <see cref="AnyOf"/> one of it; tags likewise with <see cref="AnyTag"/>.</summary>
public sealed class SmartRules
{
    public bool AnyOf { get; set; }
    public List<string> Tags { get; set; } = new();
    public bool AnyTag { get; set; }
    public DueRule Due { get; set; }
    public int Days { get; set; } = 7;
    public bool Flagged { get; set; }
    public ReminderPriority Priority { get; set; }
    public List<string> Lists { get; set; } = new();
    public string Words { get; set; } = "";
    public bool Pictures { get; set; }

    /// <summary>Nothing is set, so it shows nothing.</summary>
    public bool Empty => Tags.Count == 0 && Due == DueRule.Any && !Flagged && Priority == ReminderPriority.None && Lists.Count == 0 && Words.Trim().Length == 0 && !Pictures;

    public bool Shows(Reminder r, DateTime now)
    {
        if (Empty) return false;
        var all = new List<bool>();
        if (Tags.Count > 0) all.Add(AnyTag ? Tags.Any(t => r.HasTag(t)) : Tags.All(t => r.HasTag(t)));
        if (Due != DueRule.Any)
            all.Add(Due switch
            {
                DueRule.None => r.Due is null,
                DueRule.Set => r.Due is not null,
                DueRule.Overdue => r.IsOverdue(now),
                DueRule.Today => r.Due is { } d && d.Date <= now.Date,
                DueRule.Tomorrow => r.Due is { } d && d.Date == now.Date.AddDays(1),
                _ => r.Due is { } d && d.Date <= now.Date.AddDays(Days),
            });
        if (Flagged) all.Add(r.Flagged);
        if (Priority != ReminderPriority.None) all.Add(r.Priority >= Priority);
        if (Lists.Count > 0) all.Add(Lists.Contains(r.ListId));
        if (Words.Trim() is { Length: > 0 } w) all.Add(r.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || r.Notes?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true);
        if (Pictures) all.Add(r.Pictures is { Count: > 0 });
        return AnyOf ? all.Any(x => x) : all.All(x => x);
    }
}

/// <summary>A list kept to be made again: its headings and reminders, without dates.</summary>
public sealed class ReminderTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ReminderList List { get; set; } = new();
    public List<Reminder> Items { get; set; } = new();
}

/// <summary>Priority like iOS: none, low (!), medium (!!), high (!!!).</summary>
public enum ReminderPriority { None, Low, Medium, High }

/// <summary>One reminder. <see cref="Due"/> is local time; without <see cref="HasTime"/> only its date counts.</summary>
public sealed class Reminder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ListId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Notes { get; set; }
    public string? Url { get; set; }
    public DateTime? Due { get; set; }
    public bool HasTime { get; set; }
    /// <summary>A repeat in RRULE form ("FREQ=WEEKLY").</summary>
    public string? RRule { get; set; }
    public ReminderPriority Priority { get; set; }
    public bool Flagged { get; set; }
    public bool Completed { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    /// <summary>Position in its list (drag to reorder).</summary>
    public double Order { get; set; }
    /// <summary>A subtask's parent reminder.</summary>
    public string? ParentId { get; set; }

    // The Mac app's additions (Windows keeps them in the file and otherwise leaves them alone).
    /// <summary>Also remind this many minutes before.</summary>
    public int? Early { get; set; }
    /// <summary>It repeats counted from when it was ticked off, not from its date ("every 3 days after the last time").</summary>
    public bool? FromDone { get; set; }
    public List<string>? Tags { get; set; }
    public string? SectionId { get; set; }
    /// <summary>File names in the app's Pictures folder.</summary>
    public List<string>? Pictures { get; set; }
    /// <summary>Its subtasks are folded away.</summary>
    public bool? Collapsed { get; set; }
    /// <summary>When something about it was last changed (UTC).</summary>
    public DateTime? Modified { get; set; }
    /// <summary>In Recently Deleted since then.</summary>
    public DateTime? DeletedAt { get; set; }
    public bool HasTag(string tag) => Tags?.Contains(tag, StringComparer.CurrentCultureIgnoreCase) == true;

    /// <summary>When a notification should appear: the due time, or 9:00 on the due day for date-only reminders.</summary>
    public DateTime? AlertTime => Due is { } d ? (HasTime ? d : d.Date.AddHours(9)) : null;

    public bool IsOverdue(DateTime now) => !Completed && Due is { } d && (HasTime ? d < now : d.Date < now.Date);
}

public sealed class RemindersData
{
    public List<ReminderList> Lists { get; set; } = new();
    public List<Reminder> Items { get; set; } = new();
    /// <summary>Recently deleted (the Mac app keeps them for 30 days).</summary>
    public List<Reminder>? Deleted { get; set; }
    public List<ReminderTemplate>? Templates { get; set; }
}

/// <summary>The built-in smart lists (like iOS).</summary>
public enum SmartList { Today, Scheduled, All, Flagged, Completed, Anytime, Deleted }

public static class ReminderLogic
{
    /// <summary>
    /// Ticks a reminder off. A repeating reminder with a due date moves on to its next date and stays open (the
    /// return value is true then); otherwise it's marked completed.
    /// </summary>
    public static bool Complete(Reminder r, DateTime now)
    {
        if (!r.Completed && r.Due is { } due && RecurrenceRule.Parse(r.RRule) is { } rule)
        {
            // Counted from the day it was done, at its usual time (from the very hour for one that repeats by the hour).
            if (r.FromDone == true) due = rule.Freq == Frequency.Hourly ? now : now.Date + (r.HasTime ? due.TimeOfDay : TimeSpan.Zero);
            var next = rule.Next(due, due);
            // An overdue repeat skips ahead to its first date from now on, rather than another date in the past.
            var floor = r.HasTime ? now : now.Date;
            if (next is { } n && n < floor) next = rule.Next(due, r.HasTime ? now : now.Date.AddTicks(-1)) ?? next;
            if (next is { } nd)
            {
                r.Due = nd;
                return true;
            }
        }
        r.Completed = true;
        r.CompletedAt = now;
        return false;
    }

    /// <summary>
    /// The next times a repeating reminder comes round if nobody ticks it off, after its due date (at most
    /// <paramref name="most"/>). It stays due on its date until then; these are only for telling again.
    /// </summary>
    /// <param name="allDay">When a reminder without a time is told about.</param>
    public static IEnumerable<DateTime> Again(Reminder r, DateTime now, int most, TimeSpan allDay = default)
    {
        if (r.Completed || r.Due is not { } due || RecurrenceRule.Parse(r.RRule) is not { } rule) yield break;
        var at = due; var from = r.HasTime ? now : now - allDay; if (from < due) from = due;
        for (int n = 0; n < most; n++)
        {
            if (rule.Next(due, n == 0 ? from : at) is not { } next || next <= at) yield break;
            at = next;
            yield return next;
        }
    }

    public static bool InSmartList(Reminder r, SmartList list, DateTime now) => list switch
    {
        SmartList.Today => !r.Completed && r.Due is { } d && d.Date <= now.Date,
        SmartList.Scheduled => !r.Completed && r.Due is not null,
        SmartList.All => !r.Completed,
        SmartList.Flagged => !r.Completed && r.Flagged,
        SmartList.Completed => r.Completed,
        SmartList.Anytime => !r.Completed && r.Due is null,
        _ => false,
    };

    /// <summary>"Today, 17:00", "Tomorrow", "Mon 8 Dec", "8 Dec 2027".</summary>
    public static string DueText(Reminder r, DateTime now, bool use24h = true)
    {
        if (r.Due is not { } d) return "";
        string day = d.Date == now.Date ? "Today" : d.Date == now.Date.AddDays(1) ? "Tomorrow" : d.Date == now.Date.AddDays(-1) ? "Yesterday"
            : Math.Abs((d.Date - now.Date).TotalDays) < 7 ? d.ToString("dddd", System.Globalization.CultureInfo.CurrentCulture)
            : d.Year == now.Year ? d.ToString("ddd d MMM", System.Globalization.CultureInfo.CurrentCulture)
            : d.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
        return r.HasTime ? day + ", " + d.ToString(use24h ? "HH:mm" : "h:mm tt", System.Globalization.CultureInfo.CurrentCulture) : day;
    }

    /// <summary>iCalendar priority (1 high, 5 medium, 9 low) to ours and back.</summary>
    public static ReminderPriority FromIcs(int p) => p switch { 0 => ReminderPriority.None, <= 4 => ReminderPriority.High, 5 => ReminderPriority.Medium, _ => ReminderPriority.Low };
    public static int ToIcs(ReminderPriority p) => p switch { ReminderPriority.High => 1, ReminderPriority.Medium => 5, ReminderPriority.Low => 9, _ => 0 };
}
