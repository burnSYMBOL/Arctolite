using System.Net.Http;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using MailKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>Several messages at once, smart mailboxes, folders, and what Mail does with new mail by itself (rules, blocked senders).</summary>
public sealed partial class MailWindow
{
    // ───────── what a smart mailbox holds ─────────

    static bool Plain(FolderRole r) => r is FolderRole.Inbox or FolderRole.Archive or FolderRole.Other;
    IEnumerable<MailHeader> Everywhere(IEnumerable<MailAccount> accounts, Func<FolderRole, bool> which) => accounts.SelectMany(a => Store.Folders(a.Id).Where(f => which(f.Role)).SelectMany(f => Store.Headers(a.Id, f.FullName)));
    /// <summary>One message in several folders (Gmail's labels, "All Mail") counts once.</summary>
    static IEnumerable<MailHeader> Once(IEnumerable<MailHeader> hs) { var seen = new HashSet<string>(); foreach (var h in hs) if (h.MessageId is not { Length: > 0 } id || seen.Add(h.AccountId + id)) yield return h; }
    /// <summary>What the lists on this Mac say, taken before the work is done elsewhere.</summary>
    sealed record Lists(HashSet<string> Important, Marks Off, string? Query);
    sealed record Marks(HashSet<string> Keys, HashSet<string> Ids) { public static Marks Of(IEnumerable<Snooze> l) { var a = l.ToList(); return new(a.Select(s => s.Key).ToHashSet(), a.Select(s => s.MessageId).Where(i => !string.IsNullOrEmpty(i)).ToHashSet()!); } public bool Any => Keys.Count > 0; public bool Has(MailHeader h) => Keys.Contains(h.Key) || h.MessageId is { Length: > 0 } i && Ids.Contains(i); }
    IEnumerable<MailHeader> Of(MailView v, List<MailAccount> accounts, string? open, Lists x)
    {
        if (v == MailView.All) return accounts.SelectMany(a => Store.Headers(a.Id, InboxOf(a))); if (v == MailView.Flagged) return Once(Everywhere(accounts, r => r is not (FolderRole.Trash or FolderRole.Junk or FolderRole.Flagged or FolderRole.All)).Where(h => h.Flagged)); if (v.One) return Store.Headers(v.Account, v.Folder);
        if (v == MailView.Unread) return Once(Everywhere(accounts, Plain).Where(h => !h.Seen || h.Key == open)); if (v == MailView.Today) return Once(Everywhere(accounts, Plain).Where(h => h.Date.LocalDateTime.Date == DateTime.Today)); if (v == MailView.Files) return Once(Everywhere(accounts, r => Plain(r) || r == FolderRole.Sent).Where(h => h.HasAttachments));
        if (v == MailView.Important) return Once(Everywhere(accounts, Plain).Where(h => x.Important.Contains(h.FromAddress)));
        if (v == MailView.Snoozed) return Once(Everywhere(accounts, r => r is not (FolderRole.All or FolderRole.Flagged or FolderRole.Trash or FolderRole.Junk)).Where(x.Off.Has));
        if (x.Query is { } q) { var ask = MailQuery.Parse(q, DateTime.Now); return Once(Everywhere(accounts, r => r is not (FolderRole.Trash or FolderRole.Junk or FolderRole.Flagged or FolderRole.All)).Where(ask.Match)); } return [];
    }
    static string? NameOf(MailView v) => v == MailView.All ? "All Inboxes" : v == MailView.Flagged ? "Flagged" : v == MailView.Unread ? "Unread" : v == MailView.Today ? "Today" : v == MailView.Files ? "With Files" : v == MailView.Important ? "Important People" : v == MailView.Snoozed ? "Put Off" : v.One ? null : Store.Extra.Searches.FirstOrDefault(s => v.Folder == "*q:" + s.Id)?.Name;
    /// <summary>Folders that haven't been looked at for a while, so a smart mailbox isn't missing something. One small question each when nothing changed.</summary>
    async Task CatchUp()
    {
        if (!MailService.Online) return; var old = DateTimeOffset.UtcNow.AddMinutes(-10); await Task.WhenAll(Set.Accounts.ToList().Select(async a => { foreach (var f in Store.Folders(a.Id).Where(f => Plain(f.Role) || f.Role == FolderRole.Sent).Take(25).ToList()) { if (_closed || _view.One || !Set.Accounts.Contains(a)) return; var c = await Task.Run(() => Store.Cache(a.Id, f.FullName)); if (c.Synced is not { } t || t < old) await Sync(a, f.FullName, false); } }));
    }

    // ───────── a filter, and what's to do with a whole mailbox ─────────

