using System.Globalization;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>A list kept in both places.</summary>
public sealed class AppleListPair { public string Ours { get; set; } = ""; public string Apple { get; set; } = ""; public string Name { get; set; } = ""; public string Color { get; set; } = ""; }
/// <summary>A reminder kept in both places, and how each side was when they last agreed.</summary>
public sealed class ApplePair { public string Ours { get; set; } = ""; public string Apple { get; set; } = ""; public string External { get; set; } = ""; public string[] WasOurs { get; set; } = []; public string[] WasApple { get; set; } = []; }
/// <summary>Changed in both places: the newer one was taken, this is the other.</summary>
public sealed class AppleKept { public string Ours { get; set; } = ""; public string Title { get; set; } = ""; public AppleField Field { get; set; } public string Value { get; set; } = ""; public bool FromApple { get; set; } public DateTime At { get; set; } = DateTime.Now; }
public sealed class AppleState
{
    public bool On { get; set; }
    public List<AppleListPair> Lists { get; set; } = new();
    public List<ApplePair> Pairs { get; set; } = new();
    public List<AppleKept> Kept { get; set; } = new();
    /// <summary>Apple Reminders tells about the shared ones, so nothing rings twice.</summary>
    public bool AppleTells { get; set; } = true;
    public DateTime? Last { get; set; }
    /// <summary>When reminders deleted in Apple Reminders were last deleted here without asking.</summary>
    public List<DateTime> Deleted { get; set; } = new();
}
public enum AppleAnswer { Later, Delete, Keep }
/// <param name="InApple">They were deleted in Apple Reminders (and are still here); otherwise the other way round.</param>
/// <param name="List">A whole list is gone; null: single reminders.</param>
public sealed record AppleQuestion(bool InApple, string? List, List<string> Titles, List<string> Pairs);

/// <summary>
/// Keeps chosen lists the same here and in Apple Reminders. What changed is worked out for each part of a reminder
/// against how both sides were when they last agreed; only that is written. If the same part changed on both sides the
/// newer one is taken and the other kept in <see cref="AppleState.Kept"/>. Deletions of more than a few are never
/// applied without asking, and what goes from here goes to Recently Deleted.
/// </summary>
public static class AppleSync
{
    public const int Few = 5;
    static SharedFile<AppleState> _file = new(RemindersApp.Info, "apple.json");
    public static AppleState State => _file.Value;
    /// <summary>The real one, or the checks' own.</summary>
    public static IAppleReminders Store { get; set; } = new AppleReminders();
    /// <summary>What went wrong last time, in words; null: all well.</summary>
    public static string? Trouble { get; private set; }
    public static AppleQuestion? Question { get; private set; }
    static bool _busy, _again, _listening; static readonly Debouncer Soon = new(TimeSpan.FromSeconds(1.5)); static readonly Dictionary<string, AppleAnswer> Answers = new();
    internal static void Forget() { _file = new(RemindersApp.Info, "apple.json"); Trouble = null; Question = null; Answers.Clear(); }
    public static bool Shared(string listId) => State.On && State.Lists.Any(l => l.Ours == listId);
    /// <summary>Apple Reminders tells about this one, so this app doesn't.</summary>
    public static bool TellsInstead(Reminder r) => State is { On: true, AppleTells: true } && r.ParentId is null && State.Pairs.Any(p => p.Ours == r.Id);
    public static void Save() => _file.Save();

    /// <summary>Once at the start, and after connecting.</summary>
    public static void Wire() { if (!State.On || _listening) return; _listening = true; Store.Changed += Later; }
    public static void Later() { if (State.On) Soon.Run(() => _ = Run()); }

    public static void Disconnect() { State.On = false; State.Lists.Clear(); State.Pairs.Clear(); State.Deleted.Clear(); Question = null; Trouble = null; if (_listening) { Store.Changed -= Later; _listening = false; } Soon.Cancel(); Save(); RemindersApp.Refreshed(); }

