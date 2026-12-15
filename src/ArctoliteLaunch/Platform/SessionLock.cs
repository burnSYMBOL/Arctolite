using System.Runtime.InteropServices;

namespace Arctolite.Platform;

/// <summary>
/// 3.20.3: asks Windows directly whether this session is locked (WTSQuerySessionInformation, WTSSessionInfoEx), from any
/// thread. Used by the hang watch, which must not depend on the UI thread or on SystemEvents' notifications.
/// </summary>
internal static class SessionLock
{
    /// <summary>True locked, false unlocked, null when Windows can't say.</summary>
    public static bool? IsLocked()
    {
        IntPtr buf = IntPtr.Zero;
        try
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero /* this server */, -1 /* this session */, 25 /* WTSSessionInfoEx */, out buf, out uint bytes)
                || buf == IntPtr.Zero || bytes < 20)
                return null;
            // WTSINFOEXW: DWORD Level; then (8-byte aligned: it holds LARGE_INTEGERs) WTSINFOEX_LEVEL1_W
            // { ULONG SessionId @8; int SessionState @12; LONG SessionFlags @16; … }
            if (Marshal.ReadInt32(buf, 0) != 1) return null;
            int flags = Marshal.ReadInt32(buf, 16);
            return flags switch
            {
                0 => true,  // WTS_SESSIONSTATE_LOCK (Windows 8 and later; Arctolite needs Windows 10)
                1 => false, // WTS_SESSIONSTATE_UNLOCK
                _ => null,
            };
        }
        catch { return null; }
        finally { if (buf != IntPtr.Zero) try { WTSFreeMemory(buf); } catch { } }
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out uint bytes);

    [DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(IntPtr memory);
}
