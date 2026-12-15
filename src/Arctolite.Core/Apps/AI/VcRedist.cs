using System.Runtime.InteropServices;

namespace Arctolite.Core.Apps.AI;

/// <summary>How running Microsoft's vc_redist installer ended.</summary>
public enum VcRedistOutcome
{
    /// <summary>Installed (exit 0).</summary>
    Installed,
    /// <summary>The same or a newer version is already installed (1638): nothing to do.</summary>
    AlreadyInstalled,
    /// <summary>Installed, but Windows wants a restart to finish (3010, or 1641 when it started one).</summary>
    RestartNeeded,
    /// <summary>You said no to the Windows permission prompt (1223) or cancelled the installer (1602).</summary>
    Cancelled,
    /// <summary>Another install is running (1618): try again in a moment.</summary>
    Busy,
    /// <summary>It failed with another code.</summary>
    Failed,
}

/// <summary>
/// The pure side of installing Microsoft's Visual C++ Redistributable for llama.cpp: which installer, which
/// arguments, whether its signature is Microsoft's, and what its exit code means. The download, Authenticode check
/// and run live in the app (Windows only); tested in VcRedistTests.
/// </summary>
public static class VcRedist
{
    /// <summary>Microsoft's permanent links to the latest Visual C++ 2015–2022 (v14) Redistributable.</summary>
    public const string X64Url = RuntimeProbe.VcRedistX64Url;
    public const string Arm64Url = RuntimeProbe.VcRedistArm64Url;

    /// <summary>Installs without questions besides Windows' permission prompt, showing progress, never restarting by itself.</summary>
    public const string Arguments = "/install /passive /norestart";

    /// <summary>The installer is about 25 MB; anything far larger isn't it.</summary>
    public const long MaxBytes = 120L * 1024 * 1024;

    /// <summary>The installer for this processor (x64 or ARM64; null for 32-bit Windows, which llama.cpp doesn't support).</summary>
    public static string? UrlFor(Architecture os) => os switch
    {
        Architecture.Arm64 => Arm64Url,
        Architecture.X64 => X64Url,
        _ => null,
    };

    /// <summary>The installer's file name for this processor.</summary>
    public static string FileNameFor(Architecture os) => os == Architecture.Arm64 ? "vc_redist.arm64.exe" : "vc_redist.x64.exe";

    /// <summary>What an installer exit code means (Windows Installer / Burn codes).</summary>
    public static VcRedistOutcome Interpret(int exitCode) => exitCode switch
    {
        0 => VcRedistOutcome.Installed,
        1638 => VcRedistOutcome.AlreadyInstalled,
        3010 or 1641 => VcRedistOutcome.RestartNeeded,
        1602 or 1223 => VcRedistOutcome.Cancelled,
        1618 => VcRedistOutcome.Busy,
        _ => VcRedistOutcome.Failed,
    };

    /// <summary>Installed (or already there): start the engine again.</summary>
    public static bool Succeeded(VcRedistOutcome o) => o is VcRedistOutcome.Installed or VcRedistOutcome.AlreadyInstalled or VcRedistOutcome.RestartNeeded;

    /// <summary>
    /// Whether a certificate subject (X.500, as .NET prints it: "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond…")
    /// is Microsoft's code-signing identity: both CN and O must be exactly "Microsoft Corporation".
    /// </summary>
    public static bool IsMicrosoftSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return false;
        var parts = ParseDn(subject);
        bool Is(string key) => parts.TryGetValue(key, out var v) && v.Count == 1 && v[0] == "Microsoft Corporation";
        return Is("CN") && Is("O");
    }

    /// <summary>Splits a distinguished name into its attributes (commas inside quotes kept), keys upper-case.</summary>
    public static Dictionary<string, List<string>> ParseDn(string dn)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < dn.Length; i++)
        {
            char c = dn[i];
            if (c == '\\' && i + 1 < dn.Length) { cur.Append(dn[++i]); continue; }
            if (c == '"') { quoted = !quoted; continue; }
            if ((c == ',' || c == ';' || c == '+') && !quoted) { parts.Add(cur.ToString()); cur.Clear(); continue; }
            cur.Append(c);
        }
        parts.Add(cur.ToString());
        foreach (var p in parts)
        {
            int eq = p.IndexOf('=');
            if (eq <= 0) continue;
            var key = p[..eq].Trim().ToUpperInvariant();
            var value = p[(eq + 1)..].Trim();
            if (!result.TryGetValue(key, out var list)) result[key] = list = new List<string>();
            list.Add(value);
        }
        return result;
    }

    /// <summary>What to say after the installer ran (or didn't).</summary>
    public static string Describe(VcRedistOutcome o, int exitCode, string url) => o switch
    {
        VcRedistOutcome.Installed => "The Microsoft Visual C++ Runtime is installed. Starting the AI engine…",
        VcRedistOutcome.AlreadyInstalled => "The Microsoft Visual C++ Runtime is already installed. Starting the AI engine…",
        VcRedistOutcome.RestartNeeded => "The Microsoft Visual C++ Runtime is installed; Windows may want a restart to finish. Starting the AI engine…",
        VcRedistOutcome.Cancelled => "The Microsoft Visual C++ Runtime wasn't installed (the permission prompt was declined). " + ManualText(url),
        VcRedistOutcome.Busy => "Another installation is running. Wait for it to finish, then tap Install it again.",
        _ => $"Installing the Microsoft Visual C++ Runtime didn't work (code {exitCode}). " + ManualText(url),
    };

    /// <summary>The fallback: install it yourself from Microsoft's link.</summary>
    public static string ManualText(string url) => $"You can install it yourself from {url}, then tap Try again.";

    /// <summary>What the offer says before anything is downloaded (consent).</summary>
    public const string ConsentText =
        "Install it downloads Microsoft's official Visual C++ Redistributable (about 25 MB) from microsoft.com, checks that Microsoft signed it, "
        + "and runs it. Windows asks for your permission first.";
}
