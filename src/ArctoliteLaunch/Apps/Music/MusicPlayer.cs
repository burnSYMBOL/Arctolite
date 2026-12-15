using System.Windows.Threading;
using Arctolite.Services;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// Plays the queue with Windows' own media engine (Windows.Media.Playback.MediaPlayer).
/// <para>
/// Why this engine and not libVLC: it's built into Windows 10 and 11 (nothing to ship, Arctolite Home gets music too),
/// it plays MP3, AAC/M4A, ALAC, FLAC, WAV, WMA, Opus and Ogg Vorbis (the last two with the Web Media Extensions that
/// come with Windows), it uses little memory and battery, and its <see cref="MediaPlaybackList"/> plays one song
/// straight into the next with no gap. libVLC (about 50 MB) stays with Arctolite Player for video.
/// </para>
/// <para>
/// Gapless: the engine's list only ever holds what's playing plus the next song, and is topped up as each song
/// starts, so shuffle, repeat and queue edits always take effect for the next song while it's still preloaded early.
/// All engine events arrive on background threads and are passed to the UI thread here.
/// </para>
/// </summary>
public sealed class MusicPlayer : IDisposable
{
    /// <summary>One place in the queue (the same song can be queued twice; the id tells them apart).</summary>
    public sealed record Entry(string Path, long Id);

    readonly MediaPlayer _mp;
    readonly Dispatcher _ui;
    readonly DispatcherTimer _tick;
    List<Entry> _queue = new();
    List<Entry> _original = new();
    int _index = -1;
    long _nextId;
    int _version;
    MediaPlaybackList? _list;
    bool _wantPlay, _ended;
    TimeSpan? _pendingSeek;
    int _failures;
    RepeatMode _repeat;
    bool _shuffle;
    // 3.19: paused for 5 s → the engine's audio output is let go (AudioIdle); the spot to reopen at, and the length.
    readonly Platform.AudioIdle _idle;
    TimeSpan? _releasedAt, _resumeAt;
    TimeSpan _releasedLength;

    /// <summary>A different song is playing (or the queue was emptied).</summary>
    public event Action? TrackChanged;
    /// <summary>Playing / paused changed.</summary>
    public event Action? StateChanged;
    /// <summary>The queue's songs or order changed.</summary>
    public event Action? QueueChanged;
    /// <summary>About four times a second while there's a song.</summary>
    public event Action? PositionChanged;
    /// <summary>A song couldn't be played (the message says which).</summary>
    public event Action<string>? Error;

