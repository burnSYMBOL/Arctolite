using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The Home top bar's time and date, styled by <see cref="TopClockSettings"/> (font, weight, size, colour, shadow,
/// formats, order). The customise sheet's preview is another instance. Shared Theme brushes are only ever assigned as
/// plain values; custom and animated colours use brushes made here (the animated ones are recoloured by
/// <see cref="AccentFx"/>, which pauses them like every accent animation).
/// </summary>
public sealed class TopClockFace : StackPanel
{
    readonly TextBlock _time, _date;
    /// <summary>The time with its accent glow behind it: two copies in the glow's own brushes, blurred like the AI island's glow.</summary>
    readonly Grid _timeHost = new();
    readonly TextBlock _glowSoft, _glowEdge;
    readonly GlowHalo _halo;
    /// <summary>Owns the animated brushes: shown only while the colour is animated, so the accent clock sleeps otherwise.</summary>
    readonly Border _animOwner = new() { Width = 0, Height = 0, Visibility = Visibility.Collapsed };
    LinearGradientBrush? _animTime, _animDate;
    AccentPalette _palette = AccentPalette.Gemini;
    TopClockSettings _c = new();
    bool _showTime = true, _showDate = true;
    HorizontalAlignment _align = HorizontalAlignment.Left;
    static readonly Dictionary<string, FontFamily> FontCache = new(StringComparer.OrdinalIgnoreCase);

    public TopClockFace()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent; // the gaps take right-clicks and holds too
        _time = Ui.Text("", 34, Theme.Text, FontWeights.SemiBold);
        _time.FontFamily = Theme.DisplayFont;
        _time.TextTrimming = TextTrimming.None;
        _date = Ui.Text("", 15, Theme.SubText);
        _date.TextTrimming = TextTrimming.None;
        // The accent glow on the time (Settings › Appearance or the clock's sheet; off by default).
        _halo = AccentGlow.Create(_timeHost, () => AccentGlow.ClockGlow && _showTime);
        var (softFx, edgeFx) = GlowRenderer.TextEffects();
        _glowSoft = new TextBlock { Foreground = _halo.Soft, Effect = softFx, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _glowEdge = new TextBlock { Foreground = _halo.Edge, Effect = edgeFx, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _halo.ShownChanged = ShowGlow;
        _timeHost.Children.Add(_glowSoft);
        _timeHost.Children.Add(_glowEdge);
        _timeHost.Children.Add(_time);
        Children.Add(_timeHost);
        Children.Add(_date);
        Children.Add(_animOwner);
        AutomationProperties.SetLiveSetting(_time, AutomationLiveSetting.Off);
    }

    void ShowGlow(bool on)
    {
        var v = on ? Visibility.Visible : Visibility.Collapsed;
        _glowSoft.Visibility = _glowEdge.Visibility = v;
        if (on) SyncGlow();
    }

    /// <summary>The glow copies follow the time's text, font and size.</summary>
    void SyncGlow()
    {
        if (_glowSoft.Visibility != Visibility.Visible) return;
        _glowSoft.Opacity = AccentGlow.Opacity;
        _glowEdge.Opacity = AccentGlow.EdgeOpacity * 0.6; // over glyphs a full crisp band would blur the time itself
        foreach (var g in new[] { _glowSoft, _glowEdge })
        {
            g.Text = _time.Text;
            g.FontFamily = _time.FontFamily;
            g.FontSize = _time.FontSize;
            g.FontWeight = _time.FontWeight;
            g.TextTrimming = TextTrimming.None;
            g.HorizontalAlignment = _time.HorizontalAlignment;
            g.VerticalAlignment = _time.VerticalAlignment;
        }
    }

    public static FontFamily FontFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Theme.DisplayFont;
        if (!FontCache.TryGetValue(name, out var f))
        {
            try { f = new FontFamily(name + ", Segoe UI"); }
            catch (Exception ex) { Log.Note("Clock font: " + ex.Message); f = Theme.DisplayFont; }
            FontCache[name] = f;
        }
        return f;
    }

    static FontWeight WeightOf(ClockWeight w) => w switch
    {
        ClockWeight.Light => FontWeights.Light,
        ClockWeight.Regular => FontWeights.Normal,
        ClockWeight.Bold => FontWeights.Bold,
        _ => FontWeights.SemiBold,
    };

