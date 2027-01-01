using System.Text.Json;

namespace Arctolite.Core.Apps.Translate;

/// <summary>A translation that failed, with what failed (shown to the user instead of a result).</summary>
public sealed class TranslateEngineException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One message back from the engine page: a reply to request <see cref="Id"/> (0 is the page itself).</summary>
public sealed record EngineReply(int Id, bool Ok, string? Text, string? Error, bool Ready);

/// <summary>
/// What Arctolite Translate and its engine page say to each other (JSON over WebView2's web messages), kept free of
/// WPF and WebView2 so it can be tested, and replayed against the real engine in a browser on any OS. Requests:
/// <c>{"id":1,"op":"init","glue":url,"wasm":url}</c>, <c>{"id":2,"op":"translate","legs":[...],"text":"..."}</c>,
/// <c>{"id":3,"op":"forget"}</c>. Replies: <c>{"id":2,"ok":true,"text":"..."}</c> or <c>{"id":2,"ok":false,"error":"..."}</c>.
/// </summary>
public static class EngineProtocol
{
    /// <summary>The virtual host the engine page is served from (a folder mapping, never the network).</summary>
    public const string Host = "engine.translate.arctolite";
    public static readonly string Base = "https://" + Host + "/";

    /// <summary>The address of a file under the store's root, each path segment escaped.</summary>
    public static string Url(string relative, string? baseUrl = null) => (baseUrl ?? Base) + string.Join('/', relative.Split('/').Select(Uri.EscapeDataString));

    /// <summary>Only the engine and the models may be read by the page (the folder also holds its profile and lists).</summary>
    public static bool AllowedUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme != "https" || !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)) return false;
        var path = Uri.UnescapeDataString(u.AbsolutePath);
        if (path.Contains("..") || path.Contains('\\')) return false;
        return path.StartsWith("/engine/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/models/", StringComparison.OrdinalIgnoreCase);
    }

    static string WithId(int id, object message)
    {
        var json = JsonSerializer.Serialize(message);
        return "{\"id\":" + id + "," + json[1..];
    }

    public static string InitRequest(int id, string? baseUrl = null) =>
        WithId(id, new { op = "init", glue = Url("engine/bergamot-translator.js", baseUrl), wasm = Url("engine/bergamot-translator.wasm", baseUrl) });

    public static string ForgetRequest(int id) => WithId(id, new { op = "forget" });

    /// <summary>
    /// The request that translates <paramref name="text"/> through one model, or two chained through English. Throws
    /// when the models don't chain (es→en then en→fr) or a model is missing its files, so a wrong model is never run.
    /// </summary>
    /// <param name="html">Each line is HTML (text escaped, tags closed): the engine keeps the tags where their words go. For web pages.</param>
    public static string TranslateRequest(int id, IReadOnlyList<InstalledPair> legs, string text, string? baseUrl = null, bool html = false)
    {
        if (legs.Count is < 1 or > 2) throw new TranslateEngineException("A translation needs one or two language models.");
        for (int i = 0; i < legs.Count; i++)
        {
            var p = legs[i];
            if (!p.AsModel().Complete) throw new TranslateEngineException($"The {TranslateLanguages.Name(p.From)} → {TranslateLanguages.Name(p.To)} files are incomplete. Delete the language and download it again.");
            if (i > 0 && legs[i - 1].To != p.From) throw new TranslateEngineException($"These models don't chain: {legs[i - 1].From}→{legs[i - 1].To} then {p.From}→{p.To}.");
        }
        if (legs.Count == 2 && legs[0].To != TranslateLanguages.Pivot) throw new TranslateEngineException("Two-step translations go through English.");
        var payload = legs.Select(p => new
        {
            key = p.Key + "@" + p.Version, from = p.From, to = p.To, gemm = p.AsModel().GemmPrecision,
            files = p.Files.Where(f => LanguageCatalog.UsedFileTypes.Contains(f.FileType))
                .ToDictionary(f => f.FileType, f => Url("models/" + p.Key + "/" + ModelStore.SafeName(f.Name), baseUrl)),
        }).ToArray();
        return html ? WithId(id, new { op = "translate", legs = payload, text, html }) : WithId(id, new { op = "translate", legs = payload, text });
    }

    /// <summary>Reads one message from the page (null when it isn't one of ours).</summary>
    public static EngineReply? ParseReply(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var m = d.RootElement;
            if (m.ValueKind != JsonValueKind.Object) return null;
            int id = m.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var n) ? n : -1;
            bool ok = m.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
            string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            bool ready = m.TryGetProperty("ready", out var r) && r.ValueKind == JsonValueKind.True;
            return new EngineReply(id, ok, Str("text"), Str("error"), ready);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The translation in a reply to a translate request, or an exception saying what went wrong: a failure, an answer
    /// with no text, or nothing at all for text that had words in it. Never a placeholder.
    /// </summary>
    public static string TranslationFrom(EngineReply reply, string input)
    {
        if (!reply.Ok) throw new TranslateEngineException(string.IsNullOrWhiteSpace(reply.Error) ? "The translation engine failed without saying why." : reply.Error!);
        if (reply.Text is null) throw new TranslateEngineException("The translation engine answered without a translation.");
        if (reply.Text.Trim().Length == 0 && input.Trim().Length > 0) throw new TranslateEngineException("The translation engine returned an empty translation.");
        return reply.Text;
    }
}

