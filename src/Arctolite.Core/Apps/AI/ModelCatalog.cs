namespace Arctolite.Core.Apps.AI;

/// <summary>
/// The models Arctolite AI offers, each pinned by size and SHA-256 (from the Hugging Face API, checked 2026-12-05).
/// Every one is an instruction-tuned chat model that llama.cpp b13002 runs with the chat template inside its GGUF
/// (llama-server --jinja). Sizes in RAM are what llama.cpp uses with the default 4K context (weights + working memory),
/// rounded up — the picker warns when a PC has less. Models are downloaded by the user from the repos below (ggml-org,
/// the makers' own repos, bartowski, unsloth); nothing is bundled.
/// </summary>
public static class ModelCatalog
{
    // ───────── licences (name, link) ─────────
    const string Gemma = "Gemma Terms of Use";
    const string Apache = "Apache 2.0";
    const string QwenLicense = "https://www.apache.org/licenses/LICENSE-2.0";
    static readonly (string, string) GemmaTerms = (Gemma, AIDownloads.GemmaTermsUrl);
    static readonly (string, string) Apache2 = (Apache, QwenLicense);
    static readonly (string, string) Mit = ("MIT", "https://opensource.org/license/mit");
    static readonly (string, string) Llama32 = ("Llama 3.2 Community License", "https://www.llama.com/llama3_2/license/");
    static readonly (string, string) Llama31 = ("Llama 3.1 Community License", "https://www.llama.com/llama3_1/license/");
    static readonly (string, string) QwenResearch = ("Qwen Research License (non-commercial)", "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct/blob/main/LICENSE");
    static readonly (string, string) Falcon = ("TII Falcon License 2.0", "https://falconllm.tii.ae/falcon-terms-and-conditions.html");
    static readonly (string, string) Exaone35 = ("EXAONE AI Model License (non-commercial)", "https://huggingface.co/LGAI-EXAONE/EXAONE-3.5-2.4B-Instruct/blob/main/LICENSE");
    static readonly (string, string) Exaone40 = ("EXAONE AI Model License (non-commercial)", "https://huggingface.co/LGAI-EXAONE/EXAONE-4.0-1.2B/blob/main/LICENSE");

    static AIAsset M(string repo, string file, long size, string sha) =>
        new(file, $"https://huggingface.co/{repo}/resolve/main/{file}", size, sha, "models");

    /// <summary>A file stored under another local name (several repos call their vision part mmproj-model-f16.gguf).</summary>
    static AIAsset M(string repo, string file, string localName, long size, string sha) =>
        new(localName, $"https://huggingface.co/{repo}/resolve/main/{file}", size, sha, "models");

    /// <summary>Gemma 3 4B's vision part.</summary>
    static readonly AIAsset Gemma4Projector = new("gemma-3-4b-it-mmproj-f16.gguf",
        "https://huggingface.co/ggml-org/gemma-3-4b-it-GGUF/resolve/main/mmproj-model-f16.gguf",
        851_251_104, "8c0fb064b019a6972856aaae2c7e4792858af3ca4561be2dbf649123ba6c40cb", "models");

    /// <summary>
    /// Memory at 4K context: the weights, the KV cache and llama.cpp's working buffers. Calibrated on the measured
    /// models (Gemma 3 1B 1.4 GB, Qwen3 1.7B 1.9 GB, Qwen3 4B 3.2 GB); bigger models have bigger caches.
    /// </summary>
    public static long RamFor(long fileBytes, double paramsB)
    {
        long extra = paramsB switch { < 2 => 150_000_000, < 5 => 300_000_000, < 10 => 550_000_000, < 16 => 900_000_000, _ => 1_300_000_000 };
        long need = fileBytes + 450_000_000 + extra;
        return (need + 49_999_999) / 50_000_000 * 50_000_000; // round up to 50 MB
    }

    static AIModelInfo New(string key, string name, string family, double paramsB, string blurb, AIAsset file, AIAsset? projector,
        ThinkingSupport thinking, (string Name, string Url) licence, int context, ToolCalling tools, bool pick = false, bool chatOnly = false, long ram = 0) =>
        new(key, name, blurb, file, projector, ram > 0 ? ram : RamFor(file.Size, paramsB), thinking, licence.Name, licence.Url, context)
        {
            Family = family, ParamsB = paramsB, Tools = tools, Pick = pick, ChatOnly = chatOnly,
        };

