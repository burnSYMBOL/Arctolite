using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>The glass search pill: text box, clear, touch-keyboard and voice buttons.</summary>
public sealed class SearchBox : GlassPanel
{
    public TextBox Box { get; }
    readonly TextBlock _placeholder;
    readonly GlassButton _clear, _keyboard, _mic;

    public event Action<string>? QueryChanged;
    /// <summary>The × was pressed with nothing typed: leave search.</summary>
    public event Action? CloseRequested;
    /// <summary>The search box was tapped or clicked (the only thing that opens search, besides typing).</summary>
    public event Action? Tapped;
    bool _searchOpen;

    /// <summary>While search is open, the × stays visible so there's always a way back to the icons.</summary>
    public bool SearchOpen
    {
        get => _searchOpen;
        set { _searchOpen = value; _clear.Visibility = value || Box.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
    }
    public event Action? KeyboardRequested;
    public event Action? VoiceRequested;

    public SearchBox()
    {
        Background = Theme.HomeSurface;
        BorderBrush = Theme.GlassStroke;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(26);
        MinHeight = Math.Max(52, Theme.MinTarget);
        Padding = new Thickness(16, 2, 6, 2);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(Glyph.Search, 17, Theme.SubText);
        icon.Margin = new Thickness(0, 0, 10, 0);
        g.Children.Add(icon);
        Box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.Text, CaretBrush = Theme.Text,
            FontFamily = Theme.UiFont, FontSize = Theme.Fs(17), VerticalContentAlignment = VerticalAlignment.Center, SelectionBrush = Theme.AccentInk,
            MaxLength = 120,
        };
        AutomationProperties.SetName(Box, "Search apps");
        _placeholder = Ui.Text("Search", 17, Theme.SubText);
        _placeholder.IsHitTestVisible = false;
        _placeholder.Margin = new Thickness(2, 0, 0, 0);
        Grid.SetColumn(Box, 1); Grid.SetColumn(_placeholder, 1);
        g.Children.Add(_placeholder);
        g.Children.Add(Box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        _clear = Small(Glyph.Close, "Clear search");
        _keyboard = Small(Glyph.Keyboard, "Touch keyboard");
        _mic = Small(Glyph.Mic, "Voice search");
        _clear.Click += () =>
        {
            if (Box.Text.Length == 0) { CloseRequested?.Invoke(); return; }
            Box.Clear();
            Box.Focus();
        };
        Box.PreviewMouseLeftButtonDown += (_, _) => Tapped?.Invoke();
        Box.PreviewTouchDown += (_, _) => Tapped?.Invoke();
        _keyboard.Click += () => { Box.Focus(); KeyboardRequested?.Invoke(); };
        _mic.Click += () => VoiceRequested?.Invoke();
        buttons.Children.Add(_clear); buttons.Children.Add(_mic); buttons.Children.Add(_keyboard);
        Grid.SetColumn(buttons, 2);
        g.Children.Add(buttons);
        Child = g;
        _clear.Visibility = Visibility.Collapsed;
        Box.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _clear.Visibility = Box.Text.Length == 0 && !_searchOpen ? Visibility.Collapsed : Visibility.Visible;
            QueryChanged?.Invoke(Box.Text);
        };
        Box.GotKeyboardFocus += (_, _) => BorderBrush = Theme.AccentBrush;
        Box.LostKeyboardFocus += (_, _) => BorderBrush = Theme.GlassStroke;
    }

    static GlassButton Small(string glyph, string name)
    {
        var b = new GlassButton(glyph, null, glyphSize: 15, circle: true) { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(2, 0, 0, 0) };
        AutomationProperties.SetName(b, name);
        return b;
    }

    public void Configure(SearchSettings s)
    {
        _keyboard.Visibility = s.TouchKeyboardButton ? Visibility.Visible : Visibility.Collapsed;
        _mic.Visibility = s.VoiceSearch ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Query { get => Box.Text; set => Box.Text = value; }
}

/// <summary>
/// Clock, shortcuts, search, status and buttons, in two groups (left and right). Every item can be removed or dragged
/// to another place or the other group in edit mode, like the iPhone's Home Screen.
/// </summary>
public sealed class TopBar : Grid
{
    /// <summary>One item in the top bar: the control, a jiggle, a minus badge and a shield that takes drags in edit mode.</summary>
    sealed class Slot : Grid
    {
        public readonly string Key;
        public readonly FrameworkElement Content;
        public readonly Border Shield = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.SizeAll };
        public readonly GlassPanel Badge;
        public readonly RotateTransform Rot = new();
        public bool Wanted = true;
        public Slot(string key, FrameworkElement content, Action<string> remove)
        {
            Key = key;
            Content = content;
            content.Margin = new Thickness(0);
            VerticalAlignment = VerticalAlignment.Center;
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = Rot;
            Margin = key == TopBarKeys.Clock ? new Thickness(0, 0, 24, 0) : new Thickness(0, 0, 8, 0);
            Children.Add(content);
            Children.Add(Shield);
            Badge = EditMode.MinusBadge(TopBar.Name(key), () => remove(key), 24);
            Children.Add(Badge);
            AutomationProperties.SetName(Shield, TopBar.Name(key) + ". Drag to move it.");
        }
    }

    /// <summary>The time and date (3.12: styled by <see cref="TopClockSettings"/>, see UI/HomeClock.cs).</summary>
    readonly TopClockFace _left = new();
    /// <summary>Across the whole bar: the clock when it's centred (see <see cref="PlaceClock"/>).</summary>
    readonly Grid _clockLayer = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    bool _clockCentred;
    readonly System.Windows.Threading.DispatcherTimer _clockHold = new() { Interval = TimeSpan.FromMilliseconds(550) };
    Point _clockHoldAt;
    readonly Border _searchSlot = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
    readonly GlassPanel _searchGhost;
    readonly Grid _searchHost = new();
    /// <summary>Across the whole bar: the search bar, centred over the app grid and as wide as it (see <see cref="SetSearchBand"/>).</summary>
    readonly Grid _searchLayer = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    double? _bandL, _bandR;
    bool _bandFill;
    readonly StackPanel _groupL = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _groupR = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    readonly Canvas _overlay = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Dictionary<string, Slot> _slots = new();
    readonly GlassButton _status;
    readonly TextBlock _wifi, _bt, _battery, _batteryText;
    readonly GlassButton _explorer, _volume, _brightness, _centerBtn, _windows, _add, _settings, _power, _close;
    /// <summary>3.15: minimise, just left of the X and in the same slot (it moves, shows and hides with it).</summary>
    readonly GlassButton _minimize;
    double _searchWanted = 520;
    double _lastFitWidth;
    bool _editing, _wiggle = true, _searchRevealed;
    AppSettings? _cfg;

    /// <summary>"Hidden until typing" search: shown while it's being used.</summary>
    public void SetSearchRevealed(bool on)
    {
        if (_searchRevealed == on) return;
        _searchRevealed = on;
        if (_cfg is not null) Configure(_cfg);
    }
    readonly System.Windows.Threading.DispatcherTimer _explorerHold = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly System.Windows.Threading.DispatcherTimer _editHold = new() { Interval = TimeSpan.FromMilliseconds(600) };
    Point _editHoldAt;

