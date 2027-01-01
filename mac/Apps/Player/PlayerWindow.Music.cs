using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;

namespace Arctolite.UI.Player;

/// <summary>The small window for music (what picture in picture is for a film), and where the sound goes.</summary>
public sealed partial class PlayerWindow
{
    readonly Image _smallArt = new() { Stretch = Stretch.UniformToFill }; readonly SeekBar _smallSeek = new(); TextBlock _smallTitle = null!, _smallBy = null!, _smallTime = null!; GlassButton _smallPlay = null!, _smallPin = null!; Border _small = null!, _smallNoArt = null!;
    bool SmallShown => _mode == "pip" && _isAudio;

    void BuildSmall()
    {
        _smallTitle = Ui.Text("", 14.5, Skin.Text, FontWeights.SemiBold); _smallTitle.TextTrimming = TextTrimming.CharacterEllipsis; _smallBy = Ui.Text("", 12.5, Skin.SubText); _smallBy.TextTrimming = TextTrimming.CharacterEllipsis; _smallTime = Ui.Text("", 11.5, Skin.SubText); _smallTime.VerticalAlignment = VerticalAlignment.Center; _smallTime.Margin = new Thickness(10, 0, 0, 0);
        _smallNoArt = new Border { Child = Ui.Icon("\uE8D6", 38, Skin.SubText), Background = Skin.GlassFill }; ((TextBlock)_smallNoArt.Child).HorizontalAlignment = HorizontalAlignment.Center; ((TextBlock)_smallNoArt.Child).VerticalAlignment = VerticalAlignment.Center;
        var art = new Border { Width = 112, Height = 112, CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Child = new Panel { Children = { _smallNoArt, _smallArt } } }; DockPanel.SetDock(art, Dock.Left);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 }; _smallPlay = Btn("\uE768", "Play or pause", TogglePlay, 42); _smallPin = Btn("sf:pin.fill", "Keep the small window on top", () => { var m = PlayerMore.Value; m.MusicWindowOnTop = !m.MusicWindowOnTop; PlayerMore.Save(); Float(m.MusicWindowOnTop); PinLook(); }, 36);
        foreach (var b in new[] { Btn("\uE892", "Previous", () => Step(-1), 36), _smallPlay, Btn("\uE893", "Next", () => Step(1), 36), _smallPin, Btn("sf:pip.exit", "Back to the big window", TogglePip, 36), Btn(Glyph.Close, "Close", Close, 36) }) { b.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(b); }
        var line = new DockPanel(); DockPanel.SetDock(_smallTime, Dock.Right); line.Children.Add(_smallTime); line.Children.Add(_smallSeek); _smallSeek.Seeked += SeekTo; var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(_smallTitle); words.Children.Add(_smallBy); words.Children.Add(line); words.Children.Add(row);
        var all = new DockPanel { Background = Brushes.Transparent }; all.Children.Add(art); all.Children.Add(words); EnableDrag(all); _small = new Border { Child = all, Padding = new Thickness(14, 10), IsVisible = false }; _root.Children.Add(_small);
    }
    void PinLook() => _smallPin.Opacity = PlayerMore.Value.MusicWindowOnTop ? 1 : 0.45;
    /// <summary>Shows what plays in the small window; also when it goes from a song to a film or back.</summary>
    void FillSmall()
    {
        bool on = SmallShown; if (_small.IsVisible != on) { _small.IsVisible = on; _small.Background = P.Background; _smallTitle.Foreground = P.Text; _smallBy.Foreground = _smallTime.Foreground = P.SubText; _smallSeek.Light = P.IsLight; _smallSeek.SetFill(CustomAccent ?? Skin.AccentBrush); foreach (var b in ((Visual)_small).GetVisualDescendants().OfType<GlassButton>()) b.SetForeground(P.Text); PinLook(); if (_mode == "pip") { ShowControls(); _pipBar.IsVisible = !on; } }
        if (!on) return; _smallTitle.Text = _trackTitle; _smallBy.Text = string.Join(" · ", new[] { _trackArtist, _trackAlbum }.Where(t => t.Length > 0)); _smallArt.Source = _poster.Source; _smallNoArt.IsVisible = _poster.Source is null; _smallPlay.GlyphText = _play.GlyphText; long len = Math.Max(0, _mp?.Length ?? 0), t = Math.Max(0, _mp?.Time ?? 0); _smallTime.Text = len > 0 ? $"{Fmt(t)} / {Fmt(len)}" : "Live"; if (len > 0 && !_smallSeek.IsDragging) _smallSeek.Value = (double)t / len;
    }

    // ───────── where the sound goes ─────────

    /// <summary>The Mac's sound outputs as VLC names them. "Encoded" ones hand Dolby and DTS on as they are.</summary>
    internal sealed record Output(string Id, string Name, bool Encoded);
    /// <summary>For the checks.</summary>
    internal static Func<List<Output>>? OutputsStandIn { get; set; }
    const string Coded = "(Encoded Output)";
    List<Output> Outputs()
    {
        if (OutputsStandIn is { } s) return s(); if (_mp is null) return []; try { return _mp.AudioOutputDeviceEnum.Where(d => !string.IsNullOrEmpty(d.DeviceIdentifier) && d.DeviceIdentifier != "0").Select(d => new Output(d.DeviceIdentifier, d.Description.Replace(Coded, "").Trim(), d.Description.Contains(Coded))).ToList(); } catch (VLCException) { return []; }
    }
    internal string OutputAsked { get; private set; } = "";
    /// <summary>The chosen output, if it's still connected (else the one macOS uses).</summary>
    void ApplyOutput(bool chosen = false)
    {
        var id = PlayerMore.Value.Output; if (id.Length == 0 && !chosen) return; if (id.Length > 0 && Outputs().All(o => o.Id != id)) { if (chosen) Flash("That output isn't connected any more"); return; } OutputAsked = id; var mp = _mp; if (!Arctolite.Services.Mac.Quiet) Vlc(() => mp?.SetOutputDevice(id.Length == 0 ? "0" : id, null));
    }
    void AddOutputs(StackPanel page)
    {
        var all = Outputs(); var plain = all.Where(o => !o.Encoded).ToList(); var coded = all.Where(o => o.Encoded).ToList(); var more = PlayerMore.Value; var head = Ui.Text("Sound output", 14, Skin.Text, FontWeights.SemiBold); head.Margin = new Thickness(0, 14, 0, 6); page.Children.Add(head);
        if (all.Count == 0) { page.Children.Add(Ui.Text("Play something with sound first: then what's connected to this Mac is listed here.", 12.5, Skin.SubText, wrap: true)); return; }
        var now = all.FirstOrDefault(o => o.Id == more.Output); string[] names = ["As in macOS", .. plain.Select(o => o.Name)]; var chips = new ChoiceChips(names, now is null ? 0 : 1 + Math.Max(0, plain.FindIndex(o => o.Name == now.Name))); var pass = new ToggleSwitch(now?.Encoded == true); AutomationProperties.SetName(pass, "Pass Dolby and DTS on"); var say = Ui.Text("", 12, Skin.SubText, wrap: true);
        void Tell() { var c = Fits(); say.Text = coded.Count == 0 ? "Nothing connected to this Mac takes Dolby or DTS as it is. A receiver or TV on HDMI, or on a digital output, usually does." : c is null ? $"Choose {string.Join(" or ", coded.Select(o => o.Name).Distinct())} above: that takes it." : "The receiver or TV decodes the sound itself. The player's volume, equalizer and speed then don't change it."; pass.IsEnabled = c is not null; if (c is null) pass.IsOn = false; }
        Output? Fits() => chips.Selected == 0 ? coded.Count == 1 ? coded[0] : null : coded.FirstOrDefault(o => o.Name == plain[chips.Selected - 1].Name);
        void Use() { var c = Fits(); more.Output = pass.IsOn && c is not null ? c.Id : chips.Selected == 0 ? "" : plain[chips.Selected - 1].Id; PlayerMore.Save(); ApplyOutput(chosen: true); }
        chips.SelectionChanged += _ => { Tell(); Use(); }; pass.Toggled += _ => Use(); page.Children.Add(chips); var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(pass, Dock.Right); row.Children.Add(pass); var words = new StackPanel(); words.Children.Add(Ui.Text("Pass Dolby and DTS on", 15)); words.Children.Add(say); row.Children.Add(words); page.Children.Add(row); Tell();
    }
}
