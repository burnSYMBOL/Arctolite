using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using MailKit;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

public enum ComposeMode { New, Reply, ReplyAll, Forward, Draft }

/// <summary>
/// Writing a message: To / Cc / Bcc with suggestions from addresses you've used, subject, formatted or plain text,
/// attachments (button or drag and drop), your signature, and replies and forwards with the original quoted. Ctrl+Enter
/// sends, Ctrl+S saves a draft. Closing asks to keep or delete the draft.
/// </summary>
sealed partial class ComposeWindow : AppWindow
{
    static MailStore Store => MailStore.Shared;
    /// <summary>A compose window opens as a window over the mailbox, not full screen.</summary>
    protected override bool OpensFullScreen => false;

    sealed record Attachment(string Name, long Size, Func<Task<MimeEntity>> Make);

    MailAccount _account;
    readonly ComposeMode _mode;
    readonly MimeMessage? _original;
    readonly MailHeader? _originalHeader;
    uint? _draftUid;
    readonly AddressField _to, _cc, _bcc;
    readonly GlassTextBox _subject = new("Subject", "", 16);
    readonly RichTextBox? _rich;
    readonly TextBox? _plain;
    readonly WrapPanel _attachPanel = new() { Margin = new Thickness(0, 6, 0, 0) };
    readonly List<Attachment> _attachments = new();
    readonly StackPanel _ccRows = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock _fromText;
    bool _dirty, _sending, _closingConfirmed;
    GlassButton? _send;

    /// <summary>A message was sent from this window.</summary>
    public event Action<string>? Sent;

    public static ComposeWindow? Open(ComposeMode mode, MimeMessage? original, MailHeader? header, Window? owner, MailAccount? account = null)
    {
        var accounts = Store.Settings.Accounts;
        if (accounts.Count == 0)
        {
            MailApp.Open(null);
            return null;
        }
        var acct = account ?? (header is not null ? accounts.FirstOrDefault(a => a.Id == header.AccountId) : null) ?? accounts[0];
        var w = new ComposeWindow(acct, mode, original, header);
        if (owner is not null) { w.Left = owner.Left + 60; w.Top = owner.Top + 40; }
        w.Show();
        w.Activate();
        return w;
    }

    /// <summary>A new message from a mailto: link.</summary>
    public static ComposeWindow? OpenMailto(string uri, Window? owner)
    {
        var link = MailtoLink.Parse(uri);
        var w = Open(ComposeMode.New, null, null, owner);
        if (w is null || link is null) return w;
        w._to.Text = string.Join(", ", link.To);
        if (link.Cc.Count + link.Bcc.Count > 0) { w._cc.Text = string.Join(", ", link.Cc); w._bcc.Text = string.Join(", ", link.Bcc); w._ccRows.Visibility = Visibility.Visible; }
        w._subject.Text = link.Subject ?? "";
        if (link.Body is { Length: > 0 } body) w.PrependBody(body);
        w._dirty = false;
        return w;
    }

