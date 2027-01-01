using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>A notification a page or a user script has shown: its tab, whose it is, and what its script hasn't heard yet.</summary>
sealed class PageNote { public required string Id; public required Tab Tab; public required string From; public string Tag = ""; public readonly Queue<string> News = new(); public WebInside? Wait; }

/// <summary>
/// Websites' notifications (the web's Notification) while their tab is open. A site may ask after a real click only, over a safe
/// connection, never from a private tab or a frame; macOS shows them with the site's name; a click brings the tab to the front; and
/// they end with the page. Everything is decided here, with the site WebKit names: what the page's own half says changes nothing.
/// </summary>
public sealed partial class BrowserWindow
{
    static readonly Dictionary<string, PageNote> Notes = new(); const int NotesPerTab = 20; internal static int NotesShown => Notes.Count;

    /// <summary>Whether a site may notify from this tab, without asking anyone.</summary>
    PermissionState MayNotify(Tab t, string origin) => t.Private || origin.Length == 0 ? PermissionState.Block : _once.Contains(t.Id + "notifications" + origin) ? PermissionState.Allow : SitePermissions.Decide(S.SitePermissions, origin, "notifications");
    /// <summary>What the page's half starts with: only its own site's answer, and nothing when there is none.</summary>
    string NoteStart(Tab t, string url) { if (t.Private) return "*\ndenied"; var o = SitePermissions.Origin(url); return o.Length == 0 ? "" : MayNotify(t, o) switch { PermissionState.Allow => o + "\ngranted", PermissionState.Block => o + "\ndenied", _ => "" }; }

    async Task NoteAsk(Tab t, WebInside m, bool clicked)
    {
        var origin = SitePermissions.Origin(m.Site); string Say(PermissionState s) => s switch { PermissionState.Allow => "{\"state\":\"granted\"}", PermissionState.Block => "{\"state\":\"denied\"}", _ => "{\"state\":\"default\"}" };
        var now = m.Main ? MayNotify(t, origin) : PermissionState.Block; if (now == PermissionState.Ask && clicked && t == _cur && t.NoteNo < 3) { if (await MayUse(t, origin, "notifications")) AskMac(); else t.NoteNo++; now = MayNotify(t, origin); NotesChanged(); } m.Reply(Say(now));
    }
    /// <summary>macOS asks once for the whole app, and only now that something wants to notify.</summary>
    void AskMac() => Notices.Ask(ok => { if (!ok && !_closing) Toast("macOS doesn't let Arctolite Browser show notifications.", "Open settings", Notices.OpenSettings); });

