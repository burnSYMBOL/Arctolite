using System.Windows.Threading;
using Arctolite.Services;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Plays one recording with Windows' media engine (the same one Arctolite Music uses): speed, seeking, and a fast
/// position tick so the playhead moves smoothly. Engine events are passed to the UI thread.
/// </summary>
public sealed class MemoPlayer : IDisposable
{
    readonly MediaPlayer _mp;
    readonly Dispatcher _ui;
    readonly DispatcherTimer _tick;
    int _version;
    double _speed = 1;
    double? _pendingSeek;
    bool _wantPlay;
    // 3.19: paused for 5 s → the engine lets go of the audio output (AudioIdle); the spot and length to reopen at.
    readonly Platform.AudioIdle _idle;
    double? _releasedAt;
    double _releasedLength;

    public event Action? StateChanged;
    /// <summary>About 30 times a second while playing.</summary>
    public event Action? PositionChanged;
    public event Action? Ended;
    public event Action<string>? Error;

    public string? Path { get; private set; }

    public MemoPlayer()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _mp = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech, AutoPlay = false };
        try { _mp.CommandManager.IsEnabled = false; } catch { }
        _mp.PlaybackSession.PlaybackStateChanged += (_, _) => _ui.BeginInvoke(() => StateChanged?.Invoke());
        _mp.MediaEnded += (_, _) => _ui.BeginInvoke(() => { _wantPlay = false; StateChanged?.Invoke(); Ended?.Invoke(); });
        _mp.MediaFailed += (_, e) => _ui.BeginInvoke(() => Error?.Invoke("Couldn't play this recording: " + e.ErrorMessage));
        _mp.MediaOpened += (_, _) => _ui.BeginInvoke(() =>
        {
            try
            {
                _mp.PlaybackSession.PlaybackRate = _speed;
                if (_pendingSeek is { } s) { _mp.PlaybackSession.Position = TimeSpan.FromSeconds(s); _pendingSeek = null; }
                if (_wantPlay) _mp.Play();
            }
            catch { }
            StateChanged?.Invoke();
        });
        // 3.19: the 30 Hz playhead tick only runs while playing (it used to wake the UI thread 30 times a second for as
        // long as Voice Memos was open).
        _tick = new DispatcherTimer(DispatcherPriority.Render, _ui) { Interval = TimeSpan.FromMilliseconds(33) };
        _tick.Tick += (_, _) => { if (IsPlaying) PositionChanged?.Invoke(); };
        _idle = new Platform.AudioIdle("Voice Memos", _ui, () => IsPlaying, () => Path is not null && _releasedAt is null, () => Core.Power.AudioSourceKind.Local, Release);
        StateChanged += OnStateChanged;
    }

    void OnStateChanged()
    {
        bool run = IsPlaying;
        if (run && !_tick.IsEnabled) _tick.Start();
        else if (!run && _tick.IsEnabled) { _tick.Stop(); PositionChanged?.Invoke(); }
        _idle.Update();
    }

    /// <summary>Paused long enough: let go of the engine's stream, keeping the file and the spot.</summary>
    void Release()
    {
        if (Path is null || IsPlaying || _releasedAt is not null) return;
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

    public double Position
    {
        get { try { return _releasedAt ?? _pendingSeek ?? _mp.PlaybackSession.Position.TotalSeconds; } catch { return 0; } }
    }

    public double Duration
    {
        get
        {
            if (_releasedAt is not null) return _releasedLength;
            try { return _mp.PlaybackSession.NaturalDuration.TotalSeconds; } catch { return 0; }
        }
    }

    public double Speed
    {
        get => _speed;
        set { _speed = Math.Clamp(value, 0.5, 2); try { _mp.PlaybackSession.PlaybackRate = _speed; } catch { } }
    }

    /// <summary>Opens a file (paused unless <paramref name="play"/>), at <paramref name="at"/> seconds.</summary>
    public async Task OpenAsync(string path, bool play, double at = 0)
    {
        int v = ++_version;
        _wantPlay = play;
        _pendingSeek = at > 0 ? at : null;
        _releasedAt = null;
        Path = path;
        _idle.Reset();
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (v != _version) return;
            _mp.Source = MediaSource.CreateFromStorageFile(file);
        }
        catch (Exception ex)
        {
            if (v != _version) return;
            Path = null;
            Error?.Invoke("Couldn't open the recording: " + ex.Message);
        }
        StateChanged?.Invoke();
    }

    public void Play()
    {
        if (Path is null) return;
        if (_releasedAt is { } back)
        {
            // Let go while paused: reopen at the spot (MediaOpened seeks, then plays). At the end: from the start.
            _ = OpenAsync(Path, play: true, at: _releasedLength > 0 && back >= _releasedLength - 0.05 ? 0 : Math.Max(back, 0.001));
            return;
        }
        _wantPlay = true;
        // At the end: start again.
        if (Duration > 0 && Position >= Duration - 0.05) Seek(0);
        _mp.Play();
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
            var d = Duration;
            if (d > 0) { _mp.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Min(seconds, d)); _pendingSeek = null; }
            else _pendingSeek = seconds;
        }
        catch { _pendingSeek = seconds; }
        PositionChanged?.Invoke();
    }

    /// <summary>Lets go of the file (before it's renamed, trimmed or deleted).</summary>
    public void Close()
    {
        _version++;
        _wantPlay = false;
        _releasedAt = null;
        Path = null;
        try { _mp.Pause(); _mp.Source = null; } catch (Exception ex) { Log.Info("Memo player close: " + ex.Message); }
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _tick.Stop();
        Close();
        _idle.Dispose();
        try { _mp.Dispose(); } catch { }
    }
}
