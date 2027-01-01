using System.Diagnostics;
using System.Globalization;

namespace Arctolite.Core.Apps.AI;

/// <summary>Why llama-server didn't start (from its exit code, its log or the Win32 error of Process.Start).</summary>
public enum LlamaStartProblem
{
    /// <summary>Exited for a reason we don't recognise.</summary>
    Other,
    /// <summary>0xC0000022 / ERROR_ACCESS_DENIED: Windows or an antivirus refused to open or run the exe or one of its DLLs.</summary>
    AccessDenied,
    /// <summary>A file is still locked (sharing violation), typically by an antivirus scanning it right after unpacking.</summary>
    FileLocked,
    /// <summary>Smart App Control, WDAC/AppLocker or a group policy blocked the unsigned binaries.</summary>
    BlockedByPolicy,
    /// <summary>The antivirus flagged a file (ERROR_VIRUS_INFECTED / STATUS_VIRUS_INFECTED).</summary>
    Quarantined,
    /// <summary>A DLL (or a function in it) is missing: a file was removed or is from another build.</summary>
    DllMissing,
    /// <summary>A DLL's start-up code failed (0xC0000142): often an antivirus hook or a half-written file.</summary>
    DllInitFailed,
    /// <summary>A damaged file or one for another processor (0xC000007B, ERROR_BAD_EXE_FORMAT).</summary>
    BadImage,
    /// <summary>The processor lacks an instruction the build uses.</summary>
    UnsupportedProcessor,
    /// <summary>Not enough memory for the model.</summary>
    OutOfMemory,
    /// <summary>llama-server ran but couldn't read the model file.</summary>
    ModelLoadFailed,
    /// <summary>It crashed (access violation, stack overrun…).</summary>
    Crashed,
    /// <summary>A DLL is missing and Microsoft's Visual C++ runtime (msvcp140/vcruntime140) isn't in System32: llama.cpp's zip doesn't ship it.</summary>
    VcRuntimeMissing,
}

/// <summary>
/// Turns a failed llama-server start into something actionable: classifies Windows NTSTATUS exit codes (a process
/// that couldn't even initialise exits with one, e.g. -1073741790 = 0xC0000022 STATUS_ACCESS_DENIED when an
/// antivirus holds or blocks a freshly unpacked DLL), decides whether a retry or a fresh unpack can help, and words a
/// friendly message. Pure logic, tested in LlamaStartupTests.
/// </summary>
public static class LlamaStartup
{
    public const int StatusAccessViolation = unchecked((int)0xC0000005);
    public const int StatusNoMemory = unchecked((int)0xC0000017);
    public const int StatusIllegalInstruction = unchecked((int)0xC000001D);
    public const int StatusAccessDenied = unchecked((int)0xC0000022);
    public const int StatusSharingViolation = unchecked((int)0xC0000043);
    public const int StatusInvalidImageFormat = unchecked((int)0xC000007B);
    public const int StatusDllNotFound = unchecked((int)0xC0000135);
    public const int StatusOrdinalNotFound = unchecked((int)0xC0000138);
    public const int StatusEntryPointNotFound = unchecked((int)0xC0000139);
    public const int StatusDllInitFailed = unchecked((int)0xC0000142);
    public const int StatusStackBufferOverrun = unchecked((int)0xC0000409);
    public const int StatusInvalidImageHash = unchecked((int)0xC0000428);
    public const int StatusVirusInfected = unchecked((int)0xC0000906);

    /// <summary>Optional diagnostics sink (the app points it at its local log file). Never required.</summary>
    public static Action<string>? Log { get; set; }

    internal static void Note(string message)
    {
        try { Log?.Invoke(message); } catch (Exception) { /* logging never breaks a start */ }
        Debug.WriteLine(message);
    }

