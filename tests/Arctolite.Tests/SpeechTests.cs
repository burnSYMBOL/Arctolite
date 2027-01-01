using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

public class SpeechTextTests
{
    static List<SpokenSentence> Stream(string text, int chunk)
    {
        var s = new SentenceStream();
        var all = new List<SpokenSentence>();
        for (int i = 0; i < text.Length; i += chunk) all.AddRange(s.Append(text.Substring(i, Math.Min(chunk, text.Length - i))));
        all.AddRange(s.Complete());
        return all;
    }

    [Fact]
    public void Clean_strips_markdown_citations_links_and_urls()
    {
        var t = SpeechText.Clean("## Heat pumps\n\nA **heat pump** moves heat [1][2], it doesn't make it [3]. See [the guide](https://example.com/guide) or https://energy.gov/x for more.");
        Assert.Equal("Heat pumps A heat pump moves heat, it doesn't make it. See the guide or for more.", t);
    }

    [Fact]
    public void Clean_turns_code_blocks_into_a_placeholder_and_reads_lists_and_tables()
    {
        var md = "Here's the script:\n\n```python\nimport os\nprint('hi')\n```\n\n- First, *rename* the files.\n- Then `git commit`.\n\n| Name | Age |\n|---|---|\n| Ann | 31 |\n";
        var s = Stream(md, 1000);
        Assert.Equal(new[] { "Here's the script:", SpeechText.CodePlaceholder, "First, rename the files.", "Then git commit.", "Name, Age", "Ann, 31" }, s.Select(x => x.Text));
    }

    [Fact]
    public void Stream_returns_a_sentence_once_the_next_character_arrives()
    {
        var s = new SentenceStream();
        Assert.Empty(s.Append("Hello there."));
        var got = s.Append(" How");
        Assert.Single(got);
        Assert.Equal("Hello there.", got[0].Text);
        Assert.Equal(0, got[0].Start);
        Assert.Equal("Hello there.".Length, got[0].Length);
        Assert.Empty(s.Append(" are you"));
        var rest = s.Complete();
        Assert.Equal("How are you", Assert.Single(rest).Text);
        Assert.Equal(1, rest[0].Index);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(10000)]
    public void Stream_cuts_the_same_however_the_tokens_arrive(int chunk)
    {
        var md = "Dr. Smith arrived at 3.30 p.m. today. It was raining! Was it cold? Yes, e.g. about 4 °C [2]. The end.";
        var s = Stream(md, chunk);
        Assert.Equal(new[] { "Dr. Smith arrived at 3.30 p.m. today.", "It was raining!", "Was it cold?", "Yes, e.g. about 4 °C.", "The end." }, s.Select(x => x.Text));
        // Offsets point back into the Markdown.
        Assert.Equal("It was raining!", md.Substring(s[1].Start, s[1].Length));
        Assert.Equal(Enumerable.Range(0, s.Count), s.Select(x => x.Index));
    }

    [Fact]
    public void Citation_after_the_full_stop_stays_with_its_sentence()
    {
        var s = Stream("Paris is the capital.[1] It is large.[2][3]", 2);
        Assert.Equal(new[] { "Paris is the capital.", "It is large." }, s.Select(x => x.Text));
    }

    [Fact]
    public void Numbered_list_items_are_not_cut_at_their_number()
    {
        var s = Stream("Steps:\n1. Open the lid.\n2. Pour.\n", 4);
        Assert.Equal(new[] { "Steps:", "Open the lid.", "Pour." }, s.Select(x => x.Text));
    }

    [Fact]
    public void An_unclosed_code_block_is_held_back_until_the_end()
    {
        var s = new SentenceStream();
        Assert.Equal("Try this:", Assert.Single(s.Append("Try this:\n```js\nlet a = 1. b")).Text);
        Assert.Empty(s.Append(" = 2. c = 3.\n"));
        var rest = s.Complete();
        Assert.Equal(SpeechText.CodePlaceholder, Assert.Single(rest).Text);
    }

    [Fact]
    public void Long_sentences_are_cut_at_a_comma()
    {
        var longText = string.Join(", ", Enumerable.Repeat("apples and pears", 30)) + ".";
        var s = Stream(longText, 5);
        Assert.True(s.Count >= 2);
        Assert.All(s, x => Assert.True(x.Text.Length < 320));
    }

    [Fact]
    public void Emoji_and_bare_links_are_not_read()
    {
        Assert.Equal("Great job!", SpeechText.Clean("Great job! 🎉👍 <https://x.y>"));
        Assert.Equal("", SpeechText.Clean("https://example.com/page"));
    }
}

public class VoiceActivityTests
{
    const int Frame = 100;

    static List<VadEvent> Run(VoiceActivityDetector vad, params (double rms, int frames)[] parts)
    {
        var events = new List<VadEvent>();
        foreach (var (rms, frames) in parts)
            for (int i = 0; i < frames; i++)
            {
                var e = vad.Feed(rms, Frame);
                if (e != VadEvent.None) events.Add(e);
            }
        return events;
    }

