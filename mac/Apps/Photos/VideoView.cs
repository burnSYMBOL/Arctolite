using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI.Photos;

/// <summary>
/// Plays a video inside the viewer: click for play and pause, a bar with time, sound, speed and full screen, and Trim,
/// which writes the chosen part into a new file (the video itself is never changed). The pictures are drawn like any other
/// picture, so nothing special lies under or over the window. While it is paused nothing runs.
/// </summary>
public sealed class VideoView : Grid
{
    static IBrush White(byte a) => new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)).ToImmutable();
    readonly Image _picture = new() { Stretch = Stretch.Uniform }; readonly Border _bar; readonly StackPanel _rows = new() { MaxWidth = 860 }; readonly GlassButton _play, _mute, _speed, _full; readonly GlassSlider _seek; readonly TextBlock _time, _left; readonly TrimBar _trim = new() { IsVisible = false, Margin = new Thickness(0, 0, 0, 8) }; readonly StackPanel _trimRow; readonly GlassButton _saveTrim;
    readonly DispatcherTimer _open = new() { Interval = TimeSpan.FromMilliseconds(40) };
    nint _v; string? _path; double _length; int _w, _h, _next; readonly WriteableBitmap?[] _frames = new WriteableBitmap?[3]; bool _playing, _ready, _frameOn, _dragging, _wasPlaying, _saving; double _volume = 1, _rate = 1; int _asked;

    public Action<string> Toast { get; set; } = _ => { }; public Action? FullScreen { get; set; } public Action<IReadOnlyList<MenuItemSpec>, Control>? ShowMenu { get; set; }
    /// <summary>A new file was made from the video.</summary>
    public event Action<string>? Made; public event Action? Ended;
    /// <summary>The Mac can't play this kind: another player has to.</summary>
    public event Action<string>? Failed;
    public bool Active => _v != 0; internal bool Playing => _playing; internal double At => _v == 0 ? 0 : Ph.ph_video_at(_v); internal double Length => _length; internal bool Ready => _ready; internal Bitmap? Picture => _picture.Source as Bitmap; internal bool Trimming => _trim.IsVisible; internal TrimBar Trim_ => _trim; internal int Drawn; internal double Rate => _rate;

    public VideoView()
    {
        IsVisible = false; Background = Brushes.Transparent; RenderOptions.SetBitmapInterpolationMode(_picture, BitmapInterpolationMode.MediumQuality); Children.Add(_picture);
        GlassButton B(string glyph, string name, Action act) { var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 38, Height = 38, MinWidth = 38, MinHeight = 38, Margin = new Thickness(2, 0) }; b.SetRest(Brushes.Transparent); b.SetForeground(Brushes.White); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
        _play = B("\uE768", "Play (Space)", Toggle); _mute = B("\uE767", "Sound off (M)", Mute); _speed = new GlassButton(null, "1×") { MinHeight = 36, MinWidth = 46, Padding = new Thickness(8, 0) }; _speed.SetRest(Brushes.Transparent); _speed.SetForeground(Brushes.White); _speed.ToolTip = "Speed"; AutomationProperties.SetName(_speed, "Speed"); _speed.Click += () => ShowMenu?.Invoke(new[] { 0.25, 0.5, 1, 1.25, 1.5, 2 }.Select(r => new MenuItemSpec(r == _rate ? Glyph.Check : "", Label(r), () => { _rate = r; _speed.Text = Label(r); AutomationProperties.SetName(_speed, "Speed"); Sound(); })).ToList(), _speed);
        _full = B("sf:arrow.up.left.and.arrow.down.right", "Full screen", () => FullScreen?.Invoke()); var cut = B("sf:scissors", "Trim (T)", () => Trim(!_trim.IsVisible)); var still = B("sf:camera.viewfinder", "Save this picture", () => _ = SaveStill());
        _time = Ui.Text("0:00", 12.5, Brushes.White); _time.MinWidth = 38; _time.TextAlignment = TextAlignment.Right; _left = Ui.Text("", 12.5, White(0xB0)); _left.MinWidth = 42; _seek = new GlassSlider(0, 1000, 0, 0) { Margin = new Thickness(8, 0) }; AutomationProperties.SetName(_seek, "Place in the video"); _seek.ValueChanged += x => { if (!_dragging && _seek.IsDragging) { _dragging = true; _wasPlaying = _playing; if (_playing) Play(false); } Seek(x / 1000 * _length); }; _seek.Committed += _ => { if (_dragging) { _dragging = false; if (_wasPlaying) Play(true); } };
        var row = new DockPanel(); foreach (var c in new Control[] { _play, _time }) { DockPanel.SetDock(c, Dock.Left); row.Children.Add(c); } foreach (var c in new Control[] { _full, still, cut, _speed, _mute, _left }) { DockPanel.SetDock(c, Dock.Right); row.Children.Add(c); } row.Children.Add(_seek);
        _saveTrim = new GlassButton("sf:square.and.arrow.down", "Save as a new video", accent: true, glyphSize: 13) { MinHeight = 36 }; _saveTrim.Click += () => _ = SaveTrim(); var leave = new GlassButton(null, "Cancel") { MinHeight = 36, Margin = new Thickness(0, 0, 8, 0) }; leave.Click += () => Trim(false); var about = Ui.Text("Drag the ends. The video itself isn't changed.", 12.5, White(0xB0)); about.Margin = new Thickness(0, 0, 14, 0); _trimRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, IsVisible = false, Margin = new Thickness(0, 0, 0, 6) }; _trimRow.Children.Add(about); _trimRow.Children.Add(leave); _trimRow.Children.Add(_saveTrim);
        _rows.Children.Add(_trimRow); _rows.Children.Add(_trim); _rows.Children.Add(row); _bar = new Border { Child = _rows, Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x1C, 0x1C, 0x1E)), CornerRadius = new CornerRadius(16), Padding = new Thickness(8, 6), Margin = new Thickness(18, 0, 18, 92), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 880 }; _bar.PointerPressed += (_, e) => e.Handled = true; Children.Add(_bar);
        _trim.Moved += t => { if (_playing) Play(false); Seek(t); }; _open.Tick += (_, _) => Look();
    }
    static string Label(double r) => r.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×";

    /// <summary>Opens a video and starts it.</summary>
    /// <param name="most">The window's longer side in pixels: no bigger picture is asked for.</param>
    public void Open(string path, int most, double volume, bool play = true)
    {
        Close(); _path = path; _playing = play; _volume = volume; _v = Ph.ph_video(path, Math.Clamp(most, 320, 3840), Mac.Quiet ? 1 : 0); _asked = 0; IsVisible = true; _rate = 1; _speed.Text = "1×"; ShowBar(true); Ph.ph_video_play(_v, play ? 1 : 0); ShowPlay(); _open.Start();
    }
    public void Close()
    {
        _open.Stop(); if (_v == 0) return; Ph.ph_video_free(_v); _v = 0; _ready = _playing = _dragging = false; _length = 0; Trim(false); IsVisible = false; _picture.Source = null; for (int i = 0; i < 3; i++) { _frames[i]?.Dispose(); _frames[i] = null; } _trim.Clear();
    }
    /// <summary>Opening, and jumping while paused: looked at a few times until the picture is there.</summary>
    void Look()
    {
        if (_v == 0) { _open.Stop(); return; } if (Mac.Quiet) Ph.ph_pump(); int s = Ph.ph_video_state(_v, out _length, out _w, out _h); if (s < 0) { _open.Stop(); var p = _path!; Close(); Failed?.Invoke(p); return; } if (s == 0) { if (++_asked > 500) { var p = _path!; Close(); Failed?.Invoke(p); } return; }
        if (!_ready) { _ready = true; Sound(); if (!_playing) Seek(0); ShowTime(); if (_playing) Next(); } bool drew = Draw(); ShowTime(); if (_playing || drew && --_still <= 0) { if (!_playing) _open.Stop(); else { _open.Stop(); Next(); } } else if (++_asked > 900) _open.Stop();
    }
    int _still;
    void Next() { if (_frameOn || TopLevel.GetTopLevel(this) is not { } t) return; _frameOn = true; t.RequestAnimationFrame(_ => { _frameOn = false; if (_v == 0 || !_playing) return; if (Mac.Quiet) Ph.ph_pump(); if (!MacWindow.Seen(t as Window)) { Play(false); return; } Draw(); ShowTime(); if (Ph.ph_video_state(_v, out double _, out int _, out int _) == 2) { _playing = false; ShowPlay(); ShowTime(); ShowBar(true); Ended?.Invoke(); return; } if (_trim.IsVisible && At >= _trim.B - 0.02) { Play(false); Seek(_trim.B); return; } Next(); }); }
    unsafe bool Draw()
    {
        if (_w < 2) return false; ref var f = ref _frames[_next]; f ??= new WriteableBitmap(new PixelSize(_w, _h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque); using (var l = f.Lock()) if (l.RowBytes != _w * 4 || Ph.ph_video_picture(_v, (byte*)l.Address, _w, _h) == 0) return false; _picture.Source = f; _next = (_next + 1) % 3; Drawn++; return true;
    }
    void ShowTime() { double at = At; _time.Text = PhotoLibrary.Length(Math.Floor(at)); _left.Text = "−" + PhotoLibrary.Length(Math.Max(0, Math.Floor(_length) - Math.Floor(at))); if (!_seek.IsDragging && _length > 0) _seek.Value = at / _length * 1000; if (_trim.IsVisible) _trim.At = at; }
    void ShowPlay() { _play.GlyphText = _playing ? "\uE769" : "\uE768"; AutomationProperties.SetName(_play, _playing ? "Pause (Space)" : "Play (Space)"); _play.ToolTip = _playing ? "Pause (Space)" : "Play (Space)"; }
    void Sound() { if (_v == 0) return; Ph.ph_video_sound(_v, _volume, _rate); _mute.GlyphText = _volume > 0 ? "\uE767" : "\uE74F"; AutomationProperties.SetName(_mute, _volume > 0 ? "Sound off (M)" : "Sound on (M)"); }
    public void Mute() { _volume = _volume > 0 ? 0 : 1; Sound(); }

    public void Play(bool on) { if (_v == 0 || _playing == on) return; if (on && _trim.IsVisible && At >= _trim.B - 0.05) Seek(_trim.A); _playing = on; Ph.ph_video_play(_v, on ? 1 : 0); ShowPlay(); if (on) Next(); }
    public void Toggle() => Play(!_playing);
    public void Seek(double t) { if (_v == 0) return; Ph.ph_video_seek(_v, Math.Clamp(t, 0, Math.Max(0, _length - 0.01))); _asked = 0; _still = 2; if (!_playing) _open.Start(); ShowTime(); }
    public void ShowBar(bool on) { Anim.Fade(_bar, on ? 1 : 0, 160); _bar.IsHitTestVisible = on; }
    /// <summary>Room under the bar, for a strip of pictures.</summary>
    public double Foot { get; set { field = value; _bar.Margin = new Thickness(_bar.Margin.Left, 0, _bar.Margin.Right, value); } } = 92;
    public void Narrow(bool on) => _bar.Margin = new Thickness(on ? 8 : 18, 0, on ? 8 : 18, Foot);

    // ───────── a part of it, or one picture ─────────

    CancellationTokenSource? _strip;
    public void Trim(bool on)
    {
        if (!on) _strip?.Cancel(); if (on == _trim.IsVisible || on && (!_ready || _length < 0.3)) return; _trim.IsVisible = _trimRow.IsVisible = on; if (!on) return; Play(false); _trim.Set(_length, At); var path = _path!; var len = _length; _strip?.Cancel(); var stop = _strip = new CancellationTokenSource();
        Task.Run(() => { for (int i = 0; i < 12 && !stop.IsCancellationRequested; i++) { var p = Imaging.VideoPixels(path, 140, len * (i + 0.5) / 12)?.ToBitmap(); int n = i; if (p is not null) Dispatcher.UIThread.Post(() => { if (_path == path && _trim.IsVisible) _trim.Put(n, p); else p.Dispose(); }); } });
    }
    async Task SaveTrim()
    {
        if (_saving || _path is not { } path) return; double a = _trim.A, b = _trim.B; if (a < 0.01 && b > _length - 0.01) { Toast("Drag one of the ends first."); return; } _saving = true; _saveTrim.IsEnabled = false; _saveTrim.Text = "Saving…"; string? why = null;
        var to = await Task.Run(() =>
        {
            var folder = PhotoLibrary.CopyFolder(path); var ext = Path.GetExtension(path).ToLowerInvariant(); if (ext is not (".mp4" or ".m4v" or ".mov")) ext = ".mov"; var name = Path.Combine(folder, PhotoLibrary.UniqueName(folder, Path.GetFileNameWithoutExtension(path) + " (trimmed)" + ext)); var part = Path.Combine(folder, "." + Path.GetFileName(name) + ".part" + ext);
            try { File.Delete(part); why = Ph.Trim(path, part, a, b); if (why is not null) { File.Delete(part); return null; } if (Ph.Video(part) is not { Seconds: > 0.05 }) { File.Delete(part); why = "The new video couldn't be read back."; return null; } File.Move(part, name); try { File.SetLastWriteTime(name, File.GetLastWriteTime(path)); File.SetCreationTime(name, File.GetCreationTime(path)); } catch (IOException) { } return name; }
            catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { why = e2 is UnauthorizedAccessException ? "macOS doesn't allow saving in that folder." : e2.Message; try { File.Delete(part); } catch (IOException) { } return null; }
        });
        _saving = false; _saveTrim.IsEnabled = true; _saveTrim.Text = "Save as a new video"; if (to is null) { Toast("Couldn't trim it: " + why); return; } Trim(false); Toast("Saved " + Path.GetFileName(to)); Made?.Invoke(to);
    }
    async Task SaveStill()
    {
        if (_path is not { } path || !_ready) return; double at = At; Play(false); var to = await Task.Run(() =>
        {
            try { if (Imaging.VideoPixels(path, 0, at, true) is not { } p || Imaging.Encode(p, ".jpg", null) is not { } f) return null; var folder = PhotoLibrary.CopyFolder(path); var n = Path.Combine(folder, PhotoLibrary.UniqueName(folder, $"{Path.GetFileNameWithoutExtension(path)} at {PhotoLibrary.Length(at).Replace(':', '.')}.jpg")); using (var s = new FileStream(n, FileMode.CreateNew)) s.Write(f); return n; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        });
        Toast(to is null ? "Couldn't save this picture." : "Saved " + Path.GetFileName(to)); if (to is not null) Made?.Invoke(to);
    }

    /// <summary>A key for the video; false: not one of its.</summary>
    public bool Key_(Key k, bool cmd, bool shift)
    {
        if (!Active || cmd) return false; switch (k)
        {
            case Key.Space or Key.K: Toggle(); break; case Key.M: Mute(); break; case Key.T: Trim(!_trim.IsVisible); break; case Key.J: Seek(At - 10); break; case Key.OemComma: Play(false); Seek(At - 1 / 30.0); break; case Key.OemPeriod: Play(false); Seek(At + 1 / 30.0); break;
            case Key.Left when shift || _trim.IsVisible: Seek(At - (shift ? 5 : 0.1)); break; case Key.Right when shift || _trim.IsVisible: Seek(At + (shift ? 5 : 0.1)); break; case Key.Escape when _trim.IsVisible: Trim(false); break; default: return false;
        } return true;
    }

    /// <summary>The whole video as a strip of small pictures, with an end to drag on either side.</summary>
    public sealed class TrimBar : Control
    {
        static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(0xA8, 0, 0, 0)).ToImmutable(), Frame = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)).ToImmutable(), Empty = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x34)).ToImmutable(); static readonly IPen Mark = new Pen(Brushes.Black, 2, lineCap: PenLineCap.Round).ToImmutable();
        const double E = 14; readonly Bitmap?[] _pics = new Bitmap?[12]; double _len = 1, _at; int _drag; public double A { get; private set; } public double B { get; private set; } = 1; public double At { get => _at; set { if (_at == value) return; _at = value; InvalidateVisual(); } } public event Action<double>? Moved;
        public TrimBar() { Height = 52; Focusable = true; FocusAdorner = null; UI.Touch.SetDrags(this, true); Cursor = Cursors.SizeWE; AutomationProperties.SetName(this, "The part to keep"); }
        public void Set(double length, double at) { _len = Math.Max(0.1, length); A = 0; B = length; At = at; InvalidateVisual(); } public void Put(int i, Bitmap b) { _pics[i]?.Dispose(); _pics[i] = b; InvalidateVisual(); } public void Clear() { for (int i = 0; i < 12; i++) { _pics[i]?.Dispose(); _pics[i] = null; } }
        double X(double t) => E + t / _len * (Bounds.Width - 2 * E); double T(double x) => Math.Clamp((x - E) / (Bounds.Width - 2 * E) * _len, 0, _len); internal Point Place(double t) => new(X(t), Bounds.Height / 2);
        protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; e.Pointer.Capture(this); double x = e.GetPosition(this).X, da = Math.Abs(x - (X(A) - E / 2)), db = Math.Abs(x - (X(B) + E / 2)); _drag = Math.Min(da, db) > 22 ? 3 : da < db ? 1 : 2; To(x); }
        protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_drag != 0) To(e.GetPosition(this).X); } protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); _drag = 0; e.Pointer.Capture(null); } protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _drag = 0; }
        void To(double x) { double least = Math.Min(0.2, _len / 2); if (_drag == 1) { A = Math.Clamp(T(x + E / 2), 0, B - least); if (A < 0.02) A = 0; Moved?.Invoke(A); } else if (_drag == 2) { B = Math.Clamp(T(x - E / 2), A + least, _len); Moved?.Invoke(B); } else Moved?.Invoke(Math.Clamp(T(x), A, B)); ToolTip.SetTip(this, $"{PhotoLibrary.Length(A)} – {PhotoLibrary.Length(B)}"); InvalidateVisual(); }
        public override void Render(DrawingContext dc)
        {
            double W = Bounds.Width, H = Bounds.Height, iw = W - 2 * E; if (iw < 4) return; dc.FillRectangle(Brushes.Transparent, new Rect(0, 0, W, H)); using (dc.PushClip(new RoundedRect(new Rect(E, 3, iw, H - 6), 4))) { dc.FillRectangle(Empty, new Rect(E, 3, iw, H - 6)); for (int i = 0; i < 12; i++) if (_pics[i] is { } p) { var r = new Rect(E + i * iw / 12, 3, iw / 12 + 1, H - 6); double k = Math.Min(p.Size.Width / r.Width, p.Size.Height / r.Height), sw = r.Width * k, sh = r.Height * k; dc.DrawImage(p, new Rect((p.Size.Width - sw) / 2, (p.Size.Height - sh) / 2, sw, sh), r); } }
            double a = X(A), b = X(B); dc.FillRectangle(Dim, new Rect(E, 3, Math.Max(0, a - E), H - 6)); dc.FillRectangle(Dim, new Rect(b, 3, Math.Max(0, W - E - b), H - 6)); dc.DrawRectangle(Frame, null, new RoundedRect(new Rect(a - E, 0, E, H), 5, 0, 0, 5)); dc.DrawRectangle(Frame, null, new RoundedRect(new Rect(b, 0, E, H), 0, 5, 5, 0)); dc.FillRectangle(Frame, new Rect(a, 0, b - a, 3)); dc.FillRectangle(Frame, new Rect(a, H - 3, b - a, 3)); dc.DrawLine(Mark, new Point(a - E / 2, H / 2 - 7), new Point(a - E / 2, H / 2 + 7)); dc.DrawLine(Mark, new Point(b + E / 2, H / 2 - 7), new Point(b + E / 2, H / 2 + 7)); double x = Math.Clamp(X(_at), a, b); dc.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 0.5), new Rect(x - 1.5, 1, 3, H - 2), 1.5, 1.5);
        }
    }
}
