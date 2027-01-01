using Arctolite.Core.Models;
using Arctolite.Core.Settings;
using Arctolite.Core.Tutorial;
using Arctolite.UI;
using Xunit;

namespace Arctolite.Tests;

public class TutorialDemoTests
{
    static readonly DemoContext Full = new() { HomePages = 2, Library = true, WidgetHasOwnLook = true };

    [Fact]
    public void Every_step_but_welcome_and_done_demonstrates_itself()
    {
        foreach (var id in Enum.GetValues<TutorialStepId>())
        {
            var ops = TutorialDemos.For(id, Full);
            if (id is TutorialStepId.Welcome or TutorialStepId.Done) Assert.Empty(ops);
            else Assert.NotEmpty(ops);
        }
    }

    [Fact]
    public void Welcome_says_it_shows_itself_and_puts_things_back()
    {
        var welcome = TutorialSteps.All("Arctolite")[0].Body;
        Assert.Contains("shows itself", welcome);
        Assert.Contains("put back", welcome);
    }

    [Fact]
    public void Demos_close_what_they_open()
    {
        foreach (var id in Enum.GetValues<TutorialStepId>())
        {
            var ops = TutorialDemos.For(id, Full).Select(o => o.Action).ToList();
            void Pair(DemoAction open, params DemoAction[] close)
            {
                int i = ops.IndexOf(open);
                if (i < 0) return;
                Assert.True(ops.Skip(i + 1).Any(close.Contains), $"{id}: {open} is never closed");
            }
            Pair(DemoAction.OpenFolder, DemoAction.CloseFolder);
            Pair(DemoAction.OpenAppMenu, DemoAction.CloseMenu, DemoAction.OpenChangeIcon);
            Pair(DemoAction.OpenChangeIcon, DemoAction.CloseSheet);
            Pair(DemoAction.OpenWidgetCustomize, DemoAction.CloseSheet);
            Pair(DemoAction.OpenAddChooser, DemoAction.CloseSheet);
            Pair(DemoAction.OpenCenter, DemoAction.CloseCenter);
            Pair(DemoAction.OpenSearch, DemoAction.ClearSearch);
            Pair(DemoAction.ShowEdgeHandle, DemoAction.HideEdgeHandle);
            Pair(DemoAction.OpenIsland, DemoAction.CloseIsland);
            Pair(DemoAction.OpenSettings, DemoAction.CloseSettings);
            // Swiping away always comes back to the first page.
            if (ops.Contains(DemoAction.GoToPage2) || ops.Contains(DemoAction.GoToLibrary)) Assert.Equal(DemoAction.GoToFirstPage, ops[^1]);
        }
    }

    [Fact]
    public void Pages_demo_uses_page_two_or_the_library()
    {
        Assert.Equal(DemoAction.GoToPage2, TutorialDemos.For(TutorialStepId.SwipePages, Full)[0].Action);
        Assert.Equal(DemoAction.GoToLibrary, TutorialDemos.For(TutorialStepId.SwipePages, Full with { HomePages = 1 })[0].Action);
        Assert.Empty(TutorialDemos.For(TutorialStepId.SwipePages, new DemoContext { HomePages = 1, Library = false }));
        Assert.Contains(TutorialDemos.For(TutorialStepId.AppLibrary, Full), o => o.Action == DemoAction.GoToLibrary);
        Assert.Empty(TutorialDemos.For(TutorialStepId.AppLibrary, Full with { Library = false }));
    }

    [Fact]
    public void Search_types_an_answer_that_needs_nothing_online_and_island_is_skipped_without_ai()
    {
        var search = TutorialDemos.For(TutorialStepId.Search, Full);
        Assert.Equal(TutorialDemos.SampleQuery, search.Single(o => o.Action == DemoAction.TypeQuery).Arg);
        Assert.Empty(TutorialDemos.For(TutorialStepId.AIIsland, Full with { Island = false }));
        Assert.Equal("Appearance", TutorialDemos.For(TutorialStepId.Settings, Full).Single(o => o.Action == DemoAction.ShowSettingsCategory).Arg);
    }

