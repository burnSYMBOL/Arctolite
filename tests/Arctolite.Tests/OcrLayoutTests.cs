using Arctolite.Core.Apps.Translate;

namespace Arctolite.Tests;

public class OcrLayoutTests
{
    [Fact]
    public void Lines_of_a_paragraph_group_and_separate_columns_dont()
    {
        var lines = new[]
        {
            new OcrLine("Welcome to the", 100, 100, 300, 30),
            new OcrLine("museum of modern", 100, 136, 320, 30),
            new OcrLine("art.", 100, 172, 80, 30),
            // A second column at the same height.
            new OcrLine("Opening hours", 700, 100, 260, 30),
            // A heading far below.
            new OcrLine("EXIT", 100, 500, 120, 60),
        };
        var blocks = OcrLayout.Group(lines);
        Assert.Equal(3, blocks.Count);
        Assert.Equal("Welcome to the museum of modern art.", blocks[0].Text);
        Assert.Equal(3, blocks[0].Lines);
        Assert.Equal((100.0, 100.0, 320.0, 102.0), (blocks[0].X, blocks[0].Y, blocks[0].W, blocks[0].H));
        Assert.Equal("Opening hours", blocks[1].Text);
        Assert.Equal("EXIT", blocks[2].Text);
    }

    [Fact]
    public void Different_sizes_stay_apart()
    {
        var blocks = OcrLayout.Group(new[] { new OcrLine("BIG TITLE", 10, 10, 400, 80), new OcrLine("small print under it", 10, 95, 200, 20) });
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Join_handles_hyphens_and_cjk()
    {
        Assert.Equal("translation works", OcrLayout.Join(new[] { "transla-", "tion works" }));
        Assert.Equal("Jean-Paul Sartre", OcrLayout.Join(new[] { "Jean-", "Paul Sartre" }));
        Assert.Equal("東京駅", OcrLayout.Join(new[] { "東京", "駅" }, noSpaces: true));
    }

    [Fact]
    public void Fit_font_size()
    {
        double s = OcrLayout.FitFontSize("Hello world", 300, 40);
        Assert.InRange(s, 20, 32);
        // Longer text in the same box: smaller.
        Assert.True(OcrLayout.FitFontSize("Hello world, this is a much longer sentence to fit", 300, 40) < s);
        // Never below the minimum.
        Assert.Equal(8, OcrLayout.FitFontSize(new string('x', 2000), 50, 10));
        Assert.Equal(72, OcrLayout.FitFontSize("a", 10000, 10000));
    }
}

public class TextBatchTests
{
    [Fact]
    public void Chunks_skip_blanks_and_respect_size()
    {
        var items = new[] { "one", "", "two\nlines", "   ", new string('x', 30), "four" };
        var chunks = TextBatch.Chunk(items, 20);
        Assert.Equal(new[] { 0, 2 }, chunks[0]);
        Assert.Equal(new[] { 4 }, chunks[1]);
        Assert.Equal(new[] { 5 }, chunks[2]);
        Assert.Equal("one\ntwo lines", TextBatch.Join(items, chunks[0]));
    }

    [Fact]
    public void Split_matches_count_or_fails()
    {
        Assert.Equal(new[] { "a", "b" }, TextBatch.Split("a\r\nb\n", 2));
        Assert.Null(TextBatch.Split("a b", 2));
    }

    [Fact]
    public async Task Translates_in_chunks_and_falls_back()
    {
        var items = new[] { "hello", "", "world", "again" };
        int calls = 0;
        var progress = new List<double>();
        var result = await TextBatch.TranslateAsync(items, t => { calls++; return Task.FromResult(t.ToUpperInvariant()); }, new SyncProgress(progress), default);
        Assert.Equal(new[] { "HELLO", "", "WORLD", "AGAIN" }, result);
        Assert.Equal(1, calls);
        Assert.Equal(1.0, progress[^1]);

        // An engine that merges lines: each item is then translated alone.
        calls = 0;
        result = await TextBatch.TranslateAsync(items, t => { calls++; return Task.FromResult(t.Replace("\n", " ") + "!"); }, null, default);
        Assert.Equal(new[] { "hello!", "", "world!", "again!" }, result);
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task Cancel_stops_between_chunks()
    {
        using var cts = new CancellationTokenSource();
        var items = Enumerable.Range(0, 10).Select(i => new string('a', 20)).ToArray();
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TextBatch.TranslateAsync(items, t => { if (++calls == 2) cts.Cancel(); return Task.FromResult(t); }, null, cts.Token, maxChars: 25));
        Assert.Equal(2, calls);
    }

    sealed class SyncProgress(List<double> into) : IProgress<double> { public void Report(double v) => into.Add(v); }
}
