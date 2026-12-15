using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>How an ePub / text / Markdown chapter page looks in A-Reader (colours as CSS colours, sizes in CSS px).</summary>
public sealed record ReaderPageStyle
{
    public string Background { get; init; } = "#FFFFFF";
    public string Foreground { get; init; } = "#1C1C1E";
    public string Link { get; init; } = "#0A6CFF";
    public string Selection { get; init; } = "rgba(10,108,255,0.25)";
    /// <summary>A CSS font-family list, or "" for the book's own fonts.</summary>
    public string Font { get; init; } = "";
    /// <summary>The body text size in CSS px (the Appearance panel's "Text size").</summary>
    public double FontSize { get; init; } = 20;
    public double LineHeight { get; init; } = 1.55;
    public bool Justify { get; init; } = true;
    /// <summary>Pages side by side in CSS columns (false: one long scroll).</summary>
    public bool Paged { get; init; } = true;
    public int Top { get; init; } = 46;
    public int Bottom { get; init; } = 54;
    public int MaxWidth { get; init; } = 760;
}

/// <summary>
/// The style sheet and script A-Reader puts into every chapter page (WebView2). The CSS is built here as a template;
/// the page script fills in the parts that depend on the window (side margin, column count) with <see cref="Fill"/>'s
/// tokens, so what runs in the page is exactly what the tests check.
/// <para>
/// The text size: the root (html) gets the size with !important and body is 1rem, so text sized in em, % or rem
/// follows it; the page script also rewrites the book's own fixed sizes (px, pt, keywords like "small", rem against
/// the book's own root size) into rem, so a book that pins its paragraphs to 12px still grows and shrinks. The size
/// rules come last in the sheet so the column layout never overrides them.
/// </para>
/// </summary>
public static class ReaderPage
{
    /// <summary>The browser's default text size: a book's fixed 16px is "1rem", i.e. the chosen size.</summary>
    public const double BasePx = 16;

    public const string MarginToken = "{{M}}";
    public const string GapToken = "{{GAP}}";
    public const string ColumnsToken = "{{NC}}";
    public const string BodyMaxToken = "{{BODYMAX}}";

