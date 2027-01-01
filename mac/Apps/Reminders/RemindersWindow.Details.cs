using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Everything about one reminder, in a sheet.</summary>
public sealed partial class RemindersWindow
{
    static readonly int[] Earlies = [0, 5, 10, 15, 30, 60, 120, 1440, 2880, 10080];

    internal async Task EditReminder(Reminder r)
    {
        static Reminder Copy(Reminder x) => JsonSerializer.Deserialize<Reminder>(JsonSerializer.Serialize(x))!;
        var e = Copy(r); var was = Copy(r); // only what is changed here is written back: Apple Reminders may change the rest meanwhile
        var subtasks = D.Items.Where(x => x.ParentId == r.Id).OrderBy(x => x.Order).ToList();
        var newSubs = new List<string>();
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Details"));
            var title = new GlassTextBox("Title", e.Title, 18);
            var notes = new GlassTextBox("Notes", e.Notes ?? "", 15) { Margin = new Thickness(0, 8, 0, 0) };
            notes.Box.AcceptsReturn = true;
            notes.Box.TextWrapping = TextWrapping.Wrap;
            notes.Box.MinHeight = 80;
            notes.Box.VerticalContentAlignment = VerticalAlignment.Top;
            var url = new GlassTextBox("URL", e.Url ?? "", 15) { Margin = new Thickness(0, 8, 0, 0) };
            var tags = new GlassTextBox("Tags, such as #home #garden", string.Join(" ", (e.Tags ?? []).Select(t => "#" + t)), 15) { Margin = new Thickness(0, 8, 0, 14) };
            foreach (var b in new[] { title, notes, url, tags }) s.Children.Add(b);
            if (RemindersApp.AllTags.Where(t => !e.HasTag(t)).Take(12).ToList() is { Count: > 0 } known)
            {
                tags.Margin = new Thickness(0, 8, 0, 6);
                var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                foreach (var t in known) { var b = new GlassButton(null, "#" + t) { Margin = new Thickness(0, 0, 6, 6) }; b.Click += () => { tags.Text = (tags.Text.Trim() + " #" + t).Trim(); chips.Children.Remove(b); }; chips.Children.Add(b); }
                s.Children.Add(chips);
            }

            var dateSwitch = new ToggleSwitch(e.Due is not null);
            var timeSwitch = new ToggleSwitch(e.Due is not null && e.HasTime);
            var dateButton = new GlassButton(null, "") { MinWidth = 150 };
            var timeButton = new GlassButton(null, "") { MinWidth = 110 };
            var repeatText = Ui.Text("", 15, Skin.SubText);
            var earlyText = Ui.Text("", 15, Skin.SubText);
            Control? fromRow = null;
            void Show()
            {
                dateButton.Text = e.Due is { } d ? d.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) : "";
                timeButton.Text = e.Due is { } t && e.HasTime ? TimeKit.Time(t) : "";
                dateButton.Visibility = e.Due is null ? Visibility.Collapsed : Visibility.Visible;
                timeButton.Visibility = e.HasTime && e.Due is not null ? Visibility.Visible : Visibility.Collapsed;
                repeatText.Text = RepeatPicker.Describe(e.RRule, e.Due ?? DateTime.Today);
                earlyText.Text = QuickWords.EarlyText(e.Early ?? 0);
                fromRow?.SetValue(IsVisibleProperty, !string.IsNullOrEmpty(e.RRule)); // (only where it means something)
            }
            dateSwitch.Toggled += on => { e.Due = on ? (e.Due ?? DateTime.Today) : null; if (!on) { e.HasTime = false; timeSwitch.IsOn = false; e.RRule = null; e.Early = null; } Show(); };
            timeSwitch.Toggled += on =>
            {
                if (on) { e.Due = (e.Due ?? DateTime.Today).Date + (DateTime.Now.TimeOfDay.Hours + 1 is var h && h < 24 ? TimeSpan.FromHours(h) : TimeSpan.FromHours(9)); e.HasTime = true; dateSwitch.IsOn = true; }
                else { e.HasTime = false; if (e.Due is { } d) e.Due = d.Date; }
                Show();
            };
            dateButton.Click += async () => { if (await TimeKit.PickDate(Sheets, e.Due ?? DateTime.Today) is { } d) { e.Due = d.Date + (e.HasTime && e.Due is { } old ? old.TimeOfDay : TimeSpan.Zero); Show(); } };
            timeButton.Click += async () => { if (await TimeKit.PickTime(Sheets, e.Due?.TimeOfDay ?? TimeSpan.FromHours(9)) is { } t) { e.Due = (e.Due ?? DateTime.Today).Date + t; Show(); } };
            var dateRight = new StackPanel { Orientation = Orientation.Horizontal };
            dateRight.Children.Add(dateButton);
            dateButton.Margin = new Thickness(0, 0, 10, 0);
            dateRight.Children.Add(dateSwitch);
            var timeRight = new StackPanel { Orientation = Orientation.Horizontal };
            timeButton.Margin = new Thickness(0, 0, 10, 0);
            timeRight.Children.Add(timeButton);
            timeRight.Children.Add(timeSwitch);
            Show();
            var fromDone = new ToggleSwitch(e.FromDone == true); fromDone.Toggled += on => e.FromDone = on ? true : null; AutomationProperties.SetName(fromDone, "Count from when it's done");
            void NeedsDate() { if (e.Due is null) { e.Due = DateTime.Today; dateSwitch.IsOn = true; } }
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Date", dateRight, null, "\uE787", TimeKit.Red),
                TimeKit.Row("Time", timeRight, null, "\uE823", TimeKit.Brush("#007AFF")),
                TimeKit.Row("Repeat", repeatText, async () =>
                {
                    var (ok, rule) = await RepeatPicker.Pick(Sheets, e.RRule, e.Due ?? DateTime.Today);
                    if (!ok) return;
                    e.RRule = rule;
                    if (rule is not null) NeedsDate();
                    Show();
                }, "\uE8EE", TimeKit.Brush("#8E8E93")),
                TimeKit.Row("Early reminder", earlyText, async () =>
                {
                    int i = await TimeKit.PickOne(Sheets, "Early reminder", Earlies.Select(QuickWords.EarlyText).ToList(), Array.IndexOf(Earlies, e.Early ?? 0), "Told about then, and again when it's due.");
                    if (i < 0) return;
                    e.Early = Earlies[i] == 0 ? null : Earlies[i];
                    if (e.Early is not null) NeedsDate();
                    Show();
                }, "sf:bell", TimeKit.Brush("#5856D6"))));
            var from = new DockPanel { Margin = new Thickness(4, 0, 4, 14) }; DockPanel.SetDock(fromDone, Dock.Right); from.Children.Add(fromDone);
            var fromWords = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; fromWords.Children.Add(Ui.Text("Count from when it's done", 15)); fromWords.Children.Add(Ui.Text("“Every 3 days” then means three days after you ticked it off, not after its date.", 12, Skin.SubText, wrap: true)); from.Children.Add(fromWords);
            fromRow = from; s.Children.Add(from); Show();

            var flag = new ToggleSwitch(e.Flagged);
            flag.Toggled += on => e.Flagged = on;
            var prio = new Segmented(new[] { "None", "Low", "Medium", "High" }, (int)e.Priority, Skin.GlassFill, Skin.AccentBrush, Skin.Text);
            prio.Changed += i => e.Priority = (ReminderPriority)i;
            var lists = RemindersApp.Lists.ToList();
            var listName = Ui.Text(RemindersApp.List(e.ListId)?.Name ?? "", 15, Skin.SubText);
            var sectionName = Ui.Text("", 15, Skin.SubText);
            void ShowSection() => sectionName.Text = RemindersApp.List(e.ListId)?.Sections?.FirstOrDefault(x => x.Id == e.SectionId)?.Name ?? "None";
            ShowSection();
            var rows = new List<UIElement>
            {
                TimeKit.Row("Flag", flag, null, "\uE7C1", TimeKit.Orange),
                TimeKit.Row("Priority", prio, null, "sf:exclamationmark", TimeKit.Red),
                TimeKit.Row("List", listName, e.ParentId is not null ? null : async () =>
                {
                    int i = await TimeKit.PickOne(Sheets, "List", lists.Select(l => l.Name).ToList(), lists.FindIndex(l => l.Id == e.ListId));
                    if (i >= 0) { e.ListId = lists[i].Id; listName.Text = lists[i].Name; ShowSection(); }
                }, "\uE8FD", TimeKit.Brush(RemindersApp.List(e.ListId)?.Color)),
            };
            if (e.ParentId is null && RemindersApp.List(e.ListId)?.Sections is { Count: > 0 })
                rows.Add(TimeKit.Row("Section", sectionName, async () => { if (await PickSection(e.ListId, e.SectionId) is { } to) { e.SectionId = to == "" ? null : to; ShowSection(); } }, "sf:rectangle.split.1x2", TimeKit.Brush("#30B0C7")));
            s.Children.Add(TimeKit.Group(rows.ToArray()));

            // Pictures.
            s.Children.Add(TimeKit.Caption("Pictures"));
            var pics = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            void FillPictures()
            {
                pics.Children.Clear();
                foreach (var n in e.Pictures ?? [])
                {
                    var cell = new Grid(); cell.Children.Add(Pictures.Thumb(n, 84, () => Mac.OpenFile(Pictures.At(n))));
                    var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 10) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, 0, 0) };
                    AutomationProperties.SetName(x, "Remove picture"); x.Click += () => { e.Pictures!.Remove(n); if (e.Pictures.Count == 0) e.Pictures = null; FillPictures(); }; cell.Children.Add(x); pics.Children.Add(cell);
                }
                var add = new GlassButton("sf:photo.badge.plus", "Add…") { Margin = new Thickness(0, 4, 8, 0), Height = 44 }; AutomationProperties.SetName(add, "Add picture");
                add.Click += async () => { foreach (var f in await Pick.Files(this, "Add pictures", "Pictures", true, Pictures.Kinds)) if (await Pictures.Add(f) is { } n) (e.Pictures ??= []).Add(n); else Toast("“" + Path.GetFileName(f) + "” isn't a picture that can be read."); FillPictures(); }; pics.Children.Add(add);
                var paste = new GlassButton("sf:doc.on.clipboard", "Paste") { Margin = new Thickness(0, 4, 0, 0), Height = 44 }; AutomationProperties.SetName(paste, "Paste picture");
                paste.Click += async () => { if (Clipboard is { } c && await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(c) is { } bmp && Pictures.Add(bmp) is { } n) { (e.Pictures ??= []).Add(n); FillPictures(); } else Toast("There's no picture on the clipboard."); }; pics.Children.Add(paste);
            }
            FillPictures();
            s.Children.Add(pics);

            if (e.ParentId is null)
            {
                s.Children.Add(TimeKit.Caption("Subtasks"));
                var subList = new StackPanel();
                void FillSubs()
                {
                    subList.Children.Clear();
                    foreach (var st in subtasks)
                    {
                        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                        var check = new GlassCheckBox(st.Title, null, st.Completed);
                        check.Changed += on => { st.Completed = on; st.CompletedAt = on ? DateTime.Now : null; };
                        var del = new GlassButton(Glyph.Delete, null, circle: true);
                        AutomationProperties.SetName(del, "Delete subtask");
                        del.Click += () => { D.Items.Remove(st); RemindersApp.Bin(st); subtasks.Remove(st); FillSubs(); };
                        DockPanel.SetDock(del, Dock.Right);
                        row.Children.Add(del);
                        row.Children.Add(check);
                        subList.Children.Add(row);
                    }
                    foreach (var n in newSubs) subList.Children.Add(Ui.Text("• " + n, 15));
                }
                FillSubs();
                s.Children.Add(subList);
                var addSub = new GlassTextBox("Add a subtask and press Enter", "", 15) { Margin = new Thickness(0, 4, 0, 14) };
                addSub.Box.KeyDown += (_, k) =>
                {
                    if (k.Key != Key.Enter || addSub.Text.Trim().Length == 0) return;
                    k.Handled = true;
                    newSubs.Add(addSub.Text.Trim());
                    addSub.Text = "";
                    FillSubs();
                };
                s.Children.Add(addSub);
            }
            var shared = AppleSync.Shared(e.ListId) && e.ParentId is null;
            var info = Ui.Text($"Made {e.Created:d MMM yyyy}" + (shared ? ". Flags, tags, sections, pictures and subtasks stay in this app: macOS doesn't let other apps put them into Apple Reminders." : ""), 12, Skin.SubText, wrap: true);
            s.Children.Add(info);

            var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
            del.Click += () => done("delete");
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () =>
            {
                e.Title = title.Text.Trim().Length > 0 ? title.Text.Trim() : e.Title;
                e.Notes = notes.Text.Trim().Length > 0 ? notes.Text.Trim() : null;
                e.Url = url.Text.Trim().Length > 0 ? url.Text.Trim() : null;
                var typed = TagsIn(tags.Text);
                e.Tags = typed.Count > 0 ? typed : null;
                done("save");
            };
            s.Children.Add(SheetHost.Buttons(del, cancel, save));
            title.Loaded += (_, _) => title.Box.Focus();
            this.EnterSaves(title.Box, save);
            return TimeKit.Sheet(s, 760);
        }, 620);
        if (result == "delete") { Delete(r); return; }
        if (result != "save") { RemindersApp.Save(reschedule: false); return; } // subtasks ticked in the sheet stay ticked
        if (e.Title != was.Title) r.Title = e.Title;
        if (e.Notes != was.Notes) r.Notes = e.Notes;
        if (e.Url != was.Url) r.Url = e.Url;
        if (e.Due != was.Due || e.HasTime != was.HasTime || e.RRule != was.RRule) { r.Due = e.Due; r.HasTime = e.HasTime && e.Due is not null; r.RRule = e.Due is null ? null : e.RRule; }
        r.FromDone = r.RRule is null ? null : e.FromDone;
        if (e.Priority != was.Priority) r.Priority = e.Priority;
        r.Flagged = e.Flagged; r.Early = e.Early; r.Tags = e.Tags; r.Pictures = e.Pictures; r.SectionId = e.SectionId;
        if (e.ListId != was.ListId && RemindersApp.List(e.ListId) is { } to) Move([r], to, false);
        foreach (var n in newSubs) D.Items.Add(new Reminder { Title = n, ListId = r.ListId, ParentId = r.Id, Order = RemindersApp.NextOrder(r.ListId) });
        RemindersApp.Save();
    }
    void EnterSaves(TextBox box, GlassButton save) => box.KeyDown += (_, k) => { if (k.Key == Key.Enter) { k.Handled = true; save.Raise(); } };

    /// <summary>"#home, garden" as tags.</summary>
    internal static List<string> TagsIn(string text) => text.Split([' ', ',', '#', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
}
