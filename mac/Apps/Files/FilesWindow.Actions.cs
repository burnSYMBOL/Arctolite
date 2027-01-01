using Arctolite.Core.Files;
using Arctolite.Files;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>Arctolite Files: quick actions (turn, convert, make a PDF), locking up with a password, links, new texts, and all the tags.</summary>
public sealed partial class FilesWindow
{
    /// <summary>What can be done at once with these files.</summary>
    List<MenuItemSpec> QuickItems(List<Entry> l)
    {
        var m = new List<MenuItemSpec>(); if (l.Any(x => x.IsFolder || x.IsPackage || x.Broken)) return m;
        if (l.All(x => QuickActions.Turns(x.Ext))) { m.Add(new("sf:rotate.right", "Turn right", () => _ = Turn_(false))); m.Add(new("sf:rotate.left", "Turn left", () => _ = Turn_(true))); }
        if (l.All(x => Kinds.Picture(x.Ext))) m.Add(new("sf:photo.on.rectangle.angled", "Convert picture…", () => _ = ConvertSheet())); if (l.All(x => QuickActions.ToPdf(x.Ext)) && !(l is [{ Ext: ".pdf" }])) m.Add(new("sf:doc.richtext", l.Count > 1 ? $"Make one PDF of {l.Count:N0}" : "Make a PDF", () => _ = PdfOf())); return m;
    }
    void QuickMenu(Control? at) { var l = QuickItems(_active.Chosen); if (l.Count == 0) Toast("Quick actions are for pictures, PDFs and texts."); else ShowMenu(l, at, "Quick actions"); }

