using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using MailKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>Asking for a moment in the future.</summary>
static class Later
{
    public static string Say(DateTime t) => t.Date == DateTime.Today ? "today, " + TimeKit.Time(t) : t.Date == DateTime.Today.AddDays(1) ? "tomorrow, " + TimeKit.Time(t) : t.ToString(t.Year == DateTime.Today.Year ? "ddd d MMM" : "ddd d MMM yyyy") + ", " + TimeKit.Time(t);
    /// <summary>A day, then a time. Null: thought better of it.</summary>
    public static async Task<DateTime?> Ask(SheetHost s, string title)
    {
        if (await TimeKit.PickDate(s, DateTime.Today.AddDays(1), title) is not { } day) return null; if (await TimeKit.PickTime(s, TimeSpan.FromHours(8), title + " " + day.ToString("d MMMM")) is not { } time) return null; var at = day.Date + time;
        if (at > DateTime.Now) return at; await s.Confirm("That time is over", $"{Say(at)} is in the past. Choose a later one.", "OK", cancel: "Close"); return null;
    }
}

/// <summary>What Mail does later or in the background: messages going out, put off, waiting for an answer; the menu bar and the Dock.</summary>
public sealed partial class MailWindow
{
    // ───────── on their way out ─────────

    readonly Border _held = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 56), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 7, 8, 7) }; Draft? _heldFor;
    /// <summary>A message was sent off: says so, with the way back as long as there is one.</summary>
    internal void Held(Draft d)
    {
        if (!Outbox.All.Contains(d)) return; if (d.Later) { Toast("Goes out " + Later.Say(d.SendAt!.Value.LocalDateTime) + ". Mail has to be running then, or it goes when you open it next.", "Undo", () => Go(Unsend(d))); return; } if (!MailService.Online) { Toast("This Mac is offline. It goes out by itself once it's online.", "Undo", () => Go(Unsend(d))); return; }
        _heldFor = d; var g = new DockPanel(); var w = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; void B(string t, Action a, bool accent = false) { var b = new GlassButton(null, t, accent: accent); b.Click += a; w.Children.Add(b); } B("Undo", () => Go(Unsend(d)), true); B("Send now", () => Go(Outbox.Now(d))); DockPanel.SetDock(w, Dock.Right); g.Children.Add(w); var x = Ui.Text($"Sending in {Store.Extra.UndoSeconds} seconds", 14); x.VerticalAlignment = VerticalAlignment.Center; x.Margin = new Thickness(0, 0, 14, 0); g.Children.Add(x); _held.Background = Skin.Surface; _held.BoxShadow = Ui.Shadow(18, 4, 0x50); _held.Child = g; _held.IsVisible = true; Toasts.Hide(true);
    }
    async Task Unsend(Draft d) { if (!await Outbox.Take(d)) { Toast("It's on its way already."); return; } if (d.Original is not null) { await Redirect(d); return; } MacApp.Beside(new ComposeWindow(d)); Toast("Not sent. Here it is again."); }
    void OnOutbox() => Ui_(() => { if (_heldFor is { } d && (d.Out != MailOut.Waiting || !Outbox.All.Contains(d) || !MailService.Online)) { _heldFor = null; _held.IsVisible = false; } Boxes(); if (Linger.Hidden && !Store.Extra.MenuBar && !Stays()) Linger.Done(); });
    void OnSaid(string what, Draft d, bool sent) => Ui_(() => { if (sent) { Toast(what); return; } if (Windows().Any(w => w.IsActive)) Toast(what + ".", "See why", ShowOutbox); else { Notices.AskOnce(); Tell(new Notice("out-" + Guid.NewGuid().ToString("N"), DateTime.Now.AddSeconds(1), what, Store.Extra.NotifyContent ? d.About : "Open Mail to see which one.") { Moment = true }); } });
    void OnSent(Draft d) => Ui_(() => After(d));
    /// <summary>It's out: the server's draft goes, the message it answers is marked, and an answer is waited for if that's wanted.</summary>
    internal void After(Draft d)
    {
        if (AccountOf(d.AccountId) is not { } a) return; var c = MailService.Instance.For(a); if (d.OnServer is { } u) { d.OnServer = null; Go(Quiet(Gone())); async Task Gone() { await c.DeleteDraft(u); DraftsChanged(a.Id); } }
        if (d.Answers is { } key && Find(key) is { } h && AccountOf(h) is { } ha) { Go(Flags([h], MessageFlags.Answered, true)); }
        if (d.FollowDays > 0 && d.MessageId is { } id) { Store.Extra.FollowUps.Add(new FollowUp { MessageId = id, AccountId = a.Id, To = d.To, Subject = d.Subject, Due = DateTime.Now.AddDays(d.FollowDays) }); LaterChanged(); }
        if (Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Sent) is { } s) Go(Sync(a, s.FullName, false));
    }
    static async Task Quiet(Task t) { try { await t; } catch (Exception e) { Log.Info("Mail: " + e.GetType().Name); } }

    // ───────── sent on as it is ─────────

    /// <summary>Sends a message on unchanged: it still comes from its sender, and answers go there.</summary>
    async Task Redirect(MimeKit.MimeMessage m, MailHeader? h)
    {
        if (Set.Accounts.Count == 0) { Compose(null); return; } Front(null); var mine = m.To.Mailboxes.Concat(m.Cc.Mailboxes).Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase); var a = h is not null && AccountOf(h) is { } own ? own : Set.Accounts.FirstOrDefault(x => MailAlias.Of(x).Any(mine.Contains)) ?? Set.Accounts[0];
        var d = new Draft { AccountId = a.Id, Subject = MailSafe.Line(m.Subject, 2000) }; if (await AskTo(d, MailSafe.Sender(m.From.Mailboxes.FirstOrDefault()?.Name, m.From.Mailboxes.FirstOrDefault()?.Address)) is not { } to) return; d.To = to; try { d.Original = await Drafts.Take(d.Id, "original.eml", s => m.WriteToAsync(s)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be put on its way: " + e.Message); return; } await Onward(d);
    }
    /// <summary>One that was taken back: to someone else, or not at all.</summary>
    async Task Redirect(Draft d) { if (await AskTo(d, "") is not { } to) { await Drafts.Drop(d.Id); Toast("Not redirected. The message itself is where it was."); return; } d.To = to; await Onward(d); }
    async Task Onward(Draft d)
    {
        int hold = Store.Extra.UndoSeconds; try { await Outbox.Put(d, DateTimeOffset.Now.AddSeconds(hold), false); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be put on its way: " + e.Message); return; } if (hold > 0 || !MailService.Online) Held(d);
    }
    Task<string?> AskTo(Draft d, string who) => Sheets.Show<string?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Redirect", $"“{(d.Subject.Length > 60 ? d.Subject[..60].TrimEnd() + "…" : d.Subject.Length > 0 ? d.Subject : "(no subject)")}” goes on just as it is, with its files. It still comes from {(who.Length > 0 ? who : "its sender")}, and answers go there, not to you.")); var people = new StackPanel(); var to = new AddressField(this, "Redirect to", people) { Text = d.To }; to.Seen(); s.Children.Add(to); s.Children.Add(people); var bad = Ui.Text("", 12.5, Skin.Danger, wrap: true); bad.Margin = new Thickness(2, 6, 0, 0); bad.IsVisible = false; s.Children.Add(bad); void No(string t) { bad.Text = t; bad.IsVisible = true; to.Box.Focus(); } to.Changed += () => bad.IsVisible = false;
        void Yes() { to.Accept(); var l = MailText.SplitAddresses(to.Text); if (l.Count == 0) No("Add someone to send it to."); else if (l.FirstOrDefault(x => !MailText.IsValidAddress(x)) is { } wrong) No("Check this address: " + wrong); else done(to.Text); } to.Box.KeyDown += (_, e) => { if (e is { Key: Key.Enter, Handled: false }) { e.Handled = true; Yes(); } };
        var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Redirect", accent: true); ok.Click += Yes; s.Children.Add(SheetHost.Buttons(no, ok)); to.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { to.Box.Focus(); to.Box.CaretIndex = to.Text.Length; }, DispatcherPriority.Background); return s;
    }, 520);

    internal void ShowOutbox() => Go(OutboxSheet());
    async Task OutboxSheet()
    {
        if (Sheets.IsOpen) return; Action? then = null; await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Waiting to go out", "They're kept on this Mac until the mail server has taken them.")); var list = new StackPanel { Spacing = 10 }; void Then(Action a) { then = a; done(true); }
            foreach (var d in Outbox.All)
            {
                var c = new StackPanel { Spacing = 3 }; c.Children.Add(Ui.Text(d.About, 14.5, Skin.Text, FontWeight.SemiBold)); c.Children.Add(Ui.Text("To " + d.To, 12.5, Skin.SubText)); bool bad = d.Out is MailOut.Unsure or MailOut.Refused;
                c.Children.Add(Ui.Text(d.Out switch { MailOut.Waiting when !MailService.Online => "Goes out once this Mac is online", MailOut.Waiting when d.Why is { } w => w + " It's tried again by itself.", MailOut.Waiting => "Goes out " + (d.SendAt is { } t && t > DateTimeOffset.Now ? Later.Say(t.LocalDateTime) : "now"), MailOut.Going => "Going out now…", MailOut.Filing => "Sent. Its copy still has to be put in Sent.", MailOut.Unsure => d.Why ?? "Mail stopped while it was going out, so it may have been sent. It isn't in Sent as far as Mail can see. Ask, or look there, before you send it again.", _ => d.Why ?? "It didn't go out." }, 12.5, bad ? Skin.Danger : Skin.SubText, wrap: true));
                var row = new WrapPanel(); void B(string t, Func<Task> a, bool danger = false) { var b = new GlassButton(null, t, danger: danger) { Margin = new Thickness(0, 6, 8, 0) }; b.Click += () => Then(() => Go(a())); row.Children.Add(b); }
                if (d.Out == MailOut.Unsure) { B("It was sent", () => Outbox.Drop(d)); B("Send it again", () => Outbox.Now(d)); } else if (d.Out is MailOut.Waiting or MailOut.Refused) B(d.Out == MailOut.Refused ? "Try again" : "Send now", () => Outbox.Now(d)); if (d.Out is not (MailOut.Going or MailOut.Filing)) { B("Edit", () => Unsend(d)); B("Delete…", async () => { if (await Sheets.Confirm("Delete this message?", "It isn't sent, and what you wrote is deleted for good.", "Delete", danger: true)) await Outbox.Drop(d); }, true); } c.Children.Add(row);
                list.Children.Add(new Border { Background = Skin.GlassFill, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Child = c });
            }
            if (Outbox.All.Count == 0) list.Children.Add(Ui.Text("Everything has gone out.", 13.5, Skin.SubText)); s.Children.Add(TimeKit.Scroll(list, 420)); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(ok)); return s;
        }, 560); then?.Invoke();
    }

    // ───────── put off, and waiting for an answer ─────────

    DispatcherTimer? _laterTimer; internal TimeSpan? LaterWaits => _laterTimer is { IsEnabled: true } t ? t.Interval : null;
    static bool Is(Snooze s, MailHeader h) => s.Key == h.Key || s.MessageId is { Length: > 0 } id && id == h.MessageId;
    internal bool IsBack(MailThread t) => Store.Extra.Snoozed.Any(s => s.Back && t.Messages.Any(m => Is(s, m)));
    internal DateTime? PutOff(MailThread t) => Store.Extra.Snoozed.FirstOrDefault(s => !s.Back && t.Messages.Any(m => Is(s, m)))?.Until;
    void LaterChanged() { Store.SaveSettings(); LaterDue(); Boxes(); _seen = ""; Go(Load(true)); }
    /// <summary>Brings back what's due, tells macOS about what's to come (it reminds even when Mail is closed), and waits for the next one.</summary>
    void LaterDue()
    {
        _laterTimer?.Stop(); if (_closed) return; var now = DateTime.Now; var x = Store.Extra; bool changed = false; var back = x.Snoozed.Where(s => !s.Back && s.Until <= now).ToList(); foreach (var s in back) { s.Back = true; changed = true; if (s.Sender.Length > 0 && Find(s.Key) is { Seen: true } h && AccountOf(h) is not null) Go(Flags([h], MessageFlags.Seen, false)); }
        foreach (var f in x.FollowUps.Where(f => !f.Told && f.Due <= now).ToList()) { if (HasAnswer(f)) { x.FollowUps.Remove(f); changed = true; continue; } f.Told = true; changed = true; if (Windows().Any(w => w.IsActive)) Toast($"No answer yet from {Who(f.To)}: {f.Subject}", "See", ShowFollowUps); }
        if (back.FirstOrDefault(s => s.Sender.Length > 0) is { } b && Windows().Any(w => w.IsActive)) Toast($"Back again: {b.Sender}, {(b.Subject.Length > 0 ? b.Subject : "(no subject)")}", "Open", () => { if (Find(b.Key) is { } h) Go(OpenHeader(h)); }); if (changed) { Store.SaveSettings(); Boxes(); _seen = ""; Go(Load(true)); }
        Tell(); var next = x.Snoozed.Where(s => !s.Back).Select(s => s.Until).Concat(x.FollowUps.Where(f => !f.Told).Select(f => f.Due)).DefaultIfEmpty(DateTime.MaxValue).Min(); if (next == DateTime.MaxValue) return;
        if (_laterTimer is null) { _laterTimer = new DispatcherTimer(DispatcherPriority.Background); _laterTimer.Tick += (_, _) => LaterDue(); } var left = next - now; _laterTimer.Interval = left > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : left + TimeSpan.FromMilliseconds(300); _laterTimer.Start();
    }
    static string Who(string to) => MailText.SplitAddresses(to) is { Count: > 0 } l ? l[0].Split('<')[0].Trim().Trim('"') is { Length: > 0 } n ? n + (l.Count > 1 ? " and others" : "") : l[0] : "anyone";
    /// <summary>All of Mail's notifications: just now, and those for later.</summary>
    void Tell(Notice? more = null)
    {
        _notices.RemoveAll(n => n.At < DateTime.Now); if (more is not null) _notices.Add(more); var x = Store.Extra; bool say = x.NotifyContent; var l = _notices.ToList();
        l.AddRange(x.Snoozed.Where(s => !s.Back && s.Sender.Length > 0 && s.Until > DateTime.Now).Select(s => new Notice("back-" + s.Id, s.Until, say ? s.Sender : "A message is back", say ? s.Subject.Length > 0 ? s.Subject : "(no subject)" : "You had put it off until now."))); l.AddRange(x.FollowUps.Where(f => !f.Told && f.Due > DateTime.Now).Select(f => new Notice("wait-" + f.Id, f.Due, say ? "No answer yet from " + Who(f.To) : "No answer yet", say ? f.Subject : "To a message you sent."))); Notices.Set(l);
    }
    void SnoozeMenu(IReadOnlyList<MailThread> ts, Control? at)
    {
        if (ts.Count == 0) return; var l = MailTimes.Options(DateTime.Now).Select(o => new MenuItemSpec("sf:clock", o.Name, () => PutOff(ts, o.At), Hint: o.At.Date == DateTime.Today ? TimeKit.Time(o.At) : o.At.ToString("ddd ") + TimeKit.Time(o.At))).ToList(); l.Add(new("sf:calendar", "Choose a day and time…", () => Go(Ask()))); if (ts.Any(t => PutOff(t) is not null)) l.Insert(0, new("sf:arrow.uturn.backward", "Bring back now", () => { Store.Extra.Snoozed.RemoveAll(s => ts.Any(t => t.Messages.Any(m => Is(s, m)))); LaterChanged(); Toast("Back in the list"); })); ShowMenu(l, at, "Put off until");
        async Task Ask() { if (await Later.Ask(Sheets, "Put off until") is { } t) PutOff(ts, t); }
    }
    internal void PutOff(IReadOnlyList<MailThread> ts, DateTime until)
    {
        Notices.AskOnce(); var x = Store.Extra.Snoozed; var had = x.ToList(); foreach (var t in ts) { x.RemoveAll(s => t.Messages.Any(m => Is(s, m))); foreach (var m in t.Messages) x.Add(new Snooze { Key = m.Key, MessageId = m.MessageId, Until = until, Sender = m == t.Latest ? m.Sender.Length > 0 ? m.Sender : "Unknown sender" : "", Subject = m.Subject }); } var gone = _view != MailView.Snoozed && _found is null;
        if (gone) foreach (var t in ts) Leave(t, ts.Count == 1); Unpick(); LaterChanged(); Toast($"Comes back {Later.Say(until)}. Other devices still show it.", "Undo", () => { Store.Extra.Snoozed = had; LaterChanged(); });
    }
    bool HasAnswer(FollowUp f) => Set.Accounts.SelectMany(a => Store.Headers(a.Id, InboxOf(a))).Any(h => Answers(h, f)); static bool Answers(MailHeader h, FollowUp f) => h.InReplyTo is { } r && r.Trim('<', '>') == f.MessageId || h.References?.Any(x => x.Trim('<', '>') == f.MessageId) == true;
    internal void ShowFollowUps() => Go(FollowSheet());
    async Task FollowSheet()
    {
        if (Sheets.IsOpen) return; Action? then = null; await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Waiting for an answer", "An answer takes a message off this list by itself.")); var list = new StackPanel { Spacing = 10 }; void Then(Action a) { then = a; done(true); }
            foreach (var f in Store.Extra.FollowUps.OrderBy(f => f.Due)) { var c = new StackPanel { Spacing = 3 }; c.Children.Add(Ui.Text(f.Subject.Length > 0 ? f.Subject : "(no subject)", 14.5, Skin.Text, FontWeight.SemiBold)); c.Children.Add(Ui.Text("To " + f.To, 12.5, Skin.SubText)); c.Children.Add(Ui.Text(f.Told ? "No answer has come" : "Reminds you " + Later.Say(f.Due), 12.5, f.Told ? Skin.Danger : Skin.SubText)); var row = new WrapPanel(); void B(string t, Action a) { var b = new GlassButton(null, t) { Margin = new Thickness(0, 6, 8, 0) }; b.Click += () => Then(a); row.Children.Add(b); } B("Open", () => { if (AccountOf(f.AccountId) is { } a && Store.Folders(a.Id).FirstOrDefault(x => x.Role == FolderRole.Sent) is { } box && Store.Headers(a.Id, box.FullName).FirstOrDefault(h => h.MessageId == f.MessageId) is { } h) { Open(new(a.Id, box.FullName)); Go(OpenHeader(h)); } else Toast("It isn't among the downloaded messages. Look in Sent."); }); B("Three more days", () => { f.Due = DateTime.Now.AddDays(3); f.Told = false; LaterChanged(); }); B("Never mind", () => { Store.Extra.FollowUps.Remove(f); LaterChanged(); }); c.Children.Add(row); list.Children.Add(new Border { Background = Skin.GlassFill, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Child = c }); }
            if (Store.Extra.FollowUps.Count == 0) list.Children.Add(Ui.Text("Nothing. When you write, the arrow beside Send can remind you if nobody answers.", 13.5, Skin.SubText, wrap: true)); s.Children.Add(TimeKit.Scroll(list, 420)); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(ok)); return s;
        }, 560); then?.Invoke();
    }

    // ───────── without a window ─────────

    bool Stays() => Store.Extra.MenuBar || Outbox.All.Any(d => d.Out is MailOut.Waiting or MailOut.Filing);
    /// <summary>With another window open (a message being written) the app stays in the Dock.</summary>
    void Hidden() { Stay(); if (MailApp.Writing.Count + MailApp.Reading.Count > 0) Dispatcher.UIThread.Post(() => Arctolite.UI.Front.InDock(true)); }
    /// <summary>The Dock's number, and the menu bar's: unread messages in the inboxes. Changes only when they do.</summary>
    void Stay()
    {
        int n = Set.Accounts.Sum(a => Store.Ready(a.Id, InboxOf(a)) is { Synced: not null } c ? c.Unread : Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Unread ?? 0); Arctolite.UI.Front.Badge(Store.Extra.Badge && n > 0 ? n > 9999 ? "9999+" : n.ToString() : null); if (!Store.Extra.MenuBar && !(Linger.Hidden && Stays())) { if (StatusItem.Shown) StatusItem.Remove(); return; }
        var l = new List<BarItem> { new("New Message…", () => { Linger.Show(); Compose(null); }), new("Check for Mail", Refresh) }; int out_ = Outbox.All.Count(d => d.Out != MailOut.Filing); if (out_ > 0) l.Add(new($"{out_} waiting to go out…", () => { Linger.Show(); ShowOutbox(); })); l.Add(new("-")); static string S(string t, int m) => t.Length > m ? t[..(m - 1)].TrimEnd() + "…" : t;
        var fresh = Set.Accounts.Where(a => Store.Ready(a.Id, InboxOf(a)) is not null).SelectMany(a => Store.Headers(a.Id, InboxOf(a))).Where(h => !h.Seen && !Store.Extra.Snoozed.Any(s => !s.Back && Is(s, h))).OrderByDescending(h => h.Date).Take(6).ToList(); if (fresh.Count == 0) l.Add(new("No unread mail")); foreach (var h in fresh) l.Add(new(S(h.Sender, 24) + ": " + S(h.Subject.Length > 0 ? h.Subject : "(no subject)", 40), () => { Linger.Show(); Go(OpenHeader(h)); })); l.Add(new("-")); l.Add(new("Open Mail", Linger.Show)); StatusItem.Set(n > 0 ? "envelope.badge" : "envelope", n > 0 ? n.ToString() : null, l);
    }
}
