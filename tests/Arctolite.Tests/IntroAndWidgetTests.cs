using Arctolite.Core.Settings;
using Arctolite.UI;

namespace Arctolite.Tests;

public class IntroAndWidgetTests
{
    [Fact]
    public void Sanitizer_turns_default_and_frosted_notes_dark_once_and_keeps_picked_colours()
    {
        var s = new AppSettings();
        s.Widgets.DefaultsAdded = true; s.Widgets.NotesFrostMigrated = true; s.Widgets.NotesDarkMigrated = false; // a 2.4 settings file
        var frost = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right); frost.Color = WidgetItem.FrostNote;
        var plain = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right);
        var yellow = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Small, WidgetSide.Right); yellow.Color = "#D9FFD54F";
        var glass = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Small, WidgetSide.Right); glass.Color = "none";
        s.Widgets.Items.AddRange(new[] { frost, plain, yellow, glass });
        SettingsSanitizer.Sanitize(s);
        Assert.Null(frost.Color); // the new default: dark smoked glass
        Assert.Null(plain.Color);
        Assert.Equal("#D9FFD54F", yellow.Color);
        Assert.Equal("none", glass.Color);
        Assert.True(s.Widgets.NotesDarkMigrated);
        frost.Color = WidgetItem.FrostNote; // picked again by hand afterwards: sticks
        glass.Color = WidgetItem.DarkNote; // "dark" survives the colour check
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetItem.FrostNote, frost.Color);
        Assert.Equal(WidgetItem.DarkNote, glass.Color);
    }

    [Fact]
    public void A_new_install_has_no_sticky_note_and_an_added_one_is_dark()
    {
        var s = new AppSettings();
        SettingsSanitizer.Sanitize(s);
        Assert.DoesNotContain(s.Widgets.Items, i => i.Kind == WidgetKind.Notes);
        var added = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right);
        s.Widgets.Items.Add(added);
        SettingsSanitizer.Sanitize(s);
        Assert.Null(added.Color); // the default: dark smoked glass
    }

    [Fact]
    public void Sanitizer_fixes_an_unknown_widget_look()
    {
        var s = new AppSettings();
        var w = WidgetItem.Make(WidgetKind.Clock, WidgetSize.Small, WidgetSide.Left);
        w.Look = (WidgetLook)42;
        s.Widgets.Items.Add(w);
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetLook.Standard, w.Look);
    }

    [Fact]
    public void Intro_has_one_page_per_topic_in_order()
    {
        var all = IntroPages.All("Arctolite Launch");
        Assert.Equal(Enum.GetValues<IntroTopic>().Where(t => t != IntroTopic.Done), all.Select(p => p.Topic).ToArray());
        Assert.Equal(IntroTopic.Welcome, all[0].Topic);
        Assert.Equal(IntroTopic.Apps, all[^1].Topic);
        Assert.Equal(IntroTopic.Done, IntroPages.All("Arctolite Home", chooseApps: false)[^1].Topic);
        Assert.All(all, p => { Assert.False(string.IsNullOrWhiteSpace(p.Title)); Assert.False(string.IsNullOrWhiteSpace(p.Body)); });
        Assert.DoesNotContain(IntroPages.All("Arctolite Home", chooseApps: false), p => p.Topic == IntroTopic.Apps);
    }

    [Fact]
    public void Pager_stays_within_its_pages()
    {
        var p = new IntroPager(3);
        Assert.True(p.IsFirst);
        Assert.False(p.Back());
        Assert.True(p.Next());
        Assert.True(p.Next());
        Assert.True(p.IsLast);
        Assert.False(p.Next());
        Assert.True(p.GoTo(0));
        Assert.False(p.GoTo(-5));
        Assert.True(p.GoTo(99));
        Assert.Equal(2, p.Index);
    }

    [Fact]
    public void A_swipe_turns_the_page_when_far_enough_or_quick()
    {
        var p = new IntroPager(5, 2);
        Assert.Equal(1, p.SwipeResult(-400, 0.1, 1000)); // dragged left past a third: next
        Assert.Equal(-1, p.SwipeResult(400, 0.1, 1000)); // right: previous
        Assert.Equal(0, p.SwipeResult(-100, 0.1, 1000)); // too short and slow: springs back
        Assert.Equal(1, p.SwipeResult(-80, -1.2, 1000)); // a quick flick
        Assert.Equal(0, p.SwipeResult(-80, 1.2, 1000)); // flicked back the other way
        var first = new IntroPager(5);
        Assert.Equal(0, first.SwipeResult(600, 2, 1000)); // nothing before the first page
        Assert.Equal(20, first.Follow(60)); // and it drags with resistance there
        Assert.Equal(-60, first.Follow(-60));
    }

    [Fact]
    public void Touchpad_flicks_turn_one_page_at_a_time()
    {
        var w = new IntroWheel();
        double t = 0;
        int turns = 0;
        // One two-finger swipe: 30 small deltas 10 ms apart, then inertia.
        for (int i = 0; i < 30; i++) turns += w.Add(25, t += 10);
        Assert.Equal(1, turns);
        // A wheel notch well after the flick: one more page, then back.
        Assert.Equal(1, w.Add(120, t += 2000));
        Assert.Equal(-1, w.Add(-120, t += 600));
        Assert.Equal(0, w.Add(-120, t += 100)); // too soon after the last turn
        Assert.Equal(0, w.Add(double.NaN, t += 1000));
    }

    [Fact]
    public void Only_sideways_drags_turn_intro_pages()
    {
        Assert.Equal(IntroAxis.Horizontal, IntroPaging.Axis(-40, 5));   // swipe left: a page swipe
        Assert.Equal(IntroAxis.Horizontal, IntroPaging.Axis(40, -10));  // swipe right
        Assert.Equal(IntroAxis.Vertical, IntroPaging.Axis(3, 60));      // swipe down: never a page turn
        Assert.Equal(IntroAxis.Vertical, IntroPaging.Axis(-2, -60));    // swipe up
        Assert.Equal(IntroAxis.Vertical, IntroPaging.Axis(30, 30));     // diagonal: a scroll, not a page
        Assert.Equal(IntroAxis.Vertical, IntroPaging.Axis(20, 18));     // mostly down-ish at 45°: still not a page
        Assert.Equal(IntroAxis.Undecided, IntroPaging.Axis(6, 4));      // too small to tell
        Assert.Equal(IntroAxis.Undecided, IntroPaging.Axis(double.NaN, 0));
    }

    [Fact]
    public void Wheel_and_keys_turn_pages_only_sideways()
    {
        Assert.True(IntroPaging.WheelTurnsPage(sideways: true));
        Assert.False(IntroPaging.WheelTurnsPage(sideways: false)); // a wheel or two-finger scroll down only scrolls
        Assert.Equal(1, IntroPaging.KeyTurn(IntroKey.Right));
        Assert.Equal(-1, IntroPaging.KeyTurn(IntroKey.Left));
        foreach (var k in new[] { IntroKey.Up, IntroKey.Down, IntroKey.PageUp, IntroKey.PageDown, IntroKey.Home, IntroKey.End, IntroKey.Other })
            Assert.Equal(0, IntroPaging.KeyTurn(k));
        Assert.True(IntroPaging.KeyScroll(IntroKey.Down) > 0);
        Assert.True(IntroPaging.KeyScroll(IntroKey.Up) < 0);
        Assert.True(IntroPaging.KeyScroll(IntroKey.PageDown) > IntroPaging.KeyScroll(IntroKey.Down));
        Assert.Equal(double.PositiveInfinity, IntroPaging.KeyScroll(IntroKey.End));
        Assert.Equal(0, IntroPaging.KeyScroll(IntroKey.Left));
        Assert.Equal(0, IntroPaging.KeyScroll(IntroKey.Right));
    }

    [Fact]
    public void Intro_shows_on_first_run_and_is_offered_once_to_existing_users()
    {
        Assert.True(IntroPolicy.ShowOnFirstRun(firstRunDone: false, introSeen: false));
        Assert.False(IntroPolicy.ShowOnFirstRun(firstRunDone: false, introSeen: true));
        Assert.False(IntroPolicy.ShowOnFirstRun(firstRunDone: true, introSeen: false));
        Assert.True(IntroPolicy.OfferWhatsNew(firstRunDone: true, introSeen: false, introOffered: false));
        Assert.False(IntroPolicy.OfferWhatsNew(firstRunDone: true, introSeen: false, introOffered: true));
        Assert.False(IntroPolicy.OfferWhatsNew(firstRunDone: true, introSeen: true, introOffered: false));
        Assert.False(IntroPolicy.OfferWhatsNew(firstRunDone: false, introSeen: false, introOffered: false));
    }
}
