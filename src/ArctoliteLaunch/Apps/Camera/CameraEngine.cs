using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Arctolite.Services;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace Arctolite.UI.Apps.Camera;

/// <summary>A camera you can switch to.</summary>
public sealed record CameraInfo(string GroupId, string Name, Panel? Panel)
{
    /// <summary>Faces you (built-in front cameras and most webcams), so the preview is mirrored.</summary>
    public bool FacesUser => Panel is null or Windows.Devices.Enumeration.Panel.Front or Windows.Devices.Enumeration.Panel.Unknown;
    public string Label => Panel switch
    {
        Windows.Devices.Enumeration.Panel.Front => "Front camera",
        Windows.Devices.Enumeration.Panel.Back => "Back camera",
        _ => Name,
    };
}

/// <summary>Why the camera didn't start, in words people can act on.</summary>
public enum CameraProblem { None, NoCamera, Denied, InUse, Failed }

public sealed class CameraException : Exception
{
    public CameraProblem Problem { get; }
    public CameraException(CameraProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;
}

/// <summary>
/// The webcam, through Windows.Media.Capture: a frame reader delivers the live picture as BGRA pixels (WPF has no
/// CaptureElement), which the window copies into a WriteableBitmap; photos are taken from the newest frame; video
/// is recorded to MP4 by MediaCapture itself. Frames arrive on a background thread: the newest is kept in a
/// buffer that's swapped under a lock, so the UI thread, the photo and the QR scanner always read a complete frame.
/// </summary>
public sealed class CameraEngine : IDisposable
{
    MediaCapture? _capture;
    MediaFrameReader? _reader;
    LowLagMediaRecording? _recording;
    readonly object _lock = new();
    byte[]? _latest, _back, _raw;
    int _w, _h;
    long _frames;
    bool _stopped;
    readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>A new frame is ready (raised on a background thread).</summary>
    public event Action? FrameArrived;
    /// <summary>The camera stopped working (unplugged, taken by another app). Background thread.</summary>
    public event Action<string>? Failed;

    public CameraInfo? Camera { get; private set; }
    public bool HasAudio { get; private set; }
    public bool IsRecording => _recording is not null;
    public long FrameCount => Interlocked.Read(ref _frames);

    /// <summary>Every color camera, front ones first.</summary>
    public static async Task<List<CameraInfo>> ListAsync()
    {
        var list = new List<CameraInfo>();
        foreach (var g in await MediaFrameSourceGroup.FindAllAsync())
        {
            var color = g.SourceInfos.FirstOrDefault(i => i.SourceKind == MediaFrameSourceKind.Color && i.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord);
            if (color is null) continue;
            Panel? panel = null;
            try { panel = color.DeviceInformation?.EnclosureLocation?.Panel; } catch { }
            list.Add(new CameraInfo(g.Id, g.DisplayName, panel));
        }
        return list.OrderBy(c => c.Panel == Windows.Devices.Enumeration.Panel.Front ? 0 : c.Panel == Windows.Devices.Enumeration.Panel.Back ? 1 : 2).ToList();
    }

    /// <summary>
    /// Starts a camera. With <paramref name="audio"/> the microphone is opened too (for video); if that fails
    /// (no microphone, or microphone access is off) the camera starts without sound.
    /// </summary>
    public async Task StartAsync(CameraInfo cam, bool audio)
    {
        // Starting and stopping never overlap (a stop waits for a start in progress, then lets the camera go).
        await _gate.WaitAsync();
        try
        {
            Teardown();
            Camera = cam;
            _stopped = false;
            if (Arctolite.Core.Settings.MicrophoneGate.AllowAudio(audio))
            {
                try { await Init(cam, true); HasAudio = true; return; }
                catch (Exception ex) { Log.Info("Camera with microphone: " + ex.Message); Teardown(); }
            }
            HasAudio = false;
            try { await Init(cam, false); }
            catch { Teardown(); Camera = null; throw; }
        }
        finally { _gate.Release(); }
    }

