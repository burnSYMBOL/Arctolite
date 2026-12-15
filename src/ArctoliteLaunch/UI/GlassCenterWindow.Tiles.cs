using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Apps.Recording;
using Arctolite.Core.Persistence;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps.Edges.Recording;
using Windows.Devices.Radios;

namespace Arctolite.UI;

/// <summary>Arctolite Center's tiles, one builder per kind (see <see cref="CenterTiles"/>).</summary>
public sealed partial class GlassCenterWindow
{
    TextBlock? _volPct;
    GlassSlider? _volume;
    GlassButton? _mute;
    Border? _mediaCard;
    bool _mediaWide;
    GlassSlider? _mediaSeek;
    TextBlock? _mediaTime;
    DateTime _seekedAt;
    int _btConnected;

    FrameworkElement BuildTile(CenterTile tile)
    {
        var size = tile.Size;
        switch (tile.Kind)
        {
            case CenterTiles.WiFi:
                return Toggle(CenterTiles.WiFi, Glyph.Wifi, "Wi-Fi", size, async on => await RadioToggles.SetAsync(RadioKind.WiFi, on), "ms-settings:network-wifi", "wifi");
            case CenterTiles.Bluetooth:
                if (!_editing) _ = CountBluetooth();
                return Toggle(CenterTiles.Bluetooth, Glyph.Bluetooth, "Bluetooth", size, async on => await RadioToggles.SetAsync(RadioKind.Bluetooth, on), "ms-settings:bluetooth", "bluetooth");
            case CenterTiles.Airplane:
                return Toggle(CenterTiles.Airplane, "", "Airplane", size, async on => await RadioToggles.SetAirplaneAsync(on), "ms-settings:network-airplanemode", null);
            case CenterTiles.Mute:
                return Toggle(CenterTiles.Mute, Glyph.Mute, "Mute", size, async on => await AudioSessions.SetMasterMuteAsync(on) is true, "ms-settings:sound", null);
            case CenterTiles.Rotation:
                return Toggle(CenterTiles.Rotation, "", "Rotation lock", size, on => Task.FromResult(DeviceStatus.SetRotationLock(on)), "ms-settings:display", null);
            case CenterTiles.Keyboard:
                return ActionTile(Glyph.Keyboard, "Keyboard", "Show / hide", size, () => _ = DeviceStatus.ToggleTouchKeyboard());
            case CenterTiles.NightLight:
                return ActionTile(Glyph.Brightness, "Night light", "Settings ›", size, () => OpenUri("ms-settings:nightlight"));
            case CenterTiles.Focus:
                return ActionTile("", "Focus", "Settings ›", size, () => OpenUri("ms-settings:quiethours"));
            case CenterTiles.BatterySaver:
                return ActionTile("", "Battery saver", "Settings ›", size, () => OpenUri("ms-settings:batterysaver"));
            case CenterTiles.Windows:
                return ActionTile(Glyph.TaskView, "Windows", "Every open window", size, () => OpenSwitcher?.Invoke());
            case CenterTiles.Lock:
                return ActionTile(Glyph.Lock, "Lock", "Lock the PC", size, () => LockPc?.Invoke());
            case CenterTiles.Settings:
                return ActionTile(Glyph.Settings, "Settings", "Windows Settings", size, () => OpenUri("ms-settings:"));
            case CenterTiles.Capture:
                return CaptureTile(size);
            case CenterTiles.Battery:
                return _batteryCard = DetailCard(Glyph.Battery, "Battery", "…", () => CloseAndOpen("ms-settings:batterysaver"));
            case CenterTiles.Network:
                return _netCard = DetailCard(Glyph.Wifi, "Network", "…", () => ShowSheet("wifi"));
            case CenterTiles.Brightness:
                return BrightnessTile();
            case CenterTiles.Volume:
                return VolumeTile();
            case CenterTiles.Output:
                return OutputTile(size);
            case CenterTiles.Mixer:
                return MixerTile(size);
            case CenterTiles.NowPlaying:
                return NowPlayingTile(size);
            case CenterTiles.AI:
                return AITile(size);
            case CenterTiles.Island:
                return ActionTile("\uE99A", "AI island", "Ask while you work", size, () => AIIsland.Open(fromKeyboard: false));
            case CenterTiles.Share:
            {
                var share = TileButton("\uE72D", "Share", ShareSubtitle(), size);
                share.Click += () => ShowSheet("share");
                return share;
            }
            default:
                return TileButton("", tile.Kind, "Unknown", size);
        }
    }

