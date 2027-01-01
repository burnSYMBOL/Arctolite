using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

public static partial class CalendarApp
{
    /// <summary>The user invited people to it from here (an event of one of this app's own calendars that nobody else sent).</summary>
    public static bool Inviting(CalEvent e) => e.Invitees is { Count: > 0 } && e.OrganizerEmail is null && e.Organizer is null && Calendar(e.CalendarId)?.Kind == CalendarKind.Local;
    /// <summary>The event itself: for one day of a series, the series.</summary>
    static CalEvent Whole(CalEvent e) => Data.Events.FirstOrDefault(x => x.Uid == e.Uid && x.RecurrenceId is null) ?? e;
    public static CalEvent InviteTo(CalEvent e) => Whole(e);
    internal static Occurrence All(CalEvent e) { DateTime Here(DateTime t) => e.TimeZone is { } z && !e.AllDay && TimeZoneMap.Find(z) is { } zone ? TimeZoneMap.Convert(t, zone, TimeZoneInfo.Local) : t; return new(e, Here(e.Start), Here(e.End), e.Start); }

    /// <summary>Writes the invitation where Arctolite Mail picks it up. Mail makes a message of it that only the user sends. Throws an IOException.</summary>
    public static string WriteInvitation(CalEvent e)
    {
        try
        {
            var dir = Path.Combine(AppHost.DataDir(Info), "Invitations"); Directory.CreateDirectory(dir); foreach (var old in Directory.EnumerateFiles(dir, "*.ics")) if (DateTime.UtcNow - File.GetCreationTimeUtc(old) > TimeSpan.FromDays(2)) File.Delete(old);
            var p = Path.Combine(dir, $"Invitation {DateTime.Now:yyyy-MM-dd HHmmss} {Guid.NewGuid().ToString("N")[..6]}.ics"); File.WriteAllText(p, IcsWriter.Request(e, null, null, e.Invitees ?? [])); return p;
        }
        catch (UnauthorizedAccessException x) { throw new IOException(x.Message, x); }
    }
}

