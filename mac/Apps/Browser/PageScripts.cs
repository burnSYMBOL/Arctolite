namespace Arctolite.UI.Browser;

/// <summary>What the browser itself runs in pages, apart from their own scripts: they can neither see it nor talk to the app in its place.</summary>
static class PageScripts
{
    /// <summary>The page's icon, whether something was typed, what a link under the pointer leads to, a playing video.</summary>
    public const string Watch = """
        (() => {
          const post = m => window.webkit.messageHandlers.arctolite.postMessage(m).catch(() => {}), top = window === window.top;
          let typed = false; addEventListener('input', e => { if (!typed && e.isTrusted) { typed = true; post({ t: 'typed' }); } }, true);
          addEventListener('pointerdown', e => { if (e.isTrusted) post({ t: 'here' }); }, { capture: true, passive: true });
          let over = ''; const link = e => { const a = e.target && e.target.closest ? e.target.closest('a[href]') : null, h = a ? String(a.href) : ''; if (h !== over) { over = h; post({ t: 'over', url: h.slice(0, 2000) }); } };
          addEventListener('mouseover', link, { capture: true, passive: true }); document.addEventListener('mouseleave', () => { if (over) { over = ''; post({ t: 'over', url: '' }); } });
          if (!top) return;
          const icon = () => { let best = '', size = -1; for (const l of document.querySelectorAll('link[rel~="icon" i],link[rel="apple-touch-icon" i]')) { const s = parseInt((l.getAttribute('sizes') || '').split('x')[0]) || (/apple/i.test(l.rel) ? 60 : 16); if (/svg/i.test(l.type) || /\.svg($|\?)/i.test(l.href)) continue; if (s > size && s <= 192) { size = s; best = l.href; } } post({ t: 'icon', url: (best || (location.protocol.startsWith('http') ? location.origin + '/favicon.ico' : '')).slice(0, 4000) }); };
          if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', icon, { once: true }); else icon();
          let video = false; const look = () => { const v = [...document.querySelectorAll('video')].some(v => !v.paused && v.readyState > 1); if (v !== video) { video = v; post({ t: 'video', on: v }); } };
          for (const n of ['play', 'pause', 'ended', 'emptied', 'playing']) addEventListener(n, look, true);
        })();
        """;
    /// <summary>Counts matches for "3 of 17" (WebKit marks them but doesn't count).</summary>
    public static string Count(string text, bool exact) => $$"""
        (() => { const q = {{WebPane.Quote(text)}}{{(exact ? "" : ".toLowerCase()")}}; if (!q || !document.body) return 0; let t = document.body.innerText || ''; if (t.length > 5000000) t = t.slice(0, 5000000); {{(exact ? "" : "t = t.toLowerCase();")}} let n = 0, i = -q.length; while ((i = t.indexOf(q, i + q.length)) >= 0 && n < 9999) n++; return n; })()
        """;
    /// <summary>Floats the video that plays (or the biggest one), or takes it back.</summary>
    public const string Pip = """
        (() => { const v = [...document.querySelectorAll('video')].filter(v => v.readyState > 0).sort((a, b) => (b.paused ? 0 : 1e9) + b.clientWidth * b.clientHeight - (a.paused ? 0 : 1e9) - a.clientWidth * a.clientHeight)[0]; if (!v || !v.webkitSetPresentationMode) return false; try { v.removeAttribute('disablepictureinpicture'); v.webkitSetPresentationMode(v.webkitPresentationMode === 'picture-in-picture' ? 'inline' : 'picture-in-picture'); return true; } catch { return false; } })()
        """;
}