    /// <summary>"0xC0000022" for an exit code.</summary>
    public static string Hex(int code) => "0x" + ((uint)code).ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>Classifies a process exit code (with its log for the non-NTSTATUS exits).</summary>
    public static LlamaStartProblem Classify(int exitCode, string? log)
    {
        switch (exitCode)
        {
            case StatusAccessDenied: return LlamaStartProblem.AccessDenied;
            case StatusSharingViolation: return LlamaStartProblem.FileLocked;
            case StatusInvalidImageHash: return LlamaStartProblem.BlockedByPolicy;
            case StatusVirusInfected: return LlamaStartProblem.Quarantined;
            case StatusDllNotFound or StatusOrdinalNotFound or StatusEntryPointNotFound: return LlamaStartProblem.DllMissing;
            case StatusDllInitFailed: return LlamaStartProblem.DllInitFailed;
            case StatusInvalidImageFormat: return LlamaStartProblem.BadImage;
            case StatusIllegalInstruction: return LlamaStartProblem.UnsupportedProcessor;
            case StatusNoMemory: return LlamaStartProblem.OutOfMemory;
            case StatusAccessViolation or StatusStackBufferOverrun: return FromLog(log) ?? LlamaStartProblem.Crashed;
        }
        return FromLog(log) ?? LlamaStartProblem.Other;
    }

