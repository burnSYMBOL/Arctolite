using System.IO;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

public static partial class CalendarApp
{
    // ───────── the Mac's own calendars ─────────

    static List<CalEvent> _macEvents = new();
    /// <summary>What happened when reading the Mac's own calendars ("" = not tried yet).</summary>
    public static string MacStatus { get; private set; } = "";
    static DispatcherTimer? _macSoon; static DateTime _macFrom, _macTo; static IMacEvents? _heard; static bool _macReading;

    /// <summary>
    /// Reads the calendars the Mac keeps (accounts in System Settings), each as a calendar of its own. macOS asks the
    /// person first (only when <paramref name="mayAsk"/>: they've just switched it on); what happened is in <see cref="MacStatus"/>.
    /// </summary>
    public static async Task<bool> LoadMacCalendars(bool mayAsk)
    {
        try
        {
            if (_macFrom == default) { _macFrom = DateTime.Today.AddYears(-1); _macTo = DateTime.Today.AddYears(2); }
            _macReading = true; List<MacCalendar>? found; try { found = await MacCalendars.Now.Read(_macFrom, _macTo, mayAsk); } finally { _macReading = false; }
            if (!Settings.MacCalendars) return false; // switched off meanwhile
            if (found is null) { MacStatus = "macOS doesn't allow it. Allow Arctolite Calendar in System Settings › Privacy & Security › Calendars (Full Access)."; Changed?.Invoke(); return false; }
            if (_heard != MacCalendars.Now) { if (_heard is not null) _heard.Changed -= MacChanged; _heard = MacCalendars.Now; _heard.Changed += MacChanged; }
            foreach (var m in found)
            {
                var id = "mac:" + m.Id;
                if (Data.Calendars.FirstOrDefault(c => c.Id == id) is { } had) { if (had.Url == had.Color) had.Color = m.Color; }
                else Data.Calendars.Add(had = new CalendarInfo { Id = id, Kind = CalendarKind.Windows, Color = m.Color });
                had.Name = m.Name;
                had.Url = m.Color; // (its own colour on the Mac: followed until another is chosen here)
                had.Writable = m.Writable;
                foreach (var e in m.Events) e.CalendarId = id;
            }
            Data.Calendars.RemoveAll(c => c.Kind == CalendarKind.Windows && found.All(m => "mac:" + m.Id != c.Id));
            Accounts = found.ToDictionary(m => "mac:" + m.Id, m => m.Account);
            _macEvents = found.SelectMany(m => m.Events).ToList();
            MacStatus = $"{found.Count} calendar{(found.Count == 1 ? "" : "s")}, {_macEvents.Count} event{(_macEvents.Count == 1 ? "" : "s")} from the Mac";
            Save();
            return true;
        }
        catch (Exception ex)
        {
            MacStatus = "Couldn't read the Mac's calendars (" + ex.GetType().Name + ")";
            Log.Warn("Mac calendars: " + ex.GetType().Name);
            Changed?.Invoke();
            return false;
        }
    }
    /// <summary>Whose calendars they are ("iCloud"), by calendar id.</summary>
    public static Dictionary<string, string> Accounts { get; private set; } = new();

    /// <summary>A view shows days that weren't read: reads further, once.</summary>
    static void NeedMac(DateTime from, DateTime to)
    {
        if (!Settings.MacCalendars || _macReading || _macFrom == default || from >= _macFrom && to <= _macTo || from.Year < 1970 || to.Year > 2200) return;
        if (from < _macFrom) _macFrom = from.AddMonths(-6); if (to > _macTo) _macTo = to.AddMonths(6); _macReading = true;
        Dispatcher.UIThread.Post(() => _ = LoadMacCalendars(mayAsk: false));
    }

    /// <summary>macOS says something changed in them (often many times in a row): read again a moment later.</summary>
    static void MacChanged()
    {
        if (!Settings.MacCalendars || Window is null) return;
        if (_macSoon is null) { _macSoon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _macSoon.Tick += (_, _) => { _macSoon!.Stop(); _ = LoadMacCalendars(mayAsk: false); }; }
        _macSoon.Stop();
        _macSoon.Start();
    }

