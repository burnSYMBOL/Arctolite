using System.Globalization;
using Arctolite.Core.Settings;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player's picture adjustments: brightness, contrast, saturation, hue and gamma (VLC's adjust filter,
/// kept for every video), deinterlacing (automatic, on or off), hardware decoding and turning the picture 90°.
/// </summary>
public sealed partial class PlayerWindow
{
    DispatcherTimer? _adjustDebounce;

    bool PictureAdjusted =>
        Math.Abs(_s.VideoBrightness - 1) > 0.001 || Math.Abs(_s.VideoContrast - 1) > 0.001 || Math.Abs(_s.VideoSaturation - 1) > 0.001
        || Math.Abs(_s.VideoHue) > 0.01 || Math.Abs(_s.VideoGamma - 1) > 0.001;

    /// <summary>
    /// Sends the adjustments to VLC. The filter lives in the video output, which VLC makes per video: this runs again
    /// each time one appears (the player's Vout event).
    /// </summary>
    void ApplyVideoAdjust()
    {
        var mp = _mp;
        if (mp is null) return;
        bool on = PictureAdjusted;
        float b = (float)_s.VideoBrightness, c = (float)_s.VideoContrast, sat = (float)_s.VideoSaturation, hue = (float)_s.VideoHue, g = (float)_s.VideoGamma;
        Vlc(() =>
        {
            if (on)
            {
                mp.SetAdjustFloat(VideoAdjustOption.Brightness, b);
                mp.SetAdjustFloat(VideoAdjustOption.Contrast, c);
                mp.SetAdjustFloat(VideoAdjustOption.Saturation, sat);
                mp.SetAdjustFloat(VideoAdjustOption.Hue, hue);
                mp.SetAdjustFloat(VideoAdjustOption.Gamma, g);
            }
            mp.SetAdjustInt(VideoAdjustOption.Enable, on ? 1 : 0);
        });
    }

    void ApplyVideoAdjustSoon()
    {
        if (_adjustDebounce is null)
        {
            _adjustDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            _adjustDebounce.Tick += (_, _) => { _adjustDebounce.Stop(); ApplyVideoAdjust(); };
        }
        _adjustDebounce.Stop();
        _adjustDebounce.Start();
    }

    /// <summary>On or off is set on the player (kept for later videos too); automatic is the player's default.</summary>
    void ApplyDeinterlaceLive()
    {
        var mp = _mp;
        if (mp is null || _s.Deinterlace == PlayerDeinterlace.Auto) return;
        string mode = _s.Deinterlace == PlayerDeinterlace.On ? "yadif" : "";
        Vlc(() => mp.SetDeinterlace(mode));
    }

    void SetDeinterlace(PlayerDeinterlace d)
    {
        var was = _s.Deinterlace;
        _s.Deinterlace = d;
        if (d == PlayerDeinterlace.Auto) { if (was != PlayerDeinterlace.Auto) _ = RebuildEngine(force: true); } // a fresh player is automatic again
        else ApplyDeinterlaceLive();
    }

    void RotatePicture()
    {
        _rotation = (_rotation + (_flipX != _flipY ? 270 : 90)) % 360; // (in a mirror the other way round: on screen it always turns to the right)
        _zoom = 1;
        _panX = _panY = 0;
        LayoutVideo();
        Flash(TurnedNow == 0 ? "Not turned" : $"Turned {TurnedNow}°");
    }
    /// <summary>How far it's turned to the right, as it looks.</summary>
    int TurnedNow => _flipX != _flipY ? (360 - _rotation) % 360 : _rotation;
    /// <summary>Swaps left and right (a mirrored recording), or top and bottom. Subtitles stay readable.</summary>
    void FlipPicture(bool upDown)
    {
        if (_isAudio) return; if (upDown) _flipY = !_flipY; else _flipX = !_flipX; _panX = upDown ? _panX : -_panX; _panY = upDown ? -_panY : _panY; LayoutVideo(); Flash((_flipX, _flipY) switch { (true, true) => "Flipped both ways", (true, _) => "Left and right flipped", (_, true) => "Upside down", _ => "Not flipped" });
    }
    internal Rect PictureOnScreen => _picture;
    internal (bool X, bool Y, int Turned) Flips => (_flipX, _flipY, TurnedNow);

