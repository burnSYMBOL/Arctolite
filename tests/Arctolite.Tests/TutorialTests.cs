using Arctolite.UI;
using Xunit;

namespace Arctolite.Tests;

public class TutorialTests
{
    static readonly TutorialFeatures Everything = new() { HasFolder = true };

    [Fact]
    public void Every_step_has_words_and_starts_with_welcome_ending_with_done()
    {
        var all = TutorialSteps.All("Arctolite");
        Assert.Equal(Enum.GetValues<TutorialStepId>().Length, all.Count);
        Assert.Equal(TutorialStepId.Welcome, all[0].Id);
        Assert.Equal(TutorialStepId.Done, all[^1].Id);
        Assert.All(all, s => { Assert.False(string.IsNullOrWhiteSpace(s.Title)); Assert.False(string.IsNullOrWhiteSpace(s.Body)); });
        // Ordered as the enum, each once.
        Assert.Equal(Enum.GetValues<TutorialStepId>(), all.Select(s => s.Id));
        // Every step but the first and last is finished by doing it.
        Assert.All(all.Skip(1).SkipLast(1), s => Assert.NotNull(s.CompletedBy));
        Assert.Contains("Ctrl+Alt+I", all.First(s => s.Id == TutorialStepId.AIIsland).Body);
        Assert.Contains("Interactive tutorial", all[^1].Body);
    }

    [Fact]
    public void Steps_for_things_that_are_switched_off_are_left_out()
    {
        Assert.Equal(TutorialSteps.All("A").Count, TutorialSteps.For("A", Everything).Count);
        var bare = new TutorialFeatures
        {
            MorePages = false, AppLibrary = false, HasFolder = false, Apps = 1, HasWidgets = false, AddButton = false,
            StatusArea = false, Edges = false, AI = false, SettingsButton = false,
        };
        var ids = TutorialSteps.For("A", bare).Select(s => s.Id).ToList();
        Assert.Equal(new[] { TutorialStepId.Welcome, TutorialStepId.AppMenu, TutorialStepId.ChangeIcon, TutorialStepId.Search, TutorialStepId.Done }, ids);
        // No folder yet: "Make a folder" comes first, then "Open a folder" opens the one just made.
        var noFolder = TutorialSteps.For("A", new TutorialFeatures()).Select(s => s.Id).ToList();
        Assert.Contains(TutorialStepId.MakeFolder, noFolder);
        Assert.True(noFolder.IndexOf(TutorialStepId.MakeFolder) < noFolder.IndexOf(TutorialStepId.OpenFolder));
        // One app and no folder: neither can be done.
        var one = TutorialSteps.For("A", new TutorialFeatures { Apps = 1 }).Select(s => s.Id).ToList();
        Assert.DoesNotContain(TutorialStepId.OpenFolder, one);
        Assert.DoesNotContain(TutorialStepId.MakeFolder, one);
        Assert.Contains(TutorialStepId.OpenFolder, TutorialSteps.For("A", new TutorialFeatures { Apps = 1, HasFolder = true }).Select(s => s.Id));
        Assert.DoesNotContain(TutorialStepId.AIIsland, TutorialSteps.For("A", new TutorialFeatures { AI = false }).Select(s => s.Id));
        Assert.DoesNotContain(TutorialStepId.AppLibrary, TutorialSteps.For("A", new TutorialFeatures { AppLibrary = false }).Select(s => s.Id));
    }