    public MusicPlayer()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _mp = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media, AutoPlay = false };
        // The window publishes to Windows' media controls itself (PlayerMediaSession), so the engine's own copy is off.
        try { _mp.CommandManager.IsEnabled = false; } catch { }
        _mp.PlaybackSession.PlaybackStateChanged += (_, _) => _ui.BeginInvoke(() => StateChanged?.Invoke());
        _mp.MediaEnded += (_, _) => _ui.BeginInvoke(OnEnded);
        _mp.MediaFailed += (_, e) => _ui.BeginInvoke(() => Error?.Invoke("Couldn't play this song: " + e.ErrorMessage));
        _mp.MediaOpened += (_, _) => _ui.BeginInvoke(OnOpened);
        // 3.19: the position tick only runs while playing (or a seek waits for the song to open), not all the time.
        _tick = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => Tick();
        _idle = new Platform.AudioIdle("Music", _ui, () => IsPlaying, () => _list is not null, () => Platform.AudioIdle.KindOf(Current), Release);
        StateChanged += OnStateChanged;
    }

    void OnStateChanged()
    {
        bool run = IsPlaying || _pendingSeek is not null || _resumeAt is not null;
        if (run && !_tick.IsEnabled) _tick.Start();
        else if (!run && _tick.IsEnabled) { _tick.Stop(); if (_index >= 0) PositionChanged?.Invoke(); }
        _idle.Update();
    }

    /// <summary>Paused long enough: let go of the engine (and its audio output), keeping the song and the spot.</summary>
    void Release()
    {
        if (_list is null || IsPlaying) return;
        _releasedAt = Position;
        _releasedLength = Duration;
        _version++; // a preload in flight is for the old list
        _list = null;
        try { _mp.Source = null; } catch { }
    }

    /// <summary>A reopened song is ready: go to the remembered spot first, then play (so not a sound from elsewhere).</summary>
    void OnOpened()
    {
        if (_resumeAt is not { } at) return;
        _resumeAt = null;
        try { _mp.PlaybackSession.Position = at; } catch { }
        if (_wantPlay) { try { _mp.Play(); } catch { } }
        StateChanged?.Invoke();
    }

    public IReadOnlyList<Entry> Queue => _queue;
    public int Index => _index;
    public string? Current => _index >= 0 && _index < _queue.Count ? _queue[_index].Path : null;
    public bool HasNext => _index + 1 < _queue.Count || _repeat != RepeatMode.Off;

    /// <summary>True while playing (or about to: opening or buffering after you pressed play).</summary>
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

    public TimeSpan Position
    {
        get { try { return _releasedAt ?? _resumeAt ?? _pendingSeek ?? _mp.PlaybackSession.Position; } catch { return TimeSpan.Zero; } }
    }

    public TimeSpan Duration
    {
        get
        {
            if (_releasedAt is not null) return _releasedLength;
            try { var d = _mp.PlaybackSession.NaturalDuration; return d > TimeSpan.Zero || _resumeAt is null ? d : _releasedLength; } catch { return TimeSpan.Zero; }
        }
    }

    public double Volume
    {
        get => _mp.Volume;
        set => _mp.Volume = Math.Clamp(value, 0, 1);
    }

    public bool IsMuted
    {
        get => _mp.IsMuted;
        set => _mp.IsMuted = value;
    }

    public RepeatMode Repeat
    {
        get => _repeat;
        set { _repeat = value; TopUp(); }
    }

    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value) return;
            _shuffle = value;
            var cur = _index >= 0 && _index < _queue.Count ? _queue[_index] : null;
            if (value)
            {
                var order = QueueMath.ShuffleOrder(_original.Count, cur is null ? -1 : _original.IndexOf(cur), Random.Shared);
                _queue = order.Select(i => _original[i]).ToList();
            }
            else _queue = _original.ToList();
            _index = cur is null ? -1 : _queue.IndexOf(cur);
            TopUp();
            QueueChanged?.Invoke();
        }
    }

    /// <summary>Restoring a saved queue that's already in shuffled order: shuffle shows as on without mixing it again.</summary>
    public void RestoreShuffle(bool on) { _shuffle = on; if (on) _original = _queue.ToList(); }

    Entry NewEntry(string path) => new(path, ++_nextId);

    /// <summary>Plays a list of songs from <paramref name="start"/> (with shuffle on, that song first and the rest mixed).</summary>
    public void PlayList(IReadOnlyList<string> paths, int start, bool autoplay = true, TimeSpan? at = null)
    {
        if (paths.Count == 0) return;
        start = Math.Clamp(start, 0, paths.Count - 1);
        _original = paths.Select(NewEntry).ToList();
        if (_shuffle)
        {
            var order = QueueMath.ShuffleOrder(_original.Count, start, Random.Shared);
            _queue = order.Select(i => _original[i]).ToList();
            start = 0;
        }
        else _queue = _original.ToList();
        QueueChanged?.Invoke();
        Load(start, autoplay, at);
    }

    /// <summary>Plays the queue's song at <paramref name="index"/>.</summary>
    public void PlayAt(int index)
    {
        if (index < 0 || index >= _queue.Count) return;
        Load(index, true, null);
    }

    public void TogglePlay()
    {
        if (_queue.Count == 0) return;
        if (IsPlaying) Pause(); else Play();
    }

    public void Play()
    {
        if (_queue.Count == 0) return;
        if (_ended || _list is null)
        {
            // 3.19: let go while paused: reopen the same song at the same spot.
            var back = _ended ? null : _releasedAt;
            _ended = false;
            Load(_index < 0 || _index >= _queue.Count ? 0 : _index, true, back, resume: back is not null);
            return;
        }
        _wantPlay = true;
        _mp.Play();
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        _wantPlay = false;
        _mp.Pause();
        StateChanged?.Invoke();
    }

    /// <summary>Next song (with "repeat one", Next still moves on).</summary>
    public void Next()
    {
        if (_queue.Count == 0) return;
        var n = QueueMath.Next(_index, _queue.Count, _repeat, userSkip: true);
        if (n is null) { Pause(); Load(0, false, null); return; }
        Load(n.Value, _wantPlay || IsPlaying, null);
    }

    /// <summary>Back to the start of the song, or the song before when you're in its first three seconds.</summary>
    public void Previous()
    {
        if (_queue.Count == 0) return;
        if (Position > TimeSpan.FromSeconds(3)) { Seek(TimeSpan.Zero); return; }
        Load(QueueMath.Previous(_index, _queue.Count, _repeat), _wantPlay || IsPlaying, null);
    }

    public void Seek(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (_releasedAt is not null) { _releasedAt = _releasedLength > TimeSpan.Zero && t > _releasedLength ? _releasedLength : t; PositionChanged?.Invoke(); return; }
        if (_resumeAt is not null) { _resumeAt = t; PositionChanged?.Invoke(); return; }
        try
        {
            var d = Duration;
            if (d > TimeSpan.Zero) { _mp.PlaybackSession.Position = t > d ? d : t; _pendingSeek = null; }
            else _pendingSeek = t;
        }
        catch { _pendingSeek = t; }
        PositionChanged?.Invoke();
    }

    /// <summary>Puts songs right after the one playing.</summary>
    public void PlayNext(IReadOnlyList<string> paths)
    {
        if (_queue.Count == 0) { PlayList(paths, 0); return; }
        var entries = paths.Select(NewEntry).ToList();
        var cur = _queue[_index];
        _queue.InsertRange(_index + 1, entries);
        _original.InsertRange(Math.Max(0, _original.IndexOf(cur)) + 1, entries);
        TopUp();
        QueueChanged?.Invoke();
    }

    /// <summary>Adds songs to the end of the queue.</summary>
    public void AddToQueue(IReadOnlyList<string> paths)
    {
        if (_queue.Count == 0) { PlayList(paths, 0, autoplay: false); return; }
        var entries = paths.Select(NewEntry).ToList();
        _queue.AddRange(entries);
        _original.AddRange(entries);
        TopUp();
        QueueChanged?.Invoke();
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= _queue.Count || index == _index) return;
        var e = _queue[index];
        _queue.RemoveAt(index);
        _original.Remove(e);
        if (index < _index) _index--;
        TopUp();
        QueueChanged?.Invoke();
    }

    /// <summary>Moves a queued song (drag to reorder in Up Next).</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _queue.Count || to < 0 || to >= _queue.Count || from == to) return;
        var cur = _index >= 0 ? _queue[_index] : null;
        var e = _queue[from];
        _queue.RemoveAt(from);
        _queue.Insert(to, e);
        if (!_shuffle) _original = _queue.ToList();
        _index = cur is null ? -1 : _queue.IndexOf(cur);
        TopUp();
        QueueChanged?.Invoke();
    }

    /// <summary>Clears what's after the song playing.</summary>
    public void ClearUpNext()
    {
        if (_index < 0) return;
        var cur = _queue[_index];
        _queue = _queue.Take(_index + 1).ToList();
        _original = _original.Where(_queue.Contains).ToList();
        if (!_original.Contains(cur)) _original.Add(cur);
        TopUp();
        QueueChanged?.Invoke();
    }

    // ───────── engine ─────────

    static async Task<MediaPlaybackItem> MakeItem(Entry e)
    {
        MediaSource source;
        try { source = MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(e.Path)); }
        catch { source = MediaSource.CreateFromUri(new Uri(e.Path)); }
        source.CustomProperties["id"] = e.Id;
        return new MediaPlaybackItem(source);
    }

    static long IdOf(MediaPlaybackItem? item)
    {
        try { return item?.Source.CustomProperties.TryGetValue("id", out var v) == true && v is long id ? id : -1; }
        catch { return -1; }
    }

    /// <summary>Starts a fresh engine list at a queue position (the old list is let go).</summary>
    async void Load(int index, bool autoplay, TimeSpan? at, bool resume = false)
    {
        if (index < 0 || index >= _queue.Count) return;
        int version = ++_version;
        _index = index;
        _ended = false;
        _wantPlay = autoplay;
        _releasedAt = null;
        // Back from an idle release: seek on open, before playing (exact, silent); otherwise the usual pending seek.
        _resumeAt = resume ? at : null;
        _pendingSeek = !resume && at is { } t && t > TimeSpan.FromSeconds(1) ? t : null;
        if (!resume) TrackChanged?.Invoke(); // the same song carries on
        StateChanged?.Invoke();
        var entry = _queue[index];
        try
        {
            var item = await MakeItem(entry);
            if (version != _version) return;
            var list = new MediaPlaybackList { MaxPlayedItemsToKeepOpen = 1, AutoRepeatEnabled = false, ShuffleEnabled = false };
            list.Items.Add(item);
            list.CurrentItemChanged += (sender, e) => _ui.BeginInvoke(() => OnItemChanged(sender, e.NewItem));
            list.ItemFailed += (sender, e) => _ui.BeginInvoke(() => OnItemFailed(sender, e.Item, e.Error?.ErrorCode.ToString() ?? "error"));
            _list = list;
            _mp.Source = list;
            if (autoplay && !resume) _mp.Play(); else _mp.Pause(); // resuming: OnOpened seeks, then plays
            _idle.Reset();
            TopUp();
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            Error?.Invoke($"Couldn't open {System.IO.Path.GetFileName(entry.Path)}: {ex.Message}");
            Skip(index);
        }
    }

    /// <summary>A song failed: move past it (stopping if everything fails).</summary>
    void Skip(int failedIndex)
    {
        if (++_failures > Math.Min(_queue.Count, 8)) { _failures = 0; Pause(); return; }
        var n = QueueMath.Next(failedIndex, _queue.Count, _repeat == RepeatMode.One ? RepeatMode.Off : _repeat, true);
        if (n is null || n == failedIndex) { Pause(); return; }
        Load(n.Value, _wantPlay, null);
    }

    void OnItemChanged(MediaPlaybackList sender, MediaPlaybackItem? item)
    {
        if (!ReferenceEquals(sender, _list) || item is null) return;
        long id = IdOf(item);
        int idx = _queue.FindIndex(e => e.Id == id);
        if (idx < 0) return;
        bool changed = idx != _index;
        _index = idx;
        _failures = 0;
        if (changed || _repeat == RepeatMode.One) TrackChanged?.Invoke();
        TopUp();
    }

    void OnItemFailed(MediaPlaybackList sender, MediaPlaybackItem item, string error)
    {
        if (!ReferenceEquals(sender, _list)) return;
        long id = IdOf(item);
        int idx = _queue.FindIndex(e => e.Id == id);
        var name = idx >= 0 ? System.IO.Path.GetFileName(_queue[idx].Path) : "a song";
        Error?.Invoke($"Couldn't play {name} ({error}). It may need a codec from the Microsoft Store.");
        if (idx == _index) Skip(idx);
        else if (idx >= 0)
        {
            try { sender.Items.Remove(item); } catch { }
            _failures++;
        }
    }

    void OnEnded()
    {
        // The engine list ran out: the queue is over (repeat off).
        _ended = true;
        _wantPlay = false;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Makes sure the engine's list holds exactly the song that should come next after the current one (preloaded
    /// for a gapless change), replacing a stale one after shuffle, repeat or queue edits.
    /// </summary>
    async void TopUp()
    {
        var list = _list;
        if (list is null || _index < 0 || _index >= _queue.Count) return;
        int version = _version;
        try
        {
            var current = list.CurrentItem ?? (list.Items.Count > 0 ? list.Items[0] : null);
            int curPos = current is null ? -1 : list.Items.IndexOf(current);
            var n = QueueMath.Next(_index, _queue.Count, _repeat, userSkip: false);
            long wantId = n is null ? -1 : _queue[n.Value].Id;
            // Repeat one queues the same song again: a new item with the same id.
            if (curPos + 1 < list.Items.Count && IdOf(list.Items[curPos + 1]) == wantId) return;
            while (list.Items.Count > curPos + 1) list.Items.RemoveAt(list.Items.Count - 1);
            if (n is null) return;
            var item = await MakeItem(_queue[n.Value]);
            if (version != _version || !ReferenceEquals(list, _list)) return;
            // Another top-up may have run meanwhile: only add when the list still ends at the current song.
            var cur2 = list.CurrentItem ?? (list.Items.Count > 0 ? list.Items[0] : null);
            if (cur2 is not null && list.Items.IndexOf(cur2) == list.Items.Count - 1 && IdOf(cur2) == _queue[_index].Id) list.Items.Add(item);
        }
        catch (Exception ex) { Log.Warn("Music preload: " + ex.Message); }
    }

    void Tick()
    {
        // Back from an idle release, should MediaOpened not come for a playlist source: as soon as the song has a length.
        if (_resumeAt is not null)
        {
            try { if (_list is not null && _mp.PlaybackSession.NaturalDuration > TimeSpan.Zero && _mp.PlaybackSession.PlaybackState != MediaPlaybackState.Opening) OnOpened(); }
            catch { }
        }
        if (_pendingSeek is { } seek)
        {
            try
            {
                if (_mp.PlaybackSession.NaturalDuration > TimeSpan.Zero && _mp.PlaybackSession.PlaybackState != MediaPlaybackState.Opening)
                {
                    _mp.PlaybackSession.Position = seek;
                    _pendingSeek = null;
                }
            }
            catch { }
        }
        if (_index >= 0) PositionChanged?.Invoke();
    }

    public void Dispose()
    {
        _tick.Stop();
        _idle.Dispose();
        _version++;
        try { _mp.Pause(); _mp.Source = null; _mp.Dispose(); } catch { }
    }
}