    async Task ShowPictureSheet()
    {
        CloseMenu();
        await Sheets.Show<bool?>(done =>
        {
            var page = new StackPanel { Margin = new Thickness(8, 0, 18, 6) };
            page.Children.Add(SheetHost.Header("Picture", "Adjustments are kept for every video."));
            var sliders = new List<(GlassSlider slider, Action reset)>();
            void Row(string name, double min, double max, double step, double value, double normal, Func<double, string> fmt, Action<double> set)
            {
                var head = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var label = Ui.Text(name, 15);
                var val = Ui.Text(fmt(value), 14, Skin.SubText);
                DockPanel.SetDock(val, Dock.Right);
                head.Children.Add(val);
                head.Children.Add(label);
                page.Children.Add(head);
                var slider = new GlassSlider(min, max, value, step);
                AutomationProperties.SetName(slider, name);
                slider.ValueChanged += v => { val.Text = fmt(v); set(v); ApplyVideoAdjustSoon(); };
                page.Children.Add(slider);
                sliders.Add((slider, () => { slider.Value = normal; val.Text = fmt(normal); set(normal); }));
            }
            static string Pct(double v) => Math.Round(v * 100).ToString(CultureInfo.CurrentCulture) + "%";
            Row("Brightness", 0, 2, 0.01, _s.VideoBrightness, 1, Pct, v => _s.VideoBrightness = v);
            Row("Contrast", 0, 2, 0.01, _s.VideoContrast, 1, Pct, v => _s.VideoContrast = v);
            Row("Saturation", 0, 3, 0.01, _s.VideoSaturation, 1, Pct, v => _s.VideoSaturation = v);
            Row("Hue", -180, 180, 1, _s.VideoHue, 0, v => Math.Round(v).ToString(CultureInfo.CurrentCulture) + "°", v => _s.VideoHue = v);
            Row("Gamma", 0.1, 3, 0.01, Math.Clamp(_s.VideoGamma, 0.1, 3), 1, v => v.ToString("0.00", CultureInfo.CurrentCulture), v => _s.VideoGamma = v);
            var reset = new GlassButton(Glyph.Refresh, "Reset adjustments") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            reset.Click += () => { foreach (var (_, r) in sliders) r(); ApplyVideoAdjust(); };
            page.Children.Add(reset);

            var di = Ui.Text("Deinterlace", 14, Skin.Text, FontWeights.SemiBold);
            di.Margin = new Thickness(0, 18, 0, 4);
            page.Children.Add(di);
            page.Children.Add(Ui.Text("Removes the comb lines of old TV recordings and DVDs. Automatic does it only when the video says it's interlaced.", 12, Skin.SubText, wrap: true));
            var chips = new ChoiceChips(new[] { "Automatic", "On", "Off" }, (int)_s.Deinterlace);
            chips.SelectionChanged += i => SetDeinterlace((PlayerDeinterlace)i);
            page.Children.Add(chips);

            var hwRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var hw = new ToggleSwitch(_s.HardwareDecoding);
            hw.Toggled += v => { _s.HardwareDecoding = v; Flash("Applies to the next video you open"); };
            DockPanel.SetDock(hw, Dock.Right);
            hwRow.Children.Add(hw);
            var hwText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            hwText.Children.Add(Ui.Text("Hardware decoding", 15));
            hwText.Children.Add(Ui.Text("The Mac's media engine decodes the video. Turn off if a video shows green blocks or a black picture. Applies to the next video.", 12, Skin.SubText, wrap: true));
            hwRow.Children.Add(hwText);
            page.Children.Add(hwRow);

            var rotate = new GlassButton("\uE7AD", "Rotate 90°") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) };
            rotate.Click += RotatePicture;
            page.Children.Add(rotate);
            var flips = new WrapPanel(); foreach (var (what, up) in new[] { ("Flip left and right", false), ("Flip upside down", true) }) { var b = new GlassButton(null, what) { Margin = new Thickness(0, 10, 10, 0) }; b.Click += () => FlipPicture(up); flips.Children.Add(b); } page.Children.Add(flips);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return dock;
        }, 560);
        ApplyVideoAdjust();
        _save();
        ShowControls();
    }
}