    /// <param name="apple">Lists of Apple Reminders to have here.</param><param name="own">Lists from here to have in Apple Reminders too.</param>
    public static async Task Connect(IReadOnlyList<AppleList> apple, IReadOnlyList<ReminderList> own)
    {
        var s = State; foreach (var gone in s.Lists.Where(l => apple.All(a => a.Id != l.Apple) && own.All(o => o.Id != l.Ours)).ToList()) Unshare(gone);
        foreach (var a in apple.Where(a => s.Lists.All(l => l.Apple != a.Id)))
        {
            var ours = RemindersApp.Data.Lists.FirstOrDefault(l => l.Rules is null && l.Name.Equals(a.Name, StringComparison.CurrentCultureIgnoreCase) && s.Lists.All(p => p.Ours != l.Id));
            if (ours is null) { ours = new ReminderList { Name = a.Name, Color = a.Color, Icon = "\uEA37", Order = RemindersApp.Data.Lists.Select(l => l.Order).DefaultIfEmpty(-1).Max() + 1 }; RemindersApp.Data.Lists.Add(ours); }
            s.Lists.Add(new() { Ours = ours.Id, Apple = a.Id, Name = ours.Name, Color = ours.Color });
        }
        foreach (var l in own.Where(o => s.Lists.All(p => p.Ours != o.Id)))
            try { var made = await Task.Run(() => Store.AddList(l.Name, l.Color)); s.Lists.Add(new() { Ours = l.Id, Apple = made.Id, Name = l.Name, Color = l.Color }); } catch (IOException e) { Trouble = e.Message; }
        s.On = s.Lists.Count > 0; Save(); RemindersApp.Save(own: false); if (!s.On) { Disconnect(); return; } Wire(); await Run();
    }
    /// <summary>The list stays in both places, each for itself.</summary>
    static void Unshare(AppleListPair l) { State.Lists.Remove(l); var ids = RemindersApp.Data.Items.Where(r => r.ListId == l.Ours).Select(r => r.Id).ToHashSet(); State.Pairs.RemoveAll(p => ids.Contains(p.Ours)); }

    /// <summary>The person decided about <see cref="Question"/>.</summary>
    public static Task Answer(AppleAnswer a) { if (Question is { } q) { if (a != AppleAnswer.Later) foreach (var p in q.Pairs) Answers[p] = a; Question = null; } return a == AppleAnswer.Later ? Task.CompletedTask : Run(); }

    // ───────── what is compared: one text for each part ─────────

