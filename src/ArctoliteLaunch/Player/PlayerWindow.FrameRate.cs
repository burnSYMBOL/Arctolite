using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Arctolite.UI.Player;

/// <summary>
/// 3.22: a frame rate counter over the video (Player settings › Frame rate counter, or Ctrl+Shift+F), updated once a
/// second:
/// <list type="bullet">
/// <item><b>Video</b>: the file's own frame rate (what steady playback should show);</item>
/// <item><b>Shown</b>: pictures that actually reached the screen's bitmap in the last second;</item>
/// <item><b>Screen</b>: how often WPF drew the window (your display's refresh rate while video plays);</item>
/// <item><b>Dropped</b>: frames lost in the last second: the decoder's (VLC was late) plus the ones replaced by a
/// newer frame before the screen took them; and the total since the video started.</item>
/// </list>
/// Green when Shown keeps up with Video, amber when it falls more than 3 % behind.
/// </summary>
public sealed partial class PlayerWindow
{
    Border? _fpsCard;
    TextBlock? _fpsText;
    DispatcherTimer? _fpsTimer;
    long _fpsFrames, _fpsSkipped, _fpsRenders, _fpsLostAt = -1, _fpsLostStart = -1;
    long _fpsAt;
    VideoFrames? _fpsFor;
    bool _fpsHooked;

    void ToggleFrameRate()
    {
        _s.ShowFrameRate = !_s.ShowFrameRate;
        _save();
        ApplyFrameRate();
        Flash(_s.ShowFrameRate ? "Frame rate counter on" : "Frame rate counter off");
    }

    /// <summary>Shows or hides the counter to match the setting.</summary>
    void ApplyFrameRate()
    {
        bool on = _s.ShowFrameRate && !_closed;
        if (on && _fpsCard is null)
        {
            _fpsText = Ui.Text("Frame rate…", 13, Brushes.White, FontWeights.SemiBold);
            _fpsText.FontFamily = new FontFamily("Consolas, Cascadia Mono, Segoe UI");
            _fpsCard = new Border
            {
                Child = _fpsText, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 7), Margin = new Thickness(16, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            };
            _root.Children.Add(_fpsCard);
            _fpsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _fpsTimer.Tick += (_, _) => UpdateFrameRate();
            Closed += (_, _) => { _fpsTimer?.Stop(); HookRenders(false); };
        }
        if (_fpsCard is null) return;
        _fpsCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HookRenders(on);
        if (on) { ResetFrameRate(); _fpsTimer!.Start(); }
        else _fpsTimer?.Stop();
    }

    void HookRenders(bool on)
    {
        if (on == _fpsHooked) return;
        _fpsHooked = on;
        if (on) CompositionTarget.Rendering += CountRender;
        else CompositionTarget.Rendering -= CountRender;
    }

    void CountRender(object? sender, EventArgs e) => _fpsRenders++;

    void ResetFrameRate()
    {
        _fpsAt = Environment.TickCount64;
        _fpsFor = _frames;
        _fpsFrames = _frames?.FrameCount ?? 0;
        _fpsSkipped = _frames?.Skipped ?? 0;
        _fpsRenders = 0;
        _fpsLostAt = _fpsLostStart = -1;
    }

    void UpdateFrameRate()
    {
        if (_fpsText is null) return;
        try
        {
            if (!ReferenceEquals(_fpsFor, _frames)) ResetFrameRate(); // another video: count afresh
            long now = Environment.TickCount64;
            double secs = Math.Max(0.25, (now - _fpsAt) / 1000.0);
            var f = _frames;
            long frames = f?.FrameCount ?? 0, skipped = f?.Skipped ?? 0;
            double shown = (frames - _fpsFrames) / secs;
            double screen = _fpsRenders / secs;
            long ours = skipped - _fpsSkipped;
            float source = 0;
            long lost = -1;
            try { source = _mp?.Fps ?? 0; } catch { }
            try { if (_media is { } m) lost = m.Statistics.LostPictures; } catch { }
            long lostNow = 0;
            if (lost >= 0)
            {
                if (_fpsLostStart < 0) _fpsLostStart = lost;
                if (_fpsLostAt >= 0) lostNow = Math.Max(0, lost - _fpsLostAt);
                _fpsLostAt = lost;
            }
            long totalLost = (lost >= 0 && _fpsLostStart >= 0 ? lost - _fpsLostStart : 0) + skipped;
            _fpsAt = now; _fpsFrames = frames; _fpsSkipped = skipped; _fpsRenders = 0;

            bool playing = _mp?.IsPlaying == true && !_isAudio;
            if (!playing)
            {
                _fpsText.Text = $"Paused  ·  Screen {screen:0}";
                _fpsText.Foreground = Brushes.White;
                return;
            }
            long dropped = lostNow + ours;
            string src = source > 1 ? $"{source:0.##}" : "?";
            _fpsText.Text = $"Video {src} fps  ·  Shown {shown:0.0}  ·  Screen {screen:0}  ·  Dropped {dropped} (total {totalLost})";
            bool steady = source <= 1 || shown >= source * 0.97 || (source > screen && shown >= screen * 0.97);
            _fpsText.Foreground = steady && dropped == 0 ? new SolidColorBrush(Color.FromRgb(0x7C, 0xF0, 0x9A)) : new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));
        }
        catch (Exception ex) { _fpsText.Text = "Frame rate: " + ex.Message; }
    }
}