    // dragging an item in edit mode
    Slot? _drag;
    Point _dragDown, _dragGrab;
    bool _dragging;
    FrameworkElement? _ghost;
    readonly Border _marker = new() { Width = 4, Height = 44, CornerRadius = new CornerRadius(2), Background = Theme.AccentBrush, Visibility = Visibility.Collapsed };

    public event Action? AddClicked;
    public event Action? WindowsClicked;
    public event Action? ExplorerClicked;
    public event Action<FrameworkElement>? VolumeClicked;
    /// <summary>The Arctolite Center button, or scrolling over an empty part of the top bar.</summary>
    public event Action? CenterRequested;
    /// <summary>A scroll over the top bar (true = down).</summary>
    public event Action<bool>? CenterScrolled;
    long _lastWheel;
    public event Action<FrameworkElement>? BrightnessClicked;
    /// <summary>Mouse wheel / two-finger scroll over the volume or brightness button (delta in wheel units).</summary>
    public event Action<int>? VolumeWheel;
    public event Action<int>? BrightnessWheel;
    public FrameworkElement VolumeButton => _volume;
    public FrameworkElement BrightnessButton => _brightness;
    /// <summary>The interactive tutorial points at these.</summary>
    public FrameworkElement StatusButton => _status;
    public FrameworkElement AddButton => _add;
    public FrameworkElement SettingsButton => _settings;
    /// <summary>Right-click or touch-and-hold on the Explorer button: pick where it opens.</summary>
    public event Action<FrameworkElement>? ExplorerMenuRequested;
    public event Action? SettingsClicked;
    public event Action? PowerClicked;
    public event Action? CloseClicked;
    /// <summary>The minimise button left of the X: tuck the launcher away (to the taskbar when it keeps a button there).</summary>
    public event Action? MinimizeClicked;
    public event Action? StatusClicked;
    /// <summary>Edit mode: the minus badge on an item was tapped.</summary>
    public event Action<string>? ItemRemoved;
    /// <summary>Edit mode: an item was dragged to a new place (the new left and right groups, hidden items included).</summary>
    public event Action<List<string>, List<string>>? ItemsReordered;
    /// <summary>Touch and hold on an empty part of the top bar: start editing.</summary>
    public event Action? EditRequested;
    /// <summary>Right-click or touch and hold on the clock: its customise sheet.</summary>
    public event Action? ClockCustomizeRequested;

    public Border SearchSlot => _searchSlot;
    public FrameworkElement ExplorerButton => _explorer;
    public void SetExplorerDropHover(bool on) { _explorer.SetAccent(on); if (!on) _explorer.SetRest(Theme.HomeSurface); }

    public static string Name(string key) => key switch
    {
        TopBarKeys.Clock => "Time and date",
        TopBarKeys.Explorer => "Files (This PC)",
        TopBarKeys.Volume => "Volume",
        TopBarKeys.Brightness => "Brightness",
        TopBarKeys.Center => "Arctolite Center",
        TopBarKeys.Search => "Search bar",
        TopBarKeys.Status => "Arctolite Center (Wi-Fi, Bluetooth, battery)",
        TopBarKeys.Windows => "Open windows",
        TopBarKeys.Add => "Add widgets or apps",
        TopBarKeys.Settings => "Settings",
        TopBarKeys.Power => "Power",
        TopBarKeys.Close => "Minimise and close",
        _ => key,
    };

    public static string IconOf(string key) => key switch
    {
        TopBarKeys.Clock => "\uE823",
        TopBarKeys.Explorer => Glyph.FolderOpen,
        TopBarKeys.Volume => Glyph.Volume,
        TopBarKeys.Brightness => Glyph.Brightness,
        TopBarKeys.Center => Glyph.Center,
        TopBarKeys.Search => Glyph.Search,
        TopBarKeys.Status => Glyph.Wifi,
        TopBarKeys.Windows => Glyph.TaskView,
        TopBarKeys.Add => Glyph.Add,
        TopBarKeys.Settings => Glyph.Settings,
        TopBarKeys.Power => Glyph.Power,
        _ => Glyph.Close,
    };

    /// <summary>Whether an item is switched on (the same switches as in Settings).</summary>
    public static bool IsShown(AppSettings s, string key) => key switch
    {
        TopBarKeys.Clock => s.Layout.ShowClock || s.Layout.ShowDate,
        TopBarKeys.Explorer => s.Layout.ShowExplorerButton,
        TopBarKeys.Volume => s.Layout.ShowVolumeButton,
        TopBarKeys.Brightness => s.Layout.ShowBrightnessButton,
        // 3.12: no separate Center button — the Wi-Fi/Bluetooth/battery status button opens Arctolite Center.
        // (ShowCenterButton stays in saved settings; the gesture, edge handle and hotkey are unchanged.)
        TopBarKeys.Center => false,
        TopBarKeys.Search => s.Layout.SearchBar == BarPosition.Top,
        TopBarKeys.Status => s.Layout.ShowStatusIcons || s.Layout.ShowBattery,
        TopBarKeys.Windows => s.Layout.ShowWindowsButton,
        TopBarKeys.Add => s.General.ShowAddButton,
        TopBarKeys.Settings => s.General.ShowSettingsButton,
        TopBarKeys.Power => s.Layout.ShowPowerButton,
        TopBarKeys.Close => s.General.ShowCloseButton,
        _ => false,
    };

    public static void SetShown(AppSettings s, string key, bool on)
    {
        switch (key)
        {
            case TopBarKeys.Clock: s.Layout.ShowClock = s.Layout.ShowDate = on; break;
            case TopBarKeys.Explorer: s.Layout.ShowExplorerButton = on; break;
            case TopBarKeys.Volume: s.Layout.ShowVolumeButton = on; break;
            case TopBarKeys.Brightness: s.Layout.ShowBrightnessButton = on; break;
            case TopBarKeys.Center: s.Layout.ShowCenterButton = on; if (on) s.Gestures.GlassCenter = true; break;
            case TopBarKeys.Search: s.Layout.SearchBar = on ? BarPosition.Top : BarPosition.Hidden; break;
            case TopBarKeys.Status: s.Layout.ShowStatusIcons = s.Layout.ShowBattery = on; break;
            case TopBarKeys.Windows: s.Layout.ShowWindowsButton = on; break;
            case TopBarKeys.Add: s.General.ShowAddButton = on; break;
            case TopBarKeys.Settings: s.General.ShowSettingsButton = on; break;
            case TopBarKeys.Power: s.Layout.ShowPowerButton = on; break;
            case TopBarKeys.Close: s.General.ShowCloseButton = on; break;
        }
    }

    IEnumerable<Slot> VisibleSlots(StackPanel group) => group.Children.OfType<Slot>().Where(x => x.Visibility == Visibility.Visible);

