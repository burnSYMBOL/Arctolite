using System.Runtime.InteropServices;

namespace Arctolite.Core.Apps.AI;

/// <summary>A DLL nobody could find, with the files that import it.</summary>
public sealed record MissingDll(string Name, IReadOnlyList<string> NeededBy);

/// <summary>A DLL that is there but can't be used: Win32 error 5 (access denied), 32 (locked), 193 (wrong processor or damaged)…</summary>
public sealed record RefusedDll(string Name, string Path, int Error);

/// <summary>
/// Where the scan looks, as the Windows loader would for a process started from the runtime folder: the folder itself,
/// KnownDLLs, System32 and the PATH (API sets such as api-ms-win-crt-* always resolve). Every probe is a function so
/// the resolution logic is tested without Windows.
/// </summary>
public sealed record DllEnvironment(
    string RuntimeDir,
    string? SystemDir,
    IReadOnlyCollection<string> KnownDlls,
    IReadOnlyList<string> SearchPath,
    Func<string, bool> Exists,
    Func<string, PeImportTable?> Read,
    Func<string, int>? OpenError = null);

/// <summary>What the import scan found. <see cref="Clean"/>: every DLL llama-server needs at load time is there and usable.</summary>
public sealed record DependencyReport(
    IReadOnlyList<MissingDll> Missing,
    IReadOnlyList<RefusedDll> Refused,
    IReadOnlyList<string> Damaged,
    IReadOnlyList<string> Scanned,
    IReadOnlyList<MissingDll> MissingDelayLoaded)
{
    public static readonly DependencyReport Empty = new(Array.Empty<MissingDll>(), Array.Empty<RefusedDll>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<MissingDll>());

    public bool Clean => Missing.Count == 0 && Refused.Count == 0 && Damaged.Count == 0;

    /// <summary>Missing Visual C++ runtime DLLs (MSVCP140.dll, VCRUNTIME140.dll…), as the files name them.</summary>
    public IReadOnlyList<string> MissingVcRuntime => Missing.Where(m => RuntimeDependencies.IsVcRuntime(m.Name)).Select(m => m.Name).ToList();

    /// <summary>Visual C++ runtime DLLs that exist but can't be used (access denied, wrong processor…): reinstalling the runtime repairs them.</summary>
    public IReadOnlyList<RefusedDll> RefusedVcRuntime => Refused.Where(r => RuntimeDependencies.IsVcRuntime(r.Name)).ToList();

    /// <summary>The fix is Microsoft's Visual C++ Redistributable (missing or unusable).</summary>
    public bool NeedsVcRuntime => MissingVcRuntime.Count > 0 || RefusedVcRuntime.Count > 0;

    /// <summary>One line for the log.</summary>
    public string Summary =>
        Clean ? $"all {Scanned.Count} files' imports found"
        : string.Join("; ", new[]
        {
            Missing.Count > 0 ? "missing " + string.Join(", ", Missing.Select(m => $"{m.Name} (needed by {string.Join(", ", m.NeededBy)})")) : null,
            Refused.Count > 0 ? "unusable " + string.Join(", ", Refused.Select(r => $"{r.Path} (error {r.Error})")) : null,
            Damaged.Count > 0 ? "unreadable " + string.Join(", ", Damaged) : null,
        }.Where(s => s is not null));
}

/// <summary>
/// Finds the exact DLLs llama-server can't load, from the import tables of llama-server.exe and every DLL it loads
/// from its folder (recursively), so a failed start names the culprit instead of guessing from an exit code.
/// llama.cpp's Windows build (b13002): llama-server.exe is a 10 KB stub that statically imports VCRUNTIME140.dll and
/// llama-server-impl.dll, which imports MSVCP140/VCRUNTIME140/VCRUNTIME140_1, llama-common, llama, mtmd, ggml,
/// ggml-base (→ libomp). The Visual C++ runtime is not in the zip: a PC without it can't start the engine at all.
/// </summary>
public static class RuntimeDependencies
{
    /// <summary>The Microsoft Visual C++ 2015–2022 runtime DLLs (installed system-wide by vc_redist).</summary>
    public static bool IsVcRuntime(string name)
    {
        var n = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        return n.StartsWith("msvcp140", StringComparison.Ordinal) || n.StartsWith("vcruntime140", StringComparison.Ordinal)
            || n is "concrt140" or "vcomp140" or "vccorlib140" or "vcamp140";
    }