    static LlamaStartProblem? FromLog(string? log)
    {
        if (string.IsNullOrEmpty(log)) return null;
        bool Has(string s) => log.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("out of memory") || Has("failed to allocate") || Has("unable to allocate") || Has("cudaMalloc failed") || Has("ErrorOutOfDeviceMemory")) return LlamaStartProblem.OutOfMemory;
        if (Has("failed to load model") || Has("error loading model") || Has("failed to open gguf") || Has("invalid magic")) return LlamaStartProblem.ModelLoadFailed;
        return null;
    }

    /// <summary>Classifies the Win32 error of a Process.Start that threw (Win32Exception.NativeErrorCode).</summary>
    public static LlamaStartProblem ClassifyWin32(int nativeError) => nativeError switch
    {
        5 => LlamaStartProblem.AccessDenied,             // ERROR_ACCESS_DENIED
        32 or 33 => LlamaStartProblem.FileLocked,        // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        225 or 226 => LlamaStartProblem.Quarantined,     // ERROR_VIRUS_INFECTED, ERROR_VIRUS_DELETED
        1260 or 4551 or 4556 => LlamaStartProblem.BlockedByPolicy, // blocked by policy, code integrity, Smart App Control
        2 or 3 or 126 or 127 => LlamaStartProblem.DllMissing,      // file/path/module/proc not found
        193 or 216 => LlamaStartProblem.BadImage,        // ERROR_BAD_EXE_FORMAT, ERROR_EXE_MACHINE_TYPE_MISMATCH
        8 or 14 => LlamaStartProblem.OutOfMemory,
        _ => LlamaStartProblem.Other,
    };

    /// <summary>
    /// Problems that can go away on their own a moment later: right after unpacking, Windows Defender (or another
    /// antivirus) still holds or scans the new files and denies running them until it's done.
    /// </summary>
    public static bool IsTransient(LlamaStartProblem p) =>
        p is LlamaStartProblem.AccessDenied or LlamaStartProblem.FileLocked or LlamaStartProblem.DllInitFailed;

    /// <summary>Problems a fresh unpack of the llama.cpp archive can fix (a file missing, damaged, half-written or with bad permissions).</summary>
    public static bool CanRepair(LlamaStartProblem p) =>
        p is LlamaStartProblem.AccessDenied or LlamaStartProblem.FileLocked or LlamaStartProblem.DllMissing
            or LlamaStartProblem.DllInitFailed or LlamaStartProblem.BadImage;

    /// <summary>Problems where trying the same build on the processor instead of the graphics chip is pointless (Windows blocks the files themselves).</summary>
    public static bool IsBlocked(LlamaStartProblem p) =>
        p is LlamaStartProblem.AccessDenied or LlamaStartProblem.FileLocked or LlamaStartProblem.BlockedByPolicy or LlamaStartProblem.Quarantined
            or LlamaStartProblem.VcRuntimeMissing;

    /// <summary>
    /// Sharpens a classification with what we know about the PC: a missing DLL while the Visual C++ runtime isn't in
    /// System32 is that runtime (unpacking llama.cpp again can't fix it; installing the redistributable does).
    /// </summary>
    public static LlamaStartProblem Refine(LlamaStartProblem p, IReadOnlyCollection<string> missingVcRuntime) =>
        p == LlamaStartProblem.DllMissing && missingVcRuntime.Count > 0 ? LlamaStartProblem.VcRuntimeMissing : p;

    /// <summary>Problems that need llama-server to have run (it logged them): an import scan can't overrule those.</summary>
    static bool RanFirst(LlamaStartProblem p) =>
        p is LlamaStartProblem.OutOfMemory or LlamaStartProblem.ModelLoadFailed or LlamaStartProblem.UnsupportedProcessor or LlamaStartProblem.Crashed;

    /// <summary>
    /// What really stopped the start, from the import scan first and the exit code second. The exit code of a process
    /// that died while Windows loaded its DLLs isn't reliable (3.16.2 reported 0xC0000022, "access denied", on a PC
    /// whose loader really failed with 0xC0000135 because the Visual C++ runtime wasn't installed), so: a missing or
    /// unusable Visual C++ runtime DLL → <see cref="LlamaStartProblem.VcRuntimeMissing"/>; another missing import →
    /// <see cref="LlamaStartProblem.DllMissing"/>; a named file refused → its error; only a clean scan keeps the exit's
    /// classification (so "access denied" is said only when every file is present). <paramref name="fromExit"/> is null
    /// before a start (the scan alone decides; null when it's clean).
    /// </summary>
    public static LlamaStartProblem? Diagnose(LlamaStartProblem? fromExit, DependencyReport? deps)
    {
        if (deps is null || deps.Clean) return fromExit;
        if (fromExit is { } f && RanFirst(f)) return f;
        if (deps.NeedsVcRuntime) return LlamaStartProblem.VcRuntimeMissing;
        if (deps.Missing.Count > 0) return LlamaStartProblem.DllMissing;
        if (deps.Damaged.Count > 0) return LlamaStartProblem.BadImage;
        if (deps.Refused.Count > 0)
        {
            var problems = deps.Refused.Select(r => r.Error is 193 or 216 ? LlamaStartProblem.BadImage : ClassifyWin32(r.Error)).ToList();
            foreach (var p in new[] { LlamaStartProblem.Quarantined, LlamaStartProblem.BlockedByPolicy, LlamaStartProblem.BadImage, LlamaStartProblem.FileLocked, LlamaStartProblem.AccessDenied, LlamaStartProblem.DllMissing })
                if (problems.Contains(p)) return p;
        }
        return fromExit ?? LlamaStartProblem.Other;
    }

    /// <summary>Whether <paramref name="ex"/> (or what it wraps) is a start that needs Microsoft's Visual C++ runtime installed.</summary>
    public static bool NeedsVcRuntime(Exception? ex) => StartFailure(ex) is { Problem: LlamaStartProblem.VcRuntimeMissing };

    /// <summary>The <see cref="LlamaStartException"/> in <paramref name="ex"/> or what it wraps (null when there's none).</summary>
    public static LlamaStartException? StartFailure(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is LlamaStartException l) return l;
        return null;
    }

    /// <summary>A friendly, actionable explanation (no log dump; that goes to the log file).</summary>
    public static string Explain(LlamaStartProblem p, int? exitCode, string? folder) => Explain(p, exitCode, folder, null);

    /// <summary>
    /// A friendly, actionable explanation, naming the files the import scan found missing or unusable. Antivirus is
    /// only mentioned when there is evidence of it (a quarantine code); "access denied" only when no file is missing.
    /// </summary>
    public static string Explain(LlamaStartProblem p, int? exitCode, string? folder, DependencyReport? deps)
    {
        string code = exitCode is int c ? $" (code {Hex(c)})" : "";
        string where = string.IsNullOrEmpty(folder) ? "" : $" The AI engine's folder is {folder}.";
        static string Names(IEnumerable<string> names) => string.Join(", ", names);
        var refused = deps?.Refused ?? Array.Empty<RefusedDll>();
        return p switch
        {
            LlamaStartProblem.VcRuntimeMissing => VcRuntimeText(deps),
            LlamaStartProblem.DllMissing when deps is { Missing.Count: > 0 } d =>
                $"The AI engine can't start because {(d.Missing.Count == 1 ? "a file it needs is" : "files it needs are")} missing: {Names(d.Missing.Select(m => m.Name))}. Your downloads are kept."
                + where + " Tap Try again to reinstall the engine.",
            LlamaStartProblem.AccessDenied or LlamaStartProblem.FileLocked when refused.Count > 0 =>
                $"Windows couldn't open {Names(refused.Select(r => r.Name))} for running ({(p == LlamaStartProblem.FileLocked ? "the file is in use by another program" : "access denied")}){code}. Your downloads are kept."
                + where + " Tap Try again; if it keeps happening, check that folder's permissions or whether a security program blocks it.",
            LlamaStartProblem.AccessDenied =>
                $"Windows refused to run the AI engine (llama-server){code}: access was denied, although all its files are present. Your downloads are kept."
                + where + " A security program or the folder's permissions may be stopping it: allow that folder, then tap Try again.",
            LlamaStartProblem.FileLocked =>
                $"The AI engine's files are in use by another program{code}. Your downloads are kept." + where + " Wait a moment, then tap Try again.",
            LlamaStartProblem.BlockedByPolicy =>
                $"Windows blocked the AI engine (llama-server){code}: Smart App Control or an app-control policy doesn't allow its unsigned files. Your downloads are kept."
                + where + " Allow it in Windows Security (or ask your administrator), then tap Try again.",
            LlamaStartProblem.Quarantined =>
                $"Your antivirus flagged and blocked the AI engine (llama-server){code}. Your downloads are kept." + where
                + " Restore its files from quarantine and allow that folder, then tap Try again.",
            LlamaStartProblem.DllMissing =>
                $"A file the AI engine needs is missing{code}. Your downloads are kept." + where + " Tap Try again to reinstall it.",
            LlamaStartProblem.DllInitFailed =>
                $"The AI engine couldn't initialise{code}; another program may be interfering. Your downloads are kept." + where + " Tap Try again.",
            LlamaStartProblem.BadImage when deps is { } d && (d.Damaged.Count > 0 || refused.Count > 0) =>
                $"These AI engine files are damaged or made for another processor: {Names(d.Damaged.Concat(refused.Select(r => r.Name)).Distinct(StringComparer.OrdinalIgnoreCase))}{code}. Your downloads are kept."
                + where + " Tap Try again to reinstall it.",
            LlamaStartProblem.BadImage =>
                $"The AI engine's files are damaged or made for another processor{code}. Your downloads are kept." + where + " Tap Try again to reinstall it.",
            LlamaStartProblem.UnsupportedProcessor =>
                $"This processor can't run the AI engine{code}.",
            LlamaStartProblem.OutOfMemory =>
                $"There isn't enough free memory to load the model{code}. Close some apps or choose a smaller model, then tap Try again.",
            LlamaStartProblem.ModelLoadFailed =>
                "The model file couldn't be loaded; it may be damaged. Delete it in Models and download it again.",
            LlamaStartProblem.Crashed =>
                $"The AI engine crashed while loading the model{code}. Tap Try again; if it keeps happening, try another model or turn off the graphics chip in settings.",
            _ => $"The AI engine stopped while loading the model{(exitCode is int e ? $" (exit code {e}, {Hex(e)})" : "")}." + where + " Tap Try again.",
        };
    }

    /// <summary>The Visual C++ runtime message: what's missing (or unusable) and how it's fixed.</summary>
    public static string VcRuntimeText(DependencyReport? deps)
    {
        var missing = deps?.MissingVcRuntime ?? Array.Empty<string>();
        var bad = deps?.RefusedVcRuntime ?? Array.Empty<RefusedDll>();
        string detail = missing.Count > 0 ? $" ({string.Join(", ", missing)} missing)"
            : bad.Count > 0 ? $" (its {string.Join(", ", bad.Select(b => b.Name))} can't be used: {(bad[0].Error is 193 or 216 ? "wrong or damaged file" : bad[0].Error == 5 ? "access denied" : "error " + bad[0].Error)})"
            : "";
        return (bad.Count > 0 && missing.Count == 0
                ? $"The AI engine needs the Microsoft Visual C++ Runtime, which isn't working on this PC{detail}."
                : $"The AI engine needs the Microsoft Visual C++ Runtime, which isn't installed on this PC{detail}.")
            + $" Tap Install it to get it from Microsoft (or install it yourself from {VcRedist.UrlFor(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture) ?? VcRedist.X64Url}); the engine then starts by itself. Your downloads are kept.";
    }
}

