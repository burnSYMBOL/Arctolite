using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Translate;

namespace Arctolite.Tests;

static class TranslateFixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Translate", name));
    public static LanguageCatalog Catalog() => LanguageCatalog.Parse(Read("translations-models.json"));

    public static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <summary>A records answer for tiny fake pairs (file content is "name:pair").</summary>
    public static (string json, Dictionary<string, byte[]> files) FakeRecords(params (string from, string to, string version)[] pairs)
    {
        var data = new List<object>();
        var files = new Dictionary<string, byte[]>();
        foreach (var (from, to, version) in pairs)
            foreach (var type in new[] { "model", "vocab", "lex" })
            {
                var name = $"{type}.{from}{to}.bin";
                var bytes = Encoding.UTF8.GetBytes(name + ":" + version);
                var loc = $"main-workspace/translations-models/{from}{to}-{type}-{version}.bin";
                files[loc] = bytes;
                data.Add(new
                {
                    name, fromLang = from, toLang = to, version, fileType = type, filter_expression = "",
                    attachment = new { hash = Sha(bytes), size = bytes.Length, filename = name, location = loc },
                });
            }
        return (JsonSerializer.Serialize(new { data }), files);
    }
}

/// <summary>Serves fixed bytes by path; can corrupt one file or ignore Range requests.</summary>
sealed class FileServer : HttpMessageHandler
{
    public readonly Dictionary<string, byte[]> Files = new();
    public readonly List<string> Requests = new();
    public string? Corrupt;
    public bool HonourRange = true;
    public string? LastUserAgent;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        Requests.Add(path);
        LastUserAgent = request.Headers.UserAgent.ToString();
        if (!Files.TryGetValue(path, out var bytes)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (path == Corrupt) { bytes = (byte[])bytes.Clone(); bytes[0] ^= 0xFF; }
        if (HonourRange && request.Headers.Range?.Ranges.FirstOrDefault() is { From: { } from })
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes[(int)from..]) });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}

public class TranslateCatalogTests
{
    [Fact]
    public void Versions_compare_like_mozilla()
    {
        ModelVersion V(string s) => ModelVersion.Parse(s)!.Value;
        Assert.True(V("1.0a1").CompareTo(V("1.0")) < 0);
        Assert.True(V("1.0a1").CompareTo(V("1.0a2")) < 0);
        Assert.True(V("2.10").CompareTo(V("2.9")) > 0);
        Assert.True(V("2.0").CompareTo(V("1.9")) > 0);
        Assert.Equal(0, V("2.1").CompareTo(V("2.1")));
        Assert.Null(ModelVersion.Parse("v2"));
        Assert.Null(ModelVersion.Parse(null));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("env.channel == 'default' || env.channel == 'nightly'", false)]
    [InlineData("env.appinfo.OS != 'Android' || env.channel != 'release'", true)]
    [InlineData("env.appinfo.OS == 'Android' ", false)]
    [InlineData("env.channel == 'default' || env.channel == 'nightly' || env.channel == 'beta'", false)]
    [InlineData("env.appinfo.OS == 'WINNT' && env.channel == 'release'", true)]
    [InlineData("env.version|versionCompare('150') >= 0", false)]
    public void Filter_expressions_for_release_windows(string? expr, bool allowed) => Assert.Equal(allowed, FilterExpression.Allows(expr));

    [Fact]
    public void Nightly_only_records_are_allowed_on_nightly() =>
        Assert.True(FilterExpression.Allows("env.channel == 'default' || env.channel == 'nightly'", channel: "nightly"));

    [Fact]
    public void Catalog_picks_newest_release_per_pair_without_lex()
    {
        var c = TranslateFixtures.Catalog();
        var deen = c.Pair("de", "en")!;
        Assert.Equal("2.0", deen.Version);
        Assert.Equal(new[] { "model", "vocab" }, deen.Files.Select(f => f.FileType));
        Assert.Equal("int8shiftAlphaAll", deen.GemmPrecision);
        Assert.Equal("2.1", c.Pair("en", "de")!.Version);
        // The synthetic 3.x model is for a newer engine and the 9.9a1 one has a filter we don't understand.
        Assert.Equal("2.0", c.Pair("en", "fr")!.Version);
        Assert.All(c.Pairs, p => Assert.DoesNotContain(p.Files, f => f.FileType == "lex"));
        Assert.All(c.Pairs, p => Assert.True(p.Complete));
    }

    [Fact]
    public void Catalog_reads_split_vocabularies_and_sizes()
    {
        var enja = TranslateFixtures.Catalog().Pair("en", "ja")!;
        Assert.Equal("2.3", enja.Version);
        Assert.Equal(new[] { "model", "srcvocab", "trgvocab" }, enja.Files.Select(f => f.FileType));
        Assert.Equal(45_473_206, enja.Size);
        Assert.Equal("enja", enja.Key);
        Assert.All(enja.Files, f => Assert.Matches("^[0-9a-f]{64}$", f.Sha256));
    }