    int _only; /// <summary>0: everything, 1: unread, 2: flagged, 3: with files.</summary>
    static readonly string[] Filters = ["Show everything", "Only unread", "Only flagged", "Only with files"];
    void BoxMenu()
    {
        var l = Filters.Select((t, i) => new MenuItemSpec(i == _only ? Glyph.Check : "", t, () => { _only = i; _seen = ""; _filter.GlyphText = i == 0 ? "sf:line.3.horizontal.decrease.circle" : "sf:line.3.horizontal.decrease.circle.fill"; Go(Load(false)); })).ToList(); l.Add(new("-", "-", null)); l.Add(new("sf:checkmark.circle", "Choose several…", () => Pick(true), Hint: "⌘-click")); l.Add(new("sf:envelope.open", "Mark all as read", () => Go(ReadAll())));
        if (_search.Text.Trim().Length > 0) l.Add(new("sf:sparkle.magnifyingglass", "Keep this search in the side bar…", () => Go(KeepSearch()))); if (Store.Extra.Searches.FirstOrDefault(s => _view.Folder == "*q:" + s.Id) is { } mine) { l.Add(new("sf:pencil", "Change this search…", () => Go(KeepSearch(mine)))); l.Add(new("sf:trash", "Remove this search", () => { Store.Extra.Searches.Remove(mine); Store.SaveSettings(); Open(MailView.All); Toast($"Removed “{mine.Name}”. The messages stay.", "Undo", () => { Store.Extra.Searches.Add(mine); Store.SaveSettings(); Boxes(); }); })); }
        if (_view.One && AccountOf(_view.Account) is { } a && Store.Folders(a.Id).FirstOrDefault(f => f.FullName == _view.Folder) is { } box) { l.Add(new("-", "-", null)); l.AddRange(FolderItems(a, box)); } ShowMenu(l, _filter);
    }
    List<MenuItemSpec> FolderItems(MailAccount a, MailFolderInfo f)
    {
        var l = new List<MenuItemSpec>(); if (f.Role is FolderRole.Trash or FolderRole.Junk) l.Add(new("sf:trash.slash", $"Empty {MailUi.Name(f.Role, f.Name)}…", () => Go(EmptyFolder(a, f)), Danger: true)); l.Add(new("sf:folder.badge.plus", f.Role == FolderRole.Other ? "New folder in here…" : "New folder…", () => Go(NewFolder(a, f.Role == FolderRole.Other ? f.FullName : null)))); if (f.Role == FolderRole.Other) { l.Add(new("sf:pencil", "Rename…", () => Go(Rename(a, f)))); l.Add(new("sf:folder.badge.minus", "Delete folder…", () => Go(DeleteFolder(a, f)), Danger: true)); } return l;
    }
    async Task Server(MailAccount a, string failed, Func<MailAccountClient, Task> what, string? done = null) { try { if (!MailService.Online) throw new MailOfflineException(); await Store.Steps.Run(a); if (Store.Steps.Any(a.Id)) throw new InvalidOperationException("Earlier changes still have to reach the server. Try again in a moment."); var c = MailService.Instance.For(a); await what(c); if (done is not null) Toast(done); } catch (Exception e) { Toast(failed + MailService.Friendly(e)); } Boxes(); _seen = ""; await Load(true); }
    async Task ReadAll()
    {
        if (!MailService.Online && (_view.One || _view == MailView.All && _only == 0 && _search.Text.Length == 0)) { var here = (_view.One ? Store.Headers(_view.Account, _view.Folder) : Set.Accounts.SelectMany(x => Store.Headers(x.Id, InboxOf(x)))).Where(h => !h.Seen).ToList(); await Flags(here, MessageFlags.Seen, true); Toast(here.Count == 0 ? "Everything was read already" : $"Marked {here.Count} message{(here.Count == 1 ? "" : "s")} as read", here.Count == 0 ? null : "Undo", () => Go(Flags(here, MessageFlags.Seen, false))); return; }
        if (_view.One && AccountOf(_view.Account) is { } a) { int n = 0; await Server(a, "Couldn't mark them: ", async c => { n = await c.ReadAll(_view.Folder); Toast(n == 0 ? "Everything was read already" : n == 1 ? "Marked 1 message as read" : $"Marked {n} messages as read"); }); return; }
        if (_view == MailView.All && _only == 0 && _search.Text.Length == 0) { int n = 0; foreach (var x in Set.Accounts.ToList()) await Server(x, "Couldn't mark them: ", async c => n += await c.ReadAll(InboxOf(x))); Toast(n == 0 ? "Everything was read already" : $"Marked {n} message{(n == 1 ? "" : "s")} as read"); return; } var hs = _threads.SelectMany(t => t.Messages).Where(m => !m.Seen).ToList(); if (hs.Count == 0) { Toast("Everything was read already"); return; } await Flags(hs, MessageFlags.Seen, true); Toast($"Marked {hs.Count} message{(hs.Count == 1 ? "" : "s")} as read", "Undo", () => Go(Flags(hs, MessageFlags.Seen, false)));
    }
    async Task EmptyFolder(MailAccount a, MailFolderInfo f)
    {
        var name = MailUi.Name(f.Role, f.Name); int n; try { await Store.Steps.Run(a); n = await MailService.Instance.For(a).Count(f.FullName); } catch (Exception e) { Toast(MailService.Friendly(e)); return; } if (n == 0) { Toast($"{name} is empty already"); return; }
        if (await Sheets.Confirm($"Empty {name}?", $"{(n == 1 ? "1 message is" : $"{n} messages are")} deleted for good, here and on every other device. This can't be undone.", $"Delete {n}", danger: true)) await Server(a, "Couldn't empty it: ", c => c.Empty(f.FullName), $"{name} is empty");
    }
    async Task NewFolder(MailAccount a, string? parent) { var n = (await Sheets.Prompt("New folder", "Name", "", "Make"))?.Trim(); if (string.IsNullOrEmpty(n)) return; if (n.IndexOfAny(['/', '\\', '*', '%', '"']) >= 0) { Toast("A folder's name can't have / \\ * % or quotes in it."); return; } await Server(a, "Couldn't make the folder: ", async c => { await c.CreateFolder(parent, n); await c.ListFolders(); }, $"Made “{n}”"); }
    async Task Rename(MailAccount a, MailFolderInfo f)
    {
        var n = (await Sheets.Prompt("Rename folder", "Name", f.Name, "Rename"))?.Trim(); if (string.IsNullOrEmpty(n) || n == f.Name) return; if (n.IndexOfAny(['/', '\\', '*', '%', '"']) >= 0) { Toast("A folder's name can't have / \\ * % or quotes in it."); return; }
        await Server(a, "Couldn't rename it: ", async c => { await c.RenameFolder(f.FullName, n); var was = f.FullName; var now = was[..^f.Name.Length] + n; foreach (var r in Store.Extra.Rules.Where(r => r.AccountId == a.Id && (r.MoveTo == was || r.MoveTo.StartsWith(was + "/", StringComparison.Ordinal)))) r.MoveTo = now + r.MoveTo[was.Length..]; Store.SaveSettings(); await c.ListFolders(); Open(new(a.Id, now)); }, $"Renamed to “{n}”");
    }
    async Task DeleteFolder(MailAccount a, MailFolderInfo f) { if (!await Sheets.Confirm($"Delete the folder “{f.Name}”?", "Only an empty folder can be deleted. It goes on every device.", "Delete", danger: true)) return; await Server(a, "It wasn't deleted: ", async c => { await c.DeleteFolder(f.FullName); await c.ListFolders(); Open(MailView.All); }, $"Deleted “{f.Name}”"); }
    async Task KeepSearch(SavedSearch? was = null)
    {
        var q = was is null ? _search.Text.Trim() : (await Sheets.Prompt("Change this search", "What to look for, like from:anna has:file", was.Query, "Next"))?.Trim(); if (string.IsNullOrEmpty(q)) return; var n = (await Sheets.Prompt("Keep this search", "Name in the side bar", was?.Name ?? q, "Keep"))?.Trim(); if (string.IsNullOrEmpty(n)) return; var s = was ?? new SavedSearch(); s.Name = n; s.Query = q; if (was is null) Store.Extra.Searches.Add(s); Store.SaveSettings(); _search.Text = ""; _seen = ""; Open(new("", "*q:" + s.Id));
    }

