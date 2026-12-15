using System.Runtime.InteropServices;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// What Arctolite AI still needs before it can answer, worked out from what is really on disk. Arctolite AI needs two
/// things: the llama.cpp runtime and a model. The intro (up to 3.16.1) downloaded only the model, so the AI island,
/// which only knew "not installed", offered "Download Gemma 3 1B" although Gemma was already there. Every
/// download offer (island, Center, the AI window's setup sheet) words itself from this, so a model on disk is never
/// offered again.
/// </summary>
public sealed record AISetupNeeds(bool RuntimeMissing, bool ModelMissing, string ModelName, long RuntimeBytes, long ModelBytes)
{
    public bool Ready => !RuntimeMissing && !ModelMissing;
    /// <summary>Bytes still to download (only what is missing).</summary>
    public long MissingBytes => (RuntimeMissing ? RuntimeBytes : 0) + (ModelMissing ? ModelBytes : 0);
    /// <summary>Only the engine is missing: the model is already downloaded.</summary>
    public bool OnlyRuntime => RuntimeMissing && !ModelMissing;

    /// <summary>The download's name: the model when it's missing, else the engine ("llama.cpp").</summary>
    public string DownloadName => ModelMissing ? ModelName : "llama.cpp";

    /// <summary>The offer's title: "Download Gemma 3 1B (800 MB)" or "Download the AI engine, llama.cpp (25 MB)".</summary>
    public string Title(Func<long, string> size) =>
        ModelMissing ? $"Download {ModelName} ({size(MissingBytes)})" : $"Download the AI engine, llama.cpp ({size(MissingBytes)})";

    /// <summary>One line explaining the download.</summary>
    public string Explanation =>
        OnlyRuntime ? $"{ModelName} is already downloaded. Arctolite AI also needs its engine (llama.cpp, MIT licensed) once; then your question is answered right here."
        : "Arctolite AI runs on this PC: nothing you ask leaves it. A one-time download, then your question is answered right here.";

    /// <summary>What an answer says while the download is offered.</summary>
    public string AnswerText =>
        OnlyRuntime ? $"{ModelName} is downloaded; Arctolite AI just needs its engine (llama.cpp) once: get it here, then your question is answered."
        : "Arctolite AI needs its model first: download it here, then your question is answered.";

    /// <summary>
    /// Works out what is missing: <paramref name="modelName"/> / <paramref name="modelBytes"/> describe the model the
    /// settings use (a custom .gguf has 0 bytes to download), <paramref name="modelPresent"/> whether it's on disk.
    /// </summary>
    public static AISetupNeeds For(string modelName, long modelBytes, bool modelPresent, bool runtimeInstalled, long runtimeBytes) =>
        new(!runtimeInstalled, !modelPresent, modelName, runtimeBytes, modelBytes);
}

/// <summary>Pure decisions shared by the island, Center and the AI window about which model to use. Tested in AISetupTests.</summary>
public static class AISetup
{
    /// <summary>
    /// The model to use: the settings' model when it's on disk; otherwise a downloaded one (the default Gemma 3 1B
    /// first, then the catalog order), so a model the intro downloaded is used instead of offering another download.
    /// Null when the settings' model is fine as it is or nothing is downloaded (keep the settings). A custom .gguf
    /// that exists always wins (null).
    /// </summary>
    public static string? AdoptInstalledModel(string? settingsKey, bool customModelExists, IEnumerable<string> catalogKeys, Func<string, bool> installed)
    {
        if (customModelExists) return null;
        var current = ModelCatalog.Find(settingsKey)?.Key ?? ModelCatalog.DefaultKey;
        if (installed(current)) return string.Equals(current, settingsKey, StringComparison.OrdinalIgnoreCase) ? null : current;
        if (!string.Equals(current, ModelCatalog.DefaultKey, StringComparison.OrdinalIgnoreCase) && installed(ModelCatalog.DefaultKey)) return ModelCatalog.DefaultKey;
        foreach (var k in catalogKeys)
            if (installed(k)) return k;
        return null;
    }
}

