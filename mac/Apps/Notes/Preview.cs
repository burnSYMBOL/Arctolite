using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// The Markdown preview beside the editor: a web page made here, without scripts, that loads nothing. It follows the text a
/// moment after it changes, and links open in the browser.
/// </summary>
sealed partial class Preview : Border
{
    readonly NotesWindow _w; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(300) }; WebPane? _page; NotesTab? _of; AvaloniaEdit.Document.ITextSourceVersion? _shown; string _css = ""; bool _ready; int _turn; string? _body;
    public Preview(NotesWindow w) { _w = w; IsVisible = false; BorderThickness = new Thickness(1, 0, 0, 0); ClipToBounds = true; _soon.Tick += (_, _) => { _soon.Stop(); _w.Go(Update()); }; }
    /// <summary>Notes and Markdown files have a preview.</summary>
    public static bool Suits(NotesTab t) => t.Language.Name == "Markdown" || t.IsQuickNote;
    internal WebPane? Page => _page; internal string Body => _body ?? "";

    public void Recolor(AppPalette p, EditorTheme t)
    {
        static string C(Color c) => $"rgb({c.R},{c.G},{c.B})"; BorderBrush = p.Line; Background = new SolidColorBrush(t.Background); var link = p.IsLight ? "#0a63c9" : "#7cc4ff"; var soft = p.IsLight ? "rgba(0,0,0,.06)" : "rgba(255,255,255,.09)";
        _css = $"html{{background:{C(t.Background)};color:{C(t.Foreground)};color-scheme:{(p.IsLight ? "light" : "dark")}}}body{{font:15px/1.55 -apple-system,system-ui,sans-serif;margin:0;padding:20px 24px 60px;overflow-wrap:break-word}}h1,h2,h3,h4,h5,h6{{line-height:1.25;margin:1.3em 0 .5em}}h1:first-child,h2:first-child,h3:first-child{{margin-top:0}}a{{color:{link}}}code,pre{{font-family:ui-monospace,Menlo,monospace;font-size:.9em;background:{soft};border-radius:6px;color:inherit}}code{{padding:.1em .35em}}pre{{padding:12px 14px;white-space:pre-wrap;border:0}}pre code{{background:none;padding:0}}table{{border-collapse:collapse;margin:.4em 0 1em}}.wide{{overflow-x:auto}}th,td{{border:1px solid {soft};padding:6px 11px;text-align:left;vertical-align:top}}th{{background:{soft}}}img{{max-width:100%;border-radius:8px;display:block;margin:.3em 0}}.gone{{opacity:.6;font-style:italic}}li{{margin:.2em 0}}li.task{{list-style:none;margin-left:-26px;display:flex;gap:9px;align-items:flex-start}}li.done span{{opacity:.55;text-decoration:line-through}}a.tick{{flex:none;box-sizing:border-box;width:20px;height:20px;margin-top:2px;border:1.6px solid {C(t.LineNumbers)};border-radius:6px;text-decoration:none;text-align:center;font:700 13px/17px -apple-system;position:relative}}a.tick::after{{content:'';position:absolute;inset:-9px}}li.done a.tick{{background:{C(Skin.Accent)};border-color:{C(Skin.Accent)};color:#fff}}blockquote{{margin:1em 0;padding:.1em 0 .1em 14px;border-left:3px solid {soft};opacity:.85;color:inherit}}hr{{border:0;border-top:1px solid {soft};margin:1.6em 0}}";
        _ready = false; _shown = null; if (_page is not null) { _page.Dark = !p.IsLight; Soon(); }
    }
    public void Soon() { if (!IsVisible) return; _soon.Stop(); _soon.Start(); }

    async Task Update()
    {
        if (!IsVisible || _w.ActiveTab is not { Waiting: null } t) return; if (!WebPane.Available) { Child = Ui.Text("The preview needs the full app.", 13, Skin.SubText, wrap: true); return; } var d = t.Document; if (_of == t && _shown is { } v && v.BelongsToSameDocumentAs(d.Version) && v.CompareAge(d.Version) == 0) return;
        int turn = ++_turn; var version = d.Version; var s = d.CreateSnapshot(0, Math.Min(d.TextLength, 400_000)); bool cut = d.TextLength > 400_000; var dir = t.Path is { } at ? System.IO.Path.GetDirectoryName(at) : null; var body = await Task.Run(() => NotePage.Html(NoteLinks.Page(s.Text, true), l => NotePictures.Resolve(dir, l) is { } f ? NotePictures.Data(f) : null) + (cut ? "<p><i>The preview stops here: the note is very long.</i></p>" : "")); if (turn != _turn || !IsVisible) return;
        if (_page is null) { Child = _page = new WebPane(WebPane.Kind.NoScripts | WebPane.Kind.Private) { Dark = !_w.P.IsLight }; _page.Going += g => { if (g.Main && !g.Clicked && !g.NewWindow) return; g.Cancel = true; if (g.Clicked) Open(g.Url); }; _page.NewWindow = (url, clicked) => { if (clicked) Open(url); return false; }; _page.Gone += () => { _ready = false; _shown = null; Soon(); }; }
        // The next change only replaces what's inside, so the page doesn't jump.
        if (_ready && _of == t) await _page.Run($"document.body.innerHTML={WebPane.Quote(body)}", inside: true); else { _page.Html($"<!doctype html><html><head><meta charset=utf-8><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:\"><style>{_css}</style></head><body>{body}</body></html>"); _ready = true; } _of = t; _shown = version; _body = body;
    }
    void Open(string url) { if (url.StartsWith(NotePage.Tick, StringComparison.Ordinal)) { if (int.TryParse(url[NotePage.Tick.Length..], out int box)) _w.Tick(box); return; } if (url.StartsWith(NotePage.Go, StringComparison.Ordinal)) { _w.OpenLink(Uri.UnescapeDataString(url[NotePage.Go.Length..])); return; } if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) Mac.OpenUrl(url); else _w.Toast("That link doesn't go to a web page."); }
    public void Close() { _soon.Stop(); _page?.Close(); _page = null; }
}

