using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Tints;
using Arctolite.Services;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// One message: who it's from, its files, and its text as a page that can't run or load anything. Pictures from the
/// internet come only when asked for, links only open after the user has seen where they go.
/// </summary>
sealed partial class MessageView : DockPanel
{
    readonly MailBase _w; readonly StackPanel _head = new() { Margin = new Thickness(18, 4, 18, 10) }; readonly Border _rule = new() { Height = 1 }, _pageHost = new(); readonly Grid _state = new(); WebPane? _page; string _rules = "";
    MimeMessage? _m; MailParts? _parts; MailPage? _made; string _key = "", _from = ""; bool _pictures; double _zoom = 1; int _turn; static readonly HashSet<string> Flipped = new();
    /// <summary>"reply", "all" or "forward": what the window does with the message.</summary>
    public Action<string>? Act { get; set; }
    /// <summary>The conversation above the message.</summary>
    public Control? Above { get; set; }
    /// <summary>Its line in the list, when it came from there.</summary>
    public MailHeader? Header { get; set; }
    bool _headers; public bool ShowsHeaders => _headers; public void FlipHeaders() { if (_m is null) return; _headers = !_headers; Head(); } internal void Again() { if (_m is not null && _made is not null) Head(); }
    public MimeMessage? Message => _m; internal WebPane? Page => _page; internal MailParts? Parts => _parts; internal string Document { get; private set; } = ""; internal bool Pictures => _pictures; internal bool Ready { get; private set; } internal string Address => _from;

    public MessageView(MailBase w) { _w = w; SetDock(_head, Dock.Top); SetDock(_rule, Dock.Top); Children.Add(_head); Children.Add(_rule); var g = new Grid(); g.Children.Add(_pageHost); g.Children.Add(_state); Children.Add(g); w.LookChanged += () => { if (_m is not null) _w.Go(Paint()); else if (_say is { } s) Say(s.Glyph, s.Title, s.Detail); }; }
    (string Glyph, string Title, string Detail)? _say;

