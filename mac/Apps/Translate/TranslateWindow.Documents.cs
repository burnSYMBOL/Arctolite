using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// "Translate a document": a PDF (text placed back in the same boxes, or side-by-side HTML when the layout can't be
/// kept) or a Word document (runs translated in place, formatting kept), through this window's engine a few thousand
/// characters at a time, with progress and Cancel.
/// </summary>
public sealed partial class TranslateWindow
{
    bool _docBusy;

    async Task TranslateDocument(string? path = null)
    {
        if (_docBusy) { Toast("A document is already being translated"); return; }
        if (path is null)
        {
            path = (await Pick.Files(this, "Translate a document", "Documents", false, FilesWork.Kinds)).FirstOrDefault();
            if (path is null) return;
        }
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".markdown") ext = ".md"; if (!FilesWork.Kinds.Contains(ext.TrimStart('.'))) { Toast("Translate reads PDF, Word, PowerPoint, Excel, EPUB, text, Markdown and subtitle files."); return; }
        if (Sheets.IsOpen) return;
        _docBusy = true;
        Mac.StayUp(Mac.Stay.OnTime, "Translating a document");

        // The progress sheet stays up while the work runs; Cancel stops between pieces.
        using var cts = new CancellationTokenSource();
        Action<bool?>? close = null;
        var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 1, Foreground = Skin.AccentBrush, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 6) };
        var status = Ui.Text("Reading the document…", 15, Skin.SubText, wrap: true);
        var sheet = Sheets.Show<bool?>(done =>
        {
            close = done;
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Translating " + Path.GetFileName(path), "Into " + TranslateLanguages.Name(S.To) + ", on this Mac."));
            s.Children.Add(bar);
            s.Children.Add(status);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => { cts.Cancel(); status.Text = "Stopping…"; };
            s.Children.Add(SheetHost.Buttons(cancel));
            return s;
        }, 560, dismissable: false);

        string? output = null;
        string? error = null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, cts.Token);
            var runner = new TranslateRunner(TranslateWithEngine);
            var progress = new Progress<double>(v => { bar.Value = v; status.Text = $"Translating… {v:P0}"; });
            var name = Path.GetFileNameWithoutExtension(path);
            var suffix = " (" + TranslateLanguages.Name(S.To) + ")";
            if (ext == ".pdf")
            {
                var blocks = await Task.Run(() => PdfTranslate.ReadBlocks(bytes, cts.Token), cts.Token);
                // Pages without any words are pictures: macOS reads them.
                { var have = blocks.GroupBy(b => b.Page).Where(g => g.Sum(b => b.Text.Length) > 12).Select(g => g.Key).ToHashSet(); var reading = new Progress<(int At, int Of)>(v => status.Text = $"Reading the scanned page {v.At} of {v.Of}…"); var from_ = S.From; var scans = await Task.Run(() => FilesWork.ReadScans(path, have, from_, (a, n) => ((IProgress<(int, int)>)reading).Report((a, n)), cts.Token), cts.Token); if (scans.Count > 0) blocks = blocks.Where(b => have.Contains(b.Page)).Concat(scans).OrderBy(b => b.Page).ToList(); }
                if (blocks.Count == 0) throw new TranslateEngineException("There's no text in this PDF, and none could be read in its pictures.");
                status.Text = $"Translating {blocks.Count} blocks of text…";
                var (result, from, to) = await runner.TranslateAsync(blocks.Select(b => b.Text).ToList(), progress, cts.Token);
                status.Text = "Writing the translated PDF…";
                bool html = PdfTranslate.NeedsHtml(to);
                byte[]? pdf = null;
                string? reason = null;
                if (!html)
                {
                    try
                    {
                        var fonts = await Task.Run(() => PdfFonts(to));
                        pdf = await Task.Run(() => PdfTranslate.Write(bytes, blocks, result, fonts, cts.Token, noFrame: true), cts.Token);
                    }
                    catch (PdfLayoutException ex) { reason = ex.Message.Replace("this PC", "this Mac"); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Translate PDF write: " + ex.GetType().Name); reason = "The PDF's layout couldn't be kept (" + ex.Message + ")."; }
                }
                else reason = TranslateLanguages.Name(to) + " needs text shaping the PDF writer doesn't do.";
                if (pdf is not null) output = await SaveAs(name + suffix + ".pdf", "PDF", pdf);
                else
                {
                    var page = PdfTranslate.SideBySideHtml(name + suffix, blocks, result, from, to);
                    close?.Invoke(null);
                    close = null;
                    Toast(reason + " Saving a side-by-side page instead.");
                    output = await SaveAs(name + suffix + ".html", "Web page", System.Text.Encoding.UTF8.GetBytes(page));
                }
            }
            else
            {
                var doc = await Task.Run(() => FilesWork.Open(ext[1..], bytes), cts.Token);
                if (doc.Paras.Count == 0) throw new TranslateEngineException("This document has no text to translate.");
                status.Text = $"Translating {doc.Paras.Count:N0} {doc.What}…";
                var (result, _, to) = await runner.TranslateDocAsync(doc, WithEngine, progress, cts.Token);
                status.Text = "Putting it together…"; var made = await Task.Run(() => doc.Save(result, to)); output = await SaveAs(name + suffix + ext, doc.Type, made);
            }
        }
        catch (OperationCanceledException) { error = "Cancelled."; }
        catch (TranslateEngineException ex) { error = ex.Message; }
        catch (Exception ex)
        {
            Log.Warn("Translate document: " + ex.GetType().Name);
            error = "Couldn't translate that document: " + ex.Message;
        }
        finally
        {
            _docBusy = false;
            Mac.StayUp(Mac.Stay.Nothing, "");
            close?.Invoke(null);
        }
        await sheet;
        if (error is not null) { Toast(error); return; }
        if (output is not null)
            Toast("Saved " + Path.GetFileName(output), "Open", () => Mac.OpenFile(output));
    }

    /// <summary>Asks where to save (next to the original by default) and writes the file. Null when cancelled.</summary>
    async Task<string?> SaveAs(string fileName, string filter, byte[] data)
    {
        if (await Pick.Save(this, "Save the translation", fileName, Path.GetExtension(fileName).TrimStart('.')) is not { } to) return null;
        await File.WriteAllBytesAsync(to, data);
        return to;
    }

    /// <summary>macOS' TrueType fonts for the translated PDF (for Chinese, Japanese and Korean the one that has them first). Collections (.ttc) can't be embedded.</summary>
    internal static List<byte[]> PdfFonts(string to)
    {
        const string dir = "/System/Library/Fonts/Supplemental";
        string[] names = to is "ja" or "ko" || to.StartsWith("zh", StringComparison.Ordinal) ? ["Arial Unicode.ttf", "Arial.ttf"] : ["Arial.ttf", "Arial Unicode.ttf"];
        var list = new List<byte[]>();
        foreach (var n in names)
        {
            var p = Path.Combine(dir, n);
            try { if (File.Exists(p)) list.Add(File.ReadAllBytes(p)); } catch (IOException) { }
            if (n == "Arial.ttf" && Plain(to)) break; // each is embedded whole: 23 MB of Arial Unicode only where it's needed
        }
        return list;
    }
    /// <summary>Written in Latin, Greek or Cyrillic letters (Arial has them all).</summary>
    static bool Plain(string to) => to is not ("ja" or "ko" or "hi" or "th" or "ta" or "te" or "bn" or "gu" or "kn" or "ml" or "ka" or "hy") && !to.StartsWith("zh", StringComparison.Ordinal);
}