    static readonly AppleField[] Fields = [AppleField.Title, AppleField.Notes, AppleField.Url, AppleField.Due, AppleField.Repeat, AppleField.Priority, AppleField.Completed, AppleField.List, AppleField.Early];
    static string Due(DateTime? d, bool time) => d is not { } t ? "" : t.ToString(time ? "yyyy-MM-ddTHH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Rule(string? r) { if (RecurrenceRule.Parse(r) is not { } x) return ""; x.WeekStart = DayOfWeek.Monday; return x.ToString(); }
    static string[] Of(Reminder r) => [r.Title.Trim(), r.Notes?.Trim() ?? "", r.Url?.Trim() ?? "", Due(r.Due, r.HasTime), Rule(r.RRule), r.Priority == 0 ? "" : r.Priority.ToString(), r.Completed ? "1" : "", State.Lists.FirstOrDefault(l => l.Ours == r.ListId)?.Apple ?? "", r.HasTime && r.Early is > 0 and { } e ? e.ToString(CultureInfo.InvariantCulture) : ""];
    static string[] Of(AppleItem r) => [r.Title.Trim(), r.Notes?.Trim() ?? "", r.Url?.Trim() ?? "", Due(r.Due, r.HasTime), Rule(r.RRule), r.Priority == 0 ? "" : r.Priority.ToString(), r.Completed ? "1" : "", r.ListId, ""];
    static void Put(Reminder r, AppleField f, string v)
    {
        switch (f)
        {
            case AppleField.Title: r.Title = v; break; case AppleField.Notes: r.Notes = v == "" ? null : v; break; case AppleField.Url: r.Url = v == "" ? null : v; break; case AppleField.Repeat: r.RRule = v == "" ? null : v; break;
            case AppleField.Due: r.HasTime = v.Contains('T'); r.Due = v == "" ? null : DateTime.Parse(v, CultureInfo.InvariantCulture); break; case AppleField.Priority: r.Priority = v == "" ? 0 : Enum.Parse<ReminderPriority>(v); break;
            case AppleField.Completed: r.Completed = v == "1"; r.CompletedAt = r.Completed ? r.CompletedAt ?? DateTime.Now : null; break;
            case AppleField.List: if (State.Lists.FirstOrDefault(l => l.Apple == v) is { } l) { if (r.ListId != l.Ours) { r.ListId = l.Ours; r.SectionId = null; r.Order = RemindersApp.NextOrder(l.Ours); foreach (var sub in RemindersApp.Data.Items.Where(x => x.ParentId == r.Id)) sub.ListId = l.Ours; } } break;
        }
    }
    static AppleItem ToApple(Reminder r, ApplePair? p) => new() { Id = p?.Apple ?? "", External = p?.External ?? "", ListId = State.Lists.First(l => l.Ours == r.ListId).Apple, Title = r.Title.Trim(), Notes = r.Notes, Url = r.Url, Due = r.Due, HasTime = r.HasTime, RRule = r.Due is null ? null : r.RRule, Priority = r.Priority, Completed = r.Completed, CompletedAt = r.CompletedAt, Early = r.HasTime ? r.Early : null };
    public static string FieldName(AppleField f) => f switch { AppleField.Url => "Link", AppleField.Due => "Date", _ => f.ToString() };
    /// <summary>A kept value in words.</summary>
    public static string Say(AppleKept k) => k.Value == "" ? "(nothing)" : k.Field switch { AppleField.Due => ReminderLogic.DueText(new Reminder { Due = DateTime.Parse(k.Value, CultureInfo.InvariantCulture), HasTime = k.Value.Contains('T') }, DateTime.Now, TimeKit.Use24h), AppleField.Repeat => RepeatPicker.Describe(k.Value, DateTime.Today), AppleField.Completed => "completed", AppleField.List => State.Lists.FirstOrDefault(l => l.Apple == k.Value)?.Name ?? "another list", _ => k.Value };
    public static void UseKept(AppleKept k) { if (RemindersApp.Data.Items.FirstOrDefault(r => r.Id == k.Ours) is { } r) { Put(r, k.Field, k.Value); State.Kept.Remove(k); Save(); RemindersApp.Save(); } else { State.Kept.Remove(k); Save(); } }

    // ───────── one round ─────────

    sealed record Write(string Ours, AppleItem Item, AppleField Fields, string[] Was, ApplePair? Pair);

    public static async Task Run()
    {
        if (!State.On) return; if (_busy) { _again = true; return; } _busy = true;
        try { do { _again = false; await Round(); } while (_again && State.On); }
        catch (IOException e) { Trouble = e.Message; }
        finally { _busy = false; }
        Save(); RemindersApp.Refreshed();
    }

    static async Task Round()
    {
        var s = State; var known = s.Pairs.Select(p => (p.Apple, p.External)).ToList();
        if (await Store.Read(DateTime.Now.AddDays(-30), known) is not { } snap) { Trouble = "Apple Reminders can't be read. Check System Settings › Privacy & Security › Reminders."; return; }
        if (!s.On) return; Trouble = null; var data = RemindersApp.Data; bool changed = false;
        var byId = snap.Items.ToDictionary(i => i.Id); var byExternal = snap.Items.Where(i => i.External != "").GroupBy(i => i.External).ToDictionary(g => g.Key, g => g.First());
        List<(ApplePair P, string Title)> goneThere = [], goneHere = []; var renames = new List<(string, string, string)>(); AppleQuestion? ask = null;

        // Lists: a new name or colour goes across; a missing one is asked about.
        foreach (var l in s.Lists.ToList())
        {
            var a = snap.Lists.FirstOrDefault(x => x.Id == l.Apple); var o = data.Lists.FirstOrDefault(x => x.Id == l.Ours);
            if (a is null || o is null)
            {
                bool inApple = a is null; var ids = data.Items.Where(r => r.ListId == l.Ours).Select(r => r.Id).ToHashSet(); var titles = inApple ? data.Items.Where(r => r.ListId == l.Ours && r.ParentId is null).Select(r => r.Title).ToList() : snap.Items.Where(i => i.ListId == l.Apple).Select(i => i.Title).ToList();
                var key = "list:" + l.Apple; Answers.TryGetValue(key, out var answer);
                if (titles.Count == 0 || answer == AppleAnswer.Keep) { Unshare(l); s.Pairs.RemoveAll(p => byId.TryGetValue(p.Apple, out var i) && i.ListId == l.Apple); Answers.Remove(key); continue; } // each keeps what it has
                if (answer == AppleAnswer.Delete)
                {
                    if (inApple) { foreach (var r in data.Items.Where(r => ids.Contains(r.Id)).ToList()) RemindersApp.Bin(r); data.Items.RemoveAll(r => ids.Contains(r.Id)); if (o is not null && data.Lists.Count(x => x.Rules is null) > 1) data.Lists.Remove(o); s.Pairs.RemoveAll(p => ids.Contains(p.Ours)); changed = true; }
                    else { var there = snap.Items.Where(i => i.ListId == l.Apple).Select(i => i.Id).ToList(); await Task.Run(() => { foreach (var i in there) Store.Delete(i); }); s.Pairs.RemoveAll(p => there.Contains(p.Apple)); }
                    s.Lists.Remove(l); Answers.Remove(key); continue;
                }
                ask ??= new(inApple, o?.Name ?? l.Name, titles, [key]); continue;
            }
            if (a.Name != l.Name && o.Name == l.Name) { o.Name = a.Name; changed = true; } else if (o.Name != l.Name) renames.Add((a.Id, o.Name, o.Color)); if (a.Color != l.Color && o.Color == l.Color) { o.Color = a.Color; changed = true; } else if (o.Color != l.Color && !renames.Any(r => r.Item1 == a.Id)) renames.Add((a.Id, o.Name, o.Color));
            l.Name = o.Name; l.Color = o.Color;
        }
        var paused = ask?.List is null ? [] : s.Lists.Where(l => snap.Lists.All(a => a.Id != l.Apple) || data.Lists.All(o => o.Id != l.Ours)).ToList(); bool Paused(string? ours, string? apple) => paused.Any(l => l.Ours == ours || l.Apple == apple);

        var writes = new List<Write>(); var taken = new HashSet<string>(); var items = data.Items.ToDictionary(r => r.Id);
        void Merge(Reminder r, AppleItem a, ApplePair p)
        {
            var mine = Of(r); var theirs = Of(a); var write = AppleField.None; bool took = false;
            for (int n = 0; n < Fields.Length; n++)
            {
                bool m = mine[n] != (n < p.WasOurs.Length ? p.WasOurs[n] : ""), t = theirs[n] != (n < p.WasApple.Length ? p.WasApple[n] : ""); if (Fields[n] == AppleField.Early) { if (m) write |= AppleField.Early; continue; }
                if (mine[n] == theirs[n] || !m && !t) continue;
                if (m && t)
                {
                    bool mineNewer = (r.Modified ?? DateTime.MinValue) >= (a.Modified == DateTime.MinValue ? DateTime.MinValue : a.Modified.ToUniversalTime());
                    s.Kept.Insert(0, new() { Ours = r.Id, Title = r.Title, Field = Fields[n], Value = mineNewer ? theirs[n] : mine[n], FromApple = mineNewer }); if (s.Kept.Count > 200) s.Kept.RemoveAt(200); if (mineNewer) write |= Fields[n]; else { Put(r, Fields[n], theirs[n]); took = true; }
                }
                else if (m) write |= Fields[n]; else { Put(r, Fields[n], theirs[n]); took = true; }
            }
            if (took) { changed = true; if (r.RRule is not null && r.Due is null) r.RRule = null; } var now = Of(r); if (write == AppleField.None) { p.WasOurs = now; p.WasApple = theirs; } else writes.Add(new(r.Id, ToApple(r, p), write, now, p));
        }

        foreach (var p in s.Pairs.ToList())
        {
            items.TryGetValue(p.Ours, out var r); var a = byId.GetValueOrDefault(p.Apple) ?? (p.External != "" ? byExternal.GetValueOrDefault(p.External) : null); if (a is not null) { p.Apple = a.Id; p.External = a.External; taken.Add(a.Id); }
            if (Paused(r?.ListId, a?.ListId)) continue;
            if (r is null && a is null) { s.Pairs.Remove(p); continue; } if (r is null) { goneHere.Add((p, a!.Title)); continue; } if (a is null) { goneThere.Add((p, r.Title)); continue; }
            if (!Shared(r.ListId)) { goneHere.Add((p, r.Title)); continue; } // moved to a list that is only here
            if (s.Lists.All(l => l.Apple != a.ListId)) { goneThere.Add((p, r.Title)); continue; } // moved to one of Apple's that isn't shared
            if (!AppleTime.Fits(r.RRule)) continue; Merge(r, a, p);
        }

        // Deletions: a few follow, more are asked about.
        s.Deleted.RemoveAll(d => d < DateTime.Now.AddMinutes(-10)); var deletes = new List<ApplePair>();
        void Gone(List<(ApplePair P, string Title)> gone, bool inApple)
        {
            foreach (var (p, _) in gone.ToList()) if (Answers.Remove(p.Ours, out var said)) { gone.RemoveAll(g => g.P == p); if (said == AppleAnswer.Delete) Do(p); else Undo(p); }
            if (gone.Count == 0) return; if (gone.Count + (inApple ? s.Deleted.Count : 0) > Few) { ask ??= new(inApple, null, gone.Select(g => g.Title).ToList(), gone.Select(g => g.P.Ours).ToList()); return; }
            foreach (var (p, _) in gone) { Do(p); if (inApple) s.Deleted.Add(DateTime.Now); }
            void Do(ApplePair p) { if (!inApple) { deletes.Add(p); return; } foreach (var r in data.Items.Where(r => r.Id == p.Ours || r.ParentId == p.Ours).ToList()) { data.Items.Remove(r); RemindersApp.Bin(r); } items.Remove(p.Ours); s.Pairs.Remove(p); changed = true; }
            void Undo(ApplePair p) { s.Pairs.Remove(p); taken.Remove(p.Apple); } // what is left of it counts as new, and comes back on the other side
        }
        Gone(goneThere, true); Gone(goneHere, false);
        var asked = ask is { List: null } q ? q.Pairs.ToHashSet() : []; var waiting = s.Pairs.Where(p => asked.Contains(p.Ours) || deletes.Contains(p)).Select(p => p.Apple).ToHashSet(); foreach (var g in goneHere.Concat(goneThere)) waiting.Add(g.P.Apple);

        // New ones: the same title and date in a shared list is the same reminder.
        var paired = s.Pairs.Select(p => p.Ours).ToHashSet();
        foreach (var a in snap.Items.Where(a => !taken.Contains(a.Id) && !waiting.Contains(a.Id) && s.Lists.Any(l => l.Apple == a.ListId) && !Paused(null, a.ListId)))
        {
            var list = s.Lists.First(l => l.Apple == a.ListId).Ours; var same = data.Items.FirstOrDefault(r => r.ListId == list && r.ParentId is null && !paired.Contains(r.Id) && r.Title.Trim() == a.Title.Trim() && r.Completed == a.Completed && Due(r.Due, r.HasTime) == Due(a.Due, a.HasTime));
            if (same is null && a.Completed && a.CompletedAt < DateTime.Now.AddDays(-30)) continue;
            if (same is null) { same = new Reminder { ListId = list, Title = a.Title, Order = RemindersApp.NextOrder(list), CompletedAt = a.CompletedAt, Created = a.Modified == DateTime.MinValue ? DateTime.Now : a.Modified }; data.Items.Add(same); items[same.Id] = same; changed = true; }
            var p = new ApplePair { Ours = same.Id, Apple = a.Id, External = a.External }; s.Pairs.Add(p); paired.Add(same.Id); Merge(same, a, p);
        }
        foreach (var r in data.Items.Where(r => !paired.Contains(r.Id) && r.ParentId is null && Shared(r.ListId) && !Paused(r.ListId, null) && r.Title.Trim().Length > 0 && AppleTime.Fits(r.RRule) && !(r.Completed && r.CompletedAt < DateTime.Now.AddDays(-30)))) writes.Add(new(r.Id, ToApple(r, null), AppleField.All, Of(r), null));

        if (changed) { RemindersApp.Save(own: false, sync: false); } Save(); // what came from Apple is safe before anything is written there
        if (writes.Count + deletes.Count + renames.Count > 0)
        {
            var failed = new List<string>(); var saved = await Task.Run(() =>
            {
                var ok = new List<(Write W, AppleItem Now)>(); foreach (var (id, name, color) in renames) Try(() => Store.RenameList(id, name, color)); foreach (var w in writes) Try(() => ok.Add((w, Store.Save(w.Item, w.Fields)))); foreach (var p in deletes) Try(() => { Store.Delete(p.Apple); lock (failed) { p.Apple = ""; } }); return ok;
                void Try(Action a) { try { a(); } catch (IOException e) { failed.Add(e.Message); } }
            });
            if (!s.On) return;
            foreach (var (w, now) in saved) { var p = w.Pair; if (p is null) s.Pairs.Add(p = new ApplePair { Ours = w.Ours }); p.Apple = now.Id; p.External = now.External; p.WasOurs = w.Was; p.WasApple = Of(now); }
            s.Pairs.RemoveAll(p => p.Apple == ""); if (failed.Count > 0) Trouble = failed[0] + (failed.Count > 1 ? $" (and {failed.Count - 1} more)" : "");
        }
        Question = ask; s.Last = DateTime.Now; Save();
    }
}
