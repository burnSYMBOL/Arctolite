using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Edges;
using Arctolite.Core.Install;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Edges;

namespace Arctolite.UI;

/// <summary>
/// The live settings on the intro's pages (and the setup sheet, for pages that weren't seen): big switches and chips,
/// each applied the moment it's touched and saved the normal way (<see cref="DataService.SettingsUpdated"/>, or
/// <see cref="EdgesApp.Save"/> for Arctolite Edges). Built from the current values, so a replayed intro shows them.
/// </summary>
internal static class IntroSettings
{
    /// <summary>The settings for an intro topic, or null when that page has none. ("Choose apps on Home" is its own last page.)</summary>
    public static FrameworkElement? For(IntroTopic topic, ILauncherHost host)
    {
        try
        {
            return topic switch
            {
                IntroTopic.Home => Home(host),
                IntroTopic.Widgets => new WidgetsCard(host),
                IntroTopic.Edges => new EdgeHandlesCard(host),
                IntroTopic.Assist => AssistCard(),
                IntroTopic.Center => new CenterCard(host),
                IntroTopic.Looks => new LooksCard(host),
                IntroTopic.AI => new IntroAICard(host),
                IntroTopic.DefaultApps => new DefaultAppsCard(host),
                _ => null,
            };
        }
        catch (Exception ex)
        {
            // A setting that can't be shown never stops the intro.
            Log.Warn($"Intro settings ({topic}): " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The setup sheet's section for <paramref name="s"/>: a heading, the same live preview as its intro page, and the
    /// same settings.
    /// </summary>
    public static FrameworkElement? ForSetup(SetupSection s, ILauncherHost host)
    {
        var topic = IntroCoverage.TopicOf(s);
        var body = For(topic, host);
        if (body is null) return null;
        var sp = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var title = Ui.Text(s switch
        {
            SetupSection.Home => "Home screen",
            SetupSection.Widgets => "Widgets",
            SetupSection.Edges => "Edge handles",
            _ => "Look",
        }, 15, Theme.Text, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 4);
        sp.Children.Add(title);
        if (IntroPreview.For(topic, host) is FrameworkElement preview)
        {
            preview.MaxHeight = 210;
            preview.Margin = new Thickness(0, 6, 0, 0);
            preview.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(preview);
        }
        sp.Children.Add(body);
        return sp;
    }

    // ───────── building blocks (touch sized) ─────────

    internal static Border Card(UIElement content) => new()
    {
        Background = Theme.Hover, // a local value: never frozen, so Theme.Apply can recolour it
        BorderBrush = Theme.GlassStroke,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20),
        Padding = new Thickness(18, 10, 18, 12),
        Margin = new Thickness(0, 18, 0, 0),
        Child = content,
    };

    static FrameworkElement Texts(string title, string? sub)
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text(title, 16, Theme.Text, FontWeights.SemiBold));
        if (!string.IsNullOrEmpty(sub)) sp.Children.Add(Ui.Text(sub, 13, Theme.SubText, wrap: true));
        return sp;
    }

    /// <summary>A switch row: the words on the left, a big switch on the right (tapping the words flips it too).</summary>
    internal static FrameworkElement Switch(string title, string? sub, bool on, Action<bool> set)
    {
        var d = new DockPanel { MinHeight = 60, Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent };
        var t = new ToggleSwitch(on) { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        t.Toggled += set;
        AutomationProperties.SetName(t, title);
        DockPanel.SetDock(t, Dock.Right);
        d.Children.Add(t);
        var words = Texts(title, sub);
        d.Children.Add(words);
        bool down = false;
        words.MouseLeftButtonDown += (_, _) => down = true;
        words.MouseLeave += (_, _) => down = false;
        words.MouseLeftButtonUp += (_, e) =>
        {
            if (!down) return;
            down = false;
            e.Handled = true;
            t.IsOn = !t.IsOn;
            set(t.IsOn);
        };
        return d;
    }

    /// <summary>A heading and big choice chips under it.</summary>
    internal static FrameworkElement Chips(string title, string? sub, IReadOnlyList<string> options, int selected, Action<int> pick)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        sp.Children.Add(Texts(title, sub));
        var chips = new ChoiceChips(options, selected) { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var b in chips.Children.OfType<GlassButton>()) { b.MinHeight = 52; b.MinWidth = 92; }
        AutomationProperties.SetName(chips, title);
        chips.SelectionChanged += pick;
        sp.Children.Add(chips);
        return sp;
    }