    [Fact]
    public void Widget_demo_changes_its_own_look_only_when_it_has_one()
    {
        Assert.Equal(2, TutorialDemos.For(TutorialStepId.WidgetHold, Full).Count(o => o.Action == DemoAction.ChangeWidget));
        var plain = TutorialDemos.For(TutorialStepId.WidgetHold, Full with { WidgetHasOwnLook = false });
        Assert.Equal("style", plain.Single(o => o.Action == DemoAction.ChangeWidget).Arg);
    }

    [Fact]
    public void Widget_choices_always_differ_from_now()
    {
        Assert.Equal(ClockFace.OledBlack, TutorialDemos.ClockFaceFor(ClockFace.Classic));
        Assert.Equal(ClockFace.Classic, TutorialDemos.ClockFaceFor(ClockFace.OledBlack));
        Assert.Equal(WidgetLook.Solid, TutorialDemos.LookFor(WidgetLook.Standard));
        Assert.Equal(WidgetLook.Clear, TutorialDemos.LookFor(WidgetLook.Solid));
        var colours = new[] { ("Dark", "dark"), ("Pink", "#D9FF8FB1"), ("Blue", "#D98EC5FF") };
        Assert.Equal("Pink", TutorialDemos.NoteColourFor(null, colours));
        Assert.Equal("Blue", TutorialDemos.NoteColourFor("#d9ff8fb1", colours));
        Assert.Equal("Dark", TutorialDemos.NoteColourFor("x", new[] { ("Dark", "dark") }));
        Assert.Null(TutorialDemos.NoteColourFor("dark", new[] { ("Dark", "dark") }));
    }

    [Fact]
    public void Reduced_motion_has_no_finger_and_nothing_glides_but_keeps_reading_time()
    {
        Assert.False(DemoTiming.ShowFinger(reduced: true, animationsOn: true));
        Assert.False(DemoTiming.ShowFinger(reduced: false, animationsOn: false));
        Assert.True(DemoTiming.ShowFinger(false, true));
        Assert.Equal(0, DemoTiming.MoveMs(true, true));
        Assert.Equal(0, DemoTiming.TypeMs(true, true));
        Assert.All(Enum.GetValues<DemoGesture>(), g => Assert.Equal(0, DemoTiming.GestureMs(g, true, true)));
        Assert.True(DemoTiming.MoveMs(false, true) > 0);
        Assert.True(DemoTiming.GestureMs(DemoGesture.Drag, false, true) > DemoTiming.GestureMs(DemoGesture.Tap, false, true));
        var op = new DemoOp(DemoAction.Look, HoldMs: 1200);
        Assert.Equal(1200, DemoTiming.HoldMs(op));
        Assert.Equal(5000, DemoTiming.HoldMs(op with { HoldMs = 99999 }));
    }

    [Fact]
    public void Demo_run_plays_stops_on_input_and_replays_from_the_start()
    {
        var run = new TutorialDemoRun(TutorialDemos.For(TutorialStepId.ControlCenter, Full));
        Assert.Equal(DemoState.Ready, run.State);
        Assert.False(run.CanReplay);
        int g = run.Start();
        Assert.True(run.Playing);
        Assert.False(TutorialDemoRules.AcceptSignal(run));
        Assert.False(TutorialDemoRules.MayWait(run));
        Assert.Equal(DemoAction.OpenCenter, run.Next(g)!.Action);
        // The user touches Home: it stops, and the old play does nothing more.
        Assert.True(run.Interrupt());
        Assert.False(run.Interrupt());
        Assert.Null(run.Next(g));
        Assert.False(run.IsCurrent(g));
        Assert.Equal(DemoState.Paused, run.State);
        Assert.True(run.CanReplay);
        Assert.True(TutorialDemoRules.AcceptSignal(run));
        // Replay: from the first op again, with a new generation.
        int g2 = run.Start();
        Assert.NotEqual(g, g2);
        Assert.Equal(DemoAction.OpenCenter, run.Next(g2)!.Action);
        Assert.Equal(DemoAction.CloseCenter, run.Next(g2)!.Action);
        Assert.Null(run.Next(g2));
        Assert.Equal(DemoState.Finished, run.State);
        Assert.True(run.CanReplay);
        // Leaving the step stops anything playing.
        int g3 = run.Start();
        run.Stop();
        Assert.Null(run.Next(g3));
    }

