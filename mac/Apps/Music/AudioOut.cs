using System.Collections.Concurrent;
using System.Diagnostics;
using Arctolite.Services;
using static Arctolite.Services.Mac;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// The sound itself: Apple's AVAudioEngine (a player, a ten-band equalizer, the Mac's output). It is built into macOS, reads
/// MP3, AAC, Apple Lossless, FLAC, WAV and AIFF (and Ogg Vorbis and Opus on newer versions), and plays one song straight into the next
/// with not a sample between them. Everything here runs on one thread of its own that sleeps when there's nothing to do;
/// paused, the engine is stopped and the Mac's sound output is let go.
/// </summary>
sealed unsafe class AudioOut : IDisposable
{
    /// <summary>A file that's open and ready.</summary>
    sealed class Song { public string Path = ""; public nint File; public double Rate; public int Channels; public long First, Frames; public string? Wav; public double Seconds => Frames / Rate; }
    /// <summary>A song handed to the player: it starts <see cref="At"/> seconds into the player's own time, at <see cref="Offset"/> seconds of the song.</summary>
    sealed record Slot(long Id, long Tag, Song Song, double At, double Offset);

    /// <summary>The off-screen checks: never a sound, whatever the volume says.</summary>
    public static bool Silent { get; set; }
    /// <summary>For the checks: no device; what would be heard is fetched with <see cref="Render"/>.</summary>
    public bool Offline { get; init; }

    /// <summary>A song is open and (if asked) playing: id, length in seconds.</summary>
    public event Action<long, double>? Loaded;
    /// <summary>A song can't be read: id, why.</summary>
    public event Action<long, string>? Failed;
    /// <summary>A song played to its end; the bool says the next one is already sounding.</summary>
    public event Action<long, bool>? Ended;
    /// <summary>The output changed (headphones, another device) and the engine stopped: play again from where it was.</summary>
    public event Action? Interrupted;