/// <summary>
/// How often and how long to wait before starting llama-server again after a transient failure: backoff that
/// gives an antivirus time to finish scanning freshly unpacked files (Defender usually needs a few seconds).
/// </summary>
public sealed record LlamaRetryPolicy(int MaxAttempts, TimeSpan FirstDelay, double Factor, TimeSpan MaxDelay)
{
    /// <summary>Up to 4 tries over about 10 seconds (1.5 s, 3 s, 6 s).</summary>
    public static readonly LlamaRetryPolicy Default = new(4, TimeSpan.FromSeconds(1.5), 2, TimeSpan.FromSeconds(8));

    /// <summary>The wait before try number <paramref name="nextAttempt"/> (2 = the first retry), or null to give up.</summary>
    public TimeSpan? DelayBefore(int nextAttempt, LlamaStartProblem problem)
    {
        if (!LlamaStartup.IsTransient(problem) || nextAttempt < 2 || nextAttempt > MaxAttempts) return null;
        double ms = FirstDelay.TotalMilliseconds * Math.Pow(Factor, nextAttempt - 2);
        return TimeSpan.FromMilliseconds(Math.Min(ms, MaxDelay.TotalMilliseconds));
    }
}

/// <summary>llama-server couldn't start. <see cref="Exception.Message"/> is the friendly text; <see cref="Details"/> holds its log.</summary>
public sealed class LlamaStartException : InvalidOperationException
{
    public LlamaStartProblem Problem { get; }
    public int? ExitCode { get; }
    public string? Folder { get; }
    public string Details { get; }
    /// <summary>What the import scan found (null when it didn't run, e.g. not on Windows).</summary>
    public DependencyReport? Dependencies { get; }

