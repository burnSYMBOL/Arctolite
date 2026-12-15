using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.AI.Tools;
using Arctolite.Core.Apps.Center;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Share edit codes, encrypted with Windows (DPAPI, "current user" scope): only your Windows account on this PC can
/// read them. One small file per address in the Secrets folder of Arctolite's data folder; never in settings files.
/// </summary>
internal static class ShareSecrets
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Arctolite.CenterShare.v1");
    static string Dir => Path.Combine(Storage.DataDir, "Secrets");
    static string FileFor(string service, string slug) => Path.Combine(Dir, $"share-{service}-{slug.Trim().ToLowerInvariant()}.bin");

    /// <summary>The edit code for this address, or null. Disk and DPAPI: call off the UI thread.</summary>
    public static string? Load(string service, string slug)
    {
        try
        {
            var path = FileFor(service, slug);
            if (!File.Exists(path)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception ex) { Log.Warn("Share edit code: " + ex.Message); return null; }
    }

    public static void Save(string service, string slug, string code)
    {
        Directory.CreateDirectory(Dir);
        var plain = Encoding.UTF8.GetBytes(code);
        try
        {
            var path = FileFor(service, slug);
            File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
            File.Move(path + ".tmp", path, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}

/// <summary>
/// Arctolite Center's Share sheet: the clipboard's text (or typed text) goes to one fixed address of yours on
/// rentry.co, updated in place each time, so a bookmark on another computer (a Mac, a phone) always shows the latest.
/// Pastes are public to anyone who knows the address; the sheet says so before the first share.
/// </summary>
public sealed partial class GlassCenterWindow
{
    static PasteClient? _paste;
    static PasteClient Paste => _paste ??= new PasteClient(new HttpClient(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(8), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
        DefaultRequestHeaders = { { "User-Agent", "Arctolite/3.6 (Arctolite Center Share; Windows)" } },
    });

    static string ShareSubtitle()
    {
        var slug = CenterExtrasStore.S.Share.Slug;
        return slug.Length == 0 ? "Clipboard to a link" : "rentry.co/" + slug;
    }

    bool _sharing;

    void ShareSheet()
    {
        var s = CenterExtrasStore.S.Share;
        SheetHeader("Share text");
        var service = PasteServices.Get(s.Service) is { Supported: true } sv ? sv : PasteServices.Get(PasteServices.Rentry)!;

        if (!s.Agreed)
        {
            var intro = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
            intro.Children.Add(Ui.Text("Send text to your own page on rentry.co, then open it on your Mac or phone. Each share updates the same address, so a bookmark there always shows the latest.", 13, Theme.Text, wrap: true));
            var warn = Ui.Text("Anyone who knows or guesses the address can read what you share. Don't share passwords or anything private. The page stays until you delete it on rentry.co.", 13, Theme.SubText, wrap: true);
            warn.Margin = new Thickness(0, 8, 0, 12);
            intro.Children.Add(warn);
            var ok = new GlassButton(Glyph.Check, "I understand, set it up", accent: true, glyphSize: 13) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left };
            ok.Click += () =>
            {
                CenterExtrasStore.Update(x =>
                {
                    x.Share.Agreed = true;
                    if (x.Share.Slug.Length == 0) x.Share.Slug = PasteShareText.SuggestSlug(Environment.MachineName);
                });
                Rebuild();
            };
            intro.Children.Add(ok);
            _body.Children.Add(intro);
            return;
        }

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };

        // Address
        var addr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var host = Ui.Text(service.Host + "/", 14, Theme.SubText);
        host.VerticalAlignment = VerticalAlignment.Center;
        host.Margin = new Thickness(2, 0, 6, 0);
        DockPanel.SetDock(host, Dock.Left);
        addr.Children.Add(host);
        var slugBox = new GlassTextBox("your-address", s.Slug.Length > 0 ? s.Slug : PasteShareText.SuggestSlug(Environment.MachineName));
        AutomationProperties.SetName(slugBox.Box, "Address on " + service.Host);
        addr.Children.Add(slugBox);
        page.Children.Add(addr);

        // Text
        var textBox = new GlassTextBox("Text to share (the clipboard's text is put here)");
        textBox.Box.AcceptsReturn = true;
        textBox.Box.TextWrapping = TextWrapping.Wrap;
        textBox.Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        textBox.Box.VerticalContentAlignment = VerticalAlignment.Top;
        textBox.Box.MinHeight = 96;
        textBox.Box.MaxHeight = 150;
        AutomationProperties.SetName(textBox.Box, "Text to share");
        textBox.Text = ClipboardText() ?? "";
        page.Children.Add(textBox);

        var status = Ui.Text("", 12, Theme.SubText, wrap: true);
        status.Margin = new Thickness(2, 6, 0, 0);
        status.Visibility = Visibility.Collapsed;
        void Say(string t) { status.Text = t; status.Visibility = t.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }

        // Buttons
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var paste = new GlassButton("", "Paste", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 6) };
        paste.Click += () => { if (ClipboardText() is { } t) textBox.Text = t; else Say("There's no text on the clipboard."); };
        buttons.Children.Add(paste);
        var exact = new GlassButton(s.Exact ? Glyph.Check : "", "Keep exact text", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 6) };
        exact.ToolTip = "On: shown as a code block, exactly as sent (easy to copy). Off: shown as Markdown.";
        AutomationProperties.SetItemStatus(exact, s.Exact ? "On" : "Off");
        exact.Click += () =>
        {
            bool on = !CenterExtrasStore.S.Share.Exact;
            CenterExtrasStore.Update(x => x.Share.Exact = on);
            exact.GlyphText = on ? Glyph.Check : "";
            AutomationProperties.SetItemStatus(exact, on ? "On" : "Off");
        };
        buttons.Children.Add(exact);
        var send = new GlassButton("", "Share", accent: true, glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 6) };
        buttons.Children.Add(send);
        page.Children.Add(buttons);
        page.Children.Add(status);

        // Result: the link, its QR code, copy and open
        var result = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        var qr = new Image { Width = 112, Height = 112 };
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.NearestNeighbor);
        AutomationProperties.SetName(qr, "QR code for the link");
        // White behind the code in every look, so phones can scan it.
        var qrCard = new Border { Child = qr, Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(qrCard, Dock.Left);
        result.Children.Add(qrCard);
        var linkSide = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var link = Ui.Text("", 14, Theme.Text, FontWeights.SemiBold, wrap: true);
        linkSide.Children.Add(link);
        var linkButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var copy = new GlassButton(Glyph.Copy, "Copy link", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
        var open = new GlassButton(Glyph.Globe, "Open", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
        linkButtons.Children.Add(copy);
        linkButtons.Children.Add(open);
        linkSide.Children.Add(linkButtons);
        result.Children.Add(linkSide);
        page.Children.Add(result);
        string current = "";
        void ShowLink(string url)
        {
            current = url;
            link.Text = url.Replace("https://", "");
            result.Visibility = Visibility.Visible;
            _ = ShowQr(qr, url);
        }
        copy.Click += () => { try { Clipboard.SetText(current); Say("Link copied."); } catch { Say("The clipboard is busy. Try again."); } };
        open.Click += () => { if (current.Length > 0) { Close(animate: false); OpenUri(current); } };
        if (s.LastUrl is { Length: > 0 } last && s.Slug.Length > 0 && last.EndsWith("/" + s.Slug, StringComparison.OrdinalIgnoreCase)) ShowLink(last);

        send.Click += async () =>
        {
            if (_sharing) return;
            var slug = slugBox.Text.Trim();
            if (PasteShareText.SlugProblem(slug) is { } bad) { Say(bad); return; }
            var text = textBox.Text;
            if (string.IsNullOrWhiteSpace(text)) { Say("Type or paste some text first."); return; }
            _sharing = true;
            send.Text = "Sharing…";
            Say("");
            try
            {
                if (!string.Equals(slug, CenterExtrasStore.S.Share.Slug, StringComparison.Ordinal)) CenterExtrasStore.Update(x => x.Share.Slug = slug);
                var code = await Task.Run(() => ShareSecrets.Load(service.Id, slug));
                var outcome = await Paste.ShareAsync(slug, code, PasteShareText.Body(text, CenterExtrasStore.S.Share.Exact));
                if (outcome.EditCode is { } c && c != code) await Task.Run(() => ShareSecrets.Save(service.Id, slug, c));
                var r = outcome.Result;
                if (r.Ok && r.Url is { } url)
                {
                    CenterExtrasStore.Update(x => { x.Share.LastUrl = url; x.Share.LastSharedUtc = DateTime.UtcNow; });
                    ShowLink(url);
                    Say(outcome.Created ? "Shared. Bookmark this address on your other computer: each share updates it." : "Updated. Refresh the page on your other computer.");
                }
                else
                {
                    Say(r.Message);
                    if (r.CaptchaUrl is { } captcha) { current = captcha; link.Text = "Unlock: " + captcha.Replace("https://", ""); result.Visibility = Visibility.Visible; _ = ShowQr(qr, captcha); }
                }
            }
            catch (Exception ex) { Log.Warn("Share: " + ex.Message); Say("That didn't work: " + ex.Message); }
            finally { _sharing = false; send.Text = "Share"; }
        };

        // Edit code: copy it (to edit the page elsewhere) or enter one (the address is yours from another PC).
        var more = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var codeRow = new WrapPanel();
        var copyCode = new GlassButton("", "Copy edit code", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
        copyCode.ToolTip = "The code that lets you edit or delete the page on rentry.co (kept encrypted on this PC)";
        copyCode.Click += async () =>
        {
            var slug = slugBox.Text.Trim();
            var code = await Task.Run(() => ShareSecrets.Load(service.Id, slug));
            if (code is null) { Say("There's no edit code for this address yet: one is made with the first share."); return; }
            try { Clipboard.SetText(code); Say("Edit code copied. Keep it private."); } catch { Say("The clipboard is busy. Try again."); }
        };
        codeRow.Children.Add(copyCode);
        var own = new GlassButton(Glyph.Edit, "Use my own edit code…", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
        codeRow.Children.Add(own);
        more.Children.Add(codeRow);
        var ownRow = new DockPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
        var save = new GlassButton(Glyph.Check, "Save", accent: true, glyphSize: 13) { MinHeight = 40, Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(save, Dock.Right);
        ownRow.Children.Add(save);
        var codeBox = new GlassTextBox("Edit code for this address");
        AutomationProperties.SetName(codeBox.Box, "Edit code");
        ownRow.Children.Add(codeBox);
        more.Children.Add(ownRow);
        own.Click += () => ownRow.Visibility = ownRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        save.Click += async () =>
        {
            var slug = slugBox.Text.Trim();
            var code = codeBox.Text.Trim();
            if (PasteShareText.SlugProblem(slug) is { } bad) { Say(bad); return; }
            if (code.Length < 8) { Say("That edit code is too short."); return; }
            try { await Task.Run(() => ShareSecrets.Save(service.Id, slug, code)); }
            catch (Exception ex) { Say("Couldn't save it: " + ex.Message); return; }
            codeBox.Text = "";
            ownRow.Visibility = Visibility.Collapsed;
            Say("Saved (encrypted on this PC). The next share updates " + service.Host + "/" + slug + ".");
        };
        var others = string.Join(", ", PasteServices.All.Where(x => !x.Supported).Select(x => x.Name));
        var note = Ui.Text($"Uses {service.Name}'s public API. {others} offer no way for apps to make a page at your own address, so they aren't used.", 11, Theme.SubText, wrap: true);
        note.Margin = new Thickness(2, 6, 0, 0);
        more.Children.Add(note);
        page.Children.Add(more);

        _body.Children.Add(Scroller(page, 520));
    }

    static string? ClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (Exception ex) { Log.Info("Share clipboard: " + ex.Message); return null; }
    }

    static async Task ShowQr(Image into, string url)
    {
        var bmp = await Task.Run(() =>
        {
            try
            {
                if (QrTool.Make(url, out _) is not { } png) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = new MemoryStream(png);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch (Exception ex) { Log.Info("Share QR: " + ex.Message); return null; }
        });
        into.Source = bmp;
    }
}
