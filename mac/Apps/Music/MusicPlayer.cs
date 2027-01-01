using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// The queue: what plays, what comes next, shuffle and repeat, as on Windows. The sound comes from <see cref="AudioOut"/>.
/// <para>
/// Gapless: the next song is opened as soon as one starts, and handed to the engine a few seconds before the end, so
/// shuffle, repeat and queue edits always take effect for the next song and never disturb the one playing.
/// </para>
/// <para>
/// Idle: paused, the engine is stopped and no timer runs. Playing, there is one timer for the position (twice a second,
/// only while the window can be seen) and one that fires once per song.
/// </para>
/// </summary>
public sealed class MusicPlayer : IDisposable
{
    /// <summary>One place in the queue (the same song can be queued twice; the id tells them apart).</summary>
    public sealed record Entry(string Path, long Id);

    readonly AudioOut _out = new();
    readonly DispatcherTimer _tick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) }, _follow = new(), _again = new() { Interval = TimeSpan.FromMilliseconds(300) }, _sleep = new();
    List<Entry> _queue = new();
    List<Entry> _original = new();
    int _index = -1, _failures;
    long _nextId;
    // Every time a song is handed to the engine it gets a new number, so late answers about an old one are dropped.
    long _run, _nextRun, _runs;
    Entry? _next;
    double _nextLength, _length, _at;
    bool _want, _loaded, _ended, _followed, _seen = true, _shuffle, _muted, _disposed;
    double _volume = 0.8, _fade = 1;
    RepeatMode _repeat;

    /// <summary>A different song is playing (or the queue was emptied).</summary>
    public event Action? TrackChanged;
    /// <summary>Playing / paused changed.</summary>
    public event Action? StateChanged;
    /// <summary>The queue's songs or order changed.</summary>
    public event Action? QueueChanged;
    /// <summary>Twice a second while playing and seen, and whenever the position jumps.</summary>
    public event Action? PositionChanged;
    /// <summary>The position jumped (a seek), or the length became known.</summary>
    public event Action? Jumped;
    /// <summary>A song couldn't be played (the message says which).</summary>
    public event Action<string>? Error;

    /// <summary>A song's length by its tags, shown until the song is opened.</summary>
    public Func<string, TimeSpan>? KnownLength { get; set; }

    public MusicPlayer()
    {
        if (MacApp.Headless) AudioOut.Silent = true; // the off-screen checks never make a sound
        _tick.Tick += (_, _) => PositionChanged?.Invoke();
        _follow.Tick += (_, _) => { _follow.Stop(); if (!_want || _next is null) return; _followed = true; if (_crossing) _out.Cross(Math.Clamp(_length - Position.TotalSeconds - 0.1, 0.2, Crossfade)); else _out.Follow(); };
        _again.Tick += (_, _) => { _again.Stop(); if (_want) Go(Position.TotalSeconds); };
        _sleep.Tick += (_, _) => FallAsleep();
        _out.Loaded += (run, length) => Ui_(() => OnLoaded(run, length));
        _out.Failed += (run, why) => Ui_(() => OnFailed(run, why));
        _out.Ended += (run, more) => Ui_(() => OnEnded(run, more));
        _out.Interrupted += () => Ui_(() => { _again.Stop(); _again.Start(); });
        ApplyVolume();
    }

    // ───────── overlap, equal loudness, what was heard ─────────

    /// <summary>Seconds two songs overlap (0: they follow without a gap).</summary>
    public double Crossfade { get => _cross; set { _cross = Math.Clamp(value, 0, 12); TopUp(); } }
    double _cross; bool _crossing;
    /// <summary>Two songs that belong together (the next one on the same album) don't overlap.</summary>
    public Func<string, string, bool>? Together { get; set; }
    /// <summary>How far a song is turned down (0 to 1), so that all are equally loud. Asked on another thread.</summary>
    public Func<string, double>? Gain { set { _out.Gain = value; _out.Relevel(); } }
    /// <summary>Which output plays (empty: the Mac's).</summary>
    public void SetOutput(string id) => _out.SetOutput(id);
    internal uint OutputUsed => _out.Using;
    public void Relevel() => _out.Relevel();
    /// <summary>A song is left: how long it was heard and how long it is, in seconds.</summary>
    public event Action<string, double, double>? Heard;
    double _heardFor; long _heardFrom;
    void Clock() { if (_heardFrom != 0) _heardFor += System.Diagnostics.Stopwatch.GetElapsedTime(_heardFrom).TotalSeconds; _heardFrom = _want ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; }
    void Leave() { Clock(); double s = _heardFor; _heardFor = 0; if (s > 0.5 && Current is { } p) Heard?.Invoke(p, s, _length); }

    void Ui_(Action a) => Dispatcher.UIThread.Post(() => { if (!_disposed) a(); });

    public IReadOnlyList<Entry> Queue => _queue;
    public int Index => _index;
    public string? Current => _index >= 0 && _index < _queue.Count ? _queue[_index].Path : null;
    public bool HasNext => _index + 1 < _queue.Count || _repeat != RepeatMode.Off;
    /// <summary>True while playing (or about to: opening after you pressed play).</summary>
    public bool IsPlaying => _want;
    public TimeSpan Position => TimeSpan.FromSeconds(_want && _loaded ? _out.Position : _at);
    public TimeSpan Duration => TimeSpan.FromSeconds(_length);
    /// <summary>The window can be seen; otherwise nothing follows the position.</summary>
    public bool Seen { get => _seen; set { if (_seen == value) return; _seen = value; Timers(); if (value) PositionChanged?.Invoke(); } }
    /// <summary>For the checks: a timer is running.</summary>
    internal bool Busy => _tick.IsEnabled || _follow.IsEnabled || _again.IsEnabled || _sleep.IsEnabled;
    internal void PretendChange() => _out.PretendChange();

    void Timers()
    {
        if (_want && _seen) { if (!_tick.IsEnabled) _tick.Start(); } else _tick.Stop();
        if (!_want) { _follow.Stop(); _again.Stop(); }
    }
    void Changed() { Clock(); Timers(); StateChanged?.Invoke(); }

    public double Volume { get => _volume; set { _volume = Math.Clamp(value, 0, 1); ApplyVolume(); } }
    public bool IsMuted { get => _muted; set { _muted = value; ApplyVolume(); } }
    void ApplyVolume() => _out.SetVolume(_muted ? 0 : _volume * _fade);
    public void SetEqualizer(bool on, IReadOnlyList<double> gains) => _out.SetEqualizer(on, gains);

    public RepeatMode Repeat { get => _repeat; set { _repeat = value; TopUp(); } }

    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value) return;
            _shuffle = value;
            var cur = _index >= 0 && _index < _queue.Count ? _queue[_index] : null;
            if (value) _queue = QueueMath.ShuffleOrder(_original.Count, cur is null ? -1 : _original.IndexOf(cur), Random.Shared).Select(i => _original[i]).ToList();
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
            _queue = QueueMath.ShuffleOrder(_original.Count, start, Random.Shared).Select(i => _original[i]).ToList();
            start = 0;
        }
        else _queue = _original.ToList();
        QueueChanged?.Invoke();
        _failures = 0;
        Load(start, autoplay, at?.TotalSeconds ?? 0);
    }

    /// <summary>Plays the queue's song at <paramref name="index"/>.</summary>
    public void PlayAt(int index) { if (index < 0 || index >= _queue.Count) return; _failures = 0; Load(index, true, 0); }

    public void TogglePlay() { if (_queue.Count == 0) return; if (IsPlaying) Pause(); else Play(); }

    public void Play()
    {
        if (_queue.Count == 0 || _want) return;
        if (_index < 0 || _index >= _queue.Count) { Load(0, true, 0); return; }
        _failures = 0; _want = true;
        Go(_ended ? 0 : _at);
        Changed();
    }

    public void Pause()
    {
        if (!_want) return;
        _at = Position.TotalSeconds; _want = false; _loaded = false; _followed = false;
        _out.Stop();
        Changed(); PositionChanged?.Invoke();
    }

    /// <summary>Next song (with "repeat one", Next still moves on).</summary>
    public void Next()
    {
        if (_queue.Count == 0) return;
        var n = QueueMath.Next(_index, _queue.Count, _repeat, userSkip: true);
        _failures = 0;
        Load(n ?? 0, n is not null && _want, 0);
    }

    /// <summary>Back to the start of the song, or the song before when you're in its first three seconds.</summary>
    public void Previous()
    {
        if (_queue.Count == 0) return;
        if (Position > TimeSpan.FromSeconds(3)) { Seek(TimeSpan.Zero); return; }
        _failures = 0;
        Load(QueueMath.Previous(_index, _queue.Count, _repeat), _want, 0);
    }

    public void Seek(TimeSpan t)
    {
        if (_index < 0) return;
        _at = Math.Clamp(t.TotalSeconds, 0, _length > 0 ? _length : double.MaxValue); _ended = false;
        if (_want) Go(_at);
        PositionChanged?.Invoke(); Jumped?.Invoke();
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

    /// <summary>Moves a queued song (Up Next).</summary>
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
        _queue = _queue.Take(_index + 1).ToList();
        var keep = _queue.ToHashSet();
        _original = _original.Where(keep.Contains).ToList();
        TopUp();
        QueueChanged?.Invoke();
    }

    // ───────── sleep timer ─────────

    /// <summary>When the music fades out and pauses (null: no sleep timer).</summary>
    public DateTime? SleepAt { get; private set; }
    /// <summary>Pause when this song is over.</summary>
    public bool SleepAfterSong { get; private set; }
    public void SleepIn(TimeSpan? time, bool afterSong = false)
    {
        _sleep.Stop(); _fade = 1; ApplyVolume(); SleepAfterSong = afterSong; SleepAt = time is { } t ? DateTime.Now + t : null;
        if (time is { } w) { _sleep.Interval = w; _sleep.Start(); }
        TopUp();
    }
    /// <summary>Fades out over five seconds, then pauses; the volume is as before the next time.</summary>
    void FallAsleep()
    {
        SleepAt = null; if (!_want) { _sleep.Stop(); return; }
        _sleep.Interval = TimeSpan.FromMilliseconds(250); _fade = Math.Max(0, _fade - 0.05); ApplyVolume(); if (_fade > 0.001) return;
        _sleep.Stop(); Pause(); _fade = 1; ApplyVolume();
    }

    // ───────── engine ─────────

    /// <summary>Makes a queue position the current song, playing or ready to.</summary>
    void Load(int index, bool autoplay, double at)
    {
        if (index < 0 || index >= _queue.Count) return;
        Leave(); bool was = _want; _index = index; _ended = false; _want = autoplay; _at = at; _length = KnownLength?.Invoke(_queue[index].Path).TotalSeconds ?? 0;
        if (autoplay) Go(at); else { _loaded = false; _run = 0; _followed = false; if (was) _out.Stop(); }
        TrackChanged?.Invoke(); Changed(); PositionChanged?.Invoke();
    }

    /// <summary>Plays the current song from a spot.</summary>
    void Go(double at)
    {
        if (_length > 0 && at > _length - 0.5) at = Math.Max(0, _length - 0.5); // let go at the very end: the last moment, then the next song
        _at = at; _ended = false; _loaded = false; _follow.Stop(); _followed = false; long run = _run = ++_runs; _next = null;
        var path = _queue[_index].Path; if (Away.Is(Cue.Real(path))) { _out.Stop(); Waiting?.Invoke(path); Fetched(run, path, at); return; }
        _out.Start(run, path, at, true, () => Interlocked.Read(ref _run) != run || !_want);
    }
    /// <summary>A song is in iCloud and is being fetched; then it's here, and plays if it's still the one wanted.</summary>
    public event Action<string>? Waiting, Arrived;
    async void Fetched(long run, string path, double at)
    {
        bool ok = await Away.Fetch(Cue.Real(path)); if (_disposed) return; if (ok) Arrived?.Invoke(path); if (run != _run || !_want) return;
        if (ok) _out.Start(run, path, at, true, () => Interlocked.Read(ref _run) != run || !_want); else OnFailed(run, "it's in iCloud and couldn't be fetched right now.");
    }
    /// <summary>The next song is in iCloud: fetched while this one plays. Until then the sound engine isn't told about it: it would wait for it, and with it Pause.</summary>
    async void Ahead(Entry e) { if (ReferenceEquals(_ahead, e)) return; _ahead = e; bool ok = await Away.Fetch(Cue.Real(e.Path)); if (_disposed || !ok) return; Arrived?.Invoke(e.Path); if (ReferenceEquals(_ahead, e)) { _ahead = null; TopUp(); } }
    Entry? _ahead;

    /// <summary>The rest of the folder around the one song playing, which goes on untouched. False: something else is playing by now.</summary>
    public bool Surround(IReadOnlyList<string> paths, string with)
    {
        static bool Same(string a, string b) => string.Equals(Words.Key(a), Words.Key(b), StringComparison.OrdinalIgnoreCase); if (_queue.Count != 1 || Current is not { } c || !Same(c, with) || !paths.Any(p => Same(p, with))) return false;
        var cur = _queue[0]; bool put = false; _original = paths.Select(p => !put && Same(p, with) ? (put = true, cur).cur : NewEntry(p)).ToList();
        _queue = _shuffle ? QueueMath.ShuffleOrder(_original.Count, _original.IndexOf(cur), Random.Shared).Select(i => _original[i]).ToList() : _original.ToList(); _index = _queue.IndexOf(cur); TopUp(); QueueChanged?.Invoke(); return true;
    }

    void OnLoaded(long run, double length)
    {
        if (run == _nextRun && run != 0) { _nextLength = length; return; }
        if (run != _run) return;
        _loaded = true; _failures = 0; _length = length;
        Jumped?.Invoke(); TopUp();
    }

    /// <summary>A song failed: say so and move past it (stopping if everything fails).</summary>
    void OnFailed(long run, string why)
    {
        if (run != _run) return; // the next song: it's said when its turn comes
        if (why.StartsWith('\n')) { _want = false; _loaded = false; Changed(); Error?.Invoke(why.Trim()); return; } // the output, not the song
        Error?.Invoke($"Couldn't play {Path.GetFileName(_queue[_index].Path)}: {why}");
        var n = ++_failures > Math.Min(_queue.Count, 8) ? null : QueueMath.Next(_index, _queue.Count, _repeat == RepeatMode.One ? RepeatMode.Off : _repeat, true);
        if (n is null || n == _index) { _failures = 0; _want = false; _loaded = false; _at = 0; Changed(); return; }
        Load(n.Value, _want, 0);
    }

    void OnEnded(long run, bool more)
    {
        if (run != _run) return;
        var n = QueueMath.Next(_index, _queue.Count, _repeat, userSkip: false);
        if (SleepAfterSong) { SleepAfterSong = false; Load(QueueMath.Next(_index, _queue.Count, _repeat, true) ?? _index, false, 0); return; }
        if (n is null) { Leave(); _ended = true; _want = false; _loaded = false; _at = 0; Changed(); PositionChanged?.Invoke(); return; } // the queue is over (repeat off)
        if (!more || !_followed || !ReferenceEquals(_queue[n.Value], _next)) { Load(n.Value, true, 0); return; }
        // The next song is already sounding.
        Leave();
        _index = n.Value; _run = _nextRun; _nextRun = 0; _next = null; _followed = false; _length = _nextLength; _at = 0;
        TrackChanged?.Invoke(); StateChanged?.Invoke(); PositionChanged?.Invoke(); TopUp();
    }

    /// <summary>Makes sure the engine has the song that should come next (opened ahead for a gapless change), and hands it over near the end.</summary>
    void TopUp()
    {
        if (!_want || !_loaded || _index < 0 || _index >= _queue.Count) return;
        var n = SleepAfterSong ? null : QueueMath.Next(_index, _queue.Count, _repeat, userSkip: false); var want = n is null ? null : _queue[n.Value]; if (want is not null && !ReferenceEquals(want, _next) && Away.Is(Cue.Real(want.Path))) { Ahead(want); want = null; }
        if (!ReferenceEquals(want, _next) || want is not null && _nextRun == 0)
        {
            if (_followed) { _out.Unfollow(); _followed = false; }
            _next = want; _nextLength = want is null ? 0 : KnownLength?.Invoke(want.Path).TotalSeconds ?? 0; _nextRun = want is null ? 0 : ++_runs; _out.Prepare(_nextRun, want?.Path ?? "");
        }
        if (_followed || want is null) { _follow.Stop(); return; }
        _crossing = _cross > 0 && _length > _cross * 2 + 2 && (_nextLength <= 0 || _nextLength > _cross * 2 + 2) && Together?.Invoke(_queue[_index].Path, want.Path) != true;
        double left = _length - Position.TotalSeconds - (_crossing ? _cross + 0.1 : 8); _follow.Stop(); _follow.Interval = TimeSpan.FromSeconds(Math.Max(0.05, left)); _follow.Start();
    }

    public void Dispose() { if (_disposed) return; Leave(); _disposed = true; _want = false; Timers(); _sleep.Stop(); _out.Dispose(); }
}
