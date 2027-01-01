using Arctolite.Services.AppManager;

namespace Arctolite.Tests;

/// <summary>Arctolite's "Choose your apps" (pure logic).</summary>
public class AppPickerTests
{
    // ───────────── Choose your apps  ─────────────

    static readonly string[] Old17 = { "files", "player", "photos", "browser", "music", "notes", "reader", "calendar", "calculator", "weather", "camera", "clock", "mail", "news", "reminders", "whiteboard", "ai" };
    static readonly string[] New8 = { "maps", "messages", "podcasts", "translate", "memos", "bible", "almanac", "edges" };
    static string[] All => Old17.Concat(New8).ToArray();

    [Fact]
    public void FirstRunOffersEveryAppTicked()
    {
        var offered = new List<string>();
        Assert.False(AppPickerRules.Migrate(offered, Array.Empty<string>(), All));
        var (kind, keys) = AppPickerRules.Pending(All, offered);
        Assert.Equal(PickerKind.Full, kind);
        Assert.Equal(All.Length, keys.Count);
        Assert.All(keys, k => Assert.True(AppPickerRules.DefaultTicked(k, kind, new List<string>())));
        // Nothing is put on Home before the choice is made.
        Assert.All(All, k => Assert.False(AppPickerRules.ShouldSeed(k, offered, new List<string>(), new List<string>())));
    }

    [Fact]
    public void UpgradingOffersOnlyTheNewApps()
    {
        var offered = new List<string>();
        var seeded = Old17.ToList();
        Assert.True(AppPickerRules.Migrate(offered, seeded, All));
        Assert.Equal(17, offered.Count);
        var (kind, keys) = AppPickerRules.Pending(All, offered);
        Assert.Equal(PickerKind.NewApps, kind);
        Assert.Equal(New8, keys);
        Assert.Equal("Add 8 apps", AppPickerRules.ContinueText(kind, 8, 8));
        // Migrating twice changes nothing.
        Assert.False(AppPickerRules.Migrate(offered, seeded, All));
    }

    [Fact]
    public void AnswersHideAndShowApps()
    {
        var offered = new List<string>();
        var hidden = new List<string>();
        var ticked = All.Where(k => k is not ("mail" or "news")).ToList();
        AppPickerRules.Apply(All, ticked, offered, hidden);
        Assert.Equal(All.Length, offered.Count);
        Assert.Equal(new[] { "mail", "news" }, hidden);
        Assert.Equal(PickerKind.None, AppPickerRules.Pending(All, offered).kind);
        Assert.True(AppPickerRules.ShouldSeed("music", offered, hidden, new List<string>()));
        Assert.False(AppPickerRules.ShouldSeed("mail", offered, hidden, new List<string>()));
        Assert.False(AppPickerRules.ShouldSeed("music", offered, hidden, new List<string> { "music" })); // removed by hand stays removed
        Assert.False(AppPickerRules.IsVisible("news", hidden));
        // Reopened from Settings: ticks follow today's state; ticking Mail again shows it.
        Assert.False(AppPickerRules.DefaultTicked("mail", PickerKind.None, hidden));
        Assert.True(AppPickerRules.DefaultTicked("music", PickerKind.None, hidden));
        AppPickerRules.Apply(new[] { "mail" }, new[] { "mail" }, offered, hidden);
        Assert.Equal(new[] { "news" }, hidden);
    }

    [Fact]
    public void AFutureAppIsOfferedOnce()
    {
        var offered = All.ToList();
        var hidden = new List<string>();
        var future = All.Append("garden").ToArray();
        var (kind, keys) = AppPickerRules.Pending(future, offered);
        Assert.Equal(PickerKind.NewApps, kind);
        Assert.Equal(new[] { "garden" }, keys);
        Assert.False(AppPickerRules.ShouldSeed("garden", offered, hidden, new List<string>()));
        AppPickerRules.Apply(keys, Array.Empty<string>(), offered, hidden); // "Not now"
        Assert.Equal(PickerKind.None, AppPickerRules.Pending(future, offered).kind);
        Assert.Contains("garden", hidden);
        Assert.Equal("Not now", AppPickerRules.ContinueText(PickerKind.NewApps, 0, 1));
    }

    [Theory]
    [InlineData(25, 25, "Continue with all 25 apps")]
    [InlineData(3, 25, "Continue with 3 apps")]
    [InlineData(1, 25, "Continue with 1 app")]
    [InlineData(0, 25, "Continue without apps")]
    public void ContinueSaysWhatHappens(int ticked, int total, string text) => Assert.Equal(text, AppPickerRules.ContinueText(PickerKind.Full, ticked, total));
}
