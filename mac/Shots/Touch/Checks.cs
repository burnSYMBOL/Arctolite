using Arctolite.UI;

namespace Arctolite.Checks;

static class Program
{
    static ScrollViewer _list = null!; static GlassSlider _slider = null!; static readonly UI.ToggleSwitch _switch = new(false) { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left }; static Border _board = null!; static ScrollViewer _wide = null!; static int _clicks;
    static int Main(string[] a) => Drive.Run("almanac", a, () =>
    {
        var rows = new StackPanel(); for (int i = 0; i < 100; i++) { var b = new GlassButton(null) { Height = 40, Child = new TextBlock { Text = "Row " + i } }; b.PointerReleased += (_, _) => _clicks++; rows.Children.Add(b); }
        _list = new ScrollViewer { Content = rows, Width = 300, Height = 400 }; _wide = new ScrollViewer { Width = 300, Height = 80, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, Content = new Border { Width = 2000, Height = 60, Background = Brushes.Teal } };
        _slider = new GlassSlider(0, 100, 20, 1) { Width = 300 }; _board = new Border { Width = 300, Height = 200, Background = Brushes.Gray }; Touch.SetDrags(_board, true);
        return new Window { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _list, new StackPanel { Children = { _slider, _board, _wide, new Border { Background = Brushes.DarkBlue, Child = _switch } } } } } };
    }, async d =>
    {
        // The kit's menu bar item and share menu.
        { int ran = 0; StatusItem.Set("timer", "1", [new("Go", () => ran++), new("-")]); StatusItem.Items[0].Act!(); d.Is(ran == 1 && StatusItem.Text == "1", "its entries work"); StatusItem.Remove(); d.Is(!StatusItem.Shown, "and it goes");
          IReadOnlyList<string>? got = null; ShareMenu.StandIn = l => { got = l; return true; }; d.Is(ShareMenu.Address(d.W, "https://a.b", "T") && got is ["T", "https://a.b"] && !ShareMenu.Text(d.W, ""), "the share menu gets text and address"); ShareMenu.StandIn = null; }
        var mouse = new List<string>(); var finger = Touch.Pretend(d.W, (w, p) => mouse.Add($"{w}@{p.X:0},{p.Y:0}")); Point C(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), d.W)!.Value;
        var l = C(_list); finger(1, 1, l, 0, -30); finger(1, 2, l, 0, -70); await d.Pump(60); d.Is(Math.Abs(_list.Offset.Y - 100) < 1, "a finger moves the list exactly as far as it moves", _list.Offset.Y.ToString("0.0")); d.Is(mouse.Count == 0 && _clicks == 0, "and clicks nothing");
        finger(1, 2, l, 0, 40); await d.Pump(60); d.Is(Math.Abs(_list.Offset.Y - 60) < 1, "back too"); finger(1, 3, l, 0, -1500); double y0 = _list.Offset.Y; await d.Pump(200); double y1 = _list.Offset.Y; await d.Pump(2600); double y2 = _list.Offset.Y; await d.Pump(400); d.Is(y1 > y0 + 100 && y2 > y1 && _list.Offset.Y == y2, "it rolls on, slows down and stops", $"{y0:0} {y1:0} {y2:0}");
        finger(1, 1, l, 0, 0); finger(1, 3, l, 0, -3000); await d.Pump(100); finger(1, 1, l, 0, 0); double y3 = _list.Offset.Y; await d.Pump(300); d.Is(_list.Offset.Y == y3, "touching it stops it"); finger(1, 3, l, 0, 0);
        var w = C(_wide); finger(1, 1, w, -100, 0); finger(1, 3, w, 0, 0); await d.Pump(60); d.Is(Math.Abs(_wide.Offset.X - 100) < 1, "sideways", _wide.Offset.X.ToString("0"));
        var b = C(_board); finger(1, 1, b, 5, 5); finger(1, 2, b + new Vector(30, 0), 25, -5); finger(1, 3, b + new Vector(40, 0), 0, 0); d.Is(mouse.Count == 4 && mouse[0].StartsWith("1@") && mouse[1].StartsWith("2@") && mouse[3].StartsWith("3@"), "on a board it draws: down, moves, up", string.Join(" ", mouse)); mouse.Clear();
        finger(1, 1, C(_slider), 3, 0); finger(1, 3, C(_slider), 0, 0); d.Is(mouse.Count == 3 && _list.Offset.Y == y3, "sliders are dragged by themselves"); mouse.Clear();
        double zoom = 1; _board.AddHandler(InputElement.PointerTouchPadGestureMagnifyEvent, (_, e) => zoom *= 1 + e.Delta.X); finger(2, 1, b, 1.2, 0); finger(2, 2, b, 1.5, 0); finger(2, 3, b, 1, 0); d.Is(Math.Abs(zoom - 1.8) < 0.001, "pinching is the trackpad's pinch", zoom.ToString("0.00"));
        int down = 0, moved = 0, up = 0, back = 0; double scrolled = 0; var kind = PointerType.Mouse; _board.ClearValue(Touch.DragsProperty); Touch.SetFingers(_board, () => back++); _board.PointerPressed += (_, e) => { down++; kind = e.Pointer.Type; }; _board.PointerMoved += (_, _) => moved++; _board.PointerReleased += (_, _) => up++; _board.PointerWheelChanged += (_, e) => scrolled += e.Delta.Y;
        finger(1, 1, b, 4, 4); finger(1, 2, b, 9, 9); finger(1, 3, b, 0, 0); d.Is(down == 1 && moved == 2 && up == 1 && back == 0 && kind == PointerType.Touch && mouse.Count == 0, "a drawing board gets the finger itself", $"{down} {moved} {up} {kind}");
        finger(1, 1, b, 4, 4); finger(4, 1, b, 0, -25); finger(4, 2, b, 0, -25); finger(4, 3, b, 0, 0); d.Is(back == 1 && up == 2 && Math.Abs(scrolled + 1) < 0.01, "a second finger takes the line back and moves the board", $"{back} {up} {scrolled}");
        var sw = C(_switch); D(new Vector(0, 17), true); D(new Vector(0, 24), false); D(new Vector(25, 0), true); void D(Vector v, bool on) => d.Is(((d.W.InputHitTest(sw + v) as Visual)?.FindAncestorOfType<UI.ToggleSwitch>(true) is not null) == on, $"{v} from a switch's middle {(on ? "still hits" : "misses")} it");
        finger(3, 1, l, 0, 0); finger(3, 3, l, 0, 0); d.Is(mouse is ["4@" + "150,200"] || mouse.Count == 1 && mouse[0].StartsWith("4@"), "holding is one right click", string.Join(" ", mouse)); finger(1, 1, new Point(-50, -50), 9, 9); finger(1, 3, new Point(-50, -50), 9, 9); d.Is(true, "outside the window nothing breaks");
    });
}