    readonly BlockingCollection<Action> _jobs = new(); readonly Thread _thread; readonly Lock _gate = new(); readonly List<Slot> _slots = new();
    nint _engine, _node, _other, _mix, _eq, _heard; Song? _leaving; double _fadeFor; double _nodeRate; long _tags; Song? _now, _next; long _nextId; bool _running; long _started; double _startAt;
    float _volume = 1; double[] _bands = new double[10]; bool _eqOn; static readonly ConcurrentDictionary<long, AudioOut> Waiting = new();
    static long _allTags;
    public static readonly double[] Bands = [32, 64, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    public AudioOut() { _thread = new Thread(Work) { IsBackground = true, Name = "Music" }; _thread.Start(); SoundOutputs.Changed += Recheck; }
    void Work()
    {
        while (!_jobs.IsCompleted)
        {
            Action? j; try { if (_leaving is null) j = _jobs.Take(); else if (!_jobs.TryTake(out j, 25)) j = FadeStep; } catch (InvalidOperationException) { return; } // (only while two songs overlap does it wake by itself)
            try { Pool(() => { j!(); return 0; }); } catch (Exception e) { Log.Error("Music engine", e); }
        }
    }
    void Do(Action a) { if (!_jobs.IsAddingCompleted) _jobs.Add(a); }
    /// <summary>Waits until everything asked for so far is done (the checks).</summary>
    public Task Settle() { var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Do(() => t.SetResult()); return t.Task; }

    // ───────── what the player asks for ─────────

    /// <summary>Opens a song and plays it from a spot (or only opens it). <paramref name="stale"/>: something newer was asked for meanwhile.</summary>
    public void Start(long id, string path, double at, bool play, Func<bool> stale) => Do(() =>
    {
        if (stale()) return; Halt(); Song? s = null; string why = "";
        if (_now?.Path == path) { s = _now; _now = null; } else if (_next?.Path == path) { s = _next; _next = null; }
        s ??= Open(path, stale, out why); Close(ref _now); Close(ref _next); if (stale()) { Close(ref s); return; }
        if (s is null) { Failed?.Invoke(id, why); return; }
        _now = s; if (play && !Sound(id, at, out why)) { Failed?.Invoke(id, "\n" + why); return; } Loaded?.Invoke(id, s.Seconds);
    });
    /// <summary>Opens the song that comes next, ahead of time (0: none does).</summary>
    public void Prepare(long id, string path) => Do(() => { if (_nextId == id && _next?.Path == path) return; Close(ref _next); _nextId = id; if (id == 0) return; _next = Open(path, () => false, out var why); if (_next is null) Failed?.Invoke(id, why); });
    /// <summary>Hands the prepared song to the player, to follow the one playing without a gap. Songs with another number of channels start on their own.</summary>
    public void Follow() => Do(() =>
    {
        lock (_gate) if (_slots.Count != 1 || !_running) return; if (_next is not { } n || _now is not { } c || n.Channels != c.Channels) return; var last = _slots[0];
        Schedule(_nextId, n, 0, last.At + c.Seconds - last.Offset);
    });
    /// <summary>The song that was to follow isn't the right one any more: goes on with the current one alone (from the same spot).</summary>
    public void Unfollow() => Do(() => { Slot cur; lock (_gate) { if (_slots.Count < 2 || !_running) return; cur = _slots[0]; } double at = Position; Halt(); if (!Sound(cur.Id, at, out var why)) Failed?.Invoke(cur.Id, "\n" + why); });
    /// <summary>How much a song is turned down so that all sound equally loud: 0 to 1. Asked on the engine's own thread.</summary>
    public Func<string, double>? Gain { get; set; }
    float Turned(Song? s) => s is null ? 1 : (float)Math.Clamp(Gain?.Invoke(s.Path) ?? 1, 0, 1);
    /// <summary>The gains changed.</summary>
    public void Relevel() => Do(() => { if (_engine != 0 && _leaving is null && _running) SendF(_node, S("setVolume:"), Turned(_now)); });
    /// <summary>The prepared song starts now, on a second player, while the one playing fades away under it.</summary>
    public void Cross(double seconds) => Do(() =>
    {
        Slot last; lock (_gate) { if (_slots.Count != 1 || !_running) return; last = _slots[0]; } if (_next is not { } n) return; FadeDone(); long id = _nextId;
        (_node, _other) = (_other, _node); _leaving = _now; _now = n; _next = null; _nextId = 0; _fadeFor = Math.Max(0.2, seconds); Send(_engine, S("connect:to:format:"), _node, _mix, Send(n.File, S("processingFormat"))); SendF(_node, S("setVolume:"), 0);
        lock (_gate) { _slots.Clear(); _started = Stopwatch.GetTimestamp(); _startAt = 0; } Schedule(id, n, 0, 0); Send(_node, S("play")); Ended?.Invoke(last.Id, true);
    });
    void FadeStep() { if (_leaving is null) return; double x = Math.Clamp(Position / _fadeFor, 0, 1); SendF(_node, S("setVolume:"), (float)Math.Sin(x * Math.PI / 2) * Turned(_now)); SendF(_other, S("setVolume:"), (float)Math.Cos(x * Math.PI / 2) * Turned(_leaving)); if (x >= 1) FadeDone(); }
    void FadeDone() { if (_leaving is null) return; Send(_other, S("stop")); Close(ref _leaving); if (_running) SendF(_node, S("setVolume:"), Turned(_now)); }
    /// <summary>Stops the sound and lets go of the Mac's output; the song stays open.</summary>
    public void Stop() => Do(Halt);
    public void SetVolume(double v) { _volume = (float)v; Do(() => { if (_engine != 0) SendF(Send(_engine, S("mainMixerNode")), S("setOutputVolume:"), Silent && !Offline ? 0 : _volume); }); }
    public void SetEqualizer(bool on, IReadOnlyList<double> gains) { _eqOn = on; _bands = gains.ToArray(); Do(ApplyEq); }

    /// <summary>Seconds into the song that's sounding. Any thread.</summary>
    public double Position
    {
        get
        {
            Slot[] all; double guess; nint node; lock (_gate) { if (!_running || _slots.Count == 0) return _startAt; all = [.. _slots]; guess = Stopwatch.GetElapsedTime(_started).TotalSeconds; node = Send(_node, S("retain")); } // (kept: another thread may be changing the output)
            double t = Pool(() => { var r = Send(node, S("lastRenderTime")); if (r == 0) return -1.0; r = Send(node, S("playerTimeForNodeTime:"), r); return r == 0 ? -1.0 : (long)Send(r, S("sampleTime")) / Native.GetD(r, S("sampleRate")); }); Native.Release(node);
            if (t < 0) t = Offline ? 0 : guess; var s = all[0]; return Math.Clamp(s.Offset + t - s.At, 0, s.Song.Seconds);
        }
    }

    // ───────── the engine (its own thread) ─────────

    /// <summary>Starts the engine and plays the open song from a spot.</summary>
    bool Sound(long id, double at, out string why)
    {
        var s = _now!; why = ""; if (_engine != 0 && !Offline && Wanted() != _using) Drop(); Build(); var output = Send(_engine, S("outputNode"));
        if (Native.GetD(Send(output, S("outputFormatForBus:"), 0), S("sampleRate")) <= 0) { if (Refuse()) return Sound(id, at, out why); why = "This Mac has no sound output right now."; return false; }
        var f = Send(s.File, S("processingFormat")); var mix = Send(_engine, S("mainMixerNode")); Send(_engine, S("connect:to:format:"), _node, _mix, f); Send(_engine, S("connect:to:format:"), _mix, _eq, f); Send(_engine, S("connect:to:format:"), _eq, mix, f); _nodeRate = s.Rate; ApplyEq(); SendF(mix, S("setOutputVolume:"), Silent && !Offline ? 0 : _volume); SendF(_node, S("setVolume:"), Turned(s));
        at = Math.Clamp(at, 0, Math.Max(0, s.Seconds - 0.05)); Schedule(id, s, at, 0); nint err = 0; Send(_engine, S("prepare"));
        if (!Native.Yes(Send(_engine, S("startAndReturnError:"), (nint)(&err))) || !Native.Yes(Send(_engine, S("isRunning")))) { if (Refuse()) return Sound(id, at, out why); why = "The Mac's sound output couldn't be used: " + Native.Why(err); Halt(); return false; }
        Send(_node, S("play")); lock (_gate) { _running = true; _started = Stopwatch.GetTimestamp(); _startAt = at; } return true;
    }
    void Build()
    {
        if (_engine != 0) return; Load("AVFAudio"); Load("AVFoundation"); _engine = Native.New("AVAudioEngine"); _node = Native.New("AVAudioPlayerNode"); _other = Native.New("AVAudioPlayerNode"); _mix = Native.New("AVAudioMixerNode"); _eq = Send(Send(C("AVAudioUnitEQ"), S("alloc")), S("initWithNumberOfBands:"), Bands.Length);
        if (Offline) { nint e = 0; var f = Native.SendDU(Send(C("AVAudioFormat"), S("alloc")), S("initStandardFormatWithSampleRate:channels:"), 44100, 2); Native.Offline(_engine, S("enableManualRenderingMode:format:maximumFrameCount:error:"), 0, f, 4096, (nint)(&e)); }
        Send(_engine, S("attachNode:"), _node); Send(_engine, S("attachNode:"), _other); Send(_engine, S("attachNode:"), _mix); Send(_engine, S("attachNode:"), _eq); int i = 0;
        foreach (var b in Each(Send(_eq, S("bands")))) { Send(b, S("setFilterType:"), i == 0 ? 7 : i == Bands.Length - 1 ? 8 : 0); SendF(b, S("setFrequency:"), (float)Bands[i++]); SendF(b, S("setBandwidth:"), 1); Send(b, S("setBypass:"), 0); } // low shelf, high shelf, parametric between
        _using = Offline ? 0 : Wanted(); if (_using != 0 && !SoundOutputs.Use(Send(Send(_engine, S("outputNode")), S("audioUnit")), _using)) { _refused = _using; _using = 0; }
        _heard = Native.Listen("AVAudioEngineConfigurationChangeNotification", _engine, () => { lock (_gate) if (!_running) return; Interrupted?.Invoke(); });
    }
    /// <summary>The checks: as if headphones were plugged in.</summary>
    internal void PretendChange() => Do(() => Send(Send(C("NSNotificationCenter"), S("defaultCenter")), S("postNotificationName:object:"), Str("AVAudioEngineConfigurationChangeNotification"), _engine));
    string _output = ""; uint _using, _refused;
    /// <summary>The chosen device (0: the Mac's own choice, also when the chosen one is gone or wouldn't play).</summary>
    uint Wanted() => SoundOutputs.Find(_output) is var id && id == _refused ? 0 : id;
    /// <summary>The chosen device wouldn't play: the Mac's own it is, until something changes. False: it was that already.</summary>
    bool Refuse() { if (_using == 0) return false; _refused = _using; Drop(); return true; }
    /// <summary>The checks: the device asked for (0: the Mac's own choice).</summary>
    internal uint Using => _using;
    /// <summary>Which of the Mac's outputs plays (its lasting name; empty: the one the Mac uses). One that isn't there is as good as empty, until it comes back.</summary>
    public void SetOutput(string id) { _output = id; Recheck(); }
    /// <summary>Outputs came or went: playing moves over when that changes where it belongs.</summary>
    void Recheck() => Do(() => { if (Offline) return; _refused = 0; if (_engine == 0 || Wanted() == _using) return; bool on; lock (_gate) on = _running; if (on) Interrupted?.Invoke(); });
    /// <summary>Lets go of the engine; the open songs stay.</summary>
    void Drop() { Halt(); Native.Unlisten(_heard); nint[] all; lock (_gate) { all = [_eq, _mix, _other, _node, _engine]; _engine = _node = _other = _mix = _eq = _heard = 0; } foreach (var o in all) Native.Release(o); }
    void ApplyEq()
    {
        if (_eq == 0) return; bool on = _eqOn && _bands.Any(b => Math.Abs(b) > 0.05); Send(_eq, S("setBypass:"), on ? 0 : 1); int i = 0; foreach (var b in Each(Send(_eq, S("bands")))) SendF(b, S("setGain:"), (float)_bands[i++]);
        SendF(_eq, S("setGlobalGain:"), on ? -(float)Math.Max(0, _bands.Max()) : 0); // raised bands never overdrive the output
    }
    void Schedule(long id, Song s, double offset, double at)
    {
        long tag = Interlocked.Increment(ref _allTags), skip = (long)(offset * s.Rate); Waiting[tag] = this; lock (_gate) _slots.Add(new(id, tag, s, at, offset));
        Native.Segment(_node, S("scheduleSegment:startingFrame:frameCount:atTime:completionCallbackType:completionHandler:"), s.File, s.First + skip, (uint)Math.Clamp(s.Frames - skip, 1, uint.MaxValue), 0, 2, Native.MakeBlock((nint)(delegate* unmanaged<nint, nint, void>)&OnPlayed, tag)); // 2: once it has been heard
    }
    [System.Runtime.InteropServices.UnmanagedCallersOnly] static void OnPlayed(nint block, nint kind) { var tag = Native.TagOf(block); if (Waiting.TryRemove(tag, out var o)) o.Played(tag); }
    void Played(long tag)
    {
        Slot? done = null; bool more = false; lock (_gate) { int i = _slots.FindIndex(s => s.Tag == tag); if (i < 0) return; done = _slots[i]; _slots.RemoveRange(0, i + 1); more = _slots.Count > 0; if (more) _startAt = 0; else { _startAt = done.Song.Seconds; } if (more) _started = Stopwatch.GetTimestamp(); }
        Do(() => { if (more && _next is not null && ReferenceEquals(_next, _slots.FirstOrDefault()?.Song)) { Close(ref _now); _now = _next; _next = null; _nextId = 0; if (Gain is not null) SendF(_node, S("setVolume:"), Turned(_now)); } else if (!more) { lock (_gate) if (_slots.Count > 0) return; Halt(); } }); Ended?.Invoke(done.Id, more);
    }
    void Halt()
    {
        bool was; double at = Position; FadeDone(); lock (_gate) { was = _running; _running = false; _slots.Clear(); _startAt = at; } if (_engine == 0) return;
        if (was && !Offline) { SendF(_node, S("setVolume:"), 0); Thread.Sleep(20); } // no click
        Send(_node, S("stop")); Send(_engine, S("stop"));
    }

    // ───────── files ─────────

    /// <summary>Opens a song, or the part of a longer file it stands for (to the very sample, so parts follow each other without a seam).</summary>
    Song? Open(string path, Func<bool> stale, out string why)
    {
        var file = Cue.Real(path); var part = Cue.Of(path); if (file != path && part is null) { why = "its cue sheet isn't there any more."; return null; } Song? s;
        if (part is not null && new[] { _now, _next, _leaving }.FirstOrDefault(o => o?.Wav is not null && Cue.Real(o.Path) == file) is { } same && Read(same.Wav!, out why) is { } again) { s = again; s.Wav = Converter.Share(same.Wav!); } else s = Open(file, stale, out why, 0); // (a converted album isn't converted again for its next song)
        if (s is null) return null; s.Path = path; if (part is not { } p) return s; s.First = (long)Math.Round(p.From * s.Rate / 75); long end = p.To > 0 ? Math.Min(s.Frames, (long)Math.Round(p.To * s.Rate / 75)) : s.Frames; s.Frames = end - s.First; if (s.Frames > 0) return s; Close(ref s); why = "the file is shorter than its cue sheet says."; return null;
    }
    static Song? Open(string path, Func<bool> stale, out string why, int _)
    {
        why = ""; if (!File.Exists(path)) { why = path.StartsWith("/Volumes/") ? "it's on a drive that isn't connected." : "it isn't there any more."; return null; }
        Load("AVFAudio"); if (Read(path, out why) is { } s) { if (s.Channels <= 2) { if (s.Seconds > 0.2 || new FileInfo(path).Length < 3000) return s; Song? junk = s; Close(ref junk); why = "it seems to be damaged."; return null; } Song? old = s; Close(ref old); }
        if (Converter.ToWav(path, stale) is { } wav) { if (Read(wav, out why) is { } c) { c.Path = path; c.Wav = wav; return c; } Converter.Drop(wav); }
        why = "this Mac can't read it. It may be damaged."; return null;
    }
    static Song? Read(string path, out string why)
    {
        nint err = 0; var f = Send(Send(C("AVAudioFile"), S("alloc")), S("initForReading:error:"), Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), (nint)(&err)); if (f == 0) { why = Native.Why(err); return null; }
        var p = Send(f, S("processingFormat")); var s = new Song { Path = path, File = f, Rate = Native.GetD(p, S("sampleRate")), Channels = (int)(uint)Send(p, S("channelCount")), Frames = (long)Send(f, S("length")) }; why = ""; if (s.Frames > 0 && s.Rate > 0 && s.Channels > 0) return s; Native.Release(f); return null;
    }
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox")] static extern int AudioFileOpenURL(nint url, sbyte permission, uint hint, out nint file);
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox")] static extern int AudioFileGetProperty(nint file, uint what, ref uint size, out double value);
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox")] static extern int AudioFileClose(nint file);
    /// <summary>A song's length as macOS sees it, without decoding it (0: it can't tell). Any thread. TagLib# gets some MP3s wrong by half.</summary>
    public static double LengthOf(string path) => Pool(() => { if (AudioFileOpenURL(Send(C("NSURL"), S("fileURLWithPath:"), Str(path)), 1, 0, out var f) != 0) return 0; uint size = 8; bool ok = AudioFileGetProperty(f, 0x65647572 /* edur */, ref size, out var d) == 0; AudioFileClose(f); return ok && double.IsFinite(d) ? d : 0; });
    /// <summary>Reads stretches of a song as plain sound (left, right, samples a second); false from <paramref name="take"/> ends it. Any thread. False: macOS can't read it.</summary>
    static bool Hear(string path, Func<long, IEnumerable<long>?> where, uint piece, Func<nint, int, int, double, bool> take)
    {
        Load("AVFAudio"); return Pool(() =>
        {
            if (Read(path, out _) is not { } s) return false; nint b = 0; try
            {
                b = Native.SendPU(Send(C("AVAudioPCMBuffer"), S("alloc")), S("initWithPCMFormat:frameCapacity:"), Send(s.File, S("processingFormat")), piece); if (b == 0) return false; var spots = where(s.Frames)?.GetEnumerator();
                while (true)
                {
                    if (spots is not null) { if (!spots.MoveNext()) return true; Send(s.File, S("setFramePosition:"), (nint)spots.Current); } nint err = 0; if (!Native.Yes(Native.SendPUP(s.File, S("readIntoBuffer:frameCount:error:"), b, piece, (nint)(&err)))) return spots is null && err == 0; int n = (int)(uint)Send(b, S("frameLength")); if (n == 0) return spots is null;
                    if (!take(Send(b, S("floatChannelData")), n, s.Channels, s.Rate)) return true; if (spots is null && (long)Send(s.File, S("framePosition")) >= s.Frames) return true;
                }
            }
            finally { if (b != 0) Native.Release(b); Song? c = s; Close(ref c); }
        });
    }
    /// <summary>The same for two files that sound the same: the length and pieces from all over. Null: macOS can't read it.</summary>
    public static string? Fingerprint(string path)
    {
        using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256); long all = 0; bool ok = Hear(path, frames => { all = frames; return Enumerable.Range(0, 9).Select(i => Math.Max(0, frames - 4096) * i / 8); }, 4096, (p, n, ch, _) => { var c = (float**)p; for (int i = 0; i < ch; i++) h.AppendData(new ReadOnlySpan<byte>(c[i], n * 4)); return true; }); return ok ? all + ":" + Convert.ToHexString(h.GetHashAndReset()) : null;
    }
    /// <summary>How loud a song is for the ear, in LUFS (the way broadcasters measure it: ITU-R BS.1770). Null: it can't be told.</summary>
    public static double? Loudness(string path, CancellationToken stop)
    {
        double[] f = []; double[] z = []; var parts = new List<double>(); double sum = 0; int got = 0, step = 0; bool ok = Hear(path, _ => null, 65536, (p, n, ch, rate) =>
        {
            if (stop.IsCancellationRequested) return false; if (f.Length == 0) { f = Weights(rate); z = new double[4 * ch]; step = (int)(rate / 10); } var c = (float**)p; ch = Math.Min(ch, 2);
            for (int i = 0; i < n; i++)
            {
                for (int k = 0; k < ch; k++) { int q = k * 4; double x = c[k][i], y = f[0] * x + z[q]; z[q] = f[1] * x - f[3] * y + z[q + 1]; z[q + 1] = f[2] * x - f[4] * y; double w = y + z[q + 2]; z[q + 2] = -2 * y - f[5] * w + z[q + 3]; z[q + 3] = y - f[6] * w; sum += w * w * (ch == 1 ? 2 : 1); }
                if (++got == step) { parts.Add(sum / step); sum = 0; got = 0; }
            }
            return true;
        });
        if (!ok || stop.IsCancellationRequested || parts.Count < 4) return null; var blocks = new List<double>(); for (int i = 3; i < parts.Count; i++) blocks.Add((parts[i] + parts[i - 1] + parts[i - 2] + parts[i - 3]) / 4); static double L(double e) => -0.691 + 10 * Math.Log10(e);
        var loud = blocks.Where(b => b > 0 && L(b) > -70).ToList(); if (loud.Count == 0) return null; double gate = L(loud.Average()) - 10; return L(loud.Where(b => L(b) > gate).Average());
    }
    static double[] Weights(double rate)
    {
        double k = Math.Tan(Math.PI * 1681.974450955533 / rate), q = 0.7071752369554196, vh = Math.Pow(10, 3.999843853973347 / 20), vb = Math.Pow(vh, 0.4996667741545416), a = 1 + k / q + k * k, k2 = Math.Tan(Math.PI * 38.13547087602444 / rate), q2 = 0.5003270373238773, a2 = 1 + k2 / q2 + k2 * k2;
        return [(vh + vb * k / q + k * k) / a, 2 * (k * k - vh) / a, (vh - vb * k / q + k * k) / a, 2 * (k * k - 1) / a, (1 - k / q + k * k) / a, 2 * (k2 * k2 - 1) / a2, (1 - k2 / q2 + k2 * k2) / a2];
    }
    static void Close(ref Song? s) { if (s is null) return; Native.Release(s.File); Converter.Drop(s.Wav); s = null; }

    /// <summary>The next stretch of sound of an <see cref="Offline"/> engine: left and right, one after the other.</summary>
    internal Task<float[]> Render(int frames)
    {
        var t = new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(() =>
        {
            var all = new List<float>(frames * 2); var f = Send(_engine, S("manualRenderingFormat")); var b = Native.SendPU(Send(C("AVAudioPCMBuffer"), S("alloc")), S("initWithPCMFormat:frameCapacity:"), f, 4096); nint err = 0;
            while (frames > 0) { if (Native.SendUP(_engine, S("renderOffline:toBuffer:error:"), (uint)Math.Min(4096, frames), b, (nint)(&err)) != 0) break; FadeStep(); int n = (int)(uint)Send(b, S("frameLength")); if (n == 0) break; var ch = (float**)Send(b, S("floatChannelData")); for (int i = 0; i < n; i++) { all.Add(ch[0][i]); all.Add(ch[1][i]); } frames -= n; }
            Native.Release(b); t.SetResult([.. all]);
        }); return t.Task;
    }

    public void Dispose()
    {
        if (_jobs.IsAddingCompleted) return; SoundOutputs.Changed -= Recheck; Do(() => { Halt(); Native.Unlisten(_heard); Close(ref _now); Close(ref _next); Native.Release(_eq); Native.Release(_mix); Native.Release(_other); Native.Release(_node); Native.Release(_engine); _engine = _node = _other = _mix = _eq = 0; }); _jobs.CompleteAdding(); _thread.Join(1500); if (!Offline) Converter.Clean(true);
    }
}
