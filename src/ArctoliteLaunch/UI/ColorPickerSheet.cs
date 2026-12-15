using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Tints;

namespace Arctolite.UI;

/// <summary>
/// "Pick any colour": a Photoshop-style colour window as a sheet. A saturation/brightness square and a hue bar (drag
/// with a finger or the mouse), red/green/blue sliders with number boxes, a hex box (#RRGGBB), the new colour beside
/// the current one (tap the current one to go back to it), recent colours, and Cancel / OK. The arithmetic is
/// <see cref="ColorMath"/> (unit-tested). Every brush here is its own instance (never a shared Theme brush).
/// </summary>
internal static class ColorPickerSheet
{
    /// <summary>Shows the picker. Returns the chosen colour as "#FFRRGGBB", or null when cancelled.</summary>
    public static Task<string?> Show(ILauncherHost host, string current, string title = "Accent colour", IReadOnlyList<string>? recent = null) =>
        Show(host.Sheets, current, title, recent ?? host.Vm.Data.Settings.General.RecentColors);

    /// <summary>The same picker on any sheet layer (an app window's own sheets), with its own recent colours.</summary>
    public static Task<string?> Show(SheetHost sheets, string current, string title, IReadOnlyList<string> recent)
    {
        return sheets.Show<string>(done =>
        {
            var editor = new Editor(current, recent);
            var root = new DockPanel();
            var head = SheetHost.Header(title, "Drag in the square and along the rainbow, or type red, green and blue values or a hex code.");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);
            var cancel = new GlassButton(null, "Cancel") { MinHeight = 52, MinWidth = 120 };
            cancel.Click += () => done(null);
            var ok = new GlassButton(null, "OK", accent: true) { MinHeight = 52, MinWidth = 120 };
            ok.Click += () => done(ColorMath.ToArgbHex(editor.Value));
            editor.Submit += () => done(ColorMath.ToArgbHex(editor.Value));
            var buttons = SheetHost.Buttons(cancel, ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(new ScrollViewer { Content = editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false });
            return root;
        }, 680);
    }

    /// <summary>The picker itself (square, hue, RGB, hex, preview, recent).</summary>
    sealed class Editor : StackPanel
    {
        const double SquareH = 230, HueH = 40, Knob = 30;

        readonly Rgb _original;
        Rgb _rgb;
        Hsv _hsv;

        readonly Grid _square = new() { Height = SquareH, Cursor = Cursors.Hand, ClipToBounds = false };
        readonly Grid _hueBar = new() { Height = HueH, Cursor = Cursors.Hand, Margin = new Thickness(0, 14, 0, 0) };
        readonly SolidColorBrush _hueFill = new(Colors.Red);
        readonly SolidColorBrush _squareKnobFill = new(Colors.Red), _hueKnobFill = new(Colors.Red), _newFill = new(Colors.Red);
        readonly TranslateTransform _squareKnobT = new(), _hueKnobT = new();
        readonly GlassTextBox _hex = new("Hex (#RRGGBB)", "", 17);
        readonly (GlassSlider slider, TextBox box)[] _channels = new (GlassSlider, TextBox)[3];
        bool _updating;

        public event Action? Submit;
        public Rgb Value => _rgb;

