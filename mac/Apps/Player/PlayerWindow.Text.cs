using System.Text;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>Text in the paused picture: read on this Mac, laid over the picture as lines to click or drag across, then copied.</summary>
public sealed partial class PlayerWindow
{
    readonly Canvas _words = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), Cursor = Cursors.Arrow };
    readonly List<(Border Box, SeenWord Word)> _wordBoxes = new(); Border _wordBar = null!; TextBlock _wordCount = null!; GlassButton _wordCopy = null!; int _wordFrom = -1, _wordTo = -1; bool _wordDrag;
    static readonly IBrush WordRest = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), WordOn = new SolidColorBrush(Color.FromArgb(0x90, 0x2F, 0x8C, 0xFF));
    bool TextShown => _words.IsVisible;
    /// <summary>For the checks: what the picture says.</summary>
    internal static Func<byte[], List<SeenWord>>? Reads { get; set; }

    void BuildText()
    {
        _wordCount = Ui.Text("", 13.5, Brushes.White, FontWeights.SemiBold); _wordCount.VerticalAlignment = VerticalAlignment.Center; _wordCount.Margin = new Thickness(6, 0, 10, 0);
        _wordCopy = new GlassButton(Glyph.Copy, "Copy all"); _wordCopy.Click += CopyPictureText; var x = new GlassButton(Glyph.Close, "Done"); x.Click += CloseText; var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; row.Children.Add(_wordCount); row.Children.Add(_wordCopy); row.Children.Add(x);
        _wordBar = new Border { Child = row, Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x16, 0x18, 0x1E)), CornerRadius = new CornerRadius(18), Padding = new Thickness(12, 8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 64, 0, 0), IsVisible = false };
        _words.PointerPressed += (_, e) => { e.Handled = true; int i = WordAt(e.GetPosition(_words)); _wordFrom = _wordTo = i; _wordDrag = i >= 0; if (_wordDrag) e.Pointer.Capture(_words); if (e.ClickCount == 2 && i >= 0) Line(i); ShowPicked(); };
        _words.PointerMoved += (_, e) => { var p = e.GetPosition(_words); _words.Cursor = WordAt(p) >= 0 || _wordDrag ? new Cursor(StandardCursorType.Ibeam) : Cursors.Arrow; if (!_wordDrag) return; if (WordAt(p, near: true) is >= 0 and var i && i != _wordTo) { _wordTo = i; ShowPicked(); } };
        _words.PointerReleased += (_, e) => { _wordDrag = false; e.Pointer.Capture(null); };
        void Line(int i) { int a = i, b = i; while (a > 0 && !_wordBoxes[a - 1].Word.LineEnd) a--; while (b < _wordBoxes.Count - 1 && !_wordBoxes[b].Word.LineEnd) b++; _wordFrom = a; _wordTo = b; _wordDrag = false; }
    }
    int WordAt(Point p, bool near = false)
    {
        int best = -1; double d = near ? 60 : 3; for (int i = 0; i < _wordBoxes.Count; i++) { var b = _wordBoxes[i].Box; double x = Canvas.GetLeft(b), y = Canvas.GetTop(b), dx = Math.Max(0, Math.Max(x - p.X, p.X - x - b.Width)), dy = Math.Max(0, Math.Max(y - p.Y, p.Y - y - b.Height)), n = Math.Sqrt(dx * dx + dy * dy); if (n < d) { d = n; best = i; } } return best;
    }
    void ShowPicked() { int a = Math.Min(_wordFrom, _wordTo), b = Math.Max(_wordFrom, _wordTo); for (int i = 0; i < _wordBoxes.Count; i++) _wordBoxes[i].Box.Background = a >= 0 && i >= a && i <= b ? WordOn : WordRest; _wordCopy.Text = a >= 0 ? "Copy" : "Copy all"; }

    async Task ShowPictureText()
    {
        if (TextShown) { CloseText(); return; } if (_isAudio || _media is null || _screen is not { } screen || _mp is not { } mp) return; CloseMenu(); if (_mode == "pip") TogglePip();
        if (mp.IsPlaying) { Vlc(() => mp.SetPause(true)); await Task.Delay(180); } Flash("Reading the picture…"); List<SeenWord> words;
        try
        {
            var png = Path.Combine(Path.GetTempPath(), "arctolite-frame-" + Guid.NewGuid().ToString("N")[..8] + ".png");
            words = await Task.Run(() => { try { if (!screen.Save(png, 0, subtitles: true)) return []; var data = File.ReadAllBytes(png); return Reads?.Invoke(data) ?? Mac.Ocr(data); } finally { try { File.Delete(png); } catch (IOException) { } } });
        }
        catch (IOException e) { Flash(e.Message); return; }
        if (_closed || mp.IsPlaying) return; if (words.Count == 0) { Flash("No text found in this picture"); return; }
        _zoom = 1; _panX = _panY = 0; LayoutVideo(); _words.Children.Clear(); _wordBoxes.Clear(); _wordFrom = _wordTo = -1;
        foreach (var w in words) { var b = new Border { Background = WordRest, CornerRadius = new CornerRadius(3), IsHitTestVisible = false }; AutomationProperties.SetName(b, w.Text); _words.Children.Add(b); _wordBoxes.Add((b, w)); }
        _words.IsVisible = _wordBar.IsVisible = true; _bottom.IsVisible = false; _wordCount.Text = words.Count == 1 ? "1 word" : $"{words.Count} words"; PlaceWords(); ShowPicked();
    }
    void PlaceWords()
    {
        if (!TextShown) return; _words.Width = _host.ActualWidth; _words.Height = _host.ActualHeight; var p = _picture;
        foreach (var (b, w) in _wordBoxes)
        {
            var r = OnScreen(w.At);
            b.Width = Math.Max(4, r.Width * p.Width + 4); b.Height = Math.Max(4, r.Height * p.Height + 2); Canvas.SetLeft(b, p.X + r.X * p.Width - 2); Canvas.SetTop(b, p.Y + r.Y * p.Height - 1);
        }
    }
    void CopyPictureText()
    {
        int a = Math.Min(_wordFrom, _wordTo), z = Math.Max(_wordFrom, _wordTo); if (a < 0) { a = 0; z = _wordBoxes.Count - 1; } var s = new StringBuilder(); for (int i = a; i <= z; i++) { s.Append(_wordBoxes[i].Word.Text); if (i < z) s.Append(_wordBoxes[i].Word.LineEnd ? '\n' : ' '); }
        TextCopied = s.ToString(); _ = Ui.Copy(this, TextCopied); Flash("Copied");
    }
    internal static string TextCopied { get; private set; } = "";
    void CloseText() { if (!TextShown) return; _words.IsVisible = _wordBar.IsVisible = false; _words.Children.Clear(); _wordBoxes.Clear(); _bottom.IsVisible = !HomeShown && _mode != "pip" && !Casting; ShowControls(); }
}
