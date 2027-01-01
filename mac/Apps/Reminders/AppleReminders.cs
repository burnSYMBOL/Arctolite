using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>A list in Apple Reminders.</summary>
public sealed record AppleList(string Id, string Name, string Color, bool Writable = true);

/// <summary>A reminder in Apple Reminders, as far as macOS lets other apps see it (no flags, tags, sections, subtasks or pictures).</summary>
public sealed record AppleItem
{
    public string Id { get; init; } = ""; /// <summary>The same on every device; the other one can change when iCloud starts over.</summary>
    public string External { get; init; } = "";
    public string ListId { get; init; } = ""; public string Title { get; init; } = ""; public string? Notes { get; init; } public string? Url { get; init; }
    public DateTime? Due { get; init; } public bool HasTime { get; init; } public string? RRule { get; init; } public ReminderPriority Priority { get; init; }
    public bool Completed { get; init; } public DateTime? CompletedAt { get; init; } public DateTime Modified { get; init; }
    /// <summary>Only written: also remind this many minutes before.</summary>
    public int? Early { get; init; }
}
/// <param name="Items">What's open, what was completed lately, and those asked for by id.</param>
public sealed record AppleSnapshot(List<AppleList> Lists, List<AppleItem> Items);
[Flags] public enum AppleField { None = 0, Title = 1, Notes = 2, Url = 4, Due = 8, Repeat = 16, Priority = 32, Completed = 64, List = 128, Early = 256, All = 511 }

/// <summary>Apple Reminders, or a stand-in for it. Everything but <see cref="Allowed"/> may run off the UI thread; errors come as an <see cref="IOException"/> with words for the person.</summary>
public interface IAppleReminders
{
    Task<bool> Allowed(bool mayAsk);
    /// <summary>Null: can't be read now, so nothing may be concluded from it.</summary>
    Task<AppleSnapshot?> Read(DateTime completedSince, IReadOnlyCollection<(string Id, string External)> known);
    /// <summary>Changes only the fields named (all, for a new one: no Id), and returns it as Apple keeps it.</summary>
    AppleItem Save(AppleItem item, AppleField fields);
    void Delete(string id);
    AppleList AddList(string name, string color);
    void RenameList(string id, string name, string color);
    event Action? Changed;
}

/// <summary>The real one, through EventKit.</summary>
public sealed partial class AppleReminders : IAppleReminders
{
    public Task<bool> Allowed(bool mayAsk) => AppleTime.Allowed(AppleTime.Kind.Reminders, mayAsk);
    public event Action? Changed { add => AppleTime.Changed += value; remove => AppleTime.Changed -= value; }
    static nint Store => AppleTime.Store(); static nint S(string s) => Mac.S(s);