/// <summary>The engine page and its worker (Arctolite's own code; the engine itself is Mozilla's, downloaded).</summary>
public static class EngineScripts
{
    public const string HostHtml = """
<!doctype html>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'self'; script-src 'self' 'unsafe-inline' 'wasm-unsafe-eval'; worker-src 'self'; connect-src 'self'">
<title>Arctolite Translate engine</title>
<script>
"use strict";
let worker = null;
function start() {
  worker = new Worker("engine-worker.js");
  worker.onmessage = e => chrome.webview.postMessage(e.data);
  worker.onerror = e => { e.preventDefault(); chrome.webview.postMessage({ id: 0, ok: false, error: "The translation engine failed: " + (e.message || "unknown error") }); };
}
start();
chrome.webview.addEventListener("message", e => worker.postMessage(e.data));
chrome.webview.postMessage({ id: 0, ok: true, ready: true });
</script>
""";

    // Tested in Chromium against bergamot-translator v0.6.0 with Mozilla's de→en, en→fr and en→ja models (direct,
    // pivot through English, split vocabularies, reload after "forget").
    public const string Worker = """
// Arctolite Translate: the translation worker. Runs Mozilla's Bergamot (Firefox Translations' engine) on this PC.
"use strict";
let bergamot = null, service = null;
const models = new Map();
const ALIGN = { model: 256, lex: 64, vocab: 64, srcvocab: 64, trgvocab: 64 };
const WS = /^(\s*)(.*?)(\s*)$/s;

async function bytes(url) {
  const r = await fetch(url);
  if (!r.ok) throw new Error("Couldn't read " + url + " (" + r.status + ")");
  return r.arrayBuffer();
}

async function init(m) {
  if (bergamot) return;
  importScripts(m.glue);
  const wasmBinary = await bytes(m.wasm);
  bergamot = await new Promise((resolve, reject) => {
    const b = loadBergamot({
      INITIAL_MEMORY: 234291200,
      print: () => {}, printErr: () => {},
      onAbort() { reject(new Error("The translation engine stopped.")); },
      onRuntimeInitialized: async () => { await Promise.resolve(); resolve(b); },
      wasmBinary,
    });
  });
  service = new bergamot.BlockingService({ cacheSize: 0 });
}

function config(gemm) {
  const c = {
    "beam-size": "1", normalize: "1.0", "word-penalty": "0", "max-length-break": "128", "mini-batch-words": "1024",
    workspace: "128", "max-length-factor": "2.0", "skip-cost": "true", "cpu-threads": "0", quiet: "true",
    "quiet-translation": "true", "gemm-precision": gemm, alignment: "soft",
  };
  const pad = "            ";
  let s = "\n";
  for (const [k, v] of Object.entries(c)) s += pad + k + ": " + v + "\n";
  return s + pad;
}

async function model(leg) {
  const have = models.get(leg.key);
  if (have) { have.used = Date.now(); return have.model; }
  const mem = {};
  for (const [type, url] of Object.entries(leg.files)) {
    const buf = await bytes(url);
    const a = new bergamot.AlignedMemory(buf.byteLength, ALIGN[type] || 64);
    a.getByteArrayView().set(new Uint8Array(buf));
    mem[type] = a;
  }
  const vocabs = new bergamot.AlignedMemoryList();
  if (mem.vocab) vocabs.push_back(mem.vocab);
  else if (mem.srcvocab && mem.trgvocab) { vocabs.push_back(mem.srcvocab); vocabs.push_back(mem.trgvocab); }
  else throw new Error("The language files are incomplete.");
  const m = new bergamot.TranslationModel(leg.from, leg.to, config(leg.gemm), mem.model, mem.lex || null, vocabs, null);
  models.set(leg.key, { model: m, used: Date.now() });
  // Keep at most four models in memory (two pivot pairs).
  while (models.size > 4) {
    const [oldest] = [...models.entries()].sort((a, b) => a[1].used - b[1].used)[0];
    try { models.get(oldest).model.delete(); } catch (_) {}
    models.delete(oldest);
  }
  return m;
}

async function translate(m) {
  const ms = [];
  for (const leg of m.legs) ms.push(await model(leg));
  // Line by line, keeping blank lines and the spaces around each line.
  const parts = String(m.text).split("\n").map(l => WS.exec(l));
  const messages = new bergamot.VectorString(), options = new bergamot.VectorResponseOptions();
  const index = [];
  parts.forEach((p, i) => {
    if (p[2].length > 0) { messages.push_back(p[2]); options.push_back({ qualityScores: false, alignment: false, html: m.html === true }); index.push(i); }
  });
  let responses = null;
  try {
    const out = parts.map(p => p[0]);
    if (index.length > 0) {
      responses = ms.length === 1 ? service.translate(ms[0], messages, options) : service.translateViaPivoting(ms[0], ms[1], messages, options);
      index.forEach((li, k) => {
        const p = parts[li], t = responses.get(k).getTranslatedText();
        // Never hand back nothing as if it were a translation: say what failed instead.
        if (typeof t !== "string" || t.trim().length === 0)
          throw new Error("The engine returned no text for \"" + p[2].slice(0, 40) + "\" (" + m.legs.map(l => l.from + "→" + l.to).join(", then ") + "). The language files may be damaged: delete the language and download it again.");
        out[li] = p[1] + t + p[3];
      });
    }
    return out.join("\n");
  } finally {
    messages.delete(); options.delete(); if (responses) responses.delete();
  }
}

let queue = Promise.resolve();
self.onmessage = e => {
  const m = e.data;
  queue = queue.then(async () => {
    try {
      if (m.op === "init") { await init(m); postMessage({ id: m.id, ok: true }); }
      else if (m.op === "translate") { const t0 = performance.now(); const text = await translate(m); postMessage({ id: m.id, ok: true, text, ms: Math.round(performance.now() - t0) }); }
      else if (m.op === "forget") { for (const [k, v] of models) { try { v.model.delete(); } catch (_) {} models.delete(k); } postMessage({ id: m.id, ok: true }); }
      else postMessage({ id: m.id, ok: false, error: "Unknown request." });
    } catch (err) {
      postMessage({ id: m.id, ok: false, error: String(err && err.message || err) });
    }
  });
};
""";
}
