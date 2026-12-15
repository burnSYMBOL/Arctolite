using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Center;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;
using Windows.Devices.Radios;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Center's sheets: what a tile opens in the panel itself (Wi-Fi networks, Bluetooth devices, sound
/// output, the volume mixer and Arctolite AI). A back button returns to the tiles.
/// </summary>
public sealed partial class GlassCenterWindow
{
    void BuildSheet(string sheet)
    {
        switch (sheet)
        {
            case "wifi": WifiSheet(); break;
            case "bluetooth": BluetoothSheet(); break;
            case "output": OutputSheet(); break;
            case "mixer": MixerSheet(); break;
            case "ai": AISheet(); break;
            case "share": ShareSheet(); break;
            default: _sheet = null; _body.Children.Add(TileGrid()); break;
        }
    }

    /// <summary>The sheet's title row: back to the tiles, the title, and optional controls on the right.</summary>
    void SheetHeader(string title, params UIElement[] right)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var back = new GlassButton(Glyph.Back, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 10, 0) };
        AutomationProperties.SetName(back, "Back");
        back.Click += () => ShowSheet(null);
        DockPanel.SetDock(back, Dock.Left);
        row.Children.Add(back);
        var rs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var r in right) rs.Children.Add(r);
        DockPanel.SetDock(rs, Dock.Right);
        row.Children.Add(rs);
        var t = Fit(title, _metrics.Scale(18), 13, Theme.Text, FontWeights.SemiBold);
        row.Children.Add(t);
        _body.Children.Add(row);
    }

    static GlassButton ListRow(string glyph, string title, string? detail, bool selected, Action? tap, UIElement? right = null)
    {
        var b = new GlassButton(null, null) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 52, Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(10, 4, 8, 4), CornerRadius = new CornerRadius(14) };
        var row = new DockPanel();
        var icon = Ui.Icon(selected ? Glyph.Check : glyph, 18, selected ? Theme.AccentInk : Theme.Text);
        icon.Width = 28;
        icon.Margin = new Thickness(0, 0, 10, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (right is not null) { DockPanel.SetDock(right, Dock.Right); row.Children.Add(right); }
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = Ui.Text(title, 14, Theme.Text, selected ? FontWeights.SemiBold : FontWeights.Normal);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        sp.Children.Add(t);
        if (!string.IsNullOrEmpty(detail)) { var d = Ui.Text(detail, 11, Theme.SubText); d.TextTrimming = TextTrimming.CharacterEllipsis; sp.Children.Add(d); }
        row.Children.Add(sp);
        b.Child = row;
        AutomationProperties.SetName(b, title + (string.IsNullOrEmpty(detail) ? "" : ", " + detail));
        if (tap is not null) b.Click += tap; else b.IsHitTestVisible = right is not null;
        return b;
    }

    /// <summary>A list that scrolls: up to <paramref name="maxHeight"/>, less on a short screen (the panel scrolls too).</summary>
    ScrollViewer Scroller(UIElement content, double maxHeight) => new()
    {
        Content = content, MaxHeight = CenterPanelLayout.ListMaxHeight(maxHeight, _metrics.MaxHeight), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
    };

    GlassButton LinkButton(string glyph, string text, string uri)
    {
        var b = new GlassButton(glyph, text, glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 44, Margin = new Thickness(0, 4, 0, 0) };
        b.Click += () => CloseAndOpen(uri);
        return b;
    }

    /// <summary>A Wi-Fi / Bluetooth on-off switch for a sheet's header.</summary>
    FrameworkElement RadioSwitch(RadioKind kind, Action changed)
    {
        var sw = new ToggleSwitch(false) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(sw, kind == RadioKind.WiFi ? "Wi-Fi" : "Bluetooth");
        _ = Init();
        async Task Init() { sw.IsOn = await RadioToggles.GetAsync(kind) == true; }
        sw.Toggled += async on =>
        {
            if (!await RadioToggles.SetAsync(kind, on)) { CloseAndOpen(kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth"); return; }
            await Task.Delay(kind == RadioKind.WiFi ? 1500 : 800);
            if (IsVisible) changed();
        };
        return sw;
    }

    // ───────── Wi-Fi ─────────

    void WifiSheet()
    {
        var list = new StackPanel();
        var status = Ui.Text("Looking for networks…", 12, Theme.SubText, wrap: true);
        status.Margin = new Thickness(4, 0, 0, 6);
        var rescan = new GlassButton(Glyph.Refresh, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(rescan, "Scan again");
        SheetHeader("Wi-Fi", rescan, RadioSwitch(RadioKind.WiFi, () => _ = Fill(true)));
        _body.Children.Add(status);
        _body.Children.Add(Scroller(list, 360));
        _body.Children.Add(LinkButton(Glyph.Network, "More in Windows' network list", "ms-availablenetworks:"));
        _body.Children.Add(LinkButton(Glyph.Settings, "Wi-Fi settings", "ms-settings:network-wifi"));
        rescan.Click += () => _ = Fill(true);
        _ = Initial();
        async Task Initial() { await Fill(false); if (_sheet == "wifi" && IsVisible) await Fill(true); }

        async Task Fill(bool scan)
        {
            status.Text = scan ? "Scanning…" : "Looking for networks…";
            var nets = await CenterWifi.ScanAsync(scan);
            if (_sheet != "wifi" || !IsVisible) return;
            list.Children.Clear();
            if (nets is null)
            {
                status.Text = "Windows didn't let Arctolite look for networks (Wi-Fi is off, or location access is off for desktop apps in Settings › Privacy & security › Location). Use Windows' list instead.";
                return;
            }
            status.Text = nets.Count == 0 ? "No networks found." : "";
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var n in nets)
            {
                var net = n;
                string detail = net.Connected ? "Connected" : (net.Secured ? "Secured" : "Open") + (net.Known ? " · saved" : "");
                UIElement? right = null;
                if (net.Connected)
                {
                    var dc = new GlassButton(null, "Disconnect", glyphSize: 12) { MinHeight = 36 };
                    dc.Click += async () => { await CenterWifi.DisconnectAsync(); await Task.Delay(800); await Fill(false); _ = RefreshLive(); };
                    right = dc;
                }
                list.Children.Add(ListRow(SignalGlyph(Math.Clamp(net.Bars, 0, 4)), net.Ssid, detail, net.Connected, net.Connected ? null : () => _ = Join(net), right));
            }
        }

        async Task Join(WifiNetwork net)
        {
            status.Visibility = Visibility.Visible;
            status.Text = $"Connecting to {net.Ssid}…";
            var r = await CenterWifi.ConnectAsync(net.Ssid);
            if (!IsVisible) return;
            switch (r)
            {
                case WifiJoin.Connected: await Fill(false); _ = RefreshLive(); break;
                // A secured network without a saved key: Windows' own list asks for it.
                case WifiJoin.NeedsKey: CloseAndOpen("ms-availablenetworks:"); break;
                case WifiJoin.NotAllowed: CloseAndOpen("ms-settings:network-wifi"); break;
                default: status.Text = $"Couldn't connect to {net.Ssid}."; break;
            }
        }
    }

    // ───────── Bluetooth ─────────

    void BluetoothSheet()
    {
        var list = new StackPanel();
        var status = Ui.Text("Finding your devices…", 12, Theme.SubText, wrap: true);
        status.Margin = new Thickness(4, 0, 0, 6);
        SheetHeader("Bluetooth", RadioSwitch(RadioKind.Bluetooth, () => _ = Fill()));
        _body.Children.Add(status);
        _body.Children.Add(Scroller(list, 340));
        var note = Ui.Text("Windows connects and disconnects devices in Settings; tap a device to go there.", 11, Theme.SubText, wrap: true);
        note.Margin = new Thickness(4, 6, 4, 0);
        _body.Children.Add(note);
        _body.Children.Add(LinkButton(Glyph.Add, "Add a device", "ms-settings:bluetooth"));
        _ = Fill();

        async Task Fill()
        {
            var devices = await CenterBluetooth.PairedAsync();
            if (_sheet != "bluetooth" || !IsVisible) return;
            _btConnected = devices.Count(d => d.Connected);
            var outputs = await Task.Run(AudioOutputs.List);
            list.Children.Clear();
            status.Text = devices.Count == 0 ? "No paired devices." : "";
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var d in devices)
            {
                // A connected audio device can become the sound output right here.
                var output = d.Connected ? outputs.FirstOrDefault(o => o.Kind == AudioOutputKind.Bluetooth && o.Name.Contains(d.Name, StringComparison.OrdinalIgnoreCase)) : null;
                UIElement? right = null;
                if (output is { IsDefault: false })
                {
                    var use = new GlassButton(Glyph.Volume, "Use for sound", glyphSize: 12) { MinHeight = 36 };
                    var id = output.Id;
                    use.Click += () => { if (!AudioOutputs.SetDefault(id)) CloseAndOpen("ms-settings:sound"); else _ = Fill(); };
                    right = use;
                }
                string detail = (d.Connected ? "Connected" : "Not connected") + (output is { IsDefault: true } ? " · playing sound" : "");
                list.Children.Add(ListRow(CenterBluetooth.Glyph(d), d.Name, detail, false, () => CloseAndOpen("ms-settings:bluetooth"), right));
            }
        }
    }

    // ───────── sound output ─────────

    void OutputSheet()
    {
        SheetHeader("Sound output");
        var list = new StackPanel();
        _body.Children.Add(Scroller(list, 360));
        _body.Children.Add(LinkButton(Glyph.Bluetooth, "Connect a Bluetooth device…", "ms-settings:bluetooth"));
        _body.Children.Add(LinkButton(Glyph.Settings, "Sound settings", "ms-settings:sound"));
        // The last known list at once; the read (on the audio worker) and device events fill it again.
        void Fill()
        {
            var all = s_outputs;
            if (all is null || _sheet != "output") return;
            list.Children.Clear();
            if (all.Count == 0) list.Children.Add(Ui.Text("No sound outputs.", 13, Theme.SubText));
            foreach (var d in all)
            {
                var id = d.Id;
                list.Children.Add(ListRow(OutputGlyph(d.Kind), d.Name, d.IsDefault ? "Playing sound" : null, d.IsDefault, d.IsDefault ? null : () =>
                {
                    if (!AudioOutputs.SetDefault(id)) { CloseAndOpen("ms-settings:sound"); return; }
                    _ = Apply(CenterSources.Output); // the default-device event follows too
                }));
            }
            _paint.PaintTree(list);
        }
        _outputSheetFill = Fill;
        Fill();
    }

    // ───────── volume mixer ─────────

    readonly DispatcherTimer _mixerTick = new() { Interval = TimeSpan.FromSeconds(1) };
    StackPanel? _mixerHost;
    int _mixerLimit;
    string? _mixerSignature;
    readonly Dictionary<string, MixerRowUi> _mixerRows = new();
    GlassSlider? _masterSlider;
    GlassButton? _masterMute;
    DateTime _masterChangedAt;
    static readonly Dictionary<string, ImageSource?> AppIcons = new(StringComparer.OrdinalIgnoreCase);

    sealed class MixerRowUi
    {
        public MixerApp App = null!;
        public GlassSlider Slider = null!;
        public GlassButton Mute = null!;
        public TextBlock Percent = null!;
        public DateTime ChangedAt;
        public float? Pending;
        public bool Sending;
    }

    FrameworkElement MixerTile(CenterTileSize size)
    {
        if (size != CenterTileSize.Wide)
            return DetailCard("", "Volume mixer", "Each app's volume", () => ShowSheet("mixer"));
        var box = new StackPanel { Margin = new Thickness(4) };
        var head = new DockPanel();
        var all = new GlassButton(Glyph.ChevronRight, "All apps", glyphSize: 11) { Height = _metrics.ButtonSize, MinHeight = 0 };
        all.Click += () => ShowSheet("mixer");
        DockPanel.SetDock(all, Dock.Right);
        head.Children.Add(all);
        head.Children.Add(SectionLabel("Volume mixer"));
        box.Children.Add(head);
        if (!_editing) StartMixer(box, limit: 3);
        return box;
    }

    void MixerSheet()
    {
        SheetHeader("Volume mixer");
        var master = new StackPanel();
        var v = s_volume; // last known; the volume event / read moves it
        master.Children.Add(SliderRow(Glyph.Volume, "Master volume", (v?.Level ?? 0) * 100, x =>
        {
            _masterChangedAt = DateTime.UtcNow;
            _ = AudioSessions.SetMasterAsync((float)(x / 100));
        }, out var ms, out var mm));
        _masterSlider = ms;
        _masterMute = mm;
        mm.GlyphText = v is null || v.Value.Muted ? Glyph.Mute : Glyph.Volume;
        mm.Click += async () =>
        {
            var now = await AudioSessions.ReadMasterAsync();
            if (now is null) return;
            await AudioSessions.SetMasterMuteAsync(!now.Item2);
            mm.GlyphText = !now.Item2 ? Glyph.Mute : Glyph.Volume;
        };
        _body.Children.Add(master);
        var host = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        _body.Children.Add(Scroller(host, 380));
        _body.Children.Add(LinkButton(Glyph.Settings, "Volume mixer in Settings", "ms-settings:apps-volume"));
        StartMixer(host, limit: int.MaxValue);
    }

    void StartMixer(StackPanel host, int limit)
    {
        _mixerHost = host;
        _mixerLimit = limit;
        _mixerSignature = null;
        _mixerRows.Clear();
        host.Children.Add(Ui.Text("Looking for apps playing sound…", 12, Theme.SubText));
        // 3.17: session events (an app starts or stops playing, a volume changes elsewhere) refresh it, not a timer.
        UpdateMixerFallback();
        _ = Apply(CenterSources.Mixer);
    }

    /// <summary>On audio session changes while the mixer shows: new and gone apps rebuild the list, volumes just move the sliders.</summary>
    async Task RefreshMixer()
    {
        var host = _mixerHost;
        if (host is null || !Live) { _mixerTick.Stop(); return; }
        var apps = await AudioSessions.ReadAsync();
        if (host != _mixerHost || !Live) return;
        UpdateMixerFallback(readFailed: apps is null);
        if (apps is null)
        {
            if (_mixerSignature != "!") { host.Children.Clear(); host.Children.Add(Ui.Text("Windows didn't answer. Trying again…", 12, Theme.SubText)); _mixerSignature = "!"; _mixerRows.Clear(); }
            return;
        }
        var shown = apps.Take(_mixerLimit).ToList();
        var sig = MixerLogic.Signature(shown);
        if (sig != _mixerSignature)
        {
            _mixerSignature = sig;
            host.Children.Clear();
            _mixerRows.Clear();
            if (shown.Count == 0) host.Children.Add(Ui.Text("No apps are playing sound.", 12, Theme.SubText));
            foreach (var a in shown) host.Children.Add(MixerRow(a));
            _paint.PaintTree(host);
        }
        else
        {
            foreach (var a in shown)
            {
                if (!_mixerRows.TryGetValue(a.Key, out var r)) continue;
                r.App = a;
                bool busy = r.Slider.IsMouseCaptured || r.Slider.AreAnyTouchesCaptured || r.Sending || (DateTime.UtcNow - r.ChangedAt).TotalSeconds < 1.5;
                if (!busy) { r.Slider.Value = a.Volume * 100; r.Percent.Text = a.Muted ? "Muted" : MixerLogic.Percent(a.Volume) + "%"; }
                r.Mute.GlyphText = a.Muted ? Glyph.Mute : Glyph.Volume;
            }
        }
        // The master row follows the endpoint volume notification (ApplyVolume), not this read.
    }

    FrameworkElement MixerRow(MixerApp a)
    {
        var ui = new MixerRowUi { App = a };
        var g = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRowSpan(icon, 2);
        if (a.IsSystemSounds || a.ExePath is null) icon.Child = Ui.Icon(a.IsSystemSounds ? "" : "", 18);
        else LoadIcon(a.ExePath, icon);
        g.Children.Add(icon);
        var name = Ui.Text(a.Name, 13, Theme.Text, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        ui.Percent = Ui.Text(a.Muted ? "Muted" : MixerLogic.Percent(a.Volume) + "%", 11, Theme.SubText);
        ui.Percent.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(ui.Percent, 1);
        g.Children.Add(ui.Percent);
        ui.Slider = new GlassSlider(0, 100, a.Volume * 100, 1);
        AutomationProperties.SetName(ui.Slider, a.Name + " volume");
        Grid.SetColumn(ui.Slider, 1);
        Grid.SetRow(ui.Slider, 1);
        g.Children.Add(ui.Slider);
        ui.Mute = new GlassButton(a.Muted ? Glyph.Mute : Glyph.Volume, null, circle: true, glyphSize: 14) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(ui.Mute, "Mute " + a.Name);
        Grid.SetColumn(ui.Mute, 2);
        Grid.SetRowSpan(ui.Mute, 2);
        g.Children.Add(ui.Mute);

        ui.Slider.ValueChanged += x =>
        {
            ui.ChangedAt = DateTime.UtcNow;
            ui.Percent.Text = MixerLogic.Percent((float)(x / 100)) + "%";
            ui.Pending = (float)(x / 100);
            _ = SendVolume(ui);
        };
        ui.Mute.Click += async () =>
        {
            bool mute = !ui.App.Muted;
            ui.ChangedAt = DateTime.UtcNow;
            await AudioSessions.SetMuteAsync(ui.App.SessionIds, mute);
            ui.App = ui.App with { Muted = mute };
            ui.Mute.GlyphText = mute ? Glyph.Mute : Glyph.Volume;
            ui.Percent.Text = mute ? "Muted" : MixerLogic.Percent((float)(ui.Slider.Value / 100)) + "%";
        };
        _mixerRows[a.Key] = ui;
        return g;
    }

    /// <summary>Sends the latest slider value; values that came in while one was on its way are merged into one.</summary>
    static async Task SendVolume(MixerRowUi ui)
    {
        if (ui.Sending) return;
        ui.Sending = true;
        try
        {
            while (ui.Pending is { } level)
            {
                ui.Pending = null;
                if (await AudioSessions.SetVolumeAsync(ui.App.SessionIds, level) is null) break; // timed out
            }
        }
        finally { ui.Sending = false; }
    }

    void LoadIcon(string exe, Border into)
    {
        if (AppIcons.TryGetValue(exe, out var cached))
        {
            into.Child = cached is null ? Ui.Icon("", 18) : AppIconImage(cached);
            return;
        }
        into.Child = Ui.Icon("", 18);
        Task.Run(() => { try { return IconService.LoadAny(exe); } catch { return null; } }).ContinueWith(t =>
        {
            AppIcons[exe] = t.Result;
            if (t.Result is not null) into.Child = AppIconImage(t.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>An app's icon in a mixer row: static, so it's rendered once (BitmapCache) rather than every frame.</summary>
    Image AppIconImage(ImageSource source)
    {
        var img = new Image { Source = source, Width = 28, Height = 28 };
        CacheStatic(img, 28, 28);
        return img;
    }

    // ───────── Arctolite AI ─────────

    readonly CenterAsk _ask = new();
    IDictation? _dictation;
    CancellationTokenSource? _speechDownload;
    TextBlock? _aiAnswer, _aiStatus;
    StackPanel? _aiChat, _aiActions;
    bool _askHooked;
    /// <summary>The small AI tile's microphone: start listening as soon as the AI sheet is open.</summary>
    bool _dictateOnOpen;

    void HookAsk()
    {
        if (_askHooked) return;
        _askHooked = true;
        _ask.Progress += (status, text) =>
        {
            if (_aiStatus is not null) { _aiStatus.Text = status ?? ""; _aiStatus.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible; }
            if (_aiAnswer is not null) { _aiAnswer.Text = text; _aiAnswer.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
            if (_aiChat is not null) FillChat(_aiChat);
        };
        _ask.Finished += () =>
        {
            if (_aiStatus is not null) _aiStatus.Visibility = Visibility.Collapsed;
            if (_aiActions is not null) _aiActions.Visibility = Visibility.Visible;
            if (_aiChat is not null) FillChat(_aiChat);
        };
    }

    FrameworkElement AITile(CenterTileSize size)
    {
        HookAsk();
        if (size != CenterTileSize.Wide)
        {
            var g = new Grid();
            var card = DetailCard("\uE99A", "Ask AI", CenterAsk.Locked ? "Locked" : "Type or speak", () => ShowSheet("ai"));
            g.Children.Add(card);
            if (CenterAsk.Locked) return g;
            card.Padding = new Thickness(12, 4, _metrics.ButtonSize + 22, 4); // room for the microphone
            double ms = _metrics.ButtonSize;
            var mic = new GlassButton(Glyph.Mic, null, circle: true, glyphSize: 14)
            {
                Width = ms, Height = ms, MinWidth = ms, MinHeight = ms, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            };
            AutomationProperties.SetName(mic, "Ask by speaking");
            mic.ToolTip = "Ask by speaking";
            mic.Click += () => { _dictateOnOpen = true; ShowSheet("ai"); };
            g.Children.Add(mic);
            return g;
        }
        var box = new StackPanel { Margin = new Thickness(4) };
        if (CenterAsk.Locked)
        {
            box.Children.Add(DetailCard("\uE99A", "Arctolite AI is locked", "Tap to unlock it in Arctolite AI", () => { Close(animate: false); AIApp.Open(null); }));
            return box;
        }
        box.Children.Add(AskRow(sheet: false));
        _aiStatus = Ui.Text("", 12, Theme.SubText);
        _aiStatus.Margin = new Thickness(4, 6, 0, 0);
        _aiStatus.Visibility = Visibility.Collapsed;
        box.Children.Add(_aiStatus);
        var last = _ask.Turns.LastOrDefault(t => !t.Mine).Text ?? "";
        _aiAnswer = Ui.Text(last, 13, Theme.Text, wrap: true);
        _aiAnswer.Visibility = last.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var scroll = Scroller(_aiAnswer, 170);
        scroll.MaxHeight = _metrics.AnswerHeight; // three lines in the panel; Chat shows it all
        scroll.Margin = new Thickness(4, 6, 4, 0);
        box.Children.Add(scroll);
        _aiActions = AIActions();
        _aiActions.Visibility = _ask.Turns.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        box.Children.Add(_aiActions);
        return box;
    }

    StackPanel AIActions()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        if (_sheet != "ai")
        {
            var chat = new GlassButton("", "Chat", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 0) };
            chat.Click += () => ShowSheet("ai");
            row.Children.Add(chat);
        }
        else
        {
            var fresh = new GlassButton(Glyph.Add, "New chat", glyphSize: 13) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 0) };
            fresh.Click += () => { _ask.NewChat(); Rebuild(); };
            row.Children.Add(fresh);
        }
        var open = new GlassButton(Glyph.NewWindow, "Open in AI", glyphSize: 13) { MinHeight = 40 };
        open.Click += () => { Close(animate: false); _ask.OpenInAI(null); };
        row.Children.Add(open);
        return row;
    }

    /// <summary>The question box with the microphone and send (stop while answering) buttons.</summary>
    FrameworkElement AskRow(bool sheet)
    {
        var row = new DockPanel();
        var box = new GlassTextBox(_ask.Turns.Count > 0 ? "Ask a follow-up" : "Ask Arctolite AI");
        var send = new GlassButton(_ask.Busy ? "" : "", null, circle: true, accent: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(send, "Send");
        var mic = new GlassButton(Glyph.Mic, null, circle: true, glyphSize: 15) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(mic, "Speak your question");
        mic.ToolTip = "Speak your question";
        DockPanel.SetDock(send, Dock.Right);
        DockPanel.SetDock(mic, Dock.Right);
        row.Children.Add(send);
        row.Children.Add(mic);
        row.Children.Add(box);

        void Ask(string q)
        {
            q = q.Trim();
            if (q.Length == 0) return;
            box.Text = "";
            if (_aiActions is not null) _aiActions.Visibility = Visibility.Collapsed;
            send.GlyphText = "";
            AutomationProperties.SetName(send, "Stop");
            _ = Run();
            async Task Run()
            {
                await _ask.AskAsync(q);
                send.GlyphText = "";
                AutomationProperties.SetName(send, "Send");
            }
        }
        send.Click += () => { if (_ask.Busy) _ask.Stop(); else Ask(box.Text); };
        box.Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Ask(box.Text); } };
        mic.Click += () => _ = Dictate(box, mic, Ask);
        if (sheet && _dictateOnOpen) { _dictateOnOpen = false; Dispatcher.BeginInvoke(() => _ = Dictate(box, mic, Ask), DispatcherPriority.Loaded); }
        else if (sheet) Dispatcher.BeginInvoke(() => box.Box.Focus(), DispatcherPriority.Input);
        return row;
    }

    /// <summary>Tap the microphone, speak, and the question is sent when you stop (tap again to stop early).</summary>
    async Task Dictate(GlassTextBox box, GlassButton mic, Action<string> ask)
    {
        if (_dictation is not null) { _dictation.Stop(); return; }
        if (_speechDownload is not null) { _speechDownload.Cancel(); return; } // tapped again while downloading: stop it
        void Status(string text) { if (_aiStatus is not null) { _aiStatus.Text = text; _aiStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } }
        var plan = AskSpeech.Plan(CenterExtrasStore.S.Island.UseWindowsSpeech, tapped: true);
        if (plan == Arctolite.Core.Apps.Center.IslandSpeechPlan.MicrophoneOff) { Status(Arctolite.Core.Settings.MicrophoneGate.OffDetail); return; }
        if (plan == Arctolite.Core.Apps.Center.IslandSpeechPlan.Download)
        {
            // The one-time offline speech download happens right here (tap the microphone again to stop it).
            var cts = _speechDownload = new CancellationTokenSource();
            mic.SetAccent(true);
            try { await AskSpeech.DownloadAsync(Status, cts.Token); Status(""); }
            catch (OperationCanceledException) { Status("Download stopped."); return; }
            catch (Exception ex) { Log.Warn("Center speech download: " + ex.Message); Status("The download didn't work: " + ex.Message); return; }
            finally { if (_speechDownload == cts) _speechDownload = null; cts.Dispose(); mic.SetAccent(false); }
            if (!IsVisible) return;
            plan = AskSpeech.Plan(CenterExtrasStore.S.Island.UseWindowsSpeech, tapped: true);
        }
        IDictation d = AskSpeech.Make(plan);
        _dictation = d;
        mic.SetAccent(true);
        string prefix = box.Text.Length > 0 && !char.IsWhiteSpace(box.Text[^1]) ? box.Text + " " : box.Text;
        d.Partial += p => Dispatcher.BeginInvoke(() => { if (_dictation == d) box.Text = prefix + p; });
        d.Level += level => Dispatcher.BeginInvoke(() => { if (_dictation == d) mic.Opacity = 0.6 + 0.4 * level; });
        string text = "";
        try { text = await d.ListenAsync(CancellationToken.None); }
        catch (Exception ex) { Log.Warn("Center dictation: " + ex.Message); if (_aiStatus is not null) { _aiStatus.Text = ex.Message; _aiStatus.Visibility = Visibility.Visible; } }
        finally
        {
            if (_dictation == d) _dictation = null;
            mic.SetAccent(false);
            mic.Opacity = 1;
        }
        if (!IsVisible) return;
        var q = (prefix + text).Trim();
        box.Text = q;
        if (text.Trim().Length > 0) ask(q);
    }

    void AISheet()
    {
        HookAsk();
        SheetHeader("Ask Arctolite AI");
        if (CenterAsk.Locked)
        {
            _body.Children.Add(DetailCard("\uE99A", "Arctolite AI is locked", "Tap to unlock it in Arctolite AI", () => { Close(animate: false); AIApp.Open(null); }));
            return;
        }
        _aiChat = new StackPanel();
        var scroll = Scroller(_aiChat, 380);
        _body.Children.Add(scroll);
        FillChat(_aiChat);
        _aiStatus = Ui.Text("", 12, Theme.SubText);
        _aiStatus.Margin = new Thickness(4, 4, 0, 4);
        _aiStatus.Visibility = Visibility.Collapsed;
        _body.Children.Add(_aiStatus);
        _body.Children.Add(AskRow(sheet: true));
        _aiActions = AIActions();
        _body.Children.Add(_aiActions);
    }

    /// <summary>The chat so far as bubbles (questions on the right in the accent colour, answers on the left).</summary>
    void FillChat(StackPanel chat)
    {
        chat.Children.Clear();
        if (_ask.Turns.Count == 0)
        {
            chat.Children.Add(Ui.Text("Ask anything. Answers are short; follow-ups keep the context. The whole chat is in Arctolite AI too.", 13, Theme.SubText, wrap: true));
            return;
        }
        foreach (var (mine, text) in _ask.Turns)
        {
            var bubble = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(mine ? 40 : 0, 0, mine ? 0 : 40, 6),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = mine ? Theme.AccentBrush : Theme.Hover,
            };
            var t = Ui.Text(text.Length == 0 ? "…" : text, 13, mine ? Theme.OnAccent : Theme.Text, wrap: true);
            bubble.Child = t;
            chat.Children.Add(bubble);
        }
        if (chat.Parent is ScrollViewer sv) sv.ScrollToEnd();
    }
}