/// <summary>A note as black-on-white pages (A4 or Letter).</summary>
static class NotePaper
{
    /// <param name="parts">Blocks, tables, or Markdown between tables.</param>
    public static async Task Save(string path, IReadOnlyList<object> parts, string title, string? dir = null)
    {
        bool letter = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "CA" or "MX" or "PH"; const double k = 0.75, margin = 64; double w = (letter ? 612 : 595) / k, h = (letter ? 792 : 842) / k, room = h - margin * 2, wide = w - margin * 2;
        using var file = new SKFileWStream(path); using var pdf = SKDocument.CreatePdf(file, new SKDocumentPdfMetadata { EncodingQuality = 92, RasterDpi = 72, Title = title, Creator = "Arctolite Notes" }); SKCanvas? canvas = null; double y = 0;
        void End() { if (canvas is null) return; pdf.EndPage(); canvas = null; } void Begin() { End(); canvas = pdf.BeginPage((float)(w * k), (float)(h * k)); canvas.Scale((float)k); y = margin; } int n = 0; Begin();
        IEnumerable<(Control, double)> All(object p) => p switch { NoteTable t => [(Table(t, dir), 10)], string md => NoteExport.ParseMarkdown(md).SelectMany(b => Views(b, dir)), IReadOnlyList<NoteBlock> l => l.SelectMany(b => Views(b, dir)), _ => [] };
        foreach (var (b, gap) in parts.SelectMany(All))
        {
            if (++n % 40 == 0) await Task.Delay(1); // the window stays alive
            var on = new Border { Child = b, Width = wide, Background = Brushes.White }; on.Measure(new Size(wide, double.PositiveInfinity)); double tall = on.DesiredSize.Height; on.Arrange(new Rect(0, 0, wide, tall)); if (y > margin) y += gap; if (tall <= room && y + tall > margin + room) Begin();
            using var rec = new SKPictureRecorder(); await DrawingContextHelper.RenderAsync(rec.BeginRecording(new SKRect(0, 0, (float)wide, (float)tall)), on, new Rect(on.Bounds.Size), new Vector(96, 96)); using var picture = rec.EndRecording();
            for (double done = 0; done < tall;) { double part = Math.Min(margin + room - y, tall - done); if (part < 30 && done + part < tall) { Begin(); continue; } canvas!.Save(); canvas.ClipRect(new SKRect(0, (float)y, (float)w, (float)(y + part))); canvas.Translate((float)margin, (float)(y - done)); canvas.DrawPicture(picture); canvas.Restore(); done += part; y += part; if (done < tall) Begin(); }
        }
        End(); pdf.Close();
    }

