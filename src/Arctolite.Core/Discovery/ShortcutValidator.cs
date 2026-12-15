using Arctolite.Core.Models;

namespace Arctolite.Core.Discovery;

/// <summary>Validates custom shortcuts (from the editor or from an imported backup) before they can be launched.</summary>
public static class ShortcutValidator
{
    static readonly HashSet<string> BlockedSchemes = new(StringComparer.OrdinalIgnoreCase)
    { "javascript", "vbscript", "data", "file" };

    public static bool TryValidate(AppEntry e, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(e.Name)) { error = "Name is required."; return false; }
        if (e.Name.Length > 200) { error = "Name is too long."; return false; }
        if (string.IsNullOrWhiteSpace(e.Target)) { error = "Target is required."; return false; }
        if (e.Target.Length > 2048) { error = "Target is too long."; return false; }
        if (HasControl(e.Name) || HasControl(e.Target) || HasControl(e.Arguments) || HasControl(e.WorkingDirectory) || HasControl(e.IconSource))
        { error = "Shortcuts cannot contain control characters or line breaks."; return false; }
        if ((e.Arguments?.Length ?? 0) > 4096) { error = "Arguments are too long."; return false; }
        if (!Enum.IsDefined(e.Kind)) { error = "Unknown shortcut type."; return false; }

        switch (e.Kind)
        {
            case EntryKind.Website:
            case EntryKind.WebApp:
                if (!Uri.TryCreate(e.Target, UriKind.Absolute, out var web) || (web.Scheme != Uri.UriSchemeHttp && web.Scheme != Uri.UriSchemeHttps))
                { error = "Enter a full web address starting with https://"; return false; }
                break;
            case EntryKind.Uri:
            case EntryKind.ControlPanel when e.Target.Contains(':') && !e.Target.Contains('\\'):
                if (!Uri.TryCreate(e.Target, UriKind.Absolute, out var u) || BlockedSchemes.Contains(u.Scheme))
                { error = "That link type is not allowed."; return false; }
                break;
            case EntryKind.NetworkLocation:
                if (!e.Target.StartsWith(@"\\", StringComparison.Ordinal)) { error = @"Network locations look like \\server\share"; return false; }
                break;
            case EntryKind.RemoteDesktop:
                if (e.Target.IndexOfAny(new[] { '"', ' ', ';', '&', '|' }) >= 0 && !e.Target.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase))
                { error = "Enter a computer name or a .rdp file."; return false; }
                break;
            case EntryKind.Executable:
            case EntryKind.File:
            case EntryKind.Folder:
            case EntryKind.Script:
                if (e.Target.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || e.Target.Contains('"'))
                { error = "The path contains invalid characters."; return false; }
                break;
        }
        if (!string.IsNullOrEmpty(e.WorkingDirectory) && (e.WorkingDirectory.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || e.WorkingDirectory.Contains('"')))
        { error = "The working directory contains invalid characters."; return false; }
        return true;
    }

    static bool HasControl(string? s) => s is not null && s.Any(char.IsControl);
}
