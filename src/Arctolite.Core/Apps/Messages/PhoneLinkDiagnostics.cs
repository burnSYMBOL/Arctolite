using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Messages;

/// <summary>One linked phone in the diagnostics: no name (it can be a person's), only a short id and what was found.</summary>
public sealed record DeviceDiagnostics(string ShortId, PhoneKind Kind, string KindReason, DateTime LastWriteUtc, IReadOnlyList<DbFileInfo> Files, string? SourceFile, int Messages, int Conversations, bool Encrypted = false);

/// <summary>
/// What Messages found on this PC, for the user to copy and send when it doesn't work. Privacy: only file and table
/// names, sizes, counts and errors — never message text, phone numbers, contact or phone names. Paths are shown
/// relative to the user's profile.
/// </summary>
public sealed class PhoneLinkDiagnostics
{
    public string AppVersion { get; init; } = "";
    public string Os { get; init; } = "";
    public bool PackageFound { get; init; }
    public string PackageFolder { get; init; } = "";
    public bool PhoneLinkRunning { get; init; }
    public bool PhoneLinkWindow { get; init; }
    public List<string> MetadataFiles { get; init; } = new();
    public List<DeviceDiagnostics> Devices { get; init; } = new();
    public string? SelectedDevice { get; init; }
    /// <summary>Where the shown messages come from: "database (phone.db)", "Phone Link's window", "nothing".</summary>
    public string Source { get; init; } = "nothing";
    public string? WindowReader { get; init; }
    /// <summary>
    /// Phone Link's window as UI Automation shows it: control types, class names, automation ids and child counts only
    /// (<see cref="PhoneLinkUiTree.StructureDump"/>; never names or text).
    /// </summary>
    public string? WindowStructure { get; init; }
    public string? LastError { get; init; }
    public DateTime TakenUtc { get; init; } = DateTime.UtcNow;

    /// <summary>The last 4 characters of a device id (enough to tell phones apart in a report).</summary>
    public static string ShortId(string id) => "…" + (id.Length > 4 ? id[^4..] : id);

    /// <summary>
    /// Takes everything that could identify a person out of a line: the user's profile path, e-mail addresses and
    /// anything that looks like a phone number.
    /// </summary>
    public static string Scrub(string? text, string? userProfile = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        userProfile ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var s = text;
        if (!string.IsNullOrEmpty(userProfile)) s = s.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        s = Regex.Replace(s, @"([\\/](Users|home)[\\/])[^\\/\s]+", "$1<user>", RegexOptions.IgnoreCase); // a Windows user name is often a real name
        s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.-]+", "<email>");
        // Phone-number-like runs (7+ digits with optional separators), but not GUIDs, versions or byte counts in words.
        s = Regex.Replace(s, @"(?<![\w-])\+?\d[\d\s().-]{5,}\d(?![\w-])", m => PhoneNumbers.Digits(m.Value).Length >= 7 && !m.Value.Contains('.') ? "<number>" : m.Value);
        return s;
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("Arctolite Messages diagnostics");
        sb.AppendLine("(no message text, phone numbers or names are included)");
        sb.AppendLine($"Taken: {TakenUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", inv)}");
        if (AppVersion.Length > 0) sb.AppendLine("App: " + AppVersion);
        if (Os.Length > 0) sb.AppendLine("Windows: " + Os);
        sb.AppendLine();
        sb.AppendLine($"Phone Link package: {(PackageFound ? "found" : "NOT found")} ({Scrub(PackageFolder)})");
        sb.AppendLine($"Phone Link running: {(PhoneLinkRunning ? "yes" : "no")}; its window: {(PhoneLinkWindow ? "found" : "not found")}");
        sb.AppendLine($"Device metadata files: {(MetadataFiles.Count == 0 ? "none" : string.Join(", ", MetadataFiles.Select(f => Scrub(f))))}");
        sb.AppendLine($"Linked phones: {Devices.Count}" + (Devices.Count == 0 ? "" : " — " + string.Join(", ", Devices.GroupBy(d => d.Kind).Select(g => $"{g.Count()} {KindName(g.Key)}"))));
        foreach (var d in Devices)
        {
            sb.AppendLine();
            sb.AppendLine($"Phone {d.ShortId}{(d.ShortId == SelectedDevice ? " (shown)" : "")}: {KindName(d.Kind)} ({d.KindReason})");
            sb.AppendLine($"  Last change: {(d.LastWriteUtc == DateTime.MinValue ? "?" : d.LastWriteUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", inv))}");
            sb.AppendLine($"  Messages read: {d.Messages} in {d.Conversations} conversation(s)" + (d.SourceFile is null ? "" : $" from {d.SourceFile}"));
            if (d.Files.Count == 0) sb.AppendLine("  Database files: none");
            foreach (var f in d.Files)
            {
                sb.Append($"  {Scrub(f.File)} ({Size(f.Bytes)}{(f.HasWal ? ", +wal" : "")})");
                if (f.Messages >= 0) sb.Append($", messages: {f.Messages}");
                if (f.Error is not null) sb.Append($", error: {Scrub(f.Error)}");
                sb.AppendLine();
                if (f.Tables.Count > 0) sb.AppendLine("    tables: " + string.Join(", ", f.Tables));
            }
            if (d.Encrypted)
                sb.AppendLine("  => Phone Link encrypts this phone's databases on this PC, so they can't be read (and aren't tried any more): messages come from Phone Link's window.");
        }
        sb.AppendLine();
        sb.AppendLine("Showing messages from: " + Source);
        if (WindowReader is not null) sb.AppendLine("Window reader: " + Scrub(WindowReader));
        sb.AppendLine("Last error: " + (string.IsNullOrWhiteSpace(LastError) ? "none" : Scrub(LastError)));
        if (!string.IsNullOrWhiteSpace(WindowStructure))
        {
            sb.AppendLine();
            sb.AppendLine("Phone Link's window (UI Automation structure: types, classes, ids, child counts; no names or text):");
            sb.Append(Scrub(WindowStructure));
            if (!WindowStructure.EndsWith('\n')) sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string KindName(PhoneKind k) => k switch { PhoneKind.Android => "Android", PhoneKind.IPhone => "iPhone", _ => "unknown kind" };

    static string Size(long b) => b >= 1 << 20 ? (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : b >= 1024 ? (b / 1024) + " KB" : b + " B";
}
