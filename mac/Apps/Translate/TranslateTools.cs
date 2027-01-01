using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>A picture ready to be read and shown: upright, as PNG, JPEG or BMP.</summary>
public sealed record TranslatePicture(byte[] Data, Bitmap Shown)
{
    /// <summary>Opens a picture file (also HEIC and turned photos), at most 5000 pixels wide or high. Not on the UI thread.</summary>
    public static TranslatePicture From(string path)
    {
        if (!File.Exists(path)) throw new IOException("The file isn't there any more.");
        var d = Mac.Thumbnail(path, 5000) ?? throw new IOException("This isn't a picture that can be opened."); using var m = new MemoryStream(d); return new(d, new Bitmap(m));
    }
    public static TranslatePicture From(Bitmap b) { using var m = new MemoryStream(); b.Save(m, new PngBitmapEncoderOptions()); return new(m.ToArray(), b); }
}

/// <summary>macOS' own text recognition (Vision, on this Mac) to lines with their boxes.</summary>
public static class TranslateOcr
{
    static List<string>? _languages;
    /// <summary>Vision's name for a language ("" : it works it out itself), or null when it can't read that language.</summary>
    static string? TagFor(string? code)
    {
        if (code is null or TranslateApp.Detect) return "";
        var all = _languages ??= Mac.OcrLanguages();
        return all.Count == 0 ? "" : TranslateLanguages.RankSpeechTags(all, code).FirstOrDefault();
    }

    /// <summary>Reads a picture; boxes are in its pixels. Not on the UI thread.</summary>
    public static (List<OcrLine> Lines, bool NoSpaces) Read(byte[] picture, int w, int h, string? language)
    {
        var tag = TagFor(language) ?? throw new TranslateEngineException("macOS can't read " + TranslateLanguages.Name(language!) + " in pictures yet.");
        var lines = new List<OcrLine>(); var words = new List<string>(); Rect box = default;
        foreach (var word in Mac.Ocr(picture, tag))
        {
            box = words.Count == 0 ? word.At : box.Union(word.At); words.Add(word.Text);
            if (!word.LineEnd) continue;
            lines.Add(new OcrLine(string.Join(' ', words), box.X * w, box.Y * h, box.Width * w, box.Height * h)); words.Clear();
        }
        int letters = 0, east = 0; foreach (var c in lines.SelectMany(l => l.Text)) { if (!char.IsLetter(c)) continue; letters++; if (c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF') east++; }
        return (lines, east * 2 > letters); // Chinese and Japanese are written without spaces
    }
    public static Task<(List<OcrLine> Lines, bool NoSpaces)> ReadAsync(TranslatePicture p, string? language) { int w = p.Shown.PixelSize.Width, h = p.Shown.PixelSize.Height; return Task.Run(() => Read(p.Data, w, h, language)); }
    /// <summary>The names of the files that can be read.</summary>
    public static readonly string[] Kinds = ["png", "jpg", "jpeg", "heic", "webp", "gif", "tif", "tiff", "bmp"];
}

/// <summary>
/// Translation for a window that isn't the main Translate window (camera, screen): its own engine, the
/// languages from Translate's settings (or detected), and many pieces at once through <see cref="TextBatch"/>.
/// </summary>
public sealed class TranslateRunner : IDisposable
{
    readonly Func<IReadOnlyList<InstalledPair>, string, Task<string>>? _translate;
    BergamotEngine? _engine;
    bool _disposed;

    /// <param name="translate">An engine to use instead of starting one (the Translate window's own).</param>
    public TranslateRunner(Func<IReadOnlyList<InstalledPair>, string, Task<string>>? translate = null) { _translate = translate; }

    /// <summary>The source language: the setting, or detected from <paramref name="sample"/>; null when it can't be told.</summary>
    public static string? SourceFor(string sample, string? from = null)
    {
        from ??= TranslateApp.Settings.From;
        if (from != TranslateApp.Detect) return from;
        var installed = TranslateApp.Store.InstalledLanguages().Append(TranslateLanguages.Pivot).ToHashSet();
        var catalog = TranslateApp.Catalog;
        return LanguageDetector.DetectSource(sample, catalog.IsEmpty ? null : catalog.Sources, installed, TranslateApp.Settings.To)?.Code;
    }

    /// <summary>
    /// Translates the pieces into <paramref name="to"/> (default: Translate's "to" language). Throws
    /// <see cref="TranslateEngineException"/> with a readable message when a language must be downloaded first.
    /// Call from the UI thread.
    /// </summary>
    public async Task<(string[] Result, string From, string To)> TranslateAsync(IReadOnlyList<string> pieces, IProgress<double>? progress, CancellationToken ct, string? from = null, string? to = null)
    {
        to ??= TranslateApp.Settings.To;
        var sample = string.Join(" ", pieces.Where(p => p.Trim().Length > 0).Take(40));
        if (sample.Trim().Length == 0) return (pieces.ToArray(), from ?? TranslateApp.Detect, to);
        var src = SourceFor(sample, from) ?? throw new TranslateEngineException("Couldn't tell which language this is. Choose it in Translate.");
        if (src == to) return (pieces.ToArray(), src, to);
        var plan = PairPlanner.Plan(TranslateApp.Catalog, src, to, TranslateApp.IsInstalled);
        if (!plan.CanRun) throw new TranslateEngineException(TranslateApp.Catalog.IsEmpty ? "Get the language list in Translate › Languages first." : plan.Message + " (Translate › Languages)");
        var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)).ToList();
        if (legs.Any(l => l is null)) throw new TranslateEngineException(plan.Message);
        var result = await TextBatch.TranslateAsync(pieces, text => _translate is not null ? _translate(legs!, text) : Glossary.Run(text, src, to, (t, html) => Engine().TranslateAsync(legs!, t, html)), progress, ct);
        return (result, src, to);
    }

