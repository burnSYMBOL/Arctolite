using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI.Apps.News;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// One message on screen: subject, the conversation's other messages, sender and recipients, a privacy banner when
/// pictures from the internet were blocked, attachments, and the body (cleaned HTML in Edge's engine with scripts
/// off; plain-text mail is laid out readably).
/// </summary>
sealed class MessageView : Grid
{
    readonly AppWindow _w;
    readonly MailStore _store = MailStore.Shared;
    public HtmlView Html { get; }
    readonly StackPanel _head = new() { Margin = new Thickness(24, 6, 24, 10) };
    readonly ScrollViewer _headScroll;
    readonly Border _banner = new() { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 8, 8, 8), Margin = new Thickness(0, 10, 0, 0) };
    MimeMessage? _msg;
    MailHeader? _header;
    IReadOnlyList<MailHeader>? _thread;
    int _showGen;
    /// <summary>3.19.1: messages whose "Show original colours" / "Dark colours" toggle was used (this window, this session).</summary>
    readonly HashSet<string> _flipped = new(StringComparer.Ordinal);

    /// <summary>A mailto: link was tapped.</summary>
    public event Action<string>? MailtoClicked;
    /// <summary>Another message of the conversation was picked.</summary>
    public event Action<MailHeader>? ThreadMessagePicked;

    public MimeMessage? Message => _msg;
    /// <summary>3.19.1: the open HTML message is shown recoloured to the dark theme.</summary>
    public bool ShowingDark { get; private set; }
    public MailHeader? Header => _header;

    public MessageView(AppWindow w)
    {
        _w = w;
        Html = new HtmlView(AppHost.DataDir(MailApp.Info));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        _headScroll = new ScrollViewer { Content = _head, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = 360 };
        Children.Add(_headScroll);
        Grid.SetRow(Html, 1);
        Children.Add(Html);
        Html.LinkClicked += url =>
        {
            if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) MailtoClicked?.Invoke(url);
            else WebLinks.Open(url);
        };
        Html.RemoteBlocked += () => Dispatcher.BeginInvoke(() => _banner.Visibility = Visibility.Visible);
        Html.PartProvider = Part;
        SizeChanged += (_, e) => _headScroll.MaxHeight = Math.Max(160, e.NewSize.Height * 0.45);
    }

    (byte[] data, string type)? Part(string cid)
    {
        var m = _msg;
        if (m is null) return null;
        cid = cid.Trim('<', '>');
        foreach (var part in m.BodyParts.OfType<MimePart>())
        {
            if (part.ContentId is null || !string.Equals(part.ContentId.Trim('<', '>'), cid, StringComparison.OrdinalIgnoreCase)) continue;
            using var ms = new MemoryStream();
            part.Content?.DecodeTo(ms);
            return (ms.ToArray(), part.ContentType.MimeType);
        }
        return null;
    }

    public void Clear()
    {
        _showGen++;
        _msg = null;
        _header = null;
        _thread = null;
        _head.Children.Clear();
        Html.Clear();
    }

    /// <summary>Shows a message. <paramref name="thread"/> lists the conversation (oldest first) when there's more than one.</summary>
    public async Task Show(MimeMessage msg, MailHeader? header, IReadOnlyList<MailHeader>? thread)
    {
        int gen = ++_showGen;
        _msg = msg;
        _header = header;
        _thread = thread;
        var P = _w.P;
        Background = P.Pane;
        _head.Children.Clear();

        var subject = Ui.Text(string.IsNullOrWhiteSpace(msg.Subject) ? "(no subject)" : msg.Subject, 22, P.Text, FontWeights.Bold, wrap: true);
        subject.FontFamily = Theme.DisplayFont;
        _head.Children.Add(subject);

        if (thread is { Count: > 1 })
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var t in thread)
            {
                bool current = header is not null && t.Key == header.Key;
                var b = new GlassButton(null, $"{(t.FromName.Length > 0 ? t.FromName : t.FromAddress)} · {MailText.ListDate(t.Date, DateTime.Now)}") { Margin = new Thickness(0, 0, 6, 6), MinHeight = 36 };
                if (current) b.SetAccent(true);
                b.Click += () => ThreadMessagePicked?.Invoke(t);
                AutomationProperties.SetName(b, $"Message from {t.Sender}, {t.Date.LocalDateTime:g}");
                chips.Children.Add(b);
            }
            _head.Children.Add(chips);
        }

        // Sender line with a round initial, recipients and date.
        var from = msg.From.Mailboxes.FirstOrDefault();
        var row = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(Avatar(from?.Name, from?.Address ?? "?", 40));
        var who = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(Ui.Text(from is null ? "(unknown sender)" : string.IsNullOrEmpty(from.Name) ? from.Address : from.Name, 16, P.Text, FontWeights.SemiBold));
        var addr = Ui.Text(from?.Address ?? "", 13, P.SubText);
        who.Children.Add(addr);
        string Names(InternetAddressList list) => string.Join(", ", list.Mailboxes.Select(m => string.IsNullOrEmpty(m.Name) ? m.Address : $"{m.Name} <{m.Address}>"));
        var to = Ui.Text("To: " + Names(msg.To) + (msg.Cc.Count > 0 ? "   Cc: " + Names(msg.Cc) : ""), 13, P.SubText, wrap: true);
        to.MaxHeight = 60;
        to.TextTrimming = TextTrimming.CharacterEllipsis;
        who.Children.Add(to);
        Grid.SetColumn(who, 1);
        row.Children.Add(who);
        var date = Ui.Text(msg.Date.LocalDateTime.ToString("d MMM yyyy, HH:mm"), 13, P.SubText);
        date.HorizontalAlignment = HorizontalAlignment.Right;
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(date);
        // 3.19.1: dark email backgrounds. In a dark look an HTML message is recoloured to the theme (Mail settings ›
        // Dark email backgrounds); this per-message toggle shows the sender's own colours when that looks wrong.
        string flipKey = FlipKey(msg, header);
        bool isHtml = msg.HtmlBody is not null;
        bool dark = isHtml && MailDarkMode.Applies(_store.Settings.DarkBodies, P.IsLight, _flipped.Contains(flipKey));
        ShowingDark = dark;
        if (isHtml && !P.IsLight)
        {
            var colours = new GlassButton("\uE790", dark ? "Original colours" : "Dark colours", glyphSize: 14) { MinHeight = 40, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            colours.ToolTip = dark ? "Show this email in the sender's own colours" : "Show this email on the dark background";
            AutomationProperties.SetName(colours, dark ? "Show original colours" : "Show dark colours");
            colours.Click += () => ToggleColours();
            right.Children.Add(colours);
        }
        Grid.SetColumn(right, 2);
        row.Children.Add(right);
        _head.Children.Add(row);

        // Attachments.
        var attachments = msg.Attachments.ToList();
        if (attachments.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            foreach (var a in attachments) wrap.Children.Add(AttachmentChip(a));
            _head.Children.Add(wrap);
        }

        // Pictures from the internet.
        var sender = (from?.Address ?? "").ToLowerInvariant();
        bool trusted = _store.Settings.LoadRemoteImages || _store.Settings.TrustedImageSenders.Contains(sender);
        Html.AllowRemote = trusted;
        BuildBanner(sender);
        _banner.Visibility = Visibility.Collapsed;
        _head.Children.Add(_banner);

        // Body. HTML mail keeps the sender's colours on a white page, or (dark looks, see above) is recoloured to the
        // theme; the cleaning and recolouring run off the UI thread (big newsletters).
        var recolor = dark ? new MailDarkMode(DarkPalette(P)) : null;
        var accent = new Arctolite.Core.Tints.Rgb(Theme.Accent.R, Theme.Accent.G, Theme.Accent.B);
        var html = msg.HtmlBody;
        var text = msg.TextBody;
        bool paper = html is not null && !dark;
        Html.SetBackground(paper ? Colors.White : P.Solid.Color);
        _headScroll.ScrollToTop();
        string body;
        bool recolored = recolor is not null;
        try
        {
            (body, recolored) = await Task.Run(() =>
            {
                if (html is null) return (PlainBody(text ?? ""), false);
                if (recolor is not null)
                {
                    try { return (HtmlView.MapCid(HtmlSanitizer.Clean(html, new SanitizeOptions { KeepStyles = true, KeepLayout = true, Recolor = recolor })), true); }
                    catch (Exception ex) { Log.Warn("Mail dark colours (showing the original): " + ex.Message); }
                }
                // The sender's own colours (also the fallback when recolouring failed).
                return (HtmlView.MapCid(HtmlSanitizer.Clean(html, SanitizeOptions.Mail)), false);
            });
        }
        catch (Exception ex) { Log.Warn("Mail body: " + ex.Message); body = PlainBody(text ?? ""); recolored = false; html = null; }
        if (gen != _showGen) return; // another message (or the same one again) is on its way
        if (recolor is not null && !recolored) { recolor = null; ShowingDark = false; } // recolouring failed: the original
        if (paper != (html is not null && recolor is null))
        {
            paper = !paper; // the original HTML on its white page, or plain text on the theme
            Html.SetBackground(paper ? Colors.White : P.Solid.Color);
        }
        var css = html is not null ? "body{padding:16px 20px 40px}" : "blockquote{margin:.6em 0}";
        if (recolor is not null) css += recolor.BaseCss(accent);
        await Html.ShowAsync(HtmlView.Document(body, P, 15.5, paper: paper, extraCss: css + MailLook.ScrollbarCss(P, paper)));
    }

    /// <summary>The window's palette as the colours an HTML message is recoloured to (OLED: black; Dark: its background).</summary>
    static MailDarkPalette DarkPalette(AppPalette p)
    {
        static Arctolite.Core.Tints.Rgb C(Color c) => new(c.R, c.G, c.B);
        return new MailDarkPalette(C(p.Solid.Color), C(p.Card.Color), C(p.Text.Color), C(Theme.Accent));
    }

    static string FlipKey(MimeMessage msg, MailHeader? header) => header?.Key ?? msg.MessageId ?? "";

    /// <summary>The reading pane's colours toggle: this message in the sender's colours / on the dark background.</summary>
    public void ToggleColours()
    {
        if (_msg is not { } m) return;
        var key = FlipKey(m, _header);
        if (!_flipped.Remove(key)) _flipped.Add(key);
        _ = Rerender();
    }

    /// <summary>Shows the open message again (theme, setting or colours toggle changed).</summary>
    public Task Rerender() => _msg is { } m ? Show(m, _header, _thread) : Task.CompletedTask;

    /// <summary>Whether the open message can switch colours (an HTML message in a dark look).</summary>
    public bool CanToggleColours => _msg?.HtmlBody is not null && !_w.P.IsLight;

    /// <summary>Plain text as HTML: links clickable, "&gt;" quoted lines as quote blocks.</summary>
    static string PlainBody(string text)
    {
        var sb = new System.Text.StringBuilder("<div style=\"white-space:pre-wrap\">");
        int depth = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            int d = 0;
            var line = raw;
            while (line.StartsWith('>')) { d++; line = line[1..].TrimStart(' '); }
            while (depth < d) { sb.Append("<blockquote>"); depth++; }
            while (depth > d) { sb.Append("</blockquote>"); depth--; }
            sb.Append(HtmlText.Linkify(HtmlText.Escape(line))).Append('\n');
        }
        while (depth-- > 0) sb.Append("</blockquote>");
        return sb.Append("</div>").ToString();
    }

    void BuildBanner(string sender)
    {
        var P = _w.P;
        _banner.Background = P.Card;
        var row = new DockPanel();
        var load = new GlassButton(null, "Load images") { MinHeight = 40, Margin = new Thickness(8, 0, 0, 0) };
        load.Click += () => { Html.AllowRemote = true; _banner.Visibility = Visibility.Collapsed; Html.Reload(); };
        var always = new GlassButton(null, "Always from this sender") { MinHeight = 40, Margin = new Thickness(8, 0, 0, 0) };
        always.Click += () =>
        {
            if (sender.Length > 0 && !_store.Settings.TrustedImageSenders.Contains(sender)) { _store.Settings.TrustedImageSenders.Add(sender); _store.SaveSettings(); }
            Html.AllowRemote = true;
            _banner.Visibility = Visibility.Collapsed;
            Html.Reload();
        };
        DockPanel.SetDock(always, Dock.Right);
        DockPanel.SetDock(load, Dock.Right);
        row.Children.Add(always);
        row.Children.Add(load);
        var t = Ui.Text("Pictures from the internet are blocked to protect your privacy (they can tell the sender you opened this).", 13, P.SubText, wrap: true);
        t.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(t);
        _banner.Child = row;
    }

    public static FrameworkElement Avatar(string? name, string address, double size)
    {
        var label = (name ?? "").Trim();
        if (label.Length == 0 || label.Contains('@')) label = address;
        var initials = string.Concat(label.Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        if (initials.Length == 0) initials = "?";
        int hue = (int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(address) % 360);
        var c = HslColor(hue, 0.45, 0.5);
        var b = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(HslColor(hue, 0.5, 0.62), c, 90),
        };
        var t = Ui.Text(initials, size * 0.38, Brushes.White, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        b.Child = t;
        return b;
    }

    static Color HslColor(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    // ───────── attachments ─────────

    public static string FileName(MimeEntity e) =>
        e is MessagePart mp ? Safe((mp.Message?.Subject is { Length: > 0 } s ? s : "message") + ".eml")
        : Safe(e.ContentDisposition?.FileName ?? e.ContentType.Name ?? "attachment");

    static string Safe(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name.Length > 120 ? name[..120] : name;
    }

    public static async Task<byte[]> Bytes(MimeEntity e)
    {
        using var ms = new MemoryStream();
        if (e is MessagePart mp && mp.Message is not null) await mp.Message.WriteToAsync(ms);
        else if (e is MimePart p && p.Content is not null) await p.Content.DecodeToAsync(ms);
        return ms.ToArray();
    }

    static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.0} MB",
    };

    static readonly Regex Risky = new(@"\.(exe|com|bat|cmd|scr|pif|msi|msp|msix|msixbundle|appx|appxbundle|appinstaller|appref-ms|js|jse|vbs|vbe|wsf|wsh|ps1|psm1|psd1|hta|jar|lnk|url|reg|cpl|dll|ocx|sys|iso|img|vhd|vhdx|chm|docm|dotm|xlsm|xltm|xlam|xll|pptm|potm|ppam|one|settingcontent-ms|library-ms|search-ms|scf|inf|gadget|application)$", RegexOptions.IgnoreCase);

    /// <summary>
    /// Writes an attachment to disk and marks it as downloaded from the internet (Mark of the Web, the
    /// Zone.Identifier stream), so Windows SmartScreen and Office Protected View treat it as untrusted.
    /// </summary>
    static async Task WriteMarked(string path, byte[] bytes)
    {
        await File.WriteAllBytesAsync(path, bytes);
        try { await File.WriteAllTextAsync(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); }
        catch (Exception ex) { Log.Info("Mark of the Web: " + ex.Message); } // e.g. FAT32/exFAT drives have no streams
    }

    FrameworkElement AttachmentChip(MimeEntity a)
    {
        var name = FileName(a);
        long size = 0;
        try { if (a is MimePart { Content: { } c } p) size = (c.Stream?.Length ?? 0) * (p.ContentTransferEncoding == ContentEncoding.Base64 ? 3 : 4) / 4; } catch { }
        var b = new GlassButton("", size > 0 ? $"{name}  ·  {SizeText(size)}" : name) { Margin = new Thickness(0, 0, 8, 8), MaxWidth = 380 };
        b.ToolTip = "Open (right-click to save)";
        b.Click += () => _ = OpenAttachment(a);
        b.MouseRightButtonUp += (_, e) => { e.Handled = true; _ = SaveAttachment(a); };
        AutomationProperties.SetName(b, "Attachment " + name);
        return b;
    }

    async Task OpenAttachment(MimeEntity a)
    {
        var name = FileName(a);
        if (Risky.IsMatch(name) && !await ((MailWindowBase)_w).Confirm("Open " + name + "?", "Programs and scripts sent by e-mail can harm your PC. Only open it if you trust the sender and expected this file.", "Open anyway", danger: true)) return;
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "ArctoliteMail", Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            await WriteMarked(path, await Bytes(a));
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { _w.Toast("Couldn't open it: " + ex.Message); }
    }

    public async Task SaveAttachment(MimeEntity a)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = FileName(a), Title = "Save attachment" };
        if (dlg.ShowDialog(_w) != true) return;
        try { await WriteMarked(dlg.FileName, await Bytes(a)); _w.Toast("Saved " + Path.GetFileName(dlg.FileName)); }
        catch (Exception ex) { _w.Toast("Couldn't save: " + ex.Message); }
    }

    public async Task SaveAll()
    {
        var m = _msg;
        if (m is null || !m.Attachments.Any()) return;
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Save attachments to" };
        if (dlg.ShowDialog(_w) != true) return;
        int n = 0;
        foreach (var a in m.Attachments)
        {
            try
            {
                var path = Path.Combine(dlg.FolderName, FileName(a));
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(dlg.FolderName, $"{Path.GetFileNameWithoutExtension(FileName(a))} ({i}){Path.GetExtension(FileName(a))}");
                await WriteMarked(path, await Bytes(a));
                n++;
            }
            catch (Exception ex) { Log.Warn("Save attachment: " + ex.Message); }
        }
        _w.Toast($"Saved {n} attachment{(n == 1 ? "" : "s")}");
    }
}

