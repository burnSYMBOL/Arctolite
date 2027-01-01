using System.Globalization;
using System.IO;
using System.Text;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>Files attached to events: the app's own copies in its folder; the originals are never touched.</summary>
static class CalFiles
{
    static string Dir => Path.Combine(AppHost.DataDir(CalendarApp.Info), "Files");
    public const long Biggest = 200L << 20;
    /// <summary>"id/name" as a path; null when it isn't there.</summary>
    public static string? At(string file) { var p = file.Split('/'); if (p.Length != 2 || p.Any(x => x is "" or "." or "..")) return null; var at = Path.Combine(Dir, p[0], p[1]); return File.Exists(at) ? at : null; }
    public static string Name(string file) => file.Split('/')[^1];
    /// <summary>Copies a file in. Throws an IOException with words for the person.</summary>
    public static Task<string> Add(string from) => Task.Run(() =>
    {
        try { if (new FileInfo(from).Length > Biggest) throw new IOException("Files up to 200 MB can be attached. Put bigger ones in the notes as a link."); var id = Guid.NewGuid().ToString("N")[..12]; var name = Path.GetFileName(from); Directory.CreateDirectory(Path.Combine(Dir, id)); File.Copy(from, Path.Combine(Dir, id, name)); return id + "/" + name; }
        catch (UnauthorizedAccessException) { throw new IOException("macOS didn't let Calendar read that file."); }
    });
    /// <summary>At the start, when nothing can be undone any more: copies no event has go to the Trash.</summary>
    public static void Tidy(CalendarData d)
    {
        if (!Directory.Exists(Dir)) return; var used = d.Events.SelectMany(e => e.Files ?? []).Select(f => f.Split('/')[0]).ToHashSet();
        _ = Task.Run(() => { try { foreach (var x in Directory.GetDirectories(Dir)) if (!used.Contains(Path.GetFileName(x)) && Directory.GetCreationTimeUtc(x) < DateTime.UtcNow.AddDays(-1)) Mac.Trash(x); } catch (IOException) { } });
    }
}

public sealed partial class CalendarWindow
{
    // ───────── event details ─────────

    static string WhenText(Occurrence o)
    {
        var ci = CultureInfo.CurrentCulture;
        if (!o.AllDay && o.End == o.Start) return o.Start.ToString("dddd d MMMM yyyy", ci) + $"\nat {TimeKit.Time(o.Start)}";
        if (o.AllDay)
        {
            var lastDay = o.End.AddDays(-1);
            return lastDay <= o.Start ? o.Start.ToString("dddd d MMMM yyyy", ci) + "\nAll day" : $"from {o.Start.ToString("ddd d MMM", ci)}\nto {lastDay.ToString("ddd d MMM yyyy", ci)}";
        }
        if (o.Start.Date == o.End.Date || o.End == o.Start.Date.AddDays(1))
            return o.Start.ToString("dddd d MMMM yyyy", ci) + $"\nfrom {TimeKit.Time(o.Start)} to {TimeKit.Time(o.End)}";
        return $"from {TimeKit.Time(o.Start)} {o.Start.ToString("ddd d MMM", ci)}\nto {TimeKit.Time(o.End)} {o.End.ToString("ddd d MMM yyyy", ci)}";
    }
    static string TitleOf(CalEvent e) => e.Title.Length > 0 ? e.Title : "New Event";
    static bool IsLink(string? t) => t?.Trim() is { } u && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// <summary>The event as plain text, to share or copy.</summary>
    static string AsText(Occurrence o)
    {
        var e = o.Event; var b = new StringBuilder(TitleOf(e)).Append('\n').Append(WhenText(o)); if (CalendarApp.RuleOf(e) is { } r) b.Append('\n').Append(RepeatPicker.Describe(r, o.Start));
        if (!string.IsNullOrEmpty(e.Location)) b.Append('\n').Append(e.Location); if (!string.IsNullOrEmpty(e.Url)) b.Append('\n').Append(e.Url); if (!string.IsNullOrWhiteSpace(e.Notes)) b.Append("\n\n").Append(e.Notes); return b.ToString();
    }

