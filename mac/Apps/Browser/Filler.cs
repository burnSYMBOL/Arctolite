using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>
/// The list under a field: saved sign-ins, a strong new password, addresses. It's the browser's own (the page can't see it or press
/// it), and the page gets something only when a person picks it. The answer goes to the very frame that was clicked in and to
/// nobody else; whether that frame may ask at all is decided here by what WebKit says about it, not by what the script says.
/// </summary>
sealed class Filler
{
    readonly AppWindow _w; readonly Grid _root; readonly Border _pop = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(5) };
    WebInside? _ask; int _at = -1, _turn; long _since; readonly List<(Border Row, Action Do)> _rows = new(); public bool IsOpen => _pop.IsVisible; public Func<Task>? OnManage { get; init; } public Action<string>? Say { get; init; }
    public Filler(AppWindow w, Grid root, int below) { _w = w; _root = root; Grid.SetRowSpan(_pop, 2); root.Children.Insert(below, _pop); AutomationProperties.SetName(_pop, "Saved passwords and addresses"); }
    /// <summary>A double click meant for the page mustn't pick something in a list that has just come up.</summary>
    internal static int Careful { get; set; } = 350;

    public void Close(string? answer = null) { _turn++; _pop.IsVisible = false; _pop.Child = null; _rows.Clear(); _at = -1; if (_ask is { } a) { _ask = null; a.Reply(answer); } }
    public static string Origin(string site) => SitePermissions.Origin(site);

    /// <summary>A person clicked a field for a name, a password or an address.</summary>
    public async Task Ask(Tab t, WebPane p, WebInside m, JsonElement r)
    {
        Close(); string S(string n) => r.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString()! : ""; var kind = S("kind"); if (kind == "none") { m.Reply(); return; } _ask = m; int turn = ++_turn; bool Still() => turn == _turn && !p.Closed && p.IsEffectivelyVisible;
        var site = Origin(m.Site); bool forced = r.TryGetProperty("forced", out var f) && f.ValueKind == JsonValueKind.True, plainForm = r.TryGetProperty("plain", out var pf) && pf.ValueKind == JsonValueKind.True;
        if (site.Length == 0 || !m.Main && site != Origin(p.Url) || Origin(p.Url).Length == 0 || t.Private && !forced || m.FromUserScript) { Close(); return; } if (!r.TryGetProperty("box", out var b) || b.ValueKind != JsonValueKind.Object) { Close(); return; } double N(string n) => b.TryGetProperty(n, out var x) && x.TryGetDouble(out var v) && double.IsFinite(v) ? v : 0; var box = new Rect(N("x"), N("y"), Math.Max(0, N("w")), Math.Max(0, N("h"))); var prefs = BrowserEngine.Prefs; var top = Origin(p.Url);
        var l = new List<(string Icon, string Title, string Sub, Action Do)>(); string? warn = null;
        if (kind == "address")
        {
            var names = r.TryGetProperty("parts", out var ps) && ps.ValueKind == JsonValueKind.Array ? ps.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : []; if (!prefs.FillAddresses && !forced) { Close(); return; }
            foreach (var a in AddressBook.Now.Addresses.Take(8)) { var all = a.Parts(); var has = names.Where(n => all.GetValueOrDefault(n, "").Length > 0).ToList(); if (has.Count == 0) continue; var give = has.ToDictionary(n => n, n => all[n]); l.Add(("sf:person.crop.circle", a.Title, "Fills in: " + string.Join(", ", has.Select(Part).Distinct()), () => Close(JsonSerializer.Serialize(new Dictionary<string, object> { ["a"] = give })))); }
            if (l.Count == 0) { Close(); return; } if (site.StartsWith("http://", StringComparison.Ordinal)) warn = "Not encrypted: others on the way can read what you send here.";
        }
        else if (kind is "user" or "pass" or "new")
        {
            if (!prefs.OfferPasswords && !forced) { Close(); return; } if (plainForm) { Close(); if (forced) Say?.Invoke("This form would send the password without encryption: nothing is filled in here."); return; }
            if (kind != "new" && !prefs.PasswordsUsed) { Close(); if (forced) Say?.Invoke("No password is saved for this site."); return; }
            if (prefs.PasswordsUsed && !await Vault.Open(again: forced)) { if (turn == _turn) Close(); if (forced) Say?.Invoke(Trouble); return; } if (!Still()) { if (turn == _turn) Close(); return; }
            if (kind == "new" && prefs.SavePasswords && !t.Private) { var strong = Vault.Strong(); l.Add(("sf:key", "Use a strong password", strong, () => { Close(JsonSerializer.Serialize(new Dictionary<string, string> { ["n"] = strong })); })); }
            foreach (var x in Vault.For(site)) l.Add(("sf:person.badge.key", x.User.Length > 0 ? x.User : "Password without a name", Names.Site(x.Site), () => _ = Give(x))); if (l.Count == 0) { Close(); if (forced) Say?.Invoke("No password is saved for " + Names.Site(site) + "."); return; }
            if (site.StartsWith("http://", StringComparison.Ordinal)) warn = "Not encrypted: others on the way can read a password you send here."; else if (p.Certificate is { Accepted: true }) warn = "This site's certificate isn't trusted. Someone may be pretending to be it.";
        }
        else { Close(); return; }
        Show(p, box, warn, l, kind == "address" ? "Addresses…" : "Passwords…");
        async Task Give(SavedLogin x)
        {
            if (prefs.TouchBeforeFilling && !await Unlock.Owner("fill in the password for " + Names.Site(x.Site))) { if (turn == _turn) Close(); return; } if (!Still() || Origin(p.Url) != top) { if (turn == _turn) Close(); return; }
            Close(JsonSerializer.Serialize(new Dictionary<string, string> { ["u"] = x.User, ["p"] = x.Word })); bool old = DateTime.Now - x.Used > TimeSpan.FromHours(12); x.Used = DateTime.Now; if (old) _ = Vault.Save();
        }
    }
    static string Part(string n) => n switch { "given" or "family" or "name" => "name", "street" or "street1" or "street2" => "street", "zip" => "postcode", _ => n };
    internal static string Trouble => Vault.Now == Vault.State.Broken ? "The saved passwords in the Keychain can't be read." : "macOS didn't open the saved passwords. Try again and click “Always Allow”.";

    public void Key(string k) { if (!IsOpen) return; if (k == "Escape") { Close(); return; } if (k == "Enter") { if (_at >= 0 && _at < _rows.Count) _rows[_at].Do(); return; } _at = k == "ArrowDown" ? (_at + 1) % _rows.Count : (_at + _rows.Count) % (_rows.Count + (_at < 0 ? 1 : 0)) - (_at < 0 ? 0 : 1); if (_at < 0) _at = _rows.Count - 1; Paint(); }
    void Paint() { for (int i = 0; i < _rows.Count; i++) _rows[i].Row.Background = i == _at ? Skin.Hover : Brushes.Transparent; }

    void Show(WebPane p, Rect box, string? warn, List<(string Icon, string Title, string Sub, Action Do)> l, string manage)
    {
        _rows.Clear(); _at = -1; var s = new StackPanel(); if (warn is not null) { var x = Ui.Text(warn, 12.5, Skin.Danger, wrap: true); x.Margin = new Thickness(9, 6, 9, 6); s.Children.Add(x); } _since = Environment.TickCount64;
        void Row(string icon, string title, string sub, Action act) { var r = new DockPanel(); var i = Ui.Icon(icon, 17, Skin.AccentInk); i.Width = 26; i.Margin = new Thickness(4, 0, 8, 0); DockPanel.SetDock(i, Dock.Left); r.Children.Add(i); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text(title, 14, Skin.Text)); if (sub.Length > 0) x.Children.Add(Ui.Text(sub, 12, Skin.SubText)); r.Children.Add(x); var b = new Border { Child = r, MinHeight = sub.Length > 0 ? 44 : 36, Padding = new Thickness(5, 3), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand }; AutomationProperties.SetName(b, title); void Do() { if (Environment.TickCount64 - _since >= Careful) act(); } int at = _rows.Count; b.PointerEntered += (_, _) => { _at = at; Paint(); }; b.PointerExited += (_, _) => { _at = -1; Paint(); }; b.PointerPressed += (_, e) => e.Handled = true; b.PointerReleased += (_, e) => { e.Handled = true; if (e.InitialPressMouseButton == MouseButton.Left) Do(); }; _rows.Add((b, act)); s.Children.Add(b); }
        foreach (var x in l.Take(30)) Row(x.Icon, Names.Clean(x.Title, 80), Names.Clean(x.Sub, 90), x.Do); s.Children.Add(new Border { Height = 1, Background = Skin.GlassStroke, Margin = new Thickness(8, 4) }); Row("sf:gearshape", manage, "", () => { Close(); _ = OnManage?.Invoke(); });
        _pop.Child = new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; _pop.Background = Skin.Surface; _pop.BorderBrush = Skin.GlassStroke; _pop.BoxShadow = Ui.Shadow(26, 9); var o = p.TranslatePoint(default, _root) ?? default; double W = _root.Bounds.Width, H = _root.Bounds.Height, w = Math.Clamp(box.Width * p.Zoom, 270, Math.Min(420, W - 20)); _pop.Width = w; _pop.MaxHeight = Math.Max(150, Math.Min(330, H - 40)); _pop.IsVisible = true; _pop.Measure(new Size(w, _pop.MaxHeight));
        double h = _pop.DesiredSize.Height, x0 = o.X + box.X * p.Zoom, y0 = o.Y + box.Bottom * p.Zoom + 5; if (y0 + h > H - 8) y0 = o.Y + box.Y * p.Zoom - h - 5; _pop.Margin = new Thickness(Math.Clamp(x0, 8, Math.Max(8, W - w - 8)), Math.Clamp(y0, 8, Math.Max(8, H - h - 8)), 0, 0);
    }
}

/// <summary>The owner showed who they are (Touch ID or the Mac's password): good for two minutes.</summary>
static class Unlock
{
    static DateTime _until; internal static void Forget() => _until = default;
    public static async Task<bool> Owner(string why, bool always = false) { if (!always && DateTime.UtcNow < _until) return true; if (!await Task.Run(OwnerCheck.Available)) return !Mac.Quiet; /* (a Mac without a password has no owner to ask for) */ if (!await OwnerCheck.Ask(why)) return false; _until = DateTime.UtcNow.AddMinutes(2); return true; }
}
