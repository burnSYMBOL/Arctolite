using Arctolite.Core.Apps.Input;
using Arctolite.Core.Apps.Recording;

namespace Arctolite.Tests;

public class KeyboardLayoutTests
{
    [Theory]
    [InlineData("en-US", KeyboardLayouts.Qwerty)]
    [InlineData("fr-FR", KeyboardLayouts.Azerty)]
    [InlineData("fr-CA", KeyboardLayouts.Qwerty)]
    [InlineData("de-CH", KeyboardLayouts.Qwertz)]
    [InlineData("es-MX", KeyboardLayouts.Spanish)]
    [InlineData("sv-SE", KeyboardLayouts.Nordic)]
    [InlineData("nb-NO", KeyboardLayouts.DanishNorwegian)]
    [InlineData("ru-RU", KeyboardLayouts.Russian)]
    [InlineData("pl-PL", KeyboardLayouts.Qwerty)]
    [InlineData(null, KeyboardLayouts.Qwerty)]
    public void Culture_picks_letter_layout(string? culture, string expected) => Assert.Equal(expected, KeyboardLayouts.ForCulture(culture));

    [Fact]
    public void Qwerty_has_every_letter_once_and_flick_digits()
    {
        var l = KeyboardLayouts.Letters(KeyboardLayouts.Qwerty);
        var letters = l.AllKeys.Where(k => k.Kind == KeyKind.Char && char.IsLetter(k.Text[0])).Select(k => k.Text).ToList();
        Assert.Equal(26, letters.Count);
        Assert.Equal(26, letters.Distinct().Count());
        Assert.Equal("1", l.AllKeys.First(k => k.Text == "q").Secondary);
        Assert.Equal("0", l.AllKeys.First(k => k.Text == "p").Secondary);
        Assert.Equal("@", l.AllKeys.First(k => k.Text == "a").Secondary);
        Assert.Equal(4, l.Rows.Count);
    }

    [Theory]
    [InlineData(KeyboardLayouts.Azerty, "a", "z")]
    [InlineData(KeyboardLayouts.Qwertz, "q", "w")]
    [InlineData(KeyboardLayouts.Russian, "й", "ц")]
    public void Layout_first_letters(string id, string first, string second)
    {
        var row = KeyboardLayouts.Letters(id).Rows[0].Where(k => k.Kind == KeyKind.Char).ToList();
        Assert.Equal(first, row[0].Text);
        Assert.Equal(second, row[1].Text);
    }

    [Fact]
    public void Rows_are_about_the_same_width()
    {
        foreach (var layout in new[] { KeyboardLayouts.Letters("qwerty"), KeyboardLayouts.Numbers(), KeyboardLayouts.Symbols() })
        {
            var widths = layout.Rows.Select(r => r.Sum(k => k.Width)).ToList();
            Assert.True(widths.Max() - widths.Min() <= 2, $"{layout.Id}: {string.Join(", ", widths)}");
        }
    }

    [Fact]
    public void Shift_output_and_explicit_shift_text()
    {
        var a = KeyDef.Char("a");
        Assert.Equal("A", a.Output(true));
        Assert.Equal("a", a.Output(false));
        var comma = KeyboardLayouts.Letters("qwerty").AllKeys.First(k => k.Text == ",");
        Assert.Equal("!", comma.Output(true));
        var i = KeyDef.Char("i");
        Assert.Equal("İ", i.Output(true, new System.Globalization.CultureInfo("tr-TR")));
    }

    [Fact]
    public void Split_row_halves_the_space_bar()
    {
        var bottom = KeyboardLayouts.Letters("qwerty").Rows[3];
        var (left, right) = KeyboardLayouts.SplitRow(bottom);
        Assert.Contains(left, k => k.Kind == KeyKind.Space);
        Assert.Contains(right, k => k.Kind == KeyKind.Space);
        double total = bottom.Sum(k => k.Width);
        Assert.Equal(total, left.Sum(k => k.Width) + right.Sum(k => k.Width), 6);
        var top = KeyboardLayouts.Letters("qwerty").Rows[0];
        var (l2, r2) = KeyboardLayouts.SplitRow(top);
        Assert.Contains(l2, k => k.Text == "t");
        Assert.Contains(r2, k => k.Text == "y");
    }

