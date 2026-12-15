namespace Arctolite.Core.Apps.Messages;

/// <summary>
/// The rules that keep an iPhone's messages (read off Phone Link's window) up to date in real time: merging a fresh
/// read of the open conversation into what was read before, telling which conversations got a new message, how often
/// to look again, and when a burst of UI Automation events should trigger a read. Pure, so it's tested with made-up
/// reads; the UI side (<c>MessagesStore</c>, <c>PhoneLinkEvents</c>) only wires it up.
/// </summary>
public static class PhoneLinkLive
{
    /// <summary>The same bubble in two reads (Phone Link gives no ids: its words and side are all there is).</summary>
    public static bool SameBubble(UiMessage a, UiMessage b) =>
        string.Equals(a.Body, b.Body, StringComparison.Ordinal) && (a.FromMe == b.FromMe || a.FromMe is null || b.FromMe is null);

    /// <summary>
    /// Merges a fresh read of a conversation's bubbles (Phone Link shows only the part on screen) into the earlier
    /// read: the bubbles both reads share anchor the fresh ones, the shared ones take the fresh read's details (a
    /// receipt that went from "Delivered" to "Read") and new ones are appended. When the fresh read lies inside the
    /// earlier one (Phone Link scrolled up) nothing is lost. When the two can't be lined up (fewer than two bubbles in
    /// common at the end of the earlier one, e.g. a different view), the fresh read wins. Keeps the newest <paramref name="max"/>.
    /// </summary>
    public static List<UiMessage> MergeThread(IReadOnlyList<UiMessage>? old, IReadOnlyList<UiMessage> fresh, int max = 400)
    {
        if (old is null || old.Count == 0) return Tail(fresh, max);
        if (fresh.Count == 0) return Tail(old, max);

        // The fresh read lies inside the earlier one (anywhere): keep everything, refresh the shared ones.
        if (fresh.Count >= Math.Min(3, old.Count) && fresh.Count <= old.Count)
        {
            for (int at = old.Count - fresh.Count; at >= 0; at--)
            {
                if (!Run(old, at, fresh, 0, fresh.Count)) continue;
                var kept = old.ToList();
                for (int i = 0; i < fresh.Count; i++) kept[at + i] = fresh[i];
                return Tail(kept, max);
            }
        }

        // The end of the earlier read appears in the fresh one: what follows it there is new.
        int best = 0, bestAt = -1;
        for (int k = Math.Min(old.Count, fresh.Count); k >= 1 && best == 0; k--)
            for (int p = fresh.Count - k; p >= 0; p--)
                if (Run(old, old.Count - k, fresh, p, k)) { best = k; bestAt = p; break; }
        int need = Math.Min(2, Math.Min(old.Count, fresh.Count));
        if (best < need) return Tail(fresh, max);
        var merged = old.Take(old.Count - best).ToList();
        merged.AddRange(fresh.Skip(bestAt));
        return Tail(merged, max);
    }

    static bool Run(IReadOnlyList<UiMessage> a, int ai, IReadOnlyList<UiMessage> b, int bi, int count)
    {
        for (int i = 0; i < count; i++)
            if (!SameBubble(a[ai + i], b[bi + i])) return false;
        return true;
    }

    static List<UiMessage> Tail(IReadOnlyList<UiMessage> l, int max) => l.Count > max ? l.Skip(l.Count - max).ToList() : l.ToList();