    /// <summary>A DLL that llama.cpp's own archive ships (llama*, ggml*, mtmd, libomp): a fresh unpack brings it back.</summary>
    public static bool ShipsWithLlama(string name)
    {
        var n = name.ToLowerInvariant();
        return n.EndsWith(".dll", StringComparison.Ordinal) && (n.StartsWith("llama", StringComparison.Ordinal) || n.StartsWith("ggml", StringComparison.Ordinal)
            || n.StartsWith("mtmd", StringComparison.Ordinal) || n == "libomp.dll" || n == "llama-server.exe");
    }

    /// <summary>
    /// Whether unpacking llama.cpp again can fix what the scan found: not when only Windows' or another vendor's DLLs
    /// are missing (a Vulkan driver's vulkan-1.dll, the Visual C++ runtime), which would only re-download it for nothing.
    /// </summary>
    public static bool RepairCanHelp(DependencyReport? r) =>
        r is null || r.NeedsVcRuntime is false && (r.Missing.Count == 0 || r.Missing.Any(m => ShipsWithLlama(m.Name)));

    /// <summary>API set contracts (api-ms-win-*, ext-ms-*): resolved by Windows itself, never files we can check.</summary>
    public static bool IsApiSet(string name) =>
        name.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Scans <paramref name="rootFile"/> (a file name in the runtime folder, e.g. llama-server.exe) and what it needs.</summary>
    public static DependencyReport Scan(string rootFile, DllEnvironment env)
    {
        var missing = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var missingDelay = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var refused = new List<RefusedDll>();
        var damaged = new List<string>();
        var scanned = new List<string>();
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(env.KnownDlls, StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        ushort? machine = null;
        bool? is64 = null;

        void Need(Dictionary<string, List<string>> into, string name, string by)
        {
            if (!into.TryGetValue(name, out var list)) into[name] = list = new List<string>();
            if (!list.Contains(by, StringComparer.OrdinalIgnoreCase)) list.Add(by);
        }

        // Checks a file found outside the runtime folder that we care about (the VC++ runtime): can it be opened, is it for our processor?
        void CheckForeign(string name, string path)
        {
            if (!IsVcRuntime(name)) return;
            if (env.OpenError?.Invoke(path) is int e && e != 0) { refused.Add(new RefusedDll(name, path, e)); return; }
            var t = env.Read(path);
            if (t is null) { refused.Add(new RefusedDll(name, path, 193)); return; }
            // Only 32- vs 64-bit counts here: Windows on ARM keeps ARM64X/ARM64EC system DLLs whose header machine differs.
            if (is64 is bool b && t.Is64 != b) { refused.Add(new RefusedDll(name, path, 216)); return; }
            if (resolved.Add(name)) Enqueue(path, name, t);
        }

        var tables = new Dictionary<string, PeImportTable>(StringComparer.OrdinalIgnoreCase);
        void Enqueue(string path, string name, PeImportTable t) { tables[path] = t; queue.Enqueue(path); }

        // Resolves one import as the loader would. True: found (wherever).
        bool Resolve(string name, string by, bool delayLoaded)
        {
            if (IsApiSet(name)) return true;
            if (missing.ContainsKey(name)) { if (!delayLoaded) Need(missing, name, by); return false; }
            if (resolved.Contains(name)) return true;
            var local = Path.Combine(env.RuntimeDir, name);
            if (env.Exists(local))
            {
                if (delayLoaded) return true; // only loaded when used: not part of the start
                resolved.Add(name);
                if (env.OpenError?.Invoke(local) is int e && e != 0) { refused.Add(new RefusedDll(name, local, e)); return true; }
                var t = env.Read(local);
                if (t is null) { damaged.Add(name); return true; }
                if (machine is ushort m && t.Machine != m) { refused.Add(new RefusedDll(name, local, 216)); return true; }
                Enqueue(local, name, t);
                return true;
            }
            if (known.Contains(name)) { resolved.Add(name); return true; }
            if (!string.IsNullOrEmpty(env.SystemDir) && env.Exists(Path.Combine(env.SystemDir, name)))
            {
                if (!delayLoaded) CheckForeign(name, Path.Combine(env.SystemDir, name));
                resolved.Add(name);
                return true;
            }
            foreach (var dir in env.SearchPath)
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string p;
                try { p = Path.Combine(dir, name); } catch (ArgumentException) { continue; }
                if (!env.Exists(p)) continue;
                if (!delayLoaded) CheckForeign(name, p);
                resolved.Add(name);
                return true;
            }
            if (delayLoaded) { Need(missingDelay, name, by); return false; }
            Need(missing, name, by);
            return false;
        }

        var rootPath = Path.Combine(env.RuntimeDir, rootFile);
        if (!env.Exists(rootPath))
            return DependencyReport.Empty with { Missing = new[] { new MissingDll(rootFile, Array.Empty<string>()) } };
        if (env.OpenError?.Invoke(rootPath) is int re && re != 0)
            return DependencyReport.Empty with { Refused = new[] { new RefusedDll(rootFile, rootPath, re) } };
        var root = env.Read(rootPath);
        if (root is null) return DependencyReport.Empty with { Damaged = new[] { rootFile } };
        machine = root.Machine;
        is64 = root.Is64;
        resolved.Add(rootFile);
        Enqueue(rootPath, rootFile, root);

        while (queue.Count > 0 && scanned.Count < 512)
        {
            var path = queue.Dequeue();
            var t = tables[path];
            var by = Path.GetFileName(path);
            scanned.Add(by);
            foreach (var dll in t.Imports) Resolve(dll, by, delayLoaded: false);
            foreach (var dll in t.DelayImports) Resolve(dll, by, delayLoaded: true);
        }
        return new DependencyReport(
            missing.Select(kv => new MissingDll(kv.Key, kv.Value)).ToList(), refused, damaged, scanned,
            missingDelay.Where(kv => !missing.ContainsKey(kv.Key)).Select(kv => new MissingDll(kv.Key, kv.Value)).ToList());
    }

