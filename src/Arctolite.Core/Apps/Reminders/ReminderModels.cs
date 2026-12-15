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

    /// <summary>When a notification should appear: the due time, or 9:00 on the due day for date-only reminders.</summary>
    public DateTime? AlertTime => Due is { } d ? (HasTime ? d : d.Date.AddHours(9)) : null;

    public bool IsOverdue(DateTime now) => !Completed && Due is { } d && (HasTime ? d < now : d.Date < now.Date);
}

public sealed class RemindersData
{
    public List<ReminderList> Lists { get; set; } = new();
    public List<Reminder> Items { get; set; } = new();
}

/// <summary>The built-in smart lists (like iOS).</summary>
public enum SmartList { Today, Scheduled, All, Flagged, Completed }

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

    public static bool InSmartList(Reminder r, SmartList list, DateTime now) => list switch
    {
        SmartList.Today => !r.Completed && r.Due is { } d && d.Date <= now.Date,
        SmartList.Scheduled => !r.Completed && r.Due is not null,
        SmartList.All => !r.Completed,
        SmartList.Flagged => !r.Completed && r.Flagged,
        SmartList.Completed => r.Completed,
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
