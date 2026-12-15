using System.Windows.Threading;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Plays one episode at a time with Windows' media engine (like Arctolite Music): the downloaded file when there is
/// one, else the stream. Speed 0.5–3×, skip back 15 / forward 30, and the place is reported so the window saves it.
/// Engine events are passed to the UI thread.
/// </summary>
public sealed class PodcastPlayer : IDisposable
{
    readonly MediaPlayer _mp;
    readonly Dispatcher _ui;
    readonly DispatcherTimer _tick;
    int _version;
    double _speed = 1;
    double? _pendingSeek;
    bool _wantPlay;
    // 3.19: paused long enough (5 s for a downloaded file, 2 min for a stream) → the engine lets go of the audio output.
    readonly Platform.AudioIdle _idle;
    double? _releasedAt;
    double _releasedLength;

    public event Action? StateChanged;
    /// <summary>About four times a second while playing.</summary>
    public event Action? PositionChanged;
    /// <summary>The episode played to its end.</summary>
    public event Action? Ended;
    public event Action<string>? Error;

    public Episode? Episode { get; private set; }

    public PodcastPlayer()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _mp = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media, AutoPlay = false };
        // The window publishes to Windows' media controls itself (PodcastMediaSession).
        try { _mp.CommandManager.IsEnabled = false; } catch { }
        _mp.PlaybackSession.PlaybackStateChanged += (_, _) => _ui.BeginInvoke(() => StateChanged?.Invoke());
        _mp.MediaEnded += (_, _) => _ui.BeginInvoke(() => { _wantPlay = false; StateChanged?.Invoke(); Ended?.Invoke(); });
        _mp.MediaFailed += (_, e) => _ui.BeginInvoke(() => { _wantPlay = false; Error?.Invoke("Couldn't play this episode: " + e.ErrorMessage); StateChanged?.Invoke(); });
        _mp.MediaOpened += (_, _) => _ui.BeginInvoke(() =>
        {
            try
            {
                _mp.PlaybackSession.PlaybackRate = _speed;
                if (_pendingSeek is { } s && s > 0) { _mp.PlaybackSession.Position = TimeSpan.FromSeconds(s); _pendingSeek = null; }
                if (_wantPlay) _mp.Play();
            }
            catch { }
            StateChanged?.Invoke();
        });
        // 3.19: the position tick only runs while playing (it ran all the time an episode was loaded).
        _tick = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => { if (Episode is not null) PositionChanged?.Invoke(); };
        _idle = new Platform.AudioIdle("Podcasts", _ui, () => IsPlaying, () => Episode is not null && _releasedAt is null,
            () => Episode is { } e && e.File is { } f && File.Exists(f) ? Core.Power.AudioSourceKind.Local : Core.Power.AudioSourceKind.Stream, Release);
        StateChanged += OnStateChanged;
    }

    void OnStateChanged()
    {
        bool run = IsPlaying;
        if (run && !_tick.IsEnabled) _tick.Start();
        else if (!run && _tick.IsEnabled) { _tick.Stop(); if (Episode is not null) PositionChanged?.Invoke(); }
        _idle.Update();
    }

    /// <summary>Paused long enough: let go of the engine's stream, keeping the episode and the spot.</summary>
    void Release()
    {
        if (Episode is null || IsPlaying || _releasedAt is not null) return;
        _releasedAt = Position;
        _releasedLength = Duration;
        _version++;
        try { _mp.Source = null; } catch { }
    }

    public bool IsPlaying
    {
        get
        {
            try
            {
                var st = _mp.PlaybackSession.PlaybackState;
                return st == MediaPlaybackState.Playing || (_wantPlay && st is MediaPlaybackState.Opening or MediaPlaybackState.Buffering);
            }
            catch { return false; }
        }
    }

    public bool IsBuffering
    {
        get { try { return _mp.PlaybackSession.PlaybackState is MediaPlaybackState.Opening or MediaPlaybackState.Buffering; } catch { return false; } }
    }

    public double Position
    {
        get { try { return _releasedAt ?? _pendingSeek ?? _mp.PlaybackSession.Position.TotalSeconds; } catch { return 0; } }
    }

    /// <summary>The engine's length once it knows it, else the feed's.</summary>
    public double Duration
    {
        get
        {
            if (_releasedAt is not null && _releasedLength > 0) return _releasedLength;
            try { var d = _mp.PlaybackSession.NaturalDuration.TotalSeconds; if (d > 0) return d; } catch { }
            return Episode?.Duration ?? 0;
        }
    }

    public double Speed
    {
        get => _speed;
        set { _speed = Playback.ClampSpeed(value); try { _mp.PlaybackSession.PlaybackRate = _speed; } catch { } }
    }

    public double Volume
    {
        get => _mp.Volume;
        set => _mp.Volume = Math.Clamp(value, 0, 1);
    }

    /// <summary>Loads an episode (the file if downloaded, else the stream) at <paramref name="at"/> seconds.</summary>
    public void Load(Episode e, bool play, double at) => Open(e, play, at, resume: false);

    async void Open(Episode e, bool play, double at, bool resume)
    {
        int v = ++_version;
        Episode = e;
        _wantPlay = play;
        _releasedAt = null;
        _pendingSeek = at > 0 ? at : null;
        _idle.Reset();
        StateChanged?.Invoke();
        try
        {
            MediaSource source;
            if (e.File is { } f && File.Exists(f)) source = MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(f));
            else source = MediaSource.CreateFromUri(new Uri(e.AudioUrl));
            if (v != _version) return;
            _mp.Source = source;
            // Back from an idle release: MediaOpened seeks first and then plays (exact, nothing heard from elsewhere).
            if (play && !resume) _mp.Play();
        }
        catch (Exception ex)
        {
            if (v != _version) return;
            _wantPlay = false;
            Error?.Invoke("Couldn't open “" + e.Title + "”: " + ex.Message);
            StateChanged?.Invoke();
        }
    }

    public void Play()
    {
        if (Episode is null) return;
        if (_releasedAt is { } back) { Open(Episode, true, Math.Max(back, 0.001), resume: true); return; }
        _wantPlay = true;
        try { _mp.Play(); } catch { }
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        _wantPlay = false;
        try { _mp.Pause(); } catch { }
        StateChanged?.Invoke();
    }

    public void Toggle() { if (IsPlaying) Pause(); else Play(); }

    public void Seek(double seconds)
    {
        seconds = Math.Max(0, seconds);
        if (_releasedAt is not null) { _releasedAt = _releasedLength > 0 ? Math.Min(seconds, _releasedLength) : seconds; PositionChanged?.Invoke(); return; }
        try
        {
            var d = _mp.PlaybackSession.NaturalDuration.TotalSeconds;
            if (d > 0) { _mp.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Min(seconds, d)); _pendingSeek = null; }
            else _pendingSeek = seconds;
        }
        catch { _pendingSeek = seconds; }
        PositionChanged?.Invoke();
    }

    public void SkipBy(double by) => Seek(Playback.Skip(Position, by, Duration));

    /// <summary>Stops and lets go of the episode.</summary>
    public void Stop()
    {
        _version++;
        _wantPlay = false;
        Episode = null;
        _releasedAt = null;
        try { _mp.Pause(); _mp.Source = null; } catch { }
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _tick.Stop();
        Stop();
        _idle.Dispose();
        try { _mp.Dispose(); } catch { }
    }
}