    [Fact]
    public void Speech_then_silence_ends_the_utterance_after_the_set_pause()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        var ev = Run(vad, (120, 5), (3000, 10), (130, 7));
        Assert.Equal(new[] { VadEvent.SpeechStarted }, ev); // 0.7 s of silence: not yet
        Assert.Equal(VadEvent.EndOfSpeech, vad.Feed(130, Frame)); // the 8th frame: 0.8 s
        Assert.False(vad.InSpeech);
    }

    [Fact]
    public void Short_pauses_inside_a_sentence_dont_end_it()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        var ev = Run(vad, (100, 3), (2500, 6), (100, 5), (2500, 6), (100, 5));
        Assert.Equal(new[] { VadEvent.SpeechStarted }, ev);
        Assert.True(vad.InSpeech);
    }

    [Fact]
    public void A_click_is_not_speech()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        Assert.Empty(Run(vad, (100, 3), (5000, 1), (100, 30)));
    }

    [Fact]
    public void Recognised_words_count_as_speech_even_when_quiet()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        Run(vad, (100, 3));
        Assert.Equal(VadEvent.SpeechStarted, vad.Feed(200, Frame, wordsChanged: true));
        // Words keep arriving: no end even though the level is low.
        for (int i = 0; i < 20; i++) Assert.Equal(VadEvent.None, vad.Feed(200, Frame, wordsChanged: true));
        Assert.Equal(VadEvent.EndOfSpeech, Run(vad, (150, 8)).Single());
    }

    [Fact]
    public void Noise_floor_follows_a_noisy_room()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        // A fan at RMS 600 would be "speech" against a quiet start, but the floor adapts after calibration.
        var ev = Run(vad, (100, 3), (600, 2));
        var later = Run(vad, (600, 100));
        Assert.True(vad.NoiseFloor > 400);
        // Loud speech over the fan is still found.
        Assert.Contains(VadEvent.SpeechStarted, Run(vad, (6000, 5)));
    }

    [Fact]
    public void No_speech_timeout_for_dictation()
    {
        var vad = new VoiceActivityDetector(VadSettings.Dictation);
        var ev = Run(vad, (100, 80));
        Assert.Equal(VadEvent.NoSpeech, ev.First());
    }

    [Fact]
    public void Hold_mode_never_ends_on_silence()
    {
        var vad = new VoiceActivityDetector(VadSettings.Hold);
        var ev = Run(vad, (100, 3), (3000, 5), (100, 200));
        Assert.Equal(new[] { VadEvent.SpeechStarted }, ev);
    }

    [Fact]
    public void Barge_in_needs_loud_sustained_voice()
    {
        var vad = new VoiceActivityDetector(VadSettings.VoiceChat(800));
        Run(vad, (100, 3));
        vad.Reset(bargeIn: true);
        Assert.Empty(Run(vad, (900, 10)));     // normal-level echo: ignored
        Assert.Empty(Run(vad, (5000, 2)));     // a cough: too short
        Assert.Equal(new[] { VadEvent.BargeIn }, Run(vad, (100, 5), (5000, 4)));
        vad.Reset();
        Assert.False(vad.BargeInMode);
    }

    [Fact]
    public void Level_is_zero_to_one()
    {
        Assert.Equal(0, VoiceActivityDetector.Level(10));
        Assert.Equal(1, VoiceActivityDetector.Level(30000));
        Assert.InRange(VoiceActivityDetector.Level(1000), 0.3, 0.8);
        var pcm = new byte[] { 0x10, 0x27, 0xF0, 0xD8 }; // +10000, -10000
        Assert.Equal(10000, VoiceActivityDetector.Rms(pcm), 3);
    }
}

public class VoiceCommandTests
{
    [Theory]
    [InlineData("stop")]
    [InlineData("Stop.")]
    [InlineData("STOP!")]
    [InlineData("cancel")]
    [InlineData("Goodbye")]
    [InlineData("good bye")]
    [InlineData("okay, goodbye")]
    [InlineData("bye bye")]
    [InlineData("stop please")]
    [InlineData("um stop stop")]
    [InlineData("That’s all, thanks")]
    [InlineData("hey arctolite stop")]
    public void Ending_words_end_voice_chat(string said) => Assert.Equal(VoiceCommand.End, VoiceCommands.Parse(said));

    [Theory]
    [InlineData("how do I stop a leaking tap")]
    [InlineData("cancel my subscription to netflix how")]
    [InlineData("what does goodbye mean in French")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("stopwatch")]
    public void Questions_containing_them_are_questions(string? said) => Assert.Equal(VoiceCommand.None, VoiceCommands.Parse(said));

    [Theory]
    [InlineData("hey arc to light", true)]
    [InlineData("[unk] hey arc to light", true)]
    [InlineData("Hey Arctolite!", true)]
    [InlineData("hey", false)]
    [InlineData("[unk]", false)]
    [InlineData("arc to light", false)]
    [InlineData("hey arc to light what's the time", false)]
    public void Wake_phrase(string text, bool wake) => Assert.Equal(wake, WakePhrase.Matches(text));
}