/// <summary>Inviting people: their addresses, then a message in Arctolite Mail that the user reads and sends. Calendar itself sends nothing.</summary>
public sealed partial class CalendarWindow
{
    bool _thenInvite;
    async Task Invite(CalEvent of)
    {
        if (CalendarApp.Calendar(of.CalendarId)?.Kind != CalendarKind.Local) { await Sheets.Confirm("Invite from the Calendar app", "This event is in one of the Mac's calendars; its account sends the invitations itself and keeps the answers. Invite people to it in the Calendar app, or duplicate it into one of your calendars here.", "OK"); return; }
        var e = CalendarApp.InviteTo(of); bool again = CalendarApp.Inviting(e), mail = ArctoliteApps.Installed("mail"); var people = (e.Invitees ?? []).Select(i => new Invitee { Name = i.Name, Email = i.Email, Status = i.Status, Optional = i.Optional }).ToList();
        var what = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(again ? "Invite more, or send a change" : "Invite people")); s.Children.Add(Ui.Text($"{TitleOf(e)} · {Typed.When(e)}{(string.IsNullOrEmpty(e.RRule) ? "" : " · " + RepeatPicker.Describe(e.RRule, e.Start))}", 15, Skin.SubText, wrap: true));
            var box = new GlassTextBox("Addresses, with commas between them", "", 16) { Margin = new Thickness(0, 12, 0, 0) }; AutomationProperties.SetName(box.Box, "Addresses"); s.Children.Add(box); var wrong = Ui.Text("", 13, TimeKit.Red, wrap: true); wrong.IsVisible = false; s.Children.Add(wrong); var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; s.Children.Add(TimeKit.Scroll(list, 220));
            var go = new GlassButton("sf:envelope", mail ? "Open in Mail" : "Save a file…", accent: true);
            void Fill()
            {
                list.Children.Clear(); foreach (var i in people) { var p = i; var row = new DockPanel { Margin = new Thickness(6, 0, 0, 0) }; var x = new GlassButton(Glyph.Close, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 }; AutomationProperties.SetName(x, "Remove " + p.Email); x.Click += () => { people.Remove(p); Fill(); }; DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); var t = Ui.Text(p.Name.Length > 0 && p.Name != p.Email ? $"{p.Name} · {p.Email}" : p.Email ?? p.Name, 15); t.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(t); list.Children.Add(row); }
                go.IsEnabled = people.Count > 0 || box.Text.Trim().Length > 0;
            }
            bool Add()
            {
                var bad = new List<string>(); foreach (var a in MailText.SplitAddresses(box.Text)) { var at = MailText.Address(a); if (!MailText.IsValidAddress(a)) { bad.Add(a.Trim()); continue; } if (people.Any(p => string.Equals(p.Email, at, StringComparison.OrdinalIgnoreCase))) continue; int lt = a.IndexOf('<'); var name = lt > 0 ? a[..lt].Trim().Trim('"') : ""; people.Add(new Invitee { Email = at, Name = name.Length > 0 ? name : at }); }
                box.Text = string.Join(", ", bad); box.Box.CaretIndex = box.Text.Length; wrong.Text = bad.Count > 0 ? "That isn't a mail address yet: " + string.Join(", ", bad) : ""; wrong.IsVisible = bad.Count > 0; Fill(); return bad.Count == 0;
            }
            box.Box.TextChanged += (_, _) => go.IsEnabled = people.Count > 0 || box.Text.Trim().Length > 0; box.Box.KeyDown += (_, k) => { if (k.Key == Key.Enter && box.Text.Trim().Length > 0) { k.Handled = true; Add(); } }; box.Loaded += (_, _) => box.Box.Focus(); go.Click += () => { if (Add() && people.Count > 0) done(mail ? "mail" : "file"); }; Fill();
            var say = Ui.Text((mail ? "Arctolite Mail opens with the invitation ready to read and change. It goes out only when you press Send there. " : "Arctolite Mail isn't on this Mac. Save the event as a file and attach it to a mail yourself. ") + "Everyone gets the title, time, place, link and notes. Their answers come to you by mail; they don't change this calendar by themselves, but you can note them in the event.", 13, Skin.SubText, wrap: true); say.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(say);
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no, go)); return TimeKit.Sheet(s);
        }, 520);
        if (what is null) return; var c = e.Clone(); c.Invitees = people; if (again) c.Sequence++;
        if (what == "file") { if (await Pick.Save(this, "Save the event", Safe(TitleOf(e)) + ".ics", "ics") is not { } to) return; try { var plain = e.Clone(); plain.Invitees = null; plain.Alerts.Clear(); await File.WriteAllTextAsync(to, IcsWriter.Write([plain])); Toast("Saved. Attach it to a mail."); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Toast("Couldn't save it: " + x.Message); return; } }
        else try { ArctoliteApps.Open("mail", CalendarApp.WriteInvitation(c)); } catch (Exception x) when (x is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { Toast("Couldn't hand it to Mail: " + x.Message); return; }
        if (!await Store(c, CalendarApp.All(e), EditScope.AllEvents)) return; if (what == "mail") Toast("The invitation is waiting in Mail. Send it there.");
    }

    async Task NoteAnswer(Occurrence o, string email)
    {
        var e = CalendarApp.InviteTo(o.Event); if (e.Invitees?.FirstOrDefault(i => i.Email == email) is not { } who) return; int n = await Sheets.Pick(who.Name, [("sf:checkmark.circle.fill", "Coming"), ("sf:questionmark.circle.fill", "Maybe"), ("sf:xmark.circle.fill", "Not coming"), ("sf:circle", "No answer yet")]);
        if (n >= 0) { var c = e.Clone(); c.Invitees!.First(i => i.Email == email).Status = n switch { 0 => "accepted", 1 => "tentative", 2 => "declined", _ => "" }; await Store(c, CalendarApp.All(e), EditScope.AllEvents); } await ShowDetails(o with { Event = CalendarApp.InviteTo(o.Event) });
    }
}