    public LlamaStartException(LlamaStartProblem problem, int? exitCode, string? folder, string details, Exception? inner = null, DependencyReport? dependencies = null)
        : base(LlamaStartup.Explain(problem, exitCode, folder, dependencies), inner)
    {
        Problem = problem; ExitCode = exitCode; Folder = folder; Details = details; Dependencies = dependencies;
    }

    public override string ToString() => base.ToString() + "\nllama-server log:\n" + Details;
}

/// <summary>
/// Thrown by <see cref="IAIEngine.InstallAndStartAsync"/> when everything downloaded but the model couldn't be
/// started: the files are kept, so the UI must say so (not "the download didn't finish") and offer Try again.
/// </summary>
public sealed class AIEngineStartException(Exception inner)
    : Exception("Everything downloaded, but the AI engine couldn't start. " + (inner is LlamaStartException ? inner.Message : inner.Message.Split('\n')[0]), inner)
{
    /// <summary>What a download-and-start screen shows for <paramref name="ex"/>.</summary>
    public static string Describe(Exception ex) => ex is AIEngineStartException or LlamaStartException ? ex.Message : "The download didn't finish: " + ex.Message;

    /// <summary>The retry button's label for <paramref name="ex"/>.</summary>
    public static string RetryLabel(Exception ex) => ex is AIEngineStartException or LlamaStartException ? "Try again" : "Retry";
}

/// <summary>
/// Remembers which llama-server processes Arctolite started (server pid → owner pid and start time) in a small text
/// file beside the runtimes, so one left behind by a crashed Arctolite — which would keep the runtime's DLLs locked —
/// can be ended, without ever touching a server another running Arctolite owns.
/// </summary>
public static class LlamaProcessLedger
{
    /// <summary>
    /// One server we started. <see cref="ServerStartTicks"/> (UTC ticks, 0 when unknown) guards against the server's pid
    /// being reused by another program after it ended; <see cref="OwnerStartTicks"/> does the same for the owner.
    /// </summary>
    public sealed record Entry(int ServerPid, int OwnerPid, long OwnerStartTicks, long ServerStartTicks = 0);