    /// <summary>Whether two reads of a thread show the same thing (same bubbles, sides and receipts).</summary>
    public static bool SameThread(IReadOnlyList<UiMessage>? a, IReadOnlyList<UiMessage>? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!SameBubble(a[i], b[i]) || a[i].FromMe != b[i].FromMe || a[i].Receipt != b[i].Receipt || a[i].Failed != b[i].Failed) return false;
        return true;
    }

    /// <summary>
    /// The threads to build the app's data from: the bubbles read so far, plus, for a conversation whose bubbles were
    /// read earlier but not this time (it isn't the open one), the list's newer last message as a provisional bubble
    /// when it differs from the last bubble read, so the list and that conversation show the new message straight
    /// away. The provisional bubbles aren't kept: the next time the conversation is opened its real bubbles replace them.
    /// </summary>
    public static Dictionary<long, IReadOnlyList<UiMessage>> WithListPreviews(
        IReadOnlyDictionary<long, IReadOnlyList<UiMessage>> threads, IReadOnlyList<UiConversation> list, ICollection<long> readNow)
    {
        var result = threads.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var c in list)
        {
            long tid = PhoneLinkUiParse.ThreadIdFor(c.Title);
            if (readNow.Contains(tid) || !threads.TryGetValue(tid, out var bubbles) || bubbles.Count == 0 || c.Preview.Length == 0) continue;
            bool me = c.Preview.StartsWith("You: ", StringComparison.Ordinal);
            var body = me ? c.Preview[5..] : c.Preview;
            if (PreviewOf(bubbles[^1].Body, body)) continue;
            result[tid] = bubbles.Append(new UiMessage(body, me, c.Time)).ToList();
        }
        return result;
    }

    /// <summary>A list preview is that bubble's text (maybe cut short, with "…").</summary>
    public static bool PreviewOf(string bubble, string preview)
    {
        var p = preview.Trim().TrimEnd('…', '.').TrimEnd();
        var b = bubble.Trim();
        if (p.Length == 0) return true;
        return b.Equals(preview.Trim(), StringComparison.Ordinal) || b.StartsWith(p, StringComparison.Ordinal)
               || string.Join(' ', b.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).StartsWith(string.Join(' ', p.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
    }

    /// <summary>A conversation list item as far as "did something happen?" goes: name, last message, unread (not the time: "Now" moves).</summary>
    public static string Signature(UiConversation c) => c.Title + "\u001f" + c.Preview + "\u001f" + (c.Unread ? "1" : "0");

    /// <summary>The top <paramref name="topN"/> items of the list as one comparable value (order matters: a conversation moving up is news).</summary>
    public static string ListSignature(IReadOnlyList<UiConversation> list, int topN = 12) =>
        string.Join("\u001e", list.Take(topN).Select(Signature));

    /// <summary>
    /// The conversations among the top <paramref name="topN"/> that got a new incoming message since
    /// <paramref name="previous"/>: their last message changed (and isn't one of mine, "You: …"), or they became
    /// unread, or a conversation not listed before appeared at the top or unread. Nothing on the first read (that's
    /// history, not news).
    /// </summary>
    public static List<UiConversation> NewIncoming(IReadOnlyList<UiConversation>? previous, IReadOnlyList<UiConversation> current, int topN = 8)
    {
        var fresh = new List<UiConversation>();
        if (previous is null || previous.Count == 0) return fresh;
        var before = new Dictionary<long, UiConversation>();
        foreach (var p in previous) before.TryAdd(PhoneLinkUiParse.ThreadIdFor(p.Title), p);
        int i = 0;
        foreach (var c in current.Take(topN))
        {
            int index = i++;
            if (c.Preview.Length == 0 || c.Preview.StartsWith("You: ", StringComparison.Ordinal)) continue;
            if (before.TryGetValue(PhoneLinkUiParse.ThreadIdFor(c.Title), out var p))
            {
                bool newText = !string.Equals(p.Preview, c.Preview, StringComparison.Ordinal);
                bool nowUnread = c.Unread && !p.Unread;
                if (newText || nowUnread) fresh.Add(c);
            }
            else if (index == 0 || c.Unread) fresh.Add(c);
        }
        return fresh;
    }

    /// <summary>
    /// What a read of Phone Link's window shows, as one number: conversations (order, last message, time to the
    /// minute, unread) and messages (ids, sides, receipts). Equal numbers: nothing to redraw.
    /// </summary>
    public static long Fingerprint(PhoneLinkData? data)
    {
        if (data is null) return 0;
        ulong h = 14695981039346656037;
        void Add(string s) { foreach (var ch in s) { h ^= ch; h *= 1099511628211; } h ^= 0x1f; h *= 1099511628211; }
        void AddL(long v) { h ^= (ulong)v; h *= 1099511628211; }
        foreach (var c in data.Conversations)
        {
            AddL(c.ThreadId); Add(c.Title); Add(c.Preview); AddL(c.LastTime.Ticks / TimeSpan.TicksPerMinute); AddL(c.UnreadOnPhone); AddL(c.MessageCount);
        }
        foreach (var m in data.Messages)
        {
            AddL(m.Id); AddL((long)m.Direction); Add(m.Receipt ?? ""); AddL(m.Read ? 1 : 0); AddL(m.Time.Ticks / TimeSpan.TicksPerMinute);
        }
        long id = (long)(h & 0x7FFF_FFFF_FFFF_FFFF);
        return id == 0 ? 1 : id;
    }

    /// <summary>
    /// How long until the next look at Phone Link's window (null: stop looking).
    /// <list type="bullet">
    /// <item>A Messages window on screen: every 2.5 s with a conversation open (its bubbles), every 5 s for the list
    /// alone; after a while with nothing new it backs off (doubling every <see cref="QuietStep"/> quiet reads) to 10 s
    /// and 15 s.</item>
    /// <item>No window on screen but notifications on (Messages or Arctolite Launch running): the list, every 10 s,
    /// 20 s after a long quiet spell.</item>
    /// <item>Otherwise: no polling.</item>
    /// </list>
    /// UI Automation events trigger reads in between; polling is the safety net (events don't always arrive, e.g. while
    /// Phone Link is minimised).
    /// </summary>
    public static TimeSpan? PollInterval(bool windowOnScreen, bool threadOpen, bool backgroundWatch, int quietReads)
    {
        if (quietReads < 0) quietReads = 0;
        if (windowOnScreen)
        {
            double baseS = threadOpen ? 2.5 : 5, capS = threadOpen ? 10 : 15;
            int doublings = Math.Min(3, quietReads / QuietStep);
            return TimeSpan.FromSeconds(Math.Min(capS, baseS * (1 << doublings)));
        }
        if (backgroundWatch) return TimeSpan.FromSeconds(quietReads >= 60 ? 20 : 10);
        return null;
    }

    /// <summary>Reads in a row with nothing new before polling slows down a step.</summary>
    public const int QuietStep = 8;
}

/// <summary>
/// Turns a burst of UI Automation events from Phone Link's window into one read: it fires
/// <see cref="Quiet"/> after the last event, but no later than <see cref="MaxWait"/> after the first (a steady
/// stream still gets read), and never sooner than <see cref="MinGap"/> after the previous firing. Time is passed in,
/// so it's tested without waiting. Not thread-safe: callers lock.
/// </summary>
public sealed class EventDebounce
{
    public TimeSpan Quiet { get; init; } = TimeSpan.FromMilliseconds(300);
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan MinGap { get; init; } = TimeSpan.FromMilliseconds(1000);

    DateTime? _first, _last;
    DateTime _lastFire = DateTime.MinValue;
    DateTime _ignoreUntil = DateTime.MinValue;

    /// <summary>Events are waiting to be acted on.</summary>
    public bool Pending => _first is not null;

    /// <summary>An event came in (ignored while <see cref="IgnoreUntil"/> holds: our own reads and sends make Phone Link's window change too).</summary>
    public void Note(DateTime now)
    {
        if (now < _ignoreUntil) return;
        _first ??= now;
        _last = now;
    }

    /// <summary>Ignore events until then (our own automation is changing Phone Link's window).</summary>
    public void IgnoreUntil(DateTime until)
    {
        if (until > _ignoreUntil) _ignoreUntil = until;
    }

    /// <summary>When the waiting events should fire (null: none waiting).</summary>
    public DateTime? DueAt
    {
        get
        {
            if (_first is not { } first || _last is not { } last) return null;
            var due = last + Quiet;
            if (first + MaxWait < due) due = first + MaxWait;
            var gap = _lastFire == DateTime.MinValue ? DateTime.MinValue : _lastFire + MinGap;
            return due > gap ? due : gap;
        }
    }

    /// <summary>True (and resets) when the waiting events are due at <paramref name="now"/>.</summary>
    public bool TryFire(DateTime now)
    {
        if (DueAt is not { } due || now < due) return false;
        _first = _last = null;
        _lastFire = now;
        return true;
    }
}
