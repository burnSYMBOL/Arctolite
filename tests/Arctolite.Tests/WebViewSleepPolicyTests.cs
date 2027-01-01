using Arctolite.Core.Visibility;
using Rest = Arctolite.Core.Visibility.WebViewSleepPolicy.Rest;

namespace Arctolite.Tests;

public class WebViewSleepPolicyTests
{
    static Rest D(bool seen = false, int secs = 60, bool audio = false, bool dl = false, bool busy = false, bool compat = false) =>
        WebViewSleepPolicy.Decide(seen, TimeSpan.FromSeconds(secs), audio, dl, busy, compat);

    [Fact] public void Seen_is_normal() => Assert.Equal(Rest.Normal, D(seen: true));
    [Fact] public void Just_hidden_is_low_memory() => Assert.Equal(Rest.Low, D(secs: 5));
    [Fact] public void Hidden_thirty_seconds_suspends() => Assert.Equal(Rest.Suspend, D(secs: 30));
    [Fact] public void Audio_downloads_and_busy_never_suspend()
    {
        Assert.Equal(Rest.Low, D(audio: true));
        Assert.Equal(Rest.Low, D(dl: true));
        Assert.Equal(Rest.Low, D(busy: true));
    }
    [Fact] public void Compatibility_rendering_changes_nothing() => Assert.Equal(Rest.Normal, D(compat: true));
}
