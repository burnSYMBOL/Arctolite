using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The accent colour choice (intro Looks page, setup, Settings › Appearance), the accent animation choice, and the
/// wallpaper blur slider. Swatches flow with a slow multi-colour wave driven by <see cref="AccentFx"/>'s one clock
/// (each swatch has its own gradient brush: never a shared Theme brush, never frozen, never a WPF animation).
/// "Any colour" opens <see cref="ColorPickerSheet"/>.
/// </summary>
/// <remarks>
/// Why the old swatches sat still on many PCs: they only started their rotation when <c>Anim.Reduced</c> and
/// <c>Anim.LowPower</c> were both false, and those are true whenever the PC runs on battery (Battery saver "Auto"
/// meant "unplugged", the normal state of a tablet) or Windows' client-area animation flag reads off (common on
/// tablets set to "best performance" and in remote sessions). Previews now run on <see cref="AccentFx"/>'s clock,
/// which only stops for Arctolite's own animation settings or when nothing is showing.
/// </remarks>
internal static class AccentUi
{
    /// <summary>The ready-made accents (iOS-like orange, green, blue, indigo, purple, pink).</summary>
    public static readonly string[] Swatches = { "#FFFF9500", "#FF34C759", "#FF007AFF", "#FF5856D6", "#FFAF52DE", "#FFFF2D55" };