    /// <summary>Switches them on (macOS may ask) or off (they're forgotten here; the Mac's calendars stay as they are).</summary>
    public static async Task<bool> SetMacCalendars(bool on)
    {
        Settings.MacCalendars = on;
        SaveSettings();
        if (on) return await LoadMacCalendars(mayAsk: true);
        _macEvents = new();
        MacStatus = "";
        Data.Calendars.RemoveAll(c => c.Kind == CalendarKind.Windows);
        Save();
        return true;
    }

    // ───────── one way for all calendars ─────────

    static bool IsMac(string calendarId) => calendarId.StartsWith("mac:", StringComparison.Ordinal);
    /// <summary>Whether a change has to say how much of a series it means.</summary>
    public static bool InSeries(CalEvent e) => e.SeriesRule is not null || e.RecurrenceId is not null || (Master(e) ?? e).Repeats;
    public static string? RuleOf(CalEvent e) => e.SeriesRule ?? (Master(e) ?? e).RRule;
    /// <summary>May be changed: in a calendar that takes changes, and still there.</summary>
    public static bool CanChange(CalEvent e) => Calendar(e.CalendarId) is { ReadOnly: false } && (IsMac(e.CalendarId) ? _macEvents.Contains(e) : Data.Events.Contains(e));

    /// <summary>A copy of an occurrence to edit, on the event's own clock.</summary>
    public static CalEvent Editable(Occurrence o)
    {
        var c = o.Event.Clone(); c.Start = o.Start; c.End = o.End;
        if (!c.AllDay && TimeZoneMap.Find(c.TimeZone) is { } tz) { c.Start = TimeZoneMap.Convert(o.Start, TimeZoneInfo.Local, tz); c.End = TimeZoneMap.Convert(o.End, TimeZoneInfo.Local, tz); }
        c.RRule = RuleOf(o.Event); return c;
    }

    /// <summary>What went wrong, in words; null: done.</summary>
    static async Task<string?> OnMac(Action act)
    {
        string? why = null;
        try { await Task.Run(act); } catch (IOException e) { why = e.Message; } catch (Exception e) { Log.Error("Mac calendars", e); why = "The Mac's calendars didn't answer as expected."; }
        await LoadMacCalendars(mayAsk: false); return why;
    }

    /// <summary>Saves an edited copy, wherever it belongs. Null: done; else why not (nothing was changed then).</summary>
    public static async Task<string?> Put(CalEvent edited, Occurrence? occ, EditScope scope)
    {
        bool toMac = IsMac(edited.CalendarId), fromMac = occ is not null && IsMac(occ.Event.CalendarId);
        if (!toMac && !fromMac) { SaveEvent(edited, occ, scope); return null; }
        if (toMac && !AppleTime.Fits(edited.RRule)) return "The Mac's calendars can't keep this kind of repeat. Choose another one, or one of your own calendars.";
        if (occ is null) return await AddToMac(edited);
        if (toMac && fromMac)
        {
            var before = Editable(occ); var (id, start) = MacCalendars.Parts(occ.Event.Uid) ?? default; if (id is null) return "This event can't be changed here.";
            if (await OnMac(() => MacCalendars.Now.Change(id, start, before, edited, scope)) is { } why) return why;
            var moved = start + (MacCalendars.Here(edited, edited.Start) - MacCalendars.Here(before, before.Start));
            LastStep = CalPast.Add(new(null, null, async back => { var (a, b, at) = back ? (edited, before, moved) : (before, edited, start); return await OnMac(() => MacCalendars.Now.Change(FindId(id, at) ?? id, at, a, b, scope)); }));
            return null;
        }
        // From one's own calendars to the Mac's, or back: added there first, then taken away here.
        if (InSeries(occ.Event)) return "A repeating event can't move between the Mac's calendars and your own. Duplicate it into the other calendar instead.";
        if (toMac) { var had = occ.Event; edited.Travel = null; edited.Files = null; if (await AddToMac(edited) is { } no) return no; var added = LastStep; Data.Events.Remove(had); Save(); if (LastStep is { } gone && added is not null) LastStep = CalPast.Join(added, gone); return null; }
        var (mid, mstart) = MacCalendars.Parts(occ.Event.Uid) ?? default; if (mid is null) return "This event can't be moved.";
        var copy = edited.Clone(); copy.Uid = Guid.NewGuid().ToString("N") + "@arctolite"; copy.SeriesRule = null; SaveEvent(copy, null, EditScope.AllEvents); var here = LastStep;
        if (await OnMac(() => MacCalendars.Now.Delete(mid, mstart, EditScope.AllEvents)) is { } stays) { if (here is not null) await Undo(here); return stays; }
        var was = Editable(occ); var took = CalPast.Add(new(null, null, back => back ? Again(was) : TakeAway(was))); LastStep = here is null ? took : CalPast.Join(here, took); return null;
    }