    async Task ShowDetails(Occurrence o)
    {
        if (CalendarApp.TaskOf(o) is { } task) { await ShowTask(task); return; }
        var e = o.Event;
        var cal = CalendarApp.Calendar(e.CalendarId);
        bool editable = CalendarApp.CanChange(e), mac = cal?.Kind == CalendarKind.Windows;
        var action = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(Ui.Text(TitleOf(e), 24, Skin.Text, FontWeights.Bold, wrap: true));
            var when = Ui.Text(WhenText(o), 16, Skin.Text, wrap: true);
            when.Margin = new Thickness(0, 10, 0, 0);
            s.Children.Add(when);
            if (CalendarApp.RuleOf(e) is { } rule || CalendarApp.InSeries(e) && (rule = "") is not null)
            {
                var rep = Ui.Text(rule.Length > 0 ? RepeatPicker.Describe(rule, o.Start) : "Repeats", 15, Skin.SubText, wrap: true);
                rep.Margin = new Thickness(0, 4, 0, 0);
                s.Children.Add(rep);
            }
            if (e.TimeZone is { } tzKey && !e.AllDay && TimeZoneMap.Find(tzKey) is { } tz && tz.Id != TimeZoneInfo.Local.Id && tz.GetUtcOffset(o.Start) != TimeZoneInfo.Local.GetUtcOffset(o.Start))
                s.Children.Add(Ui.Text($"{TimeKit.Time(TimeZoneMap.Convert(o.Start, TimeZoneInfo.Local, tz))} in {Zones.City(tz)}", 14, Skin.SubText));
            if (e.Travel is > 0 and var way && !e.AllDay) s.Children.Add(Ui.Text($"Leave by {TimeKit.Time(o.Start.AddMinutes(-way))} ({Zones.Minutes(way)} on the way)", 14, Skin.SubText, wrap: true));
            if (CallLink.Find(e) is { } call)
            {
                var join = new GlassButton("sf:video", $"Join {call.Name} Call", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
                join.Click += () => OpenUrl(call.Url);
                s.Children.Add(join);
            }
            var rows = new List<UIElement>();
            if (!string.IsNullOrEmpty(e.Location))
            {
                var place = Ui.Text(e.Location!, 15, IsLink(e.Location) ? P.AccentInk : Skin.SubText, wrap: true); place.Margin = new Thickness(24, 8, 0, 8); place.TextAlignment = TextAlignment.Right;
                rows.Add(IsLink(e.Location) ? TimeKit.Row("Place", place, () => OpenUrl(e.Location!)) : TimeKit.Row("Place", place, () => Mac.OpenUrl("maps://?q=" + Uri.EscapeDataString(e.Location!.Replace('\n', ' ')))));
            }
            if (cal is not null)
            {
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                right.Children.Add(TimeKit.Dot(CalendarApp.ColorOf(e)));
                var n = Ui.Text(cal.Name, 15, Skin.SubText);
                n.Margin = new Thickness(8, 0, 0, 0);
                right.Children.Add(n);
                rows.Add(TimeKit.Row("Calendar", right));
            }
            if (e.Alerts.Count > 0) rows.Add(TimeKit.Row("Alert", Ui.Text(string.Join(", ", e.Alerts.OrderByDescending(m => m).Select(m => CalendarApp.AlertText(m, e.AllDay, e.Travel > 0))), 15, Skin.SubText, wrap: true)));
            if (!string.IsNullOrEmpty(e.Url))
                rows.Add(TimeKit.Row("URL", Ui.Text(e.Url!, 15, P.AccentInk), () => OpenUrl(e.Url!)));
            foreach (var f in e.Files ?? []) { var file = f; rows.Add(TimeKit.Row(CalFiles.Name(f), null, () => OpenFile(file), "sf:paperclip")); }
            if (rows.Count > 0) { var g = TimeKit.Group(rows.ToArray()); g.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(g); }
            if (e.Invitees is { Count: > 0 } people)
            {
                bool mine = CalendarApp.Inviting(e); int yes = people.Count(i => i.Status == "accepted"); s.Children.Add(TimeKit.Caption($"{people.Count} invited" + (yes > 0 ? $", {yes} coming" : "")));
                var list = new StackPanel { Margin = new Thickness(14, 8, 14, 8) }; if (e.Organizer is { } host) list.Children.Add(Ui.Text($"Invited by {host}", 14, Skin.SubText, wrap: true));
                foreach (var i in people.Take(60))
                {
                    var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) }; var (glyph, word, ink) = i.Status switch { "accepted" => ("sf:checkmark.circle.fill", "coming", (IBrush)TimeKit.Green), "declined" => ("sf:xmark.circle.fill", "not coming", TimeKit.Red), "tentative" => ("sf:questionmark.circle.fill", "maybe", TimeKit.Orange), _ => ("sf:circle", mine ? "invited" : "no answer yet", Skin.SubText) };
                    var ic = Ui.Icon(glyph, 15, ink); ic.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(ic, Dock.Left); row.Children.Add(ic); var st = Ui.Text(word + (i.Optional ? ", optional" : ""), 13, Skin.SubText); DockPanel.SetDock(st, Dock.Right); row.Children.Add(st); row.Children.Add(Ui.Text(i.Name, 15)); if (!mine) { list.Children.Add(row); continue; }
                    var who = i; row.Margin = default; var b = TimeKit.Pressable(row, () => done("answer:" + who.Email), $"{i.Name}: {word}. Note their answer"); b.MinHeight = 40; b.HorizontalContentAlignmentLeft = true; list.Children.Add(b);
                }
                if (mine) list.Children.Add(Ui.Text("Answers come to you by mail. Click someone to note theirs here.", 13, Skin.SubText, wrap: true)); if (people.Count > 60) list.Children.Add(Ui.Text($"and {people.Count - 60} more", 14, Skin.SubText)); s.Children.Add(TimeKit.Group(list));
            }
            if (!string.IsNullOrWhiteSpace(e.Notes))
            {
                var notes = new TextBox { Text = e.Notes, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Skin.Text, FontFamily = Skin.UiFont, FontSize = Skin.Fs(15), Margin = new Thickness(0, 14, 0, 0), MaxHeight = 220 };
                s.Children.Add(notes);
            }
            if (!editable && cal is not null)
            {
                var ro = Ui.Text(cal.Kind switch
                {
                    CalendarKind.Subscription => "From a subscribed calendar: change it at its source.",
                    CalendarKind.Layer => "A Sky & Earth layer: switch it off or change its colour in Calendars.",
                    _ => "This calendar of the Mac can only be read.",
                }, 13, Skin.SubText, wrap: true);
                ro.Margin = new Thickness(0, 12, 0, 0);
                s.Children.Add(ro);
            }
            else if (mac && e.Invitees is { Count: > 0 }) { var note = Ui.Text("Your answer to the invitation is given in the Calendar app or in the mail. Changes you make here go to its account.", 13, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(note); }
            if (editable && !mac) { var ask = new GlassButton("sf:person.badge.plus", CalendarApp.Inviting(e) ? "Invite more, or send a change…" : "Invite people…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) }; ask.Click += () => done("invite"); s.Children.Add(ask); }
            var buttons = new List<GlassButton>();
            if (editable)
            {
                var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
                del.Click += () => done("delete");
                buttons.Add(del);
            }
            if (cal?.Kind == CalendarKind.Layer)
            {
                var sky = new GlassButton(SkyGlyph, "Sky & Earth");
                sky.Click += () => done("sky");
                buttons.Add(sky);
            }
            var more = new GlassButton(Glyph.More, null, circle: true);
            AutomationProperties.SetName(more, "More for this event");
            more.Click += () => ShowMenu(EventMenu(o, done), more);
            buttons.Add(more);
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            buttons.Add(close);
            if (editable)
            {
                var edit = new GlassButton(Glyph.Edit, "Edit", accent: true);
                edit.Click += () => done("edit");
                buttons.Add(edit);
            }
            else
            {
                var copy = new GlassButton(Glyph.Copy, "Copy to my calendar");
                copy.Click += () => done("duplicate");
                buttons.Add(copy);
            }
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            return TimeKit.Sheet(s, 720);
        }, 560);
        await Do(action, o);
    }

