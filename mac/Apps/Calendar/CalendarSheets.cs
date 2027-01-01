using System.Globalization;
using System.IO;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

public sealed partial class CalendarWindow
{
    // ───────── search ─────────

    async Task Search()
    {
        var picked = await Sheets.Show<Occurrence?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Search"));
            var box = new GlassTextBox("Events, places and notes", "", 17);
            s.Children.Add(box);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var scroll = TimeKit.Scroll(results, 460);
            scroll.Height = 460;
            s.Children.Add(scroll);
            List<Occurrence>? pool = null;
            void Fill()
            {
                results.Children.Clear();
                var q = box.Text.Trim();
                if (q.Length < 2) { results.Children.Add(Ui.Text("Type at least two letters.", 15, Skin.SubText)); return; }
                pool ??= CalendarApp.Occurrences(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(2), LayerDetail.Month);
                bool Match(string? t) => t is not null && t.Contains(q, StringComparison.CurrentCultureIgnoreCase);
                var found = pool.Where(o => Match(o.Event.Title) || Match(o.Event.Location) || Match(o.Event.Notes))
                    .OrderBy(o => o.Start < DateTime.Today ? 1 : 0).ThenBy(o => o.Start < DateTime.Today ? -o.Start.Ticks : o.Start.Ticks).Take(120).ToList();
                if (found.Count == 0) { results.Children.Add(Ui.Text("No events found.", 15, Skin.SubText)); return; }
                bool pastHeader = false;
                foreach (var o in found)
                {
                    if (o.Start < DateTime.Today && !pastHeader) { pastHeader = true; results.Children.Add(TimeKit.Caption("Past")); }
                    var occ = o;
                    results.Children.Add(EventRow(o, () => done(occ), date: true, sheet: true));
                }
            }
            box.Box.TextChanged += (_, _) => Fill();
            box.Loaded += (_, _) => box.Box.Focus();
            Fill();
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return s;
        }, 620);
        if (picked is null) return;
        ShowDay(picked.Start.Date);
        await ShowDetails(picked);
    }

    // ───────── calendars ─────────

    static string Count(CalendarInfo c) => CalendarApp.FeedCount(c) is var n && n == 1 ? "1 event" : n + " events";

    async Task ManageCalendars()
    {
        while (true)
        {
            var next = await Sheets.Show<string?>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Calendars"));
                SetChips(s, () => done("again"), () => done("sets"));
                void Section(string caption, IEnumerable<CalendarInfo> cals)
                {
                    var list = cals.ToList();
                    if (list.Count == 0) return;
                    s.Children.Add(TimeKit.Caption(caption));
                    var rows = new List<UIElement>();
                    foreach (var cal in list)
                    {
                        var g = new Grid { MinHeight = 56, Margin = new Thickness(14, 0, 8, 0) };
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        g.ColumnDefinitions.Add(new ColumnDefinition());
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var dot = TimeKit.Dot(cal.Color, 14);
                        dot.Margin = new Thickness(0, 0, 12, 0);
                        g.Children.Add(dot);
                        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        texts.Children.Add(Ui.Text(cal.Name + (cal == CalendarApp.NewCalendar ? "  (default)" : ""), 16));
                        string? detail = cal.Kind switch
                        {
                            CalendarKind.Subscription => cal.LastError is { } err ? "⚠ " + err : $"{Count(cal)} · " + (cal.LastRefreshUtc is { } r ? "updated " + Ago(r) : "not downloaded yet"),
                            CalendarKind.Windows => Count(cal) + (CalendarApp.Accounts.GetValueOrDefault(cal.Id) is { Length: > 0 } acc ? " · " + acc : "") + (cal.Writable ? "" : " · read-only"),
                            _ => $"{Count(cal)}",
                        };
                        if (detail is not null) texts.Children.Add(Ui.Text(detail, 12, cal.LastError is not null && cal.Kind == CalendarKind.Subscription ? TimeKit.Red : Skin.SubText));
                        var tap = TimeKit.Pressable(texts, () => done("edit:" + cal.Id), "Edit " + cal.Name);
                        tap.HorizontalContentAlignmentLeft = true;
                        Grid.SetColumn(tap, 1);
                        g.Children.Add(tap);
                        var sw = new ToggleSwitch(cal.Visible);
                        AutomationProperties.SetName(sw, "Show " + cal.Name);
                        sw.Toggled += on => { cal.Visible = on; CalendarApp.Save(); };
                        Grid.SetColumn(sw, 2);
                        g.Children.Add(sw);
                        rows.Add(g);
                    }
                    s.Children.Add(TimeKit.Group(rows.ToArray()));
                }
                Section("On this Mac", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Local));
                Section("Subscribed", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Subscription));
                Section("From the Mac's Calendar", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Windows));
                var mac = new ToggleSwitch(S.MacCalendars);
                AutomationProperties.SetName(mac, "The Mac's own calendars");
                mac.Toggled += async on => { bool ok = await CalendarApp.SetMacCalendars(on); if (on && !ok && done is not null) done("mac"); else done?.Invoke("again"); };
                s.Children.Add(TimeKit.Group(TimeKit.Row("The Mac's own calendars", mac)));
                var about = Ui.Text(S.MacCalendars && CalendarApp.MacStatus.Length > 0 ? CalendarApp.MacStatus : "Shows iCloud, Google, Exchange and other calendars from System Settings, and lets you add and change events in them. macOS asks you first. Nothing is changed until you change it.", 12, Skin.SubText, wrap: true);
                about.Margin = new Thickness(14, -6, 14, 12);
                s.Children.Add(about);
                if (S.MacCalendars)
                {
                    s.Children.Add(TimeKit.Group(SwitchRow("Alerts for the Mac's calendars from here", "The Mac's own Calendar app shows these already. Switch this on only if you've switched its notifications off, or every alert comes twice.", S.MacAlerts, v => { S.MacAlerts = v; CalendarApp.Save(); })));
                    ((Border)s.Children[^1]).Padding = new Thickness(14, 0, 14, 10);
                }
                if (CalendarApp.TasksThere) { s.Children.Add(TimeKit.Caption("Arctolite Reminders")); var tasks = TimeKit.Group(SwitchRow("Reminders with a date", "They can be ticked off here; everything else about them is changed in Reminders.", S.Reminders, CalendarApp.ShowTasks)); tasks.Padding = new Thickness(14, 0, 14, 10); s.Children.Add(tasks); }
                LayerSection(s, id => done("layer:" + id));
                var add = new GlassButton(Glyph.Add, "Add Calendar");
                add.Click += () => done("add");
                var sub = new GlassButton(Glyph.Globe, "Subscribe…");
                sub.Click += () => done("subscribe");
                var close = new GlassButton(null, "Done", accent: true);
                close.Click += () => done(null);
                s.Children.Add(SheetHost.Buttons(add, sub, close));
                return TimeKit.Sheet(s, 760);
            }, 600);
            if (next is null) return;
            if (next == "again") continue;
            if (next == "sets") { await SaveSet(); continue; }
            if (next == "mac")
            {
                if (await Sheets.Confirm("The Mac's calendars can't be read", CalendarApp.MacStatus, "Open Settings…")) MacCalendars.OpenSettings();
                await CalendarApp.SetMacCalendars(false);
                continue;
            }
            if (next == "add") await EditCalendar(null);
            else if (next == "subscribe") { await Subscribe(null); }
            else if (next.StartsWith("edit:") && CalendarApp.Calendar(next[5..]) is { } cal) await EditCalendar(cal);
            else if (next.StartsWith("layer:") && Enum.TryParse<Arctolite.Core.Apps.Calendar.CalendarLayer>(next[6..], out var layer)) await EditLayer(layer);
        }
    }

    static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago" : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : utc.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }

    static readonly (string label, int minutes)[] RefreshChoices = { ("Every 15 minutes", 15), ("Every hour", 60), ("Every 6 hours", 360), ("Every day", 1440), ("Every week", 10080) };

    async Task EditCalendar(CalendarInfo? existing)
    {
        var c = existing ?? new CalendarInfo { Name = "", Color = TimeKit.Colors[(CalendarApp.Data.Calendars.Count * 4) % TimeKit.Colors.Length] };
        string name = c.Name, color = c.Color, url = c.Url ?? "";
        int refresh = c.RefreshMinutes;
        bool alerts = c.Alerts, makeDefault = existing is not null && existing == CalendarApp.NewCalendar;
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New Calendar" : c.Kind == CalendarKind.Subscription ? "Subscription" : "Calendar"));
            var box = new GlassTextBox("Name", name, 18);
            box.Box.TextChanged += (_, _) => name = box.Text;
            box.Loaded += (_, _) => { if (existing is null) box.Box.Focus(); };
            if (c.Kind == CalendarKind.Windows) s.Children.Add(Ui.Text(c.Name + "\nFrom " + (CalendarApp.Accounts.GetValueOrDefault(c.Id) is { Length: > 0 } acc ? acc : "the Mac's Calendar") + ". Rename it in the Calendar app; the colour you choose here stays here.", 15, Skin.SubText, wrap: true)); else s.Children.Add(box);
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, h => color = h));
            if (c.Kind == CalendarKind.Subscription)
            {
                var urlBox = new GlassTextBox("Address (https:// or webcal://)", url, 14) { Margin = new Thickness(0, 10, 0, 10) };
                urlBox.Box.TextChanged += (_, _) => url = urlBox.Text;
                s.Children.Add(urlBox);
                var chips = new ChoiceChips(RefreshChoices.Select(r => r.label).ToList(), Math.Max(0, Array.FindIndex(RefreshChoices, r => r.minutes == refresh)));
                chips.SelectionChanged += i => refresh = RefreshChoices[i].minutes;
                s.Children.Add(TimeKit.Caption("Refresh"));
                s.Children.Add(chips);
                var alertSwitch = new ToggleSwitch(alerts);
                alertSwitch.Toggled += on => alerts = on;
                s.Children.Add(TimeKit.Group(TimeKit.Row("Alerts from this calendar", alertSwitch)));
                if (c.LastError is not null) s.Children.Add(Ui.Text("Last refresh: " + c.LastError, 13, TimeKit.Red, wrap: true));
            }
            if (!c.ReadOnly)
            {
                var def = new ToggleSwitch(makeDefault);
                def.Toggled += on => makeDefault = on;
                var g = TimeKit.Group(TimeKit.Row("Default for new events", def));
                g.Margin = new Thickness(0, 12, 0, 0);
                s.Children.Add(g);
            }
            var buttons = new List<GlassButton>();
            if (existing is not null && (existing.Kind != CalendarKind.Local || CalendarApp.LocalCalendars.Count() > 1))
            {
                var del = new GlassButton(Glyph.Delete, existing.Kind == CalendarKind.Subscription ? "Unsubscribe" : existing.Kind == CalendarKind.Windows ? "Hide" : "Delete", danger: true);
                del.Click += () => done("delete");
                buttons.Add(del);
            }
            if (existing?.Kind == CalendarKind.Subscription)
            {
                var r = new GlassButton(Glyph.Refresh, null, circle: true);
                AutomationProperties.SetName(r, "Refresh now");
                r.ToolTip = "Refresh now";
                r.Click += () => done("refresh");
                buttons.Add(r);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () => { if (name.Trim().Length > 0) done("save"); };
            buttons.Add(cancel);
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            return TimeKit.Sheet(s, 720);
        }, 560);
        if (result is null) return;
        if (result == "delete" && existing is not null)
        {
            if (existing.Kind == CalendarKind.Windows) { existing.Visible = false; CalendarApp.Save(); return; }
            int n = CalendarApp.FeedCount(existing);
            if (!await Sheets.Confirm(existing.Kind == CalendarKind.Subscription ? $"Unsubscribe from “{existing.Name}”?" : $"Delete “{existing.Name}”?",
                    existing.Kind == CalendarKind.Subscription ? "Its events disappear from this Mac; the calendar itself isn't changed." : $"Its {n} event{(n == 1 ? "" : "s")} will be deleted too.", existing.Kind == CalendarKind.Subscription ? "Unsubscribe" : "Delete", danger: true)) return;
            CalendarApp.RemoveCalendar(existing); if (existing.Kind == CalendarKind.Local) Toast($"Deleted “{existing.Name}”", "Undo", UndoIt());
            return;
        }
        c.Name = name.Trim().Length > 0 ? name.Trim() : c.Name;
        c.Color = color;
        bool urlChanged = c.Kind == CalendarKind.Subscription && url.Trim().Length > 0 && url.Trim() != c.Url;
        if (c.Kind == CalendarKind.Subscription) { c.RefreshMinutes = refresh; c.Alerts = alerts; if (urlChanged) { c.Url = url.Trim(); c.ETag = null; } }
        if (existing is null) CalendarApp.Data.Calendars.Add(c);
        if (!c.ReadOnly && makeDefault) S.DefaultCalendarId = c.Id;
        else if (!c.ReadOnly && !makeDefault && S.DefaultCalendarId == c.Id) S.DefaultCalendarId = null;
        CalendarApp.Save();
        if (result == "refresh" || urlChanged)
        {
            Toast("Refreshing " + c.Name + "…");
            var err = await CalendarApp.Refresh(c, force: true);
            Toast(err is null ? $"{c.Name}: {Count(c)}" : "Couldn't refresh: " + err);
        }
    }

    static readonly (string name, string id)[] Holidays =
    {
        ("United States", "en.usa"), ("United Kingdom", "en.uk"), ("Canada", "en.canadian"), ("Australia", "en.australian"),
        ("Ireland", "en.irish"), ("India", "en.indian"), ("Germany", "de.german"), ("France", "fr.french"), ("Spain", "es.spain"),
        ("Italy", "it.italian"), ("Netherlands", "nl.dutch"), ("Brazil", "pt.brazilian"), ("Japan", "ja.japanese"), ("Mexico", "es.mexican"),
    };

    /// <summary>Subscribes to a calendar on the web (Outlook / Google / iCloud links, webcal://, holidays).</summary>
    public async Task Subscribe(string? url)
    {
        string address = url ?? "", name = "";
        string color = TimeKit.Colors[(CalendarApp.Data.Calendars.Count * 5 + 3) % TimeKit.Colors.Length];
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Subscribe to a calendar",
                "Paste a calendar's address. Outlook: Settings › Calendar › Shared calendars › Publish (ICS link). Google: a calendar's settings › Secret address in iCal format. iCloud: share the calendar as a Public Calendar."));
            var box = new GlassTextBox("https://… or webcal://…", address, 15);
            box.Box.TextChanged += (_, _) => address = box.Text;
            box.Loaded += (_, _) => box.Box.Focus();
            s.Children.Add(box);
            var nameBox = new GlassTextBox("Name (optional — taken from the calendar)", name, 15) { Margin = new Thickness(0, 8, 0, 0) };
            nameBox.Box.TextChanged += (_, _) => name = nameBox.Text;
            s.Children.Add(nameBox);
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, h => color = h));
            s.Children.Add(TimeKit.Caption("Holidays"));
            var wrap = new WrapPanel();
            foreach (var (country, id) in Holidays)
            {
                var b = new GlassButton(null, country) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () =>
                {
                    box.Text = $"https://calendar.google.com/calendar/ical/{id}%23holiday%40group.v.calendar.google.com/public/basic.ics";
                    nameBox.Text = "Holidays in " + country;
                };
                wrap.Children.Add(b);
            }
            s.Children.Add(wrap);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var ok = new GlassButton(null, "Subscribe", accent: true);
            ok.Click += () => { if (address.Trim().Length > 6) done(true); };
            box.Box.KeyDown += (_, k) => { if (k.Key == Key.Enter && address.Trim().Length > 6) done(true); };
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return TimeKit.Sheet(s, 760);
        }, 620);
        if (go != true) return;
        Toast("Downloading the calendar…");
        var (cal, err) = await CalendarApp.AddSubscription(address, name, color);
        if (err is not null)
        {
            if (await Sheets.Confirm("Couldn't subscribe", err + "\n\nKeep the subscription and try again later?", "Keep it")) return;
            CalendarApp.RemoveCalendar(cal);
            return;
        }
        Toast($"Subscribed to {cal.Name}: {Count(cal)}");
    }
}
