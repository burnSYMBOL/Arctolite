using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace Arctolite.UI.Apps.Translate;

/// <summary>"Translate a photo": Windows' own text recognition (Windows.Media.Ocr) reads a picture into the Translate tab.</summary>
public sealed partial class TranslateWindow
{
    async Task PickPhoto()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Translate a photo",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog(this) != true) return;
        await TranslatePhoto(dlg.FileName);
    }

    /// <summary>
    /// Reads the text in a picture with the recogniser for the source language when Windows has it (otherwise the
    /// languages of the user's profile), puts it in the Translate tab and translates it.
    /// </summary>
    async Task TranslatePhoto(string path)
    {
        ShowTab(0);
        SetStatus("Reading the photo…");
        try
        {
            var text = await Task.Run(async () =>
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                using var stream = await file.OpenReadAsync();
                var decoder = await BitmapDecoder.CreateAsync(stream);
                // Windows' recogniser takes pictures up to OcrEngine.MaxImageDimension on each side.
                uint max = OcrEngine.MaxImageDimension, w = decoder.PixelWidth, h = decoder.PixelHeight;
                var transform = new BitmapTransform();
                if (w > max || h > max)
                {
                    double k = Math.Min((double)max / w, (double)max / h);
                    transform.ScaledWidth = (uint)(w * k);
                    transform.ScaledHeight = (uint)(h * k);
                }
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
                var engine = OcrEngineFor(S.From == TranslateApp.Detect ? null : S.From)
                    ?? throw new InvalidOperationException("Windows has no text recognition installed. Add a language with Optical character recognition in Settings › Time & language › Language & region.");
                var result = await engine.RecognizeAsync(bitmap);
                // One line per line of the picture; languages without spaces (Chinese, Japanese) come back word by word.
                return string.Join("\n", result.Lines.Select(l => l.Text));
            });
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("No text found in that photo."); return; }
            _input.Text = text;
            _input.CaretIndex = 0;
            SetStatus("");
            TranslateSoon(immediately: true);
        }
        catch (Exception ex)
        {
            Log.Info("Translate photo: " + ex.Message);
            SetStatus("Couldn't read that photo: " + ex.Message);
        }
    }

    void OpenCamera()
    {
        var w = new TranslateCameraWindow();
        w.Show();
        w.Activate();
    }

    async Task ScreenMenu()
    {
        int i = await Sheets.Pick("Translate the screen", new[] { ("\uE8C1", "Pick part of the screen"), (Glyph.Picture, "Open a screenshot or picture") },
            "The text is read and shown translated in place.");
        if (i == 0) await ScreenTranslate.Start(this);
        else if (i == 1)
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
            {
                Title = "Translate a screenshot",
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*",
                InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots"),
            };
            if (dlg.ShowDialog(this) == true) ScreenTranslate.OpenPicture(dlg.FileName);
        }
    }

    static OcrEngine? OcrEngineFor(string? code)
    {
        if (code is not null)
        {
            var tags = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag);
            if (TranslateLanguages.RankSpeechTags(tags, code).FirstOrDefault() is { } tag)
                return OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
        }
        return OcrEngine.TryCreateFromUserProfileLanguages();
    }
}
