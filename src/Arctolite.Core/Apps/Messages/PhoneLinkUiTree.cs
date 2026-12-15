using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Messages;

/// <summary>A rectangle in screen pixels (Empty when the element has none, e.g. it's off screen or not laid out).</summary>
public readonly record struct UiRect(double X, double Y, double Width, double Height)
{
    public static readonly UiRect Empty = new(0, 0, 0, 0);
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
    public bool Contains(double x, double y) => !IsEmpty && x >= X && x <= Right && y >= Y && y <= Bottom;
}

/// <summary>
/// One element of Phone Link's window as UI Automation shows it (raw view), snapshotted in one go so the logic that
/// makes sense of it is pure and tested with made-up trees. <see cref="Key"/> lets the UI side find the live element
/// again to act on it (select a conversation, type into the box).
/// </summary>
public sealed class UiNode
{
    public int Key { get; init; }
    /// <summary>UI Automation's control type without "ControlType." ("List", "ListItem", "Text", "Group", "Edit"…).</summary>
    public string Type { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string AutomationId { get; init; } = "";
    /// <summary>The element's name: can hold a contact's name or a message, so never logged.</summary>
    public string Name { get; init; } = "";
    public UiRect Bounds { get; init; }
    public bool Offscreen { get; init; }
    /// <summary>SelectionItemPattern.IsSelected (null: the element can't be selected).</summary>
    public bool? Selected { get; init; }
    /// <summary>The element takes text (an editable Edit or Document).</summary>
    public bool Editable { get; init; }
    public List<UiNode> Children { get; } = new();
    public UiNode? Parent { get; private set; }

    public UiNode Add(params UiNode[] children)
    {
        foreach (var c in children) { c.Parent = this; Children.Add(c); }
        return this;
    }

    public IEnumerable<UiNode> Descendants()
    {
        var stack = new Stack<UiNode>();
        for (int i = Children.Count - 1; i >= 0; i--) stack.Push(Children[i]);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        }
    }

    public bool IsAncestorOf(UiNode other)
    {
        for (var p = other.Parent; p is not null; p = p.Parent) if (ReferenceEquals(p, this)) return true;
        return false;
    }

    public override string ToString() => $"{Type} class={ClassName} id={AutomationId}";
}

/// <summary>The conversation list Phone Link's window shows, and what was found in it.</summary>
/// <param name="List">The list element (null: none at all).</param>
/// <param name="Items">Its conversation items (direct, inside groups, any depth), in order.</param>
/// <param name="Why">How it was picked (for the status line; no names).</param>
public sealed record UiConversationList(UiNode? List, IReadOnlyList<UiNode> Items, string Why);

