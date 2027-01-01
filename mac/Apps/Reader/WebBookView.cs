using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// ePub, Kindle, FictionBook, plain-text and Markdown books, shown by Apple's WebKit (Kit/WebPane.cs) from the unpacked
/// book at a private address. Core's page script lays each chapter out in pages (or one long scroll) and reports turns
/// and taps; <see cref="Extra"/> adds what's particular to the Mac. A book is a guest here: its own scripts never run,
/// nothing is fetched from the network, it sees only its own folder, and its links open in the browser only when clicked.
/// </summary>
public sealed class WebBookView : Grid, IBookView, IAnnotatable, IAutoScroll, ISpoken
{
    const string Host = "book.arctolite", SrcHost = "src.arctolite", Origin = "arctolite://" + Host;
    readonly WebPane _web = new(WebPane.Kind.Private | WebPane.Kind.NoScripts) { IsVisible = false }; readonly ReaderWindow _w;
    BookEntry _book = null!; ReaderSettings _s = null!; string _dir = "", _id = ""; /// <summary>The chapters in order, then (from _main on) the files only links lead to.</summary>
    List<string> _spine = new(); int _main; List<long> _weights = new(); long _total = 1; readonly List<BookLink> _contents = new();
    int _chapter = -1, _page, _pages = 1, _placeChapter, _offset = -1; double _fraction; BookPlace? _last; string? _pendingJs; bool _ready, _configurePending, _closed, _turning; string _chapterText = ""; (int Start, int End, string Text)? _selection; readonly Debouncer _where = new(TimeSpan.FromMilliseconds(250));

    public event Action? Moved; public event Action<string?>? SelectionChanged; public event Action<string>? HighlightTapped; public event Action? CenterTapped; public event Action<string>? Failed; public event Action? AutoChanged;
    /// <summary>Pinch over the page: make the text bigger (factor &gt; 1) or smaller.</summary>
    public event Action<double>? ZoomRequested;
    /// <summary>Right click: where (in the window).</summary>
    public event Action<Point>? MenuWanted;
    /// <summary>A link inside the book was followed: where it was followed from.</summary>
    public event Action<BookPlace>? Jumped;

    public WebBookView(ReaderWindow w)
    {
        _w = w; Children.Add(_web); _web.Gestures = false; _web.Message += OnMessage; _web.Going += OnGoing; _web.NewWindow = (url, clicked) => { if (clicked) Outside(url); return false; };
        _web.Failed += (_, why, code) => { if (code != -999 && !_closed) Failed?.Invoke("This chapter couldn't be shown (" + why + ")."); };
        _web.Gone += () => { if (!_closed && _chapter >= 0) LoadChapter(_chapter, Go(Place)); }; AutomationProperties.SetName(_web, "Page");
    }

    public Control Element => this; internal WebPane Pane => _web; internal bool Ready => _ready; internal string ChapterText => _chapterText;
    public bool PageHasKeys => _web.PageHasFocus;
    public void TakeKeys() => _web.Focus();
    public IReadOnlyList<BookLink> Contents => _contents;
    /// <summary>A note or a picture lies over the page ("note", "picture"; "" is nothing).</summary>
    internal string Over { get; private set; } = ""; public event Action? OverChanged; internal bool OnPicture { get; private set; }
    internal void CloseOver() { if (_ready) Run("arcOver.shut()"); } internal void KeyOver(string key) { if (_ready) Run($"arcOver.key('{key}')"); } internal void ShowPicture() { if (_ready) Run("arcOver.big()"); }
    /// <summary>Where the book is read: beside the chapters (in its notes) that's where the notes were opened from.</summary>
    public BookPlace ReadingPlace => _placeChapter >= _main && _last is { } l ? new() { Chapter = l.Chapter, Fraction = l.Fraction, Offset = l.Offset } : Place;
    public BookPlace Place => new() { Chapter = Math.Max(0, _placeChapter), Fraction = _fraction, Offset = _offset };
    public double Progress { get { if (_weights.Count == 0) return 0; bool aside = _placeChapter >= _main; if (aside && _last is null) return 0; int ch = Math.Clamp(aside ? _last!.Chapter : _placeChapter, 0, _weights.Count - 1); double f = aside ? _last!.Fraction : _s is { Scroll: false } && _page >= _pages - 1 && ch == _weights.Count - 1 && _chapter == ch ? 1 : _fraction; return Math.Clamp((_weights.Take(ch).Sum() + _weights[ch] * f) / _total, 0, 1); } }
    public string Status { get { var name = ChapterTitle(_chapter); if (_s.Scroll || _chapter >= _main) return name; int left = Math.Max(0, _pages - _page - 1); return name + (left == 0 ? " · last page in chapter" : left == 1 ? " · 1 page left in chapter" : $" · {left} pages left in chapter"); } }
    string ChapterTitle(int chapter) => (_contents.LastOrDefault(c => c.Place.Chapter == chapter && c.Anchor is null) ?? (chapter >= _main ? _contents.FirstOrDefault(c => c.Place.Chapter == chapter) ?? new BookLink("Notes", 0, new BookPlace()) : null) ?? _contents.LastOrDefault(c => c.Place.Chapter <= chapter))?.Title ?? (_spine.Count > 1 ? $"Part {chapter + 1} of {_spine.Count}" : _book.Title);

    static string F(double d) => d.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
    static string J(bool b) => b ? "true" : "false";

    // ───────── the book's own address ─────────

