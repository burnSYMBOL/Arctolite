using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Arctolite.Services;

public enum SearchSource { Everything, WindowsSearch, Folder }

public sealed record SearchHit(string Path, bool IsFolder, long Size, DateTime Modified);

/// <summary>
/// Fast search for Arctolite Files, best first:
/// 1. Everything (voidtools), when it's running: instant results from its own index. If Everything's SDK library
///    (Everything64.dll / EverythingARM64.dll / Everything32.dll) sits next to Everything.exe it's loaded with
///    <see cref="NativeLibrary.TryLoad(string, out IntPtr)"/> and called directly; otherwise Arctolite talks to
///    Everything the same way that library does — its WM_COPYDATA "query 2" messages — so nothing extra has to be
///    installed.
/// 2. The Windows Search index (the OLE DB provider Search.CollatorDSO, reached through ADO, which is part of Windows),
///    scoped to the folder you're in. A folder that isn't indexed finds nothing here, so no results falls through to 3.
/// 3. Looking through the folder itself (the caller's own walk).
/// </summary>
public static class FileSearch
{
    public static string Name(SearchSource s) => s switch { SearchSource.Everything => "Everything", SearchSource.WindowsSearch => "Windows Search", _ => "This folder" };

    /// <summary>
    /// Searches with Everything and then Windows Search. Null when neither could answer (or neither found anything),
    /// so the caller looks through the folder itself. <paramref name="scope"/> null = the whole PC.
    /// </summary>
    public static async Task<(List<SearchHit> hits, SearchSource source)?> IndexedAsync(string text, string? scope, bool everything, bool windowsSearch, int max, CancellationToken ct)
    {
        if (everything)
        {
            try
            {
                var hits = await Task.Run(() => Everything.Query(text, scope, max, ct), ct);
                // Nothing found can also mean Everything doesn't index this place (a network share): try the others.
                if (hits is { Count: > 0 }) return (hits, SearchSource.Everything);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Info("Everything search: " + ex.Message); }
        }
        if (windowsSearch)
        {
            try
            {
                var hits = await Task.Run(() => WindowsIndex.Query(text, scope, max, ct), ct);
                if (hits is { Count: > 0 }) return (hits, SearchSource.WindowsSearch);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Info("Windows Search: " + ex.Message); }
        }
        return null;
    }

    /// <summary>Is Everything running (for the search box's hint)?</summary>
    public static bool EverythingRunning => Everything.FindWindowHandle() != IntPtr.Zero;

    static DateTime FromFileTime(long ft)
    {
        try { return ft > 0 ? DateTime.FromFileTime(ft) : DateTime.MinValue; } catch { return DateTime.MinValue; }
    }

    // ───────── Everything ─────────

