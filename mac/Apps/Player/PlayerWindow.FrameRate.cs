using LibVLCSharp.Shared;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace Arctolite.UI.Player;

/// <summary>
/// A frame rate counter over the video (settings › Frame rate counter, or ⇧⌘F), updated once a second:
/// <list type="bullet">
/// <item><b>Video</b>: the file's own frame rate (what steady playback should show);</item>
/// <item><b>Shown</b>: frames handed to the screen in the last second;</item>
/// <item><b>Screen</b>: how often this display can change its picture;</item>
/// <item><b>Dropped</b>: frames lost in the last second: the ones VLC gave up on (decoded too late) and the ones
/// macOS couldn't show, and the total since the video started;</item>
/// <item><b>Late</b>: the slowest frame of that second, in ms after its time. Up to 34 ms doesn't show: every
/// frame is handed over that much ahead (PlayerEngine.Ahead).</item>
/// </list>
/// Green when Shown keeps up with Video and nothing was dropped, amber otherwise.
/// </summary>
public sealed partial class PlayerWindow
{
    Border? _fpsCard;
    TextBlock? _fpsText;
    DispatcherTimer? _fpsTimer;
    long _fpsAt, _fpsFrames, _fpsLost, _fpsDropped, _fpsStartLost, _fpsStartDropped;
    VlcMedia? _fpsFor;
    /// <summary>The last second, for the checks.</summary>
    internal (double Shown, long Dropped, string Text) FrameRateNow { get; private set; }

    void ToggleFrameRate()
    {
        _s.ShowFrameRate = !_s.ShowFrameRate;
        _save();
        ApplyFrameRate();
        Flash(_s.ShowFrameRate ? "Frame rate counter on" : "Frame rate counter off");
    }

    /// <summary>Shows or hides the counter to match the setting. Its timer only runs while it shows.</summary>
    void ApplyFrameRate()
    {
        bool on = _s.ShowFrameRate && !_closed;
        if (on && _fpsCard is null)
        {
            _fpsText = Ui.Text("Frame rate…", 12, Brushes.White, FontWeights.SemiBold);
            _fpsText.FontFamily = Skin.MonoFont;
            _fpsCard = new Border
            {
                Child = _fpsText, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 6, 10, 7), Margin = new Thickness(16, 60, 16, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            };
            _root.Children.Insert(_root.Children.IndexOf(_home), _fpsCard);
            _fpsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _fpsTimer.Tick += (_, _) => UpdateFrameRate();
            Closed += (_, _) => _fpsTimer?.Stop();
        }
        if (_fpsCard is null) return;
        _fpsCard.IsVisible = on;
        if (on) { _fpsFor = null; _fpsTimer!.Start(); } else _fpsTimer?.Stop();
    }

    void UpdateFrameRate()
    {
        if (_fpsText is null || _screen is null) return;
        var f = _screen.Facts;
        long now = Environment.TickCount64, lost = 0;
        float source = 0;
        try { source = _mp?.Fps ?? 0; if (_media is { } m) lost = m.Statistics.LostPictures; } catch (VLCException) { }
        if (source < 1) source = (float)CurrentFps(0);
        if (!ReferenceEquals(_fpsFor, _media)) { _fpsFor = _media; _fpsAt = now; _fpsFrames = f.Frames; _fpsLost = _fpsStartLost = lost; _fpsDropped = _fpsStartDropped = f.Dropped; return; } // another video: count afresh
        double shown = (f.Frames - _fpsFrames) / Math.Max(0.25, (now - _fpsAt) / 1000.0);
        long dropped = Math.Max(0, lost - _fpsLost) + Math.Max(0, f.Dropped - _fpsDropped), total = Math.Max(0, lost - _fpsStartLost) + Math.Max(0, f.Dropped - _fpsStartDropped);
        _fpsAt = now; _fpsFrames = f.Frames; _fpsLost = lost; _fpsDropped = f.Dropped;
        int screen = MacApp.Headless ? 60 : Native.arc_screen_rate((TryGetPlatformHandle() as Avalonia.Platform.IMacOSTopLevelPlatformHandle)?.NSWindow ?? 0);
        string size = f.Width > 0 && !_isAudio ? $"  ·  {f.Width}×{f.Height}{(f.Hdr != 0 ? " HDR" : "")}{(f.Hardware != 0 ? "" : " software")}" : "";
        if (_mp?.IsPlaying != true || _isAudio) { _fpsText.Text = (_isAudio ? "Music" : "Paused") + $"  ·  Screen {screen}" + size; _fpsText.Foreground = Brushes.White; return; }
        double want = source * (_mp?.Rate ?? 1);
        _fpsText.Text = $"Video {(source > 1 ? $"{source:0.##}" : "?")}  ·  Shown {shown:0.0}  ·  Screen {screen}  ·  Dropped {dropped} (total {total})  ·  Late {Math.Max(0, f.Worst):0} ms{size}";
        bool steady = want <= 1 || shown >= want * 0.96 || want > screen && shown >= screen * 0.96;
        _fpsText.Foreground = steady && dropped == 0 ? Good : Poor;
        FrameRateNow = (shown, dropped, _fpsText.Text);
    }
    static readonly SolidColorBrush Good = new(Color.FromRgb(0x7C, 0xF0, 0x9A)), Poor = new(Color.FromRgb(0xFF, 0xC8, 0x57));
}