    /// <summary>The search bar takes the room that's left between everything else (up to its set width).</summary>
    void FitSearch()
    {
        double others = 0;
        foreach (var sl in VisibleSlots(_groupL).Concat(VisibleSlots(_groupR)))
            if (sl.Key != TopBarKeys.Search) others += sl.ActualWidth + sl.Margin.Left + sl.Margin.Right;
        double room = ActualWidth - others - 24;
        double want = _editing ? Math.Min(_searchWanted, 220) : _searchWanted;
        _searchHost.Width = ActualWidth > 0 ? Math.Max(_editing ? 120 : 160, Math.Min(want, room)) : want;
    }

    public TopBar()
    {
        SizeChanged += (_, _) => FitSearch();
        // Re-fit whenever anything around the search changes width (the clock ticking to "10:00", a button appearing…).
        LayoutUpdated += (_, _) =>
        {
            if (ActualWidth <= 0) return;
            double key = ActualWidth * 7;
            foreach (var sl in VisibleSlots(_groupL).Concat(VisibleSlots(_groupR))) if (sl.Key != TopBarKeys.Search) key += sl.ActualWidth * 11 + sl.Key.Length;
            if (Math.Abs(_lastFitWidth - key) > 0.5) { _lastFitWidth = key; FitSearch(); }
            PlaceBand();
        };
        Margin = new Thickness(36, 22, 28, 0);
        // Left group | room | right group (never cut off).
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Background = Brushes.Transparent; // an empty part can be held to start editing

        // The clock: right-click or touch and hold opens its customise sheet (also in Settings › Layout › Home).
        _left.ToolTip = "Right-click or touch and hold to customise the clock";
        _left.MouseRightButtonUp += (_, e) => { if (_editing) return; e.Handled = true; ClockCustomizeRequested?.Invoke(); };
        _left.PreviewMouseLeftButtonDown += (_, e) => { _clockHold.Stop(); if (!_editing) { _clockHoldAt = e.GetPosition(this); _clockHold.Start(); } };
        _left.PreviewMouseMove += (_, e) => { if (_clockHold.IsEnabled && (e.GetPosition(this) - _clockHoldAt).Length > 10) _clockHold.Stop(); };
        _left.PreviewMouseLeftButtonUp += (_, _) => _clockHold.Stop();
        _left.MouseLeave += (_, _) => _clockHold.Stop();
        _clockHold.Tick += (_, _) => { _clockHold.Stop(); if (!_editing) ClockCustomizeRequested?.Invoke(); };
        HomeClockSheet.Changed += () => { if (_cfg is not null) Configure(_cfg); };

        var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
        _wifi = Ui.Icon(Glyph.Wifi, 16);
        _bt = Ui.Icon(Glyph.Bluetooth, 16);
        _battery = Ui.Icon(Glyph.BatteryLevel(100, false), 18);
        _batteryText = Ui.Text("", 14, Theme.Text);
        foreach (var e in new FrameworkElement[] { _wifi, _bt, _battery }) e.Margin = new Thickness(6, 0, 6, 0);
        _batteryText.Margin = new Thickness(0, 0, 4, 0);
        statusRow.Children.Add(_wifi); statusRow.Children.Add(_bt); statusRow.Children.Add(_battery); statusRow.Children.Add(_batteryText);
        _status = new GlassButton(null, null) { Padding = new Thickness(10, 0, 10, 0) };
        _status.Child = statusRow;
        AutomationProperties.SetName(_status, "Arctolite Center");
        _status.ToolTip = "Arctolite Center: Wi-Fi, Bluetooth, sound, brightness, media and notifications";
        _status.Click += () => StatusClicked?.Invoke();
        _explorer = new GlassButton(Glyph.FolderOpen, null, circle: true, glyphSize: 18); // just the icon
        _explorer.ToolTip = "Open File Explorer (touch and hold or right-click to change where)";
        _explorer.Click += () => ExplorerClicked?.Invoke();
        _explorer.MouseRightButtonUp += (_, e) => { e.Handled = true; if (!_editing) ExplorerMenuRequested?.Invoke(_explorer); };
        _explorer.PreviewMouseLeftButtonDown += (_, _) => { _explorerHold.Stop(); if (!_editing) _explorerHold.Start(); };
        _explorer.PreviewMouseLeftButtonUp += (_, _) => _explorerHold.Stop();
        _explorer.LostMouseCapture += (_, _) => _explorerHold.Stop();
        _explorerHold.Tick += (_, _) =>
        {
            _explorerHold.Stop();
            _explorer.ReleaseMouseCapture(); // cancels the click
            ExplorerMenuRequested?.Invoke(_explorer);
        };
        _volume = new GlassButton(Glyph.Volume, null, circle: true, glyphSize: 18);
        AutomationProperties.SetName(_volume, "Sound: volume and output device");
        _volume.ToolTip = "Volume and sound output";
        _volume.Click += () => VolumeClicked?.Invoke(_volume);
        _volume.MouseWheel += (_, e) => { e.Handled = true; VolumeWheel?.Invoke(e.Delta); };
        _brightness = new GlassButton(Glyph.Brightness, null, circle: true, glyphSize: 18);
        AutomationProperties.SetName(_brightness, "Screen brightness");
        _brightness.ToolTip = "Brightness";
        _brightness.Click += () => BrightnessClicked?.Invoke(_brightness);
        _brightness.MouseWheel += (_, e) => { e.Handled = true; BrightnessWheel?.Invoke(e.Delta); };
        _centerBtn = new GlassButton(Glyph.Center, null, circle: true, glyphSize: 18);
        _centerBtn.SetIcon(Ui.SlidersIcon(20));
        AutomationProperties.SetName(_centerBtn, "Arctolite Center: brightness, sound, Wi-Fi, Bluetooth, media");
        _centerBtn.ToolTip = "Arctolite Center";
        _centerBtn.Click += () => CenterRequested?.Invoke();
        // Scroll (mouse wheel or two fingers) over an empty part of the top bar: Arctolite Center.
        MouseWheel += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            long now = Environment.TickCount64;
            if (now - _lastWheel < 600) { _lastWheel = now; return; } // one action per scroll gesture
            _lastWheel = now;
            CenterScrolled?.Invoke(e.Delta < 0);
        };
        _windows = new GlassButton(Glyph.TaskView, null, circle: true);
        AutomationProperties.SetName(_windows, "Open windows");
        _windows.ToolTip = "Open windows";
        _windows.Click += () => WindowsClicked?.Invoke();
        _add = new GlassButton(Glyph.Add, null, circle: true);
        AutomationProperties.SetName(_add, "Add widgets or apps to Home");
        _add.ToolTip = "Add widgets or apps";
        _add.Click += () => AddClicked?.Invoke();
        _settings = new GlassButton(Glyph.Settings, null, circle: true);
        _power = new GlassButton(Glyph.Power, null, circle: true);
        _close = new GlassButton(Glyph.Close, null, circle: true);
        AutomationProperties.SetName(_settings, "Settings");
        AutomationProperties.SetName(_power, "Power");
        AutomationProperties.SetName(_close, "Close launcher");
        _settings.Click += () => SettingsClicked?.Invoke();
        _power.Click += () => PowerClicked?.Invoke();
        _close.Click += () => CloseClicked?.Invoke();
        _minimize = new GlassButton("\uE921", null, circle: true, glyphSize: 14);
        AutomationProperties.SetName(_minimize, "Minimise launcher");
        _minimize.ToolTip = "Minimise";
        _minimize.Margin = new Thickness(0, 0, 8, 0);
        _minimize.Click += () => MinimizeClicked?.Invoke();
        // One slot for both, so the search bar keeps clear of the pair (its right edge is the slot's left edge).
        var closePair = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        closePair.Children.Add(_minimize);
        closePair.Children.Add(_close);

