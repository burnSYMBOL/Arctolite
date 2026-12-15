using System.Collections.Specialized;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;

namespace Arctolite.Services;

/// <summary>
/// File actions for Arctolite Files. Copy, move and delete go through Windows' own file engine, so you get the same
/// progress window, "replace or skip" choices and Recycle Bin as File Explorer. The clipboard is the Windows
/// clipboard too: copy here and paste in File Explorer (or the other way round).
/// </summary>
public static class FileOps
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_MOVE = 1, FO_COPY = 2, FO_DELETE = 3;
    const ushort FOF_RENAMEONCOLLISION = 0x8, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOCONFIRMMKDIR = 0x200, FOF_WANTNUKEWARNING = 0x4000;

    /// <summary>Runs one shell file operation on its own thread (Windows shows progress and asks about conflicts).</summary>
    static Task<bool> Run(uint func, IReadOnlyList<string> from, string? to, ushort flags, IntPtr owner)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref _running);
        var t = new Thread(() =>
        {
            try
            {
                // No owner window on purpose: Windows would disable the owner until a long copy finishes.
                // Its progress and "replace or skip" windows still come up on their own.
                var op = new SHFILEOPSTRUCT
                {
                    hwnd = IntPtr.Zero, wFunc = func, fFlags = flags,
                    pFrom = string.Join("\0", from) + "\0", // the marshaller adds the final terminator
                    pTo = to is null ? null : to + "\0",
                };
                int r = SHFileOperation(ref op);
                if (r != 0 && r != 0x4C7 /* cancelled */) Log.Warn($"File operation {func} failed: 0x{r:X}");
                tcs.TrySetResult(r == 0 && !op.fAnyOperationsAborted);
            }
            catch (Exception ex) { Log.Warn("File operation: " + ex.Message); tcs.TrySetResult(false); }
            finally { Interlocked.Decrement(ref _running); }
        }) { IsBackground = true, Name = "Arctolite Files operation" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    static int _running;
    /// <summary>Copies, moves or deletes still in progress (quitting now would cut them off).</summary>
    public static int Running => Volatile.Read(ref _running);

    static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));

    public static bool SameFolder(string a, string b)
    {
        try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>A folder can't go inside itself.</summary>
    public static bool IsInside(string folder, string maybeChild)
    {
        try { return Norm(maybeChild).StartsWith(Norm(folder) + "\\", StringComparison.OrdinalIgnoreCase) || SameFolder(folder, maybeChild); }
        catch { return false; }
    }

    /// <summary>Copies into a folder. Copying into the same folder makes "name - Copy" like File Explorer.</summary>
    static bool ValidDest(string dest) => !string.IsNullOrWhiteSpace(dest) && Path.IsPathFullyQualified(dest) && Directory.Exists(dest);

    public static Task<bool> CopyAsync(IReadOnlyList<string> items, string destFolder, IntPtr owner)
    {
        if (!ValidDest(destFolder)) return Task.FromResult(false);
        var list = items.Where(i => !(Directory.Exists(i) && IsInside(i, destFolder))).ToList();
        if (list.Count == 0) return Task.FromResult(false);
        bool same = list.Any(i => SameFolder(Path.GetDirectoryName(i.TrimEnd('\\')) ?? "", destFolder));
        return Run(FO_COPY, list, destFolder, (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | (same ? FOF_RENAMEONCOLLISION : 0)), owner);
    }

    /// <summary>Moves into a folder (items already there, or folders into themselves, are left alone).</summary>
    public static Task<bool> MoveAsync(IReadOnlyList<string> items, string destFolder, IntPtr owner)
    {
        if (!ValidDest(destFolder)) return Task.FromResult(false);
        var list = items.Where(i => !SameFolder(Path.GetDirectoryName(i.TrimEnd('\\')) ?? "", destFolder) && !(Directory.Exists(i) && IsInside(i, destFolder))).ToList();
        if (list.Count == 0) return Task.FromResult(false);
        return Run(FO_MOVE, list, destFolder, (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR), owner);
    }

    /// <summary>To the Recycle Bin (Windows warns first if something is too big for it and would be deleted for good).</summary>
    public static Task<bool> RecycleAsync(IReadOnlyList<string> items, IntPtr owner) =>
        Run(FO_DELETE, items, null, (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING), owner);

    /// <summary>Same drive moves, another drive copies — like dragging in File Explorer.</summary>
    public static bool DefaultIsMove(IReadOnlyList<string> items, string destFolder) =>
        items.All(f => string.Equals(Path.GetPathRoot(f), Path.GetPathRoot(destFolder), StringComparison.OrdinalIgnoreCase));

    // ───────── clipboard (shared with File Explorer) ─────────

    /// <summary>Puts files on the Windows clipboard; <paramref name="cut"/> makes the paste a move.</summary>
    public static bool SetClipboard(IReadOnlyList<string> items, bool cut)
    {
        try
        {
            var data = new DataObject();
            var col = new StringCollection();
            col.AddRange(items.ToArray());
            data.SetFileDropList(col);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            Clipboard.SetDataObject(data, true);
            return true;
        }
        catch (Exception ex) { Log.Warn("Clipboard: " + ex.Message); return false; }
    }

    /// <summary>Files on the clipboard, and whether they were cut (paste moves them).</summary>
    public static (List<string> files, bool cut) GetClipboard()
    {
        var (raw, cut) = GetClipboardRaw();
        return (raw.Where(f => File.Exists(f) || Directory.Exists(f)).ToList(), cut);
    }

    /// <summary>The clipboard's file list without touching the disk.</summary>
    public static (List<string> files, bool cut) GetClipboardRaw()
    {
        try
        {
            if (!Clipboard.ContainsFileDropList()) return (new(), false);
            var files = Clipboard.GetFileDropList().Cast<string>().ToList();
            bool cut = false;
            if (Clipboard.GetData("Preferred DropEffect") is MemoryStream ms && ms.Length >= 4)
            {
                var b = new byte[4];
                ms.Position = 0;
                ms.ReadExactly(b, 0, 4);
                cut = (BitConverter.ToInt32(b, 0) & 2) != 0;
            }
            return (files, cut);
        }
        catch { return (new(), false); }
    }

    public static void ClearClipboard() { try { Clipboard.Clear(); } catch { } }

    // ───────── single-item actions ─────────

    public static bool Open(string path, out string? error)
    {
        error = null;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" }); return true; }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public static void OpenWith(string path)
    {
        try { Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}") { UseShellExecute = false }); }
        catch (Exception ex) { Log.Warn("Open with: " + ex.Message); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHELLEXECUTEINFO
    {
        public int cbSize; public uint fMask; public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpVerb;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpParameters;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpDirectory;
        public int nShow; public IntPtr hInstApp, lpIDList;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpClass;
        public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);

    /// <summary>Windows' Properties window for a file, folder or drive.</summary>
    public static void Properties(string path, IntPtr owner)
    {
        try
        {
            var info = new SHELLEXECUTEINFO { cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0x0C /* SEE_MASK_INVOKEIDLIST */, hwnd = owner, lpVerb = "properties", lpFile = path, nShow = 1 };
            ShellExecuteEx(ref info);
        }
        catch (Exception ex) { Log.Warn("Properties: " + ex.Message); }
    }

    static readonly char[] Bad = Path.GetInvalidFileNameChars();

    public static string? ValidateName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "Type a name.";
        if (name.IndexOfAny(Bad) >= 0) return "A name can't contain any of these: \\ / : * ? \" < > |";
        if (name is "." or ".." || name.EndsWith('.')) return "That name isn't allowed.";
        return null;
    }

    /// <summary>Renames a file or folder. Returns the new path, or null with an error.</summary>
    public static string? Rename(string path, string newName, out string? error)
    {
        error = ValidateName(newName);
        if (error is not null) return null;
        try
        {
            var dir = Path.GetDirectoryName(path.TrimEnd('\\'))!;
            var dest = Path.Combine(dir, newName.Trim());
            if (string.Equals(dest, path, StringComparison.Ordinal)) return path;
            bool caseOnly = string.Equals(dest, path, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(dest) || Directory.Exists(dest))) { error = "Something with that name is already here."; return null; }
            if (Directory.Exists(path))
            {
                if (caseOnly) { var tmp = path + ".lg-rename"; Directory.Move(path, tmp); Directory.Move(tmp, dest); }
                else Directory.Move(path, dest);
            }
            else File.Move(path, dest);
            return dest;
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    public static string UniqueName(string folder, string name)
    {
        var baseName = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (int i = 2; File.Exists(Path.Combine(folder, candidate)) || Directory.Exists(Path.Combine(folder, candidate)); i++)
            candidate = $"{baseName} ({i}){ext}";
        return candidate;
    }

    public static string? NewFolder(string parent, out string? error)
    {
        error = null;
        try
        {
            var path = Path.Combine(parent, UniqueName(parent, "New folder"));
            Directory.CreateDirectory(path);
            return path;
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    /// <summary>Puts the items into a new .zip next to them.</summary>
    public static Task<string?> ZipAsync(IReadOnlyList<string> items) => Task.Run(() =>
    {
        try
        {
            var folder = Path.GetDirectoryName(items[0].TrimEnd('\\'))!;
            var name = items.Count == 1 ? Path.GetFileNameWithoutExtension(items[0].TrimEnd('\\')) + ".zip" : "Archive.zip";
            var zip = Path.Combine(folder, UniqueName(folder, name));
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            foreach (var item in items)
            {
                if (File.Exists(item)) archive.CreateEntryFromFile(item, Path.GetFileName(item), CompressionLevel.Optimal);
                else if (Directory.Exists(item))
                {
                    var root = Path.GetDirectoryName(item.TrimEnd('\\'))!;
                    foreach (var f in Directory.EnumerateFiles(item, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                        archive.CreateEntryFromFile(f, Path.GetRelativePath(root, f), CompressionLevel.Optimal);
                }
            }
            return zip;
        }
        catch (Exception ex) { Log.Warn("Zip: " + ex.Message); return null; }
    });

    /// <summary>Extracts a .zip into a folder of the same name beside it.</summary>
    public static Task<string?> UnzipAsync(string zip) => Task.Run(() =>
    {
        try
        {
            var folder = Path.GetDirectoryName(zip)!;
            var dest = Path.Combine(folder, UniqueName(folder, Path.GetFileNameWithoutExtension(zip)));
            ZipFile.ExtractToDirectory(zip, dest);
            return dest;
        }
        catch (Exception ex) { Log.Warn("Unzip: " + ex.Message); return null; }
    });

    // ───────── after a copy or move: tags, folder sizes, undo ─────────

    /// <summary>
    /// Call after copying or moving <paramref name="items"/> into <paramref name="destFolder"/> (even when it was
    /// cancelled part way). Works out what actually went where (an item is "moved" when it's gone from where it was and
    /// is in the folder now), carries colour tags over, forgets stale folder sizes, and, for a move, offers it to undo.
    /// </summary>
    public static List<(string from, string to)> AfterTransfer(IReadOnlyList<string> items, string destFolder, bool move)
    {
        var pairs = new List<(string from, string to)>();
        foreach (var item in items)
        {
            try
            {
                var from = item.TrimEnd('\\');
                var to = Path.Combine(destFolder, Path.GetFileName(from));
                if (SameFolder(from, to) || !(File.Exists(to) || Directory.Exists(to))) continue;
                if (move && (File.Exists(from) || Directory.Exists(from))) continue;
                pairs.Add((from, to));
                FolderSizes.Forget(Path.GetDirectoryName(from) ?? "");
            }
            catch { }
        }
        FolderSizes.Forget(destFolder);
        if (pairs.Count == 0) return pairs;
        if (move)
        {
            FileTags.Moved(pairs);
            FileUndo.Push(new FileUndo.Entry($"Move {Count(pairs.Count)}", FileUndo.Kind.Move, pairs));
        }
        else FileTags.Copied(pairs);
        return pairs;
    }

    static string Count(int n) => n == 1 ? "1 item" : $"{n} items";

    // ───────── Recycle Bin: put things back ─────────

    /// <summary>
    /// Restores items from the Recycle Bin to where they were (the newest deleted copy of each). Uses the Recycle Bin's
    /// own "Restore" through the shell; if that doesn't bring a file back, the recycled file is moved back by hand.
    /// Returns how many came back.
    /// </summary>
    public static Task<int> RestoreFromRecycleBinAsync(IReadOnlyList<string> originals)
    {
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            int restored = 0;
            try
            {
                static object? Call(object o, string name, params object?[] a) => o.GetType().InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, null, o, a);
                static object? Get(object o, string name) => o.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, o, null);
                var shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType is null) { tcs.TrySetResult(0); return; }
                var shell = Activator.CreateInstance(shellType)!;
                var bin = Call(shell, "NameSpace", 10)!; // ssfBITBUCKET
                var items = Call(bin, "Items")!;
                int count = Convert.ToInt32(Get(items, "Count"));
                var found = new Dictionary<string, (object item, DateTime when, string recycled)>(StringComparer.OrdinalIgnoreCase);
                var wanted = originals.Select(o => o.TrimEnd('\\')).ToList();
                for (int i = 0; i < count; i++)
                {
                    var item = Call(items, "Item", i);
                    if (item is null) continue;
                    var from = (Call(item, "ExtendedProperty", "System.Recycle.DeletedFrom") as string ?? "").TrimEnd('\\');
                    var name = Get(item, "Name") as string ?? "";
                    var when = Call(item, "ExtendedProperty", "System.Recycle.DateDeleted") is DateTime d ? d : DateTime.MinValue;
                    var recycled = Get(item, "Path") as string ?? "";
                    foreach (var w in wanted)
                    {
                        if (!string.Equals(Path.GetDirectoryName(w)?.TrimEnd('\\'), from, StringComparison.OrdinalIgnoreCase)) continue;
                        var fileName = Path.GetFileName(w);
                        // The shown name can be missing its extension (File Explorer's "hide extensions").
                        bool sameName = string.Equals(fileName, name, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(Path.GetFileNameWithoutExtension(fileName), name, StringComparison.OrdinalIgnoreCase) && string.Equals(Path.GetExtension(recycled), Path.GetExtension(fileName), StringComparison.OrdinalIgnoreCase);
                        if (sameName && (!found.TryGetValue(w, out var prev) || when > prev.when)) found[w] = (item, when, recycled);
                    }
                }
                foreach (var (orig, (item, _, recycled)) in found)
                {
                    if (File.Exists(orig) || Directory.Exists(orig)) continue; // something's already there: leave it
                    try { Call(item, "InvokeVerb", "undelete"); } catch (Exception ex) { Log.Info("Restore: " + ex.Message); }
                    if (!File.Exists(orig) && !Directory.Exists(orig) && recycled.Length > 0)
                    {
                        try
                        {
                            if (Directory.Exists(recycled)) Directory.Move(recycled, orig); else if (File.Exists(recycled)) File.Move(recycled, orig);
                            var info = Path.Combine(Path.GetDirectoryName(recycled) ?? "", "$I" + Path.GetFileName(recycled)[2..]);
                            if (File.Exists(info)) File.Delete(info);
                        }
                        catch (Exception ex) { Log.Info("Restore by hand: " + ex.Message); }
                    }
                    if (File.Exists(orig) || Directory.Exists(orig)) restored++;
                }
            }
            catch (Exception ex) { Log.Warn("Restore from Recycle Bin: " + ex.Message); }
            tcs.TrySetResult(restored);
        }) { IsBackground = true, Name = "Arctolite Files restore" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    // ───────── terminal ─────────

    /// <summary>Opens a terminal in a folder: Windows Terminal if it's installed, else PowerShell, else Command Prompt.</summary>
    public static bool OpenTerminal(string folder, out string? error)
    {
        error = null;
        // "C:\" would end in an escaped quote on a command line: "C:\." is the same folder.
        var arg = folder.EndsWith('\\') ? folder + "." : folder;
        try
        {
            var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
            if (File.Exists(wt))
            {
                Process.Start(new ProcessStartInfo(wt, $"-d \"{arg}\"") { UseShellExecute = false, WorkingDirectory = folder });
                return true;
            }
        }
        catch (Exception ex) { Log.Info("Windows Terminal: " + ex.Message); }
        foreach (var exe in new[] { Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"), Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\cmd.exe") })
        {
            try
            {
                if (!File.Exists(exe)) continue;
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder });
                return true;
            }
            catch (Exception ex) { error = ex.Message; }
        }
        error ??= "No terminal was found.";
        return false;
    }

    public static string Size(long bytes)
    {
        string[] u = { "bytes", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} bytes" : $"{v:0.#} {u[i]}";
    }
}
