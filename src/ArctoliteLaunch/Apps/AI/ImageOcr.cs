using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Pictures for a model that can't see: Windows' own text recognition (Windows.Media.Ocr, on the device, no download)
/// reads the text in each picture, and the text goes to the model as an attached document it can quote and cite.
/// </summary>
internal static class ImageOcr
{
    /// <summary>True when Windows has a text recogniser for one of the user's languages.</summary>
    public static bool Available
    {
        get
        {
            try { return OcrEngine.AvailableRecognizerLanguages.Count > 0; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>The text in a picture (one line per line), "" when there's none, null when it couldn't be read. Runs off the UI thread.</summary>
    public static Task<string?> ReadAsync(byte[] picture, CancellationToken ct = default) => Task.Run(async () =>
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var w = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                w.WriteBytes(picture);
                await w.StoreAsync();
                await w.FlushAsync();
                w.DetachStream();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            uint max = OcrEngine.MaxImageDimension, wd = decoder.PixelWidth, h = decoder.PixelHeight;
            var transform = new BitmapTransform();
            if (wd > max || h > max)
            {
                double k = Math.Min((double)max / wd, (double)max / h);
                transform.ScaledWidth = (uint)(wd * k);
                transform.ScaledHeight = (uint)(h * k);
            }
            ct.ThrowIfCancellationRequested();
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return null;
            var result = await engine.RecognizeAsync(bitmap);
            return string.Join("\n", result.Lines.Select(l => l.Text));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Info("AI picture text: " + ex.Message); return null; }
    }, ct);

    /// <summary>
    /// The pictures' text as documents ("Text in photo.jpg"), for a model that can't see. Pictures with no text give a
    /// short document saying so (so the model doesn't invent what's in them).
    /// </summary>
    public static async Task<List<AIDocument>> AsDocumentsAsync(IReadOnlyList<AIImage> images, CancellationToken ct)
    {
        var docs = new List<AIDocument>();
        foreach (var img in images)
        {
            var text = await ReadAsync(img.Data, ct);
            var name = Path.GetFileName(img.Path);
            docs.Add(new AIDocument(img.Path, "Text in " + name, PictureText(name, text)));
        }
        return docs;
    }

    /// <summary>The document text for one picture's recognised text (pure; tested).</summary>
    public static string PictureText(string name, string? text) =>
        text is null ? $"The picture {name} couldn't be read with text recognition. The model can't see pictures, so it can only answer about text in them."
        : string.IsNullOrWhiteSpace(text) ? $"No text was found in the picture {name} (text recognition only; the model can't see the picture itself)."
        : $"Text recognised in the picture {name} (Windows text recognition; it may contain recognition errors):\n\n{text.Trim()}";
}