/// <summary>Mail windows that can ask questions in a sheet (shared by the main window and the .eml viewer).</summary>
abstract class MailWindowBase : AppWindow
{
    protected MailWindowBase(AppLook look, double w, double h) : base(MailApp.Info, look, w, h)
    {
        MailLook.UseModernScrollBars(this); // thin bars in this window's own colours (OLED black: black track, dim thumb)
    }

    /// <summary>A confirmation sheet (the message's page is swapped for a picture while it's open).</summary>
    public abstract Task<bool> Confirm(string title, string message, string ok, bool danger = false);
}

/// <summary>A single .eml file opened from disk (read only).</summary>
sealed class EmlWindow : MailWindowBase
{
    readonly MessageView _view;

    public EmlWindow(MimeMessage msg, string path) : base(MailApp.ParseLook(MailStore.Shared.Settings.Look), 900, 800)
    {
        TitleText.Text = "Message";
        SetSubtitle(Path.GetFileName(path));
        _view = new MessageView(this);
        Body.Children.Add(_view);
        AddAction("", "Reply", () => ComposeWindow.Open(ComposeMode.Reply, msg, null, this));
        AddAction("", "Forward", () => ComposeWindow.Open(ComposeMode.Forward, msg, null, this));
        AddAction("", "Print", () => _view.Html.Print());
        _view.MailtoClicked += url => ComposeWindow.OpenMailto(url, this);
        Sheets.AllClosed += () => _view.Html.Thaw();
        Closed += (_, _) => _view.Html.DisposeView();
        Loaded += async (_, _) => await _view.Show(msg, null, null);
    }

    public override async Task<bool> Confirm(string title, string message, string ok, bool danger = false)
    {
        await _view.Html.FreezeAsync();
        return await Sheets.Confirm(title, message, ok, danger);
    }
}