    static readonly IBrush Ink = Brushes.Black, Soft = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)), Pale = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF5)), Blue = new SolidColorBrush(Color.FromRgb(0x0A, 0x4F, 0xA3));
    static TextBlock Text(IReadOnlyList<NoteRun> runs, double size, FontWeight weight = FontWeight.Normal, IBrush? ink = null)
    {
        var t = new TextBlock { FontFamily = Skin.UiFont, FontSize = size, LineHeight = size * 1.4, FontWeight = weight, Foreground = ink ?? Ink, TextWrapping = TextWrapping.Wrap };
        foreach (var r in runs) { var x = new Run(r.Text); if (r.Bold) x.FontWeight = FontWeight.Bold; if (r.Italic) x.FontStyle = FontStyle.Italic; if (r.Code) { x.FontFamily = Skin.MonoFont; x.Background = Pale; } if (r.Strike) x.TextDecorations = TextDecorations.Strikethrough; if (r.Link is not null) { x.Foreground = Blue; x.TextDecorations = TextDecorations.Underline; } t.Inlines!.Add(x); } if (runs.Count == 0 || runs.All(r => r.Text.Length == 0)) t.Text = " "; return t;
    }
    static Control Table(NoteTable t, string? dir)
    {
        var g = new Grid(); foreach (var _ in t.Head) g.ColumnDefinitions.Add(new(GridLength.Star)); int row = 0; foreach (var r in t.Rows.Prepend(t.Head)) { g.RowDefinitions.Add(new(GridLength.Auto)); for (int i = 0; i < t.Head.Count; i++) { var x = Text(i < r.Count ? NoteExport.Inline(r[i]) : [], 12.5, row == 0 ? FontWeight.Bold : FontWeight.Normal); x.TextAlignment = i < t.Sides.Count ? t.Sides[i] switch { 1 => TextAlignment.Center, 2 => TextAlignment.Right, _ => TextAlignment.Left } : TextAlignment.Left; var c = new Border { Child = x, Padding = new Thickness(8, 5), BorderBrush = Soft, BorderThickness = new Thickness(i == 0 ? 0.7 : 0, row == 0 ? 0.7 : 0, 0.7, 0.7), Background = row == 0 ? Pale : null }; Grid.SetColumn(c, i); Grid.SetRow(c, row); g.Children.Add(c); } row++; } return g;
    }
    static IEnumerable<(Control, double)> Views(NoteBlock b, string? dir)
    {
        Control Item(string mark) { var g = new DockPanel { Margin = new Thickness(b.Level * 22, 0, 0, 0) }; var m = new TextBlock { Text = mark, FontFamily = Skin.UiFont, FontSize = 14, LineHeight = 19.6, Foreground = Ink, MinWidth = 24 }; DockPanel.SetDock(m, Dock.Left); g.Children.Add(m); g.Children.Add(Text(b.Runs, 14)); return g; }
        switch (b.Kind)
        {
            case NoteBlockKind.Heading: yield return (Text(b.Runs, b.Level switch { 1 => 27, 2 => 21, 3 => 17, _ => 15 }, FontWeight.Bold), b.Level < 3 ? 22 : 16); break; case NoteBlockKind.Bullet: yield return (Item("•"), 5); break; case NoteBlockKind.Numbered: yield return (Item(b.Number + "."), 5); break; case NoteBlockKind.Task: yield return (Item(b.Checked ? "☑" : "☐"), 5); break;
            case NoteBlockKind.Quote: yield return (new Border { Child = Text(b.Runs, 14, ink: Soft), BorderBrush = Soft, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(12, 2) }, 10); break; case NoteBlockKind.Rule: yield return (new Border { Height = 1, Background = Soft, Margin = new Thickness(0, 8) }, 8); break;
            case NoteBlockKind.Code: { bool first = true; foreach (var part in (b.Lines ?? []).Chunk(40)) { yield return (new Border { Background = Pale, Padding = new Thickness(12, 4), Child = new TextBlock { Text = string.Join('\n', part), FontFamily = Skin.MonoFont, FontSize = 11.5, LineHeight = 16, Foreground = Ink, TextWrapping = TextWrapping.Wrap } }, first ? 10 : 0); first = false; } break; }
            default:
            {
                var some = new List<NoteRun>(); foreach (var (r, picture) in NotePage.Pictures(b.Runs)) { if (!picture || NotePictures.Resolve(dir, r.Link!) is not { } f || NotePictures.Now(f) is not { } bmp) { some.Add(r); continue; } if (some.Any(x => x.Text.Trim().Length > 0)) yield return (Text(some, 14), 9); some = new(); double k = Math.Min(1, Math.Min(600 / bmp.Size.Width, 700 / bmp.Size.Height)); yield return (new Image { Source = bmp, Width = bmp.Size.Width * k, Height = bmp.Size.Height * k, HorizontalAlignment = HorizontalAlignment.Left }, 10); }
                if (some.Count > 0 || b.Runs.Count == 0) yield return (Text(some, 14), 9); break;
            }
        }
    }
}

static partial class EditorLook
{
    /// <summary>The colours of the fold arrows.</summary>
    public static void Folds(AvaloniaEdit.Editing.TextArea area, EditorTheme t)
    {
        IBrush page = new SolidColorBrush(t.Background), line = new SolidColorBrush(t.LineNumbers), ink = new SolidColorBrush(t.Foreground); foreach (var m in area.LeftMargins.OfType<AvaloniaEdit.Folding.FoldingMargin>()) { m.SetValue(AvaloniaEdit.Folding.FoldingMargin.FoldingMarkerBrushProperty, line); m.SetValue(AvaloniaEdit.Folding.FoldingMargin.FoldingMarkerBackgroundBrushProperty, page); m.SetValue(AvaloniaEdit.Folding.FoldingMargin.SelectedFoldingMarkerBrushProperty, ink); m.SetValue(AvaloniaEdit.Folding.FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty, page); }
    }
}
