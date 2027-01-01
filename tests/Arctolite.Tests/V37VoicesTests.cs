using Arctolite.Core.Speech;

namespace Arctolite.Tests;

public class V37VoicesTests
{
    [Fact]
    public void Joe_then_Lessac_are_recommended_for_English()
    {
        var en = VoiceCatalog.ForLanguage("en").ToList();
        Assert.Equal("en_US-joe-medium", en[0].Key);
        Assert.Equal("en_US-lessac-medium", en[1].Key);
        Assert.Equal(new[] { "en_US-joe-medium", "en_US-lessac-medium" }, VoiceCatalog.RecommendedKeys("en-US"));
        Assert.False(VoiceCatalog.IsRecommended(VoiceCatalog.Find("en_US-amy-medium")!));
        Assert.Equal("en_US-joe-medium", VoiceCatalog.RecommendedKey("en"));
        Assert.StartsWith("en_GB", VoiceCatalog.ForLanguage("en-GB").First().Key);
        Assert.Equal("es_ES-davefx-medium", VoiceCatalog.ForLanguage("es").First().Key);
    }

    [Fact]
    public void Kokoro_catalog_is_consistent()
    {
        Assert.Equal(KokoroCatalog.All.Count, KokoroCatalog.All.Select(v => v.Sid).Distinct().Count());
        Assert.Equal(KokoroCatalog.All.Count, KokoroCatalog.All.Select(v => v.Key).Distinct().Count());
        Assert.All(KokoroCatalog.All, v => Assert.InRange(v.Sid, 0, 27)); // English speakers of kokoro-multi-lang-v1_0
        Assert.Equal(3, KokoroCatalog.Find("af_heart")!.Sid);
        Assert.Equal(26, KokoroCatalog.Find("bm_george")!.Sid);
        Assert.True(KokoroCatalog.All.Count(v => v.Locale == "en_US") >= 11);
        Assert.Equal("af_heart", KokoroCatalog.Default("en-US")!.Key);
        Assert.Equal("bf_emma", KokoroCatalog.Default("en-GB")!.Key);
        Assert.Null(KokoroCatalog.Default("es"));
        Assert.Empty(KokoroCatalog.ForLanguage("fr"));
        Assert.Equal("en_GB", KokoroCatalog.ForLanguage("en-GB").First().Locale);
        Assert.NotNull(KokoroCatalog.SampleUrl(KokoroCatalog.Find("af_heart")!));
        Assert.Null(KokoroCatalog.SampleUrl(KokoroCatalog.Find("am_puck")!));
        Assert.NotNull(KokoroCatalog.Runtime("win-x64"));
        Assert.NotNull(KokoroCatalog.Runtime("win-arm64"));
        Assert.Null(KokoroCatalog.Runtime("win-x86"));
        Assert.All(KokoroCatalog.ModelFiles.Select(f => f.Sha).Concat(new[] { KokoroCatalog.Runtime("win-x64")!.Value.Sha, KokoroCatalog.Runtime("win-arm64")!.Value.Sha }),
            sha => Assert.Matches("^[0-9a-f]{64}$", sha));
        Assert.Equal("af_heart", KokoroCatalog.FromId("kokoro:af_heart")!.Key);
        Assert.Null(KokoroCatalog.FromId("piper:af_heart"));
    }

