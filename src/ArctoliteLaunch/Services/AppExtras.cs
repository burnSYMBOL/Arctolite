using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Models;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>A recent document for an app.</summary>
public sealed record RecentFile(string Name, string Path);

/// <summary>A quick action for an app (e.g. "New private window"): run <see cref="Exe"/> with <see cref="Args"/>.</summary>
public sealed record AppAction(string Title, string Exe, string? Args, bool Private = false);

/// <summary>
/// Recent files and quick actions for app menus.
/// Recent files come from Windows' own per-app recent lists (the ones jump lists show) when the app has an app id,
/// otherwise from the Recent Items folder, matched by which app opens each file type. Nothing leaves the PC.
/// </summary>
public static class AppExtras
{
    // ───────── Windows' per-app recent list ─────────

    [ComImport, Guid("3c594f9f-9f30-47a1-979a-c9e83d3d0a06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationDocumentLists
    {
        [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        [PreserveSig] int GetList(int listType, uint itemsDesired, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    }

    [ComImport, Guid("86bec222-30f2-47e0-9f25-60d11cd75c28")] class CApplicationDocumentLists { }

    [ComImport, Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IObjectArray
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(uint flags, int str, string assoc, string? extra, StringBuilder? outStr, ref uint outLen);

    static readonly Dictionary<string, (DateTime at, List<RecentFile> files)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object CacheGate = new();

    /// <summary>
    /// Recent files without blocking the UI: runs on a short-lived STA thread (the shell lists need one), waits up to
    /// <paramref name="wait"/>, and otherwise returns what's cached (the result is cached for next time).
    /// </summary>
    public static async Task<List<RecentFile>> RecentFilesAsync(AppEntry app, int max, TimeSpan wait)
    {
        lock (CacheGate)
            if (Cache.TryGetValue(app.Id, out var c) && DateTime.UtcNow - c.at < TimeSpan.FromSeconds(30)) return c.files;
        var tcs = new TaskCompletionSource<List<RecentFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var copy = app.Clone();
        var t = new Thread(() =>
        {
            List<RecentFile> files;
            try { files = RecentFiles(copy, max); } catch { files = new(); }
            lock (CacheGate) Cache[copy.Id] = (DateTime.UtcNow, files);
            tcs.TrySetResult(files);
        }) { IsBackground = true, Name = $"{Brand.Name} recent files" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        var done = await Task.WhenAny(tcs.Task, Task.Delay(wait));
        if (done == tcs.Task) return tcs.Task.Result;
        lock (CacheGate) return Cache.TryGetValue(app.Id, out var old) ? old.files : new List<RecentFile>();
    }

    /// <summary>Only local fixed drives: a missing network share or unplugged drive must never stall a menu.</summary>
    static bool IsLocal(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            var root = Path.GetPathRoot(path);
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch { return false; }
    }

    public static List<RecentFile> RecentFiles(AppEntry app, int max = 5)
    {
        var result = new List<RecentFile>();
        try
        {
            if (AppId(app) is { } aumid) result.AddRange(FromJumpList(aumid, max));
            if (result.Count < max && app.ExecutablePath is { } exe) result.AddRange(FromRecentFolder(exe, max * 3));
        }
        catch (Exception ex) { Log.Warn("Recent files: " + ex.Message); }
        return result.Where(r => IsLocal(r.Path) && File.Exists(r.Path)).DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase).Take(max).ToList();
    }

    /// <summary>Apps-folder entries whose parsing name is an app id (not a file path) can be asked directly.</summary>
    static string? AppId(AppEntry app) =>
        app.Kind == EntryKind.ShellApp && !app.Target.Contains('\\') && !app.Target.Contains('/') ? app.Target : null;

    static IEnumerable<RecentFile> FromJumpList(string aumid, int max)
    {
        var list = new List<RecentFile>();
        object? obj = null, arr = null;
        try
        {
            obj = new CApplicationDocumentLists();
            var adl = (IApplicationDocumentLists)obj;
            if (adl.SetAppID(aumid) != 0) return list;
            var iidArray = typeof(IObjectArray).GUID;
            if (adl.GetList(0 /* ADLT_RECENT */, (uint)max, ref iidArray, out arr) != 0 || arr is not IObjectArray items) return list;
            items.GetCount(out var n);
            var iidItem = typeof(IShellItem).GUID;
            for (uint i = 0; i < n && list.Count < max; i++)
            {
                if (items.GetAt(i, ref iidItem, out var o) != 0 || o is not IShellItem si) continue;
                try
                {
                    var path = Shell.DisplayName(si, SIGDN.FILESYSPATH);
                    var name = Shell.DisplayName(si, SIGDN.NORMALDISPLAY) ?? (path is null ? null : Path.GetFileName(path));
                    if (path is not null && name is not null) list.Add(new RecentFile(name, path));
                }
                finally { Marshal.ReleaseComObject(si); }
            }
        }
        catch (Exception ex) { Log.Info("Jump list unavailable for " + aumid + ": " + ex.Message); }
        finally
        {
            if (arr is not null && Marshal.IsComObject(arr)) Marshal.ReleaseComObject(arr);
            if (obj is not null) Marshal.ReleaseComObject(obj);
        }
        return list;
    }

    /// <summary>Recent Items shortcuts are named after the file ("Report.docx.lnk"), so the type is known without opening them.</summary>
    static IEnumerable<RecentFile> FromRecentFolder(string exe, int scanForMatches)
    {
        var list = new List<RecentFile>();
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(dir)) return list;
        var handlers = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var files = new DirectoryInfo(dir).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(300);
        foreach (var f in files)
        {
            var inner = Path.GetFileNameWithoutExtension(f.Name); // "Report.docx"
            var ext = Path.GetExtension(inner);
            if (string.IsNullOrEmpty(ext) || ext.Length > 8) continue;
            if (!handlers.TryGetValue(ext, out var mine)) handlers[ext] = mine = string.Equals(Handler(ext), exe, StringComparison.OrdinalIgnoreCase);
            if (!mine) continue;
            var target = Shell.ReadLink(f.FullName)?.Target;
            if (target is null || !IsLocal(target) || !File.Exists(target)) continue;
            list.Add(new RecentFile(Path.GetFileName(target), target));
            if (list.Count >= scanForMatches) break;
        }
        return list;
    }

    static string? Handler(string ext)
    {
        try
        {
            uint len = 1024;
            var sb = new StringBuilder((int)len);
            // ASSOCF_INIT_IGNOREUNKNOWN (0x400), ASSOCSTR_EXECUTABLE (2)
            return AssocQueryString(0x400, 2, ext, "open", sb, ref len) == 0 ? sb.ToString() : null;
        }
        catch { return null; }
    }

    // ───────── quick actions ─────────

    public static List<AppAction> Actions(AppEntry app, string displayName)
    {
        var list = new List<AppAction>();
        var exe = app.ExecutablePath;
        var file = exe is null ? "" : Path.GetFileName(exe).ToLowerInvariant();
        string name = displayName.ToLowerInvariant();
        void Browser(string privateFlag, string privateTitle)
        {
            list.Add(new AppAction("New window", exe!, "--new-window"));
            list.Add(new AppAction(privateTitle, exe!, privateFlag, Private: true));
        }
        switch (file)
        {
            case "msedge.exe": Browser("--inprivate", "New InPrivate window"); break;
            case "chrome.exe" or "brave.exe" or "vivaldi.exe" or "chromium.exe": Browser("--incognito", "New incognito window"); break;
            case "firefox.exe":
                list.Add(new AppAction("New window", exe!, "-new-window"));
                list.Add(new AppAction("New private window", exe!, "-private-window", Private: true));
                break;
            case "code.exe" or "cursor.exe": list.Add(new AppAction("New window", exe!, "--new-window")); break;
        }
        if (list.Count == 0 && (name == "file explorer" || app.Target.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase)))
        {
            var explorer = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\explorer.exe");
            foreach (var (title, folder) in new[]
            {
                ("Downloads", KnownFolder("374DE290-123F-4565-9164-39C4925E467B")),
                ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            })
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) list.Add(new AppAction(title, explorer, $"\"{folder}\""));
        }
        if (list.Count == 0 && name.Contains("terminal") && app.Kind == EntryKind.ShellApp)
        {
            var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
            if (File.Exists(wt)) list.Add(new AppAction("New window", wt, "-w new"));
        }
        return list;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    static string? KnownFolder(string guid)
    {
        var id = new Guid(guid);
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}
