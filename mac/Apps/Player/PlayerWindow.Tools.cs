using System.Diagnostics;
using System.Globalization;
using Arctolite.Core.Apps.Player;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's video tools: A-B repeat, frame-by-frame stepping, screenshots (Pictures › Arctolite) and the
/// Tools menu that gathers them with picture in picture. Speed (0.25× to 4×, pitch kept natural by VLC's
/// time-stretching) is in the main part.
/// </summary>
public sealed partial class PlayerWindow
{
    readonly ABLoop _ab = new();
    readonly DispatcherTimer _abTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    GlassButton _abPill = null!;
    GlassButton _toolsBtn = null!;

    /// <summary>Called once from the constructor: the Tools button, the A-B pill and the toast.</summary>
    void BuildTools()
    {
        _toolsBtn = Btn("\uE90F", "Video tools: screenshot, frame by frame, A-B repeat", ShowToolsMenu);
        _abPill = new GlassButton("\uE8EE", "A-B") { MinHeight = 36, Padding = new Thickness(16, 0, 18, 0), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        _abPill.Click += () => { _ab.Clear(); UpdateAB(); Flash("A-B repeat off"); };
        _rightCards.Children.Insert(0, _abPill);
        _abTimer.Tick += (_, _) => CheckABLoop();
    }

    void ShowToolsMenu()
    {
        var items = new List<(string, string, Action)>
        {
            ("\uE722", "Screenshot (S)", TakeScreenshot),
            ("sf:forward.frame.fill", "Next frame (.)", () => FrameStepBy(1)),
            ("sf:backward.frame.fill", "Previous frame (,)", () => FrameStepBy(-1)),
        };
        long t = Math.Max(0, _mp?.Time ?? 0);
        if (_ab.A is null) items.Add(("\uE8EE", $"A-B repeat: start here ({Fmt(t)})", () => ABButton()));
        else if (_ab.B is null) items.Add(("\uE8EE", $"A-B repeat: end here ({Fmt(t)})", () => ABButton()));
        if (_ab.A is not null) items.Add((Glyph.Close, "Turn off A-B repeat", () => { _ab.Clear(); UpdateAB(); Flash("A-B repeat off"); }));
        items.Add(("sf:pip.enter", _mode == "pip" ? "Back to full size (I)" : "Picture in picture (I)", TogglePip));
        items.Add(("\uE8B7", "Open the screenshots folder", OpenScreenshotFolder));
        ShowMenu(_toolsBtn.IsVisible ? _toolsBtn : _moreBtn, "Video tools", items);
    }

    // ───────── A-B repeat ─────────

    /// <summary>B key or the menu: set A, then B, then turn it off.</summary>
    void ABButton()
    {
        if (_mp is null || _mp.Length <= 0) { Flash("Play a video first"); return; }
        long t = Math.Max(0, _mp.Time);
        Flash(_ab.Next(t) switch
        {
            ABStep.SetA => $"A set at {Fmt(t)}: now mark B",
            ABStep.SetB => $"Repeating {Fmt(_ab.A ?? 0)} – {Fmt(_ab.B ?? 0)}",
            ABStep.TooShort => "B must be a little after A",
            _ => "A-B repeat off",
        });
        UpdateAB();
    }

    void UpdateAB()
    {
        long len = _mp?.Length ?? 0;
        if (_ab.A is { } a && len > 0) _seek.SetRange(a / (double)len, _ab.B is { } b ? b / (double)len : null);
        else _seek.SetRange(null, null);
        if (_ab.A is { } aa)
        {
            _abPill.Text = _ab.B is { } bb ? $"A-B {Fmt(aa)} – {Fmt(bb)}  ✕" : $"A {Fmt(aa)} · mark B";
            AutomationProperties.SetName(_abPill, _ab.B is null ? "A-B repeat: A is set; tap to cancel" : "A-B repeat on; tap to turn off");
            _abPill.Visibility = Visibility.Visible;
        }
        else _abPill.Visibility = Visibility.Collapsed;
        if (_ab.IsActive) _abTimer.Start(); else _abTimer.Stop();
    }

    void CheckABLoop()
    {
        if (_mp is null || !_ab.IsActive) { _abTimer.Stop(); return; }
        if (!_mp.IsPlaying) return;
        if (_ab.JumpFor(_mp.Time) is { } to) { var mp = _mp; Vlc(() => mp.Time = to); }
    }

    // ───────── frame by frame ─────────

    double CurrentFps(double unknown = 25)
    {
        try
        {
            var v = _media?.Tracks.FirstOrDefault(tr => tr.TrackType == TrackType.Video);
            if (v is { } tr && tr.Data.Video.FrameRateNum > 0 && tr.Data.Video.FrameRateDen > 0) return tr.Data.Video.FrameRateNum / (double)tr.Data.Video.FrameRateDen;
        }
        catch { }
        return unknown;
    }

    // ───────── screenshots ─────────

    static string ScreenshotFolder => MacApp.Headless ? Path.Combine(Storage.AppsRoot, "Screenshots") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Arctolite");

    /// <summary>
    /// Saves the frame as it is (whole, with subtitles) as a PNG in Pictures › Arctolite, in the background; then a
    /// message offers to show it.
    /// </summary>
    async void TakeScreenshot()
    {
        if (_screen is not { } screen || _isAudio || _list.Count == 0 || screen.Facts.Frames == 0) { Flash("No picture to save"); return; }
        string video = _list[_index];
        long t = Math.Max(0, _mp?.Time ?? 0);
        Flash("Screenshot");
        var folder = ScreenshotFolder;
        var path = await Task.Run(() =>
        {
            try { Directory.CreateDirectory(folder); var p = ScreenshotNames.For(video, t, folder); return screen.Save(p) ? p : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Screenshot: " + e.Message); return null; }
        });
        LastScreenshot = path;
        if (path is null) Toast("Couldn't save the screenshot"); else Toast("Screenshot saved to Pictures › Arctolite", "Show", () => Mac.Reveal(path));
    }
    internal string? LastScreenshot { get; private set; }

    void OpenScreenshotFolder()
    {
        try { Directory.CreateDirectory(ScreenshotFolder); Mac.OpenFile(ScreenshotFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Screenshots folder: " + e.Message); }
    }

    // ───────── picture in picture size ─────────

    /// <summary>The picture-in-picture window's last place and size (kept on the same screen's work area).</summary>
    Rect? SavedPipBounds(Rect workArea)
    {
        var parts = (_s.PipBounds ?? "").Split(',');
        if (parts.Length != 4) return null;
        var v = new double[4];
        for (int i = 0; i < 4; i++) if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return null;
        double w = Math.Clamp(v[2], 260, workArea.Width * 0.9), h = Math.Clamp(v[3], 140, workArea.Height * 0.9);
        double x = Math.Clamp(v[0], workArea.X, workArea.Right - w), y = Math.Clamp(v[1], workArea.Y, workArea.Bottom - h);
        return new Rect(x, y, w, h);
    }

    bool _pipAudio; // (the small music window has its own size)
    void RememberPipBounds()
    {
        if (_mode != "pip" || Width < 100 || _pipAudio) return;
        double k = Math.Max(1, (Screens.ScreenFromWindow(this) ?? Screens.Primary)?.Scaling ?? 1);
        _s.PipBounds = string.Join(",", new[] { Position.X / k, Position.Y / k, Width, Height }.Select(d => Math.Round(d).ToString(CultureInfo.InvariantCulture)));
        _saveQuietly();
    }
}
