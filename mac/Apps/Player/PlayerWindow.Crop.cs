using Arctolite.Core.Settings;

namespace Arctolite.UI.Player;

/// <summary>
/// Crop: the part of the picture that's wanted is laid out as if it were the whole picture; what sticks out is covered in
/// black by the window above the video. The video itself isn't touched, so it costs nothing.
/// </summary>
public sealed partial class PlayerWindow
{
    static readonly Rect Whole = new(0, 0, 1, 1);
    /// <summary>The part that's shown, in parts of the upright picture.</summary>
    Rect _crop = Whole; string _cropName = "";
    readonly Border[] _masks = [Mask(), Mask(), Mask(), Mask()];
    static Border Mask() => new() { Background = Brushes.Black, IsHitTestVisible = false, IsVisible = false };
    internal Rect Crop => _crop;

    static readonly (string Name, double Ratio)[] Crops = [("16:9", 16 / 9.0), ("16:10", 1.6), ("4:3", 4 / 3.0), ("1.85:1 (cinema)", 1.85), ("2.00:1", 2), ("2.35:1 (cinema)", 2.35), ("2.39:1 (cinema)", 2.39), ("1:1", 1), ("9:16 (tall)", 9 / 16.0)];

    void ShowCropMenu()
    {
        if (_isAudio || _media is null) return;
        var items = new List<(string, string, Action)> { (_crop == Whole ? Glyph.Check : "", "Off (whole picture)", () => SetCrop(Whole, "")), (_cropName == "bars" ? Glyph.Check : "sf:crop", "Remove black bars", () => _ = RemoveBars()), ("", "-", () => { }) };
        foreach (var (name, r) in Crops) items.Add((_cropName == name ? Glyph.Check : "", name, () => SetCrop(Centred(r), name)));
        ShowMenu(_aspect.IsVisible ? _aspect : _moreBtn, "Crop", items);
    }
    Rect Centred(double ratio) => ratio > _natural ? new(0, (1 - _natural / ratio) / 2, 1, _natural / ratio) : new((1 - ratio / _natural) / 2, 0, ratio / _natural, 1);
    void SetCrop(Rect r, string name) { _crop = r; _cropName = name; _zoom = 1; _panX = _panY = 0; LayoutVideo(); Flash(name.Length == 0 ? "Whole picture" : name == "bars" ? "Black bars removed" : "Crop " + name); }

    /// <summary>Looks at a few moments (a dark scene has black edges too) and keeps what's never black.</summary>
    async Task RemoveBars()
    {
        if (_screen is not { } screen || _mp is null) return; Flash("Looking for black bars…"); Rect? seen = null; var path = _loadedPath;
        for (int i = 0; i < (_mp.IsPlaying ? 5 : 1); i++)
        {
            if (i > 0) await Task.Delay(400); if (_closed || path != _loadedPath) return; var r = await Task.Run(() => screen.Lit()); if (r is { } x) seen = seen is { } s ? s.Union(x) : x;
        }
        if (_closed || path != _loadedPath) return; if (seen is not { } lit) { Flash("Too dark to tell. Try again in a brighter scene"); return; }
        if (lit.Width > 0.985 && lit.Height > 0.985) { Flash("No black bars found"); return; } if (lit.Width < 0.3 || lit.Height < 0.3) { Flash("Too dark to tell. Try again in a brighter scene"); return; } SetCrop(lit, "bars");
    }

    /// <summary>The crop as it lies on the screen once the picture is turned.</summary>
    Rect TurnedCrop() => OnScreen(_crop);
    /// <summary>A part of the upright picture as it lies once it's turned and flipped.</summary>
    Rect OnScreen(Rect p)
    {
        var r = _rotation switch { 90 => new Rect(1 - p.Bottom, p.X, p.Height, p.Width), 180 => new(1 - p.Right, 1 - p.Bottom, p.Width, p.Height), 270 => new(p.Y, 1 - p.Right, p.Height, p.Width), _ => p };
        return _flipX || _flipY ? new(_flipX ? 1 - r.Right : r.X, _flipY ? 1 - r.Bottom : r.Y, r.Width, r.Height) : r;
    }

    /// <summary>Covers everything outside a part of the window (null: nothing).</summary>
    void PlaceMasks(Rect? at)
    {
        double W = _host.ActualWidth, H = _host.ActualHeight; void Put(Border b, double x, double y, double w, double h) { b.IsVisible = at is not null && w > 0.2 && h > 0.2; if (!b.IsVisible) return; b.Width = w; b.Height = h; Canvas.SetLeft(b, x); Canvas.SetTop(b, y); }
        var r = at ?? default; double top = Math.Clamp(r.Y, 0, H), bottom = Math.Clamp(r.Bottom, 0, H); Put(_masks[0], 0, 0, W, top); Put(_masks[1], 0, bottom, W, H - bottom); Put(_masks[2], 0, top, Math.Clamp(r.X, 0, W), bottom - top); Put(_masks[3], Math.Clamp(r.Right, 0, W), top, W - Math.Clamp(r.Right, 0, W), bottom - top);
    }
}