    /// <summary>Left in the left group, right in the right group, centred when centred.</summary>
    public void SetAlign(HorizontalAlignment a)
    {
        _align = a;
        if (Orientation == Orientation.Vertical) { _timeHost.HorizontalAlignment = a; _date.HorizontalAlignment = a; }
    }

    public void Apply(AppSettings s) => Apply(s.HomeClock, s.Layout.ShowClock, s.Layout.ShowDate, s.Layout.LabelGradient);

    public void Apply(TopClockSettings c, bool showTime, bool showDate, bool labelGradient)
    {
        _c = c;
        _showTime = showTime;
        _showDate = showDate;
        _timeHost.Visibility = showTime ? Visibility.Visible : Visibility.Collapsed;
        _date.Visibility = showDate ? Visibility.Visible : Visibility.Collapsed;

        // Order: date below, above, or beside the time.
        Children.Clear();
        if (c.Order == ClockDateOrder.Above) { Children.Add(_date); Children.Add(_timeHost); }
        else { Children.Add(_timeHost); Children.Add(_date); }
        Children.Add(_animOwner);
        bool beside = c.Order == ClockDateOrder.Beside;
        Orientation = beside ? Orientation.Horizontal : Orientation.Vertical;
        _date.Margin = beside && showTime ? new Thickness(12, 0, 0, 0) : new Thickness(0);
        _timeHost.VerticalAlignment = _date.VerticalAlignment = VerticalAlignment.Center;
        if (beside) { _timeHost.HorizontalAlignment = _date.HorizontalAlignment = HorizontalAlignment.Left; }
        else SetAlign(_align);

        // Font, weight, size.
        var font = FontFor(c.Font);
        _time.FontFamily = font;
        _date.FontFamily = c.Font is null ? Theme.UiFont : font;
        _time.FontWeight = WeightOf(c.Weight);
        _date.FontWeight = c.Weight switch { ClockWeight.Light => FontWeights.Light, ClockWeight.Bold => FontWeights.SemiBold, _ => FontWeights.Normal };
        _time.FontSize = Theme.Fs(c.Size);
        _date.FontSize = Theme.Fs(TopClock.DateSize(c.Size));

        // Colour.
        var mode = Theme.HighContrast && c.ColorMode == ClockColorMode.Animated ? ClockColorMode.Accent : c.ColorMode;
        _animOwner.Visibility = mode == ClockColorMode.Animated ? Visibility.Visible : Visibility.Collapsed;
        _date.Opacity = mode == ClockColorMode.Follow ? 1 : 0.85;
        switch (mode)
        {
            case ClockColorMode.Accent:
                _time.Foreground = Theme.AccentBrush; // a plain value: it stays live with the accent
                _date.Foreground = Theme.AccentBrush;
                break;
            case ClockColorMode.Custom:
            {
                var b = new SolidColorBrush(Theme.Parse(c.CustomColor, Colors.White)); // our own brush
                _time.Foreground = b;
                _date.Foreground = b;
                break;
            }
            case ClockColorMode.Animated:
                _palette = c.Palette;
                _animTime ??= AccentFx.Linear(_animOwner, FxMode.Fixed, Spec, stops: 6);
                _animDate ??= AccentFx.Linear(_animOwner, FxMode.Fixed, Spec, stops: 6, offset: 0.6);
                AccentFx.Repaint(_animTime);
                AccentFx.Repaint(_animDate);
                _time.Foreground = _animTime;
                _date.Foreground = _animDate;
                break;
            default:
                _time.Foreground = labelGradient && !Theme.HighContrast ? Theme.LabelGradient : Theme.Text;
                _date.Foreground = Theme.SubText;
                break;
        }

        Effect = c.Shadow && !Theme.HighContrast
            ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1.5, Direction = 270, Opacity = 0.6 }
            : null;
        Tick();
        AccentFx.Refresh(); // showing or hiding the time may show or hide its glow
    }

    (AccentAnimation, IReadOnlyList<Rgb>) Spec() => (AccentAnimation.Wave, AccentFx.PaletteFor(AccentAnimation.Wave, _palette));

    /// <summary>Shows the current time and date (called every second).</summary>
    public void Tick()
    {
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        if (_showTime) { _time.Text = TopClock.Time(now, _c, culture); SyncGlow(); }
        if (_showDate) _date.Text = TopClock.Date(now, _c, culture);
        var name = string.Join(", ", new[] { _showTime ? _time.Text : null, _showDate ? _date.Text : null }.Where(x => !string.IsNullOrEmpty(x)));
        AutomationProperties.SetName(this, name.Length > 0 ? name + ". Right-click or touch and hold to customise." : "Clock");
    }
}

