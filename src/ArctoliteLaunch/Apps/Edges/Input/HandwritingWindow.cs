using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using WinInk = Windows.UI.Input.Inking;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// Handwriting into any text field: write on the pad with a pen, a finger or the mouse; Windows' own offline
/// handwriting recogniser (Windows.UI.Input.Inking.InkRecognizerContainer, the one the Windows pen panel uses) reads
/// it; the best guess is typed into the focused field after a short pause (or tap one of the candidates). Scratch
/// out to erase, a line to the right for a space, to the left for backspace, "↵" for Enter
/// (<see cref="HandwritingGestures"/>). The pad never takes focus.
/// WPF strokes are copied into a WinRT InkStrokeContainer (InkStrokeBuilder.CreateStrokeFromInkPoints) for
/// recognition. Recognisers are the handwriting languages installed in Windows (Settings › Time &amp; language ›
/// Language › a language's options › Handwriting).
/// </summary>
internal sealed class HandwritingWindow : NoActivateWindow
{
    static HandwritingWindow? _instance;
    public static bool IsShown => _instance is { IsVisible: true };

    readonly Border _card = new() { CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 8, 12, 10), BorderThickness = new Thickness(1) };
    readonly InkCanvas _ink = new() { Background = Brushes.Transparent, EditingMode = InkCanvasEditingMode.Ink, Focusable = false };
    readonly WrapPanel _candidates = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _hint = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 6, 0, 0) };
    readonly Line _baseline = new() { StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 4 } };
    readonly DispatcherTimer _recognize = new() { Interval = TimeSpan.FromMilliseconds(280) };
    readonly DispatcherTimer _autoInsert = new();
    List<string> _phrases = new();
    int _lastInserted;
    int _generation;

    public static void ShowPad(FocusedField? field)
    {
        var w = _instance ??= new HandwritingWindow();
        w.ApplySettings();
        w.PlaceFor(field?.BoundsPx);
        w.ShowQuietly();
    }

    public static void Toggle(FocusedField? field)
    {
        if (IsShown) _instance!.Hide(); else ShowPad(field);
    }

    HandwritingWindow() : base(framed: true)
    {
        Title = "Arctolite Handwriting";
        AutomationProperties.SetName(this, "Handwriting");
        Width = 680; Height = 300;
        _card.BorderBrush = LiquidBrushes.Rim;
        var root = new DockPanel();

        var top = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 6) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(Tool("␣", "Space", () => { Commit(); KeyInjector.Type(" "); }));
        tools.Children.Add(Tool("⌫", "Backspace", BackspaceAction));
        tools.Children.Add(Tool("↵", "Enter", () => { Commit(); KeyInjector.Press(KeyInjector.VK_RETURN); }));
        tools.Children.Add(Tool("", "Clear", Clear, glyph: true));
        tools.Children.Add(Tool("", "Keyboard", () => { Hide(); KeyboardWindow.ShowKeyboard(FocusTracker.Instance.Current); }, glyph: true));
        tools.Children.Add(Tool("", "Close", Hide, glyph: true));
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(_candidates);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        DockPanel.SetDock(_hint, Dock.Bottom);
        root.Children.Add(_hint);

        var padBorder = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), ClipToBounds = true };
        var pad = new Grid();
        pad.Children.Add(_baseline);
        pad.Children.Add(_ink);
        padBorder.Child = pad;
        pad.SizeChanged += (_, _) =>
        {
            _baseline.X1 = 16; _baseline.X2 = Math.Max(16, pad.ActualWidth - 16);
            _baseline.Y1 = _baseline.Y2 = pad.ActualHeight * 0.72;
        };
        root.Children.Add(padBorder);
        _card.Child = root;
        Content = _card;
        _padBorder = padBorder;

        _ink.StrokeCollected += OnStroke;
        _recognize.Tick += async (_, _) => { _recognize.Stop(); await Recognize(); };
        _autoInsert.Tick += (_, _) => { _autoInsert.Stop(); Commit(); };
        // Drag the window by the empty part of the top bar.
        top.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == top || e.OriginalSource == _candidates) { e.Handled = true; DragBy(e); } };
        _hint.Text = "Write a word. Scratch out to erase · draw a line → for a space, ← to delete · ↵ for Enter";
        Paint();
    }

    readonly Border _padBorder;

    protected override void GlassChanged() => Paint();

    void Paint()
    {
        _card.Background = CardTint();
        _padBorder.Background = new SolidColorBrush(Theme.IsDark ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
        _padBorder.BorderBrush = Theme.GlassStroke;
        _baseline.Stroke = Theme.SubText;
        _hint.Foreground = Theme.SubText;
        _ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = Theme.IsDark ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x22), Width = InputStore.S.Handwriting.InkThickness, Height = InputStore.S.Handwriting.InkThickness,
            FitToCurve = true, IgnorePressure = false,
        };
        FillCandidates();
    }

    void ApplySettings()
    {
        int ms = InputStore.S.Handwriting.AutoInsertMs;
        _autoInsert.Interval = TimeSpan.FromMilliseconds(Math.Max(300, ms));
        Paint();
    }

    Border Tool(string text, string name, Action act, bool glyph = false)
    {
        var tb = glyph ? Ui.Icon(text, 15) : new TextBlock { Text = text, FontSize = 18, Foreground = Theme.Text };
        tb.HorizontalAlignment = HorizontalAlignment.Center;
        tb.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Theme.GlassFill, Margin = new Thickness(4, 0, 0, 0), Child = tb, Cursor = Cursors.Hand, ToolTip = name };
        AutomationProperties.SetName(b, name);
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; act(); };
        b.TouchUp += (_, e) => { e.Handled = true; act(); };
        b.TouchDown += (_, e) => e.Handled = true;
        return b;
    }

    void DragBy(MouseButtonEventArgs e)
    {
        InputNative.GetCursorPos(out var start);
        var r = RectPx;
        void MoveH(object s, MouseEventArgs a)
        {
            InputNative.GetCursorPos(out var c);
            MovePx(r.Left + c.X - start.X, r.Top + c.Y - start.Y);
        }
        void Up(object s, MouseButtonEventArgs a) { MouseMove -= MoveH; MouseLeftButtonUp -= Up; ReleaseMouseCapture(); }
        CaptureMouse();
        MouseMove += MoveH;
        MouseLeftButtonUp += Up;
    }

    void PlaceFor(Rect? fieldPx)
    {
        var (_, work, scale) = InputNative.TargetMonitor(fieldPx);
        int w = (int)(680 * scale), h = (int)(300 * scale), gap = (int)(10 * scale);
        int x = work.Left + (work.W - w) / 2, y = work.Bottom - h - (int)(24 * scale);
        if (KeyboardWindow.IsShown) y = Math.Min(y, KeyboardWindow.Instance.RectPx.Top - h - gap);
        if (fieldPx is { IsEmpty: false } f)
        {
            // Don't cover the field: below it if there's room, else above it.
            if (f.Bottom + gap + h <= work.Bottom) { y = (int)f.Bottom + gap; x = (int)Math.Clamp(f.X, work.Left, work.Right - w); }
            else if (f.Y - gap - h >= work.Top && y < f.Bottom) y = (int)f.Y - gap - h;
        }
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        PlacePx(x, y, w, h);
    }

    // ───────── strokes and gestures ─────────

    static List<InkPt> Points(Stroke s) => s.StylusPoints.Select(p => new InkPt(p.X, p.Y)).ToList();

    void OnStroke(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        _autoInsert.Stop();
        var stroke = e.Stroke;
        var others = _ink.Strokes.Where(s => !ReferenceEquals(s, stroke)).ToList();
        Box? inkBox = null;
        if (others.Count > 0)
        {
            var r = others.Select(s => s.GetBounds()).Aggregate(Rect.Union);
            inkBox = new Box(r.X, r.Y, r.Width, r.Height);
        }
        var gesture = HandwritingGestures.Classify(Points(stroke), inkBox, _ink.ActualHeight);
        switch (gesture)
        {
            case InkGesture.ScratchOut:
                _ink.Strokes.Remove(stroke);
                if (others.Count == 0) { DeleteLastInserted(); break; }
                var hit = stroke.GetBounds();
                foreach (var s in others.Where(s => s.GetBounds().IntersectsWith(hit)).ToList()) _ink.Strokes.Remove(s);
                break;
            case InkGesture.Space:
                _ink.Strokes.Remove(stroke);
                Commit(addSpace: false);
                KeyInjector.Type(" ");
                return;
            case InkGesture.Backspace:
                _ink.Strokes.Remove(stroke);
                BackspaceAction();
                return;
            case InkGesture.Enter:
                _ink.Strokes.Remove(stroke);
                Commit(addSpace: false);
                KeyInjector.Press(KeyInjector.VK_RETURN);
                return;
        }
        _recognize.Stop();
        _recognize.Start();
    }

    void BackspaceAction()
    {
        _autoInsert.Stop();
        if (_ink.Strokes.Count > 0) { _ink.Strokes.RemoveAt(_ink.Strokes.Count - 1); _recognize.Stop(); _recognize.Start(); return; }
        KeyInjector.Press(KeyInjector.VK_BACK);
        if (_lastInserted > 0) _lastInserted--;
    }

    void DeleteLastInserted()
    {
        if (_lastInserted > 0) { KeyInjector.Press(KeyInjector.VK_BACK, Mods.None, _lastInserted); _lastInserted = 0; }
        else KeyInjector.Press(KeyInjector.VK_BACK);
    }

    void Clear()
    {
        _ink.Strokes.Clear();
        _phrases = new();
        _generation++;
        FillCandidates();
    }

    // ───────── recognition ─────────

    async Task Recognize()
    {
        int gen = ++_generation;
        if (_ink.Strokes.Count == 0) { _phrases = new(); FillCandidates(); return; }
        try
        {
            var container = new WinInk.InkStrokeContainer();
            var builder = new WinInk.InkStrokeBuilder();
            foreach (var s in _ink.Strokes)
            {
                var pts = s.StylusPoints.Select(p => new WinInk.InkPoint(new Windows.Foundation.Point(p.X, p.Y), p.PressureFactor <= 0 ? 0.5f : p.PressureFactor)).ToList();
                if (pts.Count < 2) continue;
                container.AddStroke(builder.CreateStrokeFromInkPoints(pts, System.Numerics.Matrix3x2.Identity));
            }
            var rc = new WinInk.InkRecognizerContainer();
            var want = InputStore.S.Handwriting.Recognizer;
            if (want.Length > 0)
            {
                var r = rc.GetRecognizers().FirstOrDefault(x => x.Name == want);
                if (r is not null) rc.SetDefaultRecognizer(r);
            }
            var results = await rc.RecognizeAsync(container, WinInk.InkRecognitionTarget.All);
            if (gen != _generation) return;
            var words = results.Select(r => (IReadOnlyList<string>)r.GetTextCandidates().ToList()).ToList();
            _phrases = HandwritingCandidates.Phrases(words);
            FillCandidates();
            if (InputStore.S.Handwriting.AutoInsertMs > 0 && _phrases.Count > 0) { _autoInsert.Stop(); _autoInsert.Start(); }
        }
        catch (Exception ex)
        {
            Log.Warn("Handwriting recognition: " + ex.Message);
            _phrases = new();
            FillCandidates(error: "Windows handwriting recognition isn't available. Add a handwriting language in Windows Settings › Time & language › Language.");
        }
    }

    void FillCandidates(string? error = null)
    {
        _candidates.Children.Clear();
        if (error is not null) { _candidates.Children.Add(new TextBlock { Text = error, Foreground = Theme.SubText, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 }); return; }
        for (int i = 0; i < _phrases.Count; i++)
        {
            var phrase = _phrases[i];
            var b = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand,
                Background = i == 0 ? Theme.AccentBrush : Theme.GlassFill,
                Child = new TextBlock { Text = phrase, FontSize = 16, Foreground = i == 0 ? Theme.OnAccent : Theme.Text },
            };
            AutomationProperties.SetName(b, "Insert " + phrase);
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Insert(phrase); };
            b.TouchUp += (_, e) => { e.Handled = true; Insert(phrase); };
            b.TouchDown += (_, e) => e.Handled = true;
            _candidates.Children.Add(b);
        }
    }

    /// <summary>Types the best guess (if there's ink) and clears the pad.</summary>
    void Commit(bool addSpace = true)
    {
        _autoInsert.Stop();
        if (_ink.Strokes.Count == 0 || _phrases.Count == 0) { Clear(); return; }
        Insert(_phrases[0], addSpace);
    }

    void Insert(string phrase, bool addSpace = true)
    {
        _autoInsert.Stop();
        var text = phrase + (addSpace && InputStore.S.Handwriting.SpaceAfterWord ? " " : "");
        KeyInjector.Type(text);
        _lastInserted = text.Length;
        Clear();
    }

    /// <summary>The handwriting recognisers installed in Windows (for the settings page).</summary>
    public static List<string> RecognizerNames()
    {
        try { return new WinInk.InkRecognizerContainer().GetRecognizers().Select(r => r.Name).ToList(); }
        catch (Exception ex) { Log.Info("Handwriting recognisers: " + ex.Message); return new List<string>(); }
    }
}
