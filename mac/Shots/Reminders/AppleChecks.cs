using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps.Reminders;

namespace Arctolite.Checks;

/// <summary>A stand-in for Apple Reminders, with its habits: it trims, keeps its own ids and times, and tells about every change.</summary>
sealed class FakeApple : IAppleReminders
{
    public bool? Leave; public int Asked; public bool Down; public string? Refuse; public List<AppleList> Lists = [new("L1", "Family", "#FF2D55"), new("L2", "Shopping", "#FF9500"), new("L3", "Shared by work", "#8E8E93", false)]; public List<AppleItem> Items = []; public int Writes, Deletes; int _n;
    public AppleItem Put(string list, string title, DateTime? due = null, bool time = false, DateTime? mod = null, string? rule = null, bool done = false) { var i = new AppleItem { Id = "A" + ++_n, External = "X" + _n, ListId = list, Title = title, Due = due, HasTime = time, RRule = rule, Completed = done, CompletedAt = done ? DateTime.Now : null, Modified = mod ?? DateTime.Now }; Items.Add(i); return i; }
    public AppleItem Of(string title) => Items.First(i => i.Title == title);
    public void Change(string title, Func<AppleItem, AppleItem> how, DateTime? at = null) { int n = Items.FindIndex(i => i.Title == title); Items[n] = how(Items[n]) with { Modified = at ?? DateTime.Now }; Changed?.Invoke(); }
    public Task<bool> Allowed(bool mayAsk) { if (Leave is null && mayAsk) { Asked++; Leave = true; } return Task.FromResult(Leave == true); }
    public Task<AppleSnapshot?> Read(DateTime since, IReadOnlyCollection<(string Id, string External)> known) => Task.FromResult(Down ? null : new AppleSnapshot([.. Lists], Items.Where(i => !i.Completed || i.CompletedAt >= since || known.Any(k => k.Id == i.Id)).ToList()));
    public AppleItem Save(AppleItem i, AppleField f)
    {
        if (Refuse is not null) throw new IOException(Refuse); Writes++; int n = Items.FindIndex(x => x.Id == i.Id); if (i.Id != "" && n < 0) throw new IOException("gone"); var o = n < 0 ? new AppleItem { Id = "A" + ++_n, External = "X" + _n } : Items[n]; bool H(AppleField x) => (f & x) != 0;
        o = o with { ListId = H(AppleField.List) ? i.ListId : o.ListId, Title = H(AppleField.Title) ? i.Title.Trim() : o.Title, Notes = H(AppleField.Notes) ? i.Notes : o.Notes, Url = H(AppleField.Url) ? (i.Url is null || i.Url.Contains(' ') ? null : i.Url) : o.Url, Due = H(AppleField.Due) ? i.Due : o.Due, HasTime = H(AppleField.Due) ? i.HasTime : o.HasTime, RRule = H(AppleField.Repeat) ? i.RRule : o.RRule, Priority = H(AppleField.Priority) ? i.Priority : o.Priority, Completed = H(AppleField.Completed) ? i.Completed : o.Completed, CompletedAt = H(AppleField.Completed) ? i.CompletedAt : o.CompletedAt, Early = H(AppleField.Early) ? i.Early : o.Early, Modified = DateTime.Now };
        if (n < 0) Items.Add(o); else Items[n] = o; return o;
    }
    public void Delete(string id) { Deletes++; Items.RemoveAll(i => i.Id == id); }
    public AppleList AddList(string name, string color) { var l = new AppleList("L" + (Lists.Count + 1), name, color); Lists.Add(l); return l; }
    public void RenameList(string id, string name, string color) { int n = Lists.FindIndex(l => l.Id == id); Lists[n] = Lists[n] with { Name = name, Color = color }; }
    public event Action? Changed;
}