    [Fact]
    public void Catalog_drops_nightly_unpivotable_and_malformed_pairs()
    {
        var c = TranslateFixtures.Catalog();
        Assert.Null(c.Pair("mt", "en")); // nightly only
        Assert.Null(c.Pair("xx", "yy")); // doesn't reach English
        Assert.Null(c.Pair("en", "zz")); // its hash isn't a SHA-256
        Assert.NotNull(LanguageCatalog.Parse(TranslateFixtures.Read("translations-models.json"), channel: "nightly").Pair("mt", "en"));
        Assert.Equal(new[] { "en", "fr", "de", "ja" }, c.Languages); // English first, then by English name
        Assert.Contains("de", c.Sources);
        Assert.DoesNotContain("ja", c.Sources);
        Assert.Contains("ja", c.Targets);
    }

    [Fact]
    public void Catalog_rejects_an_answer_without_records() =>
        Assert.Throws<FormatException>(() => LanguageCatalog.Parse("{\"error\":1}"));

    [Fact]
    public void Language_pack_is_both_directions_with_english()
    {
        var c = TranslateFixtures.Catalog();
        Assert.Equal(new[] { "deen", "ende" }, c.PackFor("de").Select(p => p.Key));
        Assert.Equal(new[] { "enja" }, c.PackFor("ja").Select(p => p.Key));
        Assert.Empty(c.PackFor("en"));
        Assert.Equal(c.Pair("de", "en")!.Size + c.Pair("en", "de")!.Size, c.PackSize("de"));
        Assert.InRange(c.PackSize("de") / 1_000_000.0, 60, 70);
    }

    [Fact]
    public void With_adds_installed_pairs_the_list_lost()
    {
        var c = TranslateFixtures.Catalog();
        var old = new PairModel("it", "en", "1.0", new[] { new RemoteFile("model.iten.bin", "model", "x/y.bin", 10, new string('a', 64)), new RemoteFile("vocab.iten.spm", "vocab", "x/z.bin", 5, new string('b', 64)) });
        var merged = c.With(new[] { old, c.Pair("de", "en")! with { Version = "0.1" } });
        Assert.Equal("1.0", merged.Pair("it", "en")!.Version);
        Assert.Equal("2.0", merged.Pair("de", "en")!.Version); // the list wins for pairs it has
    }

    [Fact]
    public void Engine_pin_is_found_in_the_wasm_records()
    {
        var f = EnginePins.WasmFile(TranslateFixtures.Read("translations-wasm.json"));
        Assert.Equal(EnginePins.WasmSha256, f.Sha256);
        Assert.Equal(EnginePins.WasmSize, f.Size);
        Assert.Equal(EnginePins.WasmLocation, f.Location);
        // Missing or broken lists fall back to the pinned location.
        Assert.Equal(EnginePins.WasmLocation, EnginePins.WasmFile(null).Location);
        Assert.Equal(EnginePins.WasmLocation, EnginePins.WasmFile("{\"data\":[]}").Location);
        Assert.Equal(EnginePins.WasmLocation, EnginePins.WasmFile("not json").Location);
    }

    [Fact]
    public void Attachment_addresses_stay_on_the_server()
    {
        const string b = "https://cdn.example/";
        Assert.Equal("https://cdn.example/main/a.bin", RemoteSettings.FileUrl(b, "main/a.bin"));
        Assert.Null(RemoteSettings.FileUrl(b, "../a.bin"));
        Assert.Null(RemoteSettings.FileUrl(b, "/etc/a"));
        Assert.Null(RemoteSettings.FileUrl(b, "https://evil.example/a.bin"));
        Assert.Null(RemoteSettings.FileUrl(b, ""));
        Assert.Equal("https://firefox-settings-attachments.cdn.mozilla.net/",
            RemoteSettings.AttachmentsBase("{\"capabilities\":{\"attachments\":{\"base_url\":\"https://firefox-settings-attachments.cdn.mozilla.net/\"}}}"));
        Assert.Equal("https://x.example/", RemoteSettings.AttachmentsBase("{\"capabilities\":{\"attachments\":{\"base_url\":\"https://x.example\"}}}"));
        Assert.Null(RemoteSettings.AttachmentsBase("{\"capabilities\":{\"attachments\":{\"base_url\":\"http://plain.example/\"}}}"));
        Assert.Null(RemoteSettings.AttachmentsBase("{}"));
    }
}

public class TranslatePlannerTests
{
    static readonly LanguageCatalog C = TranslateFixtures.Catalog();

    [Fact]
    public void Direct_pairs_use_one_model()
    {
        var p = PairPlanner.Plan(C, "de", "en", _ => true);
        Assert.True(p.CanRun);
        Assert.False(p.Pivots);
        Assert.Equal(new[] { "deen" }, p.Legs.Select(l => l.Key));
        Assert.Equal(new[] { "enja" }, PairPlanner.Plan(C, "en", "ja", _ => true).Legs.Select(l => l.Key));
    }

