using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// "ArctoliteNews --self-test folder": saves and reads everything News keeps, without a window. The packaged program
/// is trimmed, so this shows that nothing it needs to read its own files was cut away.
/// </summary>
static class SelfTest
{
    static bool Sync()
    {
        var m = new SyncMemory { Stories = { ["a"] = 1 }, All = new SyncFile { Marks = { ["a"] = new SyncMark { B = 1, T = 2 } }, Feeds = { ["u"] = new SyncFeed { Title = "T", Gone = true } } } }; AppHost.Save(NewsApp.Info, m, "sync.json");
        return AppHost.Load<SyncMemory>(NewsApp.Info, "sync.json") is { All: { } all, Stories.Count: 1 } b && b.Me == m.Me && all.Marks["a"].T == 2 && all.Feeds["u"].Gone;
    }

    public static int Run(string folder)
    {
        Storage.AppsRoot = folder;
        var parsed = FeedParser.Parse("<rss version='2.0'><channel><title>T</title><item><title>One</title><guid>1</guid><category>c</category><description>&lt;p&gt;Hi&lt;/p&gt;</description></item></channel></rss>", new Uri("https://example.com/feed"));
        var sub = new Subscription { Url = "https://example.com/feed", Folder = "F" };
        var list = new List<Article>();
        NewsMerge.Merge(sub, list, parsed, [], DateTimeOffset.UtcNow);
        AppHost.Save(NewsApp.Info, new NewsSettings { Rules = { new NewsRule { Keyword = "x" } }, Look = AppLook.Light });
        AppHost.Save(NewsApp.Info, new List<Subscription> { sub }, "subscriptions.json");
        AppHost.Save(NewsApp.Info, list, Path.Combine("articles", sub.Id + ".json"));
        var file = Path.Combine("articles", sub.Id + ".json");
        (string What, bool Ok)[] all =
        [
            ("settings", AppHost.Load<NewsSettings>(NewsApp.Info) is { Look: AppLook.Light, Rules: [{ Keyword: "x" }] }),
            ("feeds", AppHost.Load<List<Subscription>>(NewsApp.Info, "subscriptions.json") is [{ Folder: "F", Title: "T" }]),
            ("stories", AppHost.Load<List<Article>>(NewsApp.Info, file) is [{ Title: "One", Tags: ["c"] }]),
            ("sync", Sync()),
            ("OPML", Opml.Parse(Opml.Write([new OpmlFeed(sub.Url, "T", null, "F")])) is [{ Folder: "F" }]),
            ("encodings", FeedClient.Decode([0xE9], "windows-1252") == "é"),
        ];
        foreach (var (what, good) in all) if (!good) Console.WriteLine("Failed: " + what);
        bool ok = all.All(x => x.Ok);
        Console.WriteLine(ok ? "Self-test passed" : "Self-test FAILED");
        return ok ? 0 : 1;
    }
}
