using System.Net;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using MailKit;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// The window a message is written in. What's written is kept on this Mac a moment after every change, and goes only when
/// it's sent, saved with the server, or thrown away by the user.
/// </summary>
sealed class ComposeWindow : MailBase
{
    const long MostFiles = 35L * 1024 * 1024;
    readonly Draft _d; readonly AddressField _to, _cc, _bcc; readonly GlassTextBox _subject; readonly WriteBox _box; readonly WrapPanel _files = new() { Margin = new Thickness(0, 6, 0, 0) }; readonly WrapPanel _format = new(); readonly GlassButton _send, _from, _how; readonly Border _quote = new() { IsVisible = false, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 6, 6, 6), Margin = new Thickness(18, 0, 18, 14) }; readonly Dictionary<string, IImage?> _pictures = new(); readonly Control _ccRow, _bccRow; readonly TextBlock _status;
    readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(700) }; bool _changed, _done, _filling = true, _busy, _asking, _warned; string _signature = ""; int _version;
    internal Draft Draft => _d; internal WriteBox Box => _box; internal AddressField To => _to; internal AddressField Cc => _cc; internal GlassTextBox Subject => _subject; internal bool Busy => _busy;

    public ComposeWindow(Draft d) : base(820, 760, "mail-write")
    {
        _d = d; MinWidth = 460; MinHeight = 420; var a = Account ?? Set.Accounts.FirstOrDefault(); if (a is not null) d.AccountId = a.Id; if (d.Text.Length == 0 && d.Runs.Count == 0 && d.Changed == default) d.Plain = Set.PlainTextCompose; TitleText.Text = "New message";
        _to = new(this, "To"); _cc = new(this, "Cc"); _bcc = new(this, "Bcc"); _subject = new GlassTextBox("Subject", d.Subject, 15) { Height = 38 }; _box = new(this, !d.Plain); _status = Text("", 12, sub: true);
        _to.Text = d.To; _cc.Text = d.Cc; _bcc.Text = d.Bcc; _changed = d.Unsaved;
        AddAction("sf:paperclip", "Attach files (⇧⌘A)", () => Go(Attach())); AddAction(Glyph.More, "More", More); _send = new GlassButton("sf:paperplane.fill", "Send", accent: true) { Margin = new Thickness(10, 0, 0, 0), ToolTip = "Send (⌘Return)" }; _send.Click += () => Go(Send()); Actions.Children.Add(_send); _how = IconButton("sf:chevron.down", "Send later, or be reminded", How); Actions.Children.Add(_how);
        _from = new GlassButton(null, "") { HorizontalContentAlignmentLeft = true, HorizontalAlignment = HorizontalAlignment.Left }; _from.Click += () => ShowMenu(Set.Accounts.SelectMany(x => MailAlias.Of(x).Select((at, n) => new MenuItemSpec(x.Id == _d.AccountId && (Account is { } now && Drafts.Sender(_d, now).Address == at) ? Glyph.Check : "", at, () => { Switch(x); _d.As = n == 0 ? null : at; Who(); Touched(); }))).ToList(), _from, "From");
        var top = new StackPanel { Margin = new Thickness(18, 2, 18, 8), Spacing = 6 }; var labels = new List<TextBlock> { _status }; Control Row(string label, Control c, Control? end = null) { var g = new DockPanel(); var l = Text(label, 13, sub: true); l.Width = 62; labels.Add(l); DockPanel.SetDock(l, Dock.Left); g.Children.Add(l); if (end is not null) { DockPanel.SetDock(end, Dock.Right); g.Children.Add(end); } g.Children.Add(c); return g; }
        if (Set.Accounts.Count > 1 || Set.Accounts.Any(x => MailAlias.Of(x).Count() > 1)) top.Children.Add(Row("From", _from)); var more = new GlassButton(null, "Cc / Bcc") { Margin = new Thickness(8, 0, 0, 0) }; more.Click += () => { bool on = !_ccRow!.IsVisible; _ccRow.IsVisible = _bccRow!.IsVisible = on || _cc.Text.Length > 0 || _bcc.Text.Length > 0; if (on) _cc.Box.Focus(); }; top.Children.Add(Row("To", _to, more));
        _ccRow = Row("Cc", _cc); _bccRow = Row("Bcc", _bcc); _ccRow.IsVisible = _bccRow.IsVisible = d.Cc.Length > 0 || d.Bcc.Length > 0; top.Children.Add(_ccRow); top.Children.Add(_bccRow); top.Children.Add(Row("Subject", _subject)); top.Children.Add(_files);
        void F(string glyph, string name, Action act, Ink ink = Ink.None) { var b = IconButton(glyph, name, act); b.Margin = default; b.Focusable = false; b.Tag = ink; _format.Children.Add(b); }
        F("sf:bold", "Bold (⌘B)", () => _box.Toggle(Ink.Bold), Ink.Bold); F("sf:italic", "Italic (⌘I)", () => _box.Toggle(Ink.Italic), Ink.Italic); F("sf:underline", "Underline (⌘U)", () => _box.Toggle(Ink.Underline), Ink.Underline); F("sf:textformat.size", "Text size, highlight", TextStyle); F("sf:paintpalette", "Colour", TextColor); F("sf:list.bullet", "Bulleted list", () => _box.List(false)); F("sf:list.number", "Numbered list", () => _box.List(true)); F("sf:link", "Link", () => Go(Link())); F("sf:photo", "Picture in the text", () => Go(AddPicture())); F("sf:eraser", "Clear formatting", _box.Clear); _format.IsVisible = !d.Plain;
        var bar = new DockPanel { Margin = new Thickness(18, 0, 18, 6) }; DockPanel.SetDock(_status, Dock.Right); bar.Children.Add(_status); bar.Children.Add(_format); var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(top); root.Children.Add(bar); _box.Margin = new Thickness(18, 0, 18, 14); DockPanel.SetDock(_quote, Dock.Bottom); root.Children.Add(_quote); root.Children.Add(_box); _box.PictureOf = PictureOf; _box.PastePicture = PastePicture; Body.Children.Add(root);
        if (d.Changed == default && a is { Signature.Length: > 0 }) { _signature = "\n\n-- \n" + a.Signature.Replace("\r\n", "\n").TrimEnd(); d.Body = RichText.Plain(_signature) + d.Body; } _box.Value = d.Body; Who(); Files(); Quoted();
        _to.Changed += Touched; _cc.Changed += Touched; _bcc.Changed += Touched; string seen = ""; _subject.Box.TextChanged += (_, _) => { var now = _subject.Box.Text ?? ""; if (_filling || now == seen) return; seen = now; Touched(); }; _box.Changed += Touched; _box.StyleChanged += Lit; _box.TabBack += () => _subject.Box.Focus(); LookChanged += () => { foreach (var l in labels) l.Foreground = P.SubText; Quoted(); foreach (var b in _format.Children.OfType<GlassButton>()) b.SetForeground(P.Text); foreach (var b in Actions.Children.OfType<GlassButton>()) if (!b.IsAccent) b.SetForeground(P.Text); Lit(); };
        _soon.Tick += (_, _) => { _soon.Stop(); Go(Keep()); }; Closing += OnClosing; Closed += (_, _) => { _soon.Stop(); MailApp.Writing.Remove(this); Drafts.Tell(); }; MailApp.Writing.Add(this);
        DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DropEvent, (_, e) => { var f = Avalonia.Input.DataTransferExtensions.TryGetFiles(e.DataTransfer)?.Select(i => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(i)).OfType<string>().ToList(); if (f is { Count: > 0 }) { e.Handled = true; Go(Drop(f, e.Source is Visual v && (v == _box || _box.IsVisualAncestorOf(v)))); } });
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta && !Sheets.IsOpen) { e.Handled = true; Go(Send()); } }, RoutingStrategies.Tunnel);
        Opened += (_, _) => { seen = _subject.Box.Text ?? ""; _to.Seen(); _cc.Seen(); _bcc.Seen(); _filling = false; // (TextChanged comes later than the change: what was filled in isn't the user's typing)
            if (d.To.Length == 0) _to.Box.Focus(); else if (d.Subject.Length == 0) _subject.Box.Focus(); else _box.FocusStart(); if (d.Sending) { d.Sending = false; Go(Sheets.Confirm("Was this message sent?", "Mail stopped while it was going out. Look in Sent, or ask, before you send it again.", "OK", cancel: "Close")); } };
    }
    internal MailAccount? Account => Set.Accounts.FirstOrDefault(a => a.Id == _d.AccountId);

    void Who() { if (Account is { } a) { var (n, at) = Drafts.Sender(_d, a); _from.Text = (n is { Length: > 0 } ? n + " · " : "") + at; AutomationProperties.SetName(_from, "From " + at); } Say(); }
    /// <summary>Another sender: its signature takes the place of the old one, unless that was edited.</summary>
    void Switch(MailAccount a)
    {
        if (a.Id == _d.AccountId) return; if (_d.OnServer is { } uid && Account is { } old) { _ = Quietly(MailService.Instance.For(old).DeleteDraft(uid)); _d.OnServer = null; } _d.AccountId = a.Id; _d.As = null; var next = a.Signature.Length > 0 ? "\n\n-- \n" + a.Signature.Replace("\r\n", "\n").TrimEnd() : ""; var v = _box.Value; int at = _signature.Length > 0 ? v.Text.IndexOf(_signature, StringComparison.Ordinal) : -1;
        if (at >= 0) { var rest = new RichText(v.Text[(at + _signature.Length)..], Skip(v.Runs, at + _signature.Length)); _box.Value = v.Cut(at) + RichText.Plain(next) + rest; _signature = next; } Who(); Touched();
        static List<RichRun> Skip(List<RichRun> r, int n) { var l = new List<RichRun>(); foreach (var x in r) { int k = Math.Min(n, x.Length); n -= k; if (x.Length > k) l.Add(x with { Length = x.Length - k }); } return l; }
    }
    static async Task Quietly(Task t) { try { await t; } catch (Exception e) { Log.Info("Mail draft: " + e.GetType().Name); } }

    void Lit() { var now = _box.Now; foreach (var b in _format.Children.OfType<GlassButton>()) if (b.Tag is Ink i and not Ink.None) b.SetRest(now.HasFlag(i) ? P.CardHover : Brushes.Transparent); }
    void Touched() { if (_filling || _done) return; _changed = true; _version++; _soon.Stop(); _soon.Start(); Say(); }
    void Say() => _status.Text = _busy ? "Sending…" : "";
    void Collect() { _d.To = _to.Text; _d.Cc = _cc.Text; _d.Bcc = _bcc.Text; _d.Subject = _subject.Text; _d.Body = _box.Value; }
    /// <summary>Keeps it on this Mac.</summary>
    internal async Task Keep()
    {
        if (_done || !_changed) return; Collect(); _d.Open = _d.Unsaved = true; try { await Drafts.Keep(_d); _warned = false; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _status.Text = "Not kept: " + e.Message; if (!_warned) { _warned = true; Toast("What you're writing couldn't be kept on this Mac: " + e.Message); } }
    }

    // ───────── files, links ─────────

    /// <summary>The event this message invites to.</summary>
    Core.Apps.Calendar.CalEvent? Event => _d.Calendar is { } c && c.Contains("METHOD:REQUEST", StringComparison.Ordinal) ? Invites.Read(c)?.Event : null;
    void Files()
    {
        _files.Children.Clear(); var shown = _d.Files.Where(f => f.Cid is null).ToList(); _files.IsVisible = shown.Count > 0 || Event is not null; if (Event is { } ev) { var c = new GlassButton("sf:calendar", $"Invitation: {MailSafe.Line(ev.Title, 80)} · {Invites.When(ev)}   ✕") { Margin = new Thickness(0, 0, 8, 6), ToolTip = "Take the invitation out; the words stay" }; AutomationProperties.SetName(c, "Remove the invitation"); c.Click += () => { _d.Calendar = null; Files(); Touched(); }; _files.Children.Add(c); } foreach (var f in shown) { var b = new GlassButton("sf:paperclip", $"{f.Name} · {MailSafe.Size(f.Size)}   ✕") { Margin = new Thickness(0, 0, 8, 6), ToolTip = "Remove " + f.Name }; AutomationProperties.SetName(b, "Remove " + f.Name); b.Click += () => { _d.Files.Remove(f); Drafts.Remove(f); Files(); Touched(); }; _files.Children.Add(b); }
    }
    internal async Task Attach(IReadOnlyList<string>? files = null)
    {
        files ??= await Pick.Files(this, "Attach files"); foreach (var f in files)
        {
            if (_dropped && !_d.Plain && IsPicture(f)) { await AddPicture(f); continue; }
            if (Directory.Exists(f)) { Toast("Folders can't be attached. Compress it in Finder first."); continue; } var i = new FileInfo(f); if (_d.Files.Sum(x => x.Size) + i.Length > MostFiles) { Toast($"Attachments can be 35 MB in all; “{i.Name}” would be too much."); continue; }
            try { _d.Files.Add(await Drafts.Take(_d.Id, i.Name.Normalize(System.Text.NormalizationForm.FormC), async t => { await using var s = File.OpenRead(f); await s.CopyToAsync(t); })); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't attach it: " + e.Message); }
        } Files(); Touched();
    }
    async Task Link()
    {
        var (_, had) = _box.LinkHere(); var url = await Sheets.Prompt("Link", "Web or email address", had ?? "https://", "Add link"); if (string.IsNullOrWhiteSpace(url)) return; url = url.Trim(); if (url.Contains('@') && !url.Contains(':')) url = "mailto:" + url; else if (!url.Contains(':')) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto")) { Toast("That isn't a web or email address."); return; } _box.SetLink(url);
    }
    static bool IsPicture(string f) => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";
    bool _dropped; async Task Drop(List<string> f, bool inText) { _dropped = inText; try { await Attach(f); } finally { _dropped = false; } }
    /// <summary>A picture between the words: kept with the message like a file, sent inside it.</summary>
    internal async Task AddPicture(string? path = null)
    {
        path ??= (await Pick.Files(this, "Choose a picture", many: false)).FirstOrDefault(); if (path is null) return; if (!IsPicture(path)) { Toast("That isn't a picture mail can show (PNG, JPEG, GIF or WebP). It was attached as a file."); await Attach([path]); return; }
        if (_d.Files.Sum(x => x.Size) + new FileInfo(path).Length > MostFiles) { Toast("Attachments and pictures can be 35 MB in all."); return; } await Put(Path.GetFileName(path), async t => { await using var s = File.OpenRead(path); await s.CopyToAsync(t); });
    }
    async Task Put(string name, Func<Stream, Task> fill)
    {
        try { var f = await Drafts.Take(_d.Id, name.Normalize(System.Text.NormalizationForm.FormC), fill); f.Cid = Guid.NewGuid().ToString("N") + "@arctolite"; var p = await Task.Run(() => Read(f.Kept)); if (p is null) { Drafts.Remove(f); Toast("That picture couldn't be read."); return; } _pictures[f.Cid] = p; _d.Files.Add(f); _box.Insert(new RichText(RichText.Picture + "\n", [new(1, Ink.None, "pic:" + f.Cid)])); Touched(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't add the picture: " + e.Message); }
    }
    static IImage? Read(string path) { try { using var s = File.OpenRead(path); return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(s, 960); } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail picture: " + e.GetType().Name); return null; } }
    IImage? PictureOf(string cid) { if (_pictures.TryGetValue(cid, out var p)) return p; return _pictures[cid] = _d.Files.FirstOrDefault(f => f.Cid == cid) is { } f && File.Exists(f.Kept) ? Read(f.Kept) : null; }
    async Task<bool> PastePicture(Avalonia.Input.Platform.IClipboard c)
    {
        try
        {
            var files = (await Avalonia.Input.Platform.ClipboardExtensions.TryGetFilesAsync(c))?.Select(i => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(i)).OfType<string>().ToList(); if (files is { Count: > 0 }) { await Drop(files, true); return true; }
            if (await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) is { Length: > 0 }) return false; if (await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(c) is not { } b) return false; await Put("picture.png", t => { b.Save(t); return Task.CompletedTask; }); return true;
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or NotSupportedException) { return false; }
    }
    void TextStyle() { var now = _box.Now; var size = _box.Style.Size; var l = RichText.Sizes.Select((s, i) => new MenuItemSpec(i == size ? Glyph.Check : "", s.Name, () => { _box.SetSize((byte)i); })).ToList(); l.Add(new("-", "-", null)); l.Add(new(now.HasFlag(Ink.Strike) ? Glyph.Check : "sf:strikethrough", "Struck through", () => _box.Toggle(Ink.Strike))); l.Add(new(now.HasFlag(Ink.Mark) ? Glyph.Check : "sf:highlighter", "Highlighted", () => _box.Toggle(Ink.Mark))); ShowMenu(l, _format.Children[3], "Text"); }
    void TextColor() { var now = _box.Style.Color; ShowMenu(RichText.Colors.Select((c, i) => new MenuItemSpec(i == now ? Glyph.Check : "", c.Name, () => _box.SetColor((byte)i))).ToList(), _format.Children[4], "Colour"); }

    // ───────── the original, below what's written ─────────

    /// <summary>The original isn't shown in the box, which couldn't draw it: a line says it goes along, with ways to see it, edit it as text or leave it out.</summary>
    void Quoted()
    {
        _quote.IsVisible = _d.QuoteHtml is not null; if (_d.QuoteHtml is null) return; _quote.Background = P.Card; var g = new DockPanel(); var w = new WrapPanel(); void B(string t, Action a) { var b = new GlassButton(null, t) { Margin = new Thickness(6, 2, 0, 2) }; b.Click += a; w.Children.Add(b); }
        B("Look at it", Preview); if (!_d.Plain) B("Edit as text", () => { Collect(); _d.Body += RichText.Plain("\n\n" + _d.QuoteHead + "\n") + (_d.QuoteForward ? RichText.FromHtml(_d.QuoteHtml!) : RichText.FromHtml(_d.QuoteHtml!).Quoted()); NoQuote(); _box.Value = _d.Body; Touched(); });
        B("Leave out", () => { var (h, t, k) = (_d.QuoteHtml, _d.QuoteText, _d.QuoteHead); NoQuote(); Touched(); Toast("The original stays out", "Undo", () => { (_d.QuoteHtml, _d.QuoteText, _d.QuoteHead) = (h, t, k); Quoted(); Touched(); }); });
        DockPanel.SetDock(w, Dock.Right); g.Children.Add(w); var i = Ui.Icon("sf:text.quote", 15, P.SubText); i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); var x = Text(_d.QuoteForward ? "The forwarded message goes along, as it looked." : "The original goes along below, as it looked.", 13, sub: true, wrap: true); x.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(x); _quote.Child = g;
    }
    void NoQuote() { _d.QuoteHtml = null; Quoted(); }
    /// <summary>The whole message the way it arrives, in a window of its own.</summary>
    void Preview() { Collect(); if (Account is { } a) Go(Show()); async Task Show() { var m = await Task.Run(() => Drafts.Build(_d, a)); EmlWindow.Show(m, "How it will look"); } }

    // ───────── templates ─────────

    void Templates()
    {
        var t = Store.Extra.Templates; var l = t.Take(30).Select(x => new MenuItemSpec("sf:doc.text", x.Name, () => Use(x))).ToList(); if (l.Count > 0) l.Add(new("-", "-", null)); l.Add(new(Glyph.Add, "Keep this text as a template…", () => Go(Save()))); if (t.Count > 0) l.Add(new("sf:trash", "Delete a template…", () => Go(Remove()))); ShowMenu(l, Actions.Children[1], "Templates");
        void Use(MailTemplate x) { if (_subject.Text.Trim().Length == 0 && x.Subject.Length > 0) _subject.Text = x.Subject; _box.Insert(new RichText(x.Text, x.Runs.Select(r => new RichRun(r.Length, (Ink)r.Ink, r.Link, r.Color, r.Size)).ToList())); Touched(); }
        async Task Save()
        {
            var v = Own(); if (v.Text.Trim().Length == 0) { Toast("Write the text first, then keep it as a template."); return; } var name = (await Sheets.Prompt("Keep as a template", "Name", _subject.Text.Trim(), "Keep"))?.Trim(); if (string.IsNullOrEmpty(name)) return; if (t.Any(x => x.Name == name) && !await Sheets.Confirm("Replace the template?", $"There is one called “{name}”.", "Replace")) return;
            t.RemoveAll(x => x.Name == name); t.Add(new MailTemplate { Name = name, Subject = MailText.BaseSubject(_subject.Text).Length > 0 && !_subject.Text.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? _subject.Text.Trim() : "", Text = v.Text, Runs = Draft.Keep(v) }); t.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); Store.SaveSettings(); Toast($"Kept as “{name}”");
        }
        async Task Remove() { int i = await Sheets.Pick("Delete a template", t.Select(x => ("sf:doc.text", x.Name)).ToList()); if (i < 0 || i >= t.Count) return; var x = t[i]; t.RemoveAt(i); Store.SaveSettings(); Toast($"Deleted “{x.Name}”", "Undo", () => { t.Insert(Math.Min(i, t.Count), x); Store.SaveSettings(); }); }
    }
    /// <summary>What the person wrote: without the signature and quotes, and without pictures.</summary>
    RichText Own() { var v = _box.Value; int end = v.Text.Length; if (_signature.Length > 0 && v.Text.IndexOf(_signature, StringComparison.Ordinal) is var s and >= 0) end = s; int at = 0; foreach (var r in v.Runs) { if (at < end && (r.Ink.HasFlag(Ink.Quote) || r.Link?.StartsWith("pic:", StringComparison.Ordinal) == true)) end = at; at += r.Length; } if (v.Text.IndexOf("\n\nOn ", StringComparison.Ordinal) is var o and >= 0 && o < end && v.Text.IndexOf(" wrote:", o, StringComparison.Ordinal) > 0) end = o; while (end > 0 && v.Text[end - 1] is '\n' or ' ') end--; return v.Cut(end); }

    void More() => ShowMenu([new("sf:eye", "See how it will look", Preview), new("sf:doc.on.doc", "Templates…", () => Dispatcher.UIThread.Post(Templates)), new("sf:square.and.arrow.down", "Save draft with the server", () => Go(SaveDraft()), Hint: "⌘S"), new(_d.Plain ? "sf:bold.italic.underline" : "sf:text.alignleft", _d.Plain ? "Write with formatting" : "Write in plain text", () => Go(ToggleFormat())), new("-", "-", null), new("sf:trash", "Delete draft", () => Go(Throw()), Danger: true)], Actions.Children[1]);
    async Task ToggleFormat() { Collect(); if (!_d.Plain && _d.Runs.Any(r => (r.Ink & ~(int)Ink.Quote) != 0 || r.Link is not null || r.Color + r.Size > 0) && !await Sheets.Confirm("Write in plain text?", "Bold words, colours and links lose their formatting; pictures in the text become attached files.", "Plain text")) return; if (!_d.Plain) { foreach (var f in _d.Files) if (f.Cid is { } c && _d.Runs.Any(r => r.Link == "pic:" + c)) f.Cid = null; _d.Body = RichText.Plain(_d.Body.ToPlain().TrimEnd('\n')); } _d.Plain = !_d.Plain; Toast(_d.Plain ? "This message is plain text now" : "Formatting is on"); Reopen(); }
    /// <summary>The same message in a new window (the box is either plain or not for its whole life).</summary>
    void Reopen() { _changed = true; Go(Again()); async Task Again() { await Drafts.Keep(_d); _done = true; var w = new ComposeWindow(_d) { _changed = true }; MacApp.Beside(w); Close(); } }

    // ───────── sending ─────────

    /// <summary>When it goes out, and whether to ask after it.</summary>
    void How()
    {
        string Say(DateTime t) => t.Date == DateTime.Today ? Calendar.TimeKit.Time(t) : t.ToString("ddd d MMM ") + Calendar.TimeKit.Time(t); var l = MailTimes.Options(DateTime.Now).Select(o => new MenuItemSpec("sf:clock", o.Name, () => Go(Send(o.At)), Hint: Say(o.At))).ToList(); l.Add(new("sf:calendar", "Choose a day and time…", () => Go(Ask()))); l.Add(new("-", "-", null));
        foreach (var n in new[] { 1, 3, 7 }) l.Add(new(_d.FollowDays == n ? Glyph.Check : "sf:bell", $"Remind me if nobody answers in {(n == 1 ? "a day" : n == 7 ? "a week" : n + " days")}", () => { _d.FollowDays = _d.FollowDays == n ? 0 : n; Touched(); Toast(_d.FollowDays == 0 ? "No reminder" : "You'll be reminded, unless an answer comes"); })); ShowMenu(l, _how, "Send later");
        async Task Ask() { if (await Later.Ask(Sheets, "Send it on") is { } t) await Send(t); }
    }

    internal async Task Send(DateTime? at = null)
    {
        if (_busy || _done || Sheets.IsOpen) return; if (Account is not { } a) { Toast("Add an account first."); return; } _to.Accept(); _cc.Accept(); _bcc.Accept(); Collect();
        var all = MailText.SplitAddresses(_d.To).Concat(MailText.SplitAddresses(_d.Cc)).Concat(MailText.SplitAddresses(_d.Bcc)).ToList(); if (all.Count == 0) { Toast("Add someone to send it to"); _to.Box.Focus(); return; } if (all.FirstOrDefault(x => !MailText.IsValidAddress(x)) is { } wrong) { Toast("Check this address: " + wrong); return; }
        if (_d.Subject.Trim().Length == 0 && !await Sheets.Confirm("Send without a subject?", "This message has no subject line.", "Send")) return; if (_d.Files.FirstOrDefault(f => !File.Exists(f.Kept)) is { } lost) { Toast($"“{lost.Name}” isn't there any more. Remove it or attach it again."); return; }
        if (Store.Extra.RemindFiles && _d.Files.All(f => f.Cid is not null) && MailTimes.SpeaksOfFiles(_d.Subject + " " + Own().Text) && !await Sheets.Confirm("Is a file missing?", "The text speaks of an attachment, but nothing is attached.", "Send anyway", cancel: "Go back")) return;
        // Pictures taken out of the text again don't go along.
        foreach (var f in _d.Files.Where(f => f.Cid is { } c && !(_d.Runs.Any(r => r.Link == "pic:" + c) || _d.QuoteHtml?.Contains("cid:" + c, StringComparison.Ordinal) == true)).ToList()) { _d.Files.Remove(f); Drafts.Remove(f); }
        int hold = Store.Extra.UndoSeconds; if (at is not null || hold > 0 || !MailService.Online)
        {
            _soon.Stop(); try { await Outbox.Put(_d, at is { } t ? new DateTimeOffset(t) : DateTimeOffset.Now.AddSeconds(hold), at is not null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _changed = true; Toast("It couldn't be put on its way: " + e.Message); return; }
            _done = true; Close(); MailApp.Main?.Held(_d); return;
        }
        _busy = true; _send.IsEnabled = _box.IsEnabled = false; Say(); bool out_ = false; try
        {
            _soon.Stop(); _changed = true; bool filed = await Outbox.Deliver(_d, a, false); out_ = true; _done = true; if (!filed) Outbox.Adopt(_d); MailApp.Main?.After(_d); Close(); (MailApp.Main as AppWindow)?.Toast(filed ? "Sent" : "Sent. The copy for Sent follows.");
        }
        catch (Exception e) when (!out_)
        {
            _d.Out = MailOut.None; _busy = false; _changed = true; await Quietly(Drafts.Keep(_d)); Log.Warn("Mail send: " + e.GetType().Name); bool unsure = e is MailUnsureException; await Sheets.Confirm(unsure ? "It isn't certain whether this was sent" : "Couldn't send", MailService.Friendly(e) + "\n\nThe message is still here, and kept on this Mac.", "OK", cancel: "Close");
        }
        finally { _busy = false; _send.IsEnabled = _box.IsEnabled = true; Say(); }
    }
    /// <summary>Puts it in the server's Drafts folder. The copy on this Mac stays while the window is open.</summary>
    internal async Task SaveDraft()
    {
        if (_done || _busy) return; if (Account is not { } a) { Toast("Add an account first."); return; } _soon.Stop(); _changed = true; await Keep(); _status.Text = "Saving…"; try { await Upload(a); Toast("Draft saved"); } catch (Exception e) { Toast("Couldn't save the draft with the server: " + MailService.Friendly(e) + " It's kept on this Mac."); } finally { Say(); }
    }
    async Task Upload(MailAccount a) { int v = _version; var m = await Task.Run(() => Drafts.Build(_d, a)); var c = MailService.Instance.For(a); _d.OnServer = await c.SaveDraft(m, _d.OnServer); if (v == _version) _changed = _d.Unsaved = false; await Drafts.Keep(_d); MailApp.Main?.DraftsChanged(a.Id); }
    async Task Throw() { if (!await Sheets.Confirm("Delete this draft?", "What you wrote is deleted for good.", "Delete draft", danger: true)) return; await Delete(); }
    async Task Delete() { _done = true; var a = Account; await Drafts.Drop(_d.Id); if (_d.OnServer is { } u && a is not null) _ = Quietly(Gone(MailService.Instance.For(a), u)); Close(); static async Task Gone(MailAccountClient c, UniqueId u) { await c.DeleteDraft(u); MailApp.Main?.DraftsChanged(c.Account.Id); } }

    // ───────── closing ─────────

    void OnClosing(object? s, WindowClosingEventArgs e)
    {
        if (_done) return; if (_busy) { if (e.CloseReason is WindowCloseReason.WindowClosing) { e.Cancel = true; Toast("It's being sent; the window closes by itself."); } return; } // (quitting: it's kept, marked as on its way)
        if (e.CloseReason is not WindowCloseReason.WindowClosing) { _soon.Stop(); if (_changed) { Collect(); _d.Open = _d.Unsaved = true; _ = Drafts.Keep(_d); } return; } // quitting or logging out never asks: it's all kept and opens again
        if (!_changed) { _done = true; _ = Drafts.Drop(_d.Id); return; } e.Cancel = true; if (!_asking) Go(Ask());
    }
    async Task Ask()
    {
        _asking = true; try
        {
            _soon.Stop(); await Keep(); if (Sheets.IsOpen) return; int a = await Sheets.Show<int>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header("Keep this message?", "Save it in your Drafts folder to finish it later, on any device.")); var del = new GlassButton(null, "Delete draft", danger: true); del.Click += () => done(2); var no = new GlassButton(null, "Keep writing"); no.Click += () => done(0); var yes = new GlassButton(null, "Save draft", accent: true); yes.Click += () => done(1); s.Children.Add(SheetHost.Buttons(del, no, yes)); return s; }, 460);
            if (a == 2) { await Delete(); return; } if (a != 1) return; if (Account is not { } acc) { _d.Open = false; await Quietly(Drafts.Keep(_d)); _done = true; Close(); return; }
            _status.Text = "Saving…"; try { await Upload(acc); await Drafts.Drop(_d.Id); (MailApp.Main as AppWindow)?.Toast("Draft saved"); } catch (Exception e) { Log.Info("Mail draft: " + e.GetType().Name); _d.Open = false; await Quietly(Drafts.Keep(_d)); (MailApp.Main as AppWindow)?.Toast("The draft is kept on this Mac: " + MailService.Friendly(e)); } _done = true; Close();
        }
        finally { _asking = false; Say(); }
    }

    // ───────── answers ─────────

    /// <summary>A reply or a forward, filled in.</summary>
    public static async Task<Draft> From(string what, MimeMessage m, MailHeader? h, string account)
    {
        var set = Set; var d = new Draft { AccountId = account, Plain = set.PlainTextCompose }; if (set.Accounts.FirstOrDefault(x => x.Id == account) is { } own) { var asked = m.To.Mailboxes.Concat(m.Cc.Mailboxes).Select(x => x.Address).ToHashSet(StringComparer.OrdinalIgnoreCase); if (!asked.Contains(own.Email)) d.As = MailAlias.Of(own).Skip(1).FirstOrDefault(asked.Contains); } // (written to another of the user's addresses: answered from there)
        var from = m.From.Mailboxes.FirstOrDefault(); var back = m.ReplyTo.Mailboxes.FirstOrDefault() ?? from; var text = await Task.Run(() => MailBody.Plain(m)); static string S(MailboxAddress? a) => a is null ? "" : MailSafe.Sender(a.Name, a.Address) is var n && n == a.Address || n.Length == 0 ? MailSafe.Line(a.Address, 200) : $"{(n.Any(c => c is ',' or ';' or '<' or '>' or '"') ? "\"" + n.Replace("\"", "") + "\"" : n)} <{MailSafe.Line(a.Address, 200)}>";
        if (what == "forward")
        {
            d.Subject = MailText.ForwardSubject(MailSafe.Line(m.Subject)); var head = MailText.ForwardHeader(S(from), string.Join(", ", m.To.Mailboxes.Select(S)), string.Join(", ", m.Cc.Mailboxes.Select(S)), m.Date, MailSafe.Line(m.Subject)); if (!await Original(d, m, text, head.Trim('\n'), true)) d.Body = RichText.Plain(head) + RichText.Plain(text);
            foreach (var e in await Task.Run(() => MailBody.Take(m).Files)) d.Files.Add(await Drafts.Take(d.Id, MailSafe.FileName(e), async t => { if (e is MessagePart { Message: { } x }) await x.WriteToAsync(t); else if (e is MimePart { Content: { } c }) await c.DecodeToAsync(t); })); return d;
        }
        var mine = set.Accounts.SelectMany(MailAlias.Of).ToList(); if (what == "all") { var (to, cc) = MailText.ReplyAll(S(back), m.To.Mailboxes.Select(S), m.Cc.Mailboxes.Select(S), mine); d.To = string.Join(", ", to); d.Cc = string.Join(", ", cc); } else d.To = back is not null && mine.Contains(back.Address, StringComparer.OrdinalIgnoreCase) && m.To.Mailboxes.FirstOrDefault() is { } first ? S(first) : S(back);
        d.Subject = MailText.ReplySubject(MailSafe.Line(m.Subject)); d.InReplyTo = m.MessageId; d.References = m.References.Concat(m.MessageId is { } id ? [id] : []).Select(x => MailSafe.Line(x, 900)).ToList(); d.Answers = h?.Key; var said = MailText.Attribution(m.Date, MailSafe.Sender(from?.Name, from?.Address) is var fn && fn == from?.Address ? "" : fn, MailSafe.Line(from?.Address, 200));
        if (await Original(d, m, text, said, false)) return d;
        d.Body = d.Plain ? RichText.Plain(MailText.QuotePlain(text, said)) : RichText.Plain("\n\n" + said + "\n") + RichText.Plain(text.Replace("\r\n", "\n").TrimEnd(), Ink.Quote); return d;
    }
    const long MostQuoted = 15_000_000;
    /// <summary>
    /// Takes the original along with its own looks: cleaned (no scripts, forms or frames), pictures inside it as pictures inside the answer.
    /// False when there is no layout worth keeping (plain text, a broken giant, or plain-text writing).
    /// </summary>
    static async Task<bool> Original(Draft d, MimeMessage m, string text, string head, bool forward)
    {
        if (d.Plain) return false; var html = await Task.Run(() => { try { return m.HtmlBody is { Length: > 0 and < 1_500_000 } h ? Clean(h) : null; } catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Mail quote: " + e.GetType().Name); return null; } }); if (string.IsNullOrWhiteSpace(html)) return false; long all = 0;
        foreach (var e in m.BodyParts.OfType<MimePart>().Take(300)) if (e.ContentId?.Trim('<', '>') is { Length: > 0 } id && e.ContentType.IsMimeType("image", "*") && html.Contains("cid:" + id, StringComparison.OrdinalIgnoreCase) && e.Content is { } c)
        { var f = await Drafts.Take(d.Id, MailSafe.FileName(e), t => c.DecodeToAsync(t)); all += f.Size; if (all > MostQuoted) { Drafts.Remove(f); break; } f.Cid = Guid.NewGuid().ToString("N") + "@arctolite"; d.Files.Add(f); html = html.Replace("cid:" + id, "cid:" + f.Cid, StringComparison.OrdinalIgnoreCase); }
        d.QuoteHtml = html; d.QuoteText = text; d.QuoteHead = head; d.QuoteForward = forward; return true;
    }
    static string? Clean(string html) { var h = HtmlSanitizer.Clean(MailBody.Tame(html), SanitizeOptions.Mail); return h.Length < 2_000_000 && HtmlDom.Parse(h).InnerText().Trim().Length + h.Split("<img").Length > 1 ? h : null; }
    /// <summary>A draft from the server's Drafts folder.</summary>
    public static async Task<Draft> From(MimeMessage m, MailHeader h) => await Task.Run(async () =>
    {
        static string L(InternetAddressList l) => string.Join(", ", l.Mailboxes.Select(a => MailSafe.Line(a.ToString(false), 400))); var d = new Draft { AccountId = h.AccountId, To = L(m.To), Cc = L(m.Cc), Bcc = L(m.Bcc), Subject = MailSafe.Line(m.Subject, 2000), InReplyTo = m.InReplyTo, References = m.References.ToList(), ServerUid = h.Uid, ServerValidity = Store.ValidityOf(h) ?? 0, Changed = DateTimeOffset.Now, Calendar = m.BodyParts.OfType<TextPart>().FirstOrDefault(t => t.ContentType.IsMimeType("text", "calendar"))?.Text is { Length: < 1_000_000 } ics ? ics : null }; var html = m.HtmlBody;
        d.Plain = html is null; if (html is not null)
        {
            foreach (var e in m.BodyParts.OfType<MimePart>().Take(300)) if (e.ContentId?.Trim('<', '>') is { Length: > 0 and < 200 } id && !e.IsAttachment && e.ContentType.IsMimeType("image", "*") && html.Contains("cid:" + id, StringComparison.Ordinal) && e.Content is { } c) { var f = await Drafts.Take(d.Id, MailSafe.FileName(e), t => c.DecodeToAsync(t)); f.Cid = id; d.Files.Add(f); }
            // An original that was going along goes along again (this app marks where it begins; what's behind the mark is cleaned like any other mail).
            int at = html.IndexOf(Drafts.OriginalMark, StringComparison.Ordinal); if (at >= 0 && html.IndexOf("</div><!--/head-->", at, StringComparison.Ordinal) is var end and > 0 && Clean(html[(end + 18)..]) is { } q)
            { d.QuoteForward = html.AsSpan(at + Drafts.OriginalMark.Length).StartsWith("forward"); int from = html.IndexOf('>', at + Drafts.OriginalMark.Length) + 1; d.QuoteHead = WebUtility.HtmlDecode(html[from..end].Replace("<br>", "\n")); d.QuoteHtml = q; d.QuoteText = RichText.FromHtml(q).Text; html = html[..at]; }
        }
        d.Body = html is null ? RichText.Plain((m.TextBody ?? "").Replace("\r\n", "\n").TrimEnd('\n')) : RichText.FromHtml(html); foreach (var e in MailBody.Take(m).Files) d.Files.Add(await Drafts.Take(d.Id, MailSafe.FileName(e), async t => { if (e is MessagePart { Message: { } x }) await x.WriteToAsync(t); else if (e is MimePart { Content: { } c }) await c.DecodeToAsync(t); })); return d;
    });
}

/// <summary>A To, Cc or Bcc box that suggests people you've written with.</summary>
sealed class AddressField : Grid
{
    readonly GlassTextBox _t; readonly AppWindow _w; Border? _list; List<AddressBook.Entry> _hits = new(); int _at; bool _quiet; Panel? _layer;
    public event Action? Changed; public TextBox Box => _t.Box; public string Text { get => Box.Text ?? ""; set { _quiet = true; Box.Text = value; _quiet = false; } } internal bool Open => _list is not null;
    string _seen = ""; internal void Seen() => _seen = Box.Text ?? "";
    public AddressField(AppWindow w, string name, Panel? below = null)
    {
        _w = w; _layer = below; // (in a sheet the people stand below the box)
        _t = new GlassTextBox("Name or address", "", 14) { Height = 38 }; AutomationProperties.SetName(Box, name); Children.Add(_t); Box.TextChanged += (_, _) => { if (_quiet || (Box.Text ?? "") == _seen) return; Seen(); Changed?.Invoke(); Look(); }; Box.LostFocus += (_, _) => DispatcherTimer.RunOnce(Shut, TimeSpan.FromMilliseconds(160));
        Box.AddHandler(KeyDownEvent, (_, e) => { if (_list is null) return; switch (e.Key) { case Key.Down: _at = Math.Min(_at + 1, _hits.Count - 1); Show(); break; case Key.Up: _at = Math.Max(_at - 1, 0); Show(); break; case Key.Enter when e.KeyModifiers == KeyModifiers.None: case Key.Tab when e.KeyModifiers == KeyModifiers.None: Take(_at); break; case Key.Escape: Shut(); break; default: return; } e.Handled = true; }, RoutingStrategies.Tunnel);
    }
    (int From, int To) Piece() { var t = Text; int c = Math.Clamp(Box.CaretIndex, 0, t.Length), a = c; while (a > 0 && t[a - 1] is not (',' or ';')) a--; while (a < c && t[a] == ' ') a++; int b = c; while (b < t.Length && t[b] is not (',' or ';')) b++; return (a, b); }
    void Look() { var (a, _) = Piece(); var typed = Text[a..Math.Clamp(Box.CaretIndex, a, Text.Length)]; var book = MailStore.Shared.Addresses; lock (book) _hits = typed.Length < 1 || typed.Contains('<') ? [] : book.Suggest(typed); _hits.RemoveAll(h => h.ToString() == typed || h.Address == typed); _at = 0; if (_hits.Count == 0) Shut(); else Show(); }
    void Show()
    {
        Shut(); if (_layer is null) { _layer = new Canvas(); _w.Body.Children.Add(_layer); } var s = new StackPanel { MinWidth = 300 }; for (int i = 0; i < _hits.Count; i++) { int n = i; var h = _hits[i]; var r = new Border { Background = i == _at ? _w.P.CardHover : Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5), MinHeight = 44, Cursor = Cursors.Hand, Focusable = false }; var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(_w.Text(h.Name.Length > 0 ? h.Name : h.Address, 14)); if (h.Name.Length > 0) x.Children.Add(_w.Text(h.Address, 12, sub: true)); r.Child = x; r.PointerPressed += (_, e) => { e.Handled = true; Take(n); }; AutomationProperties.SetName(r, h.ToString()); s.Children.Add(r); }
        _list = Ui.Glass(12); _list.Background = Skin.Surface; _list.Padding = new Thickness(5); _list.Child = s; if (this.TranslatePoint(new Point(0, Bounds.Height + 4), _w.Body) is { } p) { Canvas.SetLeft(_list, p.X); Canvas.SetTop(_list, p.Y); } _layer.Children.Add(_list);
    }
    void Take(int i) { if (i < 0 || i >= _hits.Count) return; var (a, b) = Piece(); var e = _hits[i]; var name = e.Name.Any(c => c is ',' or ';') ? $"\"{e.Name}\" <{e.Address}>" : e.ToString(); var rest = Text[b..].TrimStart(',', ';', ' '); var start = Text[..a] + name + ", "; _quiet = true; Box.Text = start + rest; _quiet = false; Box.CaretIndex = start.Length; Shut(); Changed?.Invoke(); Box.Focus(); }
    /// <summary>Tidies it before sending (a comma too many).</summary>
    public void Accept() { Shut(); Text = string.Join(", ", MailText.SplitAddresses(Text)); }
    void Shut() { if (_list is { } l) _layer?.Children.Remove(l); _list = null; }
}