/// <summary>
/// Makes sense of Phone Link's window (a WinUI app) as a <see cref="UiNode"/> tree: which list holds the
/// conversations, what each item says, where the open conversation's bubbles and the message box are, and a
/// privacy-safe outline of the whole thing for the diagnostics. Phone Link's layout differs between versions, phone
/// kinds (the iPhone flavour has its own pages) and languages, so everything is found by shape as well as by name:
/// <list type="bullet">
/// <item>items are list items (or data items) at any depth below the list, so a grouped list (CollectionViewSource
/// groups: "Pinned", "Today" headers as Group elements with the items inside) works like a flat one;</item>
/// <item>an item's words come from its name, unless that's empty or a .NET type name (a data-bound item without an
/// automation name says "Microsoft.YourPhone.…ViewModel"), then from the Text elements inside it;</item>
/// <item>the navigation (Messages / Calls / Photos) is never taken for conversations.</item>
/// </list>
/// </summary>
public static class PhoneLinkUiTree
{
    static readonly string[] ItemTypes = { "ListItem", "DataItem", "TreeItem" };
    static readonly string[] ListTypes = { "List", "DataGrid", "Tree" };
    /// <summary>Phone Link's navigation and other non-conversation item words (never conversations).</summary>
    static readonly string[] NavWords = { "Messages", "Calls", "Photos", "Apps", "Contacts", "Notifications", "Settings", "Home", "Calendar", "Recent apps" };
    /// <summary>Headers that can be list items in a grouped list.</summary>
    static readonly string[] HeaderWords = { "Pinned", "Pinned conversations", "Recent", "Recent conversations", "All", "All messages", "Unread", "Older", "Earlier", "This week", "Last week" };
    static readonly Regex TypeName = new(@"^[A-Za-z_][\w`]*(\.[A-Za-z_][\w`]*)+$", RegexOptions.Compiled);
    static readonly Regex MeHint = new(@"sent|outgoing|outbound|self|mine|fromme|from_me|local", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex OtherHint = new(@"received|incoming|inbound|remote|fromthem|from_them|their", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsItem(UiNode n) => ItemTypes.Contains(n.Type);
    public static bool IsList(UiNode n) => ListTypes.Contains(n.Type);

    /// <summary>A name that's really a type name (a data-bound item's ToString), i.e. says nothing.</summary>
    public static bool IsTypeName(string? s) =>
        !string.IsNullOrWhiteSpace(s) && (TypeName.IsMatch(s.Trim()) || s.Contains("ViewModel", StringComparison.Ordinal));

    /// <summary>
    /// The items of a list: list/data items at any depth below it (through groups, headers and presenters), but not
    /// the items of a list nested inside an item.
    /// </summary>
    public static List<UiNode> Items(UiNode list)
    {
        var found = new List<UiNode>();
        void Walk(UiNode n)
        {
            foreach (var c in n.Children)
            {
                if (IsItem(c)) { found.Add(c); continue; }
                if (IsList(c)) continue; // another list (a nested one is its own thing)
                Walk(c);
            }
        }
        Walk(list);
        return found;
    }

    /// <summary>
    /// An item's words, one piece per line: its Text elements (in order, duplicates once) when it has some, with
    /// its own name first when that's a real name and not already among them; else its name. "" when it says nothing.
    /// </summary>
    public static string ItemText(UiNode item)
    {
        var name = IsTypeName(item.Name) ? "" : item.Name.Trim();
        var texts = new List<string>();
        foreach (var d in item.Descendants())
        {
            if (d.Type != "Text" || IsTypeName(d.Name)) continue;
            var t = d.Name.Trim();
            if (t.Length == 0 || texts.Contains(t)) continue;
            texts.Add(t);
        }
        if (texts.Count == 0) return name;
        // A WinUI item's own name is often all its pieces joined ("Anna, Hi, 10:42"): then the texts say it better.
        if (name.Length > 0 && !texts.Contains(name) && !texts.All(t => name.Contains(t, StringComparison.Ordinal)))
            texts.Insert(0, name);
        else if (name.Length > 0 && texts.Count == 1 && name.Length > texts[0].Length && name.Contains(texts[0], StringComparison.Ordinal))
            return name;
        return string.Join("\n", texts);
    }

    static bool Matches(UiNode n, IEnumerable<string> candidates) => PhoneLinkSendLogic.MatchesControl(n.Name, n.AutomationId, candidates);

    /// <summary>Navigation, not conversations: NavigationView items, or items named like Phone Link's pages.</summary>
    static bool LooksLikeNavigation(UiNode list, IReadOnlyList<UiNode> items, PhoneLinkUiNames names)
    {
        if (list.ClassName.Contains("Navigation", StringComparison.OrdinalIgnoreCase) || list.AutomationId.Contains("Nav", StringComparison.OrdinalIgnoreCase)) return true;
        if (items.Count == 0) return false;
        int nav = items.Count(i => i.ClassName.Contains("NavigationViewItem", StringComparison.OrdinalIgnoreCase)
                                   || Matches(i, names.MessagesTab) || NavWords.Any(w => ItemText(i).Equals(w, StringComparison.OrdinalIgnoreCase)));
        return nav * 2 >= items.Count;
    }

    /// <summary>A header item of a grouped list ("Pinned", "Today"), not a conversation.</summary>
    public static bool IsHeaderItem(UiNode item, DateTime nowLocal)
    {
        if (item.ClassName.Contains("Header", StringComparison.OrdinalIgnoreCase)) return true;
        var t = ItemText(item);
        if (t.Contains('\n')) return false;
        t = t.Trim();
        if (HeaderWords.Any(w => t.Equals(w, StringComparison.OrdinalIgnoreCase))) return true;
        return t.Length < 30 && PhoneLinkUiParse.ParseTime(t, nowLocal, CultureInfo.InvariantCulture) is not null;
    }

    /// <summary>The conversation items of a list (headers and empty items left out).</summary>
    public static List<UiNode> ConversationItems(UiNode list, DateTime nowLocal) =>
        Items(list).Where(i => ItemText(i).Length > 0 && !IsHeaderItem(i, nowLocal)).ToList();

    /// <summary>
    /// Phone Link's conversation list: the list named like one (or whose id says so, like "CVSListView"), else the list
    /// whose items read most as conversations (left-most between equals). Navigation lists are never picked, and the
    /// open conversation's bubble list only when there's nothing else. A named list with no items is still returned
    /// (with no items) so the caller can realise its virtualised items.
    /// </summary>
    public static UiConversationList FindConversationList(UiNode window, PhoneLinkUiNames names, DateTime nowLocal)
    {
        var lists = window.Descendants().Where(IsList).ToList();
        if (lists.Count == 0) return new UiConversationList(null, Array.Empty<UiNode>(), "no list in the window");
        var scored = new List<(UiNode L, List<UiNode> Items, int Score, string Why)>();
        foreach (var l in lists)
        {
            var all = Items(l);
            if (LooksLikeNavigation(l, all, names)) continue;
            bool named = Matches(l, names.ConversationList);
            // The open conversation's bubbles: named like a message list, or an id/class that says so.
            bool msgList = !named && (Matches(l, names.MessageList) || BubbleHint(l));
            var items = ConversationItems(l, nowLocal);
            int parsed = items.Count(i => PhoneLinkUiParse.ParseConversation(ItemText(i), nowLocal) is not null);
            // A bubble list is taken only when nothing else is there (its id might be misleading).
            int score = (named ? 1000 : 0) + parsed * 10 + (ConversationHint(l) ? 500 : 0) - (msgList ? 5000 : 0);
            scored.Add((l, items, score, named ? "by name" : ConversationHint(l) ? "by its id" : "by shape"));
        }
        if (scored.Count == 0) return new UiConversationList(null, Array.Empty<UiNode>(), "only navigation or bubble lists");
        // A list named (or id'd) as the conversations wins even when empty (virtualised, nothing realised yet: the
        // caller realises it); otherwise the one with the most conversation-like items; between equals, the left-most
        // (Phone Link puts the conversations on the left).
        var best = scored
            .OrderByDescending(s => s.Score)
            .ThenByDescending(s => s.Items.Count)
            .ThenBy(s => s.L.Bounds.IsEmpty ? double.MaxValue : s.L.Bounds.X)
            .First();
        if (best.Items.Count == 0)
            return new UiConversationList(best.L, Array.Empty<UiNode>(), best.Score >= 500 ? best.Why + ", no items realised" : "no list has conversation items; guessing " + best.Why);
        return new UiConversationList(best.L, best.Items, best.Why);
    }

    /// <summary>An id or class that says "the open conversation's messages" (MessagesListView, BubbleList, ChatTranscript…).</summary>
    static bool BubbleHint(UiNode l)
    {
        var s = l.AutomationId + " " + l.ClassName;
        return Regex.IsMatch(s, @"messages?(list|view|items)|bubble|transcript|thread(view|messages)|chat(view|history)", RegexOptions.IgnoreCase)
               && !Regex.IsMatch(s, @"conversation|CVS|inbox", RegexOptions.IgnoreCase);
    }

    /// <summary>An id or class that says "conversations" (CVSListView, ConversationsListView, ThreadList…).</summary>
    static bool ConversationHint(UiNode l)
    {
        var s = l.AutomationId + " " + l.ClassName;
        return Regex.IsMatch(s, @"conversation|thread|CVS|inbox|chats?list", RegexOptions.IgnoreCase)
               && !Regex.IsMatch(s, @"message(s)?list|bubble|transcript", RegexOptions.IgnoreCase);
    }

    /// <summary>The item for a conversation title among the list's items (null: none, or not sure which).</summary>
    public static UiNode? ItemFor(IReadOnlyList<UiNode> items, string title, DateTime nowLocal)
    {
        long want = PhoneLinkUiParse.ThreadIdFor(title);
        return items.FirstOrDefault(i => PhoneLinkUiParse.ParseConversation(ItemText(i), nowLocal) is { } c && PhoneLinkUiParse.ThreadIdFor(c.Title) == want);
    }

    // ───────── the open conversation ─────────

    /// <summary>
    /// The pane with the open conversation's bubbles: the list named like a message list, else the tallest list to
    /// the right of the conversation list (not inside it). Null when there's no such list (then the Text elements
    /// right of the conversation list are the bubbles).
    /// </summary>
    public static UiNode? FindMessageList(UiNode window, UiNode? convList, PhoneLinkUiNames names)
    {
        var lists = window.Descendants().Where(IsList)
            .Where(l => convList is null || !ReferenceEquals(l, convList) && !convList.IsAncestorOf(l) && !l.IsAncestorOf(convList)).ToList();
        var named = lists.FirstOrDefault(l => Matches(l, names.MessageList) && !Matches(l, names.ConversationList));
        if (named is not null) return named;
        var conv = convList?.Bounds ?? UiRect.Empty;
        return lists.Where(l => !l.Bounds.IsEmpty && (conv.IsEmpty || l.Bounds.X >= conv.Right - 4))
            .Where(l => !LooksLikeNavigation(l, Items(l), names))
            .OrderByDescending(l => l.Bounds.Height).FirstOrDefault();
    }

    /// <summary>
    /// The open conversation's bubbles, top to bottom. A bubble's side comes from its text when it says ("You:",
    /// "Sent"), else from its automation id or class ("SentMessage", "IncomingBubble"), else from where it sits (mine on
    /// the right). Times between bubbles ("Today 9:41 AM") and the conversation's own title are skipped; a time just
    /// above bubbles is given to the next bubble that has none.
    /// </summary>
    public static List<UiMessage> ReadBubbles(UiNode window, UiNode? convList, string title, PhoneLinkUiNames names, DateTime nowLocal)
    {
        var msgList = FindMessageList(window, convList, names);
        var conv = convList?.Bounds ?? UiRect.Empty;
        var elements = new List<UiNode>();
        UiRect pane;
        if (msgList is not null)
        {
            pane = msgList.Bounds;
            elements.AddRange(Items(msgList));
            if (elements.Count == 0) elements.AddRange(msgList.Children.Where(c => c.Type is "Group" or "Custom" or "Text"));
        }
        else
        {
            // No list: the Text elements right of the conversation list, outside edit boxes and buttons.
            var w = window.Bounds;
            pane = conv.IsEmpty || w.IsEmpty ? w : new UiRect(conv.Right, w.Y, Math.Max(0, w.Right - conv.Right), w.Height);
            foreach (var t in window.Descendants().Where(d => d.Type == "Text"))
            {
                if (convList is not null && convList.IsAncestorOf(t)) continue;
                if (HasAncestor(t, a => a.Type is "Edit" or "Document" or "Button" or "TitleBar" or "MenuBar" or "Header")) continue;
                if (!pane.IsEmpty && !pane.Contains(t.Bounds.CenterX, t.Bounds.CenterY)) continue;
                elements.Add(t);
            }
        }
        return BubblesFrom(elements, pane, title, nowLocal);
    }

    /// <summary>
    /// The bubbles of a message list snapshotted on its own (the light re-read: just that list's subtree, not the whole
    /// window). Same rules as <see cref="ReadBubbles"/>.
    /// </summary>
    public static List<UiMessage> ReadBubblesIn(UiNode msgList, string title, DateTime nowLocal)
    {
        var elements = new List<UiNode>(Items(msgList));
        if (elements.Count == 0) elements.AddRange(msgList.Children.Where(c => c.Type is "Group" or "Custom" or "Text"));
        return BubblesFrom(elements, msgList.Bounds, title, nowLocal);
    }

    static List<UiMessage> BubblesFrom(List<UiNode> elements, UiRect pane, string title, DateTime nowLocal)
    {
        double mid = pane.IsEmpty ? double.NaN : pane.CenterX;
        var result = new List<UiMessage>();
        DateTime? pendingTime = null;
        var order = elements.Select((e, i) => (e, i)).OrderBy(x => x.e.Bounds.IsEmpty ? double.MaxValue : x.e.Bounds.Y).ThenBy(x => x.i).Select(x => x.e);
        foreach (var e in order)
        {
            var text = PhoneLinkUiParse.StripIcons(e.Type == "Text" ? e.Name : ItemText(e));
            if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals(title.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
            if (PhoneLinkUiParse.ParseMessage(text, title, nowLocal) is not { } m) continue;
            // The bubble's own words: its Text elements that aren't the name, initials, time or a status.
            if (e.Type != "Text" && BubbleBody(e, title, m.Sender, nowLocal) is { } body
                && PhoneLinkUiParse.StripIcons(body) is { Length: > 0 } clean) m = m with { Body = clean };
            // A heading between bubbles ("Today 9:41 AM") is just a time.
            if (m.Body.Length < 30 && PhoneLinkUiParse.ParseTime(m.Body, nowLocal) is { } heading) { pendingTime = heading; continue; }
            if (m.Time is null && pendingTime is not null) m = m with { Time = pendingTime };
            pendingTime = null;
            if (m.FromMe is null && SideHint(e) is { } hinted) m = m with { FromMe = hinted };
            if (m.FromMe is null && SideFromContent(e) is { } aligned) m = m with { FromMe = aligned };
            if (m.FromMe is null && !double.IsNaN(mid) && !e.Bounds.IsEmpty)
                m = m with { FromMe = e.Bounds.CenterX > mid + 8 }; // mine sit on the right, like every messaging app
            result.Add(m);
        }
        return result;
    }

    /// <summary>
    /// The message itself among a bubble's Text elements: those that aren't metadata (the sender's name or initials, a
    /// date or time, Delivered/Read, the bubble's whole accessible name), in order. Null when there are none — then
    /// the parsed accessible name is the body.
    /// </summary>
    public static string? BubbleBody(UiNode bubble, string title, string? sender, DateTime nowLocal)
    {
        var texts = new List<string>();
        foreach (var d in bubble.Descendants())
        {
            if (d.Type != "Text" || IsTypeName(d.Name)) continue;
            var t = d.Name.Trim();
            if (t.Length == 0 || texts.Contains(t)) continue;
            if (PhoneLinkUiParse.IsMetadataPiece(t, sender, title, nowLocal)) continue;
            texts.Add(t);
        }
        if (texts.Count == 0) return null;
        // A longer text that holds another (a combined label: "Shannon Charles, Hey, 3:45 PM") says nothing more.
        texts = texts.Where(t => !texts.Any(o => o.Length < t.Length && t.Contains(o, StringComparison.Ordinal))).ToList();
        return string.Join(", ", texts);
    }

    /// <summary>
    /// Whose a bubble is from where its words sit inside it: Phone Link's list items stretch the whole width of the
    /// pane, with the bubble drawn at one side, so the item's own centre says nothing. True: the content hugs the right
    /// edge (mine); false: the left; null when it fills the item or can't be told.
    /// </summary>
    public static bool? SideFromContent(UiNode bubble)
    {
        var b = bubble.Bounds;
        if (b.IsEmpty) return null;
        double left = double.MaxValue, right = double.MinValue;
        foreach (var d in bubble.Descendants())
        {
            if (d.Bounds.IsEmpty || d.Type is not ("Text" or "Image" or "Hyperlink" or "Document")) continue;
            left = Math.Min(left, d.Bounds.X);
            right = Math.Max(right, d.Bounds.Right);
        }
        if (left == double.MaxValue || right - left >= b.Width * 0.85) return null;
        double gapLeft = left - b.X, gapRight = b.Right - right;
        if (Math.Abs(gapLeft - gapRight) < Math.Max(12, b.Width * 0.05)) return null;
        return gapRight < gapLeft;
    }

    /// <summary>Whether a bubble's id or class (or a child's, a level or two down) says whose it is.</summary>
    public static bool? SideHint(UiNode bubble)
    {
        foreach (var n in new[] { bubble }.Concat(bubble.Children).Concat(bubble.Children.SelectMany(c => c.Children)))
        {
            var s = n.AutomationId + " " + n.ClassName;
            if (s.Trim().Length == 0) continue;
            bool other = OtherHint.IsMatch(s), me = MeHint.IsMatch(s);
            if (other && !me) return false;
            if (me && !other) return true;
        }
        return null;
    }

    static bool HasAncestor(UiNode n, Func<UiNode, bool> test)
    {
        for (var p = n.Parent; p is not null; p = p.Parent) if (test(p)) return true;
        return false;
    }

    /// <summary>
    /// The message box, best first: editable boxes named like one; then editable boxes in the conversation pane (right
    /// of the conversation list), lowest first. Search and recipient boxes are left out.
    /// </summary>
    public static List<UiNode> MessageBoxCandidates(UiNode window, UiNode? convList, PhoneLinkUiNames names)
    {
        var edits = window.Descendants().Where(d => d.Type is "Edit" or "Document" && d.Editable && !d.Offscreen).ToList();
        bool Excluded(UiNode e) =>
            Matches(e, names.Recipient)
            || (e.Name + " " + e.AutomationId).Contains("search", StringComparison.OrdinalIgnoreCase)
            || convList is not null && convList.IsAncestorOf(e);
        var named = edits.Where(e => Matches(e, names.MessageBox) && !Excluded(e)).ToList();
        var conv = convList?.Bounds ?? UiRect.Empty;
        var rest = edits.Where(e => !named.Contains(e) && !Excluded(e))
            .OrderByDescending(e => conv.IsEmpty || e.Bounds.IsEmpty || e.Bounds.X >= conv.Right - 4) // in the conversation pane
            .ThenByDescending(e => Regex.IsMatch(e.AutomationId + " " + e.ClassName, "message|compose|input|imessage|text|reply", RegexOptions.IgnoreCase))
            .ThenByDescending(e => e.Bounds.IsEmpty ? double.MinValue : e.Bounds.Bottom);
        return named.Concat(rest).ToList();
    }

    // ───────── diagnostics ─────────

    /// <summary>
    /// An outline of the tree for the diagnostics: one line per element with its control type, class name, automation
    /// id, child count and flags — never its name or text. Automation ids that might be data (digits, @, spaces) are
    /// replaced by their length. Runs of alike siblings are shortened ("… 14 more alike").
    /// </summary>
    public static string StructureDump(UiNode root, int maxDepth = 6, int maxLines = 300)
    {
        var sb = new StringBuilder();
        int lines = 0;
        bool cut = false;
        void Line(int depth, string text)
        {
            if (lines >= maxLines) { cut = true; return; }
            lines++;
            sb.Append(' ', depth * 2).AppendLine(text);
        }
        void Walk(UiNode n, int depth)
        {
            if (lines >= maxLines) { cut = true; return; }
            Line(depth, Describe(n));
            if (depth >= maxDepth)
            {
                if (n.Children.Count > 0) Line(depth + 1, $"… {n.Children.Count} child(ren), {n.Descendants().Count()} below (deeper than {maxDepth})");
                return;
            }
            int i = 0;
            while (i < n.Children.Count)
            {
                var c = n.Children[i];
                int run = 1;
                while (i + run < n.Children.Count && Signature(n.Children[i + run]) == Signature(c)) run++;
                Walk(c, depth + 1);
                if (run > 2) { Walk(n.Children[i + 1], depth + 1); Line(depth + 1, $"… {run - 2} more alike"); }
                else if (run == 2) Walk(n.Children[i + 1], depth + 1);
                i += run;
            }
        }
        Walk(root, 0);
        if (cut) sb.AppendLine($"… cut at {maxLines} lines");
        return sb.ToString();
    }

    static string Signature(UiNode n) => n.Type + "|" + n.ClassName + "|" + SafeId(n.AutomationId) + "|" + n.Children.Count;

    /// <summary>One element for the outline: never its name.</summary>
    public static string Describe(UiNode n)
    {
        var sb = new StringBuilder(n.Type.Length == 0 ? "?" : n.Type);
        if (n.ClassName.Length > 0) sb.Append(" class=").Append(SafeId(n.ClassName));
        if (n.AutomationId.Length > 0) sb.Append(" id=").Append(SafeId(n.AutomationId));
        sb.Append(" children=").Append(n.Children.Count);
        if (n.Name.Trim().Length > 0) sb.Append(" named");
        if (IsTypeName(n.Name)) sb.Append("(type)");
        if (n.Offscreen) sb.Append(" offscreen");
        if (n.Bounds.IsEmpty) sb.Append(" no-bounds");
        if (n.Selected == true) sb.Append(" selected");
        if (n.Editable) sb.Append(" editable");
        return sb.ToString();
    }

    /// <summary>An automation id or class name as the outline shows it: as is when it's a plain identifier, else its length only.</summary>
    public static string SafeId(string id)
    {
        if (id.Length == 0) return "";
        if (id.Length <= 80 && Regex.IsMatch(id, @"^[A-Za-z_][\w.:`-]*$") && !Regex.IsMatch(id, @"\d{4,}")) return id;
        return $"<{id.Length} chars>";
    }
}
