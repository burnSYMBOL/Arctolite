using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.AI.Suite;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// Arctolite Browser's right-click menus (also touch and hold, and the keyboard's menu key / Shift+F10), Chrome's
/// commands in Arctolite's own glass menu: links (open in a new or private tab, copy, save, share, ask AI), images
/// (open, save, copy, copy address, search with Lens/Bing, translate the text in it), audio and video (play, mute,
/// loop, controls, picture in picture, save, open in Arctolite Player), selected text (copy, search, translate, read
/// aloud, ask AI), text boxes (undo, redo, cut, copy, paste, paste as plain text, select all, emoji, spelling) and the
/// page (back, forward, reload, save as, print, QR code, translate, view source, Inspect). The menu itself is built in
/// Core (<see cref="ContextMenuModel"/>). The engine's own commands run where they exist (they work in every frame,
/// and "Save … as" goes through the normal download path, so the downloads list shows it).
/// </summary>
public sealed partial class BrowserWindow
{
    /// <summary>One open right-click menu: the engine waits (deferral) until a command is chosen or the menu closes.</summary>
    sealed class CtxSession
    {
        public required Tab Tab;
        public required CoreWebView2 Core;
        public required CoreWebView2ContextMenuRequestedEventArgs Args;
        public required CoreWebView2Deferral Deferral;
        public required ContextMenuInput Input;
        public Rect Anchor = Rect.Empty;
        public bool Done, Submenu;

        /// <summary>Lets the engine go on: with one of its commands, or with none (Arctolite ran its own, or the menu was dismissed).</summary>
        public void Finish(int commandId = -1)
        {
            if (Done) return;
            Done = true;
            try { if (commandId >= 0) Args.SelectedCommandId = commandId; } catch (Exception ex) { Log.Info("Context menu command: " + ex.Message); }
            try { Deferral.Complete(); } catch (Exception ex) { Log.Info("Context menu: " + ex.Message); }
        }
    }

