using Arctolite.Services;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Outline;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// A PDF's words and outline, read with PdfPig (Windows' own PDF engine only draws pages). Everything here runs on
/// background threads, one request at a time (the library isn't thread-safe). Pages are read once and remembered;
/// a page that can't be read counts as having no text, so one broken page never stops a search.
/// </summary>
public sealed class PdfText : IDisposable
{
    sealed class PageWords
    {
        public string Text = "";
        public int[] LetterOf = Array.Empty<int>();
        public PageRect[] Boxes = Array.Empty<PageRect>();
    }

    readonly PdfDocument _doc;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly PageWords?[] _pages;
    readonly CancellationTokenSource _closing = new();
    bool _disposed;

    public int PageCount => _pages.Length;
    /// <summary>The PDF's own table of contents (empty when it has none).</summary>
    public List<BookLink> Outline { get; } = new();
    /// <summary>True when no page has any text (a scan without OCR): search can't find anything.</summary>
    public bool LooksScanned { get; private set; }

    PdfText(PdfDocument doc)
    {
        _doc = doc;
        _pages = new PageWords?[doc.NumberOfPages];
    }

    /// <summary>Opens a PDF for reading its text, or null when it can't be (wrong or missing password, damaged file).</summary>
    public static Task<PdfText?> OpenAsync(string path, string? password) => Task.Run(() =>
    {
        try
        {
            var options = new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true };
            if (!string.IsNullOrEmpty(password)) options.Password = password;
            var doc = PdfDocument.Open(path, options);
            var text = new PdfText(doc);
            text.ReadOutline();
            return text;
        }
        catch (PdfDocumentEncryptedException ex) { Log.Info("PDF text (encrypted): " + ex.Message); return null; }
        catch (Exception ex) { Log.Info("PDF text: " + ex.Message); return null; }
    });

    void ReadOutline()
    {
        try
        {
            if (!_doc.TryGetBookmarks(out var bookmarks) || bookmarks is null) return;
            void Walk(IEnumerable<BookmarkNode> nodes, int depth)
            {
                foreach (var n in nodes)
                {
                    int page = n is DocumentBookmarkNode d ? d.PageNumber - 1 : FirstPage(n);
                    if (page >= 0 && page < _pages.Length && !string.IsNullOrWhiteSpace(n.Title))
                        Outline.Add(new BookLink(n.Title.Trim(), depth, new BookPlace { Page = page }));
                    Walk(n.Children, depth + 1);
                }
            }
            Walk(bookmarks.Roots, 0);
        }
        catch (Exception ex) { Log.Info("PDF outline: " + ex.Message); }
    }

    /// <summary>A heading without a page of its own goes to its first child's page.</summary>
    static int FirstPage(BookmarkNode n)
    {
        foreach (var c in n.Children)
        {
            if (c is DocumentBookmarkNode d) return d.PageNumber - 1;
            int p = FirstPage(c);
            if (p >= 0) return p;
        }
        return -1;
    }

    /// <summary>Reads one page's letters (call holding the gate, off the UI thread).</summary>
    PageWords Read(int index)
    {
        if (_pages[index] is { } known) return known;
        var words = new PageWords();
        try
        {
            var page = _doc.GetPage(index + 1);
            var crop = page.CropBox.Bounds;
            int rotation = page.Rotation.Value;
            var glyphs = page.Letters.Select(l => new PdfGeometry.Glyph(l.Value ?? "", l.GlyphRectangle.Left, l.GlyphRectangle.Bottom, l.GlyphRectangle.Right, l.GlyphRectangle.Top)).ToList();
            var (text, letterOf) = PdfGeometry.Join(glyphs);
            words.Text = text;
            words.LetterOf = letterOf;
            words.Boxes = glyphs.Select(g => PdfGeometry.Normalize(g.Left, g.Bottom, g.Right, g.Top, crop.Left, crop.Bottom, crop.Right, crop.Top, rotation)).ToArray();
        }
        catch (Exception ex) { Log.Info($"PDF text page {index + 1}: " + ex.Message); }
        _pages[index] = words;
        return words;
    }

    /// <summary>Reads every page's text in the background (so the first search is quick). Stops when the book closes.</summary>
    public Task WarmUpAsync() => Task.Run(async () =>
    {
        var ct = _closing.Token;
        for (int i = 0; i < _pages.Length && !ct.IsCancellationRequested; i++)
        {
            if (_pages[i] is not null) continue;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try { if (!_disposed) Read(i); }
            finally { _gate.Release(); }
        }
        if (!ct.IsCancellationRequested) LooksScanned = _pages.All(p => p is null || p.Text.Trim().Length == 0);
    });

    /// <summary>Every place <paramref name="query"/> appears (up to 300), with the page and the words around it.</summary>
    public Task<List<BookHit>> SearchAsync(string query) => Task.Run(async () =>
    {
        var hits = new List<BookHit>();
        var ct = _closing.Token;
        for (int i = 0; i < _pages.Length && hits.Count < 300 && !ct.IsCancellationRequested; i++)
        {
            PageWords words;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_disposed) break;
                words = Read(i);
            }
            finally { _gate.Release(); }
            var found = BookText.Find(words.Text, query, 300 - hits.Count);
            for (int n = 0; n < found.Count; n++)
                hits.Add(new BookHit(found[n].Snippet, $"Page {i + 1}", new BookPlace { Page = i, Fraction = i / (double)Math.Max(1, _pages.Length) }, query, n));
        }
        return hits;
    });

    /// <summary>The boxes (one per line) of the <paramref name="nth"/> match of <paramref name="query"/> on a page.</summary>
    public Task<List<PageRect>> MatchBoxesAsync(int page, string query, int nth) => Task.Run(async () =>
    {
        if (page < 0 || page >= _pages.Length) return new List<PageRect>();
        PageWords words;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return new List<PageRect>();
            words = Read(page);
        }
        finally { _gate.Release(); }
        var found = BookText.Find(words.Text, query, nth + 1);
        if (found.Count == 0) return new List<PageRect>();
        int start = found[Math.Min(nth, found.Count - 1)].Index;
        var boxes = new List<PageRect>();
        int lastLetter = -1;
        for (int c = start; c < Math.Min(words.LetterOf.Length, start + query.Length); c++)
        {
            int letter = words.LetterOf[c];
            if (letter < 0 || letter == lastLetter || letter >= words.Boxes.Length) continue;
            lastLetter = letter;
            boxes.Add(words.Boxes[letter]);
        }
        return PdfGeometry.Lines(boxes);
    });

    /// <summary>
    /// The words between two points on a page (fractions of the page, in either order), for highlighting: their place
    /// in the page's text, the words around them and one box per line. Null when the page has no text there.
    /// </summary>
    public Task<PdfSelection?> SelectAsync(int page, double ax, double ay, double bx, double by) => Task.Run(async () =>
    {
        if (page < 0 || page >= _pages.Length) return null;
        PageWords words;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return null;
            words = Read(page);
        }
        finally { _gate.Release(); }
        if (words.Boxes.Length == 0) return null;
        int la = PdfGeometry.Nearest(words.Boxes, ax, ay), lb = PdfGeometry.Nearest(words.Boxes, bx, by);
        if (la < 0 || lb < 0) return null;
        var (start, end) = PdfGeometry.CharRange(words.LetterOf, la, lb);
        if (end <= start) return null;
        int lo = Math.Min(la, lb), hi = Math.Max(la, lb);
        var lines = PdfGeometry.Lines(Enumerable.Range(lo, hi - lo + 1).Where(i => i < words.Boxes.Length).Select(i => words.Boxes[i]));
        var t = words.Text;
        return new PdfSelection(start, end, t[start..end].Trim(), t[Math.Max(0, start - 32)..start], t[end..Math.Min(t.Length, end + 32)], lines);
    });

    public void Dispose()
    {
        _closing.Cancel();
        // Wait for whatever is reading to finish before the document goes (off the UI thread).
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try { _disposed = true; _doc.Dispose(); }
            catch { }
            finally { _gate.Release(); }
        });
    }
}

/// <summary>Words picked on a PDF page for a highlight.</summary>
public sealed record PdfSelection(int Start, int End, string Quote, string Prefix, string Suffix, List<PageRect> Lines);
