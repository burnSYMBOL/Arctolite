namespace Arctolite.UI;

public sealed partial class WebPane
{
    /// <summary>
    /// navigator.geolocation through the app (WebKit in an app asks nobody). The page's half only passes on questions as
    /// events; whether and what to answer is decided by the app, which knows the real site from WebKit.
    /// </summary>
    const string WherePage = """
        (() => {
          if (!window.isSecureContext && !/^(localhost|127\.0\.0\.1)$/.test(location.hostname)) return; const waiting = new Map(), watches = new Map(); let n = 0;
          const D = document, on = D.addEventListener.bind(D), send = D.dispatchEvent.bind(D), CE = CustomEvent;
          on('arctolite-where-is', e => { let d; try { d = JSON.parse(e.detail); } catch { return; } const w = waiting.get(d.id); if (!w) return; waiting.delete(d.id); if (d.lat !== undefined) w[0] && w[0]({ coords: { latitude: d.lat, longitude: d.lon, accuracy: d.acc, altitude: null, altitudeAccuracy: null, heading: null, speed: null }, timestamp: Date.now() }); else w[1] && w[1]({ code: d.code, message: d.code === 1 ? 'User denied Geolocation' : 'Position unavailable', PERMISSION_DENIED: 1, POSITION_UNAVAILABLE: 2, TIMEOUT: 3 }); });
          const ask = (ok, no) => { const id = ++n; waiting.set(id, [ok, no]); send(new CE('arctolite-where', { detail: String(id) })); return id; };
          const g = { getCurrentPosition(ok, no) { ask(ok, no); }, watchPosition(ok, no) { return ask(ok, no); }, clearWatch(id) { waiting.delete(id); } };
          try { Object.defineProperty(Navigator.prototype, 'geolocation', { get: () => g, configurable: true }); } catch {}
        })();
        """;
    const string WhereInside = """
        document.addEventListener('arctolite-where', async e => { const id = Number(e.detail); let r = null; try { r = await window.webkit.messageHandlers.arctolite.postMessage({ t: 'where' }); } catch {} document.dispatchEvent(new CustomEvent('arctolite-where-is', { detail: JSON.stringify(Object.assign({ id }, r || { code: 1 })) })); });
        """;
    /// <summary>
    /// Pages may ask where the Mac is: each question arrives as <see cref="Inside"/> with {"t":"where"}. Answer {"code":1} (no),
    /// {"code":2} (not known) or {"lat":…,"lon":…,"acc":…}. (Again after <see cref="ClearScripts"/>.)
    /// </summary>
    public void LetAskWhere() { AddScript(WherePage, World.Page, allFrames: false); AddScript(WhereInside, World.Inside, allFrames: false); }
}