    [Fact]
    public void A_step_finishes_only_with_its_own_signal()
    {
        var run = new TutorialRun(TutorialSteps.For("A", Everything));
        Assert.Equal(TutorialStepId.Welcome, run.Current!.Id);
        Assert.False(run.Signal(TutorialSignal.PageChanged)); // Welcome is Next only
        Assert.True(run.Next());
        Assert.Equal(TutorialStepId.SwipePages, run.Current!.Id);
        Assert.False(run.Signal(TutorialSignal.CenterOpened)); // out of order: ignored
        Assert.False(run.CurrentDone);
        Assert.True(run.Signal(TutorialSignal.PageChanged));
        Assert.True(run.CurrentDone);
        Assert.False(run.Signal(TutorialSignal.PageChanged)); // once
        Assert.Contains(TutorialStepId.SwipePages, run.Done);
        run.Next();
        Assert.Equal(TutorialStepId.AppLibrary, run.Current!.Id);
        Assert.Equal(TutorialStart.LastHomePage, run.Current.Start);
        Assert.True(run.Signal(TutorialSignal.LibraryShown));
    }

    [Fact]
    public void Next_back_and_skip_move_through_the_steps()
    {
        var run = new TutorialRun(TutorialSteps.For("A", Everything));
        Assert.True(run.IsFirst);
        Assert.False(run.Back());
        while (!run.IsLast) Assert.True(run.Next());
        Assert.Equal(TutorialStepId.Done, run.Current!.Id);
        Assert.True(run.Back());
        Assert.True(run.Next());
        Assert.True(run.Next()); // past the last: finished
        Assert.True(run.Finished);
        Assert.False(run.Skipped);
        Assert.Null(run.Current);
        Assert.False(run.Next());

        var skipped = new TutorialRun(TutorialSteps.For("A", Everything));
        skipped.Next();
        skipped.End();
        Assert.True(skipped.Finished);
        Assert.True(skipped.Skipped);
        Assert.False(skipped.Signal(TutorialSignal.PageChanged));

        Assert.True(new TutorialRun(Array.Empty<TutorialStep>()).Finished);
    }

    [Fact]
    public void It_waits_while_something_unrelated_is_open()
    {
        var steps = TutorialSteps.All("A").ToDictionary(s => s.Id);
        Assert.False(TutorialRules.ShouldWait(steps[TutorialStepId.AppMenu], TutorialOverlay.None));
        Assert.True(TutorialRules.ShouldWait(steps[TutorialStepId.WidgetHold], TutorialOverlay.Sheet)); // the icon sheet is still open
        Assert.False(TutorialRules.ShouldWait(steps[TutorialStepId.ChangeIcon], TutorialOverlay.Menu));  // the app menu is this step's
        Assert.True(TutorialRules.ShouldWait(steps[TutorialStepId.ChangeIcon], TutorialOverlay.Menu | TutorialOverlay.Sheet));
        Assert.False(TutorialRules.ShouldWait(steps[TutorialStepId.MakeFolder], TutorialOverlay.Editing)); // dragging starts editing
        Assert.True(TutorialRules.ShouldWait(steps[TutorialStepId.Done], TutorialOverlay.Settings));
        Assert.Equal(TutorialTarget.AppTile, TutorialRules.Fallback(TutorialTarget.AppMenu));
        Assert.Equal(TutorialTarget.None, TutorialRules.Fallback(TutorialTarget.SearchBar));
        // 3.13: a step with nothing to point at is shown centred, never skipped.
        Assert.True(TutorialRules.ShowCentred(steps[TutorialStepId.WidgetHold], targetFound: false));
        Assert.False(TutorialRules.ShowCentred(steps[TutorialStepId.WidgetHold], targetFound: true));
        Assert.False(TutorialRules.ShowCentred(steps[TutorialStepId.Welcome], targetFound: false)); // already centred: no target
    }

    [Fact]
    public void Offered_once_to_people_who_set_up_before_it()
    {
        Assert.True(TutorialRules.OfferToExisting(firstRunDone: true, tutorialOffered: false, safeMode: false));
        Assert.False(TutorialRules.OfferToExisting(firstRunDone: true, tutorialOffered: true, safeMode: false));
        Assert.False(TutorialRules.OfferToExisting(firstRunDone: false, tutorialOffered: false, safeMode: false)); // first run runs it after setup
        Assert.False(TutorialRules.OfferToExisting(firstRunDone: true, tutorialOffered: false, safeMode: true));
    }