    [Fact]
    public void Numpad_and_layer_targets()
    {
        var np = KeyboardLayouts.NumPad();
        Assert.Equal(10, np.AllKeys.Count(k => k.Kind == KeyKind.Char && char.IsDigit(k.Text[0])));
        Assert.All(KeyboardLayouts.Numbers().AllKeys.Where(k => k.Kind == KeyKind.Layer), k => Assert.NotNull(k.Target));
    }
}

public class AccentAndStickyTests
{
    [Fact]
    public void Accents_for_e_and_upper()
    {
        Assert.Contains("é", AccentMap.For("e"));
        Assert.Contains("É", AccentMap.For("e", upper: true));
        Assert.Contains("ß", AccentMap.For("s", upper: true));
        Assert.Empty(AccentMap.For("q"));
        Assert.Contains("€", AccentMap.For("$"));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(39.9, 0)]
    [InlineData(40, 1)]
    [InlineData(500, 4)]
    public void Accent_index(double dx, int expected) => Assert.Equal(expected, AccentMap.IndexAt(dx, 40, 5));

    [Fact]
    public void Accent_popup_stays_inside()
    {
        Assert.Equal(0, AccentMap.PopupLeft(10, 40, 5, 800));
        Assert.Equal(600, AccentMap.PopupLeft(790, 40, 5, 800));
        Assert.Equal(300, AccentMap.PopupLeft(400, 40, 5, 800));
    }

    [Fact]
    public void Shift_tap_double_tap_and_hold()
    {
        var s = new StickyKey();
        s.Press(0); s.Release();
        Assert.Equal(StickyState.Once, s.State);
        s.Consume();
        Assert.Equal(StickyState.Off, s.State);

        s.Press(1000); s.Release(); s.Press(1200); s.Release();
        Assert.Equal(StickyState.Locked, s.State);
        s.Consume();
        Assert.Equal(StickyState.Locked, s.State);
        s.Press(3000); s.Release();
        Assert.Equal(StickyState.Off, s.State);

        // Slow second tap: off again, not locked.
        s.Press(5000); s.Release(); s.Press(6000); s.Release();
        Assert.Equal(StickyState.Off, s.State);

        // Held while typing: lets go on release.
        s.Press(9000); s.Consume(); s.Consume();
        Assert.True(s.Active);
        s.Release();
        Assert.Equal(StickyState.Off, s.State);
    }

    [Fact]
    public void Trackpad_steps_keep_remainder()
    {
        var t = new CursorTrackpad { StepX = 10, StepY = 20 };
        Assert.Equal((0, 0), t.Feed(6, 0));
        Assert.Equal((1, 0), t.Feed(6, 0));
        Assert.Equal((-2, 0), t.Feed(-23, 0));
        Assert.Equal((0, 1), t.Feed(0, 25));
        Assert.True(CursorTrackpad.ShouldStart(25, 3, 0));
        Assert.False(CursorTrackpad.ShouldStart(5, 30, 0));
        Assert.True(CursorTrackpad.ShouldStart(2, 2, 600));
    }

    [Fact]
    public void Double_space_and_auto_capital()
    {
        var a = new TypingAssist();
        a.Reset(startOfField: true);
        Assert.True(a.WantsCapital);
        a.Typed("Hi");
        Assert.False(a.WantsCapital);
        Assert.Equal(AssistAction.None, a.Space(1000));
        Assert.Equal(AssistAction.PeriodForDoubleSpace, a.Space(1200));
        Assert.True(a.WantsCapital);
        a.Typed("ok");
        Assert.Equal(AssistAction.None, a.Space(5000));
        Assert.Equal(AssistAction.None, a.Space(9000)); // too slow
    }

    [Fact]
    public void Click_sound_is_a_wav()
    {
        var wav = ClickSound.Wav();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
    }
}

public class EmojiTests
{
    [Fact]
    public void Catalog_parses_categories()
    {
        Assert.True(EmojiCatalog.All.Count > 200);
        foreach (var c in EmojiCatalog.Categories) Assert.NotEmpty(EmojiCatalog.InCategory(c.Key));
    }