    [Fact]
    public void Other_pairs_pivot_through_english()
    {
        var p = PairPlanner.Plan(C, "de", "fr", _ => true);
        Assert.True(p.Pivots);
        Assert.Equal(new[] { "deen", "enfr" }, p.Legs.Select(l => l.Key));
    }

    [Fact]
    public void Missing_languages_are_listed_once_each()
    {
        var p = PairPlanner.Plan(C, "de", "ja", l => l.Key == "deen");
        Assert.Equal(PlanProblem.NeedsDownload, p.Problem);
        Assert.Equal(new[] { "ja" }, p.Missing);
        Assert.Equal("Download Japanese to translate offline.", p.Message);
        var both = PairPlanner.Plan(C, "de", "fr", _ => false);
        Assert.Equal(new[] { "de", "fr" }, both.Missing);
        Assert.Equal("Download German and French to translate offline.", both.Message);
    }

    [Fact]
    public void Impossible_and_same_language_plans()
    {
        Assert.Equal(PlanProblem.SameLanguage, PairPlanner.Plan(C, "de", "de", _ => true).Problem);
        Assert.Equal(PlanProblem.NotOffered, PairPlanner.Plan(C, "ja", "de", _ => true).Problem); // no ja → en model
        Assert.Equal(PlanProblem.NotOffered, PairPlanner.Plan(C, "de", "xx", _ => true).Problem);
        Assert.Empty(PairPlanner.TargetsFor(C, "ja"));
        Assert.Equal(new[] { "en", "fr", "ja" }, PairPlanner.TargetsFor(C, "de").OrderBy(x => x));
    }
}

