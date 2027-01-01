using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>Extensions and user scripts: their buttons, their sheet, and what extensions ask of the browser.</summary>
public sealed partial class BrowserWindow
{
    readonly StackPanel _extensionRow = Row(); readonly long _number = ++_windows; static long _windows; static bool _telling;

    /// <summary>Extensions hear about windows and tabs (never private ones), once per round.</summary>
    static void TellExtensions()
    {
        if (_telling || !Extensions.Any) return; _telling = true; Dispatcher.UIThread.Post(() =>
        {
            _telling = false; if (Windows.Count == 0) return; var front = Windows.FirstOrDefault(w => w.IsActive) ?? Windows[^1]; Extensions.Tell(Windows.Select(w => (w._number, new Rect(w.Position.X, w.Position.Y, w.Bounds.Width, w.Bounds.Height), w == front)).ToList(), Windows.SelectMany(w => w._tabs.Where(t => !t.Private && !t.Special).Select((t, i) => new Extensions.TabFacts(t.Id, w._number, t.Pane is { Closed: false } p ? p.Handle : 0, t.Url, t.Name, t == w._cur, t.Pinned, t.Muted, t.Playing, t.Loading, i))).ToList());
        }, DispatcherPriority.Send);
    }
    void OnExtensions() { if (_closing) return; FillExtensionButtons(); TellExtensions(); _extensionList?.Invoke(); }
    void FillExtensionButtons()
    {
        _extensionRow.Children.Clear(); _extensionRow.IsVisible = _cur?.Private != true && Bounds.Width is 0 or >= 720; foreach (var i in Extensions.Items.Where(i => i.Loaded && i.Button is not null).Take(Bounds.Width >= 1000 ? 8 : 3))
        {
            var b = Small("sf:puzzlepiece.extension", i.Name, () => { }); var g = new Grid(); g.Children.Add(i.Icon is { } p ? Picture(p, 18) : Ui.Icon("sf:puzzlepiece.extension", 15, P.Text)); if (i.Button!.Badge.Length > 0) g.Children.Add(new Border { Background = Purple, CornerRadius = new CornerRadius(5), Padding = new Thickness(3, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -9, -7), Child = new TextBlock { Text = i.Button.Badge, FontSize = 9, FontWeight = FontWeight.Bold, Foreground = Brushes.White } }); b.SetIcon(g); b.Opacity = i.Button.On ? 1 : 0.45; b.ToolTip = i.Button.Label.Length > 0 ? i.Button.Label : i.Name; b.Click += () => UseExtension(i, b); b.OnRightClick(() => ExtensionMenu(i, b)); _extensionRow.Children.Add(b);
        }
    }
    nint View => MacApp.Headless ? 0 : TryGetPlatformHandle() is Avalonia.Platform.IMacOSTopLevelPlatformHandle m ? m.NSView : 0; // (real windows only)
    void UseExtension(ExtensionItem i, Control at) { if (_cur is not { } t) return; if (i.Button is { On: false }) { Toast($"“{i.Name}” has nothing to do on this page."); return; } Extensions.Click(i, t.Id, View, new Rect(at.TranslatePoint(default, this) ?? default, at.Bounds.Size)); }
    /// <summary>What extensions add, as entries of the browser's own menus.</summary>
    static IEnumerable<MenuItemSpec> Added_(List<(ExtensionItem From, List<Extensions.Entry> Entries)> all) { foreach (var (i, l) in all) { yield return new("-", "-", null); foreach (var e in l) yield return e.Line ? new("-", "-", null) : new(e.Checked ? Glyph.Check : e.Depth == 0 ? "sf:puzzlepiece.extension" : "", new string(' ', e.Depth * 4) + e.Text, e.On ? () => Extensions.Choose(e) : null); } }
    async void ExtensionMenu(ExtensionItem i, Control at) => ShowMenu([.. _cur is { Private: false } t ? Added_(await Extensions.Menu(t.Id, i)).Skip(1).Append(new("-", "-", null)).SkipWhile(x => x.Text == "-") : [], new(Glyph.Settings, "Its settings…", i.HasOptions && i.Loaded ? () => Extensions.Options(i, View) : null), new("sf:puzzlepiece.extension", "Extensions and scripts…", () => _ = ExtensionsSheet()), new(Glyph.Delete, "Remove…", () => _ = RemoveExtension(i), Danger: true)], at, i.Name);
    async Task RemoveExtension(ExtensionItem i) { if (await Sheets.Confirm($"Remove “{i.Name}”?", "Its settings and everything it stored are deleted too.", "Remove", danger: true)) { await Extensions.Remove(i); Toast($"“{i.Name}” removed"); } }

