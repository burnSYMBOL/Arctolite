using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace Arctolite.UI.Apps.AI;

/// <summary>Exporting a conversation: a Markdown file, or a PDF with the chat laid out for paper (its text can be selected and searched).</summary>
internal sealed partial class AIWindow
{
    /// <summary>Asks how to export, then does it.</summary>
    internal async Task ExportConversation(AIConversation c)
    {
        int pick = await Sheets.Pick("Export chat", new (string, string)[]
        {
            (Glyph.Document, "PDF…"),
            ("sf:doc.plaintext", "Markdown file…"),
            (Glyph.Copy, "Copy as Markdown"),
        }, string.IsNullOrWhiteSpace(c.Title) ? null : c.Title);
        if (pick < 0) return;
        string md;
        var store = _engine.Store;
        try { md = await Task.Run(() => store.ExportMarkdown(c.Id)); }
        catch (Exception ex) { Log.Warn("AI export: " + ex); Toast("Couldn't export it: " + ex.Message); return; }
        if (string.IsNullOrWhiteSpace(md)) { Toast("There's nothing in this chat to export."); return; }
        if (pick == 2) { Copy(md, "Copied as Markdown"); return; }
        var ext = pick == 0 ? ".pdf" : ".md";
        if (await Pick.Save(this, "Export chat", HistoryFilter.FileName(c.Title, ext), ext.TrimStart('.')) is not { } path) return;
        try
        {
            if (pick == 0) await SavePdf(path, md, c.Title); else await File.WriteAllTextAsync(path, md, new UTF8Encoding(false));
            Toast("Saved " + Path.GetFileName(path), "Show", () => Mac.Reveal(path));
        }
        catch (Exception ex) { Log.Warn("AI export: " + ex); Toast("Couldn't save it: " + ex.Message); }
    }

    /// <summary>The current chat (menus), when it's saved.</summary>
    async Task ExportCurrentChat()
    {
        if (_conversationId == 0) { Toast("Ask something first: a new or private chat isn't saved."); return; }
        var store = _engine.Store;
        var id = _conversationId;
        var c = await Task.Run(() => store.Conversations(1000).FirstOrDefault(x => x.Id == id));
        if (c is null) { Toast("This chat isn't saved."); return; }
        await ExportConversation(c);
    }

    /// <summary>
    /// The chat as black-on-white pages: the same blocks as on screen, put on A4 or Letter one after the other. A block
    /// longer than a page goes on to the next.
    /// </summary>
    internal static async Task SavePdf(string path, string md, string title)
    {
        bool letter = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "CA" or "MX" or "PH";
        // Laid out at 4/3 of the size (as on screen) and scaled to the paper's points.
        const double k = 0.75, margin = 48; double w = (letter ? 612 : 595) / k, h = (letter ? 792 : 842) / k, room = h - margin * 2 - 20;
        var paper = AppPalette.For(AppLook.Light);
        var view = new MarkdownView(new MdStyle { P = paper, Size = 14, ForPaper = true }); view.SetText(md);
        var blocks = view.Children.ToList(); view.Children.Clear();
        var t = path + ".new";
        using (var file = new SKFileWStream(t))
        using (var pdf = SKDocument.CreatePdf(file, new SKDocumentPdfMetadata { EncodingQuality = 92, RasterDpi = 72, Title = string.IsNullOrWhiteSpace(title) ? "Arctolite AI chat" : title, Creator = "Arctolite AI" }))
        {
            int page = 0; SKCanvas? canvas = null; double y = 0;
            void End() { if (canvas is null) return; pdf.EndPage(); canvas = null; }
            void Begin() { End(); canvas = pdf.BeginPage((float)(w * k), (float)(h * k)); canvas.Scale((float)k); y = margin; page++; }
            async Task Draw(Control c, double at, double skip, double height)
            {
                // Recorded first: Avalonia draws with its own place and size, which would undo the page's.
                using var rec = new SKPictureRecorder(); var on = rec.BeginRecording(new SKRect(0, 0, (float)c.Bounds.Width, (float)c.Bounds.Height)); await DrawingContextHelper.RenderAsync(on, c, new Rect(c.Bounds.Size), new Vector(96, 96)); using var picture = rec.EndRecording();
                canvas!.Save(); canvas.ClipRect(new SKRect(0, (float)at, (float)w, (float)(at + height))); canvas.Translate((float)margin, (float)(at - skip));
                canvas.DrawPicture(picture); canvas.Restore();
            }
            foreach (var b in blocks)
            {
                double gap = b.Margin.Top; b.Margin = default;
                var on = new Border { Child = b, Width = w - margin * 2, Background = Brushes.White }; on.Measure(new Size(w - margin * 2, double.PositiveInfinity)); double tall = on.DesiredSize.Height; on.Arrange(new Rect(0, 0, w - margin * 2, tall));
                if (canvas is null) Begin();
                y += y > margin ? gap : 0;
                if (tall <= room) { if (y + tall > margin + room) Begin(); await Draw(on, y, 0, tall); y += tall; continue; }
                for (double done = 0; done < tall;)
                {
                    double left = margin + room - y; if (left < 60) { Begin(); left = room; }
                    double part = Math.Min(left, tall - done); await Draw(on, y, done, part); done += part; y += part; if (done < tall) Begin();
                }
            }
            End(); pdf.Close();
        }
        File.Move(t, path, true);
    }
}
