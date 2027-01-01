using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Several at once, sections, smart lists, templates, sharing and printing, and the further settings.</summary>
public sealed partial class RemindersWindow
{
    bool Typing => FocusManager?.GetFocusedElement() is TextBox { Text.Length: > 0 };
    void UndoLast() { if (RemindersApp.Undo()) Toast("Taken back", "Redo", () => RemindersApp.Redo()); else Toast("Nothing to undo"); }

    // ───────── several at once ─────────

    readonly HashSet<string> _chosen = new(); bool _selecting; string? _lastChosen; readonly StackPanel _selectBar = new() { IsVisible = false }; readonly StackPanel _quickBar;
    internal bool Selecting => _selecting;
    internal bool IsChosen(Reminder r) => _chosen.Contains(r.Id);
    void StartSelecting(Reminder? r) { if (S.Selected == "smart:Deleted") return; _selecting = true; _chosen.Clear(); if (r is not null) { _chosen.Add(r.Id); _lastChosen = r.Id; } BuildContent(); }
    void StopSelecting(bool draw = true) { if (!_selecting) return; _selecting = false; _chosen.Clear(); _lastChosen = null; if (draw) BuildContent(); }
    /// <param name="range">Everything from the last one chosen to this (⇧).</param>
    internal void Pick_(Reminder r, bool range)
    {
        if (!_selecting) { _selecting = true; _chosen.Clear(); }
        if (range && _lastChosen is { } from) { var all = Current().Items; int a = all.FindIndex(x => x.Id == from), b = all.FindIndex(x => x.Id == r.Id); if (a >= 0 && b >= 0) for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _chosen.Add(all[i].Id); }
        else if (!_chosen.Remove(r.Id)) _chosen.Add(r.Id);
        _lastChosen = r.Id; double y = _scroll.Offset.Y; BuildContent(); Dispatcher.UIThread.Post(() => _scroll.Offset = new Vector(0, y));
    }
    List<Reminder> Chosen() => D.Items.Where(r => _chosen.Contains(r.Id)).ToList();
    void BuildSelectBar(Shown v)
    {
        _selectBar.IsVisible = _selecting; _selectBar.Children.Clear(); if (!_selecting) return; int n = _chosen.Count;
        var bar = new WrapPanel(); void B(string glyph, string text, Action act, bool danger = false, bool always = false) { var b = new GlassButton(glyph, text, danger: danger) { Margin = new Thickness(0, 6, 8, 0), IsEnabled = always || n > 0 }; b.Click += act; bar.Children.Add(b); }
        void Done(string said) { RemindersApp.Save(); var step = RemindersApp.LastStep; StopSelecting(); Toast(said, "Undo", () => RemindersApp.Undo(step)); } string Many(int k) => k == 1 ? "1 reminder" : $"{k} reminders";
        B(Glyph.Check, "Complete", () => { var l = Chosen(); foreach (var r in l.Where(r => !r.Completed)) ReminderLogic.Complete(r, DateTime.Now); Done("Completed " + Many(l.Count)); });
        B("\uE787", "Date…", async () => { if (await TimeKit.PickDate(Sheets, DateTime.Today) is not { } d) return; var l = Chosen(); foreach (var r in l) r.Due = d.Date + (r.HasTime && r.Due is { } t ? t.TimeOfDay : TimeSpan.Zero); Done($"{Many(l.Count)} moved to {d.ToString("ddd d MMM", CultureInfo.CurrentCulture)}"); });
        B("sf:folder", "Move…", () => _ = MoveTo(Chosen()));
        B("\uE7C1", "Flag", () => { var l = Chosen(); bool on = l.Any(r => !r.Flagged); foreach (var r in l) r.Flagged = on; Done((on ? "Flagged " : "Unflagged ") + Many(l.Count)); });
        B("sf:tag", "Tag…", async () => { if (await Sheets.Prompt("Add tags", "Such as #home #garden", "", "Add") is not { } t || TagsIn(t) is not { Count: > 0 } add) return; var l = Chosen(); foreach (var r in l) foreach (var x in add) if (!r.HasTag(x)) (r.Tags ??= []).Add(x); Done("Tagged " + Many(l.Count)); });
        B("sf:square.and.arrow.up", "Share…", () => Share(_selectBar, ListText.Of(Chosen())));
        B(Glyph.Delete, "Delete", () => { var l = Chosen(); foreach (var r in l) foreach (var x in D.Items.Where(x => x.Id == r.Id || x.ParentId == r.Id).ToList()) { D.Items.Remove(x); RemindersApp.Bin(x); } Done("Deleted " + Many(l.Count)); }, danger: true);
        B("", n == v.Items.Count && n > 0 ? "None" : "All", () => { if (n == v.Items.Count) _chosen.Clear(); else foreach (var r in v.Items) _chosen.Add(r.Id); BuildContent(); }, always: true); B("", "Done", () => StopSelecting(), always: true);
        _selectBar.Children.Add(Text(n == 0 ? "Click the reminders you want." : $"{n} selected", 14, sub: true)); _selectBar.Children.Add(bar);
    }