    /// <summary>3.22.4: the publisher replaced the archive the voices came in, and every download failed its check.</summary>
    [Fact]
    public void Kokoro_comes_from_addresses_whose_content_cant_change()
    {
        Assert.Matches("^[0-9a-f]{40}$", KokoroCatalog.ModelRevision);
        Assert.All(KokoroCatalog.ModelFiles, f => Assert.Equal($"https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/{KokoroCatalog.ModelRevision}/{f.Name}", KokoroCatalog.ModelUrl(f.Name)));
        Assert.Equal("model.onnx", KokoroCatalog.ModelFiles[^1].Name); // its being there means they all are
        Assert.Equal(new[] { "LICENSE", "lexicon-gb-en.txt", "lexicon-us-en.txt", "model.onnx", "tokens.txt", "voices.bin" }, KokoroCatalog.ModelFiles.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(366_097_081, KokoroCatalog.ModelSize);
    }

    static VoiceOption Kokoro(string key, bool ready) => new(VoiceKind.Kokoro, VoiceOption.KokoroId(key), key, KokoroCatalog.Find(key)!.Tag, ready, true);
    static VoiceOption Piper(string key, bool ready) => new(VoiceKind.Piper, VoiceOption.PiperId(key), key, VoiceCatalog.Find(key)!.Tag, ready, true);
    static VoiceOption Win(string id, string lang) => new(VoiceKind.Windows, VoiceOption.WindowsId(id), id, lang, true, false);

    [Fact]
    public void Kokoro_voices_are_shared_and_chosen_like_natural_voices()
    {
        var options = new[] { Kokoro("af_heart", true), Kokoro("am_puck", true), Piper("en_US-joe-medium", false), Win("david", "en-US") };
        Assert.Equal("kokoro:am_puck", VoiceChooser.Choose("en", null, options, shared: "kokoro:am_puck")!.Id);
        Assert.Equal("kokoro:af_heart", VoiceChooser.Choose("en", null, options, shared: null)!.Id); // a downloaded natural voice beats Windows
        Assert.Equal("windows:david", VoiceChooser.Choose("en", null, new[] { Kokoro("af_heart", false), Win("david", "en-US") })!.Id);
        Assert.Equal("kokoro:af_heart", options[0].Key == "af_heart" ? options[0].Id : null);
        Assert.Equal("af_heart", options[0].Key);

        var shared = new SharedVoices();
        Assert.True(shared.Remember("kokoro:am_puck"));
        Assert.False(shared.Remember("kokoro:nope"));
        Assert.Equal("kokoro:am_puck", shared.For("en"));

        var newest = new[] { "kokoro:af_heart", "en_US-joe-medium" };
        Assert.Equal("kokoro:am_puck", VoiceChooser.SharedDefault("en", "kokoro:am_puck", newest)); // any HD voice once Kokoro is downloaded
        Assert.Equal("kokoro:af_heart", VoiceChooser.SharedDefault("en", null, newest));
        Assert.Equal("piper:en_US-joe-medium", VoiceChooser.SharedDefault("en", "kokoro:am_puck", new[] { "en_US-joe-medium" })); // Kokoro deleted
        Assert.Null(VoiceChooser.SharedDefault("es", null, newest));
        Assert.Equal("en_US", VoiceOption.NaturalLanguage("kokoro:af_heart"));
        Assert.Null(VoiceOption.NaturalLanguage("windows:x"));
    }

    [Fact]
    public void First_use_question_is_asked_once_per_language()
    {
        var s = new SharedVoices();
        Assert.True(s.ShouldAsk("en-US", naturalDownloaded: false, offerExists: true));
        Assert.False(s.ShouldAsk("en-US", naturalDownloaded: true, offerExists: true));
        Assert.False(s.ShouldAsk("xx", naturalDownloaded: false, offerExists: false));
        Assert.True(s.Answered("en-GB"));
        Assert.False(s.Answered("en"));
        Assert.False(s.ShouldAsk("en-US", false, true));
        Assert.True(s.ShouldAsk("es", false, true));
    }

    [Fact]
    public void Kokoro_text_says_numbers_and_symbols_in_words()
    {
        Assert.Equal("one thousand two hundred thirty four", KokoroText.Number(1234));
        Assert.Equal("twenty twenty six", KokoroText.Year(2026));
        Assert.Equal("nineteen oh five", KokoroText.Year(1905));
        Assert.Equal("two thousand five", KokoroText.Year(2005));
        Assert.Equal("nineteen hundred", KokoroText.Year(1900));
        Assert.Equal("third", KokoroText.Ordinal(3));
        Assert.Equal("twenty first", KokoroText.Ordinal(21));
        Assert.Equal("twentieth", KokoroText.Ordinal(20));
        Assert.Equal("On November third, twenty twenty six.", KokoroText.Prepare("On November 3rd, 2026."));
        Assert.Equal("It costs five dollars and fifty cents, up fifty percent.", KokoroText.Prepare("It costs $5.50, up 50%."));
        Assert.Equal("one dollar", KokoroText.Prepare("$1"));
        Assert.Equal("three point one four", KokoroText.Prepare("3.14"));
        Assert.Equal("ten thousand people", KokoroText.Prepare("10,000 people"));
        Assert.Equal("salt and pepper", KokoroText.Prepare("salt & pepper"));
    }

    [Fact]
    public void Kokoro_text_spells_unknown_words_into_known_ones()
    {
        var lexicon = new HashSet<string> { "plug", "in", "the", "joe", "arc", "to", "lite", "you", "tube", "wi", "fi", "a", "b" };
        bool Known(string w) => lexicon.Contains(w);
        Assert.Equal("Plug in the U S B", KokoroText.Prepare("Plug in the USB", Known));
        Assert.Equal("Joe", KokoroText.Prepare("Joe's", Known));
        Assert.Equal("arc to lite", KokoroText.Prepare("arctolite", Known));
        Assert.Equal("You Tube", KokoroText.Prepare("YouTube", Known));
        Assert.Equal("Wi Fi", KokoroText.Prepare("Wi-Fi", Known));
        Assert.Equal(new[] { "arc", "to", "lite" }, KokoroText.Pieces("arctolite", Known));
        Assert.Null(KokoroText.Pieces("zzzzzz", Known));
    }
}

public class V37IntroAITests
{
    [Fact]
    public void Arctolite_AI_page_comes_right_after_Looks()
    {
        foreach (var chooseApps in new[] { true, false })
        {
            var all = Arctolite.UI.IntroPages.All("Arctolite", chooseApps).Select(p => p.Topic).ToList();
            Assert.Equal(all.IndexOf(Arctolite.UI.IntroTopic.Looks) + 1, all.IndexOf(Arctolite.UI.IntroTopic.AI));
            Assert.Equal(chooseApps ? Arctolite.UI.IntroTopic.Apps : Arctolite.UI.IntroTopic.Done, all[^1]);
        }
        Assert.True(new Arctolite.Core.Settings.GeneralSettings().AIEnabled);
    }
}
