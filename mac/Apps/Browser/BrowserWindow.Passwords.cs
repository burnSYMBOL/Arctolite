using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>A sign-in that was sent and isn't saved yet: only in memory, only until the user says yes or no.</summary>
sealed class SentLogin { public string Site = "", User = "", Word = ""; public DateTime When = DateTime.Now; public bool Fresh, Offered; public int Pages; public SavedLogin? Known; public SavedAddress? Address; }

/// <summary>Passwords and addresses: offering to save them, the list of all, bringing them in from another browser and taking them out.</summary>
public sealed partial class BrowserWindow
{
    Filler _filler = null!; readonly Border _saveBar = new() { IsVisible = false, Padding = new Thickness(12, 2, 8, 6) };
    void BuildFiller() { _filler = new Filler(this, Root, Root.Children.IndexOf(Menu)) { OnManage = () => PasswordsSheet(), Say = x => Toast(x) }; Closed += (_, _) => _filler.Close(); }

    /// <summary>What the script for sign-ins and addresses says. False: it isn't about those.</summary>
    internal bool OnLogins(Filler f, Tab t, WebPane p, WebInside m, JsonElement r, string? what)
    {
        switch (what)
        {
            case "fill": if (t == _cur || p != t.Pane) _ = f.Ask(t, p, m, r.Clone()); else m.Reply(); return true;
            case "fillkey": f.Key(r.TryGetProperty("key", out var k) ? k.GetString() ?? "" : ""); m.Reply(); return true;
            case "sent": m.Reply(); Sent(t, p, m, r); return true; default: return false;
        }
    }
    void Sent(Tab t, WebPane p, WebInside m, JsonElement r)
    {
        string S(string n) => r.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString()! : ""; var site = Filler.Origin(m.Site); if (t.Private || site.Length == 0 || !m.Main && site != Filler.Origin(p.Url)) return; switch (S("kind"))
        {
            case "name": t.NameSent = (site, S("user"), DateTime.Now); break;
            case "login": if (!Prefs.SavePasswords || S("word").Length == 0) return; var user = S("user"); if (user.Length == 0 && t.NameSent.Site == site && DateTime.Now - t.NameSent.When < TimeSpan.FromMinutes(5)) user = t.NameSent.User; t.Sent = new() { Site = site, User = Names.Clean(user, 300), Word = S("word"), Fresh = r.TryGetProperty("fresh", out var f) && f.ValueKind == JsonValueKind.True }; FillSaveBar(); break;
            case "gone": if (t.Sent is { Offered: false } s && s.Site == site) _ = OfferSave(t, p, s); break;
            case "address": if (!Prefs.FillAddresses || !r.TryGetProperty("parts", out var ps) || ps.ValueKind != JsonValueKind.Object) return; var a = new SavedAddress(); string P(string n) => ps.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? Names.Clean(x.GetString(), 200) : ""; a.Name = P("name") is { Length: > 0 } whole ? whole : (P("given") + " " + P("family")).Trim(); a.Company = P("company"); a.Street = P("street1") is { Length: > 0 } s1 ? s1 : P("street"); a.Street2 = P("street2"); a.City = P("city"); a.Region = P("region"); a.Zip = P("zip"); a.Country = P("country"); a.Phone = P("phone"); a.Email = P("email"); if (a.Street.Length == 0 || a.City.Length + a.Zip.Length == 0 || AddressBook.Now.Addresses.Any(x => x.Street.Equals(a.Street, StringComparison.OrdinalIgnoreCase) && x.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))) return; t.Sent = new() { Site = site, Address = a, Offered = true }; FillSaveBar(); break;
        }
    }
    /// <summary>A page came after a sign-in was sent: did it work? A page that still asks for the password says no.</summary>
    async Task AfterSent(Tab t, WebPane p, int code)
    {
        if (t.Sent is not { } s) return; if (s.Offered) { if (++s.Pages > 3) { t.Sent = null; FillSaveBar(); } return; } if (DateTime.Now - s.When > TimeSpan.FromMinutes(2)) { t.Sent = null; return; } if (code >= 400 || Filler.Origin(p.Url) == s.Site && !s.Fresh && await p.Run("window.__arcLogin ? window.__arcLogin.form() : false", inside: true) == "true") { if (t.Sent == s && !s.Offered) t.Sent = null; return; } await OfferSave(t, p, s);
    }
    async Task OfferSave(Tab t, WebPane p, SentLogin s)
    {
        if (s.Offered || t.Sent != s) return; s.Offered = true; if (!await Vault.Open() || t.Sent != s) { if (t.Sent == s) t.Sent = null; return; } if (Vault.Book.Never.Contains(s.Site)) { t.Sent = null; return; }
        if (Vault.Find(s.Site, s.User) is { } l) { if (l.Word == s.Word) { t.Sent = null; return; } s.Known = l; } else if (s.User.Length == 0 && Vault.For(s.Site) is { Count: > 0 } some) { if (some.Any(x => x.Word == s.Word)) { t.Sent = null; return; } if (some.Count == 1) { s.Known = some[0]; s.User = some[0].User; } } if (t == _cur) FillSaveBar();
    }
    void FillSaveBar()
    {
        var t = _cur; if (t is not null && !_gridOpen && t.Sent is not { Offered: true } && StoreOffer(t) is { } x_)
        {
            var bar = new DockPanel(); var no = Small(Glyph.Close, "Not now", () => { NoStore.Add(x_.Id); FillSaveBar(); }); DockPanel.SetDock(no, Dock.Right); bar.Children.Add(no); var yes = new GlassButton(null, "Add", accent: true) { MinHeight = 36, Margin = new Thickness(8, 0, 6, 0) }; yes.Click += () => _ = AddFromStore(x_.Id); DockPanel.SetDock(yes, Dock.Right); bar.Children.Add(yes); var pi = Ui.Icon("sf:puzzlepiece.extension", 16, P.AccentInk); pi.Margin = new Thickness(4, 0, 10, 0); DockPanel.SetDock(pi, Dock.Left); bar.Children.Add(pi); bar.Children.Add(Ui.Text($"Add “{Names.Clean(x_.Name, 60)}” to this browser? The page's own button only works in Chrome.", 13.5, P.Text)); _saveBar.Child = bar; _saveBar.IsVisible = true; return;
        }
        if (t?.Sent is not { Offered: true } s || _gridOpen) { _saveBar.IsVisible = false; _saveBar.Child = null; return; } var row = new DockPanel(); void Drop() { if (t.Sent == s) t.Sent = null; FillSaveBar(); } var close = Small(Glyph.Close, "Not now", Drop); DockPanel.SetDock(close, Dock.Right); row.Children.Add(close); GlassButton Add(string text, Action act, bool accent = false) { var b = new GlassButton(null, text, accent) { MinHeight = 36, Margin = new Thickness(8, 0, accent ? 6 : 0, 0) }; b.Click += act; DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); return b; }
        string say; if (s.Address is { } a) { Add("Save", () => { AddressBook.Now.Addresses.Add(a); AddressBook.Save(); Drop(); Toast("Address saved", "Show", () => _ = AddressesSheet()); }, true); say = $"Save “{a.Line}” for other forms?"; }
        else { Add(s.Known is null ? "Save" : "Update", () => _ = Keep(), true); if (s.Known is null && Bounds.Width >= 760) Add("Never here", () => { Vault.Book.Never.Add(s.Site); _ = Vault.Save(); Drop(); }); if (Bounds.Width >= 640) Add("Edit…", () => _ = EditFirst()); var who = s.User.Length > 0 ? $" of “{Names.Clean(s.User, 60)}”" : ""; say = s.Known is null ? $"Save the password{who} for {Names.Site(s.Site)}?" : $"Update the saved password{who} for {Names.Site(s.Site)}?"; }
        var i = Ui.Icon(s.Address is null ? "sf:key" : "sf:person.crop.circle", 16, P.AccentInk); i.Margin = new Thickness(4, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); row.Children.Add(i); var x = Ui.Text(say, 13.5, P.Text); ToolTip.SetTip(x, say); row.Children.Add(x); _saveBar.Child = row; _saveBar.IsVisible = true;
        async Task Keep() { Drop(); if (s.Known is { } k && Vault.Book.Logins.Contains(k)) { k.Word = s.Word; k.User = s.User; k.Changed = k.Used = DateTime.Now; } else Vault.Put(s.Site, s.User, s.Word).Used = DateTime.Now; if (await Vault.Save()) Toast("Password saved in the Keychain", "Show", () => _ = PasswordsSheet()); else Toast("macOS didn't keep the password in the Keychain.", "Try again", () => _ = Vault.Save()); }
        async Task EditFirst() { var l = new SavedLogin { Site = s.Site, User = s.User, Word = s.Word }; if (await LoginEditor(l, "Save this password", true)) { s.User = l.User; s.Word = l.Word; s.Site = l.Site; if (s.Known is { } k && (k.User != s.User || k.Site != s.Site)) s.Known = Vault.Find(s.Site, s.User); await Keep(); } }
    }

    // ───────── all passwords ─────────

    /// <summary>The key in the bar and the menu: fills in here if this page wants a name or a password, else the list.</summary>
    async Task Passwords_() { if (_cur is { IsWeb: true, Problem: null, Pane: { } p } && await p.Run("window.__arcLogin ? window.__arcLogin.form() : false", inside: true) == "true") { _filler.Close(); await p.Run("window.__arcLogin.ask()", inside: true); } else await PasswordsSheet(); }
    static string Dots => "••••••••••"; string _loginFind = ""; int _loginShow;

    internal async Task PasswordsSheet()
    {
        if (Sheets.IsOpen) return; if (!await Vault.Open(again: true)) { Toast(Filler.Trouble); return; } Func<Task>? next; _loginGone = false; do { next = await Show(); if (next is not null) await next(); } while (next is not null && !_closing && !_loginGone);
        async Task<Func<Task>?> Show() => await Sheets.Show<Func<Task>?>(done =>
        {
            var root = new DockPanel(); var h = SheetHost.Header("Passwords", "They're in this Mac's Keychain and nowhere else."); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; var find = new GlassTextBox("Find a site or a name", _loginFind); var more = Small(Glyph.More, "More for passwords", () => done(MoreLogins)); DockPanel.SetDock(more, Dock.Right); top.Children.Add(more); var add = Small(Glyph.Add, "Add a password", () => done(async () => { var l = new SavedLogin { Site = _cur is { IsWeb: true } t ? Filler.Origin(t.Url) : "" }; if (await LoginEditor(l, "Add a password", true)) { Vault.Put(l.Site, l.User, l.Word, l.Note); await Kept(); } })); DockPanel.SetDock(add, Dock.Right); top.Children.Add(add); top.Children.Add(find); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); var bs = SheetHost.Buttons(ok); DockPanel.SetDock(bs, Dock.Bottom); root.Children.Add(bs); var reused = Vault.Reused(); var weak = Vault.Book.Logins.Where(l => Vault.Weak(l.Word)).Select(l => l.Id).ToHashSet(); if (reused.Count == 0 && _loginShow == 1 || weak.Count == 0 && _loginShow == 2) _loginShow = 0; var chips = new ChoiceChips(["All", $"Reused ({reused.Count})", $"Easy to guess ({weak.Count})"], _loginShow) { Margin = new Thickness(0, 0, 0, 8), IsVisible = reused.Count + weak.Count > 0 }; DockPanel.SetDock(chips, Dock.Top); root.Children.Add(chips);
            var list = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; root.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); int most = 150; void Fill()
            {
                list.Children.Clear(); var q = _loginFind.Trim(); var l = Vault.Book.Logins.Where(x => (q.Length == 0 || x.User.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Site.Contains(q, StringComparison.OrdinalIgnoreCase) || Names.Site(x.Site).Contains(q, StringComparison.OrdinalIgnoreCase)) && (_loginShow == 0 || _loginShow == 1 && reused.ContainsKey(x.Id) || _loginShow == 2 && weak.Contains(x.Id))).OrderBy(x => Bare(x.Site), StringComparer.OrdinalIgnoreCase).ThenBy(x => x.User, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var x in l.Take(most)) { var note = reused.TryGetValue(x.Id, out var n) ? $"Used on {n} sites" : weak.Contains(x.Id) ? "Easy to guess" : ""; Control? right = null; if (note.Length > 0) { right = Ui.Text(note, 12, Skin.Danger); right.Margin = new Thickness(10, 0, 6, 0); } list.Children.Add(Line(x.Site, Names.Site(x.Site), x.User.Length > 0 ? x.User : "No name", () => done(() => LoginSheet(x)), null, right)); }
                if (l.Count > most) { var b = new GlassButton(null, $"Show {Math.Min(150, l.Count - most)} more") { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; b.Click += () => { most += 150; Fill(); }; list.Children.Add(b); }
                if (l.Count == 0) { var e = Ui.Text(Vault.Book.Logins.Count > 0 ? "Nothing found." : "No passwords yet. When you sign in somewhere, the browser offers to save it. You can also bring them in from another browser: export them there as a CSV file, then choose “Bring in from a file” in the ⋯ menu.", 13.5, Skin.SubText, wrap: true); e.Margin = new Thickness(6, 14, 6, 14); list.Children.Add(e); if (Vault.Book.Logins.Count == 0) { var b = new GlassButton("sf:square.and.arrow.down", "Bring in from a file…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 8) }; b.Click += () => done(ImportLogins); list.Children.Add(b); } }
            } find.Box.TextChanged += (_, _) => { _loginFind = find.Text; most = 150; Fill(); }; chips.SelectionChanged += i => { _loginShow = i; Fill(); }; Fill(); if (Vault.Book.Logins.Count > 6) { void Size() => root.Height = Math.Clamp(Bounds.Height - 170, 260, 600); /* (it doesn't jump while searching) */ void Sized(object? _, SizeChangedEventArgs e) => Size(); Size(); root.AttachedToVisualTree += (_, _) => SizeChanged += Sized; root.DetachedFromVisualTree += (_, _) => SizeChanged -= Sized; } else root.MinHeight = 300; return root;
        }, 580);
        static string Bare(string site) { var h = site[(site.IndexOf("://", StringComparison.Ordinal) + 3)..]; return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h; }
    }
    async Task MoreLogins()
    {
        int n = Vault.Book.Never.Count, has = Vault.Book.Logins.Count; var l = new List<(string, string, Func<Task>)> { ("sf:square.and.arrow.down", "Bring in from a file (.csv)…", ImportLogins) }; if (has > 0) l.Add(("sf:square.and.arrow.up", "Export to a file (.csv)…", ExportLogins)); l.Add(("sf:person.crop.circle", "Addresses…", AddressesSheet)); if (n > 0) l.Add(("sf:nosign", n == 1 ? "1 site never asks" : $"{n} sites never ask", NeverSheet));
        int i = await Sheets.Pick("Passwords", l.Select(x => (x.Item1, x.Item2)).ToList()); if (i >= 0) await l[i].Item3();
    }
    async Task<bool> Kept() { bool ok = await Vault.Save(); if (!ok) Toast("macOS didn't keep the change in the Keychain.", "Try again", () => _ = Vault.Save()); return ok; }

    async Task LoginSheet(SavedLogin l)
    {
        bool gone = false; var next = await Sheets.Show<Func<Task>?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(Names.Site(l.Site), l.Site)); void Row_(string what, Control value, params GlassButton[] b) { var r = new DockPanel { MinHeight = 44 }; var w = Ui.Text(what, 13.5, Skin.SubText); w.Width = 92; DockPanel.SetDock(w, Dock.Left); r.Children.Add(w); foreach (var x in b.Reverse()) { DockPanel.SetDock(x, Dock.Right); r.Children.Add(x); } r.Children.Add(value); s.Children.Add(r); }
            Row_("Name", Ui.Text(l.User.Length > 0 ? l.User : "(none)", 15), Small(Glyph.Copy, "Copy the name", () => { _ = Ui.Copy(this, l.User); Toast("Name copied"); })); var word = new SelectableTextBlock { Text = Dots, FontSize = Skin.Fs(15), Foreground = Skin.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Menlo, monospace") }; AutomationProperties.SetName(word, "Password"); GlassButton eye = null!; bool open = false; eye = Small("sf:eye", "Show the password", () => _ = Look()); Row_("Password", word, eye, Small(Glyph.Copy, "Copy the password", () => _ = Copy())); if (l.Note.Length > 0) Row_("Note", Ui.Text(l.Note, 13.5, wrap: true));
            async Task Look() { if (!open && !await Unlock.Owner("show the password for " + Names.Site(l.Site))) return; open = !open; word.Text = open ? l.Word : Dots; eye.GlyphText = open ? "sf:eye.slash" : "sf:eye"; var n = open ? "Hide the password" : "Show the password"; eye.ToolTip = n; AutomationProperties.SetName(eye, n); }
            async Task Copy() { if (!await Unlock.Owner("copy the password for " + Names.Site(l.Site))) return; SecretClip.Copy(this, l.Word); Toast("Password copied. It leaves the clipboard in a minute and a half."); }
            var when = Ui.Text($"Saved {l.Made:d MMMM yyyy}" + (l.Changed.Date > l.Made.Date ? $", changed {l.Changed:d MMMM yyyy}" : "") + (l.Used > DateTime.MinValue ? $", last used {l.Used:d MMMM yyyy}" : "") + ".", 12.5, Skin.SubText, wrap: true); when.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(when); if (Vault.Reused().TryGetValue(l.Id, out var n)) { var x = Ui.Text($"The same password is used on {n} sites. If one of them is broken into, all are open: give each its own.", 13, Skin.Danger, wrap: true); x.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(x); }
            var go = new GlassButton("sf:safari", "Open the site"); go.Click += () => { done(null); Open(l.Site + "/", _cur is not { Url.Length: 0 }); gone = true; }; var edit = new GlassButton(Glyph.Edit, "Edit…"); edit.Click += () => done(Edit_); var del = new GlassButton(Glyph.Delete, "Delete…", danger: true); del.Click += () => done(Delete); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); var b = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) }; foreach (var x in new[] { del, edit, go, ok }) { x.Margin = new Thickness(8, 4, 0, 4); b.Children.Add(x); } s.Children.Add(b); return s;
        }, 540); if (next is not null) await next(); else if (gone) _loginGone = true;
        async Task Edit_() { if (!await Unlock.Owner("change the password for " + Names.Site(l.Site))) return; var c = new SavedLogin { Site = l.Site, User = l.User, Word = l.Word, Note = l.Note }; if (!await LoginEditor(c, "Edit", false)) return; if (c.Word != l.Word) l.Changed = DateTime.Now; (l.Site, l.User, l.Word, l.Note) = (c.Site, c.User, c.Word, c.Note); await Kept(); }
        async Task Delete() { if (!await Sheets.Confirm("Delete this password?", $"{(l.User.Length > 0 ? $"“{Names.Clean(l.User, 60)}” for " : "")}{Names.Site(l.Site)}. The account itself stays.", "Delete", danger: true)) return; int at = Vault.Book.Logins.IndexOf(l); Vault.Book.Logins.Remove(l); await Kept(); Toast("Password deleted", "Undo", () => { Vault.Book.Logins.Insert(Math.Clamp(at, 0, Vault.Book.Logins.Count), l); _ = Kept(); }); }
    }
    bool _loginGone;

    /// <param name="fresh">A new one: a strong password can be made, and a login that's there already is said.</param>
    async Task<bool> LoginEditor(SavedLogin l, string title, bool fresh) => await Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(title)); GlassTextBox Box(string what, string v) { var b = new GlassTextBox(what, v) { Margin = new Thickness(0, 0, 0, 8) }; s.Children.Add(b); return b; } var site = Box("Website, such as example.com", l.Site); var user = Box("Name or email", l.User); var word = Box("Password", l.Word); word.Box.PasswordChar = '•'; var r = Row(); var eye = new GlassButton("sf:eye", "Show") { MinHeight = 36 }; eye.Click += () => { bool on = word.Box.PasswordChar != default; word.Box.PasswordChar = on ? default : '•'; eye.Text = on ? "Hide" : "Show"; }; r.Children.Add(eye); var make = new GlassButton("sf:key", "Make a strong one") { MinHeight = 36, Margin = new Thickness(8, 0, 0, 0) }; make.Click += () => { word.Text = Vault.Strong(); word.Box.PasswordChar = default; eye.Text = "Hide"; }; r.Children.Add(make); r.Margin = new Thickness(0, 0, 0, 10); s.Children.Add(r); var note = Box("Note", l.Note); note.Box.AcceptsReturn = true; var why = Ui.Text("", 13, Skin.Danger, wrap: true); why.IsVisible = false; s.Children.Add(why); void Bad(string x) { why.Text = x; why.IsVisible = true; }
        var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var ok = new GlassButton(null, "Save", accent: true); ok.Click += Try; s.Children.Add(SheetHost.Buttons(no, ok)); void Try() { var o = Vault.SiteOf(site.Text); if (o.Length == 0) { Bad("That isn't a website's address."); return; } if (word.Text.Length == 0) { Bad("The password is missing."); return; } if ((o != l.Site || !user.Text.Trim().Equals(l.User, StringComparison.OrdinalIgnoreCase) || fresh) && Vault.Find(o, user.Text.Trim()) is { } there && !(there.Site == l.Site && there.User.Equals(l.User, StringComparison.OrdinalIgnoreCase) && !fresh)) { if (there.Word != word.Text && why.Tag is null) { Bad("There is a password for this name already. Click Save again to replace it."); why.Tag = 1; return; } if (!fresh) Vault.Book.Logins.Remove(there); } l.Site = o; l.User = user.Text.Trim(); l.Word = word.Text; l.Note = note.Text; done(true); }
        site.Loaded += (_, _) => (l.Site.Length == 0 ? site : l.User.Length == 0 ? user : word).Box.Focus(); return s;
    }, 480) == true;

    async Task NeverSheet() => await Sheets.Show<bool?>(done => { var root = new StackPanel(); root.Children.Add(SheetHost.Header("Sites that never ask", "Remove one, and the browser offers to save its password again.")); var l = new StackPanel(); void Fill() { l.Children.Clear(); foreach (var x in Vault.Book.Never.ToList()) l.Children.Add(Line(x, Names.Site(x), "", () => { }, null, Small(Glyph.Close, "Remove " + Names.Site(x), () => { Vault.Book.Never.Remove(x); _ = Kept(); Fill(); }))); } Fill(); root.Children.Add(new ScrollViewer { Content = l, MaxHeight = 380 }); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); root.Children.Add(SheetHost.Buttons(ok)); return root; }, 480);

    async Task ImportLogins()
    {
        if ((await Pick.Files(this, "Bring in passwords", "Passwords (.csv)", false, "csv", "txt")).FirstOrDefault() is not { } path) return; var (got, why) = await Task.Run(() => { try { if (new FileInfo(path).Length > 40_000_000) return (null, "The file is too big for a list of passwords."); return (LoginCsv.Read(File.ReadAllText(path)), (string?)null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, e.Message); } });
        if (got is not { } g) { Toast(why ?? "That file has no columns for a website and a password. Export your passwords from the other browser as CSV."); return; } var have = g.Logins.Select(l => (New: l, Old: Vault.Find(l.Site, l.User))).ToList(); var other = have.Where(x => x.Old is { } o && o.Word != x.New.Word).ToList(); bool replace = other.Count > 0 && await Sheets.Confirm(other.Count == 1 ? "One is here with another password" : $"{other.Count} are here with another password", string.Join("\n", other.Take(6).Select(x => Names.Site(x.New.Site) + (x.New.User.Length > 0 ? ", " + Names.Clean(x.New.User, 50) : ""))) + (other.Count > 6 ? "\n…" : ""), "Take the file's", cancel: "Keep what's here"); int added = 0; foreach (var (n, o) in have) if (o is null) { if (Vault.Find(n.Site, n.User) is null) { Vault.Book.Logins.Add(n); added++; } } else if (replace && o.Word != n.Word) { o.Word = n.Word; o.Changed = DateTime.Now; }
        if (!await Kept()) return; var said = (added == 1 ? "1 password added" : $"{added} passwords added") + (replace ? $", {other.Count} replaced" : "") + (g.Skipped > 0 ? (g.Skipped == 1 ? ". 1 row" : $". {g.Skipped} rows") + " had no website or no password" : "") + "."; if (await Sheets.Confirm(said, $"“{Path.GetFileName(path)}” still holds your passwords, readable by anyone who opens it. Move it to the Trash? Empty the Trash afterwards.", "Move to Trash", danger: true, cancel: "Keep the file")) { bool ok = await Task.Run(() => TrashStandIn is { } see ? see(path) : Mac.Trash(path)); Toast(ok ? "The file is in the Trash." : "The file couldn't be moved to the Trash. Delete it yourself."); }
    }
    /// <summary>For the checks: what would go to the Trash.</summary>
    internal static Func<string, bool>? TrashStandIn { get; set; }
    async Task ExportLogins()
    {
        int n = Vault.Book.Logins.Count; if (!await Sheets.Confirm(n == 1 ? "Export 1 password?" : $"Export {n} passwords?", "The file isn't protected: whoever opens it can read them all. Bring it into the other app, then delete it.", "Export", danger: true) || !await Unlock.Owner("export all saved passwords", always: true)) return; if (await Pick.Save(this, "Export passwords", "Passwords.csv", "csv") is not { } path) return;
        var text = LoginCsv.Write(Vault.Book.Logins); var why = await Task.Run(() => { try { if (File.Exists(path)) File.Delete(path); /* (the save window asked about that) */ using var f = new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }); f.Write(System.Text.Encoding.UTF8.GetBytes(text)); return null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; } }); Toast(why is null ? "Passwords exported. Delete the file when you're done." : "They couldn't be exported: " + why, why is null ? "Show in Finder" : null, () => Mac.Reveal(path));
    }

    // ───────── addresses ─────────

    async Task AddressesSheet()
    {
        Func<Task>? next; do { next = await Sheets.Show<Func<Task>?>(done => { var root = new StackPanel(); root.Children.Add(SheetHost.Header("Addresses", "For filling in forms: click a field, then pick one. They stay on this Mac. Cards aren't kept.")); var l = new StackPanel(); foreach (var a in AddressBook.Now.Addresses) l.Children.Add(Line(Ui.Icon("sf:person.crop.circle", 20, Skin.SubText), a.Title, a.Line, () => done(async () => { if (await AddressEditor(a, false)) AddressBook.Save(); }), null, Small(Glyph.Delete, "Delete " + a.Title, () => done(async () => { if (await Sheets.Confirm("Delete this address?", a.Title + "\n" + a.Line, "Delete", danger: true)) { AddressBook.Now.Addresses.Remove(a); AddressBook.Save(); } })))); if (AddressBook.Now.Addresses.Count == 0) l.Children.Add(Ui.Text("None yet.", 13.5, Skin.SubText)); root.Children.Add(new ScrollViewer { Content = l, MaxHeight = Math.Max(160, Bounds.Height - 330) }); var add = new GlassButton(Glyph.Add, "Add an address…"); add.Click += () => done(async () => { var a = new SavedAddress(); if (await AddressEditor(a, true)) { AddressBook.Now.Addresses.Add(a); AddressBook.Save(); } }); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); root.Children.Add(SheetHost.Buttons(add, ok)); return root; }, 520); if (next is not null) await next(); } while (next is not null && !_closing);
    }
    async Task<bool> AddressEditor(SavedAddress a, bool fresh) => await Sheets.Show<bool?>(done =>
    {
        var root = new DockPanel(); var h = SheetHost.Header(fresh ? "Add an address" : "Edit address"); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var s = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; GlassTextBox Box(string what, string v) { var b = new GlassTextBox(what, v) { Margin = new Thickness(0, 0, 0, 8) }; s.Children.Add(b); return b; } var name = Box("Full name", a.Name); var co = Box("Company", a.Company); var st = Box("Street and number", a.Street); var s2 = Box("Flat, floor", a.Street2); var zip = Box("Postcode", a.Zip); var city = Box("Town or city", a.City); var reg = Box("State or region", a.Region); var land = Box("Country", a.Country); var tel = Box("Phone", a.Phone); var mail = Box("Email", a.Email);
        var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var ok = new GlassButton(null, "Save", accent: true); ok.Click += () => { string T(GlassTextBox b) => Names.Clean(b.Text, 200); (a.Name, a.Company, a.Street, a.Street2, a.Zip, a.City, a.Region, a.Country, a.Phone, a.Email) = (T(name), T(co), T(st), T(s2), T(zip), T(city), T(reg), T(land), T(tel), T(mail)); done(a.Title.Length > 0); }; var b = SheetHost.Buttons(no, ok); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); root.Children.Add(new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); name.Loaded += (_, _) => name.Box.Focus(); return root;
    }, 480) == true;
}

/// <summary>A password on the clipboard: marked so that clipboard managers leave it alone, and gone after a while.</summary>
static class SecretClip
{
    /// <summary>For the checks: what was put there.</summary>
    internal static Action<string>? StandIn { get; set; }
    public static void Copy(Visual at, string text)
    {
        if (StandIn is { } see) { see(text); return; } if (Mac.Quiet) return; nint Board() => Mac.Send(Mac.C("NSPasteboard"), Mac.S("generalPasteboard")); long Count() => Mac.Pool(() => Mac.Send(Board(), Mac.S("changeCount")));
        Mac.Pool(() => { var b = Board(); Mac.Send(b, Mac.S("clearContents")); Mac.Send(b, Mac.S("setString:forType:"), Mac.Str(text), Mac.Str("public.utf8-plain-text")); Mac.Send(b, Mac.S("setString:forType:"), Mac.Str(""), Mac.Str("org.nspasteboard.ConcealedType")); return 0; }); long mine = Count(); DispatcherTimer.RunOnce(() => { if (Count() == mine) Mac.Pool(() => { Mac.Send(Board(), Mac.S("clearContents")); return 0; }); }, TimeSpan.FromSeconds(90));
    }
}
