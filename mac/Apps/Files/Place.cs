using Arctolite.Core.Files;
using Arctolite.Files;

namespace Arctolite.UI;

/// <summary>
/// Where a tab is: a folder's path, or one of the places that aren't folders: "tag:3" (a colour), "tag:=Work" (any other tag), "trash:", "recent:" (opened lately), "smart:name" (a smart
/// folder), "find:words" (found everywhere), "zip:/path/a.zip|inner/folder" (inside an archive).
/// </summary>
public static class Place
{
    public const string Trash = "trash:", Recent = "recent:";
    public static bool IsFolder(string p) => p.StartsWith('/'); public static bool IsZip(string p) => p.StartsWith("zip:");
    public static string Zip(string archive, string inside = "") => $"zip:{archive}|{inside.Trim('/')}";
    public static (string Archive, string Inside) InZip(string p) { int at = p.LastIndexOf('|'); return (p[4..at], p[(at + 1)..]); }
    public static SmartFolder? Smart(string p) => p.StartsWith("smart:") ? FilesApp.Settings.Files.SmartFolders!.FirstOrDefault(f => f.Name == p[6..]) : null;
    public static string Title(string p) => p == Spots.Home ? "Home" : p == "/" ? "Macintosh HD" : p == Spots.Cloud ? "iCloud Drive" : IsFolder(p) ? Names.Shown(Disk.Name(p)) : p == Trash ? "Trash" : p == Recent ? "Recent" : p.StartsWith("tag:=") ? p[5..] : p.StartsWith("tag:") ? FilesApp.Settings.Files.TagNames[int.Parse(p[4..])] : p.StartsWith("smart:") ? p[6..] : p.StartsWith("find:") ? $"“{p[5..]}” everywhere" : InZip(p) is var (a, i) ? i.Length > 0 ? i[(i.LastIndexOf('/') + 1)..] : Names.Shown(Disk.Name(a)) : p;
    public static string Icon(string p) => p == Spots.Home ? "sf:house" : p == "/" ? "sf:internaldrive" : p == Spots.Cloud ? "sf:icloud" : IsFolder(p) ? p.StartsWith("/Volumes/") && p.Count(c => c == '/') == 2 ? "sf:externaldrive" : "sf:folder" : p == Trash ? "sf:trash" : p == Recent ? "sf:clock" : p.StartsWith("tag:") ? "sf:tag" : p.StartsWith("smart:") ? "sf:line.3.horizontal.decrease.circle" : p.StartsWith("find:") ? "sf:magnifyingglass" : "sf:doc.zipper";
    /// <summary>The place one step up; null at the top.</summary>
    public static string? Up(string p) => p == "/" || p.StartsWith("/Volumes/") && p.Count(c => c == '/') == 2 ? null : IsFolder(p) ? TrashCan.IsTrash(Disk.Parent(p)) ? Trash : Disk.Parent(p) : IsZip(p) && InZip(p) is var (a, i) ? i.Length == 0 ? Disk.Parent(a) : Zip(a, i.Contains('/') ? i[..i.LastIndexOf('/')] : "") : null;
    /// <summary>Its way from the top, for the path bar: from Home or the drive on.</summary>
    public static List<string> Way(string p) { var l = new List<string>(); for (string? at = p; at is not null; at = Up(at)) { l.Insert(0, at); if (at == Spots.Home || at == Spots.Cloud || l.Count > 60) break; } return l; }
}
