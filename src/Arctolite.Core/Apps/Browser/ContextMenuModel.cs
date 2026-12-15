using System.Text;
using System.Text.Json;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Apps.Browser;

/// <summary>What was right-clicked (or touched and held). Same numbers as the engine's CoreWebView2ContextMenuTargetKind.</summary>
public enum ContextTargetKind { Page = 0, Image = 1, SelectedText = 2, Audio = 3, Video = 4 }

/// <summary>The engine's kinds of menu item (same numbers as CoreWebView2ContextMenuItemKind).</summary>
public enum DefaultItemKind { Command = 0, CheckBox = 1, Radio = 2, Separator = 3, Submenu = 4 }

/// <summary>
/// One item of the engine's own (Chromium) menu, copied out of the event so the menu can be built and tested without
/// WebView2. <see cref="Name"/> is the engine's unlocalised name ("copy", "saveImageAs", "spellCheck", "extension"…).
/// </summary>
public sealed record DefaultMenuItem(string Name, string Label, int CommandId, DefaultItemKind Kind = DefaultItemKind.Command, bool Enabled = true,
    bool Checked = false, IReadOnlyList<DefaultMenuItem>? Children = null);

/// <summary>Every command Arctolite Browser's right-click menu can offer.</summary>
public enum ContextCommand
{
    Separator,
    /// <summary>One of the engine's own items passed through as it is (spelling suggestions, extensions' items…).</summary>
    Default,
    /// <summary>One of the engine's submenus (spell-check languages, writing direction): opens a second menu.</summary>
    Submenu,
    // links
    OpenLinkInNewTab, OpenLinkInNewWindow, OpenLinkInPrivateTab, CopyLinkAddress, CopyEmailAddress, CopyLinkText, SaveLinkAs, ShareLink, AskAIAboutLink,
    // images
    OpenImageInNewTab, SaveImageAs, CopyImage, CopyImageAddress, SearchImage, TranslateImage, AskAIAboutImage,
    // selected text
    Copy, SearchSelection, GoToSelection, TranslateSelection, AskAIAboutSelection, Speak, StopSpeaking,
    // text boxes
    Undo, Redo, Cut, Paste, PasteAsPlainText, SelectAll, Emoji,
    // audio and video
    PlayPause, Mute, Loop, ShowControls, PictureInPicture, SaveMediaAs, CopyMediaAddress, OpenMediaInNewTab, OpenInPlayer,
    // the page
    Back, Forward, Reload, SavePageAs, Print, QrCode, TranslatePage, ShowOriginal, ViewSource, Inspect,
    // frames
    OpenFrameInNewTab, ViewFrameSource,
}

/// <summary>
/// One row of the menu. <see cref="CommandId"/> ≥ 0: the engine runs it (it's one of its own commands, e.g. Copy image,
/// Save image as…, a spelling suggestion); otherwise Arctolite does. <see cref="Children"/> for a submenu.
/// </summary>
public sealed record ContextMenuEntry(ContextCommand Command, string Label, bool Enabled = true, bool? Checked = null, int CommandId = -1,
    IReadOnlyList<DefaultMenuItem>? Children = null)
{
    public bool IsSeparator => Command == ContextCommand.Separator;
    public bool RunsInEngine => CommandId >= 0 && Command != ContextCommand.Submenu;
}

/// <summary>The state of the right-clicked video or song (read from the page; null when it couldn't be found).</summary>
public sealed record MediaState(bool Paused, bool Muted, bool Loop, bool Controls, bool CanPictureInPicture);

/// <summary>Everything the menu depends on, copied out of the engine's event and the browser's state.</summary>
public sealed record ContextMenuInput
{
    public ContextTargetKind Kind { get; init; }
    public string? LinkUri { get; init; }
    public string? LinkText { get; init; }
    public string? SourceUri { get; init; }
    public string? SelectionText { get; init; }
    public bool IsEditable { get; init; }
    public string PageUri { get; init; } = "";
    public string? FrameUri { get; init; }
    public bool IsMainFrame { get; init; } = true;
    public bool IsPrivate { get; init; }
    public bool CanGoBack { get; init; }
    public bool CanGoForward { get; init; }
    /// <summary>Arctolite AI is on (Settings › General › AI). Never offered in private tabs.</summary>
    public bool AIEnabled { get; init; }
    /// <summary>Settings › Developer tools (BrowserSettings.DevTools): adds Inspect.</summary>
    public bool ShowInspect { get; init; }
    /// <summary>The page is Arctolite's translation of a page ("Show original" instead of "Translate").</summary>
    public bool PageTranslated { get; init; }
    public string TranslateToName { get; init; } = "English";
    public SearchEngine Search { get; init; } = SearchEngine.Google;
    public bool Speaking { get; init; }
    /// <summary>The browser can open a second window (it can't yet: links open in tabs).</summary>
    public bool MultipleWindows { get; init; }
    public MediaState? Media { get; init; }
    public IReadOnlyList<DefaultMenuItem> Defaults { get; init; } = Array.Empty<DefaultMenuItem>();
}