/// <summary>Keeping lists the same in Apple Reminders. Only ever against the stand-in.</summary>
static class AppleChecks
{
    public static int Run(string[] args) => Drive.Run("reminders", args, Program.Window, async d =>
    {
        var a = (FakeApple)AppleSync.Store; var D = () => RemindersApp.Data; Reminder R(string t) => D().Items.First(r => r.Title == t); bool Here(string t) => D().Items.Any(r => r.Title == t); bool There(string t) => a.Items.Any(i => i.Title == t); async Task Sync() { await AppleSync.Run(); await d.Pump(200); }
        GlassButton More() => d.All<GlassButton>(b => AutomationProperties.GetName(b) == "More").First(b => b.TranslatePoint(default, d.W)!.Value.Y < 50);
        var tomorrow = DateTime.Today.AddDays(1).AddHours(9); a.Put("L1", "Birthday present", tomorrow, true); a.Put("L1", "Old one", done: true); a.Put("L2", "Milk"); a.Put("L2", "Coffee", rule: null); a.Put("L3", "Work thing"); D().Items.Add(new Reminder { Title = "Milk", Notes = "2 litres", ListId = D().Lists[1].Id }); D().Items.Add(new Reminder { Title = "Own thing", ListId = D().Lists[0].Id }); RemindersApp.Save(); await d.Pump(200); d.Is(a.Asked == 0, "nobody is asked before it's used");

        // Refused, then allowed.
        a.Leave = false; await d.Click(More()); await d.Click("Apple Reminders…"); await d.Pic("1-first"); await d.Click("Continue"); d.Is(d.Sees("doesn't allow it"), "refused: where to allow it"); await d.Pic("2-refused"); await d.Click("Cancel"); a.Leave = null; await d.Click(More()); await d.Click("Apple Reminders…"); await d.Click("Continue"); d.Is(a.Asked == 1 && d.Sees("Family") && d.Sees("Can't be changed by other apps"), "allowed: its lists to choose from"); await d.Pic("3-choose"); d.Is(D().Items.Count == 2 && a.Writes == 0, "nothing has changed so far"); await d.Reach("Connect"); await d.Pump(400);
        d.Is(D().Lists.Any(l => l.Name == "Family") && R("Birthday present") is { HasTime: true } b && b.Due == tomorrow && Here("Coffee") && !Here("Work thing"), "Apple's lists are here"); d.Is(D().Items.Count(r => r.Title == "Milk") == 1 && a.Items.Count(i => i.Title == "Milk") == 1 && a.Of("Milk").Notes == "2 litres", "the same reminder on both sides is one, and completed from both", D().Items.Count(r => r.Title == "Milk") + ""); d.Is(!There("Own thing"), "lists only here stay only here"); await d.Pic("4-connected");
        int writes = a.Writes; await Sync(); await Sync(); d.Is(a.Writes == writes && AppleSync.State.Kept.Count == 0, "nothing new: nothing is written");
        d.Is(!Notices.Placed.ContainsKey(R("Birthday present").Id), "Apple Reminders tells about shared ones, so it rings once"); AppleSync.State.AppleTells = false; RemindersApp.Reschedule(); d.Is(Notices.Placed.ContainsKey(R("Birthday present").Id), "or this app, if chosen"); AppleSync.State.AppleTells = true;

        // There and back.
        var r1 = R("Birthday present"); r1.Notes = "A book"; r1.Priority = ReminderPriority.High; r1.Early = 60; r1.Url = "no address at all"; RemindersApp.Save(); await Sync(); d.Is(a.Of("Birthday present") is { Notes: "A book", Priority: ReminderPriority.High, Early: 60, Url: null } && a.Writes == writes + 1, "a change here goes there, once"); await Sync(); d.Is(a.Writes == writes + 1 && r1.Url == "no address at all", "what Apple can't keep stays here");
        a.Change("Birthday present", i => i with { Title = "Birthday present for Jo", Due = tomorrow.AddHours(2) }); await Sync(); d.Is(r1.Title == "Birthday present for Jo" && r1.Due == tomorrow.AddHours(2) && r1.Url == "no address at all" && r1.Notes == "A book", "a change there comes here and leaves the rest");
        D().Items.Add(new Reminder { Title = "Candles", ListId = r1.ListId, Tags = ["party"] }); D().Items.Add(new Reminder { Title = "Two of them", ListId = r1.ListId, ParentId = D().Items.Last().Id }); RemindersApp.Save(); await Sync(); d.Is(a.Of("Candles").ListId == "L1" && !There("Two of them"), "a new one here appears there"); R("Candles").Completed = true; R("Candles").CompletedAt = DateTime.Now; RemindersApp.Save(); await Sync(); d.Is(a.Of("Candles").Completed, "ticked off here, ticked off there"); a.Put("L2", "Tea", rule: null); a.Change("Coffee", i => i with { Completed = true, CompletedAt = DateTime.Now }); await Sync(); d.Is(Here("Tea") && R("Coffee").Completed, "and the other way round");
        R("Tea").ListId = r1.ListId; RemindersApp.Save(); await Sync(); d.Is(a.Of("Tea").ListId == "L1", "moved to another shared list"); D().Items.Add(new Reminder { Title = "Stretch", ListId = r1.ListId, Due = tomorrow, HasTime = true, RRule = "FREQ=HOURLY;INTERVAL=2" }); D().Items.Add(new Reminder { Title = "Bins", ListId = r1.ListId, Due = tomorrow, HasTime = true, RRule = "FREQ=WEEKLY;BYDAY=TU,FR" }); RemindersApp.Save(); await Sync(); d.Is(!There("Stretch") && a.Of("Bins").RRule == "FREQ=WEEKLY;BYDAY=TU,FR", "repeats go across, but hourly ones, which Apple can't keep, stay here");

        // Both changed the same thing.
        var was = r1.Title; r1.Title = "Mine, older"; RemindersApp.Save(); r1.Modified = DateTime.UtcNow.AddMinutes(-10); a.Change(was, i => i with { Title = "Theirs, newer" }); await Sync(); d.Is(r1.Title == "Theirs, newer" && AppleSync.State.Kept is [{ Value: "Mine, older", FromApple: false }], "both changed the title: the newer one counts, the other is kept"); d.Is(d.Sees("were changed here") || d.Sees("was changed here"), "and the window says so"); await d.Pic("5-both-changed"); await d.Click("Look…"); await d.Pic("6-kept"); await d.Click("Use this"); await d.Click("Done"); await Sync(); d.Is(r1.Title == "Mine, older" && There("Mine, older") && AppleSync.State.Kept.Count == 0, "it can still be chosen");
        r1.Title = "Mine, newer"; RemindersApp.Save(); a.Change("Mine, older", i => i with { Title = "Theirs, older", Notes = "Only there" }, DateTime.Now.AddMinutes(-10)); await Sync(); d.Is(There("Mine, newer") && r1.Notes == "Only there" && AppleSync.State.Kept is [{ Value: "Theirs, older", FromApple: true }], "the other way round, and different parts both come through"); AppleSync.State.Kept.Clear();

        // Deletions: a few follow, more are asked about.
        RemindersApp.Delete(R("Tea")); await Sync(); d.Is(!There("Tea"), "deleted here, deleted there"); a.Items.RemoveAll(i => i.Title == "Milk"); await Sync(); d.Is(!Here("Milk") && D().Deleted!.Any(r => r.Title == "Milk"), "deleted there: here it goes to Recently Deleted");
        for (int i = 0; i < 9; i++) a.Put("L1", "Many " + i); await Sync(); a.Items.RemoveAll(i => i.Title.StartsWith("Many")); await Sync(); await d.Pump(300); d.Is(Enumerable.Range(0, 9).All(i => Here("Many " + i)) && d.Sees("9 reminders are gone in Apple Reminders"), "nine gone there: asked first, nothing deleted"); await d.Pic("7-ask"); await d.Click("Keep them, and put them back in Apple Reminders"); await d.Pump(400); d.Is(There("Many 0") && There("Many 8") && Here("Many 8") && D().Items.Count(r => r.Title == "Many 0") == 1, "kept: they are put back");
        foreach (var r in D().Items.Where(r => r.Title.StartsWith("Many")).ToList()) D().Items.Remove(r); RemindersApp.Save(); int del = a.Deletes; await Sync(); await d.Pump(300); d.Is(a.Deletes == del && There("Many 3") && d.Sees("9 reminders are gone in this app"), "nine gone here: asked too"); await d.Click("Cancel"); await d.Pump(200); d.Is(There("Many 3"), "later: nothing happens"); await Sync(); await d.Pump(300); await d.Click("Delete them in Apple Reminders too"); await d.Pump(400); d.Is(!There("Many 3") && !Here("Many 3") && a.Deletes == del + 9, "said yes: gone there too", (a.Deletes - del) + "");
        for (int i = 0; i < 6; i++) { a.Put("L1", "Drip " + i); } await Sync(); for (int i = 0; i < 6; i++) { a.Items.RemoveAll(x => x.Title == "Drip " + i); await Sync(); } d.Is(Here("Drip 5") && !Here("Drip 0") && AppleSync.Question is not null, "deletions trickling in one by one are counted together"); await d.Pump(200); await d.Click("Delete them here too"); await d.Pump(300);

        // The list vanished (signed out of iCloud), or can't be read.
        int family = D().Items.Count(r => r.ListId == r1.ListId); var l1 = a.Lists[0]; var kept = a.Items.ToList(); a.Lists.RemoveAt(0); a.Items.RemoveAll(i => i.ListId == "L1"); await Sync(); await d.Pump(300); d.Is(D().Items.Count(r => r.ListId == r1.ListId) == family && d.Sees("“Family” is gone in Apple Reminders"), "a whole list gone: nothing is deleted here before you say so"); await d.Pic("8-list-gone"); await d.Click("Keep it, no longer shared"); await d.Pump(300); d.Is(D().Items.Count(r => r.ListId == r1.ListId) == family && !AppleSync.Shared(r1.ListId), "kept as a list of its own"); a.Lists.Insert(0, l1); a.Items = kept;
        a.Down = true; var n = D().Items.Count; await Sync(); d.Is(D().Items.Count == n && d.Sees("can't be read"), "unreadable: nothing changes, and it says so"); a.Down = false; await d.Click("Try again"); await d.Pump(200); d.Is(!d.Sees("can't be read"), "and works again"); a.Refuse = "Apple Reminders didn't take it: no space."; R("Coffee").Notes = "ground"; RemindersApp.Save(); await Sync(); d.Is(d.Sees("no space"), "a refusal is told"); a.Refuse = null; await Sync(); d.Is(a.Of("Coffee").Notes == "ground" && !d.Sees("no space"), "and tried again");

        // After a restart it goes on; stopping leaves everything.
        await d.Reopen(() => { RemindersApp.Forget(); Notices.TestRestart(); }); writes = a.Writes; await Sync(); d.Is(AppleSync.State.On && a.Writes == writes, "after a restart nothing is written twice"); await d.Click(More()); await d.Click("Apple Reminders…"); await d.Pic("9-again"); int here = D().Items.Count, there = a.Items.Count; await d.Reach("Stop using Apple Reminders"); d.Is(!AppleSync.State.On && D().Items.Count == here && a.Items.Count == there, "stopped: both keep what they have"); a.Change("Coffee", i => i with { Title = "Decaf" }); await d.Pump(300); d.Is(!Here("Decaf"), "and no longer follow each other");
    }, _ => AppleSync.Store = new FakeApple(), 1100, 760);
}
