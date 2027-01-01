namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// What lies over an ebook's page: a footnote where its number was clicked, and a picture seen large. Both are part of
/// the page itself (in a shadow root beside the body, so the book's text, its places and its highlights don't change).
/// A link within a chapter is told to the app first, so there's a way back from it.
/// </summary>
static class PageNotes
{
    /// <summary>Runs before the page's other scripts: what's clicked in here never turns a page.</summary>
    public const string Script = """
(function () {
  if (location.hostname !== 'book.arctolite' || window.arcOver) return;
  var O = window.arcOver = { what: '', auto: false }, host = null, root = null, box = null, still = false, down = null, pic = null, view = null;
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { } }
  function make(tag, css, text) { var n = document.createElementNS('http://www.w3.org/1999/xhtml', tag); if (css) n.style.cssText = css; if (text) n.textContent = text; return n; }
  function path(e) { return e.composedPath ? e.composedPath() : [e.target]; }
  function name(n) { return String(n.localName || '').toLowerCase(); }
  function inside(e) { return !!host && path(e).indexOf(host) >= 0; }
  function kind(n) { return n && n.getAttribute ? ((n.getAttributeNS('http://www.idpf.org/2007/ops', 'type') || '') + ' ' + (n.getAttribute('epub:type') || '') + ' ' + (n.getAttribute('role') || '')).toLowerCase() : ''; }
  function told(what) { O.what = what; post({ type: 'over', what: what }); }
  O.shut = function () { if (!host) return false; host.remove(); host = root = box = view = null; told(''); return true; };
  function open(what, label) {
    O.shut(); host = make('div', 'all:initial;position:fixed;left:0;top:0;width:0;height:0;z-index:2147483000;'); root = host.attachShadow({ mode: 'open' }); O.root = root; document.documentElement.appendChild(host);
    box = make('div'); box.setAttribute('role', 'dialog'); box.setAttribute('aria-label', label); root.appendChild(box); told(what);
  }
  function button(text, act, label) {
    var b = make('button', 'all:unset;box-sizing:border-box;min-width:40px;height:38px;padding:0 14px;border-radius:19px;text-align:center;font:600 14px -apple-system,sans-serif;color:inherit;background:rgba(127,127,127,.2);cursor:default;', text);
    b.setAttribute('data-act', act); b.setAttribute('aria-label', label || text); return b;
  }

  // ── footnotes ──
  // A link is a note's when the book says so, or when it's only a number or a sign and leads to something short.
  function marked(a) { return /noteref/.test(kind(a)) || /noteref/.test(kind(a.parentNode)); }
  function number(a) {
    var t = (a.textContent || '').trim(); if (!/^[\[(]?(\d{1,4}|[*†‡§¶]{1,4}|[a-z]|[ivx]{1,6})[\])]?[.:]?$/i.test(t) || /backlink/.test(kind(a))) return false;
    var p = a.closest('p,li,dd,dt,div,aside,td'), all = p ? (p.textContent || '').trim() : ''; return !(all.indexOf(t) === 0 && all.length > t.length); // (at the start of a line it's the note's own number, leading back)
  }
  var NOTE = /(foot|end|rear)note(?!s)/;
  function note(doc, id, a, sure) {
    var el = doc.getElementById(id) || doc.getElementsByName(id)[0]; if (!el) return null; var typed = null, n;
    for (n = el; n && n.nodeType === 1; n = n.parentNode) if (NOTE.test(kind(n))) { typed = n; break; }
    var b = typed || el; if (!typed) { var usual = 'p,li,dd,dt,aside,td,blockquote,div,section'; while (b && !(b.matches(usual) && (b.textContent || '').trim().length > 4)) b = b.parentNode && b.parentNode.nodeType === 1 ? b.parentNode : null; }
    if (!b || name(b) === 'body' || name(b) === 'html') return null; if (name(b) === 'dt' && b.nextElementSibling) b = b.nextElementSibling;
    var text = (b.textContent || '').trim(); if (!text || text.length > (sure || typed ? 8000 : 1500) || (!typed && b.querySelector('h1,h2,h3,h4')) || (a && b.contains(a))) return null; return b;
  }
  function show(el, from, url, r) {
    var s = getComputedStyle(document.body), c = document.importNode(el, true), i, all; open('note', 'Note');
    var base = new URL(url); all = [c].concat(Array.prototype.slice.call(c.querySelectorAll('*')));
    for (i = 0; i < all.length; i++) {
      n = all[i]; n.removeAttribute('id'); if (/^(script|style|iframe|object|link)$/.test(name(n))) { n.remove(); continue; } if (n.hasAttribute('hidden')) n.removeAttribute('hidden');
      if (name(n) === 'a' && n.hasAttribute('href')) { if (/backlink/.test(kind(n)) || /^[\s↩↑⤴︎^\uFE0E]+$/.test(n.textContent || '')) { n.remove(); continue; } try { n.setAttribute('href', new URL(n.getAttribute('href'), base).href); } catch (x) { } }
      if (name(n) === 'img' && n.hasAttribute('src')) try { n.setAttribute('src', new URL(n.getAttribute('src'), base).href); } catch (x) { }
    }
    var n, w = Math.min(460, window.innerWidth - 32), style = make('style'), dark = (s.backgroundColor.match(/\d+/g) || [255]).slice(0, 3).reduce(function (q, v) { return q + +v; }, 0) < 384;
    style.textContent = 'a{color:inherit;text-decoration:underline}img{max-width:100%;height:auto}p,li,div,aside,dd{margin:0 0 .5em;padding:0;display:block;text-indent:0}'; root.appendChild(style);
    box.style.cssText = 'position:fixed;box-sizing:border-box;width:' + w + 'px;border-radius:14px;overflow:hidden;display:flex;flex-direction:column;-webkit-user-select:none;user-select:none;color:' + s.color + ';background:' + (dark ? '#2c2c2e' : s.backgroundColor) + ';border:1px solid rgba(127,127,127,.38);box-shadow:0 12px 36px rgba(0,0,0,' + (dark ? .7 : .28) + ');';
    var words = make('div', 'overflow-y:auto;overscroll-behavior:contain;padding:16px 18px 4px;font-family:' + s.fontFamily.replace(/"/g, "'") + ';font-size:' + Math.max(13, parseFloat(s.fontSize) * .9) + 'px;line-height:1.5;'); words.setAttribute('data-words', '1'); words.appendChild(c); box.appendChild(words);
    var row = make('div', 'display:flex;gap:8px;justify-content:flex-end;padding:8px 12px 12px;flex:none;'); row.appendChild(button('Go to the note', 'go')); var end = button('Close', 'shut'); row.appendChild(end); box.appendChild(row); O.url = url;
    var H = window.innerHeight, under = H - r.bottom - 70, over = r.top - 70, most = Math.max(120, Math.min(H * .5, Math.max(under, over))); box.style.maxHeight = most + 'px';
    var h = box.getBoundingClientRect().height; box.style.left = Math.max(16, Math.min(window.innerWidth - w - 16, r.left + r.width / 2 - w / 2)) + 'px'; box.style.top = (h <= under || under >= over ? Math.min(r.bottom + 8, H - h - 12) : Math.max(12, r.top - h - 8)) + 'px';
  }
  var asked = null;
  // The note is in another file of the book: the app reads it.
  O.note = function (text, url, id, sure) {
    var r = asked; asked = null; try {
      var P = new DOMParser(), d = P.parseFromString(text, 'application/xhtml+xml'); if (d.getElementsByTagName('parsererror').length) d = P.parseFromString(text, 'text/html');
      var el = note(d, id, null, sure); if (el && r) { show(el, null, url, r); return; } } catch (e) { }
    post({ type: 'follow', url: url });
  };
  function follow(e, a) {
    var u; try { u = new URL(a.href, location.href); } catch (x) { return; } if (u.host !== location.host) return; var same = u.pathname === location.pathname, id = ''; try { id = decodeURIComponent(u.hash.substring(1)); } catch (x) { id = u.hash.substring(1); }
    if (inside(e)) { e.preventDefault(); e.stopImmediatePropagation(); O.shut(); post({ type: 'follow', url: u.href }); return; }
    var sure = marked(a), may = id && (sure || number(a)), r = a.getBoundingClientRect(); r = { left: r.left, top: r.top, width: r.width, bottom: r.bottom };
    if (same) {
      if (!id) return; e.preventDefault(); e.stopImmediatePropagation(); var t = document.getElementById(id), typed = false; for (var n = t; n && n.nodeType === 1; n = n.parentNode) typed = typed || NOTE.test(kind(n));
      if (may || (typed && !/backlink/.test(kind(a)))) { var el = note(document, id, a, sure); if (el) { show(el, a, u.href, r); return; } } post({ type: 'follow', url: u.href });
    } else if (may) { e.preventDefault(); e.stopImmediatePropagation(); asked = r; post({ type: 'note', url: u.href, id: id, sure: sure }); }
  }

  // ── pictures ──
  function picture(e) {
    var p = path(e), n = p[0]; for (var i = 0; i < p.length; i++) if (name(p[i]) === 'a' && p[i].hasAttribute('href')) return null; if (!n || !/^(img|image)$/.test(name(n)) || inside(e)) return null;
    var r = n.getBoundingClientRect(); return r.width >= 48 && r.height >= 48 && (name(n) === 'image' || Math.max(n.naturalWidth, n.naturalHeight) >= 90) ? n : null;
  }
  // A picture that is the page (a plate, a comic) is turned and tapped like a page; two clicks in its middle make it large.
  function whole(n) { var r = n.getBoundingClientRect(); return !!window.arcMac && arcMac.paged && !(parseInt(getComputedStyle(document.body).columnCount) > 1) && r.height >= (window.innerHeight - 122) * .8; }
  function address(n) { return n.currentSrc || n.src || (n.href && n.href.baseVal) || n.getAttribute('xlink:href') || n.getAttribute('href') || ''; }
  O.big = function (n) {
    n = n || pic; if (!n) return; var src = new URL(address(n), location.href).href, s = getComputedStyle(document.body); open('picture', n.getAttribute('alt') || 'Picture');
    box.style.cssText = 'position:fixed;left:0;top:0;width:100vw;height:100vh;overflow:hidden;-webkit-user-select:none;user-select:none;color:' + s.color + ';background:' + s.backgroundColor + ';';
    var img = make('img', 'position:absolute;left:0;top:0;transform-origin:0 0;max-width:none;-webkit-user-drag:none;'); view = { img: img, z: 1, x: 0, y: 0, fit: 1 }; img.onload = function () { view && view.img === img && place(1); }; box.appendChild(img); img.src = src; if (n.getAttribute('alt')) img.alt = n.getAttribute('alt');
    var row = make('div', 'position:absolute;left:50%;bottom:56px;transform:translateX(-50%);display:flex;gap:8px;padding:6px;border-radius:25px;color:#fff;background:rgba(40,40,42,.86);'); row.appendChild(button('−', 'less', 'Smaller')); row.appendChild(button('100%', 'fit', 'Whole picture')); row.appendChild(button('+', 'more', 'Larger')); row.appendChild(button('Close', 'shut')); view.row = row; box.appendChild(row); if (img.complete && img.naturalWidth) place(1);
  };
  // z counts from the picture as large as the window allows; (px, py) stays where it is.
  function place(z, px, py) {
    if (!view) return; var i = view.img, w = i.naturalWidth || 300, h = i.naturalHeight || 300, W = window.innerWidth, H = window.innerHeight, was = view.fit * view.z; view.fit = Math.min((W - 24) / w, (H - 130) / h); z = Math.max(1, Math.min(z, Math.max(8, 4 / view.fit)));
    var k = view.fit * z, mw = w * k, mh = h * k; if (px === undefined) { px = W / 2; py = H / 2; } if (z > 1) { view.x = px - (px - view.x) * k / was; view.y = py - (py - view.y) * k / was; } view.z = z; clamp(mw, mh, W, H); i.style.width = w + 'px'; i.style.height = h + 'px'; put();
    view.row.children[1].textContent = Math.round(z * 100) + '%';
  }
  function clamp(mw, mh, W, H) { view.x = mw <= W ? (W - mw) / 2 : Math.max(W - mw, Math.min(0, view.x)); view.y = mh <= H - 106 ? (H - mh) / 2 - 24 : Math.max(H - mh - 106, Math.min(40, view.y)); }
  function put() { view.img.style.transform = 'translate(' + view.x + 'px,' + view.y + 'px) scale(' + view.fit * view.z + ')'; view.img.style.cursor = view.z > 1 ? 'grab' : 'zoom-in'; }
  function move(dx, dy) { if (!view) return; var k = view.fit * view.z; view.x += dx; view.y += dy; clamp(view.img.naturalWidth * k, view.img.naturalHeight * k, window.innerWidth, window.innerHeight); put(); }
  O.state = function () { return view ? { z: view.z, x: view.x, y: view.y, fit: view.fit } : null; };
  O.key = function (k) {
    if (!host) return false; if (k === 'Escape') { O.shut(); return true; } if (O.what !== 'picture') return false;
    if (k === '+' || k === '=') place(view.z * 1.4); else if (k === '-') place(view.z / 1.4); else if (k === '0') place(1); else if (k === 'ArrowLeft') move(80, 0); else if (k === 'ArrowRight') move(-80, 0); else if (k === 'ArrowUp') move(0, 80); else if (k === 'ArrowDown') move(0, -80); else if (k === ' ') O.shut(); return true;
  };
  function act(what) { if (what === 'shut') O.shut(); else if (what === 'go') { var u = O.url; O.shut(); post({ type: 'follow', url: u }); } else if (what === 'more') place(view.z * 1.5); else if (what === 'less') place(view.z / 1.5); else if (what === 'fit') place(1); }

  // ── the mouse, the trackpad and the keys ──
  function on(t, f) { window.addEventListener(t, f, { passive: false, capture: true }); }
  on('pointerdown', function (e) {
    still = false; down = null; if (host) { if (inside(e)) { e.stopImmediatePropagation(); if (view && e.button === 0) down = { x: e.clientX, y: e.clientY }; return; } e.preventDefault(); e.stopImmediatePropagation(); O.shut(); still = true; return; }
    down = e.button === 0 && !O.auto ? { x: e.clientX, y: e.clientY, t: Date.now(), n: picture(e) } : null;
  });
  on('pointermove', function (e) { if (still) { e.stopImmediatePropagation(); return; } if (!host) return; if (view && down && e.buttons & 1) { move(e.clientX - down.x, e.clientY - down.y); down.x = e.clientX; down.y = e.clientY; } e.stopImmediatePropagation(); });
  on('pointerup', function (e) {
    if (still || host) { down = null; e.stopImmediatePropagation(); return; } var d = down; down = null; if (!d || !d.n || d.n !== picture(e) || whole(d.n) || Math.abs(e.clientX - d.x) > 11 || Math.abs(e.clientY - d.y) > 11 || Date.now() - d.t > 500) return; var s = window.getSelection(); if (s && String(s).length) return;
    e.stopImmediatePropagation(); still = true; O.big(d.n);
  });
  on('click', function (e) {
    if (still) { still = false; e.preventDefault(); e.stopImmediatePropagation(); return; } var p = path(e), i; for (i = 0; i < p.length; i++) { if (p[i].nodeType !== 1) continue; if (p[i].getAttribute('data-act')) { e.stopImmediatePropagation(); act(p[i].getAttribute('data-act')); return; } if (name(p[i]) === 'a' && p[i].hasAttribute('href')) { follow(e, p[i]); return; } } if (host) e.stopImmediatePropagation();
  });
  on('dblclick', function (e) {
    if (view) { e.preventDefault(); e.stopImmediatePropagation(); if (path(e).indexOf(view.img) >= 0) place(view.z > 1.01 ? 1 : Math.max(2, 1 / view.fit), e.clientX, e.clientY); return; } var n = picture(e), x = e.clientX / (window.innerWidth || 1); if (n && whole(n) && x > .25 && x < .75 && !O.auto) { e.preventDefault(); O.big(n); }
  });
  on('wheel', function (e) {
    if (!host) return; e.stopImmediatePropagation(); if (view) { e.preventDefault(); if (e.ctrlKey) place(view.z * Math.exp(-e.deltaY / 120), e.clientX, e.clientY); else move(-e.deltaX, -e.deltaY); } else if (!inside(e)) { e.preventDefault(); O.shut(); }
  });
  var from = 1; on('gesturestart', function (e) { if (!host) return; e.preventDefault(); e.stopImmediatePropagation(); from = view ? view.z : 1; }); on('gesturechange', function (e) { if (!host) return; e.preventDefault(); e.stopImmediatePropagation(); if (view) place(from * e.scale, e.clientX, e.clientY); }); on('gestureend', function (e) { if (host) { e.preventDefault(); e.stopImmediatePropagation(); } });
  on('keydown', function (e) { if (!host || e.metaKey || e.ctrlKey || e.altKey) return; if (O.key(e.key)) { e.preventDefault(); e.stopImmediatePropagation(); } else if (e.key !== 'Tab' && e.key !== 'Enter' && e.key !== ' ' && e.key !== 'Shift') O.shut(); else e.stopImmediatePropagation(); });
  on('contextmenu', function (e) { if (host) { e.preventDefault(); e.stopImmediatePropagation(); return; } pic = picture(e); post({ type: 'pic', on: !!pic }); });
  on('pointerover', function (e) { var n = picture(e); if (n && !whole(n)) n.style.cursor = 'zoom-in'; });
  window.addEventListener('resize', function () { if (view) place(view.z); else O.shut(); });
})();
""";
}