/// <summary>
/// The clock's customise sheet (right-click or touch and hold the clock on Home, or Settings › Layout › Home ›
/// Clock and date): what shows, 12/24 hours and seconds, date presets or your own pattern, order, font, weight,
/// size, colour, shadow and place. Every change shows at once (in the preview and on Home) and is saved.
/// </summary>
internal static class HomeClockSheet
{
    /// <summary>A change was made (the top bar re-applies the clock at once, without a full settings pass).</summary>
    public static event Action? Changed;

    /// <summary>Fonts offered first (only the installed ones show). Null is Arctolite's own display font.</summary>
    static readonly string?[] Curated =
    {
        null, "Segoe UI Variable Display", "Segoe UI", "Bahnschrift", "Cascadia Code", "Georgia", "Consolas",
        "Arial", "Times New Roman", "Segoe Print", "Impact", "Courier New",
    };

    static readonly (AccentPalette p, string name)[] Palettes =
    {
        (AccentPalette.Accent, "Accent"), (AccentPalette.Gemini, "Gemini"), (AccentPalette.Aurora, "Aurora"), (AccentPalette.Sunset, "Sunset"),
        (AccentPalette.Ocean, "Ocean"), (AccentPalette.Neon, "Neon"), (AccentPalette.Forest, "Forest"), (AccentPalette.Candy, "Candy"),
        (AccentPalette.Fire, "Fire"), (AccentPalette.Ice, "Ice"), (AccentPalette.Pastel, "Pastel"), (AccentPalette.Custom, "My colours"),
    };

    static List<string>? _installed; // every installed font family name, loaded once off the UI thread