    [Fact]
    public void Search_ranks_whole_words_first()
    {
        var r = EmojiCatalog.Search("heart");
        Assert.NotEmpty(r);
        Assert.Equal("❤️", r[0].Char);
        Assert.Contains(EmojiCatalog.Search("thu"), e => e.Char == "👍");
        Assert.Empty(EmojiCatalog.Search(""));
        Assert.Contains(EmojiCatalog.Search("thumbs up"), e => e.Char == "👍");
        Assert.DoesNotContain(EmojiCatalog.Search("thumbs up"), e => e.Char == "👎");
    }

    [Fact]
    public void Recents_dedupe_and_cap()
    {
        var r = EmojiCatalog.AddRecent(new[] { "a", "b", "c" }, "b", max: 3);
        Assert.Equal(new[] { "b", "a", "c" }, r);
        r = EmojiCatalog.AddRecent(r, "d", max: 3);
        Assert.Equal(new[] { "d", "b", "a" }, r);
    }
}

public class DictationTextTests
{
    static string Typed(IEnumerable<DictationOp> ops) => string.Concat(ops.Select(o => o switch
    {
        DictationOp.Type t => t.Text,
        DictationOp.Enter => "\n",
        DictationOp.Backspace b => new string('⌫', b.Count),
        DictationOp.Stop => "[stop]",
        _ => "",
    }));

    [Fact]
    public void Punctuation_and_capitals()
    {
        var c = new DictationComposer();
        c.Begin("");
        Assert.Equal("Hello, how are you?", Typed(c.Utterance("hello comma how are you question mark")));
        Assert.Equal(" I am fine.", Typed(c.Utterance("i am fine period")));
        Assert.Equal("\nNext", Typed(c.Utterance("new line next")));
    }

    [Fact]
    public void Continues_after_existing_text()
    {
        var c = new DictationComposer();
        c.Begin("cats and");
        Assert.Equal(" dogs", Typed(c.Utterance("dogs")));
        c.Begin(null);
        Assert.Equal("dogs", Typed(c.Utterance("dogs")));
        c.Begin("Done. ");
        Assert.Equal("Next", Typed(c.Utterance("next")));
    }

    [Fact]
    public void Windows_punctuation_passes_through()
    {
        var c = new DictationComposer();
        c.Begin("");
        Assert.Equal("Hello, world.", Typed(c.Utterance("Hello, world.")));
        Assert.Equal(" Again", Typed(c.Utterance("again")));
    }

    [Fact]
    public void Delete_that_removes_last_utterance()
    {
        var c = new DictationComposer();
        c.Begin("");
        Assert.Equal("One", Typed(c.Utterance("one")));
        Assert.Equal(" two", Typed(c.Utterance("two")));
        Assert.Equal("⌫⌫⌫⌫", Typed(c.Utterance("delete that")));
        Assert.Equal(" three", Typed(c.Utterance("three")));
        // Within one utterance: drops what it typed.
        Assert.Equal(" five", Typed(c.Utterance("four scratch that five")));
    }

    [Fact]
    public void Quotes_brackets_and_commands()
    {
        var c = new DictationComposer();
        c.Begin("");
        Assert.Equal("He said \"hi\" (twice)", Typed(c.Utterance("he said open quote hi close quote open paren twice close paren")));
        Assert.EndsWith("[stop]", Typed(c.Utterance("ok stop listening")));
        Assert.Equal(" comma", Typed(c.Utterance("literal comma")));
    }

    [Fact]
    public void Commands_off_types_words()
    {
        var c = new DictationComposer { VoiceCommands = false };
        c.Begin("");
        Assert.Equal("Comma period", Typed(c.Utterance("comma period")));
    }

    [Fact]
    public void Preview_does_not_change_state()
    {
        var c = new DictationComposer();
        c.Begin("");
        Assert.Equal("Hello,", c.Preview("hello comma"));
        Assert.Equal("Hello", Typed(c.Utterance("hello")));
    }
}

