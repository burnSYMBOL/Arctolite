using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Camera;

/// <summary>A camera you can switch to. Kind: 0 built in, 1 an iPhone, 2 USB and others, 3 Desk View. Stand: a picture in its place (the checks).</summary>
public sealed record CameraInfo(string Id, string Name, int Kind, string? Stand = null)
{
    /// <summary>Faces you, as a mirror does: the Mac's own camera. An iPhone, a webcam or Desk View may look anywhere, so they show things as they are until you switch mirroring on.</summary>
    public bool FacesUser => Kind == 0;
}

/// <summary>Why the camera didn't start, in words people can act on.</summary>
public enum CameraProblem { None, NoCamera, Denied, InUse, Failed }
public sealed class CameraException(CameraProblem problem, string message) : Exception(message) { public CameraProblem Problem { get; } = problem; }

/// <summary>A code in the picture: what it says and where it is (parts of the picture, from its top left).</summary>
public sealed record SeenCode(string Kind, string Text, Rect At);

/// <summary>
/// The camera, through the app's library (AVFoundation). It's on between StartAsync and StopAsync, the microphone only
/// while a video is recorded. Every event comes on the UI thread.
/// </summary>
sealed class CameraEngine : IDisposable
{
    static readonly Dictionary<long, CameraEngine> All = new(); static long _tags; readonly long _tag; nint _h; readonly SemaphoreSlim _gate = new(1, 1);
    TaskCompletionSource? _started, _stopped; TaskCompletionSource<string>? _photo; TaskCompletionSource<string>? _began; TaskCompletionSource<(string? Path, double Seconds, string Why)>? _ended; double _zoom = 1;

    /// <summary>For the checks: cameras made of pictures, and macOS' answers (0 not asked, 1 no, 2 yes).</summary>
    internal static List<CameraInfo>? StandIn; internal static int StandInAccess = 2, StandInSound = 2;
    public static List<CameraInfo> List() => StandIn?.ToList() ?? Cam.List();
    internal static List<(string Id, string Name)>? MicsStandIn; public static List<(string Id, string Name)> Mics() => MicsStandIn ?? (StandIn is null ? Cam.Mics() : []);
    public static int Access(bool sound) => StandIn is null ? Cam.cam_access(sound ? 1 : 0) : sound ? StandInSound : StandInAccess;
    public static async Task<int> AskAsync(bool sound) => StandIn is null ? await Cam.Ask(sound) : sound ? StandInSound = StandInSound == 0 ? 2 : StandInSound : StandInAccess = StandInAccess == 0 ? 2 : StandInAccess;

    public event Action<string>? Failed; public event Action<SeenCode?>? CodeSeen; public event Action? FrameArrived, CamerasChanged;
    /// <summary>A video ended that wasn't stopped here: its file (null: nothing was kept), its length, and why.</summary>
    public event Action<string?, double, string>? RecordingEnded;

    public CameraInfo? Camera { get; private set; } public int Width { get; private set; } public int Height { get; private set; } public bool HasTorch { get; private set; } public bool IsRecording { get; private set; } internal nint Handle => _h;
    public double Zoom { get => _zoom; set { _zoom = value; if (_h != 0) Cam.cam_zoom(_h, value); } }

