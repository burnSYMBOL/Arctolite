using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Xunit;

namespace Arctolite.Tests;

public class SpeechRecognitionTests
{
    [Fact]
    public void Catalog_pins_every_model_and_defaults_to_parakeet_110m()
    {
        Assert.Equal(AsrCatalog.Parakeet110M, AsrCatalog.DefaultKey);
        Assert.Equal(AsrCatalog.Parakeet110M, AsrCatalog.For(null).Key);
        Assert.Equal(AsrCatalog.Parakeet110M, AsrCatalog.For("gone").Key);
        foreach (var m in AsrCatalog.All)
        {
            Assert.True(m.Size > 50_000_000);
            Assert.Contains(m.Files, f => f.Contains("tokens"));
            if (m.Pinned.Count > 0) continue;
            Assert.Equal(64, m.Sha256.Length);
            Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/", m.Url);
            Assert.EndsWith(".tar.bz2", m.Url);
        }
        Assert.Equal(64, AsrCatalog.VadSha256.Length);
        Assert.Equal("108 MB", AsrCatalog.Megabytes(108_035_095));
    }

    /// <summary>3.22.5: the publisher replaced this model's package, and every download failed its check.</summary>
    [Fact]
    public void Parakeet_06b_comes_from_addresses_whose_content_cant_change()
    {
        var m = AsrCatalog.For(AsrCatalog.Parakeet06B);
        Assert.Equal(m.Files, m.Pinned.Select(f => f.Name)); // the same files, the one that means "ready" last
        Assert.All(m.Pinned, f => { Assert.Matches("^https://huggingface\\.co/csukuangfj/[^/]+/resolve/[0-9a-f]{40}/" + System.Text.RegularExpressions.Regex.Escape(f.Name) + "$", f.Url); Assert.Matches("^[0-9a-f]{64}$", f.Sha256); });
        Assert.Equal(m.Pinned.Sum(f => f.Size), m.Size);
        Assert.Equal("Parakeet 0.6B · 661 MB", m.Short);
    }

