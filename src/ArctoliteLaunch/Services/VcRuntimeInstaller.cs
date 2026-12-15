using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Services;

/// <summary>The result of an "Install it" tap: whether the engine can be started again, and what to say.</summary>
public sealed record VcInstallResult(bool Succeeded, VcRedistOutcome Outcome, string Message);

/// <summary>
/// Installs Microsoft's Visual C++ Redistributable when llama.cpp can't start without it (the runtime isn't in its zip).
/// Only on the user's tap: downloads vc_redist from Microsoft's aka.ms link into a temp folder, checks its Authenticode
/// signature (WinVerifyTrust) and that the signer is Microsoft Corporation before running anything, then runs it with
/// "/install /passive /norestart" through Windows' permission prompt and waits. The decisions (URL, arguments, exit
/// codes, signer) are in Core's <see cref="VcRedist"/>. All of it runs off the UI thread.
/// </summary>
public static class VcRuntimeInstaller
{
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Microsoft's link for this PC's processor.</summary>
    public static string Url => VcRedist.UrlFor(RuntimeInformation.OSArchitecture) ?? VcRedist.X64Url;

    /// <summary>
    /// Downloads, verifies and runs the installer. <paramref name="status"/> gets short progress lines. Never throws
    /// (cancellation aside): failures come back as a result with the manual link.
    /// </summary>
    public static async Task<VcInstallResult> InstallAsync(IProgress<string>? status, CancellationToken ct)
    {
        string url = Url;
        if (!OperatingSystem.IsWindows()) return new(false, VcRedistOutcome.Failed, VcRedist.ManualText(url));
        if (!await Gate.WaitAsync(0, ct)) return new(false, VcRedistOutcome.Busy, "The Visual C++ Runtime is already being installed.");
        string dir = Path.Combine(Path.GetTempPath(), "Arctolite-vcredist-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, VcRedist.FileNameFor(RuntimeInformation.OSArchitecture));
            status?.Report("Downloading the Microsoft Visual C++ Runtime…");
            try { await Task.Run(() => DownloadAsync(url, file, status, ct), ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Warn("VC++ runtime download: " + ex.Message);
                return new(false, VcRedistOutcome.Failed, "The Microsoft Visual C++ Runtime couldn't be downloaded. " + VcRedist.ManualText(url));
            }

            status?.Report("Checking Microsoft's signature…");
            var why = await Task.Run(() => VerifyMicrosoftSignature(file), ct);
            if (why is not null)
            {
                Log.Warn("VC++ runtime signature: " + why);
                return new(false, VcRedistOutcome.Failed, "The downloaded installer isn't signed by Microsoft, so it wasn't run. " + VcRedist.ManualText(url));
            }

            status?.Report("Installing… Windows asks for your permission.");
            int exit;
            try { exit = await Task.Run(() => RunAsync(file, ct), ct); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { exit = 1223; } // ERROR_CANCELLED: the permission prompt was declined
            catch (Win32Exception ex)
            {
                Log.Warn("VC++ runtime installer: " + ex.Message);
                return new(false, VcRedistOutcome.Failed, $"The installer couldn't be started ({ex.Message}). " + VcRedist.ManualText(url));
            }
            var outcome = VcRedist.Interpret(exit);
            Log.Note($"VC++ runtime installer exited {exit}: {outcome}");
            return new(VcRedist.Succeeded(outcome), outcome, VcRedist.Describe(outcome, exit, url));
        }
        finally
        {
            Gate.Release();
            try { Directory.Delete(dir, recursive: true); } catch (Exception) { /* temp: Windows cleans it later */ }
        }
    }

    static async Task DownloadAsync(string url, string file, IProgress<string>? status, CancellationToken ct)
    {
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 6 }) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Brand.Name + "/1.0");
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        // Only Microsoft's download hosts (aka.ms redirects to download.visualstudio.microsoft.com).
        var host = resp.RequestMessage?.RequestUri?.Host ?? "";
        if (resp.RequestMessage?.RequestUri?.Scheme != "https" || !(host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) || host.Equals("aka.ms", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("unexpected download host " + host);
        long? total = resp.Content.Headers.ContentLength;
        if (total > VcRedist.MaxBytes) throw new InvalidOperationException("the installer is unexpectedly large");
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long done = 0;
        int lastPct = -1;
        int n;
        while ((n = await src.ReadAsync(buffer, ct)) > 0)
        {
            done += n;
            if (done > VcRedist.MaxBytes) throw new InvalidOperationException("the installer is unexpectedly large");
            await dst.WriteAsync(buffer.AsMemory(0, n), ct);
            if (total > 0 && (int)(done * 100 / total.Value) is int pct && pct >= lastPct + 5)
            {
                lastPct = pct;
                status?.Report($"Downloading the Microsoft Visual C++ Runtime… {pct}%");
            }
        }
    }

    static async Task<int> RunAsync(string file, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file, VcRedist.Arguments)
        {
            UseShellExecute = true, Verb = "runas", // Windows' permission prompt (it installs for the whole PC)
            WorkingDirectory = Path.GetDirectoryName(file)!,
        };
        using var p = Process.Start(psi) ?? throw new Win32Exception(1223);
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }

    /// <summary>Null when <paramref name="file"/> has a valid Authenticode signature from Microsoft Corporation; otherwise why not.</summary>
    public static string? VerifyMicrosoftSignature(string file)
    {
        if (!OperatingSystem.IsWindows()) return "not Windows";
        int trust = WinTrust.Verify(file);
        if (trust != 0) return $"WinVerifyTrust 0x{trust:X8}";
        try
        {
#pragma warning disable SYSLIB0057 // the signer of a signed file: there's no X509CertificateLoader equivalent
            using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            if (!VcRedist.IsMicrosoftSubject(signer.Subject)) return "signed by " + signer.Subject;
            return null;
        }
        catch (Exception ex) { return "no signer certificate: " + ex.Message; }
    }

    static class WinTrust
    {
        static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        const uint UiNone = 2, RevokeNone = 0, RevokeWholeChain = 1, ChoiceFile = 1, StateVerify = 1, StateClose = 2;
        const uint RevocationCheckChainExcludeRoot = 0x80;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileInfo
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Data
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref Data data);

        const int RevocationFailure = unchecked((int)0x800B010E); // CERT_E_REVOCATION_FAILURE: the revocation server couldn't be reached

        /// <summary>0 when the file's signature is valid and chains to a trusted root. Revocation is checked when it can be.</summary>
        public static int Verify(string path)
        {
            int r = Verify(path, RevokeWholeChain);
            return r == RevocationFailure ? Verify(path, RevokeNone) : r;
        }

        static int Verify(string path, uint revocation)
        {
            var fi = new FileInfo { cbStruct = (uint)Marshal.SizeOf<FileInfo>(), pcwszFilePath = path };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                var data = new Data
                {
                    cbStruct = (uint)Marshal.SizeOf<Data>(), dwUIChoice = UiNone, fdwRevocationChecks = revocation,
                    dwUnionChoice = ChoiceFile, pFile = pFile, dwStateAction = StateVerify,
                    dwProvFlags = revocation == RevokeNone ? 0 : RevocationCheckChainExcludeRoot,
                };
                var action = GenericVerifyV2;
                int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data); // INVALID_HANDLE_VALUE: no UI
                data.dwStateAction = StateClose;
                WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                return result;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfo>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}
