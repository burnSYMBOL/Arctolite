using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps.AI;

/// <summary>Exporting a conversation: a Markdown file, a note in Arctolite Notes (after confirming), or a PDF (printed).</summary>
internal sealed partial class AIWindow
{
    /// <summary>Asks how to export, then does it.</summary>
    internal async Task ExportConversation(AIConversation c)
    {
        int pick = await Sheets.Pick("Export chat", new (string, string)[]
        {
            (Glyph.Document, "Save as a Markdown file…"),
            ("", "Send to Notes"),
            ("", "Save as PDF (print)…"),
        }, string.IsNullOrWhiteSpace(c.Title) ? null : c.Title);
        if (pick < 0) return;
        string md;
        var store = _engine.Store;
        try { md = await Task.Run(() => store.ExportMarkdown(c.Id)); }
        catch (Exception ex) { Log.Warn("AI export: " + ex); Toast("Couldn't export it: " + ex.Message); return; }
        if (string.IsNullOrWhiteSpace(md)) { Toast("There's nothing in this chat to export."); return; }
        switch (pick)
        {
            case 0: SaveMarkdown(c, md); break;
            case 1: await SendToNotes(c, md); break;
            case 2: PrintMarkdown(c.Title, md); break;
        }
    }

    /// <summary>The current chat (More menu), when it's saved.</summary>
    async Task ExportCurrentChat()
    {
        if (_conversationId == 0) { Toast("Ask something first: a new or private chat isn't saved."); return; }
        var store = _engine.Store;
        var id = _conversationId;
        var c = await Task.Run(() => store.Conversations(1000).FirstOrDefault(x => x.Id == id));
        if (c is null) { Toast("This chat isn't saved."); return; }
        await ExportConversation(c);
    }

    void SaveMarkdown(AIConversation c, string md)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
        {
            Title = "Save chat as Markdown", FileName = HistoryFilter.FileName(c.Title, ".md"), DefaultExt = ".md",
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt", AddExtension = true, OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, md, new UTF8Encoding(false));
            Toast("Saved " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) { Log.Warn("AI save markdown: " + ex.Message); Toast("Couldn't save it: " + ex.Message); }
    }

    /// <summary>A new note in Arctolite Notes with the whole chat, after the same confirm card as "Save answer to Notes".</summary>
    async Task SendToNotes(AIConversation c, string md)
    {
        var action = SuiteRequests.Note(new NotePayload(md, string.IsNullOrWhiteSpace(c.Title) ? null : c.Title));
        var what = await SuiteActions.DescribeAsync(action);
        if (!await Sheets.Confirm("Send to Notes?", what, "Save to Notes")) return;
        var r = await SuiteActions.ExecuteAsync(action);
        if (r.Ok && r.App is not null) Toast(r.Message, "Show", () => SuiteActions.Show(r));
        else Toast(r.Message);
    }