    public unsafe CameraEngine() { lock (All) All[_tag = ++_tags] = this; _h = Cam.cam_new(_tag, &OnTold); if (StandIn is null) Cam.cam_watch(_h); }
    [UnmanagedCallersOnly] static unsafe void OnTold(long tag, int what, double a, double b, byte* t) { CameraEngine? e; lock (All) All.TryGetValue(tag, out e); if (e is null) return; var s = Marshal.PtrToStringUTF8((nint)t) ?? ""; Dispatcher.UIThread.Post(() => e.Told(what, a, b, s)); }
    void Told(int what, double a, double b, string t)
    {
        switch (what)
        {
            case Cam.Started: Width = (int)a; Height = (int)b; HasTorch = t == "torch"; _started?.TrySetResult(); break;
            case Cam.Failed:
                var p = t.Split('\t', 2); if (a == 0 && _started is { } s) s.TrySetException(new CameraException(p[0] switch { "none" => CameraProblem.NoCamera, "denied" => CameraProblem.Denied, "busy" => CameraProblem.InUse, _ => CameraProblem.Failed }, p[^1])); else if (Camera is not null) { Camera = null; Failed?.Invoke(p[^1]); } break;
            case Cam.PhotoDone: _photo?.TrySetResult(t); break;
            case Cam.PhotoFailed: _photo?.TrySetException(new IOException(t)); break;
            case Cam.RecBegan: IsRecording = true; _began?.TrySetResult(t); break;
            case Cam.RecEnded:
                if (!IsRecording && b == 1) { _began?.TrySetException(new IOException(t)); break; }
                IsRecording = false; var r = t.Split('\t', 2); string? path = b == 0 ? r[0] : null; if (_ended is { } w) { _ended = null; w.TrySetResult((path, a, r[^1])); } else RecordingEnded?.Invoke(path, a, r[^1]); break;
            case Cam.Code: var c = t.Split('\t', 6); static double N(string x) => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture); if (Camera is not null) CodeSeen?.Invoke(c.Length < 6 ? null : new SeenCode(c[0], c[5], new Rect(N(c[1]), N(c[2]), N(c[3]), N(c[4])))); break;
            case Cam.Frame: FrameArrived?.Invoke(); break;
            case Cam.Cameras: CamerasChanged?.Invoke(); break;
            case Cam.Stopped: _stopped?.TrySetResult(); break;
        }
    }

    /// <summary>Puts the picture's layer under the window; false: there's none (off screen).</summary>
    public bool Attach(Window w) => _h != 0 && w.TryGetPlatformHandle() is Avalonia.Platform.IMacOSTopLevelPlatformHandle { NSView: not 0 } h && Cam.cam_attach(_h, h.NSView) == 1;
    public void Place(Rect r) { if (_h != 0) Cam.cam_place(_h, r.X, r.Y, r.Width, r.Height); }

    public Task StartAsync(CameraInfo cam) => StartAsync(cam, cam.FacesUser);
    public async Task StartAsync(CameraInfo cam, bool mirror)
    {
        await _gate.WaitAsync();
        try { if (_h == 0) return; Camera = null; _started = new(TaskCreationOptions.RunContinuationsAsynchronously); Cam.cam_start(_h, cam.Id, cam.Stand, mirror ? 1 : 0); await _started.Task; Camera = cam; }
        finally { _started = null; _gate.Release(); }
    }
    /// <summary>Lets the camera go (a video is finished first): its light goes out.</summary>
    public async Task StopAsync()
    {
        Camera = null; await _gate.WaitAsync();
        try { if (_h == 0) return; Camera = null; _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously); Cam.cam_stop(_h); await _stopped.Task; }
        finally { _gate.Release(); }
    }
    public void Scan(bool on) { if (_h != 0) Cam.cam_scan(_h, on ? 1 : 0); }
    /// <summary>Frames come for <see cref="Cam.Newest"/>, without looking for codes (Translate reads their text).</summary>
    public void Look(bool on) { if (_h != 0) Cam.cam_look(_h, on ? 1 : 0); }
    /// <summary>Left and right swapped on screen.</summary>
    public void Mirror(bool on) { if (_h != 0) Cam.cam_mirror(_h, on ? 1 : 0); }
    /// <summary>One of <see cref="CameraEffects"/>, for the live picture, photos and videos.</summary>
    public void Effect(int n, string? behind) { if (_h != 0) Cam.cam_effect(_h, n, behind); }
    public bool HasMacEffects => _h != 0 && StandIn is null && Cam.cam_mac_effects(_h) != 0;
    public void Torch(bool on) { if (_h != 0 && HasTorch) Cam.cam_torch(_h, on ? 1 : 0); }
    /// <param name="quick">Of the live picture, at once: for many in a row.</param>
    public Task<string> PhotoAsync(string to, bool heic, bool mirror, bool quick = false) { _photo = new(TaskCreationOptions.RunContinuationsAsynchronously); if (quick) Cam.cam_photo_quick(_h, to, heic ? 1 : 0, mirror ? 1 : 0); else Cam.cam_photo(_h, to, heic ? 1 : 0, mirror ? 1 : 0); return _photo.Task; }
    public Task<string> RecordAsync(string to, bool sound, bool mirror = false, string? mic = null) { _began = new(TaskCreationOptions.RunContinuationsAsynchronously); Cam.cam_next_video(_h, mirror ? 1 : 0, mic); Cam.cam_record(_h, to, sound ? 1 : 0); return _began.Task; }
    public Task<(string? Path, double Seconds, string Why)> StopRecordingAsync() { if (!IsRecording) return Task.FromResult<(string?, double, string)>((null, 0, "")); var t = _ended = new(TaskCreationOptions.RunContinuationsAsynchronously); Cam.cam_record_stop(_h); return t.Task; }
    public void Dispose() { var h = _h; _h = 0; lock (All) All.Remove(_tag); if (h != 0) Cam.cam_free(h); }

    /// <summary>Pictures/Arctolite Camera.</summary>
    public static string Folder => Path.Combine(Storage.UserFolder("Pictures"), "Arctolite Camera");
}