    /// <summary>Makes new files from the chosen ones, one after the other, with undo.</summary>
    async Task Make(string title, IReadOnlyList<string> from, Func<string, Step> one, string verb)
    {
        var pane = _active; var made = new List<Step>(); var o = await Job(title, (_, tell, stop) => { var r = new Outcome(); for (int i = 0; i < from.Count; i++) { if (stop.IsCancellationRequested) { r.Cancelled = true; break; } tell.Report(new(Disk.Name(from[i]), 0, 0, i, from.Count)); try { var s = one(from[i]); made.Add(s); r.Done.Add(s); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r.Problems.Add(e.Message); } } return r; }); await Made(pane, o, made, verb);
    }
    async Task Made(FilePane pane, Outcome? o, List<Step> made, string verb) { if (o is null) return; if (made.Count > 0) { FilesApp.History.Add(Did.Made, Many(made, verb), made); if (pane.Folder is not null) await pane.Refresh(); else await pane.Reload(); pane.Grid_.Select(made.Select(m => m.To), true); } await Tell(o, made.Count > 0 ? Many(made, verb) : ""); }
    Task Turn_(bool left) => Make("Turning", _active.Chosen.Select(c => c.Path).ToList(), p => QuickActions.Turn(p, left), "turned");
    async Task ConvertSheet()
    {
        var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0) return; int f = 0, size = 0; bool keep = true; int[] sizes = [0, 2560, 1600, 800];
        if (await Sheets.Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header(l.Count == 1 ? $"Convert “{Names.Shown(Disk.Name(l[0]))}”" : $"Convert {l.Count:N0} pictures", "The new ones are put beside the originals, which stay as they are.")); void Label(string t) { var x = Ui.Text(t, 13, Skin.SubText, FontWeight.SemiBold); x.Margin = new(2, 8, 0, 2); s.Children.Add(x); } Label("Format"); var about = Ui.Text(QuickActions.Formats[0].About, 12, Skin.SubText); about.Margin = new(2, 2, 0, 0); var a = new ChoiceChips(QuickActions.Formats.Select(x => x.Name).ToList(), 0); a.SelectionChanged += i => { f = i; about.Text = QuickActions.Formats[i].About; }; s.Children.Add(a); s.Children.Add(about); Label("Size"); var b = new ChoiceChips(["As it is", "Large (2560)", "Medium (1600)", "Small (800)"], 0); b.SelectionChanged += i => size = i; s.Children.Add(b); s.Children.Add(SwitchRow("Keep what the camera noted", "The date, the camera and where it was taken. Turn it off before giving a picture away.", true, v => keep = v)); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Convert", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, ok)); return s; }, 520) != true) return;
        await Make("Converting", l, p => QuickActions.Convert(p, QuickActions.Formats[f], sizes[size], keep), "made");
    }
    async Task PdfOf()
    {
        var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0) return; var pane = _active; var folder = pane.Folder ?? Disk.Parent(l[0]); Step? s = null; var o = await Job("Making a PDF", (_, tell, stop) => { s = QuickActions.Pdf(l, folder, l.Count == 1 ? Path.GetFileNameWithoutExtension(l[0]) : Path.GetFileNameWithoutExtension(l[0]) + $" and {l.Count - 1} more", tell, stop); return new Outcome(); }); await Made(pane, o, s is null ? [] : [s], "made");
    }

    /// <summary>Compress with a password: as a zip for everybody, or as a disk image for Macs.</summary>
    async Task LockUp()
    {
        var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0) return; int how = 0; var pw = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(l.Count == 1 ? $"Lock “{Names.Shown(Disk.Name(l[0]))}” with a password" : $"Lock {l.Count:N0} items with a password", "A locked copy is made; the originals stay as they are. Without the password nobody can open it, and nobody can find the password out again, Arctolite neither.")); string[] about = ["Opens with Files, Keka, The Unarchiver, 7-Zip and WinZip (Finder can't open it by itself). Names and sizes can be seen without the password.", "Every Mac opens it with a double click. Names are locked too. Windows can't open it."];
            var note = Ui.Text(about[0], 12, Skin.SubText, wrap: true); note.Margin = new(2, 2, 0, 8); var c = new ChoiceChips(["Zip", "Disk image for Macs"], 0); c.SelectionChanged += i => { how = i; note.Text = about[i]; }; s.Children.Add(c); s.Children.Add(note); GlassTextBox Field(string t) { var b = new GlassTextBox(t, "", 15) { Margin = new(0, 0, 0, 8) }; b.Box.PasswordChar = '•'; AutomationProperties.SetName(b.Box, t); s.Children.Add(b); return b; } var one = Field("Password"); var two = Field("The same again"); var bad = Ui.Text("", 12.5, Skin.Danger, wrap: true); s.Children.Add(bad);
            void Go() { if (one.Text.Length < 4) bad.Text = "Take at least 4 characters. Longer is safer."; else if (one.Text != two.Text) bad.Text = "The two aren't the same."; else done(one.Text); } two.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Lock", accent: true); ok.Click += Go; s.Children.Add(SheetHost.Buttons(no, ok)); Dispatcher.UIThread.Post(() => one.Box.Focus()); return s;
        }, 520); if (pw is null) return; var pane = _active; var folder = pane.Folder ?? Disk.Parent(l[0]); Step? made = null;
        var o = await Job("Locking up", (_, tell, stop) => { made = how == 0 ? QuickActions.LockedZip_(l, folder, pw, tell, stop) : QuickActions.LockedImage(l, folder, pw, stop); return new Outcome(); }); await Made(pane, o, made is null ? [] : [made], "made");
    }
    /// <summary>Asks for an archive's password; null: never mind.</summary>
    internal Task<string?> AskPassword(string archive, bool again, bool open = false) => Sheets.Show<string?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header(again ? "That's not the password" : "This archive has a password", $"“{Names.Shown(Disk.Name(archive))}” {(open ? "is locked: what's in it only opens with the password" : "can only be unpacked with it")}. It isn't kept.")); var b = new GlassTextBox("Password", "", 15) { Margin = new(0, 0, 0, 10) }; b.Box.PasswordChar = '•'; AutomationProperties.SetName(b.Box, "Password"); s.Children.Add(b); b.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && b.Text.Length > 0) { e.Handled = true; done(b.Text); } }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, open ? "Open" : "Unpack", accent: true); ok.Click += () => { if (b.Text.Length > 0) done(b.Text); }; s.Children.Add(SheetHost.Buttons(no, ok)); Dispatcher.UIThread.Post(() => b.Box.Focus()); return s; }, 460);

    async Task NewText() { if (_active.Folder is not { } f) { Toast("Open a folder first."); return; } var name = await Ask("New text file", "Name", "Untitled.txt", "Make it", 8); if (name is null) return; if (!name.Contains('.')) name += ".txt"; var pane = _active; Step? s = null; var o = await Job("Making a file", (_, _, _) => { s = QuickActions.NewText(f, name); return new Outcome(); }); await Made(pane, o, s is null ? [] : [s], "made"); }
    async Task MakeLinks() { var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0 || _active.InArchive || _active.InTrash) return; var to = Other?.Folder ?? _active.Folder; if (to is null) { Toast("Open the folder the link should be in on the other side first."); return; } await Make("Making links", l, p => QuickActions.Link(p, to), "made"); }
    /// <summary>A new folder with what is chosen in it.</summary>
    async Task Gather()
    {
        var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0 || _active.Folder is not { } f) return; if (l.Select(Guard.WhyFixed).FirstOrDefault(x => x is not null) is { } no) { Toast(no); return; } var name = await Ask("New folder with these", "Name", "New folder with items", "Make it"); if (name is null) return; var pane = _active; Step? s = null; var o = await Job("Making a folder", (_, tell, stop) => { s = Names.NewFolder(f, Names.Typed(name)); return Transfer.Run(l, s.To, true, null, tell, stop); }); if (s is null) { await Tell(o, ""); return; } FilesApp.History.Add(Did.NewFolder, "Folder made", [s]); if (o!.Done.Count > 0) FilesApp.History.Add(Did.Move, Many(o.Done, "moved"), o.Done); await pane.Refresh(); pane.Grid_.Select([s.To], true); await Tell(o, $"{Words.Count(o.Done.Count)} moved into “{Names.Shown(Disk.Name(s.To))}”");
    }

    // ───────── all the tags ─────────

    async Task TagSheet(List<Entry> l)
    {
        if (l.Count == 0) return; int all = l.Aggregate(0x7F, (a, e) => a & e.Tags), any = l.Aggregate(0, (a, e) => a | e.Tags), now = all, touched = 0; var has = l.SelectMany(e => e.Labels).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList(); var change = new Dictionary<string, bool>(StringComparer.CurrentCultureIgnoreCase); bool Everywhere(string n) => l.All(e => e.Labels.Contains(n, StringComparer.CurrentCultureIgnoreCase));
        if (await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Tags", (l.Count == 1 ? $"“{l[0].Shown}”" : Words.Count(l.Count)) + ". They're macOS' own tags, so Finder shows them too.")); var w = new WrapPanel(); for (int t = 0; t < 7; t++) { int n = t; var b = new GlassButton(" ", TagCalled(n)) { Margin = new(0, 0, 8, 8), MinHeight = 40 }; b.SetIcon(Dot(n, 14)); b.SetAccent((now & 1 << n) != 0); if ((any & ~all & 1 << n) != 0) b.ToolTip = "Some have it"; b.Click += () => { now ^= 1 << n; touched |= 1 << n; b.SetAccent((now & 1 << n) != 0); }; w.Children.Add(b); } s.Children.Add(w);
            var cap = Ui.Text("Other tags", 13, Skin.SubText, FontWeight.SemiBold); cap.Margin = new(2, 6, 0, 6); s.Children.Add(cap); var others = new WrapPanel(); s.Children.Add(others); var shown = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            void Other_(string n, bool on) { if (!shown.Add(n)) return; bool lit = on; var b = new GlassButton("sf:tag", n, glyphSize: 12) { Margin = new(0, 0, 8, 8) }; b.SetAccent(lit); if (!on && has.Contains(n, StringComparer.CurrentCultureIgnoreCase)) b.ToolTip = "Some have it"; b.Click += () => { lit = !lit; change[n] = lit; b.SetAccent(lit); }; others.Children.Add(b); }
            foreach (var n in has) Other_(n, Everywhere(n)); foreach (var n in M.OtherTags) Other_(n, false); var row = new DockPanel { Margin = new(0, 0, 0, 6) }; var add = new GlassButton("sf:plus", "Add"); DockPanel.SetDock(add, Dock.Right); add.Margin = new(8, 0, 0, 0); row.Children.Add(add); var box = new GlassTextBox("A new tag, like “Taxes”", "", 14); AutomationProperties.SetName(box.Box, "New tag"); row.Children.Add(box); s.Children.Add(row);
            void Add() { var n = box.Text.Trim().Replace("\n", " "); if (n.Length == 0) return; int c = Enumerable.Range(0, 7).FirstOrDefault(i => string.Equals(TagCalled(i), n, StringComparison.CurrentCultureIgnoreCase), -1); if (c >= 0) { now |= 1 << c; touched |= 1 << c; ((GlassButton)w.Children[c]).SetAccent(true); } else { change[n] = true; if (shown.Contains(n)) { if (others.Children.OfType<GlassButton>().FirstOrDefault(b => string.Equals(b.Text, n, StringComparison.CurrentCultureIgnoreCase)) is { } old) others.Children.Remove(old); shown.Remove(n); } Other_(n, true); } box.Text = ""; } add.Click += Add; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && box.Text.Trim().Length > 0) { e.Handled = true; Add(); } };
            var none = new GlassButton(null, "No tags"); none.Click += () => { now = 0; touched = 0x7F; foreach (var n in has) change[n] = false; done(true); }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => { Add(); done(true); }; s.Children.Add(SheetHost.Buttons(none, no, ok)); Find(); return new ScrollViewer { Content = s };
            async void Find() { try { foreach (var n in await Files.Tags.InUse(default)) Other_(n, false); } catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { } }
        }, 540) != true || touched == 0 && change.Count == 0) return;
        var why = await Task.Run(() => { string? w = null; foreach (var e in l) try { for (int t = 0; t < 7; t++) if ((touched & 1 << t) != 0) Files.Tags.Set(e.Path, t, (now & 1 << t) != 0); foreach (var (n, on) in change) Files.Tags.SetNamed(e.Path, n, on); } catch (IOException x) { w ??= x.Message; } return w; });
        foreach (var (n, on) in change) if (on && !M.OtherTags.Contains(n, StringComparer.CurrentCultureIgnoreCase)) M.OtherTags.Add(n); if (change.Values.Any(v => v)) { FilesApp.Save(); Sidebars(); } foreach (var p in Panes) if (p.Folder is not null || p.InTrash) await p.Refresh(); else await p.Reload(); if (why is not null) Toast(why);
    }
}
