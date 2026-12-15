using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// Arctolite Browser's page tools: find on page, downloads, translation, picture in picture for any video, and pull
/// down to reload on a touchscreen.
/// </summary>
public sealed partial class BrowserWindow
{
    readonly GlassButton _pipBtn, _dlBtn;
    readonly DownloadRing _dlRing = new();

    /// <summary>The engine's own events for a tab: downloads, the right-click menu and find results.</summary>
    void HookTools(Tab t, CoreWebView2 core)
    {
        core.DownloadStarting += (_, e) => OnDownloadStarting(t, e);
        WebViewSleep.TrackDownloads(core); // 3.20.4: every tab counts its downloads (a downloading tab never sleeps)
        HookContextMenu(t, core); // right-click / touch-and-hold menus: BrowserWindow.ContextMenu.cs
        try
        {
            core.Find.MatchCountChanged += (_, _) => { if (t == _cur && _findOpen) ShowFindCount(core); };
            core.Find.ActiveMatchIndexChanged += (_, _) => { if (t == _cur && _findOpen) ShowFindCount(core); };
        }
        catch (Exception ex) { Log.Info("Find isn't in this WebView2 runtime: " + ex.Message); }
    }

    // ───────── find on page ─────────

    readonly Border _findBar = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(10, 0, 10, 8) };
    TextBox? _findBox;
    TextBlock? _findCount, _findHint;
    Border? _findPill;
    GlassButton? _findCase, _findPrev, _findNext, _findDone;
    bool _findOpen, _findCaseOn, _jsFind;
    int _jsIndex, _jsCount;
    readonly System.Windows.Threading.DispatcherTimer _findTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    /// <summary>The find bar under the address bar: a search box, "3 of 17", previous / next, match case and Done.</summary>
    void BuildFindBar()
    {
        _findBox = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = _fg, CaretBrush = _fg, FontFamily = Theme.UiFont,
            FontSize = Theme.Fs(15.5), VerticalContentAlignment = VerticalAlignment.Center, SelectionBrush = Theme.AccentBrush,
        };
        AutomationProperties.SetName(_findBox, "Find on page");
        _findHint = Ui.Text("Find on page", 15.5, _sub);
        _findHint.IsHitTestVisible = false;
        _findHint.VerticalAlignment = VerticalAlignment.Center;
        _findHint.Margin = new Thickness(3, 0, 0, 0);
        _findBox.TextChanged += (_, _) =>
        {
            _findHint.Visibility = _findBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _findTimer.Stop();
            _findTimer.Start();
        };
        _findTimer.Tick += (_, _) => { _findTimer.Stop(); _ = FindRun(); };
        _findBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _findTimer.Stop(); FindStep(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); }
            else if (e.Key == Key.Escape) { e.Handled = true; CloseFind(); }
        };
        _findCount = Ui.Text("", 13.5, _sub, FontWeights.SemiBold);
        _findCount.VerticalAlignment = VerticalAlignment.Center;
        _findCount.Margin = new Thickness(8, 0, 6, 0);
        var icon = Ui.Icon(Glyph.Search, 15, _sub);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(12, 0, 8, 0);
        var boxRow = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(_findCount, Dock.Right);
        boxRow.Children.Add(icon);
        boxRow.Children.Add(_findCount);
        var boxGrid = new Grid();
        boxGrid.Children.Add(_findHint);
        boxGrid.Children.Add(_findBox);
        boxRow.Children.Add(boxGrid);
        _findPill = new Border { CornerRadius = new CornerRadius(22), Height = 44, Child = boxRow, MaxWidth = 760, Cursor = Cursors.IBeam };
        _findPill.MouseLeftButtonDown += (_, _) => _findBox.Focus();

        _findPrev = Round("", "Previous match", () => FindStep(false), 44);
        _findNext = Round("", "Next match", () => FindStep(true), 44);
        _findCase = new GlassButton(null, "Aa") { MinHeight = 44, MinWidth = 52, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(_findCase, "Match case");
        _findCase.ToolTip = "Match upper and lower case";
        _findCase.Click += () => { _findCaseOn = !_findCaseOn; _findCase.SetAccent(_findCaseOn); _ = FindRun(); };
        _findDone = new GlassButton(null, "Done", accent: true) { MinHeight = 44, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        _findDone.Click += CloseFind;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        foreach (var b in new UIElement[] { _findPrev, _findNext, _findCase, _findDone }) buttons.Children.Add(b);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(_findPill);
        _findBar.Child = row;
    }

    void ApplyFindLook()
    {
        if (_findPill is null) return;
        _findBar.Background = _chrome.Background;
        _findPill.Background = _pillFill;
        foreach (var b in new[] { _findPrev, _findNext })
        {
            if (b is null) continue;
            b.SetRest(Brushes.Transparent);
            b.BorderThickness = new Thickness(0);
            b.SetForeground(_fg);
        }
        if (_findCase is not null) { _findCase.SetForeground(_fg); if (!_findCaseOn) _findCase.SetRest(_pillFill); }
    }

    void OpenFind()
    {
        var t = _cur;
        if (t?.Core is null || t.Url.Length == 0) { Toast("Open a page first."); return; }
        if (_editing) EndEdit();
        SetBars(true);
        _findOpen = true;
        _findBar.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { _findBox?.Focus(); _findBox?.SelectAll(); });
        if (_findBox?.Text.Length > 0) _ = FindRun();
    }

    void CloseFind()
    {
        if (!_findOpen) return;
        _findOpen = false;
        _findTimer.Stop();
        _findBar.Visibility = Visibility.Collapsed;
        if (_findCount is not null) _findCount.Text = "";
        var core = _cur?.Core;
        if (core is null) return;
        if (!_jsFind) { try { core.Find.Stop(); } catch { } }
        else { try { _ = core.ExecuteScriptAsync("getSelection().removeAllRanges()"); } catch { } }
        _cur?.View.Focus();
    }

    /// <summary>Searches the page for what's typed (the engine's own find: every match highlighted, the current one in orange).</summary>
    async Task FindRun()
    {
        var core = _cur?.Core;
        if (core is null || _findBox is null || _findCount is null) return;
        var term = _findBox.Text;
        if (term.Length == 0)
        {
            _findCount.Text = "";
            if (!_jsFind) { try { core.Find.Stop(); } catch { } }
            return;
        }
        if (!_jsFind)
        {
            try
            {
                var o = core.Environment.CreateFindOptions();
                o.FindTerm = term;
                o.IsCaseSensitive = _findCaseOn;
                o.ShouldHighlightAllMatches = true;
                o.ShouldMatchWord = false;
                o.SuppressDefaultFindDialog = true;
                await core.Find.StartAsync(o);
                ShowFindCount(core);
                return;
            }
            catch (Exception ex) { Log.Info("Find: " + ex.Message + " (using the page script instead)"); _jsFind = true; }
        }
        await JsFind(core, term, forward: true, restart: true);
    }

    void FindStep(bool forward)
    {
        if (!_findOpen) { OpenFind(); return; }
        var core = _cur?.Core;
        if (core is null || string.IsNullOrEmpty(_findBox?.Text)) return;
        if (!_jsFind)
        {
            try { if (forward) core.Find.FindNext(); else core.Find.FindPrevious(); return; }
            catch { _jsFind = true; }
        }
        _ = JsFind(core, _findBox!.Text, forward, restart: false);
    }

    void ShowFindCount(CoreWebView2 core)
    {
        if (_findCount is null) return;
        try
        {
            int n = core.Find.MatchCount, i = core.Find.ActiveMatchIndex;
            _findCount.Text = string.IsNullOrEmpty(_findBox?.Text) ? "" : n == 0 ? "No matches" : $"{Math.Max(1, i)} of {n}";
        }
        catch { }
    }

    /// <summary>
    /// For WebView2 runtimes without the Find API: the page's own window.find selects and scrolls to each match, and
    /// the matches in the page's text are counted.
    /// </summary>
    async Task JsFind(CoreWebView2 core, string term, bool forward, bool restart)
    {
        const string js = """
            ((term, cs, back, restart) => {
              const sel = getSelection();
              if (restart) { sel.removeAllRanges(); }
              const text = (document.body && document.body.innerText) || '';
              let count = 0;
              if (term) { const hay = cs ? text : text.toLowerCase(), needle = cs ? term : term.toLowerCase(); let i = 0; while ((i = hay.indexOf(needle, i)) !== -1) { count++; i += needle.length; } }
              const found = term ? window.find(term, cs, back, true, false, false, false) : false;
              return JSON.stringify({ count, found });
            })
            """;
        try
        {
            var raw = await core.ExecuteScriptAsync($"{js}({JsonSerializer.Serialize(term)}, {(_findCaseOn ? "true" : "false")}, {(!forward ? "true" : "false")}, {(restart ? "true" : "false")})");
            var inner = JsonSerializer.Deserialize<string>(raw);
            if (inner is null || _findCount is null) return;
            using var doc = JsonDocument.Parse(inner);
            _jsCount = doc.RootElement.GetProperty("count").GetInt32();
            bool found = doc.RootElement.GetProperty("found").GetBoolean();
            if (restart) _jsIndex = found ? 1 : 0;
            else if (_jsCount > 0) _jsIndex = forward ? _jsIndex % _jsCount + 1 : (_jsIndex + _jsCount - 2) % _jsCount + 1;
            _findCount.Text = _jsCount == 0 || !found ? "No matches" : $"{Math.Clamp(_jsIndex, 1, _jsCount)} of {_jsCount}";
        }
        catch (Exception ex) { Log.Info("Find (script): " + ex.Message); }
    }

    // ───────── downloads: BrowserWindow.Downloads.cs ─────────

    // ───────── translate ─────────

    void TranslatePage()
    {
        var t = _cur;
        if (t?.Core is null || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Toast("Open a website first."); return; }
        if (Translator.IsTranslated(t.Url)) { ShowOriginal(); return; }
        var lang = Translator.Target(_s.TranslateTo);
        Navigate(t, Translator.PageUrl(t.Url, lang));
        Toast("Translating to " + Translator.NameOf(lang) + "… (page menu › Show original goes back)");
    }

    void ShowOriginal()
    {
        var t = _cur;
        if (t?.Core is null) return;
        if (Translator.OriginalUrl(t.Url) is { } original) Navigate(t, original);
        else if (t.Core.CanGoBack) t.Core.GoBack();
    }

    /// <summary>Translate selection (right-click or touch and hold on selected text): the translation in a small sheet.</summary>
    async Task TranslateSelection(string text)
    {
        var lang = Translator.Target(_s.TranslateTo);
        using var cts = new CancellationTokenSource();
        await Sheet<bool?>(() => Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Translation", "To " + Translator.NameOf(lang)));
            var result = new TextBox
            {
                Text = "Translating…", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Theme.Text, FontFamily = Theme.UiFont, FontSize = Theme.Fs(18), SelectionBrush = Theme.AccentBrush,
            };
            AutomationProperties.SetName(result, "Translated text");
            root.Children.Add(new ScrollViewer { Content = result, MaxHeight = Math.Max(160, ActualHeight * 0.4), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var original = Ui.Text(text.Length > 400 ? text[..400] + "…" : text, 13, Theme.SubText, wrap: true);
            original.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(original);
            var copy = new GlassButton(Glyph.Copy, "Copy") { IsEnabled = false, Opacity = 0.5 };
            copy.Click += () => { try { Clipboard.SetText(result.Text); Toast("Translation copied"); } catch { } };
            var google = new GlassButton(Glyph.Globe, "Google Translate");
            google.Click += () =>
            {
                done(true);
                NewTab($"https://translate.google.com/?sl=auto&tl={Uri.EscapeDataString(lang)}&op=translate&text={Uri.EscapeDataString(text.Length > 4000 ? text[..4000] : text)}");
            };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(copy, google, ok));
            async void Fill()
            {
                try
                {
                    var (translated, from, problem) = await Translator.TextAsync(text, lang, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (translated is null) { result.Text = problem ?? "Couldn't translate it."; return; }
                    result.Text = translated;
                    copy.IsEnabled = true;
                    copy.Opacity = 1;
                    if (from is { Length: > 0 }) original.Text = "From " + Translator.NameOf(from) + ":  " + original.Text;
                }
                catch (Exception ex) { result.Text = "Couldn't translate it: " + ex.Message; }
            }
            Fill();
            return root;
        }, 600));
        cts.Cancel();
    }

    // ───────── picture in picture ─────────

    /// <summary>The biggest playing video (or the biggest video) floats in its own window; again closes it. Sites that turn picture in picture off are overruled.</summary>
    const string PipScript = """
        (async () => {
          try {
            if (document.pictureInPictureElement) { await document.exitPictureInPicture(); return 'closed'; }
            if (!document.pictureInPictureEnabled) return 'off';
            const vids = [...document.querySelectorAll('video')].filter(v => v.readyState > 0 || v.currentSrc);
            if (!vids.length) return 'none';
            const area = v => { const r = v.getBoundingClientRect(); return r.width * r.height; };
            const playing = vids.filter(v => !v.paused && !v.ended);
            const pool = (playing.length ? playing : vids).sort((a, b) => area(b) - area(a));
            const v = pool[0];
            v.removeAttribute('disablepictureinpicture');
            v.disablePictureInPicture = false;
            await v.requestPictureInPicture();
            return 'ok';
          } catch (e) { return 'error:' + ((e && e.message) || e); }
        })()
        """;

    async Task PictureInPicture()
    {
        var core = _cur?.Core;
        if (core is null) { Toast("Open a page with a video first."); return; }
        string? result = null;
        try
        {
            // Through the DevTools protocol so it counts as a tap on the page (browsers only allow picture in picture after one).
            var args = JsonSerializer.Serialize(new { expression = PipScript, userGesture = true, awaitPromise = true, returnByValue = true });
            var json = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String) result = v.GetString();
        }
        catch (Exception ex)
        {
            Log.Info("Picture in picture (DevTools): " + ex.Message);
            try { await core.ExecuteScriptAsync(PipScript); result = "sent"; } catch (Exception ex2) { result = "error:" + ex2.Message; }
        }
        switch (result)
        {
            case "none": Toast("There's no video on this page."); break;
            case "off": Toast("Picture in picture isn't available here."); break;
            case { } err when err.StartsWith("error:", StringComparison.Ordinal): Toast("Couldn't float the video: " + err[6..]); break;
        }
    }

    /// <summary>The picture-in-picture button shows in the address pill while a video plays.</summary>
    void UpdatePip()
    {
        bool show = _cur is { VideoPlaying: true } && !_editing;
        _pipBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Tells the window when a video starts or stops playing (for the picture-in-picture button).</summary>
    const string VideoWatchScript = """
        (() => {
          const wv = window.chrome && window.chrome.webview;
          if (!wv || window.top !== window) return;
          let playing = false, timer = 0;
          const check = () => {
            timer = 0;
            const now = !!document.pictureInPictureElement || [...document.querySelectorAll('video')].some(v => !v.paused && !v.ended && v.readyState > 1 && v.offsetWidth * v.offsetHeight > 20000);
            if (now !== playing) { playing = now; wv.postMessage({ t: 'video', playing: now }); }
          };
          const soon = () => { if (!timer) timer = setTimeout(check, 150); };
          for (const n of ['play', 'playing', 'pause', 'ended', 'emptied', 'enterpictureinpicture', 'leavepictureinpicture']) addEventListener(n, soon, true);
        })();
        """;

    // ───────── pull to refresh ─────────

    /// <summary>
    /// Pull down at the top of a page (touch) and let go to reload, like Safari on the iPhone: a glass spinner follows
    /// the finger and turns blue once it's far enough. It lives inside the page (in its own shadow root) because
    /// nothing in the window can be drawn over the web view, and only watches touches (passive listeners: scrolling and
    /// the hiding bars are untouched). The gesture is ignored when the page isn't at its very top, inside scrolled boxes,
    /// for sideways or two-finger moves, and when the page handles the touch itself (maps, games, drawing).
    /// </summary>
    const string PullToRefreshScript = """
        (() => {
          const wv = window.chrome && window.chrome.webview;
          if (!wv || window.top !== window) return;
          const TRIGGER = 80, MAX = 130;
          let host = null, ring = null, arc = null, startX = 0, startY = 0, pull = 0, active = false, armed = false, busy = false;
          const se = () => document.scrollingElement || document.documentElement;
          const atTop = target => {
            if (se().scrollTop > 0) return false;
            for (let el = target; el && el.nodeType === 1 && el !== document.documentElement && el !== document.body; el = el.parentElement) {
              if (el.scrollTop > 0) return false;
              const ta = getComputedStyle(el).touchAction;
              if (ta === 'none' || ta === 'pan-x' || ta === 'pinch-zoom') return false;
              if (el.tagName === 'CANVAS' || el.isContentEditable) return false;
            }
            return true;
          };
          const ensure = () => {
            if (host && host.isConnected) return;
            host = document.createElement('div');
            host.style.cssText = 'position:fixed;left:0;top:0;width:0;height:0;z-index:2147483647;pointer-events:none;';
            const root = host.attachShadow({ mode: 'closed' });
            root.innerHTML = '<style>' +
              '.b{position:fixed;left:50%;top:0;width:42px;height:42px;border-radius:50%;box-sizing:border-box;display:flex;align-items:center;justify-content:center;' +
              'background:rgba(44,44,48,.55);-webkit-backdrop-filter:blur(16px) saturate(1.7);backdrop-filter:blur(16px) saturate(1.7);' +
              'border:1px solid rgba(255,255,255,.32);box-shadow:0 6px 18px rgba(0,0,0,.28);opacity:0;transform:translate(-50%,-56px);will-change:transform,opacity}' +
              '.b.ready{background:rgba(10,132,255,.78)}' +
              '.b svg{width:24px;height:24px}' +
              '.b circle{fill:none;stroke:#fff;stroke-width:2.6;stroke-linecap:round;transform-origin:50% 50%;transform:rotate(-90deg)}' +
              '.b.spin svg{animation:gbspin .75s linear infinite}' +
              '@keyframes gbspin{to{transform:rotate(360deg)}}' +
              '</style><div class="b"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="8" stroke-dasharray="0 60"></circle></svg></div>';
            ring = root.querySelector('.b');
            arc = root.querySelector('circle');
            document.documentElement.appendChild(host);
          };
          const show = p => {
            ensure();
            const k = Math.min(1, p / TRIGGER);
            ring.style.transition = '';
            ring.style.opacity = String(Math.min(1, k * 1.4));
            ring.style.transform = 'translate(-50%,' + (p - 46) + 'px)';
            arc.setAttribute('stroke-dasharray', (k * 46).toFixed(1) + ' 60');
            ring.classList.toggle('ready', p >= TRIGGER);
          };
          const hide = () => {
            if (!ring) return;
            ring.style.transition = 'transform .25s ease, opacity .25s ease';
            ring.style.opacity = '0';
            ring.style.transform = 'translate(-50%,-56px)';
            ring.classList.remove('ready', 'spin');
          };
          addEventListener('touchstart', e => {
            active = false; armed = false; pull = 0;
            if (busy || e.touches.length !== 1 || !atTop(e.target)) return;
            active = true;
            startX = e.touches[0].clientX; startY = e.touches[0].clientY;
          }, { capture: true, passive: true });
          addEventListener('touchmove', e => {
            if (!active) return;
            if (e.touches.length !== 1 || se().scrollTop > 0) { active = false; hide(); return; }
            const dx = e.touches[0].clientX - startX, dy = e.touches[0].clientY - startY;
            if (!armed) {
              if (Math.abs(dx) > 10 && Math.abs(dx) > Math.abs(dy)) { active = false; return; }
              if (dy < 10) return;
              armed = true;
            }
            pull = Math.max(0, Math.min(MAX, (dy - 10) * 0.55));
            show(pull);
          }, { capture: true, passive: true });
          // The page used the touch itself (it called preventDefault): not a pull.
          addEventListener('touchmove', e => { if (active && e.defaultPrevented) { active = false; hide(); } }, { passive: true });
          addEventListener('touchend', () => {
            if (!active) return;
            active = false;
            if (armed && pull >= TRIGGER) {
              busy = true;
              ring.classList.add('spin');
              ring.style.transition = 'transform .2s ease';
              ring.style.transform = 'translate(-50%,' + (TRIGGER - 40) + 'px)';
              wv.postMessage({ t: 'ptr' });
              setTimeout(() => { busy = false; hide(); }, 5000);
            } else hide();
            armed = false;
          }, { capture: true, passive: true });
          addEventListener('touchcancel', () => { active = false; armed = false; hide(); }, { capture: true, passive: true });
        })();
        """;
}

