using Arctolite.Core.Apps.Center;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.7: the global AI and microphone switches, and the AI island's microphone path.</summary>
public class FeatureGateTests
{
    [Fact]
    public void Both_switches_default_on()
    {
        var g = new GeneralSettings();
        Assert.True(g.AIEnabled);
        Assert.True(g.MicrophoneEnabled);
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<GeneralSettings>("{}")!;
        Assert.True(roundTrip.AIEnabled);
        Assert.True(roundTrip.MicrophoneEnabled);
    }

    [Fact]
    public void Switch_raises_changed_only_on_a_real_change()
    {
        var s = new FeatureSwitch();
        var seen = new List<bool>();
        s.Changed += seen.Add;
        Assert.False(s.Set(true));
        Assert.True(s.Set(false));
        Assert.False(s.Set(false));
        Assert.True(s.Set(true));
        Assert.Equal(new[] { false, true }, seen);
    }

    [Fact]
    public void AI_off_hides_only_AI_things()
    {
        Assert.False(FeatureGateRules.AppAllowed("ai", false));
        Assert.False(FeatureGateRules.AppAllowed("AI", false));
        Assert.True(FeatureGateRules.AppAllowed("notes", false));
        Assert.True(FeatureGateRules.AppAllowed("ai", true));
        Assert.True(FeatureGateRules.AppAllowed(null, false));

        Assert.False(FeatureGateRules.EntryAllowed("custom:arctoliteai", false));
        Assert.True(FeatureGateRules.EntryAllowed("custom:arctolitenotes", false));
        Assert.True(FeatureGateRules.EntryAllowed("custom:arctoliteai", true));

        Assert.False(FeatureGateRules.CenterTileAllowed(CenterTiles.AI, false));
        Assert.False(FeatureGateRules.CenterTileAllowed(CenterTiles.Island, false));
        Assert.True(FeatureGateRules.CenterTileAllowed(CenterTiles.WiFi, false));
        Assert.True(FeatureGateRules.CenterTileAllowed(CenterTiles.Island, true));

        Assert.False(FeatureGateRules.SendTargetAllowed("ai.ask", false));
        Assert.True(FeatureGateRules.SendTargetAllowed("notes.new", false));
        Assert.True(FeatureGateRules.SendTargetAllowed("ai.ask", true));
    }

    [Fact]
    public void Shortcut_id_matches_the_AI_apps_tile()
    {
        // ArctoliteAppInfo.ShortcutId is "custom:arctolite" + key.
        Assert.Equal("custom:arctolite" + AIGate.AppKey, AIGate.ShortcutId);
    }

    [Fact]
    public void Hotkeys_need_both_their_setting_and_AI()
    {
        Assert.True(FeatureGateRules.HotkeyActive(true, true));
        Assert.False(FeatureGateRules.HotkeyActive(true, false));
        Assert.False(FeatureGateRules.HotkeyActive(false, true));
    }

    [Fact]
    public void Camera_records_sound_only_with_the_microphone_on()
    {
        Assert.True(FeatureGateRules.AllowAudio(true, true));
        Assert.False(FeatureGateRules.AllowAudio(true, false));
        Assert.False(FeatureGateRules.AllowAudio(false, true));
    }

    [Fact]
    public void AI_tile_comes_back_unless_hidden_or_removed()
    {
        Assert.True(FeatureGateRules.RestoreAITile(true, false, false));
        Assert.False(FeatureGateRules.RestoreAITile(true, true, false));
        Assert.False(FeatureGateRules.RestoreAITile(true, false, true));
        Assert.False(FeatureGateRules.RestoreAITile(false, false, false));
    }

    [Fact]
    public void Microphone_off_exception_says_so()
    {
        var ex = new MicrophoneOffException();
        Assert.Equal("Microphone is off in Settings", ex.Message);
        Assert.IsAssignableFrom<InvalidOperationException>(ex);
    }

    [Fact]
    public void Island_listens_on_open_by_default_and_migrates_once()
    {
        Assert.True(new IslandSettings().ListenOnOpen);
        var old = System.Text.Json.JsonSerializer.Deserialize<IslandSettings>("{\"ListenOnOpen\":false}")!;
        Assert.True(IslandLogic.Migrate(old));
        Assert.True(old.ListenOnOpen);
        old.ListenOnOpen = false; // turned off afterwards: stays off
        Assert.False(IslandLogic.Migrate(old));
        Assert.False(old.ListenOnOpen);
    }

    [Theory]
    [InlineData(false, true, true, false, true, IslandSpeechPlan.MicrophoneOff)]
    [InlineData(true, true, true, false, true, IslandSpeechPlan.Offline)]
    [InlineData(true, true, true, false, false, IslandSpeechPlan.Offline)]
    [InlineData(true, false, false, false, true, IslandSpeechPlan.Windows)]
    [InlineData(true, true, false, true, true, IslandSpeechPlan.Windows)]
    [InlineData(true, true, false, false, true, IslandSpeechPlan.Download)]
    [InlineData(true, true, false, false, false, IslandSpeechPlan.Offer)]
    public void Island_microphone_never_hands_over_to_the_AI_app(bool mic, bool supported, bool ready, bool windows, bool tapped, IslandSpeechPlan want)
    {
        Assert.Equal(want, IslandLogic.SpeechPlan(mic, supported, ready, windows, tapped));
    }

    [Fact]
    public void Download_status_and_size()
    {
        Assert.Equal("Downloading speech recognition… 42%", IslandLogic.DownloadStatus(42, 100));
        Assert.Equal("Downloading speech recognition… 100%", IslandLogic.DownloadStatus(200, 100));
        Assert.Equal("Downloading speech recognition…", IslandLogic.DownloadStatus(5, 0));
        Assert.Equal("52 MB", IslandLogic.SizeText(51_700_000));
        Assert.Equal("1 MB", IslandLogic.SizeText(10));
    }
}
