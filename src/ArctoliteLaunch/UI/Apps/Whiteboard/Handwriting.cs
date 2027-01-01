using System.Windows.Ink;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Windows.UI.Input.Inking;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// Handwriting to text with Windows' own offline recogniser (Windows.UI.Input.Inking.InkRecognizerContainer, the one
/// the touch keyboard's handwriting panel uses). It needs a language with handwriting installed; everything is guarded,
/// so a PC without it just says so.
/// </summary>
public static class Handwriting
{
    public sealed record Result(string? Text, string? Error);

    /// <summary>
    /// Recognises <paramref name="strokes"/> (world coordinates, scaled by <paramref name="zoom"/> so the recogniser sees
    /// the writing at the size it was drawn on screen). Copies the points on the calling (UI) thread, recognises off it.
    /// </summary>
    public static async Task<Result> RecognizeAsync(StrokeCollection strokes, double zoom)
    {
        var copies = new List<List<(double X, double Y, float P)>>();
        double z = double.IsFinite(zoom) && zoom > 0 ? zoom : 1;
        foreach (var s in strokes)
        {
            var pts = new List<(double, double, float)>(s.StylusPoints.Count);
            foreach (var p in s.StylusPoints) pts.Add((p.X * z, p.Y * z, Math.Clamp(p.PressureFactor, 0.05f, 1f)));
            if (pts.Count >= 2) copies.Add(pts);
        }
        if (copies.Count == 0) return new(null, "Select some handwriting first");
        try
        {
            return await Task.Run(async () =>
            {
                var container = new InkRecognizerContainer();
                if (container.GetRecognizers().Count == 0)
                    return new Result(null, "No handwriting recogniser is installed. Add handwriting for your language in Windows Settings › Time & language › Language & region.");
                var builder = new InkStrokeBuilder();
                var ink = new InkStrokeContainer();
                foreach (var pts in copies)
                {
                    var points = pts.Select(p => new InkPoint(new Windows.Foundation.Point(p.X, p.Y), p.P)).ToList();
                    ink.AddStroke(builder.CreateStrokeFromInkPoints(points, System.Numerics.Matrix3x2.Identity));
                }
                var results = await container.RecognizeAsync(ink, InkRecognitionTarget.All);
                var words = new List<InkWord>();
                foreach (var r in results)
                {
                    var text = r.GetTextCandidates().FirstOrDefault();
                    var b = r.BoundingRect;
                    if (!string.IsNullOrWhiteSpace(text)) words.Add(new InkWord(text, new BoardRect(b.X / z, b.Y / z, b.Width / z, b.Height / z)));
                }
                var composed = InkText.Compose(words);
                return string.IsNullOrWhiteSpace(composed) ? new Result(null, "No words were recognised in that ink") : new Result(composed, null);
            });
        }
        catch (Exception ex)
        {
            // Not on this Windows (or the recogniser failed): say so, don't crash.
            Log.Warn("Whiteboard handwriting: " + ex.Message);
            return new(null, "Handwriting recognition isn't available on this PC");
        }
    }
}
