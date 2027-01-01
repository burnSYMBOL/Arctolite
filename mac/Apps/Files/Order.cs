using System.Globalization;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;

namespace Arctolite.Files;

/// <summary>What a folder is sorted by. The first four are the Windows app's.</summary>
public enum SortBy { Name, Date, Size, Type, Created, Added }
public enum GroupBy { None, Kind, Date, Created, Added }
/// <summary>How one folder is shown, when that is remembered for it.</summary>
public sealed class FolderLook { public FilesView View { get; set; } public SortBy Sort { get; set; } public bool Down { get; set; } public GroupBy Group { get; set; } }

/// <summary>The words and rules of sorting and grouping.</summary>
public static class Order
{
    public static readonly SortBy[] All = [SortBy.Name, SortBy.Date, SortBy.Created, SortBy.Added, SortBy.Type, SortBy.Size];
    public static string Label(SortBy s) => s switch { SortBy.Created => "Date created", SortBy.Added => "Date added", _ => FileSortChoice.Label((FilesSort)s) };
    public static string Label(GroupBy g) => g switch { GroupBy.Kind => "Kind", GroupBy.Date => "Date modified", GroupBy.Created => "Date created", GroupBy.Added => "Date added", _ => "No groups" };
    static FilesSort Like(SortBy s) => s is SortBy.Created or SortBy.Added ? FilesSort.Date : (FilesSort)s;
    public static string Direction(SortBy s, bool down) => FileSortChoice.Direction(Like(s), down);
    public static bool StartsDown(SortBy s) => FileSortChoice.StartsDescending(Like(s));
    public static DateTime DateOf(Entry e, SortBy s) => s switch { SortBy.Created => e.Seen.Created, SortBy.Added => e.Added, _ => e.Shown_ };

    /// <summary>The group something belongs to: its place among the groups, and its name.</summary>
    public static (int At, string Name) GroupOf(Entry e, GroupBy by, DateTime today)
    {
        if (by == GroupBy.Kind) return e.IsFolder ? (0, "Folders") : e.Broken ? (9, "Other") : Kinds.Picture(e.Ext) ? (1, "Pictures") : Kinds.Film(e.Ext) ? (2, "Videos") : Kinds.Sound(e.Ext) ? (3, "Music and sounds") : e.Ext == ".pdf" ? (4, "PDFs") : Papers.Contains(e.Ext) ? (5, "Documents") : Kinds.Text(e.Ext) ? (6, "Texts and code") : e.Ext is ".dmg" or ".iso" or ".pkg" || Archives.Is(e.Path) && !e.IsPackage ? (7, "Archives and disk images") : e.Ext == ".app" ? (8, "Apps") : (9, "Other");
        var d = DateOf(e, by switch { GroupBy.Created => SortBy.Created, GroupBy.Added => SortBy.Added, _ => SortBy.Date }); if (d == default || d.Year < 1980) return (int.MaxValue, "No date"); var day = d.Date; int ago = (today - day).Days;
        if (ago < 0) return (-1, "Later than today"); if (ago == 0) return (0, "Today"); if (ago == 1) return (1, "Yesterday"); if (ago <= 7) return (2, "The last 7 days"); if (ago <= 30) return (3, "The last 30 days");
        return day.Year == today.Year ? (10 + 12 - day.Month, CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(day.Month)) : (100 + today.Year - day.Year, day.Year.ToString(CultureInfo.InvariantCulture));
    }
    static readonly HashSet<string> Papers = new(StringComparer.OrdinalIgnoreCase) { ".doc", ".docx", ".odt", ".rtf", ".rtfd", ".pages", ".xls", ".xlsx", ".ods", ".numbers", ".ppt", ".pptx", ".odp", ".key", ".epub" };

    /// <summary>Puts a sorted list into groups (each keeps its order), and says where each one starts.</summary>
    public static (List<Entry> List, List<(int Start, string Name, int Count)> Groups) Group(List<Entry> sorted, GroupBy by)
    {
        if (by == GroupBy.None || sorted.Count == 0) return (sorted, []); var today = DateTime.Today; var l = new List<Entry>(sorted.Count); var g = new List<(int, string, int)>();
        foreach (var x in sorted.Select(e => (E: e, G: GroupOf(e, by, today))).GroupBy(x => x.G).OrderBy(x => x.Key.At)) { var c = x.Select(y => y.E).ToList(); g.Add((l.Count, x.Key.Name, c.Count)); l.AddRange(c); } return (l, g);
    }
}