    static async Task<string?> AddToMac(CalEvent e)
    {
        string id = ""; var calendar = e.CalendarId["mac:".Length..]; if (await OnMac(() => id = MacCalendars.Now.Add(e, calendar)) is { } why) return why; var start = MacCalendars.Here(e, e.Start);
        LastStep = CalPast.Add(new(null, null, back => back ? OnMac(() => MacCalendars.Now.Delete(id, start, EditScope.AllEvents)) : OnMac(() => id = MacCalendars.Now.Add(e, calendar)))); return null;
    }
    static Task<string?> Again(CalEvent e) => OnMac(() => MacCalendars.Now.Add(e, e.CalendarId["mac:".Length..]));
    static Task<string?> TakeAway(CalEvent e) { var start = MacCalendars.Here(e, e.Start); var now = _macEvents.FirstOrDefault(x => x.CalendarId == e.CalendarId && x.Title == e.Title && MacCalendars.Here(x, x.Start) == start); return now is null ? Task.FromResult<string?>("It isn't there any more.") : OnMac(() => MacCalendars.Now.Delete(MacCalendars.Parts(now.Uid)!.Value.Id, start, EditScope.AllEvents)); }
    /// <summary>A changed series may have got a new id: the one there now at that time.</summary>
    static string? FindId(string id, DateTime at) => _macEvents.Any(e => MacCalendars.Parts(e.Uid) is { } p && p.Id == id && p.Start == at) ? id : _macEvents.Select(e => MacCalendars.Parts(e.Uid)).FirstOrDefault(p => p is { } x && x.Start == at && x.Id.Split('/')[0].Split(':')[^1] == id.Split('/')[0].Split(':')[^1])?.Id;

    /// <summary>Deletes, wherever it is. Null: done; else why not.</summary>
    public static async Task<string?> Remove(Occurrence occ, EditScope scope)
    {
        if (!IsMac(occ.Event.CalendarId)) { DeleteEvent(occ, scope); return null; }
        var (id, start) = MacCalendars.Parts(occ.Event.Uid) ?? default; if (id is null) return "This event can't be deleted here.";
        var was = Editable(occ); bool series = InSeries(occ.Event); if (scope == EditScope.ThisEvent) was.RRule = null;
        // All of a series comes back from its first time on.
        if (series && scope == EditScope.AllEvents && _macEvents.Where(e => MacCalendars.Parts(e.Uid)?.Id == id).MinBy(e => e.Start) is { } first) { var rule = was.RRule; was = first.Clone(); was.RRule = rule; }
        if (await OnMac(() => MacCalendars.Now.Delete(id, start, scope)) is { } why) return why;
        LastStep = CalPast.Add(new(null, null, back => back ? Again(was) : TakeAway(was))); return null;
    }

    // ───────── undo ─────────

    public static CalPast.Step? LastStep { get; private set; }
    /// <summary>Takes the last step back (or the one given). Null: done; "" nothing to do; else why not.</summary>
    public static async Task<string?> Undo(CalPast.Step? which = null) { var s = which ?? CalPast.Last; if (s is null || !CalPast.Has(s)) return ""; var why = await CalPast.Turn(Data, s, back: true); if (why is null) Quietly(); return why; }
    public static async Task<string?> Redo() { if (CalPast.Next is not { } s) return ""; var why = await CalPast.Turn(Data, s, back: false); if (why is null) Quietly(); return why; }
    static void Quietly() { DataFile.Save(); RescheduleAlerts(); CalendarStay.Update(); Changed?.Invoke(); }
}
