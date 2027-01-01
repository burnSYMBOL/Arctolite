using System.Text;
using Arctolite.Core.Apps.Player;
using Arctolite.Core.Settings;

namespace Arctolite.UI.Player;

/// <summary>Everything a key can do, in one list: the keys, the menu bar and the Keyboard Shortcuts sheet all use it.</summary>
public sealed partial class PlayerWindow
{
    /// <param name="Keys">As they come; several with a space between.</param>
    /// <param name="Home">Works on the home page too.</param>
    internal sealed record Command(string Id, string Group, string Name, string Keys, Action Act, bool Home = false);
    Command[]? _commands;
    internal Command[] Commands => _commands ??=
    [
        new("play", "Playing", "Play or pause", "Space K MediaPlayPause", TogglePlay),
        new("back5", "Playing", "Back 5 seconds", "Left", () => SkipBy(-5)),
        new("fwd5", "Playing", "Forward 5 seconds", "Right", () => SkipBy(5)),
        new("back10", "Playing", "Back 10 seconds", "J", () => SkipBy(-10)),
        new("fwd10", "Playing", "Forward 10 seconds", "L", () => SkipBy(10)),
        new("back30", "Playing", "Back 30 seconds", "Shift+Left", () => SkipBy(-30)),
        new("fwd30", "Playing", "Forward 30 seconds", "Shift+Right", () => SkipBy(30)),
        new("back60", "Playing", "Back 1 minute", "Meta+Left", () => SkipBy(-60)),
        new("fwd60", "Playing", "Forward 1 minute", "Meta+Right", () => SkipBy(60)),
        new("start", "Playing", "Back to the start", "Home", () => SeekTo(0)),
        new("jump", "Playing", "Jump to a time", "Meta+J", () => _ = JumpToTime()),
        new("nextframe", "Playing", "Next frame", "OemPeriod", () => FrameStepBy(1)),
        new("prevframe", "Playing", "Previous frame", "OemComma", () => FrameStepBy(-1)),
        new("faster", "Playing", "Faster", "OemCloseBrackets", () => SetRate(PlaybackRates.Step(_mp?.Rate ?? 1, 1))),
        new("slower", "Playing", "Slower", "OemOpenBrackets", () => SetRate(PlaybackRates.Step(_mp?.Rate ?? 1, -1))),
        new("normal", "Playing", "Normal speed", "Back", () => SetRate(1)),
        new("ab", "Playing", "A-B repeat: start, end, off", "B", ABButton),
        new("repeat", "Playing", "Change repeat", "R", CycleLoop),
        new("next", "Files", "Next", "N PageDown MediaNextTrack Meta+Alt+Right", () => Step(1)),
        new("prev", "Files", "Previous", "P PageUp MediaPreviousTrack Meta+Alt+Left", () => Step(-1)),
        new("prevchapter", "Files", "Previous chapter", "Shift+OemComma", () => Chapter(-1)),
        new("nextchapter", "Files", "Next chapter", "Shift+OemPeriod", () => Chapter(1)),
        new("open", "Files", "Open a file", "Meta+O", OpenDialog, true),
        new("link", "Files", "Open a link", "Meta+U", () => _ = OpenLinkSheet(), true),
        new("home", "Files", "Home", "Meta+Shift+H", ToggleHome, true),
        new("history", "Files", "History", "Meta+Y", () => _ = ShowHistory(), true),
        new("playlist", "Files", "Playlist and Up next", "Meta+L", () => _ = ShowPlaylist()),
        new("reveal", "Files", "Show in Finder", "Meta+R", RevealNow),
        new("info", "Files", "Information", "Meta+I", () => _ = ShowInfo()),
        new("trash", "Files", "Move to the Trash", "Meta+Back", () => _ = TrashNow()),
        new("volup", "Sound", "Louder", "Up", () => { SetVolume(_volume.Value + 5); Flash($"Volume {(int)_volume.Value}%"); }),
        new("voldown", "Sound", "Quieter", "Down", () => { SetVolume(_volume.Value - 5); Flash($"Volume {(int)_volume.Value}%"); }),
        new("mute", "Sound", "Mute", "M VolumeMute", ToggleMute),
        new("full", "Picture", "Full screen", "F F11 Meta+Ctrl+F", ToggleFullScreen, true),
        new("pip", "Picture", "Picture in picture, or the small music window", "I Meta+Alt+P", TogglePip),
        new("ontop", "Picture", "Keep on top", "T", ToggleOnTop),
        new("half", "Picture", "Half size", "Meta+D0", () => SizeWindow(0.5)),
        new("actual", "Picture", "Actual size", "Meta+D1", () => SizeWindow(1)),
        new("double", "Picture", "Double size", "Meta+D2", () => SizeWindow(2)),
        new("fill", "Picture", "Fill the screen, or the whole picture", "A", () => SetAspect(_aspectMode == PlayerAspect.Fill ? PlayerAspect.Fit : PlayerAspect.Fill)),
        new("crop", "Picture", "Crop", "C", ShowCropMenu),
        new("rotate", "Picture", "Rotate 90°", "Meta+Alt+R", RotatePicture),
        new("flip", "Picture", "Flip left and right", "Meta+Alt+F", () => FlipPicture(false)),
        new("flipv", "Picture", "Flip upside down", "Meta+Alt+V", () => FlipPicture(true)),
        new("shot", "Picture", "Screenshot", "S", TakeScreenshot),
        new("text", "Picture", "Text in the picture", "Meta+T", () => _ = ShowPictureText()),
        new("rate", "Picture", "Frame rate counter", "Meta+Shift+F", ToggleFrameRate),
        new("subs", "Subtitles", "Next subtitles, or off", "V", NextSubtitles),
        new("subearlier", "Subtitles", "Subtitles 50 ms earlier", "G", () => NudgeSubtitleDelay(-50)),
        new("sublater", "Subtitles", "Subtitles 50 ms later", "H", () => NudgeSubtitleDelay(50)),
        new("keys", "Help", "Keyboard shortcuts", "Meta+OemQuestion", () => _ = ShowKeys(), true),
    ];