    CtxSession? _ctx;
    bool _ctxHooked;
    WindowsSpeaker? _ctxSpeaker;
    static readonly Lazy<HttpClient> CtxHttp = new(() =>
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        return h;
    });

    /// <summary>Hooks a tab's engine: its right-click menu, and Save page as… (Ctrl+S too) through Arctolite's file picker.</summary>
    void HookContextMenu(Tab t, CoreWebView2 core)
    {
        if (!_ctxHooked)
        {
            _ctxHooked = true;
            _menu.Closed += OnContextMenuClosed;
            Closed += (_, _) => { _ctx?.Finish(); try { _ctxSpeaker?.Dispose(); } catch { } };
        }
        core.ContextMenuRequested += (_, e) => OnContextMenuRequested(t, core, e);
        try { core.SaveAsUIShowing += (_, e) => OnSaveAsUIShowing(t, e); }
        catch (Exception ex) { Log.Info("Save as isn't in this WebView2 runtime: " + ex.Message); }
    }

    void OnContextMenuRequested(Tab t, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        CtxSession s;
        try
        {
            var target = e.ContextMenuTarget;
            var input = new ContextMenuInput
            {
                Kind = (ContextTargetKind)(int)target.Kind,
                LinkUri = target.HasLinkUri ? target.LinkUri : null,
                LinkText = target.HasLinkText ? target.LinkText : null,
                SourceUri = target.HasSourceUri ? target.SourceUri : null,
                SelectionText = target.HasSelection ? target.SelectionText : null,
                IsEditable = target.IsEditable,
                PageUri = target.PageUri ?? t.Url,
                FrameUri = target.FrameUri,
                IsMainFrame = target.IsRequestedForMainFrame,
                IsPrivate = t.Private,
                CanGoBack = core.CanGoBack,
                CanGoForward = core.CanGoForward,
                AIEnabled = SuiteLink.Available,
                ShowInspect = _s.DevTools, // 3.20: Inspect only with Developer tools on
                MultipleWindows = true, // 3.20: Ctrl+N windows (BrowserWindow.Features.cs)
                PageTranslated = Translator.IsTranslated(t.Url),
                TranslateToName = Translator.NameOf(Translator.Target(_s.TranslateTo)),
                Search = _s.Search,
                Speaking = _ctxSpeaker?.IsSpeaking == true,
                Defaults = ReadDefaults(e.MenuItems),
            };
            _ctx?.Finish();
            e.Handled = true; // Arctolite's menu instead of the engine's
            s = new CtxSession { Tab = t, Core = core, Args = e, Deferral = e.GetDeferral(), Input = input };
        }
        catch (Exception ex) { Log.Info("Context menu (the engine's own shows): " + ex.Message); return; }
        _ctx = s;
        var loc = e.Location;
        s.Anchor = CtxAnchor(t, new Point(loc.X, loc.Y));
        Dispatcher.BeginInvoke(() => _ = ShowContextMenu(s));
    }

    static List<DefaultMenuItem> ReadDefaults(IList<CoreWebView2ContextMenuItem> items)
    {
        var list = new List<DefaultMenuItem>(items.Count);
        foreach (var i in items)
        {
            try
            {
                list.Add(new DefaultMenuItem(i.Name ?? "", i.Label ?? "", i.CommandId, (DefaultItemKind)(int)i.Kind, i.IsEnabled, i.IsChecked,
                    i.Kind == CoreWebView2ContextMenuItemKind.Submenu ? ReadDefaults(i.Children) : null));
            }
            catch (Exception ex) { Log.Info("Context menu item: " + ex.Message); }
        }
        return list;
    }

    /// <summary>
    /// Where the menu opens: its corner at the pointer (or finger). The engine reports the place in the web view's
    /// pixels; the menu layer centres a menu on its anchor and opens it just below, so the anchor is shifted by half a
    /// menu's width.
    /// </summary>
    Rect CtxAnchor(Tab t, Point px)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(t.View);
            (double, double)? pointer = null;
            try { if (Arctolite.Platform.Native.GetCursorPos(out var cp)) { var v = t.View.PointFromScreen(new Point(cp.X, cp.Y)); pointer = (v.X, v.Y); } } catch { }
            var (x, y) = ContextMenuModel.MenuPoint(px.X, px.Y, dpi.DpiScaleX, dpi.DpiScaleY, pointer, t.View.ActualWidth, t.View.ActualHeight);
            var p = t.View.TranslatePoint(new Point(x, y), _root);
            double w = Math.Min(320 * Math.Max(1, Theme.FontScale * 0.9), Math.Max(200, _root.ActualWidth - 32));
            return new Rect(p.X + w / 2, p.Y - 8, 1, 1);
        }
        catch { return Rect.Empty; }
    }

    async Task ShowContextMenu(CtxSession s)
    {
        bool froze = false;
        try
        {
            var input = s.Input;
            if (input.Kind is ContextTargetKind.Audio or ContextTargetKind.Video)
                input = input with { Media = ContextMenuModel.ParseMediaState(await PageScript(s.Core, ContextMenuModel.MediaScript("state", input.SourceUri), false, 400)) };
            if (s.Done) return;
            var entries = ContextMenuModel.Build(input);
            if (entries.Count == 0) { s.Finish(); return; }
            await FreezeForMenu();
            froze = true;
            if (s.Done || _ctx != s) { Thaw(); return; }
            _menu.Show(null, Specs(s, entries), s.Anchor);
        }
        catch (Exception ex)
        {
            Log.Info("Context menu: " + ex.Message);
            s.Finish();
            if (froze) Thaw();
        }
    }

    /// <summary>The page is swapped for its picture while a menu shows (nothing can be drawn over a web view); never waits long for it.</summary>
    async Task FreezeForMenu()
    {
        var f = Freeze();
        if (await Task.WhenAny(f, Task.Delay(700)) != f && _cur is { } c) c.View.Visibility = Visibility.Hidden;
    }

    void OnContextMenuClosed()
    {
        var s = _ctx;
        if (s is null || s.Done) return;
        // After the chosen item's action (it runs just after the menu closes): dismissed without one, the engine goes on.
        Dispatcher.BeginInvoke(() =>
        {
            if (s.Done || s.Submenu) return;
            s.Finish();
        });
    }

    List<MenuItemSpec> Specs(CtxSession s, List<ContextMenuEntry> entries)
    {
        var specs = new List<MenuItemSpec>(entries.Count);
        foreach (var en in entries)
        {
            if (en.IsSeparator) { specs.Add(new MenuItemSpec("-", "-", null)); continue; }
            var glyph = en.Checked == true ? Glyph.Check : GlyphFor(en.Command);
            specs.Add(new MenuItemSpec(glyph, en.Label, () => RunContextCommand(s, en), en.Enabled));
        }
        return specs;
    }

    static string GlyphFor(ContextCommand c) => c switch
    {
        ContextCommand.OpenLinkInNewTab or ContextCommand.OpenImageInNewTab or ContextCommand.OpenMediaInNewTab or ContextCommand.OpenFrameInNewTab => Glyph.Add,
        ContextCommand.OpenLinkInNewWindow => Glyph.NewWindow,
        ContextCommand.OpenLinkInPrivateTab => Glyph.Hide,
        ContextCommand.CopyLinkAddress or ContextCommand.CopyImageAddress or ContextCommand.CopyMediaAddress => "",
        ContextCommand.CopyEmailAddress => "",
        ContextCommand.CopyLinkText or ContextCommand.Copy or ContextCommand.CopyImage => Glyph.Copy,
        ContextCommand.SaveLinkAs or ContextCommand.SaveImageAs or ContextCommand.SaveMediaAs => Glyph.Download,
        ContextCommand.SavePageAs => "",
        ContextCommand.ShareLink => "",
        ContextCommand.AskAIAboutLink or ContextCommand.AskAIAboutImage or ContextCommand.AskAIAboutSelection => Glyph.Smart,
        ContextCommand.SearchImage => "",
        ContextCommand.SearchSelection => Glyph.Search,
        ContextCommand.GoToSelection => Glyph.Globe,
        ContextCommand.TranslateImage or ContextCommand.TranslateSelection or ContextCommand.TranslatePage or ContextCommand.ShowOriginal => "",
        ContextCommand.Speak => Glyph.Volume,
        ContextCommand.StopSpeaking => "",
        ContextCommand.Undo => Glyph.Undo,
        ContextCommand.Redo => Glyph.Redo,
        ContextCommand.Cut => "",
        ContextCommand.Paste or ContextCommand.PasteAsPlainText => "",
        ContextCommand.SelectAll => "",
        ContextCommand.Emoji => "",
        ContextCommand.PlayPause => Glyph.Play,
        ContextCommand.Mute => Glyph.Mute,
        ContextCommand.Loop => "",
        ContextCommand.ShowControls => "",
        ContextCommand.PictureInPicture => "",
        ContextCommand.OpenInPlayer => Glyph.Play,
        ContextCommand.Back => Glyph.Back,
        ContextCommand.Forward => Glyph.Forward,
        ContextCommand.Reload => Glyph.Refresh,
        ContextCommand.Print => "",
        ContextCommand.QrCode => "",
        ContextCommand.ViewSource or ContextCommand.ViewFrameSource => Glyph.Code,
        ContextCommand.Inspect => "",
        ContextCommand.Submenu => Glyph.ChevronRight,
        _ => "",
    };

    void RunContextCommand(CtxSession s, ContextMenuEntry en)
    {
        if (en.Command == ContextCommand.Submenu) { s.Submenu = true; _ = ShowSubmenu(s, en); return; }
        if (en.RunsInEngine)
        {
            s.Finish(en.CommandId);
            FocusPage(s.Tab);
            return;
        }
        s.Finish();
        try { RunOwnCommand(s, en.Command); }
        catch (Exception ex) { Log.Info($"Context menu {en.Command}: " + ex.Message); Toast("That didn't work: " + ex.Message); }
    }

    async Task ShowSubmenu(CtxSession s, ContextMenuEntry en)
    {
        try
        {
            var items = ContextMenuModel.Submenu(en.Children ?? Array.Empty<DefaultMenuItem>());
            if (items.Count == 0) { s.Finish(); return; }
            await FreezeForMenu();
            if (s.Done) { Thaw(); return; }
            _menu.Show(en.Label, Specs(s, items), s.Anchor);
        }
        catch (Exception ex) { Log.Info("Context submenu: " + ex.Message); s.Finish(); Thaw(); }
        finally { s.Submenu = false; }
    }

    void FocusPage(Tab t) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { try { if (t == _cur) t.View.Focus(); } catch { } });

    // ───────── Arctolite's own commands ─────────

    void RunOwnCommand(CtxSession s, ContextCommand c)
    {
        var x = s.Input;
        var t = s.Tab;
        var core = s.Core;
        string link = x.LinkUri ?? "", src = x.SourceUri ?? "", sel = x.SelectionText ?? "";
        switch (c)
        {
            // links
            case ContextCommand.OpenLinkInNewTab: OpenFromMenu(s, link, activate: false); Toast("Opened in a new tab"); break;
            case ContextCommand.OpenLinkInNewWindow: if (s.Tab.Private || link.Length == 0) OpenFromMenu(s, link, activate: true); else OpenNewWindow(link); break; // ours, so the pop-up blocker never sees it
            case ContextCommand.OpenLinkInPrivateTab: NewTab(link, activate: true, isPrivate: true); break;
            case ContextCommand.CopyLinkAddress: CopyText(link, "Link address copied"); break;
            case ContextCommand.CopyEmailAddress: CopyText(ContextMenuModel.EmailOf(link) ?? link, "Email address copied"); break;
            case ContextCommand.CopyLinkText: CopyText(x.LinkText ?? "", "Link text copied"); break;
            case ContextCommand.SaveLinkAs: DownloadFromMenu(s, link); break;
            case ContextCommand.ShareLink: ShareLink(link, x.LinkText is { Length: > 0 } lt ? lt : t.Title); break;
            case ContextCommand.AskAIAboutLink: SuiteLink.AskAboutUrl(link); break;
            // images
            case ContextCommand.OpenImageInNewTab: OpenFromMenu(s, src, activate: false); Toast("Image opened in a new tab"); break;
            case ContextCommand.SaveImageAs: DownloadFromMenu(s, src); break;
            case ContextCommand.CopyImage: _ = CopyImageFromMenu(s); break;
            case ContextCommand.CopyImageAddress: CopyText(src, "Image address copied"); break;
            case ContextCommand.SearchImage: if (ContextMenuModel.ImageSearchUrl(x.Search, src) is { } lens) OpenFromMenu(s, lens, activate: true); break;
            case ContextCommand.TranslateImage: _ = ImageToApp(s, ai: false); break;
            case ContextCommand.AskAIAboutImage: _ = ImageToApp(s, ai: true); break;
            // selected text
            case ContextCommand.Copy:
                if (sel.Length > 0) CopyText(sel, null);
                else _ = core.ExecuteScriptAsync("document.execCommand('copy')");
                break;
            case ContextCommand.SearchSelection: OpenFromMenu(s, ContextMenuModel.SearchUrl(x.Search, sel.Trim()), activate: true); break;
            case ContextCommand.GoToSelection: if (ContextMenuModel.SelectionAsUrl(sel) is { } go) OpenFromMenu(s, go, activate: true); break;
            case ContextCommand.TranslateSelection: _ = TranslateSelection(sel); break;
            case ContextCommand.AskAIAboutSelection: SuiteLink.AskAboutText(sel, "Explain this."); break;
            case ContextCommand.Speak: SpeakText(sel); break;
            case ContextCommand.StopSpeaking: try { _ctxSpeaker?.Stop(); } catch { } break;
            // text boxes (when the engine didn't offer its own command)
            case ContextCommand.Undo: _ = EditCommand(s, "undo"); break;
            case ContextCommand.Redo: _ = EditCommand(s, "redo"); break;
            case ContextCommand.Cut: _ = EditCommand(s, "cut"); break;
            case ContextCommand.SelectAll: _ = EditCommand(s, "selectAll"); break;
            case ContextCommand.Paste:
            case ContextCommand.PasteAsPlainText: _ = PastePlain(s); break;
            // audio and video
            case ContextCommand.PlayPause: _ = MediaCommand(s, "play"); break;
            case ContextCommand.Mute: _ = MediaCommand(s, "mute"); break;
            case ContextCommand.Loop: _ = MediaCommand(s, "loop"); break;
            case ContextCommand.ShowControls: _ = MediaCommand(s, "controls"); break;
            case ContextCommand.PictureInPicture: _ = MediaCommand(s, "pip"); break;
            case ContextCommand.SaveMediaAs: DownloadFromMenu(s, src); break;
            case ContextCommand.CopyMediaAddress: CopyText(src, x.Kind == ContextTargetKind.Video ? "Video address copied" : "Audio address copied"); break;
            case ContextCommand.OpenMediaInNewTab: OpenFromMenu(s, src, activate: false); Toast("Opened in a new tab"); break;
            case ContextCommand.OpenInPlayer: SuiteLink.OpenApp("player", src); break;
            // the page
            case ContextCommand.Back: if (core.CanGoBack) core.GoBack(); break;
            case ContextCommand.Forward: if (core.CanGoForward) core.GoForward(); break;
            case ContextCommand.Reload: core.Reload(); break;
            case ContextCommand.SavePageAs: _ = SavePageAs(s); break;
            case ContextCommand.Print: core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); break;
            case ContextCommand.QrCode: _ = QrCodeSheet(x.PageUri, t.Title); break;
            case ContextCommand.TranslatePage: TranslatePage(); break;
            case ContextCommand.ShowOriginal: ShowOriginal(); break;
            case ContextCommand.ViewSource: if (ContextMenuModel.ViewSourceUrl(x.PageUri) is { } vs) OpenFromMenu(s, vs, activate: true); break;
            case ContextCommand.ViewFrameSource: if (ContextMenuModel.ViewSourceUrl(x.FrameUri) is { } fs) OpenFromMenu(s, fs, activate: true); break;
            case ContextCommand.OpenFrameInNewTab: OpenFromMenu(s, x.FrameUri ?? "", activate: false); Toast("Frame opened in a new tab"); break;
            case ContextCommand.Inspect: core.OpenDevToolsWindow(); break;
        }
    }

    /// <summary>Opens an address in a new tab: private when the menu came from a private tab.</summary>
    void OpenFromMenu(CtxSession s, string url, bool activate)
    {
        if (url.Length == 0) return;
        NewTab(url, activate: activate, isPrivate: s.Tab.Private);
    }

    void CopyText(string text, string? done)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); if (done is not null) Toast(done); }
        catch (Exception ex) { Log.Info("Copy: " + ex.Message); Toast("Couldn't copy: the clipboard is busy. Try again."); }
    }

    /// <summary>
    /// Saves a link, image or video when the engine didn't offer its own "Save … as": the page starts the download
    /// (same site, data: or blob:), so it goes through the normal download path and the downloads list; another
    /// site's file opens in a tab, where it downloads or can be saved.
    /// </summary>
    void DownloadFromMenu(CtxSession s, string url)
    {
        if (url.Length == 0) return;
        if (ContextMenuModel.CanDownloadInPage(s.Input.PageUri, url))
        {
            var js = "(u => { const a = document.createElement('a'); a.href = u; a.download = ''; a.style.display = 'none'; document.body.appendChild(a); a.click(); a.remove(); })(" + JsonSerializer.Serialize(url) + ")";
            _ = s.Core.ExecuteScriptAsync(js);
        }
        else
        {
            OpenFromMenu(s, url, activate: true);
            Toast("Opened in a new tab: files download from there");
        }
    }

    /// <summary>Runs a script in the page as if tapped (so play and picture in picture are allowed); its text result, or null.</summary>
    static async Task<string?> PageScript(CoreWebView2 core, string expression, bool gesture, int timeoutMs)
    {
        try
        {
            var args = JsonSerializer.Serialize(new { expression, userGesture = gesture, awaitPromise = true, returnByValue = true });
            var call = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            if (await Task.WhenAny(call, Task.Delay(timeoutMs)) != call)
            {
                _ = call.ContinueWith(c => _ = c.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return null;
            }
            using var doc = JsonDocument.Parse(await call);
            if (doc.RootElement.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        }
        catch (Exception ex) { Log.Info("Page script: " + ex.Message); }
        return null;
    }

    async Task MediaCommand(CtxSession s, string action)
    {
        var r = await PageScript(s.Core, ContextMenuModel.MediaScript(action, s.Input.SourceUri), true, 4000);
        if (r == "none") Toast("Couldn't reach that video or song (it's inside another site's frame).");
        else if (r is { } err && err.StartsWith("error:", StringComparison.Ordinal)) Toast("Couldn't do that: " + err[6..]);
    }

    async Task EditCommand(CtxSession s, string command)
    {
        FocusPage(s.Tab);
        await Task.Delay(60);
        try { await s.Core.ExecuteScriptAsync($"document.execCommand('{command}')"); } catch (Exception ex) { Log.Info("Edit command: " + ex.Message); }
    }

    /// <summary>Paste as plain text: the clipboard's text typed into the text box (formatting left behind).</summary>
    async Task PastePlain(CtxSession s)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (Exception ex) { Log.Info("Paste: " + ex.Message); Toast("Couldn't read the clipboard. Try again."); return; }
        if (text.Length == 0) { Toast("There's no text on the clipboard."); return; }
        FocusPage(s.Tab);
        await Task.Delay(60);
        try { await s.Core.CallDevToolsProtocolMethodAsync("Input.insertText", JsonSerializer.Serialize(new { text })); }
        catch (Exception ex) { Log.Info("Paste (insertText): " + ex.Message); Toast("Couldn't paste here: " + ex.Message); }
    }

    void SpeakText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            _ctxSpeaker ??= new WindowsSpeaker();
            _ctxSpeaker.Stop();
            _ctxSpeaker.SpeakAll(text.Length > 20000 ? text[..20000] : text, this);
            Toast("Reading aloud… (right-click › Stop speaking)");
        }
        catch (Exception ex) { Log.Info("Read aloud: " + ex.Message); Toast("Couldn't read it aloud: " + ex.Message); }
    }

    void ShareLink(string url, string title)
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var dtm = Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.GetForWindow(hwnd);
            void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager sender, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
            {
                sender.DataRequested -= Handler;
                e.Request.Data.Properties.Title = string.IsNullOrWhiteSpace(title) ? (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "Link") : title;
                e.Request.Data.SetWebLink(new Uri(url));
                e.Request.Data.SetText(url);
            }
            dtm.DataRequested += Handler;
            Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception ex)
        {
            Log.Info("Share link: " + ex.Message);
            CopyText(url, "Sharing isn't available here: link copied instead");
        }
    }

    // ───────── images ─────────

    /// <summary>The right-clicked image's bytes: from the page first (its cookies, blob: images), else straight from the web.</summary>
    async Task<byte[]?> ImageBytes(CtxSession s)
    {
        var src = s.Input.SourceUri;
        if (string.IsNullOrEmpty(src)) return null;
        if (ContextMenuModel.DataUriBytes(src) is { Length: > 0 } inline) return inline;
        const string fetchJs = "(async (u) => { try { const r = await fetch(u, { credentials: 'include' }); if (!r.ok) return ''; const b = await r.blob(); if (b.size > 30000000) return '';" +
                               " return await new Promise(res => { const f = new FileReader(); f.onload = () => res(f.result); f.onerror = () => res(''); f.readAsDataURL(b); }); } catch { return ''; } })";
        var data = await PageScript(s.Core, fetchJs + "(" + JsonSerializer.Serialize(src) + ")", false, 10000);
        if (ContextMenuModel.DataUriBytes(data) is { Length: > 0 } fetched) return fetched;
        if (!ContextMenuModel.IsWeb(src)) return null;
        try
        {
            return await Task.Run(async () =>
            {
                using var resp = await CtxHttp.Value.GetAsync(src, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > 30_000_000) return null;
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                return bytes.Length > 30_000_000 ? null : bytes;
            });
        }
        catch (Exception ex) { Log.Info("Image download: " + ex.Message); return null; }
    }

    /// <summary>Copy image when the engine didn't offer its own: the picture itself on the clipboard.</summary>
    async Task CopyImageFromMenu(CtxSession s)
    {
        var bytes = await ImageBytes(s);
        if (bytes is null) { Toast("Couldn't get that image."); return; }
        var frame = await Task.Run(() =>
        {
            try
            {
                var d = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                var f = d.Frames[0];
                f.Freeze();
                return (BitmapSource?)f;
            }
            catch { return null; }
        });
        if (frame is null) { Toast("Windows can't read this kind of picture, so it couldn't be copied."); return; }
        try { Clipboard.SetImage(frame); Toast("Image copied"); }
        catch (Exception ex) { Log.Info("Copy image: " + ex.Message); Toast("Couldn't copy: the clipboard is busy. Try again."); }
    }

    /// <summary>Translate the text in an image (Arctolite Translate) or ask Arctolite AI about it: the picture goes over as a file.</summary>
    async Task ImageToApp(CtxSession s, bool ai)
    {
        Toast(ai ? "Sending the image to Arctolite AI…" : "Opening the image in Arctolite Translate…");
        var bytes = await ImageBytes(s);
        var ext = bytes is null ? null : ContextMenuModel.ImageExtension(bytes);
        if (bytes is null) { Toast("Couldn't get that image."); return; }
        if (ext is null) { Toast("That kind of picture (SVG or AVIF) can't be read. Try a screenshot."); return; }
        string? path = await Task.Run(() =>
        {
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "Arctolite Browser images");
                Directory.CreateDirectory(dir);
                foreach (var old in Directory.EnumerateFiles(dir))
                    try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromDays(1)) File.Delete(old); } catch { }
                var p = Path.Combine(dir, "image-" + Guid.NewGuid().ToString("N")[..10] + ext);
                File.WriteAllBytes(p, bytes);
                return p;
            }
            catch (Exception ex) { Log.Info("Image file: " + ex.Message); return null; }
        });
        if (path is null) { Toast("Couldn't save the image for that."); return; }
        if (ai) SuiteLink.AskAboutImage(path);
        else SuiteLink.OpenApp("translate", path);
    }

    // ───────── save page as, QR code ─────────

    async Task SavePageAs(CtxSession s)
    {
        try
        {
            var r = await s.Core.ShowSaveAsUIAsync();
            switch (r)
            {
                case CoreWebView2SaveAsUIResult.Success: Toast("Page saved"); break;
                case CoreWebView2SaveAsUIResult.Cancelled: break;
                default: Toast("Couldn't save the page (" + r + ")."); break;
            }
        }
        catch (Exception ex)
        {
            // An older engine without Save as: a PDF of the page instead.
            Log.Info("Save as (falls back to PDF): " + ex.Message);
            await SavePageAsPdf(s);
        }
    }

    async Task SavePageAsPdf(CtxSession s)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
        {
            Title = "Save page as PDF", FileName = ContextMenuModel.SafeFileName(s.Tab.Title, ".pdf"), InitialDirectory = Downloads.Folder(_s.DownloadFolder),
            Filter = "PDF document (*.pdf)|*.pdf", DefaultExt = "pdf", OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        try { Toast(await s.Core.PrintToPdfAsync(dlg.FileName) ? "Saved as PDF" : "Couldn't save the PDF."); }
        catch (Exception ex) { Toast("Couldn't save the PDF: " + ex.Message); }
    }

    /// <summary>Save page as… (the menu, or Ctrl+S): Arctolite's file picker instead of the engine's Windows dialog.</summary>
    void OnSaveAsUIShowing(Tab t, CoreWebView2SaveAsUIShowingEventArgs e)
    {
        try
        {
            e.SuppressDefaultDialog = true;
            var deferral = e.GetDeferral();
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    bool html = string.Equals(e.ContentMimeType, "text/html", StringComparison.OrdinalIgnoreCase);
                    var suggested = e.SaveAsFilePath ?? "";
                    var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Title = "Save page as", InitialDirectory = Downloads.Folder(_s.DownloadFolder), OverwritePrompt = true };
                    if (html)
                    {
                        dlg.Filter = "Web page, single file (*.mhtml)|*.mhtml|Web page, complete (*.html)|*.html|Web page, HTML only (*.html)|*.html";
                        dlg.FileName = ContextMenuModel.SafeFileName(t.Title, ".mhtml");
                        dlg.DefaultExt = "mhtml";
                    }
                    else
                    {
                        var ext = Path.GetExtension(suggested);
                        dlg.Filter = (ext.Length > 1 ? $"{ext.TrimStart('.').ToUpperInvariant()} file (*{ext})|*{ext}|" : "") + "All files|*.*";
                        dlg.FileName = Path.GetFileName(suggested);
                    }
                    if (dlg.ShowDialog(this) == true)
                    {
                        if (html)
                        {
                            bool single = dlg.FilterIndex is not (2 or 3);
                            e.Kind = single ? CoreWebView2SaveAsKind.SingleFile : dlg.FilterIndex == 2 ? CoreWebView2SaveAsKind.Complete : CoreWebView2SaveAsKind.HtmlOnly;
                            e.SaveAsFilePath = ContextMenuModel.FixPageExtension(dlg.FileName, single);
                        }
                        else
                        {
                            e.Kind = CoreWebView2SaveAsKind.Default;
                            e.SaveAsFilePath = dlg.FileName;
                        }
                        e.AllowReplace = true; // the picker already asked
                    }
                    else e.Cancel = true;
                }
                catch (Exception ex) { Log.Info("Save as: " + ex.Message); try { e.Cancel = true; } catch { } }
                finally { deferral.Complete(); }
            });
        }
        catch (Exception ex) { Log.Info("Save as: " + ex.Message); }
    }

    /// <summary>A QR code for the page, to open it on a phone: copy or save it.</summary>
    async Task QrCodeSheet(string url, string title)
    {
        var png = await Task.Run(() => Arctolite.Core.Apps.AI.Tools.QrTool.Make(url, out _));
        if (png is null) { Toast("That address is too long for a QR code."); return; }
        BitmapSource bmp;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(png);
            bi.EndInit();
            bi.Freeze(); // our own bitmap, not a shared Theme brush
            bmp = bi;
        }
        catch (Exception ex) { Toast("Couldn't make the QR code: " + ex.Message); return; }
        await Sheet<bool?>(() => Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("QR code for this page", title.Length > 0 ? ContextMenuModel.Shorten(title, 60) : ContextMenuModel.Shorten(url, 60)));
            var img = new Image { Source = bmp, Width = 240, Height = 240, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            AutomationProperties.SetName(img, "QR code for " + url);
            // Always dark on white, whatever the look: phones read it best that way.
            root.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(18), Padding = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10), Child = img });
            var hint = Ui.Text("Point a phone's camera at it to open the page there.", 13, Theme.SubText, wrap: true);
            hint.TextAlignment = TextAlignment.Center;
            hint.Margin = new Thickness(0, 0, 0, 6);
            root.Children.Add(hint);
            var copy = new GlassButton(Glyph.Copy, "Copy");
            copy.Click += () => { try { Clipboard.SetImage(bmp); Toast("QR code copied"); } catch { Toast("Couldn't copy: the clipboard is busy."); } };
            var save = new GlassButton(Glyph.Download, "Save…");
            save.Click += () =>
            {
                var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
                {
                    Title = "Save QR code", FileName = title.Trim().Length > 0 ? ContextMenuModel.SafeFileName(title, " QR code.png") : "QR code.png", InitialDirectory = Downloads.Folder(_s.DownloadFolder),
                    Filter = "PNG picture (*.png)|*.png", DefaultExt = "png", OverwritePrompt = true,
                };
                if (dlg.ShowDialog(this) != true) return;
                var path = dlg.FileName;
                _ = Task.Run(() => File.WriteAllBytes(path, png)).ContinueWith(r => Dispatcher.BeginInvoke(() => Toast(r.IsFaulted ? "Couldn't save the QR code." : "QR code saved")));
            };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(copy, save, ok));
            return root;
        }, 440));
    }
}