    static readonly Lock Gate = new(); static readonly Dictionary<long, TaskCompletionSource<List<AppleItem>?>> Waiting = []; static readonly nint[] Blocks = new nint[2];
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnFetched(nint block, nint all)
    {
        TaskCompletionSource<List<AppleItem>?>? t; lock (Gate) Waiting.Remove(Mac.BlockTag(block), out t); if (t is null) return;
        try { t.TrySetResult(all == 0 ? null : Mac.Pool(() => Mac.Each(all).Select(From).ToList())); } catch (Exception e) { Log.Warn("Apple Reminders: " + e.Message); t.TrySetResult(null); }
    }
    static unsafe Task<List<AppleItem>?> Fetch(int which, nint predicate)
    {
        var t = new TaskCompletionSource<List<AppleItem>?>(TaskCreationOptions.RunContinuationsAsynchronously); lock (Gate) Waiting[which] = t; if (Blocks[which] == 0) Blocks[which] = Mac.Block((nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnFetched, which);
        Mac.Send(Store, S("fetchRemindersMatchingPredicate:completion:"), predicate, Blocks[which]); return t.Task;
    }

    public async Task<AppleSnapshot?> Read(DateTime completedSince, IReadOnlyCollection<(string Id, string External)> known)
    {
        if (Mac.Quiet || AppleTime.Status(AppleTime.Kind.Reminders) != 3) return null;
        var lists = await Task.Run(() => Mac.Pool(() => Mac.Each(Mac.Send(Store, S("calendarsForEntityType:"), 1)).Select(c => new AppleList(AppleTime.Text(c, "calendarIdentifier") ?? "", AppleTime.Text(c, "title") ?? "Reminders", AppleTime.ColorOf(c), AppleTime.Yes(c, "allowsContentModifications"))).Where(l => l.Id != "").ToList()));
        if (lists.Count == 0) return null;
        var open = await Mac.Pool(() => Fetch(0, Mac.Send(Store, S("predicateForIncompleteRemindersWithDueDateStarting:ending:calendars:"), 0, 0, 0))); if (open is null) return null;
        var done = await Mac.Pool(() => Fetch(1, Mac.Send(Store, S("predicateForCompletedRemindersWithCompletionDateStarting:ending:calendars:"), AppleTime.Date(completedSince), 0, 0))); if (done is null) return null;
        var all = open.Concat(done).DistinctBy(i => i.Id).ToList(); var have = all.Select(i => i.Id).ToHashSet(); var ext = all.Select(i => i.External).ToHashSet();
        var others = await Task.Run(() => Mac.Pool(() => known.Where(k => !have.Contains(k.Id) && !ext.Contains(k.External)).Select(k => Find(k.Id, k.External)).Where(o => o != 0).Select(From).ToList())); all.AddRange(others); return new(lists, all);
    }
    static nint Find(string id, string external)
    {
        var o = Mac.Send(Store, S("calendarItemWithIdentifier:"), Mac.Str(id)); if (o == 0 && external != "") o = Mac.Each(Mac.Send(Store, S("calendarItemsWithExternalIdentifier:"), Mac.Str(external))).FirstOrDefault();
        return o != 0 && (byte)Mac.Send(o, S("isKindOfClass:"), Mac.C("EKReminder")) != 0 ? o : 0;
    }

    static AppleItem From(nint r)
    {
        var (due, time) = DueOf(Mac.Send(r, S("dueDateComponents"))); var at = Mac.Send(r, S("completionDate")); var mod = Mac.Send(r, S("lastModifiedDate"));
        return new AppleItem
        {
            Id = AppleTime.Text(r, "calendarItemIdentifier") ?? "", External = AppleTime.Text(r, "calendarItemExternalIdentifier") ?? "", ListId = AppleTime.Text(Mac.Send(r, S("calendar")), "calendarIdentifier") ?? "", Title = AppleTime.Text(r, "title") ?? "", Notes = AppleTime.Text(r, "notes"), Url = AppleTime.Url(r),
            Due = due, HasTime = time, RRule = AppleTime.RuleOf(r), Priority = ReminderLogic.FromIcs((int)Mac.Send(r, S("priority"))), Completed = AppleTime.Yes(r, "isCompleted"), CompletedAt = at == 0 ? null : AppleTime.Local(at), Modified = mod == 0 ? DateTime.MinValue : AppleTime.Local(mod),
        };
    }
    const long Undefined = long.MaxValue;
    static (DateTime?, bool) DueOf(nint c)
    {
        if (c == 0) return (null, false); long y = Mac.Send(c, S("year")), m = Mac.Send(c, S("month")), d = Mac.Send(c, S("day")), h = Mac.Send(c, S("hour")), n = Mac.Send(c, S("minute")); if (y is Undefined or < 1 or > 9998 || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth((int)y, (int)m)) return (null, false);
        var day = new DateTime((int)y, (int)m, (int)d, 0, 0, 0, DateTimeKind.Local); if (h == Undefined) return (day, false);
        // With a time zone it is a moment; without one, whatever the clock says here.
        if (Mac.Send(c, S("timeZone")) != 0) { var cal = Mac.Send(c, S("calendar")); if (cal == 0) cal = Mac.Send(Mac.C("NSCalendar"), S("calendarWithIdentifier:"), Mac.Str("gregorian")); if (cal != 0 && Mac.Send(cal, S("dateFromComponents:"), c) is var date and not 0) return (AppleTime.Local(date), true); }
        return (day.AddHours(h).AddMinutes(n == Undefined ? 0 : n), true);
    }
    static nint Components(DateTime d, bool time)
    {
        var c = Mac.Send(Mac.Send(Mac.Send(Mac.C("NSDateComponents"), S("alloc")), S("init")), S("autorelease")); Mac.Send(c, S("setCalendar:"), Mac.Send(Mac.C("NSCalendar"), S("calendarWithIdentifier:"), Mac.Str("gregorian"))); Mac.Send(c, S("setYear:"), d.Year); Mac.Send(c, S("setMonth:"), d.Month); Mac.Send(c, S("setDay:"), d.Day);
        if (time) { Mac.Send(c, S("setHour:"), d.Hour); Mac.Send(c, S("setMinute:"), d.Minute); Mac.Send(c, S("setSecond:"), 0); Mac.Send(c, S("setTimeZone:"), Mac.Send(Mac.C("NSTimeZone"), S("localTimeZone"))); } return c;
    }

    public unsafe AppleItem Save(AppleItem i, AppleField f) => Mac.Pool(() =>
    {
        nint r = i.Id == "" ? Mac.Send(Mac.C("EKReminder"), S("reminderWithEventStore:"), Store) : Find(i.Id, i.External); if (r == 0) throw new IOException("“" + i.Title + "” isn't in Apple Reminders any more."); bool Has(AppleField x) => (f & x) != 0;
        if (Has(AppleField.List)) { var list = Mac.Send(Store, S("calendarWithIdentifier:"), Mac.Str(i.ListId)); if (list == 0) throw new IOException("The list isn't in Apple Reminders any more."); Mac.Send(r, S("setCalendar:"), list); }
        if (Has(AppleField.Title)) AppleTime.SetText(r, "setTitle:", i.Title); if (Has(AppleField.Notes)) AppleTime.SetText(r, "setNotes:", i.Notes); if (Has(AppleField.Url)) AppleTime.SetUrl(r, i.Url); if (Has(AppleField.Priority)) Mac.Send(r, S("setPriority:"), ReminderLogic.ToIcs(i.Priority));
        if (Has(AppleField.Due) || Has(AppleField.Repeat)) { AppleTime.SetRule(r, null); Mac.Send(r, S("setDueDateComponents:"), i.Due is { } d ? Components(d, i.HasTime) : 0); if (i.Due is not null) AppleTime.SetRule(r, i.RRule); }
        if (Has(AppleField.Due) || Has(AppleField.Early))
        {
            // Apple's alerts at a time belong to the old date; those at a place stay.
            foreach (var a in Mac.Each(Mac.Send(r, S("alarms"))).ToList()) if (Mac.Send(a, S("structuredLocation")) == 0) Mac.Send(r, S("removeAlarm:"), a);
            if (i is { Due: { } t, HasTime: true }) foreach (var at in new[] { t, i.Early is > 0 and { } e ? t.AddMinutes(-e) : t }.Distinct()) Mac.Send(r, S("addAlarm:"), Mac.Send(Mac.C("EKAlarm"), S("alarmWithAbsoluteDate:"), AppleTime.Date(at)));
        }
        if (Has(AppleField.Completed)) { Mac.Send(r, S("setCompleted:"), i.Completed ? 1 : 0); if (i.Completed && i.CompletedAt is { } c) Mac.Send(r, S("setCompletionDate:"), AppleTime.Date(c)); }
        nint err = 0; if ((byte)Mac.Send(Store, S("saveReminder:commit:error:"), r, 1, (nint)(&err)) == 0) { var why = AppleTime.Error(err); Mac.Send(r, S("reset")); throw new IOException("Apple Reminders didn't take “" + i.Title + "”: " + why); }
        return From(r);
    });
    public unsafe void Delete(string id) => Mac.Pool(() => { var r = Find(id, ""); if (r == 0) return 0; nint err = 0; if ((byte)Mac.Send(Store, S("removeReminder:commit:error:"), r, 1, (nint)(&err)) == 0) throw new IOException("Apple Reminders didn't delete it: " + AppleTime.Error(err)); return 0; });
    public unsafe AppleList AddList(string name, string color) => Mac.Pool(() =>
    {
        var usual = Mac.Send(Store, S("defaultCalendarForNewReminders")); if (usual == 0) throw new IOException("Apple Reminders has no place for new lists."); var c = Mac.Send(Mac.C("EKCalendar"), S("calendarForEntityType:eventStore:"), 1, Store); Mac.Send(c, S("setTitle:"), Mac.Str(name)); Mac.Send(c, S("setSource:"), Mac.Send(usual, S("source"))); Mac.Send(c, S("setColor:"), AppleTime.ColorFrom(color));
        nint err = 0; if ((byte)Mac.Send(Store, S("saveCalendar:commit:error:"), c, 1, (nint)(&err)) == 0) throw new IOException("Apple Reminders didn't make the list: " + AppleTime.Error(err)); return new AppleList(AppleTime.Text(c, "calendarIdentifier") ?? "", name, color);
    });
    public unsafe void RenameList(string id, string name, string color) => Mac.Pool(() => { var c = Mac.Send(Store, S("calendarWithIdentifier:"), Mac.Str(id)); if (c == 0 || !AppleTime.Yes(c, "allowsContentModifications")) return 0; Mac.Send(c, S("setTitle:"), Mac.Str(name)); Mac.Send(c, S("setColor:"), AppleTime.ColorFrom(color)); nint err = 0; if ((byte)Mac.Send(Store, S("saveCalendar:commit:error:"), c, 1, (nint)(&err)) == 0) { var why = AppleTime.Error(err); Mac.Send(c, S("reset")); throw new IOException("Apple Reminders didn't rename the list: " + why); } return 0; });

    public static bool Check() => AppleTime.Check(("EKEventStore", "fetchRemindersMatchingPredicate:completion:"), ("EKEventStore", "predicateForIncompleteRemindersWithDueDateStarting:ending:calendars:"), ("EKEventStore", "predicateForCompletedRemindersWithCompletionDateStarting:ending:calendars:"), ("EKEventStore", "calendarItemWithIdentifier:"), ("EKEventStore", "calendarItemsWithExternalIdentifier:"), ("EKEventStore", "calendarWithIdentifier:"),
        ("EKEventStore", "saveReminder:commit:error:"), ("EKEventStore", "removeReminder:commit:error:"), ("EKEventStore", "saveCalendar:commit:error:"), ("EKEventStore", "defaultCalendarForNewReminders"), ("EKReminder", "+reminderWithEventStore:"), ("EKReminder", "dueDateComponents"), ("EKReminder", "setDueDateComponents:"), ("EKReminder", "setCompleted:"), ("EKReminder", "setCompletionDate:"), ("EKReminder", "priority"), ("EKReminder", "calendarItemIdentifier"), ("EKReminder", "calendarItemExternalIdentifier"), ("EKReminder", "lastModifiedDate"), ("EKReminder", "setRecurrenceRules:"), ("EKReminder", "addAlarm:"), ("EKReminder", "removeAlarm:"), ("EKReminder", "reset"), ("EKAlarm", "+alarmWithAbsoluteDate:"), ("EKAlarm", "structuredLocation"), ("EKCalendar", "+calendarForEntityType:eventStore:"), ("EKCalendar", "setSource:"), ("EKCalendar", "setColor:"))
        & Mac.Pool(() => { var t = new DateTime(2027, 3, 4, 17, 5, 0, DateTimeKind.Local); return DueOf(Components(t, true)) == (t, true) && DueOf(Components(t, false)) == (t.Date, false); });
}
