namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// 3.20: the sizes in Arctolite Browser's tab strip (the Chrome/Firefox-style row of tabs under the address bar). Tabs
/// share the room up to <see cref="MaxTab"/> each, shrink to a minimum, and past that the strip scrolls sideways.
/// Pinned tabs are small icon-only tabs at the left. Touch PCs get a taller strip and wider minimums (finger targets).
/// (No WPF here: unit-tested.)
/// </summary>
public static class TabStripLayout
{
    public const double MaxTab = 240;
    /// <summary>Space between two tabs.</summary>
    public const double Gap = 2;

    public static double StripHeight(bool touch) => touch ? 48 : 40;
    public static double MinTab(bool touch) => touch ? 120 : 92;
    public static double PinnedTab(bool touch) => touch ? 52 : 44;

    public readonly record struct Sizes(double TabWidth, double PinnedWidth, bool Overflow, double ContentWidth);

    /// <summary>The width of each normal tab for <paramref name="available"/> px of strip, and whether it has to scroll.</summary>
    public static Sizes Measure(double available, int pinned, int normal, bool touch)
    {
        available = Math.Max(0, available);
        pinned = Math.Max(0, pinned);
        normal = Math.Max(0, normal);
        double pw = PinnedTab(touch);
        double fixedW = pinned * (pw + Gap);
        double room = Math.Max(0, available - fixedW);
        double w = normal == 0 ? MaxTab : Math.Clamp(Math.Floor(room / normal - Gap), MinTab(touch), MaxTab);
        double content = fixedW + normal * (w + Gap);
        return new Sizes(w, pw, content > available + 0.5, content);
    }

    /// <summary>
    /// The scroll offset that brings the item at [<paramref name="left"/>, <paramref name="left"/>+<paramref name="width"/>]
    /// into a viewport of <paramref name="viewport"/> px now scrolled to <paramref name="offset"/> (unchanged if it already shows).
    /// </summary>
    public static double ScrollToShow(double offset, double viewport, double left, double width)
    {
        if (left < offset) return Math.Max(0, left);
        if (left + width > offset + viewport) return Math.Max(0, left + width - viewport);
        return offset;
    }
}

/// <summary>
/// 3.20: the order of Arctolite Browser's tabs as the strip and the keyboard see it. The window keeps one list of every
/// tab (all groups, private ones too); the strip shows the tabs of the group showing (its pinned tabs first, at the
/// left) and the private tabs, like the tab grid. Pinned tabs always stay in front of the rest. (No WPF here: unit-tested.)
/// </summary>
public static class TabOrder
{
    /// <summary>Whether a tab is in the strip: private tabs always, the others when they're in the group showing.</summary>
    public static bool Shown(bool isPrivate, string group, string currentGroup) => isPrivate || group == currentGroup;

    /// <summary>
    /// Moves <paramref name="item"/> to position <paramref name="to"/> among the shown tabs (kept inside its block: pinned
    /// tabs among the pinned, the rest after them). Tabs not shown keep their places. False if nothing moved.
    /// </summary>
    public static bool Move<T>(List<T> all, T item, int to, Func<T, bool> shown, Func<T, bool> pinned) where T : class
    {
        var vis = all.Where(shown).ToList();
        int from = vis.IndexOf(item);
        if (from < 0) return false;
        int pinnedCount = vis.Count(pinned);
        bool p = pinned(item);
        int lo = p ? 0 : pinnedCount, hi = p ? pinnedCount - 1 : vis.Count - 1;
        if (hi < lo) return false;
        to = Math.Clamp(to, lo, hi);
        if (to == from) return false;
        vis.RemoveAt(from);
        vis.Insert(to, item);
        all.Remove(item);
        // Next to a neighbour in its own block, so pinned tabs never end up behind hidden (other group) tabs.
        if (to + 1 < vis.Count && pinned(vis[to + 1]) == p) all.Insert(all.IndexOf(vis[to + 1]), item);
        else all.Insert(all.IndexOf(vis[to - 1]) + 1, item);
        return true;
    }

