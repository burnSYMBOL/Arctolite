using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Bible;

/// <summary>Printing: the selected verses, the chapter, or any passages that are typed.</summary>
public sealed partial class BibleWindow
{
    /// <summary>For the checks: gets the pages instead of macOS' print sheet.</summary>
    internal static Func<byte[], bool>? PrintStandIn { get; set; }
    static readonly double[] PrintSizes = [10.5, 12.5, 16];

    /// <summary>"John 3; Ps 23:1-4" → the passages, or the part that isn't one.</summary>
    internal static (List<BibleReference> All, string? Bad) Passages(string typed)
    {
        var all = new List<BibleReference>(); foreach (var p in typed.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) if (BibleReference.Parse(p) is { } r) all.Add(r); else return (all, p); return (all, null);
    }

    internal void AskPrint() { if (!Sheets.IsOpen && !Menu.IsOpen) Do(PrintPassage()); }
    internal async Task PrintPassage()
    {
        if (BibleApp.Current is not { } t || BibleApp.Text(t.Id) is not { } text) { Toast("There’s no Bible to print from yet."); return; }
        var chosen = SelectedVerses(); var start = chosen.Count > 0 ? SelectedLabel() : new BibleReference(S.Book, S.Chapter).ToString();
        var got = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Print", "A chapter or verses; several with a semicolon between them, like Psalm 23; John 3:16-18.")); var box = new GlassTextBox("Passage", start, 16); AutomationProperties.SetName(box.Box, "Passage to print"); s.Children.Add(box); var say = Ui.Text("", 13, Skin.Danger, wrap: true); say.Margin = new Thickness(4, 6, 0, 0); say.IsVisible = false; s.Children.Add(say);
            s.Children.Add(SettingsCaption("Letters")); var size = new ChoiceChips(["Small", "Medium", "Large"], Math.Clamp(S.PrintSize, 0, 2)); size.SelectionChanged += i => { S.PrintSize = i; BibleApp.Save(); }; s.Children.Add(size);
            s.Children.Add(SwitchRow("Verse numbers", "", S.PrintNumbers, v => { S.PrintNumbers = v; BibleApp.Save(); })); s.Children.Add(SwitchRow("Each verse on its own line", "", S.PrintLines, v => { S.PrintLines = v; BibleApp.Save(); }));
            void Use() { var (all, bad) = Passages(box.Text); if (chosen.Count > 0 && box.Text.Trim() == start || all.Count > 0 && bad is null) { done(box.Text.Trim()); return; } say.Text = bad is null ? "Type a passage, like John 3." : $"“{bad}” isn’t a passage."; say.IsVisible = true; box.Box.Focus(); }
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Use(); } }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var go = new GlassButton("sf:printer", "Print…", accent: true); go.Click += Use; s.Children.Add(SheetHost.Buttons(no, go)); box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); }; return s;
        }, 520);
        if (got is null) return; double pt = PrintSizes[Math.Clamp(S.PrintSize, 0, 2)]; bool numbers = S.PrintNumbers, lines = S.PrintLines; var face = S.Face switch { "sans" => "Helvetica Neue", "charter" => "Charter", "iowan" => "Iowan Old Style", _ => "Georgia" };
        var (pdf, missing) = await Task.Run(() =>
        {
            var parts = chosen.Count > 0 && got == start ? [(start, chosen)] : Passages(got).All.Select(r => (r.ToString(), text.Passage(r))).ToList(); var some = parts.Where(p => p.Item2.Count > 0).ToList(); var none = parts.Where(p => p.Item2.Count == 0).Select(p => p.Item1).ToList();
            return (some.Count == 0 ? null : TextPdf.Make(string.Join("; ", some.Select(p => p.Item1)), PrintLines(some, t, pt, numbers, lines), face), none);
        });
        if (pdf is null) { Toast($"{t.Abbreviation} doesn’t have {string.Join(", ", missing)}."); return; } if (!(PrintStandIn?.Invoke(pdf) ?? Pdf.Print(pdf, got, this))) Toast("macOS’ print window couldn’t be shown."); else if (missing.Count > 0) Toast($"{t.Abbreviation} doesn’t have {string.Join(", ", missing)}.");
    }

    static IEnumerable<TextPdf.Line> PrintLines(List<(string Title, List<Verse> Verses)> parts, BibleTranslation t, double pt, bool numbers, bool lines)
    {
        static string Small(int n) => string.Concat(n.ToString(CultureInfo.InvariantCulture).Select(c => "⁰¹²³⁴⁵⁶⁷⁸⁹"[c - '0'])); var gap = new TextPdf.Line("", Size: pt * .55);
        foreach (var (title, verses) in parts)
        {
            yield return new(title, Bold: true, Size: pt * 1.5); yield return gap; var b = new StringBuilder(); bool many = verses.Any(v => v.Chapter != verses[0].Chapter); int chapter = -1;
            foreach (var v in verses)
            {
                if (b.Length > 0 && (lines || v.Paragraph || v.Chapter != chapter)) { yield return new(b.ToString(), Size: pt); if (!lines || v.Paragraph) yield return gap; b.Clear(); }
                if (many && v.Chapter != chapter) { if (chapter >= 0) yield return gap; yield return new(v.Reference.BookInfo.Name == "Psalms" ? $"Psalm {v.Chapter}" : $"Chapter {v.Chapter}", Bold: true, Size: pt * 1.1); yield return gap; } chapter = v.Chapter;
                if (b.Length > 0) b.Append(' '); if (numbers) b.Append(Small(v.Number)).Append('\u00A0'); b.Append(v.Text.Trim());
            }
            if (b.Length > 0) yield return new(b.ToString(), Size: pt); yield return gap; yield return gap;
        }
        yield return new($"{t.Name} ({t.Abbreviation})" + (t.License.Length > 0 ? " · " + t.License : ""), Size: 8.5);
    }
}