        public Editor(string current, IReadOnlyList<string> recent)
        {
            _original = ColorMath.TryParseHex(current, out var c) ? c : new Rgb(0x15, 0xCE, 0xEB);
            _rgb = _original;
            _hsv = ColorMath.ToHsv(_rgb);
            Margin = new Thickness(0, 12, 0, 4);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            Children.Add(grid);

            // Left: the square and the hue bar.
            var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
            _square.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = _hueFill });
            _square.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
            _square.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
            _square.Children.Add(MakeKnob(_squareKnobT, _squareKnobFill));
            AutomationProperties.SetName(_square, "Saturation and brightness. Use the arrow keys to adjust.");
            _square.Focusable = true;
            _square.FocusVisualStyle = null;
            left.Children.Add(_square);
            var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int k = 0; k <= 6; k++)
            {
                var h = ColorMath.ToRgb(new Hsv(k * 60 % 360, 1, 1));
                rainbow.GradientStops.Add(new GradientStop(Color.FromRgb(h.R, h.G, h.B), k / 6.0));
            }
            _hueBar.Children.Add(new Border { CornerRadius = new CornerRadius(HueH / 2), Background = rainbow });
            _hueBar.Children.Add(MakeKnob(_hueKnobT, _hueKnobFill));
            AutomationProperties.SetName(_hueBar, "Hue. Use the left and right arrow keys to adjust.");
            _hueBar.Focusable = true;
            _hueBar.FocusVisualStyle = null;
            left.Children.Add(_hueBar);
            grid.Children.Add(left);

            Drag(_square, p => SetHsv(_hsv with
            {
                S = Math.Clamp(p.X / Math.Max(1, _square.ActualWidth), 0, 1),
                V = 1 - Math.Clamp(p.Y / SquareH, 0, 1),
            }, null));
            Drag(_hueBar, p => SetHsv(_hsv with { H = Math.Clamp(p.X / Math.Max(1, _hueBar.ActualWidth), 0, 1) * 359.99 }, null));
            _square.KeyDown += (_, e) =>
            {
                double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 0.02;
                var h = _hsv;
                switch (e.Key)
                {
                    case Key.Left: h = h with { S = Math.Max(0, h.S - step) }; break;
                    case Key.Right: h = h with { S = Math.Min(1, h.S + step) }; break;
                    case Key.Up: h = h with { V = Math.Min(1, h.V + step) }; break;
                    case Key.Down: h = h with { V = Math.Max(0, h.V - step) }; break;
                    default: return;
                }
                e.Handled = true;
                SetHsv(h, null);
            };
            _hueBar.KeyDown += (_, e) =>
            {
                double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 15 : 2;
                if (e.Key is not (Key.Left or Key.Right)) return;
                e.Handled = true;
                SetHsv(_hsv with { H = Math.Clamp(_hsv.H + (e.Key == Key.Left ? -step : step), 0, 359.99) }, null);
            };
            _square.SizeChanged += (_, _) => PlaceKnobs();
            _hueBar.SizeChanged += (_, _) => PlaceKnobs();

            // Right: new and current, hex, R G B.
            var right = new StackPanel();
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            var compare = new Grid { Height = 74 };
            compare.ColumnDefinitions.Add(new ColumnDefinition());
            compare.ColumnDefinitions.Add(new ColumnDefinition());
            var newBox = new Border { Background = _newFill, CornerRadius = new CornerRadius(16, 0, 0, 16) };
            var newLabel = Caption("New");
            newBox.Child = newLabel;
            AutomationProperties.SetName(newBox, "New colour");
            compare.Children.Add(newBox);
            var oldFill = new SolidColorBrush(Color.FromRgb(_original.R, _original.G, _original.B));
            var oldBox = new Border { Background = oldFill, CornerRadius = new CornerRadius(0, 16, 16, 0), Cursor = Cursors.Hand, Focusable = true, Child = Caption("Current") };
            AutomationProperties.SetName(oldBox, "Current colour: tap to go back to it");
            oldBox.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetRgb(_original, null); };
            oldBox.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; SetRgb(_original, null); } };
            Grid.SetColumn(oldBox, 1);
            compare.Children.Add(oldBox);
            right.Children.Add(new Border { CornerRadius = new CornerRadius(17), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Child = compare });

            _hex.Margin = new Thickness(0, 14, 0, 6);
            _hex.Box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            _hex.Box.MaxLength = 9;
            _hex.Box.TextChanged += (_, _) =>
            {
                if (_updating || !_hex.Box.IsKeyboardFocused) return;
                var t = _hex.Text.Trim().TrimStart('#');
                if (t.Length is 6 or 8 && ColorMath.TryParseHex(t, out var typed)) SetRgb(typed, _hex);
            };
            _hex.Box.LostKeyboardFocus += (_, _) => Refresh(null);
            _hex.Box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (ColorMath.TryParseHex(_hex.Text, out var typed)) SetRgb(typed, null);
                Submit?.Invoke();
            };
            right.Children.Add(_hex);

            string[] names = { "Red", "Green", "Blue" };
            for (int i = 0; i < 3; i++)
            {
                int ch = i;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var tag = Ui.Text(names[i][..1], 15, Theme.SubText, FontWeights.SemiBold);
                tag.Width = 18;
                tag.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(tag, Dock.Left);
                row.Children.Add(tag);
                var box = new TextBox
                {
                    Width = 58, MaxLength = 3, FontSize = Theme.Fs(15), Padding = new Thickness(6, 8, 6, 8), TextAlignment = TextAlignment.Center,
                    Background = Theme.GlassFill, Foreground = Theme.Text, BorderBrush = Theme.GlassStroke, CaretBrush = Theme.Text, VerticalAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetName(box, names[i] + " (0 to 255)");
                DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(box);
                var slider = new GlassSlider(0, 255, Channel(_rgb, ch), 1) { MinWidth = 100 };
                AutomationProperties.SetName(slider, names[i]);
                slider.ValueChanged += v => { if (!_updating) SetRgb(WithChannel(_rgb, ch, (int)Math.Round(v)), slider); };
                row.Children.Add(slider);
                box.TextChanged += (_, _) =>
                {
                    if (_updating || !box.IsKeyboardFocused) return;
                    if (int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n is >= 0 and <= 255)
                        SetRgb(WithChannel(_rgb, ch, n), box);
                };
                box.LostKeyboardFocus += (_, _) => Refresh(null);
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit?.Invoke(); } };
                _channels[i] = (slider, box);
                right.Children.Add(row);
            }

            // Narrow (an upright tablet): the values go under the square instead of beside it.
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SizeChanged += (_, e) =>
            {
                bool narrow = e.NewSize.Width < 520;
                grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(250);
                Grid.SetColumn(right, narrow ? 0 : 1);
                Grid.SetRow(right, narrow ? 1 : 0);
                left.Margin = narrow ? new Thickness(0, 0, 0, 16) : new Thickness(0, 0, 18, 0);
            };

            // Recent colours.
            var recents = recent.Where(r => ColorMath.TryParseHex(r, out _)).Take(ColorMath.MaxRecent).ToList();
            if (recents.Count > 0)
            {
                var label = Ui.Text("Recent colours", 14, Theme.SubText, FontWeights.SemiBold);
                label.Margin = new Thickness(0, 16, 0, 6);
                Children.Add(label);
                var wrap = new WrapPanel();
                foreach (var hex in recents)
                {
                    ColorMath.TryParseHex(hex, out var rc);
                    var dot = new Border
                    {
                        Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 10, 6), Cursor = Cursors.Hand, Focusable = true,
                        Background = new SolidColorBrush(Color.FromRgb(rc.R, rc.G, rc.B)), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(2),
                    };
                    AutomationProperties.SetName(dot, "Recent colour " + ColorMath.ToHex(rc));
                    dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetRgb(rc, null); };
                    dot.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; SetRgb(rc, null); } };
                    wrap.Children.Add(dot);
                }
                Children.Add(wrap);
            }

            Refresh(null);
        }

        static TextBlock Caption(string text)
        {
            var t = Ui.Text(text, 12, Brushes.White, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Bottom;
            t.Margin = new Thickness(0, 0, 0, 6);
            t.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.8 };
            return t;
        }

        static Border MakeKnob(TranslateTransform t, Brush fill) => new()
        {
            Width = Knob, Height = Knob, CornerRadius = new CornerRadius(Knob / 2), BorderBrush = Brushes.White, BorderThickness = new Thickness(4), Background = fill,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = t, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.5 },
        };

        /// <summary>Mouse and finger dragging (the finger is captured, so the sheet doesn't scroll or close instead).</summary>
        static void Drag(FrameworkElement area, Action<Point> set)
        {
            Stylus.SetIsPressAndHoldEnabled(area, false);
            area.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; area.Focus(); area.CaptureMouse(); set(e.GetPosition(area)); };
            area.MouseMove += (_, e) => { if (!area.IsMouseCaptured || Ui.FromTouch(e)) return; set(e.GetPosition(area)); };
            area.MouseLeftButtonUp += (_, e) => { if (area.IsMouseCaptured) area.ReleaseMouseCapture(); };
            area.TouchDown += (_, e) => { e.Handled = true; area.CaptureTouch(e.TouchDevice); set(e.GetTouchPoint(area).Position); };
            area.TouchMove += (_, e) => { if (e.TouchDevice.Captured != area) return; e.Handled = true; set(e.GetTouchPoint(area).Position); };
            area.TouchUp += (_, e) => { if (e.TouchDevice.Captured != area) return; e.Handled = true; area.ReleaseTouchCapture(e.TouchDevice); };
        }

        static int Channel(Rgb c, int i) => i switch { 0 => c.R, 1 => c.G, _ => c.B };
        static Rgb WithChannel(Rgb c, int i, int v)
        {
            byte b = (byte)Math.Clamp(v, 0, 255);
            return i switch { 0 => c with { R = b }, 1 => c with { G = b }, _ => c with { B = b } };
        }

        void SetHsv(Hsv h, object? source)
        {
            _hsv = h;
            _rgb = ColorMath.ToRgb(h);
            Refresh(source);
        }

        void SetRgb(Rgb c, object? source)
        {
            _rgb = c;
            _hsv = ColorMath.ToHsv(c, _hsv.H);
            Refresh(source);
        }

        /// <summary>Shows the current colour everywhere except the control being used (so typing isn't overwritten).</summary>
        void Refresh(object? source)
        {
            _updating = true;
            try
            {
                var c = Color.FromRgb(_rgb.R, _rgb.G, _rgb.B);
                var pure = ColorMath.ToRgb(new Hsv(_hsv.H, 1, 1));
                _hueFill.Color = Color.FromRgb(pure.R, pure.G, pure.B);
                _hueKnobFill.Color = _hueFill.Color;
                _squareKnobFill.Color = c;
                _newFill.Color = c;
                if (source != _hex) _hex.Text = ColorMath.ToHex(_rgb);
                for (int i = 0; i < 3; i++)
                {
                    var (slider, box) = _channels[i];
                    if (slider is null) continue;
                    if (source != slider) slider.Value = Channel(_rgb, i);
                    if (source != box) box.Text = Channel(_rgb, i).ToString(CultureInfo.InvariantCulture);
                }
                AutomationProperties.SetItemStatus(_square, ColorMath.ToHex(_rgb));
                PlaceKnobs();
            }
            finally { _updating = false; }
        }

        void PlaceKnobs()
        {
            _squareKnobT.X = _hsv.S * _square.ActualWidth - Knob / 2;
            _squareKnobT.Y = (1 - _hsv.V) * SquareH - Knob / 2;
            _hueKnobT.X = _hsv.H / 360 * _hueBar.ActualWidth - Knob / 2;
            _hueKnobT.Y = (HueH - Knob) / 2;
        }
    }
}