    /// <summary>Prints the chat with Windows' print dialog, "Microsoft Print to PDF" chosen when it's there.</summary>
    void PrintMarkdown(string title, string md)
    {
        try
        {
            var dlg = new PrintDialog { UserPageRangeEnabled = false };
            try
            {
                using var server = new System.Printing.LocalPrintServer();
                var pdf = server.GetPrintQueues().FirstOrDefault(q => q.Name.Contains("Print to PDF", StringComparison.OrdinalIgnoreCase));
                if (pdf is not null) dlg.PrintQueue = pdf;
            }
            catch (Exception ex) { Log.Info("PDF printer: " + ex.Message); }
            if (dlg.ShowDialog() != true) return;
            var doc = MarkdownDocument(md);
            doc.PageWidth = dlg.PrintableAreaWidth;
            doc.PageHeight = dlg.PrintableAreaHeight;
            doc.PagePadding = new Thickness(56);
            doc.ColumnWidth = double.PositiveInfinity;
            dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, string.IsNullOrWhiteSpace(title) ? "Arctolite AI chat" : title);
            Toast("Sent to " + (dlg.PrintQueue?.Name ?? "the printer"));
        }
        catch (Exception ex) { Log.Warn("AI print: " + ex); Toast("Couldn't print it: " + ex.Message); }
    }

    // ───────── Markdown → FlowDocument (for printing: black on white) ─────────

    static readonly Regex OrderedItem = new(@"^\s*(\d+)[.)]\s+(.*)$");
    static readonly Regex BulletItem = new(@"^\s*[-*+]\s+(.*)$");
    static readonly Regex HeadingLine = new(@"^(#{1,6})\s+(.*)$");
    static readonly Regex InlineToken = new(@"(\*\*(?<b>.+?)\*\*)|(__(?<b2>.+?)__)|(`(?<c>[^`]+)`)|(\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)\))|((?<![\w*])\*(?<i>[^*\n]+)\*(?![\w*]))|((?<!\w)_(?<i2>[^_\n]+)_(?!\w))");

    internal static FlowDocument MarkdownDocument(string md)
    {
        var doc = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = Brushes.Black, Background = Brushes.White, LineHeight = 17 };
        var mono = new FontFamily("Cascadia Mono, Consolas, Courier New");
        var lines = md.Replace("\r\n", "\n").Split('\n');
        var para = new StringBuilder();
        List? list = null;
        bool listOrdered = false;

        void FlushPara()
        {
            if (para.Length == 0) return;
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
            AddInlines(p.Inlines, para.ToString());
            doc.Blocks.Add(p);
            para.Clear();
        }
        void EndList() { list = null; }

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```"))
            {
                FlushPara(); EndList();
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```"); i++) code.Append(lines[i]).Append('\n');
                doc.Blocks.Add(new Paragraph(new Run(code.ToString().TrimEnd('\n'))) { FontFamily = mono, FontSize = 10.5, Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 8) });
                continue;
            }
            if (trimmed.Length == 0) { FlushPara(); EndList(); continue; }
            if (HeadingLine.Match(trimmed) is { Success: true } h)
            {
                FlushPara(); EndList();
                int level = h.Groups[1].Value.Length;
                var p = new Paragraph { FontSize = level switch { 1 => 20, 2 => 16, 3 => 14, _ => 13 }, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, 6) };
                AddInlines(p.Inlines, h.Groups[2].Value);
                doc.Blocks.Add(p);
                continue;
            }
            if (trimmed is "---" or "***" or "___")
            {
                FlushPara(); EndList();
                doc.Blocks.Add(new Paragraph { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 4, 0, 10), FontSize = 2 });
                continue;
            }
            if (trimmed.StartsWith('>'))
            {
                FlushPara(); EndList();
                var p = new Paragraph { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 2, 0, 2), Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) };
                AddInlines(p.Inlines, trimmed.TrimStart('>').Trim());
                doc.Blocks.Add(p);
                continue;
            }
            if (trimmed.StartsWith('|'))
            {
                FlushPara(); EndList();
                if (Regex.IsMatch(trimmed, @"^\|[\s:|-]+\|?$")) continue; // the |---| line
                doc.Blocks.Add(new Paragraph(new Run(trimmed)) { FontFamily = mono, FontSize = 10.5, Margin = new Thickness(0) });
                continue;
            }
            var bullet = BulletItem.Match(line);
            var ordered = OrderedItem.Match(line);
            if (bullet.Success || ordered.Success)
            {
                FlushPara();
                bool isOrdered = ordered.Success && !bullet.Success;
                if (list is null || listOrdered != isOrdered)
                {
                    list = new List { MarkerStyle = isOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(22, 0, 0, 0) };
                    listOrdered = isOrdered;
                    doc.Blocks.Add(list);
                }
                var item = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                AddInlines(item.Inlines, isOrdered ? ordered.Groups[2].Value : bullet.Groups[1].Value);
                list.ListItems.Add(new ListItem(item));
                continue;
            }
            EndList();
            if (para.Length > 0) para.Append(line.EndsWith("  ") ? "\n" : " ");
            para.Append(trimmed);
        }
        FlushPara();
        return doc;
    }

    static void AddInlines(InlineCollection inlines, string text)
    {
        int at = 0;
        foreach (Match m in InlineToken.Matches(text))
        {
            if (m.Index > at) inlines.Add(new Run(text[at..m.Index]));
            if (m.Groups["b"].Success || m.Groups["b2"].Success) inlines.Add(new Bold(new Run(m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["b2"].Value)));
            else if (m.Groups["c"].Success) inlines.Add(new Run(m.Groups["c"].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"), Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)) });
            else if (m.Groups["lt"].Success)
            {
                var label = m.Groups["lt"].Value;
                var url = m.Groups["lu"].Value;
                var span = new Span(new Run(label)) { Foreground = new SolidColorBrush(Color.FromRgb(0x0A, 0x5C, 0xC2)) };
                inlines.Add(span);
                // Show the address after the link text (a printed link can't be clicked).
                if (!string.Equals(label.Trim(), url, StringComparison.OrdinalIgnoreCase)) inlines.Add(new Run(" (" + url + ")") { Foreground = Brushes.DimGray, FontSize = 10 });
            }
            else if (m.Groups["i"].Success || m.Groups["i2"].Success) inlines.Add(new Italic(new Run(m.Groups["i"].Success ? m.Groups["i"].Value : m.Groups["i2"].Value)));
            at = m.Index + m.Length;
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
        // line breaks kept from "two spaces" endings
        for (var r = inlines.FirstInline; r is not null; r = r.NextInline)
            if (r is Run run && run.Text.Contains('\n'))
            {
                var parts = run.Text.Split('\n');
                run.Text = parts[0];
                Inline after = run;
                for (int k = 1; k < parts.Length; k++)
                {
                    var br = new LineBreak();
                    inlines.InsertAfter(after, br);
                    var next = new Run(parts[k]);
                    inlines.InsertAfter(br, next);
                    after = next;
                }
                r = after;
            }
    }
}