    public static Task Show(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var s = data.Settings;
        s.HomeClock ??= new TopClockSettings();
        var c = s.HomeClock;
        var l = s.Layout;
        var ui = Dispatcher.CurrentDispatcher;

        return host.Sheets.Show<bool?>(done =>
        {
            var root = new DockPanel();
            var head = SheetHost.Header("Clock and date", "Changes show right away, here and on Home.");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            // ── live preview ──
            var face = new TopClockFace { HorizontalAlignment = HorizontalAlignment.Center };
            var previewCard = new Border
            {
                CornerRadius = new CornerRadius(18), Padding = new Thickness(20, 16, 20, 16), Margin = new Thickness(0, 0, 0, 12), MinHeight = 90,
                Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x67), Color.FromRgb(0x6B, 0x2A, 0x5E), 25), // a little "wallpaper"
                Child = face,
            };
            AutomationProperties.SetName(previewCard, "Preview");
            DockPanel.SetDock(previewCard, Dock.Top);
            root.Children.Add(previewCard);
            var timer = new Ticker(Arctolite.Core.Power.TickKind.Clock) { Interval = TimeSpan.FromSeconds(1) }; // 3.18: flips with the second
            timer.Tick += (_, _) => face.Tick();
            // 3.17: ticks only while the preview can be seen (and shows the right time at once when it can again).
            Seen.PresenceWatch.Attach(previewCard, seen => { if (seen) { face.Tick(); timer.Start(); } else timer.Stop(); });

            var reset = new GlassButton(Glyph.Refresh, "Reset") { MinHeight = 56, MinWidth = 120 };
            var close = new GlassButton(null, "Done", accent: true) { MinWidth = 140, MinHeight = 56 };
            close.Click += () => done(true);
            var bottom = SheetHost.Buttons(reset, close);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            var body = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });

            void Live(bool save = true)
            {
                face.Apply(c, l.ShowClock, l.ShowDate, l.LabelGradient);
                if (save) data.SaveSettingsQuietly();
                try { Changed?.Invoke(); } catch (Exception ex) { Log.Note("Clock: " + ex.Message); }
            }
            reset.Click += () =>
            {
                s.HomeClock = c = new TopClockSettings();
                l.ShowClock = l.ShowDate = true;
                Live();
                done(true);
                host.Toast("The clock is back to how it was.");
            };

            void Section(string title)
            {
                var t = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
                t.Margin = new Thickness(2, body.Children.Count == 0 ? 0 : 18, 0, 8);
                body.Children.Add(t);
            }
            FrameworkElement SwitchRow(string label, string? hint, bool on, Action<bool> set)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), MinHeight = Theme.MinTarget };
                var sw = new ToggleSwitch(on) { VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(sw, label);
                sw.Toggled += v => set(v);
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                text.Children.Add(Ui.Text(label, 16, Theme.Text));
                if (hint is not null) text.Children.Add(Ui.Text(hint, 13, Theme.SubText, wrap: true));
                row.Children.Add(text);
                body.Children.Add(row);
                return row;
            }
            ChoiceChips Chips(string? label, IReadOnlyList<string> options, int selected, Action<int> changed)
            {
                if (label is not null)
                {
                    var t = Ui.Text(label, 14, Theme.Text);
                    t.Margin = new Thickness(2, 6, 0, 2);
                    body.Children.Add(t);
                }
                var chips = new ChoiceChips(options, Math.Clamp(selected, 0, options.Count - 1));
                foreach (var b in chips.Children.OfType<GlassButton>()) b.MinHeight = Math.Max(48, Theme.MinTarget);
                chips.SelectionChanged += changed;
                body.Children.Add(chips);
                return chips;
            }

            // ── show ──
            Section("Show");
            SwitchRow("Time", null, l.ShowClock, v => { l.ShowClock = v; Live(); });
            SwitchRow("Date", null, l.ShowDate, v => { l.ShowDate = v; Live(); });
            body.Children.Add(Ui.Text("Turn both off to hide the clock. Bring it back here, in Settings › Layout › Home, or in edit mode (Top bar).", 13, Theme.SubText, wrap: true));

            // ── time ──
            Section("Time");
            Chips(null, new[] { "Like Windows", "12-hour", "24-hour" }, (int)c.Hours, i => { c.Hours = (ClockHours)i; Live(); });
            SwitchRow("Seconds", null, c.Seconds, v => { c.Seconds = v; Live(); });

            // ── date ──
            Section("Date");
            var sample = new DateTime(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day);
            var culture = CultureInfo.CurrentCulture;
            var dateNames = TopClock.Presets.Select(p => p == ClockDateStyle.Custom ? "Custom…" : TopClock.Format(sample, TopClock.DatePattern(p, null), culture)).ToList();
            var custom = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            var box = new GlassTextBox("Pattern, e.g. ddd d MMM yyyy", c.CustomDate);
            AutomationProperties.SetName(box.Box, "Custom date pattern");
            var check = Ui.Text("", 13, Theme.SubText, wrap: true);
            check.Margin = new Thickness(4, 6, 0, 0);
            var help = Ui.Text("d 7 · dd 07 · ddd Mon · dddd Monday · M 12 · MM 12 · MMM Dec · MMMM December · yy 26 · yyyy 2026. Put other words in 'quotes'.", 12.5, Theme.SubText, wrap: true);
            help.Margin = new Thickness(4, 4, 0, 0);
            custom.Children.Add(box);
            custom.Children.Add(check);
            custom.Children.Add(help);
            void ShowCheck()
            {
                var err = TopClock.Validate(box.Text);
                check.Text = err ?? "Looks like: " + TopClock.Format(DateTime.Now, box.Text.Trim(), culture);
                check.Foreground = err is null ? Theme.SubText : Theme.Danger;
            }
            box.Box.TextChanged += (_, _) =>
            {
                ShowCheck();
                if (TopClock.Validate(box.Text) is null)
                {
                    c.CustomDate = box.Text.Trim();
                    c.DateStyle = ClockDateStyle.Custom;
                    Live();
                }
            };
            ShowCheck();
            Chips(null, dateNames, Array.IndexOf(TopClock.Presets, c.DateStyle), i =>
            {
                var style = TopClock.Presets[i];
                custom.Visibility = style == ClockDateStyle.Custom ? Visibility.Visible : Visibility.Collapsed;
                // Custom only takes effect once the pattern is valid (the last good one stays until then).
                if (style != ClockDateStyle.Custom || TopClock.Validate(c.CustomDate) is null) c.DateStyle = style;
                Live();
                if (style == ClockDateStyle.Custom) box.Box.Focus();
            });
            custom.Visibility = c.DateStyle == ClockDateStyle.Custom ? Visibility.Visible : Visibility.Collapsed;
            body.Children.Add(custom);
            Chips("Where the date goes", new[] { "Below the time", "Above the time", "Beside the time" }, (int)c.Order, i => { c.Order = (ClockDateOrder)i; Live(); });

            // ── font ──
            Section("Font");
            var fonts = new WrapPanel();
            var fontTiles = new List<(string? name, GlassButton b, TextBlock big, TextBlock small)>();
            void MarkFonts()
            {
                foreach (var t in fontTiles)
                {
                    bool on = string.Equals(t.name, c.Font, StringComparison.OrdinalIgnoreCase);
                    t.b.SetAccent(on);
                    t.big.Foreground = t.small.Foreground = on ? Theme.OnAccent : Theme.Text;
                    AutomationProperties.SetItemStatus(t.b, on ? "Selected" : "");
                }
            }
            GlassButton FontTile(string? name)
            {
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var big = Ui.Text("9:41", 26, Theme.Text, FontWeights.SemiBold);
                big.FontFamily = TopClockFace.FontFor(name);
                big.HorizontalAlignment = HorizontalAlignment.Center;
                var small = Ui.Text(name ?? "Arctolite", 12.5, Theme.Text);
                small.HorizontalAlignment = HorizontalAlignment.Center;
                small.MaxWidth = 130;
                sp.Children.Add(big);
                sp.Children.Add(small);
                var b = new GlassButton(null) { Width = 150, MinHeight = 84, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8), Child = sp };
                AutomationProperties.SetName(b, "Font: " + (name ?? "Arctolite (San Francisco or Inter)"));
                b.Click += () => { c.Font = name; MarkFonts(); Live(); };
                fontTiles.Add((name, b, big, small));
                return b;
            }
            void FillFonts(IReadOnlyCollection<string>? installed)
            {
                fonts.Children.Clear();
                fontTiles.Clear();
                var list = Curated.Where(n => n is null || installed is null || installed.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
                if (c.Font is not null && !list.Contains(c.Font, StringComparer.OrdinalIgnoreCase)) list.Insert(1, c.Font);
                foreach (var n in list) fonts.Children.Add(FontTile(n));
                MarkFonts();
            }
            FillFonts(_installed);
            body.Children.Add(fonts);
            var search = new GlassTextBox("Search all installed fonts");
            search.Margin = new Thickness(0, 4, 0, 8);
            AutomationProperties.SetName(search.Box, "Search all installed fonts");
            body.Children.Add(search);
            var found = new WrapPanel();
            body.Children.Add(found);
            void ShowFound()
            {
                found.Children.Clear();
                var q = search.Text.Trim();
                if (q.Length == 0 || _installed is null) return;
                var hits = _installed.Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(24).ToList();
                if (hits.Count == 0) { found.Children.Add(Ui.Text("No installed font has that in its name.", 13, Theme.SubText)); return; }
                foreach (var n in hits)
                {
                    var b = FontTile(n);
                    found.Children.Add(b);
                }
                MarkFonts();
            }
            search.Box.TextChanged += (_, _) => ShowFound();
            if (_installed is null)
            {
                // Listing fonts reads every font file: off the UI thread, then back.
                _ = Task.Run(() =>
                {
                    try
                    {
                        return Fonts.SystemFontFamilies.Select(f => f.Source)
                            .Where(n => !string.IsNullOrWhiteSpace(n) && !n.Contains("Icons") && !n.Contains("Assets") && !n.Contains("MDL2"))
                            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                    }
                    catch (Exception ex) { Log.Note("Clock fonts: " + ex.Message); return new List<string>(); }
                }).ContinueWith(t => ui.BeginInvoke(() =>
                {
                    _installed = t.Result;
                    FillFonts(_installed.Count > 0 ? _installed : null);
                    ShowFound();
                }), TaskScheduler.Default);
            }
            Chips("Weight", new[] { "Light", "Regular", "Semibold", "Bold" }, (int)c.Weight, i => { c.Weight = (ClockWeight)i; Live(); });

            // ── size ──
            var sizeHead = new DockPanel { Margin = new Thickness(2, 10, 0, 2) };
            var sizeValue = Ui.Text($"{c.Size:0} px", 14, Theme.SubText);
            DockPanel.SetDock(sizeValue, Dock.Right);
            sizeHead.Children.Add(sizeValue);
            sizeHead.Children.Add(Ui.Text("Size", 14, Theme.Text));
            body.Children.Add(sizeHead);
            var size = new GlassSlider(TopClockSettings.MinSize, TopClockSettings.MaxSize, c.Size, 1) { MinHeight = Theme.MinTarget };
            AutomationProperties.SetName(size, "Clock size");
            size.ValueChanged += v => { c.Size = v; sizeValue.Text = $"{v:0} px"; Live(save: false); };
            size.Committed += _ => data.SaveSettingsQuietly();
            body.Children.Add(size);

            // ── colour ──
            Section("Colour");
            var customRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var swatch = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), BorderBrush = Theme.GlassStroke, Margin = new Thickness(0, 0, 12, 0) };
            void PaintSwatch() => swatch.Background = new SolidColorBrush(Theme.Parse(c.CustomColor, Colors.White));
            PaintSwatch();
            customRow.Children.Add(swatch);
            var pick = new GlassButton(Glyph.Edit, "Pick a colour…", glyphSize: 15) { MinHeight = Math.Max(48, Theme.MinTarget), HorizontalAlignment = HorizontalAlignment.Left };
            pick.Click += async () =>
            {
                var picked = await ColorPickerSheet.Show(host, c.CustomColor, "Clock colour");
                if (picked is null) return;
                c.CustomColor = picked;
                c.ColorMode = ClockColorMode.Custom;
                PaintSwatch();
                Live();
            };
            customRow.Children.Add(pick);
            var paletteBox = new StackPanel();
            Chips(null, new[] { "Like the look", "Accent", "Custom", "Animated" }, (int)c.ColorMode, i =>
            {
                c.ColorMode = (ClockColorMode)i;
                customRow.Visibility = c.ColorMode == ClockColorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
                paletteBox.Visibility = c.ColorMode == ClockColorMode.Animated ? Visibility.Visible : Visibility.Collapsed;
                Live();
            });
            body.Children.Add(customRow);
            {
                var t = Ui.Text("Palette (it flows across the text, and rests like every accent animation)", 13, Theme.SubText, wrap: true);
                t.Margin = new Thickness(2, 6, 0, 2);
                paletteBox.Children.Add(t);
                var pc = new ChoiceChips(Palettes.Select(p => p.name).ToList(), Math.Max(0, Array.FindIndex(Palettes, p => p.p == c.Palette)));
                foreach (var b in pc.Children.OfType<GlassButton>()) b.MinHeight = Math.Max(48, Theme.MinTarget);
                pc.SelectionChanged += i => { c.Palette = Palettes[i].p; Live(); };
                paletteBox.Children.Add(pc);
            }
            body.Children.Add(paletteBox);
            customRow.Visibility = c.ColorMode == ClockColorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
            paletteBox.Visibility = c.ColorMode == ClockColorMode.Animated ? Visibility.Visible : Visibility.Collapsed;
            SwitchRow("Text shadow", "Easier to read on light or busy wallpapers.", c.Shadow, v => { c.Shadow = v; Live(); });
            SwitchRow("Accent glow", "The AI island's glow round the time, in the accent glow's colours (Settings › Appearance › Accent glow).", s.General.AccentGlowClock, v =>
            {
                s.General.AccentGlowClock = v;
                AccentGlow.SetClockGlow(v);
                Live();
            });

            // ── place ──
            Section("Place");
            bool searchTop = l.SearchBar == BarPosition.Top;
            int placeNow = c.Placement == ClockPlacement.Centre ? 1 : l.TopBarRight.Contains(TopBarKeys.Clock) ? 2 : 0;
            var placeNote = Ui.Text("", 13, Theme.SubText, wrap: true);
            placeNote.Margin = new Thickness(2, 4, 0, 0);
            void Note(int i) => placeNote.Text = i == 1 && searchTop
                ? "The search bar is in the middle of the top bar, so the clock stays in its row. Move the search bar (Settings › Layout › Search bar position) to centre it."
                : "You can also drag the clock anywhere in the top bar in edit mode.";
            Chips(null, new[] { "Left", "Centre", "Right" }, placeNow, i =>
            {
                if (i == 1) c.Placement = ClockPlacement.Centre;
                else
                {
                    c.Placement = ClockPlacement.Row;
                    l.TopBarLeft ??= new(); l.TopBarRight ??= new();
                    TopClock.MoveTo(l.TopBarLeft, l.TopBarRight, toRight: i == 2);
                }
                Note(i);
                Live();
            });
            body.Children.Add(placeNote);
            Note(placeNow);

            face.Apply(c, l.ShowClock, l.ShowDate, l.LabelGradient);
            return root;
        }, 700).ContinueWith(_ => ui.BeginInvoke(() =>
        {
            // Done (or dismissed): a full pass, so everything that depends on the top bar settles and it's sanitized.
            try { data.SettingsUpdated(); } catch (Exception ex) { Log.Note("Clock: " + ex.Message); }
        }), TaskScheduler.Default);
    }
}
