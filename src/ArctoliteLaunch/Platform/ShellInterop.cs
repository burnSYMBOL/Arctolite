using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Arctolite.Platform;

internal enum SIGDN : uint
{
    NORMALDISPLAY = 0,
    PARENTRELATIVEPARSING = 0x80018001,
    DESKTOPABSOLUTEPARSING = 0x80028000,
    FILESYSPATH = 0x80058000,
}

[Flags]
internal enum SIIGBF : uint
{
    RESIZETOFIT = 0x0,
    BIGGERSIZEOK = 0x1,
    MEMORYONLY = 0x2,
    ICONONLY = 0x4,
    THUMBNAILONLY = 0x8,
    INCACHEONLY = 0x10,
    SCALEUP = 0x100,
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid fmtid;
    public uint pid;
    public PROPERTYKEY(string g, uint id) { fmtid = new Guid(g); pid = id; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE { public int cx, cy; }

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetParent(out IShellItem ppsi);
    [PreserveSig] int GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);
    [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
    [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
}

[ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem2
{
    // IShellItem
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetParent(out IShellItem ppsi);
    [PreserveSig] int GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);
    [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
    [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    // IShellItem2
    [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr punkCreateObject, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetPropertyDescriptionList(ref PROPERTYKEY keyType, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int Update(IntPtr pbc);
    [PreserveSig] int GetProperty(ref PROPERTYKEY key, IntPtr ppropvar);
    [PreserveSig] int GetCLSID(ref PROPERTYKEY key, out Guid pclsid);
    [PreserveSig] int GetFileTime(ref PROPERTYKEY key, out long pft);
    [PreserveSig] int GetInt32(ref PROPERTYKEY key, out int pi);
    [PreserveSig] int GetString(ref PROPERTYKEY key, out IntPtr ppsz);
    [PreserveSig] int GetUInt32(ref PROPERTYKEY key, out uint pui);
    [PreserveSig] int GetUInt64(ref PROPERTYKEY key, out ulong pull);
    [PreserveSig] int GetBool(ref PROPERTYKEY key, out int pf);
}

[ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumShellItems
{
    [PreserveSig] int Next(uint celt, out IShellItem rgelt, out uint pceltFetched);
    [PreserveSig] int Skip(uint celt);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumShellItems ppenum);
}

[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
}

[ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW
{
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
    void GetIDList(out IntPtr ppidl);
    void SetIDList(IntPtr pidl);
    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    void GetHotkey(out short pwHotkey);
    void SetHotkey(short wHotkey);
    void GetShowCmd(out int piShowCmd);
    void SetShowCmd(int iShowCmd);
    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
    void Resolve(IntPtr hwnd, uint fFlags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFile
{
    void GetClassID(out Guid pClassID);
    [PreserveSig] int IsDirty();
    void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
    void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
    void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
}

[ComImport, Guid("00021401-0000-0000-C000-000000000046")]
internal class CShellLink { }

/// <summary>Managed helpers over the shell COM APIs.</summary>
internal static class Shell
{
    static Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    static Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    static Guid IID_IEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");

    public static readonly PROPERTYKEY PKEY_AppUserModel_ID = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 5);
    public static readonly PROPERTYKEY PKEY_AppUserModel_PackageInstallPath = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 15);
    public static readonly PROPERTYKEY PKEY_AppUserModel_PackageFamilyName = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 17);
    public static readonly PROPERTYKEY PKEY_Link_TargetParsingPath = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25", 2);
    public static readonly PROPERTYKEY PKEY_Link_Arguments = new("436F2667-14E2-4FEB-B30A-146C53B5B674", 100);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

    public static IShellItem? CreateItem(string parsingName)
    {
        var iid = IID_IShellItem;
        return SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var item) == 0 ? item : null;
    }

    public static string? DisplayName(IShellItem item, SIGDN kind)
    {
        if (item.GetDisplayName(kind, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    public static string? GetString(IShellItem item, PROPERTYKEY key)
    {
        if (item is not IShellItem2 i2) return null;
        var k = key;
        if (i2.GetString(ref k, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>Enumerates the children of a shell folder such as "shell:AppsFolder".</summary>
    public static IEnumerable<IShellItem> Children(string folderParsingName)
    {
        var folder = CreateItem(folderParsingName);
        if (folder is null) yield break;
        var bhid = BHID_EnumItems; var iid = IID_IEnumShellItems;
        if (folder.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out var pEnum) != 0 || pEnum == IntPtr.Zero) yield break;
        var en = (IEnumShellItems)Marshal.GetObjectForIUnknown(pEnum);
        Marshal.Release(pEnum);
        try
        {
            while (en.Next(1, out var child, out var fetched) == 0 && fetched == 1)
                yield return child;
        }
        finally { Marshal.ReleaseComObject(en); Marshal.ReleaseComObject(folder); }
    }

    /// <summary>Asks the shell for an item's icon at the requested pixel size. Works for files, folders, .lnk, URLs and Apps-folder entries.</summary>
    public static BitmapSource? GetImage(string parsingName, int size, bool iconOnly = true)
    {
        var item = CreateItem(parsingName);
        if (item is null) return null;
        try { return GetImage(item, size, iconOnly); }
        finally { Marshal.ReleaseComObject(item); }
    }

    public static BitmapSource? GetImage(IShellItem item, int size, bool iconOnly = true)
    {
        if (item is not IShellItemImageFactory f) return null;
        var flags = SIIGBF.BIGGERSIZEOK | (iconOnly ? SIIGBF.ICONONLY : SIIGBF.RESIZETOFIT);
        if (f.GetImage(new SIZE { cx = size, cy = size }, flags, out var hbm) != 0 || hbm == IntPtr.Zero) return null;
        try { return HBitmapToSource(hbm); }
        finally { Native.DeleteObject(hbm); }
    }

    /// <summary>Converts a 32-bpp shell HBITMAP to a frozen BitmapSource, preserving (premultiplied) alpha.</summary>
    public static BitmapSource? HBitmapToSource(IntPtr hbm)
    {
        if (Native.GetObject(hbm, Marshal.SizeOf<Native.BITMAP>(), out var bmp) == 0) return null;
        int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight);
        if (w <= 0 || h <= 0 || w > 4096 || h > 4096) return null;
        var bits = new byte[w * h * 4];
        var bih = new Native.BITMAPINFOHEADER { biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var hdc = Native.GetDC(IntPtr.Zero);
        try
        {
            if (Native.GetDIBits(hdc, hbm, 0, (uint)h, bits, ref bih, 0) == 0) return null;
        }
        finally { Native.ReleaseDC(IntPtr.Zero, hdc); }

        bool anyAlpha = false;
        for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;

        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, w * 4);
        src.Freeze();
        return src;
    }

    public sealed record LinkInfo(string? Target, string? Arguments, string? WorkingDirectory, string? IconPath, int IconIndex, string? Description);

    public static LinkInfo? ReadLink(string lnkPath)
    {
        object? obj = null;
        try
        {
            obj = new CShellLink();
            ((IPersistFile)obj).Load(lnkPath, 0);
            var link = (IShellLinkW)obj;
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            var target = Environment.ExpandEnvironmentVariables(sb.ToString());
            sb.Clear(); link.GetArguments(sb, sb.Capacity); var args = sb.ToString();
            sb.Clear(); link.GetWorkingDirectory(sb, sb.Capacity); var wd = Environment.ExpandEnvironmentVariables(sb.ToString());
            sb.Clear(); link.GetIconLocation(sb, sb.Capacity, out var iconIndex); var icon = Environment.ExpandEnvironmentVariables(sb.ToString());
            sb.Clear(); link.GetDescription(sb, sb.Capacity); var desc = sb.ToString();
            return new LinkInfo(NullIfEmpty(target), NullIfEmpty(args), NullIfEmpty(wd), NullIfEmpty(icon), iconIndex, NullIfEmpty(desc));
        }
        catch { return null; }
        finally { if (obj is not null) Marshal.ReleaseComObject(obj); }
    }

    public static void CreateLink(string lnkPath, string target, string? args = null, string? workingDir = null, string? description = null, string? icon = null, string? appId = null)
    {
        var obj = new CShellLink();
        try
        {
            var link = (IShellLinkW)obj;
            link.SetPath(target);
            if (!string.IsNullOrEmpty(args)) link.SetArguments(args);
            if (!string.IsNullOrEmpty(workingDir)) link.SetWorkingDirectory(workingDir);
            if (!string.IsNullOrEmpty(description)) link.SetDescription(description);
            link.SetIconLocation(icon ?? target, 0);
            if (appId is not null && obj is IShellPropertyStore ps)
            {
                // The same app ID as the running window, so the shortcut, the pin and the window share one taskbar button.
                var key = PKEY_AppUserModel_ID;
                ShellProps.SetString(ps, key, appId);
                ps.Commit();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            ((IPersistFile)obj).Save(lnkPath, true);
        }
        finally { Marshal.ReleaseComObject(obj); }
    }

    /// <summary>Stamps an app ID onto an existing shortcut (used to repair taskbar pins made by older versions).</summary>
    public static bool SetLinkAppId(string lnkPath, string appId)
    {
        object? obj = null;
        try
        {
            obj = new CShellLink();
            ((IPersistFile)obj).Load(lnkPath, 2 /* STGM_READWRITE */);
            if (obj is not IShellPropertyStore ps) return false;
            if (ShellProps.SetString(ps, PKEY_AppUserModel_ID, appId) != 0) return false;
            ps.Commit();
            ((IPersistFile)obj).Save(lnkPath, true);
            return true;
        }
        catch { return false; }
        finally { if (obj is not null) Marshal.ReleaseComObject(obj); }
    }

    /// <summary>
    /// Points an existing shortcut (a taskbar pin, a Start menu or desktop shortcut) at another exe, keeping its
    /// arguments (unless <paramref name="newArgs"/> is given), app ID, name and description. An icon taken from the old exe moves to the new one.
    /// </summary>
    public static bool RetargetLink(string lnkPath, string oldTarget, string newTarget, string? newArgs = null)
    {
        object? obj = null;
        try
        {
            obj = new CShellLink();
            ((IPersistFile)obj).Load(lnkPath, 2 /* STGM_READWRITE */);
            var link = (IShellLinkW)obj;
            var sb = new StringBuilder(1024);
            link.GetIconLocation(sb, sb.Capacity, out var iconIndex);
            var icon = Environment.ExpandEnvironmentVariables(sb.ToString());
            link.SetPath(newTarget);
            link.SetWorkingDirectory(Path.GetDirectoryName(newTarget) ?? "");
            if (newArgs is not null) link.SetArguments(newArgs);
            if (string.IsNullOrWhiteSpace(icon) || string.Equals(icon, oldTarget, StringComparison.OrdinalIgnoreCase)) link.SetIconLocation(newTarget, iconIndex);
            ((IPersistFile)obj).Save(lnkPath, true);
            return true;
        }
        catch { return false; }
        finally { if (obj is not null) Marshal.ReleaseComObject(obj); }
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    public static void OpenFolderAndSelect(string path)
    {
        var pidl = Native.ILCreateFromPathW(path);
        if (pidl == IntPtr.Zero)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            return;
        }
        try { Native.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0); }
        finally { Native.ILFree(pidl); }
    }
}


[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out AudioPropVariant value);
    [PreserveSig] int SetValue(ref PROPERTYKEY key, ref AudioPropVariant value);
    [PreserveSig] int Commit();
}

internal static class ShellProps
{
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref AudioPropVariant pv);

    public static int SetString(IShellPropertyStore store, PROPERTYKEY key, string value)
    {
        var pv = new AudioPropVariant { vt = 31 /* VT_LPWSTR */, p = Marshal.StringToCoTaskMemUni(value) };
        try { return store.SetValue(ref key, ref pv); }
        finally { PropVariantClear(ref pv); }
    }
}