        // In edit mode the search bar is a stand-in pill you can drag (typing waits until Done).
        _searchGhost = new GlassPanel
        {
            SampleBackdrop = false, CornerRadius = new CornerRadius(26), MinHeight = Math.Max(52, Theme.MinTarget), Background = Theme.HomeSurface,
            BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Padding = new Thickness(16, 0, 16, 0), Visibility = Visibility.Collapsed,
        };
        var ghostRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var gi = Ui.Icon(Glyph.Search, 17, Theme.SubText); gi.Margin = new Thickness(0, 0, 10, 0);
        ghostRow.Children.Add(gi);
        ghostRow.Children.Add(Ui.Text("Search", 17, Theme.SubText));
        _searchGhost.Child = ghostRow;
        _searchHost.Children.Add(_searchSlot);
        _searchHost.Children.Add(_searchGhost);

        void Add(string key, FrameworkElement el) => _slots[key] = new Slot(key, el, k => ItemRemoved?.Invoke(k));
        Add(TopBarKeys.Clock, _left);
        Add(TopBarKeys.Explorer, _explorer);
        Add(TopBarKeys.Volume, _volume);
        Add(TopBarKeys.Brightness, _brightness);
        Add(TopBarKeys.Center, _centerBtn);
        Add(TopBarKeys.Search, _searchHost);
        Add(TopBarKeys.Status, _status);
        Add(TopBarKeys.Windows, _windows);
        Add(TopBarKeys.Add, _add);
        Add(TopBarKeys.Settings, _settings);
        Add(TopBarKeys.Power, _power);
        Add(TopBarKeys.Close, closePair);
        _minimize.SetRest(Theme.HomeSurface);
        _close.SetRest(Theme.HomeSurface);
        foreach (var sl in _slots.Values)
        {
            var slot = sl;
            if (slot.Content is GlassButton gb) gb.SetRest(Theme.HomeSurface);
            slot.Shield.MouseLeftButtonDown += (_, e) => { e.Handled = true; BeginDrag(slot, e.GetPosition(this)); };
        }

        Children.Add(_groupL);
        SetColumn(_groupR, 2);
        Children.Add(_groupR);
        SetColumnSpan(_searchLayer, 3);
        Children.Add(_searchLayer);
        SetColumnSpan(_clockLayer, 3);
        Children.Add(_clockLayer);
        SetColumnSpan(_overlay, 3);
        Panel.SetZIndex(_overlay, 50);
        _overlay.Children.Add(_marker);
        Children.Add(_overlay);
        Arrange(TopBarKeys.DefaultLeft, TopBarKeys.DefaultRight);