    /// <summary>
    /// Scans a llama.cpp runtime folder on this PC (Windows; an empty report elsewhere, where there are no PE imports
    /// to check). Never throws: a scan that fails returns null and the exit code alone decides.
    /// </summary>
    public static DependencyReport? ScanThisPc(string runtimeDir, string rootFile = "llama-server.exe")
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var env = new DllEnvironment(runtimeDir, Environment.SystemDirectory, KnownDllsOfThisPc(), SearchPathOfThisPc(),
                File.Exists, PeImports.ReadFile, RuntimeProbe.OpenForRunError);
            return Scan(rootFile, env);
        }
        catch (Exception ex)
        {
            LlamaStartup.Note("AI: import scan failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>The PATH directories, as a process we start would search them.</summary>
    public static IReadOnlyList<string> SearchPathOfThisPc() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"')).Where(d => d.Length > 0 && Path.IsPathFullyQualified(d)).ToList();

    /// <summary>
    /// KnownDLLs (HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs): DLLs Windows maps from its own
    /// section objects. Read once; a few always-known names are included in case the registry can't be read.
    /// </summary>
    public static IReadOnlyCollection<string> KnownDllsOfThisPc()
    {
        if (_known is { } k) return k;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "kernel32.dll", "kernelbase.dll", "ntdll.dll", "user32.dll", "gdi32.dll", "advapi32.dll", "ws2_32.dll", "ole32.dll",
            "combase.dll", "rpcrt4.dll", "sechost.dll", "shell32.dll", "shlwapi.dll", "psapi.dll", "msvcrt.dll", "crypt32.dll",
            "ucrtbase.dll", "wldap32.dll", "normaliz.dll", "imagehlp.dll", "setupapi.dll", "comdlg32.dll", "difxapi.dll",
            "gdiplus.dll", "imm32.dll", "msctf.dll", "nsi.dll", "oleaut32.dll", "clbcatq.dll", "coml2.dll", "wow64.dll",
        };
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs");
                if (key is not null)
                    foreach (var name in key.GetValueNames())
                        if (key.GetValue(name) is string v && v.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) set.Add(v);
            }
            catch (Exception) { /* the built-in names are enough: System32 is checked too */ }
        }
        return _known = set;
    }

    static IReadOnlyCollection<string>? _known;
}