    async Task MoveTo(List<Reminder> all)
    {
        if (all.Count == 0) return; var lists = RemindersApp.Lists.ToList(); int i = await TimeKit.PickOne(Sheets, "Move to", lists.Select(l => l.Name).ToList(), all.Select(r => r.ListId).Distinct().Count() == 1 ? lists.FindIndex(l => l.Id == all[0].ListId) : -1); if (i >= 0) Move(all, lists[i]);
    }
    void Move(List<Reminder> all, ReminderList to, bool save = true)
    {
        foreach (var r in all.Where(r => r.ListId != to.Id || r.ParentId is not null)) { if (r.ParentId is not null && !all.Any(x => x.Id == r.ParentId)) r.ParentId = null; r.ListId = to.Id; r.SectionId = null; r.Order = RemindersApp.NextOrder(to.Id); foreach (var x in D.Items.Where(x => x.ParentId == r.Id)) x.ListId = to.Id; }
        if (!save) return; RemindersApp.Save(); var step = RemindersApp.LastStep; StopSelecting(); Toast($"Moved to “{to.Name}”", "Undo", () => RemindersApp.Undo(step));
    }
    void Duplicate(Reminder r)
    {
        Reminder Copy(Reminder x, string? parent) { var c = JsonSerializer.Deserialize<Reminder>(JsonSerializer.Serialize(x))!; c.Id = Guid.NewGuid().ToString("N"); c.Created = DateTime.Now; c.ParentId = parent; c.Order = x.Order + 0.5; D.Items.Add(c); return c; }
        var made = Copy(r, r.ParentId); foreach (var x in D.Items.Where(x => x.ParentId == r.Id).ToList()) Copy(x, made.Id); RemindersApp.Save();
    }

    // ───────── sections and order ─────────

    /// <summary>The section new reminders go into (its + was clicked).</summary>
    string? _section;
    Control SectionHead(ReminderList l, ReminderSection x, Brush color)
    {
        var d = new DockPanel { Margin = new Thickness(8, 16, 0, 2) }; GlassButton more = null!; more = IconButton(Glyph.More, "Section options", () => SectionMenu(l, x, more)); more.SetForeground(P.SubText); DockPanel.SetDock(more, Dock.Right); d.Children.Add(more);
        var add = IconButton(Glyph.Add, "Add to " + x.Name, () => { _section = _section == x.Id ? null : x.Id; BuildContent(); _quick.Box.Focus(); }); add.SetForeground(color); DockPanel.SetDock(add, Dock.Right); d.Children.Add(add); var t = Text(x.Name, 18, weight: FontWeights.Bold); t.Foreground = color; d.Children.Add(t);
        if (_section == x.Id) { var on = Text("New ones go here", 12, sub: true); on.Margin = new Thickness(0, 0, 6, 0); DockPanel.SetDock(on, Dock.Right); d.Children.Insert(2, on); } return d;
    }
    void SectionMenu(ReminderList l, ReminderSection x, Control at)
    {
        int n = l.Sections!.IndexOf(x); void To(int m) { l.Sections.RemoveAt(n); l.Sections.Insert(m, x); RemindersApp.Save(reschedule: false); }
        ShowMenu([new(Glyph.Edit, "Rename…", async () => { if (await Sheets.Prompt("Section", "Name", x.Name) is { } t && t.Trim().Length > 0) { x.Name = t.Trim(); RemindersApp.Save(reschedule: false); } }), new("sf:chevron.up", "Move up", () => To(n - 1), Enabled: n > 0), new("sf:chevron.down", "Move down", () => To(n + 1), Enabled: n < l.Sections.Count - 1), new("-", "-", null),
            new(Glyph.Delete, "Remove section (its reminders stay)", () => { l.Sections.Remove(x); if (l.Sections.Count == 0) l.Sections = null; foreach (var r in D.Items.Where(r => r.SectionId == x.Id)) r.SectionId = null; RemindersApp.Save(reschedule: false); var step = RemindersApp.LastStep; Toast("Section removed", "Undo", () => RemindersApp.Undo(step)); }, Danger: true)], at, x.Name);
    }
    async Task AddSection(ReminderList l) { if (await Sheets.Prompt("New section", "Name", "", "Add") is not { } t || t.Trim().Length == 0) return; (l.Sections ??= []).Add(new() { Name = t.Trim() }); RemindersApp.Save(reschedule: false); }
    /// <summary>"" for no section; null: cancelled.</summary>
    async Task<string?> PickSection(string listId, string? now) { if (RemindersApp.List(listId)?.Sections is not { Count: > 0 } all) return null; int i = await TimeKit.PickOne(Sheets, "Section", ["None", .. all.Select(x => x.Name)], all.FindIndex(x => x.Id == now) + 1); return i < 0 ? null : i == 0 ? "" : all[i - 1].Id; }
    async Task MoveToSection(Reminder r) { if (await PickSection(r.ListId, r.SectionId) is not { } to) return; r.SectionId = to == "" ? null : to; r.Order = RemindersApp.NextOrder(r.ListId); RemindersApp.Save(reschedule: false); }
    static string SortName(ReminderSort s) => s switch { ReminderSort.Due => "Due date", ReminderSort.Created => "Newest", ReminderSort.Priority => "Priority", ReminderSort.Title => "Title", _ => "My own order" };
    async Task PickSort(ReminderList l) { var all = Enum.GetValues<ReminderSort>(); int i = await TimeKit.PickOne(Sheets, "Sort by", all.Select(SortName).ToList(), (int)l.Sort, l.Rules is null ? "Arranging by dragging works in your own order." : null); if (i < 0) return; l.Sort = all[i]; RemindersApp.Save(reschedule: false); }