        // Touch and hold an empty part of the bar: edit mode.
        _editHold.Tick += (_, _) => { _editHold.Stop(); if (!_editing) EditRequested?.Invoke(); };
        PreviewMouseLeftButtonDown += (_, e) => { _editHold.Stop(); if (e.OriginalSource == this || e.OriginalSource == _groupL || e.OriginalSource == _groupR) { _editHoldAt = e.GetPosition(this); _editHold.Start(); } };
        PreviewMouseMove += (_, e) => { if (_editHold.IsEnabled && (e.GetPosition(this) - _editHoldAt).Length > 10) _editHold.Stop(); if (_drag is not null) DragMove(e.GetPosition(this)); };
        PreviewMouseLeftButtonUp += (_, e) => { _editHold.Stop(); if (_drag is not null) { e.Handled = true; EndDrag(e.GetPosition(this), cancel: false); } };
        LostMouseCapture += (_, _) => { if (_drag is not null && Mouse.Captured != this) EndDrag(default, cancel: true); };
    }

    void Arrange(IEnumerable<string> left, IEnumerable<string> right)
    {
        _groupL.Children.Clear();
        _groupR.Children.Clear();
        foreach (var k in left) if (_slots.TryGetValue(k, out var s)) _groupL.Children.Add(s);
        foreach (var k in right) if (_slots.TryGetValue(k, out var s) && s.Parent is null) _groupR.Children.Add(s);
        foreach (var s in _slots.Values) if (s.Parent is null) _groupR.Children.Add(s); // never lose an item
        // The last item of a group has no gap after it.
        foreach (var g in new[] { _groupL, _groupR })
            foreach (Slot s in g.Children)
                s.Margin = s.Key == TopBarKeys.Clock ? new Thickness(0, 0, 24, 0) : new Thickness(0, 0, 8, 0);
    }

    void UpdateSlotVisibility()
    {
        foreach (var s in _slots.Values)
        {
            s.Visibility = s.Wanted ? Visibility.Visible : Visibility.Collapsed;
            s.Shield.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
            s.Badge.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
            EditMode.Jiggle(s.Rot, _editing && s.Wanted, _wiggle);
        }
        _searchGhost.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
        _searchSlot.Visibility = _editing ? Visibility.Hidden : Visibility.Visible;
        if (_bandL is not null && _slots.TryGetValue(TopBarKeys.Search, out var search))
        {
            // Centred over the grid: its place in the row only shows (as the movable pill) while editing.
            _searchLayer.Visibility = search.Wanted && !_editing ? Visibility.Visible : Visibility.Collapsed;
            if (!_editing) search.Visibility = Visibility.Collapsed;
        }
        else _searchLayer.Visibility = Visibility.Collapsed;
        FitSearch();
        PlaceBand();
    }

    /// <summary>
    /// The app grid's icons span <paramref name="left"/>..<paramref name="right"/> (this bar's coordinates): the search
    /// bar is centred on them and exactly as wide, unless the bar's other items are in the way — then it narrows evenly
    /// on both sides, so it stays centred. Null puts it back in the row.
    /// </summary>
    /// <param name="fill">No widgets on the right (3.8's default): the bar fills the free room between the Center
    /// button and the status icons instead (see <see cref="Arctolite.Core.Layout.SearchBandLayout.Fill"/>).</param>
    public void SetSearchBand(double? left, double? right, bool fill = false)
    {
        if (left is null || right is null || right - left < 40)
        {
            if (_bandL is null) return;
            _bandL = _bandR = null;
            _searchLayer.Children.Remove(_searchSlot);
            _searchSlot.HorizontalAlignment = HorizontalAlignment.Stretch;
            _searchSlot.Width = double.NaN;
            _searchSlot.Margin = new Thickness(0);
            if (_searchSlot.Parent is null) _searchHost.Children.Insert(0, _searchSlot);
            UpdateSlotVisibility();
            return;
        }
        bool was = _bandL is not null;
        if (was && _bandFill == fill && Math.Abs(_bandL!.Value - left.Value) < 0.5 && Math.Abs(_bandR!.Value - right.Value) < 0.5) return;
        _bandL = left; _bandR = right; _bandFill = fill;
        if (!was)
        {
            _searchHost.Children.Remove(_searchSlot);
            _searchSlot.HorizontalAlignment = HorizontalAlignment.Left;
            _searchLayer.Children.Add(_searchSlot);
            UpdateSlotVisibility();
        }
        else PlaceBand();
    }

    /// <summary>Puts the search bar over the grid's icons (see <see cref="SetSearchBand"/>).</summary>
    void PlaceBand()
    {
        if (_bandL is not double bl || _bandR is not double br || ActualWidth <= 0) return;
        double leftEnd = 0, rightStart = ActualWidth;
        foreach (var sl in VisibleSlots(_groupL))
            if (sl.Key != TopBarKeys.Search) leftEnd = Math.Max(leftEnd, sl.TranslatePoint(new Point(sl.ActualWidth, 0), this).X);
        foreach (var sl in VisibleSlots(_groupR))
            if (sl.Key != TopBarKeys.Search) rightStart = Math.Min(rightStart, sl.TranslatePoint(new Point(0, 0), this).X);
        var (x, w) = Arctolite.Core.Layout.SearchBandLayout.For(!_bandFill, bl, br, leftEnd, rightStart);
        x = Math.Round(x); w = Math.Round(w);
        if (Math.Abs(_searchSlot.Width - w) > 0.5 || double.IsNaN(_searchSlot.Width)) _searchSlot.Width = w;
        if (Math.Abs(_searchSlot.Margin.Left - x) > 0.5) _searchSlot.Margin = new Thickness(x, 0, 0, 0);
    }

    /// <summary>Edit mode: items jiggle, show a minus badge and can be dragged.</summary>
    public void SetEditing(bool on, bool wiggle)
    {
        _editing = on;
        _wiggle = wiggle;
        if (!on && _drag is not null) EndDrag(default, cancel: true);
        if (_cfg is not null) PlaceClock(_cfg);
        UpdateSlotVisibility();
    }

    /// <summary>Items that are switched off (offered again in edit mode).</summary>
    public IEnumerable<string> HiddenKeys(AppSettings s) => TopBarKeys.All.Where(k => k != TopBarKeys.Center && !IsShown(s, k));

    // ───────── dragging in edit mode ─────────

    void BeginDrag(Slot slot, Point p)
    {
        if (!_editing) return;
        _drag = slot;
        _dragDown = p;
        _dragging = false;
        CaptureMouse();
    }

    void DragMove(Point p)
    {
        if (_drag is null) return;
        if (!_dragging)
        {
            if ((p - _dragDown).Length < 6) return;
            _dragging = true;
            _dragGrab = _drag.TranslatePoint(new Point(), this);
            _ghost = EditMode.Ghost(_drag.Content);
            _overlay.Children.Add(_ghost);
            _drag.Opacity = 0.3;
        }
        if (_ghost is not null)
        {
            Canvas.SetLeft(_ghost, _dragGrab.X + p.X - _dragDown.X);
            Canvas.SetTop(_ghost, _dragGrab.Y + p.Y - _dragDown.Y);
        }
        var (group, index) = Target(p);
        var others = VisibleSlots(group).Where(s => s != _drag).ToList();
        double x;
        if (others.Count == 0) x = group == _groupL ? 0 : ActualWidth - 4;
        else if (index < others.Count) x = others[index].TranslatePoint(new Point(), this).X - 6;
        else { var last = others[^1]; x = last.TranslatePoint(new Point(last.ActualWidth, 0), this).X + 2; }
        _marker.Height = Math.Max(30, ActualHeight - 8);
        Canvas.SetLeft(_marker, x);
        Canvas.SetTop(_marker, 4);
        _marker.Visibility = Visibility.Visible;
    }

    /// <summary>Which group (by which side of the gap the finger is on) and where in it.</summary>
    (StackPanel group, int index) Target(Point p)
    {
        double leftEnd = _groupL.ActualWidth, rightStart = ActualWidth - _groupR.ActualWidth;
        var group = p.X < leftEnd + Math.Max(0, rightStart - leftEnd) / 2 ? _groupL : _groupR;
        int index = 0;
        foreach (var s in VisibleSlots(group).Where(s => s != _drag))
            if (s.TranslatePoint(new Point(s.ActualWidth / 2, 0), this).X < p.X) index++;
        return (group, index);
    }

    void EndDrag(Point p, bool cancel)
    {
        var slot = _drag;
        bool dragged = _dragging;
        _drag = null;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_ghost is not null) { _overlay.Children.Remove(_ghost); _ghost = null; }
        _marker.Visibility = Visibility.Collapsed;
        if (slot is null) return;
        slot.Opacity = 1;
        if (cancel || !dragged) return;
        var (group, index) = Target(p);
        var others = VisibleSlots(group).Where(s => s != slot).ToList();
        var left = _groupL.Children.OfType<Slot>().Select(s => s.Key).Where(k => k != slot.Key).ToList();
        var right = _groupR.Children.OfType<Slot>().Select(s => s.Key).Where(k => k != slot.Key).ToList();
        var list = group == _groupL ? left : right;
        int at = index < others.Count ? list.IndexOf(others[index].Key) : (others.Count > 0 ? list.IndexOf(others[^1].Key) + 1 : (group == _groupL ? list.Count : 0));
        list.Insert(Math.Clamp(at, 0, list.Count), slot.Key);
        Arrange(left, right);
        UpdateSlotVisibility();
        ItemsReordered?.Invoke(left, right);
    }

    public void Configure(AppSettings s)
    {
        _cfg = s;
        var l = s.Layout;
        _left.Apply(s);
        _wifi.Visibility = _bt.Visibility = l.ShowStatusIcons ? Visibility.Visible : Visibility.Collapsed;
        _battery.Visibility = _batteryText.Visibility = l.ShowBattery ? Visibility.Visible : Visibility.Collapsed;
        var loc = Services.ExplorerLocations.Resolve(s.Layout.ExplorerLocation);
        _explorer.ToolTip = loc.Name;
        System.Windows.Automation.AutomationProperties.SetName(_explorer, "Open " + loc.Name + (s.Files.UseGlassFiles ? " in Arctolite Files" : " in File Explorer"));
        _explorer.ToolTip = (s.Files.UseGlassFiles ? "Open " + loc.Name + " in Arctolite Files" : "Open " + loc.Name) + " (touch and hold or right-click to change where)";
        AutomationProperties.SetName(_close, s.General.CloseButtonExits ? $"Quit {Brand.Name}" : "Close launcher");
        _close.ToolTip = s.General.CloseButtonExits ? $"Quit {Brand.Name}" : $"Tuck {Brand.Name} away";
        _minimize.ToolTip = s.General.TaskbarButton ? "Minimise to the taskbar" : $"Minimise (tuck {Brand.Name} away)";
        AutomationProperties.SetName(_minimize, s.General.TaskbarButton ? "Minimise launcher to the taskbar" : "Minimise launcher");
        _searchWanted = l.SearchBarWidth;
        foreach (var (key, slot) in _slots)
        {
            if (slot.Content is GlassButton gbtn) gbtn.BorderThickness = new Thickness(Theme.GlassAmount < 0.5 ? 0 : 1); // fading glass: no rim either
            else if (key == TopBarKeys.Close) _minimize.BorderThickness = _close.BorderThickness = new Thickness(Theme.GlassAmount < 0.5 ? 0 : 1);
            bool on = IsShown(s, key);
            if (key == TopBarKeys.Windows) on &= !(l.ShowDock || l.ShowTaskStrip); // the dock / window bar has its own button
            if (key == TopBarKeys.Center) on = false; // removed in 3.12: the status button opens Center
            if (key == TopBarKeys.Search && l.SearchBar == BarPosition.Hidden && _searchRevealed && !_editing) on = true;
            slot.Wanted = on;
        }
        if (_drag is null) Arrange(l.TopBarLeft, l.TopBarRight);
        PlaceClock(s);
        UpdateSlotVisibility();
    }

    /// <summary>
    /// The clock in its row (aligned to its side), or centred across the bar when that's chosen and the middle is free
    /// (<see cref="TopClock.Centred"/>): then its row item hides and the clock moves to its own layer.
    /// </summary>
    void PlaceClock(AppSettings s)
    {
        bool searchInBar = s.Layout.SearchBar == BarPosition.Top || (s.Layout.SearchBar == BarPosition.Hidden && _searchRevealed);
        bool centre = TopClock.Centred(s.HomeClock.Placement, searchInBar, _editing) && IsShown(s, TopBarKeys.Clock);
        var slot = _slots[TopBarKeys.Clock];
        if (centre != _clockCentred)
        {
            _clockCentred = centre;
            if (centre) { slot.Children.Remove(_left); _clockLayer.Children.Add(_left); }
            else { _clockLayer.Children.Remove(_left); slot.Children.Insert(0, _left); }
        }
        _clockLayer.Visibility = centre ? Visibility.Visible : Visibility.Collapsed;
        slot.Wanted = !centre && IsShown(s, TopBarKeys.Clock);
        _left.SetAlign(centre ? HorizontalAlignment.Center : _groupR.Children.Contains(slot) ? HorizontalAlignment.Right : HorizontalAlignment.Left);
    }

    /// <summary>Shows the current volume on the sound button (speaker with waves, or muted).</summary>
    public void SetVolume(float? level, bool muted)
    {
        _volume.GlyphText = level is null || muted || level < 0.005f ? Glyph.Mute : Glyph.Volume;
        System.Windows.Automation.AutomationProperties.SetName(_volume, level is null ? "Sound" : muted ? "Sound: muted" : $"Sound: volume {(int)Math.Round(level.Value * 100)}%");
    }

    public void UpdateClock()
    {
        _left.Tick();
    }

    public void UpdateStatus(SystemStatus.Battery battery, SystemStatus.NetState net, bool? bluetooth)
    {
        if (battery.Present)
        {
            _battery.Text = Glyph.BatteryLevel(battery.Percent, battery.Charging || battery.OnAc);
            _batteryText.Text = battery.Percent + "%";
            _battery.Visibility = _batteryText.Visibility = _battery.Visibility;
        }
        else
        {
            _battery.Text = Glyph.Power;
            _batteryText.Text = "";
        }
        _wifi.Text = net == SystemStatus.NetState.Ethernet ? Glyph.Ethernet : Glyph.Wifi;
        _wifi.Opacity = net is SystemStatus.NetState.Disconnected or SystemStatus.NetState.Unknown ? 0.35 : 1;
        _bt.Opacity = bluetooth == true ? 1 : 0.35;
        _bt.Visibility = bluetooth is null ? Visibility.Collapsed : _wifi.Visibility;
        var netText = net switch { SystemStatus.NetState.Wifi => "Wi-Fi connected", SystemStatus.NetState.Ethernet => "Ethernet connected", SystemStatus.NetState.Other => "Connected", _ => "Not connected" };
        var btText = bluetooth switch { true => "Bluetooth on", false => "Bluetooth off", _ => "No Bluetooth" };
        var batText = battery.Present ? $"Battery {battery.Percent}%{(battery.Charging ? ", charging" : battery.OnAc ? ", plugged in" : "")}" : "No battery";
        bool center = _cfg?.Gestures.GlassCenter ?? true;
        AutomationProperties.SetName(_status, $"{(center ? "Arctolite Center" : "Quick settings")}. {netText}. {btText}. {batText}");
        _status.ToolTip = $"{(center ? "Arctolite Center" : "Quick settings")} — {netText}, {btText}, {batText}";
    }
}

