using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's sound: audio delay (live, in 50 ms steps), a 10-band equalizer with VLC's presets, and night mode.
/// Night mode is an equalizer curve (softer bass, clearer voices, a little louder) layered on top of your own
/// equalizer. A true compressor isn't possible here: the engine (libVLC 3) only lets apps switch on its equalizer, and
/// its other sound filters (compressor, volume normalizer) can't be turned on for an app's player.
/// </summary>
public sealed partial class PlayerWindow
{
    /// <summary>VLC 3's equalizer presets, in its order (preset 0-17).</summary>
    static readonly string[] EqPresets =
    {
        "Flat", "Classical", "Club", "Dance", "Full bass", "Full bass and treble", "Full treble", "Headphones", "Large hall",
        "Live", "Party", "Pop", "Reggae", "Rock", "Ska", "Soft", "Soft rock", "Techno",
    };
    /// <summary>The engine's ten bands (ISO frequencies).</summary>
    static readonly string[] EqBandNames = { "31 Hz", "63 Hz", "125 Hz", "250 Hz", "500 Hz", "1 kHz", "2 kHz", "4 kHz", "8 kHz", "16 kHz" };
    /// <summary>Night mode: less rumble, voices forward, a little more level overall (dB per band).</summary>
    static readonly float[] NightCurve = { -9, -7, -4, -1.5f, 0, 2, 4, 4, 1.5f, -2 };
    const float NightPreamp = 4;

    DispatcherTimer? _eqDebounce;

    /// <summary>Sends the equalizer (and night mode) to the player. VLC keeps it for every file that follows.</summary>
    void ApplyEqualizer()
    {
        var mp = _mp;
        if (mp is null) return;
        bool on = _s.EqualizerOn, night = _s.NightMode;
        int preset = _s.EqualizerPreset;
        var bands = _s.EqualizerBands.ToArray();
        float pre = (float)_s.EqualizerPreamp;
        Vlc(() =>
        {
            if (!on && !night) { mp.UnsetEqualizer(); return; }
            using var eq = on && preset >= 0 ? new Equalizer((uint)preset) : new Equalizer();
            uint n = Math.Min(10u, eq.BandCount);
            if (on && preset < 0)
            {
                eq.SetPreamp(pre);
                for (uint i = 0; i < n && i < bands.Length; i++) eq.SetAmp((float)bands[i], i);
            }
            if (night)
            {
                for (uint i = 0; i < n; i++) eq.SetAmp(Math.Clamp(eq.Amp(i) + NightCurve[i], -20, 20), i);
                eq.SetPreamp(Math.Clamp(eq.Preamp + NightPreamp, -20, 20));
            }
            mp.SetEqualizer(eq); // VLC copies the values: the equalizer can be freed right after
        });
    }

    void ApplyEqualizerSoon()
    {
        if (_eqDebounce is null)
        {
            _eqDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _eqDebounce.Tick += (_, _) => { _eqDebounce.Stop(); ApplyEqualizer(); };
        }
        _eqDebounce.Stop();
        _eqDebounce.Start();
    }

    void SetAudioDelay(long ms)
    {
        _audioDelayMs = Math.Clamp(ms, -10_000, 10_000);
        long us = _audioDelayMs * 1000;
        Vlc(() => _mp?.SetAudioDelay(us));
    }