    // ───────── tags ─────────

    void TagMenu(string tag, Control at) => ShowMenu([new(Glyph.Edit, "Rename…", async () => { if (await Sheets.Prompt("Tag", "Name", tag) is { } t && TagsIn(t).FirstOrDefault() is { } to) { foreach (var r in D.Items.Where(r => r.HasTag(tag))) { r.Tags!.RemoveAll(x => x.Equals(tag, StringComparison.CurrentCultureIgnoreCase)); if (!r.HasTag(to)) r.Tags.Add(to); } foreach (var l in D.Lists) if (l.Rules?.Tags is { } q && q.RemoveAll(x => x.Equals(tag, StringComparison.CurrentCultureIgnoreCase)) > 0) q.Add(to); S.Selected = "tag:" + to; RemindersApp.Save(reschedule: false); } }),
        new(Glyph.Delete, "Remove from all reminders", () => { foreach (var r in D.Items.Where(r => r.HasTag(tag))) { r.Tags!.RemoveAll(x => x.Equals(tag, StringComparison.CurrentCultureIgnoreCase)); if (r.Tags.Count == 0) r.Tags = null; } S.Selected = "smart:Today"; RemindersApp.Save(reschedule: false); var step = RemindersApp.LastStep; Toast($"#{tag} removed", "Undo", () => RemindersApp.Undo(step)); }, Danger: true)], at, "#" + tag);

    // ───────── new lists: plain, smart, from a template ─────────

    void AddMenu(Control at)
    {
        var items = new List<MenuItemSpec> { new("\uE8FD", "New list…", () => _ = EditList(null)), new("sf:gearshape", "New smart list…", () => _ = EditSmart(null)), new("sf:doc.on.doc", "From a template…", () => _ = PickTemplate()) };
        if (!AppleSync.State.On) items.Add(new("sf:arrow.triangle.2.circlepath", "From Apple Reminders…", () => _ = AppleSheet())); ShowMenu(items, at);
    }

