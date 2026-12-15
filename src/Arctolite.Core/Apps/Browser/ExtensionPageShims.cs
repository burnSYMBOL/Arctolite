using System.Text.Json;

namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// A small script run first in an extension's panel (its toolbar popup) when Arctolite shows it. WebView2 can only
/// show an extension page as a tab of its own, so to the extension "the active tab in this window" is the panel itself,
/// and the panel is "a tab". Password managers (Bitwarden) then can't see which site you're on. The shim answers those
/// questions the way Chrome would for a real popup: the active tab is the page you opened the panel from; the panel isn't
/// a tab; the window is the browser's. Opening a new window ("pop out") is handed to Arctolite.
/// </summary>
public static class ExtensionPageShims
{
    /// <summary>The script, with the page you came from and the browser window's place on screen filled in.</summary>
    public static string PopupShim(string? targetUrl, bool popout, double left, double top, double width, double height)
    {
        var cfg = JsonSerializer.Serialize(new
        {
            url = targetUrl ?? "",
            popout,
            win = new { left = (int)Math.Round(left), top = (int)Math.Round(top), width = (int)Math.Round(width), height = (int)Math.Round(height) },
        });
        return "(() => { const T = " + cfg + ";\n" + Body;
    }

    const string Body = """
          if (window.__arctoliteShim) return; window.__arctoliteShim = 1;
          const c = globalThis.chrome; if (!c || !c.tabs) return;
          const define = (o, k, v) => { try { o[k] = v; if (o[k] === v) return; } catch (e) {} try { Object.defineProperty(o, k, { value: v, configurable: true, writable: true }); } catch (e) {} };
          const call = (fn, self, args) => new Promise((resolve, reject) => {
            try { fn.apply(self, [...args, r => { const e = c.runtime && c.runtime.lastError; e ? reject(new Error(e.message)) : resolve(r); }]); } catch (e) { reject(e); }
          });
          const split = args => { args = [...args]; const cb = typeof args[args.length - 1] === 'function' ? args.pop() : null; return [args, cb]; };
          const answer = (p, cb) => { if (cb) { p.then(r => cb(r), () => cb(undefined)); return; } return p; };
          const W = c.windows && c.windows.WINDOW_ID_CURRENT !== undefined ? c.windows.WINDOW_ID_CURRENT : -2;
          const origQuery = c.tabs.query;
          const wantsActive = q => q && q.active === true && (q.currentWindow === true || q.lastFocusedWindow === true || q.windowId === W);
          const pick = all => {
            const m = (all || []).filter(t => T.url && (t.url === T.url || t.pendingUrl === T.url));
            m.sort((a, b) => (b.lastAccessed || 0) - (a.lastAccessed || 0));
            return m[0] || null;
          };
          define(c.tabs, 'query', function (...a) {
            const [args, cb] = split(a); const q = args[0] || {};
            const p = (async () => {
              if (wantsActive(q) && T.url) { try { const t = pick(await call(origQuery, c.tabs, [{}])); if (t) return [t]; } catch (e) {} }
              return call(origQuery, c.tabs, [q]);
            })();
            return answer(p, cb);
          });
          if (!T.popout && c.tabs.getCurrent) define(c.tabs, 'getCurrent', function (...a) { const [, cb] = split(a); return answer(Promise.resolve(undefined), cb); });
          if (c.windows) {
            const fake = () => ({ id: 1, focused: true, top: T.win.top, left: T.win.left, width: T.win.width, height: T.win.height, incognito: false, type: 'normal', state: 'normal', alwaysOnTop: false, tabs: [] });
            for (const k of ['get', 'getCurrent', 'getLastFocused']) {
              const orig = c.windows[k]; if (typeof orig !== 'function') continue;
              define(c.windows, k, function (...a) {
                const [args, cb] = split(a);
                const p = call(orig, c.windows, args).then(w => w && typeof w.left === 'number' ? w : fake(), () => fake());
                return answer(p, cb);
              });
            }
            const origCreate = c.windows.create;
            const host = window.chrome && window.chrome.webview;
            if (host && typeof host.postMessage === 'function') {
              define(c.windows, 'create', function (...a) {
                const [args, cb] = split(a); const o = args[0] || {};
                const url = Array.isArray(o.url) ? o.url[0] : o.url;
                const abs = url ? new URL(url, location.href).href : '';
                host.postMessage({ t: 'arctolite-window', url: abs, popup: o.type === 'popup', width: o.width || 0, height: o.height || 0 });
                return answer(Promise.resolve(Object.assign(fake(), { id: 2, type: o.type || 'normal', width: o.width || 380, height: o.height || 600 })), cb);
              });
            } else if (typeof origCreate !== 'function') {
              define(c.windows, 'create', function (...a) { const [, cb] = split(a); return answer(Promise.resolve(fake()), cb); });
            }
          }
        })();
        """;

    /// <summary>Measures the panel's page (Chrome sizes a popup to its content).</summary>
    public const string MeasureScript =
        "(() => { const d = document.documentElement, b = document.body; if (!b) return [0, 0]; return [Math.max(d.scrollWidth, b.scrollWidth, b.offsetWidth), Math.max(d.scrollHeight, b.scrollHeight, b.offsetHeight)]; })()";

    /// <summary>
    /// Which address a panel's "open a window" request becomes in Arctolite: a pop-out panel window (an extension page of
    /// that same extension), a tab (a web page or another of its pages), or nothing.
    /// </summary>
    public static (string kind, string url)? RouteWindow(string? url, bool popupType, string extensionId)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        if (u.Scheme is "http" or "https") return ("tab", u.ToString());
        if (u.Scheme is "chrome-extension" or "extension")
        {
            if (!string.Equals(u.Host, extensionId, StringComparison.OrdinalIgnoreCase)) return null; // only its own pages
            bool popout = popupType || u.Query.Contains("uilocation=popout", StringComparison.OrdinalIgnoreCase);
            return (popout ? "popout" : "tab", u.ToString());
        }
        return null;
    }
}
