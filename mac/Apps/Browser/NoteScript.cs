namespace Arctolite.UI.Browser;

/// <summary>The web's Notification for pages: a half in the page that looks like the real one, and a half apart from it that alone can talk to the app and knows real clicks.</summary>
static class NoteScript
{
    /// <param name="start">"site\nanswer" known before the page opens, or "".</param>
    public static string Page(string start) { var at = start.Split('\n'); return PageHalf.Replace("__SITE__", WebPane.Quote(at[0])).Replace("__STATE__", WebPane.Quote(at.Length > 1 ? at[1] : "")); }
    const string PageHalf = """
        (() => {
          const safe = window.isSecureContext || /^(localhost|127\.0\.0\.1)$/.test(location.hostname), site = __SITE__, known = __STATE__;
          let state = !safe || !/^https?:$/.test(location.protocol) ? 'denied' : known && (site === '*' || site === location.origin) ? known : 'default', n = 0;
          const D = document, on = D.addEventListener.bind(D), send = D.dispatchEvent.bind(D), CE = CustomEvent, E = Event, J = JSON.stringify, P = JSON.parse, asks = new Map(), live = new Map(), watch = new Set();
          const tell = m => send(new CE('arctolite-note', { detail: J(m) }));
          const fire = (o, type) => { const e = new E(type, { cancelable: true }); o.dispatchEvent(e); const f = o['on' + type]; if (typeof f === 'function') try { f.call(o, e); } catch (x) { setTimeout(() => { throw x; }); } };
          on('arctolite-note-is', e => {
            let d; try { d = P(e.detail); } catch { return; }
            if (d.state) { const was = state; if (/^(granted|denied|default)$/.test(d.state)) state = d.state; if (was !== state) for (const s of watch) fire(s, 'change'); const f = asks.get(d.id); if (f) { asks.delete(d.id); f(state); } return; }
            const o = live.get(d.id); if (!o) return; if (d.what === 'close' || d.what === 'error') live.delete(d.id); fire(o, d.what);
          });
          const fields = new WeakMap(), no = () => new TypeError('Illegal invocation');
          class Notification extends EventTarget {
            constructor(title, options) {
              if (!arguments.length) throw new TypeError("Failed to construct 'Notification': 1 argument required."); super(); const o = options || {}, id = ++n, s = v => v === undefined || v === null ? '' : String(v);
              const f = { id, title: String(title), body: s(o.body), tag: s(o.tag), icon: s(o.icon), image: s(o.image), badge: s(o.badge), lang: s(o.lang), dir: s(o.dir) || 'auto', silent: o.silent === undefined ? null : !!o.silent, requireInteraction: !!o.requireInteraction, renotify: !!o.renotify, data: o.data === undefined ? null : o.data, timestamp: Number(o.timestamp) || Date.now(), actions: [] }; fields.set(this, f);
              this.onclick = this.onshow = this.onclose = this.onerror = null; live.set(id, this); if (state !== 'granted') setTimeout(() => { live.delete(id); fire(this, 'error'); }); else tell({ do: 'show', id, title: f.title.slice(0, 500), body: f.body.slice(0, 2000), tag: f.tag.slice(0, 300), silent: !!f.silent });
            }
            close() { const f = fields.get(this); if (!f) throw no(); tell({ do: 'close', id: f.id }); }
            static get permission() { return state; } static get maxActions() { return 0; }
            static requestPermission(then) { return new Promise(ok => { const id = ++n; asks.set(id, s => { if (typeof then === 'function') try { then(s); } catch {} ok(s); }); tell({ do: 'ask', id }); }); }
          }
          for (const k of ['title', 'body', 'tag', 'icon', 'image', 'badge', 'lang', 'dir', 'silent', 'requireInteraction', 'renotify', 'data', 'timestamp', 'actions']) Object.defineProperty(Notification.prototype, k, { get() { const f = fields.get(this); if (!f) throw no(); return f[k]; }, enumerable: true, configurable: true });
          try { Object.defineProperty(window, 'Notification', { value: Notification, writable: true, configurable: true, enumerable: false }); } catch {}
          try { const real = Permissions.prototype.query; Permissions.prototype.query = function (d) { if (!d || d.name !== 'notifications') return real.apply(this, arguments); const s = new EventTarget(); s.onchange = null; Object.defineProperties(s, { state: { get: () => state === 'default' ? 'prompt' : state }, name: { value: 'notifications' } }); watch.add(s); return Promise.resolve(s); }; } catch {}
          try { ServiceWorkerRegistration.prototype.showNotification = function (t, o) { return state === 'granted' ? new Promise((ok, bad) => { const x = new Notification(t, o); x.onshow = () => ok(); x.onerror = () => bad(new TypeError('Not shown')); }) : Promise.reject(new TypeError('No notification permission has been granted for this origin.')); }; } catch {}
        })();
        """;
    public const string Inside = """
        (() => {
          const h = window.webkit.messageHandlers.arctolite, post = m => h.postMessage(m), D = document, names = new Map(), shut = new Set(); let real = -1e9;
          for (const k of ['pointerup', 'mouseup', 'touchend', 'keydown']) addEventListener(k, e => { if (e.isTrusted) real = performance.now(); }, { capture: true, passive: true });
          const back = o => D.dispatchEvent(new CustomEvent('arctolite-note-is', { detail: JSON.stringify(o) }));
          D.addEventListener('arctolite-note', async e => {
            let m; try { m = JSON.parse(e.detail); } catch { return; } if (!m) return; const id = m.id;
            if (m.do === 'ask') { const click = performance.now() - real < 5000; real = -1e9; let r = null; try { r = await post({ t: 'noteask', click }); } catch {} back({ id, state: r && r.state || 'default' }); }
            else if (m.do === 'close') { if (names.has(id)) post({ t: 'noteclose', id: names.get(id) }).catch(() => {}); else shut.add(id); }
            else if (m.do === 'show') {
              let r = null; try { r = await post({ t: 'note', title: String(m.title), text: String(m.body), tag: String(m.tag), silent: !!m.silent }); } catch {} if (!r || !r.id) { back({ id, what: 'error' }); return; }
              names.set(id, r.id); back({ id, what: 'show' }); if (shut.delete(id)) post({ t: 'noteclose', id: r.id }).catch(() => {});
              for (;;) { let w = null; try { w = await post({ t: 'notewait', id: r.id }); } catch {} if (!w || !w.what) break; back({ id, what: w.what }); if (w.what === 'close') break; } names.delete(id);
            }
          });
        })();
        """;
}