    /// <summary>A document's paragraphs, each made of pieces that look different; your own words are put in. The pieces come back in the translation's order.</summary>
    internal async Task<(List<List<(int Run, string Text)>> Result, string From, string To)> TranslateDocAsync(OpenDoc doc, Func<IReadOnlyList<InstalledPair>, string, bool, Task<string>> engine, IProgress<double>? progress, CancellationToken ct)
    {
        List<List<(int, string)>> Same() => doc.Paras.Select(p => p.Select((string t, int i) => (i, t)).ToList()).ToList(); var to = TranslateApp.Settings.To; var src = SourceFor(string.Join(" ", doc.Paras.Take(60).Select(p => string.Concat(p)))) ?? throw new TranslateEngineException("Couldn't tell which language this is. Choose it in Translate."); if (src == to) return (Same(), src, to);
        var plan = PairPlanner.Plan(TranslateApp.Catalog, src, to, TranslateApp.IsInstalled); if (!plan.CanRun) throw new TranslateEngineException(TranslateApp.Catalog.IsEmpty ? "Get the language list in Translate › Languages first." : plan.Message + " (Translate › Languages)"); var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)).ToList(); if (legs.Any(l => l is null)) throw new TranslateEngineException(plan.Message);
        // The same words are done once (tables and forms repeat a lot).
        var terms = Glossary.For(src, to); var put = new List<List<string>>(); var html = new List<string>(); var which = new int[doc.Paras.Count]; var seen = new Dictionary<string, int>(); for (int i = 0; i < doc.Paras.Count; i++) { int p = i; var mine = new List<string>(); var h = TextBatch.Clean(Pieces.Join(doc.Paras[i], terms, mine, r => doc.Keep(p, r))); if (!seen.TryGetValue(h, out int at)) { seen[h] = at = html.Count; html.Add(h); put.Add(mine); } which[i] = at; }
        var back = await TextBatch.TranslateAsync(html, t => engine(legs!, t, true), progress, ct); return (which.Select((w, i) => Pieces.Split(Glossary.Fill(back[w], put[w]), doc.Paras[i].Length)).ToList(), src, to);
    }

    BergamotEngine Engine()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(TranslateRunner));
        return _engine ??= new BergamotEngine(TranslateApp.Store);
    }

    /// <summary>A sheet to choose the language to translate into (downloaded ones and English).</summary>
    public static async Task<bool> PickTarget(SheetHost sheets)
    {
        var codes = TranslateApp.Store.InstalledLanguages().Append(TranslateLanguages.Pivot).Distinct().OrderBy(TranslateLanguages.Name, StringComparer.CurrentCulture).ToList();
        var to = TranslateApp.Settings.To;
        int i = await sheets.Pick("Translate into", codes.Select(c => (c == to ? Glyph.Check : "", TranslateLanguages.Name(c))).ToList(), "Downloaded languages. Get more in Translate › Languages.");
        if (i < 0) return false;
        TranslateApp.Settings.To = codes[i];
        TranslateApp.Remember(codes[i]);
        TranslateApp.SaveSettings();
        return true;
    }

    public void Dispose()
    {
        _disposed = true;
        _engine?.Dispose();
        _engine = null;
    }
}