    internal static string KeysOf(Command c) => PlayerMore.Value.Keys.TryGetValue(c.Id, out var own) ? own : c.Keys;

    static string KeyName(Key key, KeyModifiers m)
    {
        var s = new StringBuilder(); if (m.HasFlag(KeyModifiers.Control)) s.Append("Ctrl+"); if (m.HasFlag(KeyModifiers.Meta)) s.Append("Meta+"); if (m.HasFlag(KeyModifiers.Alt)) s.Append("Alt+"); if (m.HasFlag(KeyModifiers.Shift)) s.Append("Shift+");
        return s.Append(key).ToString();
    }
    static (Key Key, KeyModifiers Mods) Parsed(string name)
    {
        var m = KeyModifiers.None; var parts = name.Split('+'); foreach (var p in parts[..^1]) m |= p switch { "Meta" => KeyModifiers.Meta, "Shift" => KeyModifiers.Shift, "Alt" => KeyModifiers.Alt, "Ctrl" => KeyModifiers.Control, _ => 0 };
        return (Enum.TryParse<Key>(parts[^1], out var k) ? k : Key.None, m);
    }
    static bool Is(string name, Key key, KeyModifiers mods) { var (k, m) = Parsed(name); return k == key && k != Key.None && m == mods; }
    /// <summary>As macOS writes it: ⌥⌘P.</summary>
    internal static string KeyLabel(string name)
    {
        var (k, m) = Parsed(name); var s = (m.HasFlag(KeyModifiers.Control) ? "⌃" : "") + (m.HasFlag(KeyModifiers.Alt) ? "⌥" : "") + (m.HasFlag(KeyModifiers.Shift) ? "⇧" : "") + (m.HasFlag(KeyModifiers.Meta) ? "⌘" : "");
        return s + k switch
        {
            Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓", Key.OemPeriod => ".", Key.OemComma => ",", Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemQuestion => "/", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemSemicolon => ";", Key.OemQuotes => "'", Key.OemTilde => "`", Key.OemPipe or Key.OemBackslash => "\\",
            Key.Back => "⌫", Key.Delete => "⌦", Key.Enter => "↩", Key.Tab => "⇥", Key.PageUp => "Page Up", Key.PageDown => "Page Down", Key.MediaPlayPause => "Play key", Key.MediaNextTrack => "Next key", Key.MediaPreviousTrack => "Previous key", Key.VolumeMute => "Mute key",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (k - Key.D0))).ToString(), _ => k.ToString(),
        };
    }
    internal static string KeyLabels(Command c) => string.Join("   ", KeysOf(c).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(KeyLabel));

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && Sheets.IsOpen && _keysPressed is { } keys) { keys(sender, e); return; }
        if (e.Handled || e.Source is TextBox || Sheets.IsOpen || Menu.IsOpen) return;
        if (e.Key == Key.Escape && TextShown) { CloseText(); e.Handled = true; return; }
        if (TextShown && e.Key == Key.C && e.KeyModifiers == KeyModifiers.Meta) { CopyPictureText(); e.Handled = true; return; }
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) // (always this: it's the way out)
        {
            if (HomeShown && _homeBack.IsVisible) HideHome(); else if (_mode == "full") ToggleFullScreen(); else if (_mode == "pip") TogglePip(); else return;
            e.Handled = true; ShowControls(); return;
        }
        // The full name, modifiers and all: a plain letter must never answer to ⌘ and that letter.
        foreach (var c in Commands)
        {
            if (HomeShown && !c.Home) continue; // on the home page only a few keys do anything (no playing behind it)
            foreach (var k in KeysOf(c).Split(' ')) if (Is(k, e.Key, e.KeyModifiers)) { e.Handled = true; c.Act(); if (!HomeShown) ShowControls(); return; }
        }
    }

    // ───────── the menu bar ─────────

    readonly List<(string Id, NativeMenuItem Item)> _barItems = new();
    NativeMenu? _recentMenu;

    /// <summary>File, Playback, Picture and View, beside the app's own menu.</summary>
    public void FillMenus(NativeMenu bar)
    {
        _barItems.Clear(); NativeMenu Add(string title, params (string Text, string Id)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, id) in items) { if (text == "-") { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); i.Click += (_, _) => RunCommand(id); _barItems.Add((id, i)); m.Items.Add(i); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m }); return m;
        }
        var file = Add("File", ("Open…", "open"), ("Open Link…", "link"), ("-", ""), ("Home", "home"), ("Playlist and Up Next…", "playlist"), ("History…", "history"), ("-", ""), ("Information…", "info"), ("Show in Finder", "reveal"), ("Move to Trash…", "trash"), ("-", ""));
        file.Items.Insert(2, new NativeMenuItem("Open Recent") { Menu = _recentMenu = new NativeMenu() }); FillRecent();
        var close = new NativeMenuItem("Close") { Gesture = new(Key.W, KeyModifiers.Meta) }; close.Click += (_, _) => Close(); file.Items.Add(close);
        var play = Add("Playback", ("Play or Pause", "play"), ("Next", "next"), ("Previous", "prev"), ("-", ""), ("Jump to Time…", "jump"), ("Forward 1 Minute", "fwd60"), ("Back 1 Minute", "back60"), ("Next Frame", "nextframe"), ("Previous Frame", "prevframe"), ("-", ""), ("Next Subtitles", "subs"));
        play.Items.Insert(4, new NativeMenuItem("Speed") { Menu = _speedMenu = FilledBy(FillSpeed) }); play.Items.Insert(5, new NativeMenuItem("Sound Track") { Menu = _soundMenu = FilledBy(FillSound) }); play.Items.Insert(6, new NativeMenuItem("Subtitles") { Menu = _wordsMenu = FilledBy(FillWords) }); play.Items.Insert(7, new NativeMenuItemSeparator());
        void Sheet(NativeMenu m, string text, Func<Task> open) { var i = new NativeMenuItem(text); i.Click += (_, _) => _ = open(); m.Items.Add(i); }
        Sheet(play, "Subtitles…", ShowSubtitleSheet); Sheet(play, "Sound and Equalizer…", ShowSoundSheet);
        var picture = Add("Picture", ("Crop…", "crop"), ("Rotate 90°", "rotate"), ("Flip Left and Right", "flip"), ("Flip Upside Down", "flipv"), ("Fill or Fit", "fill"), ("-", ""), ("Screenshot", "shot"), ("Text in the Picture", "text"), ("Frame Rate Counter", "rate")); Sheet(picture, "Adjustments…", ShowPictureSheet);
        Add("View", ("Full Screen", "full"), ("Picture in Picture", "pip"), ("Keep on Top", "ontop"), ("-", ""), ("Half Size", "half"), ("Actual Size", "actual"), ("Double Size", "double"), ("-", ""), ("Keyboard Shortcuts…", "keys"));
        KeysInMenus();
    }
    void RunCommand(string id) { if (Sheets.IsOpen) return; if (Commands.FirstOrDefault(c => c.Id == id) is { } c && (c.Home || !HomeShown || _media is not null)) c.Act(); }
    /// <summary>Only keys with ⌘ stand in the menu bar: macOS would take a plain letter away from text boxes.</summary>
    void KeysInMenus()
    {
        foreach (var (id, item) in _barItems) { var k = KeysOf(Commands.First(c => c.Id == id)).Split(' ').FirstOrDefault(k => k.Contains("Meta+")); if (k is null) item.Gesture = null; else { var (key, m) = Parsed(k); item.Gesture = new(key, m); } }
    }

    // ───────── the sheet ─────────

    async Task ShowKeys()
    {
        CloseMenu(); if (Sheets.IsOpen) return;
        await Sheets.Show<bool?>(done =>
        {
            var search = new GlassTextBox("Search for a command or a key", "", 14); var list = new StackPanel(); string? asking = null; TextBlock? asked = null;
            void Render()
            {
                list.Children.Clear(); var q = search.Text.Trim(); string group = ""; asked = null;
                foreach (var c in Commands)
                {
                    if (q.Length > 0 && !c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) && !KeyLabels(c).Contains(q, StringComparison.CurrentCultureIgnoreCase) && !c.Group.Contains(q, StringComparison.CurrentCultureIgnoreCase)) continue;
                    if (c.Group != group) { group = c.Group; list.Children.Add(SettingsCaption(group)); }
                    var row = new DockPanel { MinHeight = 42, Margin = new Thickness(0, 0, 0, 5) }; var own = PlayerMore.Value.Keys.ContainsKey(c.Id);
                    if (own) { var r = RowButton("\uE72C", "Reset: " + c.Name, () => { PlayerMore.Value.Keys.Remove(c.Id); PlayerMore.Save(); KeysInMenus(); asking = null; Render(); }); DockPanel.SetDock(r, Dock.Right); row.Children.Add(r); }
                    var change = new GlassButton(null, asking == c.Id ? "Press the keys…" : KeyLabels(c) is { Length: > 0 } l ? l : "None", accent: asking == c.Id) { MinWidth = 130, MinHeight = 36, Focusable = false }; AutomationProperties.SetName(change, "Change: " + c.Name);
                    change.Click += () => { asking = asking == c.Id ? null : c.Id; if (asking is null) KeysInMenus(); else foreach (var (_, i) in _barItems) i.Gesture = null; /* (else the menu bar would take the keys) */ Render(); }; DockPanel.SetDock(change, Dock.Right); row.Children.Add(change);
                    var name = Ui.Text(c.Name, 14, own ? Skin.AccentInk : Skin.Text, wrap: true); name.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(name); list.Children.Add(row);
                    if (asking == c.Id) { asked = Ui.Text("Press the new keys now. ⌫ takes them away. Click again to leave them as they are.", 12.5, Skin.SubText, wrap: true); asked.Margin = new Thickness(0, 0, 0, 8); list.Children.Add(asked); }
                }
                if (list.Children.Count == 0) list.Children.Add(Ui.Text("No command is called that.", 13, Skin.SubText));
            }
            search.Box.TextChanged += (_, _) => { asking = null; Render(); };
            void Pressed(object? s, KeyEventArgs e)
            {
                if (asking is null) return; if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None or Key.CapsLock or Key.FnUpArrow) return;
                e.Handled = true; var c = Commands.First(x => x.Id == asking);
                if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None) { PlayerMore.Value.Keys[c.Id] = ""; asking = null; PlayerMore.Save(); KeysInMenus(); Render(); return; }
                if (e.KeyModifiers == KeyModifiers.Meta && e.Key is Key.Q or Key.W or Key.H or Key.M or Key.OemComma && e.KeyModifiers.HasFlag(KeyModifiers.Meta)) { if (asked is not null) asked.Text = KeyLabel(KeyName(e.Key, e.KeyModifiers)) + " belongs to macOS. Press something else."; return; }
                var name = KeyName(e.Key, e.KeyModifiers); if (Commands.FirstOrDefault(x => x.Id != c.Id && KeysOf(x).Split(' ').Contains(name)) is { } other) { if (asked is not null) asked.Text = $"{KeyLabel(name)} is already “{other.Name}”. Change that one first, or press something else."; return; }
                PlayerMore.Value.Keys[c.Id] = name; if (name == c.Keys) PlayerMore.Value.Keys.Remove(c.Id); PlayerMore.Save(); asking = null; KeysInMenus(); Render();
            }
            Render(); var all = new GlassButton("\uE72C", "Reset all"); all.Click += () => { PlayerMore.Value.Keys.Clear(); PlayerMore.Save(); KeysInMenus(); asking = null; Render(); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true);
            var dock = new DockPanel(); var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) }; head.Children.Add(SheetHost.Header("Keyboard shortcuts", "Click a shortcut to change it.")); head.Children.Add(search); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
            var buttons = SheetHost.Buttons(all, ok); DockPanel.SetDock(buttons, Dock.Bottom); dock.Children.Add(buttons); dock.Children.Add(new ScrollViewer { Content = new Border { Child = list, Padding = new Thickness(0, 0, 18, 0) } }); _keysPressed = Pressed; return dock;
        }, 620);
        _keysPressed = null; KeysInMenus();
    }
    EventHandler<KeyEventArgs>? _keysPressed;
}
