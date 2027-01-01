namespace Arctolite.UI.Apps.Reader;

/// <summary>The "Aa" sheet, zoom and layout, the guided view, auto-scroll, reading aloud, and the page's own brightness and warmth.</summary>
public sealed partial class ReaderWindow
{
    static Control Row(string title, Control right) { var g = new DockPanel { Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(right, Dock.Right); g.Children.Add(right); var t = Ui.Text(title, 14, wrap: true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t); return g; }
    static readonly (string Name, string Family)[] Fonts = [("Original", ""), ("Georgia", "Georgia"), ("Palatino", "Palatino"), ("Charter", "Charter"), ("New York", "New York"), ("Iowan Old Style", "Iowan Old Style"), ("Baskerville", "Baskerville"), ("Athelas", "Athelas"), ("Hoefler Text", "Hoefler Text"), ("Times New Roman", "Times New Roman"), ("San Francisco", "San Francisco"), ("Avenir Next", "Avenir Next"), ("Seravek", "Seravek"), ("Verdana", "Verdana")];

    public async void ShowAppearance()
    {
        if (_book is null || _view is null || Sheets.IsOpen) return; bool pdf = _book.Kind == BookKind.Pdf, comic = _book.Kind == BookKind.Comic, text = !pdf && !comic; Action? leave = null;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel { Margin = new Thickness(2, 0, 16, 4) }; var themes = new WrapPanel(); var swatches = new List<Border>(); void Mark() { for (int k = 0; k < swatches.Count; k++) { bool on = _s.Theme == ThemeOrder[k]; swatches[k].BorderThickness = new Thickness(on ? 3 : 1); swatches[k].BorderBrush = on ? AccentBrush : Skin.GlassStroke; } }
            for (int i = 0; i < ThemeOrder.Length; i++)
            {
                var t = ThemeOrder[i]; IBrush back = new SolidColorBrush(WebBookView.PageBackground(t)); var label = Ui.Text("Aa", 17, new SolidColorBrush(WebBookView.PageForeground(t)), FontWeight.SemiBold); if (t == ReadTheme.Auto) { var (l, d) = (WebBookView.PageBackground(ReadTheme.Light), WebBookView.PageBackground(ReadTheme.Dark)); back = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, GradientStops = { new(l, 0), new(l, 0.5), new(d, 0.5), new(d, 1) } }; label = Ui.Text("Auto", 12, new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)), FontWeight.Bold); }
                label.HorizontalAlignment = HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center; var sw = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Margin = new Thickness(0, 0, 12, 4), Child = label, Background = back }; AutomationProperties.SetName(sw, ThemeNames[i] + " theme"); ToolTip.SetTip(sw, ThemeNames[i]); swatches.Add(sw); Kit.Pressable(sw, () => { _s.Theme = t; Mark(); ApplyReading(); }); themes.Children.Add(sw);
            }
            Mark(); s.Children.Add(themes); void Chips(string label, string[] names, int at, Action<int> set, string? hint = null) { s.Children.Add(Label(label)); var c = new ChoiceChips(names, at); c.SelectionChanged += i => { set(i); ApplyReading(); }; AutomationProperties.SetName(c, label); s.Children.Add(c); if (hint is not null) s.Children.Add(Hint(hint)); } void Switch(string title, bool on, Action<bool> set) { var t = new ToggleSwitch(on); AutomationProperties.SetName(t, title); t.Toggled += v => { set(v); ApplyReading(); }; s.Children.Add(Row(title, t)); }
            if (comic) leave = ComicOptions(s, Chips);
            if (text)
            {
                var size = Ui.Text($"Text size {_s.FontSize}", 14, Skin.Text, FontWeight.SemiBold); size.VerticalAlignment = VerticalAlignment.Center; void Step(int d) { _s.FontSize = Math.Clamp(_s.FontSize + d, 12, 44); size.Text = $"Text size {_s.FontSize}"; ApplyReading(); } var less = new GlassButton(null, "A−") { MinWidth = 60 }; AutomationProperties.SetName(less, "Smaller text"); less.Click += () => Step(-1); var more = new GlassButton(null, "A+") { MinWidth = 60, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(more, "Bigger text"); more.Click += () => Step(1);
                var both = new StackPanel { Orientation = Orientation.Horizontal, Children = { less, more } }; DockPanel.SetDock(both, Dock.Right); s.Children.Add(new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { both, size } }); s.Children.Add(Hint("Or pinch the page, or press ⌘+ and ⌘−.")); Chips("Font", Fonts.Select(f => f.Name).ToArray(), Math.Max(0, Array.FindIndex(Fonts, f => f.Family == _s.Font)), i => _s.Font = Fonts[i].Family);
                Switch("Bold text", _s.Bold, v => _s.Bold = v); s.Children.Add(Label("Spacing")); var zero = new List<Action>(); var soon = new Debouncer(TimeSpan.FromMilliseconds(120));
                void Space(string name, double min, double max, double step, double usual, Func<double> get, Action<double> set) { var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; var t = Ui.Text(name, 14); t.Width = 130; t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); row.Children.Add(t); var l = new GlassSlider(min, max, get(), step); AutomationProperties.SetName(l, name); Touch.SetDrags(l, true); l.ValueChanged += v => { set(v); soon.Run(ApplyReading); }; row.Children.Add(l); s.Children.Add(row); zero.Add(() => { set(usual); l.Value = usual; }); }
                Space("Between lines", 1.1, 2.4, 0.05, 1.55, () => _s.LineSpacing, v => _s.LineSpacing = Math.Round(v, 2)); Space("Beside the text", 12, 220, 4, 52, () => _s.Beside, v => _s.MarginWidth = (int)v); Space("Between words", -0.1, 0.6, 0.02, 0, () => _s.WordSpace, v => _s.WordSpace = Math.Abs(v) < 0.015 ? 0 : Math.Round(v, 3)); Space("Between letters", -0.03, 0.15, 0.005, 0, () => _s.LetterSpace, v => _s.LetterSpace = Math.Abs(v) < 0.004 ? 0 : Math.Round(v, 3));
                var usual = new GlassButton(G.Refresh, "Usual spacing") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 4) }; usual.Click += () => { foreach (var z in zero) z(); _s.MarginWidth = 0; _s.Margins = 1; ApplyReading(); }; s.Children.Add(usual); Switch("Justify text", _s.Justify, v => _s.Justify = v); Chips("Layout", ["Pages", "Scroll"], _s.Scroll ? 1 : 0, i => _s.Scroll = i == 1); Chips("Columns", ["Auto", "1", "2", "3"], Math.Clamp(_s.Columns, 0, 3), i => _s.Columns = i, "For the Pages layout. Auto shows two side by side in a wide window.");
            }
            if (pdf && _view is PdfBookView pv)
            {
                Chips("Layout", ["Scroll", "Page", "Two pages"], _s.PdfScroll ? 0 : _s.PdfTwo ? 2 : 1, i => { _s.PdfScroll = i == 0; if (i > 0) _s.PdfTwo = i == 2; }); Switch("Dark pages in the Dark and OLED themes", _s.PdfDark, v => _s.PdfDark = v); s.Children.Add(Label("Zoom")); GlassButton Z(string? g, string? t, string name, Action act) { var b = new GlassButton(g, t) { MinWidth = 52, Margin = new Thickness(0, 0, 8, 0) }; AutomationProperties.SetName(b, name); b.Click += act; return b; }
                s.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { Z(G.ZoomOut, null, "Zoom out", () => pv.ZoomBy(1 / 1.25)), Z(null, "Fit", "Fit the page", pv.ZoomReset), Z(G.ZoomIn, null, "Zoom in", () => pv.ZoomBy(1.25)) } }); s.Children.Add(Hint("Or pinch, double-click beside the text, or press ⌘+ and ⌘−."));
            }
            Chips("Page turn", ["Slide", "Curl", "None"], Math.Clamp(_s.PageTurn, 0, 2), i => _s.PageTurn = i, "Swipe with two fingers, click the sides or use the arrow keys. For the Pages layout."); ReadingAidOptions(s, done); if (text || pdf) VoiceOptions(s);
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var end = SheetHost.Buttons(ok); var root = new DockPanel(); var head = SheetHost.Header("Appearance"); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(end, Dock.Bottom); root.Children.Add(head); root.Children.Add(end); root.Children.Add(Kit.Scroller(s)); return root;
        }, 540); leave?.Invoke(); SaveSoon(); if (_view is not null) TakeKeys();
    }

    internal void ApplyFor() => ApplyReading();
    void ApplyReading() { ApplyHere(); foreach (var w in All) if (w != this && w.IsReading) w.ApplyHere(); }
    void ApplyHere()
    {
        if (_view is null) return; Look(ReadingLook()); _view.Apply(_s); if (Auto is { AutoScrolling: true } au && (_view is PdfBookView ? !_s.PdfScroll : !_s.Scroll)) { au.SetAuto(false, au.AutoSpeed, false); au.AutoChanged -= OnAutoChanged; ShowAutoBar(false); _autoRestorePaged = false; } ApplyTint(); ColorReadingChrome(); SaveSoon();
    }
    /// <summary>A pinch over an ebook: the text grows or shrinks by at least one step.</summary>
    void ScaleText(double factor) { if (_view is not WebBookView || Math.Abs(factor - 1) < 0.01) return; int old = _s.FontSize, size = (int)Math.Round(old * factor); if (size == old) size += factor > 1 ? 1 : -1; size = Math.Clamp(size, 12, 44); if (size == old) return; _s.FontSize = size; ApplyReading(); Toast($"Text size {size}"); }
    public void Bigger(int dir) { if (_view is PdfBookView p) p.ZoomBy(dir > 0 ? 1.25 : 1 / 1.25); else if (_view is ComicBookView c) c.ZoomBy(dir > 0 ? 1.25 : 1 / 1.25); else if (_view is not null) { _s.FontSize = Math.Clamp(_s.FontSize + dir, 12, 44); ApplyReading(); } }
    public void SizeBack() { if (_view is PdfBookView p) p.ZoomReset(); else if (_view is ComicBookView c) c.ResetZoom(); else if (_view is not null) { _s.FontSize = 20; ApplyReading(); } }
    /// <summary>⌘1 scrolling, ⌘2 one page, ⌘3 two pages.</summary>
    public void SetLayout(int to) { if (_view is null) return; if (_view is PdfBookView) { _s.PdfScroll = to == 0; if (to > 0) _s.PdfTwo = to == 2; } else if (_view is ComicBookView) { if (to == 0) _s.ComicFit = 1; else { _s.ComicFit = 0; _s.ComicSpreads = to; } } else { _s.Scroll = to == 0; if (to > 0) _s.Columns = to; } ApplyReading(); }

    // ───────── comics ─────────

    const string GuidedGlyph = "sf:rectangle.3.group"; GlassButton? _guidedBtn; static readonly string[] ComicFitNames = ["Fit screen", "Fit width", "Fit height", "Actual size"]; const string StripGlyph = "sf:rectangle.split.1x2";
    public void ToggleGuided() { if (_view is not ComicBookView cv) return; cv.SetGuided(!cv.Guided); StyleGuidedPill(); SaveSoon(); Toast(cv.Guided ? "Guided view: click the right side, swipe or press → for the next panel" : "Guided view off: whole pages"); }
    void StyleGuidedPill()
    {
        if (_guidedBtn is not { } pill) return; bool on = _view is ComicBookView cv ? cv.Guided : _s.ComicGuided; pill.SetAccent(on); if (on) { pill.BorderThickness = default; return; } var fg = WebBookView.PageForeground(_s.PageTheme); pill.SetRest(Brushes.Transparent); pill.SetForeground(new SolidColorBrush(fg)); pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, fg.R, fg.G, fg.B)); pill.BorderThickness = new Thickness(1.5);
    }
    void GuidedHintOnce() { if (_view is not ComicBookView { Guided: true } || _s.ComicGuidedHintShown) return; _s.ComicGuidedHintShown = true; SaveSoon(); Toast("Guided view is on: the camera glides from panel to panel. Click the right side, swipe or press → for the next one.", "Turn off", () => { if (_view is ComicBookView { Guided: true }) ToggleGuided(); }); }
    void ComicFitMenu(Control? anchor)
    {
        if (_view is not ComicBookView cv) return; var items = new List<MenuItemSpec>(); for (int i = 0; i < ComicFitNames.Length; i++) { int fit = i; items.Add(new(_s.ComicFit == fit && !cv.Guided && !cv.Strip ? Glyph.Check : " ", ComicFitNames[i], () => { cv.SetStrip(false); _s.ComicFit = fit; _s.ComicGuided = false; ApplyReading(); })); }
        items.Add(new(cv.Strip ? Glyph.Check : StripGlyph, "Long strip (webtoons)", () => { cv.SetStrip(!cv.Strip); StyleGuidedPill(); SaveSoon(); }, Hint: "S"));
        items.AddRange([new("-", "-", null), new(G.ZoomIn, "Zoom in", () => cv.ZoomBy(1.4), Hint: "⌘+"), new(G.ZoomOut, "Zoom out", () => cv.ZoomBy(1 / 1.4), Hint: "⌘−"), new(G.Refresh, "Back to the whole page", cv.ResetZoom, Hint: "⌘0"), new(cv.Guided ? Glyph.Check : GuidedGlyph, "Guided view (panel by panel)", ToggleGuided, Hint: "G")]); ShowMenu(items, anchor, "Zoom and fit");
    }
    Action? ComicOptions(StackPanel s, Action<string, string[], int, Action<int>, string?> chips)
    {
        if (_view is not ComicBookView cv) return null; chips("Fit", ["Screen", "Width", "Height", "Actual size", "Long strip"], cv.Strip ? 4 : Math.Clamp(_s.ComicFit, 0, 3), i => { cv.SetStrip(i == 4); if (i < 4) _s.ComicFit = i; StyleGuidedPill(); }, "Long strip puts the pictures one under the other, for webtoons (very tall comics open that way by themselves). Pinch, double-click or press ⌘+ to zoom; drag or scroll to move around."); var found = Ui.Text("", 13, Skin.SubText, FontWeight.SemiBold, wrap: true); found.Margin = new Thickness(0, 6, 0, 0); void Say() => found.Text = cv.GuidedDiagnostic; Say(); cv.Moved += Say;
        s.Children.Add(SwitchRow("Guided view (panel by panel)", "The camera glides from panel to panel, then on to the next page. Pages whose panels can't be told apart are shown in parts, in reading order.", _s.ComicGuided, on => { if (on && cv.Strip) cv.SetStrip(false); _s.ComicGuided = on; ApplyReading(); Say(); })); s.Children.Add(found); double[] ms = [900, 750, 600]; int at = Array.IndexOf(ms, GuidedCamera.ClampMoveMs(_s.ComicCameraMs)); chips("Camera", ["Gentle", "Normal", "Quick"], at < 0 ? 1 : at, i => _s.ComicCameraMs = ms[i], null);
        s.Children.Add(SwitchRow("Slow drift on big panels", "A gentle push in while you read a large panel. With Reduce Motion on, panels change with a quick fade instead.", _s.ComicDrift, on => { _s.ComicDrift = on; SaveSoon(); })); chips("Pages", ["Auto", "One", "Two"], Math.Clamp(_s.ComicSpreads, 0, 2), i => _s.ComicSpreads = i, "Auto shows two side by side in a wide window (the cover and double pages stay alone)."); var rtl = new ToggleSwitch(_s.ComicRtl); AutomationProperties.SetName(rtl, "Right to left (manga)"); rtl.Toggled += on => { _s.ComicRtl = on; ApplyReading(); }; s.Children.Add(Row("Right to left (manga)", rtl)); PictureOptions(s, cv); return () => cv.Moved -= Say;
    }

    /// <summary>Touching up a comic's pictures on screen: old scans get white paper and black ink back. The file stays as it is.</summary>
    void PictureOptions(StackPanel s, ComicBookView cv)
    {
        s.Children.Add(Label("Pictures")); var wait = new Debouncer(TimeSpan.FromMilliseconds(120)); void Soon() => wait.Run(() => { cv.Retone(); SaveSoon(); });
        var paper = new ToggleSwitch(_s.ComicPaper); AutomationProperties.SetName(paper, "White paper"); paper.Toggled += on => { _s.ComicPaper = on; Soon(); }; s.Children.Add(Row("White paper (for yellowed or faded scans)", paper)); var all = new List<(GlassSlider S, Action Zero)>();
        void One(string name, double min, Func<double> get, Action<double> set) { var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; var t = Ui.Text(name, 14); t.Width = 96; t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Left); row.Children.Add(t); var l = new GlassSlider(min, 1, get(), 0.02); AutomationProperties.SetName(l, name); Touch.SetDrags(l, true); l.ValueChanged += v => { set(Math.Abs(v) < 0.03 ? 0 : v); Soon(); }; row.Children.Add(l); s.Children.Add(row); all.Add((l, () => { set(0); l.Value = 0; })); }
        One("Light", -1, () => _s.ComicLight, v => _s.ComicLight = v); One("Contrast", -1, () => _s.ComicContrast, v => _s.ComicContrast = v); One("Colours", -1, () => _s.ComicColour, v => _s.ComicColour = v); One("Sharpness", 0, () => _s.ComicSharp, v => _s.ComicSharp = v);
        var back = new GlassButton(G.Refresh, "As drawn") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) }; back.Click += () => { foreach (var (_, zero) in all) zero(); _s.ComicPaper = false; paper.IsOn = false; Soon(); }; s.Children.Add(back); s.Children.Add(Hint("Only how they look here; the comic's file isn't changed. For every comic."));
    }

    // ───────── brightness, warmth, auto-scroll ─────────

    Border? _dim, _warm, _autoBar, _aloudBar; GlassSlider? _autoSlider; GlassButton? _autoPause, _aloudPause; TextBlock? _autoLabel, _aloudLabel; bool _autoRestorePaged; IAutoScroll? Auto => _view as IAutoScroll;
    void BuildTintLayers() { _dim = new Border { Background = Brushes.Black, IsHitTestVisible = false, Opacity = 0 }; _warm = new Border { IsHitTestVisible = false, Opacity = 0 }; _readHost.Children.Add(_warm); _readHost.Children.Add(_dim); ApplyTint(); }
    void ApplyTint() { if (_dim is not null) { _dim.Opacity = ScreenTint.DimOpacity(_s.Brightness); _dim.IsVisible = _dim.Opacity > 0; } if (_warm is not null) { var (r, g, b, o) = ScreenTint.Warm(_s.Warmth); _warm.Background = new SolidColorBrush(Color.FromRgb(r, g, b)); _warm.Opacity = o; _warm.IsVisible = o > 0; } }
    void ReadingAidOptions(StackPanel s, Action<bool?> done)
    {
        void Slide(string name, double min, double now, Action<double> set) { s.Children.Add(Label(name)); var l = new GlassSlider(min, 1, Math.Clamp(now, min, 1), 0.01); AutomationProperties.SetName(l, name); Touch.SetDrags(l, true); l.ValueChanged += v => { set(v); ApplyTint(); }; l.Committed += _ => SaveSoon(); s.Children.Add(l); } Slide("Brightness", 0.2, _s.Brightness, v => _s.Brightness = v); Slide("Warmth", 0, _s.Warmth, v => _s.Warmth = v); s.Children.Add(Hint("These dim and warm the page in Arctolite Reader only."));
        if (_view is not IAutoScroll a) return; s.Children.Add(Label("Auto-scroll")); bool on = a.AutoScrolling; var start = new GlassButton(on ? G.Stop : G.Play, on ? "Stop auto-scroll" : "Start auto-scroll", accent: !on) { HorizontalAlignment = HorizontalAlignment.Left }; start.Click += () => { done(true); ToggleAuto(); }; s.Children.Add(start); s.Children.Add(Hint("The page scrolls by itself. Scroll up or down to change the speed (or use the slider); click the page to pause."));
    }
    public void ToggleAuto() { if (Auto is not { } a) return; if (a.AutoScrolling) StopAutoScroll(); else StartAutoScroll(); }
    void StartAutoScroll()
    {
        if (Auto is not { AutoScrolling: false } auto || _book is null) return; bool pdf = _view is PdfBookView; _autoRestorePaged = pdf ? !_s.PdfScroll : !_s.Scroll; if (_autoRestorePaged) { if (pdf) _s.PdfScroll = true; else _s.Scroll = true; bool keep = _autoRestorePaged; ApplyReading(); _autoRestorePaged = keep; } auto.AutoChanged -= OnAutoChanged; auto.AutoChanged += OnAutoChanged; auto.SetAuto(true, _s.AutoScrollSpeed, false); ShowAutoBar(true); ShowChrome(false);
    }
    void StopAutoScroll() { if (Auto is { } auto) { auto.SetAuto(false, auto.AutoSpeed, false); auto.AutoChanged -= OnAutoChanged; } ShowAutoBar(false); if (_autoRestorePaged) { if (_view is PdfBookView) _s.PdfScroll = false; else _s.Scroll = false; ApplyReading(); } _autoRestorePaged = _autoUnseen = false; }
    void RestoreAutoLayout() { if (!_autoRestorePaged) return; if (_book?.Kind == BookKind.Pdf) _s.PdfScroll = false; else _s.Scroll = false; _autoRestorePaged = false; AppHost.Save(App, _s); }
    void OnAutoChanged() { if (Auto is not { } a) return; _s.AutoScrollSpeed = a.AutoSpeed; SaveSoon(); UpdateAutoBar(); }
    static GlassButton Small(string glyph, string name, Action act) { var b = new GlassButton(glyph, null) { Width = 40, MinWidth = 40, Height = 38, Margin = new Thickness(2, 0) }; AutomationProperties.SetName(b, name); ToolTip.SetTip(b, name); b.Click += act; return b; }
    void ShowAutoBar(bool on)
    {
        if (on && _autoBar is null)
        {
            _autoPause = Small(G.Pause, "Pause auto-scroll", () => { if (Auto is { } a) { a.SetAuto(true, a.AutoSpeed, !a.AutoPaused); UpdateAutoBar(); } }); _autoSlider = new GlassSlider(0, 1, AutoScrollMath.ToSlider(_s.AutoScrollSpeed), 0) { Width = 190, Margin = new Thickness(4, 0) }; AutomationProperties.SetName(_autoSlider, "Auto-scroll speed"); Touch.SetDrags(_autoSlider, true); _autoLabel = Ui.Text("", 13, Skin.SubText, FontWeight.SemiBold); _autoLabel.VerticalAlignment = VerticalAlignment.Center; _autoLabel.Width = 62;
            _autoSlider.ValueChanged += v => { if (Auto is not { } a) return; a.SetAuto(true, AutoScrollMath.FromSlider(v), a.AutoPaused); _s.AutoScrollSpeed = a.AutoSpeed; if (!a.AutoPaused) _autoLabel.Text = Speed(a.AutoSpeed); }; _autoSlider.Committed += _ => SaveSoon(); _autoBar = Floating(new StackPanel { Orientation = Orientation.Horizontal, Children = { _autoPause, _autoSlider, _autoLabel, Small(G.Close, "Stop auto-scroll", StopAutoScroll) } }, 36); _readHost.Children.Add(_autoBar); PlaceBars();
        }
        if (_autoBar is null) return; ColorFloating(_autoBar); _autoBar.IsVisible = on; UpdateAutoBar();
    }
    static string Speed(double v) => $"{(int)Math.Round(v)} pt/s";
    void UpdateAutoBar() { if (Auto is not { } a || _autoBar is null) return; if (_autoPause is not null) { _autoPause.GlyphText = a.AutoPaused ? G.Play : G.Pause; AutomationProperties.SetName(_autoPause, a.AutoPaused ? "Go on scrolling" : "Pause auto-scroll"); } if (_autoSlider is { IsDragging: false }) _autoSlider.Value = AutoScrollMath.ToSlider(a.AutoSpeed); if (_autoLabel is not null) _autoLabel.Text = a.AutoPaused ? "Paused" : Speed(a.AutoSpeed); }

    // ───────── reading aloud ─────────

    ReadAloud? _aloud; internal ReadAloud? Aloud => _aloud;
    /// <summary>Reads aloud from the selection, or from the top of the page; again: pause.</summary>
    public async void ReadAloudNow()
    {
        if (_view is not ISpoken book) { if (_view is ComicBookView) Toast("Comics are pictures, so there's nothing to read aloud."); return; } if (_aloud is { On: true } on && Notable is not { HasSelection: true }) { on.Toggle(); return; } _aloud?.Stop(); if (_autoBar is { IsVisible: true }) StopAutoScroll(); var view = _view; var a = _aloud = new ReadAloud(book, _s, UpdateAloudBar); await a.Start(); if (_view != view) { a.Stop(); return; } if (a.Problem is { } why) Toast(why); else { Notable?.ClearSelection(); ShowChrome(false); }
    }
    void UpdateAloudBar()
    {
        bool on = _aloud is { On: true } && IsReading; if (!on) { if (_aloudBar is not null) _aloudBar.IsVisible = false; return; }
        if (_aloudBar is null)
        {
            _aloudPause = Small(G.Pause, "Pause", () => _aloud?.Toggle()); GlassButton? voice = null; voice = Small("sf:person.wave.2", "Voice and speed", () => VoiceMenu(voice)); _aloudLabel = Ui.Text("", 13, Skin.SubText, FontWeight.SemiBold); _aloudLabel.VerticalAlignment = VerticalAlignment.Center; _aloudLabel.Width = 44; _aloudLabel.TextAlignment = TextAlignment.Center;
            _aloudBar = Floating(new StackPanel { Orientation = Orientation.Horizontal, Children = { Small(G.Prev, "Previous sentence", () => _aloud?.Skip(-1)), _aloudPause, Small(G.Next, "Next sentence", () => _aloud?.Skip(1)), _aloudLabel, voice, Small(G.Close, "Stop reading aloud", () => _aloud?.Stop()) } }, 36); _readHost.Children.Add(_aloudBar); PlaceBars();
        }
        ColorFloating(_aloudBar); _aloudBar.IsVisible = true; _aloudPause!.GlyphText = _aloud!.Paused ? G.Play : G.Pause; AutomationProperties.SetName(_aloudPause, _aloud.Paused ? "Go on reading" : "Pause"); _aloudLabel!.Text = $"{_s.VoiceRate:0.##}×";
    }
    static readonly double[] Rates = [0.75, 1, 1.25, 1.5, 2];
    void VoiceMenu(Control? anchor)
    {
        var items = Rates.Select(r => new MenuItemSpec(Math.Abs(_s.VoiceRate - r) < 0.01 ? Glyph.Check : " ", r == 1 ? "Normal speed" : $"{r:0.##}× speed", () => { _s.VoiceRate = r; SaveSoon(); _aloud?.Again(); UpdateAloudBar(); })).ToList(); items.Add(new("-", "-", null)); items.Add(new("sf:person.wave.2", "Choose a Voice…", ChooseVoice)); ShowMenu(items, anchor);
    }
    static string Named(ReaderVoice v) { string l; try { l = System.Globalization.CultureInfo.GetCultureInfo(v.Language).DisplayName; } catch (System.Globalization.CultureNotFoundException) { l = v.Language; } return $"{v.Name} · {l}{(v.Quality > 1 ? " · " + v.Kind : "")}"; }
    async void ChooseVoice()
    {
        var all = await Task.Run(() => { ReadAloud.ForgetVoices(); return ReadAloud.Voices; }); var here = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; var list = all.OrderByDescending(v => v.Language.StartsWith(here, StringComparison.OrdinalIgnoreCase)).ThenBy(v => v.Language).ThenByDescending(v => v.Quality).ToList(); int pick = await Sheets.Pick("Voice", new[] { (_s.Voice.Length == 0 ? Glyph.Check : " ", "The best one for each book's language") }.Concat(list.Select(v => (v.Id == _s.Voice ? Glyph.Check : " ", Named(v)))).ToList(), "Better voices can be downloaded in System Settings › Accessibility › Spoken Content.");
        if (pick < 0) return; _s.Voice = pick == 0 ? "" : list[pick - 1].Id; SaveSoon(); _aloud?.Again();
    }
    void VoiceOptions(StackPanel s)
    {
        s.Children.Add(Label("Read aloud")); var rate = new ChoiceChips(Rates.Select(r => $"{r:0.##}×").ToArray(), Math.Max(0, Array.FindIndex(Rates, r => Math.Abs(r - _s.VoiceRate) < 0.01))); rate.SelectionChanged += i => { _s.VoiceRate = Rates[i]; SaveSoon(); _aloud?.Again(); UpdateAloudBar(); }; s.Children.Add(rate); var v = new GlassButton("sf:person.wave.2", "Choose a Voice…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; v.Click += ChooseVoice; s.Children.Add(v); s.Children.Add(Hint("Read by the voices on this Mac; no text leaves it."));
    }
}
