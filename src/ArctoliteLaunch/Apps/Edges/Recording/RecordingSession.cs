using System.Diagnostics;
using Arctolite.Core.Apps.Recording;
using Arctolite.Services;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Arctolite.UI.Apps.Edges.Recording;

/// <summary>What to record: a capture item (monitor or window), optionally a region of it.</summary>
internal sealed record CaptureTarget(GraphicsCaptureItem Item, PixelRect? Crop, string Description, IntPtr Monitor, PixelRect? ScreenRect);

/// <summary>
/// One recording, from start to a finished MP4, built only from what's in Windows:
///  • video: Windows.Graphics.Capture frames (GPU textures) → copied/cropped into a texture of a fixed even size →
///    MediaStreamSample.CreateFromDirect3D11Surface, so frames never leave the GPU;
///  • audio: WASAPI loopback (system sound) and/or microphone → <see cref="AudioMixer"/> (48 kHz stereo) → 16-bit
///    PCM samples;
///  • a MediaStreamSource with those two streams fed by MediaTranscoder into an MP4 (H.264 + AAC, hardware encoder
///    when there is one, Windows' software encoder otherwise).
/// Every timestamp is on one clock (QPC): frames carry their capture time, audio is produced exactly as fast as that
/// clock advances, and <see cref="RecordingTimeline"/> takes paused time out of both, so sound stays in sync.
/// Windows only sends a frame when something on screen changes; a still screen repeats the last frame every half
/// second so the video keeps moving with the sound.
/// </summary>
internal sealed class RecordingSession
{
    readonly CaptureTarget _target;
    readonly RecordingSettings _s;
    public string Path { get; }
    readonly int _outW, _outH;
    readonly RecordingTimeline _timeline = new();
    readonly FramePacer _pacer;
    readonly object _gate = new();
    readonly Queue<MediaStreamSample> _video = new();
    readonly Queue<MediaStreamSample> _audio = new();
    (MediaStreamSourceSampleRequest Req, MediaStreamSourceSampleRequestDeferral Def)? _pendingVideo, _pendingAudio;
    bool _ended;

    D3D? _d3d;
    Direct3D11CaptureFramePool? _pool;
    GraphicsCaptureSession? _session;
    Windows.Graphics.SizeInt32 _poolSize;
    AudioMixer? _mixer;
    readonly List<AudioCapture> _sources = new();
    System.Threading.Timer? _audioTimer, _heartbeat;
    IRandomAccessStream? _stream;
    Task? _transcode;
    Owned? _last;
    TimeSpan _lastVideoPos = TimeSpan.MinValue;
    int _frames;

    /// <summary>Raised (any thread) when the recording can't go on: the window closed, the encoder failed.</summary>
    public event Action<string>? Failed;

    /// <summary>What couldn't be included (e.g. the microphone), for the end notification.</summary>
    public List<string> Warnings { get; } = new();

    public bool HasAudio => _mixer is not null;

    sealed class Owned
    {
        public required IDirect3DSurface Surface;
        public bool Processed, IsLast;
        public void DisposeIfDone() { if (Processed && !IsLast) try { Surface.Dispose(); } catch { } }
    }

    public RecordingSession(CaptureTarget target, RecordingSettings settings, string path)
    {
        _target = target;
        _s = settings;
        Path = path;
        var size = target.Item.Size;
        _outW = CaptureGeometry.Even(target.Crop?.W ?? size.Width);
        _outH = CaptureGeometry.Even(target.Crop?.H ?? size.Height);
        _pacer = new FramePacer(settings.Fps);
    }

    /// <summary>The capture clock now (QPC as a TimeSpan, the same clock as a frame's SystemRelativeTime).</summary>
    public static TimeSpan QpcNow
    {
        get
        {
            long ts = Stopwatch.GetTimestamp(), f = Stopwatch.Frequency;
            return TimeSpan.FromTicks(ts / f * TimeSpan.TicksPerSecond + ts % f * TimeSpan.TicksPerSecond / f);
        }
    }

    public TimeSpan Elapsed => _timeline.Elapsed(QpcNow);
    public bool Paused => _timeline.Paused;

    public async Task StartAsync()
    {
        try { await StartCore(); }
        catch
        {
            // Nothing may keep running after a failed start (audio threads, the capture, the file).
            _ended = true;
            _heartbeat?.Dispose();
            _audioTimer?.Dispose();
            try { _session?.Dispose(); } catch { }
            try { _pool?.Dispose(); } catch { }
            foreach (var a in _sources) a.Dispose();
            _stream?.Dispose();
            _d3d?.Dispose();
            try { if (File.Exists(Path) && new FileInfo(Path).Length == 0) File.Delete(Path); } catch { }
            throw;
        }
    }

    async Task StartCore()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Screen capture isn't supported on this version of Windows.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);

