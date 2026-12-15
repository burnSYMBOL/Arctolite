using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace Arctolite.UI.Apps.Edges.Recording;

/// <summary>
/// The COM glue between Windows.Graphics.Capture and Direct3D 11 that WinRT doesn't project: a D3D11 device (as
/// WinRT's IDirect3DDevice), GraphicsCaptureItem for a monitor or window (IGraphicsCaptureItemInterop), and copying a
/// region of a captured frame into a new texture (wrapped back as IDirect3DSurface for the encoder).
/// The D3D11 calls go through the interfaces' vtables (slot numbers from d3d11.h), so no wrapper library is needed.
/// </summary>
internal sealed class D3D : IDisposable
{
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint numLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr inspectable);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr inspectable);

    static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    static readonly Guid IID_IDXGISurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
    static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    static readonly Guid IID_ID3D10Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
    static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    [StructLayout(LayoutKind.Sequential)]
    struct TEXTURE2D_DESC { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)]
    struct BOX { public uint Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)]
    struct SUBRESOURCE_DATA { public IntPtr SysMem; public uint Pitch, SlicePitch; }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateTexture2DFn(IntPtr self, ref TEXTURE2D_DESC desc, IntPtr initial, out IntPtr tex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopySubresourceRegionFn(IntPtr self, IntPtr dst, uint dstSub, uint x, uint y, uint z, IntPtr src, uint srcSub, ref BOX box);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInterfaceFn(IntPtr self, ref Guid iid, out IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetBoolFn(IntPtr self, int value);

    static T Slot<T>(IntPtr com, int index) where T : Delegate
    {
        var vtbl = Marshal.ReadIntPtr(com);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtbl, index * IntPtr.Size));
    }

    IntPtr _device, _context;
    readonly object _gate = new();
    readonly CreateTexture2DFn _createTexture;
    readonly CopySubresourceRegionFn _copy;

    public IDirect3DDevice Device { get; }

    public D3D()
    {
        const uint BGRA_SUPPORT = 0x20;
        int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, BGRA_SUPPORT, IntPtr.Zero, 0, 7, out _device, out _, out _context);
        if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, 5 /* WARP */, IntPtr.Zero, BGRA_SUPPORT, IntPtr.Zero, 0, 7, out _device, out _, out _context);
        Marshal.ThrowExceptionForHR(hr);
        // The encoder uses the device from its own threads: turn on D3D's multithread protection.
        var iid = IID_ID3D10Multithread;
        if (Marshal.QueryInterface(_device, ref iid, out var mt) == 0)
        {
            try { Slot<SetBoolFn>(mt, 5)(mt, 1); } finally { Marshal.Release(mt); }
        }
        _createTexture = Slot<CreateTexture2DFn>(_device, 5);
        _copy = Slot<CopySubresourceRegionFn>(_context, 46);
        iid = IID_IDXGIDevice;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(_device, ref iid, out var dxgi));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var insp));
            Device = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(insp);
            Marshal.Release(insp);
        }
        finally { Marshal.Release(dxgi); }
    }

    byte[]? _zeros;

    /// <summary>
    /// A new outW × outH BGRA texture holding the part <paramref name="src"/> of a captured frame (blank where the
    /// frame is smaller), as a surface the encoder can take.
    /// </summary>
    public IDirect3DSurface Copy(IDirect3DSurface frame, int srcX, int srcY, int srcW, int srcH, int outW, int outH, bool blankFirst)
    {
        IntPtr srcTex = IntPtr.Zero, dstTex = IntPtr.Zero, dxgiSurf = IntPtr.Zero, insp = IntPtr.Zero;
        var frameAbi = WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(frame);
        try
        {
            var iid = IID_IDirect3DDxgiInterfaceAccess;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(frameAbi, ref iid, out var access));
            try
            {
                var tid = IID_ID3D11Texture2D;
                Marshal.ThrowExceptionForHR(Slot<GetInterfaceFn>(access, 3)(access, ref tid, out srcTex));
            }
            finally { Marshal.Release(access); }

            var desc = new TEXTURE2D_DESC
            {
                Width = (uint)outW, Height = (uint)outH, MipLevels = 1, ArraySize = 1, Format = 87 /* B8G8R8A8_UNORM */,
                SampleCount = 1, SampleQuality = 0, Usage = 0, BindFlags = 0x8 | 0x20 /* SHADER_RESOURCE | RENDER_TARGET */,
            };
            lock (_gate)
            {
                if (blankFirst)
                {
                    // Uninitialised video memory can hold anything: start from black where the frame doesn't reach.
                    int bytes = outW * outH * 4;
                    if (_zeros is null || _zeros.Length < bytes) _zeros = new byte[bytes];
                    var pin = GCHandle.Alloc(_zeros, GCHandleType.Pinned);
                    try
                    {
                        var data = new SUBRESOURCE_DATA { SysMem = pin.AddrOfPinnedObject(), Pitch = (uint)(outW * 4), SlicePitch = (uint)bytes };
                        var dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<SUBRESOURCE_DATA>());
                        try { Marshal.StructureToPtr(data, dataPtr, false); Marshal.ThrowExceptionForHR(_createTexture(_device, ref desc, dataPtr, out dstTex)); }
                        finally { Marshal.FreeHGlobal(dataPtr); }
                    }
                    finally { pin.Free(); }
                }
                else Marshal.ThrowExceptionForHR(_createTexture(_device, ref desc, IntPtr.Zero, out dstTex));
                if (srcW > 0 && srcH > 0)
                {
                    var box = new BOX { Left = (uint)srcX, Top = (uint)srcY, Front = 0, Right = (uint)(srcX + srcW), Bottom = (uint)(srcY + srcH), Back = 1 };
                    _copy(_context, dstTex, 0, 0, 0, 0, srcTex, 0, ref box);
                }
            }
            var sid = IID_IDXGISurface;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dstTex, ref sid, out dxgiSurf));
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgiSurf, out insp));
            return WinRT.MarshalInterface<IDirect3DSurface>.FromAbi(insp);
        }
        finally
        {
            if (insp != IntPtr.Zero) Marshal.Release(insp);
            if (dxgiSurf != IntPtr.Zero) Marshal.Release(dxgiSurf);
            if (dstTex != IntPtr.Zero) Marshal.Release(dstTex);
            if (srcTex != IntPtr.Zero) Marshal.Release(srcTex);
            if (frameAbi != IntPtr.Zero) Marshal.Release(frameAbi);
        }
    }

    public void Dispose()
    {
        try { Device?.Dispose(); } catch { }
        if (_context != IntPtr.Zero) { Marshal.Release(_context); _context = IntPtr.Zero; }
        if (_device != IntPtr.Zero) { Marshal.Release(_device); _device = IntPtr.Zero; }
    }
}

