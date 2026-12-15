using System.Net;
using System.Text.Json;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI.Browser;

/// <summary>
/// Reader view (F9, page menu): the page's article without ads, menus or pop-ups, in a calm column over the page, in
/// the browser's look with your text size. Extraction and cleaning are Core's (ReaderView); the cleaned article is
/// shown in a shadow root so the page's styles can't reach it. Pages that refuse injected markup (Trusted Types) get
/// the article in a tab of its own instead.
/// </summary>
public sealed partial class BrowserWindow
{
    const string ReaderCloseScript = "(() => { const r = document.getElementById('arctolite-reader'); if (r) { r.remove(); document.documentElement.style.overflow = r.dataset.ov || ''; return true; } return false; })()";

    async Task ToggleReader()
    {
        var t = _cur;
        if (t?.Core is not { } core || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Toast("Reader view works on web pages."); return; }
        try
        {
            if (await core.ExecuteScriptAsync(ReaderCloseScript) == "true") return; // it was open: closed
            var json = await core.ExecuteScriptAsync("document.documentElement ? document.documentElement.outerHTML : ''");
            var html = JsonSerializer.Deserialize<string>(json) ?? "";
            var url = t.Url;
            var article = await Task.Run(() => ReaderView.Extract(html, url));
            if (article is null) { Toast("Reader view isn't available for this page."); return; }
            var accent = Theme.AccentBrush is SolidColorBrush ab ? ab.Color : Color.FromRgb(0x15, 0xCE, 0xEB);
            var css = ReaderView.Css(LookDark, ShownLook == BrowserLook.Oled, _s.ReaderFontSize, $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}");
            var inner = "<div class=\"bar\"><button data-a=\"smaller\" aria-label=\"Smaller text\">A−</button><button data-a=\"bigger\" aria-label=\"Bigger text\">A+</button><button data-a=\"close\" aria-label=\"Close Reader view\">Done</button></div>" +
                        "<div class=\"col\"><div class=\"site\">" + WebUtility.HtmlEncode(article.Site) + "</div><h1 class=\"title\">" + WebUtility.HtmlEncode(article.Title) + "</h1><div class=\"meta\">" +
                        WebUtility.HtmlEncode((article.Byline.Length > 0 ? article.Byline + " · " : "") + article.Minutes + " min read") + "</div>" + article.Html + "</div>";
            var script = "(() => { try {" +
                "const css = " + JsonSerializer.Serialize(css) + ", html = " + JsonSerializer.Serialize(inner) + ";" +
                "const host = document.createElement('div'); host.id = 'arctolite-reader';" +
                "const root = host.attachShadow({ mode: 'open' });" +
                "let tt = null; if (window.trustedTypes && trustedTypes.createPolicy) { try { tt = trustedTypes.createPolicy('arctolite-reader', { createHTML: s => s }); } catch (e) { } }" +
                "const wrap = document.createElement('div'); wrap.className = 'rv';" +
                "wrap.innerHTML = tt ? tt.createHTML(html) : html;" +
                "try { const sh = new CSSStyleSheet(); sh.replaceSync(css); root.adoptedStyleSheets = [sh]; } catch (e) { const st = document.createElement('style'); st.textContent = css; root.appendChild(st); }" +
                "root.appendChild(wrap);" +
                "let px = " + _s.ReaderFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";" +
                "const close = () => { host.remove(); document.documentElement.style.overflow = host.dataset.ov || ''; removeEventListener('keydown', key, true); };" +
                "const key = e => { if (e.key === 'Escape') { e.preventDefault(); close(); } };" +
                "addEventListener('keydown', key, true);" +
                "wrap.addEventListener('click', e => { const b = e.target.closest && e.target.closest('button'); if (!b) return; const a = b.dataset.a;" +
                "  if (a === 'close') close(); else { px = Math.max(12, Math.min(40, px + (a === 'bigger' ? 2 : -2))); wrap.style.fontSize = px + 'px';" +
                "  if (window.chrome && chrome.webview) chrome.webview.postMessage({ t: 'arctoliteReaderFont', px }); } });" +
                "host.dataset.ov = document.documentElement.style.overflow; document.documentElement.style.overflow = 'hidden';" +
                "(document.body || document.documentElement).appendChild(host); wrap.focus && wrap.focus(); return 'ok'; } catch (e) { return 'fail:' + e; } })()";
            var result = await core.ExecuteScriptAsync(script);
            if (result.Contains("fail", StringComparison.Ordinal))
            {
                // This page won't take it (Trusted Types / CSP): the article in its own tab instead.
                Log.Info("Reader view overlay: " + result);
                var page = "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>" + WebUtility.HtmlEncode(article.Title) +
                           "</title><style>" + css.Replace(":host { all: initial; }", "") + "</style></head><body style=\"margin:0\"><div class=\"rv\">" + inner.Replace("<div class=\"bar\">", "<div class=\"bar\" style=\"display:none\">") + "</div></body></html>";
                var nt = NewTab(null, isPrivate: t.Private);
                if (nt.Init is not null) await nt.Init;
                nt.Core?.NavigateToString(page);
                return;
            }
            SetBars(false);
        }
        catch (Exception ex) { Log.Info("Reader view: " + ex.Message); Toast("Reader view isn't available for this page."); }
    }
}
