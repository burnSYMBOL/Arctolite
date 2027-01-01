using Arctolite.Core.Apps.AI;
using Arctolite.Core.Settings;
using Arctolite.UI;

namespace Arctolite.Tests;

public class IntroV38Tests
{
    [Fact]
    public void Choose_apps_is_the_last_page_after_default_apps()
    {
        var all = IntroPages.All("Arctolite").Select(p => p.Topic).ToList();
        Assert.Equal(IntroTopic.Apps, all[^1]);
        Assert.Equal(all.Count - 2, all.IndexOf(IntroTopic.DefaultApps));
        Assert.Equal(all.IndexOf(IntroTopic.AI) + 1, all.IndexOf(IntroTopic.DefaultApps));
        Assert.DoesNotContain(IntroTopic.Done, all);
        Assert.DoesNotContain(IntroTopic.DefaultApps, IntroPages.All("Arctolite", defaultApps: false).Select(p => p.Topic));
        var noApps = IntroPages.All("Arctolite Home", chooseApps: false, defaultApps: false).Select(p => p.Topic).ToList();
        Assert.Equal(IntroTopic.Done, noApps[^1]);
        Assert.DoesNotContain(IntroTopic.Apps, noApps);
    }

    [Fact]
    public void Widget_switches_add_and_remove_by_kind()
    {
        var w = new WidgetSettings();
        Assert.False(IntroWidgets.IsOn(w, WidgetKind.Weather));
        Assert.True(IntroWidgets.Set(w, WidgetKind.Weather, true, WidgetSize.Medium));
        Assert.False(IntroWidgets.Set(w, WidgetKind.Weather, true, WidgetSize.Medium)); // only one
        Assert.True(IntroWidgets.Set(w, WidgetKind.NowPlaying, true, WidgetSize.Medium));
        Assert.Equal(WidgetSide.Left, w.Items.Single(i => i.Kind == WidgetKind.Weather).Side);
        Assert.Equal(WidgetSide.Left, w.Items.Single(i => i.Kind == WidgetKind.NowPlaying).Side);
        Assert.Equal(WidgetSide.Right, IntroWidgets.SideFor(w, WidgetKind.Notes));
        Assert.Equal(1, IntroWidgets.Nearest(new[] { 12.0, 22, 36 }, 20));
        Assert.Equal(2, IntroWidgets.Nearest(new[] { 12.0, 22, 36 }, 99));
        w.Items.Add(WidgetItem.Make(WidgetKind.Weather, WidgetSize.Small, WidgetSide.Right));
        Assert.True(IntroWidgets.Set(w, WidgetKind.Weather, false, WidgetSize.Medium));
        Assert.DoesNotContain(w.Items, i => i.Kind == WidgetKind.Weather);
        Assert.True(IntroWidgets.IsOn(w, WidgetKind.NowPlaying));
        // Hidden widgets read as off; switching one on shows widgets again.
        w.Enabled = false;
        Assert.False(IntroWidgets.IsOn(w, WidgetKind.NowPlaying));
        Assert.True(IntroWidgets.Set(w, WidgetKind.NowPlaying, true, WidgetSize.Medium));
        Assert.True(w.Enabled);
        Assert.Equal(new[] { WidgetKind.Calendar, WidgetKind.Weather, WidgetKind.NowPlaying }, IntroWidgets.Main);
        Assert.Empty(IntroWidgets.Main.Intersect(IntroWidgets.Extra));
        Assert.Contains(WidgetKind.Notes, IntroWidgets.Extra);
    }

    [Fact]
    public void AI_page_starts_on_Gemma_3_1B_and_reminds_once()
    {
        Assert.Equal("gemma3-1b", ModelCatalog.DefaultKey);
        Assert.NotNull(ModelCatalog.Find(ModelCatalog.DefaultKey));
        Assert.Equal("gemma3-1b", IntroAIRules.StartKey("qwen3-4b-instruct", false, ModelCatalog.DefaultKey));
        Assert.Equal("gemma3-1b", IntroAIRules.StartKey(null, true, ModelCatalog.DefaultKey));
        Assert.Equal("qwen3-4b-instruct", IntroAIRules.StartKey("qwen3-4b-instruct", true, ModelCatalog.DefaultKey));
        Assert.True(IntroAIRules.RemindOnNext(true, false, false, false));
        Assert.False(IntroAIRules.RemindOnNext(true, false, false, true));
        Assert.False(IntroAIRules.RemindOnNext(false, false, false, false));
        Assert.False(IntroAIRules.RemindOnNext(true, true, false, false));
        Assert.False(IntroAIRules.RemindOnNext(true, false, true, false));
        Assert.True(IntroAIRules.GetVoice(true, true, false, false, true));
        Assert.False(IntroAIRules.GetVoice(true, false, false, false, true));
        Assert.False(IntroAIRules.GetVoice(true, true, false, false, false));
        Assert.True(IntroAIRules.Matches("", "Gemma 3 1B", "Gemma", ""));
        Assert.True(IntroAIRules.Matches("1b gemma", "Gemma 3 1B", "Gemma", ""));
        Assert.False(IntroAIRules.Matches("qwen", "Gemma 3 1B", "Gemma", "small"));
    }
}
