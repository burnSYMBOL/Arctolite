namespace Arctolite.Core.Layout;

/// <summary>
/// Where the App Library sits among the Home pages: the last page (3.10), after every Home page, so with three pages of
/// apps the library is the fourth. (3.8–3.9 put it right after page 1.) "Index" is the position in the swipeable strip;
/// "page" is a Home page in the layout.
/// </summary>
public static class LibraryPagePosition
{
    /// <summary>The library's index in the strip: after the last Home page (0 when Home has no pages).</summary>
    public static int LibraryIndex(int homePages) => Math.Max(0, homePages);

    /// <summary>Positions in the strip: the Home pages plus the library (when it's on).</summary>
    public static int Count(int homePages, bool libraryOn) => homePages + (libraryOn ? 1 : 0);

    /// <summary>The strip index of a Home page (Home pages keep their own numbers; the library comes after them).</summary>
    public static int IndexOf(int homePage, int homePages, bool libraryOn) =>
        Math.Clamp(homePage, 0, Math.Max(0, homePages - 1));

    /// <summary>What's at a strip index: a Home page, or null for the library.</summary>
    public static int? PageAt(int index, int homePages, bool libraryOn)
    {
        if (libraryOn && index >= LibraryIndex(homePages)) return null;
        return Math.Clamp(index, 0, Math.Max(0, homePages - 1));
    }

    /// <summary>
    /// One-time remap of a resume position saved by 3.8–3.9 (library at index 1, later pages one further along) to the
    /// 3.10 strip, so nobody lands on the wrong page after updating: index 1 was the library (now after the last page),
    /// index k ≥ 2 was Home page k − 1. With the library off the index was already the page and stays.
    /// </summary>
    public static int RemapLegacyResume(int index, int homePages, bool libraryOn)
    {
        if (index < 0) return 0;
        if (!libraryOn || homePages < 1) return Math.Min(index, Math.Max(0, Count(homePages, libraryOn) - 1));
        if (index == 0) return 0;
        if (index == 1) return LibraryIndex(homePages);
        return Math.Clamp(index - 1, 0, homePages - 1);
    }
}
