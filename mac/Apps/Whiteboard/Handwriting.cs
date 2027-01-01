using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

/// <summary>Handwriting to text with macOS' own reader (Vision), on this Mac: the ink is drawn black on white and read like a photo of a note.</summary>
public static class Handwriting
{
    public sealed record Result(string? Text, string? Error);

    /// <summary>
    /// Recognises <paramref name="strokes"/> (world coordinates, scaled by <paramref name="zoom"/> so the reader sees the
    /// writing at the size it was drawn on screen). Never blocks: the drawing and the reading happen elsewhere.
    /// </summary>
    public static async Task<Result> RecognizeAsync(StrokeCollection strokes, double zoom)
    {
        var shapes = strokes.Where(s => !s.Look.IsHighlighter && s.Points.Length > 0)
            .Select(s => new InkShape(s.Points, s.Look with { Color = Colors.Black, IsHighlighter = false })).ToList();
        if (shapes.Count == 0) return new(null, "Select some handwriting first");
        try
        {
            return await Task.Run(() =>
            {
                var b = shapes.Select(s => s.Bounds).Around();
                // Twice the screen's size reads best; a very large selection is kept within reason.
                double z = 2 * (double.IsFinite(zoom) && zoom > 0 ? zoom : 1); const double pad = 40;
                z = Math.Min(z, 4000 / Math.Max(1e-9, Math.Max(b.Width, b.Height)));
                int w = (int)Math.Ceiling(b.Width * z + 2 * pad), h = (int)Math.Ceiling(b.Height * z + 2 * pad);
                using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (s is null) return new Result(null, "That's too much to read at once");
                s.Canvas.Clear(SKColors.White);
                InkDraw.All(s.Canvas, shapes, z, pad - b.X * z, pad - b.Y * z);
                using var img = s.Snapshot(); using var png = img.Encode(SKEncodedImageFormat.Png, 80);
                var words = Mac.Ocr(png.ToArray()).Where(x => !string.IsNullOrWhiteSpace(x.Text))
                    .Select(x => new InkWord(x.Text, new BoardRect((x.At.X * w - pad) / z + b.X, (x.At.Y * h - pad) / z + b.Y, x.At.Width * w / z, x.At.Height * h / z))).ToList();
                var text = InkText.Compose(words);
                return string.IsNullOrWhiteSpace(text) ? new Result(null, "No words were recognised in that ink") : new Result(text, null);
            });
        }
        catch (Exception ex)
        {
            Log.Warn("Whiteboard handwriting: " + ex.GetType().Name);
            return new(null, "Handwriting couldn't be read on this Mac");
        }
    }
}