    /// <summary>The books open now: what an address may show. Nothing outside a book's folder, and beside a Markdown file only pictures.</summary>
    static readonly ConcurrentDictionary<string, (string Dir, string? Beside)> Open = new(); static bool _serving;
    internal static (byte[], string)? Serve(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "arctolite") return null; var path = u.AbsolutePath.TrimStart('/'); int cut = path.IndexOf('/'); if (cut <= 0 || !Open.TryGetValue(path[..cut], out var b)) return null;
        var name = Uri.UnescapeDataString(path[(cut + 1)..]); bool beside = u.Host.Equals(SrcHost, StringComparison.OrdinalIgnoreCase); if (!beside && !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)) return null;
        var dir = beside ? b.Beside : b.Dir; if (dir is null || SafeZip.Inside(dir, name) is not { } file) return null; var ext = Path.GetExtension(file).ToLowerInvariant(); if (beside && !Mime(ext).StartsWith("image/", StringComparison.Ordinal)) return null;
        try { var f = new FileInfo(file); if (!f.Exists) return null; if (f.LinkTarget is not null && !beside) return null; var data = File.ReadAllBytes(file); return (data, ext is ".xhtml" or ".xht" or ".xml" ? WellFormed(data) ? "application/xhtml+xml" : "text/html" : Mime(ext)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    static string Mime(string ext) => ext switch { ".html" or ".htm" => "text/html", ".css" => "text/css", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", ".svg" => "image/svg+xml", ".avif" => "image/avif", ".bmp" => "image/bmp", ".ttf" => "font/ttf", ".otf" => "font/otf", ".woff" => "font/woff", ".woff2" => "font/woff2", ".mp3" => "audio/mpeg", ".m4a" => "audio/mp4", ".mp4" => "video/mp4", _ => "application/octet-stream" };
    /// <summary>A chapter that isn't quite XML would only show an error: it's read as an ordinary web page then.</summary>
    static bool WellFormed(byte[] data)
    {
        try { var text = Regex.Replace(new StreamReader(new MemoryStream(data), Encoding.UTF8, true).ReadToEnd(), @"&(?!(amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)\w+;", " "); using var r = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }); while (r.Read()) { } return true; } catch (XmlException) { return false; }
    }
    /// <summary>Nothing goes to the network: WebKit itself refuses everything but the book.</summary>
    const string OnlyTheBook = """[{"trigger":{"url-filter":".*"},"action":{"type":"block"}},{"trigger":{"url-filter":"^arctolite:"},"action":{"type":"ignore-previous-rules"}},{"trigger":{"url-filter":"^data:"},"action":{"type":"ignore-previous-rules"}}]""";

    public async Task OpenAsync(BookEntry book, ReaderSettings s)
    {
        _book = book; _s = s; _id = Guid.NewGuid().ToString("N")[..12]; Paint(); await Task.Run(() => Prepare(book)); if (_closed) return; if (_spine.Count == 0) throw new InvalidDataException("This book has no pages.");
        if (!_serving) { _serving = true; WebPane.Pages = Serve; } Open[_id] = (_dir, book.Kind == BookKind.Markdown ? Path.GetDirectoryName(book.Path) : null);
        if (!await _web.Rules("reader-only-the-book-1", OnlyTheBook)) throw new InvalidOperationException("The book couldn't be shut off from the network, so it wasn't opened."); if (_closed) return;
        InstallScript(); var place = book.Place; _placeChapter = Math.Clamp(place.Chapter, 0, _main - 1); _fraction = place.Fraction; _offset = place.Offset; LoadChapter(_placeChapter, place.Chapter == _placeChapter ? Go(place) : null);
        // The first chapter shows before the book counts as open.
        var until = DateTime.UtcNow.AddSeconds(20); while (!_ready && !_closed && DateTime.UtcNow < until) await Task.Delay(15);
    }
    static string Go(BookPlace p) => p.Offset > 0 ? $"arcMac.go({p.Offset}, {F(p.Fraction)})" : $"arcReader.goFraction({F(p.Fraction)})";

    /// <summary>Unpacks the ePub (or writes the other kinds as HTML parts) and works out the chapters, their sizes and contents.</summary>
    void Prepare(BookEntry book)
    {
        var lib = ReaderLibrary.Shared; _contents.Clear();
        if (book.Kind == BookKind.Epub)
        {
            _dir = lib.Unpack(book); var epub = EpubBook.Open(book.Path); _spine = epub.Spine.Where(p => SafeZip.Inside(_dir, p) is { } f && File.Exists(f)).ToList(); _main = _spine.Count; _spine.AddRange(epub.Beside.Where(p => SafeZip.Inside(_dir, p) is { } f && File.Exists(f)));
            if (Locked(_dir)) throw new InvalidDataException("This book is copy-protected (DRM), so only the shop's own app can open it.");
            foreach (var t in epub.Toc)
            {
                int idx = _spine.FindIndex(sp => string.Equals(sp, t.Href.Split('#')[0], StringComparison.OrdinalIgnoreCase)); if (idx < 0) continue;
                _contents.Add(new BookLink(t.Title, t.Depth, new BookPlace { Chapter = idx }, t.Href.Contains('#') ? t.Href[(t.Href.IndexOf('#') + 1)..] : null));
            }
        }
        else
        {
            _dir = Path.Combine(lib.CacheDir, book.Id); var stamp = Path.Combine(_dir, ".arctolite-stamp"); var want = ReaderLibrary.Stamp(book.Path) + "|4"; var tocFile = Path.Combine(_dir, "toc.json");
            // (Markdown is written again each time: its pictures' addresses are only good for this window.)
            if (book.Kind == BookKind.Markdown || !(File.Exists(stamp) && File.ReadAllText(stamp) == want && File.Exists(tocFile)))
            {
                var fresh = _dir + ".new"; if (Directory.Exists(fresh)) Directory.Delete(fresh, true); Directory.CreateDirectory(fresh);
                var toc = book.Kind switch { BookKind.Markdown => WriteMarkdown(book.Path, fresh, _id), BookKind.Fb2 => WriteFb2(book.Path, fresh), BookKind.Mobi => WriteMobi(book.Path, fresh), _ => WriteText(book.Path, fresh) };
                File.WriteAllText(Path.Combine(fresh, "toc.json"), JsonSerializer.Serialize(toc)); File.WriteAllText(Path.Combine(fresh, ".arctolite-stamp"), want); if (Directory.Exists(_dir)) Directory.Delete(_dir, true); Directory.Move(fresh, _dir);
            }
            var saved = JsonSerializer.Deserialize<List<SavedToc>>(File.ReadAllText(tocFile)) ?? new(); _spine = Directory.EnumerateFiles(_dir, "part-*.html").Select(Path.GetFileName).OfType<string>().OrderBy(x => x, StringComparer.Ordinal).ToList();
            foreach (var t in saved) _contents.Add(new BookLink(t.Title, t.Depth, new BookPlace { Chapter = t.Chapter }, t.Anchor));
        }
        if (book.Kind != BookKind.Epub) _main = _spine.Count; if (_main == 0) _main = _spine.Count; _weights = _spine.Take(_main).Select(p => Math.Max(1L, new FileInfo(SafeZip.Inside(_dir, p)!).Length)).ToList(); _total = Math.Max(1, _weights.Sum());
    }
    /// <summary>A shop's copy protection: the chapters themselves are encrypted (hidden fonts alone don't matter).</summary>
    static bool Locked(string dir) { var f = Path.Combine(dir, "META-INF", "encryption.xml"); return File.Exists(f) && new FileInfo(f).Length < 5_000_000 && Regex.IsMatch(File.ReadAllText(f), @"CipherReference[^>]+URI=""[^""]+\.(xhtml|html|htm)""", RegexOptions.IgnoreCase); }

    sealed record SavedToc(string Title, int Depth, int Chapter, string? Anchor);

    static string Page(string title, string body, string? baseHref = null, string head = "") =>
        $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"/>{(baseHref is null ? "" : $"<base href=\"{baseHref}\"/>")}<title>{WebUtility.HtmlEncode(title)}</title>{head}</head><body>\n{body}\n</body></html>";

    static string PartFile(int i) => $"part-{i:0000}.html";

    /// <summary>Writes a converted book's files (pictures, style sheets) under <paramref name="dir"/>; paths that leave it are left out.</summary>
    static void WriteFiles(string dir, IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        foreach (var (name, data) in files) if (SafeZip.Inside(dir, name) is { } target) { Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllBytes(target, data); }
    }

    /// <summary>A text file in UTF-8 (or UTF-16 with its mark), or as older programs wrote it.</summary>
    static string ReadText(string path)
    {
        if (new FileInfo(path).Length > 200 << 20) throw new InvalidDataException("This text file is too big to read as a book.");
        var b = File.ReadAllBytes(path); try { using var r = new StreamReader(new MemoryStream(b), new UTF8Encoding(false, true), true); return r.ReadToEnd(); } catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b); }
    }

    const string ConvertedCss = "<style>p{margin:0 0 .2em;text-indent:1.4em}h1+p,h2+p,h3+p,.title+p{text-indent:0}.image,.poem{text-align:center;margin:1em 0}blockquote{margin:1em 1.5em}a.note{text-decoration:none}</style>";

    /// <summary>A FictionBook: each section a part, pictures as files, the section titles as contents.</summary>
    static List<SavedToc> WriteFb2(string path, string dir)
    {
        var fb = ReaderLibrary.OpenFb2(path);
        WriteFiles(dir, fb.Images.Select(kv => new KeyValuePair<string, byte[]>(Fb2Book.ImageFile(kv.Key, kv.Value.Type), kv.Value.Data)));
        var html = fb.LinkedParts(PartFile);
        for (int i = 0; i < html.Count; i++) File.WriteAllText(Path.Combine(dir, PartFile(i)), Page(fb.Parts[i].Title, html[i], head: ConvertedCss));
        return fb.Headings.Where(h => h.Depth <= 2).Select(h => new SavedToc(h.Title, h.Depth, h.Part, h.Anchor)).ToList();
    }

    /// <summary>A MOBI / AZW3 book: its parts, pictures and style sheets; headings (or the parts) as contents.</summary>
    static List<SavedToc> WriteMobi(string path, string dir)
    {
        var mobi = MobiBook.Open(path);
        WriteFiles(dir, mobi.Files);
        var head = string.Concat(mobi.StyleSheets.Select(c => $"<link rel=\"stylesheet\" href=\"{c}\"/>"));
        var html = BookLinks.Fix(mobi.Parts.Select(p => p.Html).ToList(), PartFile);
        for (int i = 0; i < html.Count; i++) File.WriteAllText(Path.Combine(dir, PartFile(i)), Page(mobi.Parts[i].Title, html[i], head: head));
        var toc = mobi.Headings.Where(h => h.Depth <= 2).Select(h => new SavedToc(h.Title, h.Depth, h.Part, h.Anchor)).ToList();
        if (toc.Count == 0 && mobi.Parts.Count > 1) toc = mobi.Parts.Select((p, i) => new SavedToc(p.Title, 0, i, null)).ToList();
        return toc;
    }

    /// <summary>Plain text in parts of about 60,000 characters, split at chapter headings where it can.</summary>
    static List<SavedToc> WriteText(string path, string dir)
    {
        var text = ReadText(path);
        var paras = Regex.Split(text.Replace("\r", ""), @"\n\s*\n").Where(p => p.Trim().Length > 0).ToList();
        var heading = new Regex(@"^(chapter|part|book|prologue|epilogue|introduction|preface|section|act)\b.{0,70}$|^[IVXLC]{1,7}\.?$", RegexOptions.IgnoreCase);
        var toc = new List<SavedToc>();
        var sb = new StringBuilder();
        int part = 0, h = 0;
        void Flush()
        {
            if (sb.Length == 0) return;
            File.WriteAllText(Path.Combine(dir, $"part-{part:0000}.html"), Page(Path.GetFileNameWithoutExtension(path), sb.ToString()));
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
    static List<SavedToc> WriteMarkdown(string path, string dir, string id)
    {
        var html = BookText.MarkdownToHtml(ReadText(path));
        var toc = new List<SavedToc>();
        int n = 0;
        html = Regex.Replace(html, @"<h([1-3])>(.*?)</h\1>", m =>
        {
            var id = "h" + ++n;
            toc.Add(new SavedToc(WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", "")), int.Parse(m.Groups[1].Value) - 1, 0, id));
            return $"<h{m.Groups[1].Value} id=\"{id}\">{m.Groups[2].Value}</h{m.Groups[1].Value}>";
        });
        // Pictures and links next to the file are served from its folder (a <base> would break in-page links).
        html = Regex.Replace(html, "(src|href)=\"(?![a-zA-Z][a-zA-Z0-9+.-]*:|#|/)([^\"]+)\"", m => $"{m.Groups[1].Value}=\"arctolite://{SrcHost}/{id}/{m.Groups[2].Value}\"");
        File.WriteAllText(Path.Combine(dir, "part-0000.html"), Page(Path.GetFileNameWithoutExtension(path), html));
        return toc;
    }

    // ───────── navigation ─────────

    void LoadChapter(int index, string? thenJs)
    {
        if (index < 0 || index >= _spine.Count || _closed) return; _chapter = index; _page = 0; NothingOver(); _pages = 1; _ready = false; _pendingJs = thenJs; _web.Go($"{Origin}/{_id}/" + string.Join('/', _spine[index].Split('/').Select(Uri.EscapeDataString)));
    }
    void Run(string js) { if (!_ready) { _pendingJs = js; return; } _ = _web.Run(js + "; 0"); }
    public string SelectedText => _selection?.Text ?? "";
    public void Next() { if (_ready) Turn(1); }
    public void Prev() { if (_ready) Turn(-1); }

    /// <summary>A page turn: with the curl, a picture of the page is laid over it and curled away as the page moves.</summary>
    async void Turn(int dir)
    {
        if (_pull is not null) return; var js = dir > 0 ? "arcReader.next(true)" : "arcReader.prev(true)"; if (_s.Scroll || _s.Turn != PageTurn.Curl || !PageTurner.CanAnimate) { Run(js); return; } if (_turning) return; _turning = true;
        try { if (await Cover(dir) is not { } t) { Run(js); return; } Run(js); await Task.Delay(45); t.Go(); }
        catch (Exception e) { Log.Warn("Reader curl: " + e.GetType().Name); Run(js); }
        finally { _turning = false; }
    }
    async Task<PageTurner?> Cover(int dir) => await _web.Picture() is { } png && !_closed ? PageTurner.Lay(this, new Bitmap(new MemoryStream(png)), dir, PageBackground(_s.PageTheme), _s.Turn == PageTurn.Curl) : null;

    // ───────── held ─────────

    /// <summary>A page the fingers hold: which way, the picture over the next page (once it's there), and what they did meanwhile.</summary>
    sealed class Pulled { public int Dir; public PageTurner? Turner; public double By, From; public bool? Over; } Pulled? _pull;
    internal PageTurner? Held => _pull?.Turner;
    /// <summary>The mouse button is still down (it may have come up while the next chapter was loading, when nobody was listening).</summary>
    static bool ButtonDown => MacApp.Headless || Mac.Quiet || Mac.Pool(() => { Mac.Load("AppKit"); return Mac.Send(Mac.C("NSEvent"), Mac.S("pressedMouseButtons")) & 1; }) != 0;
    bool Leads(int dir) => dir > 0 ? _page < _pages - 1 || _chapter + 1 < _main || _chapter >= _main : _page > 0 || _chapter > 0;
    async void Pull(double by, double from)
    {
        if (_pull is { } now) { if (now.Over is not null) return; now.By = by; if (now.Turner is { } t) { if (by * now.Dir > 0) t.Drag(0, now.From); else t.Drag(by, now.From); } return; }
        int dir = by < 0 ? 1 : -1; if (!_ready || _turning || !Leads(dir) || !PageTurner.CanAnimate) return; var p = _pull = new Pulled { Dir = dir, By = by, From = from < 0 ? double.NaN : from };
        try
        {
            var t = await Cover(dir); if (_pull != p) { t?.Off(); return; } if (t is null) { _pull = null; return; }
            Run(dir > 0 ? "arcReader.next(true)" : "arcReader.prev(true)"); await Task.Delay(45); if (_pull != p) { t.Off(); return; }
            p.Turner = t; if (p.By * dir < 0) t.Drag(p.By, p.From); if (p.Over is { } o) { p.Over = null; Drop(o, dir); }
        }
        catch (Exception e) { Log.Warn("Reader pull: " + e.GetType().Name); if (_pull == p) _pull = null; }
    }
    void Drop(bool over, int dir)
    {
        if (_pull is not { } p) { if (over && !_turning) { if (dir > 0 && !Leads(1)) _w.EndOfBook(); else if (Leads(dir)) Turn(dir); } return; }
        over &= p.By * p.Dir < 0; if (p.Over is not null) return; p.Over = over; if (p.Turner is not { } t) return;
        if (over) { t.Release(true, () => { if (_pull == p) _pull = null; }); return; }
        // Let go too early: flat again, and the page underneath goes back before its picture is taken away.
        t.Release(false, async () =>
        {
            Run(p.Dir > 0 ? "arcReader.prev(true)" : "arcReader.next(true)"); await Task.Delay(60); for (int i = 0; i < 150 && !_ready && !_closed; i++) await Task.Delay(20); await Task.Delay(30); t.Off(); if (_pull == p) _pull = null;
        }, stay: true);
    }
    public void GoTo(BookPlace place) { int ch = Math.Clamp(place.Chapter, 0, Math.Max(0, _spine.Count - 1)); var js = Go(place); if (ch == _chapter) Run(js); else LoadChapter(ch, js); }
    public void GoToLink(BookLink link) { var js = link.Anchor is null ? "arcReader.goFraction(0)" : $"arcReader.goAnchor({JsonSerializer.Serialize(link.Anchor)})"; if (link.Place.Chapter == _chapter) Run(js); else LoadChapter(link.Place.Chapter, js); }
    public void GoToProgress(double f)
    {
        f = Math.Clamp(f, 0, 1); long target = (long)(f * _total), acc = 0;
        for (int i = 0; i < _weights.Count; i++) { if (acc + _weights[i] > target || i == _weights.Count - 1) { GoTo(new BookPlace { Chapter = i, Fraction = Math.Clamp((target - acc) / (double)_weights[i], 0, 0.999) }); return; } acc += _weights[i]; }
    }

    public Task<List<BookHit>>? Search(string query, CancellationToken stop)
    {
        var spine = _spine.ToList(); var dir = _dir; return Go();
        async Task<List<BookHit>> Go()
        {
            var hits = await Task.Run(() =>
            {
                var hits = new List<BookHit>();
                for (int i = 0; i < spine.Count && hits.Count < 300; i++)
                {
                    stop.ThrowIfCancellationRequested(); string text; try { text = BookText.FromHtml(File.ReadAllText(SafeZip.Inside(dir, spine[i])!)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                    var found = BookText.Find(text, query, 300 - hits.Count); for (int n = 0; n < found.Count; n++) hits.Add(new BookHit(found[n].Snippet, "", new BookPlace { Chapter = i, Fraction = found[n].Index / (double)Math.Max(1, text.Length) }, query, n));
                }
                return hits;
            }, stop); return hits.Select(h => h with { Where = ChapterTitle(h.Place.Chapter) }).ToList();
        }
    }
    public void GoToHit(BookHit hit) { var js = $"arcMac.forget(); arcReader.find({JsonSerializer.Serialize(hit.Query)}, {hit.Nth})"; if (hit.Place.Chapter == _chapter) Run(js); else LoadChapter(hit.Place.Chapter, js); }

    public void Apply(ReaderSettings s)
    {
        _s = s; Paint(); if (_chapter < 0) return; InstallScript();
        // A chapter still loading gets the new settings once it's ready, at the place it is to open at.
        if (!_ready) { _configurePending = true; return; } Run($"arcMac.paged = {J(!_s.Scroll)}; arcMac.turn = '{TurnName}'; arcMac.keep(); arcReader.configure({ConfigJson()})");
    }
    void Paint() { Background = new SolidColorBrush(PageBackground(_s.PageTheme)); _web.Dark = _s.PageTheme is ReadTheme.Dark or ReadTheme.Oled; }

    // ───────── auto-scroll ─────────

    bool _auto, _autoPaused; double _autoSpeed = AutoScrollMath.Default;
    public bool AutoScrolling => _auto; public bool AutoPaused => _autoPaused; public double AutoSpeed => _autoSpeed;
    string AutoJs => $"arcOver.auto = {J(_auto)}; arcReader.auto({J(_auto)}, {F(_autoSpeed)}, {J(_autoPaused)})";
    public void SetAuto(bool on, double speed, bool paused) { _auto = on; _autoSpeed = AutoScrollMath.Clamp(speed); _autoPaused = paused; if (_ready) Run(AutoJs); }

    // ───────── highlights ─────────

    string ChapterHref(int chapter) => chapter >= 0 && chapter < _spine.Count ? _spine[chapter] : "";
    /// <summary>The spine position of a highlight's chapter (by its file first; -1 when it's gone).</summary>
    int ChapterOf(BookAnnotation a) { if (a.ChapterHref.Length > 0) { int i = _spine.FindIndex(sp => string.Equals(sp, a.ChapterHref, StringComparison.OrdinalIgnoreCase)); if (i >= 0) return i; } return a.Chapter >= 0 && a.Chapter < _spine.Count ? a.Chapter : -1; }
    string MarksJson() { var list = new List<object>(); foreach (var a in _book.Highlights) if (ChapterOf(a) == _chapter && AnnotationAnchor.Resolve(_chapterText, a) is { } r) list.Add(new { id = a.Id, s = r.Start, e = r.End, c = a.Color, n = a.Note.Trim().Length > 0 }); return JsonSerializer.Serialize(list); }
    public void RefreshMarks() { if (_ready) Run($"arcReader.marks({MarksJson()})"); }
    public bool HasSelection => _selection is not null;
    public void ClearSelection() { bool had = _selection is not null; _selection = null; if (_ready) Run("arcReader.clearSelection()"); if (had) SelectionChanged?.Invoke(null); }
    public BookAnnotation? HighlightSelection(string color)
    {
        if (_selection is not { } sel) return null; var a = AnnotationAnchor.Create(_chapterText, sel.Start, sel.End, _chapter, ChapterHref(_chapter), color, ChapterTitle(_chapter)); if (a.Quote.Length == 0) return null; _book.Annotations.Add(a); ClearSelection(); RefreshMarks(); return a;
    }
    public void GoToAnnotation(BookAnnotation a) { int ch = ChapterOf(a); if (ch < 0) return; double f = _chapterText.Length > 0 && ch == _chapter ? a.Offset / (double)_chapterText.Length : 0; var js = $"arcMac.forget(); arcReader.goMark({JsonSerializer.Serialize(a.Id)}, {F(f)})"; if (ch == _chapter) Run(js); else LoadChapter(ch, js); }

    // ───────── reading aloud ─────────

    public async Task<(string Text, int From)?> SpokenHere() { if (!_ready) return null; int from = _selection?.Start ?? await First(); return (_chapterText, Math.Clamp(from, 0, _chapterText.Length)); }
    public async Task<(string Text, int From)?> SpokenNext()
    {
        for (int i = _chapter + 1; i < _main; i++) { LoadChapter(i, "arcReader.goFraction(0)"); var until = DateTime.UtcNow.AddSeconds(15); while (!_ready && !_closed && DateTime.UtcNow < until) await Task.Delay(20); if (_closed || !_ready) return null; if (!string.IsNullOrWhiteSpace(_chapterText)) return (_chapterText, 0); } return null;
    }
    public void SpokenAt(int offset, int length) { if (_ready) Run($"arcMac.say({offset}, {length})"); }
    async Task<int> First() => int.TryParse(await _web.Run("arcMac.first()"), out int n) ? n : 0;
    /// <summary>Selects the chapter's text (what's reported back is the selection as usual).</summary>
    public void SelectChapter() { if (_ready) Run("getSelection().selectAllChildren(document.body)"); }
    public void Print() => _web.Print();

    // ───────── script ─────────

    static (string bg, string fg, string link, string sel) Colors(ReadTheme t) => t switch
    {
        ReadTheme.Sepia => ("#F8F1E3", "#4F3D2C", "#9C5B1F", "rgba(156,91,31,0.28)"),
        ReadTheme.Dark => ("#1C1C1E", "#E3E3E6", "#64A8FF", "rgba(100,168,255,0.35)"),
        ReadTheme.Oled => ("#000000", "#CFCFD4", "#64A8FF", "rgba(100,168,255,0.35)"),
        _ => ("#FFFFFF", "#1C1C1E", "#0A6CFF", "rgba(10,108,255,0.25)"),
    };
    public static Color PageBackground(ReadTheme t) => Color.Parse(Colors(t).bg);
    public static Color PageForeground(ReadTheme t) => Color.Parse(Colors(t).fg);

    string TurnName => Anim.Reduced || !Anim.Enabled ? "none" : _s.Turn switch { PageTurn.Curl => "curl", PageTurn.None => "none", _ => "slide" };
    string ConfigJson()
    {
        var (bg, fg, link, sel) = Colors(_s.PageTheme);
        var font = _s.Font switch
        {
            "" => "", "Georgia" => "Georgia, 'Times New Roman', serif", "Palatino" => "Palatino, 'Palatino Linotype', serif", "Charter" => "Charter, Georgia, serif",
            "Segoe UI" or "San Francisco" => "-apple-system, system-ui, sans-serif", "Verdana" => "Verdana, sans-serif", "New York" => "ui-serif, 'New York', Georgia, serif", "Seravek" or "Avenir Next" or "Helvetica Neue" or "Optima" => $"'{_s.Font}', -apple-system, sans-serif", var other => $"'{other.Replace("'", "")}', serif",
        };
        var style = new ReaderPageStyle { Background = bg, Foreground = fg, Link = link, Selection = sel, Font = font, FontSize = Math.Clamp(_s.FontSize, 8, 72), LineHeight = Math.Clamp(_s.LineSpacing, 1, 2.6), Justify = _s.Justify, Paged = !_s.Scroll, Top = 60, Bottom = 54, MaxWidth = 760 };
        return JsonSerializer.Serialize(new
        {
            css = ReaderPage.Template(style) + More(), fontSize = style.FontSize, margin = _s.Beside, paged = style.Paged, columns = Math.Clamp(_s.Columns, 0, 3), anim = Anim.Enabled && !Anim.Reduced,
            turn = TurnName, hasNext = HasNext, hasPrev = HasPrev, maxWidth = style.MaxWidth,
        });
    }
    bool HasNext => _chapter + 1 < _main; bool HasPrev => _chapter > 0 && _chapter < _main;
    /// <summary>Spaces and weight, when they aren't the usual ones.</summary>
    string More() { var t = ""; if (_s.LetterSpace != 0) t += $"body,p,li,dd,blockquote{{letter-spacing:{F(Math.Clamp(_s.LetterSpace, -0.05, 0.3))}em !important;}}"; if (_s.WordSpace != 0) t += $"body,p,li,dd,blockquote{{word-spacing:{F(Math.Clamp(_s.WordSpace, -0.1, 1))}em !important;}}"; if (_s.Bold) t += "body,p,li,dd,blockquote,span,div{font-weight:600 !important;}b,strong,h1,h2,h3,h4{font-weight:800 !important;}"; return t; }
    /// <summary>Runs as each chapter loads, with the current settings in it (so there's no flash of the wrong colours).</summary>
    void InstallScript() { _web.ClearScripts(); _web.LikeWebView2(); _web.AddScript(PageNotes.Script); _web.AddScript(Extra.Replace("__PAGED__", J(!_s.Scroll)).Replace("__TURN__", TurnName)); _web.AddScript(ReaderPage.Script(ConfigJson())); }

    /// <summary>
    /// What the Mac adds to Core's page script. Two fingers turn one page a push (macOS lets a scroll roll on, which would
    /// turn several); pinching changes the text size; a right click asks for Reader's own menu; and the place is kept by
    /// the character a page starts with, so it's the same text after any change of size, font or window.
    /// </summary>
    const string Extra = """
(function () {
  if (location.hostname !== 'book.arctolite' || window.arcMac) return;
  var M = window.arcMac = { paged: __PAGED__, turn: '__TURN__', auto: false };
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { } }
  function se() { return document.scrollingElement || document.documentElement; }
  function W() { return window.innerWidth || 1; }
  // ── the page follows ── two fingers on the trackpad, a finger, or the pointer where there are no words to select.
  // Within a chapter a slide is the page's own scrolling; a curl, and the way into another chapter, is the app's (it
  // lays a picture of the page over the next one).
  var pull = null; function pages() { return Math.max(1, Math.round(se().scrollWidth / W())); }
  function Pull(by, x0) {
    if (!M.turn || M.turn === 'none') return;
    if (!pull) { if (Math.abs(by) < 6) return; pull = { page: Math.round(se().scrollLeft / W()), app: false, dir: 0 }; want = -1; }
    var dir = by < 0 ? 1 : -1, inside = pull.page + dir >= 0 && pull.page + dir < pages();
    if (!pull.app && M.turn === 'slide' && inside) { pull.dir = dir; se().scrollTo({ left: pull.page * W() - by, top: 0, behavior: 'instant' }); return; }
    if (!pull.app) { se().scrollTo({ left: pull.page * W(), top: 0, behavior: 'instant' }); pull.app = true; }
    post({ type: 'pull', by: by, from: x0 });
  }
  function Drop(over, dir) { // over: turn; dir: which way, when nothing followed
    var p = pull; pull = null;
    if (!p) { if (over) { if (dir > 0) arcReader.next(); else arcReader.prev(); } return; }
    if (p.app) { post({ type: 'drop', over: over, dir: dir }); return; }
    // (arcReader counts from the page it knows, so its smooth turn starts from where the fingers left it)
    if (over) { if (p.dir > 0) arcReader.next(true); else arcReader.prev(true); } else se().scrollTo({ left: p.page * W(), top: 0, behavior: 'smooth' });
  }
  M.pulling = function () { return !!pull; };
  var state = 0, sx = 0, sy = 0, speed = 0, peak = 0, low = 0, last = 0, quiet = 0;
  function over() {
    var side = Math.abs(sx) > Math.abs(sy), by = side ? sx : sy, far = side ? Math.abs(by) > 60 || (Math.abs(by) > 20 && peak > 0.6) : Math.abs(by) >= 45;
    state = 2; low = Math.max(speed, 0.3); if (side) Drop(far, by > 0 ? 1 : -1); else if (far) { if (by > 0) arcReader.next(); else arcReader.prev(); }
  }
  window.addEventListener('wheel', function (e) {
    if (!M.paged || e.ctrlKey) return;
    e.preventDefault(); e.stopImmediatePropagation(); want = -1;
    var k = e.deltaMode === 1 ? 33 : 1, x = e.deltaX * k, y = e.deltaY * k, now = Date.now();
    clearTimeout(quiet); quiet = setTimeout(function () { if (state === 1) over(); state = 0; sx = sy = 0; }, 140);
    var v = Math.max(Math.abs(x), Math.abs(y)) / Math.max(4, state ? now - last : 16); last = now;
    if (state === 2) { if (v > low * 2 + 0.8) { state = 0; sx = sy = 0; } else { low = Math.min(low, Math.max(v, 0.05)); return; } }
    if (state === 0) { state = 1; speed = peak = 0; }
    speed = speed * 0.6 + v * 0.4; peak = Math.max(peak, speed); sx += x; sy += y;
    if (Math.abs(sx) > Math.abs(sy)) { Pull(-sx, -1); if (!M.turn || M.turn === 'none' ? Math.abs(sx) > 45 : peak > 0.8 && speed < peak * 0.25) over(); }
    else if (!pull && Math.abs(sy) >= 45) over();
  }, { passive: false, capture: true });
  // Words under the pointer: dragging selects them. Anywhere else it holds the page.
  function words(x, y) {
    var c = document.caretRangeFromPoint && document.caretRangeFromPoint(x, y); if (!c || c.startContainer.nodeType !== 3) return false; var n = c.startContainer, r = document.createRange();
    for (var i = c.startOffset - 1; i <= c.startOffset; i++) { if (i < 0 || i >= n.nodeValue.length) continue; r.setStart(n, i); r.setEnd(n, i + 1); var b = r.getClientRects(); for (var j = 0; j < b.length; j++) if (x >= b[j].left - 5 && x <= b[j].right + 5 && y >= b[j].top - 4 && y <= b[j].bottom + 4) return true; } return false;
  }
  var hold = null;
  window.addEventListener('pointerdown', function (e) {
    hold = null; if (!M.paged || !M.turn || M.turn === 'none' || e.button !== 0 || M.auto) return; var s = window.getSelection(); if (s && !s.isCollapsed) return;
    if (e.pointerType !== 'touch' && words(e.clientX, e.clientY)) return; hold = { x: e.clientX, y: e.clientY, on: false, path: [[Date.now(), e.clientX]] };
  }, true);
  window.addEventListener('pointermove', function (e) {
    if (!hold) return; if (!(e.buttons & 1)) { let_go(null, false); return; } var dx = e.clientX - hold.x, dy = e.clientY - hold.y, now = Date.now();
    if (!hold.on) { if (Math.abs(dx) < 7 && Math.abs(dy) < 7) return; if (Math.abs(dx) <= Math.abs(dy)) { hold = null; return; } hold.on = true; document.documentElement.style.webkitUserSelect = 'none'; try { window.getSelection().removeAllRanges(); } catch (x) { } }
    e.preventDefault(); hold.path.push([now, e.clientX]); while (hold.path.length > 2 && now - hold.path[0][0] > 110) hold.path.shift(); Pull(dx, hold.x);
  }, true);
  function let_go(e, stop) {
    var h = hold; hold = null; if (!h || !h.on) return; document.documentElement.style.webkitUserSelect = ''; if (e) e.stopImmediatePropagation();
    var now = Date.now(), a = h.path[0], b = h.path[h.path.length - 1], v = now - b[0] > 90 ? 0 : (b[1] - a[1]) / Math.max(8, b[0] - a[0]), by = b[1] - h.x;
    var turn = !stop && (Math.abs(v) > 0.45 ? v * by > 0 && Math.abs(by) > 12 : Math.abs(by) > Math.min(W() * 0.3, 260)); Drop(turn, by < 0 ? 1 : -1);
  }
  // The next chapter is a page of its own and has seen none of this: it goes on where the last one was.
  M.resume = function (by, x0) {
    pull = { page: 0, app: true, dir: by < 0 ? 1 : -1 };
    if (x0 >= 0) { hold = { x: x0, y: 0, on: true, path: [[Date.now(), x0 + by]] }; document.documentElement.style.webkitUserSelect = 'none'; return; }
    state = 1; sx = -by; sy = 0; last = Date.now(); clearTimeout(quiet); quiet = setTimeout(function () { if (state === 1) over(); state = 0; sx = sy = 0; }, 140);
  };
  window.addEventListener('pointerup', function (e) { let_go(e, false); }, true);
  window.addEventListener('pointercancel', function (e) { let_go(e, true); }, true);
  // ── pinch ──
  var from = 1;
  window.addEventListener('gesturestart', function (e) { e.preventDefault(); from = 1; }, { passive: false, capture: true });
  window.addEventListener('gesturechange', function (e) { e.preventDefault(); var f = e.scale / from; if (Math.abs(f - 1) >= 0.06) { from = e.scale; post({ type: 'zoom', factor: f }); } }, { passive: false, capture: true });
  window.addEventListener('gestureend', function (e) { e.preventDefault(); }, { passive: false, capture: true });
  window.addEventListener('contextmenu', function (e) { e.preventDefault(); e.stopImmediatePropagation(); post({ type: 'menu', x: e.clientX, y: e.clientY }); }, true);
  window.addEventListener('dragstart', function (e) { e.preventDefault(); }, true);
  // ── the place, by character ──
  function skip(n) {
    for (var p = n.parentNode; p && p !== document.body; p = p.parentNode) {
      if (p.nodeType !== 1) continue; var t = String(p.localName || p.tagName).toLowerCase();
      if (t === 'script' || t === 'style' || t === 'noscript' || (p.classList && p.classList.contains('arc-nav'))) return true;
    }
    return false;
  }
  function range(off, len) {
    if (!document.body) return null; var w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, null), n, acc = 0, r = null;
    while ((n = w.nextNode())) {
      if (skip(n)) continue; var L = n.nodeValue.length;
      if (!r && off < acc + L) { r = document.createRange(); r.setStart(n, off - acc); r.setEnd(n, Math.min(L, off - acc + 1)); }
      if (r) { if (off + len <= acc + L) { r.setEnd(n, Math.max(0, off + len - acc)); return r; } r.setEnd(n, L); }
      acc += L;
    }
    return r;
  }
  function box(off) { for (var i = off; i < off + 200; i++) { var r = range(i, 1); if (!r) return null; var b = r.getClientRects(); if (b.length) return b[0]; } return null; }
  // The first character on the page: the text nodes in order, the first one that ends on or after this page.
  M.first = function () {
    if (!document.body) return 0; var w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, null), n, acc = 0, r = document.createRange();
    function on(b) { return M.paged ? b.right > 2 : b.bottom > 50; }
    while ((n = w.nextNode())) {
      if (skip(n)) continue; var L = n.nodeValue.length;
      if (/\S/.test(n.nodeValue)) {
        r.selectNodeContents(n); var b = r.getClientRects(), l = b.length ? b[b.length - 1] : null;
        if (l && on(l)) { var lo = 0, hi = L - 1; while (lo < hi) { var mid = (lo + hi) >> 1; r.setStart(n, mid); r.setEnd(n, mid + 1); var c = r.getClientRects(), q = c.length ? c[c.length - 1] : null; if (q && on(q)) hi = mid; else if (q) lo = mid + 1; else { var m2 = mid + 1; if (m2 > hi) break; lo = m2; } } return acc + lo; }
      }
      acc += L;
    }
    return 0;
  };
  var want = -1, wantF = 0;
  function show(off, f) {
    var b = box(off); if (!b) { arcReader.goFraction(f || 0); return; }
    if (M.paged) { var pages = Math.max(1, Math.round(se().scrollWidth / W())), p = Math.floor((b.left + se().scrollLeft + 1) / W()); arcReader.goFraction(Math.min(pages - 1, Math.max(0, p)) / pages); }
    else { var max = se().scrollHeight - window.innerHeight; arcReader.goFraction(max > 0 ? Math.min(1, Math.max(0, (b.top + se().scrollTop - 62) / max)) : 0); }
  }
  M.go = function (off, f) { want = off; wantF = f; show(off, f); };
  M.keep = function () { if (want < 0) { want = M.first(); wantF = 0; } setTimeout(function () { if (want >= 0) show(want, wantF); }, 60); };
  M.forget = function () { want = -1; };
  M.wants = function () { return want; };
  window.addEventListener('load', function () { setTimeout(function () { if (want >= 0) show(want, wantF); }, 0); });
  var small = 0; window.addEventListener('resize', function () { if (want < 0 && !small) { want = lastFirst; wantF = 0; } clearTimeout(small); small = setTimeout(function () { small = 0; if (want >= 0) show(want, wantF); }, 90); });
  var lastFirst = -1; M.settled = function () { lastFirst = M.first(); return want >= 0 ? want : lastFirst; };
  function moved() { want = -1; }
  window.addEventListener('wheel', moved, { passive: true, capture: true }); window.addEventListener('pointerdown', moved, true); window.addEventListener('keydown', moved, true);
  // Dragging a selection to the edge would leave the pages half turned.
  window.addEventListener('pointerup', function () { setTimeout(function () { var s = window.getSelection(); if (!M.paged || !s || s.isCollapsed) return; var x = se().scrollLeft, p = Math.round(x / W()) * W(); if (Math.abs(x - p) > 1) se().scrollTo({ left: p, top: 0, behavior: 'auto' }); }, 40); }, true);
  // ── reading aloud: the word being said, and its page ──
  M.say = function (off, len) {
    try {
      if (len <= 0) { CSS.highlights.delete('arc-say'); return; } var r = range(off, len); if (!r) return;
      if (!document.getElementById('arc-say')) { var s = document.createElementNS('http://www.w3.org/1999/xhtml', 'style'); s.id = 'arc-say'; s.textContent = '::highlight(arc-say){background-color:rgba(255,149,0,.42)}'; (document.head || document.documentElement).appendChild(s); }
      CSS.highlights.set('arc-say', new Highlight(r)); var b = r.getBoundingClientRect(); if (M.paged ? b.left < 0 || b.left >= W() : b.top < 60 || b.bottom > window.innerHeight - 60) { want = -1; show(off, 0); }
    } catch (e) { }
  };
})();
""";

    void OnMessage(string json, string origin, bool main)
    {
        if (_closed || !main || origin != Origin) return;
        try
        {
            using var text = JsonDocument.Parse(json); if (text.RootElement.ValueKind != JsonValueKind.String) return; using var doc = JsonDocument.Parse(text.RootElement.GetString()!); var m = doc.RootElement;
            switch (m.GetProperty("type").GetString())
            {
                case "ready":
                {
                    // A chapter finished loading: which one (links can lead to another chapter), then the position.
                    var url = new Uri(_web.Url); var path = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')); if (path.StartsWith(_id + "/", StringComparison.Ordinal)) path = path[(_id.Length + 1)..]; int idx = _spine.FindIndex(s => string.Equals(s, path, StringComparison.OrdinalIgnoreCase)); if (idx >= 0) _chapter = idx;
                    _ready = true; _web.IsVisible = true; var hash = url.Fragment.TrimStart('#'); var js = _pendingJs ?? (hash.Length > 0 ? $"arcReader.goAnchor({JsonSerializer.Serialize(Uri.UnescapeDataString(hash))})" : "arcReader.goFraction(0)"); _pendingJs = null;
                    if (_configurePending) { _configurePending = false; js = $"arcMac.paged = {J(!_s.Scroll)}; arcMac.turn = '{TurnName}'; arcReader.configure({ConfigJson()}); " + js; }
                    _chapterText = m.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : ""; if (_selection is not null) { _selection = null; SelectionChanged?.Invoke(null); }
                    Run($"arcReader.setChapter({J(HasNext)}, {J(HasPrev)}); arcReader.marks({MarksJson()}); " + js + (_auto ? "; " + AutoJs : ""));
                    if (_pull is { Over: null } held) { if (!double.IsNaN(held.From) && !ButtonDown) Drop(Math.Abs(held.By) > Math.Min(Bounds.Width * 0.3, 260), held.Dir); else Run($"arcMac.resume({F(held.By)}, {(double.IsNaN(held.From) ? "-1" : F(held.From))})"); } break;
                }
                case "page":
                    if (!_ready) break; _page = m.GetProperty("page").GetInt32(); _pages = Math.Max(1, m.GetProperty("pages").GetInt32()); _fraction = m.GetProperty("fraction").GetDouble(); if (_placeChapter != _chapter) _offset = -1; _placeChapter = _chapter; if (_chapter < _main) _last = Place; Moved?.Invoke();
                    _where.Run(async () => { if (!_ready || _closed) return; int ch = _chapter; if (int.TryParse(await _web.Run("arcMac.settled()"), out int n) && !_closed && _ready && ch == _chapter && n != _offset) { _offset = n; if (_chapter < _main) _last = Place; Moved?.Invoke(); } }); break;
                case "edge":
                {
                    int dir = m.GetProperty("dir").GetInt32(); if (_chapter >= _main) { GoTo(_last ?? new BookPlace()); break; } /* (out of the notes: back to the text) */ if (dir > 0 && HasNext) LoadChapter(_chapter + 1, "arcReader.goFraction(0)"); else if (dir < 0 && _chapter > 0) LoadChapter(_chapter - 1, "arcReader.goFraction(-1)"); else if (dir > 0) _w.EndOfBook(); break;
                }
                case "over": Over = m.GetProperty("what").GetString() ?? ""; OverChanged?.Invoke(); break;
                case "pic": OnPicture = m.GetProperty("on").GetBoolean(); break;
                case "follow": Follow(m.GetProperty("url").GetString() ?? ""); break;
                case "note": NoteFrom(m.GetProperty("url").GetString() ?? "", m.GetProperty("id").GetString() ?? "", m.GetProperty("sure").GetBoolean()); break;
                case "tap": CenterTapped?.Invoke(); break;
                case "auto": _autoPaused = m.GetProperty("paused").GetBoolean(); _autoSpeed = AutoScrollMath.Clamp(m.GetProperty("speed").GetDouble()); AutoChanged?.Invoke(); break;
                case "pull": Pull(m.GetProperty("by").GetDouble(), m.GetProperty("from").GetDouble()); break;
                case "drop": Drop(m.GetProperty("over").GetBoolean(), m.GetProperty("dir").GetInt32() > 0 ? 1 : -1); break;
                case "turn": Turn(m.GetProperty("dir").GetInt32() > 0 ? 1 : -1); break;
                case "sel":
                {
                    int a = m.GetProperty("start").GetInt32(), b = m.GetProperty("end").GetInt32(); var t = m.TryGetProperty("text", out var tt) ? tt.GetString() ?? "" : ""; if (a < 0 || b <= a || a > _chapterText.Length) { _selection = null; SelectionChanged?.Invoke(null); } else { _selection = (a, Math.Min(b, _chapterText.Length), t.Trim()); SelectionChanged?.Invoke(t); } break;
                }
                case "hl": if (m.GetProperty("id").GetString() is { Length: > 0 } id) HighlightTapped?.Invoke(id); break;
                case "zoom": { double f = m.GetProperty("factor").GetDouble(); if (double.IsFinite(f) && f > 0) ZoomRequested?.Invoke(Math.Clamp(f, 0.5, 2)); break; }
                case "menu": { var p = _web.TranslatePoint(new Point(m.GetProperty("x").GetDouble(), m.GetProperty("y").GetDouble()), this); async void Later() { await Task.Delay(260); if (!_closed) MenuWanted?.Invoke(p ?? default); } Later(); break; } // (the word under the pointer is told a moment after)
                case "key": _w.KeyFromBook(m.GetProperty("key").GetString() ?? ""); break;
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { Log.Warn("Reader message: " + e.GetType().Name); }
    }

    void NothingOver() { OnPicture = false; if (Over.Length == 0) return; Over = ""; OverChanged?.Invoke(); }
    /// <summary>Which file of this book an address is, and the place in it.</summary>
    (int Chapter, string Anchor)? Inside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "arctolite" || !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || !u.AbsolutePath.StartsWith("/" + _id + "/", StringComparison.Ordinal)) return null;
        var path = Uri.UnescapeDataString(u.AbsolutePath[(_id.Length + 2)..]); int i = _spine.FindIndex(s => string.Equals(s, path, StringComparison.OrdinalIgnoreCase)); return i < 0 ? null : (i, Uri.UnescapeDataString(u.Fragment.TrimStart('#')));
    }
    /// <summary>A link within the book was clicked: there, with the way back.</summary>
    void Follow(string url) { if (!_ready || Inside(url) is not { } to) return; Jumped?.Invoke(Place); GoToLink(new BookLink("", 0, new BookPlace { Chapter = to.Chapter }, to.Anchor.Length > 0 ? to.Anchor : null)); }
    /// <summary>A note kept in another file of the book: the page shows it, or follows the link when it isn't a short one.</summary>
    async void NoteFrom(string url, string id, bool sure)
    {
        if (Inside(url) is not { } to || SafeZip.Inside(_dir, _spine[to.Chapter]) is not { } file) return; int here = _chapter; string? text = null; try { text = await Task.Run(() => new FileInfo(file).Length > 20 << 20 ? null : File.ReadAllText(file)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (_closed || !_ready || here != _chapter) return; if (text is null) Follow(url); else Run($"arcOver.note({JsonSerializer.Serialize(text)}, {JsonSerializer.Serialize(url)}, {JsonSerializer.Serialize(id)}, {J(sure)})");
    }

    void OnGoing(WebGoing g)
    {
        if (!Uri.TryCreate(g.Url, UriKind.Absolute, out var u)) { g.Cancel = true; return; }
        // The book's own pages, and only this book's.
        if (u.Scheme == "arctolite" && u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/" + _id + "/", StringComparison.Ordinal))
        {
            if (!g.Main) return; var path = Uri.UnescapeDataString(u.AbsolutePath[(_id.Length + 2)..]); if (!_spine.Any(s => string.Equals(s, path, StringComparison.OrdinalIgnoreCase))) { g.Cancel = true; return; }
            if (g.Clicked) { Jumped?.Invoke(Place); _pendingJs = null; } _ready = false; return;
        }
        if (g.Url == "about:blank") return; g.Cancel = true; if (g.Clicked) Outside(g.Url);
    }
    /// <summary>A link out of the book, after a click: web addresses in the browser; a book beside a Markdown file here; any other file is only shown in Finder.</summary>
    void Outside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return; if (u.Scheme is "http" or "https" or "mailto") { _w.OpenOutside(url); return; }
        if (u.Scheme != "arctolite" || !u.Host.Equals(SrcHost, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(_book.Path) is not { } dir) return; var name = Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/')); int cut = name.IndexOf('/'); if (cut < 0 || SafeZip.Inside(dir, name[(cut + 1)..]) is not { } file || !File.Exists(file)) return;
        if (ReaderLibrary.KindOf(file) is not null) _w.OpenPath(file); else Mac.Reveal(file);
    }

    public void Close() { if (_closed) return; _closed = true; _pull?.Turner?.Off(); _pull = null; _ready = false; _where.Cancel(); Open.TryRemove(_id, out _); _web.Close(); }
}