/// <summary>
/// Checks, before llama-server is started, that every file it loads at start-up can be opened for running by this
/// process (Windows: CreateFile with GENERIC_READ | GENERIC_EXECUTE). A file Windows or an antivirus refuses
/// (access denied, 0xC0000022 at load time), one that's locked, or one that's gone is found here by name, so the
/// runtime can be unpacked again as the current user instead of starting a process that dies with a system error box.
/// </summary>
public static class RuntimeProbe
{
    /// <summary>One file that couldn't be opened for running, with its Win32 error.</summary>
    public sealed record Refusal(string File, int Error);

    /// <summary>The DLLs every llama.cpp Windows build loads at start-up, besides the exe (from their import tables, b13002).</summary>
    public static readonly string[] StartupFiles =
    {
        "llama-server.exe", "llama-server-impl.dll", "llama-common.dll", "llama.dll", "mtmd.dll", "ggml.dll", "ggml-base.dll", "libomp.dll",
    };

    /// <summary>The Microsoft Visual C++ runtime DLLs llama.cpp's Windows build needs from System32 (not in its zip).</summary>
    public static readonly string[] VcRuntime = { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" };

    public const string VcRedistX64Url = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    public const string VcRedistArm64Url = "https://aka.ms/vs/17/release/vc_redist.arm64.exe";

    /// <summary>What a set of refusals means (null: everything opened fine).</summary>
    public static LlamaStartProblem? Decide(IReadOnlyCollection<Refusal> refusals)
    {
        if (refusals.Count == 0) return null;
        // The worst one decides: a missing file can be fixed by unpacking again; access denied / locked too (as us).
        if (refusals.Any(r => r.Error is 2 or 3)) return LlamaStartProblem.DllMissing;
        if (refusals.Any(r => r.Error is 225 or 226)) return LlamaStartProblem.Quarantined;
        if (refusals.Any(r => r.Error is 1260 or 4551 or 4556)) return LlamaStartProblem.BlockedByPolicy;
        if (refusals.Any(r => r.Error is 32 or 33)) return LlamaStartProblem.FileLocked;
        if (refusals.Any(r => r.Error == 5)) return LlamaStartProblem.AccessDenied;
        return LlamaStartProblem.Other;
    }

    /// <summary>
    /// Whether to unpack the runtime again before (or after) a start: only for problems a fresh unpack by this
    /// process can fix, and only once per start (a second failure is reported, not looped).
    /// </summary>
    public static bool ShouldRepair(LlamaStartProblem? problem, bool alreadyRepaired) =>
        problem is { } p && !alreadyRepaired && LlamaStartup.CanRepair(p);

    /// <summary>The VC++ runtime DLLs missing from <paramref name="systemDir"/> (none on other OSes).</summary>
    public static IReadOnlyList<string> MissingVcRuntime(string? systemDir, Func<string, bool> exists)
    {
        if (string.IsNullOrEmpty(systemDir)) return Array.Empty<string>();
        return VcRuntime.Where(f => !exists(Path.Combine(systemDir, f))).ToList();
    }

    /// <summary>Friendly text when the Visual C++ runtime is missing (llama-server can't load without it).</summary>
    public static string VcRuntimeMessage(IReadOnlyList<string> missing, bool arm64) =>
        $"The AI engine needs Microsoft's Visual C++ Redistributable, which isn't installed on this PC ({string.Join(", ", missing)} missing). "
        + $"Install it from {(arm64 ? VcRedistArm64Url : VcRedistX64Url)}, then tap Try again. Your downloads are kept.";

    /// <summary>Tries to open each start-up file in <paramref name="dir"/> for running. Windows only (empty elsewhere).</summary>
    public static List<Refusal> Probe(string dir)
    {
        var list = new List<Refusal>();
        if (!OperatingSystem.IsWindows()) return list;
        foreach (var name in StartupFiles)
        {
            var path = Path.Combine(dir, name);
            // Builds whose file set differs (another arch): only check what the folder has, plus the exe.
            if (!File.Exists(path)) { if (name == "llama-server.exe") list.Add(new Refusal(name, 2)); continue; }
            var h = CreateFileW(path, GenericRead | GenericExecute, FileShareRead | FileShareDelete, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) { list.Add(new Refusal(name, Marshal.GetLastWin32Error())); continue; }
            CloseHandle(h);
        }
        return list;
    }

    /// <summary>
    /// The Win32 error of opening <paramref name="path"/> for running (GENERIC_READ | GENERIC_EXECUTE, as the loader
    /// maps it), or 0 when it opens. Always 0 off Windows.
    /// </summary>
    public static int OpenForRunError(string path)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        var h = CreateFileW(path, GenericRead | GenericExecute, FileShareRead | FileShareDelete, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error();
        CloseHandle(h);
        return 0;
    }

    /// <summary>
    /// Best effort before re-unpacking: files whose permissions were set by another (e.g. elevated) process get their
    /// inheritance from the folder back, so we can delete and replace them. Windows only; failures are ignored.
    /// </summary>
    public static void ResetInheritance(string dir)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(dir)) return;
        try
        {
            var di = new DirectoryInfo(dir);
            var ds = di.GetAccessControl();
            if (ds.AreAccessRulesProtected) { ds.SetAccessRuleProtection(false, false); di.SetAccessControl(ds); }
        }
        catch (Exception ex) { LlamaStartup.Note("AI: runtime folder permissions: " + ex.Message); }
        foreach (var f in SafeFiles(dir))
        {
            try
            {
                var fi = new FileInfo(f);
                if (fi.IsReadOnly) fi.IsReadOnly = false;
                var fs = fi.GetAccessControl();
                if (fs.AreAccessRulesProtected) { fs.SetAccessRuleProtection(false, false); fi.SetAccessControl(fs); }
            }
            catch (Exception ex) { LlamaStartup.Note($"AI: permissions of {Path.GetFileName(f)}: {ex.Message}"); }
        }
    }

    static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.GetFiles(dir); } catch (Exception) { return Array.Empty<string>(); }
    }

    const uint GenericRead = 0x80000000, GenericExecute = 0x20000000, FileShareRead = 1, FileShareDelete = 4, OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
}

