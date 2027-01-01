using System.Text.Json;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using SkiaSharp;

namespace Arctolite.UI.Photos;

/// <summary>
/// "ArctolitePhotos --check": the packaged app tries its parts without a window, and without looking at anybody's pictures:
/// its settings, an edit kept beside a picture made here, and the finished copy.
/// </summary>
static class SelfCheck
{
    public static int Run()
    {
        int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); } var dir = Directory.CreateTempSubdirectory("arctolite-photos").FullName; PhotosApp.Pictures = dir;
        try
        {
            var s = JsonSerializer.Deserialize<PhotosPrefs>(JsonSerializer.SerializeToUtf8Bytes(new PhotosPrefs { ExportKind = ".heic", Favorites = { "ä" } }, AppHost.Json), AppHost.Json)!; Is(s is { ExportKind: ".heic", Favorites: ["ä"] }, "settings are written and read");
            var photo = Path.Combine(dir, "a.jpg"); using (var b = new SKBitmap(800, 600)) { b.Erase(new SKColor(200, 60, 40)); using var d = b.Encode(SKEncodedImageFormat.Jpeg, 92); File.WriteAllBytes(photo, d.ToArray()); } var before = File.ReadAllBytes(photo);
            PhotoEditIo.SaveRecipe(photo, new EditRecipe { Saturation = -100 }); Is(PhotoEditIo.LoadRecipe(photo) is { Saturation: -100 } && PhotoEditIo.HasRecipe(photo), "an edit is kept beside the picture and read back");
            var made = PhotoEditIo.Bake(photo, PhotoEditIo.LoadRecipe(photo)!, false, out var why, default, Directory.CreateDirectory(Path.Combine(dir, "out")).FullName); using var p = made is null ? null : SKBitmap.Decode(made); var c = p?.GetPixel(400, 300) ?? default; Is(p is { Width: 800, Height: 600 } && Math.Abs(c.Red - c.Green) < 6 && Math.Abs(c.Red - c.Blue) < 6, "the finished copy shows it " + why); Is(File.ReadAllBytes(photo).AsSpan().SequenceEqual(before), "the original isn't touched");
        }
        catch (Exception x) { Is(false, x.GetType().Name + " " + x.Message); }
        finally { Directory.Delete(dir, true); }
        return bad == 0 ? 0 : 1;
    }
}