public class TextFieldTests
{
    [Theory]
    [InlineData("Edit", true, true, false, null, false, TextFieldKind.Text)]
    [InlineData("ControlType.Edit", true, true, true, false, false, TextFieldKind.Password)]
    [InlineData("Edit", true, true, false, true, false, TextFieldKind.None)]
    [InlineData("Edit", false, true, false, false, false, TextFieldKind.None)]
    [InlineData("Document", true, true, false, null, true, TextFieldKind.None)]
    [InlineData("Document", true, false, false, false, true, TextFieldKind.Text)]
    [InlineData("ComboBox", true, true, false, false, false, TextFieldKind.Text)]
    [InlineData("ComboBox", true, true, false, null, false, TextFieldKind.None)]
    [InlineData("Button", true, true, false, null, false, TextFieldKind.None)]
    public void Classify(string ct, bool enabled, bool focusable, bool password, bool? ro, bool text, TextFieldKind expected) =>
        Assert.Equal(expected, TextFieldRules.Classify(ct, enabled, focusable, password, ro, text));

    static readonly Box Screen = new(0, 0, 1920, 1040);

    [Fact]
    public void Chip_goes_right_of_field()
    {
        var p = ChipPlacement.Place(new Box(100, 100, 400, 32), Screen, 80, 36)!.Value;
        Assert.Equal(506, p.X);
        Assert.Equal(98, p.Y);
    }

    [Fact]
    public void Chip_inside_wide_field_at_screen_edge()
    {
        // YouTube's search box filling the width.
        var p = ChipPlacement.Place(new Box(400, 60, 1520, 40), Screen, 80, 36)!.Value;
        Assert.Equal(1920 - 6 - 80, p.X);
        Assert.True(p.Right <= 1920);
    }

    [Fact]
    public void Chip_above_then_below_narrow_field_at_edge()
    {
        var above = ChipPlacement.Place(new Box(1850, 500, 70, 30), Screen, 80, 36)!.Value;
        Assert.Equal(500 - 6 - 36, above.Y);
        Assert.True(above.Right <= 1920);
        var below = ChipPlacement.Place(new Box(1850, 10, 70, 30), Screen, 80, 36)!.Value;
        Assert.Equal(46, below.Y);
    }

    [Fact]
    public void Chip_tall_field_first_line_and_offscreen()
    {
        var p = ChipPlacement.Place(new Box(100, 100, 400, 300), Screen, 80, 36)!.Value;
        Assert.Equal(108, p.Y);
        Assert.Null(ChipPlacement.Place(new Box(3000, 100, 100, 30), Screen, 80, 36));
        Assert.Null(ChipPlacement.Place(new Box(10, 10, 0, 0), Screen, 80, 36));
        Assert.False(ChipPlacement.ShouldMove(new Box(10, 10, 80, 36), new Box(12, 11, 80, 36)));
        Assert.True(ChipPlacement.ShouldMove(new Box(10, 10, 80, 36), new Box(20, 11, 80, 36)));
    }

    [Fact]
    public void Presence_debounces_and_follows()
    {
        var p = new FieldPresence { ShowDelayMs = 100, HideDelayMs = 300 };
        p.Focus("a", 0);
        Assert.False(p.Tick(50));
        Assert.True(p.Tick(120));
        Assert.Equal("a", p.ShownFor);
        // Focus briefly leaves text fields: stays (no flicker).
        p.Focus(null, 200);
        p.Tick(300);
        Assert.True(p.Visible);
        // Moves straight to another field.
        p.Focus("b", 350);
        Assert.True(p.Tick(351));
        Assert.Equal("b", p.ShownFor);
        // Leaves for good.
        p.Focus(null, 400);
        Assert.False(p.Tick(500) && !p.Visible);
        Assert.True(p.Tick(750));
        Assert.False(p.Visible);
    }

