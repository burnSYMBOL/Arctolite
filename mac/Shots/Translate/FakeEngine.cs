using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Translate;

namespace Arctolite.Checks;

/// <summary>
/// Stand-ins for what the user would download (nothing real is fetched): an engine file that is a real WebAssembly module
/// with the SIMD steps Bergamot leans on, a loader with Bergamot's own class names, and "models" that are small word lists.
/// Arctolite's real page and worker run them in the real WebKit, so everything but Mozilla's own files is the real thing.
/// </summary>
static class FakeEngine
{
    /// <summary>(memory imported from the loader) dot(a, b, to): i32x4.dot_i16x8_s of two vectors.</summary>
    static readonly byte[] Module =
    [
        0, 0x61, 0x73, 0x6D, 1, 0, 0, 0, 1, 7, 1, 0x60, 3, 0x7F, 0x7F, 0x7F, 0, 2, 0x0F, 1, 3, 0x65, 0x6E, 0x76, 6, 0x6D, 0x65, 0x6D, 0x6F, 0x72, 0x79, 2, 0, 1, 3, 2, 1, 0, 7, 7, 1, 3, 0x64, 0x6F, 0x74, 0, 0,
        0x0A, 0x19, 1, 0x17, 0, 0x20, 2, 0x20, 0, 0xFD, 0, 4, 0, 0x20, 1, 0xFD, 0, 4, 0, 0xFD, 0xBA, 1, 0xFD, 0x0B, 4, 0, 0x0B,
    ];
    /// <summary>The module filled up (with a section WebAssembly skips) to the real engine's size, which is all the app looks at when it starts.</summary>
    static byte[] Wasm()
    {
        var all = new byte[EnginePins.WasmSize]; Module.CopyTo(all, 0); int at = Module.Length, size = all.Length - at - 1 - 5; all[at++] = 0;
        for (int i = 0; i < 5; i++) { all[at++] = (byte)(size & 0x7F | (i < 4 ? 0x80 : 0)); size >>= 7; }
        all[at++] = 3; "pad"u8.CopyTo(all.AsSpan(at)); return all;
    }
    const string Glue = """
        "use strict";
        function loadBergamot(o) {
          const pages = o.INITIAL_MEMORY / 65536, memory = new WebAssembly.Memory({ initial: pages, maximum: 65536 });
          const b = { facts: {} }; let top = 1024;
          b.AlignedMemory = class { constructor(n, align) { top = Math.ceil(top / align) * align; this.at = top; this.n = n; top += n; if (top > memory.buffer.byteLength) memory.grow(Math.ceil((top - memory.buffer.byteLength) / 65536)); } getByteArrayView() { return new Uint8Array(memory.buffer, this.at, this.n); } };
          const List = class { constructor() { this.a = []; } push_back(x) { this.a.push(x); } get(i) { return this.a[i]; } size() { return this.a.length; } delete() {} };
          b.AlignedMemoryList = b.VectorString = b.VectorResponseOptions = List;
          b.TranslationModel = class {
            constructor(from, to, config, model, lex, vocabs) {
              if (!/gemm-precision: int8shift/.test(config) || !vocabs.size()) throw new Error("bad settings");
              this.to = to; this.words = JSON.parse(new TextDecoder().decode(model.getByteArrayView()).trim());
            } delete() { this.words = null; }
          };
          const one = (m, s) => {
            if (s.includes("BREAK")) throw new Error("The model broke.");
            if (s.includes("HANG")) for (;;) {}
            if (s.includes("SILENT")) return "";
            return m.words[s] ?? s.split(/([\p{L}\p{M}']+)/u).map(w => { const k = m.words[w.toLowerCase()]; return k === undefined ? w : w[0] === w[0].toUpperCase() ? k[0].toUpperCase() + k.slice(1) : k; }).join("");
          };
          b.BlockingService = class {
            translate(m, list) { const r = new List(); for (const s of list.a) r.push_back({ getTranslatedText: () => one(m, s) }); return r; }
            translateViaPivoting(a, c, list) { const r = new List(); for (const s of list.a) r.push_back({ getTranslatedText: () => one(c, one(a, s)) }); return r; }
          };
          WebAssembly.instantiate(o.wasmBinary, { env: { memory } }).then(r => {
            const v = new Int16Array(memory.buffer, 0, 24); for (let i = 0; i < 8; i++) { v[i] = i + 1; v[i + 8] = 100; }
            r.instance.exports.dot(0, 16, 32); const d = new Int32Array(memory.buffer, 32, 4);
            if (d.join() !== "300,700,1100,1500") o.onAbort(); else o.onRuntimeInitialized();
          }, e => { postMessage({ id: 0, ok: false, error: String(e) }); });
          return b;
        }
        """;

