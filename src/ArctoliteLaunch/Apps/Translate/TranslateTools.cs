using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrLine = Arctolite.Core.Apps.Translate.OcrLine;

namespace Arctolite.UI.Apps.Translate;

/// <summary>Windows' own text recognition (Windows.Media.Ocr) to lines with their boxes.</summary>
public static class TranslateOcr
{
    public static OcrEngine? EngineFor(string? code)
    {
        if (code is not null && code != TranslateApp.Detect)
        {
            var tags = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag);
            if (TranslateLanguages.RankSpeechTags(tags, code).FirstOrDefault() is { } tag)
                return OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
        }
        return OcrEngine.TryCreateFromUserProfileLanguages();
    }

    public const string NoRecognizer = "Windows has no text recognition installed. Add a language with Optical character recognition in Settings › Time & language › Language & region.";

    /// <summary>Reads BGRA pixels (scaled down to the recogniser's limit if needed); boxes are in the given pixels.</summary>
    public static async Task<(List<OcrLine> Lines, bool NoSpaces)> ReadAsync(byte[] bgra, int w, int h, string? language)
    {
        var engine = EngineFor(language) ?? throw new InvalidOperationException(NoRecognizer);
        using var full = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        double scale = 1;
        SoftwareBitmap bmp = full;
        SoftwareBitmap? scaled = null;
        uint max = OcrEngine.MaxImageDimension;
        if (w > max || h > max)
        {
            scale = Math.Min((double)max / w, (double)max / h);
            scaled = await Scale(full, (uint)(w * scale), (uint)(h * scale));
            bmp = scaled;
        }
        try
        {
            var result = await engine.RecognizeAsync(bmp);
            var lines = new List<OcrLine>();
            foreach (var l in result.Lines)
            {
                if (l.Words.Count == 0) continue;
                double x0 = l.Words.Min(x => x.BoundingRect.X), y0 = l.Words.Min(x => x.BoundingRect.Y);
                double x1 = l.Words.Max(x => x.BoundingRect.X + x.BoundingRect.Width), y1 = l.Words.Max(x => x.BoundingRect.Y + x.BoundingRect.Height);
                lines.Add(new OcrLine(l.Text, x0 / scale, y0 / scale, (x1 - x0) / scale, (y1 - y0) / scale));
            }
            var tag = engine.RecognizerLanguage.LanguageTag;
            bool noSpaces = tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
            return (lines, noSpaces);
        }
        finally { scaled?.Dispose(); }
    }

    static async Task<SoftwareBitmap> Scale(SoftwareBitmap src, uint w, uint h)
    {
        using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var enc = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId, ms);
        enc.SetSoftwareBitmap(src);
        enc.BitmapTransform.ScaledWidth = w;
        enc.BitmapTransform.ScaledHeight = h;
        await enc.FlushAsync();
        var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ms);
        return await dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }

    /// <summary>A WPF picture's pixels as BGRA (for OCR).</summary>
    public static (byte[] Pixels, int W, int H) Pixels(BitmapSource src)
    {
        var b = src.Format == PixelFormats.Bgra32 || src.Format == PixelFormats.Pbgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight;
        var px = new byte[w * h * 4];
        b.CopyPixels(px, w * 4, 0);
        return (px, w, h);
    }
}

/// <summary>
/// Translation for a window that isn't the main Translate window (camera, screen, documents): its own engine, the
/// languages from Translate's settings (or detected), and many pieces at once through <see cref="TextBatch"/>.
/// </summary>
public sealed class TranslateRunner : IDisposable
{
    readonly Window _owner;
    readonly Func<IReadOnlyList<InstalledPair>, string, Task<string>>? _translate;
    BergamotEngine? _engine;
    bool _disposed;

    /// <param name="translate">An engine to use instead of starting one (the Translate window's own).</param>
    public TranslateRunner(Window owner, Func<IReadOnlyList<InstalledPair>, string, Task<string>>? translate = null) { _owner = owner; _translate = translate; }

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
        if (!plan.CanRun) throw new TranslateEngineException(TranslateApp.Catalog.IsEmpty ? "Open Translate once while online to get the language list." : plan.Message + " (Translate › Languages)");
        var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)).ToList();
        if (legs.Any(l => l is null)) throw new TranslateEngineException(plan.Message);
        var result = await TextBatch.TranslateAsync(pieces, text => _translate is not null ? _translate(legs!, text) : Engine().TranslateAsync(legs!, text), progress, ct);
        return (result, src, to);
    }

    BergamotEngine Engine()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(TranslateRunner));
        return _engine ??= new BergamotEngine(_owner, TranslateApp.Store);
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
    static readonly SolidColorBrush BoxFill = Freeze(new SolidColorBrush(Color.FromArgb(0xEE, 0xFB, 0xFB, 0xF8)));
    static readonly SolidColorBrush BoxText = Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)));
    static readonly SolidColorBrush BoxLine = Freeze(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)));

    static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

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
                Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = BoxText, FontFamily = Theme.UiFont,
                LineHeight = size * 1.15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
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