/// <summary>
/// One non-app search result: an instant answer (calculation, conversion), a Windows Settings page, a file or
/// folder, or "Search the web". <see cref="Run"/> opens it; <see cref="Context"/> (optional) shows its menu.
/// </summary>
public sealed record SpotlightRow(string Section, string Glyph, string Title, string? Subtitle, Action Run, string? Hint = null, Action<FrameworkElement>? Context = null);

/// <summary>Search results and suggestions, shown inside the launcher in place of the home grid.</summary>
public sealed class SearchView : Grid
{
    /// <summary>A small tag for an app's icon in results ("Arctolite" when another app has the same name), or null.</summary>
    public Func<string, string?>? OriginTag { get; set; }

    readonly ScrollViewer _scroll;
    readonly StackPanel _content = new() { Margin = new Thickness(0, 10, 0, 40) };
    readonly List<TileView> _results = new();
    /// <summary>Everything that can be selected with the arrow keys, in the order shown (answer rows, app tiles, other rows).</summary>
    readonly List<FrameworkElement> _items = new();
    /// <summary>Where the result groups from app content and files go (between the Settings rows and web search).</summary>
    StackPanel? _groupsHost;
    int _groupsAt = -1;
    /// <summary>The groups shown, best first (each provider's section and its rows).</summary>
    readonly List<(string Key, double Best, StackPanel Section, List<FrameworkElement> Rows)> _groups = new();
    string _query = "";
    int _selected = -1;

    public event Action<string, TileView>? AppActivated;
    public event Action<TileView, Rect>? ContextRequested;
    public event Action<string>? SuggestionClicked;
    public event Action? ClearHistory;
    /// <summary>A result row (answer, setting, file, web search) was opened.</summary>
    public event Action<SpotlightRow>? RowActivated;
    /// <summary>A tap on empty space: go back to the icons.</summary>
    public event Action? DismissRequested;

    public FrameworkElement? Root { get; set; }