public class TranslateStoreTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "arctolite-translate-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task Download_verifies_installs_and_deletes_a_language()
    {
        var (json, files) = TranslateFixtures.FakeRecords(("de", "en", "1.0"), ("en", "de", "1.0"), ("en", "fr", "1.0"));
        var server = new FileServer();
        foreach (var (k, v) in files) server.Files[k] = v;
        var catalog = LanguageCatalog.Parse(json);
        var store = new ModelStore(_dir);
        var reports = new List<long>();
        await store.DownloadLanguageAsync(new HttpClient(server), catalog, "https://cdn.example/", "de", new Progress<Arctolite.Core.Apps.AI.DownloadProgress>(p => reports.Add(p.Total)), CancellationToken.None);

        Assert.True(store.LanguageInstalled(catalog, "de"));
        Assert.False(store.LanguageInstalled(catalog, "fr"));
        Assert.True(store.LanguageInstalled(catalog, "en"));
        Assert.DoesNotContain(server.Requests, r => r.Contains("-lex-")); // shortlists aren't fetched
        Assert.Equal(4, server.Requests.Count);
        Assert.StartsWith("ArctoliteTranslate/", server.LastUserAgent);
        var deen = store.Installed("deen")!;
        Assert.Equal("1.0", deen.Version);
        Assert.Equal(files[deen.Files[0].Location], File.ReadAllBytes(store.FilePath(deen, deen.Files[0])));
        Assert.Equal(new[] { "de" }, store.InstalledLanguages());
        Assert.True(PairPlanner.Plan(catalog, "de", "en", store.IsInstalled).CanRun);
        Assert.Equal(new[] { "fr" }, PairPlanner.Plan(catalog, "de", "fr", store.IsInstalled).Missing);

        // A missing file makes the pair not installed.
        File.Delete(store.FilePath(deen, deen.Files[0]));
        Assert.Null(store.Installed("deen"));

        store.DeleteLanguage("de");
        Assert.False(Directory.Exists(store.PairDir("deen")));
        Assert.False(Directory.Exists(store.PairDir("ende")));
    }

    [Fact]
    public async Task A_corrupt_file_is_rejected_and_nothing_is_marked_ready()
    {
        var (json, files) = TranslateFixtures.FakeRecords(("de", "en", "1.0"));
        var server = new FileServer();
        foreach (var (k, v) in files) server.Files[k] = v;
        server.Corrupt = files.Keys.First(k => k.Contains("-model-"));
        var store = new ModelStore(_dir);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadLanguageAsync(new HttpClient(server), LanguageCatalog.Parse(json), "https://cdn.example/", "de", null, CancellationToken.None));
        Assert.Null(store.Installed("deen"));
        Assert.False(File.Exists(Path.Combine(store.PairDir("deen"), "ready.json")));
        Assert.Empty(Directory.GetFiles(store.PairDir("deen"), "*.part"));
    }

    [Fact]
    public async Task A_newer_release_replaces_the_old_files()
    {
        var (v1, f1) = TranslateFixtures.FakeRecords(("de", "en", "1.0"));
        var (v2, f2) = TranslateFixtures.FakeRecords(("de", "en", "2.0"));
        var server = new FileServer();
        foreach (var (k, v) in f1.Concat(f2)) server.Files[k] = v;
        var store = new ModelStore(_dir);
        await store.DownloadLanguageAsync(new HttpClient(server), LanguageCatalog.Parse(v1), "https://cdn.example/", "de", null, CancellationToken.None);
        var newer = LanguageCatalog.Parse(v2);
        Assert.True(store.UpdateAvailable(newer, "de"));
        await store.DownloadLanguageAsync(new HttpClient(server), newer, "https://cdn.example/", "de", null, CancellationToken.None);
        Assert.Equal("2.0", store.Installed("deen")!.Version);
        Assert.False(store.UpdateAvailable(newer, "de"));
        Assert.Equal(3, Directory.GetFiles(store.PairDir("deen")).Length); // model, vocab, ready.json
    }

    [Fact]
    public async Task Downloads_resume_and_try_the_next_address()
    {
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();
        var server = new FileServer();
        server.Files["b/file.bin"] = bytes;
        var dest = Path.Combine(_dir, "file.bin");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(dest + ".part", bytes[..1000]);
        await TranslateDownloads.FetchAsync(new HttpClient(server), new[] { "https://a.example/missing.bin", "https://b.example/b/file.bin" }, bytes.Length, TranslateFixtures.Sha(bytes), dest, null, CancellationToken.None);
        Assert.Equal(bytes, File.ReadAllBytes(dest));
        Assert.False(File.Exists(dest + ".part"));

        // A server that ignores the range starts over and still ends right.
        server.HonourRange = false;
        var dest2 = Path.Combine(_dir, "file2.bin");
        File.WriteAllBytes(dest2 + ".part", bytes[..1000]);
        await TranslateDownloads.FetchAsync(new HttpClient(server), new[] { "https://b.example/b/file.bin" }, bytes.Length, TranslateFixtures.Sha(bytes), dest2, null, CancellationToken.None);
        Assert.Equal(bytes, File.ReadAllBytes(dest2));
    }

    [Fact]
    public async Task A_file_bigger_than_its_record_is_refused()
    {
        var server = new FileServer();
        server.Files["big.bin"] = new byte[5000];
        var dest = Path.Combine(_dir, "big.bin");
        await Assert.ThrowsAsync<InvalidDataException>(() => TranslateDownloads.FetchAsync(new HttpClient(server), new[] { "https://a.example/big.bin" }, 100, new string('0', 64), dest, null, CancellationToken.None));
        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Catalog_refresh_saves_lists_and_works_offline_after()
    {
        var (json, _) = TranslateFixtures.FakeRecords(("de", "en", "1.0"));
        var server = new FileServer();
        server.Files["v1/"] = Encoding.UTF8.GetBytes("{\"capabilities\":{\"attachments\":{\"base_url\":\"https://att.example/\"}}}");
        server.Files["v1/buckets/main/collections/translations-models/records"] = Encoding.UTF8.GetBytes(json);
        server.Files["v1/buckets/main/collections/translations-wasm/records"] = Encoding.UTF8.GetBytes(TranslateFixtures.Read("translations-wasm.json"));
        var store = new ModelStore(_dir);
        var c = await store.RefreshCatalogAsync(new HttpClient(server), CancellationToken.None);
        Assert.NotNull(c.Pair("de", "en"));
        Assert.Equal("https://att.example/", store.AttachmentsBase());
        Assert.NotNull(store.LoadCatalog().Pair("de", "en"));
        Assert.Equal(EnginePins.WasmLocation, EnginePins.WasmFile(store.WasmRecords()).Location);
    }

    [Fact]
    public void A_fresh_store_has_nothing_and_safe_names()
    {
        var store = new ModelStore(_dir);
        Assert.False(store.EngineReady);
        Assert.True(store.LoadCatalog().IsEmpty);
        Assert.Equal(RemoteSettings.DefaultAttachmentsBase, store.AttachmentsBase());
        Assert.Equal("evil.bin", ModelStore.SafeName("../../evil.bin"));
        Assert.Equal(Path.Combine(store.ModelsDir, "deen"), store.PairDir("../de/en"));
    }
}

public class TranslateHistoryTests
{
    static readonly DateTime T0 = new(2026, 12, 5, 10, 0, 0);

    [Fact]
    public void Typing_on_makes_one_entry()
    {
        var h = new TranslateHistory();
        h.Add("en", "de", "Hel", "Hel", T0);
        h.Add("en", "de", "Hello", "Hallo", T0.AddSeconds(2));
        h.Add("en", "de", "Hello there", "Hallo da", T0.AddSeconds(4));
        Assert.Single(h.Entries);
        Assert.Equal("Hallo da", h.Entries[0].Result);
        // A pause longer than the window, other languages or unrelated text start new entries.
        h.Add("en", "de", "Hello there friend", "Hallo Freund", T0.AddMinutes(3));
        h.Add("en", "fr", "Hello there friend", "Salut l'ami", T0.AddMinutes(3));
        h.Add("en", "fr", "Goodbye", "Au revoir", T0.AddMinutes(3));
        Assert.Equal(4, h.Entries.Count);
    }