    /// <summary>Where a new tab opened "to the right of" <paramref name="anchor"/> goes in the full list (after the pinned tabs for a pinned anchor).</summary>
    public static int InsertIndexAfter<T>(IReadOnlyList<T> all, T anchor, Func<T, bool> pinned) where T : class
    {
        int i = IndexOf(all, anchor);
        if (i < 0) return all.Count;
        if (pinned(anchor)) return all.Count(pinned);
        return i + 1;
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab / Ctrl+PgDn / Ctrl+PgUp: the shown tab <paramref name="delta"/> away, wrapping round.</summary>
    public static int Cycle(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        if (current < 0) return 0;
        return ((current + delta) % count + count) % count;
    }

    /// <summary>Ctrl+1…Ctrl+8: that tab if there is one (else -1); Ctrl+9: the last tab.</summary>
    public static int DigitTarget(int digit, int count)
    {
        if (count <= 0 || digit < 1 || digit > 9) return -1;
        if (digit == 9) return count - 1;
        return digit - 1 < count ? digit - 1 : -1;
    }

    /// <summary>"Close other tabs": every shown tab but <paramref name="keep"/>, except pinned tabs.</summary>
    public static List<T> Others<T>(IReadOnlyList<T> shown, T keep, Func<T, bool> pinned) where T : class =>
        shown.Where(t => !ReferenceEquals(t, keep) && !pinned(t)).ToList();

    /// <summary>"Close tabs to the right": the shown tabs after <paramref name="from"/>, except pinned tabs.</summary>
    public static List<T> ToTheRight<T>(IReadOnlyList<T> shown, T from, Func<T, bool> pinned) where T : class
    {
        int i = IndexOf(shown, from);
        return i < 0 ? new List<T>() : shown.Skip(i + 1).Where(t => !pinned(t)).ToList();
    }

    /// <summary>Where a reopened tab goes: its old place when known (clamped behind the pinned tabs), else the end.</summary>
    public static int ReopenIndex(int savedPosition, int count, int pinnedCount)
    {
        if (savedPosition < 0) return count;
        return Math.Clamp(savedPosition, Math.Min(pinnedCount, count), count);
    }

    static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return -1;
    }
}

/// <summary>The keys the tab shortcuts use (the window maps its keyboard's keys to these).</summary>
public enum TabKey { Other, T, W, F4, Tab, PageUp, PageDown, D1, D2, D3, D4, D5, D6, D7, D8, D9 }

public enum TabCommand { None, NewTab, CloseTab, ReopenClosed, Next, Previous, GoTo, MoveLeft, MoveRight }

/// <summary>3.20: Chrome's and Firefox's tab shortcuts. (No WPF here: unit-tested.)</summary>
public static class TabShortcuts
{
    /// <summary>The command for a key press; for <see cref="TabCommand.GoTo"/> the digit (1–9) too.</summary>
    public static (TabCommand Command, int Digit) Map(TabKey key, bool ctrl, bool shift, bool alt)
    {
        if (!ctrl || alt) return (TabCommand.None, 0);
        switch (key)
        {
            case TabKey.T: return (shift ? TabCommand.ReopenClosed : TabCommand.NewTab, 0);
            case TabKey.W or TabKey.F4: return (shift ? TabCommand.None : TabCommand.CloseTab, 0);
            case TabKey.Tab: return (shift ? TabCommand.Previous : TabCommand.Next, 0);
            case TabKey.PageUp: return (shift ? TabCommand.MoveLeft : TabCommand.Previous, 0);
            case TabKey.PageDown: return (shift ? TabCommand.MoveRight : TabCommand.Next, 0);
        }
        if (key >= TabKey.D1 && key <= TabKey.D9 && !shift) return (TabCommand.GoTo, key - TabKey.D1 + 1);
        return (TabCommand.None, 0);
    }
}

