using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Player;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's video tools: A-B repeat, frame-by-frame stepping, screenshots (Pictures\Arctolite) and the
/// Tools menu that gathers them with picture in picture. Speed (0.25× to 4×, pitch kept natural by VLC's
/// time-stretching) is in the main part.
/// </summary>
public sealed partial class PlayerWindow
{
    readonly ABLoop _ab = new();
    readonly DispatcherTimer _abTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    GlassButton _abPill = null!;
    GlassButton _toolsBtn = null!;
    readonly ToastHost _toast = new() { Margin = new Thickness(0, 0, 0, 150) };

    /// <summary>Called once from the constructor: the Tools button, the A-B pill and the toast.</summary>
    void BuildTools()
    {
        _toolsBtn = Btn("", "Video tools: screenshot, frame by frame, A-B repeat", ShowToolsMenu);
        _abPill = new GlassButton("", "A-B") { MinHeight = 48, Padding = new Thickness(16, 0, 18, 0), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        _abPill.SetRest(new SolidColorBrush(Color.FromArgb(0xD8, 0x16, 0x18, 0x1E)));
        _abPill.Click += () => { _ab.Clear(); UpdateAB(); Flash("A-B repeat off"); };
        _rightCards.Children.Insert(0, _abPill);
        _abTimer.Tick += (_, _) => CheckABLoop();
        _toast.Surface = new SolidColorBrush(Color.FromArgb(0xF0, 0x1A, 0x1C, 0x22));
    }

    void ShowToolsMenu()
    {
        var items = new List<(string, string, Action)>
        {
            ("", "Screenshot (S)", TakeScreenshot),
            ("", "Next frame (.)", () => FrameStepBy(1)),
            ("", "Previous frame (,)", () => FrameStepBy(-1)),
        };
        long t = Math.Max(0, _mp?.Time ?? 0);
        if (_ab.A is null) items.Add(("", $"A-B repeat: start here ({Fmt(t)})", () => ABButton()));
        else if (_ab.B is null) items.Add(("", $"A-B repeat: end here ({Fmt(t)})", () => ABButton()));
        if (_ab.A is not null) items.Add((Glyph.Close, "Turn off A-B repeat", () => { _ab.Clear(); UpdateAB(); Flash("A-B repeat off"); }));
        items.Add(("", _mode == "pip" ? "Back to full size (I)" : "Picture in picture (I)", TogglePip));
        items.Add(("", "Open the screenshots folder", OpenScreenshotFolder));
        ShowMenu(_toolsBtn, "Video tools", items);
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

    double CurrentFps()
    {
        try
        {
            var v = _media?.Tracks.FirstOrDefault(tr => tr.TrackType == TrackType.Video);
            if (v is { } tr && tr.Data.Video.FrameRateNum > 0 && tr.Data.Video.FrameRateDen > 0) return tr.Data.Video.FrameRateNum / (double)tr.Data.Video.FrameRateDen;
        }
        catch { }
        return 25;
    }

    /// <summary>
    /// Forward: VLC's next frame (it pauses first). Back: libVLC 3 can't step backwards, so it pauses and seeks one
    /// frame earlier (then asks VLC to draw that spot by stepping one frame from two frames back).
    /// </summary>
    void FrameStepBy(int dir)
    {
        if (_mp is null || _isAudio || _mp.Length <= 0) return;
        var mp = _mp;
        if (dir > 0) { Vlc(() => mp.NextFrame()); Flash("Next frame ›"); }
        else
        {
            long frame = FrameStep.FrameMs(CurrentFps());
            long target = Math.Max(0, mp.Time - 2 * frame);
            Vlc(() => { mp.SetPause(true); mp.Time = target; Thread.Sleep(60); mp.NextFrame(); });
            Flash("‹ Previous frame");
        }
        ShowControls();
    }

    // ───────── screenshots ─────────

    static string ScreenshotFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Arctolite");

    /// <summary>
    /// Saves the picture as it is on screen (with subtitles) as a PNG in Pictures\Arctolite: the pixels are copied on
    /// the UI thread (one memcpy), encoded and written in the background, then a toast offers to show it.
    /// </summary>
    void TakeScreenshot()
    {
        if (_frames?.Bitmap is not { } bmp || _isAudio || _list.Count == 0) { Flash("No picture to save"); return; }
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        try { bmp.CopyPixels(pixels, stride, 0); } catch (Exception ex) { Log.Warn("Screenshot: " + ex.Message); Flash("Couldn't take a screenshot"); return; }
        string video = _list[_index];
        long t = Math.Max(0, _mp?.Time ?? 0);
        Flash("Screenshot");
        _ = Task.Run(() =>
        {
            var folder = ScreenshotFolder;
            Directory.CreateDirectory(folder);
            var path = ScreenshotNames.For(video, t, folder);
            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var fs = File.Create(path)) enc.Save(fs);
            return path;
        }).ContinueWith(task =>
        {
            if (task.IsFaulted) { Log.Warn("Screenshot: " + task.Exception?.GetBaseException().Message); _toast.Show("Couldn't save the screenshot"); return; }
            var path = task.Result;
            _toast.Show("Screenshot saved to Pictures\\Arctolite", "Show", () => ShowInExplorer(path));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static void ShowInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch (Exception ex) { Log.Warn("Show screenshot: " + ex.Message); }
    }

    void OpenScreenshotFolder()
    {
        var folder = ScreenshotFolder;
        _ = Task.Run(() =>
        {
            try { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("Screenshots folder: " + ex.Message); }
        });
    }

    // ───────── picture in picture size ─────────

    /// <summary>The picture-in-picture window's last place and size (kept on the same screen's work area).</summary>
    Rect? SavedPipBounds(Rect workArea)
    {
        var parts = (_s.PipBounds ?? "").Split(',');
        if (parts.Length != 4) return null;
        var v = new double[4];
        for (int i = 0; i < 4; i++) if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return null;
        double w = Math.Clamp(v[2], 320, workArea.Width * 0.9), h = Math.Clamp(v[3], 140, workArea.Height * 0.9);
        double x = Math.Clamp(v[0], workArea.Left, workArea.Right - w), y = Math.Clamp(v[1], workArea.Top, workArea.Bottom - h);
        return new Rect(x, y, w, h);
    }

    void RememberPipBounds()
    {
        if (_mode != "pip" || Width < 100) return;
        _s.PipBounds = string.Join(",", new[] { Left, Top, Width, Height }.Select(d => Math.Round(d).ToString(CultureInfo.InvariantCulture)));
        _saveQuietly();
    }
}