    [Fact]
    public void A_step_without_a_demo_is_finished_from_the_start()
    {
        var run = new TutorialDemoRun(Array.Empty<DemoOp>());
        Assert.Equal(DemoState.Finished, run.State);
        Assert.Equal(-1, run.Start());
        Assert.False(run.CanReplay);
        Assert.True(TutorialDemoRules.AcceptSignal(null));
    }

    [Fact]
    public void Input_on_the_bubble_doesnt_stop_the_demo_and_hints_follow_the_state()
    {
        Assert.False(TutorialDemoRules.StopsDemo(onTutorialUi: true));
        Assert.True(TutorialDemoRules.StopsDemo(onTutorialUi: false));
        Assert.Contains("Watch", TutorialDemoRules.Hint(DemoState.Playing, true, false));
        Assert.Contains("try", TutorialDemoRules.Hint(DemoState.Finished, true, false));
        Assert.Contains("Replay", TutorialDemoRules.Hint(DemoState.Paused, false, false));
        Assert.Equal("", TutorialDemoRules.Hint(DemoState.Finished, false, false));
        Assert.Contains("Nice", TutorialDemoRules.Hint(DemoState.Playing, true, true));
    }

    // ───────── snapshot and restore ─────────

    static (AppSettings s, LayoutStore l, UserData u) Home()
    {
        var s = new AppSettings();
        s.Widgets.Items.Add(new WidgetItem { Id = "clock1", Kind = WidgetKind.Clock, ClockFace = ClockFace.Classic });
        s.Widgets.Items.Add(new WidgetItem { Id = "note1", Kind = WidgetKind.Notes, Text = "milk", Color = "dark" });
        var l = new LayoutStore();
        l.Landscape.Pages.Add(new PageModel { Tiles = { TileModel.ForApp("a", 0), TileModel.ForApp("b", 1), TileModel.ForApp("c", 2) } });
        l.Dock.Add("a");
        var u = new UserData();
        u.Get("a").CustomIconPath = @"C:\icons\a.png";
        u.Get("b").LaunchCount = 3;
        return (s, l, u);
    }

    static (AppSettings s, LayoutStore l, UserData u) Copy(TutorialSnapshot snap) =>
        (Arctolite.Core.Persistence.Json.Deserialize<AppSettings>(snap.Settings)!,
         Arctolite.Core.Persistence.Json.Deserialize<LayoutStore>(snap.Layout)!,
         Restored(Arctolite.Core.Persistence.Json.Deserialize<UserData>(snap.User)!));

    static UserData Restored(UserData u) { u.Apps = new(u.Apps, StringComparer.OrdinalIgnoreCase); return u; }

    [Fact]
    public void Snapshot_from_a_run_of_another_version_is_stale()
    {
        var (s, l, u) = Home();
        s.General.LastRunVersion = "3.14.0";
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        Assert.True(TutorialRestore.IsFromLastRun(snap, s));
        s.General.LastRunVersion = "3.13.0"; // an older copy ran (and saved) since: restoring would roll that back
        Assert.False(TutorialRestore.IsFromLastRun(snap, s));
    }