    /// <summary>"−50 ms  0 ms  +50 ms  Reset": big buttons for a live delay.</summary>
    FrameworkElement DelayRow(Func<long> get, Action<long> set, string what)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var value = Ui.Text(FmtDelay(get()), 17, Theme.Text, FontWeights.SemiBold);
        value.MinWidth = 100;
        value.Margin = new Thickness(0, 0, 8, 8);
        value.TextAlignment = TextAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        void Change(long to)
        {
            set(to);
            value.Text = FmtDelay(get());
            AutomationProperties.SetName(value, what + " " + value.Text);
        }
        GlassButton B(string text, string name, Action act)
        {
            var b = new GlassButton(null, text) { MinWidth = 72, MinHeight = 52, Margin = new Thickness(0, 0, 8, 8) };
            AutomationProperties.SetName(b, name);
            b.Click += act;
            return b;
        }
        row.Children.Add(B("−500", what + ": 500 ms earlier", () => Change(get() - 500)));
        row.Children.Add(B("−50", what + ": 50 ms earlier", () => Change(get() - 50)));
        row.Children.Add(value);
        row.Children.Add(B("+50", what + ": 50 ms later", () => Change(get() + 50)));
        row.Children.Add(B("+500", what + ": 500 ms later", () => Change(get() + 500)));
        row.Children.Add(B("Reset", what + ": reset", () => Change(0)));
        return row;
    }

    /// <summary>Audio delay, equalizer and night mode, all live.</summary>
    async Task ShowSoundSheet()
    {
        CloseMenu();
        await _sheets.Show<bool?>(done =>
        {
            var page = new StackPanel();
            page.Children.Add(SheetHost.Header("Sound", "Changes are heard right away."));
            void Label(string text, string? detail = null)
            {
                var t = Ui.Text(text, 15, Theme.Text, FontWeights.SemiBold);
                t.Margin = new Thickness(0, 14, 0, 4);
                page.Children.Add(t);
                if (detail is not null) page.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
            }
            DockPanel SwitchRow(string label, string detail, bool on, Action<bool> set)
            {
                var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => set(v);
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.Text(label, 15));
                sp.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                row.Children.Add(sp);
                page.Children.Add(row);
                return row;
            }

            Label("Audio delay", "If voices come before or after lips move. Later (+) waits for the picture. This video only.");
            page.Children.Add(DelayRow(() => _audioDelayMs, SetAudioDelay, "Audio delay"));

            SwitchRow("Night mode", "Softer bass and clearer voices, for watching quietly.", _s.NightMode, v => { _s.NightMode = v; ApplyEqualizer(); });

            var bandsPanel = new StackPanel();
            var sliders = new List<GlassSlider>();
            var refresh = new List<Action>(); // dB labels after the sliders move by themselves (a preset)
            ChoiceChips? presets = null;
            GlassSlider? preamp = null;
            bool loading = false;
            void LoadPreset(int p)
            {
                // Show a preset's values on the sliders (they're the engine's own numbers).
                loading = true;
                try
                {
                    using var eq = new Equalizer((uint)p);
                    for (uint i = 0; i < sliders.Count && i < eq.BandCount; i++) sliders[(int)i].Value = eq.Amp(i);
                    preamp!.Value = eq.Preamp;
                }
                catch (Exception ex) { Log.Warn("Equalizer preset: " + ex.Message); }
                loading = false;
                foreach (var r in refresh) r();
            }

            SwitchRow("Equalizer", "Shape the sound: pick a preset or move the bands.", _s.EqualizerOn, v =>
            {
                _s.EqualizerOn = v;
                bandsPanel.Opacity = v ? 1 : 0.5;
                bandsPanel.IsEnabled = v;
                ApplyEqualizer();
            });
            page.Children.Add(bandsPanel);
            bandsPanel.Opacity = _s.EqualizerOn ? 1 : 0.5;
            bandsPanel.IsEnabled = _s.EqualizerOn;

            var t = Ui.Text("Preset", 14, Theme.SubText);
            t.Margin = new Thickness(0, 10, 0, 4);
            bandsPanel.Children.Add(t);
            presets = new ChoiceChips(new[] { "Custom" }.Concat(EqPresets).ToArray(), _s.EqualizerPreset + 1);
            presets.SelectionChanged += i =>
            {
                _s.EqualizerPreset = i - 1;
                if (i > 0) LoadPreset(i - 1);
                ApplyEqualizer();
            };
            bandsPanel.Children.Add(presets);

            GlassSlider BandRow(string name, double value, Action<double> changed)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                var label = Ui.Text(name, 13, Theme.SubText);
                label.Width = 64;
                label.VerticalAlignment = VerticalAlignment.Center;
                var db = Ui.Text(value.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + " dB", 13, Theme.SubText);
                db.Width = 70;
                db.TextAlignment = TextAlignment.Right;
                db.VerticalAlignment = VerticalAlignment.Center;
                var slider = new GlassSlider(-20, 20, value, 0.5);
                AutomationProperties.SetName(slider, name);
                slider.ValueChanged += v => { db.Text = v.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + " dB"; changed(v); };
                refresh.Add(() => db.Text = slider.Value.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + " dB");
                DockPanel.SetDock(label, Dock.Left);
                DockPanel.SetDock(db, Dock.Right);
                row.Children.Add(label);
                row.Children.Add(db);
                row.Children.Add(slider);
                bandsPanel.Children.Add(row);
                return slider;
            }
            void ToCustom()
            {
                if (loading) return;
                if (_s.EqualizerPreset >= 0)
                {
                    // Moving a band starts your own settings from the preset's values.
                    _s.EqualizerPreset = -1;
                    presets.Select(0, raise: false);
                }
                for (int i = 0; i < sliders.Count; i++) _s.EqualizerBands[i] = sliders[i].Value;
                _s.EqualizerPreamp = preamp!.Value;
                ApplyEqualizerSoon();
            }
            while (_s.EqualizerBands.Count < 10) _s.EqualizerBands.Add(0);
            preamp = BandRow("Preamp", _s.EqualizerPreamp, _ => ToCustom());
            for (int i = 0; i < 10; i++) sliders.Add(BandRow(EqBandNames[i], _s.EqualizerBands[i], _ => ToCustom()));
            if (_s.EqualizerPreset >= 0) LoadPreset(_s.EqualizerPreset);
            var flat = new GlassButton(Glyph.Refresh, "Reset to flat") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            flat.Click += () =>
            {
                loading = true;
                foreach (var s in sliders) s.Value = 0;
                preamp.Value = 0;
                loading = false;
                foreach (var r in refresh) r();
                _s.EqualizerPreset = -1;
                presets.Select(0, raise: false);
                for (int i = 0; i < 10; i++) _s.EqualizerBands[i] = 0;
                _s.EqualizerPreamp = 0;
                ApplyEqualizer();
            };
            bandsPanel.Children.Add(flat);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            return dock;
        }, 620);
        _save();
        ShowControls();
    }
}