    [Fact]
    public void Same_text_again_moves_to_the_top()
    {
        var h = new TranslateHistory();
        var a = h.Add("en", "de", "Cat", "Katze", T0)!;
        h.Add("en", "de", "Dog", "Hund", T0.AddMinutes(5));
        var again = h.Add("en", "de", "Cat", "Katze", T0.AddMinutes(10))!;
        Assert.Same(a, again);
        Assert.Equal(new[] { "Cat", "Dog" }, h.Entries.Select(e => e.Source));
        Assert.Null(h.Add("en", "de", "   ", "x", T0));
    }

    [Fact]
    public void Favourites_survive_trimming_and_clearing()
    {
        var h = new TranslateHistory();
        var fav = h.Add("en", "de", "Keep me", "Behalte mich", T0)!;
        Assert.True(h.ToggleFavourite(fav.Id));
        for (int i = 0; i < TranslateHistory.MaxRecent + 20; i++) h.Add("en", "de", "Text " + i + " x", "T " + i, T0.AddMinutes(2 * i + 2));
        Assert.Equal(TranslateHistory.MaxRecent + 1, h.Entries.Count);
        Assert.Contains(fav, h.Entries);
        // A favourite isn't merged with the next text typed after it.
        var h2 = new TranslateHistory();
        var f2 = h2.Add("en", "de", "Hi", "Hallo", T0)!;
        h2.ToggleFavourite(f2.Id);
        h2.Add("en", "de", "Hi there", "Hallo da", T0.AddSeconds(3));
        Assert.Equal(2, h2.Entries.Count);
        h.Clear();
        Assert.Equal(new[] { fav }, h.Entries);
        h.Clear(favouritesToo: true);
        Assert.Empty(h.Entries);
    }

    [Fact]
    public void Search_matches_every_word_on_either_side()
    {
        var h = new TranslateHistory();
        h.Add("en", "de", "Where is the station?", "Wo ist der Bahnhof?", T0);
        h.Add("en", "de", "Good night", "Gute Nacht", T0.AddMinutes(5));
        Assert.Single(h.Search("bahnhof where"));
        Assert.Equal(2, h.Search("").Count());
        Assert.Empty(h.Search("night", favouritesOnly: true));
    }

    [Fact]
    public void Long_text_is_clipped()
    {
        var h = new TranslateHistory();
        var e = h.Add("en", "de", new string('a', 9000), "b", T0)!;
        Assert.Equal(TranslateHistory.MaxText, e.Source.Length);
    }
}

public class TranslateLanguageTests
{
    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-Hant-HK", "zh-Hant")]
    [InlineData("zh-Hans-SG", "zh-Hans")]
    [InlineData("nb-NO", "nb")]
    [InlineData("no", "nb")]
    [InlineData("fil-PH", "tl")]
    [InlineData("", "en")]
    [InlineData("pt_BR", "pt")]
    public void Windows_tags_map_to_model_codes(string tag, string code) => Assert.Equal(code, TranslateLanguages.FromTag(tag));

    [Fact]
    public void Every_language_round_trips_through_its_speech_tag()
    {
        foreach (var l in TranslateLanguages.All) Assert.Equal(l.Code, TranslateLanguages.FromTag(l.SpeechTag));
        Assert.Equal(TranslateLanguages.All.Count, TranslateLanguages.All.Select(l => l.Code).Distinct().Count());
        Assert.Equal("German", TranslateLanguages.Name("de"));
        Assert.Equal("xx", TranslateLanguages.Name("xx"));
    }

    [Fact]
    public void Speech_tags_rank_exact_region_first()
    {
        var ranked = TranslateLanguages.RankSpeechTags(new[] { "en-GB", "de-CH", "de-DE", "fr-FR" }, "de").ToList();
        Assert.Equal(new[] { "de-DE", "de-CH" }, ranked);
        Assert.Equal(new[] { "zh-TW" }, TranslateLanguages.RankSpeechTags(new[] { "zh-CN", "zh-TW" }, "zh-Hant"));
    }

    [Fact]
    public void The_catalog_languages_are_all_named()
    {
        var c = TranslateFixtures.Catalog();
        Assert.All(c.Languages, code => Assert.NotNull(TranslateLanguages.Find(code)));
    }
}