    public static string PathFor(string serverExe) => AIHost.ServerLedger ??
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(serverExe)))!, "servers.txt");

    public static List<Entry> Parse(string? text)
    {
        var list = new List<Entry>();
        if (string.IsNullOrEmpty(text)) return list;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            long st = 0;
            if (p.Length is 3 or 4 && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var s)
                && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var o)
                && long.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var t)
                && (p.Length == 3 || long.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out st)) && s > 0 && o > 0)
                list.Add(new Entry(s, o, t, st));
        }
        return list;
    }

    public static string Format(IEnumerable<Entry> entries) =>
        string.Concat(entries.Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.ServerPid} {e.OwnerPid} {e.OwnerStartTicks} {e.ServerStartTicks}\n")));

    /// <summary>Entries whose owner is gone (no such process, or the pid was reused: another start time).</summary>
    public static List<Entry> Stale(IEnumerable<Entry> entries, Func<int, long?> ownerStartTicks) =>
        entries.Where(e => ownerStartTicks(e.OwnerPid) is not long t || t != e.OwnerStartTicks).ToList();

    /// <summary>
    /// Whether a running process found at a stale entry's pid is really the llama-server we started, so it may be
    /// ended: its exe must be inside our runtimes folder (<paramref name="runtimesDir"/>, where the ledger lives) and,
    /// when we recorded it, its start time must match (else the pid now belongs to another program). An unknown path
    /// (no access) is never ours to end.
    /// </summary>
    public static bool IsOurServer(Entry e, string? exePath, long? serverStartTicks, string runtimesDir)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        if (e.ServerStartTicks != 0 && serverStartTicks != e.ServerStartTicks) return false;
        if (!System.IO.Path.GetFileNameWithoutExtension(exePath).Equals("llama-server", StringComparison.OrdinalIgnoreCase)) return false;
        // A server that comes with the app: the app may have been moved since, but the name and the exact start time prove it.
        if (AIHost.BundledRuntime is not null) return e.ServerStartTicks != 0;
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string root;
        try { exePath = System.IO.Path.GetFullPath(exePath); root = System.IO.Path.GetFullPath(runtimesDir).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar; }
        catch (Exception) { return false; }
        return exePath.StartsWith(root, cmp);
    }

    /// <summary>The process's start time (UTC ticks); null when there's no such (running) process.</summary>
    static long? StartTicks(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.HasExited ? null : p.StartTime.ToUniversalTime().Ticks; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// The owner's start time for <see cref="Stale"/>: null only when it is really gone. A running process whose
    /// start time can't be read (another user, elevated) counts as the owner, alive: never end a server we can't
    /// prove is orphaned.
    /// </summary>
    static long? OwnerTicks(int pid, long recorded)
    {
        Process p;
        try { p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return null; } // no such process
        catch (Exception) { return recorded; }
        using (p)
        {
            try { return p.HasExited ? null : p.StartTime.ToUniversalTime().Ticks; }
            catch (Exception) { return recorded; }
        }
    }

    static string? ExePath(Process p)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var sb = new System.Text.StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(p.Handle, 0, sb, ref size) ? sb.ToString(0, size) : null;
            }
            catch (Exception) { return null; }
        }
        try { return p.MainModule?.FileName; } catch (Exception) { return null; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, System.Text.StringBuilder name, ref int size);

    static readonly object Gate = new();

    public static void Add(string ledger, int serverPid) => Update(ledger, list =>
    {
        list.RemoveAll(e => e.ServerPid == serverPid);
        if (StartTicks(Environment.ProcessId) is long t) list.Add(new Entry(serverPid, Environment.ProcessId, t, StartTicks(serverPid) ?? 0));
    });

    public static void Remove(string ledger, int serverPid) => Update(ledger, list => list.RemoveAll(e => e.ServerPid == serverPid));

    /// <summary>
    /// Ends llama-server processes whose Arctolite is gone (only ones whose exe is in our runtimes folder and whose
    /// start time matches what we recorded); returns how many were ended. Blocks: call it off the UI thread.
    /// </summary>
    public static int KillStale(string ledger)
    {
        int killed = 0;
        var runtimes = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(ledger))!;
        Update(ledger, list =>
        {
            var recorded = list.GroupBy(e => e.OwnerPid).ToDictionary(g => g.Key, g => g.First().OwnerStartTicks);
            foreach (var e in Stale(list, pid => OwnerTicks(pid, recorded.GetValueOrDefault(pid))))
            {
                list.Remove(e);
                try
                {
                    using var p = Process.GetProcessById(e.ServerPid);
                    if (p.HasExited) continue;
                    if (!IsOurServer(e, ExePath(p), StartTicks(e.ServerPid), runtimes)) continue;
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(3000);
                    killed++;
                    LlamaStartup.Note($"AI: ended a llama-server (pid {e.ServerPid}) left behind by an earlier Arctolite");
                }
                catch (Exception) { /* already gone, or not ours to end */ }
            }
        });
        return killed;
    }

    static void Update(string ledger, Action<List<Entry>> change)
    {
        lock (Gate)
        {
            try
            {
                var list = Parse(File.Exists(ledger) ? File.ReadAllText(ledger) : null);
                change(list);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ledger)!);
                if (list.Count == 0) { if (File.Exists(ledger)) File.Delete(ledger); }
                else File.WriteAllText(ledger, Format(list));
            }
            catch (Exception ex) { LlamaStartup.Note("AI: process ledger: " + ex.Message); }
        }
    }
}
