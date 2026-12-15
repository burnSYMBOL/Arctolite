using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Storage map (like WinDirStat or DaisyDisk): scans a folder or drive in the background, then draws what's inside as
/// a sunburst (the folder in the middle, what's inside it in rings around it, each slice's angle its share of the
/// size) or a squarified treemap (every box's area is its size, with the next level drawn inside big folders); both
/// coloured by the kind of file most of it holds. Tap a folder to go into it, Back (or Up) to come out, tap a file to see it,
/// and "Show in Files" to open it there. The legend says how much of each kind is in the folder you're looking at.
/// </summary>
public static class StorageMapSheet
{
    static readonly Color[] KindColors =
    {
        Color.FromRgb(0x30, 0xD1, 0x58), // Pictures
        Color.FromRgb(0xFF, 0x45, 0x3A), // Video
        Color.FromRgb(0xFF, 0x9F, 0x0A), // Music
        Color.FromRgb(0x0A, 0x84, 0xFF), // Documents
        Color.FromRgb(0xBF, 0x5A, 0xF2), // Archives
        Color.FromRgb(0x64, 0xD2, 0xFF), // Apps & code
        Color.FromRgb(0x8E, 0x8E, 0x93), // System
        Color.FromRgb(0xFF, 0xD6, 0x0A), // Other
    };
    static readonly string[] KindNames = { "Pictures", "Video", "Music", "Documents", "Archives", "Apps & code", "System & logs", "Other" };

    static SolidColorBrush Fill(FileKind k, bool folder, byte alpha = 0xE0)
    {
        var c = KindColors[(int)k];
        if (folder) c = Color.FromRgb((byte)(c.R * 0.62), (byte)(c.G * 0.62), (byte)(c.B * 0.62));
        return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }

    public static async Task Show(SheetHost sheets, string folder, Action<string> showInFiles)
    {
        var cts = new CancellationTokenSource();
        await sheets.Show<bool?>(done =>
        {
            StorageNode? top = null, current = null, picked = null;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Height = Math.Max(460, (sheets.ActualHeight > 0 ? sheets.ActualHeight : 800) - 110);

            // Header: Up, where you are, its size.
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var up = new GlassButton(Glyph.Back, null, circle: true, glyphSize: 15) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(0, 0, 12, 0), IsEnabled = false, Opacity = 0.4 };
            AutomationProperties.SetName(up, "Up one folder");
            DockPanel.SetDock(up, Dock.Left);
            head.Children.Add(up);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Ui.Text("Storage map", 22, Theme.Text, FontWeights.SemiBold);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var sub = Ui.Text(folder, 13, Theme.SubText);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            titles.Children.Add(title);
            titles.Children.Add(sub);
            // Sunburst (the default) or treemap.
            var modes = new ChoiceChips(new[] { "Sunburst", "Treemap" }, 0) { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(modes, Dock.Right);
            head.Children.Add(modes);
            bool sunburst = true;
            head.Children.Add(titles);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            var canvas = new Canvas { ClipToBounds = true, Background = Theme.GlassFill };
            var frame = new Border { Child = canvas, CornerRadius = new CornerRadius(14), ClipToBounds = true };
            var status = Ui.Text("Scanning…", 16, Theme.SubText, wrap: true);
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.VerticalAlignment = VerticalAlignment.Center;
            status.TextAlignment = TextAlignment.Center;
            var middle = new Grid();
            middle.Children.Add(frame);
            middle.Children.Add(status);
            Grid.SetRow(middle, 1);
            root.Children.Add(middle);

            var legend = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            Grid.SetRow(legend, 2);
            root.Children.Add(legend);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var close = new GlassButton(null, "Close", accent: true) { Margin = new Thickness(8, 0, 0, 0) };
            close.Click += () => done(true);
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            var show = new GlassButton(Glyph.FolderOpen, "Show in Files") { Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(show, Dock.Right);
            bottom.Children.Add(show);
            var info = Ui.Text("", 14, Theme.Text);
            info.VerticalAlignment = VerticalAlignment.Center;
            info.TextTrimming = TextTrimming.CharacterEllipsis;
            bottom.Children.Add(info);
            Grid.SetRow(bottom, 3);
            root.Children.Add(bottom);

            void Pick(StorageNode? n)
            {
                picked = n;
                var target = n ?? current;
                info.Text = target is null ? "" : target.IsGroup ? $"{target.Name} · {FileOps.Size(target.Size)}"
                    : target.IsFolder ? $"{target.Name} · {FileOps.Size(target.Size)} · {target.Files:N0} files"
                    : $"{target.Name} · {FileOps.Size(target.Size)}";
            }

            void Legend(StorageNode n)
            {
                legend.Children.Clear();
                var kinds = Enumerable.Range(0, n.KindSizes.Length).Where(i => n.KindSizes[i] > 0).OrderByDescending(i => n.KindSizes[i]);
                foreach (var i in kinds)
                {
                    var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 6) };
                    chip.Children.Add(new Rectangle { Width = 14, Height = 14, RadiusX = 4, RadiusY = 4, Fill = Fill((FileKind)i, false, 0xFF), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                    chip.Children.Add(Ui.Text($"{KindNames[i]} {FileOps.Size(n.KindSizes[i])}", 13, Theme.Text));
                    legend.Children.Add(chip);
                }
            }

            FrameworkElement Box(StorageNode n, TreeRect r, int depth)
            {
                bool folder = n.IsFolder;
                var b = new Border
                {
                    Width = Math.Max(0, r.W - 2), Height = Math.Max(0, r.H - 2), Background = Fill(n.MainKind, folder || n.IsGroup, depth == 0 ? (byte)0xE0 : (byte)0xC8),
                    BorderBrush = n == picked ? Theme.Text : new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), BorderThickness = new Thickness(n == picked ? 2 : 1),
                    CornerRadius = new CornerRadius(depth == 0 ? 6 : 4), Cursor = System.Windows.Input.Cursors.Hand, ClipToBounds = true,
                    ToolTip = $"{n.Name}\n{FileOps.Size(n.Size)}",
                };
                AutomationProperties.SetName(b, $"{n.Name}, {FileOps.Size(n.Size)}");
                Canvas.SetLeft(b, r.X + 1);
                Canvas.SetTop(b, r.Y + 1);
                var inner = new Canvas();
                b.Child = inner;
                bool label = r.W > 64 && r.H > 30;
                double labelH = 0;
                if (label)
                {
                    var t = new TextBlock
                    {
                        Text = r.H > 48 ? $"{n.Name}\n{FileOps.Size(n.Size)}" : n.Name, Foreground = Brushes.White, FontFamily = Theme.UiFont, FontSize = Theme.Fs(depth == 0 ? 13 : 11),
                        FontWeight = depth == 0 ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(0, r.W - 12),
                        Padding = new Thickness(6, 3, 6, 3), Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(t, 3);
                    Canvas.SetTop(t, 3);
                    inner.Children.Add(t);
                    labelH = r.H > 48 ? 40 : 24;
                }
                // The next level inside a big folder.
                if (folder && depth == 0 && r.W > 140 && r.H > 110 && n.Children.Count > 0)
                {
                    var area = new TreeRect(4, labelH + 4, r.W - 10, r.H - labelH - 10);
                    var kids = n.Children.Where(c => c.Size > 0).Take(60).ToList();
                    var rects = Treemap.Squarify(kids.Select(c => (double)c.Size).ToList(), area);
                    for (int i = 0; i < kids.Count; i++)
                        if (rects[i].W >= 3 && rects[i].H >= 3) inner.Children.Add(Box(kids[i], rects[i], 1));
                }
                b.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (n.IsFolder && n.Children.Count > 0) Go(n); else { Pick(n); Draw(); }
                };
                return b;
            }

            // ── sunburst ──
            const int Rings = 4;
            static Geometry Sector(double cx, double cy, double r0, double r1, double start, double sweep)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    // Arcs of at most 180° each (one ArcTo can't draw a whole circle).
                    int parts = (int)Math.Ceiling(sweep / 180.0);
                    double step = sweep / parts;
                    var (sx, sy) = Sunburst.Point(cx, cy, r1, start);
                    c.BeginFigure(new Point(sx, sy), true, true);
                    for (int i = 1; i <= parts; i++)
                    {
                        var (x, y) = Sunburst.Point(cx, cy, r1, start + step * i);
                        c.ArcTo(new Point(x, y), new Size(r1, r1), 0, false, SweepDirection.Clockwise, true, false);
                    }
                    var (ix, iy) = Sunburst.Point(cx, cy, r0, start + sweep);
                    c.LineTo(new Point(ix, iy), true, false);
                    for (int i = parts - 1; i >= 0; i--)
                    {
                        var (x, y) = Sunburst.Point(cx, cy, r0, start + step * i);
                        c.ArcTo(new Point(x, y), new Size(r0, r0), 0, false, SweepDirection.Counterclockwise, true, false);
                    }
                }
                g.Freeze();
                return g;
            }

            void DrawSunburst(double w, double h)
            {
                double cx = w / 2, cy = h / 2, R = Math.Min(w, h) / 2 - 8;
                if (R < 40) return;
                double r0 = R * 0.24, ring = (R - r0) / Rings;
                var segs = Sunburst.Layout(current!, Rings);
                foreach (var seg in segs)
                {
                    var n = seg.Node;
                    double a = r0 + ring * (seg.Ring - 1) + 1, b = r0 + ring * seg.Ring - 1;
                    var path = new System.Windows.Shapes.Path
                    {
                        Data = Sector(cx, cy, a, b, seg.Start, seg.Sweep), Fill = Fill(n.MainKind, n.IsFolder || n.IsGroup, (byte)(0xF0 - seg.Ring * 0x14)),
                        Stroke = n == picked ? Theme.Text : new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), StrokeThickness = n == picked ? 2.5 : 1,
                        Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"{n.Name}\n{FileOps.Size(n.Size)}",
                    };
                    AutomationProperties.SetName(path, $"{n.Name}, {FileOps.Size(n.Size)}");
                    path.MouseLeftButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        if (n.IsFolder && n.Children.Count > 0) Go(n);
                        else if (picked == n) showInFiles(n.Path); // a second tap opens it in Files
                        else { Pick(n); Draw(); }
                    };
                    canvas.Children.Add(path);
                    // Names on the inner ring's bigger slices.
                    if (seg.Ring == 1 && seg.Sweep >= 16)
                    {
                        var (lx, ly) = Sunburst.Point(cx, cy, (a + b) / 2, seg.Start + seg.Sweep / 2);
                        var t = new TextBlock
                        {
                            Text = n.Name, Foreground = Brushes.White, FontFamily = Theme.UiFont, FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold,
                            MaxWidth = Math.Max(30, ring * 1.6), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
                        };
                        t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        Canvas.SetLeft(t, lx - t.DesiredSize.Width / 2);
                        Canvas.SetTop(t, ly - t.DesiredSize.Height / 2);
                        canvas.Children.Add(t);
                    }
                }
                // The centre: this folder; tap it to go up.
                var hub = new Ellipse { Width = r0 * 2 - 4, Height = r0 * 2 - 4, Fill = Theme.GlassStrong, Stroke = Theme.GlassStroke, StrokeThickness = 1, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = current!.Parent is null ? current.Name : "Up one folder" };
                AutomationProperties.SetName(hub, current.Parent is null ? current.Name : "Up one folder");
                Canvas.SetLeft(hub, cx - r0 + 2);
                Canvas.SetTop(hub, cy - r0 + 2);
                hub.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (current?.Parent is { } p) Go(p); };
                canvas.Children.Add(hub);
                var label = new TextBlock
                {
                    Text = $"{current.Name}\n{FileOps.Size(current.Size)}", Foreground = Theme.Text, FontFamily = Theme.UiFont, FontSize = Theme.Fs(13), FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center, MaxWidth = r0 * 1.7, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, cx - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, cy - label.DesiredSize.Height / 2);
                canvas.Children.Add(label);
                status.Visibility = segs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (segs.Count == 0) status.Text = "This folder is empty.";
            }

            void Draw()
            {
                canvas.Children.Clear();
                if (current is null) return;
                double w = canvas.ActualWidth, h = canvas.ActualHeight;
                if (w < 10 || h < 10) return;
                if (sunburst) { DrawSunburst(w, h); return; }
                var kids = current.Children.Where(c => c.Size > 0).Take(200).ToList();
                var rects = Treemap.Squarify(kids.Select(c => (double)c.Size).ToList(), new TreeRect(0, 0, w, h));
                for (int i = 0; i < kids.Count; i++)
                    if (rects[i].W >= 2 && rects[i].H >= 2) canvas.Children.Add(Box(kids[i], rects[i], 0));
                status.Visibility = kids.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (kids.Count == 0) status.Text = "This folder is empty.";
            }

            void Go(StorageNode n)
            {
                current = n;
                title.Text = n.Name;
                sub.Text = $"{n.Path} · {FileOps.Size(n.Size)} · {n.Files:N0} files";
                up.IsEnabled = n.Parent is not null;
                up.Opacity = up.IsEnabled ? 1 : 0.4;
                Pick(null);
                Legend(n);
                Draw();
            }

            up.Click += () => { if (current?.Parent is { } p) Go(p); };
            modes.SelectionChanged += i => { sunburst = i == 0; Draw(); };
            show.Click += () =>
            {
                var target = picked ?? current;
                if (target is null) return;
                showInFiles(target.IsGroup ? target.Path : target.Path);
            };
            canvas.SizeChanged += (_, _) => Draw();

            var progress = new Progress<ScanProgress>(p =>
            {
                if (top is null) status.Text = $"Scanning… {p.Files:N0} files, {FileOps.Size(p.Bytes)}\n{p.Current}";
            });
            _ = Task.Run(() => StorageScanner.Scan(folder, progress, cts.Token), cts.Token).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion) { if (!t.IsCanceled) status.Text = "Couldn't scan: " + t.Exception?.GetBaseException().Message; return; }
                top = t.Result;
                status.Visibility = Visibility.Collapsed;
                Go(top);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return root;
        }, 1400);
        cts.Cancel();
    }
}
