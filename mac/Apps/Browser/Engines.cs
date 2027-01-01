using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>A search engine the user added: its address with %s where the words go, and the word that calls it in the address bar.</summary>
public sealed class OwnEngine { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } = ""; public string Url { get; set; } = ""; public string Key { get; set; } = ""; }

/// <summary>Where a search goes: one of the built-in engines or one of the user's own.</summary>
static class Engines
{
    static BrowserPrefs P => BrowserEngine.Prefs; public static OwnEngine? Own => P.SearchOwn.Length == 0 ? null : P.Engines.FirstOrDefault(e => e.Id == P.SearchOwn);
    public static string Name => Own?.Name ?? Omnibox.EngineName(P.Web.Search);
    public static string Url(string words) => Own is { } o ? Fill(o.Url, words) : Omnibox.SearchUrl(P.Web.Search, words);
    /// <summary>Where suggestions come from; null for the user's own (what is typed goes to nobody the user didn't choose).</summary>
    public static string? Suggest(string words) => Own is null ? Omnibox.SuggestUrl(P.Web.Search, words) : null;
    static string Fill(string url, string words) => url.Replace("%s", Uri.EscapeDataString(words.Trim()));
    /// <summary>"yt cats": the user's words first, then the built-in ones (when they're on).</summary>
    public static (string url, SearchKeyword keyword)? ByKey(string text) => Omnibox.ResolveKeyword(text, P.Engines.Where(e => e.Key.Length > 0).Select(e => new SearchKeyword(e.Key, e.Name, e.Url.Replace("%s", "{q}"))).Concat(P.Web.SearchKeywords ? Omnibox.Keywords : []));
    /// <summary>What a typed line opens (see <see cref="Names.Typed"/> for what is let through).</summary>
    public static string? Typed(string text, bool keys = true) => Names.Typed(text, P.Web.Search, false, t => keys && ByKey(t) is { } k ? k.url : Omnibox.ToUrl(t) ?? Url(t));

    /// <summary>The address as it is kept, or why it can't be used.</summary>
    public static (string Url, string Why) Check(string url)
    {
        url = Names.Clean(url, 2000); if (url.Length > 0 && !url.Contains("://")) url = "https://" + url; if (!url.Contains("%s")) return ("", "Put %s in the address, where the words you search for go."); string With(string x) => url.Replace("%s", x);
        if (!Uri.TryCreate(With("x"), UriKind.Absolute, out var a) || !Uri.TryCreate(With("y"), UriKind.Absolute, out var b) || a.Scheme is not ("http" or "https") || a.Host.Length == 0) return ("", "That isn't the address of a website."); return a.Authority != b.Authority ? ("", "The %s can't be part of the site's name.") : (url, "");
    }
    public static string CheckKey(string key, OwnEngine self) => key.Length > 20 || key.Any(char.IsWhiteSpace) ? "The shortcut is one short word." : key.Length > 0 && P.Engines.Any(e => e != self && e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? "Another engine has that shortcut." : "";
    public static List<OwnEngine> Fix(List<OwnEngine>? l) => (l ?? []).Where(e => e?.Id is { Length: > 0 } && e.Name is { Length: > 0 } && Check(e.Url ?? "").Url.Length > 0).Select(e => { e.Key ??= ""; return e; }).DistinctBy(e => e.Id).Take(100).ToList();
}

public sealed partial class BrowserWindow
{
    async Task EnginesSheet()
    {
        Func<Task>? next; do
        {
            next = await Sheets.Show<Func<Task>?>(done =>
            {
                var root = new DockPanel(); var h = SheetHost.Header("Search engines of your own", "Any site with a search. Type its shortcut, a space and the words in the address bar, or make it the one that is always used."); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); var add = new GlassButton(Glyph.Add, "Add…", glyphSize: 13); add.Click += () => done(async () => { var e = new OwnEngine(); if (await EngineEditor(e, true)) { Prefs.Engines.Add(e); BrowserEngine.Save(); } }); var bs = SheetHost.Buttons(add, ok); DockPanel.SetDock(bs, Dock.Bottom); root.Children.Add(bs); var l = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; root.Children.Add(new ScrollViewer { Content = l, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
                foreach (var e in Prefs.Engines) { bool on = Prefs.SearchOwn == e.Id; var star = Small(on ? "sf:star.fill" : "sf:star", on ? $"“{e.Name}” is always used" : $"Always search with {e.Name}", () => done(() => { Prefs.SearchOwn = on ? "" : e.Id; BrowserEngine.Save(); return Task.CompletedTask; })); var rm = Small(Glyph.Delete, "Delete " + e.Name, () => done(async () => { if (!await Sheets.Confirm($"Delete “{e.Name}”?", Names.Clean(e.Url, 200), "Delete", danger: true)) return; Prefs.Engines.Remove(e); if (Prefs.SearchOwn == e.Id) Prefs.SearchOwn = ""; BrowserEngine.Save(); })); var r = Row(); r.Children.Add(star); r.Children.Add(rm); l.Children.Add(Line(Ui.Icon(Glyph.Search, 17, Skin.SubText), e.Name, (e.Key.Length > 0 ? $"“{e.Key}”  ·  " : "") + Names.Clean(e.Url, 200), () => done(async () => { if (await EngineEditor(e, false)) BrowserEngine.Save(); }), null, r)); }
                if (Prefs.Engines.Count == 0) { var n = Ui.Text("None yet. Search for something on a site, copy the address of the results, and put %s where your words are.", 13.5, Skin.SubText, wrap: true); n.Margin = new Thickness(0, 6); l.Children.Add(n); } return root;
            }, 560); if (next is not null) await next();
        } while (next is not null);
    }
    async Task<bool> EngineEditor(OwnEngine e, bool fresh) => await Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(fresh ? "Add a search engine" : "Edit search engine")); GlassTextBox Box(string what, string v, string help) { var b = new GlassTextBox(what, v); s.Children.Add(b); var t = Ui.Text(help, 12.5, Skin.SubText, wrap: true); t.Margin = new Thickness(4, 3, 0, 10); s.Children.Add(t); return b; } var name = Box("Name", e.Name, "As it's shown in the browser."); var url = Box("Address with %s", e.Url, "%s stands for the words: https://example.com/search?q=%s"); var key = Box("Shortcut", e.Key, "A short word such as “r”. Without one it can only be the engine that is always used."); var bad = Ui.Text("", 13, Skin.Danger, wrap: true); bad.IsVisible = false; s.Children.Add(bad);
        void Try() { var (u, why) = Engines.Check(url.Text); var k = Names.Clean(key.Text, 40); if (why.Length == 0) why = Engines.CheckKey(k, e); var n = Names.Clean(name.Text, 40); if (why.Length > 0) { bad.Text = why; bad.IsVisible = true; return; } e.Name = n.Length > 0 ? n : Names.Site(u.Replace("%s", "")); e.Url = u; e.Key = k; done(true); } foreach (var b in new[] { name, url, key }) b.Box.KeyDown += (_, a) => { if (a.Key == Key.Enter) { a.Handled = true; Try(); } };
        var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var ok = new GlassButton(null, fresh ? "Add" : "Save", accent: true); ok.Click += Try; s.Children.Add(SheetHost.Buttons(no, ok)); name.Loaded += (_, _) => name.Box.Focus(); return s;
    }, 500) == true;
}
