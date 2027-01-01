using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
            {
                Title = "Translate a document",
                Filter = "Documents|*.pdf;*.docx|PDF|*.pdf|Word|*.docx",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != true) return;
            path = dlg.FileName;
        }
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".pdf" or ".docx")) { Toast("Translate reads PDF and Word (.docx) documents"); return; }
        _docBusy = true;

        // The progress sheet stays up while the work runs; Cancel stops between pieces.
        using var cts = new CancellationTokenSource();
        Action<bool?>? close = null;
        var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 1, Foreground = Theme.AccentBrush, BorderThickness = new Thickness(0), Margin = new Thickness(0, 12, 0, 6) };
        var status = Ui.Text("Reading the document…", 15, Theme.SubText, wrap: true);
        var sheet = Sheets.Show<bool?>(done =>
        {
            close = done;
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Translating " + Path.GetFileName(path), "Into " + TranslateLanguages.Name(S.To) + ", on this PC."));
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
            var runner = new TranslateRunner(this, TranslateWithEngine);
            var progress = new Progress<double>(v => { bar.Value = v; status.Text = $"Translating… {v:P0}"; });
            var name = Path.GetFileNameWithoutExtension(path);
            var suffix = " (" + TranslateLanguages.Name(S.To) + ")";
            if (ext == ".pdf")
            {
                var blocks = await Task.Run(() => PdfTranslate.ReadBlocks(bytes, cts.Token), cts.Token);
                if (blocks.Count == 0) throw new TranslateEngineException("This PDF has no text to translate (it may be scanned pictures). Translate a photo of it instead.");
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
                        pdf = await Task.Run(() => PdfTranslate.Write(bytes, blocks, result, fonts, cts.Token), cts.Token);
                    }
                    catch (PdfLayoutException ex) { reason = ex.Message; }
                    catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info("Translate PDF write: " + ex.Message); reason = "The PDF's layout couldn't be kept (" + ex.Message + ")."; }
                }
                else reason = TranslateLanguages.Name(to) + " needs text shaping the PDF writer doesn't do.";
                if (pdf is not null) output = await SaveAs(name + suffix + ".pdf", "PDF|*.pdf", pdf);
                else
                {
                    var page = PdfTranslate.SideBySideHtml(name + suffix, blocks, result, from, to);
                    close?.Invoke(null);
                    close = null;
                    Toast(reason + " Saving a side-by-side page instead.");
                    output = await SaveAs(name + suffix + ".html", "Web page|*.html", System.Text.Encoding.UTF8.GetBytes(page));
                }
            }
            else
            {
                var (doc, ms, paras) = await Task.Run(() => DocxTranslate.Open(bytes), cts.Token);
                try
                {
                    if (paras.Count == 0) throw new TranslateEngineException("This document has no text to translate.");
                    status.Text = $"Translating {paras.Count} paragraphs…";
                    var (result, _, _) = await runner.TranslateAsync(paras.Select(p => p.Text).ToList(), progress, cts.Token);
                    for (int i = 0; i < paras.Count; i++) DocxTranslate.Apply(paras[i], result[i]);
                    var outBytes = await Task.Run(() => DocxTranslate.Save(doc, ms));
                    output = await SaveAs(name + suffix + ".docx", "Word document|*.docx", outBytes);
                }
                finally { try { doc.Dispose(); } catch { } ms.Dispose(); }
            }
        }
        catch (OperationCanceledException) { error = "Cancelled."; }
        catch (TranslateEngineException ex) { error = ex.Message; }
        catch (Exception ex)
        {
            Log.Info("Translate document: " + ex.Message);
            error = "Couldn't translate that document: " + ex.Message;
        }
        finally
        {
            _docBusy = false;
            close?.Invoke(null);
        }
        await sheet;
        if (error is not null) { Toast(error); return; }
        if (output is not null)
            Toast("Saved " + Path.GetFileName(output), "Open", () => { try { Process.Start(new ProcessStartInfo(output) { UseShellExecute = true }); } catch { } });
    }

    /// <summary>Asks where to save (next to the original by default) and writes the file. Null when cancelled.</summary>
    async Task<string?> SaveAs(string fileName, string filter, byte[] data)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Title = "Save the translation", FileName = fileName, Filter = filter, DefaultExt = Path.GetExtension(fileName) };
        if (dlg.ShowDialog(this) != true) return null;
        await File.WriteAllBytesAsync(dlg.FileName, data);
        return dlg.FileName;
    }

    /// <summary>Windows' TrueType fonts for the translated PDF (a font for the target script first). Collections (.ttc) can't be embedded.</summary>
    static List<byte[]> PdfFonts(string to)
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var names = new List<string>();
        if (to is "zh" or "zh-Hans" or "zh-Hant") names.AddRange(new[] { "Deng.ttf", "simhei.ttf", "simkai.ttf" });
        if (to == "ko") names.AddRange(new[] { "malgun.ttf", "gulim.ttf" });
        if (to == "ja") names.AddRange(new[] { "YuGothR.ttf", "msgothic.ttf" });
        names.AddRange(new[] { "arial.ttf", "segoeui.ttf", "times.ttf", "tahoma.ttf" });
        var list = new List<byte[]>();
        foreach (var n in names)
        {
            var p = Path.Combine(dir, n);
            try { if (File.Exists(p)) list.Add(File.ReadAllBytes(p)); } catch (IOException) { }
            if (list.Count >= 2) break; // each is embedded whole
        }
        return list;
    }
}