/// <summary>
/// Builds Arctolite Browser's right-click menu, Chrome's way: what's offered depends on what was clicked (a link, an
/// image, a video, selected text, a text box, or the page), in Chrome's order. The engine's own commands are used where
/// they exist (Copy image, Save … as, spelling, paste, emoji — they work in every frame and respect the page), and every
/// engine item Arctolite doesn't replace (extensions' items, spelling suggestions, writing direction) is kept.
/// </summary>
public static class ContextMenuModel
{
    /// <summary>What an engine item is, by its unlocalised name (lower-case, the engine's spelling varies by version).</summary>
    static readonly Dictionary<string, ContextCommand> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["undo"] = ContextCommand.Undo, ["redo"] = ContextCommand.Redo, ["cut"] = ContextCommand.Cut, ["copy"] = ContextCommand.Copy,
        ["paste"] = ContextCommand.Paste, ["pasteAndMatchStyle"] = ContextCommand.PasteAsPlainText, ["pasteAsPlainText"] = ContextCommand.PasteAsPlainText,
        ["selectAll"] = ContextCommand.SelectAll, ["emoji"] = ContextCommand.Emoji, ["emojiAndGifs"] = ContextCommand.Emoji,
        ["copyImage"] = ContextCommand.CopyImage, ["saveImageAs"] = ContextCommand.SaveImageAs,
        ["copyImageLocation"] = ContextCommand.CopyImageAddress, ["copyImageAddress"] = ContextCommand.CopyImageAddress, ["copyImageLink"] = ContextCommand.CopyImageAddress,
        ["openImageInNewTab"] = ContextCommand.OpenImageInNewTab, ["openImageInNewWindow"] = ContextCommand.OpenImageInNewTab,
        ["saveLinkAs"] = ContextCommand.SaveLinkAs, ["copyLinkLocation"] = ContextCommand.CopyLinkAddress, ["copyLinkAddress"] = ContextCommand.CopyLinkAddress,
        ["copyEmailAddress"] = ContextCommand.CopyEmailAddress, ["copyLinkText"] = ContextCommand.CopyLinkText,
        ["openLinkInNewTab"] = ContextCommand.OpenLinkInNewTab, ["openLinkInNewWindow"] = ContextCommand.OpenLinkInNewWindow,
        ["openLinkInInPrivateWindow"] = ContextCommand.OpenLinkInPrivateTab, ["openLinkInIncognitoWindow"] = ContextCommand.OpenLinkInPrivateTab,
        ["saveMediaAs"] = ContextCommand.SaveMediaAs, ["saveVideoAs"] = ContextCommand.SaveMediaAs, ["saveAudioAs"] = ContextCommand.SaveMediaAs,
        ["copyMediaLocation"] = ContextCommand.CopyMediaAddress, ["copyMediaAddress"] = ContextCommand.CopyMediaAddress, ["copyVideoAddress"] = ContextCommand.CopyMediaAddress,
        ["copyAudioAddress"] = ContextCommand.CopyMediaAddress, ["copyVideoLocation"] = ContextCommand.CopyMediaAddress, ["copyAudioLocation"] = ContextCommand.CopyMediaAddress,
        ["openVideoInNewTab"] = ContextCommand.OpenMediaInNewTab, ["openAudioInNewTab"] = ContextCommand.OpenMediaInNewTab, ["openMediaInNewTab"] = ContextCommand.OpenMediaInNewTab,
        ["loop"] = ContextCommand.Loop, ["showAllControls"] = ContextCommand.ShowControls, ["showControls"] = ContextCommand.ShowControls,
        ["pictureInPicture"] = ContextCommand.PictureInPicture,
        ["play"] = ContextCommand.PlayPause, ["pause"] = ContextCommand.PlayPause, ["mute"] = ContextCommand.Mute, ["unmute"] = ContextCommand.Mute,
        ["back"] = ContextCommand.Back, ["forward"] = ContextCommand.Forward, ["reload"] = ContextCommand.Reload,
        ["saveAs"] = ContextCommand.SavePageAs, ["print"] = ContextCommand.Print,
        ["createQrCode"] = ContextCommand.QrCode, ["createQrCodeForThisPage"] = ContextCommand.QrCode, ["createQRCodeForThisPage"] = ContextCommand.QrCode,
        ["viewPageSource"] = ContextCommand.ViewSource, ["viewFrameSource"] = ContextCommand.ViewFrameSource,
        ["inspectElement"] = ContextCommand.Inspect, ["inspect"] = ContextCommand.Inspect,
        ["translate"] = ContextCommand.TranslatePage,
    };

    /// <summary>Spelling items: suggestions, "Add to dictionary" and the spell-check submenu — always kept, at the top.</summary>
    public static bool IsSpelling(DefaultMenuItem d) =>
        d.Name.Equals("spellCheck", StringComparison.OrdinalIgnoreCase) || d.Name.Equals("addToDictionary", StringComparison.OrdinalIgnoreCase) ||
        d.Name.StartsWith("spelling", StringComparison.OrdinalIgnoreCase);

    /// <summary>The command an engine item does (null: one Arctolite doesn't know, kept as it is).</summary>
    public static ContextCommand? RoleOf(DefaultMenuItem d) => Roles.TryGetValue(d.Name, out var c) ? c : null;

    /// <summary>The engine's label without its keyboard-accelerator ampersands ("&amp;Copy" → "Copy", "&amp;&amp;" → "&amp;").</summary>
    public static string CleanLabel(string? label)
    {
        if (string.IsNullOrEmpty(label)) return "";
        var sb = new StringBuilder(label.Length);
        for (int i = 0; i < label.Length; i++)
        {
            if (label[i] == '&')
            {
                if (i + 1 < label.Length && label[i + 1] == '&') { sb.Append('&'); i++; }
                continue;
            }
            sb.Append(label[i]);
        }
        return sb.ToString().Trim();
    }

    public static string EngineName(SearchEngine e) => e switch
    {
        SearchEngine.Bing => "Bing", SearchEngine.DuckDuckGo => "DuckDuckGo", SearchEngine.Brave => "Brave", _ => "Google",
    };

    public static string SearchUrl(SearchEngine e, string query) => e switch
    {
        SearchEngine.Bing => "https://www.bing.com/search?q=",
        SearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=",
        SearchEngine.Brave => "https://search.brave.com/search?q=",
        _ => "https://www.google.com/search?q=",
    } + Uri.EscapeDataString(query);

    /// <summary>Visual search for an image on the web (Bing for Bing users, else Google Lens). Null for images not on the web.</summary>
    public static string? ImageSearchUrl(SearchEngine e, string? imageUrl)
    {
        if (!IsWeb(imageUrl)) return null;
        var u = Uri.EscapeDataString(imageUrl!);
        return e == SearchEngine.Bing
            ? "https://www.bing.com/images/search?view=detailv2&iss=sbi&q=imgurl:" + u
            : "https://lens.google.com/uploadbyurl?url=" + u;
    }

    public static string ImageSearchLabel(SearchEngine e) => e == SearchEngine.Bing ? "Search image with Bing" : "Search image with Google Lens";

    /// <summary>
    /// Where a right-click happened, in the web view's device-independent units. The engine's
    /// CoreWebView2ContextMenuRequestedEventArgs.Location is relative to the web view; with the WPF control it is in raw
    /// (physical) pixels, but that depends on the controller's bounds mode, so it is checked against the pointer: when
    /// the pointer is over the view, the reading (pixels ÷ scale, or as is) that lands nearer to it wins. A menu opened
    /// from the keyboard (pointer elsewhere) uses pixels ÷ scale. Always inside the view.
    /// </summary>
    public static (double X, double Y) MenuPoint(double locX, double locY, double scaleX, double scaleY, (double X, double Y)? pointer, double viewWidth, double viewHeight)
    {
        if (!(scaleX > 0) || !double.IsFinite(scaleX)) scaleX = 1;
        if (!(scaleY > 0) || !double.IsFinite(scaleY)) scaleY = 1;
        var scaled = (X: locX / scaleX, Y: locY / scaleY);
        var pick = scaled;
        if (pointer is { } p && double.IsFinite(p.X) && double.IsFinite(p.Y) && p.X >= 0 && p.Y >= 0 && p.X <= viewWidth && p.Y <= viewHeight)
        {
            static double D((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            double ds = D(scaled, p), dr = D((locX, locY), p);
            const double near = 40;
            if (dr < ds && dr <= near) pick = (locX, locY);
            else if (ds > near && dr > near) pick = scaled; // keyboard menu or a moved pointer: trust the engine
        }
        double cx(double v, double max) => double.IsFinite(v) ? Math.Clamp(v, 0, Math.Max(0, max)) : 0;
        return (cx(pick.X, viewWidth), cx(pick.Y, viewHeight));
    }

    /// <summary>"view-source:" for a page on the web or a local file; null for anything else (it wouldn't open).</summary>
    public static string? ViewSourceUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" ? "view-source:" + url : null;
    }

    public static bool IsWeb(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>Links that can be opened in a tab (not "javascript:", which only means something on its own page).</summary>
    public static bool IsOpenable(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is not ("javascript" or "mailto" or "tel" or "sms");

    /// <summary>The address in a "mailto:" link (without the query), or null.</summary>
    public static string? EmailOf(string? url)
    {
        if (url is null || !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = url[7..];
        int q = rest.IndexOf('?');
        if (q >= 0) rest = rest[..q];
        try { rest = Uri.UnescapeDataString(rest); } catch { }
        return rest.Length > 0 ? rest : null;
    }

    /// <summary>Selected text squeezed to one line and shortened for a label: “Search Google for “…””.</summary>
    public static string Shorten(string text, int max = 32)
    {
        var one = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return one.Length <= max ? one : one[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>The selection when it's an address ("example.com/x", "https://…"), ready to open; else null.</summary>
    public static string? SelectionAsUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.Length > 2000 || t.Any(char.IsWhiteSpace)) return null;
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") return u.AbsoluteUri;
        if (t.Contains("://") || !LooksLikeHost(t)) return null;
        return Uri.TryCreate("https://" + t, UriKind.Absolute, out var w) && w.Host.Contains('.') ? w.AbsoluteUri : null;
    }

    static bool LooksLikeHost(string t)
    {
        var host = t.Split('/', '?', '#')[0];
        int dot = host.LastIndexOf('.');
        if (dot <= 0 || dot == host.Length - 1) return false;
        var tld = host[(dot + 1)..];
        if (!tld.All(char.IsLetter) || !host.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or ':')) return false;
        tld = tld.ToLowerInvariant();
        return CommonTlds.Contains(tld) || tld.Length == 2 && !FileLike.Contains(tld);
    }

    static readonly HashSet<string> CommonTlds = new(StringComparer.Ordinal)
    {
        "com", "net", "org", "edu", "gov", "mil", "int", "info", "biz", "app", "dev", "io", "ai", "co", "me", "tv", "xyz", "online", "site", "shop",
        "store", "blog", "news", "tech", "cloud", "page", "wiki", "museum", "travel", "jobs", "pro", "name", "mobi", "art", "design", "games", "social",
    };
    static readonly HashSet<string> FileLike = new(StringComparer.Ordinal) { "js", "py", "md", "cs", "rb", "sh", "ts", "gz", "db", "kt" };

    /// <summary>A file name for saving a page: its title without characters Windows refuses, shortened, plus the extension.</summary>
    public static string SafeFileName(string? title, string ext, string fallback = "Page")
    {
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var sb = new StringBuilder();
        foreach (var c in title ?? "") sb.Append(c < 32 || bad.Contains(c) ? ' ' : c);
        var name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        if (name.Length > 100) name = name[..100].TrimEnd();
        if (name.Length == 0) name = fallback;
        return name + ext;
    }

    /// <summary>
    /// A download the page itself can start with a download link: the same site, or a "data:"/"blob:" address. Other
    /// sites' files open in a tab instead (a cross-site download link would just navigate).
    /// </summary>
    public static bool CanDownloadInPage(string? pageUri, string? url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(pageUri, UriKind.Absolute, out var p) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" &&
               p.Scheme == u.Scheme && string.Equals(p.Host, u.Host, StringComparison.OrdinalIgnoreCase) && p.Port == u.Port;
    }

    /// <summary>Save page as…: the file's extension matches the kind chosen (single file → .mhtml, otherwise .html).</summary>
    public static string FixPageExtension(string path, bool singleFile)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (singleFile) return ext is ".mhtml" or ".mht" ? path : System.IO.Path.ChangeExtension(path, ".mhtml");
        return ext is ".html" or ".htm" ? path : System.IO.Path.ChangeExtension(path, ".html");
    }

    /// <summary>An image file's extension from its first bytes (".png", ".jpg"…), or null when it isn't a picture Windows can read.</summary>
    public static string? ImageExtension(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return ".png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return ".gif";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        if (b.Length >= 2 && b[0] == 'B' && b[1] == 'M') return ".bmp";
        if (b.Length >= 4 && (b[0] == 'I' && b[1] == 'I' && b[2] == 42 && b[3] == 0 || b[0] == 'M' && b[1] == 'M' && b[2] == 0 && b[3] == 42)) return ".tif";
        return null;
    }

    /// <summary>The bytes of a "data:" address (base64 or percent-encoded), or null.</summary>
    public static byte[]? DataUriBytes(string? uri)
    {
        if (uri is null || !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        int comma = uri.IndexOf(',');
        if (comma < 0) return null;
        var meta = uri[5..comma];
        var data = uri[(comma + 1)..];
        try
        {
            return meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(Uri.UnescapeDataString(data))
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(data));
        }
        catch { return null; }
    }

    /// <summary>
    /// A script for the right-clicked video or song (found by its address; the only one on the page otherwise):
    /// "state" (JSON), "play" (play/pause), "mute", "loop", "controls", "pip". Returns "none" when there isn't one.
    /// </summary>
    public static string MediaScript(string action, string? src) =>
        "(async (src, cmd) => { try {" +
        " const all = [...document.querySelectorAll('video,audio')];" +
        " const m = all.find(x => src && (x.currentSrc === src || x.src === src)) || (all.length === 1 ? all[0] : null);" +
        " if (!m) return 'none';" +
        " switch (cmd) {" +
        "  case 'state': return JSON.stringify({ p: m.paused, mu: m.muted, l: m.loop, c: m.controls, pip: !!document.pictureInPictureEnabled && m.tagName === 'VIDEO' });" +
        "  case 'play': if (m.paused) await m.play(); else m.pause(); return 'ok';" +
        "  case 'mute': m.muted = !m.muted; return 'ok';" +
        "  case 'loop': m.loop = !m.loop; return 'ok';" +
        "  case 'controls': m.controls = !m.controls; return 'ok';" +
        "  case 'pip': if (document.pictureInPictureElement === m) { await document.exitPictureInPicture(); return 'ok'; }" +
        "   m.removeAttribute('disablepictureinpicture'); m.disablePictureInPicture = false; await m.requestPictureInPicture(); return 'ok';" +
        " } return 'none'; } catch (e) { return 'error:' + ((e && e.message) || e); } })(" +
        JsonSerializer.Serialize(src ?? "") + ", " + JsonSerializer.Serialize(action) + ")";

    /// <summary>Reads the JSON <see cref="MediaScript"/> "state" returns (null for anything else).</summary>
    public static MediaState? ParseMediaState(string? json)
    {
        if (string.IsNullOrEmpty(json) || json[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new MediaState(B("p"), B("mu"), B("l"), B("c"), B("pip"));
        }
        catch (JsonException) { return null; }
    }

    // ───────── building the menu ─────────

    /// <summary>The menu for what was clicked, in Chrome's order, separators tidied.</summary>
    public static List<ContextMenuEntry> Build(ContextMenuInput x)
    {
        var defaults = x.Defaults.Where(d => d.Kind != DefaultItemKind.Separator).ToList();
        var used = new HashSet<DefaultMenuItem>(ReferenceEqualityComparer.Instance);
        var list = new List<ContextMenuEntry>();
        DefaultMenuItem? Find(ContextCommand c) => defaults.FirstOrDefault(d => !IsSpelling(d) && RoleOf(d) == c);

        // Ours, or the engine's own command for it when there is one (its enabled/checked state included).
        void Add(ContextCommand c, string label, bool engine = false, bool? check = null, bool enabled = true)
        {
            var d = Find(c);
            if (d is not null) used.Add(d);
            if (engine && d is not null)
                list.Add(new ContextMenuEntry(c, label, d.Enabled && enabled, d.Kind == DefaultItemKind.CheckBox ? d.Checked : check, d.CommandId));
            else list.Add(new ContextMenuEntry(c, label, enabled, check));
        }
        void Sep() => list.Add(new ContextMenuEntry(ContextCommand.Separator, "-"));
        // Engine items Arctolite replaces with its own version are used up too (not shown twice).
        void Consume(ContextCommand c) { foreach (var d in defaults.Where(d => !IsSpelling(d) && RoleOf(d) == c)) used.Add(d); }

        bool media = x.Kind is ContextTargetKind.Audio or ContextTargetKind.Video;
        bool image = x.Kind == ContextTargetKind.Image;
        bool link = !string.IsNullOrEmpty(x.LinkUri);
        string? selection = string.IsNullOrWhiteSpace(x.SelectionText) ? null : x.SelectionText;
        bool ai = x.AIEnabled && !x.IsPrivate;

        // 1. Spelling: suggestions and "Add to dictionary" first, as in Chrome.
        if (x.IsEditable)
        {
            foreach (var d in defaults.Where(d => IsSpelling(d) && d.Kind != DefaultItemKind.Submenu))
            {
                used.Add(d);
                list.Add(Pass(d));
            }
            Sep();
        }

        // 2. A link.
        if (link)
        {
            var href = x.LinkUri!;
            if (IsOpenable(href) && EmailOf(href) is null)
            {
                Add(ContextCommand.OpenLinkInNewTab, x.IsPrivate ? "Open link in new private tab" : "Open link in new tab");
                // A second window only when the browser has more than one (one window, many tabs, is Arctolite's way).
                if (x.MultipleWindows && !x.IsPrivate) Add(ContextCommand.OpenLinkInNewWindow, "Open link in new window");
                if (!x.IsPrivate) Add(ContextCommand.OpenLinkInPrivateTab, "Open link in private tab");
                Sep();
                Add(ContextCommand.SaveLinkAs, "Save link as…", engine: true);
                Add(ContextCommand.CopyLinkAddress, "Copy link address");
            }
            else
            {
                Consume(ContextCommand.OpenLinkInNewTab); Consume(ContextCommand.OpenLinkInNewWindow); Consume(ContextCommand.OpenLinkInPrivateTab); Consume(ContextCommand.SaveLinkAs);
                if (EmailOf(href) is not null) { Add(ContextCommand.CopyEmailAddress, "Copy email address"); Consume(ContextCommand.CopyLinkAddress); }
                else if (!href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) Add(ContextCommand.CopyLinkAddress, "Copy link address");
                else Consume(ContextCommand.CopyLinkAddress);
            }
            if (!string.IsNullOrWhiteSpace(x.LinkText) && !image) Add(ContextCommand.CopyLinkText, "Copy link text");
            else Consume(ContextCommand.CopyLinkText);
            if (IsWeb(href))
            {
                list.Add(new ContextMenuEntry(ContextCommand.ShareLink, "Share link…"));
                if (ai) list.Add(new ContextMenuEntry(ContextCommand.AskAIAboutLink, "Ask Arctolite AI about this link"));
            }
            Sep();
        }

        // 3. An image.
        if (image)
        {
            var src = x.SourceUri;
            bool hasSrc = !string.IsNullOrEmpty(src);
            if (hasSrc && IsOpenable(src) && !src!.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) Add(ContextCommand.OpenImageInNewTab, "Open image in new tab");
            else Consume(ContextCommand.OpenImageInNewTab);
            Add(ContextCommand.SaveImageAs, "Save image as…", engine: true, enabled: hasSrc);
            Add(ContextCommand.CopyImage, "Copy image", engine: true, enabled: hasSrc);
            if (hasSrc && !src!.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) Add(ContextCommand.CopyImageAddress, "Copy image address");
            else Consume(ContextCommand.CopyImageAddress);
            if (ImageSearchUrl(x.Search, src) is not null) list.Add(new ContextMenuEntry(ContextCommand.SearchImage, ImageSearchLabel(x.Search)));
            if (hasSrc)
            {
                list.Add(new ContextMenuEntry(ContextCommand.TranslateImage, "Translate text in image"));
                if (ai) list.Add(new ContextMenuEntry(ContextCommand.AskAIAboutImage, "Ask Arctolite AI about this image"));
            }
            Sep();
        }

        // 4. A video or a song.
        if (media)
        {
            var m = x.Media;
            bool video = x.Kind == ContextTargetKind.Video;
            var play = Find(ContextCommand.PlayPause);
            if (play is not null) Add(ContextCommand.PlayPause, CleanLabel(play.Label) is { Length: > 0 } pl ? pl : "Play / pause", engine: true);
            else list.Add(new ContextMenuEntry(ContextCommand.PlayPause, m is null ? "Play / pause" : m.Paused ? "Play" : "Pause"));
            var mute = Find(ContextCommand.Mute);
            if (mute is not null) Add(ContextCommand.Mute, CleanLabel(mute.Label) is { Length: > 0 } ml ? ml : "Mute", engine: true);
            else list.Add(new ContextMenuEntry(ContextCommand.Mute, m is null ? "Mute / unmute" : m.Muted ? "Unmute" : "Mute"));
            Add(ContextCommand.Loop, "Loop", engine: true, check: m?.Loop ?? false);
            Add(ContextCommand.ShowControls, "Show controls", engine: true, check: m?.Controls ?? false);
            if (video && (m is null || m.CanPictureInPicture || Find(ContextCommand.PictureInPicture) is not null))
                Add(ContextCommand.PictureInPicture, "Picture in picture", engine: true);
            else Consume(ContextCommand.PictureInPicture);
            Sep();
            var src = x.SourceUri;
            bool web = IsWeb(src);
            string what = video ? "video" : "audio";
            if (web) Add(ContextCommand.OpenMediaInNewTab, $"Open {what} in new tab"); else Consume(ContextCommand.OpenMediaInNewTab);
            Add(ContextCommand.SaveMediaAs, $"Save {what} as…", engine: true, enabled: !string.IsNullOrEmpty(src));
            if (web) Add(ContextCommand.CopyMediaAddress, $"Copy {what} address"); else Consume(ContextCommand.CopyMediaAddress);
            if (web) list.Add(new ContextMenuEntry(ContextCommand.OpenInPlayer, "Open in Arctolite Player"));
            Sep();
        }

        // 5. A text box, or selected text.
        if (x.IsEditable)
        {
            Add(ContextCommand.Undo, "Undo", engine: true);
            Add(ContextCommand.Redo, "Redo", engine: true);
            Sep();
            Add(ContextCommand.Cut, "Cut", engine: true, enabled: selection is not null);
            Add(ContextCommand.Copy, "Copy", engine: true, enabled: selection is not null);
            Add(ContextCommand.Paste, "Paste", engine: true);
            Add(ContextCommand.PasteAsPlainText, "Paste as plain text", engine: true);
            Add(ContextCommand.SelectAll, "Select all", engine: true);
            if (Find(ContextCommand.Emoji) is not null) { Sep(); Add(ContextCommand.Emoji, "Emoji", engine: true); }
            Sep();
        }
        if (selection is not null)
        {
            if (!x.IsEditable) { Add(ContextCommand.Copy, "Copy", engine: true); }
            var go = SelectionAsUrl(selection);
            if (go is not null && !x.IsEditable) list.Add(new ContextMenuEntry(ContextCommand.GoToSelection, "Go to " + Shorten(go, 40)));
            list.Add(new ContextMenuEntry(ContextCommand.SearchSelection, $"Search {EngineName(x.Search)} for “{Shorten(selection)}”"));
            list.Add(new ContextMenuEntry(ContextCommand.TranslateSelection, "Translate selection to " + x.TranslateToName));
            if (ai) list.Add(new ContextMenuEntry(ContextCommand.AskAIAboutSelection, "Ask Arctolite AI about this"));
            list.Add(x.Speaking ? new ContextMenuEntry(ContextCommand.StopSpeaking, "Stop speaking") : new ContextMenuEntry(ContextCommand.Speak, "Read aloud"));
            Sep();
        }

        // 6. The page itself (nothing more specific was clicked).
        bool pageOnly = !link && !image && !media && !x.IsEditable && selection is null;
        if (pageOnly)
        {
            Add(ContextCommand.Back, "Back", enabled: x.CanGoBack);
            Add(ContextCommand.Forward, "Forward", enabled: x.CanGoForward);
            Add(ContextCommand.Reload, "Reload");
            Sep();
            Add(ContextCommand.SavePageAs, "Save page as…");
            Add(ContextCommand.Print, "Print…");
            if (IsWeb(x.PageUri)) list.Add(new ContextMenuEntry(ContextCommand.QrCode, "Create QR code for this page"));
            Consume(ContextCommand.QrCode);
            Sep();
            if (x.PageTranslated) list.Add(new ContextMenuEntry(ContextCommand.ShowOriginal, "Show original"));
            else if (IsWeb(x.PageUri)) list.Add(new ContextMenuEntry(ContextCommand.TranslatePage, "Translate to " + x.TranslateToName));
            Consume(ContextCommand.TranslatePage);
            Sep();
            if (ViewSourceUrl(x.PageUri) is not null) Add(ContextCommand.ViewSource, "View page source");
            if (!x.IsMainFrame && IsOpenable(x.FrameUri) && x.FrameUri != x.PageUri)
            {
                list.Add(new ContextMenuEntry(ContextCommand.OpenFrameInNewTab, "Open frame in new tab"));
                if (ViewSourceUrl(x.FrameUri) is not null) Add(ContextCommand.ViewFrameSource, "View frame source");
            }
        }
        // 7. Everything else the engine offers (extensions' items, "Copy link to highlight", spell-check languages, writing direction…).
        Sep();
        var inspect = defaults.FirstOrDefault(d => RoleOf(d) == ContextCommand.Inspect);
        if (inspect is not null) used.Add(inspect);
        var ours = new HashSet<string>(list.Where(e => !e.IsSeparator).Select(e => Norm(e.Label)));
        foreach (var d in defaults)
        {
            if (used.Contains(d)) continue;
            if (RoleOf(d) is { } role && role != ContextCommand.Default) continue; // a known command we didn't offer here (on purpose)
            if (CleanLabel(d.Label).Length == 0 || ours.Contains(Norm(CleanLabel(d.Label)))) continue;
            if (d.Kind == DefaultItemKind.Submenu && (d.Children is null || d.Children.Count == 0)) continue;
            list.Add(Pass(d));
        }

        // 8. Inspect, last, for people who turned developer tools on.
        if (x.ShowInspect)
        {
            Sep();
            list.Add(new ContextMenuEntry(ContextCommand.Inspect, "Inspect", true, null, inspect?.CommandId ?? -1));
        }
        return Tidy(list);
    }

    /// <summary>An engine item as it is (a submenu opens its children).</summary>
    public static ContextMenuEntry Pass(DefaultMenuItem d) => d.Kind == DefaultItemKind.Submenu
        ? new ContextMenuEntry(ContextCommand.Submenu, CleanLabel(d.Label), d.Enabled, null, d.CommandId, d.Children ?? Array.Empty<DefaultMenuItem>())
        : new ContextMenuEntry(ContextCommand.Default, CleanLabel(d.Label), d.Enabled, d.Kind is DefaultItemKind.CheckBox or DefaultItemKind.Radio ? d.Checked : null, d.CommandId);

    /// <summary>A submenu's items (separators kept between groups).</summary>
    public static List<ContextMenuEntry> Submenu(IEnumerable<DefaultMenuItem> children) =>
        Tidy(children.Select(d => d.Kind == DefaultItemKind.Separator ? new ContextMenuEntry(ContextCommand.Separator, "-") : Pass(d))
            .Where(e => e.IsSeparator || e.Label.Length > 0).ToList());

    static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>No separator first, last or twice in a row.</summary>
    public static List<ContextMenuEntry> Tidy(List<ContextMenuEntry> list)
    {
        var r = new List<ContextMenuEntry>(list.Count);
        foreach (var e in list)
        {
            if (e.IsSeparator && (r.Count == 0 || r[^1].IsSeparator)) continue;
            r.Add(e);
        }
        while (r.Count > 0 && r[^1].IsSeparator) r.RemoveAt(r.Count - 1);
        return r;
    }
}