    void NoteShow(Tab t, WebInside m, string from, string site, string title, string text, string tag, bool silent)
    {
        var mine = Notes.Values.Where(n => n.Tab == t).ToList(); var now = Environment.TickCount64; while (t.NoteTimes.TryPeek(out var first) && now - first > 10_000) t.NoteTimes.Dequeue(); if (_closing || t.Private || t.NoteTimes.Count >= 10) { m.Reply(); return; } t.NoteTimes.Enqueue(now);
        var n = tag.Length > 0 ? mine.FirstOrDefault(x => x.Tag == tag && x.From == from) : null; string id; if (n is not null) { id = n.Id; Notes.Remove(id); End(n); } else { id = "web-" + Guid.NewGuid().ToString("N"); if (mine.Count >= NotesPerTab) NoteGone(mine[0]); }
        Notes[id] = new PageNote { Id = id, Tab = t, From = from, Tag = tag }; Notices.Show(id, Names.Clean(title, 120) is { Length: > 0 } x ? x : site, Names.Clean(text, 400), site, silent, from); m.Reply($"{{\"id\":\"{id}\"}}");
    }
    void NoteWait(Tab t, WebInside m, string id) { if (!Notes.TryGetValue(id, out var n) || n.Tab != t) { m.Reply("{\"what\":\"close\"}"); return; } n.Wait?.Reply(); n.Wait = null; if (n.News.TryDequeue(out var w)) { if (w == "close") Notes.Remove(id); m.Reply($"{{\"what\":\"{w}\"}}"); } else n.Wait = m; }
    static void End(PageNote n) { var w = n.Wait; n.Wait = null; w?.Reply("{\"what\":\"close\"}"); }
    static void NoteGone(PageNote n) { if (!Notes.Remove(n.Id)) return; Notices.Clear(n.Id); End(n); }
    /// <summary>The page is gone, or may no longer: what it showed goes too.</summary>
    static void NotesGone(Tab t) { if (Notes.Count > 0) foreach (var n in Notes.Values.Where(n => n.Tab == t).ToList()) NoteGone(n); }
    /// <summary>A permission changed: open pages of the site hear it, and nothing of theirs stays when it was taken back.</summary>
    static void NotesChanged()
    {
        foreach (var w in Windows) foreach (var t in w._tabs) if (t.Pane is { Closed: false } p && t.Committed.Length > 0 && SitePermissions.Origin(t.Committed) is { Length: > 0 } o) { var s = w.MayNotify(t, o); if (s != PermissionState.Allow) foreach (var n in Notes.Values.Where(n => n.Tab == t && n.From == o).ToList()) NoteGone(n); _ = p.Run("document.dispatchEvent(new CustomEvent('arctolite-note-is',{detail:'{\"state\":\"" + (s switch { PermissionState.Allow => "granted", PermissionState.Block => "denied", _ => "default" }) + "\"}'}))", inside: true); }
    }
    /// <summary>Someone clicked one: its tab comes to the front, then its script hears of it.</summary>
    internal static void NoteClicked(string id)
    {
        if (!Notes.Remove(id, out var n)) { if (!Mac.Quiet && App_.Front is { } f) { if (f.WindowState == WindowState.Minimized) f.WindowState = WindowState.Normal; f.Activate(); } return; } // (of an earlier run, or its page is gone)
        if (Windows.FirstOrDefault(w => w._tabs.Contains(n.Tab)) is { } to) { if (to.WindowState == WindowState.Minimized) to.WindowState = WindowState.Normal; if (!MacApp.Headless) to.Activate(); to.ShowGrid(false); to.Activate(n.Tab); }
        var wait = n.Wait; n.Wait = null; if (wait is not null) { n.News.Enqueue("close"); Notes[id] = n; wait.Reply("{\"what\":\"click\"}"); } else { n.News.Enqueue("click"); n.News.Enqueue("close"); Notes[id] = n; }
    }

    // ───────── user scripts ─────────

    readonly HashSet<string> _scriptAsked = new();
    async Task NoteFromScript(Tab t, WebInside m, string file, string title, string text, string tag, bool silent)
    {
        var s = UserScripts.All().FirstOrDefault(s => s.File == file); if (s is null || t.Private) { m.Reply(); return; } var name = Names.Clean(s.Name, 60);
        if (s.Notify == PermissionState.Ask && t == _cur && !Sheets.IsOpen && _scriptAsked.Add(file))
        {
            int? r = await Sheets.Show<int?>(done => { var p = new StackPanel(); var i = Ui.Icon("sf:bell", 30, Skin.AccentInk); i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(i); p.Children.Add(SheetHost.Header($"The script “{name}” wants to show notifications", "You can change this any time in Extensions and scripts.")); void Add(string icon, string words, int n, bool accent = false) { var b = new GlassButton(icon, words, accent) { MinHeight = 42, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch }; b.Click += () => done(n); p.Children.Add(b); } Add(Glyph.Check, "Allow", 1, true); Add(Glyph.Close, "Never allow", 2); return p; }, 460);
            if (r is 1 or 2) { s.Notify = r == 1 ? PermissionState.Allow : PermissionState.Block; UserScripts.LetNotify(file, s.Notify); if (r == 1) AskMac(); }
        }
        if (s.Notify != PermissionState.Allow || !_tabs.Contains(t)) { m.Reply(); return; } NoteShow(t, m, "script:" + file, name, title, text, tag, silent);
    }
}