    /// <summary>What can be done with an event besides opening it (⋯ in its details, and a right click on it).</summary>
    List<MenuItemSpec> EventMenu(Occurrence o, Action<string?>? done = null)
    {
        void Go(string what) { if (done is not null) done(what); else _ = Do(what, o); } var items = new List<MenuItemSpec>(); bool can = CalendarApp.CanChange(o.Event);
        if (CalendarApp.TaskOf(o) is { } task) return [new("sf:info.circle", "Open", () => _ = ShowTask(task)), new(Glyph.Check, task.Completed ? "Not done yet" : "Tick off", () => TickTask(task)), new("sf:checklist", "Open in Reminders", () => ArctoliteApps.Open("reminders")), new("sf:plus.square.on.square", "Make an event of it…", () => Go("duplicate"))];
        if (done is null) { items.Add(new("sf:info.circle", "Open", () => _ = ShowDetails(o))); if (can) items.Add(new(Glyph.Edit, "Edit…", () => Go("edit"))); }
        items.Add(new("sf:plus.square.on.square", "Duplicate…", () => Go("duplicate"))); items.Add(new("sf:square.and.arrow.up", "Share…", () => Go("share"))); items.Add(new(Glyph.Copy, "Copy as text", () => Go("text"))); if (can) items.Add(new("sf:person.badge.plus", "Invite people…", () => Go("invite"))); items.Add(new("sf:doc.badge.arrow.up", "Save as .ics file…", () => Go("export")));
        if (done is null && can) { items.Add(new("-", "-", null)); items.Add(new(Glyph.Delete, "Delete…", () => Go("delete"), Danger: true)); } return items;
    }

    async Task Do(string? action, Occurrence o)
    {
        var e = o.Event; var cal = CalendarApp.Calendar(e.CalendarId); if (action?.StartsWith("answer:") == true) { await NoteAnswer(o, action[7..]); return; }
        switch (action)
        {
            case "edit": await EditExisting(o); break;
            case "sky": await ShowSkySheet(o.Start.Date); break;
            case "delete": await Delete(o); break;
            case "text": await Ui.Copy(this, AsText(o)); Toast("Copied"); break;
            case "share": if (!ShareMenu.Text(this, AsText(o))) { await Ui.Copy(this, AsText(o)); Toast("Copied as text"); } break;
            case "duplicate":
                var c = CalendarApp.Editable(o);
                c.Uid = Guid.NewGuid().ToString("N") + "@arctolite";
                if (cal is not { ReadOnly: false }) { c.CalendarId = CalendarApp.NewCalendar.Id; c.RRule = null; }
                c.RecurrenceId = null; c.SeriesRule = null; c.ExDates.Clear(); c.RDates.Clear(); c.Invitees = null; c.Organizer = null; c.OrganizerEmail = null; c.Sequence = 0;
                if (CalendarApp.TaskOf(o) is { } of) { c.Title = of.Title; c.Notes = of.Notes; c.Alerts = c.AllDay ? [.. S.DefaultAllDayAlerts] : [.. S.DefaultAlerts]; }
                if (cal?.Kind == CalendarKind.Layer) { c.Color = null; if (!c.AllDay && c.End <= c.Start) c.End = c.Start.AddMinutes(30); }
                if (await EditEvent(c, cal is { ReadOnly: false } ? "Duplicate Event" : "Copy Event") is { } saved && await Store(saved, null, EditScope.AllEvents)) Toast("Copied to " + CalendarApp.Calendar(saved.CalendarId)?.Name, "Undo", UndoIt());
                break;
            case "invite": await Invite(e); break;
            case "export":
                if (await Pick.Save(this, "Export event", Safe(e.Title.Length > 0 ? e.Title : "Event") + ".ics", "ics") is { } to)
                {
                    var all = cal?.Kind == CalendarKind.Layer ? new List<CalEvent> { e } : e.SeriesRule is not null ? [CalendarApp.Editable(o)] : CalendarApp.VisibleEvents().Where(x => x.Uid == e.Uid && x.CalendarId == e.CalendarId);
                    try { await File.WriteAllTextAsync(to, IcsWriter.Write(all)); Toast("Exported"); } catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
                }
                break;
        }
    }

    static string Safe(string name) => string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();

