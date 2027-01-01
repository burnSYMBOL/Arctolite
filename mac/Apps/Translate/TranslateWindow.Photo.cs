using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>"Translate a photo": macOS' own text recognition reads a picture into the Translate tab.</summary>
public sealed partial class TranslateWindow
{
    internal TranslateCameraWindow? CameraWindow { get; private set; }
    internal readonly List<ScreenTranslateWindow> Pictures = [];

    async Task PickPhoto()
    {
        if ((await Pick.Files(this, "Translate a photo", "Pictures", false, TranslateOcr.Kinds)).FirstOrDefault() is { } f) await TranslatePhoto(f);
    }

    /// <summary>Reads the text in a picture in the source language (or whichever it is), puts it in the Translate tab and translates it.</summary>
    Task TranslatePhoto(string path) => ReadPicture(() => TranslatePicture.From(path));

    async Task ReadPicture(Func<TranslatePicture> open)
    {
        ShowTab(0);
        SetStatus("Reading the picture…");
        try
        {
            var from = S.From;
            var lines = await Task.Run(() =>
            {
                var p = open();
                using (p.Shown) return TranslateOcr.Read(p.Data, p.Shown.PixelSize.Width, p.Shown.PixelSize.Height, from).Lines;
            });
            if (_closed) return;
            var text = string.Join("\n", lines.Select(l => l.Text));
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("No text found in that picture."); return; }
            if (text.Length > TranslateHistory.MaxText) text = text[..TranslateHistory.MaxText];
            CommitHistory();
            SetStatus("");
            _input.Text = text;
            _input.CaretIndex = 0;
            TranslateSoon(immediately: true);
        }
        catch (Exception ex)
        {
            Log.Warn("Translate photo: " + ex.GetType().Name);
            SetStatus("Couldn't read that picture: " + ex.Message);
        }
    }

    void OpenCamera()
    {
        if (CameraWindow is { } open) { open.Activate(); return; }
        var w = CameraWindow = new TranslateCameraWindow(this);
        w.Closed += (_, _) => CameraWindow = null;
        w.Show();
    }

    async Task ScreenMenu()
    {
        int i = await Sheets.Pick("Translate the screen", [("sf:rectangle.dashed", "Pick part of the screen"), ("sf:photo", "Open a screenshot or picture")], "The text is read and shown translated in place.");
        if (i == 0) await ScreenTranslate.Start(this);
        else if (i == 1 && (await Pick.Files(this, "Translate a screenshot", "Pictures", false, TranslateOcr.Kinds)).FirstOrDefault() is { } f) await ScreenTranslate.OpenPicture(this, f);
    }

    /// <summary>A picture in a window of its own, translated in place.</summary>
    internal void ShowPicture(TranslatePicture p, string what)
    {
        var w = new ScreenTranslateWindow(this, p, what);
        Pictures.Add(w);
        w.Closed += (_, _) => Pictures.Remove(w);
        w.Show();
    }
    void CloseOthers() { CameraWindow?.Close(); foreach (var w in Pictures.ToArray()) w.Close(); }
}
