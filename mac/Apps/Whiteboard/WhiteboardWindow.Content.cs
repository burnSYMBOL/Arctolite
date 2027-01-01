using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using PageRange = Arctolite.Core.Apps.Whiteboard.PageRange;

namespace Arctolite.UI.Whiteboard;

/// <summary>PDF pages and web snippets on the board, and exporting to PDF (one page or many) and PNG.</summary>
public sealed partial class WhiteboardWindow
{
    GlassButton? _openLinkButton;
    bool _busy;

    void InitContent()
    {
        _canvas.PdfDropped += (path, at) => _ = InsertPdfFile(path, at);
        _canvas.UrlDropped += (url, at) => _ = InsertWebSnippet(url, at);
        _canvas.LinkOpenRequested += OpenLink;
    }

    /// <summary>What opens a file from a card (checks look at it instead); the second: only show it in Finder.</summary>
    internal static Action<string, bool> OpenCard { get; set; } = (p, show) => { if (show) Mac.Reveal(p); else Mac.OpenFile(p); };
    void OpenLink(string url)
    {
        if (FileCard.Is(url))
        {
            if (FileCard.PathOf(url) is not { } p) return; var name = Path.GetFileName(p); Task.Run(() => (There: File.Exists(p) || Directory.Exists(p), Show: FileCard.OnlyShow(p))).ContinueWith(t => { if (!t.Result.There) Toast($"“{name}” isn't there any more. It was moved, renamed or deleted"); else OpenCard(p, t.Result.Show); }, TaskScheduler.FromCurrentSynchronizationContext()); return;
        }
        if (WebSnippet.NormalizeUrl(url) is { } u) Mac.OpenUrl(u);
    }

    // ───────── PDF pages ─────────

    async Task InsertPdf()
    {
        if (await Pick.Files(this, "Insert PDF pages", "PDF documents", false, "pdf") is [{ } f, ..]) await InsertPdfFile(f, null);
    }

