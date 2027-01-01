using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Arctolite.Core.Install;
using Arctolite.Core.Settings;
using Arctolite.UI;

namespace Arctolite.Tests;

/// <summary>First run survives a restart (the intro's page and what it covered), and failed downloads say what to do.</summary>
public class SetupResumeTests
{
    static readonly IReadOnlyList<IntroPageText> Pages = IntroPages.All("Arctolite");

    [Fact]
    public void Intro_resumes_on_the_saved_topic()
    {
        int ai = Pages.ToList().FindIndex(p => p.Topic == IntroTopic.AI);
        Assert.True(ai > 0);
        Assert.Equal(ai, IntroResume.StartPage(Pages, "AI"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NoSuchTopic")]
    public void Intro_starts_at_the_first_page_without_a_usable_saved_topic(string? saved) =>
        Assert.Equal(0, IntroResume.StartPage(Pages, saved));

    [Fact]
    public void A_topic_missing_from_this_page_list_starts_at_the_beginning()
    {
        var noApps = IntroPages.All("Arctolite", chooseApps: false, defaultApps: false);
        Assert.DoesNotContain(noApps, p => p.Topic == IntroTopic.DefaultApps);
        Assert.Equal(0, IntroResume.StartPage(noApps, "DefaultApps"));
    }

    [Fact]
    public void Seen_topics_round_trip_and_ignore_junk()
    {
        var saved = IntroResume.SaveSeen(new[] { IntroTopic.Looks, IntroTopic.Home, IntroTopic.Home });
        Assert.Equal(new[] { "Home", "Looks" }, saved);
        var back = IntroResume.ParseSeen(saved.Append("Bogus").Append("999"));
        Assert.Equal(new HashSet<IntroTopic> { IntroTopic.Home, IntroTopic.Looks }, back);
        Assert.Empty(IntroResume.ParseSeen(null));
    }

    [Fact]
    public void Setup_alone_comes_back_when_the_intro_was_done_but_setup_was_not()
    {
        Assert.True(IntroResume.ResumeSetupOnly(firstRunDone: false, introSeen: true));
        Assert.False(IntroResume.ResumeSetupOnly(firstRunDone: true, introSeen: true));
        Assert.False(IntroResume.ResumeSetupOnly(firstRunDone: false, introSeen: false)); // the intro itself resumes
    }

    [Fact]
    public void Resume_fields_are_saved_with_settings()
    {
        var s = new AppSettings();
        s.General.IntroResumeTopic = "AI";
        s.General.IntroResumeSeen = new() { "Welcome", "Home" };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal("AI", back.General.IntroResumeTopic);
        Assert.Equal(new[] { "Welcome", "Home" }, back.General.IntroResumeSeen);
        Assert.Null(new AppSettings().General.IntroResumeTopic);
    }

    [Fact]
    public void A_refused_or_timed_out_connection_reads_as_blocked_by_a_firewall()
    {
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "No connection", new SocketException((int)SocketError.AccessDenied));
        Assert.True(DownloadFailure.IsBlocked(refused));
        Assert.True(DownloadFailure.IsBlocked(new TaskCanceledException("timeout", new TimeoutException())));
        Assert.True(DownloadFailure.IsBlocked(new IOException("reset", new SocketException((int)SocketError.ConnectionReset))));
        var msg = DownloadFailure.Describe(refused, "Arctolite");
        Assert.StartsWith("Download blocked", msg);
        Assert.Contains("simplewall", msg);
        Assert.Contains("allow Arctolite", msg);
        Assert.Contains("Retry", msg);
    }

    [Fact]
    public void An_answer_from_the_server_is_not_blocked()
    {
        var notFound = new HttpRequestException("Not found", null, HttpStatusCode.NotFound);
        Assert.False(DownloadFailure.IsBlocked(notFound));
        var msg = DownloadFailure.Describe(notFound, "Arctolite", "Gemma 3 1B's download");
        Assert.StartsWith("Gemma 3 1B's download didn't finish", msg);
        Assert.Contains("404", msg);
        Assert.False(DownloadFailure.IsBlocked(new InvalidDataException("bad hash")));
    }
}