    [Fact]
    public void Presence_hides_while_typing_until_field_changes()
    {
        var p = new FieldPresence { ShowDelayMs = 0 };
        p.Focus("a", 0);
        p.Tick(1);
        Assert.True(p.Visible);
        p.HardwareKey();
        p.Tick(2);
        Assert.False(p.Visible);
        p.Focus(null, 3); p.Focus("a", 4); p.Tick(500);
        Assert.False(p.Visible); // same field: still hidden
        p.Focus("b", 600); p.Tick(601);
        Assert.True(p.Visible);
        p.Dismiss();
        p.Tick(700);
        Assert.False(p.Visible);
    }
}

public class HandwritingTests
{
    static List<InkPt> Line(double x0, double y0, double x1, double y1, int n = 20) =>
        Enumerable.Range(0, n).Select(i => new InkPt(x0 + (x1 - x0) * i / (n - 1), y0 + (y1 - y0) * i / (n - 1))).ToList();

    [Fact]
    public void Lines_on_empty_pad()
    {
        Assert.Equal(InkGesture.Space, HandwritingGestures.Classify(Line(50, 100, 250, 104), null, 200));
        Assert.Equal(InkGesture.Backspace, HandwritingGestures.Classify(Line(250, 100, 50, 98), null, 200));
    }

    [Fact]
    public void Line_through_ink_is_ink()
    {
        var ink = new Box(40, 60, 300, 80);
        Assert.Equal(InkGesture.None, HandwritingGestures.Classify(Line(50, 100, 250, 104), ink, 200));
        Assert.Equal(InkGesture.Space, HandwritingGestures.Classify(Line(360, 100, 560, 102), ink, 200));
    }

    [Fact]
    public void Scratch_out_over_ink()
    {
        var zig = new List<InkPt>();
        for (int i = 0; i < 6; i++) { zig.AddRange(Line(60, 90 + i * 2, 160, 92 + i * 2, 8)); zig.AddRange(Line(160, 92 + i * 2, 60, 94 + i * 2, 8)); }
        Assert.Equal(InkGesture.ScratchOut, HandwritingGestures.Classify(zig, new Box(50, 70, 120, 60), 200));
        Assert.Equal(InkGesture.ScratchOut, HandwritingGestures.Classify(zig, null, 200));
        Assert.True(HandwritingGestures.HorizontalReversals(zig, 20) >= 3);
    }

    [Fact]
    public void Enter_shape()
    {
        var stroke = Line(300, 40, 302, 140);
        stroke.AddRange(Line(302, 140, 200, 142));
        Assert.Equal(InkGesture.Enter, HandwritingGestures.Classify(stroke, null, 200));
        // A plain letter-like stroke: nothing.
        Assert.Equal(InkGesture.None, HandwritingGestures.Classify(Line(100, 50, 110, 150), null, 200));
    }

    [Fact]
    public void Candidate_phrases()
    {
        var one = HandwritingCandidates.Phrases(new[] { new[] { "hello", "hells", "hallo" } });
        Assert.Equal(new[] { "hello", "hells", "hallo" }, one);
        var two = HandwritingCandidates.Phrases(new IReadOnlyList<string>[] { new[] { "good", "goad" }, new[] { "day", "clay" } });
        Assert.Equal("good day", two[0]);
        Assert.Contains("goad day", two);
        Assert.Contains("good clay", two);
        Assert.Empty(HandwritingCandidates.Phrases(Array.Empty<IReadOnlyList<string>>()));
    }
}

public class RecordingLogicTests
{
    [Fact]
    public void File_names_and_unique()
    {
        var name = RecordingFiles.FileName(new DateTime(2026, 12, 5, 14, 3, 22));
        Assert.Equal("Screen Recording 2026-12-05 at 14.03.22.mp4", name);
        var taken = new HashSet<string> { Path.Combine("V", name), Path.Combine("V", "Screen Recording 2026-12-05 at 14.03.22 (2).mp4") };
        Assert.Equal(Path.Combine("V", "Screen Recording 2026-12-05 at 14.03.22 (3).mp4"), RecordingFiles.Unique("V", name, taken.Contains));
        Assert.Equal(Path.Combine("Vid", "Captures"), RecordingFiles.FolderOrDefault("", "Vid"));
        Assert.Equal("D:\\Rec", RecordingFiles.FolderOrDefault("D:\\Rec", "Vid"));
    }

