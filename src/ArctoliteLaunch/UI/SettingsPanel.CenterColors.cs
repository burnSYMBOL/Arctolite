using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Settings;

namespace Arctolite.UI;

/// <summary>
/// Settings › Control Center: Arctolite Center's own colours, independent of the accent and Light/Dark/OLED (like
/// Samsung's quick panel) — presets, the panel (colour, opacity, frost), tiles on and off with their icon and text
/// colours, the brightness/volume sliders (accent, a colour, a gradient or animated) and the corner radius, with a live
/// preview. Saved in center-colors.json through <see cref="CenterColorsStore"/>; Center picks them up when it opens.
/// </summary>
public sealed partial class SettingsPanel
{
    Border? _centerPreview;

    void CenterColorsPage()
    {
        var c = CenterColorsStore.Current;

        Section("Preview");
        _centerPreview = new Border { Margin = new Thickness(2, 0, 0, 4) };
        _page.Children.Add(_centerPreview);
        ShowCenterPreview(c);

        Section("Presets");
        var names = CenterColorPresets.Names.ToList();
        int cur = names.IndexOf(c.Preset);
        var chips = new ChoiceChips(cur < 0 ? names.Append(CenterColorPresets.Custom).ToList() : names, cur < 0 ? names.Count : cur);
        chips.SelectionChanged += i =>
        {
            if (i >= names.Count) return; // "Custom" is only a label
            CenterColorsStore.Update(CenterColorPresets.Get(names[i]));
            Dispatcher.BeginInvoke(Refresh);
        };
        Row("Start from", "Default follows your look (Light, Dark or OLED) and accent. Change anything below afterwards.", chips, stacked: true);

        Section("Panel");
        CChoice("Background", null, new[] { (CenterPanelFill.FollowLook, "Follow the look"), (CenterPanelFill.Custom, "My colour") }, c.Panel, (x, v) => x.Panel = v, rerender: true,
            keywords: new[] { "panel colour", "panel color", "opacity", "frost", "frosted glass", "Control Center colours", "Control Center colors" });
        if (c.Panel == CenterPanelFill.Custom)
        {
            CColor("Panel colour", c.PanelColor, (x, v) => x.PanelColor = v);
            CSlider("Opacity", CenterColorsRules.MinOpacity, 1, 0.01, c.PanelOpacity, (x, v) => x.PanelOpacity = v, Pct, "Lower shows more of what's behind the panel.");
            CSlider("Frost", 0, 1, 0.01, c.Frost, (x, v) => x.Frost = v, Pct, "Frosted glass: blurs what's behind a see-through panel (Windows 11) and makes it a little milkier.");
        }
        CSlider("Corner radius", CenterColorsRules.MinRadius, CenterColorsRules.MaxRadius, 1, c.CornerRadius, (x, v) => x.CornerRadius = v, Px, "The tiles round off in proportion.");

        Section("Tiles");
        CChoice("Tile colours", null, new[] { (CenterColorSource.FollowLook, "Follow the look"), (CenterColorSource.Custom, "My colours") }, c.Tiles, (x, v) => x.Tiles = v, rerender: true,
            keywords: new[] { "tile colour", "tile color", "icon colour", "icon color", "text colour", "text color", "on tile", "off tile", "Control Center colours", "Control Center colors" });
        if (c.Tiles == CenterColorSource.Custom)
        {
            CColor("Off: tile", c.TileOff, (x, v) => x.TileOff = v);
            CColor("Off: icon", c.IconOff, (x, v) => x.IconOff = v);
            CColor("Off: text", c.TextOff, (x, v) => x.TextOff = v);
            CColor("On: tile", c.TileOn, (x, v) => x.TileOn = v);
            CColor("On: icon", c.IconOn, (x, v) => x.IconOn = v);
            CColor("On: text", c.TextOn, (x, v) => x.TextOn = v);
        }

        Section("Brightness and volume sliders");
        CChoice("Fill", null, new[] { (CenterSliderFill.Accent, "Accent"), (CenterSliderFill.Custom, "Colour"), (CenterSliderFill.Gradient, "Gradient"), (CenterSliderFill.Animated, "Animated") },
            c.Slider, (x, v) => x.Slider = v, rerender: true,
            keywords: new[] { "slider colour", "slider color", "brightness slider", "volume slider", "gradient colours", "slider animation" });
        if (c.Slider is CenterSliderFill.Custom or CenterSliderFill.Gradient)
            CColor(c.Slider == CenterSliderFill.Gradient ? "Gradient: from" : "Fill colour", c.SliderColor, (x, v) => x.SliderColor = v);
        if (c.Slider == CenterSliderFill.Gradient)
            CColor("Gradient: to", c.SliderColor2, (x, v) => x.SliderColor2 = v);
        if (c.Slider == CenterSliderFill.Animated)
        {
            var anims = Enum.GetValues<AccentAnimation>().Where(a => a != AccentAnimation.Off).Select(a => (a, a.ToString())).ToArray();
            CChoice("Animation", "The same animations as the accent (Settings › Appearance), running only on these sliders.", anims, c.SliderAnimation, (x, v) => x.SliderAnimation = v, rerender: true);
            if (!Arctolite.Core.Tints.AccentMotion.HasOwnPalette(c.SliderAnimation))
            {
                var pals = Enum.GetValues<AccentPalette>().Select(p => (p, p == AccentPalette.Accent ? "Shades of my accent" : p.ToString())).ToArray();
                CChoice("Colours", null, pals, c.SliderPalette, (x, v) => x.SliderPalette = v, rerender: true);
                if (c.SliderPalette == AccentPalette.Custom) CustomSliderPalette(c);
            }
            else Info($"{c.SliderAnimation} brings its own colours.");
        }
        CChoice("Track", "The unfilled part of the slider.", new[] { (CenterColorSource.FollowLook, "Follow the look"), (CenterColorSource.Custom, "My colour") }, c.Track, (x, v) => x.Track = v, rerender: true);
        if (c.Track == CenterColorSource.Custom) CColor("Track colour", c.TrackColor, (x, v) => x.TrackColor = v);

        Section("Reset");
        Button("Back to default", "Arctolite Center follows your look and accent again.", Glyph.Undo, "Reset", () =>
        {
            CenterColorsStore.Update(CenterColorPresets.Get(CenterColorPresets.Default));
            Refresh();
            return Task.CompletedTask;
        });
        Info("Open Arctolite Center to see the colours on the real panel: swipe down from the top edge, tap the Wi-Fi and battery status in the top bar, or press Ctrl+Alt+C.");
    }

