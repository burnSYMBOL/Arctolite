using System.Windows;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20.1: the tab strip (and the bookmarks bar) tuck away while a page scrolls down, like Chrome on phones and Edge,
/// so more of the page shows; the address bar stays. They come back on a scroll up, at the top of the page, when the
/// pointer reaches the toolbar, when the address bar is used, on a tab switch or a new page (Ctrl+Tab and the rest go
/// through tab switching). Never while a tab is being dragged or the pointer is on the strip. Browser settings ›
/// Hide tabs while scrolling.
/// <para>
/// The page reports its scrolling through a tiny passive listener (capture on the document, so pages that scroll an
/// inner container work too), throttled to a message every ~90 ms; the decision (distances, jitter, the top) is
/// <see cref="ScrollAutoHide"/> in Core. The strip shrinks with a ScaleTransform (no layout per frame) and only then
/// collapses, so the page is resized once per hide or show.
/// </para>
/// </summary>
public sealed partial class BrowserWindow
{
    readonly ScrollAutoHide _scrollHide = new();
    /// <summary>The strip and bookmarks bar are tucked away (collapsed).</summary>
    bool _tabsTucked;
    /// <summary>A tuck animation is running (it collapses at its end unless something brings the strip back).</summary>
    bool _tucking;
    int _tuckGen;

    /// <summary>Reports which way the page scrolls: {t:'scrolldir', d: px since the last report (down +), y: position}.</summary>
    const string TabScrollScript = """
        (() => { try {
          const wv = window.chrome && window.chrome.webview;
          if (!wv || window.top !== window) return;
          const last = new WeakMap();
          let acc = 0, y = 0, timer = 0, el0 = null;
          const flush = () => {
            timer = 0;
            if (Math.abs(acc) >= 2 || y <= 8) { try { wv.postMessage({ t: 'scrolldir', d: Math.round(acc), y: Math.round(y) }); } catch (e) {} }
            acc = 0;
          };
          document.addEventListener('scroll', e => { try {
            const t = e.target;
            const root = document.scrollingElement || document.documentElement;
            const el = (t === document || t === window || t === document.documentElement || t === document.body) ? root : t;
            if (!el || typeof el.scrollTop !== 'number') return;
            // The page itself, or a scroller that fills most of it (not small boxes).
            if (el !== root && el.clientHeight < window.innerHeight * 0.5) return;
            const top = el.scrollTop, prev = last.get(el);
            last.set(el, top);
            if (prev === undefined) return;
            if (el !== el0) { el0 = el; acc = 0; }
            acc += top - prev; y = top;
            if (!timer) timer = setTimeout(flush, 90);
          } catch (x) {} }, { capture: true, passive: true });
        } catch (e) {} })();
        """;

    /// <summary>Constructor hook: the toolbar shows the tabs again when pointed at or touched, or when the address bar is used.</summary>
    void BuildAutoHideTabs()
    {
        _chrome.MouseEnter += (_, _) => RevealTabs();
        _chrome.PreviewTouchDown += (_, _) => RevealTabs();
        _address.GotKeyboardFocus += (_, _) => RevealTabs();
    }

    /// <summary>Each tab's engine: its scroll reports.</summary>
    void HookAutoHideTabs(Tab t, CoreWebView2 core)
    {
        core.WebMessageReceived += (_, e) =>
        {
            if (t != _cur || !_s.HideTabsWhileScrolling) return;
            string json;
            try { json = e.WebMessageAsJson; } catch { return; }
            if (!ScrollAutoHide.TryReadReport(json, out var d, out var y)) return; // pages can post anything: only our exact report counts
            OnPageScrolled(d, y);
        };
    }

    void OnPageScrolled(double d, double y)
    {
        if (!_scrollHide.Feed(d, y)) return;
        if (_scrollHide.Hidden)
        {
            if (CanTuck()) TuckTabs(true);
            else _scrollHide.Reset();
        }
        else if (_tabsTucked || _tucking) TuckTabs(false);
    }

    /// <summary>Shows the strip again (and forgets the scroll so far): tab switch, new page, the toolbar used.</summary>
    void RevealTabs()
    {
        _scrollHide.Reset();
        if (_tabsTucked || _tucking) TuckTabs(false);
    }

    bool CanTuck()
    {
        if (!_s.HideTabsWhileScrolling || _editing || _htmlFull || _overview.Visibility == Visibility.Visible || Sheets.IsOpen || _menu.IsOpen) return false;
        if (_chrome.IsMouseOver || _address.IsKeyboardFocusWithin || _bookmarksBar.IsMouseOver) return false;
        if (_strip is { } s && (s.IsMouseOver || s.IsMouseCaptureWithin || s.AreAnyTouchesCapturedWithin || s.AreAnyTouchesOver)) return false; // dragging a tab
        return TuckTargets().Any();
    }

    IEnumerable<FrameworkElement> TuckTargets()
    {
        if (_strip is { Visibility: Visibility.Visible } s) yield return s;
        if (_bookmarksBar.Visibility == Visibility.Visible) yield return _bookmarksBar;
    }

    static ScaleTransform TuckScale(FrameworkElement el)
    {
        if (el.RenderTransform is ScaleTransform st && !st.IsFrozen) return st;
        st = new ScaleTransform(1, 1);
        el.RenderTransformOrigin = new Point(0, 0);
        el.RenderTransform = st;
        return st;
    }

    /// <summary>Hides (shrinks upward, then collapses) or shows (expands, then grows) the strip and bookmarks bar.</summary>
    void TuckTabs(bool hide)
    {
        int gen = ++_tuckGen;
        bool animate = Anim.Enabled && !Anim.Reduced;
        if (hide)
        {
            var targets = TuckTargets().ToList();
            void Commit()
            {
                if (gen != _tuckGen) return;
                _tucking = false;
                _tabsTucked = true;
                ApplyTabLayout();
                UpdateBookmarksBarVisibility();
                foreach (var el in targets) { Anim.Set(TuckScale(el), ScaleTransform.ScaleYProperty, 1); Anim.Set(el, OpacityProperty, 1); }
            }
            if (targets.Count == 0 || !animate) { Commit(); return; }
            _tucking = true;
            int left = targets.Count;
            foreach (var el in targets)
            {
                Anim.To(TuckScale(el), ScaleTransform.ScaleYProperty, 0, 150, Anim.EaseIn, () => { if (--left == 0) Commit(); });
                Anim.To(el, OpacityProperty, 0, 120, Anim.EaseIn);
            }
            return;
        }
        bool was = _tabsTucked;
        _tucking = false;
        _tabsTucked = false;
        if (was) { ApplyTabLayout(); UpdateBookmarksBarVisibility(); }
        foreach (var el in TuckTargets())
        {
            var st = TuckScale(el);
            if (!animate) { Anim.Set(st, ScaleTransform.ScaleYProperty, 1); Anim.Set(el, OpacityProperty, 1); continue; }
            Anim.To(st, ScaleTransform.ScaleYProperty, 1, 180, Anim.EaseOut, from: was ? 0 : null);
            Anim.To(el, OpacityProperty, 1, 150, Anim.EaseOut, from: was ? 0 : null);
        }
    }

    /// <summary>The setting changed: scripts for new pages, and the strip back now when it's off.</summary>
    void SetHideTabsWhileScrolling(bool on)
    {
        _s.HideTabsWhileScrolling = on;
        _saveQuietly();
        foreach (var w in Open_)
        {
            if (!on) w.RevealTabs();
            _ = w.RefreshScripts();
        }
    }
}
