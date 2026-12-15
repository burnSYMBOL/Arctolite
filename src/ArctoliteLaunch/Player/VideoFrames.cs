using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Arctolite.UI.Player;

/// <summary>
/// Draws a VLC player's video into a WPF bitmap (instead of a separate native window), so glass controls, the seek
/// preview, pinch-to-zoom and picture-in-picture are all ordinary WPF on top of the picture. Subtitles are drawn
/// into the frames by VLC. Very large videos are scaled to at most <paramref name="maxWidth"/> pixels wide.
/// <para>
/// 3.21.5: three buffers instead of one. VLC decodes into a free buffer while the UI copies the newest finished one,
/// so neither waits for the other. Before, one buffer under one lock meant the UI thread waited while VLC converted
/// the next frame (several milliseconds for a large video), and VLC waited while the UI copied: each side's slow
/// moment became the other's dropped frame. A frame the UI hasn't got to yet is simply replaced by a newer one.
/// </para>
/// </summary>
public sealed class VideoFrames : IDisposable
{
    readonly MediaPlayer _mp;
    readonly Dispatcher _ui;
    readonly int _maxWidth;
    readonly object _gate = new();
    // Kept in fields so the garbage collector never frees a callback VLC still holds.
    readonly MediaPlayer.LibVLCVideoFormatCb _format;
    readonly MediaPlayer.LibVLCVideoCleanupCb _cleanup;
    readonly MediaPlayer.LibVLCVideoLockCb _lock;
    readonly MediaPlayer.LibVLCVideoUnlockCb _unlock;
    readonly MediaPlayer.LibVLCVideoDisplayCb _display;
    readonly IntPtr[] _buffers = new IntPtr[3];
    // Which buffer VLC is drawing into, which holds the newest finished frame (-1: none new), which the UI is copying.
    int _writing = -1, _ready = -1, _reading = -1;
    int _w, _h, _stride, _queued;
    bool _disposed;

    public WriteableBitmap? Bitmap { get; private set; }
    public int Width => _w;
    public int Height => _h;
    public long FrameCount { get; private set; }
    long _skipped;
    /// <summary>3.22: finished frames replaced by a newer one before the screen took them (dropped by us, not VLC).</summary>
    public long Skipped { get { lock (_gate) return _skipped; } }
    /// <summary>A new picture size (a new video started): use <see cref="Bitmap"/> again.</summary>
    public event Action? SizeChanged;
    public event Action? Frame;

    public VideoFrames(MediaPlayer mp, Dispatcher ui, int maxWidth = 2560)
    {
        _mp = mp; _ui = ui; _maxWidth = maxWidth;
        _format = Format; _cleanup = Cleanup; _lock = Lock; _unlock = Unlock; _display = Display;
        _mp.SetVideoFormatCallbacks(_format, _cleanup);
        _mp.SetVideoCallbacks(_lock, _unlock, _display);
    }

    uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        Marshal.Copy(new[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4); // 32-bit BGRx
        uint w = width, h = height;
        if (w == 0 || h == 0) return 0;
        if (w > _maxWidth) { h = (uint)Math.Max(2, Math.Round(h * (double)_maxWidth / w)); w = (uint)_maxWidth; }
        width = w; height = h;
        pitches = w * 4;
        lines = h;
        lock (_gate)
        {
            // The UI may be copying the old picture: wait for it (briefly) before freeing anything.
            var until = Environment.TickCount64 + 500;
            while (_reading >= 0 && Environment.TickCount64 < until) Monitor.Wait(_gate, 50);
            FreeBuffers();
            int size = (int)(w * h * 4);
            for (int i = 0; i < _buffers.Length; i++) _buffers[i] = Marshal.AllocHGlobal(size);
            _writing = _ready = _reading = -1;
            _w = (int)w; _h = (int)h; _stride = (int)w * 4;
        }
        int bw = _w, bh = _h;
        _ui.BeginInvoke(() =>
        {
            if (_disposed) return;
            Bitmap = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Bgr32, null);
            SizeChanged?.Invoke();
        });
        return 1;
    }

    void Cleanup(ref IntPtr opaque) { } // the buffers are kept until the next video or Dispose (the UI may still be copying)

    IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        IntPtr p;
        lock (_gate)
        {
            // Any buffer that is neither the newest finished frame nor being copied (there's always one of three).
            int pick = 0;
            while (pick == _ready || pick == _reading) pick++;
            _writing = pick;
            p = _buffers[pick];
        }
        Marshal.WriteIntPtr(planes, p);
        return IntPtr.Zero;
    }

    void Unlock(IntPtr opaque, IntPtr picture, IntPtr planes) { }

    void Display(IntPtr opaque, IntPtr picture)
    {
        lock (_gate)
        {
            if (_writing < 0) return;
            if (_ready >= 0) _skipped++; // 3.22: the older frame never reached the screen (the frame rate counter shows it)
            _ready = _writing; // newest finished frame (an older one not shown yet is simply skipped)
            _writing = -1;
        }
        if (Interlocked.Exchange(ref _queued, 1) == 1) return; // a copy is already on its way: it takes the newest
        _ui.BeginInvoke(DispatcherPriority.Render, Copy);
    }

    void Copy()
    {
        Interlocked.Exchange(ref _queued, 0);
        var bmp = Bitmap;
        if (bmp is null || _disposed) return;
        IntPtr src;
        int w, h, stride;
        lock (_gate)
        {
            int idx = _ready;
            if (idx < 0 || _buffers[idx] == IntPtr.Zero) return;
            _ready = -1;
            _reading = idx;
            src = _buffers[idx]; w = _w; h = _h; stride = _stride;
        }
        try
        {
            if (bmp.PixelWidth == w && bmp.PixelHeight == h)
            {
                bmp.WritePixels(new Int32Rect(0, 0, w, h), src, h * stride, stride);
                FrameCount++;
            }
        }
        finally
        {
            lock (_gate) { _reading = -1; Monitor.PulseAll(_gate); }
        }
        Frame?.Invoke();
    }

    void FreeBuffers()
    {
        for (int i = 0; i < _buffers.Length; i++)
            if (_buffers[i] != IntPtr.Zero) { Marshal.FreeHGlobal(_buffers[i]); _buffers[i] = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            // Disposed from the VLC worker (after the player stopped) while the UI thread may still be copying the
            // last frame: wait for that copy to finish before freeing (Copy pulses when done; on the UI thread itself
            // nothing is being copied, so this never waits there).
            var until = Environment.TickCount64 + 1000;
            while (_reading >= 0 && Environment.TickCount64 < until) Monitor.Wait(_gate, 50);
            if (_reading >= 0) return; // still copying after a second: leave the memory rather than free it under the copy
            FreeBuffers();
            _writing = _ready = -1;
        }
    }

    /// <summary>
    /// 3.21.5: the widest a picture needs to be: the widest screen's width in pixels (at least 1280, at most 2560).
    /// A larger picture would only be scaled down again on screen, after being converted and copied every frame.
    /// </summary>
    public static int ScreenMaxWidth()
    {
        int widest = 0;
        try { foreach (var s in System.Windows.Forms.Screen.AllScreens) widest = Math.Max(widest, s.Bounds.Width); } catch { }
        return widest <= 0 ? 2560 : Math.Clamp(widest, 1280, 2560);
    }
}