    [Fact]
    public void Shown_once_after_first_run_setup()
    {
        Assert.True(TutorialRules.ShowAfterSetup(firstRunJustDone: true, safeMode: false));
        Assert.False(TutorialRules.ShowAfterSetup(firstRunJustDone: false, safeMode: false));
        Assert.False(TutorialRules.ShowAfterSetup(firstRunJustDone: true, safeMode: true));
        var run = new TutorialRun(TutorialSteps.For("A", Everything));
        Assert.Equal($"1 of {run.Steps.Count}", TutorialRules.Progress(run));
    }

    [Fact]
    public void Spotlight_stays_inside_the_window()
    {
        var area = new TutorialBox(0, 0, 1000, 800);
        var s = TutorialLayout.Spotlight(new TutorialBox(100, 100, 50, 50), 10, area);
        Assert.Equal(new TutorialBox(90, 90, 70, 70), s);
        var edge = TutorialLayout.Spotlight(new TutorialBox(-5, 780, 50, 50), 10, area);
        Assert.Equal(0, edge.X);
        Assert.Equal(800, edge.Bottom);
        Assert.True(TutorialLayout.Spotlight(new TutorialBox(0, 0, 0, 0), 10, area).IsEmpty);
        Assert.True(TutorialLayout.Spotlight(new TutorialBox(2000, 2000, 10, 10), 10, area).IsEmpty);
    }

    [Fact]
    public void Bubble_goes_beside_the_target_and_never_off_screen()
    {
        var area = new TutorialBox(0, 0, 1000, 800);
        // A button at the top: below it.
        var (x, y, side) = TutorialLayout.PlaceBubble(new TutorialBox(900, 20, 60, 40), 360, 200, area);
        Assert.Equal(TutorialSide.Below, side);
        Assert.True(x + 360 <= 1000 - 16); // pulled back inside on the right
        Assert.Equal(78, y);
        // Something at the bottom: above it.
        Assert.Equal(TutorialSide.Above, TutorialLayout.PlaceBubble(new TutorialBox(400, 700, 100, 60), 360, 200, area).Side);
        // Tall target filling the height: beside it.
        Assert.Equal(TutorialSide.Right, TutorialLayout.PlaceBubble(new TutorialBox(20, 10, 300, 780), 360, 200, area).Side);
        Assert.Equal(TutorialSide.Left, TutorialLayout.PlaceBubble(new TutorialBox(600, 10, 380, 780), 360, 200, area).Side);
        // Covers everything: bottom centre over it.
        Assert.Equal(TutorialSide.Center, TutorialLayout.PlaceBubble(new TutorialBox(0, 0, 1000, 800), 360, 200, area).Side);
        // No target: bottom centre.
        var c = TutorialLayout.PlaceBubble(null, 360, 200, area);
        Assert.Equal(TutorialSide.Center, c.Side);
        Assert.Equal(320, c.X);
        // An open menu next to the target is avoided too.
        var withMenu = TutorialLayout.PlaceBubble(new TutorialBox(100, 100, 80, 80), 360, 200, area, avoid: new TutorialBox(180, 100, 240, 500));
        Assert.True(withMenu.Y >= 600 || withMenu.X >= 420);
    }

    [Fact]
    public void Spotlight_eases_between_targets()
    {
        var a = new TutorialBox(0, 0, 100, 100);
        var b = new TutorialBox(100, 100, 200, 200);
        Assert.Equal(new TutorialBox(50, 50, 150, 150), TutorialLayout.Lerp(a, b, 0.5));
        Assert.Equal(b, TutorialLayout.Lerp(default, b, 0.5));
        Assert.Equal(b, TutorialLayout.Lerp(a, b, double.NaN));
        Assert.False(TutorialLayout.Moved(a, new TutorialBox(0.2, 0, 100, 100)));
        Assert.True(TutorialLayout.Moved(a, b));
    }
}