    /// <summary>
    /// An on/off tile, compact like a Windows quick setting. Tap toggles (when Windows won't let us, its Settings page
    /// opens); <paramref name="sheet"/> adds a visible chevron that opens the tile's list (networks, devices).
    /// Right-click also opens Settings.
    /// </summary>
    FrameworkElement Toggle(string key, string glyph, string label, CenterTileSize size, Func<bool, Task<bool>> set, string settingsUri, string? sheet)
    {
        var b = TileButton(glyph, label, "…", size);
        b.Click += async () =>
        {
            bool on = !(b.Tag as bool? ?? false);
            if (!await set(on)) { CloseAndOpen(settingsUri); return; }
            await RefreshLive();
        };
        b.MouseRightButtonUp += (_, e) => { e.Handled = true; CloseAndOpen(settingsUri); };
        _toggles[key] = b;
        if (sheet is null) return b;
        bool small = size == CenterTileSize.Small;
        double cs = small ? 30 : _metrics.ButtonSize;
        if (!small) b.Padding = new Thickness(b.Padding.Left, b.Padding.Top, cs + 14, b.Padding.Bottom); // text stays clear of the chevron
        var g = new Grid();
        g.Children.Add(b);
        var more = new GlassButton(Glyph.ChevronRight, null, circle: true, glyphSize: 11)
        {
            Width = cs, Height = cs, MinWidth = cs, MinHeight = cs, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = small ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = small ? new Thickness(0, 6, 6, 0) : new Thickness(0, 0, 10, 0),
        };
        AutomationProperties.SetName(more, label + " list");
        more.ToolTip = label == "Wi-Fi" ? "Networks" : "Devices";
        more.Click += () => ShowSheet(sheet);
        g.Children.Add(more);
        return g;
    }

    FrameworkElement ActionTile(string glyph, string label, string sub, CenterTileSize size, Action act)
    {
        var b = TileButton(glyph, label, sub, size);
        b.Click += () => { Close(animate: false); act(); };
        return b;
    }

    // ───────── capture ─────────

