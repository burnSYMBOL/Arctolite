using System.Globalization;
using System.Text;

namespace Arctolite.Core.Speech;

// NO UI here: compiled into the tests. Shared by Arctolite AI, Bible and Translate.

/// <summary>
/// A downloadable natural (neural) voice for Piper, pinned by size and SHA-256. <see cref="Locale"/> is Piper's
/// "en_US"; <see cref="Commercial"/> is false when the voice (or the voice it was fine-tuned from) may only be used
/// privately or for research, as its model card states. <see cref="Speakers"/> &gt; 1 is a multi-speaker model (Piper
/// reads with its first speaker).
/// </summary>
public sealed record NaturalVoice(string Key, string Name, string Locale, string Accent, string Gender, string Quality,
    string License, bool Commercial, long OnnxSize, string OnnxSha, long JsonSize, string JsonSha, string Path, int Speakers = 1)
{
    /// <summary>"en" for "en_US".</summary>
    public string Language => Locale.Split('_')[0];
    /// <summary>"en-US", as Windows writes it.</summary>
    public string Tag => Locale.Replace('_', '-');
    public long Size => OnnxSize + JsonSize;
    public bool High => Quality == "high";
    /// <summary>"Lessac · US English, female · high quality".</summary>
    public string Describe() => $"{Accent}{(Gender is "female" or "male" ? ", " + Gender : Gender == "mixed" ? ", several speakers" : "")}{(High ? " · high quality" : "")}";
}

/// <summary>
/// The natural voices Arctolite offers: Piper voices from rhasspy/piper-voices on Hugging Face, pinned to the
/// revision of 2026-10-30 (<see cref="Revision"/>), before voices were retrained for Piper 1.5. Piper
/// 2023.11.14-2 (the engine Arctolite downloads) can't read a voice whose phoneme map has multi-character phonemes
/// ("Phonemes must be one codepoint"), nor the "pinyin", "japanese", "hebrew" and "text" phonemizers, so these were
/// left out after reading each voice's .onnx.json at that revision: it_IT-serena (retrained), zh_CN-chaowen and
/// xiao_ya (pinyin), ja_JP-hi_fi_captain, ko_KR-kss, he_IL-saspeech and uk_UA-ukrainian_tts. Every voice here uses
/// eSpeak phonemes with one code point per phoneme. Sizes and SHA-256s are Hugging Face's LFS records (the .onnx) and
/// hashes of the files themselves (the .onnx.json); every URL, sample included, was checked to answer 200.
/// </summary>
public static class VoiceCatalog
{
    public const string Revision = "b4e358ffcb232591bf73a540e70f7de528e4174a";
    public const string Base = "https://huggingface.co/rhasspy/piper-voices/resolve/" + Revision + "/";

