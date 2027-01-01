using Arctolite.Core.Speech;

namespace Arctolite.Tests;

public class VoiceCatalogTests
{
    [Fact]
    public void EveryVoiceIsPinned()
    {
        Assert.True(VoiceCatalog.All.Count >= 50);
        Assert.Equal(VoiceCatalog.All.Count, VoiceCatalog.All.Select(v => v.Key).Distinct().Count());
        foreach (var v in VoiceCatalog.All)
        {
            Assert.Matches("^[0-9a-f]{64}$", v.OnnxSha);
            Assert.Matches("^[0-9a-f]{64}$", v.JsonSha);
            Assert.InRange(v.OnnxSize, 50_000_000, 140_000_000);
            Assert.InRange(v.JsonSize, 3_000, 30_000);
            Assert.StartsWith(v.Key.Split('-')[0], v.Locale);
            Assert.Equal(v.Language + "/" + v.Locale + "/", v.Path[..(v.Language.Length + v.Locale.Length + 2)]);
            Assert.StartsWith(VoiceCatalog.Base, VoiceCatalog.OnnxUrl(v));
            Assert.EndsWith("/samples/speaker_0.mp3", VoiceCatalog.SampleUrl(v));
            Assert.Contains(v.Quality, new[] { "medium", "high" });
            Assert.False(string.IsNullOrWhiteSpace(v.License));
        }
    }

    [Fact]
    public void VoicesPiperCantReadAreLeftOut()
    {
        foreach (var key in new[] { "it_IT-serena-medium", "zh_CN-chaowen-medium", "zh_CN-xiao_ya-medium", "ja_JP-hi_fi_captain-medium", "ko_KR-kss-medium", "he_IL-saspeech-medium", "uk_UA-ukrainian_tts-medium" })
            Assert.Null(VoiceCatalog.Find(key));
    }

    [Fact]
    public void TheOriginalVoicesKeepTheirPins()
    {
        // Arctolite AI's voices before 3.1: the same files (already downloaded copies stay valid).
        Assert.Equal("en_US-ljspeech-medium", VoiceCatalog.All[0].Key);
        Assert.Equal("6f52a751e2349abe7a76735eb09dc1875298c77ea2342ffd2fef79ff81b87f22", VoiceCatalog.Find("en_US-ljspeech-medium")!.OnnxSha);
        Assert.Equal("5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f", VoiceCatalog.Find("en_US-lessac-medium")!.OnnxSha);
        Assert.Equal("1899f98e5fb8310154f3c2973f4b8a929ba7245e722b3d3a85680b833d95f10d", VoiceCatalog.Find("en_GB-cori-medium")!.OnnxSha);
    }

    [Fact]
    public void UrlsAreEscaped_AndFileNamesAscii()
    {
        var v = VoiceCatalog.Find("pt_PT-tugão-medium")!;
        Assert.Contains("tug%C3%A3o", VoiceCatalog.OnnxUrl(v));
        Assert.Equal("pt_PT-tugao-medium", VoiceCatalog.FileSafe(v.Key));
    }

    [Theory]
    [InlineData("en", "en_US-joe-medium")]
    [InlineData("en-GB", "en_GB")]
    [InlineData("es", "es_ES-davefx-medium")]
    [InlineData("es-MX", "es_MX")]
    [InlineData("pt-PT", "pt_PT")]
    [InlineData("pt", "pt_BR-faber-medium")]
    [InlineData("zh-Hans", "zh_CN-huayan-medium")]
    [InlineData("nb", "no_NO")]
    [InlineData("de", "de_DE-thorsten-medium")]
    public void Suggestions(string language, string expected)
    {
        var s = VoiceCatalog.Suggest(language);
        Assert.NotNull(s);
        Assert.StartsWith(expected, s!.Key);
    }

    [Fact]
    public void NoSuggestionWithoutAVoice() => Assert.Null(VoiceCatalog.Suggest("ja"));

    static VoiceOption Piper(string key, bool ready) => new(VoiceKind.Piper, VoiceOption.PiperId(key), key, VoiceCatalog.Find(key)!.Tag, ready, true);
    static VoiceOption Win(string id, string lang, bool natural = false) => new(VoiceKind.Windows, VoiceOption.WindowsId(id), id, lang, true, natural);

    [Fact]
    public void Chooser_PrefersTheChoiceThenNaturalThenWindows()
    {
        var options = new[]
        {
            Piper("es_ES-davefx-medium", ready: false), Piper("es_MX-ald-medium", ready: true),
            Win("helena", "es-ES"), Win("sabina", "es-MX"), Win("david", "en-US"), Piper("en_US-amy-medium", ready: true),
        };
        // Nothing chosen: the downloaded natural voice.
        Assert.Equal("piper:es_MX-ald-medium", VoiceChooser.Choose("es", null, options)!.Id);
        // Chosen and ready.
        Assert.Equal("windows:helena", VoiceChooser.Choose("es", "windows:helena", options)!.Id);
        // Chosen but not downloaded: the best ready one instead.
        Assert.Equal("piper:es_MX-ald-medium", VoiceChooser.Choose("es", "piper:es_ES-davefx-medium", options)!.Id);
        // Only Windows voices: the region asked for first.
        var windowsOnly = options.Where(o => o.Kind == VoiceKind.Windows).ToList();
        Assert.Equal("windows:sabina", VoiceChooser.Choose("es-MX", null, windowsOnly)!.Id);
        // A "Natural" Windows voice beats the others.
        Assert.Equal("windows:aria", VoiceChooser.Choose("en", null, new[] { Win("david", "en-US"), Win("aria", "en-US", natural: true) })!.Id);
        // No voice for the language.
        Assert.Null(VoiceChooser.Choose("fr", null, options));
        Assert.True(VoiceChooser.IsNaturalWindowsVoice("Microsoft Aria (Natural) - English (United States)"));
    }

    [Fact]
    public void LanguageAliases()
    {
        Assert.True(VoiceCatalog.Languages.Same("nb", "no_NO"));
        Assert.True(VoiceCatalog.Languages.Same("zh-Hant", "zh_CN"));
        Assert.Equal(("pt", "BR"), VoiceCatalog.Split("pt-BR"));
        Assert.Equal(("zh", ""), VoiceCatalog.Split("zh-Hans"));
        Assert.Contains("Hola", VoiceCatalog.SampleText("es-ES", "Dave"));
    }
}