    /// <summary>Nothing to show: says why.</summary>
    public void Say(string glyph, string title, string detail = "")
    {
        _turn++; _m = null; _parts = null; _made = null; Ready = false; _say = (glyph, title, detail); _head.IsVisible = _rule.IsVisible = false; _pageHost.IsVisible = false; _state.Children.Clear(); _state.IsVisible = true; var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 8, MaxWidth = 380, Margin = new Thickness(20) };
        var i = Ui.Icon(glyph, 40, _w.P.SubText); s.Children.Add(i); var t = _w.Text(title, 16, sub: true, weight: FontWeight.SemiBold, wrap: true); t.TextAlignment = TextAlignment.Center; s.Children.Add(t); if (detail.Length > 0) { var d = _w.Text(detail, 13, sub: true, wrap: true); d.TextAlignment = TextAlignment.Center; s.Children.Add(d); } _state.Children.Add(s);
    }

    public async Task Show(MimeMessage m, string key)
    {
        int turn = ++_turn; Ready = false; if (key != _key) { _zoom = 1; _headers = false; } _say = null; var parts = await Task.Run(() => MailBody.Take(m)); if (turn != _turn) return; _m = m; _parts = parts; _key = key; _from = parts.From?.Address ?? ""; _pictures = MailBase.Set.LoadRemoteImages || _from.Length > 0 && MailBase.Set.TrustedImageSenders.Contains(_from.ToLowerInvariant()); await Paint();
    }

    bool Dark => MailDarkMode.Applies(MailBase.Set.DarkBodies, _w.P.IsLight, Flipped.Contains(_key));
    async Task Paint()
    {
        int turn = ++_turn; var parts = _parts!; var p = _w.P; bool dark = Dark && parts.Html is not null; Rgb R(IBrush b) { var c = ((ISolidColorBrush)b).Color; return new(c.R, c.G, c.B); } var mode = dark ? new MailDarkMode(new(R(p.Background), R(p.Card), R(p.Text), new Rgb(0x7C, 0xC4, 0xFF))) : null;
        var made = await Task.Run(() => MailBody.Make(parts, mode)); if (turn != _turn) return; _made = made; bool html = parts.Html is not null, paper = html && !made.Recolored, pictures = _pictures && html;
        Head(); _state.IsVisible = false; _head.IsVisible = _rule.IsVisible = true; _pageHost.IsVisible = true;
        Document = MailBody.Document(made, html, p, paper, pictures, made.Recolored ? mode!.BaseCss(new Rgb(0x7C, 0xC4, 0xFF)) : null);
        if (!WebPane.Available) { Plainly("Messages need the full app to show their layout."); return; }
        if (_page is null || _page.Closed) { _pageHost.Child = _page = Make(); _rules = ""; }
        // The wall first, then the page; without the wall only the plain text is shown.
        var want = pictures ? MailBody.PicturesName : MailBody.ClosedName; if (_rules != want) { var page = _page; page.ClearRules(); _rules = ""; if (!await page.Rules(want, pictures ? MailBody.PicturesRules : MailBody.ClosedRules)) { if (turn == _turn) Plainly("This message is shown as plain text: its pictures and links couldn't be made safe."); return; } if (turn != _turn) return; _rules = want; }
        _pageHost.Child = _page; _pageHost.Background = paper ? Brushes.White : p.Background; _page.Dark = !paper && !p.IsLight; _page.Zoom = _zoom; _page.Html(Document); Ready = true;
    }
    void Plainly(string why) { var s = new StackPanel { Margin = new Thickness(20) }; s.Children.Add(_w.Text(why, 12, sub: true, wrap: true)); var t = new SelectableTextBlock { Text = _parts!.Html is { } h && _parts.Text.Length == 0 ? RichText.FromHtml(h).Text : _parts.Text, FontFamily = Skin.UiFont, FontSize = 15, Foreground = _w.P.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) }; s.Children.Add(t); _pageHost.Background = _w.P.Background; _pageHost.Child = new ScrollViewer { Content = s }; Ready = true; }

    WebPane Make()
    {
        var page = new WebPane(WebPane.Kind.NoScripts | WebPane.Kind.Private);
        // Only the page made here is ever shown: whatever else wants to load is refused, a click is looked at first.
        page.Going += g => { if (g.Main && !g.Clicked && !g.NewWindow && g.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return; g.Cancel = true; if (g.Clicked) _w.Go(Follow(g.Url)); }; page.NewWindow = (url, clicked) => { if (clicked) _w.Go(Follow(url)); return false; };
        page.Download += d => d.Cancel(); page.Permission += a => a.No(); page.Login += a => a.No(); page.Dialog += a => a.No(); page.Gone += () => { _page = null; page.Close(); if (_m is not null) _w.Go(Paint()); }; return page;
    }

    /// <summary>A link was clicked: says where it goes before the browser gets it.</summary>
    internal async Task Follow(string url)
    {
        if (_w.Sheet.IsOpen || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return; if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) { MailApp.OpenLink(url); return; }
        if (MailSafe.Link(url, _made?.Links.GetValueOrDefault(url)) is not { } l) { _w.Toast("That link doesn't go to a web page, so it wasn't opened."); return; }
        if (MailBase.Store.Extra.AskLinks || l.Warning is not null)
        {
            int a = await _w.Sheet.Show<int>(done =>
            {
                var s = new StackPanel(); s.Children.Add(SheetHost.Header("Open this link?", "It opens in your browser. Senders can see that you followed it.")); s.Children.Add(Ui.Text(l.Host, 17, Skin.Text, FontWeight.SemiBold, wrap: true)); var full = new SelectableTextBlock { Text = l.Address, FontFamily = Skin.MonoFont, FontSize = 12, Foreground = Skin.SubText, TextWrapping = TextWrapping.Wrap }; s.Children.Add(new ScrollViewer { Content = full, MaxHeight = 160, Margin = new Thickness(0, 6, 0, 0) });
                if (l.Warning is { } w) { var b = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) }; b.Children.Add(Ui.Icon("sf:exclamationmark.triangle.fill", 16, Skin.Danger)); var t = Ui.Text(w, 13, Skin.Text, FontWeight.SemiBold, wrap: true); t.MaxWidth = 440; b.Children.Add(t); s.Children.Add(b); }
                var copy = new GlassButton(null, "Copy address"); copy.Click += () => done(2); var no = new GlassButton(null, "Cancel"); no.Click += () => done(0); var go = new GlassButton(null, "Open in browser", accent: l.Warning is null, danger: l.Warning is not null); go.Click += () => done(1); s.Children.Add(SheetHost.Buttons(copy, no, go)); return s;
            }, 540);
            if (a == 2 && TopLevel.GetTopLevel(_w)?.Clipboard is { } c) { await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, l.Address); _w.Toast("Address copied"); } if (a != 1) return;
        }
        MailApp.Browse(l.Address);
    }

    // ───────── the top ─────────

    void Head()
    {
        var p = _w.P; var m = _parts!; _rule.Background = p.Line; _head.Children.Clear(); if (Above is not null) { (Above.Parent as Panel)?.Children.Remove(Above); _head.Children.Add(Above); }
        var sub = new SelectableTextBlock { Text = m.Subject.Length > 0 ? m.Subject : "(no subject)", FontFamily = Skin.UiFont, FontSize = Skin.Fs(21), FontWeight = FontWeight.Bold, Foreground = p.Text, TextWrapping = TextWrapping.Wrap, MaxLines = 4, Margin = new Thickness(0, 4, 0, 10) }; _head.Children.Add(sub);
        var who = MailSafe.Sender(m.From?.Name, m.From?.Address); var row = new DockPanel(); var av = MailUi.Avatar(who.Length > 0 ? who : "?"); SetDock(av, Dock.Left); row.Children.Add(av);
        if (m.Html is not null && !p.IsLight) { var b = _w.IconButton(Dark ? "sf:sun.max" : "sf:moon", Dark ? "Show original colours" : "Show dark colours", Flip); b.VerticalAlignment = VerticalAlignment.Top; SetDock(b, Dock.Right); row.Children.Add(b); }
        var x = new StackPanel { Margin = new Thickness(12, 0, 8, 0), Spacing = 1 }; var name = _w.Text(who.Length > 0 ? who : "Unknown sender", 15, weight: FontWeight.SemiBold); x.Children.Add(name); SelectableTextBlock Small(string t, int lines = 1) => new() { Text = t, FontFamily = Skin.UiFont, FontSize = Skin.Fs(12.5), Foreground = p.SubText, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = TextTrimming.CharacterEllipsis };
        if (m.From is { } f && who != f.Address) x.Children.Add(Small(MailSafe.Line(f.Address, 200))); if (m.To.Length > 0) x.Children.Add(Small("To " + m.To, 2)); if (m.Cc.Length > 0) x.Children.Add(Small("Cc " + m.Cc, 2)); if (_m!.Date.Year > 1971) x.Children.Add(Small(_m.Date.LocalDateTime.ToString("dddd d MMMM yyyy, ") + Calendar.TimeKit.Time(_m.Date.LocalDateTime))); row.Children.Add(x); _head.Children.Add(row);
        if (m.Odd is { } odd) _head.Children.Add(Strip("sf:exclamationmark.triangle.fill", odd, Skin.Danger));
        if (m.Invite is { } inv) _head.Children.Add(InviteCard(inv));
        if (m.Files.Count > 0)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) }; foreach (var e in m.Files.Take(60)) { var n = MailSafe.FileName(e); long size = e is MimePart { Content.Stream: { CanSeek: true } s } mp ? (long)(s.Length * (mp.ContentTransferEncoding == ContentEncoding.Base64 ? 0.73 : 1)) : 0; var b = new GlassButton(e is MessagePart ? "sf:envelope" : MailSafe.Risky(n) ? "sf:exclamationmark.triangle" : "sf:paperclip", Short(n) + (size > 0 ? " · " + MailSafe.Size(size) : "")) { Margin = new Thickness(0, 0, 8, 6), ToolTip = n + " (drag it into a folder, or click)" }; Draggable(b, e, n, () => FileMenu(e, n, b)); w.Children.Add(b); }
            if (m.Files.Count > 1) { var all = new GlassButton("sf:square.and.arrow.down", "Save all") { Margin = new Thickness(0, 0, 8, 6) }; all.Click += () => _w.Go(SaveAll()); w.Children.Add(all); } _head.Children.Add(new ScrollViewer { Content = w, MaxHeight = 134, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        }
        if (_made!.WantsInternet && !_pictures) { var load = new GlassButton(null, "Load images"); load.Click += LoadImages; var always = new GlassButton(null, "Always from this sender"); always.Click += () => { if (_from.Length > 0) { MailBase.Set.TrustedImageSenders.Add(_from.ToLowerInvariant()); MailBase.Store.SaveSettings(); } LoadImages(); }; _head.Children.Add(Strip("sf:photo", "Pictures from the internet are blocked to protect your privacy (they can tell the sender you opened this).", p.SubText, _from.Length > 0 && m.Odd is null ? [load, always] : [load])); }
        if (m.List is { } list && m.Odd is null) { var off = new GlassButton(null, "Unsubscribe…"); off.Click += () => { if (MailApp.Main is { } main) _w.Go(main.Unsubscribe(list, who, _w)); }; _head.Children.Add(Strip("sf:newspaper", "This came from a mailing list.", p.SubText, off)); }
        if (_headers) { var t = new SelectableTextBlock { Text = m.Headers, FontFamily = Skin.MonoFont, FontSize = 11.5, Foreground = p.SubText, TextWrapping = TextWrapping.Wrap }; AutomationProperties.SetName(t, "Technical details"); _head.Children.Add(new Border { Background = p.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Margin = new Thickness(0, 10, 0, 0), Child = new ScrollViewer { Content = t, MaxHeight = 200 } }); }
    }
    /// <summary>What, when, where, and the answer. Only words from the message: a stranger may have written them.</summary>
    Control InviteCard(MailInvite i)
    {
        var p = _w.P; var e = i.Event; bool asks = i.Method == "REQUEST", gone = i.Method == "CANCEL", reply = i.Method == "REPLY"; var s = new StackPanel { Spacing = 3 }; void L(string t, double size = 13, bool sub = false, FontWeight? w = null) => s.Children.Add(_w.Text(t, size, sub: sub, weight: w, wrap: true));
        var by = MailSafe.Sender(e.Organizer, e.OrganizerEmail); L(gone ? "Cancelled" : reply ? "Answer to an invitation" : asks ? "Invitation" : "Event", 12, true, FontWeight.SemiBold); L(MailSafe.Line(e.Title, 300) is { Length: > 0 } t ? t : "(no title)", 16, w: FontWeight.SemiBold); L(Invites.When(e) + (e.Repeats ? ", repeats" : "")); if (MailSafe.Line(e.Location, 300) is { Length: > 0 } at) L(at, sub: true);
        if (reply) { foreach (var x in (e.Invitees ?? []).Take(5)) L(MailSafe.Sender(x.Name, x.Email) + (x.Status?.ToLowerInvariant() switch { "accepted" => " will come", "declined" => " can't come", "tentative" => " may come", _ => " hasn't decided" }), w: FontWeight.SemiBold); } else { if (by.Length > 0) L("From " + by, sub: true); if (e.Invitees is { Count: > 1 } l) L($"{l.Count} people are invited", sub: true); }
        var row = new WrapPanel(); void B(string text, Action act, bool on = false) { var b = new GlassButton(null, text, accent: on) { Margin = new Thickness(0, 8, 8, 0) }; b.Click += act; row.Children.Add(b); }
        if (asks && !gone && MailApp.Main is { } main) { var had = MailBase.Store.Extra.Answers.GetValueOrDefault(MailWindow.AnswerKey(i)); void A(string text, string status) => B((had == status ? "✓ " : "") + text, () => main.Go(main.AnswerInvite(i, status)), had == status); A("Yes", "accepted"); A("Maybe", "tentative"); A("No", "declined"); } if (!gone && !reply) B("Add to Calendar", () => { try { Invites.Add(i); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { _w.Toast("Couldn't hand it over: " + x.Message); } }); if (gone) L("It isn't taking place any more. If it's in your calendar, delete it there.", sub: true); if (row.Children.Count > 0) s.Children.Add(row);
        var g = new DockPanel(); var icon = Ui.Icon(gone ? "sf:calendar.badge.minus" : "sf:calendar", 22, gone ? Skin.Danger : p.AccentInk); icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new Thickness(0, 2, 12, 0); SetDock(icon, Dock.Left); g.Children.Add(icon); g.Children.Add(s); var card = new Border { Background = p.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 10, 0, 0), Child = g }; AutomationProperties.SetName(card, "Invitation"); return card;
    }
    static string Short(string n) => n.Length <= 42 ? n : n[..26] + "…" + n[^14..]; // the real ending always shows
    Control Strip(string glyph, string text, IBrush ink, params GlassButton[] buttons)
    {
        var w = new WrapPanel(); foreach (var b in buttons) { b.Margin = new Thickness(0, 8, 8, 0); w.Children.Add(b); } var g = new DockPanel(); var i = Ui.Icon(glyph, 16, ink); i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 1, 10, 0); SetDock(i, Dock.Left); g.Children.Add(i); var s = new StackPanel(); s.Children.Add(_w.Text(text, 13, wrap: true)); s.Children.Add(w); g.Children.Add(s); return new Border { Background = _w.P.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Margin = new Thickness(0, 10, 0, 0), Child = g };
    }
    public bool CanLoadImages => _made is { WantsInternet: true } && !_pictures; public bool CanFlip => _parts?.Html is not null && !_w.P.IsLight; public bool IsDark => Dark;
    public void LoadImages() { if (_m is null) return; _pictures = true; _w.Go(Paint()); }
    public void Flip() { if (_m is null || !CanFlip) return; if (!Flipped.Remove(_key)) Flipped.Add(_key); _w.Go(Paint()); }
    public void Bigger(double by) { _zoom = by == 0 ? 1 : Math.Clamp(_zoom * by, 0.5, 3); if (_page is not null) _page.Zoom = _zoom; }
    public void Print() { if (_m is not null) _page?.Print(); }
    public void Do(string what) { if (_m is not null) Act?.Invoke(what); }

    // ───────── files ─────────

    void FileMenu(MimeEntity e, string name, Control at)
    {
        var m = new List<MenuItemSpec> { new("sf:square.and.arrow.down", "Save to Downloads", () => _w.Go(Save(e, name, Storage.UserFolder("Downloads"), 0))), new("sf:folder", "Save as…", () => _w.Go(SaveAs(e, name))) };
        m.Insert(0, new("sf:eye", "Quick Look", () => Dispatcher.UIThread.Post(() => _w.Go(LookAt(e))))); if (e is MessagePart { Message: { } inner }) m.Insert(0, new("sf:envelope.open", "Read it", () => EmlWindow.Show(inner))); else if (!MailSafe.Risky(name)) m.Add(new("sf:arrow.up.forward.app", "Save to Downloads and open", () => _w.Go(Save(e, name, Storage.UserFolder("Downloads"), 1)))); _w.ShowMenu(m, at, name);
    }
    async Task<bool> Sure(string name) => !MailSafe.Risky(name) || await _w.Sheet.Confirm("Save this file?", $"“{name}” can run something or change settings when it's opened. Only keep it if you trust the sender and expected this file.", "Save anyway", danger: true);
    internal async Task Save(MimeEntity e, string name, string folder, int open) { if (!await Sure(name)) return; Directory.CreateDirectory(folder); var p = MailSafe.Free(folder, name); await MailSafe.Write(p, e); if (open == 1) Mac.OpenFile(p); else _w.Toast("Saved " + Path.GetFileName(p), "Show in Finder", () => Mac.Reveal(p)); }
    async Task SaveAs(MimeEntity e, string name) { if (!await Sure(name)) return; if (await Pick.Save(_w, "Save attachment", name) is not { } p) return; await MailSafe.Write(p, e); _w.Toast("Saved " + Path.GetFileName(p), "Show in Finder", () => Mac.Reveal(p)); }
    public bool HasFiles => _parts?.Files.Count > 0;
    public async Task SaveAll()
    {
        if (_parts is not { Files.Count: > 0 } m) return; var risky = m.Files.Select(MailSafe.FileName).Where(MailSafe.Risky).ToList(); if (risky.Count > 0 && !await _w.Sheet.Confirm("Save all of them?", $"{(risky.Count == 1 ? $"“{risky[0]}” can" : $"{risky.Count} of these files can")} run something or change settings when opened. Only keep them if you trust the sender.", "Save anyway", danger: true)) return;
        if (await Pick.Folder(_w, "Save attachments to") is not { } folder) return; int n = 0; string? bad = null; foreach (var e in m.Files) { var p = MailSafe.Free(folder, MailSafe.FileName(e)); try { await MailSafe.Write(p, e); n++; } catch (Exception x) when (x is IOException or UnauthorizedAccessException or FormatException) { bad = x.Message; } } _w.Toast(bad is null ? $"Saved {n} attachment{(n == 1 ? "" : "s")}" : $"Saved {n} of {m.Files.Count}: {bad}", "Show in Finder", () => Mac.Reveal(folder));
    }
    public async Task SaveMessage() { if (_m is not { } m) return; if (await Pick.Save(_w, "Save message", MailSafe.FileName((_parts!.Subject.Length > 0 ? _parts.Subject.Replace('/', '-') : "message") + ".eml")) is not { } p) return; await MailSafe.Write(p, f => m.WriteToAsync(f)); _w.Toast("Saved " + Path.GetFileName(p), "Show in Finder", () => Mac.Reveal(p)); }
    public void Close() { _turn++; _page?.Close(); _page = null; }
}