    FrameworkElement CaptureTile(CenterTileSize size)
    {
        var capture = CenterCapture.Buttons(RecordingStore.S.CenterButton, size == CenterTileSize.Small ? 90 : 190, otherButtons: 0);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = (capture.Screenshot ? 1 : 0) + (capture.Record ? 1 : 0) };
        if (capture.Screenshot)
        {
            var shot = TileButton("", "Screenshot", capture.LongPressRecords ? "Hold to record" : "Snip", CenterTileSize.Small);
            shot.Click += () => { if (_longPressed) return; Close(animate: false); OpenUri("ms-screenclip:"); };
            if (capture.LongPressRecords)
            {
                AddLongPress(shot, () => { Close(animate: false); ScreenRecorder.Toggle(); });
                shot.ToolTip = "Screenshot (press and hold for a screen recording)";
            }
            grid.Children.Add(shot);
        }
        if (capture.Record)
        {
            var rec = new GlassButton(null, null) { Height = SmallTileHeight, MinHeight = 0, Margin = new Thickness(4), CornerRadius = new CornerRadius(16) };
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Icon("", _metrics.Scale(18)));
            var t = Fit("Record", _metrics.Scale(11), 9, Theme.Text, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(t);
            rec.Child = sp;
            rec.Click += () => { Close(animate: false); ScreenRecorder.Toggle(); };
            _recordButton = rec;
            grid.Children.Add(rec);
        }
        RefreshCapture();
        return grid;
    }

    GlassButton? _recordButton;
    bool _longPressed;
    /// <summary>Wakes on each new second of the recording time (only while recording and Center is open).</summary>
    readonly DispatcherTimer _captureTick = new() { Interval = TimeSpan.FromSeconds(1) };
    bool _captureHooked;

    /// <summary>Press and hold <paramref name="b"/> (mouse, pen or touch) runs <paramref name="act"/> instead of its tap.</summary>
    void AddLongPress(GlassButton b, Action act)
    {
        var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        hold.Tick += (_, _) => { hold.Stop(); _longPressed = true; act(); };
        void Down() { _longPressed = false; hold.Start(); }
        void Cancel() => hold.Stop();
        b.PreviewMouseLeftButtonDown += (_, _) => Down();
        b.PreviewTouchDown += (_, _) => Down();
        b.PreviewMouseLeftButtonUp += (_, _) => Cancel();
        b.PreviewTouchUp += (_, _) => Cancel();
        b.MouseLeave += (_, _) => Cancel();
    }

    /// <summary>The record button shows the state: a red dot and the time while recording.</summary>
    void RefreshCapture()
    {
        if (!_captureHooked)
        {
            _captureHooked = true;
            ScreenRecorder.StateChanged += () => Mark(CenterSources.Capture); // ignored while Center is closed
            _captureTick.Tick += (_, _) => { _captureTick.Stop(); if (Live) RefreshCapture(); };
        }
        if (_recordButton?.Child is not StackPanel sp || sp.Children.Count < 2 || sp.Children[0] is not TextBlock icon || sp.Children[1] is not FitText label) { _captureTick.Stop(); return; }
        bool rec = ScreenRecorder.IsRecording;
        icon.Text = rec ? "●" : "";
        icon.FontFamily = rec ? Theme.UiFont : Theme.IconFont;
        icon.Foreground = rec ? new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)) : Theme.Text;
        label.Text = rec ? RecordingFiles.Elapsed(ScreenRecorder.Elapsed) + (ScreenRecorder.IsPaused ? " ⏸" : "") : "Record";
        AutomationProperties.SetName(_recordButton, rec ? "Stop screen recording, " + label.Text : "Screen recording");
        _captureTick.Stop();
        if (rec && Live) { _captureTick.Interval = CenterLivePolicy.UntilNextSecond(ScreenRecorder.Elapsed); _captureTick.Start(); }
    }

    // ───────── brightness, volume, output ─────────

    /// <summary>A thin slider per screen (named when there's more than one), no heading: the icon says what it is.</summary>
    FrameworkElement BrightnessTile()
    {
        var bright = new StackPanel { Margin = new Thickness(4), MinHeight = _metrics.SliderHeight };
        AutomationProperties.SetName(bright, "Brightness");
        var waiting = Ui.Text("Checking your screens…", _metrics.Scale(12), Theme.SubText);
        waiting.Margin = new Thickness(4, Math.Max(0, (_metrics.SliderHeight - _metrics.Line(12)) / 2), 0, 0);
        bright.Children.Add(waiting);
        if (_editing) return bright;
        _displays?.Dispose();
        var displays = _displays = new DisplayBrightness();
        Task.Run(() => { try { return displays.Discover(); } catch { return new List<BrightnessTarget>(); } }).ContinueWith(t =>
        {
            if (!ReferenceEquals(displays, _displays)) return;
            bright.Children.Clear();
            if (t.Result.Count == 0) { bright.Children.Add(Ui.Text("Brightness isn't adjustable for these screens from Windows.", _metrics.Scale(12), Theme.SubText, wrap: true)); return; }
            bool named = t.Result.Count > 1;
            foreach (var target in t.Result)
            {
                var tt = target;
                if (named)
                {
                    var name = Ui.Text(tt.Name, _metrics.Scale(11), Theme.SubText);
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    name.Margin = new Thickness(2, 0, 0, 2);
                    bright.Children.Add(name);
                }
                bright.Children.Add(SliderRow(Glyph.Brightness, named ? tt.Name : "Brightness", tt.Percent, v =>
                {
                    if (tt.BuiltIn) _brightnessSetAt = DateTime.UtcNow;
                    displays.Set(tt, (int)Math.Round(v));
                }, out var slider));
                if (tt.BuiltIn) { _builtInSlider = slider; _builtInTarget = tt; }
            }
            // Changes made elsewhere (keyboard keys, Windows' own slider, auto-brightness) move the built-in screen's slider.
            if (_builtInTarget is not null && Live) _ = _events.WatchBrightnessAsync(true);
            // Plan for this many screens from now on (a second screen makes the tile taller).
            int count = Math.Clamp(t.Result.Count, 1, 4);
            if (count != s_brightnessScreens)
            {
                s_brightnessScreens = count;
                if (IsVisible && _sheet is null && !_editing) { var was = _metrics; Refit(); if (_metrics != was) Rebuild(); }
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return bright;
    }

    /// <summary>One thin row: the mute button, the volume slider and the percentage.</summary>
    FrameworkElement VolumeTile()
    {
        var v = s_volume; // the last known value; a read follows (GlassCenterWindow.Live.cs)
        _volPct = Ui.Text("", _metrics.Scale(12), Theme.SubText);
        _volPct.VerticalAlignment = VerticalAlignment.Center;
        _volPct.Margin = new Thickness(8, 0, 2, 0);
        _volPct.MinWidth = _metrics.Scale(34);
        _volPct.TextAlignment = TextAlignment.Right;
        var row = (DockPanel)SliderRow(Glyph.Volume, "Volume", (v?.Level ?? 0) * 100, x =>
        {
            SendMasterVolume((float)(x / 100));
            if (_volPct is not null) _volPct.Text = Pct(x);
        }, out var slider, out var mute);
        DockPanel.SetDock(_volPct, Dock.Right);
        row.Children.Insert(1, _volPct); // before the slider (the last child fills)
        row.Margin = new Thickness(4);
        _volume = slider;
        _mute = mute;
        mute.Click += async () =>
        {
            var now = await AudioSessions.ReadMasterAsync();
            if (now is null) return;
            await AudioSessions.SetMasterMuteAsync(!now.Item2);
            _ = Apply(CenterSources.Volume); // the volume event usually gets there first
        };
        return row;
    }

    static string OutputGlyph(AudioOutputKind k) => k switch { AudioOutputKind.Bluetooth => Glyph.Bluetooth, AudioOutputKind.Headphones => "", AudioOutputKind.Display => Glyph.Monitor, _ => Glyph.Volume };

    FrameworkElement OutputTile(CenterTileSize size)
    {
        // The last known default output (no Core Audio call on the UI thread); the read and device events update it.
        var current = _editing ? null : s_outputs?.FirstOrDefault(d => d.IsDefault);
        if (size != CenterTileSize.Wide)
        {
            var card = DetailCard(current is null ? Glyph.Volume : OutputGlyph(current.Kind), "Sound output", current?.Name ?? "Choose", () => ShowSheet("output"));
            if (!_editing) _outputCard = card;
            return card;
        }
        var b = new GlassButton(Glyph.ChevronRight, current?.Name ?? "Choose sound output", glyphSize: 12)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Height = _metrics.SliderHeight, MinHeight = 0, Margin = new Thickness(4),
        };
        AutomationProperties.SetName(b, "Sound output: " + (current?.Name ?? "none"));
        b.Click += () => ShowSheet("output");
        if (!_editing) _outputWide = b;
        return b;
    }

    async Task CountBluetooth()
    {
        var list = await CenterBluetooth.PairedAsync();
        _btConnected = list.Count(d => d.Connected);
        if (Live && _toggles.TryGetValue(CenterTiles.Bluetooth, out var bt) && bt.Tag is bool on)
            UpdateTile(bt, on, _btConnected > 0 ? $"{_btConnected} connected" : null);
    }

    // ───────── now playing ─────────

    FrameworkElement NowPlayingTile(CenterTileSize size)
    {
        _mediaWide = size == CenterTileSize.Wide;
        _mediaCard = new Border { CornerRadius = new CornerRadius(16), Background = Theme.Hover, Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(4), Height = CenterPanelLayout.MediaHeight(_metrics, _mediaWide) };
        return _mediaCard;
    }

    string? _mediaKey;

    async Task RefreshMedia()
    {
        await RefreshMediaCore();
        if (_mediaCard is { } c) _paint.PaintTree(c); // custom colours for what was just (re)built
    }

    // What was playing last time (shown at once on the next open, then read again).
    static NowPlaying.Info? s_mediaInfo;
    static bool s_mediaKnown;
    static NowPlaying.Timeline? s_mediaTimeline;
    static DateTime s_mediaTimelineAt;
    // The decoded artwork, kept while the song's artwork bytes stay the same (no decode on every open or event).
    static byte[]? s_artBytes;
    static ImageSource? s_artImage;

    async Task RefreshMediaCore()
    {
        if (_mediaCard is null) return;
        var card = _mediaCard;
        var found = await NowPlaying.GetAsync();
        if (card != _mediaCard) return; // rebuilt meanwhile
        var timeline = found is null || !_mediaWide ? null : await NowPlaying.GetTimelineAsync();
        if (card != _mediaCard) return;
        s_mediaInfo = found;
        s_mediaKnown = true;
        s_mediaTimeline = timeline;
        s_mediaTimelineAt = DateTime.UtcNow;
        RenderMedia(card, found, timeline, s_mediaTimelineAt);
    }

    /// <summary>The last known media at once (built or rebuilt panel), before the read finishes.</summary>
    void ApplyCachedMedia()
    {
        if (!s_mediaKnown || _mediaCard is not { } card) return;
        RenderMedia(card, s_mediaInfo, _mediaWide ? s_mediaTimeline : null, s_mediaTimelineAt);
        _paint.PaintTree(card);
    }

    void RenderMedia(Border card, NowPlaying.Info? found, NowPlaying.Timeline? timeline, DateTime timelineAt)
    {
        // Always there, like iOS: with nothing playing it's an empty glass cover and rewind / play / next.
        bool idle = found is null;
        var info = found ?? new NowPlaying.Info("", "", "", false, true, true, null, CanStop: false);
        card.Background = idle ? Brushes.Transparent : _paint.TileOffBrush ?? Theme.Hover;
        if (idle || !_mediaWide) timeline = null;
        _mediaPlaying = info.Playing;
        var key = $"{_mediaWide}|{idle}|{info.Title}|{info.Artist}|{info.Playing}|{info.CanPrev}|{info.CanNext}|{info.CanStop}|{info.Artwork?.Length}|{timeline is not null}|{timeline?.CanSeek}";
        if (key == _mediaKey) { UpdateSeek(timeline, timelineAt); return; } // unchanged: don't rebuild (no flicker)
        _mediaKey = key;
        var row = new DockPanel();
        double artSize = Math.Round((_mediaWide ? 48 : 40) * _metrics.FontScale);
        var art = new Border { Width = artSize, Height = artSize, CornerRadius = new CornerRadius(12), Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0), ClipToBounds = true };
        if (info.Artwork is { Length: > 0 } bytes)
        {
            try
            {
                if (!ReferenceEquals(bytes, s_artBytes) || s_artImage is null)
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 112;
                    bmp.StreamSource = new MemoryStream(bytes);
                    bmp.EndInit();
                    bmp.Freeze();
                    s_artBytes = bytes;
                    s_artImage = bmp;
                }
                art.Background = new ImageBrush(s_artImage) { Stretch = Stretch.UniformToFill };
                CacheStatic(art, artSize, artSize); // a static picture: rendered once, not on every frame of the open animation
            }
            catch { }
        }
        DockPanel.SetDock(art, Dock.Left);
        if (!idle) row.Children.Add(art); // nothing playing: just the buttons
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        GlassButton C(string glyph, string name, bool enabled, Func<Task> act)
        {
            double bs = _metrics.ButtonSize;
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 14) { Width = bs, Height = bs, MinWidth = bs, MinHeight = bs, Margin = new Thickness(2, 0, 0, 0), IsEnabled = enabled, Opacity = enabled ? 1 : 0.4 };
            AutomationProperties.SetName(b, name);
            b.Click += async () => { await act(); await Task.Delay(250); await RefreshMedia(); };
            return b;
        }
        if (_mediaWide || idle) controls.Children.Add(C("", "Previous", info.CanPrev, NowPlaying.PreviousAsync));
        controls.Children.Add(C(info.Playing ? "" : "", info.Playing ? "Pause" : "Play", true, NowPlaying.PlayPauseAsync));
        if (!idle && _mediaWide) controls.Children.Add(C("", "Stop", info.CanStop, NowPlaying.StopAsync));
        controls.Children.Add(C("", "Next", info.CanNext, NowPlaying.NextAsync));
        if (idle) { controls.HorizontalAlignment = HorizontalAlignment.Center; card.Child = controls; _mediaSeek = null; _timeline = null; _seekTick.Stop(); AutomationProperties.SetName(card, "Now playing: nothing"); return; }
        DockPanel.SetDock(controls, Dock.Right);
        row.Children.Add(controls);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        bool seekable = timeline is { CanSeek: true } && _mediaWide;
        var sub = string.Join(" · ", new[] { info.Artist, NowPlaying.Friendly(info.App) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        // With a seek bar the artist joins the title line, so the card stays one compact row.
        var title = Ui.Text(seekable && !string.IsNullOrWhiteSpace(info.Artist) ? info.Title + " · " + info.Artist : info.Title, _metrics.Scale(13), Theme.Text, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        if (sub.Length > 0 && !seekable) { var st = Ui.Text(sub, _metrics.Scale(12), Theme.SubText); st.TextTrimming = TextTrimming.CharacterEllipsis; text.Children.Add(st); }
        row.Children.Add(text);
        _mediaSeek = null;
        _timeline = null;
        _seekTick.Stop();
        if (seekable && timeline is not null)
        {
            // Seek bar under the title: drag to jump (apps that allow it).
            var seekRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            _mediaTime = Ui.Text("", 11, Theme.SubText);
            _mediaTime.Margin = new Thickness(8, 0, 0, 0);
            _mediaTime.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_mediaTime, Dock.Right);
            seekRow.Children.Add(_mediaTime);
            var seek = _mediaSeek = new GlassSlider(0, Math.Max(1, timeline.Duration.TotalSeconds), timeline.Position.TotalSeconds, 1) { Height = 32 };
            AutomationProperties.SetName(seek, "Position");
            seek.Committed += async v => { _seekedAt = DateTime.UtcNow; await NowPlaying.SeekAsync(TimeSpan.FromSeconds(v)); };
            seekRow.Children.Add(seek);
            text.Children.Add(seekRow);
            card.Child = row;
            UpdateSeek(timeline, timelineAt);
        }
        else card.Child = row;
        AutomationProperties.SetName(card, "Now playing: " + info.Title);
    }

    /// <summary>A newly read position (read at <paramref name="readAt"/>): shown, then moved on locally each second.</summary>
    void UpdateSeek(NowPlaying.Timeline? t, DateTime readAt)
    {
        if (_mediaSeek is null || t is null) return;
        _timeline = t;
        _timelineAt = readAt;
        ShowSeek(CenterLivePolicy.Extrapolate(t.Position, t.Duration, readAt, DateTime.UtcNow, _mediaPlaying), t.Duration);
        ArmSeekTick();
    }

    void ShowSeek(TimeSpan position, TimeSpan duration)
    {
        if (_mediaSeek is null) return;
        if (_mediaTime is not null) _mediaTime.Text = Clock(position) + " / " + Clock(duration);
        if (_mediaSeek.IsMouseCaptured || _mediaSeek.AreAnyTouchesCaptured || (DateTime.UtcNow - _seekedAt).TotalSeconds < 2) return;
        _mediaSeek.Value = position.TotalSeconds;
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}

/// <summary>Arctolite Center's tile layout (center.json in the data folder).</summary>
internal static class CenterStore
{
    static readonly JsonStore<CenterLayout> Store = new(Path.Combine(Storage.DataDir, "center.json"));
    static bool _exists;

    public static CenterLayout Load()
    {
        try
        {
            if (!File.Exists(Store.Path)) return CenterTiles.Default();
            _exists = true;
            var saved = Store.Load().Value;
            var layout = CenterLayoutLogic.Repair(saved);
            // A one-time change (3.15: the retired Ask AI tile went) is saved at once, so it never runs again.
            if (saved is not null && saved.Version < CenterLayout.CurrentVersion) Save(layout);
            return layout;
        }
        catch (Exception ex) { Log.Warn("Center tiles: " + ex.Message); return CenterTiles.Default(); }
    }

    public static void Save(CenterLayout layout)
    {
        try { Store.Save(layout); _exists = true; }
        catch (Exception ex) { Log.Warn("Center tiles save: " + ex.Message); }
    }

    public static bool Customised => _exists;
}
