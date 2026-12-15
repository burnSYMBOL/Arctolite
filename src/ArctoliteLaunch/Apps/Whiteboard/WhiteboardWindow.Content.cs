using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using PageRange = Arctolite.Core.Apps.Whiteboard.PageRange;

namespace Arctolite.UI.Apps.Whiteboard;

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

    static void OpenLink(string url)
    {
        if (WebSnippet.NormalizeUrl(url) is { } u) Arctolite.UI.Apps.News.WebLinks.Open(u);
    }

    // ───────── PDF pages ─────────

    async Task InsertPdf()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "PDF documents (*.pdf)|*.pdf", Title = "Insert PDF pages" };
        if (dlg.ShowDialog(this) != true) return;
        await InsertPdfFile(dlg.FileName, null);
    }

    /// <summary>Asks which pages, renders them with Windows' PDF engine (Windows.Data.Pdf) and puts them on the board as pictures.</summary>
    async Task InsertPdfFile(string path, Point? at)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            int count;
            try { count = await PdfPages.CountAsync(path); }
            catch (Exception ex) { Log.Warn("Whiteboard PDF: " + ex.Message); Toast("That PDF couldn't be opened" + (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) ? " (it has a password)" : "")); return; }
            if (count <= 0) { Toast("That PDF has no pages"); return; }
            List<int>? pages;
            if (count == 1) pages = new() { 0 };
            else
            {
                var text = await Sheets.Prompt($"Insert pages from “{Path.GetFileName(path)}”", $"Pages (1–{count}, e.g. 1-3, 5 or all)", PageRange.Suggest(count), "Insert");
                if (text is null) return;
                pages = PageRange.Parse(text, count);
                if (pages is null) { Toast($"Type page numbers from 1 to {count}, like 1-3, 5"); return; }
            }
            if (pages.Count > 60) { Toast("That's a lot of pages: the first 60 go on the board"); pages = pages.Take(60).ToList(); }
            Toast(pages.Count == 1 ? "Drawing the page…" : $"Drawing {pages.Count} pages…");
            var pngs = await PdfPages.RenderAsync(path, pages, 1400);
            if (pngs.Count == 0) { Toast("Those pages couldn't be drawn"); return; }
            _canvas.InsertPictures(pngs, at);
        }
        finally { _busy = false; }
    }

    // ───────── web snippets ─────────

    async Task InsertWebSnippet(string? url = null, Point? at = null)
    {
        if (_busy) return;
        bool picture = _s.WebSnippetPicture;
        if (url is null)
        {
            string start = "";
            try { if (Clipboard.ContainsText() && WebSnippet.NormalizeUrl(Clipboard.GetText().Trim()) is { } clip && Clipboard.GetText().Contains('.')) start = clip; } catch { }
            var answer = await Sheets.Show<string>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Web link", "A card with the page's title and address. With a picture, Arctolite opens the page once in the background (Edge's engine) to take it."));
                var box = new TextBox { Text = start, FontSize = 16, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 10, 0, 6), FontFamily = Theme.UiFont };
                System.Windows.Automation.AutomationProperties.SetName(box, "Web address");
                s.Children.Add(box);
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var sw = new ToggleSwitch(picture);
                sw.Toggled += v => picture = v;
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                row.Children.Add(Ui.Text("Include a picture of the page", 15, Theme.Text));
                s.Children.Add(row);
                var cancel = new GlassButton(null, "Cancel");
                var ok = new GlassButton(null, "Add link", accent: true);
                cancel.Click += () => done(null);
                ok.Click += () => done(box.Text);
                box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; done(box.Text); } };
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
        try
        {
            Toast(picture ? "Opening the page for its picture…" : "Reading the page's title…");
            var snip = await WebCapture.CaptureAsync(url, picture, TimeSpan.FromSeconds(15));
            if (!_inBoard) return;
            _canvas.InsertLink(url, snip.Title, snip.Png, at);
            if (picture && snip.Png is null) Toast("Added the link (no picture: the page couldn't be shown here)");
        }
        finally { _busy = false; }
    }

    // ───────── export ─────────

    /// <summary>The export sheet: PDF or PNG; the whole board, what's on screen or the selection; one page or several across.</summary>
    async Task ExportSheet(bool pdf)
    {
        _canvas.EndEdit();
        if (_canvas.IsEmpty) { Toast("This board is empty"); return; }
        int format = pdf ? 0 : 1, area = _canvas.HasSelection ? 2 : 0, across = 0;
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Export", "PDF exports are on white with dark ink, ready to print or share. PNG keeps the board's colour."));
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 14, 0, 6); s.Children.Add(l); }
            Label("FORMAT");
            var fmt = new ChoiceChips(new[] { "PDF", "PNG picture" }, format);
            s.Children.Add(fmt);
            Label("WHAT");
            var areas = _canvas.HasSelection ? new[] { "Whole board", "What's on screen", "The selection" } : new[] { "Whole board", "What's on screen" };
            var what = new ChoiceChips(areas, Math.Min(area, areas.Length - 1));
            what.SelectionChanged += i => area = i;
            s.Children.Add(what);
            var pagesLabel = Ui.Text("PAGES", 13, Theme.SubText, FontWeights.SemiBold);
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
        if (format == 1) ExportPngOf(rect, items, strokes);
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
                if (!r.IsEmpty) r.Inflate(16, 16);
                var (items, strokes) = _canvas.SelectionForExport();
                return (r, items, strokes);
            }
            default:
            {
                var r = _canvas.ContentBounds();
                if (!r.IsEmpty) r.Inflate(40, 40);
                return (r, _canvas.Items.ToList(), _canvas.Strokes);
            }
        }
    }

    void ExportPngOf(Rect area, List<BoardItem> items, StrokeCollection strokes)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "PNG picture (*.png)|*.png", FileName = SafeName(_canvas.Doc.Name) + ".png", AddExtension = true };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var bmp = BoardRenderer.Render(area, 2, _canvas.BoardColor, items, strokes, false, _canvas.Doc.Layers);
            if (bmp is null) { Toast("Nothing to export"); return; }
            var path = dlg.FileName;
            _ = Task.Run(() => File.WriteAllBytes(path, BoardStore.EncodePng(bmp))).ContinueWith(t => Dispatcher.BeginInvoke(() =>
                Toast(t.IsFaulted ? "Couldn't export: " + t.Exception?.GetBaseException().Message : "Exported " + Path.GetFileName(path))));
        }
        catch (Exception ex) { Log.Warn("Whiteboard export: " + ex.Message); Toast("Couldn't export: " + ex.Message); }
    }

    async Task ExportPdf(Rect area, List<BoardItem> items, StrokeCollection strokes, int across)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", FileName = SafeName(_canvas.Doc.Name) + ".pdf", AddExtension = true };
        if (dlg.ShowDialog(this) != true) return;
        var plan = ExportPaging.Make(new BoardRect(area.X, area.Y, area.Width, area.Height), across);
        if (plan.Tiles.Count == 0) { Toast("Nothing to export"); return; }
        if (plan.Tiles.Count > 1) Toast($"Making {plan.Tiles.Count} pages…");
        var pages = new List<PdfPageImage>();
        try
        {
            // About 150 dpi on the page.
            double printableW = (plan.PageW - 2 * ExportPaging.MarginPt) / 72 * 150;
            foreach (var t in plan.Tiles)
            {
                var rect = new Rect(t.X, t.Y, t.W, t.H);
                var bmp = BoardRenderer.Render(rect, printableW / Math.Max(1, t.W), Colors.White, items, strokes, true, _canvas.Doc.Layers);
                if (bmp is null) continue;
                // Rendering is UI work; encoding a frozen bitmap isn't.
                var png = await Task.Run(() => EncodeRgbPng(bmp));
                pages.Add(new PdfPageImage(png, bmp.PixelWidth, bmp.PixelHeight, plan.PageW, plan.PageH));
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            if (pages.Count == 0) { Toast("Nothing to export"); return; }
            var path = dlg.FileName;
            await Task.Run(() => File.WriteAllBytes(path, BoardPdf.Build(pages)));
            Toast($"Exported {Path.GetFileName(path)} ({pages.Count} page{(pages.Count == 1 ? "" : "s")})");
        }
        catch (Exception ex) { Log.Warn("Whiteboard PDF export: " + ex.Message); Toast("Couldn't export: " + ex.Message); }
    }

    /// <summary>A PNG without an alpha channel (PDF pages are opaque; it keeps files small and readers happy).</summary>
    static byte[] EncodeRgbPng(BitmapSource bmp)
    {
        var rgb = new FormatConvertedBitmap(bmp, PixelFormats.Bgr24, null, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rgb));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