    // ───────── several at once ─────────

    readonly HashSet<string> _picks = new(); bool _picking; string? _lastPick; readonly Border _bulk = new() { IsVisible = false, Margin = new Thickness(14, 0, 14, 8), Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(12) }; TextBlock? _bulkCount;
    internal bool Picking => _picking; internal bool IsPicked(MailThread t) => _picks.Contains(t.Latest.Key); internal IReadOnlyList<MailThread> Picked => _threads.Where(IsPicked).ToList();
    internal void RowClicked(MailThread t, KeyModifiers m)
    {
        if (m.HasFlag(KeyModifiers.Shift)) { var from = _lastPick is { } k ? _threads.FindIndex(x => x.Latest.Key == k) : _sel is { } s ? _threads.IndexOf(s) : -1; int to = _threads.IndexOf(t); if (from < 0) from = to; Pick(true); for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) if (i >= 0) _picks.Add(_threads[i].Latest.Key); Picks(); return; }
        if (_picking || m.HasFlag(KeyModifiers.Meta)) { if (!_picking && _sel is { } s && s != t) _picks.Add(s.Latest.Key); Pick(true); if (!_picks.Remove(t.Latest.Key)) _picks.Add(t.Latest.Key); _lastPick = t.Latest.Key; Picks(); return; } _lastPick = t.Latest.Key; Go(OpenThread(t));
    }
    internal void Pick(bool on) { if (_picking == on) return; _picking = on; if (!on) _picks.Clear(); if (on) Bulk(); _bulk.IsVisible = on; Picks(); }
    void Unpick() { if (_picking) Pick(false); }
    void Picks() { if (_bulkCount is not null) _bulkCount.Text = _picks.Count == 0 ? "Click messages" : $"{_picks.Count} chosen"; foreach (var r in _rows.Children.OfType<MailRow>()) r.Fill(); }
    void Bulk()
    {
        _bulk.Background = P.Card; var s = new StackPanel(); var top = new DockPanel(); var done = new GlassButton(null, "Done"); done.Click += () => Pick(false); DockPanel.SetDock(done, Dock.Right); var all = new GlassButton(null, "All") { Margin = new Thickness(0, 0, 6, 0) }; AutomationProperties.SetName(all, "Choose all"); all.Click += PickAll; DockPanel.SetDock(all, Dock.Right); top.Children.Add(done); top.Children.Add(all); top.Children.Add(_bulkCount = Text("", 13.5, weight: FontWeight.SemiBold)); s.Children.Add(top);
        var w = new WrapPanel { Margin = new Thickness(-3, 4, 0, 0) }; void B(string g, string n, Action<IReadOnlyList<MailThread>, Control> a) { GlassButton b = null!; b = IconButton(g, n, () => { var p = Picked; if (p.Count == 0) { Toast("Click the messages first."); return; } a(p, b); }); w.Children.Add(b); }
        B("sf:envelope.open", "Mark chosen as read or unread", (p, _) => { bool on = p.Any(t => t.AnyUnread); Go(Flags(p.SelectMany(t => on ? t.Messages.Where(m => !m.Seen) : [t.Latest]).ToList(), MessageFlags.Seen, on)); }); B("sf:flag", "Flag chosen", (p, _) => { bool on = p.Any(t => !t.AnyFlagged); Go(Flags(p.SelectMany(t => on ? t.AnyFlagged ? [] : [t.Latest] : t.Messages.Where(m => m.Flagged)).ToList(), MessageFlags.Flagged, on)); });
        B("sf:clock", "Put chosen off", SnoozeMenu); B("sf:archivebox", "Archive chosen", (p, _) => Go(ToArchive(p))); B("sf:folder", "Move chosen", (p, _) => Go(MoveTo(p))); B("sf:xmark.bin", "Chosen are junk", (p, _) => Go(Junk(p))); B("sf:trash", "Delete chosen", (p, _) => Go(ToTrash(p))); s.Children.Add(w); _bulk.Child = s;
    }
    void PickAll() { Pick(true); if (_picks.Count == _threads.Count) _picks.Clear(); else foreach (var t in _threads) _picks.Add(t.Latest.Key); Picks(); }

    // ───────── junk, blocked and important senders ─────────

    bool InJunk(IReadOnlyList<MailThread> ts) => ts.All(t => RoleOf(t.Latest) == FolderRole.Junk);
    async Task Junk(IReadOnlyList<MailThread> ts)
    {
        bool back = InJunk(ts); var hs = ts.SelectMany(t => t.Messages).ToList(); string? To(string a) => back ? Store.Folders(a).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.FullName ?? "INBOX" : Store.Folders(a).FirstOrDefault(f => f.Role == FolderRole.Junk)?.FullName; if (hs.Select(h => h.AccountId).Distinct().Any(a => To(a) is null)) { Toast("This account has no Junk folder. Use Move to… instead."); return; }
        if (back) { int had = Store.Extra.Blocked.RemoveAll(b => hs.Any(h => h.FromAddress.Equals(b, StringComparison.OrdinalIgnoreCase))); if (had > 0) Store.SaveSettings(); } await Move(ts, To, back ? "Not junk: back in the inbox" : ts.Count > 1 ? $"Moved {ts.Count} to Junk" : "Moved to Junk", !back);
    }
    async Task Block(string who, bool ask = true)
    {
        who = who.Trim().ToLowerInvariant(); if (who.Length == 0) return; var x = Store.Extra; if (x.Blocked.Contains(who)) { x.Blocked.Remove(who); Store.SaveSettings(); Toast($"{who} isn't blocked any more"); return; } if (Set.Accounts.Any(a => MailAlias.Of(a).Contains(who, StringComparer.OrdinalIgnoreCase))) { Toast("That's your own address."); return; }
        if (ask && !await Sheets.Confirm($"Block {who}?", $"New mail from this address goes straight to the {(x.BlockedToJunk ? "Junk" : "Trash")}, as long as Mail is running. The sender isn't told.", "Block", danger: true)) return; x.Blocked.Add(who); x.Important.Remove(who); Store.SaveSettings(); Toast($"Blocked {who}", "Undo", () => { x.Blocked.Remove(who); Store.SaveSettings(); });
    }
    void Important(MailHeader h) { var x = Store.Extra.Important; var who = h.FromAddress.ToLowerInvariant(); if (who.Length == 0) return; bool on = !x.Remove(who); if (on) x.Add(who); Store.SaveSettings(); Boxes(); Repaint(); Toast(on ? $"{h.Sender} is important now" : $"{h.Sender} isn't marked as important any more"); }
    internal static bool IsImportant(MailHeader h) => h.FromAddress.Length > 0 && Store.Extra.Important.Contains(h.FromAddress.ToLowerInvariant());

    // ───────── rules ─────────

    /// <summary>What the rules want for each message. The first rule that moves it decides where; reading, flagging and silence add up.</summary>
    static Dictionary<MailHeader, (string? To, bool Read, bool Flag, bool Quiet, bool Blocked)> Judge(IEnumerable<MailHeader> hs, IReadOnlyList<MailRule> rules, bool blocked)
    {
        var x = Store.Extra; var r = new Dictionary<MailHeader, (string?, bool, bool, bool, bool)>(); string? Role(string a, FolderRole role) => Store.Folders(a).FirstOrDefault(f => f.Role == role)?.FullName;
        foreach (var h in hs) { if (blocked && x.Blocked.Contains(h.FromAddress.ToLowerInvariant())) { r[h] = ((x.BlockedToJunk ? Role(h.AccountId, FolderRole.Junk) : null) ?? Role(h.AccountId, FolderRole.Trash), true, false, true, true); if (r[h].Item1 is null) r.Remove(h); continue; } string? to = null; bool read = false, flag = false, quiet = false, any = false; foreach (var u in rules.Where(u => u.Match(h))) { any = true; to ??= u.Trash ? Role(h.AccountId, FolderRole.Trash) : u.MoveTo.Length > 0 && Store.Folders(h.AccountId).Any(f => f.FullName == u.MoveTo) ? u.MoveTo : null; read |= u.MarkRead; flag |= u.Flag; quiet |= u.Quiet; } if (any) r[h] = (to, read, flag, quiet, false); } return r;
    }
    /// <summary>Does it. Returns how many messages something was done with.</summary>
    async Task<int> Apply(MailAccount a, Dictionary<MailHeader, (string? To, bool Read, bool Flag, bool Quiet, bool Blocked)> all)
    {
        if (all.Count == 0) return 0; var read = all.Where(p => p.Value.Read && !p.Key.Seen).Select(p => p.Key).ToList(); var flag = all.Where(p => p.Value.Flag && !p.Key.Flagged).Select(p => p.Key).ToList(); int n = read.Union(flag).Union(all.Where(p => p.Value.To is { } t && t != p.Key.Folder).Select(p => p.Key)).Count();
        await Store.Steps.Flag(read, MessageFlags.Seen, true); await Store.Steps.Flag(flag, MessageFlags.Flagged, true); foreach (var g in all.Where(p => p.Value.To is { } t && t != p.Key.Folder).GroupBy(p => p.Value.To!)) await Store.Steps.Move(g.Select(p => p.Key).ToList(), g.Key); await Store.Steps.Run(a); return n;
    }
    /// <summary>New mail: blocked senders and rules first. What's left is worth telling about.</summary>
    async Task<List<MailHeader>> Sorted(MailAccount a, List<MailHeader> fresh)
    {
        var x = Store.Extra; if (x.FollowUps.RemoveAll(f => fresh.Any(h => Answers(h, f))) > 0) LaterChanged(); if (x.Rules.Count == 0 && x.Blocked.Count == 0) return fresh; var all = Judge(fresh, x.Rules, true); if (all.Count == 0) return fresh; try { await Apply(a, all); } catch (Exception e) { Log.Warn("Mail rules: " + e.GetType().Name); Toast("A rule couldn't do its work: " + MailService.Friendly(e)); return fresh; } return fresh.Where(h => !all.TryGetValue(h, out var w) || !w.Quiet && w.To is null).ToList();
    }
    async Task RunRule(MailRule r) { int n = 0; try { foreach (var a in Set.Accounts.ToList()) n += await Apply(a, Judge(Store.Headers(a.Id, InboxOf(a)), [r], false)); Toast(n == 0 ? "It fits no message in the inbox" : $"Done with {n} message{(n == 1 ? "" : "s")}"); } catch (Exception e) { Toast("The rule stopped: " + MailService.Friendly(e)); } Boxes(); _seen = ""; await Load(true); }
    static string Say(MailRule r)
    {
        var c = r.Conditions.Where(x => x.Text.Trim().Length > 0).Select(x => (x.Part switch { MailRulePart.From => "from", MailRulePart.To => "to", MailRulePart.Subject => "subject has", _ => "has" }) + $" “{x.Text.Trim()}”").ToList(); if (r.OnlyWithFiles) c.Add("has files"); var d = new List<string>(); if (r.Trash) d.Add("move to the Trash"); else if (r.MoveTo.Length > 0) d.Add("move to " + r.MoveTo); if (r.MarkRead) d.Add("mark as read"); if (r.Flag) d.Add("flag"); if (r.Quiet) d.Add("no notification"); return "Mail " + string.Join(r.All ? " and " : " or ", c) + ": " + string.Join(", ", d);
    }
    internal async Task Rules()
    {
        while (!_closed)
        {
            if (Sheets.IsOpen) return; MailRule? edit = null, run = null; bool add = false; await Sheets.Show<bool?>(done =>
            {
                var s = new StackPanel(); s.Children.Add(SheetHost.Header("Rules", "What Mail does by itself with new mail in the inbox. It works while Mail is running, also in the menu bar.")); var l = new StackPanel { Spacing = 8 };
                foreach (var r in Store.Extra.Rules.ToList()) { var g = new StackPanel(); g.Children.Add(SwitchRow(r.Name.Length > 0 ? r.Name : "Rule", Say(r), r.On, v => { r.On = v; Store.SaveSettings(); })); var w = new WrapPanel(); void B(string t, Action a, bool danger = false) { var b = new GlassButton(null, t, danger: danger) { Margin = new Thickness(0, 2, 8, 4) }; AutomationProperties.SetName(b, t + " " + r.Name); b.Click += a; w.Children.Add(b); } B("Edit", () => { edit = r; done(true); }); B("Use on the inbox now", () => { run = r; done(true); }); B("Delete", () => { int at = Store.Extra.Rules.IndexOf(r); Store.Extra.Rules.Remove(r); Store.SaveSettings(); l.Children.Remove(g.Parent as Control ?? g); Toast("Rule deleted", "Undo", () => { Store.Extra.Rules.Insert(Math.Min(at, Store.Extra.Rules.Count), r); Store.SaveSettings(); }); }, true); g.Children.Add(w); l.Children.Add(new Border { Background = Skin.GlassFill, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 2, 14, 6), Child = g }); }
                if (Store.Extra.Rules.Count == 0) l.Children.Add(Ui.Text("No rules yet. For example: mail from your bank goes to a folder, or newsletters come in without a sound.", 13.5, Skin.SubText, wrap: true)); s.Children.Add(TimeKit.Scroll(l, 440)); var n = new GlassButton(Glyph.Add, "New rule…"); n.Click += () => { add = true; done(true); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(n, ok)); return s;
            }, 600);
            if (run is not null) { await RunRule(run); return; } if (add) await EditRule(new MailRule { Conditions = { new() } }, true); else if (edit is not null) await EditRule(edit, false); else return;
        }
    }
    /// <summary>Makes or changes a rule. True: kept.</summary>
    internal async Task<bool> EditRule(MailRule was, bool isNew)
    {
        var r = System.Text.Json.JsonSerializer.Deserialize<MailRule>(System.Text.Json.JsonSerializer.Serialize(was, AppHost.Json), AppHost.Json)!; if (r.Conditions.Count == 0) r.Conditions.Add(new()); var folders = Set.Accounts.SelectMany(a => Store.Folders(a.Id).Where(f => f.Role is FolderRole.Other or FolderRole.Archive or FolderRole.Junk).Select(f => (A: a, F: f))).ToList();
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Spacing = 6 }; s.Children.Add(SheetHost.Header(isNew ? "New rule" : "Edit rule")); var body = new StackPanel { Spacing = 8 }; var name = new GlassTextBox("Name (optional)", r.Name) { Height = 38 }; body.Children.Add(name); body.Children.Add(SettingsCaption("When a new message")); var cs = new StackPanel { Spacing = 8 }; body.Children.Add(cs); var status = Ui.Text("", 13, Skin.Danger, wrap: true); status.IsVisible = false; void Bad(string t) { status.Text = t; status.IsVisible = true; }
            var any = new ChoiceChips(["All of these", "One of these"], r.All ? 0 : 1); any.SelectionChanged += i => r.All = i == 0; void Rows() { cs.Children.Clear(); foreach (var c in r.Conditions) { var part = new ChoiceChips(["From", "To", "Subject", "Any words"], (int)c.Part); part.SelectionChanged += i => c.Part = (MailRulePart)i; var t = new GlassTextBox("has these letters in it, like a name or @shop.com", c.Text) { Height = 38 }; AutomationProperties.SetName(t.Box, "Condition " + (r.Conditions.IndexOf(c) + 1)); t.Box.TextChanged += (_, _) => c.Text = t.Text; var g = new DockPanel(); if (r.Conditions.Count > 1) { var x = IconButton("sf:minus.circle", "Remove this condition", () => { r.Conditions.Remove(c); Rows(); }); DockPanel.SetDock(x, Dock.Right); g.Children.Add(x); } g.Children.Add(t); cs.Children.Add(part); cs.Children.Add(g); } any.IsVisible = r.Conditions.Count > 1; } Rows(); var more = new GlassButton(Glyph.Add, "Another condition") { HorizontalAlignment = HorizontalAlignment.Left }; more.Click += () => { r.Conditions.Add(new()); Rows(); }; body.Children.Add(more); body.Children.Add(any); body.Children.Add(SwitchRow("Only with files", "", r.OnlyWithFiles, v => r.OnlyWithFiles = v));
            ChoiceChips? where = null; GlassButton to = null!; void Moved() => to.Text = "Move to: " + Where(); if (Set.Accounts.Count > 1) { body.Children.Add(SettingsCaption("In")); var names = new[] { "Every account" }.Concat(Set.Accounts.Select(a => a.Name.Length > 0 ? a.Name : a.Email)).ToArray(); var ac = new ChoiceChips(names, Set.Accounts.FindIndex(a => a.Id == r.AccountId) + 1); where = ac; ac.SelectionChanged += i => { var id = i == 0 ? "" : Set.Accounts[i - 1].Id; if (id != r.AccountId && r.MoveTo.Length > 0) { r.MoveTo = ""; Moved(); } r.AccountId = id; }; body.Children.Add(ac); }
            body.Children.Add(SettingsCaption("Do this")); string Where() => r.Trash ? "the Trash" : r.MoveTo.Length > 0 ? r.MoveTo : "leave it in the inbox"; to = new GlassButton("sf:folder", "Move to: " + Where()) { HorizontalAlignment = HorizontalAlignment.Left }; to.Click += () => Go(Choose()); body.Children.Add(to); async Task Choose() { var o = new List<(string, string)> { ("sf:tray", "Leave it in the inbox"), ("sf:trash", "The Trash") }; o.AddRange(folders.Select(f => (MailUi.Glyph(f.F.Role), (Set.Accounts.Count > 1 ? (f.A.Name.Length > 0 ? f.A.Name : f.A.Email) + " · " : "") + f.F.FullName))); int i = await Sheets.Pick("Move to", o); if (i < 0) return; r.Trash = i == 1; r.MoveTo = i > 1 ? folders[i - 2].F.FullName : ""; if (i > 1) { r.AccountId = folders[i - 2].A.Id; where?.Select(Set.Accounts.IndexOf(folders[i - 2].A) + 1, false); } Moved(); status.IsVisible = false; }
            body.Children.Add(SwitchRow("Mark as read", "", r.MarkRead, v => r.MarkRead = v)); body.Children.Add(SwitchRow("Flag it", "", r.Flag, v => r.Flag = v)); body.Children.Add(SwitchRow("No notification", "", r.Quiet, v => r.Quiet = v)); s.Children.Add(TimeKit.Scroll(body, 460)); s.Children.Add(status);
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var yes = new GlassButton(null, isNew ? "Make rule" : "Save", accent: true); yes.Click += () => { r.Name = name.Text.Trim(); r.Conditions.RemoveAll(c => c.Text.Trim().Length == 0 && r.Conditions.Count > 1); if (r.Conditions.All(c => c.Text.Trim().Length == 0) && !r.OnlyWithFiles) { Bad("Say which messages it's for."); return; } if (!r.Does) { Bad("Choose what to do with them."); return; } if (r.Name.Length == 0) r.Name = r.Conditions[0].Text.Trim() is { Length: > 0 } t ? t : "Mail with files"; done(true); }; s.Children.Add(SheetHost.Buttons(no, yes)); return s;
        }, 600);
        if (ok != true) return false; int at = Store.Extra.Rules.FindIndex(x => x.Id == r.Id); if (at >= 0) Store.Extra.Rules[at] = r; else Store.Extra.Rules.Add(r); Store.SaveSettings(); Toast(isNew ? "Rule made. It's used on new mail from now on." : "Rule saved", "Use on the inbox now", () => Go(RunRule(r))); return true;
    }
    internal async Task BlockedSenders()
    {
        if (Sheets.IsOpen) return; await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Blocked senders", "Their new mail goes away by itself while Mail is running.")); var l = new StackPanel { Spacing = 4 }; void Fill() { l.Children.Clear(); foreach (var b in Store.Extra.Blocked.ToList()) { var g = new DockPanel(); var x = new GlassButton(null, "Unblock"); AutomationProperties.SetName(x, "Unblock " + b); x.Click += () => { Store.Extra.Blocked.Remove(b); Store.SaveSettings(); Fill(); }; DockPanel.SetDock(x, Dock.Right); g.Children.Add(x); g.Children.Add(Ui.Text(b, 14, Skin.Text)); l.Children.Add(g); } if (Store.Extra.Blocked.Count == 0) l.Children.Add(Ui.Text("Nobody is blocked. Block a sender from the ⋯ menu above a message.", 13.5, Skin.SubText, wrap: true)); } Fill(); s.Children.Add(TimeKit.Scroll(l, 300)); s.Children.Add(SettingsCaption("Their mail goes to")); var c = new ChoiceChips(["The Trash", "Junk"], Store.Extra.BlockedToJunk ? 1 : 0); c.SelectionChanged += i => { Store.Extra.BlockedToJunk = i == 1; Store.SaveSettings(); }; s.Children.Add(c);
            var more = new GlassTextBox("name@example.com") { Height = 38, Margin = new Thickness(0, 10, 0, 0) }; AutomationProperties.SetName(more.Box, "Address to block"); s.Children.Add(more); var add = new GlassButton(null, "Block"); add.Click += () => { if (!MailText.IsValidAddress(more.Text)) { Toast("Enter a full email address."); return; } if (!Store.Extra.Blocked.Contains(more.Text.Trim().ToLowerInvariant())) Go(Block(more.Text, false)); more.Text = ""; Fill(); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(add, ok)); return s;
        }, 520);
    }

    // ───────── invitations, mailing lists ─────────

    /// <summary>Which of my addresses was invited.</summary>
    MailAccount? Invited(MailInvite i) => Set.Accounts.FirstOrDefault(a => i.Event.Invitees?.Any(x => x.Email is { } at && MailAlias.Of(a).Contains(at, StringComparer.OrdinalIgnoreCase)) == true) ?? (_open is { } h ? AccountOf(h) : null) ?? Set.Accounts.FirstOrDefault();
    internal static string AnswerKey(MailInvite i) => i.Event.Uid + "/" + i.Event.Sequence;
    /// <summary>Yes, no or maybe: goes to who invited, in the form their calendar reads.</summary>
    internal async Task AnswerInvite(MailInvite i, string status)
    {
        if (Invited(i) is not { } a || i.Event.OrganizerEmail is not { Length: > 0 } to || !MailText.IsValidAddress(to)) { Toast("The invitation doesn't say who to answer. Reply to the message instead."); return; } var e = i.Event; var (name, _) = MailSetup.From(a); var word = status == "accepted" ? "Accepted" : status == "declined" ? "Declined" : "Tentative"; var me = e.Invitees?.FirstOrDefault(x => x.Email.Equals(a.Email, StringComparison.OrdinalIgnoreCase))?.Email ?? a.Email;
        var d = new Draft { AccountId = a.Id, To = to, Subject = $"{word}: {MailSafe.Line(e.Title, 300)}", Plain = true, Text = $"{(name is { Length: > 0 } ? name : a.Email)} {(status == "accepted" ? "will come" : status == "declined" ? "can't come" : "may come")}: {MailSafe.Line(e.Title, 300)}\n{Invites.When(e)}\n", Calendar = IcsWriter.Reply(e, me, name, status), Changed = DateTimeOffset.Now };
        var x = Store.Extra; var key = AnswerKey(i); var was = x.Answers.GetValueOrDefault(key); await Outbox.Put(d, DateTimeOffset.Now.AddSeconds(x.UndoSeconds), false); x.Answers[key] = status; while (x.Answers.Count > 500) x.Answers.Remove(x.Answers.Keys.First()); Store.SaveSettings(); View.Again(); Toast(status == "accepted" ? "Your yes is on its way" : status == "declined" ? "Your no is on its way" : "Your maybe is on its way", "Undo", () => Go(Undo()));
        async Task Undo() { if (!await Outbox.Take(d)) { Toast("The answer is out already. You can give another one."); return; } await Drafts.Drop(d.Id); if (was is null) x.Answers.Remove(key); else x.Answers[key] = was; Store.SaveSettings(); View.Again(); Toast("Not answered"); }
    }
    internal static HttpMessageHandler? WebStandIn { get; set; }
    /// <summary>Off the list, the way the message itself offers. Nothing is sent before the click in the question.</summary>
    internal async Task Unsubscribe(MailUnsubscribe u, string sender, MailBase at)
    {
        var Sheets = at.Sheet;
        if (u.OneClick && u.Web is { } web)
        {
            var host = new Uri(web).IdnHost; if (!await Sheets.Confirm("Leave this mailing list?", $"Mail asks {host} to take you off the list. It learns that your address is in use, so do this only with lists you know; block the others.", "Unsubscribe")) return;
            try { using var http = new HttpClient(WebStandIn ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }, WebStandIn is null) { Timeout = TimeSpan.FromSeconds(20) }; using var r = await http.PostAsync(web, new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" })); if ((int)r.StatusCode < 400) { at.Toast($"{sender} was asked to take you off the list"); return; } } catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { Log.Info("Mail unsubscribe: " + e.GetType().Name); } if (await Sheets.Confirm("That didn't work", $"{host} didn't take the request. Its page can be opened in your browser instead.", "Open the page")) MailApp.Browse(web); return;
        }
        if (u.Mailto is { } m && MailtoLink.Parse(m) is { } l) { if (!await Sheets.Confirm("Leave this mailing list?", $"Mail writes to {MailSafe.Line(l.To[0], 200)} to take you off the list. It learns that your address is in use, so do this only with lists you know; block the others.", "Unsubscribe")) return; var a = (_open is { } h ? AccountOf(h) : null) ?? Set.Accounts.FirstOrDefault(); if (a is null) return; var d = new Draft { AccountId = a.Id, To = l.To[0], Subject = MailSafe.Line(l.Subject ?? "unsubscribe"), Text = l.Body is { Length: > 0 and < 2000 } b ? b : "unsubscribe", Plain = true }; await Outbox.Put(d, DateTimeOffset.Now.AddSeconds(Store.Extra.UndoSeconds), false); Held(d); return; }
        if (u.Web is { } page) await View.Follow(page);
    }
}

/// <summary>An event that came with a message: an invitation, a change, a cancellation, or someone's answer.</summary>
public sealed record MailInvite(CalEvent Event, string Method, string Ics);

static class Invites
{
    public static MailInvite? Read(string ics)
    {
        if (ics.Length > 1_000_000) return null; try { var c = IcsParser.Parse(ics); var e = c.Events.FirstOrDefault(x => x.RecurrenceId is null) ?? c.Events.FirstOrDefault(); return e is null ? null : new(e, (c.Method ?? "PUBLISH").ToUpperInvariant(), ics); } catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException) { Log.Info("Mail invitation: " + e.GetType().Name); return null; }
    }
    public static string When(CalEvent e)
    {
        if (e.AllDay) return e.End.AddDays(-1) > e.Start ? $"{e.Start:dddd d MMMM} – {e.End.AddDays(-1):dddd d MMMM yyyy}" : $"{e.Start:dddd d MMMM yyyy}, all day"; DateTime L(DateTime t) => e.TimeZone is { } z ? TimeZoneMap.Convert(t, TimeZoneMap.Find(z), TimeZoneInfo.Local) : t; var (a, b) = (L(e.Start), L(e.End)); return $"{a:dddd d MMMM yyyy}, {TimeKit.Time(a)} – {(b.Date > a.Date ? b.ToString("ddd d MMM ") : "")}{TimeKit.Time(b)}";
    }
    /// <summary>Hands the event to Arctolite Calendar, or whatever opens .ics files.</summary>
    public static void Add(MailInvite i)
    {
        var dir = Path.Combine(AppHost.DataDir(MailApp.Info), "Invitations"); Directory.CreateDirectory(dir); foreach (var old in Directory.EnumerateFiles(dir, "*.ics")) if (DateTime.UtcNow - File.GetCreationTimeUtc(old) > TimeSpan.FromDays(2)) File.Delete(old); var p = MailSafe.Free(dir, MailSafe.FileName(MailSafe.Line(i.Event.Title, 60).Replace('/', '-') + ".ics")); File.WriteAllText(p, i.Ics); if (ArctoliteApps.Installed("calendar")) ArctoliteApps.Open("calendar", p); else Mac.OpenFile(p);
    }
}