    void ShowCenterPreview(CenterColors c)
    {
        if (_centerPreview is null) return;
        try { _centerPreview.Child = new CenterPaint(c, preview: true).Preview(); }
        catch (Exception ex) { Services.Log.Warn("Center colour preview: " + ex.Message); }
    }

    /// <summary>Changes one thing (the preset becomes "Custom"), saves, and updates the preview — or the page, when rows depend on it.</summary>
    void CChange(Action<CenterColors> change, bool rerender)
    {
        var c = CenterColorsStore.Current;
        change(c);
        c.Preset = CenterColorPresets.Custom;
        CenterColorsStore.Update(c);
        if (rerender) Dispatcher.BeginInvoke(Refresh);
        else ShowCenterPreview(CenterColorsStore.Current);
    }

    void CChoice<T>(string label, string? desc, (T value, string text)[] options, T current, Action<CenterColors, T> set, bool rerender = false, IReadOnlyList<string>? keywords = null) where T : struct
    {
        var cur = Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.value, current));
        var chips = new ChoiceChips(options.Select(o => o.text).ToList(), Math.Max(0, cur));
        chips.SelectionChanged += i => CChange(x => set(x, options[i].value), rerender);
        // The choices' names, and the rows they reveal (only built when chosen), are searchable.
        Row(label, desc, chips, stacked: true, keywords: options.Select(o => o.text).Concat(keywords ?? Array.Empty<string>()).ToList());
    }

    void CSlider(string label, double min, double max, double step, double current, Action<CenterColors, double> set, Func<double, string> fmt, string? desc = null)
    {
        var panel = new DockPanel();
        var value = Ui.Text(fmt(current), 14, Theme.SubText);
        value.Width = 70;
        value.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(value, Dock.Right);
        var s = new GlassSlider(min, max, current, step);
        s.ValueChanged += v => { value.Text = fmt(v); CChange(x => set(x, v), rerender: false); };
        panel.Children.Add(value);
        panel.Children.Add(s);
        Row(label, desc, panel, stacked: true);
    }

    /// <summary>A colour row: a swatch and its hex; tapping opens the colour picker.</summary>
    void CColor(string label, string hex, Action<CenterColors, string> set)
    {
        var b = SwatchButton(hex, out var swatch, out var text);
        b.Click += async () =>
        {
            var picked = await ColorPickerSheet.Show(_host, hex, label);
            if (picked is null) return;
            // The picker gives an opaque colour: keep the alpha this colour already had (track colours are see-through).
            var old = CenterColorsRules.Parse(hex, new Argb(255, 0, 0, 0));
            var neu = CenterColorsRules.Parse(picked, old);
            hex = (neu with { A = old.A }).Hex;
            swatch.Background = new SolidColorBrush(Color.FromArgb(old.A, neu.R, neu.G, neu.B));
            text.Text = hex;
            CChange(x => set(x, hex), rerender: false);
        };
        Row(label, null, b);
    }

    static GlassButton SwatchButton(string hex, out Border swatch, out TextBlock text)
    {
        var c = CenterColorsRules.Parse(hex, new Argb(255, 0, 0, 0));
        var b = new GlassButton(null, null) { Padding = new Thickness(10, 6, 14, 6), MinWidth = 140 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        swatch = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)),
            BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0),
        };
        row.Children.Add(swatch);
        text = Ui.Text(c.Hex, 14, Theme.Text);
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        b.Child = row;
        AutomationProperties.SetName(b, "Colour " + c.Hex + ". Change");
        return b;
    }

    /// <summary>The sliders' own palette: up to five colours (tap one to change it, + to add, Clear to start again).</summary>
    void CustomSliderPalette(CenterColors c)
    {
        var wrap = new WrapPanel();
        for (int i = 0; i < c.SliderCustomPalette.Count; i++)
        {
            int idx = i;
            var b = SwatchButton(c.SliderCustomPalette[i], out _, out _);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.Click += async () =>
            {
                var picked = await ColorPickerSheet.Show(_host, c.SliderCustomPalette[idx], "Slider colour");
                if (picked is null) return;
                CChange(x => { if (idx < x.SliderCustomPalette.Count) x.SliderCustomPalette[idx] = picked; }, rerender: true);
            };
            wrap.Children.Add(b);
        }
        if (c.SliderCustomPalette.Count < Arctolite.Core.Tints.AccentMotion.MaxCustom)
        {
            var add = new GlassButton(Glyph.Add, "Add colour", glyphSize: 13) { Margin = new Thickness(0, 0, 6, 6) };
            add.Click += async () =>
            {
                var picked = await ColorPickerSheet.Show(_host, c.SliderCustomPalette.LastOrDefault() ?? c.SliderColor, "Add a slider colour");
                if (picked is null) return;
                CChange(x => x.SliderCustomPalette.Add(picked), rerender: true);
            };
            wrap.Children.Add(add);
        }
        if (c.SliderCustomPalette.Count > 0)
        {
            var clear = new GlassButton(Glyph.Delete, "Clear", glyphSize: 13) { Margin = new Thickness(0, 0, 6, 6) };
            clear.Click += () => CChange(x => x.SliderCustomPalette.Clear(), rerender: true);
            wrap.Children.Add(clear);
        }
        Row("My colours", "Two to five colours (with fewer, shades of your accent are used).", wrap, stacked: true);
    }
}