/// <summary>
/// Windows' media controls for Arctolite Podcasts: the episode, show and artwork in the volume flyout, lock screen
/// and Arctolite Launch's Now Playing; media keys play/pause, and Next / Previous skip forward 30 / back 15 seconds.
/// </summary>
public sealed class PodcastMediaSession : IDisposable
{
    readonly SystemMediaTransportControls? _smtc;
    readonly Dispatcher _ui;

    public event Action? PlayPressed, PausePressed, NextPressed, PreviousPressed, StopPressed;
    public event Action<double>? SeekRequested;

    /// <summary>"Now playing" as a Live Activity (Play/Pause; Next skips forward like the media key).</summary>
    readonly Arctolite.UI.Notifications.NowPlayingLive _live;

    public PodcastMediaSession(IntPtr hwnd)
    {
        _ui = Dispatcher.CurrentDispatcher;
        _live = new("podcasts", () => PlayPressed?.Invoke(), () => PausePressed?.Invoke(), () => NextPressed?.Invoke());
        try
        {
            var smtc = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsStopEnabled = true;
            smtc.IsNextEnabled = smtc.IsPreviousEnabled = true;
            smtc.IsFastForwardEnabled = smtc.IsRewindEnabled = true;
            smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            smtc.ButtonPressed += (_, e) => _ui.BeginInvoke(() =>
            {
                switch (e.Button)
                {
                    case SystemMediaTransportControlsButton.Play: PlayPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Pause: PausePressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Next or SystemMediaTransportControlsButton.FastForward: NextPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Previous or SystemMediaTransportControlsButton.Rewind: PreviousPressed?.Invoke(); break;
                    case SystemMediaTransportControlsButton.Stop: StopPressed?.Invoke(); break;
                }
            });
            smtc.PlaybackPositionChangeRequested += (_, e) => _ui.BeginInvoke(() => SeekRequested?.Invoke(e.RequestedPlaybackPosition.TotalSeconds));
            _smtc = smtc;
        }
        catch (Exception ex) { Log.Info("Media controls for Arctolite Podcasts: " + ex.Message); }
    }

