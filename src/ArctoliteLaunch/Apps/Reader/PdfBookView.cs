using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Services;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// PDFs, drawn by Windows' own PDF engine (Windows.Data.Pdf). Pages are rendered in the background at the size and
/// zoom they're shown (sharp at any zoom, on any display scale), a few at a time, and kept in a small cache.
/// Two layouts: a page at a time (swipe or tap the edges to turn, pinch or Ctrl+wheel to zoom, drag to pan,
/// double-tap to zoom in) or one long scroll. Windows' PDF engine only draws pages, so
/// <see cref="PdfText"/> (PdfPig) reads the text and outline in the background, for search (with the matches
/// highlighted on the page) and Contents.
/// </summary>
public sealed class PdfBookView : Grid, IBookView, IAnnotatable, IAutoScroll
{
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Dictionary<(int page, int width, bool dark), BitmapSource> _cache = new();
    readonly LinkedList<(int, int, bool)> _order = new();
    PdfDocument? _doc;
    List<Size> _sizes = new();
    ReaderSettings _s = null!;
    BookEntry _book = null!;
    int _page;
    bool _closed;

    // Page-at-a-time.
    readonly Grid _stage = new() { ClipToBounds = true, Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null };
    readonly Border _sheet = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.White };
    readonly Image _img = new() { Stretch = Stretch.Fill };
    /// <summary>Search highlights over the page (positions are fractions of the page, so they follow zoom).</summary>
    readonly Canvas _marks = new() { IsHitTestVisible = false };
    static readonly Brush MarkBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A)));
    static Brush Freeze(Brush b) { b.Freeze(); return b; }
    PdfText? _text;
    Task<PdfText?>? _textTask;
    (int page, List<PageRect> boxes)? _highlight;
    readonly ScaleTransform _zoomT = new(1, 1);
    readonly TranslateTransform _panT = new();
    double _zoom = 1;
    int _renderVersion;
    readonly DispatcherTimer _sharpen = new() { Interval = TimeSpan.FromMilliseconds(160) };

    // Scrolling.
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.Both, Focusable = true, Visibility = Visibility.Collapsed };
    readonly StackPanel _column = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 54, 0, 70) };
    readonly List<Border> _frames = new();
    double _scrollZoom = 1;
    readonly DispatcherTimer _scrollRender = new() { Interval = TimeSpan.FromMilliseconds(90) };

    public event Action? Moved;
    public event Action? CenterTapped;
    public event Action<string>? Failed;
    /// <summary>Words were picked with the highlighter (their text) or the pick went away (null).</summary>
    public event Action<string?>? SelectionChanged;
    /// <summary>A highlight on the page was tapped (its id).</summary>
    public event Action<string>? HighlightTapped;

    PdfSelection? _sel;
    int _selPage = -1, _selVersion;
    bool _highlighting;
    static readonly Dictionary<string, Brush> HlBrushes = new();
    static readonly Brush SelBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x55, 0x0A, 0x84, 0xFF)));

    /// <summary>Highlighter on: dragging over the page picks words instead of turning or panning.</summary>
    public bool Highlighting
    {
        get => _highlighting;
        set { _highlighting = value; if (!value && _sel is null) return; ClearSelection(); }
    }

    static Brush HlBrush(string color)
    {
        if (HlBrushes.TryGetValue(color, out var b)) return b;
        var c = (Color)ColorConverter.ConvertFromString(Arctolite.Core.Apps.Reader.HighlightColors.Hex(color));
        b = Freeze(new SolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B)));
        HlBrushes[color] = b;
        return b;
    }

    Seen.FrameLoop? _autoLoop;

    public PdfBookView()
    {
        var sheetContent = new Grid();
        sheetContent.Children.Add(_img);
        sheetContent.Children.Add(_marks);
        _sheet.Child = sheetContent;
        _sheet.SizeChanged += (_, _) => DrawMarks(_marks, _page, _sheet.ActualWidth, _sheet.ActualHeight);
        _sheet.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
        var tg = new TransformGroup();
        tg.Children.Add(_zoomT);
        tg.Children.Add(_panT);
        _sheet.RenderTransform = tg;
        _sheet.RenderTransformOrigin = new Point(0.5, 0.5);
        RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
        _stage.Children.Add(_sheet);
        Children.Add(_stage);
        _scroll.Content = _column;
        Music.Kit.NoBounce(_scroll);
        HorizontalScroll.Enable(_scroll); // a zoomed page: touchpad sideways swipes
        Children.Add(_scroll);

        _stage.SizeChanged += (_, _) => { if (!_s?.PdfScroll ?? false) LayoutPage(); };
        _sharpen.Tick += (_, _) => { _sharpen.Stop(); RenderCurrent(); };
        WireStage();

        _scroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0 || e.ViewportWidthChange != 0 || e.ExtentHeightChange != 0) { _scrollRender.Stop(); _scrollRender.Start(); }
            if (e.VerticalChange != 0) TrackScrollPage();
        };
        _scroll.SizeChanged += (_, e) => { if (_s?.PdfScroll == true && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) LayoutColumn(keep: true); };
        _scrollRender.Tick += (_, _) => { _scrollRender.Stop(); RenderVisible(); };
        WireScroll();
    }

    public FrameworkElement Element => this;
    public int PageCount => _sizes.Count;
    public BookPlace Place => new() { Page = _page, Fraction = _sizes.Count == 0 ? 0 : _page / (double)_sizes.Count };
    public double Progress => _sizes.Count <= 1 ? 1 : _page / (double)(_sizes.Count - 1);
    public string Status => $"Page {_page + 1} of {_sizes.Count}";
    /// <summary>The PDF's own outline (empty until it has been read, or when the PDF has none).</summary>
    public IReadOnlyList<BookLink> Contents => (IReadOnlyList<BookLink>?)_text?.Outline ?? Array.Empty<BookLink>();

    /// <summary>Waits (briefly) for the outline to be read, for the Contents sheet.</summary>
    public async Task WhenTextReady(int maxMs = 1500)
    {
        if (_textTask is null || _textTask.IsCompleted) return;
        await Task.WhenAny(_textTask, Task.Delay(maxMs));
    }

    /// <summary>Null when the PDF's text couldn't be read (damaged, or protected in a way the text reader can't open).</summary>
    public Task<List<BookHit>>? Search(string query)
    {
        if (_textTask is null) return null;
        if (_textTask.IsCompletedSuccessfully && _textTask.Result is null) return null;
        return SearchWhenReady(query);
    }

    async Task<List<BookHit>> SearchWhenReady(string query)
    {
        var text = await _textTask!;
        return text is null ? new List<BookHit>() : await text.SearchAsync(query);
    }

    /// <summary>True when the PDF seems to be scanned pictures with no text to search.</summary>
    public bool LooksScanned => _text?.LooksScanned == true;

    public async void GoToHit(BookHit hit)
    {
        int page = hit.Place.Page;
        ShowPage(page, 0);
        if (_text is null) return;
        try
        {
            var boxes = await _text.MatchBoxesAsync(page, hit.Query, hit.Nth);
            if (_closed || _page != page) return;
            _highlight = (page, boxes);
            DrawAllMarks();
            if (_s.PdfScroll && boxes.Count > 0) ScrollToPage(page, boxes[0].Top);
        }
        catch (Exception ex) { Log.Info("PDF highlight: " + ex.Message); }
    }

    void DrawAllMarks()
    {
        DrawMarks(_marks, _page, _sheet.ActualWidth, _sheet.ActualHeight);
        for (int i = 0; i < _frames.Count; i++)
            if (_frames[i].Child is Grid g && g.Children.Count > 1 && g.Children[1] is Canvas c) DrawMarks(c, i, _frames[i].Width, _frames[i].Height);
    }

    void DrawMarks(Canvas canvas, int page, double w, double h)
    {
        canvas.Children.Clear();
        if (double.IsNaN(w) || w <= 0 || h <= 0) return;
        void Box(double l, double t, double r, double b, Brush brush, double pad)
        {
            var rect = new Border { Background = brush, CornerRadius = new CornerRadius(2), Width = Math.Max(2, (r - l) * w + 2 * pad), Height = Math.Max(2, (b - t) * h + 2 * pad) };
            Canvas.SetLeft(rect, l * w - pad);
            Canvas.SetTop(rect, t * h - pad);
            canvas.Children.Add(rect);
        }
        if (_book is not null)
            foreach (var a in _book.Highlights)
                if (a.Page == page)
                    foreach (var r in a.Rects) Box(r.L, r.T, r.R, r.B, HlBrush(a.Color), 1);
        if (_sel is { } sel && _selPage == page)
            foreach (var b in sel.Lines) Box(b.Left, b.Top, b.Right, b.Bottom, SelBrush, 1);
        if (_highlight is { } hl && hl.page == page)
            foreach (var b in hl.boxes) Box(b.Left, b.Top, b.Right, b.Bottom, MarkBrush, 2);
    }

    // ───────── highlights ─────────

    /// <summary>A point on the stage as fractions of the page shown (null when it's off the page).</summary>
    Point? PageFraction(Point stagePoint)
    {
        if (_sheet.ActualWidth <= 0 || _sheet.ActualHeight <= 0) return null;
        var q = _stage.TranslatePoint(stagePoint, _sheet);
        return new Point(Math.Clamp(q.X / _sheet.ActualWidth, -0.05, 1.05), Math.Clamp(q.Y / _sheet.ActualHeight, -0.05, 1.05));
    }

    Point? _selFrom;

    async void PickWords(Point from, Point to)
    {
        if (_text is null) { Failed?.Invoke(LooksScanned ? "This PDF is scanned pictures with no text to highlight." : "This PDF's text is still being read…"); return; }
        int version = ++_selVersion, page = _page;
        try
        {
            var sel = await _text.SelectAsync(page, from.X, from.Y, to.X, to.Y);
            if (version != _selVersion || _closed || page != _page) return;
            _sel = sel;
            _selPage = page;
            DrawAllMarks();
            SelectionChanged?.Invoke(sel?.Quote is { Length: > 0 } q ? q : null);
        }
        catch (Exception ex) { Log.Info("PDF select: " + ex.Message); }
    }

    public bool HasSelection => _sel is not null;

    public void ClearSelection()
    {
        _selVersion++;
        bool had = _sel is not null;
        _sel = null;
        _selPage = -1;
        if (had) { DrawAllMarks(); SelectionChanged?.Invoke(null); }
    }

    /// <summary>Highlights the words picked with the highlighter.</summary>
    public Arctolite.Core.Apps.Reader.BookAnnotation? HighlightSelection(string color)
    {
        if (_sel is not { } sel || _book is null || _selPage < 0) return null;
        var now = DateTime.UtcNow;
        var a = new Arctolite.Core.Apps.Reader.BookAnnotation
        {
            Chapter = -1, Page = _selPage, Quote = sel.Quote, Prefix = sel.Prefix, Suffix = sel.Suffix, Offset = sel.Start,
            Rects = sel.Lines.Select(r => new Arctolite.Core.Apps.Reader.AnnotationRect { L = r.Left, T = r.Top, R = r.Right, B = r.Bottom }).ToList(),
            Color = color, Label = $"Page {_selPage + 1}", Created = now, Modified = now,
        };
        _book.Annotations.Add(a);
        ClearSelection();
        DrawAllMarks();
        return a;
    }

    public void RefreshMarks() => DrawAllMarks();

    public void GoToAnnotation(Arctolite.Core.Apps.Reader.BookAnnotation a)
    {
        if (a.Page < 0) return;
        ShowPage(a.Page, 0);
        if (_s.PdfScroll && a.Rects.Count > 0) ScrollToPage(a.Page, a.Rects[0].T);
    }

    /// <summary>The highlight under a point on the stage, if any.</summary>
    string? HighlightAt(Point stagePoint)
    {
        if (_book is null || PageFraction(stagePoint) is not { } f) return null;
        foreach (var a in _book.Highlights)
            if (a.Page == _page && a.Rects.Any(r => f.X >= r.L - 0.005 && f.X <= r.R + 0.005 && f.Y >= r.T - 0.005 && f.Y <= r.B + 0.005)) return a.Id;
        return null;
    }

    /// <summary>Opens the PDF; <paramref name="password"/> for protected files (a wrong one throws <see cref="UnauthorizedAccessException"/>).</summary>
    public async Task OpenAsync(BookEntry book, ReaderSettings s) => await OpenAsync(book, s, null);

    public async Task OpenAsync(BookEntry book, ReaderSettings s, string? password)
    {
        _book = book;
        _s = s;
        var file = await StorageFile.GetFileFromPathAsync(book.Path);
        try { _doc = password is null ? await PdfDocument.LoadFromFileAsync(file) : await PdfDocument.LoadFromFileAsync(file, password); }
        catch (Exception ex) when ((uint)ex.HResult == 0x8007052B || ex.HResult == unchecked((int)0x8007052B)) { throw new UnauthorizedAccessException("password", ex); }
        int n = (int)_doc.PageCount;
        if (n == 0) throw new InvalidDataException("This PDF has no pages.");
        // Every page starts with the first page's shape; each is corrected when it's drawn.
        using (var first = _doc.GetPage(0)) _sizes = Enumerable.Repeat(new Size(Math.Max(1, first.Size.Width), Math.Max(1, first.Size.Height)), n).ToList();
        book.PageCount = n;
        _page = Math.Clamp(book.Place.Page, 0, n - 1);
        Apply(s);
        if (book.Cover is null) _ = MakeCover(book);
        // The text and outline (for search and Contents) are read in the background.
        _textTask = PdfText.OpenAsync(book.Path, password);
        _ = LoadText();
    }

    async Task LoadText()
    {
        try
        {
            _text = await _textTask!;
            if (_closed) { _text?.Dispose(); _text = null; return; }
            if (_text is not null) _ = _text.WarmUpAsync();
        }
        catch (Exception ex) { Log.Info("PDF text: " + ex.Message); }
    }

    async Task MakeCover(BookEntry book)
    {
        try
        {
            var bmp = await Render(0, 360, false);
            if (bmp is null) return;
            var dir = ReaderLibrary.Shared.CoverDir;
            Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, book.Id + ".png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) enc.Save(f);
            book.Cover = file;
            ReaderLibrary.Shared.Notify();
        }
        catch (Exception ex) { Log.Warn("PDF cover: " + ex.Message); }
    }

    bool Dark => _s.PdfDark && _s.PageTheme is ReadTheme.Dark or ReadTheme.Oled;

    /// <summary>Draws one page <paramref name="widthPx"/> pixels wide (cached). Only one page is drawn at a time.</summary>
    public async Task<BitmapSource?> Render(int index, int widthPx, bool? dark = null)
    {
        if (_doc is null || _closed || index < 0 || index >= _sizes.Count) return null;
        bool d = dark ?? Dark;
        widthPx = Math.Clamp(widthPx, 16, 4000);
        // Reuse a cached copy within 10% of the size wanted.
        foreach (var k in _cache.Keys)
            if (k.page == index && k.dark == d && k.width >= widthPx * 0.9 && k.width <= widthPx * 1.6) return _cache[k];
        await _gate.WaitAsync();
        try
        {
            if (_closed) return null;
            byte[] bytes;
            using (var page = _doc.GetPage((uint)index))
            {
                var size = new Size(Math.Max(1, page.Size.Width), Math.Max(1, page.Size.Height));
                if (Math.Abs(size.Width / size.Height - _sizes[index].Width / _sizes[index].Height) > 0.01)
                {
                    _sizes[index] = size;
                    SizeCorrected(index);
                }
                using var stream = new InMemoryRandomAccessStream();
                var opts = new PdfPageRenderOptions { DestinationWidth = (uint)widthPx, BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255) };
                await page.RenderToStreamAsync(stream, opts);
                bytes = new byte[stream.Size];
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }
            var bmp = await Task.Run(() => Decode(bytes, d));
            var key = (index, widthPx, d);
            _cache[key] = bmp;
            _order.AddLast(key);
            // At most 14 pages and about 300 MB of pixels.
            while (_order.Count > 14 || (_order.Count > 2 && _cache.Values.Sum(c => (long)c.PixelWidth * c.PixelHeight * 4) > 300_000_000)) { _cache.Remove(_order.First!.Value); _order.RemoveFirst(); }
            return bmp;
        }
        catch (Exception ex) { Log.Warn($"PDF page {index + 1}: " + ex.Message); return null; }
        finally { _gate.Release(); }
    }

    /// <summary>PNG bytes to a frozen bitmap; for dark pages, light and dark swapped onto a soft black.</summary>
    static BitmapSource Decode(byte[] png, bool dark)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = new MemoryStream(png);
        bi.EndInit();
        bi.Freeze();
        if (!dark) return bi;
        var conv = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        conv.CopyPixels(px, stride, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = (byte)(24 + (255 - px[i]) * 206 / 255);
            px[i + 1] = (byte)(24 + (255 - px[i + 1]) * 206 / 255);
            px[i + 2] = (byte)(24 + (255 - px[i + 2]) * 206 / 255);
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        result.Freeze();
        return result;
    }

    void SizeCorrected(int index)
    {
        if (_s.PdfScroll) { if (index < _frames.Count) SizeFrame(index); }
        else if (index == _page) LayoutPage();
    }

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public void Apply(ReaderSettings s)
    {
        bool modeChanged = _s is null || _s.PdfScroll != s.PdfScroll || _frames.Count == 0 && s.PdfScroll;
        _s = s;
        if (double.IsFinite(s.PdfZoom) && Math.Abs(s.PdfZoom - _scrollZoom) > 0.001) { _scrollZoom = Math.Clamp(s.PdfZoom, 0.5, 4); modeChanged = true; }
        var bg = WebBookView.PageBackground(s.PageTheme);
        Background = new SolidColorBrush(bg);
        _sheet.Background = Dark ? new SolidColorBrush(Color.FromRgb(24, 24, 24)) : Brushes.White;
        _stage.Visibility = s.PdfScroll ? Visibility.Collapsed : Visibility.Visible;
        _scroll.Visibility = s.PdfScroll ? Visibility.Visible : Visibility.Collapsed;
        if (s.PdfScroll)
        {
            if (modeChanged || _frames.Count != _sizes.Count) LayoutColumn(keep: false);
            foreach (var f in _frames) f.Background = _sheet.Background;
            ScrollToPage(_page);
            RenderVisible(force: true);
        }
        else
        {
            ResetZoom();
            LayoutPage();
            RenderCurrent();
        }
    }

    // ───────── page at a time ─────────

    Size FitSize()
    {
        double w = Math.Max(50, _stage.ActualWidth - 32), h = Math.Max(50, _stage.ActualHeight - 100);
        if (_sizes.Count == 0) return new Size(w, h);
        var p = _sizes[_page];
        double k = Math.Min(w / p.Width, h / p.Height);
        return new Size(p.Width * k, p.Height * k);
    }

    void LayoutPage()
    {
        if (_sizes.Count == 0 || _stage.ActualWidth <= 0) return;
        var fit = FitSize();
        _sheet.Width = fit.Width;
        _sheet.Height = fit.Height;
        _sheet.Margin = new Thickness(0, 30, 0, 40);
        _sharpen.Stop();
        _sharpen.Start();
    }

    async void RenderCurrent()
    {
        if (_doc is null || _s.PdfScroll) return;
        int version = ++_renderVersion;
        int page = _page;
        var fit = FitSize();
        var bmp = await Render(page, (int)(fit.Width * _zoom * Dpi));
        if (version != _renderVersion || bmp is null) return;
        _img.Source = bmp;
        // Get the neighbours ready for a quick turn.
        _ = Render(page + 1, (int)(fit.Width * Dpi));
        _ = Render(page - 1, (int)(fit.Width * Dpi));
    }

    void ShowPage(int page, int direction)
    {
        if (_sizes.Count == 0) return;
        page = Math.Clamp(page, 0, _sizes.Count - 1);
        if (_s.PdfScroll) { _page = page; ScrollToPage(page); Moved?.Invoke(); return; }
        if (page == _page) { SpringBack(); return; }
        void Change()
        {
            _page = page;
            _highlight = null;
            if (_sel is not null) ClearSelection();
            _marks.Children.Clear();
            ResetZoom();
            // A cached copy of the page shows at once.
            var cached = _cache.Where(k => k.Key.page == page && k.Key.dark == Dark).Select(k => k.Value).FirstOrDefault();
            _img.Source = cached;
            LayoutPage();
            RenderCurrent();
            Moved?.Invoke();
        }
        var turn = direction == 0 ? Arctolite.Core.Apps.Reader.PageTurn.None : _s.Turn;
        if (turn == Arctolite.Core.Apps.Reader.PageTurn.Curl)
        {
            PageTurner.Curl(this, _stage, direction, WebBookView.PageBackground(_s.PageTheme), Change);
            return;
        }
        Change();
        // Slide: in from the side you turned towards.
        if (turn == Arctolite.Core.Apps.Reader.PageTurn.Slide) Anim.To(_panT, TranslateTransform.XProperty, 0, 260, Anim.Decelerate, from: direction * Math.Min(220, _stage.ActualWidth / 3));
    }

    void ResetZoom()
    {
        _zoom = 1;
        Anim.Set(_zoomT, ScaleTransform.ScaleXProperty, 1);
        Anim.Set(_zoomT, ScaleTransform.ScaleYProperty, 1);
        Anim.Set(_panT, TranslateTransform.XProperty, 0);
        Anim.Set(_panT, TranslateTransform.YProperty, 0);
    }

    void SpringBack()
    {
        Anim.To(_panT, TranslateTransform.XProperty, 0, 260, Anim.Spring);
        if (_zoom <= 1.001) Anim.To(_panT, TranslateTransform.YProperty, 0, 260, Anim.Spring);
    }

    void SetZoom(double zoom, Point around)
    {
        zoom = Math.Clamp(zoom, 1, 6);
        double old = _zoom;
        _zoom = zoom;
        // Keep the point under the fingers (or pointer) where it is.
        var c = new Point(_stage.ActualWidth / 2, _stage.ActualHeight / 2);
        double k = zoom / old;
        double x = _panT.X, y = _panT.Y;
        x = (x - (around.X - c.X)) * k + (around.X - c.X);
        y = (y - (around.Y - c.Y)) * k + (around.Y - c.Y);
        Anim.Set(_zoomT, ScaleTransform.ScaleXProperty, zoom);
        Anim.Set(_zoomT, ScaleTransform.ScaleYProperty, zoom);
        if (zoom <= 1.001) { x = 0; y = 0; }
        Anim.Set(_panT, TranslateTransform.XProperty, x);
        Anim.Set(_panT, TranslateTransform.YProperty, y);
        ClampPan();
        _sharpen.Stop();
        _sharpen.Start();
    }

    void ClampPan()
    {
        double maxX = Math.Max(0, (_sheet.ActualWidth * _zoom - _stage.ActualWidth) / 2 + 40);
        double maxY = Math.Max(0, (_sheet.ActualHeight * _zoom - _stage.ActualHeight) / 2 + 40);
        if (_zoom <= 1.001) return;
        Anim.Set(_panT, TranslateTransform.XProperty, Math.Clamp(_panT.X, -maxX, maxX));
        Anim.Set(_panT, TranslateTransform.YProperty, Math.Clamp(_panT.Y, -maxY, maxY));
    }

    void Tap(Point p)
    {
        if (HighlightAt(p) is { } id) { HighlightTapped?.Invoke(id); return; }
        double x = p.X / Math.Max(1, _stage.ActualWidth);
        if (_zoom > 1.001) { if (x < 0.12) Prev(); else if (x > 0.88) Next(); else CenterTapped?.Invoke(); return; }
        if (x < 0.25) Prev();
        else if (x > 0.75) Next();
        else CenterTapped?.Invoke();
    }

    DateTime _lastTap = DateTime.MinValue;
    Point _lastTapAt;

    /// <summary>A tap, or a double-tap that zooms in to 2.5× (and back out).</summary>
    void TapOrDouble(Point p)
    {
        var now = DateTime.Now;
        if ((now - _lastTap).TotalMilliseconds < 320 && (p - _lastTapAt).Length < 40)
        {
            _lastTap = DateTime.MinValue;
            _tapTimer?.Stop();
            if (_zoom > 1.05) { ResetZoom(); _sharpen.Start(); } else SetZoom(2.5, p);
            return;
        }
        _lastTap = now;
        _lastTapAt = p;
        // Wait a moment to see whether a second tap follows.
        _tapTimer?.Stop();
        _tapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _tapTimer.Tick += (_, _) => { _tapTimer!.Stop(); Tap(p); };
        _tapTimer.Start();
    }

    DispatcherTimer? _tapTimer;

    void WireStage()
    {
        // Touch: pinch to zoom, drag to pan when zoomed, swipe to turn when not.
        _stage.IsManipulationEnabled = true;
        double swipeX = 0;
        DateTime downAt = default;
        _stage.ManipulationStarting += (_, e) =>
        {
            e.ManipulationContainer = _stage;
            e.Mode = _highlighting ? ManipulationModes.Translate : ManipulationModes.All;
            _selFrom = null;
            swipeX = 0;
            downAt = DateTime.Now;
            e.Handled = true;
        };
        _stage.ManipulationDelta += (_, e) =>
        {
            var d = e.DeltaManipulation;
            if (_highlighting)
            {
                // The highlighter: the finger picks words from where it went down to where it is.
                var start = e.ManipulationOrigin - e.CumulativeManipulation.Translation;
                if (_selFrom is null && PageFraction(start) is { } f0) _selFrom = f0;
                if (_selFrom is { } from && PageFraction(e.ManipulationOrigin) is { } f1) PickWords(from, f1);
                e.Handled = true;
                return;
            }
            if (Math.Abs(d.Scale.X - 1) > 0.001) SetZoom(_zoom * d.Scale.X, e.ManipulationOrigin);
            if (_zoom > 1.001)
            {
                Anim.Set(_panT, TranslateTransform.XProperty, _panT.X + d.Translation.X);
                Anim.Set(_panT, TranslateTransform.YProperty, _panT.Y + d.Translation.Y);
                ClampPan();
            }
            else
            {
                swipeX += d.Translation.X;
                Anim.Set(_panT, TranslateTransform.XProperty, swipeX * 0.6);
            }
            e.Handled = true;
        };
        _stage.ManipulationInertiaStarting += (_, e) => { if (_highlighting) { e.Cancel(); return; } e.TranslationBehavior.DesiredDeceleration = 0.004; e.Handled = true; };
        _stage.ManipulationCompleted += (_, e) =>
        {
            var t = e.TotalManipulation.Translation;
            if (_highlighting)
            {
                // A tap with the highlighter picks the word under it.
                if (_selFrom is null && PageFraction(e.ManipulationOrigin) is { } f) PickWords(f, f);
                _selFrom = null;
                e.Handled = true;
                return;
            }
            bool tap = Math.Abs(t.X) < 10 && Math.Abs(t.Y) < 10 && Math.Abs(e.TotalManipulation.Scale.X - 1) < 0.02 && (DateTime.Now - downAt).TotalMilliseconds < 450;
            if (tap) { SpringBack(); TapOrDouble(e.ManipulationOrigin); }
            else if (_zoom <= 1.001)
            {
                if (swipeX < -70) Next();
                else if (swipeX > 70) Prev();
                else SpringBack();
            }
            e.Handled = true;
        };

        // Mouse: click the edges to turn, drag to pan when zoomed, wheel turns (Ctrl+wheel zooms).
        Point down = default, panStart = default;
        bool dragging = false;
        _stage.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            down = e.GetPosition(_stage);
            panStart = new Point(_panT.X, _panT.Y);
            dragging = true;
            _stage.CaptureMouse();
            _stage.Focus();
            _selFrom = _highlighting ? PageFraction(down) : null;
        };
        _stage.MouseMove += (_, e) =>
        {
            if (dragging && _highlighting)
            {
                if (_selFrom is { } from && PageFraction(e.GetPosition(_stage)) is { } to && (e.GetPosition(_stage) - down).Length > 4) PickWords(from, to);
                return;
            }
            if (!dragging || _zoom <= 1.001) return;
            var p = e.GetPosition(_stage);
            Anim.Set(_panT, TranslateTransform.XProperty, panStart.X + p.X - down.X);
            Anim.Set(_panT, TranslateTransform.YProperty, panStart.Y + p.Y - down.Y);
            ClampPan();
        };
        _stage.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            _stage.ReleaseMouseCapture();
            var p = e.GetPosition(_stage);
            if (_highlighting)
            {
                if (_selFrom is { } from && PageFraction(p) is { } to) PickWords(from, to);
                _selFrom = null;
                return;
            }
            if ((p - down).Length < 6) TapOrDouble(p);
        };
        DateTime wheelAt = DateTime.MinValue;
        _stage.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { SetZoom(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), e.GetPosition(_stage)); return; }
            if (_zoom > 1.001)
            {
                Anim.Set(_panT, TranslateTransform.YProperty, _panT.Y + e.Delta * 0.6);
                ClampPan();
                return;
            }
            if ((DateTime.Now - wheelAt).TotalMilliseconds < 300) return;
            wheelAt = DateTime.Now;
            if (e.Delta < 0) Next(); else Prev();
        };
    }

    // ───────── scrolling ─────────

    double ColumnWidth => Math.Max(200, Math.Min(_scroll.ViewportWidth > 0 ? _scroll.ViewportWidth : ActualWidth, 1100) - 40) * _scrollZoom;

    void LayoutColumn(bool keep)
    {
        double rel = keep && _scroll.ExtentHeight > 0 ? _scroll.VerticalOffset / _scroll.ExtentHeight : -1;
        if (_frames.Count != _sizes.Count)
        {
            _column.Children.Clear();
            _frames.Clear();
            for (int i = 0; i < _sizes.Count; i++)
            {
                var f = new Border { Background = _sheet.Background, Margin = new Thickness(0, 0, 0, 14), Child = FrameContent() };
                f.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.25, RenderingBias = RenderingBias.Performance };
                _frames.Add(f);
                _column.Children.Add(f);
            }
        }
        for (int i = 0; i < _frames.Count; i++) SizeFrame(i);
        DrawAllMarks();
        if (rel >= 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _scroll.ScrollToVerticalOffset(rel * _scroll.ExtentHeight));
    }

    static Grid FrameContent()
    {
        var g = new Grid();
        g.Children.Add(new Image { Stretch = Stretch.Fill });
        g.Children.Add(new Canvas { IsHitTestVisible = false });
        return g;
    }

    Image FrameImage(int i) => (Image)((Grid)_frames[i].Child).Children[0];

    void SizeFrame(int i)
    {
        double w = ColumnWidth;
        _frames[i].Width = w;
        _frames[i].Height = w * _sizes[i].Height / _sizes[i].Width;
    }

    /// <summary>Scrolls to a page (and <paramref name="within"/>: how far down it, 0 – 1, a third of the way down the screen).</summary>
    void ScrollToPage(int page, double within = 0)
    {
        if (page < 0 || page >= _frames.Count) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            double y = 0;
            for (int i = 0; i < page; i++) y += _frames[i].Height + 14;
            y += _column.Margin.Top - 8;
            if (within > 0) y += within * _frames[page].Height - _scroll.ViewportHeight / 3;
            _scroll.ScrollToVerticalOffset(Math.Max(0, y));
        });
    }

    void TrackScrollPage()
    {
        double mid = _scroll.VerticalOffset + _scroll.ViewportHeight * 0.4 - _column.Margin.Top, y = 0;
        int page = 0;
        for (int i = 0; i < _frames.Count; i++)
        {
            y += _frames[i].Height + 14;
            if (y > mid) { page = i; break; }
            page = i;
        }
        if (page != _page) { _page = page; Moved?.Invoke(); }
    }

    async void RenderVisible(bool force = false)
    {
        if (!_s.PdfScroll || _frames.Count == 0) return;
        int version = ++_renderVersion;
        double top = _scroll.VerticalOffset - _column.Margin.Top, bottom = top + _scroll.ViewportHeight, y = 0;
        var visible = new List<int>();
        for (int i = 0; i < _frames.Count; i++)
        {
            double h = _frames[i].Height + 14;
            if (y + h >= top - 400 && y <= bottom + 400) visible.Add(i);
            y += h;
            if (y > bottom + 400) break;
        }
        // Let go of pictures far away (memory).
        for (int i = 0; i < _frames.Count; i++)
            if (!visible.Contains(i) && FrameImage(i) is { Source: not null } far && Math.Abs(i - _page) > 6) far.Source = null;
        int px = (int)(ColumnWidth * Dpi);
        foreach (var i in visible.OrderBy(i => Math.Abs(i - _page)))
        {
            if (version != _renderVersion && !force) return;
            var img = FrameImage(i);
            if (img.Source is BitmapSource b && b.PixelWidth >= px * 0.9 && b.PixelWidth <= px * 1.6) continue;
            var bmp = await Render(i, px);
            if (bmp is not null && i < _frames.Count) FrameImage(i).Source = bmp;
        }
    }

    void SetScrollZoom(double z)
    {
        _scrollZoom = Math.Clamp(z, 0.5, 4);
        if (_s is not null && Math.Abs(_s.PdfZoom - _scrollZoom) > 0.001) { _s.PdfZoom = _scrollZoom; ZoomChanged?.Invoke(); }
        LayoutColumn(keep: true);
        _scrollRender.Stop();
        _scrollRender.Start();
    }

    void WireScroll()
    {
        // Pinch on the scrolling column: the scroller pans, and the pinch's scale zooms the column.
        _scroll.AddHandler(ManipulationStartingEvent, new EventHandler<ManipulationStartingEventArgs>((_, e) => e.Mode |= ManipulationModes.Scale), true);
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true;
            SetScrollZoom(_scrollZoom * (e.Delta > 0 ? 1.12 : 1 / 1.12));
        };
        double pinch = 1;
        _scroll.AddHandler(ManipulationDeltaEvent, new EventHandler<ManipulationDeltaEventArgs>((_, e) =>
        {
            pinch *= e.DeltaManipulation.Scale.X;
            if (Math.Abs(pinch - 1) > 0.08) { SetScrollZoom(_scrollZoom * pinch); pinch = 1; }
        }), true);
        Point down = default;
        _scroll.PreviewMouseLeftButtonDown += (_, e) => { down = e.GetPosition(_scroll); _scroll.Focus(); };
        _scroll.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var p = e.GetPosition(_scroll);
            if (AutoGesture(p - down)) { e.Handled = true; return; }
            if ((p - down).Length < 6 && p.X < _scroll.ViewportWidth) CenterTapped?.Invoke();
        };
    }

    // ───────── auto-scroll ─────────

    bool _auto, _autoPaused;
    double _autoSpeed = Arctolite.Core.Apps.Reader.AutoScrollMath.Default, _autoAcc;
    TimeSpan _autoLast;
    public event Action? AutoChanged;
    public bool AutoScrolling => _auto;
    public bool AutoPaused => _autoPaused;
    public double AutoSpeed => _autoSpeed;

    public void SetAuto(bool on, double speed, bool paused)
    {
        bool was = _auto;
        _auto = on;
        _autoSpeed = Arctolite.Core.Apps.Reader.AutoScrollMath.Clamp(speed);
        _autoPaused = paused;
        _autoLast = TimeSpan.Zero;
        // While it scrolls by itself, a finger's swipe changes the speed instead of scrolling.
        _scroll.PanningMode = on ? PanningMode.None : PanningMode.Both;
        // 3.17: a FrameLoop, so auto-scroll pauses while nobody can see the page and never outlives the view.
        _autoLoop ??= new Seen.FrameLoop(this, AutoTick, () => _autoLast = TimeSpan.Zero);
        _autoLoop.Running = on;
    }

    void AutoTick(object? sender, EventArgs e)
    {
        if (!_auto || _closed) { if (_autoLoop is not null) _autoLoop.Running = false; return; }
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _autoLast == TimeSpan.Zero ? 0 : Math.Min(0.1, (now - _autoLast).TotalSeconds);
        _autoLast = now;
        if (_autoPaused || !_s.PdfScroll || dt <= 0) return;
        _autoAcc += _autoSpeed * dt;
        if (_autoAcc < 1) return;
        double step = Math.Floor(_autoAcc);
        _autoAcc -= step;
        if (_scroll.VerticalOffset >= _scroll.ScrollableHeight - 1)
        {
            _autoPaused = true;
            AutoChanged?.Invoke();
            return;
        }
        _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + step);
    }

    /// <summary>A press on the scrolling column while auto-scrolling: a tap pauses or goes on, a swipe up or down changes the speed.</summary>
    bool AutoGesture(Vector moved)
    {
        if (!_auto) return false;
        if (Math.Abs(moved.Y) > 30 && Math.Abs(moved.Y) > Math.Abs(moved.X)) _autoSpeed = Arctolite.Core.Apps.Reader.AutoScrollMath.AfterSwipe(_autoSpeed, moved.Y);
        else if (moved.Length < 12) { _autoPaused = !_autoPaused; _autoLast = TimeSpan.Zero; }
        else return true;
        AutoChanged?.Invoke();
        return true;
    }

    // ───────── IBookView ─────────

    public void Next()
    {
        if (_s.PdfScroll) { _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + _scroll.ViewportHeight * 0.85); return; }
        if (_page + 1 < _sizes.Count) ShowPage(_page + 1, 1); else SpringBack();
    }

    public void Prev()
    {
        if (_s.PdfScroll) { _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - _scroll.ViewportHeight * 0.85); return; }
        if (_page > 0) ShowPage(_page - 1, -1); else SpringBack();
    }

    public void GoTo(BookPlace place) => ShowPage(place.Page, 0);
    public void GoToPage(int page) => ShowPage(page, 0);
    public void GoToProgress(double f) => ShowPage((int)Math.Round(f * Math.Max(0, _sizes.Count - 1)), 0);

    /// <summary>Zoom from the toolbar (page-at-a-time: around the centre; scrolling: the column width).</summary>
    public void ZoomBy(double k)
    {
        if (_s.PdfScroll) SetScrollZoom(_scrollZoom * k);
        else SetZoom(_zoom * k, new Point(_stage.ActualWidth / 2, _stage.ActualHeight / 2));
    }

    public void ZoomReset()
    {
        if (_s.PdfScroll) SetScrollZoom(1);
        else { ResetZoom(); _sharpen.Start(); }
    }

    /// <summary>The scrolling column's zoom changed (to be saved).</summary>
    public event Action? ZoomChanged;

    public void Close()
    {
        _closed = true;
        if (_auto) { _auto = false; if (_autoLoop is not null) _autoLoop.Running = false; }
        _sharpen.Stop();
        _scrollRender.Stop();
        _tapTimer?.Stop();
        _cache.Clear();
        _doc = null;
        _text?.Dispose();
        _text = null;
    }
}