    /// <summary>What an extension wants. Addresses go through the same gate as everyone's; new permissions need the user's yes.</summary>
    void OnWish(Extensions.Wish what, ExtensionItem? i, long tab, string text, Action<bool>? answer)
    {
        if (_closing || Windows.FirstOrDefault(w => w.IsActive) is { } a && a != this || Windows.All(w => !w.IsActive) && Windows[^1] != this) return; var t = Windows.SelectMany(w => w._tabs).FirstOrDefault(t => t.Id == tab && !t.Private); var home = t is null ? null : Windows.First(w => w._tabs.Contains(t));
        switch (what)
        {
            case Extensions.Wish.OpenTab when text.Length > 1 && Allowed(text[1..]): NewTab(text[1..], activate: text[0] == '1', after: _cur is { Private: false } ? _cur : null); break; case Extensions.Wish.GoTo when t is not null && Allowed(text): home!.Load(t, text); break;
            case Extensions.Wish.CloseTab when t is not null: home!.CloseTab(t); break; case Extensions.Wish.ChooseTab when t is not null: home!.Activate(t); break; case Extensions.Wish.Reload: t?.Pane?.Reload(text == "1"); break; case Extensions.Wish.Back: t?.Pane?.Back(); break; case Extensions.Wish.Forward: t?.Pane?.Forward(); break;
            case Extensions.Wish.Mute when t is not null: t.Muted = text == "1"; Mute(t); home!.Refresh(t); break; case Extensions.Wish.Pin when t is not null: home!.SetPin(t, text == "1"); break; case Extensions.Wish.Zoom when t?.Pane is { } p && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var z): p.Zoom = SiteZoom.Clamp(z); break;
            case Extensions.Wish.AskPermission: _ = AskFor(i, text, answer!); break;
        }
    }
    async Task AskFor(ExtensionItem? i, string json, Action<bool> answer)
    {
        if (i is null || Sheets.IsOpen) { answer(false); return; } var l = new List<string>(); try { using var d = JsonDocument.Parse(json); if (d.RootElement.TryGetProperty("permissions", out var p)) l.AddRange(p.EnumerateArray().Select(x => Extensions.Words(x.GetString() ?? ""))); if (d.RootElement.TryGetProperty("sites", out var s)) l.Add("Read and change " + SiteWords(s.EnumerateArray().Select(x => x.GetString() ?? "").ToArray())); } catch (JsonException) { } answer(await Sheets.Confirm($"“{i.Name}” wants more", string.Join("\n", l.Select(x => "•  " + x)), "Allow", cancel: "Don't allow"));
    }
    static string SiteWords(string[] sites) => sites.Any(s => s is "<all_urls>" or "*://*/*" or "http://*/*" or "https://*/*") ? "every website, also where you're signed in" : string.Join(", ", sites.Select(s => Names.Clean(s.Replace("*://", "").Replace("https://", "").Replace("http://", "").Replace("*.", "").TrimEnd('*').TrimEnd('/'), 50)).Distinct().Take(6)) + (sites.Length > 6 ? $" and {sites.Length - 6} more" : "");

    /// <summary>On a page of the Chrome Web Store: fetch it from there, then the same questions as for a file.</summary>
    async Task AddFromStore(string id)
    {
        Toast("Fetching it from the Chrome Web Store…"); var dir = Path.Combine(Path.GetTempPath(), "arctolite-ext-" + Guid.NewGuid().ToString("N")); try { await AddExtension(await WebStore.Fetch(id, dir), id); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast(e.Message); } finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } } FillSaveBar();
    }
    static readonly HashSet<string> NoStore = new(); (string Id, string Name)? StoreOffer(Tab t) => Extensions.Available && !t.Private && !t.Loading && WebStore.Page(t.Committed) is { } p && !NoStore.Contains(p.Id) && Extensions.Items.All(i => i.Record.Store != p.Id) ? p : null;
    async Task AddExtension(bool folder)
    {
        var path = folder ? await Pick.Folder(this, "Choose the extension's folder (with manifest.json)") : (await Pick.Files(this, "Choose an extension", "Extensions", false, "zip", "crx")).FirstOrDefault(); if (path is not null) await AddExtension(path);
    }
    async Task AddExtension(string path, string store = "")
    {
        if (!Extensions.Available) { Toast("Extensions need macOS 15.4 or later."); return; } Toast("Reading it…"); var i = await Extensions.Prepare(path); if (i.Trouble.Length > 0) { Toast("It can't be added: " + Names.Clean(i.Trouble, 200)); return; }
        var can = i.Permissions.Select(Extensions.Words).Distinct().ToList(); if (i.Sites.Length > 0) can.Insert(0, "Read and change " + SiteWords(i.Sites)); var text = (i.About.Length > 0 ? i.About + "\n\n" : "") + (can.Count == 0 ? "It asks for nothing special." : "It can:\n" + string.Join("\n", can.Select(x => "•  " + x))) + "\n\nOnly add extensions you trust. Made for Chrome, some may not work fully with WebKit."; if (!await Sheets.Confirm($"Add “{i.Name}”?", text, "Add extension")) { Extensions.Discard(i); return; }
        i.Record.Store = store; await Extensions.Keep(i); Toast(i.Loaded ? $"“{i.Name}” added. It works in pages opened from now on." : "It doesn't start: " + Names.Clean(i.Trouble, 200));
    }

    Action? _extensionList;
    async Task ExtensionsSheet()
    {
        if (Sheets.IsOpen) return; var next = await Sheets.Show<Func<Task>?>(done =>
        {
            var root = new DockPanel(); var h = SheetHost.Header("Extensions and scripts", "They can change pages. Private tabs stay without them."); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); var bs = SheetHost.Buttons(ok); DockPanel.SetDock(bs, Dock.Bottom); root.Children.Add(bs); var l = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; root.Children.Add(new ScrollViewer { Content = l, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            void Note(string x) { var t = Ui.Text(x, 13, Skin.SubText, wrap: true); t.Margin = new Thickness(0, 2, 0, 6); l.Children.Add(t); } void Buttons(params (string Icon, string Text, Func<Task> Act)[] b) { var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; foreach (var (i, t, a) in b) { var g = new GlassButton(i, t, glyphSize: 13) { MinHeight = 38, Margin = new Thickness(0, 0, 8, 8) }; g.Click += () => done(async () => { await a(); if (t != "Chrome Web Store") await ExtensionsSheet(); }); w.Children.Add(g); } l.Children.Add(w); }
            Control Item(Control icon, string name, string sub, bool on, Action<bool> set, params Control[] more) { var r = new DockPanel { MinHeight = 50 }; icon.Margin = new Thickness(2, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left); r.Children.Add(icon); var s = new ToggleSwitch(on) { Margin = new Thickness(10, 0, 0, 0) }; AutomationProperties.SetName(s, name); s.Toggled += set; DockPanel.SetDock(s, Dock.Right); r.Children.Add(s); foreach (var m in more) { DockPanel.SetDock(m, Dock.Right); r.Children.Add(m); } var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text(name, 14.5)); var t = Ui.Text(sub, 12, Skin.SubText); ToolTip.SetTip(t, sub); x.Children.Add(t); r.Children.Add(x); return r; }
            void Fill()
            {
                l.Children.Clear(); l.Children.Add(SettingsCaption("Extensions")); if (!Extensions.Available) Note("Extensions need macOS 15.4 or later."); else
                {
                    foreach (var i in Extensions.Items.ToList()) { var open = Small("sf:arrow.up.forward.app", "Open " + i.Name, () => done(() => { UseExtension(i, _pill); return Task.CompletedTask; })); open.IsVisible = i.Loaded && i.Button is not null && _cur?.Private == false; var set = Small(Glyph.Settings, "Settings of " + i.Name, () => done(() => { Extensions.Options(i, View); return Task.CompletedTask; })); set.IsVisible = i.Loaded && i.HasOptions; var rm = Small(Glyph.Delete, "Remove " + i.Name, () => done(async () => { await RemoveExtension(i); await ExtensionsSheet(); })); l.Children.Add(Item(i.Icon is { } p ? Picture(p, 22) : Ui.Icon("sf:puzzlepiece.extension", 18), i.Name, i.Trouble.Length > 0 ? "Doesn't start: " + Names.Clean(i.Trouble, 200) : $"{i.Version}{(i.Errors.Length > 0 ? $"  ·  {i.Errors.Length} part{(i.Errors.Length == 1 ? "" : "s")} WebKit doesn't know" : "")}{(i.About.Length > 0 ? "  ·  " + i.About : "")}", i.Record.On, on => _ = Extensions.Switch(i, on), rm, set, open)); }
                    if (Extensions.Items.Count == 0) Note("None yet. Choose an extension's folder, or its .zip or .crx file. You can also open its page in the Chrome Web Store (chromewebstore.google.com) here and click Add. Many made for Chrome work; those that need Chrome itself or another app don't."); Buttons(("sf:folder.badge.plus", "Add a folder…", () => AddExtension(true)), ("sf:doc.zipper", "Add a .zip or .crx…", () => AddExtension(false)), ("sf:bag", "Chrome Web Store", () => { NewTab("https://chromewebstore.google.com/"); return Task.CompletedTask; }));
                }
                l.Children.Add(SettingsCaption("User scripts")); l.Children.Add(SwitchRow("Run user scripts", "Small programs (.user.js) that change websites, as in Tampermonkey.", S.UserScripts, on => { S.UserScripts = on; BrowserEngine.Save(); Renew(); })); foreach (var s in UserScripts.All()) { var rm = Small(Glyph.Delete, "Remove " + s.Name, () => done(async () => { if (await Sheets.Confirm($"Remove “{Names.Clean(s.Name, 60)}”?", "What it stored goes too.", "Remove", danger: true)) { UserScripts.Remove(s.File); Renew(); } await ExtensionsSheet(); })); l.Children.Add(Item(Ui.Icon("sf:scroll", 17), Names.Clean(s.Name, 80), Names.Clean($"{s.Version}  ·  {s.Description}", 200).Trim(' ', '·'), s.Enabled, on => { UserScripts.SetEnabled(s.File, on); Renew(); }, s.Notify == PermissionState.Ask ? [rm] : [rm, Small(s.Notify == PermissionState.Allow ? "sf:bell" : "sf:bell.slash", $"Notifications of {s.Name}: {(s.Notify == PermissionState.Allow ? "on" : "off")}", () => { bool on = s.Notify != PermissionState.Allow; UserScripts.LetNotify(s.File, on ? PermissionState.Allow : PermissionState.Block); if (on) AskMac(); else foreach (var n in Notes.Values.Where(n => n.From == "script:" + s.File).ToList()) NoteGone(n); Fill(); })])); }
                Buttons(("sf:link", "Add from a link…", async () => { var u = await Sheets.Prompt("User script", "Address of a .user.js file", "https://", "Load"); if (u is { Length: > 8 } && Omnibox.ToUrl(u) is { } url && Allowed(url)) await InstallScript(url); }), ("sf:doc", "Add from a file…", async () => { if ((await Pick.Files(this, "Choose a user script", "Scripts", false, "js")).FirstOrDefault() is { } f && new FileInfo(f).Length < 30_000_000) await AskScript(await File.ReadAllTextAsync(f), null); }), ("sf:doc.on.clipboard", "Add what I copied…", async () => await AskScript(await Pasteboard(), null)));
            }
            _extensionList = Fill; Fill(); return root;
        }, 620); _extensionList = null; if (next is not null) await next();
    }
}