public enum ThumbReason
{
    /// <summary>A page finished loading (after a short settle, so late layout and images are in).</summary>
    Loaded,
    /// <summary>The address changed inside the page (single-page apps: history.pushState) or its history changed.</summary>
    PageChanged,
    /// <summary>Another tab was chosen: the last look of this one.</summary>
    Deactivated,
    /// <summary>The tab grid opened: a fresh picture of the tab showing.</summary>
    Overview,
    /// <summary>The hover preview card opened.</summary>
    Preview,
}

/// <summary>
/// 3.20: when Arctolite Browser takes a tab's thumbnail (the tab grid's cards and the strip's hover preview). Pictures
/// belong to a tab and to the page they show: a tab that goes to another address drops its picture at once (its
/// favicon shows until the new page is captured), so a card never shows another website. Captures are throttled,
/// never of a hidden, frozen or unloaded tab (its last picture stays), and small. (No WPF here: unit-tested.)
/// </summary>
public static class TabThumbPolicy
{
    /// <summary>Thumbnails are this wide (and <see cref="Aspect"/> tall: 360×450×4 bytes, about 0.6 MB each).</summary>
    public const int Width = 360;
    /// <summary>Width ÷ height of a thumbnail: the tab grid's portrait cards (the hover card shows its top part).</summary>
    public const double Aspect = 0.8;

    /// <summary>
    /// The part of a <paramref name="width"/>×<paramref name="height"/> capture kept as the thumbnail: the top of the
    /// page, centred sideways, in the cards' shape — so it's scaled down, never stretched up. (x, y, w, h) in pixels.
    /// </summary>
    public static (int X, int Y, int W, int H) Crop(int width, int height)
    {
        if (width <= 0 || height <= 0) return (0, 0, 0, 0);
        int w = (int)Math.Min(width, Math.Floor(height * Aspect));
        int h = (int)Math.Min(height, Math.Round(w / Aspect));
        return ((width - w) / 2, 0, Math.Max(1, w), Math.Max(1, h));
    }
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(800);
    /// <summary>A "fresh" capture right after another is pointless: the last one is that fresh.</summary>
    public static readonly TimeSpan FreshEnough = TimeSpan.FromMilliseconds(250);

    public enum Decision { Now, Later, Skip }

    /// <summary>How long after the event to capture.</summary>
    public static TimeSpan Delay(ThumbReason reason) => reason is ThumbReason.Loaded or ThumbReason.PageChanged ? Settle : TimeSpan.Zero;

    /// <summary>Whether to capture now, later (after the returned wait), or not at all.</summary>
    public static (Decision Decision, TimeSpan Wait) When(ThumbReason reason, DateTime now, DateTime lastCapture, bool visible, bool suspended, bool sleeping, bool minimized)
    {
        if (!visible || suspended || sleeping || minimized) return (Decision.Skip, TimeSpan.Zero);
        var since = now - lastCapture;
        if (reason is ThumbReason.Deactivated or ThumbReason.Overview or ThumbReason.Preview)
            return since >= FreshEnough ? (Decision.Now, TimeSpan.Zero) : (Decision.Skip, TimeSpan.Zero);
        return since >= MinGap ? (Decision.Now, TimeSpan.Zero) : (Decision.Later, MinGap - since);
    }