/// <summary>
/// Starts a child process with Windows' hard-error boxes off. A process that can't initialise (0xC0000022, a DLL
/// missing…) makes Windows show "The application was unable to start correctly (0xc0000022)" and waits for OK
/// before it exits; the child inherits that behaviour from our process error mode (Process.Start can't pass
/// CREATE_DEFAULT_ERROR_MODE semantics the other way). So the error mode is set to SEM_FAILCRITICALERRORS |
/// SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX just around the start, and the exit code is turned into our own
/// friendly message instead.
/// </summary>
public static class QuietStart
{
    public const uint SemFailCriticalErrors = 0x0001, SemNoGpFaultErrorBox = 0x0002, SemNoOpenFileErrorBox = 0x8000;
    public const uint Quiet = SemFailCriticalErrors | SemNoGpFaultErrorBox | SemNoOpenFileErrorBox;
    static readonly object Gate = new();

    /// <summary>The error mode to start a child with: ours plus the quiet flags.</summary>
    public static uint ModeFor(uint current) => current | Quiet;

    public static T Run<T>(Func<T> start)
    {
        if (!OperatingSystem.IsWindows()) return start();
        lock (Gate)
        {
            uint old = 0, oldThread = 0;
            bool set = false, threadSet = false;
            try
            {
                old = GetErrorMode();
                SetErrorMode(ModeFor(old));
                set = true;
                threadSet = SetThreadErrorMode(ModeFor(old), out oldThread);
            }
            catch (Exception) { /* no error mode API: start anyway */ }
            try { return start(); }
            finally
            {
                try
                {
                    if (threadSet) SetThreadErrorMode(oldThread, out _);
                    if (set) SetErrorMode(old);
                }
                catch (Exception) { }
            }
        }
    }

    [DllImport("kernel32.dll")] static extern uint GetErrorMode();
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetThreadErrorMode(uint mode, out uint old);
}