/// <summary>
/// A picture with translated text drawn over the boxes it came from: the picture and the boxes share one pixel
/// grid inside a Viewbox, so they line up at any size.
/// </summary>
public sealed class TranslatedPicture : Grid
{
    readonly Image _image = new() { Stretch = Stretch.Fill };
    readonly Canvas _boxes = new() { IsHitTestVisible = false };
    readonly Grid _surface = new();
    // Own brushes (never the shared Theme ones on these frozen-friendly boxes).
    static readonly SolidColorBrush BoxFill = Freeze(new SolidColorBrush(Color.FromArgb(0xFB, 0xFB, 0xFB, 0xF8)));
    static readonly SolidColorBrush BoxText = Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)));
    static readonly SolidColorBrush BoxLine = Freeze(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)));

    static SolidColorBrush Freeze(SolidColorBrush b) { return b; }

    /// <summary>Boxes only (the camera's picture lies under the window).</summary>
    public bool SeeThrough { set => _image.IsVisible = !value; }
    public bool ShowTranslations { get; set; } = true;

    public TranslatedPicture()
    {
        _surface.Children.Add(_image);
        _surface.Children.Add(_boxes);
        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = _surface });
    }

    public void SetPicture(ImageSource? src, int w, int h)
    {
        _image.Source = src;
        _surface.Width = w;
        _surface.Height = h;
        _boxes.Width = w;
        _boxes.Height = h;
    }

    public void ClearBoxes() => _boxes.Children.Clear();

    /// <summary>Draws each block's translation over its box (shrunk to fit, a little padding around).</summary>
    public void SetBoxes(IReadOnlyList<OcrBlock> blocks, IReadOnlyList<string> translations)
    {
        _boxes.Children.Clear();
        if (!ShowTranslations) return;
        for (int i = 0; i < blocks.Count && i < translations.Count; i++)
        {
            var b = blocks[i];
            var text = translations[i];
            if (string.IsNullOrWhiteSpace(text)) continue;
            double pad = Math.Max(1, b.H / b.Lines * 0.12);
            double w = b.W + 2 * pad, h = b.H + 2 * pad;
            double lineH = b.H / Math.Max(1, b.Lines);
            double size = OcrLayout.FitFontSize(text, w - 2 * pad, h - 2 * pad, min: Math.Max(6, lineH * 0.35), max: lineH * 0.9);
            var tb = new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = BoxText, FontFamily = Skin.UiFont,
                LineHeight = size * 1.15, FlowDirection = TextFlow.Of(text),
            };
            var border = new Border
            {
                Width = w, Height = Math.Max(h, size * 1.3 + 2 * pad), Background = BoxFill, BorderBrush = BoxLine, BorderThickness = new Thickness(Math.Max(0.5, lineH / 40)),
                CornerRadius = new CornerRadius(Math.Min(6, lineH / 5)), Padding = new Thickness(pad), Child = tb, ClipToBounds = true,
            };
            Canvas.SetLeft(border, b.X - pad);
            Canvas.SetTop(border, b.Y - pad);
            _boxes.Children.Add(border);
        }
    }
}

static class TextFlow
{
    /// <summary>Arabic, Hebrew and their relatives are written from right to left: by the first letter that says.</summary>
    public static FlowDirection Of(string? s)
    {
        foreach (var c in s ?? "") { if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC') return FlowDirection.RightToLeft; if (char.IsLetter(c)) break; }
        return FlowDirection.LeftToRight;
    }
}