    static class Everything
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam, ref COPYDATASTRUCT lParam, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int msg, int action, IntPtr info);

        [StructLayout(LayoutKind.Sequential)]
        struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        const int WM_COPYDATA = 0x004A, SMTO_ABORTIFHUNG = 0x2, COPYDATA_QUERY2W = 18;
        const uint REQUEST_FULL_PATH = 0x4, REQUEST_SIZE = 0x10, REQUEST_DATE_MODIFIED = 0x40, IPC_FOLDER = 0x1, SORT_NAME = 1;

        public static IntPtr FindWindowHandle()
        {
            var h = FindWindow("EVERYTHING_TASKBAR_NOTIFICATION", null);
            return h != IntPtr.Zero ? h : FindWindow("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)", null);
        }

        /// <summary>Everything's search text: in a folder, a quoted path term (any term with a backslash matches the full path) narrows it to that folder.</summary>
        static string Query(string text, string? scope)
        {
            if (scope is null) return text;
            var folder = scope.EndsWith('\\') ? scope : scope + "\\";
            return $"\"{folder}\" {text}";
        }

        public static List<SearchHit>? Query(string text, string? scope, int max, CancellationToken ct)
        {
            var hwnd = FindWindowHandle();
            if (hwnd == IntPtr.Zero) return null;
            var q = Query(text, scope);
            return Sdk.TryQuery(q, max) ?? Ipc(hwnd, q, max, ct);
        }

        // The reply window: a message-only window on a thread of its own, so Everything's answer can arrive any time.
        static Dispatcher? _thread;
        static HwndSource? _reply;
        static readonly object Gate = new();
        static int _nextId = 0x41520000;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource<List<SearchHit>?>> Pending = new();

        static void EnsureReplyWindow()
        {
            lock (Gate)
            {
                if (_thread is not null) return;
                using var ready = new ManualResetEventSlim();
                var t = new Thread(() =>
                {
                    try
                    {
                        _reply = new HwndSource(new HwndSourceParameters("Arctolite Everything reply") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
                        _reply.AddHook(Hook);
                        try { ChangeWindowMessageFilterEx(_reply.Handle, WM_COPYDATA, 1, IntPtr.Zero); } catch { }
                    }
                    catch (Exception ex) { Log.Info("Everything reply window: " + ex.Message); }
                    _thread = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                }) { IsBackground = true, Name = "Arctolite Everything" };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                ready.Wait(3000);
            }
        }

        static List<SearchHit>? Ipc(IntPtr everything, string search, int max, CancellationToken ct)
        {
            EnsureReplyWindow();
            if (_thread is null || _reply is null) return null;
            int id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<List<SearchHit>?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[id] = tcs;
            try
            {
                _thread.Invoke(() =>
                {
                    // EVERYTHING_IPC_QUERY2: seven DWORDs, then the search text (UTF-16, null-terminated).
                    var chars = (search + "\0").ToCharArray();
                    int size = 7 * 4 + chars.Length * 2;
                    var mem = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(mem, 0, unchecked((int)(long)_reply.Handle));
                        Marshal.WriteInt32(mem, 4, id);
                        Marshal.WriteInt32(mem, 8, 0);       // search flags: none (case-insensitive, words anywhere)
                        Marshal.WriteInt32(mem, 12, 0);      // offset
                        Marshal.WriteInt32(mem, 16, max);
                        Marshal.WriteInt32(mem, 20, (int)(REQUEST_FULL_PATH | REQUEST_SIZE | REQUEST_DATE_MODIFIED));
                        Marshal.WriteInt32(mem, 24, (int)SORT_NAME);
                        Marshal.Copy(chars, 0, mem + 28, chars.Length);
                        var cds = new COPYDATASTRUCT { dwData = new IntPtr(COPYDATA_QUERY2W), cbData = size, lpData = mem };
                        var ok = SendMessageTimeout(everything, WM_COPYDATA, _reply.Handle, ref cds, SMTO_ABORTIFHUNG, 3000, out var result);
                        if (ok == IntPtr.Zero || result == IntPtr.Zero) tcs.TrySetResult(null);
                    }
                    finally { Marshal.FreeHGlobal(mem); }
                });
                if (!tcs.Task.Wait(6000, ct)) return null;
                return tcs.Task.Result;
            }
            finally { Pending.TryRemove(id, out _); }
        }

        static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_COPYDATA) return IntPtr.Zero;
            try
            {
                var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                int id = (int)(long)cds.dwData;
                if (!Pending.TryGetValue(id, out var tcs)) return IntPtr.Zero;
                handled = true;
                // The data is only valid during this message: copy it out first.
                var bytes = new byte[Math.Max(0, cds.cbData)];
                if (bytes.Length > 0) Marshal.Copy(cds.lpData, bytes, 0, bytes.Length);
                tcs.TrySetResult(ParseList2(bytes));
                return new IntPtr(1);
            }
            catch (Exception ex) { Log.Info("Everything reply: " + ex.Message); return IntPtr.Zero; }
        }

        /// <summary>
        /// EVERYTHING_IPC_LIST2: totitems, numitems, offset, request_flags, sort_type, then numitems × (flags,
        /// data_offset). Each item's data holds the requested fields in flag order: strings are a DWORD length then
        /// the characters and a null; sizes and dates are 8 bytes.
        /// </summary>
        static List<SearchHit> ParseList2(byte[] b)
        {
            var hits = new List<SearchHit>();
            if (b.Length < 20) return hits;
            int num = BitConverter.ToInt32(b, 4);
            uint flags = BitConverter.ToUInt32(b, 12);
            for (int i = 0; i < num; i++)
            {
                int itemAt = 20 + i * 8;
                if (itemAt + 8 > b.Length) break;
                uint itemFlags = BitConverter.ToUInt32(b, itemAt);
                int p = BitConverter.ToInt32(b, itemAt + 4);
                string? full = null;
                long size = 0, mod = 0;
                try
                {
                    string Str() { int len = BitConverter.ToInt32(b, p); var s = System.Text.Encoding.Unicode.GetString(b, p + 4, len * 2); p += 4 + (len + 1) * 2; return s; }
                    if ((flags & 0x1) != 0) Str();                  // name
                    if ((flags & 0x2) != 0) Str();                  // path
                    if ((flags & 0x4) != 0) full = Str();           // full path and name
                    if ((flags & 0x8) != 0) Str();                  // extension
                    if ((flags & 0x10) != 0) { size = BitConverter.ToInt64(b, p); p += 8; }
                    if ((flags & 0x20) != 0) p += 8;                // date created
                    if ((flags & 0x40) != 0) { mod = BitConverter.ToInt64(b, p); p += 8; }
                }
                catch (ArgumentException) { break; }
                if (full is null) continue;
                bool folder = (itemFlags & IPC_FOLDER) != 0;
                hits.Add(new SearchHit(full, folder, folder || size < 0 ? 0 : size, FromFileTime(mod)));
            }
            return hits;
        }

        /// <summary>Everything's SDK library, when it's been put next to Everything.exe.</summary>
        static class Sdk
        {
            [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)] delegate void SetSearchW(string s);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetUInt(uint v);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool QueryW(bool wait);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint GetUInt();
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool IndexBool(uint i);
            [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)] delegate uint FullPath(uint i, [Out] char[] buf, uint size);
            [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool IndexLong(uint i, out long v);

            static bool _tried;
            static SetSearchW? _setSearch;
            static SetUInt? _setMax, _setFlags, _setSort;
            static QueryW? _query;
            static GetUInt? _count;
            static IndexBool? _isFolder;
            static FullPath? _fullPath;
            static IndexLong? _size, _date;
            static readonly object SdkGate = new();

            static IEnumerable<string> Places()
            {
                var names = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.Arm64 => new[] { "EverythingARM64.dll" },
                    Architecture.X86 => new[] { "Everything32.dll" },
                    _ => new[] { "Everything64.dll" },
                };
                var dirs = new List<string>();
                foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                    if (!string.IsNullOrEmpty(pf)) { dirs.Add(Path.Combine(pf, "Everything")); dirs.Add(Path.Combine(pf, "Everything 1.5a")); }
                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName("Everything"))
                        using (p) { try { if (Path.GetDirectoryName(p.MainModule?.FileName) is { } d) dirs.Insert(0, d); } catch { } }
                }
                catch { }
                foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
                    foreach (var n in names) yield return Path.Combine(d, n);
            }

            static bool Load()
            {
                if (_tried) return _query is not null;
                _tried = true;
                foreach (var file in Places())
                {
                    if (!File.Exists(file) || !NativeLibrary.TryLoad(file, out var lib)) continue;
                    T? F<T>(string name) where T : Delegate => NativeLibrary.TryGetExport(lib, name, out var p) ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
                    _setSearch = F<SetSearchW>("Everything_SetSearchW");
                    _setMax = F<SetUInt>("Everything_SetMax");
                    _setFlags = F<SetUInt>("Everything_SetRequestFlags");
                    _setSort = F<SetUInt>("Everything_SetSort");
                    _query = F<QueryW>("Everything_QueryW");
                    _count = F<GetUInt>("Everything_GetNumResults");
                    _isFolder = F<IndexBool>("Everything_IsFolderResult");
                    _fullPath = F<FullPath>("Everything_GetResultFullPathNameW");
                    _size = F<IndexLong>("Everything_GetResultSize");
                    _date = F<IndexLong>("Everything_GetResultDateModified");
                    if (_setSearch is not null && _query is not null && _count is not null && _fullPath is not null) { Log.Info("Everything SDK: " + file); return true; }
                    _query = null;
                }
                return false;
            }

            /// <summary>Null when the library isn't there or the query failed (the IPC route is tried next).</summary>
            public static List<SearchHit>? TryQuery(string search, int max)
            {
                lock (SdkGate)
                {
                    if (!Load()) return null;
                    try
                    {
                        _setSearch!(search);
                        _setMax?.Invoke((uint)max);
                        _setFlags?.Invoke(REQUEST_FULL_PATH | REQUEST_SIZE | REQUEST_DATE_MODIFIED);
                        _setSort?.Invoke(SORT_NAME);
                        if (!_query!(true)) return null;
                        uint n = Math.Min(_count!(), (uint)max);
                        var hits = new List<SearchHit>((int)n);
                        var buf = new char[32768];
                        for (uint i = 0; i < n; i++)
                        {
                            uint len = _fullPath!(i, buf, (uint)buf.Length);
                            if (len == 0) continue;
                            bool folder = _isFolder?.Invoke(i) ?? false;
                            long size = 0, ft = 0;
                            if (!folder) _size?.Invoke(i, out size);
                            _date?.Invoke(i, out ft);
                            hits.Add(new SearchHit(new string(buf, 0, (int)Math.Min(len, (uint)buf.Length)), folder, Math.Max(0, size), FromFileTime(ft)));
                        }
                        return hits;
                    }
                    catch (Exception ex) { Log.Info("Everything SDK: " + ex.Message); return null; }
                }
            }
        }
    }

    // ───────── Windows Search ─────────

    static class WindowsIndex
    {
        static object? Call(object target, string name, params object?[] args) => target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
        static object? Prop(object target, string name, params object?[] args) => target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, args);

        /// <summary>Text for a LIKE pattern: quotes doubled, and %, _ and [ taken literally.</summary>
        static string Like(string s) => s.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

        public static List<SearchHit> Query(string text, string? scope, int max, CancellationToken ct)
        {
            var hits = new List<SearchHit>();
            var connType = Type.GetTypeFromProgID("ADODB.Connection");
            var rsType = Type.GetTypeFromProgID("ADODB.Recordset");
            if (connType is null || rsType is null) return hits;
            object? conn = null, rs = null;
            try
            {
                conn = Activator.CreateInstance(connType)!;
                Call(conn, "Open", "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';", "", "", -1);
                var where = $"System.FileName LIKE '%{Like(text)}%'";
                if (scope is not null) where += $" AND SCOPE='file:{scope.Replace("'", "''")}'";
                var sql = $"SELECT TOP {max} System.ItemPathDisplay, System.ItemType, System.Size, System.DateModified FROM SystemIndex WHERE {where} ORDER BY System.FileName";
                rs = Activator.CreateInstance(rsType)!;
                Call(rs, "Open", sql, conn, 0 /* forward only */, 1 /* read only */, -1);
                var fields = Prop(rs, "Fields")!;
                while (!(bool)Prop(rs, "EOF")!)
                {
                    ct.ThrowIfCancellationRequested();
                    object? V(int i) { var f = Prop(fields, "Item", i); return f is null ? null : Prop(f, "Value"); }
                    if (V(0) is string path && path.Length > 0)
                    {
                        bool folder = V(1) is string type && type.Equals("Directory", StringComparison.OrdinalIgnoreCase);
                        long size = V(2) switch { long l => l, ulong u => (long)u, decimal d => (long)d, int i => i, double d => (long)d, _ => 0 };
                        var mod = V(3) is DateTime dt ? dt.ToLocalTime() : DateTime.MinValue;
                        hits.Add(new SearchHit(path, folder, folder ? 0 : size, mod));
                    }
                    Call(rs, "MoveNext");
                }
            }
            finally
            {
                try { if (rs is not null) { Call(rs, "Close"); Marshal.FinalReleaseComObject(rs); } } catch { }
                try { if (conn is not null) { Call(conn, "Close"); Marshal.FinalReleaseComObject(conn); } } catch { }
            }
            return hits;
        }
    }
}
