using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>The model catalog: pinned files, metadata, the large flag and what's recommended for a PC.</summary>
public class AICatalogTests
{
    const long GB = 1L << 30;

    [Fact]
    public void Every_model_is_pinned_and_stored_under_its_own_name()
    {
        var all = ModelCatalog.All;
        Assert.True(all.Count >= 50);
        Assert.Equal(all.Count, all.Select(m => m.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var files = all.Select(m => m.File.Name).Concat(all.Where(m => m.Projector is not null).Select(m => m.Projector!.Name)).ToList();
        Assert.Equal(files.Count, files.Distinct(StringComparer.OrdinalIgnoreCase).Count()); // one models folder: names must not collide
        foreach (var m in all)
        {
            foreach (var a in new[] { m.File, m.Projector }.Where(a => a is not null))
            {
                Assert.Matches("^[0-9a-f]{64}$", a!.Sha256);
                Assert.True(a.Size > 50_000_000, m.Key);
                Assert.StartsWith("https://huggingface.co/", a.Url);
                Assert.Contains("/resolve/main/", a.Url);
                Assert.EndsWith(".gguf", a.Name);
                Assert.Equal("models", a.Folder);
            }
            Assert.True(m.RamBytes > m.File.Size, m.Key);
            Assert.True(m.ParamsB > 0, m.Key);
            Assert.False(string.IsNullOrWhiteSpace(m.Family), m.Key);
            Assert.StartsWith("https://", m.LicenseUrl);
            Assert.True(m.MaxContext >= 4096, m.Key);
            Assert.False(string.IsNullOrWhiteSpace(m.Blurb));
        }
    }

    [Fact]
    public void The_original_models_keep_their_keys_and_files()
    {
        Assert.Equal("gemma3-1b", ModelCatalog.Default.Key);
        Assert.Equal(ModelCatalog.DefaultKey, ModelCatalog.Default.Key);
        Assert.Same(AIDownloads.Model, ModelCatalog.Find("gemma3-1b")!.File);
        Assert.Equal("Qwen3-1.7B-Q4_K_M.gguf", ModelCatalog.Find("qwen3-1.7b")!.File.Name);
        Assert.Equal(ThinkingSupport.Optional, ModelCatalog.Find("qwen3-1.7b")!.Thinking);
        Assert.Equal("gemma3-4b", ModelCatalog.VisionModel!.Key);
        Assert.Equal(1_400_000_000, ModelCatalog.Find("gemma3-1b")!.RamBytes);
    }

    [Fact]
    public void Licences_are_shown_for_Gemma_and_Llama_and_non_commercial_ones_say_so()
    {
        foreach (var m in ModelCatalog.All.Where(m => m.Family == "Gemma")) Assert.Equal("Gemma Terms of Use", m.License);
        foreach (var m in ModelCatalog.All.Where(m => m.Family is "Llama" or "Hermes")) Assert.StartsWith("Llama 3.", m.License);
        Assert.Contains("non-commercial", ModelCatalog.Find("qwen2.5-3b")!.License);
        Assert.Contains("non-commercial", ModelCatalog.Find("exaone3.5-2.4b")!.License);
    }

    [Theory]
    [InlineData("gpt-oss-20b", true)]
    [InlineData("qwen3-30b-a3b-instruct", true)]
    [InlineData("gemma3-27b", true)]
    [InlineData("mistral-small-3.2", true)]
    [InlineData("qwen3-14b", false)]
    [InlineData("phi4", false)]
    [InlineData("gemma3-1b", false)]
    public void Large_models(string key, bool large) => Assert.Equal(large, ModelCatalog.Find(key)!.Large);

    [Fact]
    public void Capabilities()
    {
        Assert.True(ModelCatalog.Find("gemma3-12b")!.Vision);
        Assert.True(ModelCatalog.Find("mistral-small-3.2")!.Vision);
        Assert.Equal(ThinkingSupport.Always, ModelCatalog.Find("deepseek-r1-1.5b")!.Thinking);
        Assert.Equal(ThinkingSupport.Optional, ModelCatalog.Find("qwen3-8b")!.Thinking);
        Assert.True(ModelCatalog.Find("smollm2-135m")!.ChatOnly);
        Assert.True(ModelCatalog.Find("deepseek-r1-1.5b")!.ChatOnly); // repeated the source block back in the harness
        Assert.Equal(ToolCalling.Good, ModelCatalog.Find("llama3.2-1b")!.Tools);
        Assert.Equal(ToolCalling.None, ModelCatalog.Find("smollm3-3b")!.Tools);
        // Measured with tools/AIHarness (AI_MODELS=catalog): function calls parsed by llama-server, or not.
        Assert.Equal(ToolCalling.Good, ModelCatalog.Find("qwen2.5-1.5b")!.Tools);
        Assert.Equal(ToolCalling.Good, ModelCatalog.Find("granite4-micro")!.Tools);
        Assert.Equal(ToolCalling.None, ModelCatalog.Find("phi4-mini")!.Tools);
        Assert.Equal(ToolCalling.None, ModelCatalog.Find("smollm2-1.7b")!.Tools);
    }

    [Fact]
    public void Recommendations_follow_the_PCs_memory()
    {
        // 4 GB: only tiny ones; 8 GB: up to ~4B; 16 GB: 4–8B; 32 GB without a graphics card: still up to 8B (CPU speed);
        // 32 GB with an 8 GB card: 12–14B too.
        Assert.All(ModelCatalog.Recommended(4 * GB), m => Assert.True(m.RamBytes <= 1_600_000_000));
        Assert.Contains(ModelCatalog.Recommended(4 * GB), m => m.Key == "gemma3-1b");
        var eight = ModelCatalog.Recommended(8 * GB - 200_000_000).Select(m => m.Key).ToList();
        Assert.Contains("qwen3-4b-instruct", eight);
        Assert.Contains("gemma3-1b", eight);
        Assert.DoesNotContain("qwen3-8b", eight);
        var sixteen = ModelCatalog.Recommended(16 * GB - 300_000_000).Select(m => m.Key).ToList();
        Assert.Contains("qwen3-8b", sixteen);
        Assert.Contains("llama3.1-8b", sixteen);
        Assert.DoesNotContain("gemma3-1b", sixteen); // much smaller than the PC could run
        Assert.DoesNotContain("qwen3-14b", sixteen);
        Assert.DoesNotContain("qwen3-14b", ModelCatalog.Recommended(32 * GB).Select(m => m.Key));
        var gpu = ModelCatalog.Recommended(32 * GB, vram: 8 * GB).Select(m => m.Key).ToList();
        Assert.Contains("qwen3-14b", gpu);
        Assert.DoesNotContain(ModelCatalog.All.Where(m => m.ChatOnly), m => ModelCatalog.IsRecommended(m, 4 * GB));
        // Recommended ones always fit the machine (memory check of the picker).
        foreach (var ram in new[] { 4L, 8, 16, 32, 64 })
            Assert.All(ModelCatalog.Recommended(ram * GB), m => Assert.True(m.RamBytes < ram * GB - GB));
    }

    [Fact]
    public void Memory_estimate_rounds_up_and_grows_with_size()
    {
        Assert.Equal(0, ModelCatalog.RamFor(1_000_000_000, 1) % 50_000_000);
        Assert.True(ModelCatalog.RamFor(5_000_000_000, 8) > 5_000_000_000 + 900_000_000);
        Assert.True(ModelCatalog.Find("qwen3-30b-a3b-instruct")!.RamBytes > 19_000_000_000);
    }
}

public class ModelListFilterTests
{
    const long GB = 1L << 30;

    [Fact]
    public void DefaultListHidesLargeChatOnlyAndLimited()
    {
        foreach (var m in ModelCatalog.All)
        {
            var kinds = ModelCatalog.HiddenKinds(m, 16 * GB);
            bool limited = m.Tools == ToolCalling.None && !m.ChatOnly && !ModelCatalog.IsRecommended(m, 16 * GB);
            Assert.Equal(m.Large, kinds.HasFlag(ModelListKinds.Large));
            Assert.Equal(m.ChatOnly, kinds.HasFlag(ModelListKinds.ChatOnly));
            Assert.Equal(limited, kinds.HasFlag(ModelListKinds.Limited));
            // Default view: only models with no reason to hide.
            Assert.Equal(kinds == ModelListKinds.None, ModelCatalog.ShownInList(m, ModelListKinds.None, 16 * GB));
            // "Show all" shows everything.
            Assert.True(ModelCatalog.ShownInList(m, ModelListKinds.All, 16 * GB));
        }
        Assert.Contains(ModelCatalog.All, m => ModelCatalog.HiddenKinds(m, 16 * GB).HasFlag(ModelListKinds.Limited));
        Assert.Contains(ModelCatalog.All, m => ModelCatalog.HiddenKinds(m, 16 * GB) == ModelListKinds.None);
    }

    [Fact]
    public void EachToggleRevealsOnlyItsKind()
    {
        var chat = ModelCatalog.All.First(m => m.ChatOnly && !m.Large);
        var big = ModelCatalog.All.First(m => m.Large && !m.ChatOnly && m.Tools != ToolCalling.None);
        var limited = ModelCatalog.All.First(m => ModelCatalog.HiddenKinds(m, 16 * GB) == ModelListKinds.Limited);
        Assert.False(ModelCatalog.ShownInList(chat, ModelListKinds.Large, 16 * GB));
        Assert.True(ModelCatalog.ShownInList(chat, ModelListKinds.ChatOnly, 16 * GB));
        Assert.False(ModelCatalog.ShownInList(big, ModelListKinds.ChatOnly | ModelListKinds.Limited, 16 * GB));
        Assert.True(ModelCatalog.ShownInList(big, ModelListKinds.Large, 16 * GB));
        Assert.False(ModelCatalog.ShownInList(limited, ModelListKinds.Large | ModelListKinds.ChatOnly, 16 * GB));
        Assert.True(ModelCatalog.ShownInList(limited, ModelListKinds.Limited, 16 * GB));
    }

    [Fact]
    public void DownloadedOrInUseModelsAreAlwaysListed()
    {
        var chat = ModelCatalog.All.First(m => m.ChatOnly);
        Assert.False(ModelCatalog.ShownInList(chat, ModelListKinds.None, 16 * GB));
        Assert.True(ModelCatalog.ShownInList(chat, ModelListKinds.None, 16 * GB, installedOrInUse: true));
    }

    [Fact]
    public void ARecommendedPickWithoutToolsIsNotHiddenAsLimited()
    {
        // Phi-4 Mini is a tested pick for small PCs even without tool calling: where it's recommended, it isn't hidden.
        var phi = ModelCatalog.Find("phi4-mini")!;
        foreach (var ram in new long[] { 4, 6, 8, 12, 16, 32 })
            if (ModelCatalog.IsRecommended(phi, ram * GB))
                Assert.False(ModelCatalog.HiddenKinds(phi, ram * GB).HasFlag(ModelListKinds.Limited));
    }
}