public class TranslateDetectorTests
{
    [Theory]
    [InlineData("Where is the train station? I missed my train.", "en")]
    [InlineData("Wo ist der Bahnhof? Ich habe meinen Zug verpasst.", "de")]
    [InlineData("Où est la gare ? J'ai raté mon train.", "fr")]
    [InlineData("¿Dónde está la estación? Perdí mi tren.", "es")]
    [InlineData("Dov'è la stazione? Ho perso il treno e non so cosa fare.", "it")]
    [InlineData("Onde fica a estação? Eu perdi o trem e não sei o que fazer.", "pt")]
    [InlineData("Waar is het station? Ik heb mijn trein gemist en weet niet wat ik moet doen.", "nl")]
    [InlineData("Gdzie jest dworzec? Spóźniłem się na pociąg i nie wiem co robić.", "pl")]
    [InlineData("Nerede tren istasyonu? Treni kaçırdım ve ne yapacağımı bilmiyorum.", "tr")]
    [InlineData("Где вокзал? Я опоздал на поезд и не знаю что делать.", "ru")]
    [InlineData("Де вокзал? Я запізнився на потяг і не знаю що робити.", "uk")]
    [InlineData("駅はどこですか？電車に乗り遅れました。", "ja")]
    [InlineData("火车站在哪里？我错过了火车。", "zh-Hans")]
    [InlineData("火車站在哪裡？我錯過了火車，這個問題很麻煩。", "zh-Hant")]
    [InlineData("기차역이 어디에 있어요?", "ko")]
    [InlineData("สถานีรถไฟอยู่ที่ไหน", "th")]
    [InlineData("Πού είναι ο σταθμός;", "el")]
    [InlineData("איפה תחנת הרכבת?", "he")]
    [InlineData("محطة القطار في هذا المكان من فضلك", "ar")]
    [InlineData("ایستگاه قطار کجا است؟ من قطار را از دست دادم", "fa")]
    [InlineData("रेलवे स्टेशन कहाँ है? मैं ट्रेन से चूक गया और मुझे नहीं पता क्या करना है।", "hi")]
    [InlineData("Ga đường sắt ở đâu? Tôi đã lỡ chuyến tàu.", "vi")]
    public void Detects_common_languages(string text, string code) => Assert.Equal(code, LanguageDetector.Detect(text)!.Value.Code);

    [Fact]
    public void Candidates_limit_the_answer_and_empty_text_has_none()
    {
        Assert.Equal("de", LanguageDetector.Detect("Wo ist der Bahnhof?", new[] { "de", "en" })!.Value.Code);
        Assert.Null(LanguageDetector.Detect("   "));
        Assert.Null(LanguageDetector.Detect("12345 !!!"));
        Assert.Null(LanguageDetector.Detect("기차역", new[] { "de", "fr" }));
    }

    [Fact]
    public void Single_words_have_low_confidence()
    {
        var one = LanguageDetector.Detect("Bahnhof")!.Value;
        var many = LanguageDetector.Detect("Wo ist der Bahnhof und wie komme ich dahin?")!.Value;
        Assert.True(one.Confidence < many.Confidence);
        Assert.InRange(many.Confidence, 0, 1);
    }
}

public class TranslateConversationTests
{
    [Fact]
    public void Automatic_listening_prefers_offline_vosk_then_windows()
    {
        Assert.Equal(ListenEngine.Vosk, ConversationLogic.ChooseListener(ListenPreference.Automatic, true, true, true, true));
        Assert.Equal(ListenEngine.Windows, ConversationLogic.ChooseListener(ListenPreference.Automatic, true, true, false, true));
        Assert.Equal(ListenEngine.VoskNeedsDownload, ConversationLogic.ChooseListener(ListenPreference.Automatic, false, true, false, true));
        Assert.Equal(ListenEngine.None, ConversationLogic.ChooseListener(ListenPreference.Automatic, false, false, false, true)); // ARM64: no Vosk
        Assert.Equal(ListenEngine.None, ConversationLogic.ChooseListener(ListenPreference.Automatic, false, true, false, false));
    }

    [Fact]
    public void A_preference_falls_back_to_the_other_engine()
    {
        Assert.Equal(ListenEngine.Windows, ConversationLogic.ChooseListener(ListenPreference.Windows, true, true, true, true));
        Assert.Equal(ListenEngine.Vosk, ConversationLogic.ChooseListener(ListenPreference.Windows, false, true, true, true));
        Assert.Equal(ListenEngine.VoskNeedsDownload, ConversationLogic.ChooseListener(ListenPreference.Vosk, true, true, false, true));
        Assert.Equal(ListenEngine.Windows, ConversationLogic.ChooseListener(ListenPreference.Vosk, true, false, false, true));
    }

    [Fact]
    public void Automatic_turns_alternate_and_stop_when_quiet()
    {
        int quiet = 0;
        Assert.Equal(1, ConversationLogic.NextTurn(0, true, ref quiet));
        Assert.Equal(0, ConversationLogic.NextTurn(1, true, ref quiet));
        Assert.Equal(0, ConversationLogic.NextTurn(0, false, ref quiet));
        Assert.Equal(0, ConversationLogic.NextTurn(0, false, ref quiet));
        Assert.Equal(1, ConversationLogic.NextTurn(0, true, ref quiet)); // speaking resets the count
        Assert.Equal(0, quiet);
        for (int i = 0; i < ConversationLogic.MaxQuietTurns - 1; i++) Assert.Equal(1, ConversationLogic.NextTurn(1, false, ref quiet));
        Assert.Equal(-1, ConversationLogic.NextTurn(1, false, ref quiet));
    }

