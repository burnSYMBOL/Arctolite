using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Arctolite.UI.Photos;

namespace Arctolite.UI.Apps.Camera;

/// <summary>The last photos and videos: the strip beside the shutter, looking at one in the window, sharing it and putting it in the Trash. And several photos in one go.</summary>
public sealed partial class CameraWindow
{
    static readonly string[] Kinds = { "One photo", "Four in one", "Burst" };
    readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; readonly Dictionary<string, Bitmap?> _small = new(); List<string> _shots = []; ShotView _view = null!; Border _light = null!; GlassButton _kindBtn = null!; CancellationTokenSource? _series; int _listed;
    internal IReadOnlyList<string> Shots => _shots; internal ShotView View => _view; internal int StripCount => _strip.Children.Count;

    void MakeShots()
    {
        _view = new ShotView(this) { IsVisible = false }; _view.Changed += p => { ListShots(p); }; _view.Closed += () => { _view.IsVisible = false; _thumb.Focus(); };
        _light = new Border { Background = Brushes.White, IsVisible = false, IsHitTestVisible = false }; Activated += (_, _) => { if (_opened) ListShots(null); };
    }

    /// <summary>Reads the folder again (off the window's thread); <paramref name="show"/>: a new one, for the picture beside the shutter.</summary>
    async void ListShots(string? show)
    {
        int n = ++_listed; var all = await Task.Run(() =>
        {
            try { return new DirectoryInfo(CameraEngine.Folder).EnumerateFiles().Where(f => f.Name[0] != '.' && f.Extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".heic" or ".mp4" or ".mov").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).Take(300).Select(f => f.FullName).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        });
        if (_closing || n != _listed) return; bool same = all.SequenceEqual(_shots); _shots = all; if (show is not null && !File.Exists(show)) show = null; show ??= all.FirstOrDefault(); if (show != _lastShot) { if (show is null) { _lastShot = null; _thumb.Child = null; } else ShowThumb(show); }
        if (!same) { FillStrip(); if (_view.IsVisible) _view.Refresh(_shots); }
    }
    /// <summary>As many of the shots before the last one as fit beside the shutter.</summary>
    void FillStrip()
    {
        double room = (_stage.Bounds.Width - 48 - 82) / 2 - 58 - 24; int n = Math.Clamp((int)(room / 56), 0, 12); var want = _shots.Where(s => s != _lastShot).Take(n).ToList(); if (want.SequenceEqual(_strip.Children.OfType<Border>().Select(b => (string)b.Tag!))) return;
        _strip.Children.Clear(); foreach (var path in want)
        {
            var b = new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x24)), Margin = new Thickness(0, 0, 6, 0), Tag = path }; AutomationProperties.SetName(b, (IsVideo(path) ? "Video " : "Photo ") + Path.GetFileNameWithoutExtension(path)); ToolTip.SetTip(b, "Look at it here"); Kit.Pressable(b, () => Look(path)); _strip.Children.Add(b); _ = Small(b, path, 18);
        }
        var keep = _shots.Take(60).ToHashSet(); foreach (var old in _small.Keys.Where(k => !keep.Contains(k)).ToList()) _small.Remove(old);
    }
    /// <summary>Fills a box with a file's small picture (a film's has a mark).</summary>
    internal async Task Small(Border into, string path, double mark)
    {
        if (!_small.TryGetValue(path, out var img)) { try { img = IsVideo(path) ? await Task.Run(() => Cam.Thumb(path, 160)) : await Images.LoadAsync(path, 160); } catch (Exception ex) { Log.Info("Camera thumbnail: " + ex.Message); } if (img is not null) _small[path] = img; }
        var g = new Grid(); if (img is not null) g.Children.Add(new Image { Source = img, Stretch = Stretch.UniformToFill }); if (IsVideo(path)) { var i = Ui.Icon("sf:video.fill", mark * 0.7, Brushes.White); i.HorizontalAlignment = HorizontalAlignment.Left; i.VerticalAlignment = VerticalAlignment.Bottom; i.Margin = new Thickness(5); g.Children.Add(i); } else if (img is null) g.Children.Add(Ui.Icon(G.Picture, mark, Brushes.White)); into.Child = g;
    }

    /// <summary>Shows a shot in the window, over the camera's picture.</summary>
    internal void Look(string? path) { if (_engine.IsRecording || _busy) return; if (path is null || !File.Exists(path)) { ShowFolder(); return; } ShowEffects(false); _view.IsVisible = true; _view.Show(_shots.Contains(path) ? _shots : [path, .. _shots], path); }
    internal void Share(string path, Control at) { if (!ShareMenu.Files(at, [path])) Toast("macOS' share menu didn't open. The file is in Pictures › Arctolite Camera.", "Show in Finder", () => Mac.Reveal(path)); }
    internal async void Bin(string path)
    {
        string? where = null; bool ok = await Task.Run(() => Mac.Trash(path, out where)); if (!ok) { Toast("macOS couldn't move it to the Trash."); return; } _small.Remove(path); if (_lastShot == path) _lastShot = null; ListShots(null);
        Toast(IsVideo(path) ? "Video moved to the Trash" : "Photo moved to the Trash", string.IsNullOrEmpty(where) ? null : "Undo", () => { try { if (File.Exists(path) || !File.Exists(where)) throw new IOException("it isn't in the Trash any more."); File.Move(where!, path); ListShots(null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be put back: " + e.Message); } });
    }
    /// <summary>In Arctolite Photos (Player for a video) when it's installed, else in what macOS uses.</summary>
    internal static void OpenShot(string path) { var app = IsVideo(path) ? "player" : "photos"; if (ArctoliteApps.Installed(app)) ArctoliteApps.Open(app, path); else Mac.OpenFile(path); }

    // ───────── several in one go ─────────

    void ChooseKind() => ShowMenu(Kinds.Select((k, i) => new MenuItemSpec(i == _s.Kind ? G.Check : "", k, () => { _s.Kind = i; Save(); UpdateButtons(); }, Hint: i switch { 1 => "Four pictures on one", 2 => "10 photos, quickly", _ => null })).ToList(), _kindBtn);
    static string KindGlyph(int k) => k switch { 1 => "sf:square.grid.2x2", 2 => "sf:square.stack.3d.down.right", _ => "sf:square" };

    /// <summary>Lights your face: the lamp of a camera that has one, else the whole screen turns white for a moment.</summary>
    async Task Light(bool on)
    {
        if (_engine.HasTorch) { _engine.Torch(on); if (on) await Task.Delay(450); return; }
        if (on) { _light.IsVisible = true; if (!MacApp.Headless) { _lamp = new Lamp(this); _lamp.Show(this); } await Task.Delay(420); } else { _light.IsVisible = false; _lamp?.Close(); _lamp = null; }
    }
    Lamp? _lamp;
    /// <summary>A white window over the whole screen, for as long as the photo takes.</summary>
    sealed class Lamp : Window
    {
        protected override Type StyleKeyOverride => typeof(Window);
        public Lamp(Window w) { Title = "Flash"; WindowDecorations = WindowDecorations.None; Background = Brushes.White; ShowInTaskbar = false; ShowActivated = false; Topmost = true; CanResize = false; IsHitTestVisible = false; WindowStartupLocation = WindowStartupLocation.Manual; if (w.Screens.ScreenFromWindow(w) is { } s) { Position = s.Bounds.Position; Width = s.Bounds.Width / s.Scaling; Height = s.Bounds.Height / s.Scaling; } }
    }

    /// <summary>Four photos, a moment apart, on one picture: like a photo booth's.</summary>
    async Task<string?> TakeFour(CancellationToken stop)
    {
        var dir = Directory.CreateTempSubdirectory("arctolite-camera").FullName;
        try
        {
            var four = new string[4]; for (int i = 0; i < 4; i++) { if (i > 0) { _count.Text = (i + 1).ToString(); _count.IsVisible = true; _count.Opacity = 1; Anim.Fade(_count, 0, 800); await Task.Delay(850, stop); } four[i] = Path.Combine(dir, i + ".jpg"); FlashEffect(); await _engine.PhotoAsync(four[i], false, SaveMirrored, quick: true); }
            _count.IsVisible = false; var to = await Task.Run(() => NewPath("IMG", _s.Heic ? ".heic" : ".jpg")); await Task.Run(() => Together(four, to)); return to;
        }
        finally { _count.IsVisible = false; try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
    static void Together(string[] four, string to)
    {
        var p = four.Select(f => Imaging.Load(f) ?? throw new IOException("One of the four pictures couldn't be read.")).ToArray(); int w = p[0].W, h = p[0].H, gap = Math.Max(2, w / 160), W = w * 2 + gap, H = h * 2 + gap; var all = new byte[W * H * 4]; Array.Fill(all, (byte)255);
        for (int i = 0; i < 4; i++) for (int y = 0; y < Math.Min(h, p[i].H); y++) Buffer.BlockCopy(p[i].Data, y * p[i].W * 4, all, ((i / 2 * (h + gap) + y) * W + i % 2 * (w + gap)) * 4, Math.Min(w, p[i].W) * 4);
        var bytes = Imaging.Encode(new Pixels { Data = all, W = W, H = H }, Path.GetExtension(to), four[0], 0.92) ?? throw new IOException("The picture couldn't be made."); using var f = new FileStream(to, FileMode.CreateNew); f.Write(bytes);
    }
    /// <summary>Ten photos as fast as the camera's picture comes; a click on the shutter ends it sooner.</summary>
    async Task<string?> TakeBurst(CancellationToken stop)
    {
        string? last = null; var stem = Path.GetFileNameWithoutExtension(await Task.Run(() => NewPath("IMG", _s.Heic ? "_01.heic" : "_01.jpg")))[..^3]; int n = 0; _recTime.Text = "0"; _recPill.IsVisible = true;
        try { for (; n < 10 && !stop.IsCancellationRequested && _engine.Camera is not null; n++) { var t = Environment.TickCount64; last = await _engine.PhotoAsync(Path.Combine(CameraEngine.Folder, $"{stem}_{n + 1:00}{(_s.Heic ? ".heic" : ".jpg")}"), _s.Heic, SaveMirrored, quick: true); _recTime.Text = (n + 1).ToString(); await Task.Delay(Math.Max(1, 120 - (int)(Environment.TickCount64 - t))); } }
        finally { _recPill.IsVisible = false; } _burst = n; return last;
    }
    int _burst;
}

/// <summary>One shot in the window: a photo, or a video that plays and can be trimmed; ← and → go to the others.</summary>
sealed class ShotView : Grid
{
    readonly CameraWindow _w; readonly Image _pic = new() { Stretch = Stretch.Uniform }; readonly VideoView _film = new() { Foot = 18 }; readonly TextBlock _name = Ui.Text("", 14, Brushes.White, FontWeights.SemiBold); readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 6) }; readonly ScrollViewer _strip; readonly GlassButton _share, _prev, _next, _ask; IReadOnlyList<string> _all = []; string? _path; int _asked;
    public event Action<string?>? Changed; public event Action? Closed; internal string? Path_ => _path; internal VideoView Film => _film; internal Bitmap? Shown => _pic.Source as Bitmap;

    public ShotView(CameraWindow w)
    {
        _w = w; Background = new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0E)); RowDefinitions = new RowDefinitions("Auto,*,Auto"); static IBrush Soft() => new SolidColorBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
        GlassButton B(string glyph, string? text, string name, Action act) { var b = new GlassButton(glyph, text, glyphSize: 15) { MinHeight = 38, MinWidth = 38, Margin = new Thickness(6, 0, 0, 0) }; b.SetRest(Soft()); b.SetForeground(Brushes.White); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
        var top = new DockPanel { Margin = new Thickness(14, 10) }; var back = B(G.Back, "Camera", "Back to the camera", Close); back.Margin = default; DockPanel.SetDock(back, Dock.Left); top.Children.Add(back); var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); top.Children.Add(right);
        _ask = B("sf:sparkles", null, "Ask Arctolite AI about it", () => { if (_path is { } p) ArctoliteApps.Open("ai", p); }); _share = B("sf:square.and.arrow.up", null, "Share", () => { if (_path is { } p) _w.Share(p, _share!); }); foreach (var b in new[] { _ask, _share, B("sf:photo.on.rectangle", null, "Open it", () => { if (_path is { } p) { _film.Play(false); CameraWindow.OpenShot(p); } }), B(G.Folder, null, "Show it in Finder", () => { if (_path is { } p) Mac.Reveal(p); }), B("sf:trash", null, "Move to the Trash", () => { if (_path is { } p) { _film.Close(); _w.Bin(p); } }) }) right.Children.Add(b);
        _name.HorizontalAlignment = HorizontalAlignment.Center; _name.TextTrimming = TextTrimming.CharacterEllipsis; _name.Margin = new Thickness(8, 0); top.Children.Add(_name); Children.Add(top);
        var mid = new Grid(); SetRow(mid, 1); Children.Add(mid); mid.Children.Add(_pic); mid.Children.Add(_film); _prev = B("sf:chevron.left", null, "The one after (←)", () => Step(-1)); _next = B("sf:chevron.right", null, "The one before (→)", () => Step(1)); foreach (var b in new[] { _prev, _next }) { b.Width = b.Height = 44; b.CornerRadius = new CornerRadius(22); b.VerticalAlignment = VerticalAlignment.Center; b.HorizontalAlignment = b == _prev ? HorizontalAlignment.Left : HorizontalAlignment.Right; b.Margin = new Thickness(12, 0); mid.Children.Add(b); }
        _strip = new ScrollViewer { Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 0, 8) }; SetRow(_strip, 2); Children.Add(_strip);
        _strip.AddHandler(PointerWheelChangedEvent, (_, e) => { if (Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X)) { e.Handled = true; _strip.Offset = _strip.Offset.WithX(Math.Clamp(_strip.Offset.X - e.Delta.Y * 60, 0, Math.Max(0, _strip.Extent.Width - _strip.Viewport.Width))); } }, RoutingStrategies.Tunnel);
        _film.Toast = m => _w.Toast(m); _film.ShowMenu = (m, at) => _w.ShowMenu(m, at); _film.FullScreen = _w.ToggleFullScreen; _film.Made += p => Changed?.Invoke(null); _film.Failed += p => { _w.Toast("This video can't be played here."); CameraWindow.OpenShot(p); };
    }
    public void Show(IReadOnlyList<string> all, string path) { _all = all; Fill(); Go(path); }
    /// <summary>The files changed: a new one, or one that's gone.</summary>
    public void Refresh(IReadOnlyList<string> all) { int at = Math.Max(0, _all.ToList().IndexOf(_path!)); _all = all; if (all.Count == 0) { Close(); return; } Fill(); if (_path is null || !all.Contains(_path)) Go(all[Math.Min(at, all.Count - 1)]); else Mark(); }
    void Fill() { _row.Children.Clear(); foreach (var p in _all.Take(60)) { var b = new Border { Width = 68, Height = 48, CornerRadius = new CornerRadius(7), ClipToBounds = true, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x24)), Margin = new Thickness(3, 0), Tag = p }; AutomationProperties.SetName(b, "Go to " + Path.GetFileNameWithoutExtension(p)); Apps.Music.Kit.Pressable(b, () => Go(p)); _row.Children.Add(b); _ = _w.Small(b, p, 18); } }
    void Mark() { int i = _all.ToList().IndexOf(_path!); _prev.IsVisible = i > 0; _next.IsVisible = i >= 0 && i < _all.Count - 1; foreach (var b in _row.Children.OfType<Border>()) { bool on = (string)b.Tag! == _path; b.BorderBrush = on ? Brushes.White : Brushes.Transparent; if (on) b.BringIntoView(); } }
    async void Go(string path)
    {
        int n = ++_asked; _path = path; _film.Close(); _name.Text = File.Exists(path) ? File.GetLastWriteTime(path).ToString("ddd d MMM, HH:mm") : ""; Mark(); bool video = CameraWindow.IsVideo(path); _ask.IsVisible = !video && ArctoliteApps.Installed("ai"); double k = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 2) * Math.Max(600, Math.Max(Bounds.Width, Bounds.Height));
        if (video) { (_pic.Source as IDisposable)?.Dispose(); _pic.Source = null; _film.Open(path, (int)k, 1, play: false); return; }
        var b = await Task.Run(() => Imaging.Show(path, (int)Math.Min(k, 4000))); if (n != _asked) { b?.Dispose(); return; } var was = _pic.Source as IDisposable; _pic.Source = b; was?.Dispose(); if (b is null) _w.Toast("This picture can't be opened.");
    }
    void Step(int by) { int i = _all.ToList().IndexOf(_path!) + by; if (i >= 0 && i < _all.Count) Go(_all[i]); }
    public void Close() { _asked++; _film.Close(); (_pic.Source as IDisposable)?.Dispose(); _pic.Source = null; _path = null; Closed?.Invoke(); }
    public bool Key_(Key k, KeyModifiers m)
    {
        if (_film.Key_(k, m.HasFlag(KeyModifiers.Meta), m.HasFlag(KeyModifiers.Shift))) return true; if (m != KeyModifiers.None && m != KeyModifiers.Meta) return false;
        switch (k) { case Key.Escape: Close(); return true; case Key.Left: Step(-1); return true; case Key.Right: Step(1); return true; case Key.Back or Key.Delete: if (_path is { } p) { _film.Close(); _w.Bin(p); } return true; default: return false; }
    }
}
