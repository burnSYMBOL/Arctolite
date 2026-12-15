using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A dock folder stack, Mac-style: a glass grid of the folder's newest files that springs up from its dock icon.
/// Tap a file to open it, tap a folder to open it in File Explorer, hold or right-click for more.
/// </summary>
public sealed class StackPopup : Grid
{
    readonly GlassPanel _panel = new() { CornerRadius = new CornerRadius(24), Padding = new Thickness(16, 14, 16, 16) };
    readonly ScaleTransform _scale = new(1, 1);
    readonly WrapPanel _grid = new();
    readonly TextBlock _title;
    readonly TextBlock _empty;
    readonly ScrollViewer _scroll;
    string _path = "";
    int _version;

    public bool IsOpen => Visibility == Visibility.Visible;
    public FrameworkElement? Root { get; set; }
    /// <summary>A file or folder was opened (the host may close the launcher).</summary>
    public event Action? Opened;
    public event Action<string>? OpenFolderRequested;
    public event Action<string, Rect>? ItemMenuRequested;
    /// <summary>A file is being dragged out of the stack (the host closes menus).</summary>
    public event Action? DragStarting;
    public int MaxFiles { get; set; } = 40;
    bool _dragArmed;

    public StackPopup()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent; // taps outside the panel close it
        _panel.Background = Theme.GlassStrong;
        _panel.BorderBrush = Theme.GlassStroke;
        _panel.BorderThickness = new Thickness(1);
        _panel.HorizontalAlignment = HorizontalAlignment.Left;
        _panel.VerticalAlignment = VerticalAlignment.Top;
        _panel.RenderTransform = _scale;
        _panel.RenderTransformOrigin = new Point(0.5, 1);

        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 10) };
        var open = new GlassButton(Glyph.FolderOpen, "Open in File Explorer", glyphSize: 14);
        open.Click += () => { var p = _path; Close(); OpenFolderRequested?.Invoke(p); };
        DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(open);
        _title = Ui.Text("", 18, Theme.Text, FontWeights.SemiBold);
        head.Children.Add(_title);
        _empty = Ui.Text("This folder is empty.", 14, Theme.SubText);
        _empty.Margin = new Thickness(6, 10, 6, 14);
        _scroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        _scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.VerticalChange) > 0.5) _scrolled = true; };
        // After touch-and-hold, a finger drag means "drag this file", not "scroll".
        _scroll.ManipulationStarted += (_, e) => { if (_dragArmed) e.Cancel(); };
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        DockPanel.SetDock(_empty, Dock.Top);
        body.Children.Add(_empty);
        body.Children.Add(_scroll);
        _panel.Child = body;
        Children.Add(_panel);
        AutomationProperties.SetName(_panel, "Folder stack");
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.OriginalSource == this) { e.Handled = true; Close(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    Rect _anchor;

    public string CurrentPath => _path;

    /// <summary>Is a root point over the visible stack panel (and not see-through mid-drag)?</summary>
    public bool PanelContains(Point rootPoint)
    {
        if (!IsOpen || !_panel.IsHitTestVisible || Root is null) return false;
        try { return _panel.TransformToAncestor(Root).TransformBounds(new Rect(_panel.RenderSize)).Contains(rootPoint); } catch { return false; }
    }

    public void Open(string path, Rect anchor)
    {
        _dragArmed = false;
        _path = path;
        _anchor = anchor;
        int version = ++_version;
        _title.Text = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;
        _grid.Children.Clear();
        _empty.Text = "Loading…";
        _empty.Visibility = Visibility.Visible;
        _panel.Width = 3 * 118 + 34;
        Anim.Set(this, OpacityProperty, 1);
        Visibility = Visibility.Visible;
        Place();
        Anim.Set(_scale, ScaleTransform.ScaleXProperty, 0.6);
        Anim.Set(_scale, ScaleTransform.ScaleYProperty, 0.6);
        Anim.Set(_panel, OpacityProperty, 0);
        Anim.Scale(_scale, 1, 320, Anim.Spring);
        Anim.Fade(_panel, 1, 160);
        Focusable = true;
        Keyboard.Focus(this);

        // Listing a folder can be slow (big folders, network shares): do it off the UI thread.
        Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(path)) return (List<FileSystemInfo>?)null;
                return new DirectoryInfo(path).EnumerateFileSystemInfos()
                    .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                    .OrderByDescending(f => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc) // newest first, like "Date Added"
                    .Take(MaxFiles).ToList();
            }
            catch (Exception ex) { Services.Log.Warn("Stack: " + ex.Message); return new List<FileSystemInfo>(); }
        }).ContinueWith(t =>
        {
            if (version != _version || !IsOpen) return;
            Populate(t.Result, version);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Place()
    {
        double hostW = Root?.ActualWidth ?? 1400, hostH = Root?.ActualHeight ?? 900;
        _scroll.MaxHeight = Math.Max(180, Math.Min(hostH * 0.55, _anchor.Top - 120));
        _panel.Measure(new Size(_panel.Width, double.PositiveInfinity));
        double h = _panel.DesiredSize.Height;
        double x = Math.Clamp(_anchor.X + _anchor.Width / 2 - _panel.Width / 2, 16, Math.Max(16, hostW - _panel.Width - 16));
        double y = Math.Max(16, _anchor.Top - h - 14);
        _panel.Margin = new Thickness(x, y, 0, 0);
        _panel.RenderTransformOrigin = new Point(Math.Clamp((_anchor.X + _anchor.Width / 2 - x) / _panel.Width, 0, 1), 1);
    }

    bool _scrolled;

    void Populate(List<FileSystemInfo>? entries, int version)
    {
        _grid.Children.Clear();
        if (entries is null) { _empty.Text = "This folder isn't available right now (a drive or network share may be disconnected)."; return; }
        _empty.Text = "This folder is empty.";
        _empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(1, entries.Count) * 1.4)), 3, 6);
        const double tileW = 112;
        _panel.Width = cols * (tileW + 6) + 34;

        var images = new List<(Image img, string path)>();
        foreach (var f in entries)
        {
            var img = new Image { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var label = new TextBlock
            {
                Text = f.Name, FontSize = Theme.Fs(12), Foreground = Theme.Text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = Theme.Fs(12) * 2.7, Margin = new Thickness(0, 6, 0, 0),
            };
            var sp = new StackPanel();
            sp.Children.Add(img);
            sp.Children.Add(label);
            var tile = new Border { Width = tileW, Padding = new Thickness(6, 8, 6, 6), Margin = new Thickness(3), CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Child = sp, Cursor = Cursors.Hand };
            AutomationProperties.SetName(tile, f.Name);
            var full = f.FullName;
            bool dir = f is DirectoryInfo;
            var hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            bool held = false, pressed = false, touch = false;
            Point down = default;
            void Cancel() { hold.Stop(); pressed = false; _dragArmed = false; tile.Background = Brushes.Transparent; }
            hold.Tick += (_, _) =>
            {
                hold.Stop();
                if (!pressed || _scrolled) return;
                held = true;
                if (touch) { _dragArmed = true; tile.Background = Theme.AccentSoft; } // touch: now drag it, or lift to see the menu
                else Menu(tile, full);
            };
            tile.MouseEnter += (_, _) => { if (!pressed) tile.Background = Theme.Hover; };
            tile.MouseLeave += (_, _) => { if (!_dragArmed) Cancel(); }; // a finger that slides off (scrolling) doesn't open anything
            tile.PreviewMouseLeftButtonDown += (_, e) => { held = false; pressed = true; _scrolled = false; touch = Ui.FromTouch(e); down = e.GetPosition(this); tile.Background = Theme.Pressed; hold.Start(); };
            tile.PreviewMouseMove += (_, e) =>
            {
                if (!pressed || (e.GetPosition(this) - down).Length <= 10) return;
                if (!touch || held) { StartDrag(tile, full); pressed = false; return; } // mouse drags right away; touch after a hold
                Cancel();
            };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                bool wasPressed = pressed;
                hold.Stop();
                pressed = false;
                _dragArmed = false;
                tile.Background = Brushes.Transparent;
                if (held && touch && wasPressed) { Menu(tile, full); return; }
                if (held || !wasPressed || _scrolled) return;
                if (dir) { Close(); OpenFolderRequested?.Invoke(full); return; }
                try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); Close(); Opened?.Invoke(); }
                catch (Exception ex) { Services.Log.Warn("Open file: " + ex.Message); }
            };
            tile.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(tile, full); };
            _grid.Children.Add(tile);
            images.Add((img, full));
        }
        Place();

        // File icons and picture thumbnails come from the shell; load them off the UI thread.
        var paths = images.Select(i => i.path).ToList();
        var t = new Thread(() =>
        {
            for (int i = 0; i < paths.Count; i++)
            {
                if (version != _version) return;
                BitmapSource? src = null;
                try { src = Platform.Shell.GetImage(paths[i], 96, iconOnly: false); src?.Freeze(); } catch { }
                if (src is null) continue;
                int idx = i;
                Dispatcher.BeginInvoke(() => { if (version == _version && idx < images.Count) images[idx].img.Source = src; });
            }
        }) { IsBackground = true, Name = $"{Brand.Name} stack icons" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>
    /// Drags a file out of the stack: drop it on a dock app to open it there, on another stack or the Explorer button
    /// to move/copy it, or on Home or the dock to add a shortcut.
    /// </summary>
    void StartDrag(Border tile, string path)
    {
        _dragArmed = false;
        tile.Background = Brushes.Transparent;
        DragStarting?.Invoke();
        // Let drops reach what's underneath while the stack is see-through.
        _panel.IsHitTestVisible = false;
        IsHitTestVisible = false;
        Anim.Fade(_panel, 0.35, 120);
        DragDropEffects result = DragDropEffects.None;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { path });
            result = DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { Services.Log.Warn("Stack drag: " + ex.Message); }
        finally
        {
            _panel.IsHitTestVisible = true;
            IsHitTestVisible = true;
            Anim.Fade(_panel, 1, 120);
        }
        if (result != DragDropEffects.None) Close();
    }

    void Menu(FrameworkElement tile, string path)
    {
        if (Root is null) return;
        try { ItemMenuRequested?.Invoke(path, tile.TransformToAncestor(Root).TransformBounds(new Rect(tile.RenderSize))); } catch { }
    }

    public void Close()
    {
        if (!IsOpen) return;
        _version++;
        Anim.Scale(_scale, 0.85, 140, Anim.EaseIn);
        Anim.FadeOut(this, 140);
    }
}
