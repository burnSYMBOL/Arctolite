using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Camera;

/// <summary>How the picture looks: mirrored or not, and with which effect.</summary>
public sealed partial class CameraWindow
{
    GlassButton _mirrorBtn = null!, _fxBtn = null!; Border _fxPanel = null!; StackPanel _fxTiles = null!; TextBlock _fxAbout = null!; readonly DispatcherTimer _fxLook = new() { Interval = TimeSpan.FromMilliseconds(900) }; bool _fxBusy;
    /// <summary>The effect now (not kept: the camera always starts as it is).</summary>
    int _effect; internal int Effect => _effect; internal bool EffectsOpen => _fxPanel.IsVisible; internal bool EffectsLooking => _fxLook.IsEnabled;

    /// <summary>Whether this camera's picture is shown the way a mirror would: what you chose for it, else only the Mac's own.</summary>
    bool Mirrored => _cam is { } c && (_s.Mirrors.TryGetValue(c.Id, out var on) ? on : c.FacesUser);
    internal bool MirroredNow => Mirrored;
    /// <summary>Photos and videos are saved that way too, unless you don't want it.</summary>
    bool SaveMirrored => Mirrored && _s.MirrorFront;

    void ToggleMirror()
    {
        if (_cam is not { } c) return; bool on = !Mirrored; _s.Mirrors[c.Id] = on; Save(); _engine.Mirror(on); _codeBox.IsVisible = false; Lay(); UpdateButtons(); Toast(on ? "Mirrored, as in a mirror" : "Not mirrored, as others see it");
    }
    static GlassButton Round(string glyph, string name, Action act, double size = 48) { var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.38) { Width = size, Height = size, MinWidth = size, MinHeight = size, VerticalAlignment = VerticalAlignment.Center }; b.SetRest(Soft); b.SetForeground(Brushes.White); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
    static readonly IBrush Soft = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)).ToImmutable(), Lit = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A)).ToImmutable(), Faint = new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF)).ToImmutable();

    // ───────── effects ─────────

    /// <summary>A row of small live pictures over the shutter, each with its effect.</summary>
    Control MakeEffects()
    {
        _fxTiles = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0) };
        foreach (var (id, name) in CameraEffects.All)
        {
            var pic = new Image { Stretch = Stretch.UniformToFill }; var frame = new Border { Child = pic, Width = 104, Height = 60, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E)), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
            var label = Ui.Text(name, 11.5, Brushes.White); label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 3, 0, 0); var tile = new StackPanel { Background = Brushes.Transparent, Margin = new Thickness(4, 0), Tag = id }; tile.Children.Add(frame); tile.Children.Add(label); AutomationProperties.SetName(tile, "Effect: " + name);
            Kit.Pressable(tile, () => PickEffect(id)); tile.GotFocus += (_, _) => tile.BringIntoView(); _fxTiles.Children.Add(tile);
        }
        var scroll = new ScrollViewer { Content = _fxTiles, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 0, 10) };
        // An ordinary mouse wheel turns up and down; here that means along the row.
        scroll.AddHandler(PointerWheelChangedEvent, (_, e) => { if (Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X)) { e.Handled = true; scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X - e.Delta.Y * 60, 0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width))); } }, RoutingStrategies.Tunnel);
        var head = new DockPanel { Margin = new Thickness(22, 0, 18, 6) }; var done = new GlassButton(null, "Done") { MinHeight = 36, Margin = new Thickness(8, 0, 0, 0) }; done.SetRest(Soft); done.SetForeground(Brushes.White); done.Click += () => ShowEffects(false); DockPanel.SetDock(done, Dock.Right); head.Children.Add(done);
        var own = new GlassButton(G.Picture, "Choose Background…", glyphSize: 13) { MinHeight = 36 }; own.SetRest(Soft); own.SetForeground(Brushes.White); own.Click += () => _ = ChooseBehind(); DockPanel.SetDock(own, Dock.Right); head.Children.Add(own);
        _fxAbout = Ui.Text("Effects", 14, Brushes.White, FontWeights.SemiBold); _fxAbout.TextTrimming = TextTrimming.CharacterEllipsis; _fxAbout.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(_fxAbout);
        var s = new StackPanel(); s.Children.Add(head); s.Children.Add(scroll); _fxPanel = new Border { Child = s, IsVisible = false, Padding = new Thickness(0, 0, 0, 4) }; _fxLook.Tick += (_, _) => _ = LookEffects(); return _fxPanel;
    }
    void ToggleEffects() => ShowEffects(!_fxPanel.IsVisible);
    void ShowEffects(bool on)
    {
        if (on && (_engine.Camera is null || _s.Mode == 2)) return; if (on == _fxPanel.IsVisible) return; _fxPanel.IsVisible = on; _engine.Look(on); MarkEffects(); UpdateButtons(); if (on) { _fxLook.Start(); _ = LookEffects(); } else _fxLook.Stop();
    }
    /// <summary>The small pictures follow the camera, one after the other, only while the row is open and seen.</summary>
    async Task LookEffects()
    {
        if (_fxBusy || !_fxPanel.IsVisible || _engine.Camera is null || !_sight.Seen) return; _fxBusy = true;
        try
        {
            var scroll = _fxTiles.FindAncestorOfType<ScrollViewer>(); foreach (var t in _fxTiles.Children.OfType<StackPanel>())
            {
                if (_closing || !_fxPanel.IsVisible || _engine.Camera is null || !_sight.Seen) return; if (scroll is not null && (t.Bounds.Right + 18 < scroll.Offset.X || t.Bounds.X > scroll.Offset.X + scroll.Viewport.Width)) continue;
                var pic = (Image)((Border)t.Children[0]).Child!; int id = (int)t.Tag!; var h = _engine.Handle; var b = await Task.Run(() => _engine.Handle == 0 ? null : Cam.Try(h, id, 208)); if (b is null) continue; var was = pic.Source as IDisposable; pic.Source = b; was?.Dispose(); pic.RenderTransform = new ScaleTransform(Mirrored ? -1 : 1, 1); pic.RenderTransformOrigin = RelativePoint.Center;
            }
        }
        finally { _fxBusy = false; }
    }
    void MarkEffects() { foreach (var t in _fxTiles.Children.OfType<StackPanel>()) { bool on = (int)t.Tag! == _effect; ((Border)t.Children[0]).BorderBrush = on ? YellowBrush : Brushes.Transparent; ((TextBlock)t.Children[1]).Foreground = on ? YellowBrush : Brushes.White; AutomationProperties.SetItemStatus(t, on ? "Selected" : ""); } _fxAbout.Text = _effect == 0 ? "Effects" : CameraEffects.Name(_effect); }

    /// <summary>Your own background is copied into the app's folder, so it stays when the picture moves.</summary>
    string BehindFile => Path.Combine(AppHost.DataDir(App), "background.jpg");
    internal void PickEffect(int id)
    {
        if (id == CameraEffects.OwnBehind && !File.Exists(BehindFile)) { _ = ChooseBehind(); return; }
        _effect = id; SendEffect(); MarkEffects(); UpdateButtons(); Ui.Announce(_fxPanel, CameraEffects.Name(id));
    }
    /// <summary>Codes are read from the picture as it is, so there's no effect in that mode.</summary>
    void SendEffect() => _engine.Effect(_s.Mode == 2 ? 0 : _effect, _effect == CameraEffects.OwnBehind ? BehindFile : null);
    async Task ChooseBehind()
    {
        if (await Pick.Files(this, "Choose a background", "Pictures", false, "jpg", "jpeg", "png", "heic", "tif", "tiff", "webp") is not [var f, ..]) return;
        var ok = await Task.Run(() => { try { if (Photos.Imaging.Load(f, 2560) is not { } p || Photos.Imaging.Encode(p, ".jpg", null, 0.9) is not { } bytes) return false; Storage.Put(BehindFile, bytes); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Camera background: " + e.Message); return false; } });
        if (!ok) { Toast("That picture can't be opened. Choose another one."); return; } PickEffect(CameraEffects.OwnBehind);
    }
}
