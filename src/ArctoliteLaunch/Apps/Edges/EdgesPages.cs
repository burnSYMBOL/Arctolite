using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

internal sealed partial class EdgesWindow
{
    // ───────── Edges ─────────

    void BuildEdges()
    {
        _page.Children.Add(Heading("Edge handles", "Thin handles on the edges of the screen. Swipe in, slide along, tap, hold or draw on one to run an action — over any app, without taking the keyboard away from it."));
        _page.Children.Add(StatusCard());
        _page.Children.Add(Switch("Edge handles and Assist", "The master switch.", C.Enabled, v => C.Enabled = v));
        _page.Children.Add(Switch($"Hide handles while {Brand.Name} is open", $"Off: the edges work everywhere, on {Brand.Name}'s home and over its full-screen apps too. (The Assist button, when it's on, stays above the launcher either way.)", C.HideWhileLauncherOpen, v => C.HideWhileLauncherOpen = v));

        if (C.Handles.Count > 0 && C.Handles.All(h => h.Id != _handleId)) _handleId = C.Handles[0].Id;
        var sel = C.Handles.FirstOrDefault(h => h.Id == _handleId);

        _page.Children.Add(SubHeading("Your handles"));
        _page.Children.Add(MiniScreen(sel));
        var picker = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var h in C.Handles)
        {
            var id = h.Id;
            var b = new GlassButton(SideGlyph(h.Side), h.Name + (h.Enabled ? "" : " (off)")) { Margin = new Thickness(0, 4, 8, 4) };
            b.SetAccent(h.Id == _handleId);
            if (h.Id != _handleId) b.SetForeground(P.Text);
            b.Click += () => { _handleId = id; Rebuild(); };
            picker.Children.Add(b);
        }
        if (C.Handles.Count < EdgesConfigStore.MaxHandles)
            picker.Children.Add(Button("", "Add a handle", AddHandle));
        _page.Children.Add(picker);

        if (sel is not null) BuildHandle(sel);

