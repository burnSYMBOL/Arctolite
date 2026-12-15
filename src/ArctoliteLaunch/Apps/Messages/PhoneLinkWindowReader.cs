using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// Reads an iPhone's conversations off Phone Link's own window with UI Automation, for when Phone Link keeps them in
/// no readable database (Phone Link for iOS gets them over Bluetooth, and newer Phone Link builds encrypt their
/// stores). Read-only and gentle:
/// <list type="bullet">
/// <item>it never opens, restores or brings Phone Link forward: no window, nothing read (the app says so); when
/// selecting a conversation makes Phone Link activate itself, <see cref="ForegroundKeeper"/> hands the foreground
/// straight back and re-minimises Phone Link if it was minimised;</item>
/// <item>it only selects Phone Link's Messages page when that isn't showing, and a conversation in Phone Link's list
/// only when the user opens that conversation here (to read its bubbles);</item>
/// <item>it reads fully only while an Arctolite Messages window is on screen; with no window on screen (and
/// notifications on) it only re-reads the conversation list it already found (<see cref="WindowReadMode.Background"/>):
/// nothing selected, scrolled or realised. One automation at a time with sending; it never types or presses anything
/// else.</item>
/// <item>between full reads it re-reads just the two lists it found last time (<see cref="WindowReadMode.Light"/>), a
/// much smaller snapshot, so <see cref="MessagesStore"/> can look every few seconds and when
/// <see cref="PhoneLinkEvents"/> says Phone Link's window changed.</item>
/// </list>
/// The window is snapshotted in UI Automation's raw view (<see cref="UiSnapshot"/>) and made sense of by
/// <see cref="PhoneLinkUiTree"/> (tested with made-up trees): items inside groups, items whose words are in Text
/// children, virtualised items realised when none are. Phone Link lists only what's on screen, so long histories show
/// their newest part.
/// </summary>
public enum WindowReadMode
{
    /// <summary>The whole window: finds the lists, selects Phone Link's Messages page and the open conversation if needed.</summary>
    Full,
    /// <summary>Just the lists found last time (falls back to a full read when it can't).</summary>
    Light,
    /// <summary>No Messages window on screen: the conversation list only, never selecting, scrolling or realising anything.</summary>
    Background,
}

public static class PhoneLinkWindowReader
{
    /// <summary>What the last read did (for the diagnostics: counts and element ids, never names or text).</summary>
    public static string Status { get; private set; } = "not used";

    /// <summary>The last read's outline of Phone Link's window (<see cref="PhoneLinkUiTree.StructureDump"/>: no names or text).</summary>
    public static string? LastStructure { get; private set; }

    /// <summary>Phone Link's window is there (any state).</summary>
    public static bool WindowFound()
    {
        try { return PhoneLinkSender.FindWindow() is not null; } catch (Exception) { return false; }
    }

    public sealed record Result(bool WindowFound, List<UiConversation> Conversations, Dictionary<long, IReadOnlyList<UiMessage>> Threads, string? Problem)
    {
        /// <summary>Nothing was read because sending (or another read) had Phone Link's window: try again later, change nothing.</summary>
        public bool Busy { get; init; }
    }

    /// <summary>Phone Link's window as last read (the event watcher subscribes to it).</summary>
    internal static AutomationElement? LastWindow { get; private set; }
    /// <summary>Its window handle (read on the worker thread, so the UI thread never asks Phone Link).</summary>
    internal static int LastWindowHandle { get; private set; }

    // The lists found by the last full read: the light re-read snapshots just these.
    static AutomationElement? _convList, _msgList;
    static int _convListWindow;
    /// <summary>The conversation whose bubbles <see cref="_msgList"/> showed at the last full read.</summary>
    static string? _msgListTitle;

    /// <summary>
    /// Phone Link shows that conversation: its item is selected, or (items that can't say whether they're selected)
    /// it's the one the last full read opened.
    /// </summary>
    static bool Showing(UiNode item, string title) => item.Selected == true || item.Selected is null && _msgList is not null && _msgListTitle == title;

