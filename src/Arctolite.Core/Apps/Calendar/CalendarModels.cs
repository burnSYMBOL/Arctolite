namespace Arctolite.Core.Apps.Calendar;

/// <summary>Where a calendar's events come from (Layer: computed Sky &amp; Earth layers such as holidays and moon phases; never saved).</summary>
public enum CalendarKind { Local, Subscription, Windows, Layer }

/// <summary>One calendar: a name, a colour and whether its events are shown.</summary>
public sealed class CalendarInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Calendar";
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; set; } = "#FF3B30";
    public bool Visible { get; set; } = true;
    public CalendarKind Kind { get; set; } = CalendarKind.Local;
    /// <summary>Subscriptions: the address (webcal:// is read as https://).</summary>
    public string? Url { get; set; }
    /// <summary>Subscriptions: how often to download it again, in minutes.</summary>
    public int RefreshMinutes { get; set; } = 60;
    public DateTime? LastRefreshUtc { get; set; }
    public string? LastError { get; set; }
    public string? ETag { get; set; }
    /// <summary>Subscriptions: show alerts from the feed (off by default, like iOS).</summary>
    public bool Alerts { get; set; }
    public bool ReadOnly => Kind != CalendarKind.Local;
}

/// <summary>
/// An event. <see cref="Start"/> and <see cref="End"/> are wall-clock times in <see cref="TimeZone"/>
/// (null: "floating", the same clock time wherever you are). All-day events use dates at midnight and an
/// exclusive end (a one-day event on the 4th ends on the 5th).
/// </summary>
public sealed class CalEvent
{
    public string Uid { get; set; } = Guid.NewGuid().ToString("N") + "@arctolite";
    public string CalendarId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public string? Url { get; set; }
    public bool AllDay { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string? TimeZone { get; set; }
    /// <summary>"FREQ=WEEKLY;BYDAY=MO" or null.</summary>
    public string? RRule { get; set; }
    /// <summary>Starts left out of the repeat (wall clock in <see cref="TimeZone"/>).</summary>
    public List<DateTime> ExDates { get; set; } = new();
    /// <summary>Extra starts added to the repeat.</summary>
    public List<DateTime> RDates { get; set; } = new();
    /// <summary>Set on a changed copy of one repeat: the original start it replaces (master's wall clock).</summary>
    public DateTime? RecurrenceId { get; set; }
    /// <summary>Alerts in minutes before the start (0 = at the time). All-day events: minutes before midnight (-540 = 9:00 that day).</summary>
    public List<int> Alerts { get; set; } = new();
    /// <summary>A colour for this event only (null: the calendar's colour).</summary>
    public string? Color { get; set; }
    public bool Tentative { get; set; }
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;

    public TimeSpan Duration => End > Start ? End - Start : AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
    public bool Repeats => !string.IsNullOrEmpty(RRule) || RDates.Count > 0;

    public CalEvent Clone()
    {
        var c = (CalEvent)MemberwiseClone();
        c.ExDates = new List<DateTime>(ExDates);
        c.RDates = new List<DateTime>(RDates);
        c.Alerts = new List<int>(Alerts);
        return c;
    }
}

/// <summary>One time an event happens, in the viewer's time zone.</summary>
public sealed record Occurrence(CalEvent Event, DateTime Start, DateTime End, DateTime OriginalStart)
{
    public bool AllDay => Event.AllDay;
    /// <summary>True when it touches the day (all-day events and those crossing midnight count on each day).</summary>
    public bool OnDay(DateTime day) => Start < day.Date.AddDays(1) && (End > day.Date || End == Start && Start.Date == day.Date);
}

/// <summary>Everything saved for the local calendars (subscriptions keep their downloaded file beside it).</summary>
public sealed class CalendarData
{
    public List<CalendarInfo> Calendars { get; set; } = new();
    public List<CalEvent> Events { get; set; } = new();
}
