using Arctolite.Core.Apps.Messages;

namespace Arctolite.Tests;

/// <summary>Real-time updates for an iPhone read off Phone Link's window: merging, change detection, polling, debouncing.</summary>
public class MessagesLiveTests
{
    static readonly DateTime Now = new(2026, 12, 7, 15, 30, 0, DateTimeKind.Local);

    static UiMessage In(string body) => new(body, false, null);
    static UiMessage Me(string body, string? receipt = null) => new(body, true, null, Receipt: receipt);
    static List<string> Bodies(IEnumerable<UiMessage> l) => l.Select(m => m.Body).ToList();

    [Fact]
    public void Merge_appends_new_bubbles_after_the_shared_ones()
    {
        var old = new[] { In("a"), Me("b"), In("c"), In("d") };
        // Phone Link scrolled down by one as "e" arrived: "a" is off screen now.
        var fresh = new[] { Me("b"), In("c"), In("d"), In("e") };
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }, Bodies(PhoneLinkLive.MergeThread(old, fresh)));
    }

    [Fact]
    public void Merge_keeps_history_and_takes_fresh_receipts()
    {
        var old = new[] { In("1"), In("2"), In("3"), In("4"), Me("5", "Delivered") };
        var fresh = new[] { In("3"), In("4"), Me("5", "Read") };
        var merged = PhoneLinkLive.MergeThread(old, fresh);
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, Bodies(merged));
        Assert.Equal("Read", merged[^1].Receipt);
    }

    [Fact]
    public void Merge_when_phone_link_scrolled_up_loses_nothing()
    {
        var old = Enumerable.Range(1, 10).Select(i => In(i.ToString())).ToList();
        var fresh = new[] { In("3"), In("4"), In("5"), In("6") };
        Assert.Equal(Bodies(old), Bodies(PhoneLinkLive.MergeThread(old, fresh)));
    }

    [Fact]
    public void Merge_handles_repeated_words()
    {
        var old = new[] { In("ok"), Me("ok"), In("ok") };
        var fresh = new[] { Me("ok"), In("ok"), In("ok") };
        Assert.Equal(4, PhoneLinkLive.MergeThread(old, fresh).Count);
        // The same read again adds nothing.
        Assert.Equal(3, PhoneLinkLive.MergeThread(old, old).Count);
    }

    [Fact]
    public void Merge_without_common_ground_takes_the_fresh_read()
    {
        var old = new[] { In("a"), In("b"), In("c") };
        var fresh = new[] { In("x"), In("y"), In("c"), In("z") }; // only one in common: not enough to line up
        Assert.Equal(new[] { "x", "y", "c", "z" }, Bodies(PhoneLinkLive.MergeThread(old, fresh)));
        Assert.Equal(new[] { "a", "b" }, Bodies(PhoneLinkLive.MergeThread(new[] { In("a"), In("b") }, Array.Empty<UiMessage>())));
        Assert.Equal(new[] { "a" }, Bodies(PhoneLinkLive.MergeThread(null, new[] { In("a") })));
    }

    [Fact]
    public void Merge_keeps_the_newest_when_long()
    {
        var old = Enumerable.Range(1, 10).Select(i => In(i.ToString())).ToList();
        var fresh = Enumerable.Range(8, 5).Select(i => In(i.ToString())).ToList(); // 8..12
        var merged = PhoneLinkLive.MergeThread(old, fresh, max: 6);
        Assert.Equal(new[] { "7", "8", "9", "10", "11", "12" }, Bodies(merged));
    }

    [Fact]
    public void Same_thread_sees_receipt_changes()
    {
        var a = new[] { In("x"), Me("y", "Delivered") };
        Assert.True(PhoneLinkLive.SameThread(a, new[] { In("x"), Me("y", "Delivered") }));
        Assert.False(PhoneLinkLive.SameThread(a, new[] { In("x"), Me("y", "Read") }));
        Assert.False(PhoneLinkLive.SameThread(a, new[] { In("x") }));
    }

    static UiConversation C(string title, string preview, bool unread = false) => new(title, preview, Now, unread);

    [Fact]
    public void New_incoming_from_synthetic_list_snapshots()
    {
        var before = new[] { C("Anna", "See you"), C("Ben", "You: ok"), C("Cara", "Thanks") };
        Assert.Empty(PhoneLinkLive.NewIncoming(null, before)); // the first read is history

        // Ben replied: his conversation moves to the top with a new preview.
        var after = new[] { C("Ben", "Sure, 6pm?", unread: true), C("Anna", "See you"), C("Cara", "Thanks") };
        var fresh = PhoneLinkLive.NewIncoming(before, after);
        Assert.Equal("Ben", Assert.Single(fresh).Title);

        // My own reply (sent from the phone) is no news.
        var mine = new[] { C("Ben", "You: great"), C("Anna", "See you"), C("Cara", "Thanks") };
        Assert.Empty(PhoneLinkLive.NewIncoming(after, mine));

        // A brand-new conversation at the top, and one that turned unread with the same text.
        var later = new[] { C("Dan", "Hi there"), C("Ben", "You: great"), C("Anna", "See you", unread: true), C("Cara", "Thanks") };
        Assert.Equal(new[] { "Dan", "Anna" }, PhoneLinkLive.NewIncoming(mine, later).Select(c => c.Title));

        // Nothing changed: nothing new, and the same signature.
        Assert.Empty(PhoneLinkLive.NewIncoming(later, later));
        Assert.Equal(PhoneLinkLive.ListSignature(later), PhoneLinkLive.ListSignature(later.ToList()));
        Assert.NotEqual(PhoneLinkLive.ListSignature(mine), PhoneLinkLive.ListSignature(later));
    }

    [Fact]
    public void New_incoming_ignores_time_only_changes_and_far_down_items()
    {
        var a = new[] { new UiConversation("Anna", "Hi", Now.AddMinutes(-1), false) };
        var b = new[] { new UiConversation("Anna", "Hi", Now, false) }; // "Now" moved on
        Assert.Empty(PhoneLinkLive.NewIncoming(a, b));
        Assert.Equal(PhoneLinkLive.ListSignature(a), PhoneLinkLive.ListSignature(b));

        var many = Enumerable.Range(0, 10).Select(i => C("P" + i, "m" + i)).ToList();
        var changed = many.ToList();
        changed[9] = C("P9", "new text"); // below the top 8: not looked at
        Assert.Empty(PhoneLinkLive.NewIncoming(many, changed));
    }

    [Fact]
    public void Fingerprint_changes_only_with_content()
    {
        var list = new[] { C("Anna", "Hi") };
        var threads = new Dictionary<long, IReadOnlyList<UiMessage>> { [PhoneLinkUiParse.ThreadIdFor("Anna")] = new[] { In("Hi"), Me("Yo", "Delivered") } };
        var d1 = PhoneLinkUiParse.Build(list, threads, Now);
        var d2 = PhoneLinkUiParse.Build(list, threads, Now);
        Assert.Equal(PhoneLinkLive.Fingerprint(d1), PhoneLinkLive.Fingerprint(d2));
        threads[PhoneLinkUiParse.ThreadIdFor("Anna")] = new[] { In("Hi"), Me("Yo", "Read") };
        Assert.NotEqual(PhoneLinkLive.Fingerprint(d1), PhoneLinkLive.Fingerprint(PhoneLinkUiParse.Build(list, threads, Now)));
        Assert.Equal(0, PhoneLinkLive.Fingerprint(null));
    }

    [Fact]
    public void Poll_intervals_back_off_and_stop()
    {
        Assert.Equal(TimeSpan.FromSeconds(2.5), PhoneLinkLive.PollInterval(true, true, false, 0));
        Assert.Equal(TimeSpan.FromSeconds(5), PhoneLinkLive.PollInterval(true, false, true, 0));
        Assert.Equal(TimeSpan.FromSeconds(5), PhoneLinkLive.PollInterval(true, true, false, PhoneLinkLive.QuietStep));
        Assert.Equal(TimeSpan.FromSeconds(10), PhoneLinkLive.PollInterval(true, true, false, 1000)); // capped
        Assert.Equal(TimeSpan.FromSeconds(15), PhoneLinkLive.PollInterval(true, false, false, 1000));
        Assert.Equal(TimeSpan.FromSeconds(10), PhoneLinkLive.PollInterval(false, true, true, 0));
        Assert.Equal(TimeSpan.FromSeconds(20), PhoneLinkLive.PollInterval(false, false, true, 100));
        Assert.Null(PhoneLinkLive.PollInterval(false, true, false, 0)); // hidden, no notifications: stop
    }

    [Fact]
    public void Debounce_coalesces_a_burst()
    {
        var t0 = new DateTime(2026, 12, 7, 12, 0, 0);
        var d = new EventDebounce();
        Assert.Null(d.DueAt);
        d.Note(t0);
        d.Note(t0.AddMilliseconds(100));
        d.Note(t0.AddMilliseconds(200));
        Assert.False(d.TryFire(t0.AddMilliseconds(400))); // 300 ms after the last: 500
        Assert.True(d.TryFire(t0.AddMilliseconds(500)));
        Assert.False(d.Pending);
        Assert.False(d.TryFire(t0.AddMilliseconds(600)));
    }

    [Fact]
    public void Debounce_fires_during_a_steady_stream_and_keeps_a_gap()
    {
        var t0 = new DateTime(2026, 12, 7, 12, 0, 0);
        var d = new EventDebounce();
        for (int ms = 0; ms <= 1500; ms += 100) d.Note(t0.AddMilliseconds(ms));
        Assert.Equal(t0.AddMilliseconds(1500), d.DueAt); // max wait from the first
        Assert.True(d.TryFire(t0.AddMilliseconds(1500)));
        d.Note(t0.AddMilliseconds(1600));
        Assert.Equal(t0.AddMilliseconds(2500), d.DueAt); // at least a second after the last firing
    }

    [Fact]
    public void Debounce_ignores_our_own_changes()
    {
        var t0 = new DateTime(2026, 12, 7, 12, 0, 0);
        var d = new EventDebounce();
        d.IgnoreUntil(t0.AddSeconds(1));
        d.Note(t0.AddMilliseconds(500));
        Assert.False(d.Pending);
        d.Note(t0.AddMilliseconds(1200));
        Assert.True(d.Pending);
    }

    [Fact]
    public void List_previews_show_new_messages_in_threads_not_open()
    {
        long anna = PhoneLinkUiParse.ThreadIdFor("Anna"), ben = PhoneLinkUiParse.ThreadIdFor("Ben");
        var threads = new Dictionary<long, IReadOnlyList<UiMessage>>
        {
            [anna] = new[] { In("Hi"), Me("Hello there, how are you doing today?") },
            [ben] = new[] { In("Old") },
        };
        var list = new[] { C("Ben", "Brand new"), C("Anna", "You: Hello there, how are you…") };
        var built = PhoneLinkLive.WithListPreviews(threads, list, new HashSet<long>());
        Assert.Equal(new[] { "Old", "Brand new" }, Bodies(built[ben]));
        Assert.Equal(2, built[anna].Count); // a cut-short preview of the last bubble: nothing new
        Assert.Single(threads[ben]); // the read threads aren't changed
        // The open (just read) thread is taken as read.
        Assert.Single(PhoneLinkLive.WithListPreviews(threads, list, new HashSet<long> { ben })[ben]);

        var data = PhoneLinkUiParse.Build(list, built, Now);
        Assert.Equal("Brand new", data.Conversations.First(c => c.Title == "Ben").Preview);
    }

    static UiNode N(string type, string name = "", double x = 0, double y = 0, double w = 0, double h = 0, string id = "") =>
        new() { Type = type, Name = name, AutomationId = id, Bounds = new UiRect(x, y, w, h) };

    [Fact]
    public void Light_reread_of_message_list_alone()
    {
        // Just the message list's subtree (no window around it), as the light re-read snapshots it.
        var list = N("List", "Messages", 400, 0, 600, 800, id: "MessagesListView").Add(
            N("ListItem", "Anna, Hello, 10:42 AM", 400, 10, 600, 40),
            N("ListItem", "You, Hi!, Delivered", 400, 60, 600, 40),
            N("ListItem", "Anna, New one", 400, 110, 600, 40));
        var bubbles = PhoneLinkUiTree.ReadBubblesIn(list, "Anna", Now);
        Assert.Equal(new[] { "Hello", "Hi!", "New one" }, Bodies(bubbles));
        Assert.Equal(new bool?[] { false, true, false }, bubbles.Select(b => b.FromMe));
        Assert.Equal("Delivered", bubbles[1].Receipt);
    }
}
