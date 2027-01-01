using System.Text.Json;
using Arctolite.Core.Apps.Calendar;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// The last hundred steps, so ⌘Z takes them back. Own events are compared with the save before (only the changed ones
/// are kept); a change in the Mac's calendars knows itself how to undo it.
/// </summary>
public static class CalPast
{
    /// <param name="Events">Events that changed, as they were before and after (null: not there).</param>
    /// <param name="Calendars">Own calendars before and after, when they changed.</param>
    /// <param name="Turn">Does it (false) or takes it back (true) somewhere else; returns what went wrong.</param>
    public sealed record Step(Dictionary<string, (string? Was, string? Now)>? Events, (string Was, string Now)? Calendars, Func<bool, Task<string?>>? Turn = null) { public Step? Also { get; init; } }
    const int Most = 100;
    static Dictionary<string, string> _was = new(); static string _calendars = ""; static readonly List<Step> Done = [], Undone = [];

    static string Key(CalEvent e) => e.CalendarId + "|" + e.Uid + "|" + e.RecurrenceId?.Ticks;
    static string Text(CalEvent e) => JsonSerializer.Serialize(e);
    static string Own(CalendarData d) => JsonSerializer.Serialize(d.Calendars.Where(c => c.Kind == CalendarKind.Local).Select(c => new CalendarInfo { Id = c.Id, Name = c.Name, Color = c.Color }).ToList());
    static Dictionary<string, string> All(CalendarData d) { var all = new Dictionary<string, string>(); foreach (var e in d.Events) { var k = Key(e); for (int n = 2; !all.TryAdd(k, Text(e)); n++) k = Key(e) + "#" + n; } return all; }
    public static void Start(CalendarData d) { _was = All(d); _calendars = Own(d); Done.Clear(); Undone.Clear(); }

    /// <summary>What changed in the own events since the last save; null: nothing.</summary>
    public static Step? Note(CalendarData d)
    {
        var now = All(d); var changed = new Dictionary<string, (string?, string?)>(); foreach (var (k, t) in now) if (_was.GetValueOrDefault(k) is var o && o != t) changed[k] = (o, t); foreach (var (k, o) in _was) if (!now.ContainsKey(k)) changed[k] = (o, null);
        var own = Own(d); (string, string)? cals = own == _calendars ? null : (_calendars, own); _was = now; _calendars = own; return changed.Count == 0 && cals is null ? null : Add(new(changed, cals));
    }
    public static Step Add(Step s) { Done.Add(s); if (Done.Count > Most) Done.RemoveAt(0); Undone.Clear(); return s; }
    /// <summary>Two that belong together are one step.</summary>
    public static Step Join(Step first, Step then) { Done.Remove(first); Done.Remove(then); return Add(then with { Also = first }); }
    public static Step? Last => Done.LastOrDefault(); public static Step? Next => Undone.LastOrDefault();
    public static bool Has(Step s) => Done.Contains(s);

    /// <param name="back">Take it back; else do it again.</param>
    public static async Task<string?> Turn(CalendarData d, Step s, bool back)
    {
        for (var part = s; part is not null; part = part.Also)
        {
            if (part.Turn is { } turn && await turn(back) is { } why) return why;
            if (part.Calendars is { } c)
            {
                var want = JsonSerializer.Deserialize<List<CalendarInfo>>(back ? c.Was : c.Now)!; d.Calendars.RemoveAll(x => x.Kind == CalendarKind.Local && want.All(w => w.Id != x.Id));
                for (int i = 0; i < want.Count; i++) if (d.Calendars.FirstOrDefault(x => x.Id == want[i].Id) is { } had) (had.Name, had.Color) = (want[i].Name, want[i].Color); else d.Calendars.Insert(Math.Min(i, d.Calendars.Count), want[i]);
            }
            foreach (var (key, (was, now)) in part.Events ?? [])
            {
                var plain = key.Split('#')[0]; int at = d.Events.FindIndex(e => Key(e) == plain); if (at >= 0) d.Events.RemoveAt(at);
                if ((back ? was : now) is { } text && JsonSerializer.Deserialize<CalEvent>(text) is { } e) d.Events.Insert(at < 0 ? d.Events.Count : at, e);
            }
        }
        _was = All(d); _calendars = Own(d); (back ? Done : Undone).Remove(s); (back ? Undone : Done).Add(s); return null;
    }
}