    async Task EditSmart(ReminderList? existing)
    {
        var q = existing?.Rules is { } had ? JsonSerializer.Deserialize<SmartRules>(JsonSerializer.Serialize(had))! : new SmartRules(); string name = existing?.Name ?? "", color = existing?.Color ?? "#AF52DE";
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(existing is null ? "New Smart List" : "Smart List", "It shows every reminder that fits, whatever list it is in.")); var count = Ui.Text("", 13, Skin.SubText, wrap: true); var save = new GlassButton(null, "Done", accent: true);
            void Now() { int n = D.Items.Count(r => !r.Completed && q.Shows(r, DateTime.Now)); count.Text = q.Empty ? "Choose at least one rule." : n == 1 ? "1 reminder fits now." : $"{n} reminders fit now."; save.IsEnabled = !q.Empty && name.Trim().Length > 0; }
            var box = new GlassTextBox("Name", name, 18); box.Box.TextChanged += (_, _) => { name = box.Text; Now(); }; box.Loaded += (_, _) => box.Box.Focus(); s.Children.Add(box);
            s.Children.Add(TimeKit.Caption("Shows reminders that fit")); var any = new ChoiceChips(["All of these", "Any of these"], q.AnyOf ? 1 : 0); any.SelectionChanged += i => { q.AnyOf = i == 1; Now(); }; s.Children.Add(any);
            s.Children.Add(TimeKit.Caption("Date")); DueRule[] dues = [DueRule.Any, DueRule.Today, DueRule.Tomorrow, DueRule.NextDays, DueRule.Overdue, DueRule.Set, DueRule.None]; var days = new GlassTextBox("Days", q.Days.ToString(CultureInfo.CurrentCulture)) { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = q.Due == DueRule.NextDays };
            var due = new ChoiceChips(["Any", "Today", "Tomorrow", "Next days", "Overdue", "Has a date", "No date"], Array.IndexOf(dues, q.Due)); due.SelectionChanged += i => { q.Due = dues[i]; days.IsVisible = q.Due == DueRule.NextDays; Now(); }; days.Box.TextChanged += (_, _) => { if (int.TryParse(days.Text, out int n) && n is > 0 and < 1000) q.Days = n; Now(); }; s.Children.Add(due); s.Children.Add(days);
            s.Children.Add(TimeKit.Caption("Tags")); var tags = new GlassTextBox("Such as #home #garden", string.Join(" ", q.Tags.Select(t => "#" + t))); tags.Box.TextChanged += (_, _) => { q.Tags = TagsIn(tags.Text); Now(); }; s.Children.Add(tags); var anyTag = new GlassCheckBox("One of the tags is enough", null, q.AnyTag); anyTag.Changed += v => { q.AnyTag = v; Now(); }; s.Children.Add(anyTag);
            s.Children.Add(TimeKit.Caption("Priority at least")); var prio = new ChoiceChips(["Any", "Low", "Medium", "High"], (int)q.Priority); prio.SelectionChanged += i => { q.Priority = (ReminderPriority)i; Now(); }; s.Children.Add(prio);
            s.Children.Add(TimeKit.Caption("Lists")); var lists = new WrapPanel(); foreach (var l in RemindersApp.Lists) { var b = new GlassButton(null, l.Name) { Margin = new Thickness(0, 4, 8, 4) }; b.SetAccent(q.Lists.Contains(l.Id)); b.Click += () => { if (!q.Lists.Remove(l.Id)) q.Lists.Add(l.Id); b.SetAccent(q.Lists.Contains(l.Id)); Now(); }; lists.Children.Add(b); } s.Children.Add(lists);
            s.Children.Add(TimeKit.Caption("Words in the title or notes")); var words = new GlassTextBox("Any", q.Words); words.Box.TextChanged += (_, _) => { q.Words = words.Text; Now(); }; s.Children.Add(words);
            var flag = new GlassCheckBox("Flagged", null, q.Flagged); flag.Changed += v => { q.Flagged = v; Now(); }; s.Children.Add(flag); var pics = new GlassCheckBox("Has pictures", null, q.Pictures); pics.Changed += v => { q.Pictures = v; Now(); }; s.Children.Add(pics);
            s.Children.Add(TimeKit.Caption("Colour")); s.Children.Add(TimeKit.Swatches(color, c => color = c)); s.Children.Add(count); Now();
            var cancel = new GlassButton(null, "Cancel"); cancel.Click += () => done(false); save.Click += () => done(true); s.Children.Add(SheetHost.Buttons(cancel, save)); return TimeKit.Sheet(s, 720);
        }, 580);
        if (ok != true) return; if (existing is null) { existing = new ReminderList { Order = D.Lists.Max(l => l.Order) + 1, Icon = "\uE713" }; D.Lists.Add(existing); S.Selected = existing.Id; } existing.Name = name.Trim(); existing.Color = color; existing.Rules = q; RemindersApp.Save(reschedule: false);
    }

    void SaveTemplate(ReminderList l)
    {
        var t = new ReminderTemplate { List = JsonSerializer.Deserialize<ReminderList>(JsonSerializer.Serialize(l))!, Items = JsonSerializer.Deserialize<List<Reminder>>(JsonSerializer.Serialize(D.Items.Where(r => r.ListId == l.Id && !r.Completed)))! }; foreach (var r in t.Items) { r.Due = null; r.HasTime = false; r.RRule = null; r.Early = null; r.Pictures = null; }
        (D.Templates ??= []).RemoveAll(x => x.List.Name == l.Name); D.Templates.Add(t); RemindersApp.Save(reschedule: false); Toast($"“{l.Name}” can be made again from + › From a template (without dates)");
    }
    async Task PickTemplate()
    {
        var chosen = await Sheets.Show<ReminderTemplate?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("New list from a template", D.Templates is { Count: > 0 } ? null : "There are none yet. Choose “Save as template” in a list's ⋯ menu: packing lists, routines, anything you make again.")); var l = new StackPanel(); void Fill()
            {
                l.Children.Clear(); foreach (var t in D.Templates ?? []) { var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) }; var x = new GlassButton(Glyph.Delete, null, circle: true) { Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(x, "Delete template"); x.Click += () => { D.Templates!.Remove(t); RemindersApp.Save(reschedule: false); Fill(); }; DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); var b = new GlassButton("\uE8FD", $"{t.List.Name}  ·  {t.Items.Count}") { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true }; AutomationProperties.SetName(b, t.List.Name); b.Click += () => done(t); row.Children.Add(b); l.Children.Add(row); }
            } Fill(); s.Children.Add(l); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no)); return TimeKit.Sheet(s);
        }, 460);
        if (chosen is null) return; var list = JsonSerializer.Deserialize<ReminderList>(JsonSerializer.Serialize(chosen.List))!; list.Id = Guid.NewGuid().ToString("N"); list.Order = D.Lists.Max(x => x.Order) + 1; var ids = chosen.Items.ToDictionary(r => r.Id, _ => Guid.NewGuid().ToString("N")); var sections = new Dictionary<string, string>(); foreach (var x in list.Sections ?? []) { var id = Guid.NewGuid().ToString("N"); sections[x.Id] = id; x.Id = id; }
        D.Lists.Add(list); foreach (var r in JsonSerializer.Deserialize<List<Reminder>>(JsonSerializer.Serialize(chosen.Items))!) { r.Id = ids[r.Id]; r.ListId = list.Id; r.ParentId = r.ParentId is { } p && ids.TryGetValue(p, out var np) ? np : null; r.SectionId = r.SectionId is { } sx && sections.TryGetValue(sx, out var nx) ? nx : null; r.Created = DateTime.Now; D.Items.Add(r); } S.Selected = list.Id; RemindersApp.Save();
    }

    // ───────── sharing and printing ─────────

    void Share(Control at, string text) { if (text.Length == 0) { Toast("There's nothing to share here."); return; } if (!ShareMenu.Text(at, text)) { _ = Ui.Copy(this, text); Toast("Copied as text"); } }
    void ShareShown() { var v = Current(); if (v.Items.Count == 0) { Toast("There's nothing to share here."); return; } Share(Actions.Children.OfType<Control>().Last(), ListText.Of(v.Items, v.Title)); }
    void PrintShown()
    {
        var v = Current(); if (v.Items.Count == 0) { Toast("There's nothing to print here."); return; } var now = DateTime.Now; var pdf = ListText.Pdf(v.Title, v.Items, r => r.Completed ? "Completed" : v.List?.Sections?.FirstOrDefault(x => x.Id == r.SectionId)?.Name ?? (v.Grouped ? Heading(r, v.Smart, now) : ""));
        LastPrinted = pdf; if (!Pdf.Print(pdf, v.Title, this) && !MacApp.Headless) Toast("The print window couldn't be opened.");
    }
    /// <summary>For the checks: what was printed last.</summary>
    internal static byte[]? LastPrinted { get; private set; }

    // ───────── recently deleted ─────────

    void BuildDeleted(List<Reminder> items)
    {
        if (items.Count == 0) { var t = Text("Nothing was deleted lately", 22, sub: true, weight: FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 90, 0, 0); _rows.Children.Add(t); return; }
        var all = new GlassButton(Glyph.Delete, "Delete all for good…", danger: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 10) }; all.Click += async () => { if (await Sheets.Confirm("Delete all of these for good?", "They can't be brought back after that.", "Delete", danger: true)) RemindersApp.Purge(D.Deleted!); }; _rows.Children.Add(all);
        foreach (var r in items)
        {
            var d = new DockPanel { Margin = new Thickness(8, 6), MinHeight = 44 }; var back = new GlassButton("sf:arrow.uturn.backward", "Put back"); AutomationProperties.SetName(back, "Put back " + r.Title); back.Click += () => { RemindersApp.PutBack(r); Toast($"“{r.Title}” is back in “{RemindersApp.List(r.ListId)?.Name}”"); }; DockPanel.SetDock(back, Dock.Right); d.Children.Add(back);
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }; s.Children.Add(Text(r.Title, 16, wrap: true)); s.Children.Add(Text($"{RemindersApp.List(r.ListId)?.Name ?? "Its list is gone"} · deleted {r.DeletedAt:d MMM}", 13, sub: true)); d.Children.Add(s); _rows.Children.Add(d); _rows.Children.Add(new Rectangle { Height = 1, Fill = P.Line, Margin = new Thickness(8, 0) });
        }
    }

    // ───────── further settings ─────────

    static Control Line(string title, string detail, Control right) { var g = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(right, Dock.Right); right.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(right); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }; x.Children.Add(Ui.Text(title, 14)); if (detail.Length > 0) x.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true)); g.Children.Add(x); return g; }
    void MoreSettings(StackPanel s)
    {
        s.Children.Add(SwitchRow("Number on the Dock icon", "How many are due today or overdue, while the app is open.", S.Badge, v => { S.Badge = v; RemindersApp.SaveSettings(); Stay.Update(); }));
        s.Children.Add(SettingsCaption("From any app"));
        s.Children.Add(SwitchRow("Stay in the menu bar", "Today's reminders behind a small icon. Closing the window then leaves the app running, without using the processor.", S.MenuBar, v => { S.MenuBar = v; RemindersApp.SaveSettings(); Stay.Update(); }));
        var keys = new GlassButton(null, Stay.KeyLabel); AutomationProperties.SetName(keys, "Change the shortcut"); var trouble = Ui.Text("", 12, TimeKit.Red, wrap: true); void Say() { keys.Text = Stay.KeyLabel; AutomationProperties.SetName(keys, "Change the shortcut"); trouble.Text = Stay.Trouble ?? ""; trouble.IsVisible = Stay.Trouble is not null; keys.IsEnabled = S.QuickEntry; }
        s.Children.Add(SwitchRow("Shortcut for a new reminder", "Opens a small bar over whatever you're doing. Works while the app runs: together with the menu bar icon, also without a window.", S.QuickEntry, v => { S.QuickEntry = v; RemindersApp.SaveSettings(); Stay.TakeKeys(); Stay.Update(); Say(); }));
        keys.Click += async () => { QuickKeys.Release(); if (await ShortcutSheet.Ask(Sheets, Stay.Keys, S.QuickKeyName, RemindersApp.UsualKeys, "R") is { } k) { S.QuickKey = k.Keys.Code; S.QuickMods = k.Keys.Mods; S.QuickKeyName = k.Name; RemindersApp.SaveSettings(); } Stay.TakeKeys(true); Stay.Update(); Say(); }; s.Children.Add(Line("Its keys", "", keys)); s.Children.Add(trouble); Say();
        s.Children.Add(SwitchRow("Open at login", "So the menu bar icon and the shortcut are there from the start.", AtLogin.On, v => { if (!AtLogin.Set(v)) { Toast("macOS didn't allow it. You can add the app in System Settings › General › Login Items.", "Open", AtLogin.OpenSettings); } }));
        s.Children.Add(SettingsCaption("Lists")); var usual = new GlassButton(null, RemindersApp.DefaultList.Name); AutomationProperties.SetName(usual, "List for new reminders"); usual.Click += async () => { var l = RemindersApp.Lists.ToList(); int i = await TimeKit.PickOne(Sheets, "New reminders go to", l.Select(x => x.Name).ToList(), l.IndexOf(RemindersApp.DefaultList)); if (i >= 0) { S.DefaultList = l[i].Id; usual.Text = l[i].Name; RemindersApp.SaveSettings(); } }; s.Children.Add(Line("New reminders go to", "When no list is open, and from the entry bar.", usual));
        var apple = new GlassButton(null, AppleSync.State.On ? "Change…" : "Set up…"); AutomationProperties.SetName(apple, "Apple Reminders"); apple.Click += () => _ = AppleSheet(); s.Children.Add(Line("Apple Reminders", AppleSync.State.On ? $"{AppleSync.State.Lists.Count} list{(AppleSync.State.Lists.Count == 1 ? " is" : "s are")} kept the same in both apps." : "Keep lists the same here, in Apple Reminders and on your iPhone.", apple));
    }
}