/// <summary>GraphicsCaptureItem for a monitor or a window handle (IGraphicsCaptureItemInterop).</summary>
internal static class CaptureItems
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr result);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, ref Guid iid, out IntPtr result);
    }

    [DllImport("combase.dll", PreserveSig = true)] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);

    // IGraphicsCaptureItem's IID (the item's default interface).
    static readonly Guid IID_IGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    static IGraphicsCaptureItemInterop Interop()
    {
        const string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var h));
        try
        {
            var iid = typeof(IGraphicsCaptureItemInterop).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(h, ref iid, out var f));
            try { return (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(f); }
            finally { Marshal.Release(f); }
        }
        finally { WindowsDeleteString(h); }
    }

    public static GraphicsCaptureItem ForMonitor(IntPtr monitor)
    {
        var iid = IID_IGraphicsCaptureItem;
        Marshal.ThrowExceptionForHR(Interop().CreateForMonitor(monitor, ref iid, out var p));
        try { return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(p); }
        finally { Marshal.Release(p); }
    }

    public static GraphicsCaptureItem ForWindow(IntPtr hwnd)
    {
        var iid = IID_IGraphicsCaptureItem;
        Marshal.ThrowExceptionForHR(Interop().CreateForWindow(hwnd, ref iid, out var p));
        try { return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(p); }
        finally { Marshal.Release(p); }
    }
}