        // Audio first, so a missing device is known before the encoder is set up.
        if (_s.SystemAudio || _s.Microphone)
        {
            var mixer = new AudioMixer();
            if (_s.SystemAudio) { var a = new AudioCapture("system", loopback: true, mixer); if (a.Start()) _sources.Add(a); else Warnings.Add("System audio couldn't be recorded: " + a.Error); }
            if (_s.Microphone) { var m = new AudioCapture("mic", loopback: false, mixer); if (m.Start()) { _sources.Add(m); RecordsMic = true; } else Warnings.Add("The microphone couldn't be recorded: " + m.Error); }
            if (_sources.Count > 0) _mixer = mixer;
        }

        _d3d = new D3D();
        var vprops = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)_outW, (uint)_outH);
        var vdesc = new VideoStreamDescriptor(vprops);
        MediaStreamSource mss;
        if (_mixer is not null)
        {
            var adesc = new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(AudioMixer.Rate, AudioMixer.Channels, 16));
            mss = new MediaStreamSource(vdesc, adesc);
        }
        else mss = new MediaStreamSource(vdesc);
        mss.BufferTime = TimeSpan.Zero;
        mss.CanSeek = false;
        mss.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        mss.SampleRequested += OnSampleRequested;

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        var (encW, encH) = CaptureGeometry.FitWithin(_outW, _outH); // larger screens are scaled down by the transcoder
        profile.Video.Width = (uint)encW;
        profile.Video.Height = (uint)encH;
        profile.Video.Bitrate = RecordingFiles.Bitrate(encW, encH, _s.Fps, _s.Quality);
        profile.Video.FrameRate.Numerator = (uint)_s.Fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.PixelAspectRatio.Numerator = 1;
        profile.Video.PixelAspectRatio.Denominator = 1;
        profile.Audio = _mixer is not null ? AudioEncodingProperties.CreateAac(AudioMixer.Rate, AudioMixer.Channels, 192_000) : null;

        _stream = await FileRandomAccessStream.OpenAsync(Path, FileAccessMode.ReadWrite, StorageOpenOptions.None, FileOpenDisposition.CreateNew);
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true, AlwaysReencode = true };
        var prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(mss, _stream, profile);
        if (!prep.CanTranscode) throw new InvalidOperationException("Windows can't encode this video (" + prep.FailureReason + ").");

        // Capture.
        _poolSize = _target.Item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_d3d.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
        _pool.FrameArrived += OnFrame;
        _session = _pool.CreateCaptureSession(_target.Item);
        try { _session.IsCursorCaptureEnabled = _s.ShowCursor; } catch { }
        try { _session.IsBorderRequired = _s.YellowBorder; } catch { /* Windows 10: the border is always drawn */ }
        _target.Item.Closed += (_, _) => Failed?.Invoke("The window being recorded was closed.");

        _timeline.Start(QpcNow);
        _session.StartCapture();
        _transcode = prep.TranscodeAsync().AsTask();
        _ = _transcode.ContinueWith(t => { if (t.IsFaulted && !_ended) Failed?.Invoke("The video encoder stopped: " + t.Exception?.GetBaseException().Message); }, TaskScheduler.Default);
        if (_mixer is not null) _audioTimer = new System.Threading.Timer(_ => PumpAudio(), null, 20, 20);
        _heartbeat = new System.Threading.Timer(_ => Heartbeat(), null, 250, 250);
    }

    public void Pause()
    {
        lock (_gate) _timeline.Pause(QpcNow);
    }

    public void Resume()
    {
        lock (_gate)
        {
            _timeline.Resume(QpcNow);
            _mixer?.Flush(); // what was heard during the pause isn't kept
        }
    }

    public bool MicMuted
    {
        get => _micMuted;
        set { _micMuted = value; _mixer?.SetMuted("mic", value); }
    }
    bool _micMuted;

    public bool RecordsMic { get; private set; }

    // ───────── video ─────────

    void OnFrame(Direct3D11CaptureFramePool pool, object _)
    {
        try
        {
            using var frame = pool.TryGetNextFrame();
            if (frame is null || _ended || _d3d is null) return;
            var content = frame.ContentSize;
            // This frame's texture has the pool's size from before any Recreate below: never copy beyond it (a box
            // outside the source makes D3D skip the copy and the frame would be garbage).
            var surfaceSize = _poolSize;
            if (content.Width != _poolSize.Width || content.Height != _poolSize.Height)
            {
                // A window was resized: the pool follows; the video keeps its size (cropped or padded).
                _poolSize = content;
                pool.Recreate(_d3d.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, content);
            }
            TimeSpan pos;
            lock (_gate)
            {
                if (_timeline.Map(frame.SystemRelativeTime) is not { } p || !_pacer.Take(p)) return;
                pos = p;
            }
            var box = CaptureGeometry.CopyBox(Math.Min(content.Width, surfaceSize.Width), Math.Min(content.Height, surfaceSize.Height), _outW, _outH, _target.Crop);
            var surface = _d3d.Copy(frame.Surface, box.X, box.Y, box.W, box.H, _outW, _outH, blankFirst: box.W < _outW || box.H < _outH);
            Submit(surface, pos);
        }
        catch (Exception ex) { Log.Warn("Recording frame: " + ex.Message); }
    }

    /// <summary>The screen hasn't changed for a while: repeat the last frame so video and sound keep going together.</summary>
    void Heartbeat()
    {
        try
        {
            IDirect3DSurface copy;
            TimeSpan pos;
            lock (_gate)
            {
                var last = _last;
                if (_ended || last is null || _d3d is null || _timeline.Map(QpcNow) is not { } p) return;
                if (p - _lastVideoPos < TimeSpan.FromMilliseconds(500) || !_pacer.Take(p)) return;
                pos = p;
                // Copied while holding the lock, so the last frame can't be released meanwhile.
                copy = _d3d.Copy(last.Surface, 0, 0, _outW, _outH, _outW, _outH, blankFirst: false);
            }
            Submit(copy, pos);
        }
        catch (Exception ex) { Log.Info("Recording heartbeat: " + ex.Message); }
    }

    void Submit(IDirect3DSurface surface, TimeSpan pos)
    {
        var owned = new Owned { Surface = surface, IsLast = true };
        var sample = MediaStreamSample.CreateFromDirect3D11Surface(surface, pos);
        sample.Duration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Math.Max(1, _s.Fps));
        sample.Processed += (_, _) => { lock (_gate) { owned.Processed = true; owned.DisposeIfDone(); } };
        lock (_gate)
        {
            if (pos <= _lastVideoPos) { owned.IsLast = false; owned.Processed = true; owned.DisposeIfDone(); return; }
            _lastVideoPos = pos;
            if (_last is { } prev) { prev.IsLast = false; prev.DisposeIfDone(); }
            _last = owned;
            _frames++;
            if (_pendingVideo is { } pv) { _pendingVideo = null; pv.Req.Sample = sample; pv.Def.Complete(); return; }
            _video.Enqueue(sample);
            // The encoder fell far behind (a very slow PC): drop the oldest rather than run out of video memory.
            while (_video.Count > 60) _video.Dequeue();
        }
    }

    // ───────── audio ─────────

    void PumpAudio()
    {
        try
        {
            var mixer = _mixer;
            if (mixer is null) return;
            TimeSpan pos;
            lock (_gate)
            {
                if (_ended || _timeline.Map(QpcNow) is not { } p) return;
                pos = p;
            }
            int due = mixer.Due(pos);
            if (due < AudioMixer.Rate / 100) return; // at least 10 ms at a time
            var (samples, ts) = mixer.Mix(due);
            var pcm = AudioMixer.ToPcm16(samples);
            var buffer = Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(pcm);
            var sample = MediaStreamSample.CreateFromBuffer(buffer, ts);
            sample.Duration = TimeSpan.FromTicks((long)due * TimeSpan.TicksPerSecond / AudioMixer.Rate);
            lock (_gate)
            {
                if (_pendingAudio is { } pa) { _pendingAudio = null; pa.Req.Sample = sample; pa.Def.Complete(); return; }
                _audio.Enqueue(sample);
                while (_audio.Count > 1500) _audio.Dequeue(); // 30 s: the encoder isn't taking audio at all
            }
        }
        catch (Exception ex) { Log.Info("Recording audio pump: " + ex.Message); }
    }

    // ───────── the encoder asks for samples ─────────

    void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs e)
    {
        var req = e.Request;
        bool video = req.StreamDescriptor is VideoStreamDescriptor;
        lock (_gate)
        {
            var q = video ? _video : _audio;
            if (q.Count > 0) { req.Sample = q.Dequeue(); return; }
            if (_ended) { req.Sample = null; return; } // end of stream
            var d = req.GetDeferral();
            if (video) _pendingVideo = (req, d); else _pendingAudio = (req, d);
        }
    }

    /// <summary>Stops capturing and finishes the file. Returns the number of frames recorded (0: nothing useful).</summary>
    public async Task<int> StopAsync()
    {
        _heartbeat?.Dispose();
        _audioTimer?.Dispose();
        // The last bit of audio up to now.
        PumpAudio();
        try { _session?.Dispose(); } catch { }
        try { _pool?.Dispose(); } catch { }
        foreach (var s in _sources) s.Dispose();
        lock (_gate)
        {
            _ended = true;
            if (_pendingVideo is { } pv) { _pendingVideo = null; pv.Req.Sample = _video.Count > 0 ? _video.Dequeue() : null; pv.Def.Complete(); }
            if (_pendingAudio is { } pa) { _pendingAudio = null; pa.Req.Sample = _audio.Count > 0 ? _audio.Dequeue() : null; pa.Def.Complete(); }
        }
        if (_transcode is not null)
        {
            try { await _transcode.WaitAsync(TimeSpan.FromSeconds(60)); }
            catch (Exception ex) { Log.Warn("Recording finish: " + ex.Message); }
        }
        try { await (_stream?.FlushAsync().AsTask() ?? Task.CompletedTask); } catch { }
        _stream?.Dispose();
        lock (_gate) { if (_last is { } l) { l.IsLast = false; l.Processed = true; l.DisposeIfDone(); } _last = null; }
        _d3d?.Dispose();
        return _frames;
    }
}