    [Fact]
    public void Nothing_changed_nothing_to_restore()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        var plan = TutorialRestore.Plan(snap, s, l, u);
        Assert.False(plan.Any);
        Assert.Empty(plan.IconsChanged);
    }

    [Fact]
    public void Demo_changes_are_put_back_exactly()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        var (s0, l0, u0) = Copy(snap);

        // What the demos (and trying things) did: a folder, a widget's face and style, an icon, a dock change.
        var e = new Arctolite.Core.Layout.LayoutEngine(l.Landscape, 28, true);
        Assert.NotNull(Arctolite.Core.Layout.HomeDrop.Merge(e, l.Landscape.Pages[0].Tiles[1].Id, "b", l.Landscape.Pages[0].Tiles[0].Id, _ => null));
        s.Widgets.Items[0].ClockFace = ClockFace.OledBlack;
        s.Widgets.Items[1].Color = "#D9FF8FB1";
        s.Widgets.Items[1].Look = WidgetLook.Solid;
        u.Get("c").CustomIconPath = @"C:\icons\c.png";
        u.Get("a").CustomIconAsIs = true;
        l.Dock.Add("c");

        var plan = TutorialRestore.Plan(snap, s, l, u);
        Assert.True(plan.Any);
        Assert.Equal(Arctolite.Core.Persistence.Json.Serialize(s0), Arctolite.Core.Persistence.Json.Serialize(plan.Settings!));
        Assert.Equal(Arctolite.Core.Persistence.Json.Serialize(l0), Arctolite.Core.Persistence.Json.Serialize(plan.Layout!));
        Assert.Equal(Arctolite.Core.Persistence.Json.Serialize(u0), Arctolite.Core.Persistence.Json.Serialize(plan.User!));
        Assert.DoesNotContain(plan.Layout!.Landscape.Pages[0].Tiles, t => t.IsFolder);
        Assert.Equal(new[] { "a", "c" }, plan.IconsChanged.OrderBy(x => x));
        Assert.Equal(StringComparer.OrdinalIgnoreCase, plan.User!.Apps.Comparer);
    }

    [Fact]
    public void Restore_keeps_what_isnt_a_customisation()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        s.General.TutorialOffered = true;
        s.General.FirstRunDone = true;
        s.Widgets.Items[1].Text = "milk, eggs";   // typed in the note during the tour
        s.Widgets.Items[1].Color = "#D98EC5FF";   // the demo's colour
        u.Get("b").LaunchCount = 4;               // opened an app
        u.Get("z").LaunchCount = 1;
        u.RecentSearches.Add("weather");
        l.ResumePage = 2;

        var plan = TutorialRestore.Plan(snap, s, l, u);
        Assert.NotNull(plan.Settings);
        Assert.True(plan.Settings!.General.TutorialOffered);
        Assert.True(plan.Settings.General.FirstRunDone);
        Assert.Equal("milk, eggs", plan.Settings.Widgets.Items[1].Text);
        Assert.Equal("dark", plan.Settings.Widgets.Items[1].Color);
        // Only history changed in the user data and layout: nothing to put back there.
        Assert.Null(plan.User);
        Assert.Null(plan.Layout);
    }

    [Fact]
    public void Only_flags_changed_means_no_settings_restore()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        s.General.TutorialOffered = true;
        s.General.LastRunVersion = "9.9";
        Assert.False(TutorialRestore.Plan(snap, s, l, u).Any);
    }

    [Fact]
    public void A_saved_snapshot_round_trips_and_a_damaged_one_is_ignored()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc));
        var back = TutorialSnapshot.Parse(snap.ToJson());
        Assert.NotNull(back);
        Assert.Equal(snap.Settings, back!.Settings);
        Assert.Equal(snap.Layout, back.Layout);
        Assert.Equal(snap.User, back.User);
        Assert.Null(TutorialSnapshot.Parse(null));
        Assert.Null(TutorialSnapshot.Parse(""));
        Assert.Null(TutorialSnapshot.Parse("{ not json"));
        Assert.Null(TutorialSnapshot.Parse("{\"Version\":1,\"Settings\":\"\",\"Layout\":\"{}\",\"User\":\"{}\"}"));
        Assert.Null(TutorialSnapshot.Parse("{\"Version\":1,\"Settings\":\"[1]\",\"Layout\":\"{}\",\"User\":\"{}\"}"));
        Assert.Equal("tutorial-in-progress.json", TutorialSnapshot.FileName);
    }

    [Fact]
    public void Restoring_twice_is_harmless()
    {
        var (s, l, u) = Home();
        var snap = TutorialSnapshot.Take(s, l, u, DateTime.UtcNow);
        s.Widgets.Items[0].ClockFace = ClockFace.OledBlack;
        var plan = TutorialRestore.Plan(snap, s, l, u);
        var again = TutorialRestore.Plan(snap, plan.Settings!, l, u);
        Assert.False(again.Any);
    }
}