    static string Hash(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    public static readonly Dictionary<string, Dictionary<string, string>> Words = new()
    {
        ["esen"] = new() { ["¿dónde está la estación?"] = "Where is the station?", ["¿Dónde está la estación?"] = "Where is the station?", ["hola"] = "hello", ["amigo"] = "friend", ["hola amigo"] = "hello friend", ["gracias"] = "thank you", ["el tren sale a las nueve"] = "the train leaves at nine", ["El tren sale a las nueve"] = "The train leaves at nine", ["Menú del día"] = "Menu of the day", ["Sopa de pescado"] = "Fish soup", ["Pollo asado con patatas"] = "Roast chicken with potatoes", ["Salida de emergencia"] = "Emergency exit" },
        ["enes"] = new() { ["Where is the station?"] = "¿Dónde está la estación?", ["hello"] = "hola", ["friend"] = "amigo", ["thank"] = "gracias", ["The train leaves at nine"] = "El tren sale a las nueve", ["Contract"] = "Contrato", ["the"] = "el", ["and"] = "y", ["house"] = "casa", ["is"] = "es", ["old"] = "vieja", ["paragraph"] = "párrafo", ["This"] = "Este", ["this"] = "este" },
        ["deen"] = new() { ["Wo ist der Bahnhof?"] = "Where is the station?", ["guten"] = "good", ["morgen"] = "morning" },
        ["ende"] = new() { ["Where is the station?"] = "Wo ist der Bahnhof?", ["hello"] = "hallo", ["friend"] = "Freund" },
        ["aren"] = new() { ["مرحبا"] = "hello" }, ["enar"] = new() { ["hello"] = "مرحبا", ["house"] = "بيت", ["old"] = "قديم" },
        ["jaen"] = new() { ["駅はどこですか"] = "Where is the station?" }, ["enja"] = new() { ["Where is the station?"] = "駅はどこですか", ["house"] = "家" },
    };
    /// <summary>A pair's files: the word list, padded so that sizes look like something, and a vocabulary.</summary>
    static List<(RemoteFile File, byte[] Data)> Files(string key)
    {
        var from = key[..2]; var to = key[2..]; byte[] M(object o, int n) { var b = JsonSerializer.SerializeToUtf8Bytes(o); var all = new byte[n]; Array.Fill(all, (byte)' '); b.CopyTo(all, 0); return all; }
        (RemoteFile, byte[]) F(string type, string name, byte[] d) => (new RemoteFile(name, type, "models/" + name, d.Length, Hash(d)), d);
        return [F("model", $"model.{key}.intgemm.alphas.bin", M(Words[key], 700_000 + key[0] * 1000)), F("vocab", $"vocab.{key}.spm", M(new { }, 90_000))];
    }
    static string Record(string key, RemoteFile f) => JsonSerializer.Serialize(new { id = f.Name, name = f.Name, version = "2.0", fileType = f.FileType, fromLang = key[..2], toLang = key[2..], filter_expression = "", attachment = new { hash = f.Sha256, size = f.Size, filename = f.Name, location = f.Location, mimetype = "application/octet-stream" } });

    public static string ModelsJson() => "{\"data\":[" + string.Join(",", Words.Keys.SelectMany(k => Files(k).Select(f => Record(k, f.File)))) + "]}";
    public static void PutCatalog(ModelStore s, bool old = false)
    {
        Directory.CreateDirectory(s.CatalogDir); File.WriteAllText(s.CatalogFile, ModelsJson()); File.WriteAllText(s.ServerFile, "{}"); File.WriteAllText(s.WasmRecordsFile, "{\"data\":[]}");
        if (old) File.SetLastWriteTimeUtc(s.CatalogFile, DateTime.UtcNow.AddDays(-9));
    }
    public static void PutEngine(ModelStore s)
    {
        Directory.CreateDirectory(s.EngineDir); File.WriteAllBytes(s.WasmPath, Wasm()); var g = Encoding.UTF8.GetBytes(Glue); var all = new byte[EnginePins.GlueSize]; Array.Fill(all, (byte)'\n'); g.CopyTo(all, 0); File.WriteAllBytes(s.GluePath, all);
    }
    public static void PutLanguage(ModelStore s, string code)
    {
        foreach (var key in new[] { code + "en", "en" + code })
        {
            Directory.CreateDirectory(s.PairDir(key)); var files = Files(key); foreach (var (f, d) in files) File.WriteAllBytes(Path.Combine(s.PairDir(key), f.Name), d);
            File.WriteAllText(Path.Combine(s.PairDir(key), "ready.json"), JsonSerializer.Serialize(new InstalledPair(key[..2], key[2..], "2.0", files.Select(f => f.File).ToList(), DateTimeOffset.Now)));
        }
    }

    /// <summary>Mozilla's servers, made up: the lists and the files, slowly if asked to.</summary>
    public sealed class Server : HttpMessageHandler
    {
        public bool Offline, Broken; public int DelayMs; public readonly List<string> Asked = new(); public string Agent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var u = r.RequestUri!.ToString(); lock (Asked) Asked.Add(u); Agent = r.Headers.UserAgent.ToString(); if (Offline) throw new HttpRequestException("No connection (made up)");
            byte[]? d = u.EndsWith("/v1/") ? "{}"u8.ToArray() : u.Contains("translations-models/") ? Encoding.UTF8.GetBytes(ModelsJson()) : u.Contains("translations-wasm/") ? "{\"data\":[]}"u8.ToArray() : Words.Keys.SelectMany(Files).FirstOrDefault(f => u.EndsWith("/" + f.File.Name)).Data;
            if (d is null) return new(System.Net.HttpStatusCode.NotFound); if (Broken) { d = d.ToArray(); d[^1] ^= 1; }
            return new(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new Slow(d, DelayMs, ct)) };
        }
        sealed class Slow(byte[] d, int ms, CancellationToken stop) : MemoryStream(d) { public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { if (ms > 0) await Task.Delay(ms, stop); return await base.ReadAsync(b, ct); } }
    }
}
