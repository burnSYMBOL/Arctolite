using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Apps.Reader;

/// <summary>A place to go in a book, and the contents entry or search hit it came from.</summary>
public sealed record BookLink(string Title, int Depth, BookPlace Place, string? Anchor = null);

/// <summary>A search hit: where it is and a few words around it.</summary>
public sealed record BookHit(string Snippet, string Where, BookPlace Place, string Query, int Nth);

/// <summary>What the reading screen needs from a book view (PDF or ePub/text).</summary>
public interface IBookView
{
    FrameworkElement Element { get; }
    Task OpenAsync(BookEntry book, ReaderSettings s);
    void Next();
    void Prev();
    /// <summary>Where you are now (saved as the resume position and for bookmarks).</summary>
    BookPlace Place { get; }
    /// <summary>0 – 1 through the whole book.</summary>
    double Progress { get; }
    /// <summary>"Page 3 of 12" or "Chapter 4 · 2 pages left".</summary>
    string Status { get; }
    void GoTo(BookPlace place);
    void GoToProgress(double f);
    IReadOnlyList<BookLink> Contents { get; }
    /// <summary>Null when this kind of book can't be searched.</summary>
    Task<List<BookHit>>? Search(string query);
    void GoToHit(BookHit hit);
    void Apply(ReaderSettings s);
    /// <summary>The place moved (page turned, chapter changed).</summary>
    event Action? Moved;
    /// <summary>A tap in the middle of the page: show or hide the bars.</summary>
    event Action? CenterTapped;
    event Action<string>? Failed;
    void Close();
}

/// <summary>
/// ePub, plain-text and Markdown books, shown by Edge's engine (WebView2, the composition version so Arctolite's sheets
/// and bars can float above it). Chapters are served from the unpacked book through a private address
/// (https://book.arctolite/), a small script lays each chapter out in pages with CSS columns (or one long scroll),
/// applies the theme, font and margins, and reports page turns, taps and swipes back here.
/// </summary>
public sealed class WebBookView : Grid, IBookView, IAnnotatable, IAutoScroll
{
    const string Host = "book.arctolite";
    const string SrcHost = "src.arctolite";
    static Task<CoreWebView2Environment>? _env;

    readonly WebView2CompositionControl _web = new() { Visibility = Visibility.Hidden };
    readonly ReaderWindow _w;
    BookEntry _book = null!;
    ReaderSettings _s = null!;
    string _dir = "";
    List<string> _spine = new();
    List<long> _weights = new();
    long _total = 1;
    readonly List<BookLink> _contents = new();
    int _chapter = -1;
    int _page, _pages = 1;
    double _fraction;
    /// <summary>The chapter of the last confirmed position (a chapter still loading doesn't count).</summary>
    int _placeChapter;
    int _installVersion;
    string? _pendingJs;
    string? _scriptId;
    bool _ready;
    /// <summary>The current chapter's text as the page script counts it (for highlights).</summary>
    string _chapterText = "";
    (int Start, int End, string Text)? _selection;

    public event Action? Moved;
    /// <summary>Text was selected (the text) or the selection went away (null).</summary>
    public event Action<string?>? SelectionChanged;
    /// <summary>A highlight on the page was tapped (its id).</summary>
    public event Action<string>? HighlightTapped;
    public event Action? CenterTapped;
    public event Action<string>? Failed;
    /// <summary>Pinch (touchscreen or touchpad) or Ctrl + wheel over the page: make the text bigger (factor &gt; 1) or smaller.</summary>
    public event Action<double>? ZoomRequested;

