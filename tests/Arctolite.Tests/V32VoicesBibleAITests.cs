using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Bible;
using Arctolite.Core.Speech;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.Tests;

/// <summary>3.2: verse numbers in imported Bibles, the voice shared by every app, the AI's answer notice and model tags.</summary>
[Collection("Bible user translations")]
public class V32VoicesBibleAITests
{
    const long GB = 1L << 30;

    static ImportedVerse V(EpubBible b, int book, int chapter, int verse) =>
        b.Verses.Single(v => v.Book == book && v.Chapter == chapter && v.Verse == verse);

    // ───────── Bible: verse numbers ─────────

    [Theory]
    [InlineData("35Again, the next day, John stood with two of his disciples.", 1, 35, "Again, the next day, John stood with two of his disciples.")]
    [InlineData("35 35Again, the next day, John stood.", 1, 35, "Again, the next day, John stood.")]
    [InlineData("35 Again, the next day.", 1, 35, "Again, the next day.")]
    [InlineData("1:35 Again, the next day.", 1, 35, "Again, the next day.")]
    [InlineData("[35] Again.", 1, 35, "Again.")]
    [InlineData("(35) Again.", 1, 35, "Again.")]
    [InlineData("35. Again.", 1, 35, "Again.")]
    [InlineData(" 35 Again.", 1, 35, "Again.")]
    [InlineData("1In the beginning God created the heavens and the earth.", 1, 1, "In the beginning God created the heavens and the earth.")]
    [InlineData("1 1In the beginning.", 1, 1, "In the beginning.")]
    [InlineData("3There was a man of the Pharisees.", 3, 1, "There was a man of the Pharisees.")]
    [InlineData("3 1There was a man.", 3, 1, "There was a man.")]
    [InlineData("“35Again,” he said.", 1, 35, "“35Again,” he said.")] // not at the very start: left alone
    [InlineData("16For God so loved the world", 3, 16, "For God so loved the world")]
    [InlineData("35-36 Again.", 1, 35, "Again.")]
    public void Leading_verse_numbers_are_removed(string text, int chapter, int verse, string expected) =>
        Assert.Equal(expected, BibleVerseText.StripLeadingNumber(text, chapter, verse));

    [Theory]
    [InlineData("12 tribes of Israel were there.", 1, 5)]       // a number that isn't the verse's
    [InlineData("5 loaves and two fish.", 6, 9)]
    [InlineData("5,000 men sat down.", 6, 5)]                    // the verse number, but part of a bigger number
    [InlineData("1.5 cubits high.", 2, 1)]
    [InlineData("1st of the month.", 2, 1)]
    [InlineData("Then two hundred men went.", 1, 2)]
    [InlineData("They took 5 loaves.", 6, 5)]                    // not at the start
    [InlineData("2:3 is a reference to another verse.", 2, 4)]   // chapter:verse of somewhere else
    [InlineData("35", 1, 35)]                                    // nothing but the number: kept
    [InlineData("4 And he said.", 3, 1)]                         // neither the verse nor the chapter
    public void Numbers_that_belong_to_the_text_stay(string text, int chapter, int verse) =>
        Assert.Equal(text, BibleVerseText.StripLeadingNumber(text, chapter, verse));

    [Fact]
    public void Red_letters_move_with_the_text()
    {
        var clean = BibleVerseText.StripLeadingNumber("35Again, said Jesus", 1, 35, out int removed);
        Assert.Equal(2, removed);
        Assert.Equal("Again, said Jesus", clean);
        Assert.Equal("0:6,12:5", BibleVerseText.ShiftRed("2:6,14:5", removed));
        Assert.Equal("0:3", BibleVerseText.ShiftRed("0:5", removed)); // started inside the number
        Assert.Equal("", BibleVerseText.ShiftRed("0:2", removed));    // was only the number
    }

    [Fact]
    public void Read_aloud_never_speaks_verse_numbers_or_note_markers()
    {
        Assert.Equal("Again, the next day, John stood with two of his disciples.",
            BibleVerseText.ForSpeech("35 35Again, the next day,[a] John stood with two* of his disciples.†", 1, 35));
        Assert.Equal("He said. And it was so.", BibleVerseText.ForSpeech("He said.36And it was so.", 1, 35));
        Assert.Equal("Twelve tribes and 12 men.", BibleVerseText.ForSpeech("Twelve tribes and 12 men.", 1, 3));
        Assert.Equal("In the beginning.", BibleVerseText.ForSpeech("1In the beginningᵃ.", 1, 1));
    }