    int _version;

    public async void SetEpisode(Episode e, Podcast? show, string? artFile)
    {
        if (_smtc is null) return;
        int v = ++_version;
        try
        {
            RandomAccessStreamReference? thumb = null;
            if (artFile is not null && File.Exists(artFile)) thumb = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(artFile));
            else if (Uri.TryCreate(e.Image ?? show?.ArtworkUrl, UriKind.Absolute, out var art) && art.Scheme == "https") thumb = RandomAccessStreamReference.CreateFromUri(art);
            if (v != _version) return;
            var u = _smtc.DisplayUpdater;
            u.ClearAll();
            u.Type = MediaPlaybackType.Music;
            u.MusicProperties.Title = e.Title;
            u.MusicProperties.Artist = show?.Title ?? "";
            u.MusicProperties.AlbumTitle = show?.Author ?? "";
            _live.SetTrack(e.Title, show?.Title ?? "");
            if (thumb is not null) u.Thumbnail = thumb;
            u.Update();
        }
        catch (Exception ex) { Log.Info("Podcast media display: " + ex.Message); }
    }

    public void SetPlaying(bool? playing)
    {
        _live.SetPlaying(playing);
        if (_smtc is null) return;
        try { _smtc.PlaybackStatus = playing switch { true => MediaPlaybackStatus.Playing, false => MediaPlaybackStatus.Paused, null => MediaPlaybackStatus.Stopped }; }
        catch { }
    }

    public void SetTimeline(double position, double duration)
    {
        if (_smtc is null || duration <= 0) return;
        try
        {
            _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero, EndTime = TimeSpan.FromSeconds(duration),
                MaxSeekTime = TimeSpan.FromSeconds(duration), Position = TimeSpan.FromSeconds(Math.Clamp(position, 0, duration)),
            });
        }
        catch { }
    }

    public void Dispose()
    {
        _live.End();
        if (_smtc is null) return;
        try { _smtc.PlaybackStatus = MediaPlaybackStatus.Closed; _smtc.DisplayUpdater.ClearAll(); _smtc.DisplayUpdater.Update(); _smtc.IsEnabled = false; }
        catch { }
    }
}