    ComposeWindow(MailAccount account, ComposeMode mode, MimeMessage? original, MailHeader? header)
        : base(MailApp.Info, MailApp.ParseLook(Store.Settings.Look), 820, 760)
    {
        _account = account;
        _mode = mode;
        _original = original;
        _originalHeader = header;
        TitleText.Text = mode switch { ComposeMode.Reply or ComposeMode.ReplyAll => "Reply", ComposeMode.Forward => "Forward", ComposeMode.Draft => "Draft", _ => "New Message" };
        TitleText.FontSize = Theme.Fs(24);
        MailLook.UseModernScrollBars(this); // thin bars in this window's own colours (OLED black: black track, dim thumb)

        _send = AddAction("", "Send (Ctrl+Enter)", () => _ = Send());
        _send.SetAccent(true);
        AddAction("", "Attach files", AddFiles);
        GlassButton? more = null;
        more = AddAction(Glyph.More, "More", () => ShowMenu(new List<MenuItemSpec>
        {
            new("", "Save draft", () => _ = SaveDraft(true), Hint: "Ctrl+S"),
            new("", _ccRows.Visibility == Visibility.Visible ? "Hide Cc and Bcc" : "Show Cc and Bcc", () => _ccRows.Visibility = _ccRows.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible),
            new(Glyph.Delete, "Discard", () => { _closingConfirmed = true; _ = DiscardDraft(); Close(); }, Danger: true),
        }, more));

        var form = new StackPanel { Margin = new Thickness(20, 0, 20, 8) };
        // From.
        var fromRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        fromRow.Children.Add(Label("From"));
        _fromText = Ui.Text("", 15, P.Text);
        var fromButton = new Border { Child = _fromText, Cursor = Store.Settings.Accounts.Count > 1 ? Cursors.Hand : null, Background = Brushes.Transparent, MinHeight = 40 };
        fromButton.MouseLeftButtonUp += (_, _) => PickAccount(fromButton);
        fromRow.Children.Add(fromButton);
        form.Children.Add(fromRow);
        _to = new AddressField(this, "To");
        _cc = new AddressField(this, "Cc");
        _bcc = new AddressField(this, "Bcc");
        form.Children.Add(_to);
        _ccRows.Children.Add(_cc);
        _ccRows.Children.Add(_bcc);
        form.Children.Add(_ccRows);
        var showCc = Ui.Text("Cc / Bcc", 13, P.AccentInk, FontWeights.SemiBold);
        showCc.Cursor = Cursors.Hand;
        showCc.Margin = new Thickness(64, 0, 0, 6);
        showCc.MouseLeftButtonUp += (_, _) => { _ccRows.Visibility = Visibility.Visible; showCc.Visibility = Visibility.Collapsed; };
        form.Children.Add(showCc);
        var subjectRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        subjectRow.Children.Add(Label("Subject"));
        subjectRow.Children.Add(_subject);
        form.Children.Add(subjectRow);
        form.Children.Add(_attachPanel);

        var bodyGrid = new Grid { Margin = new Thickness(20, 4, 20, 16) };
        bodyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bodyGrid.RowDefinitions.Add(new RowDefinition());
        bool plain = Store.Settings.PlainTextCompose;
        if (plain)
        {
            _plain = new TextBox
            {
                AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = P.Card, Foreground = P.Text, CaretBrush = P.Text, BorderThickness = new Thickness(0), Padding = new Thickness(14),
                FontFamily = Theme.UiFont, FontSize = Theme.Fs(15), SpellCheck = { IsEnabled = true },
            };
            AutomationProperties.SetName(_plain, "Message");
            _plain.TextChanged += (_, _) => _dirty = true;
            Grid.SetRow(_plain, 1);
            bodyGrid.Children.Add(_plain);
        }
        else
        {
            _rich = new RichTextBox
            {
                AcceptsTab = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = P.Card, Foreground = P.Text, CaretBrush = P.Text,
                BorderThickness = new Thickness(0), Padding = new Thickness(10), FontFamily = Theme.UiFont, FontSize = Theme.Fs(15), SpellCheck = { IsEnabled = true },
            };
            _rich.Document.PagePadding = new Thickness(4);
            _rich.Document.Blocks.Clear();
            AutomationProperties.SetName(_rich, "Message");
            _rich.TextChanged += (_, _) => _dirty = true;
            Grid.SetRow(_rich, 1);
            bodyGrid.Children.Add(FormatBar());
            bodyGrid.Children.Add(_rich);
        }
        var bodyFrame = new Border { CornerRadius = new CornerRadius(14), Background = P.Card, ClipToBounds = true };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(form);
        Grid.SetRow(bodyGrid, 1);
        layout.Children.Add(bodyGrid);
        Body.Children.Add(layout);
        _ = bodyFrame;

        // Drag files in to attach them.
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files) AddFile(f); e.Handled = true; };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _ = Send(); }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _ = SaveDraft(true); }
        };
        Closing += OnClosing;
        UpdateFrom();
        Fill();
        _dirty = false;
        Loaded += (_, _) =>
        {
            if (_to.Text.Length == 0) _to.Box.Focus();
            else if (_plain is not null) { _plain.Focus(); _plain.CaretIndex = 0; }
            else if (_rich is not null) { _rich.Focus(); _rich.CaretPosition = _rich.Document.ContentStart; }
        };
    }

    TextBlock Label(string text)
    {
        var t = Ui.Text(text, 14, P.SubText);
        t.Width = 64;
        DockPanel.SetDock(t, Dock.Left);
        return t;
    }

    void UpdateFrom()
    {
        var a = _account;
        var (fromName, fromAddress) = MailSetup.From(a); // as the header goes out: no name, the address alone
        _fromText.Text = (fromName is not null ? $"{fromName} <{fromAddress}>" : fromAddress) + (Store.Settings.Accounts.Count > 1 ? "  ▾" : "");
        SetSubtitle(a.Name.Length > 0 ? a.Name : a.Email);
    }

    void PickAccount(FrameworkElement anchor)
    {
        if (Store.Settings.Accounts.Count < 2) return;
        ShowMenu(Store.Settings.Accounts.Select(a => new MenuItemSpec(a.Id == _account.Id ? Glyph.Check : "", a.Email, () =>
        {
            var old = _account;
            _account = a;
            ReplaceSignature(old.Signature, a.Signature);
            UpdateFrom();
        })).ToList(), anchor, "Send from");
    }

    // ───────── filling in a reply / forward / draft ─────────

    internal static string OriginalText(MimeMessage m)
    {
        if (m.TextBody is { } t) return t;
        var html = m.HtmlBody ?? "";
        html = Regex.Replace(html, @"<(script|style|head)[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<br\s*/?>|</(p|div|li|tr|h\d|blockquote)>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, "<[^>]+>", "");
        html = System.Net.WebUtility.HtmlDecode(html);
        return Regex.Replace(html, @"\n{3,}", "\n\n").Trim();
    }

    void Fill()
    {
        var a = _account;
        string sig = a.Signature.Trim().Length > 0 ? "\n\n-- \n" + a.Signature.Trim() : "";
        var o = _original;
        if (o is null || _mode == ComposeMode.New)
        {
            SetBody(sig, null, null);
            return;
        }
        var from = o.From.Mailboxes.FirstOrDefault();
        string fromText = from is null ? "" : string.IsNullOrEmpty(from.Name) ? from.Address : $"{from.Name} <{from.Address}>";
        switch (_mode)
        {
            case ComposeMode.Draft:
                _to.Text = string.Join(", ", o.To.Mailboxes.Select(Format));
                _cc.Text = string.Join(", ", o.Cc.Mailboxes.Select(Format));
                _bcc.Text = string.Join(", ", o.Bcc.Mailboxes.Select(Format));
                if (_cc.Text.Length + _bcc.Text.Length > 0) _ccRows.Visibility = Visibility.Visible;
                _subject.Text = o.Subject ?? "";
                _draftUid = _originalHeader?.Uid;
                SetBody(OriginalText(o), null, null);
                foreach (var att in o.Attachments) AddEntity(att);
                return;
            case ComposeMode.Reply:
            case ComposeMode.ReplyAll:
            {
                var replyTo = o.ReplyTo.Mailboxes.FirstOrDefault() ?? from;
                var mine = Store.Settings.Accounts.Select(x => x.Email);
                if (_mode == ComposeMode.ReplyAll)
                {
                    var (to, cc) = MailText.ReplyAll(replyTo is null ? "" : Format(replyTo), o.To.Mailboxes.Select(Format), o.Cc.Mailboxes.Select(Format), mine);
                    _to.Text = string.Join(", ", to);
                    _cc.Text = string.Join(", ", cc);
                    if (cc.Count > 0) _ccRows.Visibility = Visibility.Visible;
                }
                else _to.Text = replyTo is null ? "" : Format(replyTo);
                _subject.Text = MailText.ReplySubject(o.Subject);
                var attribution = MailText.Attribution(o.Date, from?.Name ?? "", from?.Address ?? "");
                SetBody(sig, attribution, OriginalText(o));
                return;
            }
            case ComposeMode.Forward:
            {
                _subject.Text = MailText.ForwardSubject(o.Subject);
                var head = MailText.ForwardHeader(fromText, string.Join(", ", o.To.Mailboxes.Select(Format)), string.Join(", ", o.Cc.Mailboxes.Select(Format)), o.Date, o.Subject ?? "");
                SetBody(sig, head.Trim('\n'), OriginalText(o), forward: true);
                foreach (var att in o.Attachments) AddEntity(att);
                return;
            }
        }
    }

    static string Format(MailboxAddress m) => string.IsNullOrEmpty(m.Name) ? m.Address : $"{m.Name} <{m.Address}>";

    /// <summary>The editor's starting text: your signature, then (for replies and forwards) the original.</summary>
    void SetBody(string top, string? attribution, string? quoted, bool forward = false)
    {
        if (_plain is not null)
        {
            var sb = new StringBuilder(top);
            if (attribution is not null && quoted is not null)
                sb.Append(forward ? "\n\n" + attribution + "\n\n" + quoted : MailText.QuotePlain(quoted, attribution));
            _plain.Text = sb.ToString();
            return;
        }
        var doc = _rich!.Document;
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph());
        foreach (var line in top.TrimStart('\n').Split('\n').Prepend(""))
            if (top.Length > 0) doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0) });
        if (attribution is not null && quoted is not null)
        {
            doc.Blocks.Add(new Paragraph());
            foreach (var line in attribution.Split('\n')) doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0) });
            var quote = new Section { BorderBrush = Theme.AccentBrush, BorderThickness = new Thickness(forward ? 0 : 3, 0, 0, 0), Padding = new Thickness(forward ? 0 : 10, 0, 0, 0), Foreground = P.SubText, Tag = forward ? "forward" : "quote" };
            foreach (var line in quoted.Replace("\r\n", "\n").Split('\n')) quote.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0) });
            doc.Blocks.Add(quote);
        }
    }

    void PrependBody(string text)
    {
        if (_plain is not null) { _plain.Text = text + _plain.Text; return; }
        var doc = _rich!.Document;
        var first = doc.Blocks.FirstBlock;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var p = new Paragraph(new Run(line)) { Margin = new Thickness(0) };
            if (first is null) doc.Blocks.Add(p); else doc.Blocks.InsertBefore(first, p);
        }
    }

    void ReplaceSignature(string oldSig, string newSig)
    {
        oldSig = oldSig.Trim();
        newSig = newSig.Trim();
        if (_plain is not null)
        {
            if (oldSig.Length > 0 && _plain.Text.Contains("-- \n" + oldSig)) _plain.Text = _plain.Text.Replace("-- \n" + oldSig, newSig.Length > 0 ? "-- \n" + newSig : "");
            else if (newSig.Length > 0 && oldSig.Length == 0) _plain.Text = "\n\n-- \n" + newSig + _plain.Text;
            return;
        }
        // Formatted text: swap the signature paragraph's lines when they're still there untouched.
        if (oldSig.Length == 0) return;
        var doc = _rich!.Document;
        var lines = oldSig.Split('\n');
        foreach (var p in doc.Blocks.OfType<Paragraph>().ToList())
        {
            if (new TextRange(p.ContentStart, p.ContentEnd).Text != lines[0]) continue;
            var block = (Block)p;
            var newLines = newSig.Split('\n');
            for (int i = 0; i < lines.Length && block is Paragraph para; i++)
            {
                var next = block.NextBlock;
                if (i < newLines.Length) { para.Inlines.Clear(); para.Inlines.Add(new Run(newLines[i])); }
                else doc.Blocks.Remove(block);
                if (next is null) break;
                block = next;
            }
            break;
        }
    }

    // ───────── formatting ─────────

    FrameworkElement FormatBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        void B(string glyph, string name, RoutedCommand? cmd, Action? act = null)
        {
            var b = IconButton(glyph, name, () => { if (cmd is not null) cmd.Execute(null, _rich); else act?.Invoke(); _rich!.Focus(); }, 40);
            b.Margin = new Thickness(0, 0, 4, 0);
            bar.Children.Add(b);
        }
        B("", "Bold (Ctrl+B)", EditingCommands.ToggleBold);
        B("", "Italic (Ctrl+I)", EditingCommands.ToggleItalic);
        B("", "Underline (Ctrl+U)", EditingCommands.ToggleUnderline);
        B("", "Bulleted list", EditingCommands.ToggleBullets);
        B("", "Numbered list", EditingCommands.ToggleNumbering);
        B("", "Link", null, () => _ = InsertLink());
        B("", "Clear formatting", null, () =>
        {
            var sel = _rich!.Selection;
            sel.ClearAllProperties();
        });
        Grid.SetRow(bar, 0);
        return bar;
    }

    async Task InsertLink()
    {
        var sel = _rich!.Selection;
        var url = await Sheets.Prompt("Add a link", "Web address", "https://");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto")) return;
        if (sel.IsEmpty) sel.Text = u.AbsoluteUri;
        try { new Hyperlink(sel.Start, sel.End) { NavigateUri = u }; } catch { }
        _dirty = true;
    }

    // ───────── attachments ─────────

    void AddFiles()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Multiselect = true, Title = "Attach files" };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames) AddFile(f);
    }

    internal void AddFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return;
            if (info.Length > 35L * 1024 * 1024) { Toast($"{info.Name} is too big to e-mail ({info.Length / 1024 / 1024} MB). Most servers accept up to 25 MB."); return; }
            AddAttachment(new Attachment(info.Name, info.Length, async () =>
            {
                var part = new MimePart(MimeTypes.GetMimeType(info.Name))
                {
                    Content = new MimeContent(new MemoryStream(await File.ReadAllBytesAsync(path))),
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                    ContentTransferEncoding = ContentEncoding.Base64,
                    FileName = info.Name,
                };
                return part;
            }));
        }
        catch (Exception ex) { Toast("Couldn't attach it: " + ex.Message); }
    }

    void AddEntity(MimeEntity e)
    {
        var name = MessageView.FileName(e);
        AddAttachment(new Attachment(name, 0, async () =>
        {
            var bytes = await MessageView.Bytes(e);
            return new MimePart(e is MessagePart ? "message/rfc822" : e.ContentType.MimeType)
            {
                Content = new MimeContent(new MemoryStream(bytes)),
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                ContentTransferEncoding = ContentEncoding.Base64,
                FileName = name,
            };
        }));
    }

    void AddAttachment(Attachment a)
    {
        _attachments.Add(a);
        _dirty = true;
        var b = new GlassButton("", a.Size > 0 ? $"{a.Name}  ·  {(a.Size < 1024 * 1024 ? $"{a.Size / 1024.0:0} KB" : $"{a.Size / 1024.0 / 1024.0:0.0} MB")}" : a.Name) { Margin = new Thickness(0, 0, 8, 6), MinHeight = 38, MaxWidth = 360 };
        b.ToolTip = "Tap to remove";
        b.Click += () => { _attachments.Remove(a); _attachPanel.Children.Remove(b); _dirty = true; };
        AutomationProperties.SetName(b, "Attachment " + a.Name + ". Tap to remove");
        _attachPanel.Children.Add(b);
    }

    // ───────── building and sending ─────────

    List<MailboxAddress>? Parse(AddressField f, List<string> bad)
    {
        var list = new List<MailboxAddress>();
        foreach (var part in MailText.SplitAddresses(f.Text))
        {
            if (MailboxAddress.TryParse(part, out var m) && MailText.IsValidAddress(m.Address)) list.Add(m);
            else bad.Add(part);
        }
        return list;
    }

    async Task<MimeMessage?> Build(bool forSending)
    {
        var bad = new List<string>();
        var to = Parse(_to, bad)!;
        var cc = Parse(_cc, bad)!;
        var bcc = Parse(_bcc, bad)!;
        if (forSending && bad.Count > 0) { Toast("Check this address: " + bad[0]); _to.Box.Focus(); return null; }
        if (forSending && to.Count + cc.Count + bcc.Count == 0) { Toast("Add someone to send it to"); _to.Box.Focus(); return null; }
        var a = _account;
        var m = new MimeMessage();
        var (fromName, fromAddress) = MailSetup.From(a); // no display name: the address alone
        m.From.Add(new MailboxAddress(fromName, fromAddress));
        m.To.AddRange(to);
        m.Cc.AddRange(cc);
        m.Bcc.AddRange(bcc);
        m.Subject = _subject.Text.Trim();
        m.Date = DateTimeOffset.Now;
        if (_original is not null && _mode is ComposeMode.Reply or ComposeMode.ReplyAll && _original.MessageId is { } id)
        {
            m.InReplyTo = id;
            foreach (var r in _original.References) m.References.Add(r);
            m.References.Add(id);
        }
        var builder = new BodyBuilder();
        if (_plain is not null) builder.TextBody = _plain.Text;
        else
        {
            var (html, text) = RichToHtml(_rich!.Document);
            builder.TextBody = text;
            builder.HtmlBody = "<!doctype html><html><head><meta charset=\"utf-8\"></head><body style=\"font-family:Segoe UI,Helvetica,Arial,sans-serif;font-size:15px\">" + html + "</body></html>";
        }
        foreach (var att in _attachments) builder.Attachments.Add(await att.Make());
        m.Body = builder.ToMessageBody();
        return m;
    }

    async Task Send()
    {
        if (_sending) return;
        if (_subject.Text.Trim().Length == 0 && !await Sheets.Confirm("Send without a subject?", "This message has no subject line.", "Send")) return;
        var m = await Build(true);
        if (m is null) return;
        _sending = true;
        if (_send is not null) _send.IsEnabled = false;
        SetSubtitle("Sending…");
        try
        {
            var client = MailService.Instance.For(_account);
            await client.Send(m);
            if (_draftUid is { } d) { try { await client.DeleteDraft(d); } catch (Exception ex) { Log.Info("Delete draft: " + ex.Message); } }
            if (_originalHeader is { } h && _mode is ComposeMode.Reply or ComposeMode.ReplyAll && Store.Settings.Accounts.FirstOrDefault(x => x.Id == h.AccountId) is { } oa)
            {
                h.Answered = true;
                try { await MailService.Instance.For(oa).SetFlags(new[] { h }, MessageFlags.Answered, true); } catch { }
            }
            Sent?.Invoke(m.Subject);
            _closingConfirmed = true;
            Close();
        }
        catch (Exception ex)
        {
            _sending = false;
            if (_send is not null) _send.IsEnabled = true;
            SetSubtitle(_account.Email);
            await Sheets.Confirm("Couldn't send", MailService.Friendly(ex) + " The message is still here: try again, or save it as a draft.", "OK");
        }
    }

    async Task<bool> SaveDraft(bool notify)
    {
        try
        {
            var m = await Build(false);
            if (m is null) return false;
            SetSubtitle("Saving draft…");
            var uid = await MailService.Instance.For(_account).SaveDraft(m, _draftUid);
            _draftUid = uid;
            _dirty = false;
            if (notify) Toast("Draft saved");
            return true;
        }
        catch (Exception ex) { Toast("Couldn't save the draft: " + MailService.Friendly(ex)); return false; }
        finally { SetSubtitle(_account.Name.Length > 0 ? _account.Name : _account.Email); }
    }

    async Task DiscardDraft()
    {
        if (_draftUid is { } d) try { await MailService.Instance.For(_account).DeleteDraft(d); } catch { }
    }

    async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closingConfirmed || !_dirty || _sending) return;
        e.Cancel = true;
        int choice = await Sheets.Pick("Keep this message?", new List<(string, string)> { ("", "Save draft"), (Glyph.Delete, "Delete draft"), (Glyph.Edit, "Keep writing") });
        if (choice == 0) { if (await SaveDraft(false)) { _closingConfirmed = true; Close(); } }
        else if (choice == 1) { _closingConfirmed = true; await DiscardDraft(); Close(); }
    }

    /// <summary>The editor's content as HTML (paragraphs, bold/italic/underline, lists, links, quotes) and as plain text.</summary>
    static (string html, string text) RichToHtml(FlowDocument doc)
    {
        var html = new StringBuilder();
        var text = new StringBuilder();
        foreach (var b in doc.Blocks) WriteBlock(b, html, text, "");
        return (html.ToString(), text.ToString().TrimEnd() + "\n");
    }

    static void WriteBlock(Block b, StringBuilder html, StringBuilder text, string quote)
    {
        switch (b)
        {
            case Paragraph p:
                var inner = new StringBuilder();
                foreach (var i in p.Inlines) WriteInline(i, inner, FontWeights.Normal, FontStyles.Normal, false);
                html.Append("<div>").Append(inner.Length == 0 ? "<br>" : inner.ToString()).Append("</div>");
                text.Append(quote).Append(new TextRange(p.ContentStart, p.ContentEnd).Text).Append('\n');
                break;
            case List l:
                html.Append(l.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin or TextMarkerStyle.UpperLatin or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman ? "<ol>" : "<ul>");
                int n = 1;
                foreach (var item in l.ListItems)
                {
                    html.Append("<li>");
                    var marker = l.MarkerStyle == TextMarkerStyle.Decimal ? $"{n++}. " : "• ";
                    bool first = true;
                    foreach (var ib in item.Blocks)
                    {
                        if (ib is Paragraph ip)
                        {
                            foreach (var i in ip.Inlines) WriteInline(i, html, FontWeights.Normal, FontStyles.Normal, false);
                            text.Append(quote).Append(first ? marker : "  ").Append(new TextRange(ip.ContentStart, ip.ContentEnd).Text).Append('\n');
                        }
                        else WriteBlock(ib, html, text, quote);
                        first = false;
                    }
                    html.Append("</li>");
                }
                html.Append(l.MarkerStyle == TextMarkerStyle.Decimal ? "</ol>" : "</ul>");
                break;
            case Section s:
                bool isQuote = Equals(s.Tag, "quote");
                if (isQuote) html.Append("<blockquote type=\"cite\" style=\"margin:0 0 0 .8ex;border-left:2px solid #ccc;padding-left:1ex;color:#555\">");
                foreach (var sb in s.Blocks) WriteBlock(sb, html, text, isQuote ? quote + "> " : quote);
                if (isQuote) html.Append("</blockquote>");
                break;
            default:
                var t = new TextRange(b.ContentStart, b.ContentEnd).Text;
                html.Append("<div>").Append(HtmlText.Escape(t)).Append("</div>");
                text.Append(quote).Append(t).Append('\n');
                break;
        }
    }

    static void WriteInline(Inline i, StringBuilder html, FontWeight parentWeight, FontStyle parentStyle, bool parentUnderline)
    {
        bool bold = i.FontWeight >= FontWeights.SemiBold && parentWeight < FontWeights.SemiBold;
        bool italic = i.FontStyle == FontStyles.Italic && parentStyle != FontStyles.Italic;
        bool underline = !parentUnderline && i.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true && i is not Hyperlink;
        if (bold) html.Append("<b>");
        if (italic) html.Append("<i>");
        if (underline) html.Append("<u>");
        switch (i)
        {
            case Run r: html.Append(HtmlText.Escape(r.Text)); break;
            case LineBreak: html.Append("<br>"); break;
            case Hyperlink h:
                var url = h.NavigateUri?.AbsoluteUri;
                if (url is not null) html.Append("<a href=\"").Append(HtmlText.Escape(url)).Append("\">");
                foreach (var c in h.Inlines) WriteInline(c, html, i.FontWeight, i.FontStyle, true);
                if (url is not null) html.Append("</a>");
                break;
            case Span s:
                foreach (var c in s.Inlines) WriteInline(c, html, i.FontWeight, i.FontStyle, parentUnderline || underline);
                break;
            case InlineUIContainer: break;
        }
        if (underline) html.Append("</u>");
        if (italic) html.Append("</i>");
        if (bold) html.Append("</b>");
    }

    // ───────── address field with suggestions ─────────

    /// <summary>A "To:" line: type names or addresses separated by commas; suggestions from people you've written to pop up below.</summary>
    sealed class AddressField : DockPanel
    {
        public TextBox Box { get; }
        readonly Popup _popup;
        readonly StackPanel _list = new();
        int _sel = -1;
        List<AddressBook.Entry> _items = new();

        public string Text { get => Box.Text; set => Box.Text = value; }

        public AddressField(ComposeWindow w, string label)
        {
            Margin = new Thickness(0, 0, 0, 4);
            Children.Add(w.Label(label));
            var field = new GlassTextBox(label == "To" ? "Name or address" : "", "", 15);
            Box = field.Box;
            AutomationProperties.SetName(Box, label);
            Children.Add(field);
            Box.TextChanged += (_, _) => { w._dirty = true; Suggest(); };
            Box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => { if (!_list.IsKeyboardFocusWithin) _popup!.IsOpen = false; });
            var card = new Border { Background = Theme.Surface, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(6), Child = _list, MinWidth = 320 };
            _popup = new Popup { PlacementTarget = field, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = card };
            Box.PreviewKeyDown += (_, e) =>
            {
                if (!_popup.IsOpen || _items.Count == 0) return;
                if (e.Key == Key.Down) { _sel = (_sel + 1) % _items.Count; Highlight(); e.Handled = true; }
                else if (e.Key == Key.Up) { _sel = (_sel - 1 + _items.Count) % _items.Count; Highlight(); e.Handled = true; }
                else if (e.Key is Key.Enter or Key.Tab && _sel >= 0) { Accept(_items[_sel]); e.Handled = true; }
                else if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; }
            };
        }

        string Current()
        {
            var t = Box.Text;
            int cut = Math.Max(t.LastIndexOf(','), t.LastIndexOf(';'));
            return t[(cut + 1)..].Trim();
        }

        void Suggest()
        {
            var typed = Current();
            _items = typed.Length < 1 ? new() : MailStore.Shared.Addresses.Suggest(typed);
            _list.Children.Clear();
            _sel = _items.Count > 0 ? 0 : -1;
            foreach (var e in _items)
            {
                var row = new GlassButton(null, e.ToString()) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 2), MinHeight = 44 };
                row.SetRest(Brushes.Transparent);
                row.Click += () => Accept(e);
                _list.Children.Add(row);
            }
            Highlight();
            _popup.IsOpen = _items.Count > 0 && Box.IsKeyboardFocused;
        }

        void Highlight()
        {
            for (int i = 0; i < _list.Children.Count; i++) ((GlassButton)_list.Children[i]).SetAccent(i == _sel);
        }

        void Accept(AddressBook.Entry e)
        {
            var t = Box.Text;
            int cut = Math.Max(t.LastIndexOf(','), t.LastIndexOf(';'));
            Box.Text = (cut >= 0 ? t[..(cut + 1)] + " " : "") + e + ", ";
            Box.CaretIndex = Box.Text.Length;
            _popup.IsOpen = false;
            Box.Focus();
        }
    }
}