    [Theory]
    [InlineData(7, "0:07")]
    [InlineData(754, "12:34")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-3, "0:00")]
    public void Elapsed_format(int seconds, string expected) => Assert.Equal(expected, RecordingFiles.Elapsed(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Bitrate_scales_and_clamps()
    {
        uint hd = RecordingFiles.Bitrate(1920, 1080, 30, RecordQuality.Standard);
        Assert.InRange(hd, 5_000_000u, 6_000_000u);
        Assert.True(RecordingFiles.Bitrate(1920, 1080, 30, RecordQuality.High) > hd);
        Assert.Equal(2_000_000u, RecordingFiles.Bitrate(64, 64, 30, RecordQuality.Low));
        Assert.Equal(80_000_000u, RecordingFiles.Bitrate(7680, 4320, 120, RecordQuality.High));
    }

    [Fact]
    public void Region_is_even_clamped_and_relative()
    {
        var mon = new PixelRect(1920, 0, 2560, 1440);
        var r = CaptureGeometry.Region(2500, 900, 2000, 101, mon)!.Value;
        Assert.Equal(new PixelRect(80, 101, 500, 798), r with { });
        Assert.Equal(0, r.W % 2);
        Assert.Equal(0, r.H % 2);
        var clamped = CaptureGeometry.Region(1800, -50, 2101, 300, mon)!.Value;
        Assert.Equal(0, clamped.X);
        Assert.Equal(0, clamped.Y);
        Assert.Equal(180, clamped.W);
        Assert.Null(CaptureGeometry.Region(2000, 100, 2030, 400, mon));
        Assert.Equal(2, CaptureGeometry.Even(1));
        Assert.Equal(1366, CaptureGeometry.Even(1367));
    }

    [Fact]
    public void Fit_within_4k()
    {
        Assert.Equal((1920, 1080), CaptureGeometry.FitWithin(1920, 1080));
        Assert.Equal((3840, 2160), CaptureGeometry.FitWithin(5120, 2880));
        Assert.Equal((2160, 3840), CaptureGeometry.FitWithin(2880, 5120));
        var (w, h) = CaptureGeometry.FitWithin(7680, 2160);
        Assert.Equal(3840, w);
        Assert.Equal(1080, h);
        Assert.Equal((1366, 768), CaptureGeometry.FitWithin(1367, 769));
    }

    [Fact]
    public void Copy_box_never_outside()
    {
        Assert.Equal(new PixelRect(0, 0, 1280, 720), CaptureGeometry.CopyBox(1300, 800, 1280, 720, null));
        Assert.Equal(new PixelRect(0, 0, 1000, 600), CaptureGeometry.CopyBox(1000, 600, 1280, 720, null));
        Assert.Equal(new PixelRect(100, 50, 200, 100), CaptureGeometry.CopyBox(1920, 1080, 200, 100, new PixelRect(100, 50, 200, 100)));
        Assert.Equal(new PixelRect(1900, 50, 20, 100), CaptureGeometry.CopyBox(1920, 1080, 200, 100, new PixelRect(1900, 50, 200, 100)));
    }

    [Fact]
    public void Timeline_skips_pauses()
    {
        var t = new RecordingTimeline();
        Assert.Null(t.Map(TimeSpan.FromSeconds(1)));
        t.Start(TimeSpan.FromSeconds(10));
        Assert.Null(t.Map(TimeSpan.FromSeconds(9)));
        Assert.Equal(TimeSpan.FromSeconds(2), t.Map(TimeSpan.FromSeconds(12)));
        t.Pause(TimeSpan.FromSeconds(15));
        Assert.Null(t.Map(TimeSpan.FromSeconds(16)));
        Assert.Equal(TimeSpan.FromSeconds(5), t.Elapsed(TimeSpan.FromSeconds(100)));
        t.Resume(TimeSpan.FromSeconds(20));
        Assert.Equal(TimeSpan.FromSeconds(6), t.Map(TimeSpan.FromSeconds(21)));
        Assert.Equal(TimeSpan.FromSeconds(10), t.Elapsed(TimeSpan.FromSeconds(25)));
        // A frame captured during the pause but delivered after it: before the resumed timeline.
        Assert.Null(t.Map(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Pacer_caps_rate()
    {
        var p = new FramePacer(30);
        Assert.True(p.Take(TimeSpan.Zero));
        Assert.False(p.Take(TimeSpan.FromMilliseconds(10)));
        Assert.True(p.Take(TimeSpan.FromMilliseconds(30)));
        Assert.False(p.Take(TimeSpan.FromMilliseconds(30)));
        Assert.True(p.Take(TimeSpan.FromMilliseconds(70)));
    }

    [Fact]
    public void Mixer_produces_what_is_due_and_pads_silence()
    {
        var m = new AudioMixer();
        Assert.Equal(48000, m.Due(TimeSpan.FromSeconds(1)));
        var tone = Enumerable.Repeat(0.25f, 480 * 2).ToArray();
        m.Write("sys", tone, 48000, 2);
        m.Write("mic", Enumerable.Repeat(0.5f, 480).ToArray(), 48000, 1); // mono
        var (s, ts) = m.Mix(960);
        Assert.Equal(TimeSpan.Zero, ts);
        Assert.Equal(1920, s.Length);
        Assert.Equal(0.75f, s[0], 4);
        Assert.Equal(0.75f, s[959], 4);
        Assert.Equal(0f, s[960]); // nothing left: silence
        var (_, ts2) = m.Mix(480);
        Assert.Equal(TimeSpan.FromMilliseconds(20), ts2);
        Assert.Equal(48000 - 1440, m.Due(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Mixer_mute_clip_and_latency_cap()
    {
        var m = new AudioMixer { MaxLatencyMs = 10 };
        m.Write("a", Enumerable.Repeat(0.9f, 4800 * 2).ToArray(), 48000, 2);
        m.Write("b", Enumerable.Repeat(0.9f, 4800 * 2).ToArray(), 48000, 2);
        var (s, _) = m.Mix(480);
        Assert.Equal(1f, s[0]); // clipped
        var (s2, _) = m.Mix(10);
        Assert.Equal(0f, s2[0]); // capped to 10 ms (480 frames) each, all used
        m.SetMuted("a", true);
        m.Write("a", Enumerable.Repeat(0.9f, 20).ToArray(), 48000, 2);
        var (s3, _) = m.Mix(10);
        Assert.Equal(0f, s3[0]);
    }

    [Fact]
    public void Resampler_length_and_continuity()
    {
        var r = new Resampler(44100, 48000);
        int total = 0;
        float lastOut = 0;
        for (int block = 0; block < 10; block++)
        {
            var input = new float[441 * 2];
            for (int i = 0; i < 441; i++) { float v = (block * 441 + i) / 4410f; input[i * 2] = v; input[i * 2 + 1] = v; }
            var o = r.Process(input);
            for (int i = 0; i < o.Length; i += 2) { Assert.True(o[i] >= lastOut - 1e-5); lastOut = o[i]; }
            total += o.Length / 2;
        }
        Assert.InRange(total, 4799, 4801);
    }

    [Fact]
    public void Pcm16_round_trip()
    {
        var f = new[] { 0f, 0.5f, -0.5f, 1.5f, -1.5f };
        var b = AudioMixer.ToPcm16(f);
        var back = AudioMixer.FromPcm16(b);
        Assert.Equal(0.5f, back[1], 3);
        Assert.Equal(1f, back[3], 3);
        Assert.Equal(-1f, back[4], 3);
    }

    [Fact]
    public void Center_capture_buttons()
    {
        Assert.Equal((true, true, false), CenterCapture.Buttons(CenterCaptureButton.Auto, 384, 3));
        Assert.Equal((true, false, true), CenterCapture.Buttons(CenterCaptureButton.Auto, 300, 3));
        Assert.Equal((true, false, true), CenterCapture.Buttons(CenterCaptureButton.Screenshot, 900, 3));
        Assert.Equal((false, true, false), CenterCapture.Buttons(CenterCaptureButton.Recording, 300, 3));
        Assert.Equal((true, true, false), CenterCapture.Buttons(CenterCaptureButton.Both, 100, 3));
    }
}