    [Fact]
    public void Vosk_models_are_pinned_and_named_for_known_languages()
    {
        Assert.All(VoskModels.All, m =>
        {
            Assert.Matches("^[0-9a-f]{64}$", m.Sha256);
            Assert.True(m.Size > 10_000_000);
            Assert.NotNull(TranslateLanguages.Find(m.Code));
            Assert.StartsWith("https://alphacephei.com/vosk/models/vosk-model-small-", m.Url);
        });
        Assert.Equal(VoskModels.All.Count, VoskModels.All.Select(m => m.Code).Distinct().Count());
        Assert.Null(VoskModels.For("en")); // English uses Arctolite AI's model
        Assert.Equal("vosk-model-small-de-0.15", VoskModels.For("de")!.Name);
    }
}

/// <summary>
/// Everything up to the engine call and back: the request Arctolite sends to the Bergamot worker, and how its answer is
/// read. A reply without a translation must become an error that says what failed, never an empty box (the greyed
/// "Translation" hint once read as the result of "hola amigo").
/// </summary>
public class TranslateEngineProtocolTests
{
    static InstalledPair Pair(string from, string to, string version = "2.0", bool split = false)
    {
        var key = from + to;
        var files = new List<RemoteFile> { new($"model.{key}.intgemm.alphas.bin", "model", "m", 10, new string('a', 64)) };
        if (split)
        {
            files.Add(new($"srcvocab.{key}.spm", "srcvocab", "s", 1, new string('b', 64)));
            files.Add(new($"trgvocab.{key}.spm", "trgvocab", "t", 1, new string('c', 64)));
        }
        else files.Add(new($"vocab.{key}.spm", "vocab", "v", 1, new string('b', 64)));
        return new InstalledPair(from, to, version, files, DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public void Spanish_to_english_request_names_the_esen_model_and_its_files()
    {
        var json = EngineProtocol.TranslateRequest(7, new[] { Pair("es", "en") }, "hola amigo");
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        Assert.Equal(7, r.GetProperty("id").GetInt32());
        Assert.Equal("translate", r.GetProperty("op").GetString());
        Assert.Equal("hola amigo", r.GetProperty("text").GetString());
        var leg = Assert.Single(r.GetProperty("legs").EnumerateArray());
        Assert.Equal("es", leg.GetProperty("from").GetString());
        Assert.Equal("en", leg.GetProperty("to").GetString());
        Assert.Equal("esen@2.0", leg.GetProperty("key").GetString());
        Assert.Equal("int8shiftAlphaAll", leg.GetProperty("gemm").GetString());
        Assert.Equal("https://engine.translate.arctolite/models/esen/model.esen.intgemm.alphas.bin", leg.GetProperty("files").GetProperty("model").GetString());
        Assert.Equal("https://engine.translate.arctolite/models/esen/vocab.esen.spm", leg.GetProperty("files").GetProperty("vocab").GetString());
        Assert.True(EngineProtocol.AllowedUri(leg.GetProperty("files").GetProperty("model").GetString()!));
    }

    [Fact]
    public void Pivot_requests_chain_through_english_and_wrong_chains_are_refused()
    {
        using var d = JsonDocument.Parse(EngineProtocol.TranslateRequest(1, new[] { Pair("es", "en"), Pair("en", "ja", split: true) }, "hola"));
        var legs = d.RootElement.GetProperty("legs").EnumerateArray().ToList();
        Assert.Equal(new[] { "esen@2.0", "enja@2.0" }, legs.Select(l => l.GetProperty("key").GetString()));
        Assert.True(legs[1].GetProperty("files").TryGetProperty("srcvocab", out _));
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslateRequest(1, new[] { Pair("en", "es"), Pair("en", "fr") }, "x"));
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslateRequest(1, new[] { Pair("es", "de"), Pair("de", "fr") }, "x"));
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslateRequest(1, Array.Empty<InstalledPair>(), "x"));
        var noVocab = new InstalledPair("es", "en", "2.0", new List<RemoteFile> { new("model.esen.bin", "model", "m", 1, new string('a', 64)) }, DateTimeOffset.UnixEpoch);
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslateRequest(1, new[] { noVocab }, "x"));
    }

    [Fact]
    public void Init_and_forget_requests()
    {
        using var d = JsonDocument.Parse(EngineProtocol.InitRequest(1));
        Assert.Equal("init", d.RootElement.GetProperty("op").GetString());
        Assert.Equal("https://engine.translate.arctolite/engine/bergamot-translator.wasm", d.RootElement.GetProperty("wasm").GetString());
        Assert.Equal("{\"id\":4,\"op\":\"forget\"}", EngineProtocol.ForgetRequest(4));
        Assert.StartsWith("http://127.0.0.1:9/engine/", JsonDocument.Parse(EngineProtocol.InitRequest(1, "http://127.0.0.1:9/")).RootElement.GetProperty("glue").GetString());
    }

    [Fact]
    public void Replies_give_the_text_or_say_what_failed()
    {
        var ok = EngineProtocol.ParseReply("{\"id\":2,\"ok\":true,\"text\":\"Hello friend\",\"ms\":297}")!;
        Assert.Equal(2, ok.Id);
        Assert.Equal("Hello friend", EngineProtocol.TranslationFrom(ok, "hola amigo"));

        var failed = EngineProtocol.ParseReply("{\"id\":2,\"ok\":false,\"error\":\"Couldn't read models/esen/vocab.esen.spm (404)\"}")!;
        Assert.Contains("vocab.esen.spm", Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslationFrom(failed, "hola")).Message);

        // An answer with no text, or nothing for words, is an error — never shown as the translation.
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslationFrom(EngineProtocol.ParseReply("{\"id\":2,\"ok\":true}")!, "hola amigo"));
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslationFrom(EngineProtocol.ParseReply("{\"id\":2,\"ok\":true,\"text\":\"  \"}")!, "hola amigo"));
        Assert.Throws<TranslateEngineException>(() => EngineProtocol.TranslationFrom(EngineProtocol.ParseReply("{\"id\":2,\"ok\":false}")!, "hola"));
        Assert.Equal("\n", EngineProtocol.TranslationFrom(EngineProtocol.ParseReply("{\"id\":2,\"ok\":true,\"text\":\"\\n\"}")!, "\n"));

        var ready = EngineProtocol.ParseReply("{\"id\":0,\"ok\":true,\"ready\":true}")!;
        Assert.True(ready.Ready);
        Assert.Null(EngineProtocol.ParseReply("not json"));
        Assert.Null(EngineProtocol.ParseReply("[1,2]"));
        Assert.Equal(-1, EngineProtocol.ParseReply("{\"ok\":true}")!.Id);
    }

    [Fact]
    public void The_worker_refuses_to_return_an_empty_translation()
    {
        Assert.Contains("The engine returned no text", EngineScripts.Worker);
        Assert.Contains("translateViaPivoting", EngineScripts.Worker);
        Assert.Contains("engine-worker.js", EngineScripts.HostHtml);
    }

    [Fact]
    public void Only_engine_and_model_files_are_served()
    {
        Assert.True(EngineProtocol.AllowedUri("https://engine.translate.arctolite/engine/host.html"));
        Assert.False(EngineProtocol.AllowedUri("https://engine.translate.arctolite/catalog/server.json"));
        Assert.False(EngineProtocol.AllowedUri("https://engine.translate.arctolite/models/../WebView2/x"));
        Assert.False(EngineProtocol.AllowedUri("https://example.com/models/x"));
    }
}