    public static IReadOnlyList<NaturalVoice> All { get; } = new NaturalVoice[]
    {
        new("en_US-ljspeech-medium", "Linda", "en_US", "US English", "female", "medium", "Public domain (LibriVox / LJ Speech recordings)", true,
            63_531_379, "6f52a751e2349abe7a76735eb09dc1875298c77ea2342ffd2fef79ff81b87f22", 4_972, "141d612cc0a95ed7efc1ca936b845c2364967f2e9217c5dbfcf69fc4d6c65860", "en/en_US/ljspeech/medium/", 1),
        new("en_US-ljspeech-high", "Linda", "en_US", "US English", "female", "high", "Public domain (LibriVox / LJ Speech recordings)", true,
            114_199_011, "5d4f08ba6a2a48c44592eed3ce56bf85e9de3dd4e20df90541ae68a8310c029a", 4_970, "7e1f4634af596d83cca997fb7a931ba80b70f8a316a2655ee69c55365e0ace14", "en/en_US/ljspeech/high/", 1),
        new("en_US-kristin-medium", "Kristin", "en_US", "US English", "female", "medium", "Public domain (LibriVox / LJ Speech recordings)", true,
            63_531_379, "5849957f929cbf720c258f8458692d6103fff2f0e3d3b19c8259474bb06a18d4", 4_968, "5681426d4aead22195de70531eeeeddb46493cfaffc5764b2ea3db73428b651c", "en/en_US/kristin/medium/", 1),
        new("en_US-norman-medium", "Norman", "en_US", "US English", "male", "medium", "Public domain (LibriVox / LJ Speech recordings)", true,
            63_531_379, "b9739443232a80a59c7d18810dd856899bf16a7964725f5ab81ea49b1351cb71", 4_968, "6c2db7f558a4a8deb9fe822583c1c5105f6c4e834dd0f9de8ad17a888ee9fe1d", "en/en_US/norman/medium/", 1),
        new("en_US-john-medium", "John", "en_US", "US English", "male", "medium", "Public domain (LibriVox / LJ Speech recordings)", true,
            63_531_379, "789c6c875726e627ddee93d51d8727859abe9c091c3d141591f4b83c2072e988", 4_965, "af60f177b6b550f3d7a302720c0fb89e7f94a82b5dca464775ef63b1c69ba09a", "en/en_US/john/medium/", 1),
        new("en_US-bryce-medium", "Bryce", "en_US", "US English", "male", "medium", "Public domain", true,
            63_531_379, "dc9caa6c313199ffb5ac698b6e542fa6cba388aeaf2731e25262e33b9810aef1", 4_966, "7ceb1bc4af6d4e41b6d1edbb86c67e91e01eaa71f66db4cd0ae92ac704d415be", "en/en_US/bryce/medium/", 1),
        new("en_US-lessac-medium", "Lessac", "en_US", "US English", "female", "medium", "Research use only (Blizzard 2013 Lessac licence)", false,
            63_201_294, "5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f", 4_885, "efe19c417bed055f2d69908248c6ba650fa135bc868b0e6abb3da181dab690a0", "en/en_US/lessac/medium/", 1),
        new("en_US-lessac-high", "Lessac", "en_US", "US English", "female", "high", "Research use only (Blizzard 2013 Lessac licence)", false,
            113_895_201, "4cabf7c3a638017137f34a1516522032d4fe3f38228a843cc9b764ddcbcd9e09", 4_883, "db42b97d9859f257bc1561b8ed980e7fb2398402050a74ddd6cbec931a92412f", "en/en_US/lessac/high/", 1),
        new("en_US-amy-medium", "Amy", "en_US", "US English", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings see the dataset", false,
            63_201_294, "b3a6e47b57b8c7fbe6a0ce2518161a50f59a9cdd8a50835c02cb02bdd6206c18", 4_882, "95a23eb4d42909d38df73bb9ac7f45f597dbfcde2d1bf9526fdeaf5466977d77", "en/en_US/amy/medium/", 1),
        new("en_US-ryan-medium", "Ryan", "en_US", "US English", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-NC-SA 4.0", false,
            63_201_294, "abf4c274862564ed647ba0d2c47f8ee7c9b717d27bdad9219100eb310db4047a", 4_883, "44034c056cb15681b2ad494307c7f3f2e4499d1253c700c711fa0a4607ffe78d", "en/en_US/ryan/medium/", 1),
        new("en_US-ryan-high", "Ryan", "en_US", "US English", "male", "high", "Non-commercial (CC BY-NC-SA 4.0)", false,
            120_786_792, "b3990d7606e183ec8dbfba70a4607074f162de1a0c412e0180d1ff60bb154eca", 4_166, "c6d3b98f08315cb4bebf0d49d50fc4ff491b503c64b940cd3d5ca28543b48011", "en/en_US/ryan/high/", 1),
        new("en_US-joe-medium", "Joe", "en_US", "US English", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "58afce0321b8d9c46d7cdf9c16500cc55a793b4220212dba6b70fb788b3baf06", 4_794, "3d6d5410b3795cb1950595247ef8f06190719e6fdbfa3a2356d8ec368e1aad33", "en/en_US/joe/medium/", 1),
        new("en_US-hfc_female-medium", "Hi-Fi Captain", "en_US", "US English", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-NC-SA 4.0", false,
            63_201_294, "914c473788fc1fa8b63ace1cdcdb44588f4ae523d3ab37df1536616835a140b7", 5_033, "03f1fa0622b80463283592d97aca9f6e89aec345a5c56b7257723e0093c58b6c", "en/en_US/hfc_female/medium/", 1),
        new("en_US-hfc_male-medium", "Hi-Fi Captain", "en_US", "US English", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-NC-SA 4.0", false,
            63_201_294, "d11e403a02bdf5a670c877b3dc56e0e1c8cece6fb30289586314dffdc0a78cb0", 5_033, "f66847424aed0bf99ecbb5d7cfde47c0a906f426a0daf7c46f305e7d21afd886", "en/en_US/hfc_male/medium/", 1),
        new("en_US-libritts_r-medium", "LibriTTS-R", "en_US", "US English", "mixed", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY 4.0", false,
            78_580_914, "10bb85e071d616fcf4071f369f1799d0491492ab3c5d552ec19fb548fac13195", 20_123, "b471dc60d2d8335e819c393d196d6fbf792817f40051257b269878505bc9afb3", "en/en_US/libritts_r/medium/", 904),
        new("en_GB-cori-medium", "Cori", "en_GB", "British English", "female", "medium", "Public domain (LibriVox / LJ Speech recordings)", true,
            63_531_379, "1899f98e5fb8310154f3c2973f4b8a929ba7245e722b3d3a85680b833d95f10d", 4_966, "e262c16d7f192f69d4edd6b4ef8a5915379e67495fcc402f1ab15eeb33da3d36", "en/en_GB/cori/medium/", 1),
        new("en_GB-cori-high", "Cori", "en_GB", "British English", "female", "high", "Public domain (LibriVox / LJ Speech recordings)", true,
            114_219_352, "470b4dd634c98f8a4850d7626ffc3dfc90774628eeef6605a6dd8f88f30a5903", 4_963, "9e7fb5b5671612c22f3c81cbe46c1ae87b031a4632bcb509e499dad6f1e2adec", "en/en_GB/cori/high/", 1),
        new("en_GB-alba-medium", "Alba", "en_GB", "British English", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY 4.0", false,
            63_201_294, "401369c4a81d09fdd86c32c5c864440811dbdcc66466cde2d64f7133a66ad03b", 4_888, "aa965a2f02ecced632c2694e1fc72bbff6d65f265fab567ca945918c73dd89f4", "en/en_GB/alba/medium/", 1),
        new("en_GB-northern_english_male-medium", "Northern English", "en_GB", "British English", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-SA 4.0", false,
            63_201_294, "57a219ae8e638873db7d18893304be5069c42868f392bb95c3ff17f0690d0689", 4_847, "69557ed3d974463453e9b0c09dd99a7ed0e52b8b87b64b357dbeeb2540a97d47", "en/en_GB/northern_english_male/medium/", 1),
        new("en_GB-jenny_dioco-medium", "Jenny", "en_GB", "British English", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings see the dataset", false,
            63_201_294, "469c630d209e139dd392a66bf4abde4ab86390a0269c1e47b4e5d7ce81526b01", 4_895, "a9a7a93a317c9a3cb6563e37eb057df9ef09c06188a8a4341b0fcb58cba54dd4", "en/en_GB/jenny_dioco/medium/", 1),
        new("es_ES-davefx-medium", "Dave", "es_ES", "Spanish (Spain)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "6658b03b1a6c316ee4c265a9896abc1393353c2d9e1bca7d66c2c442e222a917", 4_817, "0e0dda87c732f6f38771ff274a6380d9252f327dca77aa2963d5fbdf9ec54842", "es/es_ES/davefx/medium/", 1),
        new("es_ES-sharvard-medium", "Sharvard", "es_ES", "Spanish (Spain)", "mixed", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY 3.0", false,
            76_733_615, "40febfb1679c69a4505ff311dc136e121e3419a13a290ef264fdf43ddedd0fb1", 4_903, "7438c9b699c72b0c3388dae1b68d3f364dc66a2150fe554a1c11f03372957b2c", "es/es_ES/sharvard/medium/", 2),
        new("es_MX-ald-medium", "Ald", "es_MX", "Spanish (Mexico)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings Unlicense", false,
            63_201_294, "019b3803293c93e34a206dd2e53a3889209a514e786fd7144f7b70196c579b63", 4_878, "5a71498158e04afc8099bfd019c7e87c68eb9d042505a2b1a87e5c1ac2b1a61d", "es/es_MX/ald/medium/", 1),
        new("es_MX-claude-high", "Claude", "es_MX", "Spanish (Mexico)", "", "high", "Apache 2.0 (per its model card)", false,
            63_122_309, "3ef40a71ea63852cd8ab7e6fa7d2ecdcfa67a0b47c9c48e3f10e02ee02083ea0", 4_963, "1afc81f703c0e4cb3b4d7c0dca096b8b54a98806807f0170cf5eb5557723c12d", "es/es_MX/claude/high/", 1),
        new("es_AR-daniela-high", "Daniela", "es_AR", "Spanish (Argentina)", "female", "high", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-SA 4.0", false,
            114_199_011, "7ceb1fc0dab349418c5b54a639ae9ee595212d7c9ea422220d8419163d5cc985", 7_248, "aedbf69647e1d754c62ecf8e0366ca5f16af3e768e3c6b5329af6eb6bde3852b", "es/es_AR/daniela/high/", 1),
        new("fr_FR-siwis-medium", "Siwis", "fr_FR", "French", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY 4.0", false,
            63_201_294, "641d1ab097da2b81128c076810edb052b385decc8be3381814802a64a73baf99", 4_875, "39479916c2db192b5ac9764daddd0c744d83e023ad890c6976c0633ae4df8959", "fr/fr_FR/siwis/medium/", 1),
        new("fr_FR-tom-medium", "Tom", "fr_FR", "French", "male", "medium", "AGPLv3", false,
            63_511_038, "bf65074ccdeeeeaa832e75edb1c0a513c01c9a972bdf085ff8a6e71ea234fd41", 4_959, "2f7f885ad5a0aad802e3cc24e4f57239febdcb142b4876de5d238094674361cc", "fr/fr_FR/tom/medium/", 1),
        new("fr_FR-upmc-medium", "UPMC", "fr_FR", "French", "mixed", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-SA 4.0", false,
            76_733_615, "9abb3800c199148897a9ed64e100d224f3de83579f100044174ad19418f1786f", 4_996, "e8636ec15dfd5d72db37a02cb5320a20f2b8d339f2a0e4337da64c58a33a5868", "fr/fr_FR/upmc/medium/", 2),
        new("de_DE-thorsten-medium", "Thorsten", "de_DE", "German", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "7e64762d8e5118bb578f2eea6207e1a35a8e0c30595010b666f983fc87bb7819", 4_819, "974adee790533adb273a1ac88f49027d2a1b8f0f2cf4905954a4791e79264e85", "de/de_DE/thorsten/medium/", 1),
        new("de_DE-thorsten-high", "Thorsten", "de_DE", "German", "male", "high", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            113_895_201, "9df1c43c61149ef9b39e618e2b861fbe41e1fcea9390b2dac62e8761573ea4f1", 4_875, "6de734444e4c3f9e33b7ebe2746dbc19b71e85f613e79c65acf623200b99a76a", "de/de_DE/thorsten/high/", 1),
        new("it_IT-paola-medium", "Paola", "it_IT", "Italian", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings see the dataset", false,
            63_511_038, "6fc918b5a0ea6137382833dddfa567bffbe6a5060c02043c87192ee59c04210c", 7_099, "aea19c0a7fce29fbc359b93f10e7902854401e4c95ae2ea328ae516b15d296cf", "it/it_IT/paola/medium/", 1),
        new("pt_BR-faber-medium", "Faber", "pt_BR", "Portuguese (Brazil)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "858555e3a064209c57088fe6bd70c4c3dc54d03eaa00c45d5ecaf43a33f95aa7", 4_855, "7e694de195ae3fc36dd732c445eb04fb49b649854893cb5506b978f0d50a1d6f", "pt/pt_BR/faber/medium/", 1),
        new("pt_BR-cadu-medium", "Cadu", "pt_BR", "Portuguese (Brazil)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            62_950_044, "765f0809a6ea9035d4a6d0d008dbf8876e68b2dd32029312672fa8f405bdb535", 5_040, "5fe03aa3d4901880554905b12075713cd552598c8a350455a1ec73f8b4e6be19", "pt/pt_BR/cadu/medium/", 1),
        new("pt_BR-jeff-medium", "Jeff", "pt_BR", "Portuguese (Brazil)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            62_950_044, "3a6f4c46355813c2b7bbc4d16b6d13d60ed72074b952a393baace82a7d0c94b5", 5_041, "7bf8145b572b36806f5ce0f1d3322b6711975bc7d0473e8d36fced4a9ec0030d", "pt/pt_BR/jeff/medium/", 1),
        new("pt_PT-tugão-medium", "Tugão", "pt_PT", "Portuguese (Portugal)", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "223a7aaca69a155c61897e8ada7c3b13bc306e16c72dbb9c2fed733e2b0927d4", 5_026, "fe0918dfc0f1a89264a6eea4afe8e95d8e9fed3cc6c81b5c2f87fcb2b50c7320", "pt/pt_PT/tugão/medium/", 1),
        new("nl_NL-pim-medium", "Pim", "nl_NL", "Dutch", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_516_050, "403e58c3675c394f505c2428117bf34cc56e9542dcf6eadbdd3a84706c12e048", 5_037, "08b58456ca00cf77123826b1712758f99d5fd19ddfb7ec7da8e1a715b047f642", "nl/nl_NL/pim/medium/", 1),
        new("nl_NL-ronnie-medium", "Ronnie", "nl_NL", "Dutch", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            62_950_044, "ac9aba346d2088ed1ddea646a843ef97dc8e1514cc75e969c90a0c843bb5cbf5", 5_040, "4329a4deb198d119b7f7364173e388afb8efec9eca10e849f9394aa1a92bb7bc", "nl/nl_NL/ronnie/medium/", 1),
        new("nl_BE-nathalie-medium", "Nathalie", "nl_BE", "Dutch (Belgium)", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "49cf48023861f9fd42e13a8632f068fee67d1ce244a6ee38f29595afbf0a6be4", 4_879, "4704af2736022e910a3f32672480d5530dd39da5c2bcc079f315f604166ff0de", "nl/nl_BE/nathalie/medium/", 1),
        new("pl_PL-gosia-medium", "Gosia", "pl_PL", "Polish", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "38f66464240ed74f186e6b7dc13c6e3b22e023426299f25c2b3cc9dfa9373fbc", 4_814, "1aefb31a9d53ffe44a8163ff73ec833acb7a6253848f6bb0403d8a66f9c7510d", "pl/pl_PL/gosia/medium/", 1),
        new("pl_PL-darkman-medium", "Darkman", "pl_PL", "Polish", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "db505438a5364e8e2e0242c4324130a873ed660dfbe8d9689cef428ffb1b645f", 4_816, "70f999f11fa8ad13d3ef779041ee93c9f38be5abdbacdfad42449712fe91c81b", "pl/pl_PL/darkman/medium/", 1),
        new("pl_PL-mc_speech-medium", "MC Speech", "pl_PL", "Polish", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "a6b043358bc81e6c111a5140606a21959ce7f34969b8b7207f62869787cc3907", 4_961, "b8bb11228e15c505219846a88fdc129e93f57e774ed7f9bac263156d1aa3d324", "pl/pl_PL/mc_speech/medium/", 1),
        new("ru_RU-irina-medium", "Irina", "ru_RU", "Russian", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings not stated", false,
            63_201_294, "8ff38212d23da300bbe3705c645e6e5b9475f0bfde01558eb17813e22acaaaaa", 4_765, "c2ec28bb38e2b59e93b959b3e40348c1afebbd272f30fed5d41205d08e98a9d7", "ru/ru_RU/irina/medium/", 1),
        new("ru_RU-denis-medium", "Denis", "ru_RU", "Russian", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "15fab56e11a097858ee115545d0f697fc2a316c41a291a5362349fb870411b0a", 4_823, "831c860dac0b5073eaa81610a0a638ec23d90a6cf8e5f871b4485c2cec3767c8", "ru/ru_RU/denis/medium/", 1),
        new("ru_RU-dmitri-medium", "Dmitri", "ru_RU", "Russian", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "f073356ebc4bd0f80c5af58df2953a5988bd5bdab1eb38635ce960b071fbefcb", 4_824, "667ef3117bc642c2892dff7690d8bdc8ca4228aeaa783b2dc1416df632855e0d", "ru/ru_RU/dmitri/medium/", 1),
        new("ru_RU-ruslan-medium", "Ruslan", "ru_RU", "Russian", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-NC-SA 4.0", false,
            63_201_294, "72a5f88e0b20928064eb45d88e1daa21f8af62d18613580d32cbb4aed48dcf7f", 4_882, "706a4fb17bc304abd07809b552deae615e64dcbffbfbd09854ba37ca59e88117", "ru/ru_RU/ruslan/medium/", 1),
        new("zh_CN-huayan-medium", "Huayan", "zh_CN", "Chinese (Mandarin)", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings not stated", false,
            63_201_294, "9929917bf8cabb26fd528ea44d3a6699c11e87317a14765312420be230be0f3d", 4_822, "d521dc45504a8ccc99e325822b35946dd701840bfb07e3dbb31a40929ed6a82b", "zh/zh_CN/huayan/medium/", 1),
        new("uk_UA-tetiana-high", "Tetiana", "uk_UA", "Ukrainian", "female", "high", "Apache 2.0 (per its model card)", false,
            114_204_024, "1206d8447b99632badeb63d6132241f76cf551874e5254eb8836db36aed7c85c", 4_905, "c96a051028976afc74269f73470651384deb6872431f890cad3b6424d09e812b", "uk/uk_UA/tetiana/high/", 1),
        new("sv_SE-nst-medium", "NST", "sv_SE", "Swedish", "", "medium", "CC0", true,
            63_104_526, "df011f56825a59dd1efc080c38a65a1ef70407e60f63050e9246f43a3d7e471e", 4_157, "d45dd74cbb4eca58694bf04a97e243044092476f28a55ae26424f0653086980a", "sv/sv_SE/nst/medium/", 1),
        new("sv_SE-lisa-medium", "Lisa", "sv_SE", "Swedish", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings not stated", false,
            63_511_038, "94cae912b31d6e9140d3f5160f1815951588600c7a9e43d539ba1e81a110d131", 7_239, "51e48b65d7427aee9e8e736b370ff4fe6e3e45e47a56e5d8819647b7076ffb0a", "sv/sv_SE/lisa/medium/", 1),
        new("tr_TR-dfki-medium", "DFKI", "tr_TR", "Turkish", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY-NC-SA 4.0", false,
            63_201_294, "2844717f524ab965d3fe86e60562cbb601d3e456836efcc2196cc3a14112a8fb", 4_960, "13ebd7810f1b61b5027583cf3131a0a233b6ea81c38f2200ebc4ff41c3cca039", "tr/tr_TR/dfki/medium/", 1),
        new("ro_RO-mihai-medium", "Mihai", "ro_RO", "Romanian", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "e0608bbbd53c80267c09ece681b09f5199f54e792356684c8073738e5f15d29f", 4_877, "8cc0c9f077dc0cec3c25a6a055ec8046db8e40a2510591582f2c9c869f4bc47e", "ro/ro_RO/mihai/medium/", 1),
        new("cs_CZ-jirka-medium", "Jirka", "cs_CZ", "Czech", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "cbd5c900acacc8e8cbecd64347abb8de39c00a9d3104bed06fee92e4f319efc8", 5_025, "fb38b1799b7354808227c065efa97b1ffa2b0cde59505babb56a36d35af9c637", "cs/cs_CZ/jirka/medium/", 1),
        new("ar_JO-kareem-medium", "Kareem", "ar_JO", "Arabic", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings see the dataset", false,
            63_201_294, "9e95cab07b679da603bba17c4dec7ab3111320571964ee95c0379603c086491e", 5_024, "ea6d9b9d9076dbdb6bf5c98c6a141ef154959d2359709b37855727964e7d6c4d", "ar/ar_JO/kareem/medium/", 1),
        new("hi_IN-pratham-medium", "Pratham", "hi_IN", "Hindi", "male", "medium", "Non-commercial (CC BY-NC-SA 4.0)", false,
            63_516_050, "169964b0871667f6793416d4b35e97357a68ba1ad01df8580c28048989ee7693", 4_970, "b68edd2cd7950dd436314013b7cd12e9699e5a3f6fe5af5af94294cf6aa7b9fd", "hi/hi_IN/pratham/medium/", 1),
        new("hi_IN-priyamvada-medium", "Priyamvada", "hi_IN", "Hindi", "female", "medium", "Non-commercial (CC BY-NC-SA 4.0)", false,
            63_516_050, "aa63bcf2cd493b55a450f280e23cf77f03afc9af7015e6e5acd43b652f166c88", 4_973, "5efc0ccf7529f3528996d46e0fac1f969f681d44a8e55bfa6236ff8841b5d52d", "hi/hi_IN/priyamvada/medium/", 1),
        new("vi_VN-vais1000-medium", "VAIS-1000", "vi_VN", "Vietnamese", "", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC BY 4.0", false,
            63_201_294, "ec7c89e2c85f4d1edc24b6120c18aaf1bda614f06b511567eb9c7c0de15e2dab", 4_860, "fafb9da1354ed4b77c31af228ed41fb41cd825c14cffa105454b25e6ae751ee0", "vi/vi_VN/vais1000/medium/", 1),
        new("el_GR-rapunzelina-medium", "Rapunzelina", "el_GR", "Greek", "female", "medium", "CC0", true,
            62_950_044, "3ca9fb3092215ee92edfc019b43feb0115ff4dfe638eb34474833ab1de840952", 4_973, "3a6182ec7c7550e14ef15e5d9badbb18f973a434086ac9658a1b10991fd192f8", "el/el_GR/rapunzelina/medium/", 1),
        new("hu_HU-anna-medium", "Anna", "hu_HU", "Hungarian", "female", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "968c0c3a66cb667811242cc88653bff9247395fc7a0517fbeef7d8c08cdae62a", 5_018, "ccf967d8db8018c9d8ffdb0edc8814ffcb6b75273bb0d84337317240f710283a", "hu/hu_HU/anna/medium/", 1),
        new("fi_FI-harri-medium", "Harri", "fi_FI", "Finnish", "male", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "a44167faa34caed940e4fcad139fcc35922266b2593bcebe77701774c0fb2389", 4_873, "3f9c9f76f74adf1fbe7279e41eea17d6610757e45effd6808bbea6be74b8916d", "fi/fi_FI/harri/medium/", 1),
        new("da_DK-talesyntese-medium", "Talesyntese", "da_DK", "Danish", "", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "b9271efd25f7b8494bbd28d48dd675c8c119daa284f3ee488008935f515f1241", 4_878, "89fe13bd251406cc0088570d103ea7ac35823211d8466faf913268ab8506f41b", "da/da_DK/talesyntese/medium/", 1),
        new("no_NO-talesyntese-medium", "Talesyntese", "no_NO", "Norwegian", "", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings CC0", false,
            63_201_294, "b763aebe02e72c4628c4074c4b8b448f05ffe523b975bfcd58e2c5d531270c13", 4_880, "b0eb0491fc8bf9843d2beac8acf8773b6cf59274316406b36ff579ae8a1909d5", "no/no_NO/talesyntese/medium/", 1),
        new("id_ID-news_tts-medium", "News TTS", "id_ID", "Indonesian", "", "medium", "Personal use: fine-tuned from Lessac (research-only licence); recordings see the dataset", false,
            62_950_044, "ed8f02aa593f7af6b19acbdb8142e0da0dd72f46194eb33d38e0eb10a52597e8", 5_050, "1ef677072668a5e172e0759b1d3871f129009d1167f093325a17607f7add5ad7", "id/id_ID/news_tts/medium/", 1),
    };

    /// <summary>
    /// The voice a language starts with when one is downloaded for it (natural-sounding, a medium download): listed
    /// first and marked "Recommended". English is Joe (the user's favourite, chosen in 3.2), then Lessac (3.7), both
    /// marked "Recommended" (<see cref="AlsoRecommended"/>).
    /// </summary>
    static readonly Dictionary<string, string> Recommended = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "en_US-joe-medium", ["es"] = "es_ES-davefx-medium", ["fr"] = "fr_FR-siwis-medium", ["de"] = "de_DE-thorsten-medium",
        ["it"] = "it_IT-paola-medium", ["pt"] = "pt_BR-faber-medium", ["nl"] = "nl_NL-pim-medium", ["pl"] = "pl_PL-gosia-medium",
        ["ru"] = "ru_RU-denis-medium", ["zh"] = "zh_CN-huayan-medium", ["uk"] = "uk_UA-tetiana-high", ["sv"] = "sv_SE-lisa-medium",
    };

    /// <summary>More recommended voices, listed right after the first (English: Lessac second).</summary>
    static readonly Dictionary<string, string[]> AlsoRecommended = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new[] { "en_US-lessac-medium" },
    };

    /// <summary>The recommended voices for a language, in order ("en" → Joe, Lessac).</summary>
    public static IReadOnlyList<string> RecommendedKeys(string language)
    {
        var lang = Languages.Normalize(Split(language).Language);
        var list = new List<string>();
        if (Recommended.TryGetValue(lang, out var k)) list.Add(k);
        if (AlsoRecommended.TryGetValue(lang, out var more)) list.AddRange(more);
        return list;
    }

    public static NaturalVoice? Find(string? key) => key is null ? null : All.FirstOrDefault(v => v.Key == key);

    /// <summary>The recommended voice's key for a language ("en" → "en_US-joe-medium"; null when none is named).</summary>
    public static string? RecommendedKey(string language) => Recommended.TryGetValue(Languages.Normalize(Split(language).Language), out var k) ? k : null;

    /// <summary>The voice is its language's recommended one (shown as "Recommended").</summary>
    public static bool IsRecommended(NaturalVoice v) => RecommendedKeys(v.Language).Contains(v.Key);

    static string Escape(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
    public static string OnnxUrl(NaturalVoice v) => Base + Escape(v.Path + v.Key + ".onnx");
    public static string JsonUrl(NaturalVoice v) => Base + Escape(v.Path + v.Key + ".onnx.json");
    /// <summary>The sample recording every voice in the repository has (an MP3 of its first speaker).</summary>
    public static string SampleUrl(NaturalVoice v) => Base + Escape(v.Path + "samples/speaker_0.mp3");

    /// <summary>An ASCII file name for a voice ("pt_PT-tugao-medium"): piper.exe reads its arguments in the ANSI code page.</summary>
    public static string FileSafe(string key)
    {
        var sb = new StringBuilder();
        foreach (var c in key.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c is '_' or '-' or '.') ? c : '_');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The voices for a language ("es", "en-GB", "zh-Hans", "pt-BR"): the requested region first, then the
    /// recommended voice, then high quality before medium, then by name.
    /// </summary>
    public static IEnumerable<NaturalVoice> ForLanguage(string language)
    {
        var (lang, region) = Split(language);
        var recs = RecommendedKeys(lang).ToList();
        int Rank(NaturalVoice v) => recs.IndexOf(v.Key) is var i && i >= 0 ? i : int.MaxValue;
        // The recommended voice leads when its region is the one asked for (or none was): "en" and "en-US" start with
        // Joe; "en-GB" starts with the British voices.
        bool RegionMatch(NaturalVoice v) => region.Length > 0 && v.Locale.EndsWith("_" + region, StringComparison.OrdinalIgnoreCase);
        return All.Where(v => Languages.Same(v.Language, lang))
            .OrderBy(v => Rank(v) < int.MaxValue && (region.Length == 0 || RegionMatch(v)) ? Rank(v) : int.MaxValue)
            .ThenBy(v => RegionMatch(v) ? 0 : 1)
            .ThenBy(Rank)
            .ThenBy(v => v.Locale, StringComparer.Ordinal)
            .ThenBy(v => v.High ? 0 : 1)
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The voice to offer when a language has no natural voice yet (null when Piper has none for it).</summary>
    public static NaturalVoice? Suggest(string language) => ForLanguage(language).FirstOrDefault();

    /// <summary>The languages with at least one natural voice ("en", "es", …).</summary>
    public static IReadOnlyList<string> LanguageCodes { get; } = All.Select(v => v.Language).Distinct().ToList();

    /// <summary>"pt-BR" → ("pt", "BR"); "zh-Hans" → ("zh", ""); "en_GB" → ("en", "GB").</summary>
    public static (string Language, string Region) Split(string tag)
    {
        var parts = (tag ?? "").Replace('_', '-').Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return ("", "");
        string region = parts.Skip(1).FirstOrDefault(p => p.Length == 2 && p.All(char.IsLetter))?.ToUpperInvariant() ?? "";
        return (Languages.Normalize(parts[0]), region);
    }

    /// <summary>A short sentence to try a voice with, in its language (English when there's none).</summary>
    public static string SampleText(string language, string name) => Languages.Normalize(Split(language).Language) switch
    {
        "es" => $"¡Hola! Soy {name}. Así sonará la lectura en voz alta.",
        "fr" => $"Bonjour ! Je suis {name}. Voici comment je lis à voix haute.",
        "de" => $"Hallo! Ich bin {name}. So klingt das Vorlesen.",
        "it" => $"Ciao! Sono {name}. Ecco come leggo ad alta voce.",
        "pt" => $"Olá! Eu sou {name}. É assim que vou ler em voz alta.",
        "nl" => $"Hallo! Ik ben {name}. Zo klinkt het voorlezen.",
        "pl" => $"Cześć! Jestem {name}. Tak brzmi czytanie na głos.",
        "ru" => $"Здравствуйте! Меня зовут {name}. Вот так я читаю вслух.",
        "uk" => $"Вітаю! Мене звати {name}. Ось так я читаю вголос.",
        "zh" => "你好！这就是朗读的声音。",
        "sv" => $"Hej! Jag heter {name}. Så här låter uppläsningen.",
        "no" => $"Hei! Jeg heter {name}. Slik høres opplesningen ut.",
        "da" => $"Hej! Jeg hedder {name}. Sådan lyder oplæsningen.",
        "fi" => $"Hei! Olen {name}. Tältä ääneen lukeminen kuulostaa.",
        "tr" => $"Merhaba! Ben {name}. Sesli okuma böyle duyulacak.",
        "ro" => $"Bună! Sunt {name}. Așa sună citirea cu voce tare.",
        "cs" => $"Ahoj! Jsem {name}. Takhle zní předčítání.",
        "hu" => $"Szia! {name} vagyok. Így hangzik a felolvasás.",
        "el" => "Γεια σας! Έτσι ακούγεται η ανάγνωση.",
        "ar" => "مرحبا! هكذا تبدو القراءة بصوت عال.",
        "hi" => "नमस्ते! ज़ोर से पढ़ना ऐसा सुनाई देगा।",
        "vi" => "Xin chào! Đây là giọng đọc của tôi.",
        "id" => $"Halo! Saya {name}. Beginilah suara saya saat membaca.",
        _ => $"Hello! I'm {name}. This is how reading aloud will sound.",
    };

    /// <summary>Language aliases, so "nb", "nn" and "no" (and "iw"/"he", "tl"/"fil") are the same language.</summary>
    public static class Languages
    {
        public static string Normalize(string code)
        {
            var c = (code ?? "").Trim().ToLowerInvariant();
            return c switch { "nb" or "nn" => "no", "iw" => "he", "fil" => "tl", "in" => "id", "cmn" => "zh", _ => c };
        }

        public static bool Same(string a, string b) => Normalize(Split(a).Language) == Normalize(Split(b).Language);
    }
}

/// <summary>
/// The voice shared by every app, per language ("en" → "piper:en_US-joe-medium"): updated whenever a natural voice is
/// picked or downloaded in any app (Arctolite AI, Bible, Translate…), and used by every app that has no choice of its
/// own for that language (<see cref="VoiceChooser.SharedDefault"/>). Saved as JSON by the app.
/// </summary>
public sealed class SharedVoices
{
    public Dictionary<string, string> Preferred { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Languages ("en") whose first-use question ("Download a natural voice?") was answered with "Use Windows voice" or
    /// "Not now": it isn't asked again for them (3.7).
    /// </summary>
    public List<string> PromptAnswered { get; set; } = new();

    /// <summary>Whether to ask about a natural voice the first time something is read aloud in <paramref name="language"/>.</summary>
    public bool ShouldAsk(string language, bool naturalDownloaded, bool offerExists) =>
        offerExists && !naturalDownloaded && !PromptAnswered.Contains(LanguageKey(language), StringComparer.OrdinalIgnoreCase);

    /// <summary>The first-use question was answered for a language (true when that's new).</summary>
    public bool Answered(string language)
    {
        var key = LanguageKey(language);
        if (PromptAnswered.Contains(key, StringComparer.OrdinalIgnoreCase)) return false;
        PromptAnswered.Add(key);
        return true;
    }

    public static string LanguageKey(string language) => VoiceCatalog.Languages.Normalize(VoiceCatalog.Split(language).Language);

    /// <summary>Remembers a natural voice for its language. False (and nothing changes) for a Windows voice or an unknown one.</summary>
    public bool Remember(string voiceId)
    {
        if (VoiceOption.NaturalLanguage(voiceId) is not { } language) return false;
        var key = LanguageKey(language);
        if (Preferred.TryGetValue(key, out var old) && old == voiceId) return false;
        Preferred[key] = voiceId;
        return true;
    }

    public string? For(string language) => Preferred.TryGetValue(LanguageKey(language), out var id) ? id : null;
}

/// <summary>
/// Whether a voice is one of Piper's natural voices (downloaded), a voice installed in Windows, or one of Kokoro's
/// "Natural HD" voices (one download for all of them, through sherpa-onnx: <see cref="KokoroCatalog"/>).
/// </summary>
public enum VoiceKind { Piper, Windows, Kokoro }

/// <summary>
/// A voice that could read aloud: its id ("piper:en_US-lessac-medium" or "windows:&lt;Windows' voice id&gt;"), name,
/// language tag ("en-US"), whether it can read now (a natural voice is downloaded) and whether it sounds natural.
/// </summary>
public sealed record VoiceOption(VoiceKind Kind, string Id, string Name, string Language, bool Ready, bool Natural)
{
    public const string PiperPrefix = "piper:", WindowsPrefix = "windows:", KokoroPrefix = "kokoro:";
    /// <summary>The Piper or Kokoro voice key or the Windows voice id (without the "piper:"/"windows:"/"kokoro:" prefix).</summary>
    public string Key => Kind switch { VoiceKind.Piper => Id[PiperPrefix.Length..], VoiceKind.Kokoro => Id[KokoroPrefix.Length..], _ => Id[WindowsPrefix.Length..] };
    public static string PiperId(string key) => PiperPrefix + key;
    public static string WindowsId(string id) => WindowsPrefix + id;
    public static string KokoroId(string key) => KokoroPrefix + key;

    /// <summary>A natural (downloaded) voice: Piper or Kokoro.</summary>
    public bool Downloadable => Kind is VoiceKind.Piper or VoiceKind.Kokoro;

    /// <summary>The language ("en_US") of a known Piper or Kokoro voice id; null for Windows voices and unknown ids.</summary>
    public static string? NaturalLanguage(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (id.StartsWith(PiperPrefix, StringComparison.Ordinal)) return VoiceCatalog.Find(id[PiperPrefix.Length..])?.Locale;
        return KokoroCatalog.FromId(id)?.Locale;
    }
}

/// <summary>
/// Picks the voice for a language: the one chosen for that language when it can read, else a downloaded natural
/// voice for the language (the region asked for first), else a Windows voice for it (one named "Natural" first),
/// else none (the app then offers <see cref="VoiceCatalog.Suggest"/>).
/// </summary>
public static class VoiceChooser
{
    /// <param name="chosen">The app's own choice for the language (null = Automatic).</param>
    /// <param name="shared">
    /// The natural voice shared by every app for the language (<see cref="SharedDefault"/>: the one last chosen or
    /// downloaded in any app). Used when the app has no choice of its own, before any other voice.
    /// </param>
    public static VoiceOption? Choose(string language, string? chosen, IEnumerable<VoiceOption> options, string? shared = null)
    {
        var list = options.Where(o => VoiceCatalog.Languages.Same(o.Language, language) || o.Id == chosen || o.Id == shared).ToList();
        if (!string.IsNullOrEmpty(chosen) && list.FirstOrDefault(o => o.Id == chosen && o.Ready) is { } mine) return mine;
        if (!string.IsNullOrEmpty(shared) && list.FirstOrDefault(o => o.Id == shared && o.Ready && o.Downloadable && VoiceCatalog.Languages.Same(o.Language, language)) is { } everyone) return everyone;
        var region = VoiceCatalog.Split(language).Region;
        int RegionRank(VoiceOption o) => region.Length > 0 && VoiceCatalog.Split(o.Language).Region == region ? 0 : 1;
        var ready = list.Where(o => o.Ready && VoiceCatalog.Languages.Same(o.Language, language)).ToList();
        var rec = VoiceCatalog.Suggest(language)?.Key;
        var kokoroDefault = KokoroCatalog.Default(language)?.Key;
        return ready.Where(o => o.Downloadable).OrderBy(RegionRank).ThenBy(o => o.Key == rec || o.Key == kokoroDefault ? 0 : 1).ThenBy(o => o.Kind == VoiceKind.Kokoro ? 0 : 1).FirstOrDefault()
            ?? ready.Where(o => o.Kind == VoiceKind.Windows).OrderBy(o => o.Natural ? 0 : 1).ThenBy(RegionRank).FirstOrDefault();
    }

    /// <summary>
    /// The natural voice every app uses for a language when it has no choice of its own: the one last picked or
    /// downloaded in any app (<paramref name="preferred"/>, "piper:…" or "kokoro:…") while it's still downloaded, else the
    /// most recently downloaded natural voice for the language (<paramref name="downloadedNewestFirst"/>: Piper voice keys,
    /// or ids such as "kokoro:af_heart"), else null (Windows voices then). Returns a voice id ("piper:en_US-joe-medium").
    /// </summary>
    public static string? SharedDefault(string language, string? preferred, IEnumerable<string> downloadedNewestFirst)
    {
        static string AsId(string k) => k.Contains(':') ? k : VoiceOption.PiperId(k);
        var have = downloadedNewestFirst.Select(AsId)
            .Where(id => VoiceOption.NaturalLanguage(id) is { } l && VoiceCatalog.Languages.Same(l, language)).ToList();
        if (preferred is not null && have.Contains(preferred)) return preferred;
        // Kokoro is one download: any of its voices is "downloaded" when one is.
        if (KokoroCatalog.FromId(preferred) is { } kv && VoiceCatalog.Languages.Same(kv.Locale, language) && have.Any(id => id.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal)))
            return preferred;
        return have.Count > 0 ? have[0] : null;
    }

    /// <summary>
    /// Whether a Windows voice is one of the "Natural" ones (Windows 11 names them "Microsoft Jenny (Natural)").
    /// Note: Windows 11's natural voices are made for Narrator and, as of Windows 11 24H2, are not registered with
    /// Windows.Media.SpeechSynthesis (OneCore) or SAPI, so apps normally never see them; this only matters if
    /// Windows (or an add-on such as a SAPI adapter) does expose one.
    /// </summary>
    public static bool IsNaturalWindowsVoice(string name) =>
        name.Contains("Natural", StringComparison.OrdinalIgnoreCase) || name.Contains("Neural", StringComparison.OrdinalIgnoreCase);
}