    /// <summary>Asks which pages, has macOS draw them (off the UI thread) and puts them on the board as pictures.</summary>
    async Task InsertPdfFile(string path, Point? at)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            using var doc = await Pdf.OpenAsync(path);
            if (doc is null) { Toast("That PDF couldn't be opened"); return; }
            if (await Task.Run(() => doc.Locked))
            {
                var word = await Ask($"“{Path.GetFileName(path)}” is locked", "Type its password to use its pages.", "Password", "", "Unlock", secret: true);
                if (word is null) return;
                if (!await Task.Run(() => doc.Unlock(word))) { Toast("That isn't its password"); return; }
            }
            int count = await Task.Run(() => doc.Count);
            if (count <= 0) { Toast("That PDF has no pages"); return; }
            List<int>? pages;
            if (count == 1) pages = new() { 0 };
            else
            {
                var text = await Ask($"Insert pages from “{Path.GetFileName(path)}”", $"It has {count} pages. Type which ones, like 1-3, 5 or all.", "Pages", PageRange.Suggest(count), "Insert");
                if (text is null) return;
                pages = PageRange.Parse(text, count);
                if (pages is null) { Toast($"Type page numbers from 1 to {count}, like 1-3, 5"); return; }
            }
            if (pages.Count > 60) { Toast("That's a lot of pages: the first 60 go on the board"); pages = pages.Take(60).ToList(); }
            else Toast(pages.Count == 1 ? "Drawing the page…" : $"Drawing {pages.Count} pages…");
            var board = BoardPath;
            var pngs = await Task.Run(() =>
            {
                var list = new List<(byte[] Png, Bitmap Bitmap)>();
                foreach (var i in pages)
                    // 1400 pixels wide, as on Windows.
                    if (doc.SizeOf(i) is { Width: > 0 } size && doc.Render(i, 1400 / size.Width) is { } b) list.Add((BoardStore.EncodePng(b), b));
                return list;
            });
            if (BoardPath != board || !_inBoard) return;
            if (pngs.Count == 0) { Toast("Those pages couldn't be drawn"); return; }
            _canvas.InsertPictures(pngs, at);
        }
        catch (Exception ex) { Log.Warn("Whiteboard PDF: " + ex.GetType().Name); Toast("That PDF couldn't be opened"); }
        finally { _busy = false; }
    }

    /// <summary>Asks for one line of text, with an explanation.</summary>
    Task<string?> Ask(string title, string detail, string label, string initial, string ok, bool secret = false) => Sheets.Show<string>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header(title, detail));
        var box = new TextBox { Text = initial, FontSize = 16, MinHeight = 36, Padding = new Thickness(10, 8, 10, 8), FontFamily = Skin.UiFont, PasswordChar = secret ? '•' : default };
        AutomationProperties.SetName(box, label);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(box.Text ?? ""); } };
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        s.Children.Add(box);
        var no = new GlassButton(null, "Cancel"); var yes = new GlassButton(null, ok, accent: true);
        no.Click += () => done(null); yes.Click += () => done(box.Text ?? "");
        s.Children.Add(SheetHost.Buttons(no, yes));
        return s;
    }, 460);

    // ───────── web snippets ─────────

    async Task InsertWebSnippet(string? url = null, Point? at = null)
    {
        if (_busy) return;
        bool camera = WebCapture.Camera is not null, picture = camera && _s.WebSnippetPicture;
        if (url is null)
        {
            string start = "";
            try { if (Clipboard is { } c && await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) is { Length: < 2000 } t && t.Contains('.') && !t.Trim().Contains(' ') && WebSnippet.NormalizeUrl(t.Trim()) is { } clip) start = clip; } catch (Exception ex) { Log.Info("Whiteboard clipboard: " + ex.GetType().Name); }
            var answer = await Sheets.Show<string>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Web link", "A card with the page's title and address. Arctolite reads the title from the page once." + (camera ? " With a picture, it opens the page once in the background to take it." : "")));
                var box = new TextBox { Text = start, FontSize = 16, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 10, 0, 6), FontFamily = Skin.UiFont };
                AutomationProperties.SetName(box, "Web address");
                s.Children.Add(box);
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var sw = new ToggleSwitch(picture);
                sw.Toggled += v => picture = v;
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                row.Children.Add(Ui.Text("Include a picture of the page", 15, Skin.Text));
                if (camera) s.Children.Add(row);
                var cancel = new GlassButton(null, "Cancel");
                var ok = new GlassButton(null, "Add link", accent: true);
                cancel.Click += () => done(null);
                ok.Click += () => done(box.Text);
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(box.Text); } };
                s.Children.Add(SheetHost.Buttons(cancel, ok));
                box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
                return s;
            }, 520);
            if (answer is null) return;
            url = WebSnippet.NormalizeUrl(answer);
            if (url is null) { Toast("That isn't a web address"); return; }
            if (picture != _s.WebSnippetPicture) { _s.WebSnippetPicture = picture; WhiteboardApp.SaveSettings(); }
        }
        _busy = true;
        var board = BoardPath;
        try
        {
            Toast(picture ? "Opening the page for its picture…" : "Reading the page's title…");
            var snip = await WebCapture.CaptureAsync(url, picture, TimeSpan.FromSeconds(15));
            if (BoardPath != board || !_inBoard) return;
            _canvas.InsertLink(url, snip.Title, snip.Png, at);
            if (picture && snip.Png is null) Toast("Added the link (no picture: the page couldn't be shown here)");
        }
        finally { _busy = false; }
    }

    // ───────── export ─────────

    /// <summary>The export sheet: PDF, PNG or SVG; the whole board, what's on screen or the selection; one page or several across.</summary>
    async Task ExportSheet(bool pdf)
    {
        _canvas.EndEdit();
        if (_canvas.IsEmpty) { Toast("This board is empty"); return; }
        int format = pdf ? 0 : 1, area = _canvas.HasSelection ? 2 : 0, across = 0;
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Export", "PDF exports are on white with dark ink, ready to print or share. PNG keeps the board's colour; SVG is a drawing other apps can edit."));
            void Label(string t) { var l = Ui.Text(t, 13, Skin.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 14, 0, 6); s.Children.Add(l); }
            Label("FORMAT");
            var fmt = new ChoiceChips(new[] { "PDF", "PNG picture", "SVG drawing" }, format);
            s.Children.Add(fmt);
            Label("WHAT");
            var areas = _canvas.HasSelection ? new[] { "Whole board", "What's on screen", "The selection" } : new[] { "Whole board", "What's on screen" };
            var what = new ChoiceChips(areas, Math.Min(area, areas.Length - 1));
            what.SelectionChanged += i => area = i;
            s.Children.Add(what);
            var pagesLabel = Ui.Text("PAGES", 13, Skin.SubText, FontWeights.SemiBold);
            pagesLabel.Margin = new Thickness(0, 14, 0, 6);
            s.Children.Add(pagesLabel);
            var pages = new ChoiceChips(new[] { "One page", "2 pages across", "3 across", "4 across" }, across);
            pages.SelectionChanged += i => across = i;
            s.Children.Add(pages);
            void ShowPages() { var v = format == 0 ? Visibility.Visible : Visibility.Collapsed; pagesLabel.Visibility = v; pages.Visibility = v; }
            fmt.SelectionChanged += i => { format = i; ShowPages(); };
            ShowPages();
            var cancel = new GlassButton(null, "Cancel");
            var ok = new GlassButton(Glyph.Download, "Export…", accent: true);
            cancel.Click += () => done(null);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return s;
        }, 560);
        if (go != true) return;
        var (rect, items, strokes) = ExportArea(area);
        if (rect.IsEmpty) { Toast(area == 2 ? "Select something first" : "Nothing to export there"); return; }
        if (format > 0) await ExportPicture(rect, items, strokes, svg: format == 2);
        else await ExportPdf(rect, items, strokes, across + 1);
    }

    /// <summary>The world area and what's drawn for 0 = whole board, 1 = what's on screen, 2 = the selection.</summary>
    (Rect rect, List<BoardItem> items, StrokeCollection strokes) ExportArea(int area)
    {
        switch (area)
        {
            case 1:
            {
                var v = _canvas.ViewWorld;
                return (new Rect(v.X, v.Y, v.W, v.H), _canvas.Items.ToList(), _canvas.Strokes);
            }
            case 2:
            {
                var r = _canvas.SelectionBounds();
                if (!r.IsEmpty) r = r.Inflate(16);
                var (items, strokes) = _canvas.SelectionForExport();
                return (r, items, strokes);
            }
            default:
            {
                var r = _canvas.ContentBounds();
                if (!r.IsEmpty) r = r.Inflate(40);
                return (r, _canvas.Items.ToList(), _canvas.Strokes);
            }
        }
    }

    async Task ExportPicture(Rect area, List<BoardItem> items, StrokeCollection strokes, bool svg)
    {
        string kind = svg ? "svg" : "png";
        if (await Pick.Save(this, svg ? "Export as SVG" : "Export as PNG", SafeName(_canvas.Doc.Name) + "." + kind, kind) is not { } path) return;
        try
        {
            var plain = BoardRenderer.Plain(items); var ink = strokes.ToList();
            byte[] file;
            if (svg) file = BoardRenderer.Svg(area, _canvas.BoardColor, _canvas.Doc.Name, plain, ink, _canvas.Doc.Layers, P.IsLight);
            else
            {
                using var bmp = BoardRenderer.Render(area, 2, _canvas.BoardColor, plain, ink, false, _canvas.Doc.Layers);
                if (bmp is null) { Toast("Nothing to export"); return; }
                file = await Task.Run(() => BoardStore.EncodePng(bmp));
            }
            await Task.Run(() => Storage.Put(path, file));
            Toast("Exported " + Path.GetFileName(path), "Show in Finder", () => Mac.Reveal(path));
        }
        catch (Exception ex) { Log.Warn("Whiteboard export: " + ex.GetType().Name); Toast("Couldn't export: " + BoardStore.Why(ex)); }
    }

    async Task ExportPdf(Rect area, List<BoardItem> items, StrokeCollection strokes, int across)
    {
        if (await Pick.Save(this, "Export as PDF", SafeName(_canvas.Doc.Name) + ".pdf", "pdf") is not { } path) return;
        var plan = ExportPaging.Make(new BoardRect(area.X, area.Y, area.Width, area.Height), across);
        if (plan.Tiles.Count == 0) { Toast("Nothing to export"); return; }
        if (plan.Tiles.Count > 1) Toast($"Making {plan.Tiles.Count} pages…");
        try
        {
            var pdf = await BoardRenderer.Pdf(plan, _canvas.Doc.Name, BoardRenderer.Plain(items), strokes.ToList(), _canvas.Doc.Layers);
            await Task.Run(() => Storage.Put(path, pdf));
            Toast($"Exported {Path.GetFileName(path)} ({plan.Tiles.Count} page{(plan.Tiles.Count == 1 ? "" : "s")})", "Show in Finder", () => Mac.Reveal(path));
        }
        catch (Exception ex) { Log.Warn("Whiteboard PDF export: " + ex.GetType().Name); Toast("Couldn't export: " + BoardStore.Why(ex)); }
    }
}