public class TranslateSourceTests
{
    static readonly HashSet<string> SpanishOnly = new() { "es", "en" };

    [Theory]
    [InlineData("hola amigo")]
    [InlineData("Hola amiga, buenos días")]
    [InlineData("hola")]
    public void Spanish_greetings_are_spanish(string text)
    {
        Assert.Equal("es", LanguageDetector.Detect(text)!.Value.Code);
        Assert.Equal("es", LanguageDetector.DetectSource(text, null, SpanishOnly, "en")!.Value.Code);
    }

    [Fact]
    public void A_downloaded_language_wins_a_close_call()
    {
        // "amigo" is Spanish and Portuguese: with Spanish downloaded, Spanish.
        Assert.Equal("es", LanguageDetector.DetectSource("amigo", null, SpanishOnly, "en")!.Value.Code);
        Assert.Equal("pt", LanguageDetector.DetectSource("Olá amigo, bom dia", null, new HashSet<string> { "pt", "es", "en" }, "en")!.Value.Code);
        Assert.Equal("en", LanguageDetector.DetectSource("Hello my friend, good morning", null, SpanishOnly, "es")!.Value.Code);
        Assert.Null(LanguageDetector.DetectSource("123", null, SpanishOnly, "en"));
    }

    [Fact]
    public void Spanish_to_english_needs_only_the_spanish_models_and_other_pairs_pivot()
    {
        var (json, _) = TranslateFixtures.FakeRecords(("es", "en", "2.0"), ("en", "es", "2.1"), ("fr", "en", "2.0"), ("en", "fr", "2.0"));
        var c = LanguageCatalog.Parse(json);
        bool OnlySpanish(PairModel p) => p.Key is "esen" or "enes";
        var direct = PairPlanner.Plan(c, "es", "en", OnlySpanish);
        Assert.True(direct.CanRun);
        Assert.Equal(new[] { "esen" }, direct.Legs.Select(l => l.Key));
        Assert.Equal(new[] { "enes" }, PairPlanner.Plan(c, "en", "es", OnlySpanish).Legs.Select(l => l.Key));
        var pivot = PairPlanner.Plan(c, "es", "fr", OnlySpanish);
        Assert.Equal(PlanProblem.NeedsDownload, pivot.Problem);
        Assert.Equal(new[] { "fr" }, pivot.Missing);
        Assert.Equal(new[] { "esen", "enfr" }, PairPlanner.Plan(c, "es", "fr", _ => true).Legs.Select(l => l.Key));
    }
}