    /// <summary>
    /// A round dot filled with a flowing wave of <paramref name="colors"/>, moving on the shared accent clock while
    /// it's on screen. <paramref name="startAngle"/> staggers dots so they don't all move in step.
    /// </summary>
    public static Border FlowDot(IReadOnlyList<Rgb> colors, double size, double startAngle = 0)
    {
        var dot = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), IsHitTestVisible = false };
        dot.Background = AccentFx.Linear(dot, FxMode.Fixed, () => (AccentAnimation.Wave, colors), stops: 7, angle: 45, preview: true,
            offset: startAngle / 360 * AccentMotion.Cycle(AccentAnimation.Wave));
        return dot;
    }

    /// <summary>A preview chip for an animation in a palette (Off: the plain accent), moving live.</summary>
    static Border Preview(Func<(AccentAnimation, IReadOnlyList<Rgb>)> spec, double w, double h)
    {
        var chip = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(Math.Min(w, h) / 2), IsHitTestVisible = false };
        chip.Background = AccentFx.Linear(chip, FxMode.Fixed, spec, stops: 8, angle: 0, preview: true);
        return chip;
    }

    static readonly (AccentAnimation anim, string name)[] Animations =
    {
        (AccentAnimation.Off, "Solid"), (AccentAnimation.Rainbow, "Rainbow"), (AccentAnimation.Wave, "Wave"), (AccentAnimation.Pulse, "Pulse"),
        (AccentAnimation.Breathe, "Breathe"), (AccentAnimation.Aurora, "Aurora"), (AccentAnimation.Shimmer, "Shimmer"),
        (AccentAnimation.Heartbeat, "Heartbeat"), (AccentAnimation.Flicker, "Candle"), (AccentAnimation.Gemini, "Gemini"),
        (AccentAnimation.Sunset, "Sunset"), (AccentAnimation.Ocean, "Ocean"),
    };

    static readonly (AccentPalette p, string name)[] Palettes =
    {
        (AccentPalette.Accent, "My accent"), (AccentPalette.Gemini, "Gemini"), (AccentPalette.Aurora, "Aurora"), (AccentPalette.Sunset, "Sunset"),
        (AccentPalette.Ocean, "Ocean"), (AccentPalette.Neon, "Neon"), (AccentPalette.Forest, "Forest"), (AccentPalette.Candy, "Candy"),
        (AccentPalette.Fire, "Fire"), (AccentPalette.Ice, "Ice"), (AccentPalette.Pastel, "Pastel"), (AccentPalette.Custom, "Custom"),
    };

    /// <summary>The names of the glow animations (Off: same as the accent animation).</summary>
    public static (AccentAnimation, string)[] GlowAnimations =>
        new[] { (AccentAnimation.Off, "Same as accent") }.Concat(Animations.Where(a => a.anim != AccentAnimation.Off)).ToArray();

    /// <summary>A tappable tile: a live preview above its name, with a ring when it's the current choice.</summary>
    static (Border tile, Action<bool> select) Tile(FrameworkElement preview, string name, Action click)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        preview.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(preview);
        var label = Ui.Text(name, 12.5, Theme.SubText);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(label);
        var tile = new Border
        {
            Width = 86, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), Padding = new Thickness(6, 8, 6, 6), Margin = new Thickness(0, 4, 6, 4),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Child = stack, Cursor = Cursors.Hand, Focusable = true, MinHeight = Theme.MinTarget,
        };
        AutomationProperties.SetName(tile, name);
        bool down = false;
        tile.MouseLeftButtonDown += (_, _) => down = true;
        tile.MouseLeave += (_, _) => down = false;
        tile.MouseLeftButtonUp += (_, e) => { if (!down) return; down = false; e.Handled = true; click(); };
        tile.KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; click(); } };
        return (tile, on =>
        {
            tile.BorderBrush = on ? Theme.Text : Brushes.Transparent;
            label.Foreground = on ? Theme.Text : Theme.SubText;
            AutomationProperties.SetItemStatus(tile, on ? "Selected" : "");
        });
    }

    /// <summary>
    /// Accent animation: Solid (off) or a moving accent (Rainbow, Wave, Pulse… and the ready-made Gemini, Sunset and
    /// Ocean), its palette (curated, or 2–5 colours of your own), and its speed. Every choice previews live. Saved and
    /// applied the moment it's touched.
    /// </summary>
    public static FrameworkElement AnimationPicker(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var g = data.Settings.General;
        var root = new StackPanel();
        Action save = () => { }, addCustom = () => { };

        var animRow = new WrapPanel();
        var animTiles = new List<(AccentAnimation a, Action<bool> sel)>();
        foreach (var (anim, name) in Animations)
        {
            var a = anim;
            var preview = Preview(() => (a, a == AccentAnimation.Off ? new[] { AccentFx.Base } : AccentFx.PaletteFor(a, g.AccentPalette)), 64, 26);
            var (tile, sel) = Tile(preview, name, () => { g.AccentAnimation = a; save(); });
            animTiles.Add((a, sel));
            animRow.Children.Add(tile);
        }
        root.Children.Add(animRow);

        var palTitle = Ui.Text("Colours", 14, Theme.Text);
        palTitle.Margin = new Thickness(2, 12, 0, 2);
        root.Children.Add(palTitle);
        var palNote = Ui.Text("", 12.5, Theme.SubText, wrap: true);
        palNote.Margin = new Thickness(2, 0, 0, 4);
        root.Children.Add(palNote);
        var palRow = new WrapPanel();
        var palTiles = new List<(AccentPalette p, Action<bool> sel)>();
        // Palettes preview in the chosen motion (a wave when the accent is solid or brings its own colours).
        AccentAnimation PreviewMotion() => g.AccentAnimation == AccentAnimation.Off || AccentMotion.HasOwnPalette(g.AccentAnimation) ? AccentAnimation.Wave : g.AccentAnimation;
        foreach (var (pal, name) in Palettes)
        {
            var p = pal;
            var preview = Preview(() => (PreviewMotion(), AccentMotion.Palette(p, AccentFx.Base, g.AccentCustomPalette)), 64, 26);
            var (tile, sel) = Tile(preview, name, () => { g.AccentPalette = p; save(); if (p == AccentPalette.Custom && g.AccentCustomPalette.Count < AccentMotion.MinCustom) addCustom(); });
            palTiles.Add((p, sel));
            palRow.Children.Add(tile);
        }
        root.Children.Add(palRow);

        // Custom palette: 2–5 colours (tap one to change it), Add and Remove.
        var (custom, buildCustom, addCustomNow) = CustomPaletteEditor(host, g, () => save());
        root.Children.Add(custom);
        void BuildCustom() => buildCustom(g.AccentPalette == AccentPalette.Custom);

        // Speed.
        var speedTitle = Ui.Text("Speed", 14, Theme.Text);
        speedTitle.Margin = new Thickness(2, 12, 0, 2);
        root.Children.Add(speedTitle);
        var speedPanel = new DockPanel();
        static string Fmt(double v) => v.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";
        var speedValue = Ui.Text(Fmt(g.AccentAnimationSpeed), 14, Theme.SubText);
        speedValue.Width = 64;
        speedValue.TextAlignment = TextAlignment.Right;
        speedValue.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(speedValue, Dock.Right);
        speedPanel.Children.Add(speedValue);
        var speed = new GlassSlider(AccentMotion.MinSpeed, AccentMotion.MaxSpeed, g.AccentAnimationSpeed, 0.05);
        AutomationProperties.SetName(speed, "Accent animation speed");
        speed.ValueChanged += v => { g.AccentAnimationSpeed = Math.Round(v, 2); speedValue.Text = Fmt(g.AccentAnimationSpeed); AccentFx.SetSpeed(g.AccentAnimationSpeed); };
        speed.Committed += _ => data.SettingsUpdated();
        speedPanel.Children.Add(speed);
        root.Children.Add(speedPanel);

        var status = Ui.Text("", 12.5, Theme.SubText, wrap: true);
        status.Margin = new Thickness(2, 8, 0, 0);
        root.Children.Add(status);
        void ShowStatus()
        {
            var st = AccentFx.State;
            // Settings may show before the clock has decided anything for a new choice: describe the saved choice.
            if (st.Chosen != (g.AccentAnimation != AccentAnimation.Off)) st = st with { Chosen = g.AccentAnimation != AccentAnimation.Off };
            status.Text = st.Describe() + (st.Chosen && !st.Running && st.PreviewsRun ? " The previews above still move." : "");
            status.Visibility = Visibility.Visible;
        }
        void OnState() => root.Dispatcher.BeginInvoke(ShowStatus);
        root.Loaded += (_, _) => { AccentFx.StateChanged -= OnState; AccentFx.StateChanged += OnState; ShowStatus(); };
        root.Unloaded += (_, _) => AccentFx.StateChanged -= OnState;

        void Paint()
        {
            foreach (var (a, sel) in animTiles) sel(a == g.AccentAnimation);
            foreach (var (p, sel) in palTiles) sel(p == g.AccentPalette);
            bool own = AccentMotion.HasOwnPalette(g.AccentAnimation);
            palRow.Opacity = own ? 0.55 : 1;
            palNote.Text = g.AccentAnimation == AccentAnimation.Off ? "Used when an animation is on."
                : own ? $"{Animations.First(x => x.anim == g.AccentAnimation).name} uses its own colours."
                : "The colours the accent moves through.";
            bool on = g.AccentAnimation != AccentAnimation.Off;
            speedTitle.Opacity = speedPanel.Opacity = on ? 1 : 0.55;
            BuildCustom();
            ShowStatus();
        }
        void Save()
        {
            g.AccentCustomPalette = AccentMotion.CleanPalette(g.AccentCustomPalette);
            data.SettingsUpdated();
            Paint();
        }
        save = Save;
        addCustom = addCustomNow;
        Paint();
        return root;
    }

    /// <summary>
    /// The Custom palette editor (2–5 colours: tap one to change it, Add, Remove last), shared by the accent animation
    /// and the accent glow, which both use <see cref="GeneralSettings.AccentCustomPalette"/>. <c>build(show)</c> redraws
    /// it; <c>add</c> opens the colour window for a new colour. <paramref name="save"/> runs after each change.
    /// </summary>
    static (WrapPanel panel, Action<bool> build, Action add) CustomPaletteEditor(ILauncherHost host, GeneralSettings g, Action save)
    {
        var custom = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        void Build(bool show)
        {
            custom.Children.Clear();
            custom.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (custom.Visibility != Visibility.Visible) return;
            for (int i = 0; i < g.AccentCustomPalette.Count; i++)
            {
                int idx = i;
                var c = ToRgb(g.AccentCustomPalette[i]);
                var b = new Border
                {
                    Width = Theme.MinTarget, Height = Theme.MinTarget, CornerRadius = new CornerRadius(Theme.MinTarget / 2), Margin = new Thickness(0, 4, 8, 4),
                    Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                };
                AutomationProperties.SetName(b, $"Custom colour {i + 1}: {ColorMath.ToHex(c)}. Tap to change");
                b.MouseLeftButtonUp += async (_, e) =>
                {
                    e.Handled = true;
                    try
                    {
                        var hex = await ColorPickerSheet.Show(host, g.AccentCustomPalette[idx], "Palette colour", g.RecentColors);
                        if (hex is null || idx >= g.AccentCustomPalette.Count) return;
                        g.AccentCustomPalette[idx] = hex;
                        g.RecentColors = ColorMath.AddRecent(g.RecentColors, hex);
                        save();
                    }
                    catch (Exception ex) { Log.Warn("Colour picker: " + ex.Message); }
                };
                custom.Children.Add(b);
            }
            if (g.AccentCustomPalette.Count < AccentMotion.MaxCustom)
            {
                var add = new GlassButton(Glyph.Add, "Add colour") { Margin = new Thickness(0, 4, 8, 4) };
                add.Click += () => _ = AddCustom();
                custom.Children.Add(add);
            }
            if (g.AccentCustomPalette.Count > 0)
            {
                var remove = new GlassButton(Glyph.Delete, "Remove last") { Margin = new Thickness(0, 4, 8, 4) };
                remove.Click += () => { g.AccentCustomPalette.RemoveAt(g.AccentCustomPalette.Count - 1); save(); };
                custom.Children.Add(remove);
            }
        }
        async Task AddCustom()
        {
            try
            {
                var a = Theme.Accent;
                var hex = await ColorPickerSheet.Show(host, g.AccentCustomPalette.LastOrDefault() ?? ColorMath.ToArgbHex(new Rgb(a.R, a.G, a.B)), "Add a palette colour", g.RecentColors);
                if (hex is null || g.AccentCustomPalette.Count >= AccentMotion.MaxCustom) return;
                g.AccentCustomPalette.Add(hex);
                g.RecentColors = ColorMath.AddRecent(g.RecentColors, hex);
                save();
            }
            catch (Exception ex) { Log.Warn("Colour picker: " + ex.Message); }
        }

        return (custom, Build, () => _ = AddCustom());
    }

    // ───────── accent glow ─────────

    /// <summary>
    /// The accent glow's colourways (Island, Gemini, Aurora, Sunset, Ocean, Neon, My accent, Custom), each previewing
    /// live, and the Custom palette editor under them when Custom is picked. Saved and applied the moment it's touched.
    /// Used by Settings › Appearance and the intro's Looks page.
    /// </summary>
    public static FrameworkElement GlowColourways(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var g = data.Settings.General;
        var root = new StackPanel();
        var row = new WrapPanel();
        var tiles = new List<(AccentGlowColors c, Action<bool> sel)>();
        Action save = () => { }, addCustom = () => { };
        foreach (var (colors, name) in AccentGlowLogic.Choices)
        {
            var c = colors;
            var preview = Preview(() => (AccentAnimation.Wave, AccentGlowLogic.Palette(c, AccentFx.Base, g.AccentCustomPalette)), 64, 26);
            var (tile, sel) = Tile(preview, name, () =>
            {
                g.AccentGlowColors = c;
                save();
                if (c == AccentGlowColors.Custom && g.AccentCustomPalette.Count < AccentMotion.MinCustom) addCustom();
            });
            tiles.Add((c, sel));
            row.Children.Add(tile);
        }
        root.Children.Add(row);
        var (custom, build, add) = CustomPaletteEditor(host, g, () => save());
        root.Children.Add(custom);
        void Paint()
        {
            foreach (var (c, sel) in tiles) sel(c == g.AccentGlowColors);
            build(g.AccentGlowColors == AccentGlowColors.Custom);
        }
        save = () =>
        {
            g.AccentCustomPalette = AccentMotion.CleanPalette(g.AccentCustomPalette);
            data.SettingsUpdated();
            Paint();
        };
        addCustom = add;
        Paint();
        return root;
    }

    /// <summary>
    /// Settings › Appearance › Accent glow: on/off (on by default), colourway, strength, speed, and a line saying
    /// whether it shows and moves right now (and why not).
    /// </summary>
    public static FrameworkElement GlowPicker(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var g = data.Settings.General;
        var root = new StackPanel();

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var sw = new ToggleSwitch(g.AccentGlow) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(sw, "Accent glow");
        DockPanel.SetDock(sw, Dock.Right);
        top.Children.Add(sw);
        var swText = Ui.Text(Arctolite.Core.Search.SettingsExtras.GlowSwitch.Title, 14, Theme.Text, wrap: true);
        swText.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(swText);
        root.Children.Add(top);

        var details = new StackPanel();
        root.Children.Add(details);
        details.Children.Add(GlowColourways(host));

        // 3.13: the accent in the glow (on by default), and the glow's optional places.
        FrameworkElement Option(Arctolite.Core.Search.SettingsExtra x, bool on, Action<bool> set)
        {
            string label = x.Title, hint = x.Description ?? "";
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), MinHeight = Theme.MinTarget };
            var t = new ToggleSwitch(on) { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(t, label);
            t.Toggled += v => { set(v); data.SettingsUpdated(); };
            DockPanel.SetDock(t, Dock.Right);
            row.Children.Add(t);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            text.Children.Add(Ui.Text(label, 14, Theme.Text, wrap: true));
            text.Children.Add(Ui.Text(hint, 12.5, Theme.SubText, wrap: true));
            row.Children.Add(text);
            return row;
        }
        // Labels from Core's SettingsExtras, which Settings search indexes (so "dock glow" finds Glow on the dock).
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.IncludeAccent, g.AccentGlowIncludeAccent, v => g.AccentGlowIncludeAccent = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.GlowOnTime, g.AccentGlowClock, v => g.AccentGlowClock = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.GlowOnWidgets, g.AccentGlowWidgets, v => g.AccentGlowWidgets = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.GlowOnWindowBar, g.AccentGlowTaskbar, v => g.AccentGlowTaskbar = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.GlowOnDock, g.AccentGlowDock, v => g.AccentGlowDock = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.GlowPauseOnSaver, g.AccentGlowPauseOnSaver, v => g.AccentGlowPauseOnSaver = v));
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.CalmBusyScreens, g.CalmBusyScreens, v => g.CalmBusyScreens = v)); // 3.22.1
        details.Children.Add(Option(Arctolite.Core.Search.SettingsExtras.StillMotion, g.AccentStillMotion, v => g.AccentStillMotion = v)); // 3.22.1

        var strengthTitle = Ui.Text("Strength", 14, Theme.Text);
        strengthTitle.Margin = new Thickness(2, 12, 0, 2);
        details.Children.Add(strengthTitle);
        var strengths = new[] { AccentGlowStrength.Subtle, AccentGlowStrength.Normal, AccentGlowStrength.Strong };
        var chips = new ChoiceChips(new[] { "Subtle", "Normal", "Strong" }, Math.Max(0, Array.IndexOf(strengths, g.AccentGlowStrength)));
        chips.SelectionChanged += i => { g.AccentGlowStrength = strengths[i]; data.SettingsUpdated(); };
        details.Children.Add(chips);

        var speedTitle = Ui.Text("Speed", 14, Theme.Text);
        speedTitle.Margin = new Thickness(2, 12, 0, 2);
        details.Children.Add(speedTitle);
        var speedPanel = new DockPanel();
        static string Fmt(double v) => v.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";
        var speedValue = Ui.Text(Fmt(g.AccentGlowSpeed), 14, Theme.SubText);
        speedValue.Width = 64;
        speedValue.TextAlignment = TextAlignment.Right;
        speedValue.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(speedValue, Dock.Right);
        speedPanel.Children.Add(speedValue);
        var speed = new GlassSlider(AccentGlowLogic.MinSpeed, AccentGlowLogic.MaxSpeed, g.AccentGlowSpeed, 0.05);
        AutomationProperties.SetName(speed, "Accent glow speed");
        speed.ValueChanged += v => { g.AccentGlowSpeed = Math.Round(v, 2); speedValue.Text = Fmt(g.AccentGlowSpeed); AccentGlow.SetSpeed(g.AccentGlowSpeed); };
        speed.Committed += _ => data.SettingsUpdated();
        speedPanel.Children.Add(speed);
        details.Children.Add(speedPanel);

        var status = Ui.Text("", 12.5, Theme.SubText, wrap: true);
        status.Margin = new Thickness(2, 8, 0, 0);
        root.Children.Add(status);
        void ShowStatus()
        {
            // Describe the saved choice (the clock may not have looked again yet).
            status.Text = AccentGlowLogic.Describe(AccentFx.GlowState with { Enabled = g.AccentGlow });
            details.Opacity = g.AccentGlow ? 1 : 0.55;
            if (sw.IsOn != g.AccentGlow) sw.IsOn = g.AccentGlow;
        }
        void OnState() => root.Dispatcher.BeginInvoke(ShowStatus);
        root.Loaded += (_, _) => { AccentFx.StateChanged -= OnState; AccentFx.StateChanged += OnState; ShowStatus(); };
        root.Unloaded += (_, _) => AccentFx.StateChanged -= OnState;
        sw.Toggled += v => { g.AccentGlow = v; data.SettingsUpdated(); ShowStatus(); };
        ShowStatus();
        return root;
    }

    static Rgb ToRgb(string hex) => ColorMath.TryParseHex(hex, out var c) ? c : new Rgb(0, 0, 0);

    /// <summary>
    /// The accent choice: Black (the default), Arctolite blue, Windows' accent, six flowing swatches and "Any colour"
    /// (the colour window).
    /// Applied and saved the moment it's touched. <paramref name="changed"/> runs after each change.
    /// </summary>
    public static FrameworkElement Picker(ILauncherHost host, Action? changed = null)
    {
        var data = host.Vm.Data;
        var g = data.Settings.General;
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var named = new List<(GlassButton b, AccentMode mode)>();
        var swatches = new List<(Border ring, string color)>();
        Border? anyRing = null;
        SolidColorBrush anyFill = new(Colors.Transparent);
        Border? anyInner = null;
        TextBlock? anyGlyph = null;

        void Paint()
        {
            foreach (var (b, mode) in named) b.SetAccent(g.AccentMode == mode);
            bool matched = false;
            foreach (var (ring, color) in swatches)
            {
                bool on = g.AccentMode == AccentMode.Custom && ColorMath.SameColor(g.AccentColor, color);
                matched |= on;
                ring.BorderBrush = on ? Theme.Text : Brushes.Transparent;
                AutomationProperties.SetItemStatus(ring, on ? "Selected" : "");
            }
            if (anyRing is not null && anyInner is not null && anyGlyph is not null)
            {
                bool own = g.AccentMode == AccentMode.Custom && !matched;
                anyRing.BorderBrush = own ? Theme.Text : Brushes.Transparent;
                var c = ToRgb(g.AccentColor);
                anyFill.Color = Color.FromRgb(c.R, c.G, c.B);
                anyInner.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
                anyGlyph.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
                AutomationProperties.SetItemStatus(anyRing, own ? "Selected: " + ColorMath.ToHex(c) : "");
            }
        }
        void Pick(AccentMode mode, string? color)
        {
            g.AccentMode = mode;
            if (color is not null) g.AccentColor = color;
            data.SettingsUpdated();
            Paint();
            changed?.Invoke();
        }
        Border Ring(FrameworkElement child, string name, Action click)
        {
            var ring = new Border
            {
                Width = 54, Height = 54, CornerRadius = new CornerRadius(27), BorderThickness = new Thickness(3), Margin = new Thickness(0, 4, 6, 4), Padding = new Thickness(3),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Child = child, Cursor = Cursors.Hand, Focusable = true,
            };
            AutomationProperties.SetName(ring, name);
            bool down = false;
            ring.MouseLeftButtonDown += (_, _) => down = true;
            ring.MouseLeave += (_, _) => down = false;
            ring.MouseLeftButtonUp += (_, e) => { if (!down) return; down = false; e.Handled = true; click(); };
            ring.KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; click(); } };
            return ring;
        }

        foreach (var (mode, name) in new[] { (AccentMode.Black, "Black"), (AccentMode.Arctolite, "Arctolite blue"), (AccentMode.System, "Windows accent") })
        {
            var b = new GlassButton(null, name) { MinHeight = 52, Margin = new Thickness(0, 4, 8, 4) };
            b.Click += () => Pick(mode, null);
            named.Add((b, mode));
            row.Children.Add(b);
        }
        for (int i = 0; i < Swatches.Length; i++)
        {
            var hex = Swatches[i];
            var dot = FlowDot(ColorMath.Flow(ToRgb(hex)), 42, i * 47);
            var ring = Ring(dot, "Accent colour " + ColorMath.ToHex(ToRgb(hex)), () => Pick(AccentMode.Custom, hex));
            swatches.Add((ring, hex));
            row.Children.Add(ring);
        }

        // Any colour: the full flowing colourway; once a colour of your own is chosen, a dot of it sits in the middle.
        var any = new Grid { Width = 42, Height = 42 };
        any.Children.Add(FlowDot(ColorMath.Aurora, 42, 200));
        anyInner = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = anyFill, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), IsHitTestVisible = false };
        any.Children.Add(anyInner);
        anyGlyph = new TextBlock { Text = Glyph.Add, FontFamily = Theme.IconFont, FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        any.Children.Add(anyGlyph);
        async void OpenAny()
        {
            try
            {
                var a = Theme.Accent;
                var start = g.AccentMode == AccentMode.Custom ? g.AccentColor : ColorMath.ToArgbHex(new Rgb(a.R, a.G, a.B));
                var hex = await ColorPickerSheet.Show(host, start);
                if (hex is null) return;
                g.RecentColors = ColorMath.AddRecent(g.RecentColors, hex);
                Pick(AccentMode.Custom, hex);
            }
            catch (Exception ex) { Log.Warn("Colour picker: " + ex.Message); }
        }
        anyRing = Ring(any, "Any colour: open the colour picker", OpenAny);
        AutomationProperties.SetHelpText(anyRing, "Pick any colour: a colour square, hue, red, green and blue, or a hex code");
        row.Children.Add(anyRing);
        var anyLabel = Ui.Text("Any colour…", 14, Theme.SubText);
        anyLabel.VerticalAlignment = VerticalAlignment.Center;
        anyLabel.Margin = new Thickness(2, 0, 0, 0);
        anyLabel.Cursor = Cursors.Hand;
        anyLabel.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenAny(); };
        row.Children.Add(anyLabel);
        Paint();
        return row;
    }

    // ───────── wallpaper blur ─────────

    /// <summary>True when the home background is a picture that can be blurred (the Windows wallpaper, a picture or a slideshow).</summary>
    public static bool CanBlur(WallpaperSettings w) => w.Mode is WallpaperMode.WindowsWallpaper or WallpaperMode.BlurredWindowsWallpaper or WallpaperMode.Image or WallpaperMode.Slideshow;

    /// <summary>
    /// A slider from 0 (the sharp wallpaper) to 100 (very soft). Moving it re-renders the wallpaper live: the setting is
    /// applied a moment after the finger pauses (the blur itself is rendered off the UI thread), and at once on release.
    /// </summary>
    public static FrameworkElement BlurSlider(ILauncherHost host, Action? changed = null)
    {
        var data = host.Vm.Data;
        var w = data.Settings.Wallpaper;
        double current = w.Mode == WallpaperMode.WindowsWallpaper ? 0 : w.Blur;
        var panel = new DockPanel();
        static string Fmt(double v) => v < 0.5 ? "Sharp" : v.ToString("0", System.Globalization.CultureInfo.CurrentCulture);
        var value = Ui.Text(Fmt(current), 14, Theme.SubText);
        value.Width = 64;
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(value, Dock.Right);
        panel.Children.Add(value);
        var slider = new GlassSlider(0, 100, current, 1);
        AutomationProperties.SetName(slider, "Wallpaper blur: 0 is the sharp wallpaper");
        panel.Children.Add(slider);
        var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        void Apply()
        {
            soon.Stop();
            data.SettingsUpdated();
            changed?.Invoke();
        }
        soon.Tick += (_, _) => Apply();
        slider.ValueChanged += v =>
        {
            v = Math.Round(v);
            value.Text = Fmt(v);
            w.Blur = v;
            // The plain Windows wallpaper is the blurred one at 0; blurring it switches to the blurred mode (0 stays sharp there).
            if (v > 0 && w.Mode == WallpaperMode.WindowsWallpaper) w.Mode = WallpaperMode.BlurredWindowsWallpaper;
            soon.Stop();
            soon.Start();
        };
        slider.Committed += _ => Apply();
        panel.Unloaded += (_, _) => { if (soon.IsEnabled) Apply(); };
        return panel;
    }
}
