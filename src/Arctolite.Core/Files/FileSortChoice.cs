using Arctolite.Core.Settings;

namespace Arctolite.Core.Files;

// NO UI here: compiled into the tests.

/// <summary>The sort chips' rules (Arctolite Files and its picker): tap a chip to sort by it, tap the chosen one again to flip the direction.</summary>
public static class FileSortChoice
{
    /// <summary>The chips, in the order shown.</summary>
    public static readonly FilesSort[] All = { FilesSort.Name, FilesSort.Date, FilesSort.Type, FilesSort.Size };

    public static string Label(FilesSort s) => s switch
    {
        FilesSort.Date => "Date modified",
        FilesSort.Type => "Type",
        FilesSort.Size => "Size",
        _ => "Name",
    };

    /// <summary>The direction a sort starts in: newest and biggest first, A to Z otherwise.</summary>
    public static bool StartsDescending(FilesSort s) => s is FilesSort.Date or FilesSort.Size;

    /// <summary>Applies a tap on a chip: a new sort starts in its usual direction, the current one flips.</summary>
    public static void Tap(FilesSettings fs, FilesSort s)
    {
        if (fs.Sort == s) fs.SortDescending = !fs.SortDescending;
        else { fs.Sort = s; fs.SortDescending = StartsDescending(s); }
    }

    /// <summary>What the direction means in words ("Newest first"), for the chip's spoken name and tooltip.</summary>
    public static string Direction(FilesSort s, bool descending) => s switch
    {
        FilesSort.Date => descending ? "Newest first" : "Oldest first",
        FilesSort.Size => descending ? "Largest first" : "Smallest first",
        _ => descending ? "Z to A" : "A to Z",
    };

    /// <summary>"Sorted by Date modified, newest first".</summary>
    public static string Describe(FilesSettings fs) => "Sorted by " + Label(fs.Sort) + ", " + Direction(fs.Sort, fs.SortDescending).ToLowerInvariant().Replace("a to z", "A to Z").Replace("z to a", "Z to A");
}