    static string N(double d) => Math.Round(d, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The text size rules: the root at the size, body at 1rem (both !important, so the book can't pin them).</summary>
    public static string SizeRules(double fontSize)
    {
        var px = N(Math.Clamp(double.IsFinite(fontSize) ? fontSize : 20, 6, 120));
        return "html,html:root{font-size:" + px + "px !important;-webkit-text-size-adjust:none !important;text-size-adjust:none !important;}"
             + "body{font-size:1rem !important;}";
    }

    /// <summary>The page's whole style sheet with the window-dependent tokens still in it.</summary>
    public static string Template(ReaderPageStyle s)
    {
        var t = new StringBuilder();
        t.Append("html{background:").Append(s.Background).Append(" !important;}");
        t.Append("body{color:").Append(s.Foreground).Append(" !important;background:").Append(s.Background)
         .Append(" !important;line-height:").Append(N(s.LineHeight)).Append(" !important;}");
        if (s.Font.Length > 0) t.Append("body,p,div,span,li,td,dd,dt,blockquote,em,i,b,strong,small{font-family:").Append(s.Font).Append(" !important;}");
        t.Append("body *{color:inherit !important;background-color:transparent !important;border-color:currentColor;}");
        t.Append("p,li,dd,blockquote{line-height:").Append(N(s.LineHeight)).Append(" !important;}");
        t.Append("a,a *{color:").Append(s.Link).Append(" !important;}");
        if (s.Justify) t.Append("p{text-align:justify !important;-webkit-hyphens:auto;hyphens:auto;}");
        t.Append("img,svg,video{max-width:100% !important;height:auto;}");
        t.Append("::selection{background:").Append(s.Selection).Append(";}");
        t.Append("mark.arc-hit{background:#ffd60a !important;color:#000 !important;border-radius:3px;}");
        t.Append(HighlightColors.PageCss());
        t.Append(".arc-nav{display:block;margin:40px auto;padding:14px 26px;border-radius:14px;border:0;font:600 17px \"Segoe UI\",sans-serif;background:rgba(127,127,127,0.18) !important;color:")
         .Append(s.Foreground).Append(" !important;cursor:pointer;}");
        t.Append(LayoutRules(s));
        // Last, so nothing above (or the column layout) can win over the size.
        t.Append(SizeRules(s.FontSize));
        return t.ToString();
    }

    /// <summary>Pages in CSS columns, or one centred scrolling column. Never sets a font size.</summary>
    public static string LayoutRules(ReaderPageStyle s)
    {
        var t = new StringBuilder();
        if (s.Paged)
        {
            t.Append("html{height:100vh !important;width:100vw !important;overflow:hidden !important;margin:0 !important;padding:0 !important;touch-action:none;}");
            t.Append("body{margin:0 !important;box-sizing:border-box !important;height:100vh !important;width:100vw !important;max-width:none !important;padding:")
             .Append(s.Top).Append("px ").Append(MarginToken).Append("px ").Append(s.Bottom).Append("px ").Append(MarginToken).Append("px !important;");
            t.Append("-webkit-column-count:").Append(ColumnsToken).Append(" !important;column-count:").Append(ColumnsToken)
             .Append(" !important;column-width:auto !important;column-gap:").Append(GapToken).Append("px !important;column-fill:auto !important;overflow:visible !important;}");
            t.Append("img,svg,video{max-height:calc(100vh - ").Append(s.Top + s.Bottom + 8).Append("px) !important;object-fit:contain;break-inside:avoid;}");
            t.Append("h1,h2,h3,h4{break-after:avoid;}");
            t.Append(".arc-nav{display:none !important;}");
        }
        else
        {
            t.Append("html{overflow-y:auto !important;overflow-x:hidden !important;touch-action:pan-y;}");
            t.Append("body{margin:0 auto !important;max-width:").Append(BodyMaxToken).Append("px !important;padding:")
             .Append(s.Top).Append("px ").Append(MarginToken).Append("px 140px ").Append(MarginToken).Append("px !important;box-sizing:border-box !important;}");
        }
        return t.ToString();
    }

    /// <summary>The template with the window's side margin and column count put in (the page script does the same).</summary>
    public static string Fill(string template, int margin, int columns, int maxWidth) =>
        template.Replace(MarginToken, margin.ToString(CultureInfo.InvariantCulture))
                .Replace(GapToken, (2 * margin).ToString(CultureInfo.InvariantCulture))
                .Replace(ColumnsToken, Math.Clamp(columns, 1, 3).ToString(CultureInfo.InvariantCulture))
                .Replace(BodyMaxToken, (maxWidth + 2 * margin).ToString(CultureInfo.InvariantCulture));

    /// <summary>A CSS font-size or line-height in a fixed unit as rem of <see cref="BasePx"/> (so it follows the chosen size), or null when it already follows it.</summary>
    /// <remarks>The same rule as the page script's <c>rel()</c>; kept here so it can be tested.</remarks>
    public static string? Relative(string value, double bookRootPx, bool keywords)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().ToLowerInvariant();
        if (keywords && Keywords.TryGetValue(v, out var k)) return k.ToString("0.####", CultureInfo.InvariantCulture) + "rem";
        bool changed = false;
        var outp = System.Text.RegularExpressions.Regex.Replace(v, @"(-?\d*\.?\d+)(px|pt|pc|in|cm|mm|q|rem)\b", m =>
        {
            var n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var u = m.Groups[2].Value;
            double px = u == "rem" ? n * bookRootPx : n * Units[u];
            changed = true;
            return N(px / BasePx) + "rem";
        });
        return changed ? outp : null;
    }

    static readonly Dictionary<string, double> Keywords = new()
    {
        ["xx-small"] = 0.5625, ["x-small"] = 0.625, ["small"] = 0.8125, ["medium"] = 1,
        ["large"] = 1.125, ["x-large"] = 1.5, ["xx-large"] = 2, ["xxx-large"] = 3,
    };

    static readonly Dictionary<string, double> Units = new()
    {
        ["px"] = 1, ["pt"] = 4 / 3.0, ["pc"] = 16, ["in"] = 96, ["cm"] = 96 / 2.54, ["mm"] = 96 / 25.4, ["q"] = 96 / 101.6,
    };

    /// <summary>The reader script for a chapter page with the settings (from the app, as JSON) baked in.</summary>
    public static string Script(string configJson) => ScriptText.Replace("__CFG__", configJson);

    /// <summary>
    /// The script itself. <c>C.css</c> is <see cref="Template"/>'s output; <c>apply()</c> fills its tokens, scales the
    /// book's own fixed text sizes and (re)puts the sheet last in the head. It runs as the chapter's DOM is ready, again
    /// when everything (the book's style sheets) has loaded, on resize, and on every <c>arcReader.configure</c>.
    /// </summary>
    const string ScriptText = """
(function () {
  if (location.hostname !== 'book.arctolite' || window.arcReader) return;
  var C = __CFG__;
  var R = window.arcReader = {};
  var page = 0, pages = 1, wheelAt = 0, restore = null, scrollTimer = 0;
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) { } }
  function se() { return document.scrollingElement || document.documentElement; }
  function W() { return window.innerWidth || 1; }
  function margin() { return Math.round(Math.min(C.margin, Math.max(16, W() * 0.08))); }
  // Columns side by side on a page (a "spread"; a page turn moves by all of them). Auto: two when the window is
  // landscape and wide, three on a very wide one. Never so many that a column gets narrower than about 300 px.
  function cols() {
    if (!C.paged) return 1;
    var w = W(), h = window.innerHeight || 1, n = C.columns || 0;
    if (n <= 0) n = (w >= 2300 && w / h > 1.6) ? 3 : (w >= 1100 && w / h > 1.2) ? 2 : 1;
    while (n > 1 && (w - 2 * margin() * n) / n < 300) n--;
    return Math.max(1, Math.min(3, n));
  }
  function css() {
    var m = margin();
    return String(C.css || '').split('{{M}}').join(String(m)).split('{{GAP}}').join(String(2 * m))
      .split('{{NC}}').join(String(cols())).split('{{BODYMAX}}').join(String(C.maxWidth + 2 * m));
  }
  // The book's own fixed text sizes (px, pt, "small", rem of the book's root...) become rem of 16 px, so they follow
  // the chosen size like text in em does. Each style sheet and inline style is done once (the values become rem).
  var KW = { 'xx-small': 0.5625, 'x-small': 0.625, 'small': 0.8125, 'medium': 1, 'large': 1.125, 'x-large': 1.5, 'xx-large': 2, 'xxx-large': 3 };
  var PX = { px: 1, pt: 4 / 3, pc: 16, 'in': 96, cm: 96 / 2.54, mm: 96 / 25.4, q: 96 / 101.6 };
  var scaled = typeof WeakSet === 'function' ? new WeakSet() : null;
  function rel(v, rootPx, keywords) {
    if (!v) return null;
    v = String(v).trim().toLowerCase();
    if (keywords && KW.hasOwnProperty(v)) return KW[v] + 'rem';
    var changed = false;
    var out = v.replace(/(-?\d*\.?\d+)(px|pt|pc|in|cm|mm|q|rem)\b/g, function (all, n, u) {
      var px = u === 'rem' ? parseFloat(n) * rootPx : parseFloat(n) * PX[u];
      changed = true;
      return (Math.round(px / 16 * 1000) / 1000) + 'rem';
    });
    return changed ? out : null;
  }
  function fixStyle(st, rootPx) {
    if (!st || !st.getPropertyValue) return;
    var fs = rel(st.getPropertyValue('font-size'), rootPx, true);
    if (fs) st.setProperty('font-size', fs, st.getPropertyPriority('font-size'));
    var lh = rel(st.getPropertyValue('line-height'), rootPx, false);
    if (lh) st.setProperty('line-height', lh, st.getPropertyPriority('line-height'));
  }
  function walk(rules, rootPx) {
    if (!rules) return;
    for (var i = 0; i < rules.length; i++) {
      var r = rules[i];
      if (r.styleSheet) { scaleSheet(r.styleSheet, rootPx); continue; }
      if (r.style) fixStyle(r.style, rootPx);
      var inner = null;
      try { inner = r.cssRules; } catch (e) { }
      if (inner && inner.length) walk(inner, rootPx);
    }
  }
  function scaleSheet(sh, rootPx) {
    if (!sh || !scaled || scaled.has(sh)) return;
    if (sh.ownerNode && sh.ownerNode.id === 'arc-style') return;
    var rules;
    try { rules = sh.cssRules; } catch (e) { return; } // not loaded yet: done on the next apply
    if (!rules) return;
    scaled.add(sh);
    walk(rules, rootPx);
  }
  // The book's own root text size (what its rem means), measured with this script's sheet switched off.
  function bookRootPx(own) {
    var was = own && own.sheet ? own.sheet.disabled : false;
    if (own && own.sheet) own.sheet.disabled = true;
    var px = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
    if (own && own.sheet) own.sheet.disabled = was;
    return px;
  }
  function scaleBook(own) {
    if (!scaled) return;
    try {
      var rootPx = bookRootPx(own), list = document.styleSheets;
      for (var i = 0; i < list.length; i++) scaleSheet(list[i], rootPx);
      var inl = document.querySelectorAll('[style]');
      for (var j = 0; j < inl.length; j++) {
        if (scaled.has(inl[j])) continue;
        scaled.add(inl[j]);
        fixStyle(inl[j].style, rootPx);
      }
    } catch (e) { }
  }
  function apply() {
    var s = document.getElementById('arc-style');
    if (!s) { s = document.createElementNS('http://www.w3.org/1999/xhtml', 'style'); s.id = 'arc-style'; }
    scaleBook(s.parentNode ? s : null);
    s.textContent = css();
    (document.head || document.documentElement).appendChild(s);
  }
  function measure() { pages = C.paged ? Math.max(1, Math.round(se().scrollWidth / W())) : 1; }
  function frac() {
    if (C.paged) return pages <= 0 ? 0 : page / pages;
    var e = se(), max = e.scrollHeight - window.innerHeight;
    return max <= 0 ? 0 : Math.min(1, e.scrollTop / max);
  }
  function report() { post({ type: 'page', page: page, pages: pages, fraction: frac() }); }
  function show(p, smooth) {
    measure();
    page = Math.max(0, Math.min(pages - 1, p));
    se().scrollTo({ left: page * W(), top: 0, behavior: smooth && C.anim && (C.turn || 'slide') === 'slide' ? 'smooth' : 'auto' });
    report();
  }
  R.setChapter = function (hasNext, hasPrev) { C.hasNext = hasNext; C.hasPrev = hasPrev; navButtons(); };
  // Page curl: the app takes a picture of the page first, then turns it with force set.
  R.next = function (force) {
    restore = null;
    if (C.paged && C.turn === 'curl' && !force) { post({ type: 'turn', dir: 1 }); return; }
    if (C.paged) { measure(); if (page < pages - 1) show(page + 1, true); else post({ type: 'edge', dir: 1 }); return; }
    var e = se();
    if (e.scrollTop + window.innerHeight >= e.scrollHeight - 4) post({ type: 'edge', dir: 1 });
    else e.scrollBy({ top: window.innerHeight * 0.88, behavior: C.anim ? 'smooth' : 'auto' });
  };
  R.prev = function (force) {
    restore = null;
    if (C.paged && C.turn === 'curl' && !force) { post({ type: 'turn', dir: -1 }); return; }
    if (C.paged) { measure(); if (page > 0) show(page - 1, true); else post({ type: 'edge', dir: -1 }); return; }
    var e = se();
    if (e.scrollTop <= 2) post({ type: 'edge', dir: -1 });
    else e.scrollBy({ top: -window.innerHeight * 0.88, behavior: C.anim ? 'smooth' : 'auto' });
  };
  R.goFraction = function (f) {
    restore = { f: f };
    if (C.paged) { measure(); show(f < 0 ? pages - 1 : Math.min(pages - 1, Math.floor(f * pages + 0.0001)), false); return; }
    var e = se();
    e.scrollTop = f < 0 ? e.scrollHeight : f * (e.scrollHeight - window.innerHeight);
    report();
  };
  function pageOf(el) {
    var r = el.getBoundingClientRect();
    return Math.floor((r.left + se().scrollLeft + 1) / W());
  }
  R.goAnchor = function (id) {
    var el = document.getElementById(id) || document.getElementsByName(id)[0];
    restore = { a: id };
    if (!el) { R.goFraction(0); return; }
    if (C.paged) show(pageOf(el), false); else { el.scrollIntoView(); report(); }
  };
  R.find = function (q, n) {
    var old = document.querySelectorAll('mark.arc-hit');
    for (var i = 0; i < old.length; i++) { var m = old[i], p = m.parentNode; p.replaceChild(document.createTextNode(m.textContent), m); p.normalize(); }
    if (!q) return;
    var lq = q.toLocaleLowerCase(), hits = [];
    var walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, null);
    var node;
    while ((node = walker.nextNode()) && hits.length <= n) {
      var text = node.nodeValue.toLocaleLowerCase(), at = text.indexOf(lq);
      while (at >= 0 && hits.length <= n) { hits.push({ node: node, at: at }); at = text.indexOf(lq, at + lq.length); }
    }
    if (!hits.length) return;
    var last = hits[Math.min(n, hits.length - 1)];
    var range = document.createRange();
    range.setStart(last.node, last.at);
    range.setEnd(last.node, last.at + q.length);
    var mark = document.createElement('mark');
    mark.className = 'arc-hit';
    try { range.surroundContents(mark); } catch (e) { return; }
    restore = null;
    if (C.paged) show(pageOf(mark), false); else { mark.scrollIntoView({ block: 'center' }); report(); }
  };
  // New settings (text size, theme, columns...): the sheet again and the pages laid out again at the same place in
  // the chapter. Steps in a row (a pinch) keep the place from before the first one, so the text doesn't drift.
  R.configure = function (c) {
    var keep = restore || { f: frac() };
    C = c;
    apply();
    navButtons();
    restore = keep;
    setTimeout(reflow, 30);
  };
  function navButtons() {
    if (!document.body) return;
    var old = document.querySelectorAll('.arc-nav');
    for (var i = 0; i < old.length; i++) old[i].remove();
    if (C.paged) return;
    if (C.hasPrev) {
      var p = document.createElement('button'); p.className = 'arc-nav'; p.textContent = '← Previous chapter';
      p.onclick = function (e) { e.stopPropagation(); post({ type: 'edge', dir: -1 }); };
      document.body.insertBefore(p, document.body.firstChild);
    }
    if (C.hasNext) {
      var b = document.createElement('button'); b.className = 'arc-nav'; b.textContent = 'Next chapter →';
      b.onclick = function (e) { e.stopPropagation(); post({ type: 'edge', dir: 1 }); };
      document.body.appendChild(b);
    }
  }
  function reflow() {
    var r = restore;
    if (r && r.a) { R.goAnchor(r.a); return; }
    if (r) { R.goFraction(r.f); return; }
    if (C.paged) { var f = frac(); measure(); show(Math.min(pages - 1, Math.floor(f * pages + 0.0001)), false); }
    else report();
  }
  // ── Highlights. Offsets count the characters of the chapter's text nodes (outside the reader's own buttons,
  // scripts and styles), the same text sent to the app with "ready", which anchors and resolves them. ──
  function skip(n) {
    for (var p = n.parentNode; p && p !== document.body; p = p.parentNode) {
      if (p.nodeType !== 1) continue;
      var t = String(p.localName || p.tagName).toLowerCase();
      if (t === 'script' || t === 'style' || t === 'noscript' || (p.classList && p.classList.contains('arc-nav'))) return true;
    }
    return false;
  }
  function texts() {
    var out = [];
    if (!document.body) return out;
    var w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, null), n;
    while ((n = w.nextNode())) if (!skip(n)) out.push(n);
    return out;
  }
  R.text = function () { var t = texts(), s = []; for (var i = 0; i < t.length; i++) s.push(t[i].nodeValue); return s.join(''); };
  function offsetOf(node, off) {
    var t = texts(), acc = 0, r = document.createRange();
    try { r.setStart(node, off); r.collapse(true); } catch (e) { return 0; }
    for (var i = 0; i < t.length; i++) {
      if (t[i] === node) return acc + Math.min(off, t[i].nodeValue.length);
      var c = -1;
      try { c = r.comparePoint(t[i], 0); } catch (e) { }
      if (c > 0) return acc;
      acc += t[i].nodeValue.length;
    }
    return acc;
  }
  function segments(s, e) {
    var t = texts(), acc = 0, out = [];
    for (var i = 0; i < t.length && acc < e; i++) {
      var L = t[i].nodeValue.length, a = Math.max(s, acc), b = Math.min(e, acc + L);
      if (b > a) out.push({ n: t[i], a: a - acc, b: b - acc });
      acc += L;
    }
    return out;
  }
  function unmark() {
    var old = document.querySelectorAll('mark.arc-hl');
    for (var i = 0; i < old.length; i++) {
      var m = old[i], p = m.parentNode;
      while (m.firstChild) p.insertBefore(m.firstChild, m);
      p.removeChild(m);
      p.normalize();
    }
  }
  // list: [{ id, s, e, c (colour name), n (has a note) }]
  R.marks = function (list) {
    try {
      unmark();
      for (var i = 0; i < list.length; i++) {
        var h = list[i], seg = segments(h.s, h.e);
        for (var j = 0; j < seg.length; j++) {
          var g = seg[j], node = g.n;
          if (!/\S/.test(node.nodeValue.substring(g.a, g.b)) && seg.length > 1) continue;
          if (g.b < node.nodeValue.length) node.splitText(g.b);
          if (g.a > 0) node = node.splitText(g.a);
          var m = document.createElement('mark');
          m.className = 'arc-hl';
          m.setAttribute('data-id', h.id);
          m.setAttribute('data-c', h.c);
          if (h.n) m.setAttribute('data-n', '1');
          node.parentNode.insertBefore(m, node);
          m.appendChild(node);
        }
      }
    } catch (e) { }
  };
  R.goMark = function (id, f) {
    var m = document.querySelector('mark.arc-hl[data-id="' + String(id).replace(/[^\w-]/g, '') + '"]');
    if (!m) { R.goFraction(f || 0); return; }
    restore = null;
    if (C.paged) show(pageOf(m), false); else { m.scrollIntoView({ block: 'center' }); report(); }
  };
  R.clearSelection = function () { try { window.getSelection().removeAllRanges(); } catch (e) { } };
  var selTimer = 0, selShown = false;
  document.addEventListener('selectionchange', function () {
    clearTimeout(selTimer);
    selTimer = setTimeout(function () {
      var s = window.getSelection();
      if (!s || s.isCollapsed || s.rangeCount === 0 || !/\S/.test(s.toString())) {
        if (selShown) { selShown = false; post({ type: 'sel', start: -1, end: -1, text: '' }); }
        return;
      }
      var r = s.getRangeAt(0);
      if (!document.body || !document.body.contains(r.commonAncestorContainer)) return;
      var a = offsetOf(r.startContainer, r.startOffset), b = offsetOf(r.endContainer, r.endOffset);
      if (b <= a) return;
      var box = r.getBoundingClientRect();
      selShown = true;
      post({ type: 'sel', start: a, end: b, text: s.toString(), y: ((box.top + box.bottom) / 2) / (window.innerHeight || 1) });
    }, 220);
  });
  // ── Auto-scroll (scroll layout): a steady scroll; a swipe up or down changes the speed, a tap pauses. ──
  var auto = { on: false, paused: false, speed: 40, at: 0, acc: 0, edge: false };
  function autoReport() { post({ type: 'auto', on: auto.on, paused: auto.paused, speed: auto.speed }); }
  function autoFrame(ts) {
    if (!auto.on) return;
    if (!auto.at) auto.at = ts;
    var dt = Math.min(0.1, (ts - auto.at) / 1000);
    auto.at = ts;
    if (!auto.paused && !C.paged) {
      var e = se();
      auto.acc += auto.speed * dt;
      var step = Math.floor(auto.acc);
      if (step >= 1) { auto.acc -= step; e.scrollTop += step; }
      if (e.scrollTop + window.innerHeight >= e.scrollHeight - 2) {
        if (!auto.edge) { auto.edge = true; post({ type: 'edge', dir: 1 }); }
      } else auto.edge = false;
    }
    requestAnimationFrame(autoFrame);
  }
  R.auto = function (on, speed, paused) {
    var was = auto.on;
    auto.on = !!on;
    auto.speed = Math.max(8, Math.min(400, speed || auto.speed));
    auto.paused = !!paused;
    auto.at = 0;
    document.documentElement.style.touchAction = auto.on ? 'none' : '';
    if (auto.on && !was) requestAnimationFrame(autoFrame);
  };
  function autoSwipe(dy) {
    auto.speed = Math.max(8, Math.min(400, auto.speed * Math.pow(1.35, -dy / 100)));
    autoReport();
  }
  document.addEventListener('DOMContentLoaded', function () {
    apply();
    navButtons();
    measure();
    post({ type: 'ready', text: R.text() });
    if (C.auto > 0) R.auto(true, C.auto, false);
  });
  // The book's style sheets have all loaded now: scale their text sizes too, then lay the pages out again.
  window.addEventListener('load', function () { apply(); reflow(); });
  var resizeTimer = 0;
  window.addEventListener('resize', function () {
    var f = frac(), keep = restore;
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(function () { apply(); restore = keep || { f: f }; reflow(); }, 60);
  });
  // Once you scroll, tap or press a key, the place to come back to after a reflow is wherever you are.
  function moved() { restore = null; }
  window.addEventListener('wheel', function (e) { if (!e.ctrlKey) moved(); }, { passive: true, capture: true });
  window.addEventListener('pointerdown', moved, true);
  window.addEventListener('keydown', function (e) { if (!e.ctrlKey) moved(); }, true);
  window.addEventListener('scroll', function () {
    if (C.paged) return;
    clearTimeout(scrollTimer);
    scrollTimer = setTimeout(report, 150);
  }, { passive: true });
  var sx = 0, sy = 0, st = 0;
  var zoomAcc = 1, zoomAt = 0, pinch = null, pinched = false;
  window.addEventListener('pointerdown', function (e) { sx = e.clientX; sy = e.clientY; st = Date.now(); if (e.pointerType !== 'touch') pinched = false; }, true);
  window.addEventListener('pointerup', function (e) {
    if (pinched) return; // the end of a pinch isn't a swipe or a tap
    var dx = e.clientX - sx, dy = e.clientY - sy, dt = Date.now() - st;
    if (auto.on) {
      if (Math.abs(dy) > 30 && Math.abs(dy) > Math.abs(dx)) { autoSwipe(dy); return; }
      if (Math.abs(dx) < 12 && Math.abs(dy) < 12 && e.button === 0) { auto.paused = !auto.paused; auto.at = 0; autoReport(); return; }
    }
    if (C.paged && Math.abs(dx) > 50 && Math.abs(dx) > Math.abs(dy) * 1.4 && dt < 900) {
      var sel = window.getSelection();
      if (sel && sel.toString().length > 0) return;
      if (dx < 0) R.next(); else R.prev();
      return;
    }
    if (Math.abs(dx) < 12 && Math.abs(dy) < 12 && dt < 500 && e.button === 0) {
      if (e.target && e.target.closest && (e.target.closest('a[href]') || e.target.closest('.arc-nav'))) return;
      var s = window.getSelection();
      if (s && s.toString().length > 0) return;
      var hl = e.target && e.target.closest ? e.target.closest('mark.arc-hl') : null;
      if (hl) { post({ type: 'hl', id: hl.getAttribute('data-id') }); return; }
      var x = e.clientX / W();
      if (C.paged && x < 0.25) R.prev();
      else if (C.paged && x > 0.75) R.next();
      else post({ type: 'tap' });
    }
  }, true);
  window.addEventListener('click', function (e) {
    var a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
    if (!a) return;
    var url = new URL(a.href, location.href);
    if (url.host === location.host && url.pathname === location.pathname && url.hash) {
      e.preventDefault();
      R.goAnchor(decodeURIComponent(url.hash.substring(1)));
    }
  }, true);
  // Bigger or smaller text: Ctrl + wheel or a touchpad pinch (the browser sends those as Ctrl + wheel) and a pinch
  // with two fingers on the screen. Steps are sent to the app, which changes the size and sends it back (configure).
  window.addEventListener('wheel', function (e) {
    if (!e.ctrlKey) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    var now = Date.now();
    if (now - zoomAt > 600) zoomAcc = 1;
    zoomAt = now;
    var dy = e.deltaMode === 1 ? e.deltaY * 33 : e.deltaY;
    zoomAcc *= Math.exp(-dy / 300);
    if (Math.abs(zoomAcc - 1) < 0.045) return;
    post({ type: 'zoom', factor: zoomAcc });
    zoomAcc = 1;
  }, { passive: false, capture: true });
  function dist(t) { var dx = t[0].clientX - t[1].clientX, dy = t[0].clientY - t[1].clientY; return Math.sqrt(dx * dx + dy * dy) || 1; }
  window.addEventListener('touchstart', function (e) {
    if (e.touches.length === 2) { pinch = dist(e.touches); pinched = true; e.preventDefault(); }
    else if (e.touches.length === 1) pinched = false;
  }, { passive: false, capture: true });
  window.addEventListener('touchmove', function (e) {
    if (pinch === null || e.touches.length !== 2) return;
    if (e.cancelable) e.preventDefault();
    var d = dist(e.touches), f = d / pinch;
    if (Math.abs(f - 1) >= 0.12) { post({ type: 'zoom', factor: f }); pinch = d; }
  }, { passive: false, capture: true });
  window.addEventListener('touchend', function (e) { if (e.touches.length < 2) pinch = null; }, { passive: true, capture: true });
  window.addEventListener('touchcancel', function () { pinch = null; }, { passive: true, capture: true });
  window.addEventListener('wheel', function (e) {
    if (!C.paged || e.ctrlKey) return;
    e.preventDefault();
    var now = Date.now();
    if (now - wheelAt < 320) return;
    wheelAt = now;
    if (e.deltaY > 0 || e.deltaX > 0) R.next(); else R.prev();
  }, { passive: false });
  window.addEventListener('keydown', function (e) {
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    var k = e.key;
    if (k === 'Escape') { post({ type: 'key', key: 'Escape' }); return; }
    if (C.paged) {
      if (k === 'ArrowRight' || k === 'PageDown' || (k === ' ' && !e.shiftKey) || k === 'ArrowDown') { e.preventDefault(); R.next(); }
      else if (k === 'ArrowLeft' || k === 'PageUp' || (k === ' ' && e.shiftKey) || k === 'ArrowUp') { e.preventDefault(); R.prev(); }
      else if (k === 'Home') { e.preventDefault(); show(0, false); }
      else if (k === 'End') { e.preventDefault(); show(pages - 1, false); }
    } else {
      if (k === 'ArrowRight') { e.preventDefault(); R.next(); }
      else if (k === 'ArrowLeft') { e.preventDefault(); R.prev(); }
    }
  }, true);
})();
""";
}