    async Task Init(CameraInfo cam, bool audio)
    {
        var group = await MediaFrameSourceGroup.FromIdAsync(cam.GroupId) ?? throw new CameraException(CameraProblem.NoCamera, "The camera was disconnected.");
        var capture = new MediaCapture();
        _capture = capture;
        var settings = new MediaCaptureInitializationSettings
        {
            SourceGroup = group,
            SharingMode = MediaCaptureSharingMode.ExclusiveControl,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            StreamingCaptureMode = Arctolite.Core.Settings.MicrophoneGate.AllowAudio(audio) ? StreamingCaptureMode.AudioAndVideo : StreamingCaptureMode.Video, // never the microphone while it's off in Settings
        };
        try { await capture.InitializeAsync(settings); }
        catch (UnauthorizedAccessException ex) { throw new CameraException(CameraProblem.Denied, "Camera access is turned off.", ex); }
        catch (Exception ex) when (IsInUse(ex)) { throw new CameraException(CameraProblem.InUse, "Another app is using the camera.", ex); }
        catch (Exception ex) { throw new CameraException(CameraProblem.Failed, "The camera didn't start: " + ex.Message, ex); }
        capture.Failed += (_, e) => { if (!_stopped) Failed?.Invoke(e.Message); };

        var source = capture.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color)
            .OrderBy(s => s.Info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : s.Info.MediaStreamType == MediaStreamType.VideoRecord ? 1 : 2).FirstOrDefault()
            ?? throw new CameraException(CameraProblem.NoCamera, "This camera has no color picture.");
        // The sharpest picture up to 1920 wide at a smooth frame rate (else the sharpest there is).
        static double Fps(MediaFrameFormat f) => f.FrameRate.Denominator == 0 ? 0 : f.FrameRate.Numerator / (double)f.FrameRate.Denominator;
        var formats = source.SupportedFormats.Where(f => f.VideoFormat is not null).ToList();
        var best = formats.Where(f => f.VideoFormat.Width <= 1920 && Fps(f) >= 23).OrderByDescending(f => (long)f.VideoFormat.Width * f.VideoFormat.Height).ThenByDescending(Fps).FirstOrDefault()
                   ?? formats.OrderByDescending(f => (long)f.VideoFormat.Width * f.VideoFormat.Height).FirstOrDefault();
        if (best is not null)
        {
            try { await source.SetFormatAsync(best); }
            catch (Exception ex) { Log.Info("Camera format: " + ex.Message); }
        }
        var reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        reader.FrameArrived += OnFrame;
        _reader = reader;
        var status = await reader.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success)
            throw status == MediaFrameReaderStartStatus.ExclusiveControlNotAvailable
                ? new CameraException(CameraProblem.InUse, "Another app is using the camera.")
                : new CameraException(CameraProblem.Failed, "The camera didn't start (" + status + ").");
    }

    static bool IsInUse(Exception ex) => (uint)ex.HResult is 0xC00D3704 or 0xC00DABE4 or 0x80070020 or 0xC00D36B4 or 0x800705AA;

    void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (_stopped) return;
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var vf = frame?.VideoMediaFrame;
            if (vf is null) return;
            SoftwareBitmap? owned = null;
            var bmp = vf.SoftwareBitmap;
            if (bmp is null && vf.Direct3DSurface is { } surface) bmp = owned = SoftwareBitmap.CreateCopyFromSurfaceAsync(surface).AsTask().GetAwaiter().GetResult();
            if (bmp is null) return;
            try
            {
                if (bmp.BitmapPixelFormat != BitmapPixelFormat.Bgra8 || bmp.BitmapAlphaMode == BitmapAlphaMode.Straight)
                {
                    var converted = SoftwareBitmap.Convert(bmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                    owned?.Dispose();
                    bmp = owned = converted;
                }
                int w = bmp.PixelWidth, h = bmp.PixelHeight, size = w * h * 4;
                var buf = _back is { } b && b.Length == size ? b : new byte[size];
                int stride;
                using (var locked = bmp.LockBuffer(BitmapBufferAccessMode.Read)) stride = Math.Max(w * 4, locked.GetPlaneDescription(0).Stride);
                if (stride == w * 4) bmp.CopyToBuffer(buf.AsBuffer());
                else
                {
                    // Padded rows: copy out, then pack the rows (whichever layout the copy used).
                    int cap = stride * h;
                    var raw = _raw is { } r && r.Length == cap ? r : _raw = new byte[cap];
                    var ib = raw.AsBuffer(0, 0, cap);
                    bmp.CopyToBuffer(ib);
                    if (ib.Length == (uint)size) Buffer.BlockCopy(raw, 0, buf, 0, size);
                    else for (int y = 0; y < h; y++) Buffer.BlockCopy(raw, y * stride, buf, y * w * 4, w * 4);
                }
                lock (_lock)
                {
                    _back = _latest is { } old && old.Length == size ? old : null;
                    _latest = buf;
                    _w = w;
                    _h = h;
                }
                Interlocked.Increment(ref _frames);
            }
            finally { owned?.Dispose(); }
            FrameArrived?.Invoke();
        }
        catch (Exception ex) { Log.Info("Camera frame: " + ex.Message); }
    }

    /// <summary>Runs <paramref name="use"/> with the newest frame while it can't change (keep it short: it holds up the camera thread).</summary>
    public bool WithLatest(Action<byte[], int, int> use)
    {
        lock (_lock)
        {
            if (_latest is null) return false;
            use(_latest, _w, _h);
            return true;
        }
    }

    /// <summary>A copy of the newest frame (for a photo or the code scanner).</summary>
    public (byte[] pixels, int w, int h)? CopyLatest(byte[]? into = null)
    {
        lock (_lock)
        {
            if (_latest is null) return null;
            var dst = into is not null && into.Length == _latest.Length ? into : new byte[_latest.Length];
            Buffer.BlockCopy(_latest, 0, dst, 0, _latest.Length);
            return (dst, _w, _h);
        }
    }

    // ───────── torch ─────────

    public bool TorchSupported
    {
        get { try { return _capture?.VideoDeviceController.TorchControl.Supported == true; } catch { return false; } }
    }

    public void SetTorch(bool on)
    {
        try { if (TorchSupported) _capture!.VideoDeviceController.TorchControl.Enabled = on; }
        catch (Exception ex) { Log.Info("Torch: " + ex.Message); }
    }

    // ───────── video ─────────

    /// <summary>Starts recording an MP4 into <paramref name="folder"/>; returns the file's path.</summary>
    public async Task<string> StartRecordingAsync(string folder, string name)
    {
        if (_capture is null) throw new InvalidOperationException("The camera isn't running.");
        var dir = await StorageFolder.GetFolderFromPathAsync(folder);
        var file = await dir.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        if (!HasAudio) profile.Audio = null;
        try
        {
            _recording = await _capture.PrepareLowLagRecordToStorageFileAsync(profile, file);
            await _recording.StartAsync();
        }
        catch
        {
            _recording = null;
            try { await file.DeleteAsync(); } catch { }
            throw;
        }
        return file.Path;
    }

    public async Task StopRecordingAsync()
    {
        var r = _recording;
        _recording = null;
        if (r is null) return;
        try { await r.FinishAsync(); }
        catch (Exception ex) { Log.Warn("Camera recording: " + ex.Message); throw; }
    }

    // ───────── stopping ─────────

    void Teardown()
    {
        var reader = _reader;
        var capture = _capture;
        _reader = null;
        _capture = null;
        if (reader is not null)
        {
            reader.FrameArrived -= OnFrame;
            try { reader.Dispose(); } catch { }
        }
        try { capture?.Dispose(); } catch { }
    }

    /// <summary>Stops the camera (finishing a recording first) and lets it go, so the light goes off.</summary>
    public async Task StopAsync()
    {
        _stopped = true;
        await _gate.WaitAsync();
        try
        {
            _stopped = true;
            Camera = null;
            if (_recording is not null) { try { await StopRecordingAsync(); } catch { } }
            SetTorch(false);
            if (_reader is { } reader)
            {
                try { await reader.StopAsync(); } catch { }
            }
            Teardown();
            lock (_lock) { _latest = null; _back = null; }
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _stopped = true;
        Teardown();
    }

    // ───────── where photos go ─────────

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Pictures\Camera Roll (Windows' own camera folder, wherever it has been moved to).</summary>
    public static string CameraRoll()
    {
        string? path = null;
        try
        {
            if (SHGetKnownFolderPath(new Guid("AB5FB87B-7CE2-4F83-915D-550846C9B6F7"), 0x00008000 /* KF_FLAG_CREATE */, IntPtr.Zero, out var p) == 0)
            {
                path = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
            }
        }
        catch { }
        if (string.IsNullOrEmpty(path)) path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Camera Roll");
        try { Directory.CreateDirectory(path); } catch { }
        return path;
    }
}
