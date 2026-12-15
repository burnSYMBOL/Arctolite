namespace Arctolite.Core.Discovery;

/// <summary>How the App Library lists apps: category folders (the default), or one list in an order.</summary>
public enum LibraryOrder { Categories, AToZ, MostUsed, RecentlyAdded }

/// <summary>Which apps the App Library shows.</summary>
public enum LibraryFilter { All, Arctolite, Windows }

/// <summary>What the App Library sorts and filters on, per app.</summary>
public readonly record struct LibraryItem(string Id, string Name, bool IsArctolite, int LaunchCount, DateTime? LastLaunched, DateTime? FirstSeen);

/// <summary>The App Library's sort and filter chips, as pure logic.</summary>
public static class LibrarySort
{
    public static bool Passes(LibraryItem i, LibraryFilter f) => f switch
    {
        LibraryFilter.Arctolite => i.IsArctolite,
        LibraryFilter.Windows => !i.IsArctolite,
        _ => true,
    };

    /// <summary>
    /// Filters, then orders: A–Z by name; Most used by launches (then the latest launch, then A–Z); Recently added by
    /// when the library first saw the app (newest first; apps never stamped last, A–Z). Categories keeps A–Z here
    /// (the folders do their own order).
    /// </summary>
    public static List<LibraryItem> Apply(IEnumerable<LibraryItem> items, LibraryOrder order, LibraryFilter filter, StringComparer? names = null)
    {
        var cmp = names ?? StringComparer.CurrentCultureIgnoreCase;
        var list = items.Where(i => Passes(i, filter));
        return (order switch
        {
            LibraryOrder.MostUsed => list.OrderByDescending(i => i.LaunchCount).ThenByDescending(i => i.LastLaunched ?? DateTime.MinValue).ThenBy(i => i.Name, cmp),
            LibraryOrder.RecentlyAdded => list.OrderByDescending(i => i.FirstSeen ?? DateTime.MinValue).ThenBy(i => i.Name, cmp),
            _ => list.OrderBy(i => i.Name, cmp),
        }).ToList();
    }

    /// <summary>The words on the chips.</summary>
    public static string Label(LibraryOrder o) => o switch
    {
        LibraryOrder.AToZ => "A–Z", LibraryOrder.MostUsed => "Most used", LibraryOrder.RecentlyAdded => "Recently added", _ => "Categories",
    };

    public static string Label(LibraryFilter f) => f switch { LibraryFilter.Arctolite => "Arctolite", LibraryFilter.Windows => "Windows apps", _ => "All" };
}
