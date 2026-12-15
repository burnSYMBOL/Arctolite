namespace Arctolite.Core.Apps.Edges;

/// <summary>
/// The Assist menu's pages: which actions go on which page, in what order. One page holds nine; with more than one
/// page each holds eight (the ninth cell is "More"). Kept in <see cref="AssistSettings.Pages"/>, with
/// <see cref="AssistSettings.Actions"/> as the flat list older versions read. Every change goes through here and leaves
/// the settings tidy (no blanks, no repeats on a page, nothing over a page's room: the extra moves to the next page).
/// </summary>
public static class AssistLayout
{
    public const int MaxPages = 6, PerPage = 8, SinglePage = 9;

    /// <summary>How many actions fit on each page when there are <paramref name="pageCount"/> pages.</summary>
    public static int Capacity(int pageCount) => pageCount <= 1 ? SinglePage : PerPage;

    /// <summary>Pages from a flat list (the old format): one page of up to nine, else pages of eight.</summary>
    public static List<List<string>> FromFlat(IEnumerable<string?>? actions)
    {
        var all = (actions ?? Array.Empty<string?>()).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).ToList();
        if (all.Count <= SinglePage) return new() { all };
        var pages = new List<List<string>>();
        for (int i = 0; i < all.Count && pages.Count < MaxPages; i += PerPage) pages.Add(all.Skip(i).Take(PerPage).ToList());
        return pages;
    }

    public static List<string> Flatten(IEnumerable<IEnumerable<string>> pages) => pages.SelectMany(p => p).ToList();

    /// <summary>The pages as they'd be after a reset.</summary>
    public static List<List<string>> Defaults() => FromFlat(EdgesConfig.DefaultAssistActions);

    /// <summary>
    /// Tidies the pages (made from <see cref="AssistSettings.Actions"/> when there are none yet): blanks and repeats on
    /// a page go, a page over its room passes the rest on to the next (adding a page while there's room for one), at
    /// least one page is kept. Then the flat list is rewritten to match.
    /// </summary>
    public static void Normalize(AssistSettings a)
    {
        var pages = (a.Pages ?? FromFlat(a.Actions))
            .Select(p => (p ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            .Take(MaxPages).ToList();
        if (pages.Count == 0) pages.Add(new());
        for (bool again = true; again;)
        {
            again = false;
            int cap = Capacity(pages.Count);
            for (int i = 0; i < pages.Count; i++)
            {
                if (pages[i].Count <= cap) continue;
                var extra = pages[i].Skip(cap).ToList();
                pages[i] = pages[i].Take(cap).ToList();
                if (i + 1 < pages.Count) pages[i + 1].InsertRange(0, extra.Where(x => !pages[i + 1].Contains(x, StringComparer.OrdinalIgnoreCase)));
                else if (pages.Count < MaxPages) { pages.Add(extra); again = true; break; } // a new page: every page now holds eight
                // (no room for another page: the rest is dropped)
            }
        }
        a.Pages = pages;
        a.Actions = Flatten(pages);
    }

    /// <summary>The pages the menu shows: the ones with something on them, each within its room.</summary>
    public static List<List<string>> Visible(AssistSettings a)
    {
        var pages = (a.Pages ?? FromFlat(a.Actions)).Select(p => (p ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList()).Where(p => p.Count > 0).ToList();
        int cap = Capacity(pages.Count);
        return pages.Select(p => p.Take(cap).ToList()).ToList();
    }

    static List<List<string>> Pages(AssistSettings a) { Normalize(a); return a.Pages!; }

    /// <summary>Is there room on this page for another action?</summary>
    public static bool HasRoom(AssistSettings a, int page)
    {
        var pages = Pages(a);
        return page >= 0 && page < pages.Count && pages[page].Count < Capacity(pages.Count);
    }

    /// <summary>Adds an action at the end of a page. False when the page is full or it's already on that page.</summary>
    public static bool Add(AssistSettings a, int page, string action)
    {
        if (string.IsNullOrWhiteSpace(action) || !HasRoom(a, page)) return false;
        var p = a.Pages![page];
        if (p.Contains(action.Trim(), StringComparer.OrdinalIgnoreCase)) return false;
        p.Add(action.Trim());
        Normalize(a);
        return true;
    }

    /// <summary>Puts another action in an item's place (false when that action is already elsewhere on the page).</summary>
    public static bool Replace(AssistSettings a, int page, int index, string action)
    {
        var pages = Pages(a);
        if (page < 0 || page >= pages.Count || index < 0 || index >= pages[page].Count || string.IsNullOrWhiteSpace(action)) return false;
        var p = pages[page];
        int at = p.FindIndex(x => string.Equals(x, action.Trim(), StringComparison.OrdinalIgnoreCase));
        if (at >= 0 && at != index) return false;
        p[index] = action.Trim();
        Normalize(a);
        return true;
    }

    public static bool Remove(AssistSettings a, int page, int index)
    {
        var pages = Pages(a);
        if (page < 0 || page >= pages.Count || index < 0 || index >= pages[page].Count) return false;
        pages[page].RemoveAt(index);
        Normalize(a);
        return true;
    }

    /// <summary>Moves an item along its page (to <paramref name="to"/>, clamped).</summary>
    public static bool Move(AssistSettings a, int page, int from, int to)
    {
        var pages = Pages(a);
        if (page < 0 || page >= pages.Count || from < 0 || from >= pages[page].Count) return false;
        var p = pages[page];
        to = Math.Clamp(to, 0, p.Count - 1);
        if (to == from) return false;
        var x = p[from];
        p.RemoveAt(from);
        p.Insert(to, x);
        Normalize(a);
        return true;
    }

    /// <summary>Moves an item to the end of another page (false when that page is full or already has it).</summary>
    public static bool MoveToPage(AssistSettings a, int page, int index, int toPage)
    {
        var pages = Pages(a);
        if (page < 0 || page >= pages.Count || index < 0 || index >= pages[page].Count || toPage < 0 || toPage >= pages.Count || toPage == page) return false;
        var x = pages[page][index];
        if (pages[toPage].Count >= Capacity(pages.Count) || pages[toPage].Contains(x, StringComparer.OrdinalIgnoreCase)) return false;
        pages[page].RemoveAt(index);
        pages[toPage].Add(x);
        Normalize(a);
        return true;
    }

    /// <summary>Adds an empty page at the end (the first page's ninth action moves on to it: "More" takes its cell).</summary>
    public static bool AddPage(AssistSettings a)
    {
        var pages = Pages(a);
        if (pages.Count >= MaxPages) return false;
        pages.Add(new());
        Normalize(a);
        return true;
    }

    /// <summary>Removes a page and what's on it (the last page left is emptied instead).</summary>
    public static bool RemovePage(AssistSettings a, int page)
    {
        var pages = Pages(a);
        if (page < 0 || page >= pages.Count) return false;
        if (pages.Count == 1) pages[0].Clear();
        else pages.RemoveAt(page);
        Normalize(a);
        return true;
    }

    /// <summary>Moves a whole page earlier or later.</summary>
    public static bool MovePage(AssistSettings a, int from, int to)
    {
        var pages = Pages(a);
        if (from < 0 || from >= pages.Count) return false;
        to = Math.Clamp(to, 0, pages.Count - 1);
        if (to == from) return false;
        var p = pages[from];
        pages.RemoveAt(from);
        pages.Insert(to, p);
        Normalize(a);
        return true;
    }

    public static void Reset(AssistSettings a)
    {
        a.Pages = Defaults();
        Normalize(a);
    }
}