    static readonly IReadOnlyList<AIModelInfo> BuiltIn = new AIModelInfo[]
    {
        // ───────── the original five (keys and files unchanged) ─────────
        New("gemma3-1b", "Gemma 3 1B", "Gemma", 1, "Fastest and smallest. Good for quick questions with web search; often wrong on its own.",
            AIDownloads.Model, null, ThinkingSupport.None, GemmaTerms, 32768, ToolCalling.Basic, pick: true, ram: 1_400_000_000),
        New("gemma3-4b", "Gemma 3 4B", "Gemma", 4, "Much better answers, and it can look at pictures. About 3× slower than 1B.",
            M("ggml-org/gemma-3-4b-it-GGUF", "gemma-3-4b-it-Q4_K_M.gguf", 2_489_757_856, "882e8d2db44dc554fb0ea5077cb7e4bc49e7342a1f0da57901c0802ea21a0863"),
            Gemma4Projector, ThinkingSupport.None, GemmaTerms, 131072, ToolCalling.Basic, pick: true, ram: 3_300_000_000),
        New("qwen3-4b-instruct", "Qwen3 4B Instruct", "Qwen", 4, "The best writer and fact-checker here; strong at maths and code. Answers straight away.",
            M("unsloth/Qwen3-4B-Instruct-2507-GGUF", "Qwen3-4B-Instruct-2507-Q4_K_M.gguf", 2_497_281_120, "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597"),
            null, ThinkingSupport.None, Apache2, 262144, ToolCalling.Good, pick: true, ram: 3_200_000_000),
        New("qwen3-4b-thinking", "Qwen3 4B Thinking", "Qwen", 4, "Thinks step by step before answering: best for puzzles, maths and planning. Slowest.",
            M("unsloth/Qwen3-4B-Thinking-2507-GGUF", "Qwen3-4B-Thinking-2507-Q4_K_M.gguf", 2_497_281_152, "ddd52e18200baab281c5c46f70d544ce4d4fe4846eab1608f2fff48a64554212"),
            null, ThinkingSupport.Always, Apache2, 262144, ToolCalling.Good, ram: 3_200_000_000),
        New("qwen3-1.7b", "Qwen3 1.7B", "Qwen", 1.7, "Small and quick, with thinking you can switch on.",
            M("ggml-org/Qwen3-1.7B-GGUF", "Qwen3-1.7B-Q4_K_M.gguf", 1_282_439_264, "d2387ca2dbfee2ffabce7120d3770dadca0b293052bc2f0e138fdc940d9bc7b5"),
            null, ThinkingSupport.Optional, Apache2, 32768, ToolCalling.Good, pick: true, ram: 1_900_000_000),

        // ───────── tiny (under 1 GB): fast anywhere, but they know little ─────────
        New("smollm2-135m", "SmolLM2 135M", "SmolLM", 0.135, "A toy: answers instantly but often makes things up. For trying things out on very old PCs.",
            M("bartowski/SmolLM2-135M-Instruct-GGUF", "SmolLM2-135M-Instruct-Q8_0.gguf", 144_811_360, "5a1395716f7913741cc51d98581b9b1228d80987a9f7d3664106742eb06bba83"),
            null, ThinkingSupport.None, Apache2, 8192, ToolCalling.None, chatOnly: true),
        New("gemma3-270m", "Gemma 3 270M", "Gemma", 0.27, "Google's tiniest Gemma. Very fast; fine for rewording and short replies, weak at facts.",
            M("ggml-org/gemma-3-270m-it-GGUF", "gemma-3-270m-it-Q8_0.gguf", 291_545_600, "0ef57d2c838458a1952664260dcba38e5bdda37494f3af732f06e4add24068e3"),
            null, ThinkingSupport.None, GemmaTerms, 32768, ToolCalling.None, chatOnly: true),
        New("granite4-350m", "Granite 4.0 350M", "Granite", 0.35, "IBM's smallest Granite: quick and tidy for short tasks, limited knowledge.",
            M("ibm-granite/granite-4.0-350m-GGUF", "granite-4.0-350m-Q8_0.gguf", 378_138_016, "9595dafb4ed15aa02512c8ea26188744192a6f09530eae0a2747bd3ada96cd36"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Basic, chatOnly: true),
        New("smollm2-360m", "SmolLM2 360M", "SmolLM", 0.36, "Tiny and fast; a little better than 135M. Simple chat only.",
            M("bartowski/SmolLM2-360M-Instruct-GGUF", "SmolLM2-360M-Instruct-Q8_0.gguf", 386_405_280, "c004ac34cce45e03e4452bca472535bc371fcb0d07ae560bba2c57ce4a284b7b"),
            null, ThinkingSupport.None, Apache2, 8192, ToolCalling.None, chatOnly: true),
        New("qwen2.5-0.5b", "Qwen2.5 0.5B Instruct", "Qwen", 0.5, "The smallest model that still follows sources fairly well. Good on slow PCs with web search.",
            M("Qwen/Qwen2.5-0.5B-Instruct-GGUF", "qwen2.5-0.5b-instruct-q8_0.gguf", 675_710_816, "ca59ca7f13d0e15a8cfa77bd17e65d24f6844b554a7b6c12e07a5f89ff76844e"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Basic),
        New("qwen3-0.6b", "Qwen3 0.6B", "Qwen", 0.6, "Tiny Qwen3 with thinking you can switch on. Quick, but often wrong on its own.",
            M("ggml-org/Qwen3-0.6B-GGUF", "Qwen3-0.6B-Q8_0.gguf", 804_753_632, "361cc68159042c36ebff7715dc5a2e4612153e88f3e9c9c234820849d6dc9e1d"),
            null, ThinkingSupport.Optional, Apache2, 32768, ToolCalling.Basic),
        New("llama3.2-1b", "Llama 3.2 1B Instruct", "Llama", 1.2, "Meta's small Llama: quick, friendly, good with web search on low-memory PCs.",
            M("bartowski/Llama-3.2-1B-Instruct-GGUF", "Llama-3.2-1B-Instruct-Q4_K_M.gguf", 807_694_464, "6f85a640a97cf2bf5b8e764087b1e83da0fdb51d7c9fab7d0fece9385611df83"),
            null, ThinkingSupport.None, Llama32, 131072, ToolCalling.Good, pick: true),
        New("exaone4-1.2b", "EXAONE 4.0 1.2B", "EXAONE", 1.2, "LG's small bilingual (English/Korean) model with optional thinking. Non-commercial licence.",
            M("LGAI-EXAONE/EXAONE-4.0-1.2B-GGUF", "EXAONE-4.0-1.2B-Q4_K_M.gguf", 812_437_792, "7b5e753540183ae4d56e6febd9b48cdd944de53386e6faa8f51c8f98cb2b47df"),
            null, ThinkingSupport.Optional, Exaone40, 65536, ToolCalling.Good),
        New("olmo2-1b", "OLMo 2 1B Instruct", "OLMo", 1.5, "Ai2's fully open model (open data and training code). Small and plain-spoken.",
            M("allenai/OLMo-2-0425-1B-Instruct-GGUF", "OLMo-2-0425-1B-Instruct-Q4_K_M.gguf", 935_515_296, "abd8187934a438fbf7cfff0a1de5b9d2793ce913f158794df1951dcba6c93cc6"),
            null, ThinkingSupport.None, Apache2, 4096, ToolCalling.None),

        // ───────── small (1–2 GB): the sweet spot for 4–8 GB laptops ─────────
        New("granite4-1b", "Granite 4.0 1B", "Granite", 1.6, "IBM's compact Granite: dependable, follows instructions and sources well.",
            M("ibm-granite/granite-4.0-1b-GGUF", "granite-4.0-1b-Q4_K_M.gguf", 1_023_645_440, "22ec0f9cc99a90185312de3c882c84e7bd6789bdd050389844380a01a831d7f1"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Good),
        New("smollm2-1.7b", "SmolLM2 1.7B Instruct", "SmolLM", 1.7, "Hugging Face's open small model: quick everyday chat and rewriting.",
            M("HuggingFaceTB/SmolLM2-1.7B-Instruct-GGUF", "smollm2-1.7b-instruct-q4_k_m.gguf", 1_055_609_536, "decd2598bc2c8ed08c19adc3c8fdd461ee19ed5708679d1c54ef54a5a30d4f33"),
            null, ThinkingSupport.None, Apache2, 8192, ToolCalling.None),
        New("falcon3-1b", "Falcon3 1B Instruct", "Falcon", 1.7, "TII's small Falcon. Quick, knows less than Qwen or Llama of the same size.",
            M("tiiuae/Falcon3-1B-Instruct-GGUF", "Falcon3-1B-Instruct-q4_k_m.gguf", 1_057_044_608, "54a4d303f5fb238db640433a61a600e308bfbb40cca2d7b451092e247df46616"),
            null, ThinkingSupport.None, Falcon, 8192, ToolCalling.Basic),
        New("qwen2.5-1.5b", "Qwen2.5 1.5B Instruct", "Qwen", 1.5, "A dependable small all-rounder; good with sources, maths and other languages.",
            M("Qwen/Qwen2.5-1.5B-Instruct-GGUF", "qwen2.5-1.5b-instruct-q4_k_m.gguf", 1_117_320_736, "6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Good),
        New("deepseek-r1-1.5b", "DeepSeek R1 Distill Qwen 1.5B", "DeepSeek", 1.5, "Always reasons step by step first: good at maths for its size, slow to answer; it tends to repeat web results back, so it's best for chat.",
            M("bartowski/DeepSeek-R1-Distill-Qwen-1.5B-GGUF", "DeepSeek-R1-Distill-Qwen-1.5B-Q4_K_M.gguf", 1_117_320_800, "1741e5b2d062b07acf048bf0d2c514dadf2a48f94e2b4aa0cfe069af3838ee2f"),
            null, ThinkingSupport.Always, Mit, 131072, ToolCalling.None, chatOnly: true),
        New("granite3.3-2b", "Granite 3.3 2B Instruct", "Granite", 2.5, "IBM's business-minded model: careful, good at summaries and following documents.",
            M("ibm-granite/granite-3.3-2b-instruct-GGUF", "granite-3.3-2b-instruct-Q4_K_M.gguf", 1_545_303_328, "ac71e9e32c0bea919b409c5918f69ca74339854b0319c5065e4e9fb6d95c4852"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Basic),
        New("exaone3.5-2.4b", "EXAONE 3.5 2.4B Instruct", "EXAONE", 2.4, "LG's bilingual model (English/Korean) with long context. Non-commercial licence.",
            M("LGAI-EXAONE/EXAONE-3.5-2.4B-Instruct-GGUF", "EXAONE-3.5-2.4B-Instruct-Q4_K_M.gguf", 1_644_918_272, "1660a3794acc33437137faab5cb3fb2b2c4191d0a4ec991d4c31a7197cb2cdbf"),
            null, ThinkingSupport.None, Exaone35, 32768, ToolCalling.None),

        // ───────── 3–4B (2–2.5 GB): much better answers on 8 GB PCs ─────────
        New("smollm3-3b", "SmolLM3 3B", "SmolLM", 3, "Hugging Face's best small model: thinking you can switch on, good at tools and long documents.",
            M("ggml-org/SmolLM3-3B-GGUF", "SmolLM3-Q4_K_M.gguf", 1_915_305_312, "8334b850b7bd46238c16b0c550df2138f0889bf433809008cc17a8b05761863e"),
            null, ThinkingSupport.Optional, Apache2, 65536, ToolCalling.None),
        New("qwen2.5-3b", "Qwen2.5 3B Instruct", "Qwen", 3, "A strong 3B all-rounder. Its licence allows research and non-commercial use only.",
            M("bartowski/Qwen2.5-3B-Instruct-GGUF", "Qwen2.5-3B-Instruct-Q4_K_M.gguf", 1_929_903_264, "9c9f56a391a3abbd5b89d0245bf6106081bcc3173119d4229235dd9d23253f94"),
            null, ThinkingSupport.None, QwenResearch, 32768, ToolCalling.Good),
        New("granite4-h-micro", "Granite 4.0 H Micro", "Granite", 3, "IBM's hybrid (Mamba) Granite: stays fast and light on memory with long documents.",
            M("ibm-granite/granite-4.0-h-micro-GGUF", "granite-4.0-h-micro-Q4_K_M.gguf", 1_942_564_512, "bcc78b9b25450101d1ad90d4b9a264e1bac892f534dfb76066f4eec792fdf023"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Good),
        New("falcon3-3b", "Falcon3 3B Instruct", "Falcon", 3, "TII's mid-size Falcon: decent at maths and science.",
            M("tiiuae/Falcon3-3B-Instruct-GGUF", "Falcon3-3B-Instruct-q4_k_m.gguf", 2_005_684_448, "ac9bc2edb58a961f77db11ae89e7f23b610d8b15c2ef603d1e7cb390c50d1aad"),
            null, ThinkingSupport.None, Falcon, 32768, ToolCalling.Basic),
        New("llama3.2-3b", "Llama 3.2 3B Instruct", "Llama", 3.2, "Meta's popular small Llama: natural writing, good with sources and tools.",
            M("bartowski/Llama-3.2-3B-Instruct-GGUF", "Llama-3.2-3B-Instruct-Q4_K_M.gguf", 2_019_377_696, "6c1a2b41161032677be168d354123594c0e6e67d2b9227c84f296ad037c728ff"),
            null, ThinkingSupport.None, Llama32, 131072, ToolCalling.Good, pick: true),
        New("hermes3-3b", "Hermes 3 (Llama 3.2 3B)", "Hermes", 3.2, "Nous Research's tune of Llama 3.2 3B: chattier, more creative, good at role-play and tools.",
            M("NousResearch/Hermes-3-Llama-3.2-3B-GGUF", "Hermes-3-Llama-3.2-3B.Q4_K_M.gguf", 2_019_373_888, "91776fe0f6cd7483d9d5e06162fdd1f8f0262c15ced269791b4d96a655e8a5a2"),
            null, ThinkingSupport.None, Llama32, 131072, ToolCalling.Good),
        New("granite4-micro", "Granite 4.0 Micro", "Granite", 3.4, "IBM's 3B Granite: reliable instructions and tool use, good for work documents.",
            M("ibm-granite/granite-4.0-micro-GGUF", "granite-4.0-micro-Q4_K_M.gguf", 2_099_502_528, "97c417dcc0534b0737c74016fb2af083cb17c3b51eaac621192d23961b7024eb"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Good, pick: true),
        New("ministral3-3b", "Ministral 3 3B Instruct", "Mistral", 3.8, "Mistral's small model: clear writing in many European languages.",
            M("mistralai/Ministral-3-3B-Instruct-2512-GGUF", "Ministral-3-3B-Instruct-2512-Q4_K_M.gguf", 2_147_023_008, "9ed150d4367e68df0ac8e1540f6ddc65b42d0ee26378329d1ecbca60f93fc5f8"),
            null, ThinkingSupport.None, Apache2, 262144, ToolCalling.Good),
        New("phi3.5-mini", "Phi-3.5 Mini Instruct", "Phi", 3.8, "Microsoft's earlier small model: good reasoning and English, long context.",
            M("bartowski/Phi-3.5-mini-instruct-GGUF", "Phi-3.5-mini-instruct-Q4_K_M.gguf", 2_393_232_672, "e4165e3a71af97f1b4820da61079826d8752a2088e313af0c7d346796c38eff5"),
            null, ThinkingSupport.None, Mit, 131072, ToolCalling.None),
        New("phi4-mini", "Phi-4 Mini Instruct", "Phi", 3.8, "Microsoft's small model: strong at maths, logic and code for its size.",
            M("bartowski/microsoft_Phi-4-mini-instruct-GGUF", "microsoft_Phi-4-mini-instruct-Q4_K_M.gguf", 2_491_874_688, "01999f17c39cc3074afae5e9c539bc82d45f2dd7faa3917c66cbef76fce8c0c2"),
            null, ThinkingSupport.None, Mit, 131072, ToolCalling.None, pick: true),

        // ───────── 7–8B (4.5–5 GB): for 16 GB PCs ─────────
        New("granite4-h-tiny", "Granite 4.0 H Tiny", "Granite", 7, "IBM's hybrid mixture-of-experts: 7B of knowledge, about 1B of work per word, so it's quick.",
            M("ibm-granite/granite-4.0-h-tiny-GGUF", "granite-4.0-h-tiny-Q4_K_M.gguf", 4_230_976_352, "5a38b08c441ae1adbafb1d2b8a7167e0d48734d83af68b268cefea1eec553dcd"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Good, pick: true),
        New("mistral-7b-v0.3", "Mistral 7B Instruct v0.3", "Mistral", 7.2, "The classic Mistral 7B: fluent writer, older and weaker at facts than newer 7–8B models.",
            M("bartowski/Mistral-7B-Instruct-v0.3-GGUF", "Mistral-7B-Instruct-v0.3-Q4_K_M.gguf", 4_372_812_000, "1270d22c0fbb3d092fb725d4d96c457b7b687a5f5a715abe1e818da303e562b6"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Basic),
        New("olmo2-7b", "OLMo 2 7B Instruct", "OLMo", 7.3, "Ai2's fully open 7B (open data and training code). Short 4K memory.",
            M("allenai/OLMo-2-1124-7B-Instruct-GGUF", "olmo-2-1124-7B-instruct-Q4_K_M.gguf", 4_472_020_256, "e08112e5f84aab7c05fa6e713c58e5214cd5d8e32ed773ff3354b006eed41b95"),
            null, ThinkingSupport.None, Apache2, 4096, ToolCalling.None),
        New("falcon3-7b", "Falcon3 7B Instruct", "Falcon", 7.5, "TII's 7B Falcon: good at maths and science questions.",
            M("tiiuae/Falcon3-7B-Instruct-GGUF", "Falcon3-7B-Instruct-q4_k_m.gguf", 4_569_726_368, "17bc6e769a4248acd25fd7df934c8fa2c255c85dee88ec10a03d8655a7310cf3"),
            null, ThinkingSupport.None, Falcon, 32768, ToolCalling.Basic),
        New("qwen2.5-7b", "Qwen2.5 7B Instruct", "Qwen", 7.6, "A strong 7B all-rounder: knowledge, maths, code and many languages.",
            M("bartowski/Qwen2.5-7B-Instruct-GGUF", "Qwen2.5-7B-Instruct-Q4_K_M.gguf", 4_683_074_240, "65b8fcd92af6b4fefa935c625d1ac27ea29dcb6ee14589c55a8f115ceaaa1423"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Good),
        New("deepseek-r1-7b", "DeepSeek R1 Distill Qwen 7B", "DeepSeek", 7.6, "Always reasons step by step first: strong at maths and puzzles, slow to answer.",
            M("bartowski/DeepSeek-R1-Distill-Qwen-7B-GGUF", "DeepSeek-R1-Distill-Qwen-7B-Q4_K_M.gguf", 4_683_073_504, "731ece8d06dc7eda6f6572997feb9ee1258db0784827e642909d9b565641937b"),
            null, ThinkingSupport.Always, Mit, 131072, ToolCalling.None),
        New("llama3.1-8b", "Llama 3.1 8B Instruct", "Llama", 8, "Meta's 8B Llama: knowledgeable, natural writing, good with tools.",
            M("bartowski/Meta-Llama-3.1-8B-Instruct-GGUF", "Meta-Llama-3.1-8B-Instruct-Q4_K_M.gguf", 4_920_739_232, "7b064f5842bf9532c91456deda288a1b672397a54fa729aa665952863033557c"),
            null, ThinkingSupport.None, Llama31, 131072, ToolCalling.Good, pick: true),
        New("hermes3-8b", "Hermes 3 (Llama 3.1 8B)", "Hermes", 8, "Nous Research's tune of Llama 3.1 8B: creative, follows system prompts closely.",
            M("NousResearch/Hermes-3-Llama-3.1-8B-GGUF", "Hermes-3-Llama-3.1-8B.Q4_K_M.gguf", 4_920_733_824, "d4403ce5a6e930f4c2509456388c20d633a15ff08dd52ef3b142ff1810ec3553"),
            null, ThinkingSupport.None, Llama31, 131072, ToolCalling.Good),
        New("granite3.3-8b", "Granite 3.3 8B Instruct", "Granite", 8, "IBM's 8B Granite: careful and factual, good with long work documents.",
            M("ibm-granite/granite-3.3-8b-instruct-GGUF", "granite-3.3-8b-instruct-Q4_K_M.gguf", 4_942_873_344, "77bcee066a76dcdd10d0d123c87e32c8ec2c74e31b6ffd87ebee49c9ac215dca"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Basic),
        New("qwen3-8b", "Qwen3 8B", "Qwen", 8.2, "Excellent all-rounder with thinking you can switch on. The best pick for 16 GB PCs.",
            M("Qwen/Qwen3-8B-GGUF", "Qwen3-8B-Q4_K_M.gguf", 5_027_783_488, "d98cdcbd03e17ce47681435b5150e34c1417f50b5c0019dd560e4882c5745785"),
            null, ThinkingSupport.Optional, Apache2, 32768, ToolCalling.Good, pick: true),
        New("deepseek-r1-qwen3-8b", "DeepSeek R1 0528 (Qwen3 8B)", "DeepSeek", 8.2, "DeepSeek's newer reasoning distill: always thinks first; very strong at maths for 8B.",
            M("unsloth/DeepSeek-R1-0528-Qwen3-8B-GGUF", "DeepSeek-R1-0528-Qwen3-8B-Q4_K_M.gguf", 5_027_785_216, "a86349a4180c4e6bb43f874c29c404fa2be3f90b15509bd6d86f697dba724ec1"),
            null, ThinkingSupport.Always, Mit, 131072, ToolCalling.Basic),
        New("ministral3-8b", "Ministral 3 8B Instruct", "Mistral", 8.9, "Mistral's 8B: good writing in many languages, good with tools.",
            M("mistralai/Ministral-3-8B-Instruct-2512-GGUF", "Ministral-3-8B-Instruct-2512-Q4_K_M.gguf", 5_198_911_904, "33e7a72cf5e6e2cfc2f2847075acc013d68bba023e35310cef86b5cf8fdca761"),
            null, ThinkingSupport.None, Apache2, 262144, ToolCalling.Good),

        // ───────── 12–14B (7–9 GB): for 32 GB PCs or ones with a graphics card ─────────
        New("gemma3-12b", "Gemma 3 12B", "Gemma", 12, "Google's mid-size Gemma: very good answers and it can look at pictures. Needs a strong PC.",
            M("ggml-org/gemma-3-12b-it-GGUF", "gemma-3-12b-it-Q4_K_M.gguf", 7_300_574_976, "7bb69bff3f48a7b642355d64a90e481182a7794707b3133890646b1efa778ff5"),
            M("ggml-org/gemma-3-12b-it-GGUF", "mmproj-model-f16.gguf", "gemma-3-12b-it-mmproj-f16.gguf", 854_200_224, "30c02d056410848227001830866e0a269fcc28aaf8ca971bded494003de9f5a5"),
            ThinkingSupport.None, GemmaTerms, 131072, ToolCalling.Basic, pick: true),
        New("ministral3-14b", "Ministral 3 14B Instruct", "Mistral", 14, "Mistral's 14B: strong writing and reasoning, good with tools.",
            M("mistralai/Ministral-3-14B-Instruct-2512-GGUF", "Ministral-3-14B-Instruct-2512-Q4_K_M.gguf", 8_239_593_024, "824e0f3373e69b84f2cae46fdcb9bd1ebc6ab3bfc7acc125d818b7b8178cc613"),
            null, ThinkingSupport.None, Apache2, 262144, ToolCalling.Good),
        New("qwen2.5-14b", "Qwen2.5 14B Instruct", "Qwen", 14.8, "A strong 14B: knowledge, maths, code and many languages.",
            M("bartowski/Qwen2.5-14B-Instruct-GGUF", "Qwen2.5-14B-Instruct-Q4_K_M.gguf", 8_988_110_976, "e47ad95dad6ff848b431053b375adb5d39321290ea2c638682577dafca87c008"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Good),
        New("qwen3-14b", "Qwen3 14B", "Qwen", 14.8, "Qwen3's 14B with thinking you can switch on: excellent answers if your PC can run it.",
            M("ggml-org/Qwen3-14B-GGUF", "Qwen3-14B-Q4_K_M.gguf", 9_001_753_376, "5ff1fe7a07aebc8d090682d01b17cf268a1b4680c6477050ce75a600aecb9efb"),
            null, ThinkingSupport.Optional, Apache2, 32768, ToolCalling.Good, pick: true),
        New("phi4", "Phi-4 (14B)", "Phi", 14.7, "Microsoft's 14B: excellent at maths, science and reasoning; shorter 16K memory.",
            M("microsoft/phi-4-gguf", "phi-4-Q4_K.gguf", 9_053_114_560, "5652b9be0ea4ae2842130d04fe31bc869fcb99a2b7106c53b4e754a343fd688f"),
            null, ThinkingSupport.None, Mit, 16384, ToolCalling.Basic, pick: true),

        // ───────── large (20B+ or over 12 GB): hidden unless "Show large models" is on ─────────
        New("gpt-oss-20b", "gpt-oss 20B", "gpt-oss", 21, "OpenAI's open-weight reasoning model (mixture of experts): thinks first, strong at tools and maths.",
            M("ggml-org/gpt-oss-20b-GGUF", "gpt-oss-20b-MXFP4.gguf", 12_109_566_624, "27cd6c432c7672cb812a92f611cf3ba7bbc35928262bb1e1253ff4ee6ae35901"),
            null, ThinkingSupport.Always, Apache2, 131072, ToolCalling.Good, pick: true),
        New("mistral-small-3.2", "Mistral Small 3.2 24B", "Mistral", 24, "Mistral's 24B: excellent writing and tools, and it can look at pictures. Needs 32 GB+.",
            M("unsloth/Mistral-Small-3.2-24B-Instruct-2506-GGUF", "Mistral-Small-3.2-24B-Instruct-2506-Q4_K_M.gguf", 14_333_922_848, "a3cc56310807ed0d145eaf9f018ccda9ae7ad8edb41ec870aa2454b0d4700b3c"),
            M("unsloth/Mistral-Small-3.2-24B-Instruct-2506-GGUF", "mmproj-F16.gguf", "Mistral-Small-3.2-24B-Instruct-2506-mmproj-F16.gguf", 878_053_568, "d6af684ae9136398eaa0b59ea9e0b0b850bb6ac5084f1e8c5cb8f85251825eaf"),
            ThinkingSupport.None, Apache2, 131072, ToolCalling.Good, pick: true),
        New("gemma3-27b", "Gemma 3 27B", "Gemma", 27, "Google's largest Gemma 3: top-quality answers and pictures. Needs 32 GB+ and patience.",
            M("ggml-org/gemma-3-27b-it-GGUF", "gemma-3-27b-it-Q4_K_M.gguf", 16_546_404_736, "edc9aff4d811a285b9157618130b08688b0768d94ee5355b02dc0cb713012e15"),
            M("ggml-org/gemma-3-27b-it-GGUF", "mmproj-model-f16.gguf", "gemma-3-27b-it-mmproj-f16.gguf", 857_739_168, "54cb61c842fe49ac3c89bc1a614a2778163eb49f3dec2b90ff688b4c0392cb48"),
            ThinkingSupport.None, GemmaTerms, 131072, ToolCalling.Basic, pick: true),
        New("qwen3-30b-a3b-instruct", "Qwen3 30B-A3B Instruct", "Qwen", 30.5, "Mixture of experts: 30B of knowledge but only 3B of work per word, so it's quicker than its size.",
            M("unsloth/Qwen3-30B-A3B-Instruct-2507-GGUF", "Qwen3-30B-A3B-Instruct-2507-Q4_K_M.gguf", 18_556_686_752, "6c997b8af17debdfb01d890214400ccbab00db6acc0ba8da5de1cc906c4774d0"),
            null, ThinkingSupport.None, Apache2, 262144, ToolCalling.Good, pick: true),
        New("qwen3-30b-a3b-thinking", "Qwen3 30B-A3B Thinking", "Qwen", 30.5, "The thinking version of Qwen3 30B-A3B: reasons first; top marks in maths and logic.",
            M("unsloth/Qwen3-30B-A3B-Thinking-2507-GGUF", "Qwen3-30B-A3B-Thinking-2507-Q4_K_M.gguf", 18_556_686_752, "b7380c816fca5a03b746be3d42773fb9a1c4b3bb4b3a1f3d9c2aeb10a720cba6"),
            null, ThinkingSupport.Always, Apache2, 262144, ToolCalling.Good),
        New("granite4-h-small", "Granite 4.0 H Small", "Granite", 32, "IBM's largest Granite 4 (hybrid mixture of experts, 9B active): strong tools and documents.",
            M("ibm-granite/granite-4.0-h-small-GGUF", "granite-4.0-h-small-Q4_K_M.gguf", 19_476_621_984, "23c6019f2e6fa56eb8872ecf8d9d1e4b2ebf3c087fb5275257ea07602d2a38b6"),
            null, ThinkingSupport.None, Apache2, 131072, ToolCalling.Good),
        New("qwen2.5-32b", "Qwen2.5 32B Instruct", "Qwen", 32.8, "Qwen2.5's 32B: very knowledgeable; slow on most PCs.",
            M("bartowski/Qwen2.5-32B-Instruct-GGUF", "Qwen2.5-32B-Instruct-Q4_K_M.gguf", 19_851_336_576, "2e5f6daea180dbc59f65a40641e94d3973b5dbaa32b3c0acf54647fa874e519e"),
            null, ThinkingSupport.None, Apache2, 32768, ToolCalling.Good),
    };

    /// <summary>Every model on offer: the ones above, after any the app adds (<see cref="AIHost.ExtraModels"/>).</summary>
    public static IReadOnlyList<AIModelInfo> All => AIHost.ExtraModels.Count == 0 ? BuiltIn : AIHost.ExtraModels.Concat(BuiltIn).ToList();

    public const string DefaultKey = "gemma3-1b";

    public static AIModelInfo? Find(string? key) => All.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
    public static AIModelInfo Default => (AIHost.DefaultModel is { } k ? Find(k) : null) ?? BuiltIn[0];

    /// <summary>The model suggested for pictures: Gemma 3 4B (null when none can see).</summary>
    public static AIModelInfo? VisionModel => AIHost.ExtraModels.FirstOrDefault(m => m.Vision) ?? Find("gemma3-4b") ?? All.FirstOrDefault(m => m.Vision);

    // ───────── what suits this PC ─────────

    const long GB = 1L << 30;

    /// <summary>
    /// The most memory a recommended model may need on a PC with <paramref name="totalRam"/> (bytes, as Windows reports
    /// it) and <paramref name="vram"/> bytes of dedicated graphics memory (0 = none or unknown). Without a graphics card
    /// the processor does the work, so past ~8B (7 GB) answers get too slow to recommend however much memory there is.
    /// </summary>
    public static long RecommendedCap(long totalRam, long vram = 0)
    {
        if (totalRam <= 0) return 3_500_000_000;
        long cap = totalRam < 6 * GB ? 1_600_000_000 : totalRam < 10 * GB ? 3_500_000_000 : totalRam < 20 * GB ? 7_000_000_000 : totalRam < 40 * GB ? 14_000_000_000 : 26_000_000_000;
        // A graphics card with its own memory runs what fits in it quickly (the rest spills to the processor).
        long gpuCap = vram >= 6 * GB ? Math.Max(7_000_000_000, vram + vram / 2) : 7_000_000_000;
        return Math.Min(cap, gpuCap);
    }

    /// <summary>
    /// Recommended for this PC: one of the well-tested picks whose memory need fits <see cref="RecommendedCap"/> without
    /// being much smaller than the PC could run (a 16 GB PC isn't steered to a 1B model).
    /// </summary>
    public static bool IsRecommended(AIModelInfo m, long totalRam, long vram = 0)
    {
        if (!m.Pick || m.ChatOnly) return false;
        long cap = RecommendedCap(totalRam, vram);
        return m.RamBytes <= cap && m.RamBytes >= cap * 3 / 10;
    }

    /// <summary>The recommended models for this PC, best (biggest) first.</summary>
    public static IReadOnlyList<AIModelInfo> Recommended(long totalRam, long vram = 0) =>
        All.Where(m => IsRecommended(m, totalRam, vram)).OrderByDescending(m => m.RamBytes).ToList();

    /// <summary>
    /// The one colour-coded tag a model gets in the picker on this PC, with the reason shown on its card:
    /// <list type="bullet">
    /// <item>green — "Recommended" (<see cref="IsRecommended"/>), or "Runs well" (fits comfortably but isn't one of the
    /// well-tested picks for this PC, or is much smaller than this PC could run);</item>
    /// <item>yellow — "Might be slow" (bigger than this PC runs comfortably, or takes more than half its memory),
    /// "Chat only" or "Limited" (no tools);</item>
    /// <item>red — "Not recommended" (needs more memory than this PC can spare, or far too big to answer at a usable speed).</item>
    /// </list>
    /// </summary>
    /// <param name="totalRam">Bytes of memory as Windows reports it (0 = unknown).</param>
    /// <param name="vram">Bytes of dedicated graphics memory (0 = none or unknown).</param>
    public static ModelFitness Fitness(AIModelInfo m, long totalRam, long vram = 0)
    {
        long need = m.RamBytes;
        long cap = RecommendedCap(totalRam, vram);
        string needText = Size(need), haveText = Size(totalRam);
        if (totalRam > 0 && need > totalRam - 2 * GB)
            return new(ModelFitLevel.NotRecommended, "Not recommended",
                $"Needs about {needText} of memory and this PC has {haveText}: it may not start, or answer very slowly.");
        if (need > cap && (m.Large || need > cap * 2))
            return new(ModelFitLevel.NotRecommended, "Not recommended",
                $"Too big for this PC: it needs about {needText} of memory" + (vram >= 6 * GB ? "" : " and has no graphics card strong enough to run it quickly") + ", so answers would be very slow.");
        // The well-tested picks for this PC (the "Recommended for this PC" list).
        if (IsRecommended(m, totalRam, vram))
            return new(ModelFitLevel.Recommended, "Recommended", "Fits comfortably and answers at a good speed on this PC.");
        if (need > cap)
            return new(ModelFitLevel.Caution, "Might be slow",
                $"Fits in this PC's memory ({needText} of {haveText}), but it's bigger than this PC runs comfortably: expect slow answers.");
        if (totalRam > 0 && need > totalRam / 2)
            return new(ModelFitLevel.Caution, "Might be slow",
                $"Uses more than half of this PC's memory ({needText} of {haveText}): other apps may slow down while it answers.");
        if (m.ChatOnly)
            return new(ModelFitLevel.Caution, "Chat only",
                "Fast, but too small to use web results and tools well: fine for chat and rewording.");
        if (m.Tools == ToolCalling.None)
            return new(ModelFitLevel.Caution, "Limited",
                "Runs well here, but it can't use Arctolite AI's tools (weather, maths, your apps…).");
        return new(ModelFitLevel.Recommended, "Runs well",
            need < cap * 3 / 10 ? "Fast on this PC; a bigger model would give better answers here." : "Fits comfortably in this PC's memory.");
    }

    /// <summary>
    /// Why the model picker's "All models" list hides a model by default: <see cref="ModelListKinds.Large"/> (20B+ or over
    /// 12 GB), <see cref="ModelListKinds.ChatOnly"/> (too small for web results and tools) or
    /// <see cref="ModelListKinds.Limited"/> (can't call Arctolite AI's tools at all, and isn't one of this PC's
    /// recommended picks). <see cref="ModelListKinds.None"/>: always listed.
    /// </summary>
    public static ModelListKinds HiddenKinds(AIModelInfo m, long totalRam, long vram = 0)
    {
        var k = ModelListKinds.None;
        if (m.Large) k |= ModelListKinds.Large;
        if (m.ChatOnly) k |= ModelListKinds.ChatOnly;
        else if (m.Tools == ToolCalling.None && !IsRecommended(m, totalRam, vram)) k |= ModelListKinds.Limited;
        return k;
    }

    /// <summary>
    /// The model is listed: every reason it would be hidden is switched on in <paramref name="show"/>, or it's
    /// downloaded or in use (those are always listed, so you can find and remove them).
    /// </summary>
    public static bool ShownInList(AIModelInfo m, ModelListKinds show, long totalRam, long vram = 0, bool installedOrInUse = false) =>
        installedOrInUse || (HiddenKinds(m, totalRam, vram) & ~show) == ModelListKinds.None;

    static string Size(long bytes) =>
        bytes >= GB ? (bytes / (double)GB).ToString(bytes >= 10 * GB ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + " GB"
            : (bytes / (double)(1 << 20)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
}

/// <summary>The kinds of model the picker hides unless asked (see <see cref="ModelCatalog.HiddenKinds"/>).</summary>
[Flags]
public enum ModelListKinds { None = 0, Large = 1, ChatOnly = 2, Limited = 4, All = Large | ChatOnly | Limited }

/// <summary>Green, yellow or red in the model picker (see <see cref="ModelCatalog.Fitness"/>).</summary>
public enum ModelFitLevel { Recommended, Caution, NotRecommended }

/// <summary>A model's tag for this PC: its colour, its label ("Recommended", "Might be slow"…) and why.</summary>
public sealed record ModelFitness(ModelFitLevel Level, string Label, string Reason);
