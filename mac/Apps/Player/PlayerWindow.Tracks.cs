using Arctolite.Core.Apps.Player;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>Speed, sound and subtitles in the menu bar; a sound file beside a video; the subtitles' font.</summary>
public sealed partial class PlayerWindow
{
    // ───────── the menu bar ─────────

    NativeMenu? _speedMenu, _soundMenu, _wordsMenu; readonly Dictionary<NativeMenu, string> _filled = new();
    /// <summary>A menu that's filled when macOS is about to show it: nothing has to be kept up to date meanwhile.</summary>
    static NativeMenu FilledBy(Action<NativeMenu> fill) { var m = new NativeMenu(); m.NeedsUpdate += (_, _) => fill(m); fill(m); return m; }
    void Fill(NativeMenu m, List<(string Text, bool On, Action? Act)> items)
    {
        var is_ = string.Join('\n', items.Select(i => i.Text + (i.On ? "*" : "") + (i.Act is null ? "-" : ""))); if (_filled.GetValueOrDefault(m) == is_) return; _filled[m] = is_; m.Items.Clear();
        foreach (var (text, on, act) in items) { if (text == "-") { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text) { IsEnabled = act is not null, ToggleType = on ? MenuItemToggleType.CheckBox : MenuItemToggleType.None, IsChecked = on }; i.Click += (_, _) => { if (!Sheets.IsOpen) { act?.Invoke(); ShowControls(); } }; m.Items.Add(i); }
    }
    bool Playing_ => _mp is not null && _media is not null && !HomeShown;
    void FillSpeed(NativeMenu m) { float now = _mp?.Rate ?? 1; bool can = Playing_; Fill(m, [.. PlaybackRates.Menu.Select(r => (r == 1 ? "Normal (1×)" : PlaybackRates.Label(r), can && Math.Abs(r - now) < 0.01, can ? (Action?)(() => { SetRate(r); _filled.Remove(m); }) : null))]); }
    void FillSound(NativeMenu m)
    {
        var l = new List<(string, bool, Action?)>(); if (Playing_ && _mp is { } mp) { int now = mp.AudioTrack; foreach (var t in SoundTracks()) { int id = t.Id; l.Add((t.Name, id == now, () => { _mp?.SetAudioTrack(id); _filled.Remove(m); })); } }
        if (l.Count == 0) l.Add(("None", false, null)); l.Add(("-", false, null)); l.Add(("Load a Sound File…", false, Playing_ && !_isAudio ? LoadSoundDialog : null)); Fill(m, l);
    }
    /// <summary>The sound tracks by name; the ones from files of their own are called what the file is.</summary>
    List<(int Id, string Name)> SoundTracks() { var all = _mp?.AudioTrackDescription.Where(t => t.Id != -1).Select(t => (t.Id, t.Name)).ToList() ?? []; for (int i = 1; i <= _runtimeSounds.Count && i < all.Count; i++) all[^i] = (all[^i].Id, Path.GetFileNameWithoutExtension(_runtimeSounds[^i])); return all; }
    void FillWords(NativeMenu m)
    {
        var l = new List<(string, bool, Action?)>(); if (Playing_ && _mp is { } mp) { int now = mp.Spu; foreach (var t in mp.SpuDescription) { int id = t.Id; l.Add((id == -1 ? "Off" : t.Name, id == now, () => { _mp?.SetSpu(id); _filled.Remove(m); })); } }
        if (l.Count == 0) l.Add(("None", false, null)); l.Add(("-", false, null)); l.Add(("Load a Subtitle File…", false, Playing_ && !_isAudio ? LoadSubtitleDialog : null)); Fill(m, l);
    }
    /// <summary>The checks: what one of the three holds when it opens, and clicking in it.</summary>
    internal List<NativeMenuItem> MenuFor(string which) { var m = which switch { "speed" => _speedMenu!, "sound" => _soundMenu!, _ => _wordsMenu! }; if (which == "speed") FillSpeed(m); else if (which == "sound") FillSound(m); else FillWords(m); return m.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToList(); }

    // ───────── a sound file beside the video ─────────

    /// <summary>Sound files added to this video, and ones to add when it's opened again.</summary>
    readonly List<string> _runtimeSounds = new(), _pendingSounds = new();
    async void LoadSoundDialog() { var picked = await Pick.Files(this, "Choose a sound file for this video", "Sound", many: false, [.. PlayerEngine.AudioExtensions]); if (picked.Count > 0) AddSound(picked[0]); }
    void AddSound(string path)
    {
        if (_mp is not { } mp || _isAudio || _media is null) { Flash("Open a video first, then its sound"); return; }
        try { if (mp.AddSlave(MediaSlaveType.Audio, FileUrl(path), true)) { if (!_runtimeSounds.Contains(path)) _runtimeSounds.Add(path); Flash("Sound: " + Path.GetFileNameWithoutExtension(path)); } else Flash("Couldn't use that sound file"); } catch (VLCException e) { Log.Warn("Sound file: " + e.Message); Flash("Couldn't use that sound file"); }
    }
    internal void AddSoundForChecks(string path) => AddSound(path);

    // ───────── the subtitles' font ─────────

    static readonly string[] GoodFonts = ["Helvetica Neue", "Arial", "Avenir Next", "Verdana", "Trebuchet MS", "Tahoma", "Gill Sans", "Futura", "Georgia", "Palatino", "Times New Roman", "Arial Rounded MT Bold", "Comic Sans MS", "Chalkboard SE", "Menlo", "Courier New"];
    static string FontLabel => "Font: " + (PlayerMore.Value.SubtitleFont is { Length: > 0 } f ? f : "Standard");
    /// <summary>The Mac's fonts: well readable ones first, all of them by searching. "": the standard one; null: cancelled.</summary>
    Task<string?> PickSubtitleFont() => Sheets.Show<string?>(done =>
    {
        var all = FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => n.Length > 0 && n[0] != '.').Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList(); var have = all.ToHashSet(StringComparer.OrdinalIgnoreCase); var now = PlayerMore.Value.SubtitleFont;
        var dock = new DockPanel(); var head = SheetHost.Header("Subtitle Font"); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); var find = new GlassTextBox($"Search all {all.Count} fonts", "", 14) { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(find, Dock.Top); dock.Children.Add(find); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var foot = SheetHost.Buttons(no); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);
        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; dock.Children.Add(new ScrollViewer { Content = list });
        void Fill()
        {
            list.Children.Clear(); var q = find.Text.Trim(); var show = q.Length > 0 ? all.Where(n => n.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(60).ToList() : [.. (now.Length > 0 && !GoodFonts.Contains(now) ? new[] { "", now } : [""]), .. GoodFonts.Where(have.Contains)];
            foreach (var n in show) { var b = new GlassButton(n == now ? Glyph.Check : "", n.Length == 0 ? "Standard" : n) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 38, Margin = new Thickness(0, 0, 0, 6) }; if (n.Length > 0) foreach (var t in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(b).OfType<TextBlock>().Where(t => t.Text == n)) t.FontFamily = new FontFamily(n); b.Click += () => done(n); list.Children.Add(b); } if (show.Count == 0) list.Children.Add(Ui.Text("No font is called that.", 14, Skin.SubText));
        }
        find.Box.TextChanged += (_, _) => Fill(); Fill(); return dock;
    }, 460);
}
