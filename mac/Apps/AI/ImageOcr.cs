using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Pictures for a model that can't see: macOS' own text recognition (on this Mac, nothing to download) reads the text in
/// each picture, and the text goes to the model as an attached document it can quote and cite.
/// </summary>
internal static class ImageOcr
{
    /// <summary>
    /// The pictures' text as documents ("Text in photo.jpg"). Pictures with no text give a short document saying so (so
    /// the model doesn't invent what's in them).
    /// </summary>
    public static Task<List<AIDocument>> AsDocumentsAsync(IReadOnlyList<AIImage> images, CancellationToken ct) => Task.Run(() =>
    {
        var docs = new List<AIDocument>();
        foreach (var img in images)
        {
            ct.ThrowIfCancellationRequested();
            string? text = null;
            try { text = Mac.OcrText(img.Data); } catch (IOException ex) { Log.Info("AI picture text: " + ex.Message); }
            var name = Path.GetFileName(img.Path);
            docs.Add(new AIDocument(img.Path, "Text in " + name, PictureText(name, text)));
        }
        return docs;
    }, ct);

    /// <summary>The document text for one picture's recognised text.</summary>
    public static string PictureText(string name, string? text) =>
        text is null ? $"The picture {name} couldn't be read with text recognition. You can't see pictures, so you can only answer about text in them; say so."
        : string.IsNullOrWhiteSpace(text) ? $"No text was found in the picture {name}. You can't see the picture itself (only text recognition was used); say so instead of describing it."
        : $"Text recognised in the picture {name} (by macOS; it may contain recognition errors; you can't see the picture itself):\n\n{text.Trim()}";
}