    /// <summary>The page an address is (the #fragment doesn't make another page; scheme and host ignore case).</summary>
    public static string PageKey(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        url = url.Trim();
        int hash = url.IndexOf('#');
        if (hash >= 0) url = url[..hash];
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsAbsoluteUri && u.Scheme is "http" or "https")
            return u.Scheme + "://" + u.Authority.ToLowerInvariant() + u.PathAndQuery;
        return url;
    }

    /// <summary>Whether a picture taken of <paramref name="shotUrl"/> may show for a tab now at <paramref name="currentUrl"/>.</summary>
    public static bool Matches(string? shotUrl, string? currentUrl)
    {
        var a = PageKey(shotUrl);
        return a.Length > 0 && a == PageKey(currentUrl);
    }

    /// <summary>A navigation starting to <paramref name="newUrl"/>: whether the tab's picture (of <paramref name="shotUrl"/>) goes.</summary>
    public static bool InvalidateOnNavigation(string? shotUrl, string? newUrl) => !Matches(shotUrl, newUrl);

    /// <summary>
    /// Whether a capture is (nearly) one flat colour: what a view that was just hidden can give back. Samples a grid of
    /// pixels of a 32-bit BGRA image.
    /// </summary>
    public static bool LooksBlank(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < stride * height) return true;
        int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
        const int n = 12;
        for (int yi = 0; yi < n; yi++)
        for (int xi = 0; xi < n; xi++)
        {
            int x = (int)((xi + 0.5) * width / n), y = (int)((yi + 0.5) * height / n);
            int o = y * stride + x * 4;
            if (o + 2 >= bgra.Length) continue;
            int b = bgra[o], g = bgra[o + 1], r = bgra[o + 2];
            minR = Math.Min(minR, r); maxR = Math.Max(maxR, r);
            minG = Math.Min(minG, g); maxG = Math.Max(maxG, g);
            minB = Math.Min(minB, b); maxB = Math.Max(maxB, b);
        }
        return maxR - minR < 6 && maxG - minG < 6 && maxB - minB < 6;
    }

    /// <summary>A blank picture from a tab being switched away from is dropped (the previous one of that page stays).</summary>
    public static bool Keep(ThumbReason reason, bool blank) => !(blank && reason == ThumbReason.Deactivated);
}

/// <summary>
/// 3.20: one tab's pages, so a closed tab reopened with Ctrl+Shift+T still goes Back (WebView2 can't restore a tab's
/// history itself). Follows new pages, Back/Forward and in-page (pushState) changes. (No WPF here: unit-tested.)
/// </summary>
public sealed class TabHistory
{
    public const int MaxBack = 20;
    readonly List<string> _entries = new();
    int _index = -1;

    public enum Kind { New, BackOrForward, Reload, Unknown }

    public string? Current => _index >= 0 ? _entries[_index] : null;

    /// <summary>The pages before the current one, oldest first.</summary>
    public IReadOnlyList<string> Back => _entries.Take(Math.Max(0, _index)).ToList();

    public void Navigated(string url, Kind kind)
    {
        if (string.IsNullOrEmpty(url)) return;
        if (_index >= 0 && _entries[_index] == url) return;
        if (kind == Kind.Reload) { if (_index >= 0) _entries[_index] = url; else Add(url); return; }
        if (kind != Kind.New)
        {
            if (_index > 0 && _entries[_index - 1] == url) { _index--; return; }
            if (_index + 1 < _entries.Count && _entries[_index + 1] == url) { _index++; return; }
        }
        Add(url);
    }

    /// <summary>The current page was replaced (location.replace): no new entry.</summary>
    public void Replaced(string url)
    {
        if (string.IsNullOrEmpty(url)) return;
        if (_index < 0) Add(url); else _entries[_index] = url;
    }

    void Add(string url)
    {
        if (_index + 1 < _entries.Count) _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);
        _entries.Add(url);
        _index = _entries.Count - 1;
        while (_entries.Count > MaxBack + 1) { _entries.RemoveAt(0); _index--; }
    }

    /// <summary>What a closed tab keeps: <paramref name="restored"/> (its own reopened back list) then this history's back pages.</summary>
    public static List<string> Combine(IEnumerable<string> restored, IEnumerable<string> back)
    {
        var all = restored.Concat(back).ToList();
        return all.Count > MaxBack ? all.GetRange(all.Count - MaxBack, MaxBack) : all;
    }
}