    [Fact]
    public void Keep_only_takes_listed_files_straight_under_the_folder()
    {
        var m = AsrCatalog.For(AsrCatalog.WhisperSmall);
        Assert.Equal("small.en-encoder.int8.onnx", AsrCatalog.Keep(m, "sherpa-onnx-whisper-small.en/small.en-encoder.int8.onnx"));
        Assert.Null(AsrCatalog.Keep(m, "sherpa-onnx-whisper-small.en/small.en-encoder.onnx")); // the fp32 one is skipped
        Assert.Null(AsrCatalog.Keep(m, "sherpa-onnx-whisper-small.en/test_wavs/0.wav"));
        Assert.Null(AsrCatalog.Keep(m, "../small.en-tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "other/small.en-tokens.txt"));
    }

    [Fact]
    public void Keep_reads_dot_slash_entries_like_the_parakeet_110m_package()
    {
        // The real Parakeet 110M .tar.bz2 (checked December 2026) names its files "./<folder>/<file>": 3.10 skipped
        // them all, so the download always ended in "missing files".
        var m = AsrCatalog.For(AsrCatalog.Parakeet110M);
        Assert.Equal("encoder.int8.onnx", AsrCatalog.Keep(m, "./sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/encoder.int8.onnx"));
        Assert.Equal("tokens.txt", AsrCatalog.Keep(m, "sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "./sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/test_wavs/0.wav"));
        Assert.Null(AsrCatalog.Keep(m, "./sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/../tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "../sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "/sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "\\sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8\\tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "C:sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/tokens.txt"));
        Assert.Null(AsrCatalog.Keep(m, "C:/sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8/tokens.txt"));
    }

    static MemoryStream Tar(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var w = new System.Formats.Tar.TarWriter(ms, System.Formats.Tar.TarEntryFormat.Gnu, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                var e = new System.Formats.Tar.GnuTarEntry(name.EndsWith('/') ? System.Formats.Tar.TarEntryType.Directory : System.Formats.Tar.TarEntryType.RegularFile, name);
                if (!name.EndsWith('/')) e.DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
                w.WriteEntry(e);
            }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void ExtractModel_keeps_only_the_models_files_from_a_dot_slash_archive()
    {
        var m = AsrCatalog.For(AsrCatalog.Parakeet110M);
        var f = "./" + m.Folder + "/";
        using var tar = Tar((f, ""), (f + "tokens.txt", "t"), (f + "joiner.int8.onnx", "j"), (f + "decoder.int8.onnx", "d"),
            (f + "encoder.int8.onnx", "e"), (f + "test_wavs/0.wav", "w"), ("./evil.txt", "x"));
        var dir = Directory.CreateTempSubdirectory("asr-test").FullName;
        try
        {
            AsrCatalog.ExtractModel(tar, m, dir);
            Assert.Equal(m.Files.OrderBy(x => x), Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x));
            Assert.Equal("e", File.ReadAllText(Path.Combine(dir, "encoder.int8.onnx")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ExtractModel_names_the_missing_files()
    {
        var m = AsrCatalog.For(AsrCatalog.Parakeet110M);
        using var tar = Tar(("other-folder/tokens.txt", "t"));
        var dir = Directory.CreateTempSubdirectory("asr-test").FullName;
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => AsrCatalog.ExtractModel(tar, m, dir));
            Assert.Contains("encoder.int8.onnx", ex.Message);
            Assert.Contains(m.Folder, ex.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Download_follows_https_redirects_only()
    {
        var gh = new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.onnx");
        Assert.Equal("release-assets.githubusercontent.com", SpeechDownload.Next(gh, new Uri("https://release-assets.githubusercontent.com/x"))!.Host);
        Assert.Equal("https://github.com/elsewhere", SpeechDownload.Next(gh, new Uri("/elsewhere", UriKind.Relative))!.ToString());
        Assert.Null(SpeechDownload.Next(gh, new Uri("http://release-assets.githubusercontent.com/x")));
        Assert.Null(SpeechDownload.Next(gh, null));
    }

    [Fact]
    public void Download_errors_name_the_address_and_the_hosts_to_allow()
    {
        var m = AsrCatalog.For(AsrCatalog.Parakeet110M);
        Assert.Equal(new[] { "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com" }, SpeechDownload.HostsFor(m.Url));
        Assert.Equal(new[] { "api.nuget.org" }, SpeechDownload.HostsFor("https://api.nuget.org/v3-flatcontainer/x/1/x.nupkg"));

        var blocked = SpeechDownload.Describe(m.Folder + ".tar.bz2", m.Url, "release-assets.githubusercontent.com", null, "Connection refused");
        Assert.Contains("Couldn't reach release-assets.githubusercontent.com", blocked);
        Assert.Contains("Allow github.com, release-assets.githubusercontent.com", blocked);
        Assert.Contains(m.Url, blocked);
        Assert.Contains("Connection refused", blocked);

        var gone = SpeechDownload.Describe("x.tar.bz2", m.Url, "github.com", 404, null);
        Assert.Contains("HTTP 404", gone);
        Assert.Contains("link may have changed", gone);
        Assert.Contains(m.Url, gone);

        // The intro's and Center's wording passes the speech error through instead of a generic "allow Arctolite".
        var ex = new SpeechDownloadException(blocked, m.Url, "release-assets.githubusercontent.com", null, new System.Net.Sockets.SocketException(10013));
        Assert.Equal(blocked, Arctolite.Core.Install.DownloadFailure.Describe(ex, "Arctolite"));
    }

    [Theory]
    [InlineData(SpeechEngine.Accurate, true, true, SpeechEngine.Accurate)]
    [InlineData(SpeechEngine.Accurate, false, true, SpeechEngine.Fast)]
    [InlineData(SpeechEngine.Accurate, false, false, SpeechEngine.Windows)]
    [InlineData(SpeechEngine.Fast, true, true, SpeechEngine.Fast)]
    [InlineData(SpeechEngine.Fast, true, false, SpeechEngine.Accurate)] // ARM64: no Vosk build
    [InlineData(SpeechEngine.Windows, true, true, SpeechEngine.Windows)]
    public void Planner_falls_back_to_what_this_pc_has(SpeechEngine wanted, bool accurate, bool fast, SpeechEngine expected) =>
        Assert.Equal(expected, SpeechPlanner.Resolve(wanted, accurate, fast));

    [Fact]
    public void Settings_default_to_accurate()
    {
        var s = new SpeechRecognitionSettings();
        Assert.Equal(SpeechEngine.Accurate, s.Engine);
        Assert.Equal(AsrCatalog.DefaultKey, s.Model);
        Assert.Equal(0, (int)SpeechEngine.Accurate); // saved as numbers: only append
        Assert.Equal(2, (int)SpeechEngine.Windows);
    }

    static List<SegmentEvents> Run(UtteranceSegmenter s, string pattern)
    {
        // Each character is 100 ms: 'S' speech, '.' silence.
        var evs = new List<SegmentEvents>();
        foreach (var c in pattern) evs.Add(s.Feed(100, c == 'S'));
        return evs;
    }

    [Fact]
    public void Segmenter_cuts_pieces_at_pauses_and_ends_after_the_silence()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { SilenceMs = 1500, PauseMs = 400, MinSpeechMs = 200, PreRollMs = 300, PostRollMs = 200 });
        var pieces = new List<(long, long)>();
        var all = SegmentEvents.None;
        foreach (var c in ".....SSSSSSSSSS.....SSSSS..................")
        {
            var e = s.Feed(100, c == 'S');
            all |= e;
            if (e.HasFlag(SegmentEvents.Piece)) pieces.Add(s.LastPiece);
            if (e.HasFlag(SegmentEvents.EndOfSpeech)) break;
        }
        Assert.True(all.HasFlag(SegmentEvents.SpeechStarted));
        Assert.True(all.HasFlag(SegmentEvents.EndOfSpeech));
        Assert.Equal(2, pieces.Count);
        // First speech frame ends at 600 ms (starts at 500); with 300 ms of pre-roll the piece starts at 200.
        Assert.Equal(200, pieces[0].Item1);
        Assert.Equal(1500 + 200, pieces[0].Item2); // speech ended at 1500, plus post-roll
        Assert.True(pieces[1].Item1 >= pieces[0].Item2); // never overlaps what's already kept
        Assert.Equal(2500 + 200, pieces[1].Item2);
    }

    [Fact]
    public void Segmenter_gives_up_when_nothing_is_said()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { NoSpeechTimeoutMs = 1000 });
        var evs = Run(s, "..........");
        Assert.Equal(SegmentEvents.NoSpeech, evs[^1]);
    }

    [Fact]
    public void Segmenter_ignores_a_click()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { MinSpeechMs = 200 });
        var evs = Run(s, ".S..S..");
        Assert.All(evs, e => Assert.Equal(SegmentEvents.None, e));
    }

    [Fact]
    public void Segmenter_asks_for_live_text_while_speaking()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { PartialEveryMs = 500, MinSpeechMs = 100 });
        var evs = Run(s, "SSSSSSSSSSSS");
        Assert.True(evs.Count(e => e.HasFlag(SegmentEvents.Partial)) >= 2);
        Assert.NotNull(s.OpenPiece);
    }

    [Fact]
    public void Segmenter_hold_mode_only_ends_on_finish_and_cuts_long_speech()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { SilenceMs = int.MaxValue, MaxPieceMs = 1000, MinSpeechMs = 100, PreRollMs = 0 });
        var evs = Run(s, "SSSSSSSSSSSSSSS" + new string('.', 50));
        Assert.DoesNotContain(evs, e => e.HasFlag(SegmentEvents.EndOfSpeech));
        Assert.True(evs.Count(e => e.HasFlag(SegmentEvents.Piece)) >= 2);
        var s2 = new UtteranceSegmenter(new SegmenterSettings { SilenceMs = int.MaxValue, MinSpeechMs = 100 });
        Run(s2, "SSSS");
        Assert.NotNull(s2.Finish());
        Assert.Null(s2.Finish());
    }

    [Fact]
    public void Segmenter_reset_starts_a_new_utterance_after_the_last_one()
    {
        var s = new UtteranceSegmenter(new SegmenterSettings { SilenceMs = 300, PauseMs = 300, MinSpeechMs = 100 });
        Run(s, "SSSS....");
        s.Reset();
        var evs = Run(s, "SS");
        Assert.True(evs[0].HasFlag(SegmentEvents.SpeechStarted));
        Assert.True(s.OpenPiece!.Value.From >= 800);
    }

    [Fact]
    public void Segmenter_from_vad_settings_matches_the_vosk_timings()
    {
        var d = SegmenterSettings.From(VadSettings.Dictation, liveText: true);
        Assert.Equal(1500, d.SilenceMs);
        Assert.Equal(8000, d.NoSpeechTimeoutMs);
        Assert.True(d.PartialEveryMs > 0);
        var h = SegmenterSettings.From(VadSettings.Hold, liveText: false);
        Assert.Equal(int.MaxValue, h.SilenceMs);
        Assert.Equal(0, h.PartialEveryMs);
        Assert.Equal(450, h.PauseMs);
    }

    [Fact]
    public void Pieces_join_and_noise_is_dropped()
    {
        Assert.Equal("Hello there. How are you", PieceText.Join(new[] { "Hello there.", " " }, " How are you "));
        Assert.True(PieceText.IsNoise(" Thank you. "));
        Assert.True(PieceText.IsNoise("..."));
        Assert.False(PieceText.IsNoise("Thank you for the flowers."));
    }

    [Fact]
    public void Words_come_from_sentencepiece_tokens_with_times()
    {
        var w = PieceText.Words(new[] { " Hel", "lo", " wor", "ld", "." }, new[] { 0.1f, 0.3f, 0.6f, 0.8f, 0.9f }, offset: 10, end: 11.2);
        Assert.Equal(2, w.Count);
        Assert.Equal("Hello", w[0].Word);
        Assert.Equal(10.1, w[0].Start, 3);
        Assert.Equal(10.6, w[0].End, 3);
        Assert.Equal("world.", w[1].Word);
        Assert.Equal(11.2, w[1].End, 3);
        Assert.Single(PieceText.Words(new[] { "▁hi" }, new[] { 0f }, 0, 0.5));
    }
}
