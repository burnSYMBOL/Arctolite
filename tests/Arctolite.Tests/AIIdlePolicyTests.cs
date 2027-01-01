using System.Text.Json;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>3.18: llama-server is stopped after the idle time ("Free memory when the AI is idle") unless something holds it.</summary>
[Collection("DeviceProfile")] // UnloadAfter reads the device class (StartupTests changes it)
public class AIIdlePolicyTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    static AISettings Idle(int minutes) => new() { KeepModelLoaded = false, IdleUnloadMinutes = minutes };

    [Fact]
    public void New_settings_free_memory_after_five_minutes()
    {
        var s = new AISettings();
        Assert.False(s.KeepModelLoaded);
        Assert.Equal(TimeSpan.FromMinutes(5), AIIdlePolicy.UnloadAfter(s));
        Assert.Equal(1, AIIdlePolicy.ChoiceIndex(s));
    }

    [Fact]
    public void Never_and_local_api_keep_it_loaded()
    {
        Assert.Null(AIIdlePolicy.UnloadAfter(new AISettings { KeepModelLoaded = true }));
        Assert.Null(AIIdlePolicy.UnloadAfter(new AISettings { LocalApi = true })); // other apps call llama-server directly
    }

    [Fact]
    public void Unloads_only_after_the_idle_time()
    {
        var s = Idle(5);
        Assert.Equal(AIIdlePolicy.Decision.Wait, AIIdlePolicy.Decide(s, true, false, 0, T0, T0.AddMinutes(4), out var due));
        Assert.Equal(T0.AddMinutes(5), due);
        Assert.Equal(AIIdlePolicy.Decision.Unload, AIIdlePolicy.Decide(s, true, false, 0, T0, T0.AddMinutes(5), out _));
    }

    [Fact]
    public void Never_unloads_while_held_answering_or_stopped()
    {
        var s = Idle(2);
        var late = T0.AddHours(1);
        Assert.Equal(AIIdlePolicy.Decision.Keep, AIIdlePolicy.Decide(s, true, false, holds: 1, T0, late, out _)); // voice chat, window in use
        Assert.Equal(AIIdlePolicy.Decision.Wait, AIIdlePolicy.Decide(s, true, answering: true, 0, T0, late, out var due)); // streaming
        Assert.Equal(late.AddMinutes(2), due);
        Assert.Equal(AIIdlePolicy.Decision.Keep, AIIdlePolicy.Decide(s, running: false, false, 0, T0, late, out _));
        Assert.Equal(AIIdlePolicy.Decision.Keep, AIIdlePolicy.Decide(new AISettings { KeepModelLoaded = true }, true, false, 0, T0, late, out _));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(5, 1)]
    [InlineData(15, 2)]
    [InlineData(30, 3)]
    [InlineData(0, 4)]
    public void Chips_round_trip(int minutes, int index)
    {
        var s = new AISettings();
        AIIdlePolicy.Choose(s, minutes);
        Assert.Equal(index, AIIdlePolicy.ChoiceIndex(s));
        Assert.Equal(minutes == 0, s.KeepModelLoaded);
    }

    [Fact]
    public void Old_one_hour_choice_shows_nearest_chip() =>
        Assert.Equal(3, AIIdlePolicy.ChoiceIndex(Idle(60)));

    [Fact]
    public void Old_default_moves_to_the_new_one_once()
    {
        // A 3.17 settings.json written with the old defaults (keep loaded, 15 min) and no migration flag.
        var old = JsonSerializer.Deserialize<AISettings>("{\"KeepModelLoaded\":true,\"IdleUnloadMinutes\":15}")!;
        Assert.True(AIIdlePolicy.Migrate(old));
        Assert.False(old.KeepModelLoaded);
        Assert.Equal(5, old.IdleUnloadMinutes);
        // Afterwards "Never" chosen on purpose stays.
        old.KeepModelLoaded = true;
        Assert.False(AIIdlePolicy.Migrate(old));
        Assert.True(old.KeepModelLoaded);
    }

    [Fact]
    public void User_choices_survive_the_migration()
    {
        var mine = JsonSerializer.Deserialize<AISettings>("{\"KeepModelLoaded\":true,\"IdleUnloadMinutes\":30}")!;
        AIIdlePolicy.Migrate(mine);
        Assert.True(mine.KeepModelLoaded);
        var off = JsonSerializer.Deserialize<AISettings>("{\"KeepModelLoaded\":false,\"IdleUnloadMinutes\":15}")!;
        AIIdlePolicy.Migrate(off);
        Assert.Equal(15, off.IdleUnloadMinutes);
    }

    [Fact]
    public void Sheet_fix_runs_the_migration()
    {
        var s = Arctolite.UI.Apps.AI.AISettingsMigration.Fix(JsonSerializer.Deserialize<AISettings>("{\"KeepModelLoaded\":true,\"IdleUnloadMinutes\":15}"));
        Assert.True(s.IdleUnloadMigrated);
        Assert.False(s.KeepModelLoaded);
    }

    [Fact]
    public async Task Engine_warm_and_hold_are_safe_when_not_installed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ai-idle-" + Guid.NewGuid().ToString("N"));
        await using var e = new AIEngine(dir, new AISettings());
        e.Warm(); // nothing installed: no start, no throw
        using (e.HoldLoaded("test")) { }
        Assert.NotEqual(AIState.Starting, e.Status.State);
    }

    [Fact]
    public void Light_pcs_shorten_only_the_default_idle_time()
    {
        Assert.Equal(TimeSpan.FromMinutes(2.5), AIIdlePolicy.UnloadAfter(new AISettings(), 0.5));
        Assert.Equal(TimeSpan.FromMinutes(5), AIIdlePolicy.UnloadAfter(new AISettings(), 1));
        // Chosen by the user (even the default value): kept exactly.
        var mine = new AISettings();
        AIIdlePolicy.Choose(mine, 5);
        Assert.True(mine.IdleUnloadChosen);
        Assert.Equal(TimeSpan.FromMinutes(5), AIIdlePolicy.UnloadAfter(mine, 0.5));
        Assert.Equal(TimeSpan.FromMinutes(15), AIIdlePolicy.UnloadAfter(Idle(15), 0.5));
        Assert.Null(AIIdlePolicy.UnloadAfter(new AISettings { KeepModelLoaded = true }, 0.5));
        // The flag survives a save (JSON) round trip.
        var back = JsonSerializer.Deserialize<AISettings>(JsonSerializer.Serialize(mine))!;
        Assert.True(back.IdleUnloadChosen);
    }

    [Fact]
    public void Light_pcs_let_speech_models_and_hidden_web_views_go_sooner()
    {
        Assert.Equal(TimeSpan.FromMinutes(1.5), Arctolite.Core.Speech.SpeechIdle.Scaled(0.5));
        Assert.Equal(Arctolite.Core.Speech.SpeechIdle.ModelIdle, Arctolite.Core.Speech.SpeechIdle.Scaled(1));
        Assert.Equal(TimeSpan.FromSeconds(15), Arctolite.Core.Visibility.WebViewSleepPolicy.SuspendAfterFor(0.5));
        Assert.Equal(TimeSpan.FromSeconds(30), Arctolite.Core.Visibility.WebViewSleepPolicy.SuspendAfterFor(1));
        Assert.Equal(Arctolite.Core.Visibility.WebViewSleepPolicy.Rest.Suspend,
            Arctolite.Core.Visibility.WebViewSleepPolicy.Decide(false, TimeSpan.FromSeconds(20), false, false, false, false, TimeSpan.FromSeconds(15)));
        Assert.Equal(Arctolite.Core.Visibility.WebViewSleepPolicy.Rest.Low,
            Arctolite.Core.Visibility.WebViewSleepPolicy.Decide(false, TimeSpan.FromSeconds(20), false, false, false, false));
    }
}
