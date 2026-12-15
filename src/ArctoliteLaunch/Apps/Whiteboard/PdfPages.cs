using Arctolite.Services;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>PDF pages as pictures, drawn by Windows' own PDF engine (Windows.Data.Pdf), off the UI thread.</summary>
public static class PdfPages
{
    public static Task<int> CountAsync(string path) => Task.Run(async () =>
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var doc = await PdfDocument.LoadFromFileAsync(file);
        return (int)doc.PageCount;
    });

    /// <summary>
    /// PNGs of the chosen pages (0-based), <paramref name="widthPx"/> wide, on white, each with its decoded (frozen)
    /// picture. Pages that fail are skipped.
    /// </summary>
    public static Task<List<(byte[] Png, System.Windows.Media.Imaging.BitmapSource Bitmap)>> RenderAsync(string path, IReadOnlyList<int> pages, int widthPx) => Task.Run(async () =>
    {
        var result = new List<(byte[], System.Windows.Media.Imaging.BitmapSource)>();
        var file = await StorageFile.GetFileFromPathAsync(path);
        var doc = await PdfDocument.LoadFromFileAsync(file);
        foreach (var index in pages)
        {
            if (index < 0 || index >= doc.PageCount) continue;
            try
            {
                using var page = doc.GetPage((uint)index);
                using var stream = new InMemoryRandomAccessStream();
                var opts = new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Clamp(widthPx, 64, 4000),
                    BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
                    BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
                };
                await page.RenderToStreamAsync(stream, opts);
                var bytes = new byte[stream.Size];
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
                if (BoardStore.Decode(bytes, 0) is { } bmp) result.Add((bytes, bmp));
            }
            catch (Exception ex) { Log.Warn($"Whiteboard PDF page {index + 1}: " + ex.Message); }
        }
        return result;
    });
}
