using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Translate;
using Arctolite.UI.Apps.Translate;

namespace Arctolite.Services.Browser;

/// <summary>
/// Translation on this Mac: Arctolite Translate's engine and the languages downloaded there. Nothing is fetched and nothing
/// leaves the Mac. The engine starts with the first translation and ends when it hasn't been needed for a while.
/// </summary>
static class HomeTranslator
{
    static ModelStore? _store; static BergamotEngine? _engine; static DispatcherTimer? _rest;
    static ModelStore Store => _store ??= new(AppHost.DataDir(ArctoliteApps.Get("translate")));
    /// <summary>For the checks: everything as after a restart.</summary>
    internal static void Forget() { _rest?.Stop(); _engine?.Dispose(); _engine = null; _store = null; }
    internal static bool Running => _engine is not null; internal static TimeSpan RestAfter { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>The languages that are here (their codes). Reads the disk: not on the UI thread.</summary>
    public static IReadOnlyList<string> Languages() { try { return Store.EngineReady ? Store.InstalledLanguages() : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    /// <summary>The models that lead from one language to another, or null when one isn't here. Reads the disk.</summary>
    public static IReadOnlyList<InstalledPair>? Way(string from, string to)
    {
        if (from == to || !Store.EngineReady) return null; if (Store.Installed(from + to) is { } direct) return [direct]; const string en = TranslateLanguages.Pivot;
        return from != en && to != en && Store.Installed(from + en) is { } a && Store.Installed(en + to) is { } b ? [a, b] : null;
    }
    /// <summary>The likeliest language of a text ("" when it can't be told). A downloaded one wins when it's close.</summary>
    public static string Guess(string text, IReadOnlyCollection<string> here, string to) => LanguageDetector.DetectSource(text, null, here, to) is { Confidence: > 0.12 } g ? g.Code : "";

    public static async Task<string> Translate(IReadOnlyList<InstalledPair> way, string text, bool html = false)
    {
        WebPane.OwnPagesOnlyWhereAllowed = true; _rest?.Stop(); _engine ??= new(Store); try { return await _engine.TranslateAsync(way, text, html); }
        finally { if (_rest is null) { _rest = new(); _rest.Tick += (_, _) => { _rest.Stop(); _engine?.Dispose(); _engine = null; }; } _rest.Interval = RestAfter; if (_engine is not null) _rest.Start(); }
    }
}

/// <summary>A tab's page being shown in another language.</summary>
sealed class PageTranslation { public string From = "", To = ""; public bool On = true, Busy, Stopped; public int Done; public string? Trouble; public IReadOnlyList<InstalledPair> Way = []; }

/// <summary>
/// The page's side of it, in the browser's own world: finds the words, gives them out (what's on screen first), puts the
/// translation in their place, and keeps the page's own words to go back. The page's elements stay as they are; only text changes.
/// </summary>
static class PageWords
{
    public const string Script = """
        (() => {
          if (window.__arcWords) return; const NO = 'script,style,noscript,template,textarea,code,pre,kbd,samp,svg,math,iframe,[translate="no"],.notranslate,[contenteditable=""],[contenteditable="true"],[contenteditable="plaintext-only"]';
          const kept = new Map(), blocks = [], letter = /\p{L}/u; let on = false, watch = null, told = 0; const isAttr = x => !(x instanceof Node);
          const get = x => isAttr(x) ? x.e.getAttribute(x.a) || '' : x.data, set = (x, v) => { if (isAttr(x)) x.e.setAttribute(x.a, v); else x.data = v; };
          const attrs = new WeakMap(); const attrOf = (e, a) => { let m = attrs.get(e); if (!m) attrs.set(e, m = {}); return m[a] ||= { e, a }; };
          const inline = e => { const d = getComputedStyle(e).display; return d.startsWith('inline') && d !== 'inline-block' && d !== 'inline-flex' && d !== 'inline-grid' || d === 'contents'; };
          const fresh = x => { const k = kept.get(x), v = get(x); return !(k && (v === k.mine || v === k.own && k.queued)); };
          const add = l => { l = l.filter(x => get(x).length < 6000); if (!l.some(x => letter.test(get(x)))) return 0; for (const x of l) kept.set(x, { own: get(x), mine: null, queued: true }); blocks.push({ l, done: false }); return 1; };
          const collect = root => {
            if (!root) return 0; if (root.nodeType === 3) root = root.parentNode; if (!root || root.nodeType !== 1 && root.nodeType !== 9 || root.closest && root.closest(NO)) return 0; let n = 0, run = [], home = null; const end = () => { if (run.length) n += add(run); run = []; };
            const w = document.createTreeWalker(root, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT, { acceptNode: x => x.nodeType === 1 && x.matches(NO) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT });
            for (let x = w.nextNode(), i = 0; x && i < 200000; x = w.nextNode(), i++) {
              if (x.nodeType === 1) { if (x.tagName === 'BR') end(); for (const a of ['placeholder', 'title', 'alt', 'aria-label']) if (x.hasAttribute(a)) { const o = attrOf(x, a); if (fresh(o) && letter.test(get(o))) n += add([o]); } if (x.tagName === 'INPUT' && /^(submit|button|reset)$/.test(x.type) && x.hasAttribute('value')) { const o = attrOf(x, 'value'); if (fresh(o) && letter.test(get(o))) n += add([o]); } continue; }
              if (!x.data.trim()) continue; if (!fresh(x)) continue; let b = x.parentElement; while (b && b !== document.body && inline(b)) b = b.parentElement; if (b !== home) { end(); home = b; } run.push(x);
            }
            end(); return n;
          };
          const at = b => { const x = b.l[0], e = isAttr(x) ? x.e : x.parentElement; if (!e || !e.isConnected) return null; const r = e.getBoundingClientRect(); return r.width || r.height ? r.top : 1e9; };
          const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\s+/g, ' '); const raw = s => s.replace(/&nbsp;/g, ' ').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#0?39;|&apos;/g, "'").replace(/&amp;/g, '&');
          const put = (x, v) => { const k = kept.get(x); if (!k) return; if (!on || get(x) !== k.own) return; const a = /^\s*/.exec(k.own)[0], z = /\s*$/.exec(k.own)[0]; k.mine = a + v.trim() + z; k.queued = false; set(x, k.mine); };
          window.__arcWords = {
            sample() { const t = (document.body ? document.body.innerText : '').replace(/\s+/g, ' ').slice(0, 3000); return { lang: document.documentElement.lang || (document.querySelector('meta[http-equiv="content-language" i]') || {}).content || '', text: t, no: document.documentElement.matches('[translate="no"],.notranslate') || !!document.querySelector('meta[name="google" i][content="notranslate" i]') }; },
            start() { on = true; if (!blocks.length) collect(document.body); else for (const [x, k] of kept) if (k.mine !== null && get(x) === k.own) set(x, k.mine);
              if (!watch) { const more = new Set(); let timer = 0; watch = new MutationObserver(l => { if (!on) return; for (const m of l) { if (m.type === 'childList') m.addedNodes.forEach(x => (x.nodeType === 1 || x.nodeType === 3) && more.add(x)); else if (fresh(m.target)) more.add(m.target); } if (more.size && !timer) timer = setTimeout(() => { timer = 0; let n = 0; for (const x of [...more].slice(0, 3000)) if (x.isConnected) n += collect(x); more.clear(); if (n) webkit.messageHandlers.arctolite.postMessage({ t: 'words' }).catch(() => {}); }, 350); }); }
              watch.observe(document.documentElement, { childList: true, characterData: true, subtree: true }); return blocks.filter(b => !b.done).length; },
            next(max) { const l = []; for (const b of blocks) if (!b.done && !b.out) { const y = at(b); if (y === null) { b.done = true; continue; } l.push([y < -200 ? 1e6 - y : y, b]); } l.sort((a, b) => a[0] - b[0]); const out = []; let n = 0; for (const [, b] of l) { const h = b.l.length === 1 ? esc(get(b.l[0]).trim()) : b.l.map((x, i) => `<b id="${i}">${esc(get(x))}</b>`).join(''); if (out.length && n + h.length > max) break; b.out = true; n += h.length; out.push({ i: blocks.indexOf(b), h, p: b.l.length === 1 ? null : b.l.map(x => get(x).replace(/\s+/g, ' ').trim()) }); if (out.length > 120) break; } return out; },
            /* One block's translation: false when its pieces came back in another order, or one got lost (then it's done piece by piece). */
            put(i, h) { const b = blocks[i]; if (!b) return true; if (b.l.length === 1) { put(b.l[0], raw(h.replace(/<[^>]*>/g, ''))); b.done = true; return true; } const got = b.l.map(() => ''); let now = -1, open = -1, lead = ''; for (const m of h.matchAll(/<b id="?(\d+)"?\s*>|<\/b>|<[^>]*>|[^<]+/g)) { if (m[1] !== undefined) { const n = +m[1]; if (n < now || n >= got.length) return false; now = open = n; if (lead) { got[n] += lead; lead = ''; } } else if (m[0] === '</b>') open = -1; else if (m[0][0] !== '<') { const s = raw(m[0]); if (now < 0) lead += s; else got[now] += s; } } if (got.some((s, n) => !s.trim() && letter.test(get(b.l[n])))) return false; b.l.forEach((x, n) => { const k = kept.get(x); if (!k || get(x) !== k.own || !on) return; k.mine = got[n]; if (n === 0) k.mine = /^\s*/.exec(k.own)[0] + k.mine.trimStart(); if (n === got.length - 1) k.mine = k.mine.trimEnd() + /\s*$/.exec(k.own)[0]; k.queued = false; set(x, k.mine); }); b.done = true; return true; },
            all(l) { return l.filter(([i, h]) => !this.put(i, h)).map(x => x[0]); },
            pieces(i, l) { const b = blocks[i]; if (!b) return; b.l.forEach((x, n) => { if (l[n]) put(x, l[n]); }); b.done = true; }, skip(i) { if (blocks[i]) blocks[i].done = true; },
            back() { on = false; if (watch) watch.disconnect(); for (const [x, k] of kept) if (k.mine !== null && get(x) === k.mine) set(x, k.own); for (const b of blocks) if (!b.done) b.out = false; return true; }, forget() { this.back(); kept.clear(); blocks.length = 0; }
          };
        })();
        """;
    public sealed record Piece(int i, string h, List<string>? p);
}
