using System.Globalization;

namespace Arctolite.Core.Install;

/// <summary>
/// The product version as the build stamps it (Directory.Build.props &lt;Version&gt; → AssemblyInformationalVersion,
/// e.g. "3.7.0+abc123"), cleaned for comparisons and shown short for people ("3.7"). Pure, so it's tested.
/// </summary>
public static class ProductVersion
{
    /// <summary>
    /// "3.7.0" from the informational version (the "+commit" suffix dropped), else from the assembly version
    /// ("3.7.0.0" → "3.7.0"), else "0.0.0" — never a made-up "1.0".
    /// </summary>
    public static string Clean(string? informational, Version? assembly)
    {
        var s = informational?.Split('+')[0].Trim();
        if (!string.IsNullOrEmpty(s) && char.IsDigit(s[0])) return s;
        if (assembly is not null && assembly.Major + assembly.Minor + Math.Max(0, assembly.Build) > 0)
            return $"{assembly.Major}.{assembly.Minor}.{Math.Max(0, assembly.Build)}";
        return "0.0.0";
    }

    /// <summary>For people: "3.7" for 3.7.0, "3.7.1" for 3.7.1; a pre-release keeps its tag ("3.8.0-beta" → "3.8 beta").</summary>
    public static string Display(string version)
    {
        var dash = version.IndexOf('-');
        string core = dash < 0 ? version : version[..dash], tag = dash < 0 ? "" : " " + version[(dash + 1)..];
        var parts = core.Split('.');
        if (parts.Length >= 3 && parts[2] == "0" && (parts.Length == 3 || parts[3] == "0")) core = parts[0] + "." + parts[1];
        else if (parts.Length == 4 && parts[3] == "0") core = string.Join('.', parts.Take(3));
        return core + tag;
    }

    /// <summary>The build date stamped into the exe ("yyyy-MM-dd", AssemblyMetadata "BuildDate"); null when missing or unreadable.</summary>
    public static DateTime? BuildDate(string? stamped) =>
        DateTime.TryParseExact(stamped, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d.Date : null;
}