    /// <summary>
    /// Reads the conversation list and, when <paramref name="openTitle"/> is given, that conversation's bubbles
    /// (selecting it in Phone Link if it isn't the open one). Runs on a worker thread; never throws.
    /// </summary>
    public static async Task<Result> ReadAsync(PhoneLinkUiNames names, string? openTitle, CancellationToken ct = default, WindowReadMode mode = WindowReadMode.Full)
    {
        var wait = mode == WindowReadMode.Full ? TimeSpan.FromSeconds(2) : TimeSpan.Zero;
        if (!await PhoneLinkSender.OneAtATime.WaitAsync(wait, ct).ConfigureAwait(false))
            return new Result(true, new(), new(), "busy sending") { Busy = true };
        try
        {
            return await Task.Run(() =>
            {
                var n = names.WithDefaults();
                if (mode != WindowReadMode.Full && ReadLight(n, mode == WindowReadMode.Background ? null : openTitle, mode, ct) is { } light) return light;
                return Read(n, mode == WindowReadMode.Background ? null : openTitle, ct, mode);
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return new Result(false, new(), new(), "cancelled"); }
        catch (Exception ex) { Status = "error: " + ex.GetType().Name; Log.Warn("[PhoneLinkWindowReader] " + ex.Message); return new Result(false, new(), new(), ex.Message); }
        finally { PhoneLinkSender.OneAtATime.Release(); }
    }

    /// <summary>A fresh outline of Phone Link's window for the diagnostics (nothing selected or pressed). Never throws.</summary>
    public static async Task<string?> DumpAsync(PhoneLinkUiNames names)
    {
        if (!await PhoneLinkSender.OneAtATime.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false)) return LastStructure;
        try
        {
            return await Task.Run(() =>
            {
                var window = PhoneLinkSender.FindWindow();
                if (window is null) return "(Phone Link's window not found)";
                var snap = UiSnapshot.Take(window);
                if (snap is null) return "(Phone Link's window went away)";
                var found = PhoneLinkUiTree.FindConversationList(snap.Root, names.WithDefaults(), DateTime.Now);
                return LastStructure = Outline(window, snap, found);
            }).ConfigureAwait(false);
        }
        catch (Exception ex) { return "(outline failed: " + ex.GetType().Name + ")"; }
        finally { PhoneLinkSender.OneAtATime.Release(); }
    }

    /// <summary>
    /// The light re-read: snapshots only the conversation list (and, for <paramref name="openTitle"/>, the message list)
    /// found by the last full read. It never selects anything: when Phone Link shows another conversation, only the list
    /// is read. Null when it can't (nothing found yet, the lists went away or show nothing): then the caller does a full
    /// read (in the background, one that selects nothing).
    /// </summary>
    static Result? ReadLight(PhoneLinkUiNames names, string? openTitle, WindowReadMode mode, CancellationToken ct)
    {
        var convEl = _convList;
        if (convEl is null) return null;
        var sw = Stopwatch.StartNew();
        var window = PhoneLinkSender.FindWindow();
        if (window is null) { Forget(); Status = "Phone Link's window not found"; return new Result(false, new(), new(), "Phone Link's window isn't open."); }
        if (Handle(window) != _convListWindow) { Forget(); return null; } // Phone Link restarted: find the lists again
        var now = DateTime.Now;
        var snap = UiSnapshot.Take(convEl);
        if (snap is null) { Forget(); return null; }
        var items = PhoneLinkUiTree.ConversationItems(snap.Root, now);
        if (items.Count == 0) return null;
        var convs = new List<UiConversation>();
        foreach (var it in items)
            if (PhoneLinkUiParse.ParseConversation(PhoneLinkUiTree.ItemText(it), now) is { } c) convs.Add(c);
        if (convs.Count == 0) return null;
        ct.ThrowIfCancellationRequested();

        var threads = new Dictionary<long, IReadOnlyList<UiMessage>>();
        string thread = "";
        if (!string.IsNullOrWhiteSpace(openTitle))
        {
            // Only when Phone Link already shows that conversation: selecting one is the full read's job, done when
            // the user opens a conversation here, never on a poll (that would fight someone using Phone Link itself).
            var item = PhoneLinkUiTree.ItemFor(items, openTitle, now);
            if (item is null || !Showing(item, openTitle)) thread = "; open thread not the one Phone Link shows";
            else
            {
                if (_msgList is not { } msgEl) return null; // the full read finds it (nothing to select)
                var msnap = UiSnapshot.Take(msgEl);
                if (msnap is null) { _msgList = null; return null; }
                var bubbles = PhoneLinkUiTree.ReadBubblesIn(msnap.Root, openTitle, now);
                if (bubbles.Count == 0) return null;
                threads[PhoneLinkUiParse.ThreadIdFor(openTitle)] = bubbles;
                thread = $"; open thread: {bubbles.Count} bubble(s) from {msnap.Count} element(s)";
            }
        }
        LastWindow = window;
        LastWindowHandle = _convListWindow;
        Status = $"{DateTime.Now:HH:mm:ss} {(mode == WindowReadMode.Background ? "background" : "light")} re-read: {snap.Count} list element(s), " +
                 $"{items.Count} conversation item(s), read {convs.Count} conversation(s){thread}; {sw.ElapsedMilliseconds} ms";
        return new Result(true, convs, threads, null);
    }

    static void Forget() { _convList = _msgList = null; _convListWindow = 0; _msgListTitle = null; }

    static int Handle(AutomationElement window)
    {
        try { return window.Current.NativeWindowHandle; } catch (Exception) { return 0; }
    }

    /// <summary>
    /// The full read. Only <see cref="WindowReadMode.Full"/> (the user opened Messages or a conversation) selects Phone
    /// Link's Messages page or a conversation; a light read that fell back here selects nothing (so polling never fights
    /// someone using Phone Link), and a background one doesn't realise items either.
    /// </summary>
    static Result Read(PhoneLinkUiNames names, string? openTitle, CancellationToken ct, WindowReadMode mode = WindowReadMode.Full)
    {
        bool background = mode == WindowReadMode.Background, select = mode == WindowReadMode.Full;
        var sw = Stopwatch.StartNew();
        var window = PhoneLinkSender.FindWindow();
        if (window is null) { Forget(); Status = "Phone Link's window not found"; return new Result(false, new(), new(), "Phone Link's window isn't open."); }
        LastWindow = window;
        LastWindowHandle = Handle(window);
        var state = WindowState(window);
        var now = DateTime.Now;

        var snap = UiSnapshot.Take(window);
        if (snap is null) { Status = "Phone Link's window went away"; return new Result(false, new(), new(), "Phone Link's window closed while it was read."); }
        var found = PhoneLinkUiTree.FindConversationList(snap.Root, names, now);
        var notes = new List<string>();

        // In the background nothing is selected, scrolled or realised: whatever Phone Link shows is read as it is.
        if (select && found.Items.Count == 0 && !NamedList(found, names))
        {
            // Not on the Messages page (or it isn't drawn): select it (once), without bringing the window forward.
            var nav = snap.Root.Descendants().FirstOrDefault(n => n.Type is "ListItem" or "TabItem" or "Button" or "Hyperlink" or "MenuItem" or "RadioButton"
                                                                   && PhoneLinkSendLogic.MatchesControl(n.Name, n.AutomationId, names.MessagesTab));
            bool navSelected = false;
            if (nav is not null && nav.Selected != true)
                using (ForegroundKeeper.For(window)) navSelected = PhoneLinkSender.Activate(snap.Element(nav));
            PhoneLinkEvents.IgnoreOwnChanges();
            if (navSelected)
            {
                notes.Add("selected the Messages page");
                Thread.Sleep(800);
                snap = UiSnapshot.Take(window) ?? snap;
                found = PhoneLinkUiTree.FindConversationList(snap.Root, names, now);
            }
        }
        if (!background && found.List is not null && found.Items.Count == 0)
        {
            // A virtualised list with nothing realised (Phone Link minimised, or not laid out yet): ask for its items.
            int realised = Realise(snap.Element(found.List), ct);
            PhoneLinkEvents.IgnoreOwnChanges();
            notes.Add($"realised {realised} item(s)");
            if (realised > 0)
            {
                Thread.Sleep(300);
                snap = UiSnapshot.Take(window) ?? snap;
                found = PhoneLinkUiTree.FindConversationList(snap.Root, names, now);
            }
        }
        ct.ThrowIfCancellationRequested();

        var convs = new List<UiConversation>();
        foreach (var it in found.Items)
            if (PhoneLinkUiParse.ParseConversation(PhoneLinkUiTree.ItemText(it), now) is { } c) convs.Add(c);

        var threads = new Dictionary<long, IReadOnlyList<UiMessage>>();
        if (!string.IsNullOrWhiteSpace(openTitle) && found.List is not null)
        {
            long tid = PhoneLinkUiParse.ThreadIdFor(openTitle);
            if (PhoneLinkUiTree.ItemFor(found.Items, openTitle, now) is { } item)
            {
                bool selected = select ? item.Selected == true : Showing(item, openTitle);
                bool opened = false;
                // Selecting it can bring Phone Link forward: the keeper gives Arctolite the foreground back and
                // leaves Phone Link minimised if it was.
                if (!selected && select) { using (ForegroundKeeper.For(window)) opened = Open(snap.Element(item)); PhoneLinkEvents.IgnoreOwnChanges(); }
                if (opened)
                {
                    Thread.Sleep(700);
                    snap = UiSnapshot.Take(window) ?? snap;
                    found = PhoneLinkUiTree.FindConversationList(snap.Root, names, now);
                }
                if (!selected && !opened)
                    // Phone Link shows another conversation: its bubbles aren't this one's.
                    notes.Add(select ? "open thread couldn't be selected" : "open thread not the one Phone Link shows (polling selects nothing)");
                else
                {
                    var bubbles = PhoneLinkUiTree.ReadBubbles(snap.Root, found.List, openTitle, names, now);
                    // Remembered for the light re-read (only when the bubbles come from a list, not loose text).
                    var msgList = PhoneLinkUiTree.FindMessageList(snap.Root, found.List, names);
                    _msgList = msgList is not null && bubbles.Count > 0 ? snap.Element(msgList) : null;
                    _msgListTitle = _msgList is null ? null : openTitle;
                    if (bubbles.Count > 0) threads[tid] = bubbles;
                    notes.Add($"open thread: {bubbles.Count} bubble(s){(selected ? "" : " (selected it)")}");
                }
            }
            else notes.Add("open thread not in Phone Link's list");
        }

        if (found.List is not null && found.Items.Count > 0) { _convList = snap.Element(found.List); _convListWindow = Handle(window); }
        else Forget();
        LastStructure = Outline(window, snap, found);
        var listDesc = found.List is null ? "none" : PhoneLinkUiTree.Describe(found.List);
        int allItems = found.List is null ? 0 : PhoneLinkUiTree.Items(found.List).Count;
        Status = $"{DateTime.Now:HH:mm:ss} {(background ? "background " : "")}window {state}; {snap.Count} elements{(snap.Walked ? " (walked)" : "")}; list [{listDesc}] picked {found.Why}; " +
                 $"{allItems} item(s), {found.Items.Count} conversation item(s); read {convs.Count} conversation(s)" +
                 (notes.Count > 0 ? "; " + string.Join("; ", notes) : "") + $"; {sw.ElapsedMilliseconds} ms";
        string? problem = null;
        if (convs.Count == 0)
            problem = found.List is null ? "Phone Link's conversation list wasn't found. Open Messages in Phone Link."
                : state == "Minimized" ? "Phone Link is minimised and shows Messages no conversations. Restore it (it can stay behind other windows) and keep it on its Messages page."
                : "Phone Link's window lists no conversations. Keep Phone Link on its Messages page.";
        return new Result(true, convs, threads, problem);
    }

    static bool NamedList(UiConversationList found, PhoneLinkUiNames names) =>
        found.List is { } l && PhoneLinkSendLogic.MatchesControl(l.Name, l.AutomationId, names.ConversationList);

    internal static string WindowState(AutomationElement window)
    {
        try { return PhoneLinkSender.Pattern<WindowPattern>(window, WindowPattern.Pattern)?.Current.WindowVisualState.ToString() ?? "?"; }
        catch (Exception) { return "?"; }
    }

    /// <summary>
    /// Asks a virtualised list for its first items (ItemContainerPattern) and realises them (VirtualizedItemPattern),
    /// so UI Automation shows them. Then scrolls back to the first. Returns how many items it found.
    /// </summary>
    internal static int Realise(AutomationElement list, CancellationToken ct, int max = 25)
    {
        var icp = PhoneLinkSender.Pattern<ItemContainerPattern>(list, ItemContainerPattern.Pattern);
        if (icp is null) return 0;
        int n = 0;
        AutomationElement? first = null, cur = null;
        try
        {
            for (; n < max; n++)
            {
                ct.ThrowIfCancellationRequested();
                cur = icp.FindItemByProperty(cur, null, null);
                if (cur is null) break;
                first ??= cur;
                if (PhoneLinkSender.Pattern<VirtualizedItemPattern>(cur, VirtualizedItemPattern.Pattern) is { } v)
                {
                    try { v.Realize(); } catch (InvalidOperationException) { }
                }
            }
            if (first is not null && PhoneLinkSender.Pattern<ScrollItemPattern>(first, ScrollItemPattern.Pattern) is { } s)
                try { s.ScrollIntoView(); } catch (InvalidOperationException) { }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException)
        {
            PhoneLinkSender.Note("realise", ex.GetType().Name + " after " + n + " item(s)");
        }
        return n;
    }

    /// <summary>
    /// Opens a conversation in Phone Link: scrolls its item into view, then selects it (SelectionItemPattern; Invoke
    /// only for an item that can't be selected). Never focuses anything; callers wrap it in a <see cref="ForegroundKeeper"/>.
    /// </summary>
    internal static bool Open(AutomationElement item)
    {
        if (PhoneLinkSender.Pattern<VirtualizedItemPattern>(item, VirtualizedItemPattern.Pattern) is { } v)
            try { v.Realize(); } catch (Exception) { }
        if (PhoneLinkSender.Pattern<ScrollItemPattern>(item, ScrollItemPattern.Pattern) is { } s)
            try { s.ScrollIntoView(); } catch (Exception) { }
        return PhoneLinkSender.Activate(item);
    }

    /// <summary>The diagnostics' outline: the window to depth 6, then every list (where it sits and its own subtree to depth 6).</summary>
    static string Outline(AutomationElement window, UiSnapshot snap, UiConversationList found)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"window state {WindowState(window)}, {snap.Count} element(s){(snap.Walked ? " (walked one by one)" : "")}");
        sb.Append(PhoneLinkUiTree.StructureDump(snap.Root, 6, 160));
        int i = 0;
        foreach (var l in snap.Root.Descendants().Where(PhoneLinkUiTree.IsList).Take(6))
        {
            i++;
            var path = new List<string>();
            for (var p = l.Parent; p is not null && path.Count < 12; p = p.Parent) path.Insert(0, p.Type + (p.AutomationId.Length > 0 ? "#" + PhoneLinkUiTree.SafeId(p.AutomationId) : ""));
            sb.AppendLine();
            sb.AppendLine($"List {i}{(ReferenceEquals(l, found.List) ? " (taken as the conversation list: " + found.Why + ")" : "")}, under {string.Join(" > ", path)}:");
            sb.Append(PhoneLinkUiTree.StructureDump(l, 6, 80));
        }
        if (i == 0) sb.AppendLine("No List element anywhere in the window.");
        return sb.ToString();
    }
}