    public WebBookView(ReaderWindow w)
    {
        _w = w;
        Children.Add(_web);
        // 3.18: unseen for 30 s (Reader minimised or covered): the page is suspended until it's seen; never mid-load.
        Arctolite.UI.WebViewSleep.Attach(this, _web, busy: () => !_ready);
        // Ctrl + wheel, and a precision touchpad's pinch (which reaches WPF as Ctrl + wheel), change the text size like
        // Maps' pinch zooms the map. Taken here before the page sees it; the page script catches the rest (a pinch
        // with fingers on the screen, or a wheel the browser got first).
        PreviewMouseWheel += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
            e.Handled = true;
            WheelZoom(e.Delta);
        };
    }

    double _wheelZoom = 1;
    DateTime _wheelZoomAt;

    /// <summary>Wheel notches (120 a notch; a touchpad pinch sends many small ones) add up to a step in text size.</summary>
    void WheelZoom(int delta)
    {
        if ((DateTime.Now - _wheelZoomAt).TotalMilliseconds > 600) _wheelZoom = 1;
        _wheelZoomAt = DateTime.Now;
        _wheelZoom *= Math.Pow(1.1, delta / 120.0);
        if (Math.Abs(_wheelZoom - 1) < 0.045) return;
        var f = _wheelZoom;
        _wheelZoom = 1;
        ZoomRequested?.Invoke(f);
    }

    public FrameworkElement Element => this;
    public IReadOnlyList<BookLink> Contents => _contents;
    public BookPlace Place => new() { Chapter = Math.Max(0, _placeChapter), Fraction = _fraction };

    public double Progress
    {
        get
        {
            if (_weights.Count == 0) return 0;
            int ch = Math.Clamp(_placeChapter, 0, _weights.Count - 1);
            long before = _weights.Take(ch).Sum();
            return Math.Clamp((before + _weights[ch] * _fraction) / (double)_total, 0, 1);
        }
    }

    public string Status
    {
        get
        {
            var name = ChapterTitle(_chapter);
            if (_s.Scroll) return name;
            int left = Math.Max(0, _pages - _page - 1);
            return name + (left == 0 ? " · last page in chapter" : left == 1 ? " · 1 page left in chapter" : $" · {left} pages left in chapter");
        }
    }

    string ChapterTitle(int chapter)
    {
        var hit = _contents.LastOrDefault(c => c.Place.Chapter == chapter && c.Anchor is null) ?? _contents.LastOrDefault(c => c.Place.Chapter <= chapter);
        return hit?.Title ?? (_spine.Count > 1 ? $"Part {chapter + 1} of {_spine.Count}" : _book.Title);
    }

    /// <summary>3.18: the content environment shared with Mail, News, Notes and Weather (falls back to Reader's own folder).</summary>
    static Task<CoreWebView2Environment> Env() =>
        Arctolite.UI.WebViewEnvironments.ContentAsync(System.IO.Path.Combine(AppHost.DataDir(ReaderApp.Info), "WebView2"));

    public async Task OpenAsync(BookEntry book, ReaderSettings s)
    {
        _book = book;
        _s = s;
        // Prepare the chapters off the UI thread.
        await Task.Run(() => Prepare(book));
        if (_spine.Count == 0) throw new InvalidDataException("This book has no pages.");

        if (!IsLoaded)
        {
            var tcs = new TaskCompletionSource();
            Loaded += (_, _) => tcs.TrySetResult();
            await tcs.Task;
        }
        CoreWebView2Environment env;
        try { env = await Env(); }
        catch (Exception ex) { throw new InvalidOperationException("Reading ePub books needs Microsoft Edge WebView2 (part of Windows 11; on Windows 10 install the free WebView2 Runtime). " + ex.Message, ex); }
        await _web.EnsureCoreWebView2Async(env);
        var core = _web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;
        core.SetVirtualHostNameToFolderMapping(Host, _dir, CoreWebView2HostResourceAccessKind.Allow);
        if (book.Kind == BookKind.Markdown && System.IO.Path.GetDirectoryName(book.Path) is { } mdDir)
            core.SetVirtualHostNameToFolderMapping(SrcHost, mdDir, CoreWebView2HostResourceAccessKind.Allow);
        core.WebMessageReceived += OnMessage;
        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += (_, e) => { e.Handled = true; OpenOutside(e.Uri); };
        core.NavigationCompleted += (_, e) =>
        {
            if (!e.IsSuccess) Failed?.Invoke("This chapter couldn't be shown (" + e.WebErrorStatus + ").");
        };
        await InstallScript();
        var place = book.Place;
        _placeChapter = Math.Clamp(place.Chapter, 0, _spine.Count - 1);
        _fraction = place.Fraction;
        LoadChapter(Math.Clamp(place.Chapter, 0, _spine.Count - 1), $"arcReader.goFraction({F(place.Fraction)})");
    }

    static string F(double d) => d.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Unpacks the ePub (or writes the text book as HTML parts) and works out the chapters, their sizes and contents.</summary>
    void Prepare(BookEntry book)
    {
        var lib = ReaderLibrary.Shared;
        _contents.Clear();
        if (book.Kind == BookKind.Epub)
        {
            _dir = lib.Unpack(book);
            var epub = EpubBook.Open(book.Path);
            _spine = epub.Spine.Where(p => File.Exists(System.IO.Path.Combine(_dir, p.Replace('/', System.IO.Path.DirectorySeparatorChar)))).ToList();
            foreach (var t in epub.Toc)
            {
                int idx = _spine.FindIndex(sp => string.Equals(sp, t.Href.Split('#')[0], StringComparison.OrdinalIgnoreCase));
                if (idx < 0) continue;
                var anchor = t.Href.Contains('#') ? t.Href[(t.Href.IndexOf('#') + 1)..] : null;
                _contents.Add(new BookLink(t.Title, t.Depth, new BookPlace { Chapter = idx }, anchor));
            }
        }
        else
        {
            _dir = System.IO.Path.Combine(lib.CacheDir, book.Id);
            var stamp = System.IO.Path.Combine(_dir, ".arctolite-stamp");
            var want = new FileInfo(book.Path).LastWriteTimeUtc.Ticks + "|3";
            var tocFile = System.IO.Path.Combine(_dir, "toc.json");
            if (!(File.Exists(stamp) && File.ReadAllText(stamp) == want && File.Exists(tocFile)))
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
                Directory.CreateDirectory(_dir);
                var toc = book.Kind switch
                {
                    BookKind.Markdown => WriteMarkdown(book.Path, _dir),
                    BookKind.Fb2 => WriteFb2(book.Path, _dir),
                    BookKind.Mobi => WriteMobi(book.Path, _dir),
                    _ => WriteText(book.Path, _dir),
                };
                File.WriteAllText(tocFile, JsonSerializer.Serialize(toc));
                File.WriteAllText(stamp, want);
            }
            var saved = JsonSerializer.Deserialize<List<SavedToc>>(File.ReadAllText(tocFile)) ?? new();
            _spine = Directory.EnumerateFiles(_dir, "part-*.html").Select(System.IO.Path.GetFileName).OfType<string>().OrderBy(x => x, StringComparer.Ordinal).ToList();
            foreach (var t in saved) _contents.Add(new BookLink(t.Title, t.Depth, new BookPlace { Chapter = t.Chapter }, t.Anchor));
        }
        _weights = _spine.Select(p => Math.Max(1L, new FileInfo(System.IO.Path.Combine(_dir, p.Replace('/', System.IO.Path.DirectorySeparatorChar))).Length)).ToList();
        _total = Math.Max(1, _weights.Sum());
    }

    sealed record SavedToc(string Title, int Depth, int Chapter, string? Anchor);

    static string Page(string title, string body, string? baseHref = null, string head = "") =>
        $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"/>{(baseHref is null ? "" : $"<base href=\"{baseHref}\"/>")}<title>{WebUtility.HtmlEncode(title)}</title>{head}</head><body>\n{body}\n</body></html>";

    static string PartFile(int i) => $"part-{i:0000}.html";

    /// <summary>Writes a converted book's files (pictures, style sheets) under <paramref name="dir"/>, refusing paths that leave it.</summary>
    static void WriteFiles(string dir, IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        var root = System.IO.Path.GetFullPath(dir) + System.IO.Path.DirectorySeparatorChar;
        foreach (var (name, data) in files)
        {
            var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, name.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, data);
        }
    }

    const string ConvertedCss = "<style>p{margin:0 0 .2em;text-indent:1.4em}h1+p,h2+p,h3+p,.title+p{text-indent:0}.image,.poem{text-align:center;margin:1em 0}blockquote{margin:1em 1.5em}a.note{text-decoration:none}</style>";

    /// <summary>A FictionBook: each section a part, pictures as files, the section titles as contents.</summary>
    static List<SavedToc> WriteFb2(string path, string dir)
    {
        var fb = Fb2Book.Open(path);
        WriteFiles(dir, fb.Images.Select(kv => new KeyValuePair<string, byte[]>(Fb2Book.ImageFile(kv.Key, kv.Value.Type), kv.Value.Data)));
        var html = fb.LinkedParts(PartFile);
        for (int i = 0; i < html.Count; i++) File.WriteAllText(System.IO.Path.Combine(dir, PartFile(i)), Page(fb.Parts[i].Title, html[i], head: ConvertedCss));
        return fb.Headings.Where(h => h.Depth <= 2).Select(h => new SavedToc(h.Title, h.Depth, h.Part, h.Anchor)).ToList();
    }

    /// <summary>A MOBI / AZW3 book: its parts, pictures and style sheets; headings (or the parts) as contents.</summary>
    static List<SavedToc> WriteMobi(string path, string dir)
    {
        var mobi = MobiBook.Open(path);
        WriteFiles(dir, mobi.Files);
        var head = string.Concat(mobi.StyleSheets.Select(c => $"<link rel=\"stylesheet\" href=\"{c}\"/>"));
        var html = BookLinks.Fix(mobi.Parts.Select(p => p.Html).ToList(), PartFile);
        for (int i = 0; i < html.Count; i++) File.WriteAllText(System.IO.Path.Combine(dir, PartFile(i)), Page(mobi.Parts[i].Title, html[i], head: head));
        var toc = mobi.Headings.Where(h => h.Depth <= 2).Select(h => new SavedToc(h.Title, h.Depth, h.Part, h.Anchor)).ToList();
        if (toc.Count == 0 && mobi.Parts.Count > 1) toc = mobi.Parts.Select((p, i) => new SavedToc(p.Title, 0, i, null)).ToList();
        return toc;
    }

    /// <summary>Plain text in parts of about 60,000 characters, split at chapter headings where it can.</summary>
    static List<SavedToc> WriteText(string path, string dir)
    {
        var text = File.ReadAllText(path);
        var paras = Regex.Split(text.Replace("\r", ""), @"\n\s*\n").Where(p => p.Trim().Length > 0).ToList();
        var heading = new Regex(@"^(chapter|part|book|prologue|epilogue|introduction|preface|section|act)\b.{0,70}$|^[IVXLC]{1,7}\.?$", RegexOptions.IgnoreCase);
        var toc = new List<SavedToc>();
        var sb = new StringBuilder();
        int part = 0, h = 0;
        void Flush()
        {
            if (sb.Length == 0) return;
            File.WriteAllText(System.IO.Path.Combine(dir, $"part-{part:0000}.html"), Page(System.IO.Path.GetFileNameWithoutExtension(path), sb.ToString()));
            part++;
            sb.Clear();
        }
        foreach (var raw in paras)
        {
            var p = raw.Trim();
            bool isHeading = !p.Contains('\n') && heading.IsMatch(p);
            if ((isHeading && sb.Length > 20000) || sb.Length > 60000) Flush();
            if (isHeading)
            {
                var id = "h" + ++h;
                toc.Add(new SavedToc(p, 0, part, id));
                sb.Append($"<h2 id=\"{id}\">").Append(WebUtility.HtmlEncode(p)).Append("</h2>\n");
            }
            else sb.Append("<p>").Append(WebUtility.HtmlEncode(p).Replace("\n", "<br/>")).Append("</p>\n");
        }
        if (sb.Length == 0 && part == 0) sb.Append("<p></p>");
        Flush();
        return toc;
    }

    /// <summary>Markdown as one page (pictures and links resolve next to the file); headings become the contents.</summary>
    static List<SavedToc> WriteMarkdown(string path, string dir)
    {
        var html = BookText.MarkdownToHtml(File.ReadAllText(path));
        var toc = new List<SavedToc>();
        int n = 0;
        html = Regex.Replace(html, @"<h([1-3])>(.*?)</h\1>", m =>
        {
            var id = "h" + ++n;
            toc.Add(new SavedToc(WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", "")), int.Parse(m.Groups[1].Value) - 1, 0, id));
            return $"<h{m.Groups[1].Value} id=\"{id}\">{m.Groups[2].Value}</h{m.Groups[1].Value}>";
        });
        // Pictures and links next to the file are served from its folder (a <base> would break in-page links).
        html = Regex.Replace(html, "(src|href)=\"(?![a-zA-Z][a-zA-Z0-9+.-]*:|#|/)([^\"]+)\"", m => $"{m.Groups[1].Value}=\"https://{SrcHost}/{m.Groups[2].Value}\"");
        File.WriteAllText(System.IO.Path.Combine(dir, "part-0000.html"), Page(System.IO.Path.GetFileNameWithoutExtension(path), html));
        return toc;
    }

    // ───────── navigation ─────────

    void LoadChapter(int index, string? thenJs)
    {
        if (index < 0 || index >= _spine.Count) return;
        _chapter = index;
        _page = 0;
        _pages = 1;
        _ready = false;
        _pendingJs = thenJs;
        var url = $"https://{Host}/" + string.Join('/', _spine[index].Split('/').Select(Uri.EscapeDataString));
        try { _web.CoreWebView2?.Navigate(url); }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
        
    }

    /// <summary>The text selected on the page ("" when nothing is), for "Ask Arctolite AI".</summary>
    public async Task<string> SelectedTextAsync()
    {
        try
        {
            if (!_ready || _web.CoreWebView2 is not { } core) return "";
            var json = await core.ExecuteScriptAsync("(window.getSelection ? window.getSelection().toString() : '')");
            return System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "";
        }
        catch (Exception ex) { Log.Info("Reader selection: " + ex.Message); return ""; }
    }

    void Run(string js)
    {
        if (!_ready) { _pendingJs = js; return; }
        try { _ = _web.CoreWebView2?.ExecuteScriptAsync(js); } catch (Exception ex) { Log.Warn("Reader script: " + ex.Message); }
    }

    public void Next() { if (_ready) Turn(1); }
    public void Prev() { if (_ready) Turn(-1); }

    bool _turning;

    // ───────── auto-scroll ─────────

    bool _auto, _autoPaused;
    double _autoSpeed = AutoScrollMath.Default;
    public event Action? AutoChanged;
    public bool AutoScrolling => _auto;
    public bool AutoPaused => _autoPaused;
    public double AutoSpeed => _autoSpeed;

    string AutoJs => $"arcReader.auto({(_auto ? "true" : "false")}, {F(_autoSpeed)}, {(_autoPaused ? "true" : "false")})";

    public void SetAuto(bool on, double speed, bool paused)
    {
        _auto = on;
        _autoSpeed = AutoScrollMath.Clamp(speed);
        _autoPaused = paused;
        if (_ready) Run(AutoJs);
    }

    /// <summary>A page turn: with the curl, a picture of the page is laid over it and curled away as the page moves.</summary>
    async void Turn(int dir)
    {
        var js = dir > 0 ? "arcReader.next(true)" : "arcReader.prev(true)";
        if (_s.Scroll || _s.Turn != PageTurn.Curl || !PageTurner.CanAnimate || _web.CoreWebView2 is not { } core) { Run(js); return; }
        if (_turning) return;
        _turning = true;
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            var start = PageTurner.Cover(this, bi, dir, PageBackground(_s.PageTheme));
            Run(js);
            await Task.Delay(45); // the new page is drawn under the picture first
            start();
        }
        catch (Exception ex) { Log.Info("Reader curl: " + ex.Message); Run(js); }
        finally { _turning = false; }
    }

    public void GoTo(BookPlace place)
    {
        var js = $"arcReader.goFraction({F(place.Fraction)})";
        if (place.Chapter == _chapter) Run(js); else LoadChapter(place.Chapter, js);
    }

    public void GoToLink(BookLink link)
    {
        var js = link.Anchor is null ? "arcReader.goFraction(0)" : $"arcReader.goAnchor({JsonSerializer.Serialize(link.Anchor)})";
        if (link.Place.Chapter == _chapter) Run(js); else LoadChapter(link.Place.Chapter, js);
    }

    public void GoToProgress(double f)
    {
        f = Math.Clamp(f, 0, 1);
        long target = (long)(f * _total), acc = 0;
        for (int i = 0; i < _weights.Count; i++)
        {
            if (acc + _weights[i] > target || i == _weights.Count - 1)
            {
                double within = Math.Clamp((target - acc) / (double)_weights[i], 0, 0.999);
                GoTo(new BookPlace { Chapter = i, Fraction = within });
                return;
            }
            acc += _weights[i];
        }
    }

    public Task<List<BookHit>>? Search(string query)
    {
        var spine = _spine.ToList();
        var dir = _dir;
        return Task.Run(() =>
        {
            var hits = new List<BookHit>();
            for (int i = 0; i < spine.Count && hits.Count < 300; i++)
            {
                string text;
                try { text = BookText.FromHtml(File.ReadAllText(System.IO.Path.Combine(dir, spine[i].Replace('/', System.IO.Path.DirectorySeparatorChar)))); }
                catch { continue; }
                var found = BookText.Find(text, query, 300 - hits.Count);
                for (int n = 0; n < found.Count; n++)
                    hits.Add(new BookHit(found[n].Snippet, "", new BookPlace { Chapter = i, Fraction = found[n].Index / (double)Math.Max(1, text.Length) }, query, n));
            }
            return hits;
        }).ContinueWith(t =>
        {
            var list = t.Result;
            return list.Select(h => h with { Where = ChapterTitle(h.Place.Chapter) }).ToList();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public void GoToHit(BookHit hit)
    {
        var js = $"arcReader.find({JsonSerializer.Serialize(hit.Query)}, {hit.Nth})";
        if (hit.Place.Chapter == _chapter) Run(js); else LoadChapter(hit.Place.Chapter, js);
    }

    public async void Apply(ReaderSettings s)
    {
        _s = s;
        if (_web.CoreWebView2 is null) return;
        await InstallScript();
        // A chapter still loading may have been created with the old settings: they're sent once it's ready, without
        // replacing the place it is to open at (which Run would do).
        if (!_ready) { _configurePending = true; return; }
        Run($"arcReader.configure({ConfigJson()})");
    }

    bool _configurePending;

    // ───────── highlights ─────────

    string ChapterHref(int chapter) => chapter >= 0 && chapter < _spine.Count ? _spine[chapter] : "";

    /// <summary>The spine position of a highlight's chapter (by its file first; -1 when it's gone).</summary>
    int ChapterOf(BookAnnotation a)
    {
        if (a.ChapterHref.Length > 0)
        {
            int i = _spine.FindIndex(sp => string.Equals(sp, a.ChapterHref, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
        }
        return a.Chapter >= 0 && a.Chapter < _spine.Count ? a.Chapter : -1;
    }

    /// <summary>This chapter's highlights, found again in its text, for the page script.</summary>
    string MarksJson()
    {
        var list = new List<object>();
        if (_book is not null)
            foreach (var a in _book.Highlights)
            {
                if (ChapterOf(a) != _chapter) continue;
                if (AnnotationAnchor.Resolve(_chapterText, a) is not { } r) continue;
                list.Add(new { id = a.Id, s = r.Start, e = r.End, c = a.Color, n = a.Note.Trim().Length > 0 });
            }
        return JsonSerializer.Serialize(list);
    }

    /// <summary>Draws the chapter's highlights again (after one is added, recoloured, noted or deleted).</summary>
    public void RefreshMarks() { if (_ready) Run($"arcReader.marks({MarksJson()})"); }

    public bool HasSelection => _selection is not null;

    public void ClearSelection()
    {
        _selection = null;
        if (_ready) Run("arcReader.clearSelection()");
        SelectionChanged?.Invoke(null);
    }

    /// <summary>Highlights the selected text (null when nothing is selected).</summary>
    public BookAnnotation? HighlightSelection(string color)
    {
        if (_selection is not { } sel || _book is null) return null;
        var a = AnnotationAnchor.Create(_chapterText, sel.Start, sel.End, _chapter, ChapterHref(_chapter), color, ChapterTitle(_chapter));
        if (a.Quote.Length == 0) return null;
        _book.Annotations.Add(a);
        ClearSelection();
        RefreshMarks();
        return a;
    }

    public void GoToAnnotation(BookAnnotation a)
    {
        int ch = ChapterOf(a);
        if (ch < 0) return;
        double f = _chapterText.Length > 0 && ch == _chapter ? a.Offset / (double)_chapterText.Length : 0;
        var js = $"arcReader.goMark({JsonSerializer.Serialize(a.Id)}, {F(f)})";
        if (ch == _chapter) Run(js); else LoadChapter(ch, js);
    }

    // ───────── script ─────────

    static (string bg, string fg, string link, string sel) Colors(ReadTheme t) => t switch
    {
        ReadTheme.Sepia => ("#F8F1E3", "#4F3D2C", "#9C5B1F", "rgba(156,91,31,0.28)"),
        ReadTheme.Dark => ("#1C1C1E", "#E3E3E6", "#64A8FF", "rgba(100,168,255,0.35)"),
        ReadTheme.Oled => ("#000000", "#CFCFD4", "#64A8FF", "rgba(100,168,255,0.35)"),
        _ => ("#FFFFFF", "#1C1C1E", "#0A6CFF", "rgba(10,108,255,0.25)"),
    };

    public static Color PageBackground(ReadTheme t) => (Color)ColorConverter.ConvertFromString(Colors(t).bg);
    public static Color PageForeground(ReadTheme t) => (Color)ColorConverter.ConvertFromString(Colors(t).fg);

    string ConfigJson()
    {
        var (bg, fg, link, sel) = Colors(_s.PageTheme);
        var font = _s.Font switch
        {
            "" => "",
            "Georgia" => "Georgia, 'Times New Roman', serif",
            "Palatino" => "'Palatino Linotype', Palatino, 'Book Antiqua', serif",
            "Charter" => "Charter, 'Bitstream Charter', Cambria, serif",
            "Segoe UI" => "'Segoe UI Variable Text', 'Segoe UI', sans-serif",
            "Verdana" => "Verdana, sans-serif",
            var other => $"'{other.Replace("'", "")}', serif",
        };
        var margin = _s.Margins switch { 0 => 22, 2 => 96, _ => 52 };
        var style = new ReaderPageStyle
        {
            Background = bg, Foreground = fg, Link = link, Selection = sel, Font = font,
            FontSize = Math.Clamp(_s.FontSize, 8, 72),
            LineHeight = _s.LineSpacing,
            Justify = _s.Justify,
            Paged = !_s.Scroll,
            Top = 46, Bottom = 54, MaxWidth = 760,
        };
        var cfg = new
        {
            css = ReaderPage.Template(style),
            fontSize = style.FontSize,
            margin,
            paged = style.Paged,
            columns = Math.Clamp(_s.Columns, 0, 3),
            anim = Anim.Enabled && !Anim.Reduced,
            turn = _s.Turn switch { PageTurn.Curl => "curl", PageTurn.None => "none", _ => "slide" },
            hasNext = _chapter + 1 < _spine.Count,
            hasPrev = _chapter > 0,
            maxWidth = style.MaxWidth,
        };
        return JsonSerializer.Serialize(cfg);
    }

    /// <summary>The reader script runs as each chapter loads, with the current settings baked in (so there's no flash of the wrong colours).</summary>
    async Task InstallScript()
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        // Quick changes in a row: only the newest script may stay installed.
        int version = ++_installVersion;
        var old = _scriptId;
        _scriptId = null;
        if (old is not null) core.RemoveScriptToExecuteOnDocumentCreated(old);
        var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(ReaderPage.Script(ConfigJson()));
        if (version != _installVersion) { core.RemoveScriptToExecuteOnDocumentCreated(id); return; }
        _scriptId = id;
        var bg = PageBackground(_s.PageTheme);
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, bg.R, bg.G, bg.B);
        Background = new SolidColorBrush(bg);
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json;
        try { json = e.TryGetWebMessageAsString(); } catch { return; }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            switch (m.GetProperty("type").GetString())
            {
                case "ready":
                    {
                        // A chapter finished loading: which one (links can lead to another chapter), then the position.
                        var path = Uri.UnescapeDataString(new Uri(_web.CoreWebView2.Source).AbsolutePath.TrimStart('/'));
                        int idx = _spine.FindIndex(s => string.Equals(s, path, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0 && idx != _chapter) { _chapter = idx; }
                        _ready = true;
                        _web.Visibility = Visibility.Visible;
                        var hash = new Uri(_web.CoreWebView2.Source).Fragment.TrimStart('#');
                        var js = _pendingJs ?? (hash.Length > 0 ? $"arcReader.goAnchor({JsonSerializer.Serialize(Uri.UnescapeDataString(hash))})" : "arcReader.goFraction(0)");
                        _pendingJs = null;
                        if (_configurePending) { _configurePending = false; js = $"arcReader.configure({ConfigJson()}); " + js; }
                        _chapterText = m.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
                        if (_selection is not null) { _selection = null; SelectionChanged?.Invoke(null); }
                        Run($"arcReader.setChapter({(_chapter + 1 < _spine.Count ? "true" : "false")}, {(_chapter > 0 ? "true" : "false")}); arcReader.marks({MarksJson()}); " + js + (_auto ? "; " + AutoJs : ""));
                        break;
                    }
                case "page":
                    _page = m.GetProperty("page").GetInt32();
                    _pages = Math.Max(1, m.GetProperty("pages").GetInt32());
                    _fraction = m.GetProperty("fraction").GetDouble();
                    _placeChapter = _chapter;
                    Moved?.Invoke();
                    break;
                case "edge":
                    {
                        int dir = m.GetProperty("dir").GetInt32();
                        if (dir > 0 && _chapter + 1 < _spine.Count) LoadChapter(_chapter + 1, "arcReader.goFraction(0)");
                        else if (dir < 0 && _chapter > 0) LoadChapter(_chapter - 1, "arcReader.goFraction(-1)");
                        else if (dir > 0) _w.EndOfBook();
                        break;
                    }
                case "tap":
                    CenterTapped?.Invoke();
                    break;
                case "auto":
                    _autoPaused = m.GetProperty("paused").GetBoolean();
                    _autoSpeed = AutoScrollMath.Clamp(m.GetProperty("speed").GetDouble());
                    AutoChanged?.Invoke();
                    break;
                case "turn":
                    Turn(m.GetProperty("dir").GetInt32() > 0 ? 1 : -1);
                    break;
                case "sel":
                    {
                        int a = m.GetProperty("start").GetInt32(), b = m.GetProperty("end").GetInt32();
                        var text = m.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                        if (a < 0 || b <= a || a > _chapterText.Length) { _selection = null; SelectionChanged?.Invoke(null); }
                        else { _selection = (a, Math.Min(b, _chapterText.Length), text); SelectionChanged?.Invoke(text); }
                        break;
                    }
                case "hl":
                    if (m.GetProperty("id").GetString() is { Length: > 0 } hid) HighlightTapped?.Invoke(hid);
                    break;
                case "zoom":
                    {
                        double f = m.GetProperty("factor").GetDouble();
                        if (double.IsFinite(f) && f > 0) ZoomRequested?.Invoke(Math.Clamp(f, 0.5, 2));
                        break;
                    }
                case "key":
                    _w.KeyFromBook(m.GetProperty("key").GetString() ?? "");
                    break;
            }
        }
        catch (Exception ex) { Log.Warn("Reader message: " + ex.Message); }
    }

    void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)) { e.Cancel = true; return; }
        if (uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
        {
            _ready = false;
            return;
        }
        // Links out of the book open in the browser; links to files beside a Markdown book open in their own app.
        e.Cancel = true;
        if (uri.Host.Equals(SrcHost, StringComparison.OrdinalIgnoreCase))
        {
            if (System.IO.Path.GetDirectoryName(_book.Path) is { } dir)
            {
                var local = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')).Replace('/', System.IO.Path.DirectorySeparatorChar)));
                if (local.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && File.Exists(local)) OpenOutside(local);
            }
            return;
        }
        if (uri.Scheme is "http" or "https" or "mailto") OpenOutside(e.Uri);
    }

    static void OpenOutside(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open link: " + ex.Message); }
    }

    public void Close()
    {
        try { _web.Dispose(); } catch { }
    }
}