    public SearchView()
    {
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        _scroll = new ScrollViewer
        {
            Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly,
            HorizontalAlignment = HorizontalAlignment.Center, Focusable = false,
        };
        Children.Add(_scroll);
        Background = Brushes.Transparent;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            if (e.OriginalSource == this || e.OriginalSource == _scroll || e.OriginalSource == _content) DismissRequested?.Invoke();
        };
    }

    void Reset(GridMetrics home)
    {
        _content.Children.Clear();
        _results.Clear();
        _items.Clear();
        _groupsHost = null;
        _groupsAt = -1;
        _groups.Clear();
        _selected = -1;
        _aiSection = null;
        _scroll.Width = Math.Max(300, Math.Min(ActualWidth - 80, Math.Max(home.Cols * home.PitchX + 40, 640)));
    }

    public void ShowResults(IReadOnlyList<(string id, string name, ImageSource icon)> items, GridMetrics home, LayoutSettings l, string query) =>
        ShowSpotlight(Array.Empty<SpotlightRow>(), items, Array.Empty<SpotlightRow>(), home, l, query, false);

    /// <summary>
    /// Spotlight-style results in sections: instant answers first, then apps, Settings pages, files (filled in later
    /// by <see cref="SetFiles"/> when <paramref name="filesPending"/>), and web search last. The top result is selected,
    /// so Enter runs it.
    /// </summary>
    public void ShowSpotlight(IReadOnlyList<SpotlightRow> answers, IReadOnlyList<(string id, string name, ImageSource icon)> apps, IReadOnlyList<SpotlightRow> rows,
        GridMetrics home, LayoutSettings l, string query, bool filesPending)
    {
        Reset(home);
        _query = query;
        foreach (var g in answers.GroupBy(r => r.Section)) _content.Children.Add(RowSection(g.Key, g.ToList()));
        if (apps.Count > 0) _content.Children.Add(Section("Apps", apps, home, l));
        var web = rows.Where(r => r.Section == WebSection).ToList();
        foreach (var g in rows.Where(r => r.Section != WebSection).GroupBy(r => r.Section)) _content.Children.Add(RowSection(g.Key, g.ToList()));
        _groupsHost = new StackPanel();
        _groupsAt = _items.Count;
        _content.Children.Add(_groupsHost);
        if (web.Count > 0) _content.Children.Add(RowSection(WebSection, web));
        if (_items.Count == 0 && !filesPending) ShowNothing(query);
        if (_items.Count > 0) Select(0);
    }

    public const string WebSection = "Search the web";
    /// <summary>The section of the "Ask Arctolite AI" row (an answer card can appear under it).</summary>
    public const string AISection = "Arctolite AI";
    StackPanel? _aiSection;
    FrameworkElement? _aiAnswer;

    /// <summary>Shows (or with null removes) Arctolite AI's short answer under its row, if <paramref name="query"/> is still shown.</summary>
    public void SetInlineAnswer(string query, FrameworkElement? card)
    {
        if (query != _query || _aiSection is null) return;
        if (_aiAnswer is not null) _aiSection.Children.Remove(_aiAnswer);
        _aiAnswer = card;
        if (card is not null) _aiSection.Children.Add(card);
    }

    void ShowNothing(string query)
    {
        if (_content.Children.OfType<TextBlock>().Any()) return;
        var none = Ui.Text($"No results for “{query}”", 18, Theme.SubText);
        none.HorizontalAlignment = HorizontalAlignment.Center;
        none.Margin = new Thickness(0, 60, 0, 0);
        _content.Children.Add(none);
    }

    /// <summary>Files and folders arrived (from the search index) for <paramref name="query"/>: shown above web search.</summary>
    public void SetFiles(string query, IReadOnlyList<SpotlightRow> files) => SetGroup(query, "files", "Files and folders", 1, files);

    /// <summary>
    /// One source's results arrived for <paramref name="query"/> (notes, mail, files…): its section goes among the
    /// others by its best score (<paramref name="best"/>), above web search. The selected result stays selected.
    /// </summary>
    public void SetGroup(string query, string key, string title, double best, IReadOnlyList<SpotlightRow> rows)
    {
        if (_groupsHost is null || query != _query) return;
        if (_groupsAt < 0 || _groupsAt > _items.Count) _groupsAt = Math.Min(Math.Max(0, _groupsAt), _items.Count);
        var selected = _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
        // Take the groups' rows out of the keyboard order, change the groups, then put them back in their new order.
        int shown = _groups.Sum(g => g.Rows.Count);
        _items.RemoveRange(_groupsAt, Math.Min(shown, _items.Count - _groupsAt));
        _groups.RemoveAll(g => g.Key == key);
        if (rows.Count > 0)
        {
            var section = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
            var h = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
            h.Margin = new Thickness(8, 0, 0, 8);
            section.Children.Add(h);
            var list = new List<FrameworkElement>();
            foreach (var r in rows) { var row = Row(r); section.Children.Add(row); list.Add(row); }
            _groups.Add((key, best, section, list));
        }
        _groups.Sort((a, b) => b.Best.CompareTo(a.Best));
        _groupsHost.Children.Clear();
        int at = _groupsAt;
        foreach (var g in _groups)
        {
            _groupsHost.Children.Add(g.Section);
            foreach (var row in g.Rows) _items.Insert(at++, row);
        }
        if (_items.Count == 0) return;
        foreach (var t in _content.Children.OfType<TextBlock>().ToList()) _content.Children.Remove(t); // "No results" no longer true
        int keep = selected is null ? -1 : _items.IndexOf(selected);
        if (keep >= 0) _selected = keep;
        else Select(0);
    }

    /// <summary>Every source has answered for <paramref name="query"/>: say so when nothing was found.</summary>
    public void SearchFinished(string query)
    {
        if (query == _query && _items.Count == 0) ShowNothing(query);
    }

    StackPanel RowSection(string title, IReadOnlyList<SpotlightRow> rows, int insertAt = -1)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (title == AISection) { _aiSection = s; _aiAnswer = null; }
        var h = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
        h.Margin = new Thickness(8, 0, 0, 8);
        s.Children.Add(h);
        int at = insertAt;
        foreach (var r in rows)
        {
            var row = Row(r);
            s.Children.Add(row);
            if (at >= 0) _items.Insert(at++, row); else _items.Add(row);
        }
        return s;
    }

    /// <summary>A big touch row: a round icon, the title and a second line, and a hint on the right.</summary>
    GlassButton Row(SpotlightRow r)
    {
        var b = new GlassButton(null, null) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = Math.Max(60, Theme.MinTarget), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(12, 8, 16, 8), Tag = r };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = Theme.GlassStrong, VerticalAlignment = VerticalAlignment.Center, Child = Ui.Icon(r.Glyph, 19) };
        ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)icon.Child).VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 10, 0) };
        var title = Ui.Text(r.Title, 17, Theme.Text, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        if (!string.IsNullOrEmpty(r.Subtitle))
        {
            var sub = Ui.Text(r.Subtitle, 13, Theme.SubText);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(sub);
        }
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        if (r.Hint is not null)
        {
            var hint = Ui.Text(r.Hint, 13, Theme.SubText);
            hint.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hint, 2);
            g.Children.Add(hint);
        }
        b.Child = g;
        AutomationProperties.SetName(b, r.Title + (r.Subtitle is null ? "" : ", " + r.Subtitle));
        b.Click += () => RowActivated?.Invoke(r);
        if (r.Context is { } ctx)
        {
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; ctx(b); };
            var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            Point start = default;
            hold.Tick += (_, _) => { hold.Stop(); b.ReleaseAllTouchCaptures(); ctx(b); };
            b.PreviewTouchDown += (_, e) => { start = e.GetTouchPoint(this).Position; hold.Start(); };
            b.PreviewTouchMove += (_, e) => { if ((e.GetTouchPoint(this).Position - start).Length > 12) hold.Stop(); };
            b.PreviewTouchUp += (_, _) => hold.Stop();
            b.Unloaded += (_, _) => hold.Stop();
        }
        return b;
    }
    public void ShowSuggestions(IReadOnlyList<(string id, string name, ImageSource icon)> favorites, IReadOnlyList<(string id, string name, ImageSource icon)> frequent,
        IReadOnlyList<string> recentSearches, GridMetrics home, LayoutSettings l)
    {
        Reset(home);
        if (recentSearches.Count > 0)
        {
            var head = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
            var clear = new GlassButton(null, "Clear") { MinHeight = 36 };
            clear.Click += () => ClearHistory?.Invoke();
            DockPanel.SetDock(clear, Dock.Right);
            head.Children.Add(clear);
            head.Children.Add(Ui.Text("Recent searches", 15, Theme.SubText, FontWeights.SemiBold));
            _content.Children.Add(head);
            var chips = new WrapPanel { Margin = new Thickness(4, 0, 0, 18) };
            foreach (var q in recentSearches)
            {
                var b = new GlassButton(Glyph.History, q, glyphSize: 13) { Margin = new Thickness(4) };
                var query = q;
                b.Click += () => SuggestionClicked?.Invoke(query);
                chips.Children.Add(b);
            }
            _content.Children.Add(chips);
        }
        if (favorites.Count > 0) _content.Children.Add(Section("Favorites", favorites, home, l));
        if (frequent.Count > 0) _content.Children.Add(Section("Frequently used", frequent, home, l));
        if (_content.Children.Count == 0)
        {
            var t = Ui.Text("Search apps, files, settings, sums and conversions", 18, Theme.SubText);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 60, 0, 0);
            _content.Children.Add(t);
        }
    }

    StackPanel Section(string title, IReadOnlyList<(string id, string name, ImageSource icon)> items, GridMetrics home, LayoutSettings l)
    {
        var s = new StackPanel();
        var h = Ui.Text(title, 15, Theme.SubText, FontWeights.SemiBold);
        h.Margin = new Thickness(8, 0, 0, 8);
        s.Children.Add(h);
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 18) };
        var m = new GridMetrics { Icon = Math.Round(home.Icon * 0.85), LabelH = home.LabelH, LabelLines = home.LabelLines, LabelFontScale = home.LabelFontScale };
        m.TileW = Math.Max(m.Icon * 1.3, Theme.MinTarget); m.TileH = m.Icon + 10 + m.LabelH;
        foreach (var it in items)
        {
            var v = new TileView { Margin = new Thickness(10, 6, 10, 10) };
            v.SetApp(it.id, it.id, it.name, it.icon);
            v.Configure(m, l);
            if (OriginTag?.Invoke(it.id) is { } tag) v.SetOriginTag(tag);
            v.MoveTo(new Point(0, 0), false);
            v.Activated += tv => AppActivated?.Invoke(it.id, tv);
            v.ContextRequested += tv => ContextRequested?.Invoke(tv, RectOf(tv));
            v.MouseLeftButtonUp += (_, e) => { e.Handled = true; AppActivated?.Invoke(it.id, v); };
            v.MouseRightButtonUp += (_, e) => { e.Handled = true; ContextRequested?.Invoke(v, RectOf(v)); };
            var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            bool held = false;
            Point start = default;
            hold.Tick += (_, _) => { hold.Stop(); held = true; v.Press(false); ContextRequested?.Invoke(v, RectOf(v)); };
            v.TouchDown += (_, e) => { held = false; start = e.GetTouchPoint(this).Position; hold.Start(); v.Press(true); };
            v.TouchMove += (_, e) => { if ((e.GetTouchPoint(this).Position - start).Length > 12) { hold.Stop(); v.Press(false); } };
            v.TouchUp += (_, e) => { hold.Stop(); v.Press(false); if (held) e.Handled = true; };
            v.TouchLeave += (_, _) => { hold.Stop(); v.Press(false); };
            wrap.Children.Add(v);
            _results.Add(v);
            _items.Add(v);
        }
        s.Children.Add(wrap);
        return s;
    }

    Rect RectOf(FrameworkElement e)
    {
        if (Root is null) return Rect.Empty;
        try { return e.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        catch { return Rect.Empty; }
    }

    void Select(int index)
    {
        if (_selected >= 0 && _selected < _items.Count) Highlight(_items[_selected], false);
        _selected = index;
        if (_selected >= 0 && _selected < _items.Count)
        {
            var v = _items[_selected];
            Highlight(v, true);
            v.BringIntoView();
            Ui.Announce(v, v is TileView tv ? tv.Label : AutomationProperties.GetName(v));
        }
    }

    static void Highlight(FrameworkElement e, bool on)
    {
        if (e is TileView tv) tv.SetDropTarget(on);
        else if (e is GlassButton b) { b.BorderBrush = on ? Theme.AccentBrush : Theme.GlassStroke; b.BorderThickness = new Thickness(on ? 2 : 1); }
    }

    public bool MoveSelection(Key key)
    {
        if (_items.Count == 0) return false;
        if (_selected < 0) { Select(0); return true; }
        var cur = _items[_selected];
        int next = _selected;
        if (cur is TileView)
        {
            int first = _items.IndexOf(_results[0]), last = _items.IndexOf(_results[^1]);
            int perRow = 1;
            if (_results.Count > 1)
            {
                double y0 = _results[0].TranslatePoint(new Point(), this).Y;
                perRow = Math.Max(1, _results.TakeWhile(r => Math.Abs(r.TranslatePoint(new Point(), this).Y - y0) < 4).Count());
            }
            next = key switch
            {
                Key.Left => _selected - 1,
                Key.Right => _selected + 1,
                Key.Up => _selected - perRow < first ? first - 1 : _selected - perRow,
                Key.Down => _selected + perRow <= last ? _selected + perRow
                    : (_selected - first) / perRow < (last - first) / perRow ? last // a shorter last row
                    : last + 1, // on to the rows below the apps
                _ => _selected,
            };
        }
        else next = key switch { Key.Up => _selected - 1, Key.Down => _selected + 1, _ => _selected };
        if (next < 0 || next >= _items.Count || next == _selected) return false;
        Select(next);
        return true;
    }

    public TileView? Selected => _selected >= 0 && _selected < _items.Count ? _items[_selected] as TileView : null;

    /// <summary>Enter: runs the selected result (the top one unless the arrows moved).</summary>
    public void ActivateSelected()
    {
        var e = _selected >= 0 && _selected < _items.Count ? _items[_selected] : _items.FirstOrDefault();
        if (e is TileView { AppId: not null } v) AppActivated?.Invoke(v.AppId, v);
        else if (e is GlassButton { Tag: SpotlightRow r }) RowActivated?.Invoke(r);
    }
}
