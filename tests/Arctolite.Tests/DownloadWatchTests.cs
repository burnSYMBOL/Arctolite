using Arctolite.Core.Apps.Browser;

namespace Arctolite.Tests;

/// <summary>3.20.4: the downloads watchdog (downloads that sat at their last megabyte for ever).</summary>
public class DownloadWatchTests
{
    const long MB = 1024 * 1024;

    [Fact]
    public void MovingWhileBytesArrive()
    {
        Assert.Equal(DownloadPhase.Moving, DownloadWatch.Phase(50 * MB, 100 * MB, 0.5));
        Assert.Equal(DownloadPhase.Moving, DownloadWatch.Phase(50 * MB, 100 * MB, 19));
        Assert.Equal(DownloadPhase.Moving, DownloadWatch.Phase(100 * MB, 100 * MB, 1)); // just finished: give it a moment
    }

    [Fact]
    public void AllInButNotCompletedIsFinishing()
    {
        Assert.Equal(DownloadPhase.Finishing, DownloadWatch.Phase(100 * MB, 100 * MB, DownloadWatch.FinishingAfter));
        Assert.Equal(DownloadPhase.Finishing, DownloadWatch.Phase(101 * MB, 100 * MB, 60));
    }

    [Fact]
    public void QuietBeforeTheEndIsStalled()
    {
        Assert.Equal(DownloadPhase.Stalled, DownloadWatch.Phase(99 * MB, 100 * MB, DownloadWatch.StalledAfter));
        Assert.Equal(DownloadPhase.Stalled, DownloadWatch.Phase(5 * MB, 0, 30)); // size unknown
    }

    [Fact]
    public void TheFileIsTrustedOnlyWhenPlainlyComplete()
    {
        double q = DownloadWatch.TrustFileAfter;
        Assert.True(DownloadWatch.FileIsComplete(100 * MB, 100 * MB, 100 * MB, false, q));
        Assert.False(DownloadWatch.FileIsComplete(100 * MB, 100 * MB, 100 * MB, true, q));   // the partial file is still there
        Assert.False(DownloadWatch.FileIsComplete(100 * MB, 100 * MB, null, false, q));      // not under its final name yet
        Assert.False(DownloadWatch.FileIsComplete(100 * MB, 100 * MB, 0, false, q));         // an empty placeholder
        Assert.False(DownloadWatch.FileIsComplete(99 * MB, 100 * MB, 100 * MB, false, q));   // not every byte reported
        Assert.False(DownloadWatch.FileIsComplete(100 * MB, 100 * MB, 100 * MB, false, q - 1)); // too soon
        Assert.False(DownloadWatch.FileIsComplete(100 * MB, 0, 100 * MB, false, q));         // size never known
    }

    [Fact]
    public void TheRowSaysWhatIsHappening()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var d = new DownloadRecord { State = DownloadState.Downloading, Received = 100 * MB, Total = 100 * MB, Phase = DownloadPhase.Finishing };
        Assert.Contains("Finishing", DownloadText.Status(d, 0, null, now));
        d.Phase = DownloadPhase.Stalled; d.Received = 99 * MB;
        Assert.Contains("Waiting for the site", DownloadText.Status(d, 0, null, now));
        d.Phase = DownloadPhase.Moving;
        Assert.Contains("of", DownloadText.Status(d, 1000, null, now));
    }

    [Fact]
    public void AnAntivirusBlockAfterAnEarlyFinishStillWins()
    {
        var d = new DownloadRecord { State = DownloadState.Downloading, Received = 100, Total = 100 };
        DownloadMachine.Engine(d, EngineDownloadState.Completed, false, "", null, DateTime.Now); // the watchdog's call
        Assert.Equal(DownloadState.Done, d.State);
        DownloadMachine.Engine(d, EngineDownloadState.Interrupted, false, "FileVirusInfected", null, DateTime.Now);
        Assert.Equal(DownloadState.Blocked, d.State);
    }
}
