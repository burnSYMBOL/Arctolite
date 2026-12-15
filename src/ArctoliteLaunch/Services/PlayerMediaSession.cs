using Windows.Media;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Arctolite.Services;

/// <summary>
/// Tells Windows what Arctolite Player is playing (the system media controls), so it shows in Arctolite Launch's Now Playing
/// widget, Arctolite Center, the Windows volume flyout and the lock screen, and the keyboard's media keys work.
/// </summary>
public sealed class PlayerMediaSession : IDisposable
{
    readonly SystemMediaTransportControls? _smtc;
    readonly System.Windows.Threading.Dispatcher _ui;
    int _version;

    public event Action? PlayPressed, PausePressed, NextPressed, PreviousPressed, StopPressed;

    /// <summary>The app whose "now playing" Live Activity this is ("player", "music", "podcasts").</summary>
    public string LiveApp { get; set; } = "player";
    string _liveTitle = "", _liveSub = "";
    bool? _playing;

    public PlayerMediaSession(IntPtr hwnd)
    {
        _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        try
        {
            var smtc = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsStopEnabled = true;
            smtc.IsNextEnabled = smtc.IsPreviousEnabled = true;
            smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            smtc.ButtonPressed += (_, e) => _ui.BeginInvoke(() =>
            {
                switch (e.Button)
                {
                    case SystemMediaTransportControlsButton.Play: PlayPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Pause: PausePressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Next: NextPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Previous: PreviousPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Stop: StopPressed?.Invoke(); break;
                }
            });
            _smtc = smtc;
        }
        catch (Exception ex) { Log.Info("Media controls for Arctolite Player: " + ex.Message); }
    }

    /// <summary>A new file: its title and artist (music tags and album art are read from the file when it has them).</summary>
    public async void SetTrack(string path, bool isAudio, bool hasMore)
    {
        if (_smtc is null) return;
        int version = ++_version;
        try
        {
            _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = true; // "previous" restarts a single file
            var u = _smtc.DisplayUpdater;
            u.ClearAll();
            var type = isAudio ? MediaPlaybackType.Music : MediaPlaybackType.Video;
            bool copied = false;
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                if (version != _version) return;
                copied = await u.CopyFromFileAsync(type, file);
                if (version != _version) return;
                if (u.Thumbnail is null)
                {
                    // A small picture made by Windows (never the media file itself).
                    var thumb = await file.GetThumbnailAsync(isAudio ? Windows.Storage.FileProperties.ThumbnailMode.MusicView : Windows.Storage.FileProperties.ThumbnailMode.VideosView, 300);
                    if (version != _version) return;
                    if (thumb is not null && thumb.Size > 0) u.Thumbnail = RandomAccessStreamReference.CreateFromStream(thumb);
                }
            }
            catch (Exception ex) { Log.Info("Media tags: " + ex.Message); }
            if (version != _version) return;
            u.Type = type;
            var name = Path.GetFileNameWithoutExtension(path);
            if (type == MediaPlaybackType.Music)
            {
                if (!copied || string.IsNullOrWhiteSpace(u.MusicProperties.Title)) u.MusicProperties.Title = name;
            }
            else
            {
                if (!copied || string.IsNullOrWhiteSpace(u.VideoProperties.Title)) u.VideoProperties.Title = name;
                if (string.IsNullOrWhiteSpace(u.VideoProperties.Subtitle)) u.VideoProperties.Subtitle = "Arctolite Player";
            }
            u.Update();
            _liveTitle = type == MediaPlaybackType.Music ? u.MusicProperties.Title : u.VideoProperties.Title;
            _liveSub = type == MediaPlaybackType.Music ? u.MusicProperties.Artist ?? "" : "";
            UpdateLive();
        }
        catch (Exception ex) { Log.Info("Media display: " + ex.Message); }
    }

    public void SetPlaying(bool? playing)
    {
        if (_smtc is null) return;
        try { _smtc.PlaybackStatus = playing switch { true => MediaPlaybackStatus.Playing, false => MediaPlaybackStatus.Paused, null => MediaPlaybackStatus.Stopped }; }
        catch (Exception ex) { Log.Info("Media status: " + ex.Message); }
        _playing = playing;
        UpdateLive();
    }

    Arctolite.UI.Notifications.NowPlayingLive? _nowPlaying;

    /// <summary>"Now playing" as a Live Activity (the pill, Notification Center, Home): play/pause and next from there.</summary>
    void UpdateLive()
    {
        _nowPlaying ??= new(LiveApp, () => PlayPressed?.Invoke(), () => PausePressed?.Invoke(), () => NextPressed?.Invoke());
        _nowPlaying.SetTrack(_liveTitle, _liveSub);
        _nowPlaying.SetPlaying(_playing);
    }

    public void Dispose()
    {
        _playing = null;
        _nowPlaying?.End();
        if (_smtc is null) return;
        _version++;
        try { _smtc.PlaybackStatus = MediaPlaybackStatus.Closed; _smtc.DisplayUpdater.ClearAll(); _smtc.DisplayUpdater.Update(); _smtc.IsEnabled = false; }
        catch { }
    }
}
