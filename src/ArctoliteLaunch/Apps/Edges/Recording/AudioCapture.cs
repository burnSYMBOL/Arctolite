using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Recording;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges.Recording;

/// <summary>
/// Captures one audio endpoint with WASAPI in shared mode and feeds <see cref="AudioMixer"/>: the default playback
/// device in loopback mode (what you hear: "system audio"), or the default microphone. Polls every 10 ms on its own
/// MTA thread. Windows sends loopback packets only while something plays; the mixer fills the gaps with silence.
/// </summary>
internal sealed class AudioCapture : IDisposable
{
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000, AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    static readonly Guid SubtypeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    readonly string _name;
    readonly bool _loopback;
    readonly AudioMixer _mixer;
    volatile bool _stop;
    Thread? _thread;

    /// <summary>Set when the device couldn't be opened (the recording goes on without it).</summary>
    public string? Error { get; private set; }

    public AudioCapture(string name, bool loopback, AudioMixer mixer)
    {
        _name = name;
        _loopback = loopback;
        _mixer = mixer;
    }

    /// <summary>Opens the device and starts capturing; false (with <see cref="Error"/>) when it can't.</summary>
    public bool Start()
    {
        var ready = new ManualResetEventSlim();
        bool ok = false;
        _thread = new Thread(() =>
        {
            try { Run(() => { ok = true; ready.Set(); }); }
            catch (Exception ex) { Error = ex.Message; Log.Warn($"Recording audio ({_name}): {ex.Message}"); }
            finally { ready.Set(); }
        }) { IsBackground = true, Name = "Arctolite recording audio " + _name, Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        ready.Wait(5000);
        return ok;
    }

    void Run(Action started)
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        Marshal.ThrowExceptionForHR(en.GetDefaultAudioEndpoint(_loopback ? 0 /* eRender */ : 1 /* eCapture */, 0 /* eConsole: the default device */, out var device));
        var iid = IID_IAudioClient;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var clientObj));
        var client = (IAudioClient)clientObj;
        Marshal.ThrowExceptionForHR(client.GetMixFormat(out var fmt));
        int channels, rate, bits;
        bool isFloat;
        try
        {
            ushort tag = (ushort)Marshal.ReadInt16(fmt, 0);
            channels = Marshal.ReadInt16(fmt, 2);
            rate = Marshal.ReadInt32(fmt, 4);
            bits = Marshal.ReadInt16(fmt, 14);
            if (tag == 0xFFFE) // WAVE_FORMAT_EXTENSIBLE: the sub-format GUID is at offset 24
            {
                var sub = Marshal.PtrToStructure<Guid>(fmt + 24);
                isFloat = sub == SubtypeFloat;
                if (!isFloat && sub != SubtypePcm) throw new NotSupportedException("Unsupported audio format.");
            }
            else isFloat = tag == 3;
            Marshal.ThrowExceptionForHR(client.Initialize(0 /* shared */, _loopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0, 1_000_000 /* 100 ms */, 0, fmt, IntPtr.Zero));
        }
        finally { Marshal.FreeCoTaskMem(fmt); }
        var cid = IID_IAudioCaptureClient;
        Marshal.ThrowExceptionForHR(client.GetService(ref cid, out var capObj));
        var capture = (IAudioCaptureClient)capObj;
        Marshal.ThrowExceptionForHR(client.Start());
        started();
        int bytesPerSample = bits / 8;
        float[] buf = Array.Empty<float>();
        try
        {
            while (!_stop)
            {
                Thread.Sleep(10);
                while (!_stop && capture.GetNextPacketSize(out var packet) == 0 && packet > 0)
                {
                    if (capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) != 0) break;
                    int n = (int)frames * channels;
                    if (buf.Length < n) buf = new float[n];
                    if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == IntPtr.Zero) Array.Clear(buf, 0, n);
                    else if (isFloat && bits == 32) Marshal.Copy(data, buf, 0, n);
                    else Convert(data, buf, n, bytesPerSample);
                    capture.ReleaseBuffer(frames);
                    _mixer.Write(_name, buf.AsSpan(0, n), rate, channels);
                }
            }
        }
        finally
        {
            try { client.Stop(); } catch { }
            Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(client);
            Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(en);
        }
    }

    /// <summary>Integer PCM (16, 24 or 32 bits) → float.</summary>
    static void Convert(IntPtr data, float[] o, int n, int bytes)
    {
        for (int i = 0; i < n; i++)
        {
            var p = data + i * bytes;
            o[i] = bytes switch
            {
                2 => Marshal.ReadInt16(p) / 32768f,
                3 => ((Marshal.ReadByte(p) | Marshal.ReadByte(p, 1) << 8 | (sbyte)Marshal.ReadByte(p, 2) << 16)) / 8388608f,
                4 => Marshal.ReadInt32(p) / 2147483648f,
                _ => 0,
            };
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(1000);
    }
}