    static void OpenUrl(string url)
    {
        url = url.Trim();
        if (!url.Contains("://") && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto") Mac.OpenUrl(u.AbsoluteUri);
    }
    /// <summary>Opens a copy of a file (programs are only shown in Finder, never started).</summary>
    void OpenFile(string file)
    {
        if (CalFiles.At(file) is not { } at) { Toast("That file isn't there any more."); return; } if (Mac.Quiet) { Toast("Opens " + CalFiles.Name(file)); return; }
        if (Path.GetExtension(at).ToLowerInvariant() is ".app" or ".command" or ".sh" or ".pkg" or ".dmg" or ".terminal" or ".tool" or ".scpt" or ".workflow" or ".jar" or "") Mac.Reveal(at); else Mac.OpenFile(at);
    }

    async Task<EditScope?> AskScope(string verb)
    {
        int i = await TimeKit.PickOne(Sheets, "This is a repeating event", new[] { $"{verb} this event only", $"{verb} all future events", $"{verb} all events" }, -1);
        return i < 0 ? null : (EditScope)i;
    }

    /// <summary>For the toast after a step: takes exactly that step back.</summary>
    Action UndoIt() { var step = CalendarApp.LastStep; return () => _ = Back(step); }
    async Task Back(CalPast.Step? step) { if (await CalendarApp.Undo(step) is { } why) Toast(why == "" ? "Nothing to undo" : "Couldn't take it back: " + why); else Toast("Taken back"); }
    async Task Again() { if (await CalendarApp.Redo() is { } why) Toast(why == "" ? "Nothing to do again" : "Couldn't do it again: " + why); }
    internal void Say(string text) => Toast(text);

    /// <summary>Saves; false (and says why) when it couldn't.</summary>
    async Task<bool> Store(CalEvent edited, Occurrence? o, EditScope scope)
    {
        if (await CalendarApp.Put(edited, o, scope) is not { } why) return true;
        await Sheets.Confirm("The event wasn't saved", why, "OK"); return false;
    }

    async Task EditExisting(Occurrence o)
    {
        var edited = await EditEvent(CalendarApp.Editable(o), "Edit Event", o);
        if (edited is null) return;
        await SaveChanged(edited, o, "Save for", "Saved");
    }
    /// <summary>Asks how much of a series is meant, then saves.</summary>
    async Task SaveChanged(CalEvent edited, Occurrence o, string verb, string said)
    {
        var scope = EditScope.AllEvents;
        if (CalendarApp.InSeries(o.Event))
        {
            if (await AskScope(verb) is not { } s) { Rebuild(); return; }
            scope = s;
        }
        if (await Store(edited, o, scope)) Toast(said, "Undo", UndoIt()); else Rebuild();
    }

    async Task Delete(Occurrence o)
    {
        var scope = EditScope.AllEvents; bool invited = o.Event.Invitees is { Count: > 0 } && CalendarApp.Calendar(o.Event.CalendarId)?.Kind == CalendarKind.Windows;
        var warn = CalendarApp.Inviting(o.Event) ? " The people you invited aren't told by this: write to them." : invited ? " Its account may tell the people invited, and taking it back would bring it back without them." : "";
        if (CalendarApp.InSeries(o.Event))
        {
            if (await AskScope("Delete") is not { } s) return;
            scope = s; if (invited && !await Sheets.Confirm("Delete event?", $"“{TitleOf(o.Event)}” will be deleted." + warn, "Delete", danger: true)) return;
        }
        else if (!await Sheets.Confirm("Delete event?", $"“{TitleOf(o.Event)}” will be deleted." + warn, "Delete", danger: true)) return;
        if (await CalendarApp.Remove(o, scope) is { } why) { await Sheets.Confirm("The event wasn't deleted", why, "OK"); return; }
        Toast("Event deleted", "Undo", UndoIt());
    }

    /// <param name="exact">The time was chosen by clicking on it: a typed day keeps it.</param>
    async Task NewEvent(DateTime? at, DateTime? until = null, bool allDay = false)
    {
        // Next full hour when today is on screen, otherwise 9:00 on the first day shown.
        var now = DateTime.Now;
        var from = _view switch { 0 or 4 => _date.Date, 1 => TimeKit.WeekStart(_date), 2 => _picked ?? new DateTime(_date.Year, _date.Month, 1), _ => new DateTime(_date.Year, 1, 1) };
        var to = _view switch { 0 => from.AddDays(1), 1 => from.AddDays(7), 2 => _picked is null ? from.AddMonths(1) : from.AddDays(1), 4 => from.AddDays(60), _ => from.AddYears(1) };
        var start = at ?? (now >= from && now < to ? now.Date.AddHours(Math.Min(23, now.Hour + 1)) : from.AddHours(9));
        var e = Typed.Blank(start); if (until is { } u && u > start) e.End = u;
        if (allDay) { e.AllDay = true; e.Start = start.Date; e.End = (until ?? start).Date.AddDays(1); e.TimeZone = null; e.Alerts = new List<int>(S.DefaultAllDayAlerts); }
        _thenInvite = false; if (await EditEvent(e, "New Event", null, at is not null) is not { } saved) return; bool invite = _thenInvite; _thenInvite = false;
        if (!await Store(saved, null, EditScope.AllEvents)) return;
        var added = UndoIt(); Reveal(saved.Start.Date);
        Toast($"Added “{TitleOf(saved)}”", "Undo", added); if (invite) await Invite(saved);
    }
    /// <summary>Goes to a day when it isn't on screen.</summary>
    void Reveal(DateTime day)
    {
        bool here = _view switch { 0 => _date.Date == day, 1 => TimeKit.WeekStart(_date) == TimeKit.WeekStart(day), 2 => _date.Year == day.Year && _date.Month == day.Month, 3 => _date.Year == day.Year, _ => day >= _date.Date && day < _date.AddDays(_listDays) };
        if (!here) { _date = day; _picked = _view == 2 ? day : null; Rebuild(); } else if (_view == 2) { _picked = day; Rebuild(); }
    }

    static readonly int[] TravelChoices = { 0, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180 };

    /// <summary>The event editor. Works on a copy; returns it changed, or null when cancelled.</summary>
    /// <param name="keepTime">The hours were chosen before (a click on them): a day named in the title keeps them.</param>
    async Task<CalEvent?> EditEvent(CalEvent e, string heading, Occurrence? was = null, bool keepTime = false)
    {
        var ci = CultureInfo.CurrentCulture;
        var c = e.Clone();
        bool isNew = heading == "New Event", series = was is not null && CalendarApp.InSeries(was.Event);
        // The editor keeps all-day events as first and last day (inclusive).
        DateTime startDay = default, endDay = default; TimeSpan startTime = default, endTime = default; bool allDay = false;
        void Take()
        {
            startDay = c.Start.Date; endDay = c.AllDay ? c.End.AddDays(-1).Date : c.End.Date; if (endDay < startDay) endDay = startDay;
            startTime = c.AllDay ? TimeSpan.FromHours(9) : c.Start.TimeOfDay; endTime = c.AllDay ? TimeSpan.FromHours(9) + TimeSpan.FromMinutes(S.NewLength) : c.End.TimeOfDay; allDay = c.AllDay;
        }
        void Give()
        {
            c.AllDay = allDay;
            if (allDay) { c.Start = startDay; c.End = endDay.AddDays(1); c.TimeZone = null; return; }
            c.Start = startDay + startTime; c.End = endDay + endTime; if (c.End <= c.Start) c.End = c.Start.AddMinutes(30); c.TimeZone ??= TimeZoneMap.Key(TimeZoneInfo.Local);
        }
        Take();
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(heading));
            var title = new GlassTextBox(isNew ? "Title, or “Lunch with Sam tomorrow 1–2pm”" : "Title", c.Title, 18);
            var location = new GlassTextBox("Location or video call", c.Location ?? "", 15) { Margin = new Thickness(0, 8, 0, 14) };
            title.Loaded += (_, _) => { title.Box.Focus(); title.Box.SelectAll(); };
            ToggleSwitch? allDaySwitch = null;
            s.Children.Add(title);
            // What a typed line means, before it's used.
            var meant = Ui.Text("", 14, P.AccentInk, wrap: true); var asTyped = new GlassButton(null, "Keep my words") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var meaning = new DockPanel { Margin = new Thickness(4, 8, 0, 2), IsVisible = false }; DockPanel.SetDock(asTyped, Dock.Right); meaning.Children.Add(asTyped); meant.VerticalAlignment = VerticalAlignment.Center; meaning.Children.Add(meant); EventWordsResult? read = null; bool plain = !isNew, byHand = false, filling = false; var basis = c.Clone();
            void Read() { read = plain ? null : Typed.Read(title.Text) is { FoundAnything: true } r ? r : null; meant.Text = read is null ? "" : Typed.Say(read) ?? ""; meaning.IsVisible = read is not null; Apply(); }
            // The rows below follow the words, until one of them is changed by hand.
            void Apply() { if (byHand || !isNew || basis.CalendarId == "") return; filling = true; c = basis.Clone(); if (read is not null) Typed.Fill(c, read, keepTime); Take(); allDaySwitch!.IsOn = allDay; Home(); FillAlerts(); filling = false; }
            s.Children.Add(meaning);
            s.Children.Add(location);

            allDaySwitch = new ToggleSwitch(allDay);
            AutomationProperties.SetName(allDaySwitch, "All-day");
            var startDate = new GlassButton(null, "") { MinWidth = 150 };
            var startClock = new GlassButton(null, "") { MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
            var endDate = new GlassButton(null, "") { MinWidth = 150 };
            var endClock = new GlassButton(null, "") { MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
            var repeat = Ui.Text("", 15, Skin.SubText);
            var zone = Ui.Text("", 15, Skin.SubText); var travel = Ui.Text("", 15, Skin.SubText);
            var warn = Ui.Text("", 13, TimeKit.Red, wrap: true);
            var overlap = Ui.Text("", 13, Skin.SubText, wrap: true);
            Control? zoneRow = null, travelRow = null; StackPanel? alerts = null; bool Mac() => CalendarApp.Calendar(c.CalendarId)?.Kind == CalendarKind.Windows;
            void Overlaps()
            {
                if (allDay) { overlap.Text = ""; return; } var tz = TimeZoneMap.Find(c.TimeZone); DateTime a = startDay + startTime, b = endDay + endTime; if (tz is not null) { a = TimeZoneMap.Convert(a, tz, TimeZoneInfo.Local); b = TimeZoneMap.Convert(b, tz, TimeZoneInfo.Local); } if (b <= a) { overlap.Text = ""; return; }
                var others = CalendarApp.Occurrences(a, b).Where(o => !o.AllDay && o.End - o.Start < TimeSpan.FromDays(1) && o.Start < b && o.End > a && !(was is not null && o.Event.CalendarId == was.Event.CalendarId && (o.Event.Uid == was.Event.Uid || o.Start == was.Start && o.Event.Title == was.Event.Title))).ToList();
                overlap.Text = others.Count == 0 ? "" : $"At the same time: “{TitleOf(others[0].Event)}” ({TimeKit.Time(others[0].Start)} – {TimeKit.Time(others[0].End)})" + (others.Count > 1 ? $" and {others.Count - 1} more" : "");
            }
            void Show()
            {
                if (!filling) byHand = true;
                startDate.Text = startDay.ToString("ddd d MMM yyyy", ci);
                endDate.Text = endDay.ToString("ddd d MMM yyyy", ci);
                startClock.Text = TimeKit.Time(startTime);
                endClock.Text = TimeKit.Time(endTime);
                startClock.Visibility = endClock.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
                repeat.Text = RepeatPicker.Describe(c.RRule, startDay + startTime);
                var tz = TimeZoneMap.Find(c.TimeZone); zone.Text = tz is null || tz.Id == TimeZoneInfo.Local.Id ? Zones.City(TimeZoneInfo.Local) : Zones.City(tz) + (tz.GetUtcOffset(startDay) == TimeZoneInfo.Local.GetUtcOffset(startDay) ? "" : $" ({TimeKit.Time(TimeZoneMap.Convert(startDay + startTime, tz, TimeZoneInfo.Local))} here)");
                zoneRow!.IsVisible = !allDay; travelRow!.IsVisible = !allDay && !Mac(); travel.Text = c.Travel is > 0 and var w ? Zones.Minutes(w) + $", leave by {TimeKit.Time(startDay + startTime - TimeSpan.FromMinutes(w))}" : "None";
                bool bad = allDay ? endDay < startDay : endDay + endTime < startDay + startTime;
                warn.Text = bad ? "The event ends before it starts." : ""; warn.IsVisible = bad; Overlaps(); overlap.IsVisible = overlap.Text?.Length > 0;
            }
            allDaySwitch.Toggled += on => { if (filling) return; allDay = on; Show(); };
            startDate.Click += async () =>
            {
                if (await TimeKit.PickDate(Sheets, startDay, "Starts") is not { } d) return;
                var shift = d - startDay;
                startDay = d;
                endDay += shift; // keep the length
                Show();
            };
            endDate.Click += async () => { if (await TimeKit.PickDate(Sheets, endDay, "Ends") is { } d) { endDay = d; Show(); } };
            startClock.Click += async () =>
            {
                if (await TimeKit.PickTime(Sheets, startTime, "Starts") is not { } t) return;
                var length = endDay + endTime - (startDay + startTime);
                startTime = t;
                var end = startDay + startTime + (length > TimeSpan.Zero ? length : TimeSpan.FromHours(1));
                endDay = end.Date; endTime = end.TimeOfDay;
                Show();
            };
            endClock.Click += async () => { if (await TimeKit.PickTime(Sheets, endTime, "Ends") is { } t) { endTime = t; if (endDay + endTime <= startDay + startTime) endDay = startDay.AddDays(endTime <= startTime ? 1 : 0); Show(); } };
            var startRow = new StackPanel { Orientation = Orientation.Horizontal };
            startRow.Children.Add(startDate);
            startRow.Children.Add(startClock);
            var endRow = new StackPanel { Orientation = Orientation.Horizontal };
            endRow.Children.Add(endDate);
            endRow.Children.Add(endClock);
            zoneRow = TimeKit.Row("Time zone", zone, async () => { if (await Zones.Pick(Sheets, "Time zone", TimeZoneMap.Find(c.TimeZone)) is { } z) { c.TimeZone = TimeZoneMap.Key(z); Show(); } });
            travelRow = TimeKit.Row("Travel time", travel, async () => { int i = await TimeKit.PickOne(Sheets, "Travel time", TravelChoices.Select(m => m == 0 ? "None" : Zones.Minutes(m)).ToList(), Math.Max(0, Array.IndexOf(TravelChoices, c.Travel ?? 0)), "Shown before the event. Alerts then count from when you leave."); if (i >= 0) { c.Travel = TravelChoices[i] is > 0 and var m ? m : null; Show(); FillAlerts(); } });
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("All-day", allDaySwitch),
                TimeKit.Row("Starts", startRow),
                TimeKit.Row("Ends", endRow),
                zoneRow,
                TimeKit.Row("Repeat", repeat, async () =>
                {
                    var (picked, rule) = await RepeatPicker.Pick(Sheets, c.RRule, startDay + startTime);
                    if (picked) { c.RRule = rule; Show(); }
                }),
                travelRow));
            s.Children.Add(warn); s.Children.Add(overlap); overlap.Margin = warn.Margin = new Thickness(14, -8, 14, 12);

            // Calendar and colour.
            var homes = CalendarApp.Writable.Where(x => !series || (x.Kind == CalendarKind.Windows) == Mac()).ToList();
            string Called(CalendarInfo x) => x.Name + (x.Kind == CalendarKind.Windows && CalendarApp.Accounts.GetValueOrDefault(x.Id) is { Length: > 0 } a ? $"  ({a})" : "");
            var calRight = new StackPanel { Orientation = Orientation.Horizontal };
            var calDot = TimeKit.Dot(CalendarApp.Calendar(c.CalendarId)?.Color ?? "#007AFF");
            var calName = Ui.Text("", 15, Skin.SubText);
            calName.Margin = new Thickness(8, 0, 0, 0);
            calRight.Children.Add(calDot);
            calRight.Children.Add(calName);
            var colorRight = new StackPanel { Orientation = Orientation.Horizontal };
            var colorDot = TimeKit.Dot("#007AFF");
            var colorName = Ui.Text("", 15, Skin.SubText);
            colorName.Margin = new Thickness(8, 0, 0, 0);
            colorRight.Children.Add(colorDot);
            colorRight.Children.Add(colorName);
            Control? fileGroup = null, colorRow = null; colorRow = TimeKit.Row("Colour", colorRight, async () =>
                {
                    var picked = await Sheets.Show<string?>(d2 =>
                    {
                        var p = new StackPanel();
                        p.Children.Add(SheetHost.Header("Event colour"));
                        p.Children.Add(TimeKit.Swatches(c.Color ?? "", h => d2(h), allowNone: true));
                        var cancel = new GlassButton(null, "Cancel");
                        cancel.Click += () => d2(null);
                        p.Children.Add(SheetHost.Buttons(cancel));
                        return p;
                    }, 520);
                    if (picked is null) return;
                    c.Color = picked.Length == 0 ? null : picked; Home();
                });
            StackPanel files = new();
            void Home() { var x = CalendarApp.Calendar(c.CalendarId); calDot.Fill = TimeKit.Brush(x?.Color); calName.Text = x is null ? "" : Called(x); colorDot.Fill = TimeKit.Brush(c.Color ?? x?.Color); colorName.Text = c.Color is null ? "Calendar colour" : "Custom"; colorRow!.IsVisible = fileGroup!.IsVisible = !Mac(); Show(); }
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Calendar", calRight, async () =>
                {
                    int i = await TimeKit.PickOne(Sheets, "Calendar", homes.Select(Called).ToList(), homes.FindIndex(x => x.Id == c.CalendarId), series ? "A repeating event stays with the Mac's calendars or with your own; duplicate it to have it in the other." : null);
                    if (i < 0) return;
                    c.CalendarId = homes[i].Id; Home();
                }),
                colorRow));

            // Alerts.
            alerts = new StackPanel();
            void FillAlerts()
            {
                if (!filling) byHand = true; alerts!.Children.Clear(); bool way = c.Travel > 0 && !allDay && !Mac();
                foreach (int m in c.Alerts.OrderByDescending(x => x).ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(14, 2, 6, 2) };
                    var remove = new GlassButton(Glyph.Close, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
                    AutomationProperties.SetName(remove, "Remove alert");
                    remove.Click += () => { c.Alerts.Remove(m); FillAlerts(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    row.Children.Add(Ui.Text(CalendarApp.AlertText(m, allDay, way), 15));
                    alerts.Children.Add(row);
                }
                if (c.Alerts.Count < 5)
                {
                    var add = new GlassButton("sf:plus", c.Alerts.Count == 0 ? "Add an alert" : "Add another alert") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6) };
                    add.SetRest(Brushes.Transparent);
                    add.BorderThickness = new Thickness(0);
                    add.SetForeground(P.AccentText);
                    add.Click += async () =>
                    {
                        var choices = allDay ? CalendarApp.AllDayAlertChoices : CalendarApp.TimedAlertChoices;
                        int i = await TimeKit.PickOne(Sheets, "Alert", choices.Select(x => CalendarApp.AlertText(x, allDay, way)).Append("Other…").ToList(), -1); if (i < 0) return;
                        int m = i < choices.Length ? choices[i] : await OtherAlert(allDay) ?? int.MinValue; if (m != int.MinValue && !c.Alerts.Contains(m)) { c.Alerts.Add(m); FillAlerts(); }
                    };
                    alerts.Children.Add(add);
                }
            }
            allDaySwitch.Toggled += on =>
            {
                if (filling) return;
                // Alerts make sense differently for all-day events: switch to the defaults for the kind.
                c.Alerts = new List<int>(on ? S.DefaultAllDayAlerts : S.DefaultAlerts);
                FillAlerts();
            };
            FillAlerts();
            s.Children.Add(TimeKit.Caption("Alerts"));
            s.Children.Add(TimeKit.Group(alerts));

            var url = new GlassTextBox("URL", c.Url ?? "", 15);
            var notes = new GlassTextBox("Notes", c.Notes ?? "", 15) { Margin = new Thickness(0, 8, 0, 14) };
            notes.Box.AcceptsReturn = true;
            notes.Box.TextWrapping = TextWrapping.Wrap;
            notes.Box.MinHeight = 90;
            notes.Box.VerticalContentAlignment = VerticalAlignment.Top;
            s.Children.Add(url);
            s.Children.Add(notes);

            // Files.
            void FillFiles()
            {
                files.Children.Clear();
                foreach (var f in (c.Files ?? []).ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(14, 2, 6, 2) }; var remove = new GlassButton(Glyph.Close, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 }; AutomationProperties.SetName(remove, "Remove " + CalFiles.Name(f)); remove.Click += () => { c.Files!.Remove(f); if (c.Files.Count == 0) c.Files = null; FillFiles(); };
                    DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); var ic = Ui.Icon("sf:paperclip", 14, Skin.SubText); ic.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(ic, Dock.Left); row.Children.Add(ic); row.Children.Add(Ui.Text(CalFiles.Name(f), 15)); files.Children.Add(row);
                }
                var add = new GlassButton("sf:paperclip", "Attach a file…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6) }; add.SetRest(Brushes.Transparent); add.BorderThickness = new Thickness(0); add.SetForeground(P.AccentText);
                add.Click += async () => { foreach (var f in await Pick.Files(this, "Attach files")) try { (c.Files ??= new()).Add(await CalFiles.Add(f)); } catch (IOException x) { if (c.Files?.Count == 0) c.Files = null; Toast(x.Message); } FillFiles(); }; files.Children.Add(add);
            }
            FillFiles(); fileGroup = TimeKit.Group(files); s.Children.Add(fileGroup);
            Home(); byHand = false;
            title.Box.TextChanged += (_, _) => Read(); asTyped.Click += () => { plain = true; Read(); title.Box.Focus(); };

            var cancelB = new GlassButton(null, "Cancel");
            cancelB.Click += () => done(false);
            var save = new GlassButton(null, isNew ? "Add" : "Done", accent: true);
            void Commit()
            {
                if (isNew) Read(); if (allDay ? endDay < startDay : endDay + endTime < startDay + startTime) { Show(); return; }
                c.Title = title.Text.Trim();
                c.Location = location.Text.Trim().Length > 0 ? location.Text.Trim() : null;
                c.Url = url.Text.Trim().Length > 0 ? url.Text.Trim() : null;
                c.Notes = notes.Text.Trim().Length > 0 ? notes.Text.TrimEnd() : null;
                Give(); if (read is { } r) { c.Title = r.Title; c.Location ??= r.Location; c.Url ??= r.Url; } // (its times are in the rows already)
                if (Mac()) { c.Travel = null; c.Files = null; c.Color = null; }
                done(true);
            }
            save.Click += Commit;
            title.Box.KeyDown += (_, k) => { if (k.Key == Key.Enter) { k.Handled = true; Commit(); } };
            if (isNew) { var ask = new GlassButton("sf:person.badge.plus", "Add and invite people…"); ask.Click += () => { _thenInvite = true; Commit(); }; s.Children.Add(SheetHost.Buttons(ask, cancelB, save)); } else s.Children.Add(SheetHost.Buttons(cancelB, save));
            return TimeKit.Sheet(s, 780);
        }, 640);
        return ok == true ? c : null;
    }

    /// <summary>An alert at any distance, typed: "45 minutes", "3 days".</summary>
    async Task<int?> OtherAlert(bool allDay)
    {
        var said = await Sheets.Prompt("How long before?", allDay ? "For example 3 days or 6 weeks" : "For example 45 minutes, 3 hours or 6 weeks", "", "Add"); if (string.IsNullOrWhiteSpace(said)) return null;
        if (EventWords.Minutes(said) is not { } m) { Toast("That wasn't a length of time. Try “45 minutes”."); return null; }
        return allDay ? (int)Math.Ceiling(m / 1440.0) * 1440 - 540 : m; // (whole days before, at nine in the morning)
    }
}