        _page.Children.Add(SubHeading("Windows' own edge swipes"));
        _page.Children.Add(Row("Turn off Windows' edge swipes (optional)",
            "Windows opens notifications or widgets when a finger slides in from the outermost pixels. Handles sit a few pixels inside to stay clear of that, but if both react, you can turn Windows' swipes off.",
            Button("", "How", ShowEdgeSwipeHelp)));
    }

    FrameworkElement StatusCard()
    {
        string text, detail;
        var svc = EdgesService.Current;
        if (svc?.IsRunning == true)
        {
            text = $"Running in {Brand.Name}";
            detail = svc.HotkeyProblem is { } hp ? "Orbit's shortcut: " + hp : $"{C.Handles.Count(h => h.Enabled)} handle(s) on {svc.Monitors.Count} display(s).";
        }
        else if (OtherOwnerRunning())
        {
            text = "Running in another Arctolite";
            detail = $"An older separate Arctolite Edges (or another copy of {Brand.Name}) shows the handles now; {Brand.Name} takes over when it closes.";
        }
        else
        {
            text = "Not running";
            detail = $"Edges starts with {Brand.Name}.";
        }
        var dot = new Ellipse { Width = 12, Height = 12, Fill = svc?.IsRunning == true || OtherOwnerRunning() ? new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)) : P.SubText };
        return Row(text, detail, null, leading: dot);
    }

    static bool OtherOwnerRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(OverlayOwnership.MutexName, out var m)) return false;
            m.Dispose();
            return EdgesService.Current?.IsRunning != true;
        }
        catch { return false; }
    }

    static string SideGlyph(EdgeSide s) => s switch { EdgeSide.Left => "", EdgeSide.Right => "", EdgeSide.Top => "", _ => "" };

    void AddHandle()
    {
        // The first free edge, else the right edge lower down.
        var used = C.Handles.Select(h => h.Side).ToHashSet();
        var side = new[] { EdgeSide.Right, EdgeSide.Left, EdgeSide.Bottom, EdgeSide.Top }.FirstOrDefault(s => !used.Contains(s), EdgeSide.Right);
        int n = 1;
        string id;
        do id = "h" + n++; while (C.Handles.Any(h => h.Id == id));
        var h = new HandleConfig { Id = id, Name = side + " edge" + (used.Contains(side) ? " " + n : ""), Side = side, Position = used.Contains(side) ? 80 : 50 };
        h.SetAction(EdgeGesture.SwipeIn, EdgeActions.Orbit);
        C.Handles.Add(h);
        _handleId = id;
        EdgesApp.Save();
        Rebuild();
    }

    void BuildHandle(HandleConfig h)
    {
        _page.Children.Add(SubHeading(h.Name));
        var name = new GlassTextBox("Name", h.Name) { Width = 260 };
        name.Box.LostKeyboardFocus += (_, _) =>
        {
            var v = name.Text.Trim();
            if (v.Length == 0 || v == h.Name) return;
            h.Name = v;
            EdgesApp.Save();
            Rebuild();
        };
        _page.Children.Add(Row("Name", null, name));
        _page.Children.Add(Switch("On", null, h.Enabled, v => { h.Enabled = v; Dispatcher.BeginInvoke(Rebuild); }));
        _page.Children.Add(Chips("Edge", null, new[] { "Left", "Right", "Top", "Bottom" }, (int)h.Side, i => h.Side = (EdgeSide)i));

        var mons = EdgesWin32.Monitors();
        var monOptions = new List<(string Key, string Name)> { ("primary", "Main display"), ("all", "Every display") };
        int k = 1;
        foreach (var m in mons) monOptions.Add((m.Device, $"Display {k++}" + (m.Primary ? " (main)" : "")));
        if (mons.Count > 1 || !(h.Monitor is "primary" or "all"))
        {
            int idx = Math.Max(0, monOptions.FindIndex(o => string.Equals(o.Key, h.Monitor, StringComparison.OrdinalIgnoreCase)));
            _page.Children.Add(Chips("Display", "On a display that's unplugged, the handle shows on the main one.", monOptions.Select(o => o.Name).ToList(), idx, i => h.Monitor = monOptions[i].Key));
        }

        // Every look slider applies to the running handle as it moves (EdgesApp.LookChanged), not only once saved.
        _page.Children.Add(Slider("Position along the edge", 0, 100, h.Position, 1, v => $"{v:0} %", v => { h.Position = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Length", 5, 100, h.Length, 1, v => $"{v:0} %", v => { h.Length = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Bar thickness", 2, 12, h.Thickness, 0.5, v => $"{v:0.#} px", v => { h.Thickness = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Touch area width", 6, 40, h.TouchWidth, 1, v => $"{v:0} px", v => { h.TouchWidth = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Gap from the edge", 0, 24, h.Inset, 1, v => $"{v:0} px", v => { h.Inset = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Opacity", 0, 1, h.Opacity, 0.05, v => v <= 0 ? "0 % (invisible, still works)" : $"{v * 100:0} %", v => { h.Opacity = v; EdgesApp.LookChanged(h); }));
        _page.Children.Add(Slider("Interaction opacity", 0, 1, h.InteractionOpacity, 0.05, v => v <= 0 ? "0 % (stays as it is)" : $"{v * 100:0} %", v => { h.InteractionOpacity = v; EdgesApp.LookChanged(h, previewInteraction: true); }));
        var swatch = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(EdgesUi.ParseColor(h.Color, Colors.White)), BorderBrush = P.Line, BorderThickness = new Thickness(1) };
        _page.Children.Add(Row("Colour", h.Color, swatch, () => PickColor(h)));
        _page.Children.Add(Switch("Hide in full-screen games", $"Only games in exclusive full screen and presentations: the handle stays over videos, browsers and {Brand.Name}'s own full-screen apps. Comes back when you leave the game.", h.AutoHideFullScreen, v => h.AutoHideFullScreen = v));
        _page.Children.Add(Switch("Touch and pen only", "The mouse goes through to the app underneath (good for the top and bottom edges, over title bars and tabs). A tap with nothing set for it reaches the app as a click, a touch and hold as a right click. It sits right at the screen's edge, over a taskbar there, so a swipe from the edge starts on it.", h.TouchOnly, v => h.TouchOnly = v));
        _page.Children.Add(Switch("Slide along for volume or brightness", "When sliding is set to volume or brightness, one slide sets it continuously, from 0 to 100 % without lifting your finger.", h.ContinuousSlides, v => h.ContinuousSlides = v));
        var draw = Switch("Draw gestures from this handle", C.Gestures.Enabled ? "Start on the handle and draw a letter or shape (see Gestures)." : "Gestures are off (Gestures page), so drawing from handles is off too.", h.DrawGestures && C.Gestures.Enabled, v => h.DrawGestures = v);
        draw.IsEnabled = C.Gestures.Enabled;
        draw.Opacity = C.Gestures.Enabled ? 1 : 0.5;
        _page.Children.Add(draw);

        _page.Children.Add(SubHeading("What each gesture does"));
        foreach (var g in SwipeClassifier.Mappable)
        {
            var gesture = g;
            _page.Children.Add(Row(SwipeClassifier.Describe(g, h.Side), GestureHint(g), ActionChip(h.ActionFor(g)), async () =>
            {
                var pick = await PickAction(SwipeClassifier.Describe(gesture, h.Side), h.ActionFor(gesture));
                if (pick is null) return;
                h.SetAction(gesture, pick);
                EdgesApp.Save();
                Rebuild();
            }));
        }
        _page.Children.Add(Row("Different in some apps", "In Arctolite Reader a swipe turns the page, in Player it skips 10 seconds… Choose what gestures do in each app.", Button(Glyph.ChevronRight, "In apps", () => Go("apps"))));
        var del = Button(Glyph.Delete, "Delete this handle", async () =>
        {
            if (!await Sheets.Confirm($"Delete “{h.Name}”?", "Its gestures go with it.", "Delete", danger: true)) return;
            C.Handles.Remove(h);
            _handleId = null;
            EdgesApp.Save();
            Rebuild();
        });
        del.Margin = new Thickness(0, 8, 0, 0);
        _page.Children.Add(del);
    }

    static string? GestureHint(EdgeGesture g) => g switch
    {
        EdgeGesture.SwipeIn => "A short swipe away from the edge.",
        EdgeGesture.SwipeInHold => "Swipe in, then keep your finger still for a moment before letting go.",
        EdgeGesture.LongSwipe => "Swipe a third of the way across the screen.",
        EdgeGesture.Hold => "Touch the handle and keep still. Orbit follows your finger: slide to a slice and let go.",
        EdgeGesture.TwoFingerSwipe => "Swipe in with two fingers.",
        EdgeGesture.DoubleTap => "Two quick taps.",
        _ => null,
    };

    async void PickColor(HandleConfig h)
    {
        var original = h.Color;
        var color = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Handle colour"));
            string chosen = h.Color;
            var cp = new ColorPicker(h.Color) { Margin = new Thickness(0, 12, 0, 12) };
            cp.ColorChanged += c =>
            {
                chosen = c;
                // Shown on the running handle while picking (put back on Cancel).
                if (EdgesConfigStore.NormalizeColor(c) is { } live) { h.Color = live; EdgesApp.LookChanged(h, previewInteraction: h.Opacity <= 0); }
            };
            s.Children.Add(cp);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(chosen);
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return s;
        }, 460);
        if (EdgesConfigStore.NormalizeColor(color) is not { } hex)
        {
            if (h.Color != original) { h.Color = original; EdgesApp.LookChanged(h); }
            return;
        }
        h.Color = hex;
        EdgesApp.LookChanged(h);
        EdgesApp.Save();
        Rebuild();
    }

    async void ShowEdgeSwipeHelp()
    {
        const string RegCmd = @"reg add ""HKLM\SOFTWARE\Policies\Microsoft\Windows\EdgeUI"" /v AllowEdgeSwipe /t REG_DWORD /d 0 /f";
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Turning off Windows' edge swipes", "Optional. Arctolite Edges never changes this for you — it needs an administrator and affects every app."));
            void Step(string t) { var x = Ui.Text(t, 15, P.Text, wrap: true); x.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(x); }
            Step("Windows 11 Pro, Enterprise or Education: open the Local Group Policy Editor (gpedit.msc), go to Computer Configuration › Administrative Templates › Windows Components › Edge UI, open “Allow edge swipe”, choose Disabled, then sign out and back in.");
            Step("Windows 11 Home (no Group Policy Editor): in an administrator Terminal, run the command below (it sets AllowEdgeSwipe = 0 under HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\EdgeUI), then sign out and back in. To undo it, delete that value.");
            var code = new TextBox
            {
                Text = RegCmd, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
                Background = P.Card, Foreground = P.Text, BorderThickness = new Thickness(0), Padding = new Thickness(10), Margin = new Thickness(0, 10, 0, 0),
            };
            s.Children.Add(code);
            var copy = new GlassButton("", "Copy command");
            copy.Click += () => { try { Clipboard.SetText(RegCmd); Toast("Copied."); } catch { } };
            var gp = new GlassButton("", "Open Group Policy Editor");
            gp.Click += () => EdgesApp.Shell("gpedit.msc");
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(copy, gp, close));
            return s;
        }, 640);
    }

    // ───────── the mini screen: drag handles along (or onto another) edge ─────────

    FrameworkElement MiniScreen(HandleConfig? selected)
    {
        var mons = EdgesWin32.Monitors();
        var mon = selected is not null && HandleGeometry.Targets(mons, selected.Monitor).FirstOrDefault() is { } t ? t
            : mons.FirstOrDefault(m => m.Primary) ?? new MonitorInfo("", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1032), 1, true);
        double w = 460, h = Math.Clamp(w * mon.Bounds.Height / Math.Max(1, mon.Bounds.Width), 200, 360);
        double k = w / mon.Bounds.Width, kh = h / mon.Bounds.Height;
        var canvas = new Canvas { Width = w, Height = h, Background = new LinearGradientBrush(Color.FromRgb(0x25, 0x3A, 0x6B), Color.FromRgb(0x5B, 0x2C, 0x6F), 35), ClipToBounds = true };
        // The taskbar, where the work area ends.
        var work = mon.Work;
        if (work.Bottom < mon.Bounds.Bottom)
        {
            var bar = new Rectangle { Width = w, Height = (mon.Bounds.Bottom - work.Bottom) * kh, Fill = new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x10, 0x14)) };
            Canvas.SetTop(bar, (work.Bottom - mon.Bounds.Y) * kh);
            canvas.Children.Add(bar);
        }
        var bars = new Dictionary<string, Border>();
        var shown = C.Handles.Where(x => HandleGeometry.Targets(mons.Count > 0 ? mons : new[] { mon }, x.Monitor).Any(m => m.Device == mon.Device)).ToList();
        // Positions only: the bars themselves stay put while one is dragged (recreating it would end the drag).
        void Draw()
        {
            foreach (var hc in shown)
            {
                if (!bars.TryGetValue(hc.Id, out var b)) continue;
                var p = HandleGeometry.Place(hc, mon);
                bool vertical = hc.Side is EdgeSide.Left or EdgeSide.Right;
                double x = (p.Window.X - mon.Bounds.X) * k, y = (p.Window.Y - mon.Bounds.Y) * kh;
                b.Width = vertical ? 10 : Math.Max(14, p.Window.Width * k);
                b.Height = vertical ? Math.Max(14, p.Window.Height * kh) : 10;
                if (hc.Side == EdgeSide.Right) x = w - 12;
                if (hc.Side == EdgeSide.Left) x = 2;
                if (hc.Side == EdgeSide.Top) y = 2;
                // Touch-only bands lie over the taskbar, at the screen's own edge (HandleGeometry.AtScreenEdge).
                if (hc.Side == EdgeSide.Bottom) y = HandleGeometry.AtScreenEdge(hc) ? h - 12 : (work.Bottom - mon.Bounds.Y) * kh - 12;
                Canvas.SetLeft(b, x);
                Canvas.SetTop(b, y);
            }
        }
        foreach (var hc in shown)
        {
            bool isSel = hc.Id == selected?.Id;
            var b = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = isSel ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)),
                Opacity = hc.Enabled ? 1 : 0.4, Cursor = System.Windows.Input.Cursors.SizeAll, ToolTip = hc.Name,
            };
            AutomationProperties.SetName(b, hc.Name + ": drag along the edge or onto another edge");
            canvas.Children.Add(b);
            bars[hc.Id] = b;
            var tracker = new PointerTracker(b);
            var hcRef = hc;
            bool moved = false;
            tracker.Down += _ => moved = false;
            tracker.Move += e =>
            {
                moved = true;
                var lp = EdgesOverlay.Local(canvas, (e.ScreenX, e.ScreenY));
                // The closest edge decides the side; the position follows the finger along it.
                double dl = lp.X, dr = w - lp.X, dt = lp.Y, db = h - lp.Y;
                double min = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
                var side = min == dl ? EdgeSide.Left : min == dr ? EdgeSide.Right : min == dt ? EdgeSide.Top : EdgeSide.Bottom;
                if (min < Math.Min(w, h) * 0.22) hcRef.Side = side;
                bool vert = hcRef.Side is EdgeSide.Left or EdgeSide.Right;
                hcRef.Position = Math.Clamp(Math.Round((vert ? lp.Y / h : lp.X / w) * 100), 0, 100);
                Draw();
                EdgesApp.SaveSoon();
            };
            tracker.Up += _ =>
            {
                _handleId = hcRef.Id;
                if (moved) EdgesApp.Save();
                Dispatcher.BeginInvoke(Rebuild, DispatcherPriority.Background);
            };
        }
        Draw();
        var frame = new Border
        {
            Child = canvas, CornerRadius = new CornerRadius(14), BorderBrush = P.Line, BorderThickness = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4), ClipToBounds = true,
        };
        var hint = Text(mons.Count > 1 ? $"Showing {(mon.Primary ? "the main display" : mon.Device)}. Drag a handle along its edge, or onto another edge." : "Drag a handle along its edge, or onto another edge.", 13.5, sub: true, wrap: true);
        var s = new StackPanel();
        s.Children.Add(frame);
        s.Children.Add(hint);
        return s;
    }

    // ───────── Gestures ─────────

    StrokeCanvas? _tryPad;

    void BuildGestures()
    {
        _page.Children.Add(Heading("Gestures", "Draw a letter or a shape — starting on an edge handle, or anywhere on the gesture pad (the “Gesture pad” action) — to run its action."));
        _page.Children.Add(Switch("Gestures", "Off by default. Off also switches off drawing from the edge handles (swipes, slides, taps and holds on the handles keep working).", C.Gestures.Enabled, v => C.Gestures.Enabled = v));
        _page.Children.Add(Slider("How exact drawings must be", 0, 1, C.Gestures.Strictness, 0.05, v => v < 0.34 ? "Relaxed" : v < 0.67 ? "Normal" : "Strict", v => C.Gestures.Strictness = v));

        _page.Children.Add(SubHeading("Try one"));
        var result = Text("Draw here.", 16, sub: true);
        _tryPad = new StrokeCanvas { Height = 220 };
        _tryPad.SetInk(Theme.AccentBrush);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var rec = EdgesService.Current?.Recognizer ?? BuildRecognizer();
            var m = rec.Recognize(_tryPad.Points());
            var action = m is null ? null : C.Gestures.Bindings.FirstOrDefault(b => string.Equals(b.Gesture, m.Name, StringComparison.OrdinalIgnoreCase))?.Action;
            result.Text = m is null ? "Not recognised — try drawing it bigger or more clearly." : $"{m.Name} ({m.Score * 100:0} % sure)  →  {(string.IsNullOrEmpty(action) ? "no action set" : EdgesUi.Name(action))}";
            _tryPad.Clear();
        };
        _tryPad.StrokeStarted += () => timer.Stop();
        _tryPad.StrokeEnded += () => { timer.Stop(); timer.Start(); };
        var tryCard = Card(new StackPanel { Children = { _tryPad, result } }, 16, new Thickness(12));
        tryCard.Margin = new Thickness(0, 0, 0, 8);
        _page.Children.Add(tryCard);

        _page.Children.Add(SubHeading("Built-in gestures"));
        foreach (var (name, pts) in BuiltInGestures.All) _page.Children.Add(GestureRow(name, BuiltInGestures.Describe(name), pts, custom: false));

        _page.Children.Add(SubHeading("Your gestures"));
        foreach (var cg in C.Gestures.Custom)
            _page.Children.Add(GestureRow(cg.Name, $"{cg.Samples.Count} sample(s)", CustomGesture.Unpack(cg.Samples.FirstOrDefault()), custom: true));
        _page.Children.Add(Button("", "Record a gesture", RecordGesture, accent: true));
    }

    GestureRecognizer BuildRecognizer()
    {
        var r = new GestureRecognizer();
        r.SetStrictness(C.Gestures.Strictness);
        foreach (var cg in C.Gestures.Custom) foreach (var s in cg.Samples) r.Add(cg.Name, CustomGesture.Unpack(s), custom: true);
        return r;
    }

    FrameworkElement GestureRow(string name, string detail, IReadOnlyList<StrokePoint> shape, bool custom)
    {
        var binding = C.Gestures.Bindings.FirstOrDefault(b => string.Equals(b.Gesture, name, StringComparison.OrdinalIgnoreCase));
        var preview = ShapeIcon(shape, 40);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(ActionChip(binding?.Action));
        if (custom)
        {
            var del = IconButton(Glyph.Delete, "Delete " + name, async () =>
            {
                if (!await Sheets.Confirm($"Delete “{name}”?", "The recorded gesture and its action are removed.", "Delete", danger: true)) return;
                C.Gestures.Custom.RemoveAll(c => c.Name == name);
                C.Gestures.Bindings.RemoveAll(b => b.Gesture == name);
                EdgesApp.Save();
                Rebuild();
            }, 40);
            right.Children.Add(del);
        }
        return Row(name, detail, right, async () =>
        {
            var pick = await PickAction(name, binding?.Action);
            if (pick is null) return;
            C.Gestures.Bindings.RemoveAll(b => string.Equals(b.Gesture, name, StringComparison.OrdinalIgnoreCase));
            if (pick.Length > 0) C.Gestures.Bindings.Add(new GestureBinding { Gesture = name, Action = pick });
            EdgesApp.Save();
            Rebuild();
        }, preview);
    }

    /// <summary>A gesture's shape drawn small (for lists).</summary>
    FrameworkElement ShapeIcon(IReadOnlyList<StrokePoint> pts, double size)
    {
        var c = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
        if (pts.Count < 2) return c;
        double minX = pts.Min(p => p.X), minY = pts.Min(p => p.Y);
        double span = Math.Max(pts.Max(p => p.X) - minX, pts.Max(p => p.Y) - minY);
        if (span <= 0) return c;
        double s = (size - 8) / span;
        double ox = (size - (pts.Max(p => p.X) - minX) * s) / 2, oy = (size - (pts.Max(p => p.Y) - minY) * s) / 2;
        foreach (var g in pts.GroupBy(p => p.Stroke))
        {
            var line = new Polyline { Stroke = P.Text, StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            foreach (var p in g) line.Points.Add(new Point(ox + (p.X - minX) * s, oy + (p.Y - minY) * s));
            c.Children.Add(line);
            // A dot where it starts.
            var f = g.First();
            var dot = new Ellipse { Width = 5, Height = 5, Fill = Theme.AccentBrush };
            Canvas.SetLeft(dot, ox + (f.X - minX) * s - 2.5);
            Canvas.SetTop(dot, oy + (f.Y - minY) * s - 2.5);
            c.Children.Add(dot);
        }
        return c;
    }

    /// <summary>Records a new gesture: draw it three times, name it, pick an action.</summary>
    async void RecordGesture()
    {
        var samples = new List<List<StrokePoint>>();
        var named = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Record a gesture", "Draw it three times, the way you'll draw it later."));
            var status = Ui.Text("Sample 1 of 3", 15, P.SubText);
            status.Margin = new Thickness(0, 8, 0, 6);
            s.Children.Add(status);
            var pad = new StrokeCanvas { Height = 260, Background = P.Card };
            pad.SetInk(Theme.AccentBrush);
            s.Children.Add(pad);
            var name = new GlassTextBox("Name (for example “Star”)") { Margin = new Thickness(0, 12, 0, 0) };
            s.Children.Add(name);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var pts = pad.Points();
                pad.Clear();
                if (PointCloud.Normalize(pts) is null || pts.Count < 4) { status.Text = "Too small — draw it bigger."; return; }
                if (samples.Count < 3) samples.Add(pts);
                status.Text = samples.Count < 3 ? $"Sample {samples.Count + 1} of 3" : "Got three samples. Name it and save.";
            };
            pad.StrokeStarted += () => timer.Stop();
            pad.StrokeEnded += () => { timer.Stop(); timer.Start(); };
            var redo = new GlassButton(null, "Start over");
            redo.Click += () => { samples.Clear(); pad.Clear(); status.Text = "Sample 1 of 3"; };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () =>
            {
                var n = name.Text.Trim();
                if (samples.Count == 0) { status.Text = "Draw it at least once first."; return; }
                if (n.Length == 0) { status.Text = "Give it a name."; return; }
                if (BuiltInGestures.All.Any(b => string.Equals(b.Name, n, StringComparison.OrdinalIgnoreCase))) { status.Text = "That name is a built-in gesture: pick another."; return; }
                done(n);
            };
            s.Children.Add(SheetHost.Buttons(redo, cancel, save));
            return s;
        }, 560);
        if (string.IsNullOrEmpty(named) || samples.Count == 0) return;
        C.Gestures.Custom.RemoveAll(c => string.Equals(c.Name, named, StringComparison.OrdinalIgnoreCase));
        C.Gestures.Custom.Add(new CustomGesture { Name = named, Samples = samples.Select(p => CustomGesture.Pack(PointCloud.Resample(p, 48))).ToList() });
        var pick = await PickAction($"“{named}” runs…", null);
        C.Gestures.Bindings.RemoveAll(b => string.Equals(b.Gesture, named, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(pick)) C.Gestures.Bindings.Add(new GestureBinding { Gesture = named, Action = pick });
        EdgesApp.Save();
        Rebuild();
    }

    // ───────── Assist ─────────

    void BuildAssist()
    {
        _page.Children.Add(Heading("Assist", "A floating glass button for the things you do most. Drag it anywhere — it snaps to the side and fades when you're not using it. Tap it for the menu; touch and hold for Orbit. In the menu, swipe (one or two fingers) or scroll with two fingers on the touchpad to turn its pages. It's off until you switch it on."));
        _page.Children.Add(Switch("Assist", "Turns the whole thing on or off: the floating button and its menu.", C.Assist.Enabled, v => { C.Assist.Enabled = v; Dispatcher.BeginInvoke(Rebuild); }));
        if (C.Assist.Enabled && !C.Enabled)
            _page.Children.Add(Row("Edges is switched off", "Assist needs the master switch on the Edges page too.", Button("", "Turn on", () => { C.Enabled = true; EdgesApp.Save(); Rebuild(); }, accent: true)));
        _page.Children.Add(Slider("Size", 44, 80, C.Assist.Size, 2, v => $"{v:0} px", v => C.Assist.Size = v));
        _page.Children.Add(Slider("When idle, fade to", 0.15, 1, C.Assist.IdleOpacity, 0.05, v => $"{v * 100:0} %", v => C.Assist.IdleOpacity = v));
        _page.Children.Add(Slider("Fade after", 1, 15, C.Assist.FadeAfter, 1, v => $"{v:0} s", v => C.Assist.FadeAfter = v));
        _page.Children.Add(Switch("Touch and hold opens Orbit", "Otherwise it opens the menu too.", C.Assist.LongPressOrbit, v => C.Assist.LongPressOrbit = v));
        _page.Children.Add(Switch("Move out of the way of the text cursor", "When the cursor of the app you're typing in would be under the button (works in most classic apps; browsers don't report it).", C.Assist.AvoidCaret, v => C.Assist.AvoidCaret = v));
        _page.Children.Add(Switch("Hide in full-screen apps and games", null, C.Assist.HideInFullScreen, v => C.Assist.HideInFullScreen = v));
        _page.Children.Add(Row("Put it back on the right", "Forget where it was dropped on each display.", Button("", "Reset", () => { C.Assist.Spots.Clear(); C.Assist.Monitor = ""; EdgesApp.Save(); Toast("Assist is back on the right."); })));
        BuildAssistMenu();
    }

    /// <summary>The menu's pages: what's on each, in what order (changes apply to the menu straight away).</summary>
    void BuildAssistMenu()
    {
        var a = C.Assist;
        AssistLayout.Normalize(a);
        var pages = a.Pages!;
        _page.Children.Add(SubHeading("The menu"));
        var hint = Text(pages.Count == 1
            ? "One page holds nine. Tap an action to change, move or remove it; add pages for more (then each holds eight, and the last cell is “More”)."
            : $"{pages.Count} pages of up to eight (the last cell is “More”). Tap an action to change, move or remove it. Empty pages are skipped in the menu.",
            13.5, sub: true, wrap: true);
        hint.Margin = new Thickness(4, 0, 0, 8);
        _page.Children.Add(hint);

        void Changed() { EdgesApp.Save(); Rebuild(); }
        int cap = AssistLayout.Capacity(pages.Count);
        for (int pi = 0; pi < pages.Count; pi++)
        {
            int page = pi;
            var items = pages[page];
            var bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
            var title = Text(pages.Count == 1 ? "Page 1" : $"Page {page + 1} of {pages.Count}", 15.5, weight: FontWeights.SemiBold);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(4, 0, 12, 0);
            bar.Children.Add(title);
            var count = Text($"{items.Count} of {cap}", 13.5, sub: true);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.Margin = new Thickness(0, 0, 12, 0);
            bar.Children.Add(count);
            if (pages.Count > 1)
            {
                if (page > 0) bar.Children.Add(Button(Glyph.ChevronLeft, "Earlier", () => { if (AssistLayout.MovePage(a, page, page - 1)) Changed(); }));
                if (page < pages.Count - 1) bar.Children.Add(Button(Glyph.ChevronRight, "Later", () => { if (AssistLayout.MovePage(a, page, page + 1)) Changed(); }));
            }
            bar.Children.Add(Button(Glyph.Delete, pages.Count == 1 ? "Clear" : "Remove page", async () =>
            {
                if (items.Count > 0 && !await Sheets.Confirm(pages.Count == 1 ? "Clear the menu?" : $"Remove page {page + 1}?",
                    items.Count == 1 ? "Its action goes with it." : $"Its {items.Count} actions go with it.", pages.Count == 1 ? "Clear" : "Remove", danger: true)) return;
                if (AssistLayout.RemovePage(a, page)) Changed();
            }));
            _page.Children.Add(bar);

            var grid = new WrapPanel();
            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                var key = items[i];
                FrameworkElement? tile = null;
                tile = MenuTile(key, () => EditAssistItem(page, idx, key, tile));
                grid.Children.Add(tile);
            }
            if (items.Count < cap)
                grid.Children.Add(MenuTile(null, async () =>
                {
                    var pick = await PickAction($"Add to page {page + 1}", null, allowNone: false);
                    if (string.IsNullOrEmpty(pick)) return;
                    if (!AssistLayout.Add(a, page, pick)) { Toast($"“{EdgesUi.Name(pick)}” is already on this page."); return; }
                    Changed();
                }));
            _page.Children.Add(grid);
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (pages.Count < AssistLayout.MaxPages)
            buttons.Children.Add(Button(Glyph.Add, "Add a page", () =>
            {
                bool moved = pages.Count == 1 && pages[0].Count == AssistLayout.SinglePage;
                if (!AssistLayout.AddPage(a)) return;
                Changed();
                if (moved) Toast("The ninth action moved to page 2: with more pages, the last cell is “More”.");
            }));
        buttons.Children.Add(Button("", "Default menu", async () =>
        {
            if (!await Sheets.Confirm("Go back to the default menu?", "Its pages and actions are put back as they started.", "Reset")) return;
            AssistLayout.Reset(a);
            Changed();
        }));
        _page.Children.Add(buttons);
    }

    /// <summary>One action in the menu: change it, move it along its page or to another page, or remove it.</summary>
    void EditAssistItem(int page, int index, string key, FrameworkElement? anchor)
    {
        var a = C.Assist;
        var pages = a.Pages!;
        void Changed() { EdgesApp.Save(); Rebuild(); }
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Edit, "Change…", async () =>
            {
                var pick = await PickAction("Assist menu", key, allowNone: false);
                if (string.IsNullOrEmpty(pick) || pick == key) return;
                if (!AssistLayout.Replace(a, page, index, pick)) { Toast($"“{EdgesUi.Name(pick)}” is already on this page."); return; }
                Changed();
            }),
            new(Glyph.ChevronLeft, "Move earlier", () => { if (AssistLayout.Move(a, page, index, index - 1)) Changed(); }, Enabled: index > 0),
            new(Glyph.ChevronRight, "Move later", () => { if (AssistLayout.Move(a, page, index, index + 1)) Changed(); }, Enabled: index < pages[page].Count - 1),
        };
        int cap = AssistLayout.Capacity(pages.Count);
        for (int p = 0; p < pages.Count; p++)
        {
            if (p == page) continue;
            int to = p;
            bool room = pages[p].Count < cap && !pages[p].Contains(key, StringComparer.OrdinalIgnoreCase);
            items.Add(new(Glyph.Forward, $"Move to page {p + 1}", () => { if (AssistLayout.MoveToPage(a, page, index, to)) Changed(); }, Enabled: room,
                Hint: room ? null : pages[p].Count >= cap ? "That page is full" : "Already there"));
        }
        items.Add(new(Glyph.Delete, "Remove", () => { if (AssistLayout.Remove(a, page, index)) Changed(); }, Danger: true));
        ShowMenu(items, anchor, EdgesUi.Name(key));
    }

    FrameworkElement MenuTile(string? key, Action tap)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var icon = key is null ? Ui.Icon("", 24, P.SubText) : EdgesUi.Icon(key, 24, P.Text);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(new Border { Height = 36, Child = icon });
        var t = Ui.Text(key is null ? "Add" : EdgesUi.Name(key), 12.5, P.Text, FontWeights.SemiBold, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.MaxHeight = 34;
        s.Children.Add(t);
        var b = new GlassButton(null, null) { Width = 108, Height = 104, Margin = new Thickness(0, 0, 8, 8), Child = s };
        b.SetRest(P.Card);
        AutomationProperties.SetName(b, key is null ? "Add an action" : EdgesUi.Name(key));
        b.Click += tap;
        return b;
    }

    // ───────── Orbit ─────────

    void BuildOrbit()
    {
        _page.Children.Add(Heading("Orbit", "A radial menu that opens around your fingertip. Touch and hold an edge handle or the Assist button, slide toward a slice and let go. Rest on a slice with a dot for its second ring."));
        _page.Children.Add(Switch("Orbit", null, C.Orbit.Enabled, v => C.Orbit.Enabled = v));
        var presets = new[] { "Off", "Ctrl+Alt+O", "Ctrl+Shift+Space", "Alt+Shift+O" };
        int idx = Array.FindIndex(presets, p => string.Equals(p, C.Orbit.Hotkey, StringComparison.OrdinalIgnoreCase));
        var options = presets.ToList();
        if (idx < 0) { options.Add(C.Orbit.Hotkey); idx = options.Count - 1; }
        _page.Children.Add(Chips("Keyboard shortcut", (EdgesService.Current?.HotkeyProblem is { } hp ? hp + " " : "") + "Opens Orbit at the mouse pointer.", options, idx, i => C.Orbit.Hotkey = options[i]));
        var custom = new GlassTextBox("Your own, e.g. Ctrl+Alt+K") { Width = 240 };
        custom.Box.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            if (Hotkey.Parse(custom.Text) is { } hk) { C.Orbit.Hotkey = hk.ToString(); EdgesApp.Save(); Rebuild(); }
            else Toast("Use a modifier and a key, like Ctrl+Alt+K.");
        };
        _page.Children.Add(Row("Another shortcut", "Type it and press Enter.", custom));
        _page.Children.Add(Slider("Size of the ring", 90, 170, C.Orbit.Radius, 2, v => $"{v:0} px", v => C.Orbit.Radius = v));
        _page.Children.Add(Switch("Show names under the slices", null, C.Orbit.ShowLabels, v => C.Orbit.ShowLabels = v));
        _page.Children.Add(Row("Try it", "Opens Orbit at the mouse pointer.", Button("", "Open Orbit", () =>
        {
            if (EdgesService.Current?.IsRunning == true) EdgesService.Current.ShowOrbitAtPointer();
            else Toast("Orbit runs in the other Arctolite app right now: use its shortcut.");
        })));

        _page.Children.Add(SubHeading($"Slices ({C.Orbit.Slices.Count} of {EdgesConfigStore.MaxSlices})"));
        for (int i = 0; i < C.Orbit.Slices.Count; i++)
        {
            var slice = C.Orbit.Slices[i];
            int at = i;
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(ActionChip(slice.Action));
            if (at > 0) right.Children.Add(IconButton("", "Move up", () => { C.Orbit.Slices.RemoveAt(at); C.Orbit.Slices.Insert(at - 1, slice); EdgesApp.Save(); Rebuild(); }, 40));
            if (C.Orbit.Slices.Count > EdgesConfigStore.MinSlices)
                right.Children.Add(IconButton(Glyph.Delete, "Remove", () => { C.Orbit.Slices.RemoveAt(at); EdgesApp.Save(); Rebuild(); }, 40));
            string detail = slice.Children.Count == 0 ? "No second ring" : "Second ring: " + string.Join(", ", slice.Children.Select(EdgesUi.Name));
            _page.Children.Add(Row($"Slice {at + 1}", detail, right, () => EditSlice(slice)));
        }
        if (C.Orbit.Slices.Count < EdgesConfigStore.MaxSlices)
            _page.Children.Add(Button("", "Add a slice", async () =>
            {
                var pick = await PickAction("New slice", null, allowNone: false);
                if (string.IsNullOrEmpty(pick)) return;
                await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); // 3.21.1: after the tap
                if (C.Orbit.Slices.Count >= EdgesConfigStore.MaxSlices) return;
                C.Orbit.Slices.Add(new OrbitSlice { Action = pick });
                EdgesApp.Save();
                Rebuild();
            }));
        _page.Children.Add(Button("", "Default slices", () => { C.Orbit.Slices = EdgesConfig.DefaultOrbit().ToList(); EdgesApp.Save(); Rebuild(); }));
    }

    async void EditSlice(OrbitSlice slice)
    {
        var choice = await Sheets.Pick(EdgesUi.Name(slice.Action), new List<(string, string)>
        {
            ("", "Change its action"),
            ("", "Add to its second ring"),
            ("", "Clear its second ring"),
        }, slice.Children.Count > 0 ? "Second ring: " + string.Join(", ", slice.Children.Select(EdgesUi.Name)) : null);
        // 3.21.1: let the closing sheet and the tap finish before the next sheet opens.
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        switch (choice)
        {
            case 0:
                var pick = await PickAction("Slice", slice.Action, allowNone: false);
                if (string.IsNullOrEmpty(pick)) return;
                slice.Action = pick;
                break;
            case 1:
                if (slice.Children.Count >= EdgesConfigStore.MaxChildren) { Toast($"A second ring holds up to {EdgesConfigStore.MaxChildren}."); return; }
                var child = await PickAction("Second ring", null, allowNone: false);
                if (string.IsNullOrEmpty(child)) return;
                slice.Children.Add(child);
                break;
            case 2:
                slice.Children.Clear();
                break;
            default: return;
        }
        // 3.21.1: the save and the page rebuild run after the tap, not inside it.
        await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        try { EdgesApp.Save(); Rebuild(); }
        catch (Exception ex) { Log.Warn("Edges: Orbit slice: " + ex.Message); Toast("Couldn't change that slice."); }
    }

    // ───────── Help ─────────

    void BuildHelp()
    {
        _page.Children.Add(Heading("How it works", null));
        void P_(string title, string text) => _page.Children.Add(Row(title, text, null));
        P_("Edge handles", "Each handle maps swipe in, swipe in and hold, long swipe, slide up/down along it, tap, double-tap, touch and hold, and two-finger swipe to an action. While you swipe, a label shows what letting go will do; slide back to the edge to cancel.");
        P_("Gestures", "Start on a handle and draw — a C for Calendar, an M for Maps, a circle for Orbit, a zigzag for a screenshot — or open the gesture pad and draw anywhere. Record your own under Gestures.");
        P_("Assist and Orbit", "Tap the floating button for its menu; touch and hold it (or a handle) for Orbit, slide to a slice and let go. Orbit's keyboard shortcut opens it at the mouse pointer.");
        P_("Never steals your typing", "Handles, Assist and Orbit never take the keyboard focus, so keys like Back or Show desktop go to the app you were using. Apps running as administrator don't accept keys from normal apps (a Windows rule).");
        P_("Where it runs", $"Inside {Brand.Name}: the handles run whenever {Brand.Name} runs (turn on Start at sign-in in {Brand.Name}'s settings to have them from the start).");
        P_("Battery", "Nothing runs in a loop: Edges reacts to Windows' notifications, hides while the PC is locked, and steps aside for full-screen games and videos.");
        _page.Children.Add(Row("Windows' own edge swipes", "If Windows also reacts when you swipe in from the edge, you can turn its swipes off.", Button("", "How", ShowEdgeSwipeHelp)));
    }
}