/// <summary>A message from a file (.eml), or one attached to another, in a window of its own.</summary>
sealed class EmlWindow : MailBase
{
    public MessageView View { get; }
    EmlWindow() : base(900, 800, "mail-message")
    {
        View = new(this) { Act = what => (MailApp.Main ?? Make()).Answer(what, View!.Message!, View.Header) }; Body.Children.Add(View); AddAction("sf:arrowshape.turn.up.left", "Reply", () => View.Do("reply")); AddAction("sf:arrowshape.turn.up.right", "Forward", () => View.Do("forward")); AddAction("sf:printer", "Print", View.Print); MailApp.Reading.Add(this); Closed += (_, _) => { MailApp.Reading.Remove(this); View.Close(); };
        static MailWindow Make() { var w = new MailWindow(); MacApp.Beside(w); return w; }
    }
    public static async Task Open(string path)
    {
        try { var m = await Task.Run(() => { using var f = File.OpenRead(path); return MimeMessage.Load(f); }); Show(m); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { MailApp.Main?.Toast("Couldn't open the message: " + e.Message); }
    }
    public static EmlWindow Show(MimeMessage m, string title = "Message", MailHeader? h = null) { var w = new EmlWindow(); w.TitleText.Text = title; w.View.Header = h; MacApp.Beside(w); w.Go(w.View.Show(m, "file:" + Guid.NewGuid())); return w; }
}