/// <summary>Time zones by the name of a city, and lengths of time in words.</summary>
static class Zones
{
    static List<(TimeZoneInfo Zone, string City, string Area)>? _all;
    static List<(TimeZoneInfo Zone, string City, string Area)> All => _all ??= TimeZoneInfo.GetSystemTimeZones().Where(z => z.Id.Contains('/') && !z.Id.StartsWith("Etc/", StringComparison.Ordinal)).Select(z => { var p = z.Id.Split('/'); return (z, p[^1].Replace('_', ' '), p[0].Replace('_', ' ')); }).OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    public static string City(TimeZoneInfo z) => z.Id.Contains('/') ? z.Id.Split('/')[^1].Replace('_', ' ') : TimeZoneMap.IanaName(z) is { } n && n.Contains('/') ? n.Split('/')[^1].Replace('_', ' ') : z.Id == "UTC" ? "UTC" : z.StandardName;
    public static string Minutes(int m) => m < 60 ? $"{m} minutes" : m % 60 == 0 ? m == 60 ? "1 hour" : $"{m / 60} hours" : $"{m / 60} h {m % 60} min";
    static string Offset(TimeZoneInfo z) { var d = z.GetUtcOffset(DateTime.UtcNow) - TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow); return d == TimeSpan.Zero ? "same time as here" : (d > TimeSpan.Zero ? "+" : "−") + $"{Math.Abs((int)d.TotalHours)}{(d.Minutes != 0 ? ":" + Math.Abs(d.Minutes).ToString("00") : "")} h, now {TimeKit.Time(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, z))}"; }
    public static Task<TimeZoneInfo?> Pick(SheetHost sheets, string title, TimeZoneInfo? now, string? none = null) => sheets.Show<TimeZoneInfo?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(title)); var box = new GlassTextBox("Search for a city or region", "", 16); s.Children.Add(box); var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; var scroll = TimeKit.Scroll(list, 380); scroll.Height = 380; s.Children.Add(scroll);
        void Row(TimeZoneInfo z, string city, string area) { var d = new DockPanel { Margin = new Thickness(12, 8, 12, 8) }; var o = Ui.Text(Offset(z), 13, Skin.SubText); DockPanel.SetDock(o, Dock.Right); d.Children.Add(o); d.Children.Add(Ui.Text(city + (area == "" ? "" : "  · " + area), 15, Skin.Text, z.Id == now?.Id ? FontWeights.SemiBold : FontWeights.Normal)); list.Children.Add(TimeKit.Pressable(d, () => done(z), city)); }
        void Fill()
        {
            list.Children.Clear(); var q = box.Text.Trim(); if (q == "") { Row(TimeZoneInfo.Local, City(TimeZoneInfo.Local), "here"); if (now is not null && now.Id != TimeZoneInfo.Local.Id) Row(now, City(now), "chosen"); Row(TimeZoneInfo.Utc, "UTC", ""); foreach (var id in new[] { "America/New_York", "America/Los_Angeles", "Europe/London", "Europe/Paris", "Asia/Dubai", "Asia/Kolkata", "Asia/Shanghai", "Asia/Tokyo", "Australia/Sydney" }) if (id != TimeZoneInfo.Local.Id && id != now?.Id && TimeZoneMap.Find(id) is { } z) Row(z, City(z), ""); return; }
            var found = All.Where(x => x.City.Contains(q, StringComparison.CurrentCultureIgnoreCase) || x.Area.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) || x.Zone.StandardName.Contains(q, StringComparison.CurrentCultureIgnoreCase)).OrderBy(x => x.City.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).Take(60).ToList(); foreach (var x in found) Row(x.Zone, x.City, x.Area); if (found.Count == 0) list.Children.Add(Ui.Text("No time zone found. Try the biggest city near it.", 15, Skin.SubText, wrap: true));
        }
        box.Box.TextChanged += (_, _) => Fill(); box.Loaded += (_, _) => box.Box.Focus(); Fill(); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no)); return s;
    }, 520);
}