    static GlassButton BigButton(string? glyph, string text, Action click)
    {
        var b = new GlassButton(glyph, text, glyphSize: 16) { MinHeight = 56, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 4), Padding = new Thickness(18, 0, 18, 0) };
        b.Click += click;
        return b;
    }

    /// <summary>A card that redraws itself from the current values (after a switch shows or hides its details).</summary>
    abstract class LiveCard : Border
    {
        protected readonly StackPanel Body = new();
        protected LiveCard()
        {
            Background = Theme.Hover;
            BorderBrush = Theme.GlassStroke;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(20);
            Padding = new Thickness(18, 10, 18, 12);
            Margin = new Thickness(0, 18, 0, 0);
            Child = Body;
        }
        protected void Redraw()
        {
            Body.Children.Clear();
            try { Build(); }
            catch (Exception ex) { Log.Warn("Intro settings: " + ex.Message); }
        }
        protected abstract void Build();
    }

    // ───────── Home screen ─────────

    static FrameworkElement Home(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var l = data.Settings.Layout;
        var sp = new StackPanel();
        sp.Children.Add(Chips("Search bar", "Where Home's search bar sits. Swiping down or typing still searches when it's hidden.",
            new[] { "Top", "Bottom", "Hidden" }, (int)l.SearchBar, i => { l.SearchBar = (BarPosition)i; data.SettingsUpdated(); }));
        sp.Children.Add(Switch("Time and date", "In the top-left corner.", l.ShowClock || l.ShowDate, v => { l.ShowClock = l.ShowDate = v; data.SettingsUpdated(); }));
        int bar = l.ShowTaskStrip ? (int)l.TaskStripSide : 4;
        sp.Children.Add(Chips("Window bar", "Big buttons for your open windows. Pick its edge of the screen, or turn it off.",
            new[] { "Bottom", "Top", "Left", "Right", "Off" }, bar, i =>
            {
                l.ShowTaskStrip = i != 4;
                if (i != 4) l.TaskStripSide = (WindowBarSide)i;
                data.SettingsUpdated();
            }));
        sp.Children.Add(Switch("Add newly installed apps to Home", "Programs you install from now on go on Home by themselves, in the next free spot. Off: they wait in the App Library.",
            l.NewAppsToHome, v => { l.NewAppsToHome = v; data.SettingsUpdated(); }));
        return Card(sp);
    }

    // ───────── Widgets ─────────

    /// <summary>
    /// The date, weather and Now Playing widgets (on to start) with a switch each, then the other widgets with "Add",
    /// and their size. Bound to the real widget list (<see cref="IntroWidgets"/>): what's switched on here is on Home.
    /// </summary>
    sealed class WidgetsCard : LiveCard
    {
        readonly ILauncherHost _host;
        static readonly double[] Sizes = { 0.9, 1.0, 1.15 };
        /// <summary>Space between widgets (22 is the default) and between the widgets and the apps (24 is the default).</summary>
        static readonly double[] Gaps = { 12, 22, 36 }, IconGaps = { 10, 24, 48 };

        public WidgetsCard(ILauncherHost host) { _host = host; Redraw(); }

        static string Title(WidgetKind k) => k == WidgetKind.Calendar ? "Date" : WidgetManager.Info(k).Name;
        static string Sub(WidgetKind k) => k switch
        {
            WidgetKind.Calendar => "Today's date and the month (the Calendar widget).",
            WidgetKind.Weather => "Temperature and the next days, where you are.",
            WidgetKind.NowPlaying => "Spotify, YouTube and more: play, pause and skip.",
            _ => WidgetManager.Info(k).Description,
        };

        void Apply(WidgetKind k, bool on)
        {
            var data = _host.Vm.Data;
            try { if (IntroWidgets.Set(data.Settings.Widgets, k, on, WidgetManager.Info(k).DefaultSize)) data.SettingsUpdated(); }
            catch (Exception ex) { Log.Warn("Intro widgets: " + ex.Message); }
            Dispatcher.BeginInvoke(Redraw);
        }

        protected override void Build()
        {
            var data = _host.Vm.Data;
            var w = data.Settings.Widgets;
            Body.Children.Add(Head("ON HOME"));
            foreach (var k in IntroWidgets.Main)
            {
                var kind = k;
                Body.Children.Add(Switch(Title(k), Sub(k), IntroWidgets.IsOn(w, k), v => Apply(kind, v)));
            }
            var more = Head("MORE WIDGETS");
            more.Margin = new Thickness(0, 14, 0, 0);
            Body.Children.Add(more);
            Body.Children.Add(Ui.Text("Off to start. Tap Add to put one on Home (they go on the right); tap it again to take it off.", 13, Theme.SubText, wrap: true));
            foreach (var k in IntroWidgets.Extra) Body.Children.Add(AddRow(k, IntroWidgets.IsOn(w, k)));
            if (w.Enabled && w.Items.Count > 0)
            {
                int size = Array.IndexOf(Sizes, Sizes.OrderBy(x => Math.Abs(x - w.Scale)).First());
                Body.Children.Add(Chips("Widget size", null, new[] { "Smaller", "Normal", "Larger" }, size, i => { w.Scale = Sizes[i]; data.SettingsUpdated(); }));
                Body.Children.Add(Chips("Space between widgets", null, new[] { "Tight", "Normal", "Roomy" }, IntroWidgets.Nearest(Gaps, w.VerticalGap),
                    i => { w.VerticalGap = Gaps[i]; data.SettingsUpdated(); }));
                // The space between the widgets and the apps (WidgetSettings.IconGap, 0–160, from v38/home): offered when this build has it.
                Body.Children.Add(Chips("Space to your apps", null, new[] { "Tight", "Normal", "Roomy" }, IntroWidgets.Nearest(IconGaps, w.IconGap),
                    i => { w.IconGap = IconGaps[i]; data.SettingsUpdated(); }));
            }
            Body.Children.Add(BigButton(Glyph.Add, "Every widget…", async () =>
            {
                try { await _host.Widgets.AddWidget(); }
                catch (Exception ex) { Log.Warn("Intro: add widget: " + ex.Message); }
                Redraw();
            }));
        }

        FrameworkElement AddRow(WidgetKind k, bool on)
        {
            var info = WidgetManager.Info(k);
            var d = new DockPanel { MinHeight = 56, Margin = new Thickness(0, 3, 0, 3) };
            var b = new GlassButton(on ? Glyph.Check : Glyph.Add, on ? "Added" : "Add", accent: on, glyphSize: 14) { MinHeight = 48, MinWidth = 112, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, on ? $"{info.Name} is on Home. Take it off" : $"Add {info.Name} to Home");
            b.Click += () => Apply(k, !on);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            var icon = Ui.Icon(info.Glyph, 18, Theme.SubText);
            icon.Width = 30;
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            d.Children.Add(icon);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text(info.Name, 15.5, Theme.Text, FontWeights.SemiBold));
            var sub = Ui.Text(info.Description, 12.5, Theme.SubText);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(sub);
            d.Children.Add(words);
            return d;
        }
    }

    static TextBlock Head(string text)
    {
        var t = Ui.Text(text, 12.5, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 6, 0, 2);
        return t;
    }

    // ───────── Assist and Orbit (Arctolite Edges) ─────────

    static FrameworkElement AssistCard()
    {
        var c = EdgesApp.Config;
        var sp = new StackPanel();
        sp.Children.Add(Switch("Assist button", "A floating button over every app with your favourite actions (Start, keyboard, screenshot, volume…).", c.Enabled && c.Assist.Enabled, v =>
        {
            c.Assist.Enabled = v;
            if (v) c.Enabled = true;
            EdgesApp.Save();
        }));
        var hotkey = c.Orbit.Hotkey is { Length: > 0 } hk && hk != "Off" ? $", or press {hk}" : "";
        sp.Children.Add(Switch("Orbit", $"A ring of actions around your fingertip: touch and hold an edge handle{hotkey}.", c.Enabled && c.Orbit.Enabled, v =>
        {
            c.Orbit.Enabled = v;
            if (v) c.Enabled = true;
            EdgesApp.Save();
        }));
        return Card(sp);
    }

    // ───────── Arctolite Center ─────────

    sealed class CenterCard : LiveCard
    {
        readonly ILauncherHost _host;
        public CenterCard(ILauncherHost host) { _host = host; Redraw(); }

        protected override void Build()
        {
            var data = _host.Vm.Data;
            var g = data.Settings.Gestures;
            Body.Children.Add(Switch("Arctolite Center", "Pull down from the top edge over any app for brightness, sound, Wi-Fi, Bluetooth and quick actions.", g.GlassCenter, v =>
            {
                g.GlassCenter = v;
                data.SettingsUpdated();
                Dispatcher.BeginInvoke(Redraw);
            }));
            if (!g.GlassCenter) return;
            var spots = new[] { CenterHandlePosition.TopCenter, CenterHandlePosition.TopLeft, CenterHandlePosition.TopRight, CenterHandlePosition.Off };
            Body.Children.Add(Chips("Its handle", "A glass tab at the top of the screen: swipe it down or tap it.", new[] { "Top center", "Top left", "Top right", "Off" },
                Math.Max(0, Array.IndexOf(spots, g.GlassCenterHandle)), i => { g.GlassCenterHandle = spots[i]; data.SettingsUpdated(); }));
            Body.Children.Add(Switch("Scroll or swipe down at the top edge", "Push the pointer against the top of the screen and scroll, or swipe down from the top with a finger.", g.GlassCenterTopEdgeScroll, v =>
            {
                g.GlassCenterTopEdgeScroll = v;
                data.SettingsUpdated();
            }));
        }
    }

    // ───────── Welcome: Light, Dark or OLED black, right away ─────────

    /// <summary>
    /// The welcome page's look chooser: Match Windows, Light, Dark and OLED black as big picture cards (each a little
    /// screen in that look, with your accent), applied to Arctolite and every app the moment one is tapped (the same
    /// <see cref="AllAppLooks.Apply"/> as the Looks page). The intro around it changes at once, so it's its own live
    /// preview. Every brush here is the card's own (never a shared Theme brush inside a frozen or styled object).
    /// </summary>
    internal static FrameworkElement WelcomeLook(ILauncherHost host)
    {
        var data = host.Vm.Data;
        var s = data.Settings;
        var sp = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        sp.Children.Add(Texts("Choose your look", "Light, dark or OLED black, for Arctolite and every app. Change it any time on the Looks page or in Settings."));
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(row, "Look for Arctolite and every app");
        var cards = new List<(Border card, TextBlock label, AppLook look)>();

        void Paint()
        {
            var now = LookForAll.Current(s);
            foreach (var (card, label, look) in cards)
            {
                bool on = Looks.Normalize(look) == Looks.Normalize(now);
                card.BorderBrush = on ? Theme.Text : Brushes.Transparent;
                label.Foreground = on ? Theme.Text : Theme.SubText;
                label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                AutomationProperties.SetItemStatus(card, on ? "Selected" : "");
            }
        }

        void Pick(AppLook look)
        {
            if (Looks.Normalize(look) == Looks.Normalize(LookForAll.Current(s))) return;
            try { AllAppLooks.Apply(s, look); }
            catch (Exception ex) { Log.Warn("Look for every app: " + ex.Message); }
            data.SettingsUpdated(); // Theme.Apply: the intro itself takes the new look straight away
            Paint();
        }

        foreach (var look in LookForAll.Choices)
        {
            var (card, label) = LookCard(look, () => Pick(look));
            cards.Add((card, label, look));
            row.Children.Add(card);
        }
        sp.Children.Add(row);
        Paint();
        // The look changed elsewhere (Settings, the Looks page): show it.
        void OnChanged() => sp.Dispatcher.BeginInvoke(Paint);
        sp.Loaded += (_, _) => { data.SettingsChanged -= OnChanged; data.SettingsChanged += OnChanged; Paint(); };
        sp.Unloaded += (_, _) => data.SettingsChanged -= OnChanged;
        return sp;
    }

    /// <summary>One look as a tappable picture: a little window in that look (Match Windows: light and dark side by side).</summary>
    static (Border card, TextBlock label) LookCard(AppLook look, Action click)
    {
        var accent = Theme.Accent;
        FrameworkElement Mini(AppLook l)
        {
            var p = AppPalette.For(l, windowsLight: false);
            bool darkBg = !p.IsLight;
            var screen = new Grid { Background = new SolidColorBrush(p.Background.Color) };
            var inner = new StackPanel { Margin = new Thickness(8, 8, 8, 6) };
            inner.Children.Add(new Border { Height = 6, Width = 34, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(p.Text.Color) });
            var card = new Border { Height = 22, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 6, 0, 0), Background = new SolidColorBrush(p.Card.Color) };
            // The accent as a little switch, outlined when it's black on a dark look (as accent buttons are).
            card.Child = new Border
            {
                Width = 20, Height = 11, CornerRadius = new CornerRadius(5.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0), Background = new SolidColorBrush(accent),
                BorderThickness = new Thickness(Arctolite.Core.Tints.AccentContrast.NeedsOutline(new(accent.R, accent.G, accent.B), darkBg) ? 1 : 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(Arctolite.Core.Tints.AccentContrast.OutlineAlpha, 0xFF, 0xFF, 0xFF)),
            };
            inner.Children.Add(card);
            screen.Children.Add(inner);
            return screen;
        }

        FrameworkElement picture;
        if (Looks.FollowsWindows(look))
        {
            var split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition());
            split.ColumnDefinitions.Add(new ColumnDefinition());
            var light = Mini(AppLook.Light);
            var dark = Mini(AppLook.Dark);
            Grid.SetColumn(dark, 1);
            split.Children.Add(light);
            split.Children.Add(dark);
            picture = split;
        }
        else picture = Mini(look);
        var frame = new Border
        {
            Width = 104, Height = 62, CornerRadius = new CornerRadius(12), Child = picture,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x88)), BorderThickness = new Thickness(1),
        };
        // Rounded corners for the picture inside the frame's 1 px border (102 × 60).
        picture.Clip = new RectangleGeometry(new Rect(0, 0, 102, 60), 11, 11);

        var label = Ui.Text(Looks.Name(look), 13, Theme.SubText);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;
        label.Margin = new Thickness(0, 6, 0, 0);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(frame);
        stack.Children.Add(label);
        var tile = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2.5), Padding = new Thickness(6), Margin = new Thickness(0, 4, 8, 4),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Child = stack, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true,
            MinHeight = Theme.MinTarget, MinWidth = 124, FocusVisualStyle = null,
        };
        AutomationProperties.SetName(tile, Looks.Name(look) + (Looks.FollowsWindows(look) ? ": follows Windows' light or dark setting" : look == AppLook.Oled ? ": pure black, with a black wallpaper" : ""));
        // Mouse, touch and pen (WPF promotes touch and pen to mouse); a press that slides off doesn't count.
        bool down = false;
        tile.MouseLeftButtonDown += (_, _) => down = true;
        tile.MouseLeave += (_, _) => down = false;
        tile.MouseLeftButtonUp += (_, e) => { if (!down) return; down = false; e.Handled = true; click(); };
        tile.KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Space or System.Windows.Input.Key.Enter) { e.Handled = true; click(); } };
        tile.GotKeyboardFocus += (_, _) => tile.Background = Theme.Hover;
        tile.LostKeyboardFocus += (_, _) => tile.Background = Brushes.Transparent;
        return (tile, label);
    }

    // ───────── Looks: one look for everything, the accent and the wallpaper blur ─────────

    sealed class LooksCard : LiveCard
    {
        readonly ILauncherHost _host;
        public LooksCard(ILauncherHost host) { _host = host; Redraw(); }

        protected override void Build()
        {
            var data = _host.Vm.Data;
            var s = data.Settings;
            Body.Children.Add(Chips($"{Brand.Name} and every app", "Match Windows follows Windows' light or dark setting. OLED black also turns the wallpaper black.",
                LookForAll.ChoiceNames, LookForAll.IndexOf(LookForAll.Current(s)), i =>
                {
                    try { AllAppLooks.Apply(s, LookForAll.Choices[i]); }
                    catch (Exception ex) { Log.Warn("Look for every app: " + ex.Message); }
                    data.SettingsUpdated();
                    Dispatcher.BeginInvoke(Redraw); // OLED black has no wallpaper to blur
                }));
            Body.Children.Add(IntroAppIcons.Build(_host)); // Arctolite or iOS-style icons, with previews (IntroAppIcons.cs)
            var accent = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
            accent.Children.Add(Texts("Accent colour", "Buttons, switches and highlights in every app. Any colour… picks any colour at all."));
            accent.Children.Add(AccentUi.Picker(_host));
            Body.Children.Add(accent);
            Body.Children.Add(Switch("Accent glow", "A soft, colour-changing glow around accent buttons and switches, like the AI island's.", s.General.AccentGlow, v => { s.General.AccentGlow = v; data.SettingsUpdated(); }));
            Body.Children.Add(AccentUi.GlowColourways(_host));
            if (AccentUi.CanBlur(s.Wallpaper) && s.Wallpaper.Mode != WallpaperMode.OledBlack)
            {
                var blur = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
                blur.Children.Add(Texts("Wallpaper blur", "How soft your wallpaper looks behind your apps. All the way left is the sharp wallpaper."));
                blur.Children.Add(AccentUi.BlurSlider(_host));
                Body.Children.Add(blur);
            }
        }
    }

    // ───────── Arctolite AI ─────────

    /// <summary>The AI page's choices, kept while pages come and go: the picked model and whether the HD voice comes with it.</summary>
    internal static class IntroAIChoice
    {
        static string? _key;
        /// <summary>Heart (HD) downloads with the model: on to start, untick to leave it out.</summary>
        public static bool HdVoice { get; set; } = true;

        public static AIModelInfo Model
        {
            get
            {
                if (_key is null)
                {
                    string? cur = null;
                    bool installed = false;
                    try { cur = Apps.AI.AIApp.Settings.ModelKey; installed = Installed(cur); } catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); }
                    _key = IntroAIRules.StartKey(cur, installed, ModelCatalog.DefaultKey);
                }
                return ModelCatalog.Find(_key) ?? ModelCatalog.Find(ModelCatalog.DefaultKey) ?? ModelCatalog.Default;
            }
            set => _key = value.Key;
        }

        public static bool Installed(string? key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try { return Apps.AI.AIApp.Engine.IsModelInstalled(key); }
            catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); return false; }
        }

        /// <summary>The llama.cpp runtime for this PC is unpacked (the intro downloads it with the model).</summary>
        public static bool RuntimeReady
        {
            get
            {
                try { return Apps.AI.AIApp.Engine is not AIEngine e || e.RuntimeReady; }
                catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); return false; }
            }
        }

        public static bool IsGemma(AIModelInfo m) => m.License.Contains("Gemma", StringComparison.OrdinalIgnoreCase);
        public static bool NeedsTerms(AIModelInfo m) => IsGemma(m) && !Apps.AI.AIApp.Prefs.GemmaTermsAccepted;

        /// <summary>The HD voice the page offers: the language's Kokoro voice (Heart for English), or null where Kokoro can't run.</summary>
        public static Core.Speech.KokoroVoice? HdVoiceInfo =>
            Apps.AI.SpeechAssets.KokoroSupported ? Core.Speech.KokoroCatalog.Default(Lang) ?? Core.Speech.KokoroCatalog.Find("af_heart") : null;

        public static string Lang => System.Globalization.CultureInfo.CurrentUICulture.Name is { Length: > 0 } n ? n : "en-US";

        /// <summary>Downloads the picked model (accepting the Gemma terms when it's a Gemma model) and, when ticked, the HD voice with it.</summary>
        public static void DownloadAll(ILauncherHost host)
        {
            var m = Model;
            if (NeedsTerms(m)) { Apps.AI.AIApp.Prefs.GemmaTermsAccepted = true; Apps.AI.AIApp.SavePrefs(); }
            // The model and the llama.cpp engine: both are needed before Arctolite AI (or the AI island) can answer.
            if (!Installed(m.Key) || !RuntimeReady) _ = IntroAIDownload.StartAsync(m, host);
            VoiceIfWanted(host);
        }

        /// <summary>The HD voice comes with the model: started when it's ticked and the model is downloaded or on its way.</summary>
        public static void VoiceIfWanted(ILauncherHost host)
        {
            if (HdVoiceInfo is not { } k) return;
            bool aiOn = host.Vm.Data.Settings.General.AIEnabled;
            if (!IntroAIRules.GetVoice(aiOn, HdVoice, Apps.AI.SpeechAssets.KokoroReady, Voices.VoiceLibrary.Downloading(Voices.VoiceLibrary.KokoroKey) is not null,
                    IntroAIDownload.Running || Installed(Model.Key))) return;
            VoiceError = null;
            _ = Get();
            async Task Get()
            {
                try
                {
                    // False without Cancel being tapped (Cancel unticks it): the connection timed out, most often a firewall.
                    if (!await Voices.VoiceLibrary.DownloadKokoroAsync(k.Key) && HdVoice) VoiceError = DownloadFailure.BlockedMessage(Brand.Name);
                }
                catch (Exception ex) { VoiceError = DownloadFailure.Describe(ex, Brand.Name, "The HD voice's download"); }
                if (VoiceError is not null) { host.Toast(VoiceError); IntroAIDownload.Notify(); }
            }
        }

        /// <summary>Retry after a failure: the error goes, and the voice starts again if the model is here or on its way.</summary>
        public static void RetryVoice(ILauncherHost host) { VoiceError = null; VoiceIfWanted(host); IntroAIDownload.Notify(); }

        /// <summary>Why the HD voice's last download failed (shown on the page with Retry), or null.</summary>
        public static string? VoiceError { get; private set; }
    }

    /// <summary>A failed download, on the page it belongs to: what went wrong in plain words and a big Retry.</summary>
    static FrameworkElement DownloadProblem(string message, string retry, Action click)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 2) };
        bool blocked = message.StartsWith("Download blocked", StringComparison.Ordinal);
        sp.Children.Add(Ui.Text(blocked ? "Download blocked" : "Download didn't finish", 15, Theme.Danger, FontWeights.SemiBold, wrap: true));
        sp.Children.Add(Ui.Text(message, 13.5, Theme.Text, wrap: true));
        var b = new GlassButton(Glyph.Refresh, retry, accent: true, glyphSize: 16)
        {
            MinHeight = 56, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 4), Padding = new Thickness(18, 0, 18, 0),
        };
        AutomationProperties.SetName(b, retry);
        b.Click += click;
        sp.Children.Add(b);
        Ui.Announce(sp, message);
        return sp;
    }

    /// <summary>
    /// Going on from the AI page: with AI on and the picked model neither downloaded nor downloading, a reminder (once)
    /// that offers the download; the HD voice starts with the model. Never stops the tour. True when it reminded.
    /// </summary>
    public static async Task<bool> LeavingAI(ILauncherHost host, bool remindedAlready)
    {
        bool aiOn = host.Vm.Data.Settings.General.AIEnabled;
        if (!aiOn) return false;
        var m = IntroAIChoice.Model;
        bool reminded = false;
        if (IntroAIRules.RemindOnNext(aiOn, IntroAIChoice.Installed(m.Key), IntroAIDownload.Running, remindedAlready))
        {
            reminded = true;
            string terms = IntroAIChoice.NeedsTerms(m) ? " It's made by Google: downloading it means accepting the Gemma Terms of Use." : "";
            if (await host.Sheets.Confirm($"Download {m.Name}?",
                    $"Arctolite AI needs its model to answer. {m.Name} is a {Apps.AI.AIWindow.Bytes(m.DownloadBytes)} download and keeps going in the background while you finish the tour.{terms} You can also get it later in Arctolite AI.",
                    "Download"))
            {
                IntroAIChoice.DownloadAll(host);
                return true;
            }
        }
        IntroAIChoice.VoiceIfWanted(host);
        return reminded;
    }

    /// <summary>
    /// The model download started on the intro's Arctolite AI page. It isn't tied to the page: going on (or closing
    /// the intro) leaves it running in the background, and the page shows it again when it's back.
    /// </summary>
    internal static class IntroAIDownload
    {
        public static string? Key { get; private set; }
        public static double Fraction { get; private set; }
        public static string? Error { get; private set; }
        static CancellationTokenSource? _cts;
        public static event Action? Changed;

        public static bool Running => _cts is not null;

        /// <summary>Raised when the page should look again (a download elsewhere on it failed).</summary>
        public static void Notify() => Changed?.Invoke();

        public static async Task StartAsync(AIModelInfo m, ILauncherHost host)
        {
            if (_cts is not null) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            Key = m.Key;
            Fraction = 0;
            Error = null;
            Changed?.Invoke();
            // The model and llama.cpp download side by side: the bar shows both together.
            var parts = new Dictionary<string, (long Done, long Total)>();
            var progress = new Progress<DownloadProgress>(p =>
            {
                parts[p.What] = (p.Done, p.Total);
                long total = parts.Values.Sum(v => v.Total), done = parts.Values.Sum(v => v.Done);
                Fraction = total > 0 ? Math.Clamp((double)done / total, 0, 1) : 0;
                Changed?.Invoke();
            });
            try
            {
                var engine = Apps.AI.AIApp.Engine;
                await Task.WhenAll(engine.DownloadModelAsync(m.Key, false, progress, token), engine.DownloadRuntimeAsync(progress, token));
                // Picked on the intro: it becomes Arctolite AI's model (unless its window is open: then it's offered there).
                if (Apps.AI.AIApp.Window is null) await UseAsync(m);
                // The engine's DLLs checked now: without Microsoft's Visual C++ runtime it couldn't start, so the page offers it.
                await CheckRuntimeAsync();
                host.Toast(VcMessage is null ? m.Name + " is downloaded: Arctolite AI is ready." : m.Name + " is downloaded. Arctolite AI also needs the Microsoft Visual C++ Runtime.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { } // Cancel download
            catch (Exception ex)
            {
                // Includes a timeout (a firewall such as simplewall that drops the connection): said plainly, with Retry on the page.
                Error = DownloadFailure.Describe(ex, Brand.Name, m.Name + "'s download");
                Log.Warn("Intro AI download: " + ex.GetType().Name + ": " + ex.Message);
                host.Toast(Error);
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
                Key = null;
                Changed?.Invoke();
                Apps.AI.AIApp.ReleaseEngineIfUnused();
            }
        }

        /// <summary>Set when the unpacked engine needs Microsoft's Visual C++ runtime (what's missing, in words); null when it's fine.</summary>
        public static string? VcMessage { get; private set; }
        public static bool VcInstalling { get; private set; }
        public static string? VcStatus { get; private set; }

        /// <summary>Scans the engine's imports (off the UI thread) and remembers whether the Visual C++ runtime is missing.</summary>
        public static async Task CheckRuntimeAsync()
        {
            try
            {
                var engine = Apps.AI.AIApp.Engine;
                var report = engine is AIEngine e ? await Task.Run(e.CheckRuntime) : null;
                VcMessage = report is { NeedsVcRuntime: true } ? LlamaStartup.VcRuntimeText(report) : null;
            }
            catch (Exception ex) { Log.Warn("Intro AI runtime check: " + ex.Message); }
            Changed?.Invoke();
        }

        static bool _checkedOnce;
        public static Task CheckRuntimeOnceAsync()
        {
            if (_checkedOnce) return Task.CompletedTask;
            _checkedOnce = true;
            return CheckRuntimeAsync();
        }

        /// <summary>Install it on the AI page: Microsoft's installer (signature checked, Windows' permission prompt), then checks again.</summary>
        public static async Task InstallVcAsync(ILauncherHost host)
        {
            if (VcInstalling) return;
            VcInstalling = true;
            VcStatus = "Downloading the Microsoft Visual C++ Runtime…";
            Changed?.Invoke();
            try
            {
                var r = await VcRuntimeInstaller.InstallAsync(new Progress<string>(t => { VcStatus = t; Changed?.Invoke(); }), CancellationToken.None);
                VcStatus = r.Succeeded ? null : r.Message;
                if (r.Succeeded) { await CheckRuntimeAsync(); host.Toast(VcMessage is null ? "The Microsoft Visual C++ Runtime is installed: Arctolite AI is ready." : r.Message); }
            }
            catch (Exception ex) { Log.Warn("Intro VC++ runtime: " + ex.Message); VcStatus = VcRedist.ManualText(VcRuntimeInstaller.Url); }
            finally
            {
                VcInstalling = false;
                Changed?.Invoke();
            }
        }

        /// <summary>Makes <paramref name="m"/> Arctolite AI's model.</summary>
        public static async Task UseAsync(AIModelInfo m)
        {
            var current = Apps.AI.AIApp.Settings;
            if (current.ModelKey == m.Key && string.IsNullOrEmpty(current.CustomModelPath)) return;
            var next = System.Text.Json.JsonSerializer.Deserialize<AISettings>(System.Text.Json.JsonSerializer.Serialize(current))!;
            next.ModelKey = m.Key;
            next.CustomModelPath = "";
            Apps.AI.AIApp.SaveSettings(next);
            try { await Apps.AI.AIApp.Engine.ApplySettingsAsync(Apps.AI.AIApp.Settings); } catch (Exception ex) { Log.Warn("Intro AI settings: " + ex.Message); }
            Changed?.Invoke();
        }

        public static void Cancel() { try { _cts?.Cancel(); } catch { } }
    }

    /// <summary>
    /// The offline speech recognition every app shares (<see cref="Apps.AI.SpeechRecognition"/>: Accurate with Parakeet by
    /// default, or Fast with Vosk, as <see cref="AskSpeech"/> uses), downloaded by itself when AI is on. Kept running in the
    /// background like the model.
    /// </summary>
    internal static class IntroSpeechDownload
    {
        static IReadOnlyList<Apps.AI.SpeechComponent> Parts => Apps.AI.SpeechRecognition.Parts(AskSpeech.Engine);
        /// <summary>"Accurate: Parakeet 110M, on this PC (English)".</summary>
        public static string Title => Apps.AI.SpeechRecognition.Describe(AskSpeech.Engine);
        static CancellationTokenSource? _cts;
        public static double Fraction { get; private set; }
        public static string? Error { get; private set; }
        public static event Action? Changed;
        public static bool Running => _cts is not null;
        public static bool Supported => AskSpeech.OfflineSupported;
        public static bool Ready => AskSpeech.OfflineReady;
        public static long Size => Parts.Where(p => !p.IsReady).Sum(p => p.Size);

        public static async Task StartAsync()
        {
            if (_cts is not null || !Supported || Ready || !MicrophoneGate.Enabled) return;
            _cts = new CancellationTokenSource();
            Fraction = 0;
            Error = null;
            Changed?.Invoke();
            var progress = new Progress<DownloadProgress>(p => { Fraction = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0; Changed?.Invoke(); });
            var ct = _cts.Token;
            try { await Task.Run(() => Apps.AI.SpeechAssets.EnsureAsync(Parts, progress, ct), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) { Error = DownloadFailure.Describe(ex, Brand.Name, "Speech recognition's download"); Log.Warn("Intro speech download: " + ex.GetType().Name + ": " + ex.Message); }
            finally
            {
                _cts?.Dispose();
                _cts = null;
                Changed?.Invoke();
            }
        }

        public static void Cancel() { try { _cts?.Cancel(); } catch { } }
    }

    static readonly SolidColorBrush FitGreen = new(Color.FromRgb(0x30, 0xB0, 0x50));
    static readonly SolidColorBrush FitYellow = new(Color.FromRgb(0xC8, 0x8A, 0x00));
    static readonly SolidColorBrush FitRed = new(Color.FromRgb(0xD9, 0x3A, 0x3A));
    static readonly SolidColorBrush TagGray = new(Color.FromRgb(0x6E, 0x6E, 0x78));

    static Brush FitBrush(ModelFitLevel l) => l switch { ModelFitLevel.Recommended => FitGreen, ModelFitLevel.Caution => FitYellow, _ => FitRed };

    static Border Badge(string text, Brush fill)
    {
        var t = Ui.Text(text, 12, Brushes.White, FontWeights.SemiBold);
        return new Border { Background = fill, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = t };
    }

    /// <summary>A slim progress bar (its own brushes; the fill is the shared accent as a plain value). Returns the setter.</summary>
    static (FrameworkElement bar, Action<double> set) Progress(double fraction)
    {
        var g = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 4) };
        var fill = new ColumnDefinition();
        var rest = new ColumnDefinition();
        g.ColumnDefinitions.Add(fill);
        g.ColumnDefinitions.Add(rest);
        var track = new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x88)) };
        Grid.SetColumnSpan(track, 2);
        g.Children.Add(track);
        var done = new Border { CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush };
        g.Children.Add(done);
        void Set(double f)
        {
            f = double.IsFinite(f) ? Math.Clamp(f, 0, 1) : 0;
            fill.Width = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star);
            rest.Width = new GridLength(Math.Max(1 - f, 0.0001), GridUnitType.Star);
        }
        Set(fraction);
        return (g, Set);
    }

    /// <summary>
    /// Arctolite AI's catalogue as a compact, searchable list with this PC's colour-coded fitness tag on each; tap one to
    /// pick it. Collapsed to start (<see cref="ModelShortList"/>): just Gemma 3 1B plus the picked and downloaded models,
    /// with "Show all models (N)" to see the rest, so nobody has to scroll unless they want to; a search looks through
    /// every model. Made once per page (the search box keeps its text and focus while the card around it redraws).
    /// </summary>
    sealed class ModelChooser : StackPanel
    {
        readonly GlassTextBox _search = new("Search all models (name, family…)") { Margin = new Thickness(0, 6, 0, 6) };
        readonly StackPanel _list = new();
        readonly GlassButton _more = new(null, "", glyphSize: 12) { MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        bool _expanded;
        readonly Action<AIModelInfo> _picked;
        HashSet<string> _installed = new(StringComparer.OrdinalIgnoreCase);
        readonly long _ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        static long? _vram;

        public ModelChooser(Action<AIModelInfo> picked)
        {
            _picked = picked;
            Children.Add(_search);
            var sv = new ScrollViewer
            {
                Content = _list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            AutomationProperties.SetName(sv, "AI models");
            // At the end of the list the wheel scrolls the page around it (WPF's list would swallow it).
            sv.PreviewMouseWheel += (_, e) =>
            {
                bool can = e.Delta > 0 ? sv.VerticalOffset > 0.5 : sv.VerticalOffset < sv.ScrollableHeight - 0.5;
                if (can) return;
                DependencyObject? p = VisualTreeHelper.GetParent(sv);
                while (p is not null && p is not ScrollViewer) p = VisualTreeHelper.GetParent(p);
                if (p is ScrollViewer outer) { e.Handled = true; outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta); }
            };
            Children.Add(sv);
            _more.Click += () => { _expanded = !_expanded; Fill(); };
            Children.Add(_more);
            _search.Box.TextChanged += (_, _) => Fill();
            Fill();
            // Which are downloaded and the graphics card's memory: off the UI thread, then the tags again.
            Arctolite.Core.Apps.AI.IAIEngine? engine = null;
            try { engine = Apps.AI.AIApp.Engine; } catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); } // made here, on the UI thread
            _ = Task.Run(() =>
            {
                var installed = ModelCatalog.All.Where(m => { try { return engine?.IsModelInstalled(m.Key) == true; } catch { return false; } }).Select(m => m.Key).ToList();
                long vram = _vram ?? 0;
                if (_vram is null) { try { vram = Apps.AI.AIWindow.DedicatedVram; } catch { } }
                return (installed, vram);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                _installed = new HashSet<string>(t.Result.installed, StringComparer.OrdinalIgnoreCase);
                _vram = t.Result.vram;
                Fill();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public static ModelFitness FitnessOf(AIModelInfo m) => ModelCatalog.Fitness(m, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, _vram ?? 0);

        public void Fill()
        {
            _list.Children.Clear();
            var q = _search.Text.Trim();
            var key = IntroAIChoice.Model.Key;
            var downloading = IntroAIDownload.Running ? IntroAIDownload.Key : null;
            var shown = ModelShortList.Visible(ModelCatalog.All, m => m.Key, _expanded, q, key,
                k => _installed.Contains(k) || string.Equals(k, downloading, StringComparison.OrdinalIgnoreCase),
                (m, text) => IntroAIRules.Matches(text, m.Name, m.Family, m.Blurb));
            foreach (var m in shown) _list.Children.Add(Row(m, m.Key == key));
            if (_list.Children.Count == 0) _list.Children.Add(Ui.Text("No models match.", 14, Theme.SubText));
            // The expander only while there's no search (a search already looks through every model).
            bool searching = q.Length > 0;
            _more.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            _more.Text = ModelShortList.ExpanderText(_expanded, ModelCatalog.All.Count);
            AutomationProperties.SetName(_more, _expanded ? "Show fewer models: just Gemma 3 1B and the ones you have" : $"Show all {ModelCatalog.All.Count} models");
        }

        FrameworkElement Row(AIModelInfo m, bool selected)
        {
            var fit = ModelCatalog.Fitness(m, _ram, _vram ?? 0);
            var g = new Grid { MinHeight = 50 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text(m.Name, 15, Theme.Text, FontWeights.SemiBold));
            var sub = Ui.Text($"{Apps.AI.AIWindow.Bytes(m.DownloadBytes)} · {m.Blurb}", 12, Theme.SubText);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.ToolTip = m.Blurb;
            words.Children.Add(sub);
            g.Children.Add(words);
            var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (m.Key == ModelCatalog.DefaultKey) tags.Children.Add(Badge("Default", TagGray));
            if (_installed.Contains(m.Key)) tags.Children.Add(Badge("Downloaded", TagGray));
            tags.Children.Add(Badge(fit.Label, FitBrush(fit.Level)));
            Grid.SetColumn(tags, 1);
            g.Children.Add(tags);
            if (selected)
            {
                var c = Ui.Icon(Glyph.Check, 16, Theme.AccentInk);
                c.HorizontalAlignment = HorizontalAlignment.Center;
                c.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(c, 2);
                g.Children.Add(c);
            }
            var b = new GlassButton(null) { Child = g, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(12, 2, 6, 2) };
            if (selected) b.SetRest(Theme.Hover);
            AutomationProperties.SetName(b, $"{m.Name}, {Apps.AI.AIWindow.Bytes(m.DownloadBytes)}, {fit.Label}{(selected ? ", picked" : "")}");
            AutomationProperties.SetHelpText(b, fit.Reason);
            b.Click += () => _picked(m);
            return b;
        }
    }

    /// <summary>
    /// "Arctolite AI": Use AI features (on to start; <see cref="GeneralSettings.AIEnabled"/>). With AI on: the picked model
    /// (Gemma 3 1B to start, on every PC) with a big Download button, its size and progress, and a searchable list of
    /// every model with this PC's fitness tags to pick another; the HD voice (Heart), ticked to download with the model;
    /// and the AI island's offline speech recognition, which downloads by itself. Shows what's already installed instead.
    /// </summary>
    sealed class IntroAICard : LiveCard
    {
        readonly ILauncherHost _host;
        readonly Dictionary<string, TextBlock> _progress = new();
        readonly Dictionary<string, Action<double>> _bars = new();
        readonly ModelChooser _chooser;
        bool _otherVoices;
        string _state = "";

        public IntroAICard(ILauncherHost host)
        {
            _host = host;
            _chooser = new ModelChooser(m =>
            {
                IntroAIChoice.Model = m;
                _chooser!.Fill();
                Redraw();
            });
            Loaded += (_, _) =>
            {
                IntroAIDownload.Changed += OnChanged; IntroSpeechDownload.Changed += OnChanged;
                Voices.VoiceLibrary.Changed += OnChanged; Voices.VoiceSample.Changed += OnChanged;
                OnChanged();
            };
            Unloaded += (_, _) =>
            {
                IntroAIDownload.Changed -= OnChanged; IntroSpeechDownload.Changed -= OnChanged;
                Voices.VoiceLibrary.Changed -= OnChanged; Voices.VoiceSample.Changed -= OnChanged;
                Voices.VoiceSample.Stop();
            };
            Redraw();
            // An engine downloaded earlier is checked once too (its DLLs need the Visual C++ runtime).
            if (_host.Vm.Data.Settings.General.AIEnabled && !IntroAIDownload.Running && IntroAIChoice.RuntimeReady) _ = IntroAIDownload.CheckRuntimeOnceAsync();
        }

        static string Lang => IntroAIChoice.Lang;

        string State() => $"{_host.Vm.Data.Settings.General.AIEnabled}|{IntroAIChoice.Model.Key}|{IntroAIDownload.Key}|{IntroAIDownload.Error}|{IntroAIDownload.VcMessage}|{IntroAIDownload.VcInstalling}|{Voices.VoiceSample.Playing}|"
            + $"{Apps.AI.SpeechAssets.KokoroReady}|{IntroAIChoice.HdVoice}|{IntroSpeechDownload.Running}|{IntroSpeechDownload.Error}|{_otherVoices}|"
            + string.Join(",", VoiceChoices().Select(v => v.Key + (Voices.VoiceLibrary.Downloading(v.Key) is null ? "" : "~")))
            + (Voices.VoiceLibrary.Downloading(Voices.VoiceLibrary.KokoroKey) is null ? "" : "hd~") + "|" + Voices.VoiceLibrary.HasNatural(Lang) + "|" + IntroAIChoice.VoiceError;

        void OnChanged()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnChanged); return; }
            if (State() != _state) { Redraw(); return; }
            if (IntroAIDownload.Running)
            {
                if (_progress.TryGetValue("model", out var m)) m.Text = $"Downloading… {IntroAIDownload.Fraction:P0}. It keeps going in the background if you go on.";
                if (_bars.TryGetValue("model", out var set)) set(IntroAIDownload.Fraction);
            }
            if (IntroAIDownload.VcInstalling && IntroAIDownload.VcStatus is { } vcs && _progress.TryGetValue("vc", out var vcLine)) vcLine.Text = vcs;
            if (IntroSpeechDownload.Running)
            {
                if (_progress.TryGetValue("speech", out var t)) t.Text = $"Downloading… {IntroSpeechDownload.Fraction:P0}";
                if (_bars.TryGetValue("speech", out var set)) set(IntroSpeechDownload.Fraction);
            }
            foreach (var (k, label) in _progress)
                if (Voices.VoiceLibrary.Downloading(k) is { } d)
                {
                    label.Text = $"Downloading… {d.Fraction:P0}";
                    if (_bars.TryGetValue(k, out var set)) set(d.Fraction);
                }
        }

        static IReadOnlyList<Core.Speech.NaturalVoice> VoiceChoices() =>
            Core.Speech.VoiceCatalog.RecommendedKeys(Lang).Select(Core.Speech.VoiceCatalog.Find).OfType<Core.Speech.NaturalVoice>().ToList() is { Count: > 0 } r
                ? r : Core.Speech.VoiceCatalog.Suggest(Lang) is { } one ? new[] { one } : Array.Empty<Core.Speech.NaturalVoice>();

        protected override void Build()
        {
            _state = State();
            _progress.Clear();
            _bars.Clear();
            var data = _host.Vm.Data;
            var g = data.Settings.General;
            Body.Children.Add(Switch("Use AI features", "Arctolite AI, its quick-ask bar and AI in other apps. Off: they're hidden and nothing AI runs.", g.AIEnabled, v =>
            {
                g.AIEnabled = v;
                data.SettingsUpdated();
                Dispatcher.BeginInvoke(Redraw);
            }));
            if (!g.AIEnabled) return;
            BuildModel();
            BuildVoice();
            BuildSpeech();
        }

        void BuildModel()
        {
            var m = IntroAIChoice.Model;
            var fit = ModelChooser.FitnessOf(m);
            var head = new StackPanel { Margin = new Thickness(0, 12, 0, 2) };
            head.Children.Add(Ui.Text("AI MODEL", 12.5, Theme.SubText, FontWeights.SemiBold));
            var title = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            title.Children.Add(Ui.Text(m.Name, 19, Theme.Text, FontWeights.SemiBold));
            title.Children.Add(Badge(fit.Label, FitBrush(fit.Level)));
            head.Children.Add(title);
            head.Children.Add(Ui.Text($"{Apps.AI.AIWindow.Bytes(m.DownloadBytes)} download · {m.Blurb}", 13, Theme.SubText, wrap: true));
            Body.Children.Add(head);

            bool installed = IntroAIChoice.Installed(m.Key);
            if (installed && !IntroAIDownload.Running)
            {
                bool inUse = false;
                try { inUse = Apps.AI.AIApp.Settings.ModelKey == m.Key; } catch { }
                if (inUse && !IntroAIChoice.RuntimeReady)
                {
                    // The model is here but not llama.cpp (3.16.1's intro got only the model): just the engine, never the model again.
                    if (IntroAIDownload.Error is { } err) Body.Children.Add(DownloadProblem(err, "Retry", () => { IntroAIChoice.DownloadAll(_host); Redraw(); }));
                    Body.Children.Add(Ui.Text($"{m.Name} is downloaded. Arctolite AI also needs its engine (llama.cpp) once.", 13.5, Theme.Text, wrap: true));
                    Body.Children.Add(BigButton(Glyph.Download, "Get the AI engine", () => { IntroAIChoice.DownloadAll(_host); Redraw(); }));
                }
                else if (inUse && IntroAIDownload.VcMessage is { } vc)
                {
                    // Downloaded, but the engine can't run without Microsoft's Visual C++ runtime: install it here (with consent).
                    Body.Children.Add(Ui.Text(vc, 13.5, Theme.Text, wrap: true));
                    Body.Children.Add(Ui.Text(VcRedist.ConsentText, 12.5, Theme.SubText, wrap: true));
                    if (IntroAIDownload.VcStatus is { } st)
                    {
                        var status = Ui.Text(st, 13, IntroAIDownload.VcInstalling ? Theme.SubText : Theme.Danger, wrap: true);
                        _progress["vc"] = status;
                        Body.Children.Add(status);
                    }
                    if (!IntroAIDownload.VcInstalling)
                    {
                        Body.Children.Add(BigButton(Glyph.Download, "Install it", () => { _ = IntroAIDownload.InstallVcAsync(_host); Redraw(); }));
                        Body.Children.Add(BigButton(Glyph.Globe, "Microsoft's link", () => _host.OpenUri(VcRuntimeInstaller.Url)));
                    }
                }
                else if (inUse) Body.Children.Add(Ui.Text("Downloaded: Arctolite AI is ready to use.", 14, Theme.AccentInk, FontWeights.SemiBold, wrap: true));
                else
                {
                    Body.Children.Add(Ui.Text("Downloaded. Arctolite AI uses another model now.", 13.5, Theme.SubText, wrap: true));
                    Body.Children.Add(BigButton(Glyph.Check, $"Use {m.Name}", async () =>
                    {
                        try { await IntroAIDownload.UseAsync(m); } catch (Exception ex) { Log.Warn("Intro AI: " + ex.Message); }
                        Redraw();
                    }));
                }
            }
            else if (IntroAIDownload.Running)
            {
                var other = IntroAIDownload.Key is { } k && k != m.Key ? ModelCatalog.Find(k)?.Name : null;
                var label = Ui.Text(other is not null ? $"Downloading {other} first… {IntroAIDownload.Fraction:P0}." : $"Downloading… {IntroAIDownload.Fraction:P0}. It keeps going in the background if you go on.", 13.5, Theme.SubText, wrap: true);
                var (bar, set) = Progress(IntroAIDownload.Fraction);
                _progress["model"] = label;
                _bars["model"] = set;
                Body.Children.Add(bar);
                Body.Children.Add(label);
                Body.Children.Add(BigButton(Glyph.Close, "Cancel download", IntroAIDownload.Cancel));
            }
            else
            {
                bool terms = IntroAIChoice.NeedsTerms(m);
                if (IntroAIDownload.Error is { } err)
                    Body.Children.Add(DownloadProblem(err, $"Retry {m.Name}", () => { IntroAIChoice.DownloadAll(_host); Redraw(); }));
                var need = Ui.Text($"Download it to use Arctolite AI. It keeps going in the background while you go on.", 13.5, Theme.Text, wrap: true);
                need.Margin = new Thickness(0, 8, 0, 0);
                Body.Children.Add(need);
                var get = new GlassButton(Glyph.Download, (terms ? "Accept terms and download" : "Download") + $" {m.Name} · {Apps.AI.AIWindow.Bytes(m.DownloadBytes)}", accent: true, glyphSize: 18)
                {
                    MinHeight = 64, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 10, 0, 4), Padding = new Thickness(20, 0, 20, 0),
                };
                AutomationProperties.SetName(get, $"Download {m.Name}, {Apps.AI.AIWindow.Bytes(m.DownloadBytes)}");
                get.Click += () => { IntroAIChoice.DownloadAll(_host); Redraw(); };
                Body.Children.Add(get);
                if (terms)
                {
                    Body.Children.Add(Ui.Text("Made by Google: downloading it means accepting the Gemma Terms of Use.", 12.5, Theme.SubText, wrap: true));
                    Body.Children.Add(BigButton(Glyph.Globe, "Read the Gemma terms", () => _host.OpenUri(m.LicenseUrl)));
                }
            }

            var pick = Ui.Text("CHOOSE A MODEL", 12.5, Theme.SubText, FontWeights.SemiBold);
            pick.Margin = new Thickness(0, 16, 0, 0);
            Body.Children.Add(pick);
            Body.Children.Add(Ui.Text("Gemma 3 1B is quick on any PC. Bigger models answer better but need more memory: the tags say how each one runs here.", 12.5, Theme.SubText, wrap: true));
            Body.Children.Add(_chooser);
        }

        void BuildVoice()
        {
            var vh = Head("NATURAL VOICE");
            vh.Margin = new Thickness(0, 18, 0, 2);
            Body.Children.Add(vh);
            if (Voices.VoiceLibrary.SharedFor(Lang) is { } id)
            {
                var name = Core.Speech.KokoroCatalog.FromId(id) is { } hd ? hd.Name + " (HD)" : Core.Speech.VoiceCatalog.Find(id[Core.Speech.VoiceOption.PiperPrefix.Length..])?.Name ?? id;
                Body.Children.Add(Ui.Text($"Installed: {name} reads aloud in every app. More voices are in each app's voice settings.", 13.5, Theme.AccentInk, FontWeights.SemiBold, wrap: true));
                return;
            }
            if (IntroAIChoice.HdVoiceInfo is { } k)
            {
                Body.Children.Add(HdRow(k));
                var more = new GlassButton(null, _otherVoices ? "Hide smaller voices" : "Smaller voices…", glyphSize: 12) { MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                more.Click += () => { _otherVoices = !_otherVoices; Redraw(); };
                Body.Children.Add(more);
                if (!_otherVoices) return;
            }
            else Body.Children.Add(Ui.Text("Reads answers, Bible chapters and translations aloud like a person. Play a sample first; each is a one-time download.", 13, Theme.SubText, wrap: true));
            foreach (var v in VoiceChoices()) Body.Children.Add(PiperRow(v));
        }

        /// <summary>The HD voice: a sample, and a switch (on to start) that downloads it with the model.</summary>
        FrameworkElement HdRow(Core.Speech.KokoroVoice k)
        {
            var running = Voices.VoiceLibrary.Downloading(Voices.VoiceLibrary.KokoroKey);
            bool ready = Apps.AI.SpeechAssets.KokoroReady;
            bool playing = Voices.VoiceSample.Playing == k.Id;
            var sample = Core.Speech.KokoroCatalog.SampleUrl(k);
            var sp = new StackPanel();
            var d = new DockPanel { MinHeight = 60, Margin = new Thickness(0, 4, 0, 0), Background = Brushes.Transparent };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (sample is not null)
            {
                var p = new GlassButton(playing ? "" : Glyph.Play, null) { MinWidth = 52, MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
                AutomationProperties.SetName(p, (playing ? "Stop the sample of " : "Play a sample of ") + k.Name);
                p.Click += () => { if (playing) Voices.VoiceSample.Stop(); else Voices.VoiceSample.Play(k.Id, sample); };
                right.Children.Add(p);
            }
            if (running is not null)
            {
                var c = new GlassButton(Glyph.Close, "Cancel") { MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
                c.Click += () => { IntroAIChoice.HdVoice = false; Voices.VoiceLibrary.Cancel(Voices.VoiceLibrary.KokoroKey); };
                right.Children.Add(c);
            }
            else if (!ready)
            {
                var t = new ToggleSwitch(IntroAIChoice.HdVoice) { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(t, $"Download {k.Name}, the HD voice, with the model");
                t.Toggled += v =>
                {
                    IntroAIChoice.HdVoice = v;
                    // Ticked again after the model is already here or on its way: it comes now.
                    if (v) IntroAIChoice.VoiceIfWanted(_host);
                    Dispatcher.BeginInvoke(Redraw);
                };
                right.Children.Add(t);
            }
            DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(right);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text($"{k.Name} · HD voice", 15.5, Theme.Text, FontWeights.SemiBold));
            string size = Voices.VoiceLibrary.Size(Apps.AI.SpeechAssets.KokoroDownloadSize);
            var line = Ui.Text(running is not null ? $"Downloading… {running.Fraction:P0}"
                : ready ? "Downloaded."
                : IntroAIChoice.HdVoice ? $"{k.Describe()} · the most human-sounding. Downloads with the AI model ({size})."
                : $"{k.Describe()} · not downloaded ({size}). Switch it on to get it with the model.", 12.5, Theme.SubText, wrap: true);
            words.Children.Add(line);
            d.Children.Add(words);
            sp.Children.Add(d);
            if (running is null && !ready && IntroAIChoice.VoiceError is { } verr)
                sp.Children.Add(DownloadProblem(verr, "Retry the HD voice", () => { IntroAIChoice.HdVoice = true; IntroAIChoice.RetryVoice(_host); }));
            if (running is not null)
            {
                var (bar, set) = Progress(running.Fraction);
                _progress[Voices.VoiceLibrary.KokoroKey] = line;
                _bars[Voices.VoiceLibrary.KokoroKey] = set;
                sp.Children.Add(bar);
            }
            return sp;
        }

        FrameworkElement PiperRow(Core.Speech.NaturalVoice v)
        {
            var running = Voices.VoiceLibrary.Downloading(v.Key);
            bool playing = Voices.VoiceSample.Playing == v.Key;
            var d = new DockPanel { MinHeight = 60, Margin = new Thickness(0, 6, 0, 0) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var p = new GlassButton(playing ? "" : Glyph.Play, null) { MinWidth = 52, MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(p, (playing ? "Stop the sample of " : "Play a sample of ") + v.Name);
            p.Click += () => { if (playing) Voices.VoiceSample.Stop(); else Voices.VoiceSample.Play(v); };
            right.Children.Add(p);
            if (running is not null)
            {
                var c = new GlassButton(Glyph.Close, "Cancel") { MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
                c.Click += () => Voices.VoiceLibrary.Cancel(v.Key);
                right.Children.Add(c);
            }
            else
            {
                var b = new GlassButton(Glyph.Download, "Get") { MinHeight = 52, Margin = new Thickness(8, 0, 0, 0) };
                AutomationProperties.SetName(b, "Download " + v.Name);
                b.Click += async () =>
                {
                    Voices.VoiceSample.Stop();
                    try { await Voices.VoiceLibrary.DownloadAsync(v.Key); }
                    catch (Exception ex) { _host.Toast("Couldn't download " + v.Name + ": " + ex.Message); }
                };
                right.Children.Add(b);
            }
            DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(right);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Ui.Text(v.Name + (Core.Speech.VoiceCatalog.IsRecommended(v) ? " · Recommended" : ""), 15.5, Theme.Text, FontWeights.SemiBold));
            var line = Ui.Text(running is not null ? $"Downloading… {running.Fraction:P0}" : $"{v.Describe()} · {Voices.VoiceLibrary.Size(Voices.VoiceLibrary.DownloadSize(v.Key))}", 12.5, Theme.SubText, wrap: true);
            words.Children.Add(line);
            if (running is not null) _progress[v.Key] = line;
            d.Children.Add(words);
            return d;
        }

        /// <summary>The AI island's offline speech recognition: shown, and downloaded by itself while AI is on.</summary>
        void BuildSpeech()
        {
            var head = Head("SPEECH RECOGNITION");
            head.Margin = new Thickness(0, 18, 0, 2);
            Body.Children.Add(head);
            var title = Ui.Text(IntroSpeechDownload.Supported ? IntroSpeechDownload.Title : "Offline speech recognition (English)", 15.5, Theme.Text, FontWeights.SemiBold, wrap: true);
            Body.Children.Add(title);
            if (!IntroSpeechDownload.Supported)
            {
                Body.Children.Add(Ui.Text("Speaking to the AI island uses Windows' speech recognition on this PC.", 13, Theme.SubText, wrap: true));
                return;
            }
            if (IntroSpeechDownload.Ready)
            {
                Body.Children.Add(Ui.Text("Downloaded: speak to the AI island and Arctolite Center, offline, on this PC.", 13.5, Theme.AccentInk, FontWeights.SemiBold, wrap: true));
                return;
            }
            string size = Apps.AI.AIWindow.Bytes(IntroSpeechDownload.Size);
            if (!MicrophoneGate.Enabled)
            {
                Body.Children.Add(Ui.Text($"Lets you speak to the AI island ({size}). {MicrophoneGate.OffDetail}", 13, Theme.SubText, wrap: true));
                return;
            }
            if (IntroSpeechDownload.Running)
            {
                var line = Ui.Text($"Downloading… {IntroSpeechDownload.Fraction:P0}", 13, Theme.SubText, wrap: true);
                var (bar, set) = Progress(IntroSpeechDownload.Fraction);
                _progress["speech"] = line;
                _bars["speech"] = set;
                Body.Children.Add(bar);
                Body.Children.Add(line);
                return;
            }
            if (IntroSpeechDownload.Error is { } err)
            {
                Body.Children.Add(DownloadProblem(err, $"Retry ({size})", () => _ = IntroSpeechDownload.StartAsync()));
                return;
            }
            // AI is on: it comes by itself (the island uses it to hear you; nothing you say leaves this PC).
            Body.Children.Add(Ui.Text($"Lets you speak to the AI island. Downloading by itself ({size})…", 13, Theme.SubText, wrap: true));
            Dispatcher.BeginInvoke(() => _ = IntroSpeechDownload.StartAsync());
        }
    }

    // ───────── Default apps ─────────

    /// <summary>
    /// "Set all defaults": Windows doesn't let an app make itself the default, so this registers Arctolite and leads
    /// you through Windows' Default apps page (<see cref="DefaultAppsChecklist"/>): each app with every file type and
    /// link it opens, a "Make default…" for its own page, and what opens each type now, checked again when you come
    /// back. Types nothing else opens are Arctolite's already (automatic).
    /// </summary>
    sealed class DefaultAppsCard : LiveCard
    {
        readonly ILauncherHost _host;

        public DefaultAppsCard(ILauncherHost host)
        {
            _host = host;
            Redraw();
        }

        protected override void Build()
        {
            if (Storage.IsPortable)
            {
                Body.Children.Add(Ui.Text($"A portable {Brand.Name} doesn't register with Windows. Install it (Settings › About) to make its apps your defaults.", 14, Theme.SubText, wrap: true));
                return;
            }
            Body.Children.Add(new DefaultAppsChecklist(_host));
        }
    }

    // ───────── Edge handles (Arctolite Edges) ─────────

    /// <summary>
    /// Edge handles on or off and, while on, each handle with what its gestures do (any action: apps, Windows, media,
    /// capture…). Swipe in and touch and hold show first; "More gestures" shows the rest. Applied live.
    /// </summary>
    sealed class EdgeHandlesCard : LiveCard
    {
        static readonly EdgeGesture[] Main = { EdgeGesture.SwipeIn, EdgeGesture.Hold, EdgeGesture.DoubleTap };
        readonly ILauncherHost _host;
        readonly HashSet<string> _expanded = new();

        public EdgeHandlesCard(ILauncherHost host)
        {
            _host = host;
            try { EdgesApp.Init(); } catch (Exception ex) { Log.Warn("Edges actions: " + ex.Message); } // every action's name and icon
            Redraw();
        }

        static EdgesConfig C => EdgesApp.Config;
        static bool HandlesOn => C.Enabled && C.Handles.Any(h => h.Enabled);

        protected override void Build()
        {
            Body.Children.Add(Switch("Edge handles", "Slim bars on the edges of the screen that work over any app.", HandlesOn, v =>
            {
                if (v)
                {
                    C.Enabled = true;
                    if (!C.Handles.Any(h => h.Enabled)) foreach (var h in C.Handles) h.Enabled = true;
                    if (C.Handles.Count == 0) { C.Handles.Add(EdgesConfig.DefaultRight()); C.Handles.Add(EdgesConfig.DefaultLeft()); C.Handles.Add(EdgesConfig.DefaultTop()); C.Handles.Add(EdgesConfig.DefaultBottom()); }
                }
                else foreach (var h in C.Handles) h.Enabled = false; // Assist and Orbit's shortcut keep working
                EdgesApp.Save();
                Dispatcher.BeginInvoke(Redraw);
            }));
            if (HandlesOn)
                foreach (var h in C.Handles.Take(6)) Body.Children.Add(HandleBox(h));
            LauncherHandle();
        }

        FrameworkElement HandleBox(HandleConfig h)
        {
            var sp = new StackPanel();
            var head = new DockPanel { MinHeight = 56 };
            var on = new ToggleSwitch(h.Enabled) { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(on, h.Name);
            on.Toggled += v =>
            {
                h.Enabled = v;
                EdgesApp.Save();
                Dispatcher.BeginInvoke(Redraw);
            };
            DockPanel.SetDock(on, Dock.Right);
            head.Children.Add(on);
            var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var g = Ui.Icon(SideGlyph(h.Side), 18, Theme.AccentInk);
            g.Margin = new Thickness(0, 0, 10, 0);
            g.VerticalAlignment = VerticalAlignment.Center;
            name.Children.Add(g);
            name.Children.Add(Ui.Text(h.Name, 16, Theme.Text, FontWeights.SemiBold));
            head.Children.Add(name);
            sp.Children.Add(head);
            if (h.Enabled)
            {
                bool more = _expanded.Contains(h.Id);
                foreach (var gesture in more ? SwipeClassifier.Mappable : Main) sp.Children.Add(GestureRow(h, gesture));
                var toggle = new GlassButton(more ? "" : "", more ? "Fewer gestures" : "More gestures", glyphSize: 12) { MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
                toggle.Click += () => { if (!_expanded.Remove(h.Id)) _expanded.Add(h.Id); Redraw(); };
                sp.Children.Add(toggle);
            }
            return new Border
            {
                Background = Theme.Hover, CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 6, 14, 10), Margin = new Thickness(0, 10, 0, 0), Child = sp,
            };
        }

        static string SideGlyph(EdgeSide s) => s switch { EdgeSide.Left => "", EdgeSide.Right => "", EdgeSide.Top => "", _ => "" };

        FrameworkElement GestureRow(HandleConfig h, EdgeGesture gesture)
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var key = h.ActionFor(gesture);
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            if (!string.IsNullOrWhiteSpace(key))
            {
                var icon = EdgesUi.Icon(key, 16, Theme.Text);
                icon.Margin = new Thickness(0, 0, 8, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                chip.Children.Add(icon);
            }
            var label = Ui.Text(EdgesUi.Name(key), 15, string.IsNullOrWhiteSpace(key) ? Theme.SubText : Theme.Text);
            label.VerticalAlignment = VerticalAlignment.Center;
            chip.Children.Add(label);
            var more = Ui.Icon("", 11, Theme.SubText);
            more.Margin = new Thickness(10, 0, 0, 0);
            more.VerticalAlignment = VerticalAlignment.Center;
            chip.Children.Add(more);
            var b = new GlassButton(null) { MinHeight = 52, MinWidth = 200, Padding = new Thickness(14, 0, 14, 0), Child = chip };
            string what = SwipeClassifier.Describe(gesture, h.Side);
            AutomationProperties.SetName(b, $"{h.Name}, {what}: {EdgesUi.Name(key)}. Change");
            b.Click += async () =>
            {
                var pick = await PickAction(_host, $"{h.Name}: {what}", key);
                if (pick is null) return;
                h.SetAction(gesture, pick);
                EdgesApp.Save();
                Redraw();
            };
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            var t = Ui.Text(what, 15, Theme.Text);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 12, 0);
            t.TextWrapping = TextWrapping.Wrap;
            d.Children.Add(t);
            return d;
        }

        /// <summary>The launcher's own handle (Settings › Gestures › Edge handle): tap it to open the launcher.</summary>
        void LauncherHandle()
        {
            var data = _host.Vm.Data;
            var gs = data.Settings.Gestures;
            // Not the top edge: Arctolite Center lives there.
            Body.Children.Add(Chips($"{Brand.Name} handle", $"A separate slim handle on the left or right edge that you tap or swipe to open {Brand.Name} from anywhere.",
                LauncherHandleRules.Names, LauncherHandleRules.IndexOf(gs.EdgeHandle), i => { gs.EdgeHandle = LauncherHandleRules.Offered[i]; data.SettingsUpdated(); }));
        }
    }

    /// <summary>
    /// Every action (apps first, then Windows, system, input, capture, media), searchable, with big rows. Returns the
    /// chosen key, "" for Nothing, or null when cancelled.
    /// </summary>
    internal static Task<string?> PickAction(ILauncherHost host, string title, string? current)
    {
        return host.Sheets.Show<string>(done =>
        {
            var root = new DockPanel();
            var top = new StackPanel();
            top.Children.Add(SheetHost.Header(title, "Pick what it does. Search, or scroll through every action."));
            var search = new GlassTextBox("Search actions") { Margin = new Thickness(0, 10, 0, 10) };
            top.Children.Add(search);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            var cancel = new GlassButton(null, "Cancel") { MinHeight = 52 };
            cancel.Click += () => done(null);
            var buttons = SheetHost.Buttons(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            var list = new StackPanel();
            root.Children.Add(new ScrollViewer
            {
                Content = list, MaxHeight = Math.Max(320, host.OwnerWindow.ActualHeight * 0.55),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
            });
            void Fill()
            {
                list.Children.Clear();
                var q = search.Text.Trim();
                if (q.Length == 0) list.Children.Add(Row(null, "Nothing", "", string.IsNullOrEmpty(current), () => done("")));
                var all = SystemActions.All.Select(a => (a, score: ActionSearch.Score(q, a.Name, a.Category, a.Key))).Where(x => x.score >= 0).ToList();
                var ordered = q.Length > 0
                    ? all.OrderByDescending(x => x.score).ThenBy(x => x.a.Name).Select(x => x.a)
                    : all.Select(x => x.a).OrderBy(a => CategoryOrder(a.Category)).ThenBy(a => a.Name);
                string? lastCat = null;
                foreach (var a in ordered)
                {
                    if (q.Length == 0 && a.Category != lastCat)
                    {
                        lastCat = a.Category;
                        var h = Ui.Text(a.Category.ToUpperInvariant(), 12.5, Theme.SubText, FontWeights.SemiBold);
                        h.Margin = new Thickness(6, 14, 0, 4);
                        list.Children.Add(h);
                    }
                    var key = a.Key;
                    list.Children.Add(Row(key, a.Name, a.Category, key == current, () => done(key)));
                }
                if (list.Children.Count == 0) list.Children.Add(Ui.Text("No actions match.", 15, Theme.SubText));
            }
            search.Box.TextChanged += (_, _) => Fill();
            Fill();
            return root;
        }, 620);
    }

    static int CategoryOrder(string c) => c switch { "Apps" => 0, "Windows" => 1, "System" => 2, "Input" => 3, "Capture" => 4, "Media" => 5, _ => 6 };

    static FrameworkElement Row(string? key, string name, string category, bool selected, Action pick)
    {
        var g = new Grid { MinHeight = 54 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = key is null ? (FrameworkElement)Ui.Icon("", 18, Theme.SubText) : EdgesUi.Icon(key, 20, Theme.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var t = Ui.Text(name, 16, Theme.Text);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        if (selected)
        {
            var c = Ui.Icon(Glyph.Check, 16, Theme.AccentInk);
            c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, 2);
            g.Children.Add(c);
        }
        var b = new GlassButton(null) { Child = g, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(6, 0, 12, 0) };
        if (selected) b.SetRest(Theme.Hover);
        AutomationProperties.SetName(b, name + (category.Length > 0 ? ", " + category : "") + (selected ? ", current" : ""));
        b.Click += pick;
        return b;
    }
}