    [Fact]
    public void Epub_with_unmarked_verse_numbers_imports_clean_text()
    {
        // John 1: "35 35Again…" came from markup like these, which the importer didn't read as verse numbers.
        var john = """
            <h1>JOHN</h1>
            <p><span class="chapter-num">1</span>In the beginning was the Word.</p>
            <p><span id="v34"></span><b>34</b>And I have seen and testified that this is the Son of God.
            <span id="v35"></span><b>35</b>Again, the next day, John stood with two of his disciples.
            <span class="reftext"><a href="#c1v36"><b>36</b></a></span>And looking at Jesus as He walked, he said,
            <a href="John.1.37.html">37</a>The two disciples heard him speak.
            <span class="verse" id="John.1.38">38 Then Jesus turned, and seeing them following, said to them, “What do you seek?”</span></p>
            <p><span class="chapter-num">2</span><b>1</b>On the third day there was a wedding in Cana, and 12 tribes were not there.
            <span id="v2"></span>2:2 Now both Jesus and His disciples were invited to the wedding.
            <span id="v3"></span>And when they ran out of wine, about 5 loaves remained.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("john.xhtml", john) }, nav: new[] { ("John", "john.xhtml") });
        var b = BibleEpub.Read(epub);
        Assert.Null(b.Problem);
        Assert.Equal("In the beginning was the Word.", V(b, 43, 1, 1).Text);
        Assert.Equal("And I have seen and testified that this is the Son of God.", V(b, 43, 1, 34).Text);
        Assert.Equal("Again, the next day, John stood with two of his disciples.", V(b, 43, 1, 35).Text);
        Assert.Equal("And looking at Jesus as He walked, he said,", V(b, 43, 1, 36).Text);
        Assert.Equal("The two disciples heard him speak.", V(b, 43, 1, 37).Text);
        Assert.Equal("Then Jesus turned, and seeing them following, said to them, “What do you seek?”", V(b, 43, 1, 38).Text);
        Assert.Equal("On the third day there was a wedding in Cana, and 12 tribes were not there.", V(b, 43, 2, 1).Text);
        Assert.Equal("Now both Jesus and His disciples were invited to the wedding.", V(b, 43, 2, 2).Text);
        Assert.Equal("And when they ran out of wine, about 5 loaves remained.", V(b, 43, 2, 3).Text);
        Assert.DoesNotContain(b.Verses, v => char.IsAsciiDigit(v.Text[0]));
    }

    [Fact]
    public void Bibles_imported_before_are_cleaned_once_on_load()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-bible-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "user-nkjv.bible.db");
            BibleText.Create(path, new[]
            {
                new ImportedVerse(43, 1, 35, "35Again, the next day, John stood with two of his disciples.", "", false),
                new ImportedVerse(43, 1, 36, "And looking at Jesus as He walked, he said, “Behold the Lamb of God!”", "45:20", false),
                new ImportedVerse(43, 3, 1, "3 1There was a man of the Pharisees named Nicodemus.", "0:8", true),
                new ImportedVerse(4, 1, 46, "46 all who were numbered were 603,550.", "", false),
            }, new Dictionary<string, string> { ["id"] = "user-nkjv", ["imported-epub"] = "1", ["name"] = "NKJV", ["abbreviation"] = "NKJV", ["language"] = "en" });

            BibleUserTranslations.LoadFrom(dir);
            using (var t = BibleText.Open(path))
            {
                Assert.Equal("Again, the next day, John stood with two of his disciples.", t.Chapter(43, 1).Single(v => v.Number == 35).Text);
                var nic = t.Chapter(43, 3).Single();
                Assert.Equal("There was a man of the Pharisees named Nicodemus.", nic.Text);
                Assert.Equal(new[] { (0, 5) }, nic.Red); // red over "3 1There" (0:8) → "There"
                Assert.Equal("all who were numbered were 603,550.", t.Chapter(4, 1).Single().Text);
                Assert.Equal(BibleVerseText.CleanVersion, t.Meta(BibleVerseText.CleanKey));
                // Search finds the cleaned words (the full-text index was rebuilt).
                Assert.NotEmpty(t.Search("Again next day").Hits);
            }
            Assert.Equal(0, BibleVerseText.RepairImportedFile(path)); // once only
            Assert.NotNull(BibleUserTranslations.Get("user-nkjv"));
        }
        finally
        {
            BibleUserTranslations.Unregister("user-nkjv");
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ───────── voices ─────────

    [Fact]
    public void Joe_is_first_and_recommended_for_English()
    {
        Assert.Equal("en_US-joe-medium", VoiceCatalog.Suggest("en")!.Key);
        Assert.Equal("en_US-joe-medium", VoiceCatalog.Suggest("en-US")!.Key);
        Assert.Equal("en_US-joe-medium", VoiceCatalog.ForLanguage("en").First().Key);
        Assert.True(VoiceCatalog.IsRecommended(VoiceCatalog.Find("en_US-joe-medium")!));
        Assert.True(VoiceCatalog.IsRecommended(VoiceCatalog.Find("en_US-lessac-medium")!)); // 3.7: Lessac is recommended second
        Assert.StartsWith("en_GB", VoiceCatalog.Suggest("en-GB")!.Key); // British English still starts with a British voice
    }

    static VoiceOption Piper(string key, bool ready) => new(VoiceKind.Piper, VoiceOption.PiperId(key), key, VoiceCatalog.Find(key)!.Tag, ready, true);
    static VoiceOption Win(string id, string lang) => new(VoiceKind.Windows, VoiceOption.WindowsId(id), id, lang, true, false);

    [Fact]
    public void Shared_voice_is_used_by_apps_without_a_choice_of_their_own()
    {
        var options = new[] { Piper("en_US-joe-medium", true), Piper("en_US-amy-medium", true), Piper("en_US-lessac-medium", false), Win("david", "en-US") };
        // Picked last in another app: Amy, so every app without its own choice reads with Amy.
        Assert.Equal("piper:en_US-amy-medium", VoiceChooser.Choose("en", null, options, shared: "piper:en_US-amy-medium")!.Id);
        // The app's own choice still wins.
        Assert.Equal("windows:david", VoiceChooser.Choose("en", "windows:david", options, shared: "piper:en_US-amy-medium")!.Id);
        // A shared voice that isn't downloaded is skipped (Joe, the recommended one, next).
        Assert.Equal("piper:en_US-joe-medium", VoiceChooser.Choose("en", null, options, shared: "piper:en_US-lessac-medium")!.Id);
        // A shared voice for another language isn't used.
        Assert.Equal("piper:en_US-joe-medium", VoiceChooser.Choose("en", null, options.Append(Piper("es_ES-davefx-medium", true)), shared: "piper:es_ES-davefx-medium")!.Id);
        // No natural voice downloaded: Windows.
        Assert.Equal("windows:david", VoiceChooser.Choose("en", null, new[] { Piper("en_US-joe-medium", false), Win("david", "en-US") }, shared: null)!.Id);
    }

    [Fact]
    public void Shared_default_is_the_last_picked_else_the_newest_download()
    {
        var newestFirst = new[] { "en_US-joe-medium", "es_ES-davefx-medium", "en_US-amy-medium" };
        Assert.Equal("piper:en_US-amy-medium", VoiceChooser.SharedDefault("en", "piper:en_US-amy-medium", newestFirst));
        Assert.Equal("piper:en_US-joe-medium", VoiceChooser.SharedDefault("en", null, newestFirst));
        Assert.Equal("piper:en_US-joe-medium", VoiceChooser.SharedDefault("en-GB", "piper:en_US-lessac-medium", newestFirst)); // preferred was deleted
        Assert.Equal("piper:es_ES-davefx-medium", VoiceChooser.SharedDefault("es-MX", null, newestFirst));
        Assert.Null(VoiceChooser.SharedDefault("fr", null, newestFirst));
        Assert.Null(VoiceChooser.SharedDefault("en", "windows:david", Array.Empty<string>()));

        var shared = new SharedVoices();
        Assert.True(shared.Remember("piper:en_US-joe-medium"));
        Assert.False(shared.Remember("piper:en_US-joe-medium")); // nothing new
        Assert.False(shared.Remember("windows:david"));          // only natural voices are shared
        Assert.False(shared.Remember("piper:nope"));
        Assert.True(shared.Remember("piper:en_GB-alba-medium"));
        Assert.Equal("piper:en_GB-alba-medium", shared.For("en-US")); // one per language, the latest
        Assert.Null(shared.For("es"));
    }

    // ───────── AI: answer notice ─────────

    [Fact]
    public void Answer_notice_follows_the_setting()
    {
        var auto = AnswerNoticeMode.Auto;
        Assert.Equal(new AnswerNoticeAction(true, true), AnswerNotice.Decide(auto, 8, inFront: false, sound: true));   // in the background
        Assert.Equal(default, AnswerNotice.Decide(auto, 1, inFront: false, sound: true));                               // instant
        Assert.Equal(new AnswerNoticeAction(false, true), AnswerNotice.Decide(auto, 40, inFront: true, sound: true));   // long, in front: a sound
        Assert.Equal(default, AnswerNotice.Decide(auto, 40, inFront: true, sound: false));
        Assert.Equal(default, AnswerNotice.Decide(auto, 5, inFront: true, sound: true));                                // quick, in front
        Assert.Equal(new AnswerNoticeAction(true, false), AnswerNotice.Decide(AnswerNoticeMode.Always, 1, inFront: true, sound: false));
        Assert.Equal(default, AnswerNotice.Decide(AnswerNoticeMode.Off, 400, inFront: false, sound: true));
        Assert.Equal(default, AnswerNotice.Decide(auto, 400, inFront: false, sound: true, stopped: true));
        Assert.Equal(default, AnswerNotice.Decide(auto, 400, inFront: false, sound: true, voiceChat: true));
        Assert.Equal(AnswerNoticeMode.Auto, AnswerNotice.Parse(null));
        Assert.Equal(AnswerNoticeMode.Off, AnswerNotice.Parse("off"));
        Assert.Equal(AnswerNoticeMode.Auto, AnswerNotice.Parse("7"));

        var (title, body) = AnswerNotice.Text("What is the **capital** of France?", "**Paris** is the capital [1].", 20, hidden: false);
        Assert.Equal("Answered: What is the **capital** of France?", title);
        Assert.Equal("Paris is the capital.", body);
        var secret = AnswerNotice.Text("my medical question", "answer", 125, hidden: true);
        Assert.DoesNotContain("medical", secret.Title + secret.Body);
        Assert.Contains("2 min", secret.Body);
    }

    [Fact]
    public void Notification_link_opens_that_chat_only()
    {
        Assert.Equal("arctolite-ai:conversation/42", AIArgument.ConversationLink(42));
        var a = AIArgument.Parse(AIArgument.ConversationLink(42));
        Assert.Equal(AIArgumentKind.Conversation, a.Kind);
        Assert.Equal("42", a.Value);
        Assert.Equal(AIArgumentKind.None, AIArgument.Parse("arctolite-ai:conversation/abc").Kind);
        Assert.Equal(AIArgumentKind.None, AIArgument.Parse("arctolite-ai:conversation/-1").Kind);
    }

    // ───────── AI: model tags ─────────

    [Fact]
    public void Every_model_gets_one_colour_tag_for_this_PC()
    {
        foreach (var ram in new[] { 4L, 8, 16, 32, 64 })
            foreach (var m in ModelCatalog.All)
            {
                var f = ModelCatalog.Fitness(m, ram * GB);
                Assert.False(string.IsNullOrWhiteSpace(f.Label));
                Assert.False(string.IsNullOrWhiteSpace(f.Reason));
                // Green "Recommended" is exactly the existing recommendation.
                Assert.Equal(ModelCatalog.IsRecommended(m, ram * GB), f.Label == "Recommended");
                // Anything that can't fit is red.
                if (m.RamBytes > ram * GB - 2 * GB) Assert.Equal(ModelFitLevel.NotRecommended, f.Level);
            }

        var gemma1 = ModelCatalog.Find("gemma3-1b")!;
        Assert.Equal(ModelFitLevel.Recommended, ModelCatalog.Fitness(gemma1, 8 * GB).Level);
        var q8 = ModelCatalog.Find("qwen3-8b")!;
        Assert.Equal(ModelFitLevel.Recommended, ModelCatalog.Fitness(q8, 16 * GB).Level);
        var on8 = ModelCatalog.Fitness(q8, 8 * GB - 200_000_000);
        Assert.Equal(ModelFitLevel.Caution, on8.Level);
        Assert.Equal("Might be slow", on8.Label);
        var big = ModelCatalog.All.First(m => m.Large);
        var red = ModelCatalog.Fitness(big, 16 * GB);
        Assert.Equal(ModelFitLevel.NotRecommended, red.Level);
        Assert.Equal("Not recommended", red.Label);
        Assert.Contains("GB", red.Reason);
        var chat = ModelCatalog.All.First(m => m.ChatOnly);
        Assert.Equal(ModelFitLevel.Caution, ModelCatalog.Fitness(chat, 16 * GB).Level);
        Assert.Equal("Chat only", ModelCatalog.Fitness(chat, 16 * GB).Label);
        // A graphics card makes 14B a green pick on 32 GB; without one it's only "might be slow" or better.
        var q14 = ModelCatalog.Find("qwen3-14b")!;
        Assert.Equal("Recommended", ModelCatalog.Fitness(q14, 32 * GB, vram: 8 * GB).Label);
        Assert.NotEqual(ModelFitLevel.NotRecommended, ModelCatalog.Fitness(q14, 32 * GB).Level);
    }
}