/// <summary>The downloads button's face: a download arrow with a ring that fills as the downloads progress.</summary>
sealed class DownloadRing : Grid
{
    readonly TextBlock _glyph = new() { FontFamily = Theme.IconFont, Text = Glyph.Download, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Ellipse _track = new() { StrokeThickness = 2.2, Opacity = 0.3 };
    readonly System.Windows.Shapes.Path _arc = new() { StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stroke = Theme.AccentInk };
    double _progress = -1;

    public DownloadRing()
    {
        Width = Height = 28;
        Children.Add(_track);
        Children.Add(_arc);
        Children.Add(_glyph);
        Foreground = Brushes.White;
        Update();
    }

    public Brush Foreground
    {
        get => _glyph.Foreground;
        set { _glyph.Foreground = value; _track.Stroke = value; }
    }

    /// <summary>0–1 while downloading; below 0 hides the ring.</summary>
    public double Progress
    {
        get => _progress;
        set { _progress = value; Update(); }
    }

    void Update()
    {
        bool on = _progress >= 0;
        _track.Visibility = _arc.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        double p = Math.Clamp(_progress, 0.02, 0.999), r = 12.8, c = 14;
        double a = p * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true));
        _arc.Data = new PathGeometry(new[] { fig });
        _track.Margin = new Thickness(c - r);
    }
}
